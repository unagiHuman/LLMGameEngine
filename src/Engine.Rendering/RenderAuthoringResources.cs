using System.Numerics;

namespace Engine.Rendering;

[Flags]
public enum RenderAuthoringBufferUsage { StorageRead = 1, StorageWrite = 2, TransferRead = 4, TransferWrite = 8, VertexRead = 16, All = 15 }
public enum RenderAuthoringBufferFormat { R32Float = 1, Rg32Float = 2, Rgba32Float = 4 }
public enum RenderAuthoringResourceLifetime { Retained, FrameTransient }
public enum RenderAuthoringComputeUpdateMode { EveryFrame, WhenInputsChange }
public enum RenderAuthoringResourceProfile { Standard, Extended, BoundedComposition, DeviceBudget=4 }
public enum RenderAuthoringHistoryResetScope { Shared, View, PreserveAppearance }
public enum RenderAuthoringHistoryAppearanceScope { AllAppearance, TransparentLayer }

/// <summary>Fixed numerical extent or ceil(render extent / 2^RelativeLevel), with the legacy extent bounds.</summary>
public readonly record struct RenderAuthoringBufferExtent(int Width, int Height)
{
    [System.Text.Json.Serialization.JsonIgnore] internal RenderBudgetPolicy? DeviceBudget {get;init;}
    public const int MaximumRenderLevel = 11;
    public int RelativeLevel { get; init; }
    public static RenderAuthoringBufferExtent Render => new(0, 0);
    public static RenderAuthoringBufferExtent RenderLevel(int level)
    { var result = new RenderAuthoringBufferExtent(0, 0) { RelativeLevel = level }; result.Validate(); return result; }
    public (int Width, int Height) Resolve(int width, int height)
    {
        Validate(); if (Width != 0) return (Width, Height);
        if (width < 1 || height < 1) throw new RenderContractException("AUTHORING_BUFFER_RENDER_EXTENT");
        int scale = 1 << RelativeLevel;
        return (width / scale + (width % scale == 0 ? 0 : 1), height / scale + (height % scale == 0 ? 0 : 1));
    }
    internal void Validate(RenderBudgetPolicy? policy=null)
    {
        if (RelativeLevel is < 0 or > MaximumRenderLevel || RelativeLevel != 0 && (Width != 0 || Height != 0))
            throw new RenderContractException("AUTHORING_BUFFER_RELATIVE_LEVEL");
        if ((Width != 0 || Height != 0) && (Width<1||Height<1||DeviceBudget is null&&(Width>512||Height>512)))
            throw new RenderContractException("AUTHORING_BUFFER_EXTENT");
        if(DeviceBudget is not null)RenderSceneBudget.BufferBytes(Width,Height,16,DeviceBudget);
    }
}

/// <summary>A declaration owned by one builder; it does not allocate GPU storage.</summary>
public sealed class RenderAuthoringStorageBuffer
{
    internal RenderAuthoringBuilder Owner { get; }
    public string Id { get; }
    public string ResourceId => "user-buffer-" + Id;
    public RenderAuthoringBufferExtent Extent { get; }
    public RenderAuthoringBufferUsage Usage { get; }
    public RenderAuthoringResourceLifetime Lifetime { get; }
    public RenderAuthoringBufferFormat Format { get; }
    internal RenderAuthoringStorageBuffer(RenderAuthoringBuilder owner, string id, RenderAuthoringBufferExtent extent,
        RenderAuthoringBufferUsage usage, RenderAuthoringResourceLifetime lifetime, RenderAuthoringBufferFormat format)
    { Owner = owner; Id = id; Extent = extent; Usage = usage; Lifetime = lifetime; Format = format; }
}
public sealed record RenderAuthoringBufferInspection(string Id, string ResourceId, RenderAuthoringBufferExtent Extent,
    RenderAuthoringBufferUsage Usage, RenderAuthoringResourceLifetime Lifetime, RenderAuthoringBufferFormat Format);
public sealed record RenderAuthoringComputeOutputBinding(string Name, RenderAuthoringStorageBuffer Buffer);
public sealed record RenderAuthoringComputePairBinding(string FirstName, string SecondName, string SecondResource);

/// <summary>Previous completed-frame state. GPU pixels are never stored in the authored plan.</summary>
public sealed class RenderAuthoringHistory
{
    internal RenderAuthoringBuilder Owner { get; }
    public string Id { get; }
    public string ResourceId => "user-history-read-" + Id;
    public string NextResourceId => "user-history-write-" + Id;
    public ShaderSemantic ColorSpace { get; }
    public Vector4 InitialColor { get; }
    public RenderAuthoringBufferExtent Extent { get; }
    public RenderAuthoringHistoryResetScope ResetScope { get; internal set; }
    public RenderAuthoringHistoryAppearanceScope AppearanceScope { get; internal set; }
    internal RenderAuthoringHistory(RenderAuthoringBuilder owner, string id, ShaderSemantic space, Vector4 initial, RenderAuthoringBufferExtent extent)
    { Owner = owner; Id = id; ColorSpace = space; InitialColor = initial; Extent = extent; }
}
public sealed record RenderAuthoringHistoryInspection(string Id, string ResourceId, string NextResourceId, string SourceResourceId,
    ShaderSemantic ColorSpace, Vector4 InitialColor, RenderAuthoringBufferExtent Extent,
    RenderAuthoringHistoryResetScope ResetScope, RenderAuthoringHistoryAppearanceScope AppearanceScope);

