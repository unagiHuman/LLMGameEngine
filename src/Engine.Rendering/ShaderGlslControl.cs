using System.Numerics;

namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    internal ShaderGlslArithmetic.Value GlslControl(string operation, ShaderValueType type, ShaderSourceSpan source,
        ShaderGlslArithmetic.Value[] operands, params float[] values)
    {
        int[] arguments = new int[operands.Length];
        for (int index = 0; index < operands.Length; index++)
        {
            var node = operands[index].Node;
            if (!ReferenceEquals(node.Builder, this))
                throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "A GLSL control operand belongs to a different graph.", source: source);
            arguments[index] = node.NodeId;
        }
        int id = AppendNode(ShaderOperation.GlslControl, type, ShaderSemantic.None, arguments, values, operation, source);
        return new(new ShaderValue(this, id), type);
    }

    // A ternary's result type is known after lowering its first arm. Reserve the two
    // zero initializers and local before opening the branch so neither arm can escape.
    internal int ReserveGlslResult(ShaderSourceSpan source)
    {
        int scalar = AppendNode(ShaderOperation.Constant, ShaderValueType.Float, ShaderSemantic.None, [], [0], null, source);
        int vector = AppendNode(ShaderOperation.Constant, ShaderValueType.Float4, ShaderSemantic.None, [], [0, 0, 0, 0], null, source);
        return AppendNode(ShaderOperation.GlslControl, ShaderValueType.Float4, ShaderSemantic.None, [vector], [], "local", source);
    }

    internal ShaderGlslArithmetic.Value TypeGlslResult(int id, ShaderValueType type)
    {
        Mutable();
        var local = Node(id);
        var initial = Node(local.Arguments[0]);
        int width = ShaderTypes.Components(type);
        var zero = initial with { Type = type, Values = new float[width] };
        if (ShaderGlslTypedNumeric.Integer(type) && width == 1)
        {
            ChargeDeclaration(RenderDeclarationBudget.TextBytes("literal"));
            zero = zero with { Operation = ShaderOperation.GlslTypedNumeric, Name = "literal", Values = [0, 0] };
        }
        else if (ShaderGlslTypedNumeric.Extended(type) && width > 1)
        {
            ChargeDeclaration(RenderDeclarationBudget.TextBytes("construct"));
            zero = zero with { Operation = ShaderOperation.GlslTypedNumeric, Name = "construct", Values = [],
                Arguments = Enumerable.Repeat(initial.Id - 1, width).ToArray() };
            var scalar = Node(initial.Id - 1);
            if (ShaderGlslTypedNumeric.Integer(type))
            {
                ChargeDeclaration(4 + RenderDeclarationBudget.TextBytes("literal"));
                nodes[scalar.Id] = scalar with { Operation = ShaderOperation.GlslTypedNumeric,
                    Type = ShaderGlslTypedNumeric.Scalar(type), Name = "literal", Values = [0, 0] };
            }
            else nodes[scalar.Id] = scalar with { Type = ShaderValueType.Bool };
        }
        nodes[initial.Id] = zero;
        nodes[id] = local with { Type = type };
        return new(new ShaderValue(this, id), type);
    }
}

internal static class ShaderGlslControl
{
    internal const int SchemaVersion = 54;
    internal const int MaximumIterations = 2048;
    internal const int InvocationIterationLimit = 8192;
    internal const int FixedIterationLimit = 256;
    internal const int DefaultIterations = 256;
    internal const string WebGpuDiagnostic = "TARGET_WEBGPU_GLSL_RUNTIME_LOOP_UNVERIFIED";
    internal const string LimitReached = "_engineGlslLoopLimitReached";
    internal const string InvocationIterations = "_engineGlslInvocationIterations";

    internal static bool IsOperation(ShaderNode node) => node.Operation == ShaderOperation.GlslControl;
    internal static bool IsFixedLoop(ShaderNode node) => Is(node, "fixed-loop");
    private static bool IsLoop(ShaderNode node) => Is(node, "loop") || IsFixedLoop(node);
    private static bool IsValue(ShaderNode node) => !IsOperation(node) || node.Name is "get" or "exhausted";
    private static bool Is(ShaderNode node, string name) => IsOperation(node) && node.Name == name;
    private static ShaderBuildException Error(ShaderNode node, string message)
        => ShaderErrors.Fail("SHADER_GLSL_CONTROL_IR", message, node);

