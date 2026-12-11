using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    private sealed partial class Lower
    {
        private readonly Dictionary<Call, HoistedFootprint> hoistedFootprints = new(ReferenceEqualityComparer.Instance);
        private sealed record HoistedFootprint(Data Coordinate, ShaderGlslArithmetic.Value Dx, ShaderGlslArithmetic.Value Dy,
            ShaderExpr<ShaderFloat> Lod = default);

        // A helper AST can be used by several calls with different inputs. Keep the prepared
        // derivatives on the invocation path so one call cannot read another call's footprint.
        private sealed class HelperFootprints
        {
            internal readonly Dictionary<Call, HelperFootprints> Calls = new(ReferenceEqualityComparer.Instance);
            internal readonly Dictionary<Call, HoistedFootprint> Derivatives = new(ReferenceEqualityComparer.Instance);
        }

        private sealed class FootprintCall(Call call, Function function, FootprintCall? parent, HelperFootprints? existing)
        {
            internal Call Call { get; } = call;
            internal Function Function { get; } = function;
            internal FootprintCall? Parent { get; } = parent;
            internal HelperFootprints? Existing { get; } = existing;
            internal readonly HashSet<string> Writes = new(StringComparer.Ordinal);
            internal int GradientSamples;
            internal HelperFootprints? Prepared;
        }

        private readonly HelperFootprints regionFootprints = new();
        private readonly HashSet<string> functionsWithGradientFootprints = new(StringComparer.Ordinal);
        private HelperFootprints? invokingFootprints;

        private HoistedFootprint? PreparedFootprint(Call call)
            => invokingFootprints?.Derivatives.GetValueOrDefault(call) ?? hoistedFootprints.GetValueOrDefault(call);

        private void ReleaseFootprints(List<Call> prepared)
        {
            foreach (var call in prepared)
            {
                hoistedFootprints.Remove(call);
                regionFootprints.Calls.Remove(call);
            }
        }

        // A footprint is shared by the quad. To move it ahead of a branch, prove that its operands
        // are visible there and remain unchanged throughout the entire region, including its loops.
        private bool TryPrepareRegion(Statement statement, out List<Call> prepared, bool beforeCutout = false)
        {
            prepared = [];
            var preparedCalls = prepared;
            if (unit.HasDiscard && !cutoutColorTail && !coverageTailRuntime)
            {
                if (!ThreeCutoutColor)
                    NoteEagerControl(statement, "discard coverage must remain available to the masked shadow shader",
                        "Use eager control in the cutout material, or move expensive shading into a separate opaque material without discard.");
                else if (statement is not If { Yes: var arm, No: null } || !IsPlainDiscard(arm))
                    NoteEagerControl(statement, "the branch precedes the last discard in the color pass and may affect cutout coverage",
                        "Move shading that does not affect coverage after the last discard.");
                return false;
            }
            var writes = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var sites = new List<(Call Call, ShaderSampled2D? Resource, bool Unconditional)>();
            var derivedInputs = new HashSet<string>(StringComparer.Ordinal);
            string? fallback = null;
            ShaderSourceSpan? fallbackSource = null;
            bool independent = true;
            bool unconditional = true;
            // Try the additional proof only for opaque Three fragment branches. Explicit gradients
            // keep the sampler read in the arm while allowing its derivative operand to move.
            bool prepareHelpers = functionsWithGradientFootprints.Count != 0 && !functionBody && !beforeCutout &&
                statement is If && runtimeConstructionDepth == 0 && loopDepth == 0;
            var helperSites = new List<(Call Derivative, FootprintCall Invocation)>();
            var helperPath = new HashSet<string>(StringComparer.Ordinal);
            FootprintCall? invocation = null;

            void RecordWrite(string name)
            {
                writes.Add(name);
                invocation?.Writes.Add(name);
            }

            void RejectFootprint(string reason, ShaderSourceSpan source)
            {
                if (fallback is not null) return;
                fallback = reason;
                fallbackSource = source;
            }

            void ConditionalPart(Action inspect)
            {
                bool previous = unconditional;
                unconditional = false;
                inspect();
                unconditional = previous;
            }

            void InspectSequence(Statement[] children)
            {
                bool previous = unconditional;
                foreach (var child in children)
                {
                    InspectStatement(child);
                    if (beforeCutout && ContainsReturn(child)) unconditional = false;
                }
                unconditional = previous;
            }

            static string? TargetName(Expression target) => target switch
            {
                Name name => name.Value.Text,
                Member member => TargetName(member.Target),
                Subscript subscript => TargetName(subscript.Target),
                _ => null
            };
            void Write(Expression target)
            {
                if (TargetName(target) is { } name) RecordWrite(name);
            }
            void InspectExpression(Expression expression)
            {
                switch (expression)
                {
                    case Name input when ThreeControlFlow && (vertexEntry && input.Value.Text is
                        "instanceMatrix" or "modelViewMatrix" or "normalMatrix" or "engineThreeWorldToLocal" or "engineThreeViewToWorld" ||
                        passEntry && input.Value.Text is "uv" or "vUv"):
                        derivedInputs.Add(input.Value.Text);
                        break;
                    case Unary unary:
                        if (unary.Operator.Text is "++" or "--") Write(unary.Value);
                        InspectExpression(unary.Value);
                        break;
                    case Postfix postfix:
                        Write(postfix.Value); InspectExpression(postfix.Value); break;
                    case Binary binary:
                        InspectExpression(binary.Left);
                        if (beforeCutout && binary.Operator.Text is "&&" or "||")
                            ConditionalPart(() => InspectExpression(binary.Right));
                        else InspectExpression(binary.Right);
                        break;
                    case Conditional conditional:
                        InspectExpression(conditional.Condition);
                        ConditionalPart(() => { InspectExpression(conditional.Yes); InspectExpression(conditional.No); });
                        break;
                    case Member member:
                        InspectExpression(member.Target); break;
                    case Subscript subscript:
                        InspectExpression(subscript.Target); InspectExpression(subscript.Index); break;
                    case Call call:
                        foreach (var argument in call.Arguments) InspectExpression(argument);
                        string name = call.Identifier.Text;
                        if (functions.TryGetValue(name, out var function))
                        {
                            for (int i = 0; i < Math.Min(call.Arguments.Length, function.Parameters.Length); i++)
                                if (function.Parameters[i].Qualifier.Text != "in") Write(call.Arguments[i]);
                            var caller = invocation;
                            var current = caller is null ? invokingFootprints ?? regionFootprints : caller.Existing;
                            var existing = current?.Calls.GetValueOrDefault(call);
                            bool scoped = existing is not null || prepareHelpers && functionsWithGradientFootprints.Contains(name);
                            if (scoped ? helperPath.Add(name) : visited.Add(name))
                            {
                                bool previous = independent;
                                independent = false;
                                invocation = scoped ? new(call, function, caller, existing) : null;
                                InspectStatement(function.Body);
                                invocation = caller;
                                independent = previous;
                                if (scoped) helperPath.Remove(name);
                            }
                            break;
                        }
                        if (!materialFragment || invocation?.Existing?.Derivatives.ContainsKey(call) == true ||
                            hoistedFootprints.ContainsKey(call) || preCutoutValues.ContainsKey(call)) break;
                        if (name == "textureGrad" && invocation is not null)
                            invocation.GradientSamples++;
                        if (beforeCutout && name is "textureNoTile" or "triplanarNoTile" or "aastep" or
                            "textureProj" or "textureOffset" or "textureGather")
                        {
                            RejectFootprint("a called operation needs implicit derivatives at its original position", call.Span);
                            break;
                        }
                        if (name is "dFdx" or "dFdy" or "fwidth")
                        {
                            if (prepareHelpers && !unconditional && invocation is not null && (name is "dFdx" or "dFdy") &&
                                call.Arguments is [Name])
                                helperSites.Add((call, invocation));
                            else if (call.Arguments.Length == 1) AddSite(call, null);
                            break;
                        }
                        bool implicitSample = name is "texture" or "texture2D" || ThreeControlFlow && name == "textureCube";
                        if (!implicitSample || call.Arguments.Length != 2) break;
                        if (call.Arguments[0] is not Name sampler)
                        {
                            RejectFootprint("implicit LOD uses a sampler expression inside the region", call.Span);
                            break;
                        }
                        // A helper parameter has no stable binding in the caller. Declared module
                        // samplers can still be inspected for explicitly non-mipped reads.
                        var slot = (independent ? FindLocal(sampler.Value.Text) : null) ?? globals.GetValueOrDefault(sampler.Value.Text);
                        if (slot is null)
                        {
                            RejectFootprint("implicit LOD is evaluated with a helper parameter", call.Span);
                            break;
                        }
                        if (slot.Type == "samplerCube") AddSite(call, null);
                        else if (slot.Type == "sampler2D" &&
                            slot.Value.Resource is { } resource &&
                            (resource.Binding.Kind == "texture2D" || resource.Binding.NumericTexture.MipFilter != TextureMipFilter.None ||
                             resource.Binding.ThreeSampler is { } native && native.Sampler.MinFilter != native.Sampler.MagFilter))
                            AddSite(call, resource);
                        break;
                }
            }
            void AddSite(Call call, ShaderSampled2D? resource)
            {
                if (!independent) RejectFootprint("the derivative is evaluated in a called function", call.Span);
                else sites.Add((call, resource, unconditional));
            }
            void InspectStatement(Statement child)
            {
                switch (child)
                {
                    case Block block:
                        InspectSequence(block.Statements);
                        break;
                    case Sequence sequence:
                        InspectSequence(sequence.Statements);
                        break;
                    case Variable variable:
                        RecordWrite(variable.Identifier.Text);
                        if (variable.Initial is { } initial) InspectExpression(initial);
                        break;
                    case Assignment assignment:
                        Write(assignment.Target); InspectExpression(assignment.Target); InspectExpression(assignment.Value); break;
                    case ExpressionStatement expression:
                        InspectExpression(expression.Value); break;
                    case If branch:
                        InspectExpression(branch.Condition);
                        ConditionalPart(() => { InspectStatement(branch.Yes); if (branch.No is { } other) InspectStatement(other); });
                        break;
                    case For loop:
                        ConditionalPart(() => {
                            InspectStatement(loop.Initial); InspectExpression(loop.Condition);
                            InspectStatement(loop.Increment); InspectStatement(loop.Body);
                        });
                        break;
                    case While loop:
                        ConditionalPart(() => { InspectExpression(loop.Condition); InspectStatement(loop.Body); });
                        break;
                    case Jump { Value: { } value }:
                        InspectExpression(value); break;
                }
            }
            bool Available(Expression expression) => expression switch
            {
                Literal => true,
                Name name => !writes.Contains(name.Value.Text) &&
                    (FindLocal(name.Value.Text) ?? globals.GetValueOrDefault(name.Value.Text)) is { Load: null },
                Member member => Available(member.Target),
                Unary { Operator.Text: "+" or "-" } unary => Available(unary.Value),
                Binary { Operator.Text: "+" or "-" or "*" or "/" } binary => Available(binary.Left) && Available(binary.Right),
                Call call => !functions.ContainsKey(call.Identifier.Text) &&
                    call.Identifier.Text is "float" or "vec2" or "vec3" or "vec4" && call.Arguments.All(Available),
                _ => false
            };
            static Expression Coordinate(Call call) => call.Arguments[^1];

            InspectStatement(statement);
            var helperCoordinates = new List<(Call Derivative, FootprintCall Invocation, Expression Coordinate)>();
            if (fallback is null)
                foreach (var (derivative, context) in helperSites)
                {
                    var coordinate = context.GradientSamples >= 2 ? ResolveHelperInput(Coordinate(derivative), context) : null;
                    if (coordinate is null || !Available(coordinate))
                    {
                        RejectFootprint("the derivative is evaluated in a called function", derivative.Span);
                        break;
                    }
                    helperCoordinates.Add((derivative, context, coordinate));
                }
            // Existing lit materials already use runtime sample branches. Three representative lit
            // materials changed rendered pixels when these branches moved their footprints or became
            // eager. Keep their established evaluation, including the original derivative position.
            // This is limited to branches selected by the previous compiler, not new GLSL control.
            if (!beforeCutout && !PreferRuntimeBranches && litMaterial && statement is If branch && WasRuntimeSampleBranch(branch) &&
                (sites.Count != 0 || fallback is not null))
            {
                diagnostics.Add(new("SHADER_GLSL_CONTROL_LEGACY_DERIVATIVE", "info",
                    "Preserves the existing lit-material branch and derivative position for image compatibility.",
                    Source: statement.Span));
                return true;
            }
            if (sites.FirstOrDefault(site => runtimeConstructionDepth != 0 || loopDepth != 0 ||
                !Available(Coordinate(site.Call))).Call is { } unavailable)
                RejectFootprint("the derivative operand is only available inside non-uniform control flow", unavailable.Span);
            if (fallback is not null)
            {
                if (beforeCutout)
                    diagnostics.Add(new("SHADER_GLSL_DISCARD_DEFERRED", "warning",
                        $"The color pass defers discard because {fallback}.",
                        Source: fallbackSource ?? statement.Span, Actual: fallback,
                        Hint: "Compute derivatives before discard or use textureGrad with precomputed gradients or textureLod."));
                else
                    NoteEagerControl(statement, cutoutColorTail ? $"{fallback} in the color pass" : fallback,
                        "Compute derivatives before the branch and pass the results into its arms. For texture reads, use textureGrad with precomputed gradients, or textureLod with an explicit level.");
                return false;
            }
            // Lazy Three matrix and fullscreen UV bindings emit derived nodes. Resolve those used by this
            // region in its parent scope, before the first branch can cache a derived value.
            foreach (string name in derivedInputs)
                if (globals.TryGetValue(name, out var input)) _ = input.Value;
            foreach (var (derivative, context, expression) in helperCoordinates)
            {
                var coordinate = Evaluate(expression, True);
                var footprint = derivative.Identifier.Text == "dFdx"
                    ? new HoistedFootprint(coordinate, Derivative(coordinate, true, derivative.Span), default)
                    : new HoistedFootprint(coordinate, default, Derivative(coordinate, false, derivative.Span));
                PrepareCall(context).Derivatives.Add(derivative, footprint);
            }
            foreach (var (call, resource, isUnconditional) in sites)
            {
                if (hoistedFootprints.ContainsKey(call) || preCutoutValues.ContainsKey(call)) continue;
                // Keep the hardware's implicit filtering for a straight-line image read.
                // Numerical textures already have an explicit footprint and can sample later.
                bool numericalBuffer = resource?.Binding is { Kind: "storageBuffer", ThreeSampler: null };
                if (beforeCutout && isUnconditional && !numericalBuffer)
                {
                    preCutoutValues.Add(call, Evaluate(call, True));
                    continue;
                }
                var coordinate = Evaluate(Coordinate(call), True);
                if (coordinate.Type is not ("float" or "vec2" or "vec3" or "vec4"))
                    throw TypeError(call.Span, "Derivative requires a float or a floating-point vector.", coordinate.Type);
                if (numericalBuffer)
                {
                    var uv = math.As<ShaderFloat2>(coordinate.Number, call.Span);
                    hoistedFootprints.Add(call, new(coordinate, default, default, graph.TextureFootprintLod(resource!, uv, call.Span)));
                }
                else
                    hoistedFootprints.Add(call, new(coordinate, Derivative(coordinate, true, call.Span),
                        Derivative(coordinate, false, call.Span)));
                prepared.Add(call);
            }
            return true;

            HelperFootprints PrepareCall(FootprintCall context)
            {
                if (context.Prepared is { } prior) return prior;
                var parent = context.Parent is { } caller ? PrepareCall(caller) : regionFootprints;
                var next = new HelperFootprints();
                context.Prepared = next;
                parent.Calls.Add(context.Call, next);
                if (context.Parent is null) preparedCalls.Add(context.Call);
                return next;
            }
        }

        private static Expression? ResolveHelperInput(Expression expression, FootprintCall? invocation)
        {
            if (invocation is null) return expression;
            switch (expression)
            {
                case Literal:
                    return expression;
                case Name name when !invocation.Writes.Contains(name.Value.Text):
                    var parameters = invocation.Function.Parameters;
                    for (int i = 0; i < parameters.Length && i < invocation.Call.Arguments.Length; i++)
                        if (parameters[i].Identifier.Text == name.Value.Text && parameters[i].Qualifier.Text == "in" &&
                            parameters[i].Type.Text is "float" or "vec2" or "vec3" or "vec4" &&
                            ResolveHelperInput(invocation.Call.Arguments[i], invocation.Parent) is { } argument)
                            // A scalar argument may have been converted from int on entry.
                            return parameters[i].Type.Text == "float" ? new Call(parameters[i].Type, [argument]) : argument;
                    return null;
                case Member member when ResolveHelperInput(member.Target, invocation) is { } target:
                    return member with { Target = target };
                case Unary { Operator.Text: "+" or "-" } unary when ResolveHelperInput(unary.Value, invocation) is { } value:
                    return unary with { Value = value };
                case Binary { Operator.Text: "+" or "-" or "*" or "/" } binary
                    when ResolveHelperInput(binary.Left, invocation) is { } left &&
                         ResolveHelperInput(binary.Right, invocation) is { } right:
                    return binary with { Left = left, Right = right };
                default:
                    return null;
            }
        }

        private void NoteEagerControl(Statement statement, string reason, string hint)
            => diagnostics.Add(PreferRuntimeBranches || ThreeControlFlow
                ? new("SHADER_GLSL_CONTROL_EAGER", "warning", $"GLSL evaluates both paths because {reason}.",
                    Source: statement.Span, Actual: reason, Hint: hint)
                : new("SHADER_GLSL_CONTROL_EAGER", "info", "GLSL control keeps eager evaluation.",
                    Source: statement.Span, Actual: reason));
    }
}