public readonly record struct RenderAuthoringGeometryBounds(Vector3 Minimum, Vector3 Maximum)
{
    internal void Validate(RenderBudgetPolicy? policy=null)
    {
        if (!Finite(Minimum) || !Finite(Maximum) || Minimum.X > Maximum.X || Minimum.Y > Maximum.Y || Minimum.Z > Maximum.Z)
            throw new RenderContractException("AUTHORING_GEOMETRY_BOUNDS");
    }
    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
public sealed record RenderAuthoringWorldGrid(int Width, int Height, uint ObjectId)
{
    internal void Validate(RenderBudgetPolicy? policy=null)
    {
        if (Width<2||Height<2||ObjectId==0||policy is null&&(Width>256||Height>512||(long)Width*Height>65536
            ||6L*(Width-1)*(Height-1)>196608))
            throw new RenderContractException("AUTHORING_GEOMETRY_WORLD_GRID");
        policy?.ValidateInput(checked((long)Width*Height*32+6L*(Width-1)*(Height-1)*4));
    }
}
public sealed record RenderAuthoringGeometryInput(string MeshId, string ResourceId, RenderAuthoringGeometryBounds Bounds)
{ public RenderAuthoringWorldGrid? WorldGrid { get; init; } }

public sealed partial class RenderAuthoringSample
{
    public static RenderAuthoringSample Buffer(RenderAuthoringStorageBuffer buffer,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp)
    {
        ArgumentNullException.ThrowIfNull(buffer); Sampler(filter, address);
        return new(buffer.Owner, "storageBuffer", buffer.ResourceId, ShaderSemantic.None, filter, address);
    }
    public static RenderAuthoringSample History(RenderAuthoringHistory history,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp)
    {
        ArgumentNullException.ThrowIfNull(history); Sampler(filter, address);
        if (history.ColorSpace == ShaderSemantic.None) throw new RenderContractException("AUTHORING_HISTORY_SAMPLE_SPACE");
        return new(history.Owner, "colorBuffer", history.ResourceId, history.ColorSpace, filter, address);
    }
    public static RenderAuthoringSample NumericHistory(RenderAuthoringHistory history,
        TextureFilter filter = TextureFilter.Nearest, TextureAddress address = TextureAddress.Clamp)
    {
        ArgumentNullException.ThrowIfNull(history); Sampler(filter, address);
        if (history.ColorSpace != ShaderSemantic.None) throw new RenderContractException("AUTHORING_HISTORY_SAMPLE_SPACE");
        return new(history.Owner, "storageBuffer", history.ResourceId, ShaderSemantic.None, filter, address);
    }
    private static void Sampler(TextureFilter filter, TextureAddress address)
    { if (!Enum.IsDefined(filter) || !Enum.IsDefined(address)) throw new RenderContractException("AUTHORING_SAMPLE_SAMPLER"); }
}

public sealed partial class RenderAuthoringPass
{
    private readonly string[] historyClockUniforms = [];
    private readonly string[] numericHistoryInputUniforms = [];
    public RenderAuthoringComputeUpdateMode UpdateMode { get; } = RenderAuthoringComputeUpdateMode.EveryFrame;
    public RenderAuthoringComputePairBinding? ComputePairOutputs { get; }
    public string[] HistoryClockUniforms => historyClockUniforms.ToArray();
    public string[] NumericHistoryInputUniforms => numericHistoryInputUniforms.ToArray();
    internal RenderAuthoringPass(string id, string kind, string input, string output, ShaderProgram? program,
        IReadOnlyDictionary<string, float[]>? values, IReadOnlyDictionary<string, RenderAuthoringSample>? bindings,
        RenderAuthoringComputeUpdateMode updateMode, RenderAuthoringComputePairBinding? pair)
        : this(id, kind, input, null, output, ShaderSemantic.None, program, values, bindings)
    { UpdateMode = updateMode; ComputePairOutputs = pair; }
    private RenderAuthoringPass(RenderAuthoringPass pass, string[] clocks, string[] stateInputs)
        : this(pass.Id, pass.Kind, pass.Input, pass.AuxiliaryInput, pass.Output, pass.OutputSpace, pass.Program, pass.Uniforms, pass.Samples)
    {
        UpdateMode = pass.UpdateMode; ComputePairOutputs = pass.ComputePairOutputs;
        historyClockUniforms = clocks.ToArray(); numericHistoryInputUniforms = stateInputs.ToArray();
    }
    internal RenderAuthoringPass WithHistoryMetadata(string[] clocks, string[] inputs) => new(this, clocks, inputs);
    internal bool Writes(string resource) => Output == resource || ComputePairOutputs?.SecondResource == resource;
    internal string[] OutputResources => ComputePairOutputs is { } pair ? [Output, pair.SecondResource] : [Output];
}

public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringBufferInspection[] buffers;
    private readonly RenderAuthoringHistoryInspection[] histories;
    private readonly RenderAuthoringGeometryInput[] geometryInputs;
    private readonly string[] geometryPrepassIds;
    public RenderAuthoringResourceProfile ResourceProfile { get; }
    public long StorageBufferBudget { get; }
    public RenderBudgetPolicy BudgetPolicy {get;}
    public int JsonSchemaVersion => ResourceProfile==RenderAuthoringResourceProfile.DeviceBudget?13: passes.Any(p=>p.Samples.Values.Any(s=>s.Kind==RenderIdentitySampling.Kind)) ? 12 : histories.Any(h=>h.ColorSpace!=ShaderSemantic.None && (h.Extent!=RenderAuthoringBufferExtent.Render || buffers.Any(b=>b.ResourceId==h.SourceResourceId))) ? 12 : passes.Any(p=>p.TransparentSelection is not null) ? 11 : textures.Length!=0 || layers.Any(l=>l.Layout is not null) || gbuffer?.Layout.UsesDeformationMotion == true || ResourceProfile==RenderAuthoringResourceProfile.BoundedComposition ? 10 : cubeBindings.Length != 0 ? 9 : shadows.Length != 0 ? 8 : cubes.Length != 0 ? 7 : lightingBindings.Length != 0 ? 6 : layers.Length != 0 ? 5 : gbuffer is not null ? 4 : materialPrograms.Length != 0 || materialInputs.Length != 0 ? 3 : ResourceProfile != RenderAuthoringResourceProfile.Standard || buffers.Length != 0 || histories.Length != 0
        || geometryInputs.Length != 0 || StorageBufferBudget != RenderAuthoringBuilder.DefaultStorageBufferBudget
        || passes.Any(p => p.HistoryClockUniforms.Length != 0 || p.NumericHistoryInputUniforms.Length != 0) ? 2 : SchemaVersion;
    public RenderAuthoringBufferInspection[] InspectBuffers() => buffers.ToArray();
    public RenderAuthoringHistoryInspection[] InspectHistories() => histories.ToArray();
    public RenderAuthoringGeometryInput[] InspectGeometryInputs() => geometryInputs.ToArray();
    public string[] InspectGeometryPrepassIds() => geometryPrepassIds.ToArray();
    public bool UsesComputeGeometry => geometryInputs.Length != 0;
    public bool UsesGeometryHistory => passes.Any(p => geometryPrepassIds.Contains(p.Id, StringComparer.Ordinal)
        && p.Samples.Values.Any(s => histories.Any(h => h.ResourceId == s.ResourceId)));
}

