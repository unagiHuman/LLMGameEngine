using System.Runtime.CompilerServices;

namespace Engine.Rendering;

/// <summary>A named GPU value port. Coordinate and color meaning is part of its exact contract.</summary>
public sealed record ShaderComponentPort(string Name, ShaderValueType Type, ShaderSemantic Semantic = ShaderSemantic.None)
{
    public static ShaderComponentPort Value<T>(string name, ShaderSemantic semantic = ShaderSemantic.None) where T : struct
        => new(name, ShaderTypes.Type<T>(), semantic);
}

/// <summary>A sampled-resource requirement, separate from numeric expression ports.</summary>
public sealed record ShaderComponentResourcePort(string Name, string Kind, ShaderValueType Type, ShaderSemantic Semantic);

/// <summary>Owned C# composition contract. It describes development-time ports, not a separate Shader language or GPU ABI.</summary>
public sealed class ShaderComponentContract
{
    private readonly ShaderComponentPort[] inputs, outputs;
    private readonly ShaderComponentResourcePort[] resources;
    private readonly ShaderStage[] stages;
    public string Id { get; }
    public ShaderComponentPort[] Inputs => [.. inputs];
    public ShaderComponentPort[] Outputs => [.. outputs];
    public ShaderComponentResourcePort[] Resources => [.. resources];
    public ShaderStage[] Stages => [.. stages];
    public ShaderComponentContract(string id, ShaderComponentPort[] inputs, ShaderComponentPort[] outputs,
        ShaderComponentResourcePort[]? resources = null, ShaderStage[]? stages = null)
    {
        if (!ShaderTypes.Identifier(id)) throw ShaderErrors.Fail("SHADER_COMPONENT_ID", "Use a bounded Shader identifier for the component ID.", actual: id);
        ArgumentNullException.ThrowIfNull(inputs); ArgumentNullException.ThrowIfNull(outputs);
        this.inputs = [.. inputs]; this.outputs = [.. outputs]; this.resources = resources is null ? [] : [.. resources];
        this.stages = stages is null ? [ShaderStage.Compute, ShaderStage.Vertex, ShaderStage.Fragment] : [.. stages]; Id = id;
        ValidatePorts(this.inputs, false); ValidatePorts(this.outputs, true);
        if (this.resources.Length > ShaderGraphBuilder.MaximumResources || this.resources.Any(p => p is null
            || !ShaderTypes.Identifier(p.Name) || string.IsNullOrWhiteSpace(p.Kind) || p.Kind.Length > 64
            || !Enum.IsDefined(p.Type) || !Enum.IsDefined(p.Semantic))
            || this.resources.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != this.resources.Length
            || this.resources.Any(p => this.inputs.Any(v => v.Name == p.Name)))
            throw ShaderErrors.Fail("SHADER_COMPONENT_RESOURCES", "Resource ports must be unique bounded names with explicit kinds and types.");
        if (this.stages.Length is < 1 or > 3 || this.stages.Any(s => !Enum.IsDefined(s))
            || this.stages.Distinct().Count() != this.stages.Length)
            throw ShaderErrors.Fail("SHADER_COMPONENT_STAGES", "Declare one through three distinct supported Shader stages.");
    }
    private static void ValidatePorts(ShaderComponentPort[] ports, bool output)
    {
        if (ports.Length > ShaderGraphBuilder.MaximumParameters || output && ports.Length == 0
            || ports.Any(p => p is null || !ShaderTypes.Identifier(p.Name) || !Enum.IsDefined(p.Type) || !Enum.IsDefined(p.Semantic))
            || ports.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != ports.Length)
            throw ShaderErrors.Fail("SHADER_COMPONENT_PORTS", "Declare unique typed ports, at most 64; an output is required.");
    }
}

/// <summary>Typed values are erased only at the component's validated named boundary.</summary>
public readonly record struct ShaderComponentValue(string Name, ShaderValue Value)
{
    public static ShaderComponentValue From<T>(string name, ShaderExpr<T> value) where T : struct => new(name, ShaderValue.From(value));
}