    internal static void ValidateNode(ShaderNode node, IReadOnlyList<ShaderNode> previous)
    {
        int count = node.Arguments.Length;
        ShaderNode At(int index) => previous[node.Arguments[index]];
        bool boolean = node.Type == ShaderValueType.Bool;
        bool Flag(int index) => At(index).Type == ShaderValueType.Bool && IsValue(At(index));
        bool valid = node.Name switch
        {
            "local" => count == 1 && IsValue(At(0)) && node.Type == At(0).Type,
            "get" => count == 1 && Is(At(0), "local") && node.Type == At(0).Type,
            "set" => count == 2 && boolean && Is(At(0), "local") && IsValue(At(1)) && At(0).Type == At(1).Type,
            "if" or "discard-coverage" => count == 1 && boolean && Flag(0),
            "test" => count == 2 && boolean && Is(At(0), "loop") && Flag(1),
            "break" or "continue" or "body" or "end-body" or "end-loop" => count == 1 && boolean && IsLoop(At(0)),
            "else" or "end-if" or "exhausted" or "loop" or "fixed-loop" => count == 0 && boolean,
            _ => false
        };
        bool validValues = IsLoop(node)
            ? node.Values is [var limit] && limit >= 1 && limit <= (IsFixedLoop(node) ? FixedIterationLimit : MaximumIterations) && limit == (int)limit
            : node.Values.Length == 0;
        if (!valid || !validValues || node.Semantic != ShaderSemantic.None)
            throw Error(node, "Invalid typed GLSL control operation or operand.");
    }

    private sealed record Scope(ShaderNode Node, string Kind, Scope? Parent);
    private sealed class Loop(ShaderNode node)
    {
        internal readonly ShaderNode Node = node;
        internal string Phase = "before-body";
        internal bool Tested;
    }