public sealed partial class RenderAuthoringBuilder
{
    public const int MaximumExtendedPasses = 24;
    /// <summary>Includes up to 24 author passes plus separate raster-lighting producers and target effects.</summary>
    public const int MaximumCompositionPasses = 32;
    public const int MaximumBuffers = 16;
    public const int MaximumExtendedBuffers = 24;
    public const int MaximumHistories = 4;
    public const int MaximumGeometryInputs = 16;
    public const long DefaultStorageBufferBudget = 64L * 1024 * 1024;
    public const long MaximumStorageBufferBudget = 256L * 1024 * 1024;
    private readonly RenderAuthoringResourceProfile resourceProfile;
    private long storageBufferBudget = DefaultStorageBufferBudget;
    private readonly Dictionary<string, RenderAuthoringStorageBuffer> buffers = new(StringComparer.Ordinal);
    private readonly HashSet<string> bufferWriters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RenderAuthoringHistory> histories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> historySources = new(StringComparer.Ordinal);
    private readonly List<RenderAuthoringGeometryInput> geometryInputs = [];
    private int PassCapacity => resourceProfile==RenderAuthoringResourceProfile.DeviceBudget?int.MaxValue: resourceProfile == RenderAuthoringResourceProfile.BoundedComposition ? MaximumCompositionPasses : resourceProfile == RenderAuthoringResourceProfile.Extended ? MaximumExtendedPasses : MaximumPasses;
    public void StorageBudget(long bytes)
    {
        if (bytes < 1 || resourceProfile!=RenderAuthoringResourceProfile.DeviceBudget&&bytes>MaximumStorageBufferBudget) throw new RenderContractException("AUTHORING_BUFFER_BUDGET");
        storageBufferBudget = bytes;
    }
    public RenderAuthoringStorageBuffer StorageBuffer(string id, RenderAuthoringBufferExtent extent,
        RenderAuthoringBufferUsage usage = RenderAuthoringBufferUsage.All,
        RenderAuthoringResourceLifetime lifetime = RenderAuthoringResourceLifetime.Retained,
        RenderAuthoringBufferFormat format = RenderAuthoringBufferFormat.Rgba32Float)
    {
        Identifier(id); extent=extent with{DeviceBudget=resourceProfile==RenderAuthoringResourceProfile.DeviceBudget&&(extent.Width>512||extent.Height>512)?deviceBudget:null}; extent.Validate();
        if (id == "scene" || buffers.ContainsKey(id)) throw new RenderContractException("AUTHORING_BUFFER_ID");
        if (usage == 0 || (usage & ~(RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead)) != 0)
            throw new RenderContractException("AUTHORING_BUFFER_USAGE");
        if (!Enum.IsDefined(lifetime) || !Enum.IsDefined(format)) throw new RenderContractException("AUTHORING_BUFFER_LAYOUT");
        ChargeDeclaration(id); if (resourceProfile!=RenderAuthoringResourceProfile.DeviceBudget && buffers.Count >= (resourceProfile != RenderAuthoringResourceProfile.Standard ? MaximumExtendedBuffers : MaximumBuffers))
            throw new RenderContractException("AUTHORING_BUFFER_CAPACITY");
        var buffer = new RenderAuthoringStorageBuffer(this, id, extent, usage, lifetime, format); buffers.Add(id, buffer); return buffer;
    }
    public void Compute(string id, ShaderProgram program, RenderAuthoringStorageBuffer output,
        RenderAuthoringComputeUpdateMode updateMode = RenderAuthoringComputeUpdateMode.EveryFrame,
        IReadOnlyDictionary<string, float[]>? uniforms = null, IReadOnlyDictionary<string, RenderAuthoringSample>? samples = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (program.ComputePairOutputs is not null) throw new RenderContractException("AUTHORING_COMPUTE_PAIR_BINDINGS_REQUIRED");
        ComputeCore(id, program, output, updateMode, uniforms, samples, null);
    }
    public void ComputePair(string id, ShaderProgram program, RenderAuthoringComputeOutputBinding first, RenderAuthoringComputeOutputBinding second,
        RenderAuthoringComputeUpdateMode updateMode = RenderAuthoringComputeUpdateMode.EveryFrame,
        IReadOnlyDictionary<string, float[]>? uniforms = null, IReadOnlyDictionary<string, RenderAuthoringSample>? samples = null)
    {
        ArgumentNullException.ThrowIfNull(program); ArgumentNullException.ThrowIfNull(first); ArgumentNullException.ThrowIfNull(second);
        OwnBuffer(first.Buffer, RenderAuthoringBufferUsage.StorageWrite); OwnBuffer(second.Buffer, RenderAuthoringBufferUsage.StorageWrite);
        if (program.ComputePairOutputs is { Third: not null })
            throw new RenderContractException("COMMON_EXPORT_GLSL_PASS_UNSUPPORTED", "Use the Windows Vulkan composition and DevelopmentPipelinePackage for GLSL MRT.");
        if (program.ComputePairOutputs is not { } pair || first.Name != pair.First.Name || second.Name != pair.Second.Name)
            throw new RenderContractException("AUTHORING_COMPUTE_PAIR_NAMES");
        if (first.Buffer.ResourceId == second.Buffer.ResourceId) throw new RenderContractException("AUTHORING_COMPUTE_PAIR_DESTINATIONS");
        if (first.Buffer.Format != RenderAuthoringBufferFormat.Rgba32Float || second.Buffer.Format != RenderAuthoringBufferFormat.Rgba32Float)
            throw new RenderContractException("AUTHORING_COMPUTE_PAIR_FORMAT");
        if (first.Buffer.Extent != second.Buffer.Extent) throw new RenderContractException("AUTHORING_COMPUTE_PAIR_EXTENT");
        if (first.Buffer.Lifetime != second.Buffer.Lifetime) throw new RenderContractException("AUTHORING_COMPUTE_PAIR_LIFETIME");
        ComputeCore(id, program, first.Buffer, updateMode, uniforms, samples, new(first.Name, second.Name, second.Buffer.ResourceId));
    }
    private void ComputeCore(string id, ShaderProgram program, RenderAuthoringStorageBuffer output, RenderAuthoringComputeUpdateMode updateMode,
        IReadOnlyDictionary<string, float[]>? uniforms, IReadOnlyDictionary<string, RenderAuthoringSample>? samples, RenderAuthoringComputePairBinding? pair)
    {
        OwnBuffer(output, RenderAuthoringBufferUsage.StorageWrite); ComputeShaderAuthoring.Validate(program);
        if (program.Nodes[program.OutputNodeId].Type != ShaderValueType.Float4) throw new RenderContractException("AUTHORING_COMPUTE_OUTPUT_TYPE");
        if (!Enum.IsDefined(updateMode)) throw new RenderContractException("AUTHORING_COMPUTE_UPDATE_MODE");
        if (updateMode == RenderAuthoringComputeUpdateMode.WhenInputsChange && output.Lifetime != RenderAuthoringResourceLifetime.Retained)
            throw new RenderContractException("AUTHORING_COMPUTE_REUSE_RETAINED_REQUIRED");
        var (_, owned) = ComputeShaderAuthoring.FlattenUniforms(program, uniforms);
        var bindings = new Dictionary<string, RenderAuthoringSample>(StringComparer.Ordinal);
        if ((samples?.Count ?? 0) != program.Resources.Length) throw new RenderContractException("AUTHORING_SAMPLE_BINDINGS");
        foreach (var resource in program.Resources)
        {
            if (samples is null || !samples.TryGetValue(resource.Name, out var binding) || binding is null || binding.Kind != resource.Kind)
                throw new RenderContractException("AUTHORING_SAMPLE_KIND");
            if (binding.Semantic != resource.Semantic) throw new RenderContractException("AUTHORING_SAMPLE_SPACE");
            if (binding.ResourceId == output.ResourceId || binding.ResourceId == pair?.SecondResource)
                throw new RenderContractException("AUTHORING_COMPUTE_INPUT_ALIAS");
            ValidateSampleRead(binding); bindings.Add(resource.Name, binding);
        }
        if (updateMode == RenderAuthoringComputeUpdateMode.WhenInputsChange)
        {
            if (program.Parameters.Any(p => p.Kind == "input" && p.Name != "uv")) throw new RenderContractException("AUTHORING_COMPUTE_REUSE_FRAME_INPUT");
            foreach (var binding in bindings.Values)
            {
                if (RenderShadowSampling.IsShadow(binding.Kind)) throw new RenderContractException("AUTHORING_COMPUTE_REUSE_SHADOW");
                if (binding.Kind == "textureCube" && cubes.Values.Any(c => c.ResourceId == binding.ResourceId)) continue;
                var producer = buffers.Values.SingleOrDefault(b => b.ResourceId == binding.ResourceId);
                if (producer is null || producer.Lifetime != RenderAuthoringResourceLifetime.Retained
                    || !passes.Any(p => p.Writes(producer.ResourceId) && p.Kind == "compute" && p.UpdateMode == RenderAuthoringComputeUpdateMode.WhenInputsChange))
                    throw new RenderContractException("AUTHORING_COMPUTE_REUSE_FRAME_RESOURCE");
            }
        }
        AddBufferPass(id, "compute", "dummy", output, program, owned, bindings, updateMode, pair);
    }
    public void Copy(string id, RenderAuthoringStorageBuffer input, RenderAuthoringStorageBuffer output)
    {
        ReadBuffer(input, RenderAuthoringBufferUsage.TransferRead); OwnBuffer(output, RenderAuthoringBufferUsage.TransferWrite);
        if (input.ResourceId == output.ResourceId) throw new RenderContractException("AUTHORING_BUFFER_FEEDBACK");
        if (input.Extent != output.Extent) throw new RenderContractException("AUTHORING_BUFFER_COPY_EXTENT");
        if (input.Format != output.Format) throw new RenderContractException("AUTHORING_BUFFER_COPY_FORMAT");
        AddBufferPass(id, "copy", input.ResourceId, output, null, null, null, RenderAuthoringComputeUpdateMode.EveryFrame, null);
    }
    private void AddBufferPass(string id, string kind, string input, RenderAuthoringStorageBuffer output, ShaderProgram? program,
        IReadOnlyDictionary<string, float[]>? uniforms, IReadOnlyDictionary<string, RenderAuthoringSample>? samples,
        RenderAuthoringComputeUpdateMode updateMode, RenderAuthoringComputePairBinding? pair)
    {
        Identifier(id);
        if (id == "scene" || ids.Contains(id)) throw new RenderContractException("AUTHORING_PASS_ID");
        ChargeDeclaration(id,program is null?0:System.Text.Encoding.UTF8.GetByteCount(program.CanonicalJson)); if (passes.Count >= PassCapacity) throw new RenderContractException("AUTHORING_PASS_CAPACITY");
        if (bufferWriters.Contains(output.Id) || pair is not null && bufferWriters.Contains(pair.SecondResource["user-buffer-".Length..]))
            throw new RenderContractException("AUTHORING_BUFFER_WRITER_DUPLICATE");
        passes.Add(new(id, kind, input, output.ResourceId, program, uniforms, samples, updateMode, pair)); ids.Add(id); bufferWriters.Add(output.Id);
        if (pair is not null) bufferWriters.Add(pair.SecondResource["user-buffer-".Length..]);
    }
    private void OwnBuffer(RenderAuthoringStorageBuffer? buffer, RenderAuthoringBufferUsage usage)
    {
        if (buffer is null || !ReferenceEquals(buffer.Owner, this)) throw new RenderContractException("AUTHORING_BUFFER_OWNER");
        if ((buffer.Usage & usage) != usage) throw new RenderContractException("AUTHORING_BUFFER_USAGE");
    }
    private void ReadBuffer(RenderAuthoringStorageBuffer buffer, RenderAuthoringBufferUsage usage)
    { OwnBuffer(buffer, usage); if (!bufferWriters.Contains(buffer.Id)) throw new RenderContractException("AUTHORING_BUFFER_PRODUCER_REQUIRED"); }
    private void OwnHistory(RenderAuthoringHistory? history)
    { if (history is null || !ReferenceEquals(history.Owner, this)) throw new RenderContractException("AUTHORING_HISTORY_OWNER"); }
    private void ValidateSampleRead(RenderAuthoringSample sample)
    {
        if (sample.Owner is not null && !ReferenceEquals(sample.Owner, this)) throw new RenderContractException("AUTHORING_SAMPLE_OWNER");
        if (sample.ResourceId == "depth" && (sample.Kind == "depth2D" || sample.Kind==RenderIdentitySampling.Kind && gbuffer is not null) || sample.ResourceId == SceneColor.ResourceId && sample.Kind == "colorBuffer") return;
        if (sample.Kind == RenderMotionSampling.Kind && sample.ResourceId == RenderMotionSampling.ResourceId
            && sample.Semantic == ShaderSemantic.None && sample.Filter == TextureFilter.Nearest && sample.Address == TextureAddress.Clamp) return;
        if(sample.Kind=="texture2D"&&textures.Values.Any(t=>t.ResourceId==sample.ResourceId))return;
        if (gbuffer is not null && sample.Kind == "texture2D" && sample.Semantic == ShaderSemantic.None
            && sample.Filter == TextureFilter.Nearest && sample.Address == TextureAddress.Clamp
            && gbuffer.Layout.Attachments.Any(a => sample.ResourceId == "gbuffer-" + gbuffer.Id + "-" + a.Id)) return;
        if (gbuffer is not null && (sample.ResourceId == gbuffer.GuidesResourceId && sample.Kind is RenderSurfaceSampling.NormalBufferKind or RenderSurfaceSampling.RoughnessBufferKind
            || gbuffer.Layout.UsesSurfaceUv && sample.ResourceId == gbuffer.SurfaceUvResourceId && sample.Kind == RenderSurfaceSampling.SurfaceUvBufferKind)
            && sample.Filter == TextureFilter.Nearest && sample.Address == TextureAddress.Clamp) return;
        if (sample.Kind == RenderLayerSampling.DepthBufferKind && layers.Values.Any(l => l.Depth.ResourceId == sample.ResourceId)
            && sample.Semantic == ShaderSemantic.None && sample.Filter == TextureFilter.Nearest && sample.Address == TextureAddress.Clamp) return;
        if (sample.Kind == "textureCube" && cubes.Values.Any(c => c.ResourceId == sample.ResourceId) && sample.Semantic == ShaderSemantic.LinearColor
            && sample.Filter == TextureFilter.Linear && sample.Address == TextureAddress.Clamp) return;
        if (RenderShadowSampling.IsShadow(sample.Kind) && shadows.Values.Any(s => s.ResourceId == sample.ResourceId && RenderShadowSampling.KindFor(s.Definition) == sample.Kind)
            && sample.Semantic == ShaderSemantic.None && sample.Filter == TextureFilter.Nearest && sample.Address == TextureAddress.Clamp) return;
        if (histories.Values.Any(h => h.ResourceId == sample.ResourceId)) return;
        var buffer = buffers.Values.SingleOrDefault(b => b.ResourceId == sample.ResourceId);
        if (buffer is not null) { ReadBuffer(buffer, RenderAuthoringBufferUsage.StorageRead); return; }
        if (passes.Any(p => p.Output == sample.ResourceId && p.OutputSpace != ShaderSemantic.None)) return;
        throw new RenderContractException("AUTHORING_SAMPLE_PRODUCER_REQUIRED");
    }
    public RenderAuthoringHistory History(string id, ShaderSemantic space = ShaderSemantic.LinearColor, Vector4 initial = default)
    {
        if (space is not (ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor)) throw new RenderContractException("AUTHORING_HISTORY_INITIAL");
        return CreateHistory(id, space, initial, RenderAuthoringBufferExtent.Render);
    }
    /// <summary>Explicit color history extent. StoreColorHistory declares the color meaning of a retained Compute producer.</summary>
    public RenderAuthoringHistory History(string id, RenderAuthoringBufferExtent extent, ShaderSemantic space = ShaderSemantic.LinearColor, Vector4 initial = default)
    {
        if (space is not (ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor)) throw new RenderContractException("COLOR_HISTORY_SPACE");
        return CreateHistory(id, space, initial, extent);
    }
    public RenderAuthoringHistory NumericHistory(string id, Vector4 initial = default)
        => CreateHistory(id, ShaderSemantic.None, initial, RenderAuthoringBufferExtent.Render);
    public RenderAuthoringHistory NumericHistory(string id, RenderAuthoringBufferExtent extent, Vector4 initial = default)
        => CreateHistory(id, ShaderSemantic.None, initial, extent);
    private RenderAuthoringHistory CreateHistory(string id, ShaderSemantic space, Vector4 initial, RenderAuthoringBufferExtent extent)
    {
        Identifier(id); extent=extent with{DeviceBudget=resourceProfile==RenderAuthoringResourceProfile.DeviceBudget&&(extent.Width>512||extent.Height>512)?deviceBudget:null}; extent.Validate();
        if (id == "scene" || histories.ContainsKey(id)) throw new RenderContractException("AUTHORING_HISTORY_ID");
        ChargeDeclaration(id); if (resourceProfile!=RenderAuthoringResourceProfile.DeviceBudget&&histories.Count >= MaximumHistories) throw new RenderContractException("AUTHORING_HISTORY_CAPACITY");
        if (!float.IsFinite(initial.X) || !float.IsFinite(initial.Y) || !float.IsFinite(initial.Z) || !float.IsFinite(initial.W))
            throw new RenderContractException("AUTHORING_HISTORY_INITIAL");
        var history = new RenderAuthoringHistory(this, id, space, initial, extent); histories.Add(id, history); return history;
    }
    public void HistoryResetScope(RenderAuthoringHistory history, RenderAuthoringHistoryResetScope scope)
    { OwnHistory(history); if (!Enum.IsDefined(scope)) throw new RenderContractException("AUTHORING_HISTORY_RESET_SCOPE"); history.ResetScope = scope; }
    /// <summary>TransparentLayer requires transparent MRT declarations, which this common schema does not yet expose. Build rejects that scope explicitly.</summary>
    public void HistoryAppearanceScope(RenderAuthoringHistory history, RenderAuthoringHistoryAppearanceScope scope)
    {
        OwnHistory(history); if (!Enum.IsDefined(scope)) throw new RenderContractException("AUTHORING_HISTORY_APPEARANCE_SCOPE");
        if (scope == RenderAuthoringHistoryAppearanceScope.TransparentLayer && history.ResetScope != RenderAuthoringHistoryResetScope.View)
            throw new RenderContractException("AUTHORING_HISTORY_TRANSPARENT_VIEW_REQUIRED");
        history.AppearanceScope = scope;
    }
    public void StoreHistory(RenderAuthoringHistory history, RenderAuthoringColor source)
    {
        OwnHistory(history); Own(source);
        if(source.OutputEncoding==ColorOutputEncoding.DisplaySrgb)throw ColorOutputContract.DisplayMustBeFinal();
        if (history.ColorSpace != source.ColorSpace) throw new RenderContractException("AUTHORING_HISTORY_SPACE");
        if (history.Extent != RenderAuthoringBufferExtent.Render) throw new RenderContractException("AUTHORING_HISTORY_EXTENT");
        if (!historySources.TryAdd(history.Id, source.ResourceId)) throw new RenderContractException("AUTHORING_HISTORY_STORE_DUPLICATE");
    }
    public void StoreHistory(RenderAuthoringHistory history, RenderAuthoringStorageBuffer source)
    {
        OwnHistory(history);
        if (history.ColorSpace != ShaderSemantic.None) throw new RenderContractException("AUTHORING_HISTORY_SPACE");
        StoreBufferHistory(history, source);
    }
    /// <summary>Declare a retained RGBA32 Compute result as linear/sRGB color before copying it into a typed color History.</summary>
    public void StoreColorHistory(RenderAuthoringHistory history, RenderAuthoringStorageBuffer source, ShaderSemantic sourceSpace)
    {
        OwnHistory(history);
        if (sourceSpace is not (ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor) || history.ColorSpace != sourceSpace)
            throw new RenderContractException("AUTHORING_HISTORY_SPACE");
        StoreBufferHistory(history, source);
    }
    private void StoreBufferHistory(RenderAuthoringHistory history, RenderAuthoringStorageBuffer source)
    {
        OwnHistory(history); ReadBuffer(source, RenderAuthoringBufferUsage.TransferRead);
        if (source.Format != RenderAuthoringBufferFormat.Rgba32Float) throw new RenderContractException("AUTHORING_HISTORY_BUFFER_FORMAT");
        if (source.Extent != history.Extent) throw new RenderContractException("AUTHORING_HISTORY_EXTENT");
        if (source.Lifetime != RenderAuthoringResourceLifetime.Retained) throw new RenderContractException("AUTHORING_HISTORY_RETAINED_SOURCE_REQUIRED");
        if (!historySources.TryAdd(history.Id, source.ResourceId)) throw new RenderContractException("AUTHORING_HISTORY_STORE_DUPLICATE");
    }
    /// <summary>Annotate an existing pass by its common, unprefixed Id.</summary>
    public void HistoryClock(string passId, string uniformName) => HistoryMetadata(passId, uniformName, false);
    /// <summary>A numerical state input must belong to a Compute sampling numerical, Shared-reset history.</summary>
    public void NumericHistoryInput(string passId, string uniformName) => HistoryMetadata(passId, uniformName, true);
    private void HistoryMetadata(string passId, string name, bool numeric)
    {
        int index = passes.FindIndex(p => p.Id == passId);
        if (index < 0 || passes[index].Program is null || passes[index].Kind is not ("shader" or "compute"))
            throw new RenderContractException(numeric ? "AUTHORING_NUMERIC_HISTORY_INPUT_COMPUTE_REQUIRED" : "AUTHORING_HISTORY_CLOCK_PASS");
        var pass = passes[index]; var clocks = pass.HistoryClockUniforms; var inputs = pass.NumericHistoryInputUniforms;
        if (clocks.Contains(name, StringComparer.Ordinal) || inputs.Contains(name, StringComparer.Ordinal))
            throw new RenderContractException("AUTHORING_HISTORY_UNIFORM_DUPLICATE_OR_OVERLAP");
        var parameter = pass.Program!.Parameters.SingleOrDefault(p => p.Name == name);
        if (parameter is null || parameter.Kind != "uniform" || parameter.Semantic != ShaderSemantic.None
            || (numeric ? parameter.Type is not (ShaderValueType.Float or ShaderValueType.Float2 or ShaderValueType.Float3 or ShaderValueType.Float4) : parameter.Type != ShaderValueType.Float))
            throw new RenderContractException(numeric ? "AUTHORING_NUMERIC_HISTORY_INPUT_UNIFORM" : "AUTHORING_HISTORY_CLOCK_UNIFORM",
                numeric
                    ? $"Pass '{passId}': omit NumericHistoryInput(\"{passId}\", \"{name}\") or bind '{name}' as a semantic-None float or vec2/3/4 in a Compute pass sampling numeric History."
                    : $"Pass '{passId}': omit HistoryClock(\"{passId}\", \"{name}\") to keep ordinary inputs, or bind '{name}' as a separate semantic-None float. Authored History persists across value changes.");
        if (numeric)
        {
            if (pass.Kind != "compute" || pass.OutputSpace != ShaderSemantic.None) throw new RenderContractException("AUTHORING_NUMERIC_HISTORY_INPUT_COMPUTE_REQUIRED");
            if (!pass.Samples.Values.Any(s => histories.Values.Any(h => h.ResourceId == s.ResourceId && h.ColorSpace == ShaderSemantic.None)))
                throw new RenderContractException("AUTHORING_NUMERIC_HISTORY_INPUT_SAMPLE_REQUIRED");
            if (inputs.Length >= 64) throw new RenderContractException("AUTHORING_HISTORY_UNIFORM_CAPACITY");
            inputs = inputs.Append(name).Order(StringComparer.Ordinal).ToArray();
        }
        else
        {
            if (clocks.Length >= 64) throw new RenderContractException("AUTHORING_HISTORY_UNIFORM_CAPACITY");
            clocks = clocks.Append(name).Order(StringComparer.Ordinal).ToArray();
        }
        passes[index] = pass.WithHistoryMetadata(clocks, inputs);
    }
    public void GeometryVertices(string meshId, RenderAuthoringStorageBuffer vertices, RenderAuthoringGeometryBounds bounds)
    {
        if (string.IsNullOrWhiteSpace(meshId) || meshId.Length > 128) throw new RenderContractException("AUTHORING_GEOMETRY_MESH_ID");
        ReadBuffer(vertices, RenderAuthoringBufferUsage.VertexRead); bounds.Validate();
        if (geometryInputs.Count >= MaximumGeometryInputs) throw new RenderContractException("AUTHORING_GEOMETRY_CAPACITY");
        if (geometryInputs.Any(g => g.MeshId == meshId)) throw new RenderContractException("AUTHORING_GEOMETRY_MESH_DUPLICATE");
        ValidateGeometryBuffer(vertices); geometryInputs.Add(new(meshId, vertices.ResourceId, bounds));
    }
    public void RequireWorldSpaceFixedGrid(string meshId, RenderAuthoringStorageBuffer vertices, int width, int height, uint objectId)
    {
        OwnBuffer(vertices, RenderAuthoringBufferUsage.VertexRead); var grid = new RenderAuthoringWorldGrid(width, height, objectId); grid.Validate(resourceProfile==RenderAuthoringResourceProfile.DeviceBudget?deviceBudget:null);
        int index = geometryInputs.FindIndex(g => g.MeshId == meshId && g.ResourceId == vertices.ResourceId);
        if (index < 0) throw new RenderContractException("AUTHORING_GEOMETRY_WORLD_GRID_BINDING_REQUIRED");
        if (geometryInputs[index].WorldGrid is not null) throw new RenderContractException("AUTHORING_GEOMETRY_WORLD_GRID_DUPLICATE");
        if (vertices.Extent.Width != width * 2 || vertices.Extent.Height != height) throw new RenderContractException("AUTHORING_GEOMETRY_WORLD_GRID_LAYOUT");
        geometryInputs[index] = geometryInputs[index] with { WorldGrid = grid };
    }
    private void ValidateGeometryBuffer(RenderAuthoringStorageBuffer vertices)
    {
        if (vertices.Lifetime != RenderAuthoringResourceLifetime.Retained || vertices.Format != RenderAuthoringBufferFormat.Rgba32Float || vertices.Extent.Width == 0)
            throw new RenderContractException("AUTHORING_GEOMETRY_LAYOUT");
        int elements = checked(vertices.Extent.Width * vertices.Extent.Height);
        if (elements % 2 != 0 || (elements/2<3||resourceProfile!=RenderAuthoringResourceProfile.DeviceBudget&&elements/2>65536)) throw new RenderContractException("AUTHORING_GEOMETRY_VERTEX_COUNT");
    }
    private string[] ValidateResources()
    {
        if (buffers.Values.Any(b => !bufferWriters.Contains(b.Id))) throw new RenderContractException("AUTHORING_BUFFER_PRODUCER_REQUIRED");
        if (histories.Values.Any(h => !historySources.ContainsKey(h.Id))) throw new RenderContractException("AUTHORING_HISTORY_STORE_REQUIRED");
        if (histories.Values.Any(h => h.AppearanceScope == RenderAuthoringHistoryAppearanceScope.TransparentLayer))
            throw new RenderContractException("AUTHORING_HISTORY_TRANSPARENT_LAYER_INPUT_REQUIRED");
        bool extended = resourceProfile != RenderAuthoringResourceProfile.Standard;
        // Match the existing Forward backend's compiled graph and descriptor budgets; authored limits alone are insufficient.
        if (resourceProfile!=RenderAuthoringResourceProfile.DeviceBudget&&(passes.Count + histories.Count + geometryInputs.Count * 3 > (resourceProfile==RenderAuthoringResourceProfile.BoundedComposition ? 40 : extended ? 32 : 17)
            || 18 + passes.Count + passes.Count(p => p.ComputePairOutputs is not null) + passes.Count(p => p.Program is not null)
                + histories.Count * 2 + geometryInputs.Count * 3
                + (passes.Any(p => p.Program is { } program && RenderSurfaceSampling.RequiresSurface(program)) ? 1 : 0)
                + (passes.Any(p => p.Program is { } program && RenderMotionSampling.RequiresMotion(program)) ? 1 : 0) > (extended ? 96 : 64)))
            throw new RenderContractException("AUTHORING_GRAPH_CAPACITY");
        // Render-relative allocation depends on a later render extent. Fixed declarations provide a lower bound, not a GPU memory estimate.
        long fixedBytes = buffers.Values.Where(b => b.Extent.Width != 0).Sum(b => (long)b.Extent.Width * b.Extent.Height * (int)b.Format * sizeof(float));
        foreach (var geometry in geometryInputs)
        {
            var vertices = buffers.Values.Single(b => b.ResourceId == geometry.ResourceId);
            fixedBytes += (long)vertices.Extent.Width * vertices.Extent.Height * (int)vertices.Format * sizeof(float) + 32;
        }
        if (fixedBytes > storageBufferBudget) throw new RenderContractException("AUTHORING_BUFFER_BUDGET");
        if (passes.Any(p => p.NumericHistoryInputUniforms.Length != 0))
        {
            if (histories.Values.Any(h => h.ColorSpace != ShaderSemantic.None && h.ResetScope != RenderAuthoringHistoryResetScope.View))
                throw new RenderContractException("AUTHORING_NUMERIC_HISTORY_INPUT_COLOR_HISTORY_UNSUPPORTED");
            foreach (var pass in passes.Where(p => p.NumericHistoryInputUniforms.Length != 0))
                if (pass.Samples.Values.Any(s => histories.Values.Any(h => h.ResourceId == s.ResourceId && h.ResetScope == RenderAuthoringHistoryResetScope.View)))
                    throw new RenderContractException("AUTHORING_NUMERIC_HISTORY_INPUT_VIEW_STATE_UNSUPPORTED");
        }
        var required = new HashSet<string>(StringComparer.Ordinal); var visiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var geometry in geometryInputs)
        {
            var buffer = buffers.Values.Single(b => b.ResourceId == geometry.ResourceId); ValidateGeometryBuffer(buffer); geometry.Bounds.Validate(); geometry.WorldGrid?.Validate(resourceProfile==RenderAuthoringResourceProfile.DeviceBudget?deviceBudget:null);
            if (geometry.WorldGrid is { } grid && (buffer.Extent.Width != grid.Width * 2 || buffer.Extent.Height != grid.Height))
                throw new RenderContractException("AUTHORING_GEOMETRY_WORLD_GRID_LAYOUT");
            RequireProducer(geometry.ResourceId);
        }
        if (buffers.Values.Any(b => (b.Usage & RenderAuthoringBufferUsage.VertexRead) != 0 && !geometryInputs.Any(g => g.ResourceId == b.ResourceId)))
            throw new RenderContractException("AUTHORING_GEOMETRY_BINDING_REQUIRED");
        return passes.Where(p => required.Contains(p.Id)).Select(p => p.Id).ToArray();

