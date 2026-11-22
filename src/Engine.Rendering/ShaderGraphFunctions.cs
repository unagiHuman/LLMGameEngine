namespace Engine.Rendering;

/// <summary>A reusable typed graph body. Inputs are in parameters; node IDs are local to this body.</summary>
public sealed class ShaderGraphFunction
{
    private readonly ShaderNode[] nodes;
    private readonly ShaderNativeParameter[] parameters;
    public string Name { get; }
    public ShaderValueType ReturnType { get; }
    public ShaderSemantic ReturnSemantic { get; }
    public int OutputNodeId { get; }
    public ShaderNativeParameter[] Parameters => [.. parameters];
    public ShaderNodeInspection[] Nodes => nodes.Select(n => new ShaderNodeInspection(n.Id, n.Operation.ToString(), n.Type, n.Semantic, [.. n.Arguments], [.. n.Values], n.Name, n.Source)).ToArray();
    internal ReadOnlySpan<ShaderNode> NodeData => nodes;
    internal ShaderGraphFunction(string name, ShaderValueType returnType, ShaderSemantic returnSemantic, ShaderNativeParameter[] parameters, ShaderNode[] nodes, int output)
    {
        Name = name; ReturnType = returnType; ReturnSemantic = returnSemantic;
        this.parameters = [.. parameters];
        this.nodes = nodes.Select(n => n with { Arguments = [.. n.Arguments], Values = [.. n.Values] }).ToArray();
        OutputNodeId = output;
    }
    internal bool IsGlslNoiseLibrary => Name.StartsWith(ShaderGlslLibrary.GraphFunctionPrefix, StringComparison.Ordinal);

    internal bool UsesGlslFragmentDerivatives
        => nodes.Any(ShaderProgram.IsGlslFragmentOperation);

    internal ShaderGraphFunction Copy() => new(Name, ReturnType, ReturnSemantic, parameters, nodes, OutputNodeId);
    // Reuse the existing lexical scope validators/interpreter on this local node namespace.
    internal ShaderProgram ScopeProgram() => new("graphScope", OutputNodeId, nodes, [], ShaderStage.Compute);
}

public sealed partial class ShaderGraphBuilder
{
    private readonly Dictionary<string, ShaderGraphFunction> graphFunctions = new(StringComparer.Ordinal);
    internal bool HasShaderSymbol(string name) => symbols.Contains(name);
    internal bool HasGraphFunction(string name) => graphFunctions.ContainsKey(name);

    /// <summary>Freeze this builder as a resource-free function, using its input nodes as ordered in parameters.</summary>
    public ShaderGraphFunction BuildFunction<T>(string name, ShaderExpr<T> output) where T : struct
    {
        Mutable(); RequireClosedConditionalConstruction(); RequireClosedFoldConstruction(); Identifier(name);
        var result = Own(output);
        if (resources.Count != 0 || nodes.Any(n => n.Operation == ShaderOperation.Uniform))
            throw ShaderErrors.Fail("SHADER_GRAPH_FUNCTION_RESOURCE", "Graph functions must have only explicit in parameters and no resources.");
        var parameters = nodes.Where(n => n.Operation == ShaderOperation.Input)
            .Select(n => new ShaderNativeParameter(n.Name!, n.Type, n.Semantic)).ToArray();
        var function = new ShaderGraphFunction(name, result.Type, result.Semantic, parameters, nodes.ToArray(), result.Id);
        ShaderValidation.GraphFunction(function, graphFunctions, functions);
        frozen = true;
        return function;
    }

    /// <summary>Register a graph function once; register its dependencies first.</summary>
    public void RegisterGraphFunction(ShaderGraphFunction function)
    {
        Mutable(); ArgumentNullException.ThrowIfNull(function); Identifier(function.Name);
        if (symbols.Contains(function.Name)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Shader symbols must be unique.", actual: function.Name);
        ShaderValidation.GraphFunction(function, graphFunctions, functions);
        long nodeCount = (long)NodeCount + function.NodeData.Length;
        if (Capacity != ShaderCapacity.DeviceBudget && nodeCount > MaximumNodes)
            throw ShaderErrors.Fail("SHADER_NODE_BOUNDS", "Function bodies and call sites share the node limit.", expected:MaximumNodes.ToString(System.Globalization.CultureInfo.InvariantCulture), actual:MaximumNodes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var n in function.NodeData) ChargeDeclaration(checked(128L + n.Arguments.Length * 4L + n.Values.Length * 4L + RenderDeclarationBudget.TextBytes(n.Name) + RenderDeclarationBudget.TextBytes(n.Source.File)));
        graphFunctions.Add(function.Name, function.Copy()); symbols.Add(function.Name);
    }

    public ShaderExpr<T> CallGraph<T>(string name, ShaderSourceSpan? source = null, params ShaderValue[] arguments) where T : struct
    {
        if (!graphFunctions.TryGetValue(name, out var function)) throw ShaderErrors.Fail("SHADER_GRAPH_FUNCTION_UNDEFINED", "Graph function is not registered.", actual: name);
        var parameters = function.Parameters;
        if (function.ReturnType != ShaderTypes.Type<T>() || arguments is null || parameters.Length != arguments.Length)
            throw ShaderErrors.Fail("SHADER_GRAPH_FUNCTION_SIGNATURE", "The return type or argument count does not match.");
        var ids = new int[arguments.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            if (!ReferenceEquals(arguments[i].Builder, this)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Expressions belong to different graphs.");
            var node = Node(arguments[i].NodeId); RequireConditionalReference(node); RequireFoldReference(node);
            if (node.Type != parameters[i].Type || node.Semantic != parameters[i].Semantic)
                throw ShaderErrors.Fail("SHADER_GRAPH_FUNCTION_SIGNATURE", "Argument type or semantic does not match.", node);
            ids[i] = node.Id;
        }
        return Append<T>(ShaderOperation.Call, function.ReturnSemantic, ids, [], name, source ?? new("<graph-call>", Symbol: name));
    }
}
