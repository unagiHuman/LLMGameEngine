using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Build-host input. Uniform values belong to the runtime and do not enter this request.</summary>
public sealed record WebGpuShaderRequest(string Source, string EntryPoint, ShaderStage Stage)
{
    public string SourceName { get; init; } = "shader.slang";
    public string BindingAbi { get; init; } = "engine-webgpu-wgsl-v1";
    public string Profile { get; init; } = "webgpu-core-v1";
    public WebGpuShaderDependency[] Dependencies { get; init; } = [];
    public int PushUniformGroup { get; init; }
    public int PushUniformBinding { get; init; } = 31;
    public WebGpuExactReuseProof? ZeroIntervalReuse { get; init; }
    public WebGpuImmutableSamplingProof? ImmutableSampling { get; init; }
    public WebGpuFixedFieldLodProof? FixedFieldLod { get; init; }
    public WebGpuGeometryDistanceLodProof? GeometryDistanceLod { get; init; }
    public WebGpuGeometryTopologyLodProof? GeometryTopologyLod { get; init; }
    public WebGpuGeometryTopologyReaderProof? GeometryTopologyReader { get; init; }
    // Target output policy belongs to typed program Cook, never to public game authoring.
    internal bool UnifyComputeValidationMask { get; init; }
}
public sealed record WebGpuExactReuseProof(int SchemaVersion, string Recipe, string ProofSha256, int AliasCount, int DomainCount);
public sealed record WebGpuImmutableSamplingProof(int SchemaVersion, string Recipe, string ProofSha256, int ResourceCount, int MipReadAliasCount);

public sealed record WebGpuShaderDependency(string Path, string Source);
public sealed record WebGpuShaderDependencyHash(string Path, string Sha256);
public sealed record WebGpuShaderBinding(string Name, int Group, int Binding, string Kind,
    string WgslType, int MinBindingSize);
public sealed record WebGpuShaderAttribute(string Name, int Location, string Format);
public sealed record WebGpuShaderUniformField(string Buffer, string Name, int Offset, int Size);
public sealed record WebGpuShaderLimits(int BindGroups, int StorageBuffersPerStage,
    int UniformBuffersPerStage, int SampledTexturesPerStage, int SamplersPerStage,
    int VertexAttributes, int WorkgroupX, int WorkgroupY, int WorkgroupZ);

/// <summary>Owned target artifact. ABI inspection is separate from browser WGSL validation.</summary>
public sealed record WebGpuShaderManifest(int SchemaVersion, string Target, string Profile,
    string BindingAbi, string CacheKey, string CompilerSha256, string ToolchainSha256,
    string SourceSha256, string LoweredSourceSha256, string EntryPoint, string Stage,
    string WgslSha256, string ReflectionSha256, WebGpuShaderDependencyHash[] Dependencies,
    WebGpuShaderBinding[] Bindings, WebGpuShaderAttribute[] VertexAttributes,
    WebGpuShaderAttribute[] FragmentOutputs, WebGpuShaderUniformField[] UniformFields,
    WebGpuShaderLimits RequiredLimits, string Validation)
{
    public ShaderSourceMapEntry[] SourceMap { get; init; } = [];
    public string OutputRecipe { get; init; } = "";
    public string SlangWgslSha256 { get; init; } = "";
    public string CompilerBackend { get; init; } = "";
    public string CompilerOptions { get; init; } = "";
    public string NativeBridgeSha256 { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WebGpuExactReuseProof? ZeroIntervalReuse { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WebGpuImmutableSamplingProof? ImmutableSampling { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WebGpuFixedFieldLodProof? FixedFieldLod { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WebGpuGeometryDistanceLodProof? GeometryDistanceLod { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WebGpuGeometryTopologyLodProof? GeometryTopologyLod { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WebGpuGeometryTopologyReaderProof? GeometryTopologyReader { get; init; }
}

public sealed record WebGpuShaderTelemetry(bool CacheHit, int CompileInvocations,
    int ProcessStarts, double CompileMilliseconds, double TotalMilliseconds)
{
    public int FrontendLoads { get; init; }
    public int LinkInvocations { get; init; }
    public int TargetEmissions { get; init; }
    public int RetainedModules { get; init; }
    public int GlobalRecycles { get; init; }
}
public sealed record WebGpuShaderResult(string Wgsl, string SlangReflectionJson,
    WebGpuShaderManifest Manifest, WebGpuShaderTelemetry Telemetry);
public sealed record WebGpuShaderCliReceipt(string WgslPath, string ReflectionPath,
    string ManifestPath, string CacheKey, WebGpuShaderTelemetry Telemetry);
internal sealed record WebGpuShaderCacheReceipt(int SchemaVersion, string CacheKey,
    string Generation, string ManifestSha256);

public sealed class WebGpuShaderCookException(string code, string message) : Exception(code + ": " + message)
{
    public string Code { get; } = code;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(WebGpuShaderManifest))]
[JsonSerializable(typeof(WebGpuShaderCacheReceipt))]
[JsonSerializable(typeof(WebGpuShaderCliReceipt))]
[JsonSerializable(typeof(WebGpuShaderVerificationReceipt))]
[JsonSerializable(typeof(WebGpuScreenTileProof))]
[JsonSerializable(typeof(WebGpuFixedFieldLodProof))]
[JsonSerializable(typeof(WebGpuGeometryDistanceLodProof))]
[JsonSerializable(typeof(WebGpuGeometryTopologyLodProof))]
[JsonSerializable(typeof(WebGpuGeometryTopologyReaderProof))]
[JsonSerializable(typeof(ShaderSourceMapEntry[]))]
internal partial class WebGpuShaderJson : JsonSerializerContext;