        void RequireProducer(string resource)
        {
            var pass = passes.SingleOrDefault(p => p.Writes(resource)) ?? throw new RenderContractException("AUTHORING_GEOMETRY_PRODUCER_REQUIRED");
            if (required.Contains(pass.Id)) return;
            if (!visiting.Add(pass.Id)) throw new RenderContractException("AUTHORING_GEOMETRY_CYCLE");
            if (pass.Kind is not ("compute" or "copy") || pass.UpdateMode != RenderAuthoringComputeUpdateMode.EveryFrame)
                throw new RenderContractException("AUTHORING_GEOMETRY_PREPASS_UNSUPPORTED");
            if (pass.OutputResources.Any(r => buffers.Values.Single(b => b.ResourceId == r).Lifetime != RenderAuthoringResourceLifetime.Retained))
                throw new RenderContractException("AUTHORING_GEOMETRY_RETAINED_REQUIRED");
            if (pass.Kind == "copy") RequireProducer(pass.Input);
            if (pass.Program is { } motionProgram && RenderMotionSampling.RequiresMotion(motionProgram))
                throw new RenderContractException("AUTHORING_GEOMETRY_MOTION_PREPASS_UNSUPPORTED");
            if (pass.Program?.Parameters.Any(p => p.Kind == "input" && p.Name != "uv") == true)
                throw new RenderContractException("AUTHORING_GEOMETRY_FRAME_INPUT_UNSUPPORTED");
            foreach (var sample in pass.Samples.Values)
            {
                if (buffers.Values.Any(b => b.ResourceId == sample.ResourceId)) RequireProducer(sample.ResourceId);
                else if (histories.Values.Any(h => h.ResourceId == sample.ResourceId && h.ColorSpace == ShaderSemantic.None)) continue;
                else if (sample.Kind == "texture2D" && textures.Values.Any(t => t.ResourceId == sample.ResourceId)
                    || sample.Kind == "textureCube" && cubes.Values.Any(c => c.ResourceId == sample.ResourceId)) continue;
                else throw new RenderContractException("AUTHORING_GEOMETRY_SCENE_DEPENDENCY");
            }
            visiting.Remove(pass.Id); required.Add(pass.Id);
        }
    }
}