    internal static void Validate(ShaderProgram program)
    {
        var nodes = program.NodeData.ToArray();
        if (!nodes.Any(IsOperation)) return;
        var scopes = new Scope?[nodes.Length];
        var loops = new Stack<Loop>();
        int fixedIterations = 0;
        Scope? scope = null;
        void Open(ShaderNode node, string kind) => scope = new(node, kind, scope);
        void Close(ShaderNode node, string kind)
        {
            if (scope?.Kind != kind) throw Error(node, "GLSL control regions must be properly nested.");
            scope = scope.Parent;
        }
        Loop Owner(ShaderNode node)
            => loops.TryPeek(out var loop) && node.Arguments[0] == loop.Node.Id
                ? loop : throw Error(node, "GLSL loop control must reference the innermost loop.");
        foreach (var node in nodes)
        {
            scopes[node.Id] = scope;
            for (int index = 0; index < node.Arguments.Length; index++)
            {
                int argument = node.Arguments[index];
                var operand = nodes[argument];
                var owner = scopes[argument];
                if (operand.Operation is ShaderOperation.Input or ShaderOperation.Uniform) owner = null;
                if (owner is not null)
                {
                    var visible = scope;
                    while (visible is not null && visible.Node.Id != owner.Node.Id) visible = visible.Parent;
                    if (visible is null)
                    {
                        var at = operand.Source;
                        string value = at.Symbol.Length != 0 ? at.Symbol : operand.Name ?? $"node {operand.Id}";
                        throw ShaderErrors.Fail("SHADER_GLSL_CONTROL_IR",
                            $"Value '{value}' at {at.File}:{at.Line}:{at.Column} escapes its GLSL control region.",
                            node, actual: value, hint: "Declare an accumulator in the enclosing scope and assign it inside the branch or loop.");
                    }
                }
                if (!IsValue(operand) && !(IsOperation(node) && index == 0 &&
                    (Is(operand, "local") && node.Name is "get" or "set" ||
                     IsLoop(operand) && node.Name is "test" or "body" or "end-body" or "end-loop" or "break" or "continue")))
                    throw Error(node, "A GLSL control marker cannot be used as an expression.");
            }
            if (!IsOperation(node)) continue;
            switch (node.Name)
            {
                case "discard-coverage":
                    if (scope is not null || program.Stage != ShaderStage.Fragment ||
                        !MaterialShaderAuthoring.IsGlslDiscard(program) || !ThreeVertexInputs.IsThreeProgram(program))
                        throw Error(node, "Early cutout requires the outer scope of a Three masked fragment.");
                    break;
                case "if": Open(node, "if"); break;
                case "else": Close(node, "if"); Open(node, "else"); break;
                case "end-if":
                    if (scope?.Kind is not ("if" or "else")) throw Error(node, "Unmatched GLSL conditional end.");
                    scope = scope.Parent;
                    break;
                case "fixed-loop":
                    if (loops.Count != 0 || (fixedIterations += (int)node.Values[0]) > FixedIterationLimit)
                        throw Error(node, "Fixed GLSL loops cannot nest and must fit the static iteration budget.");
                    goto case "loop";
                case "loop":
                    if (loops.Count >= ShaderGraphBuilder.MaximumConditionalDepth)
                        throw Error(node, "GLSL nested loop budget is exceeded.");
                    loops.Push(new(node)); Open(node, "loop"); break;
                case "test":
                    var test = Owner(node);
                    if (IsFixedLoop(test.Node) || test.Tested || scope?.Node != test.Node || test.Phase == "body") throw Error(node, "Invalid position for a GLSL loop condition.");
                    test.Tested = true; break;
                case "body":
                    var body = Owner(node);
                    if (body.Phase != "before-body" || scope?.Node != body.Node) throw Error(node, "Invalid GLSL loop body opening.");
                    body.Phase = "body"; Open(node, "body"); break;
                case "end-body":
                    var end = Owner(node);
                    if (end.Phase != "body") throw Error(node, "Invalid GLSL loop body ending.");
                    Close(node, "body"); end.Phase = "after-body"; break;
                case "continue" or "break":
                    var owner = Owner(node);
                    if (IsFixedLoop(owner.Node)) throw Error(node, "GLSL fixed loops cannot contain a loop jump.");
                    if (owner.Phase != "body") throw Error(node, "GLSL loop jump must be in the loop body.");
                    break;
                case "end-loop":
                    var loop = Owner(node);
                    if ((!IsFixedLoop(loop.Node) && !loop.Tested) || loop.Phase != "after-body") throw Error(node, "Incomplete GLSL loop.");
                    Close(node, "loop"); loops.Pop(); break;
            }
        }
        if (scope is not null) throw Error(scope.Node, "Unclosed GLSL control region.");
        void Root(int id, string output)
        {
            // Input and uniform nodes are declared before the regions in generated shader code.
            var node = nodes[id];
            if (node.Operation is ShaderOperation.Input or ShaderOperation.Uniform) return;
            if (scopes[id] is not null || !IsValue(node))
            {
                var at = scopes[id]?.Node.Source ?? node.Source;
                throw ShaderErrors.Fail("SHADER_GLSL_CONTROL_IR",
                    $"Output '{output}' references an internal control value (node {id}, region at {at.File}:{at.Line}:{at.Column}).",
                    node, actual: output, hint: "Declare the output's accumulator before the branch or loop and assign it inside the region.");
            }
        }
        Root(program.OutputNodeId, program.Stage == ShaderStage.Vertex ? "transformed" : "gl_FragColor");
        if (program.VertexNormalNodeId is { } normal) Root(normal, "objectNormal");
        foreach (var varying in program.GlslVaryingData) if (varying.NodeId is { } id) Root(id, varying.Name);
        if (program.ComputePairOutputs is { } pair) foreach (var output in pair.Ordered()) Root(output.NodeId, output.Name);
        if (program.SurfaceOutputs is { } surface)
        {
            Root(surface.BaseColor, "baseColor"); Root(surface.Metallic, "metallic"); Root(surface.Roughness, "roughness");
            Root(surface.Emission, "emission"); Root(surface.Normal, "surfaceNormal");
            if (surface.LightingRadiance is { } light) Root(light, "lightingRadiance");
            if (surface.FragmentDepth is { } depth) Root(depth, "gl_FragDepth");
            if (surface.Temporal is { } temporal)
            { Root(temporal.PreviousWorldPosition, "previousWorldPosition"); Root(temporal.Valid, "temporalValid");
                Root(temporal.Identity, "temporalIdentity"); Root(temporal.Reactive, "temporalReactive"); }
        }
    }