/// <summary>A real owned sampled handle; a kind string alone cannot satisfy a resource port.</summary>
public sealed class ShaderComponentResource
{
    public string Name { get; }
    internal ShaderGraphBuilder Owner { get; }
    internal ShaderResourceBinding Binding { get; }
    private ShaderComponentResource(string name, ShaderGraphBuilder owner, ShaderResourceBinding binding)
    { Name = name; Owner = owner; Binding = binding; }
    public static ShaderComponentResource From(string name, ShaderSampled2D resource)
    { ArgumentNullException.ThrowIfNull(resource); return new(name, resource.Owner, resource.Binding); }
    public static ShaderComponentResource From(string name, ShaderSampledCube resource)
    { ArgumentNullException.ThrowIfNull(resource); return new(name, resource.Owner, resource.Binding); }
    public static ShaderComponentResource From(string name, ShaderShadowMap2D resource)
    { ArgumentNullException.ThrowIfNull(resource); return new(name, resource.Owner, resource.Binding); }
    public static ShaderComponentResource From(string name, ShaderGBufferSurface resource)
    { ArgumentNullException.ThrowIfNull(resource); return new(name, resource.Owner, resource.Binding); }
}

/// <summary>Owned port projections for an ordinary C# input or output record. Resources are accepted only on inputs.</summary>
public sealed class ShaderComponentBindings
{
    private readonly ShaderComponentValue[] values;
    private readonly ShaderComponentResource[] resources;
    public ShaderComponentValue[] Values => [.. values];
    public ShaderComponentResource[] Resources => [.. resources];
    public ShaderComponentBindings(ShaderComponentValue[] values, ShaderComponentResource[]? resources = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length > ShaderGraphBuilder.MaximumParameters || resources is { Length: > ShaderGraphBuilder.MaximumResources })
            throw ShaderErrors.Fail("SHADER_COMPONENT_BINDING_BOUNDS", "A projection supports at most 64 value ports and eight resource ports.");
        this.values = [.. values]; this.resources = resources is null ? [] : [.. resources];
    }
}

/// <summary>Reusable standard-C# construction function. Compose once and reuse the returned expression record
/// to share actual nodes. Repeated Compose calls are independent; no hidden memoization or pruning occurs.</summary>
public sealed class ShaderComponent<TInput, TOutput>
{
    public ShaderComponentContract Contract { get; }
    private readonly Func<TInput, ShaderComponentBindings> inputs;
    private readonly Func<TOutput, ShaderComponentBindings> outputs;
    private readonly Func<ShaderGraphBuilder, TInput, TOutput> compose;
    public ShaderComponent(ShaderComponentContract contract, Func<TInput, ShaderComponentBindings> inputs,
        Func<TOutput, ShaderComponentBindings> outputs, Func<ShaderGraphBuilder, TInput, TOutput> compose)
    {
        ArgumentNullException.ThrowIfNull(contract); ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(outputs); ArgumentNullException.ThrowIfNull(compose);
        Contract = contract; this.inputs = inputs; this.outputs = outputs; this.compose = compose;
    }
    public TOutput Compose(ShaderGraphBuilder graph, TInput input,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ComposeComponent(Contract, inputs(input), () => compose(graph, input), outputs,
            new(string.IsNullOrEmpty(file) ? "<constructed>" : file.Replace('\\', '/'), line));
    }
}

/// <summary>Structural authoring cost. Counts are declarations, not execution counts or measured GPU time.
/// Unreachable nodes remain authored and keep their existing eager validation behavior.</summary>
public sealed record ShaderExpressionCost(int AuthoredNodes, int OutputDependencyNodes, int UnreachableNodes,
    int NativeCalls, int SampleCalls, int DeclaredParameters, int DeclaredNativeFunctions, int DeclaredResources);
public sealed record ShaderComponentInspection(int Invocation, string ComponentId, int FirstNodeId, int AuthoredNodes,
    int OutputDependencyNodes, int UnreachableNodes, int SharedInputNodes, int NativeCalls, int SampleCalls,
    string[] Resources, string[] NativeFunctions, int[] OutputNodeIds, ShaderStage[] Stages);

/// <summary>Development-only actual port wiring. No expression owner or author callback is retained.</summary>
public sealed record ShaderComponentValueInspection(string Name, ShaderValueType Type, ShaderSemantic Semantic,
    int NodeId, ShaderSourceSpan Source);
public sealed record ShaderComponentResourceInspection(string PortName, string ResourceName, string Kind,
    ShaderValueType Type, ShaderSemantic Semantic);
