using System.Globalization;
using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    private sealed partial class Lower
    {
        private readonly int runtimeLoopIterationLimit;
        private int runtimeConstructionDepth;
        private int runtimeLoopDepth;
        private int fixedIterations;
        private bool preparedRuntimePostInputs;

        private sealed record RuntimeLocal(Func<Data> Read, Action<Data> Write);
        private sealed record RuntimeReturn(RuntimeLocal Flag, RuntimeLocal? Result);

        private ShaderGlslArithmetic.Value Control(string operation, ShaderSourceSpan at,
            params ShaderGlslArithmetic.Value[] operands)
            => graph.GlslControl(operation, ShaderValueType.Bool, at, operands);

        private ShaderGlslArithmetic.Value Boolean(Mask mask, ShaderSourceSpan at)
            => mask.Constant is { } value ? math.Boolean(value, at) : ShaderGlslArithmetic.From(mask.Expression);

        private RuntimeLocal Local(Data initial, ShaderSourceSpan at)
        {
            if (initial.Columns is { } elements)
            {
                var fields = elements.Select(element => Local(element, at)).ToArray();
                return new(() => initial with { Columns = fields.Select(field => field.Read()).ToArray() }, value =>
                {
                    if (value.Columns is not { } parts || parts.Length != fields.Length)
                        throw TypeError(at, "Structured local assignment must have the same shape.", initial.Type);
                    for (int index = 0; index < fields.Length; index++) fields[index].Write(parts[index]);
                });
            }
            var type = initial.Type switch
            {
                "float" => ShaderValueType.Float, "vec2" => ShaderValueType.Float2,
                "vec3" => ShaderValueType.Float3, "vec4" => ShaderValueType.Float4, "bool" => ShaderValueType.Bool,
                _ => ShaderGlslTypedNumeric.GlslType(initial.Type)
                    ?? throw TypeError(at, "A loop local must have a numeric or boolean value.", initial.Type)
            };
            ShaderGlslArithmetic.Value Coerce(Data value)
                => Numeric(ShaderGlslTypedNumeric.Integer(type) ? CastTyped(value, type, at) : value, at);
            var storage = graph.GlslControl("local", type, at, [Coerce(initial)]);
            return new(() => new(initial.Type, graph.GlslControl("get", type, at, [storage])),
                value => Control("set", at, storage, Coerce(value)));
        }

        private void Promote(Slot slot, ShaderSourceSpan at)
        {
            var local = Local(slot.Value, at);
            slot.Load = local.Read;
            slot.Store = local.Write;
        }

        private static bool LegacyBounds(For loop, out Variable initial, out int start, out int end)
        {
            initial = null!;
            start = end = 0;
            if (loop.Initial is not Variable { Type.Text: "int", Initial: not null } declaration ||
                loop.Condition is not Binary { Operator.Text: "<", Left: Name conditionName } condition ||
                conditionName.Value.Text != declaration.Identifier.Text)
                return false;
            bool increment = loop.Increment is Assignment { Operator.Text: "++", Target: Name target } && target.Value.Text == declaration.Identifier.Text
                || loop.Increment is ExpressionStatement { Value: Unary { Operator.Text: "++", Value: Name name } } && name.Value.Text == declaration.Identifier.Text;
            if (!increment) return false;
            try { start = ConstantInteger(declaration.Initial); end = ConstantInteger(condition.Right); }
            catch (Exception error) when (error is InvalidOperationException or OverflowException or DivideByZeroException) { return false; }
            initial = declaration;
            return Math.Max(0L, (long)end - start) <= 256;
        }

        private static bool NeedsRuntime(Statement statement, int legacyDepth) => statement switch
        {
            While => true,
            For loop => legacyDepth >= 2 || !LegacyBounds(loop, out _, out _, out _) || NeedsRuntime(loop.Body, legacyDepth + 1),
            Block block => block.Statements.Any(child => NeedsRuntime(child, legacyDepth)),
            Sequence sequence => sequence.Statements.Any(child => NeedsRuntime(child, legacyDepth)),
            If branch => NeedsRuntime(branch.Yes, legacyDepth) || branch.No is not null && NeedsRuntime(branch.No, legacyDepth),
            _ => false
        };

        private static bool ContainsReturn(Statement statement) => statement switch
        {
            Jump { Keyword.Text: "return" } => true,
            While loop => ContainsReturn(loop.Body),
            For loop => ContainsReturn(loop.Body),
            Block block => block.Statements.Any(ContainsReturn),
            Sequence sequence => sequence.Statements.Any(ContainsReturn),
            If branch => ContainsReturn(branch.Yes) || branch.No is not null && ContainsReturn(branch.No),
            _ => false
        };

        private bool TryRuntimeRegion(Statement statement, Mask mask, out Flow flow)
        {
            flow = default;
            if (!TryPrepareRegion(statement, out var prepared)) return false;
            try { flow = ExecuteRuntimeLoop(statement, mask); }
            finally { foreach (var call in prepared) hoistedFootprints.Remove(call); }
            return true;
        }

        private bool TryThreeFixedSampleLoop(For loop, string index, long count, Mask mask, out Flow flow)
        {
            flow = default;
            if (!ThreeControlFlow || functionBody || graph.NumericChecks != ShaderNumericChecks.ThreeGpu ||
                count is < 4 or > 16 || fixedIterations + count > ShaderGlslControl.FixedIterationLimit ||
                !Samples(loop.Body) || !StraightLine(loop.Body)) return false;

            // Only a fixed induction variable and a straight-line body qualify. The normal
            // region proof still owns implicit derivatives and placement relative to discard.
            int previousDiagnostics = diagnostics.Count;
            if (!TryPrepareRegion(loop, out var prepared))
            {
                diagnostics.RemoveRange(previousDiagnostics, diagnostics.Count - previousDiagnostics);
                return false;
            }
            fixedIterations += (int)count;
            try { flow = ExecuteRuntimeLoop(loop, mask, (int)count); }
            finally { foreach (var call in prepared) hoistedFootprints.Remove(call); }
            return true;

            bool StraightLine(Statement statement) => statement switch
            {
                Block block => block.Statements.All(StraightLine),
                Sequence sequence => sequence.Statements.All(StraightLine),
                Variable variable => variable.Identifier.Text != index && (variable.Initial is null || SafeValue(variable.Initial)),
                Assignment { Target: Name target } assignment => target.Value.Text != index && SafeValue(assignment.Value),
                _ => false
            };
            bool SafeValue(Expression value) => !MayWrite(value) && !ReadsIndex(value);
            bool ReadsIndex(Expression value) => value switch
            {
                Name name => name.Value.Text == index,
                Unary unary => ReadsIndex(unary.Value),
                Binary binary => ReadsIndex(binary.Left) || ReadsIndex(binary.Right),
                Member member => ReadsIndex(member.Target),
                Subscript subscript => ReadsIndex(subscript.Target) || ReadsIndex(subscript.Index),
                Conditional conditional => ReadsIndex(conditional.Condition) || ReadsIndex(conditional.Yes) || ReadsIndex(conditional.No),
                Call call => call.Arguments.Any(ReadsIndex),
                _ => false
            };
        }

        private Flow ExecuteRequiredRuntimeLoop(Statement statement, Mask mask)
        {
            if (!ThreeControlFlow || runtimeConstructionDepth != 0) return ExecuteRuntimeLoop(statement, mask);
            if (TryRuntimeRegion(statement, mask, out var flow)) return flow;
            var fallback = diagnostics[^1];
            // In the shadow-coverage program, a loop after the last discard of main cannot
            // change coverage. It keeps the same runtime form as the color program's tail.
            if (coverageTail && !ThreeCutoutColor)
            {
                coverageTailRuntime = true;
                try
                {
                    if (TryRuntimeRegion(statement, mask, out flow))
                    {
                        diagnostics.Remove(fallback);
                        return flow;
                    }
                }
                finally { coverageTailRuntime = false; }
            }
            throw Error("SHADER_GLSL_CONTROL_EAGER", statement.Span,
                $"This loop requires runtime evaluation, but {fallback.Actual}.", fallback.Actual, fallback.Hint);
        }

        private bool TryRuntimeConditional(Conditional expression, Mask condition, out Data result)
        {
            result = null!;
            if (eagerControlDepth != 0 ||
                expression.Yes is (Literal or Name) && expression.No is (Literal or Name)) return false;

            var at = expression.Span;
            var region = new If(expression.Operator, expression.Condition,
                new ExpressionStatement(expression.Yes), new ExpressionStatement(expression.No));
            if (!TryPrepareRegion(region, out var prepared)) return false;

            var locals = MayWrite(expression.Yes) || MayWrite(expression.No) ? PromoteRuntimeLocals(at) : [];
            int reserved = graph.ReserveGlslResult(at);
            Control("if", at, Boolean(condition, at));
            runtimeConstructionDepth++;
            try
            {
                var yes = Evaluate(expression.Yes, True);
                if (yes.Columns is not null || yes.Resource is not null || yes.Cube is not null || yes.Type == "void")
                    throw Error("SHADER_GLSL_UNSUPPORTED", at, "This conditional expression returns a structured value.",
                        yes.Type, "Declare a variable before an if/else and assign its value inside each arm.");
                var initial = yes.Type == "int" ? CastTyped(yes, ShaderValueType.Int, at) : yes;
                var yesValue = Numeric(initial, at);
                var storage = graph.TypeGlslResult(reserved, yesValue.Type);
                Control("set", at, storage, yesValue);
                Control("else", at);
                var no = Convert(Evaluate(expression.No, True), yes.Type, at);
                if (yes.Type == "int") no = CastTyped(no, ShaderValueType.Int, at);
                Control("set", at, storage, Numeric(no, at));
                Control("end-if", at);
                result = new(yes.Type, graph.GlslControl("get", storage.Type, at, [storage]));
            }
            finally
            {
                runtimeConstructionDepth--;
                foreach (var call in prepared) hoistedFootprints.Remove(call);
            }
            RestoreRuntimeLocals(locals);
            diagnostics.Add(new("SHADER_GLSL_BRANCH_RUNTIME", "info", "Emits a GPU branch for ?:", Source: at));
            return true;
        }

        private Slot[] PromoteRuntimeLocals(ShaderSourceSpan at)
        {
            var locals = (functionBody ? Enumerable.Empty<Slot>() : globals.Values)
                .Concat(scopes.Skip(scopeFloors.Count == 0 ? 0 : scopeFloors.Peek()).SelectMany(scope => scope.Values))
                .Where(slot => slot.Mutable && slot.Load is null).Distinct().ToArray();
            foreach (var slot in locals) Promote(slot, at);
            return locals;
        }

        private static void RestoreRuntimeLocals(Slot[] locals)
        {
            foreach (var slot in locals)
            {
                var result = slot.Value;
                slot.Load = null;
                slot.Store = null;
                slot.Value = result;
            }
        }

        private Flow ExecuteRuntimeLoop(Statement statement, Mask mask, int fixedCount = 0)
        {
            if (post && !functionBody && !preparedRuntimePostInputs)
            {
                foreach (string name in unit.DerivedPostInputs)
                    if (globals.TryGetValue(name, out var input)) _ = input.Value;
                preparedRuntimePostInputs = true;
            }
            var at = statement.Span;
            var frame = frames.Peek();
            var locals = PromoteRuntimeLocals(at);
            var returned = ContainsReturn(statement) ? new RuntimeReturn(
                Local(new("bool", math.Boolean(false, at)), at), frame.Result is { } initial ? Local(initial, at) : null) : null;
            if (mask.Constant != true) Control("if", at, Boolean(mask, at));
            runtimeConstructionDepth++;
            try { RuntimeStatement(statement, default, returned, fixedCount); }
            finally { runtimeConstructionDepth--; }
            if (mask.Constant != true) Control("end-if", at);
            RestoreRuntimeLocals(locals);
            if (returned is null) return new(mask, False, False, False);
            if (returned.Result is { } value) frame.Result = value.Read();
            var flag = Condition(returned.Flag.Read(), at);
            return new(And(mask, Not(flag, at), at), False, False, flag);
        }

        private void RuntimeStatement(Statement statement, ShaderGlslArithmetic.Value enclosingLoop, RuntimeReturn? returned, int fixedCount = 0)
        {
            var at = statement.Span;
            current = at;
            void Scoped(Statement child, ShaderGlslArithmetic.Value marker)
            {
                Push();
                try { RuntimeStatement(child, marker, returned); }
                finally { Pop(); }
            }
            switch (statement)
            {
                case Block block:
                    Push();
                    try { RuntimeSequence(block.Statements, 0); }
                    finally { Pop(); }
                    break;
                case Sequence sequence:
                    RuntimeSequence(sequence.Statements, 0);
                    break;
                case If branch:
                    Control("if", at, Boolean(Condition(Evaluate(branch.Condition, True), branch.Condition.Span), at));
                    Scoped(branch.Yes, enclosingLoop);
                    if (branch.No is { } other)
                    {
                        Control("else", other.Span);
                        Scoped(other, enclosingLoop);
                    }
                    Control("end-if", at);
                    diagnostics.Add(new("SHADER_GLSL_BRANCH_RUNTIME", "info", "Emits a GPU branch.", Source: at));
                    break;
                case While loop:
                    RuntimeLoop(loop.Body, loop.Condition, null, null, loop.TestAfterBody);
                    break;
                case For loop:
                    RuntimeLoop(loop.Body, loop.Condition, loop.Initial, loop.Increment, false);
                    break;
                case Jump jump:
                    if (jump.Keyword.Text is "break" or "continue")
                        Control(jump.Keyword.Text, at, enclosingLoop);
                    else
                    {
                        var frame = frames.Peek();
                        if ((jump.Value is null) != (frame.Type == "void"))
                            throw TypeError(at, "Return value does not match function type.");
                        if (jump.Value is { } result) returned!.Result!.Write(Convert(Evaluate(result, True), frame.Type, at));
                        returned!.Flag.Write(new("bool", math.Boolean(true, at)));
                        if (enclosingLoop.Node.Builder is not null) Control("break", at, enclosingLoop);
                    }
                    break;
                case Discard:
                    throw Error("SHADER_GLSL_UNSUPPORTED", at, "discard in a runtime loop is not supported.",
                        hint: "Record the discard decision in a bool and discard after the loop.");
                default:
                    _ = Execute(statement, True);
                    break;
            }

            void RuntimeSequence(Statement[] children, int first)
            {
                int guards = 0;
                for (int i = first; i < children.Length; i++)
                {
                    var child = children[i];
                    RuntimeStatement(child, enclosingLoop, returned);
                    if (i + 1 < children.Length && returned is not null && enclosingLoop.Node.Builder is null && ContainsReturn(child))
                    {
                        Control("if", child.Span, Boolean(Not(Condition(returned.Flag.Read(), child.Span), child.Span), child.Span));
                        guards++;
                    }
                }
                for (int i = 0; i < guards; i++) Control("end-if", at);
            }

            void RuntimeLoop(Statement body, Expression condition, Statement? initializer, Statement? increment, bool testAfterBody)
            {
                int limit = runtimeLoopIterationLimit;
                if (limit is < 1 or > ShaderGlslControl.MaximumIterations || runtimeLoopDepth >= ShaderGraphBuilder.MaximumConditionalDepth)
                    throw Error("SHADER_GLSL_LOOP_BOUND", at, "Runtime loop bounds exceed the GLSL invocation budget.",
                        limit.ToString(CultureInfo.InvariantCulture), "Set RuntimeLoopIterationLimit to 1–2048 and nest at most 16 runtime loops.");
                runtimeLoopDepth++;
                int first = graph.NodeCount;
                Push();
                try
                {
                    if (fixedCount == 0 && initializer is not null) _ = Execute(initializer, True);
                    var marker = graph.GlslControl(fixedCount == 0 ? "loop" : "fixed-loop", ShaderValueType.Bool, at, [], fixedCount == 0 ? limit : fixedCount);
                    void Test() => Control("test", condition.Span, marker, Boolean(Condition(Evaluate(condition, True), condition.Span), condition.Span));
                    if (fixedCount == 0 && !testAfterBody) Test();
                    Control("body", at, marker);
                    Scoped(body, marker);
                    Control("end-body", at, marker);
                    if (fixedCount == 0 && increment is not null) _ = Execute(increment, True);
                    if (testAfterBody) Test();
                    Control("end-loop", at, marker);
                }
                finally { Pop(); runtimeLoopDepth--; }
                if (returned is not null && enclosingLoop.Node.Builder is not null && ContainsReturn(body))
                {
                    Control("if", at, returned.Flag.Read().Number);
                    Control("break", at, enclosingLoop);
                    Control("end-if", at);
                }
                string reason = fixedCount == 0 ? "bounded runtime loop" : "fixed-count GPU loop";
                loopCosts.Add((at, fixedCount == 0 ? limit : fixedCount, false, reason, graph.NodeCount - first));
                diagnostics.Add(new("SHADER_GLSL_LOOP_RUNTIME", "info", fixedCount == 0
                    ? "Emits bounded runtime control flow; read engineLoopLimitReached to observe truncation."
                    : "Emits a GPU loop with a fixed trip count.", Source: at,
                    Actual: (fixedCount == 0 ? limit : fixedCount).ToString(CultureInfo.InvariantCulture)));
            }
        }
    }
}