    internal static void Emit(ShaderNode node, List<string> lines, ReadOnlySpan<ShaderNode> nodes)
    {
        string Arg(int index) => "_engineN" + node.Arguments[index];
        string FromLoop(string prefix) => prefix + node.Arguments[0];
        bool fixedBody = node.Name is "body" or "end-body" && IsFixedLoop(nodes[node.Arguments[0]]);
        string text = node.Name switch
        {
            "local" or "get" => $"{ShaderTypes.Slang(node.Type)} _engineN{node.Id} = {Arg(0)};",
            "set" => $"{Arg(0)} = {Arg(1)};",
            "if" => $"[branch] if ({Arg(0)}) {{",
            "else" => "} else {",
            "end-if" or "end-loop" => "}",
            "loop" => $"[loop] for (uint _engineLoopI{node.Id} = 0u, _engineLoopLimit{node.Id} = {(int)node.Values[0]}u; ; ++_engineLoopI{node.Id}) {{",
            "fixed-loop" => $"[loop] for (uint _engineLoopI{node.Id} = 0u; _engineLoopI{node.Id} < {(int)node.Values[0]}u; ++_engineLoopI{node.Id}) {{",
            "test" => $"if (!{Arg(1)}) break;",
            "body" when fixedBody => "{",
            "end-body" when fixedBody => "}",
            "body" => $"if ({FromLoop("_engineLoopI")} >= {FromLoop("_engineLoopLimit")} || {InvocationIterations} >= {InvocationIterationLimit}u) {{ {LimitReached} = true; break; }} ++{InvocationIterations};",
            "end-body" => $"}} while (false); if ({FromLoop("_engineLoopExit")}) break;",
            "continue" => "break;",
            "break" => $"{FromLoop("_engineLoopExit")} = true; break;",
            "exhausted" => $"bool _engineN{node.Id} = {LimitReached};",
            _ => throw Error(node, "Unknown GLSL control emission.")
        };
        lines.Add("    " + text);
        if (node.Name == "body" && !fixedBody) lines.Add($"    bool {FromLoop("_engineLoopExit")} = false; do {{");
    }

    internal sealed class Invocation
    {
        internal int Iterations;
        internal bool LimitReached;
    }

    internal sealed class Interpreter(ShaderNode[] nodes, Vector4[] values, Invocation invocation)
    {
        private readonly (int[] Branches, int[] Loops, int[] Bodies) destinations = Destinations(nodes);
        private readonly int[] iterations = new int[nodes.Length];

        private static (int[], int[], int[]) Destinations(ShaderNode[] nodes)
        {
            int[] branches = new int[nodes.Length], loops = new int[nodes.Length], bodies = new int[nodes.Length];
            var conditions = new Stack<int>();
            foreach (var node in nodes.Where(IsOperation))
                switch (node.Name)
                {
                    case "if": conditions.Push(node.Id); break;
                    case "else": branches[conditions.Pop()] = node.Id; conditions.Push(node.Id); break;
                    case "end-if": branches[conditions.Pop()] = node.Id; break;
                    case "end-body": bodies[node.Arguments[0]] = node.Id; break;
                    case "end-loop": loops[node.Arguments[0]] = node.Id; break;
                }
            return (branches, loops, bodies);
        }

        internal bool Step(ref int index)
        {
            var node = nodes[index];
            if (!IsOperation(node)) return false;
            int first = node.Arguments.Length == 0 ? -1 : node.Arguments[0];
            switch (node.Name)
            {
                case "local" or "get": values[index] = values[first]; break;
                case "set": values[first] = values[node.Arguments[1]]; break;
                case "if": if (values[first].X == 0) index = destinations.Branches[index]; break;
                case "else": index = destinations.Branches[index]; break;
                case "loop" or "fixed-loop": iterations[index] = 0; break;
                case "test": if (values[node.Arguments[1]].X == 0) index = destinations.Loops[first]; break;
                case "body":
                    if (IsFixedLoop(nodes[first]))
                    {
                        if (iterations[first]++ >= nodes[first].Values[0]) index = destinations.Loops[first];
                    }
                    else if (iterations[first] >= nodes[first].Values[0] || invocation.Iterations >= InvocationIterationLimit)
                    { invocation.LimitReached = true; index = destinations.Loops[first]; }
                    else { iterations[first]++; invocation.Iterations++; }
                    break;
                case "continue": index = destinations.Bodies[first]; break;
                case "break": index = destinations.Loops[first]; break;
                case "end-loop": index = first; break;
                case "exhausted": values[index] = new(invocation.LimitReached ? 1 : 0, 0, 0, 0); break;
            }
            return true;
        }
    }
}