public sealed record ShaderComponentDeclaration(ShaderComponentInspection Structure, ShaderSourceSpan Source,
    ShaderComponentValueInspection[] Inputs, ShaderComponentValueInspection[] Outputs,
    ShaderComponentResourceInspection[] ResourcePorts);

public static partial class ShaderAuthoringInspection
{
    /// <summary>Return isolated development metadata captured at Build. Cold IR has no component receipts;
    /// consult program.HasComponentAuthoringMetadata to distinguish that from a fresh graph with no components.</summary>
    public static ShaderComponentDeclaration[] InspectComponents(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return program.ComponentDeclarations.Select(Copy).ToArray();
    }
    internal static ShaderComponentDeclaration Copy(ShaderComponentDeclaration declaration)
        => declaration with { Inputs = [.. declaration.Inputs], Outputs = [.. declaration.Outputs],
            ResourcePorts = [.. declaration.ResourcePorts], Structure = declaration.Structure with {
                Resources = [.. declaration.Structure.Resources], NativeFunctions = [.. declaration.Structure.NativeFunctions],
                OutputNodeIds = [.. declaration.Structure.OutputNodeIds], Stages = [.. declaration.Structure.Stages] } };
    /// <summary>Inspect all roots (including every Surface or ComputePair output); this never rewrites the program.</summary>
    public static ShaderExpressionCost InspectCost(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        var nodes = program.NodeData.ToArray(); var roots = new List<int> { program.OutputNodeId };
        if(program.VertexNormalNodeId is {} normal)roots.Add(normal);
        if(program.HasGlslVertex)
            foreach(var varying in program.GlslVaryingData)
                if(varying.NodeId is {} id)roots.Add(id);
        if (program.SurfaceOutputs is { } s)
        {
            roots.AddRange([s.BaseColor, s.Metallic, s.Roughness, s.Emission, s.Normal]);
            if (s.LightingRadiance is { } l) roots.Add(l);
            if (s.ThreePbrFactors is { } factors) roots.Add(factors);
            if (s.Temporal is { } t) roots.AddRange([t.PreviousWorldPosition, t.Valid, t.Identity, t.Reactive]);
        }
        if (program.ComputePairOutputs is { } p) roots.AddRange(p.Ordered().Select(output => output.NodeId));
        var reachable = Dependencies(nodes, roots);
        int reachableCount = reachable.Count;
        var functions = program.GraphFunctionData.ToDictionary(f => f.Name, StringComparer.Ordinal);
        var pendingFunctions = new Stack<string>(reachable.Select(i => nodes[i]).Where(n => n.Operation == ShaderOperation.Call).Select(n => n.Name!));
        var seenFunctions = new HashSet<string>(StringComparer.Ordinal);
        while (pendingFunctions.TryPop(out string? name))
        {
            if (!seenFunctions.Add(name) || !functions.TryGetValue(name, out var function)) continue;
            var body = function.NodeData.ToArray(); var reached = Dependencies(body, [function.OutputNodeId]);
            reachableCount += reached.Count;
            foreach (int id in reached) if (body[id].Operation == ShaderOperation.Call) pendingFunctions.Push(body[id].Name!);
        }
        return new(program.TotalNodeCount, reachableCount, program.TotalNodeCount - reachableCount,
            nodes.Count(n => n.Operation == ShaderOperation.Native) + program.GraphFunctionData.Sum(f => f.NodeData.ToArray().Count(n => n.Operation == ShaderOperation.Native)), nodes.Count(IsSample),
            program.Parameters.Length, program.NativeData.Length, program.ResourceData.Length);
    }
    internal static HashSet<int> Dependencies(IReadOnlyList<ShaderNode> nodes, IEnumerable<int> roots)
    {
        var reached = new HashSet<int>(); var pending = new Stack<int>(roots);
        while (pending.TryPop(out int id)) if (reached.Add(id)) foreach (int input in nodes[id].Arguments) pending.Push(input);
        return reached;
    }
    internal static bool IsSample(ShaderNode node) => node.Operation is ShaderOperation.Sample2D or ShaderOperation.Sample2DWhen
        or ShaderOperation.SampleCube or ShaderOperation.BufferExtent or ShaderOperation.SampleBufferTexel or ShaderOperation.SampleSurfaceIdentity or ShaderOperation.ShadowVisibility;
}
