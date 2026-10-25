namespace Engine.Rendering;

/// <summary>A logical sample keeps its own metadata while compatible aliases share one physical binding.</summary>
public sealed record WebGpuRenderSampleBinding(string Name, string Kind, string ResourceId, int Binding,
    int UniformOffset, int MetadataFloats, int RepresentativeSlot)
{
    public bool IsArena { get; init; }
}

/// <summary>Deterministic WebGPU placement for a common authored Pass; no compiler or device is required.</summary>
public sealed class WebGpuRenderResourceLayout
{
    public const string Abi = "webgpu-resource-layout-v1";
    public const string ArenaAbi = "webgpu-resource-layout-v2";
    public const string CubeAbi = "webgpu-resource-layout-v3";
    public const string ShadowAbi = "webgpu-resource-layout-v4";
    private readonly WebGpuRenderSampleBinding[] samples;
    private readonly string[] arenaResources;
    public WebGpuRenderSampleBinding[] Samples => samples.ToArray();
    public string[] ReadOnlyArenaResources => arenaResources.ToArray();
    public int? ReadOnlyArenaBinding { get; }
    public bool HasCube { get; }
    public bool HasShadow { get; }
    public bool HasShadowCascades { get; }
    public int ShadowUniformOffset { get; }
    public int ShadowUniformFloatCount { get; }
    public string LayoutAbi => HasShadow ? ShadowAbi : HasCube ? CubeAbi : ReadOnlyArenaBinding is null ? Abi : ArenaAbi;
    public int UniformFloatCount { get; }
    public int UniformByteSize { get; }
    public int UniqueSampleBindings { get; }
    public int StorageSampleBindings { get; }
    public int? MotionTableBinding { get; }
    public int IdentityBinding(int index)=>5+UniqueSampleBindings+(MotionTableBinding is null?0:1)+index;
    public int StorageBufferBindings => 3 + StorageSampleBindings + (MotionTableBinding is null ? 0 : 1);
    private WebGpuRenderResourceLayout(RenderAuthoringPass pass)
    {
        var program = pass.Program ?? throw new RenderContractException("WEBGPU_RESOURCE_LAYOUT_PROGRAM");
        if (pass.Kind is not ("shader" or "compute")) throw new RenderContractException("WEBGPU_RESOURCE_LAYOUT_PASS");
        HasCube = RenderCubeSampling.RequiresCube(program);
        HasShadow = RenderShadowSampling.RequiresShadow(program); HasShadowCascades = RenderShadowSampling.RequiresCascades(program);
        UniformFloatCount = program.Parameters.Where(p => p.Kind == "uniform").Sum(p => p.Type switch
        {
            ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3,
            ShaderValueType.Float4 => 4, _ => throw new RenderContractException("WEBGPU_RESOURCE_LAYOUT_UNIFORM")
        });
        bool motion = RenderMotionSampling.RequiresMotion(program);
        bool useArena = 3 + program.Resources.Where(r => IsStorage(r.Kind))
            .Select(r => (r.Kind, pass.Samples[r.Name].ResourceId)).Distinct().Count() + (motion ? 1 : 0) > 8;
        var physical = new Dictionary<(string Kind, string Resource), (int Binding, int Slot)>();
        var arenaIds = new List<string>();
        var bindings = new List<WebGpuRenderSampleBinding>();
        int slot = 0;
        foreach (var resource in program.Resources)
        {
            if (!pass.Samples.TryGetValue(resource.Name, out var sample) || sample.Kind != resource.Kind)
                throw new RenderContractException("WEBGPU_RESOURCE_LAYOUT_SAMPLE");
            bool arena = useArena && IsStorage(sample.Kind);
            var key = arena ? ("readOnlyArena", "") : (sample.Kind, sample.ResourceId);
            if (!physical.TryGetValue(key, out var placement))
            {
                placement = (5 + physical.Count, slot);
                physical.Add(key, placement);
                if (IsStorage(sample.Kind)) StorageSampleBindings++;
            }
            if (arena)
            {
                ReadOnlyArenaBinding = placement.Binding;
                if (!arenaIds.Contains(sample.ResourceId, StringComparer.Ordinal)) arenaIds.Add(sample.ResourceId);
            }
            bindings.Add(new(resource.Name, sample.Kind, sample.ResourceId, placement.Binding,
                UniformFloatCount + slot * 16, 16, placement.Slot) { IsArena = arena });
            slot++;
        }
        samples = bindings.ToArray();
        arenaResources = arenaIds.ToArray();
        UniqueSampleBindings = physical.Count;
        MotionTableBinding = motion ? 5 + physical.Count : null;
        int floats = UniformFloatCount + slot * 16 + RenderViewInputs.RequiredUniformFloatCount(program);
        ShadowUniformOffset = floats; ShadowUniformFloatCount = HasShadow ? RenderShadowSampling.ParameterBytes(program) / sizeof(float) : 0;
        floats += ShadowUniformFloatCount;
        UniformByteSize = Math.Max(16, checked((floats + 3) / 4 * 16));
        // Stay within the core WebGPU uniform binding limit. The current authoring bounds are much smaller.
        if (UniformByteSize > 65536) throw new RenderContractException("WEBGPU_RESOURCE_LAYOUT_UNIFORM_LIMIT");
    }
    private static bool IsStorage(string kind) => RenderSurfaceSampling.IsStorageSample(kind);
    public static WebGpuRenderResourceLayout Create(RenderAuthoringPass pass)
    {
        ArgumentNullException.ThrowIfNull(pass);
        return new(pass);
    }
}
