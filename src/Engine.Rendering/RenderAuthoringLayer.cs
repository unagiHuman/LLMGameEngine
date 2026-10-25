using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Rendering;

public enum RenderAuthoringSceneSelectionMode { Include, Exclude }

/// <summary>Immutable same-view ObjectId selection. Every declared ID must exist in each submitted Scene/frame.</summary>
public sealed class RenderAuthoringSceneSelection
{
    public RenderAuthoringSceneSelectionMode Mode { get; }
    public IReadOnlyList<uint> ObjectIds { get; }
    public RenderAuthoringSceneSelection(RenderAuthoringSceneSelectionMode mode, IEnumerable<uint> objectIds)
    {
        ArgumentNullException.ThrowIfNull(objectIds); var ids = objectIds.ToArray();
        if (!Enum.IsDefined(mode) || ids.Length > 4096 || ids.Any(id => id == 0) || ids.Distinct().Count() != ids.Length)
            throw new RenderContractException("AUTHORING_LAYER_SELECTION");
        Array.Sort(ids); Mode = mode; ObjectIds = Array.AsReadOnly(ids);
    }
    public static RenderAuthoringSceneSelection Include(params uint[] ids) => new(RenderAuthoringSceneSelectionMode.Include, ids);
    public static RenderAuthoringSceneSelection Exclude(params uint[] ids) => new(RenderAuthoringSceneSelectionMode.Exclude, ids);
    public bool Contains(uint id) => ObjectIds.Contains(id) == (Mode == RenderAuthoringSceneSelectionMode.Include);
}

/// <summary>Owned device-depth output of a selected same-view raster; background is one, without linear distance units.</summary>
public sealed class RenderAuthoringDepth
{
    internal RenderAuthoringBuilder Owner { get; }
    public string ResourceId { get; }
    internal RenderAuthoringDepth(RenderAuthoringBuilder owner, string resource) { Owner = owner; ResourceId = resource; }
}

/// <summary>One opaque selected raster with independently authored lighting. Color/Depth composition is explicit.</summary>
public sealed class RenderAuthoringLayer
{
    internal RenderAuthoringBuilder Owner { get; }
    public string Id { get; }
    public RenderAuthoringGBuffer SourceGBuffer { get; }
    public RenderAuthoringSceneSelection Selection { get; }
    /// <summary>Explicit selected raster layout; null retains the original primary-layout contract.</summary>
    public RenderGBufferLayout? Layout { get; }
    public string ResourceId => "layer-gbuffer-" + Id;
    public RenderAuthoringColor Color { get; }
    public RenderAuthoringDepth Depth { get; }
    internal RenderAuthoringLayer(RenderAuthoringBuilder owner, string id, RenderAuthoringGBuffer source,
        RenderAuthoringSceneSelection selection, RenderAuthoringColor color, RenderGBufferLayout? layout = null)
    { Owner = owner; Id = id; SourceGBuffer = source; Selection = selection; Color = color; Layout = layout; Depth = new(owner, "layer-depth-" + id); }
}

public sealed record RenderAuthoringLayerInspection(string Id, string SourceGBuffer, RenderAuthoringSceneSelection Selection,
    string ColorResourceId, string DepthResourceId)
{
    public string ResourceId => "layer-gbuffer-" + Id;
    public RenderGBufferLayout? Layout { get; init; }
}

public static class RenderLayerSampling
{
    public const string DepthBufferKind = "layerDepthBuffer";
}

public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringLayerInspection[] layers;
    public RenderAuthoringLayerInspection[] InspectLayers() => layers.ToArray();
}

public sealed partial class RenderAuthoringBuilder
{
    public const int MaximumLayers = 1;
    private readonly Dictionary<string, RenderAuthoringLayer> layers = new(StringComparer.Ordinal);

    public RenderAuthoringLayer Layer(string id, RenderAuthoringGBuffer source, RenderAuthoringSceneSelection selection,
        ShaderProgram lighting, IReadOnlyDictionary<string, float[]>? uniforms = null, RenderGBufferLayout? layout = null)
    {
        Identifier(id); OwnGBuffer(source); ArgumentNullException.ThrowIfNull(selection); ArgumentNullException.ThrowIfNull(lighting);
        if (layers.Count >= MaximumLayers) throw new RenderContractException("AUTHORING_LAYER_CAPACITY");
        GBufferLightingShaderAuthoring.Validate(lighting, layout ?? source.Layout);
        if (lighting.Resources.Any(r => r.Kind != RenderGBufferSampling.Kind)) throw new RenderContractException("AUTHORING_LAYER_LIGHTING_RESOURCES");
        if (lighting.OutputSemantic != ShaderSemantic.LinearColor || lighting.ComputePairOutputs is not null) throw new RenderContractException("AUTHORING_LAYER_LIGHTING_OUTPUT");
        var binding = new RenderGBufferLightingBinding(uniforms); GBufferLightingShaderAuthoring.ValidateBinding(lighting, binding);
        var color = Add(id, "gbuffer-layer", new(this, "layer-gbuffer-" + id, ShaderSemantic.LinearColor), null,
            ShaderSemantic.LinearColor, lighting, binding.Uniforms);
        var layer = new RenderAuthoringLayer(this, id, source, selection, color, layout); layers.Add(id, layer); return layer;
    }

    /// <summary>Explicit opaque HDR composition. Valid strictly nearer front RGB is mixed by opacity; equal depth chooses back.
    /// Background depth is one. The output alpha is one, and invalid runtime opacity/depth rejects the candidate.</summary>
    public RenderAuthoringColor CompositeOver(string id, RenderAuthoringColor front, RenderAuthoringSample frontDepth,
        RenderAuthoringColor back, RenderAuthoringSample backDepth, float opacity)
    {
        Own(front); Own(back); ArgumentNullException.ThrowIfNull(frontDepth); ArgumentNullException.ThrowIfNull(backDepth);
        if (front.ColorSpace != ShaderSemantic.LinearColor || back.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("AUTHORING_COLOR_SPACE");
        if (!float.IsFinite(opacity) || opacity is < 0 or > 1) throw new RenderContractException("AUTHORING_LAYER_OPACITY");
        foreach (var depth in new[] { frontDepth, backDepth })
        {
            if (depth.Kind is not ("depth2D" or RenderLayerSampling.DepthBufferKind) || depth.Semantic != ShaderSemantic.None
                || depth.Filter != TextureFilter.Nearest || depth.Address != TextureAddress.Clamp) throw new RenderContractException("AUTHORING_LAYER_DEPTH_SAMPLE");
            ValidateSampleRead(depth);
        }
        var g = new ShaderGraphBuilder(); var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        ShaderExpr<ShaderFloat> Read(string name, RenderAuthoringSample sample) => sample.Kind == "depth2D"
            ? g.SampleDepth(g.Depth2D(name), uv) : g.SampleLayerDepth(g.LayerDepthBuffer(name), uv);
        var fd = Read("frontDepth", frontDepth); var bd = Read("backDepth", backDepth);
        g.RegisterNative(new("commonLayerComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("front", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("back", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("frontDepth", ShaderValueType.Float), new("backDepth", ShaderValueType.Float), new("opacity", ShaderValueType.Float)],
            "opacity>=0.0&&opacity<=1.0&&frontDepth>=0.0&&frontDepth<=1.0&&backDepth>=0.0&&backDepth<=1.0?(frontDepth<1.0&&(backDepth==1.0||frontDepth<backDepth)?float4(lerp(back.rgb,front.rgb,opacity),1):float4(back.rgb,1)):float4(asfloat(2143289344))",
            [ShaderStage.Compute], ["float32"]));
        var program = g.Build("commonLayerCompositePass", g.Call<ShaderFloat4>("commonLayerComposite", null,
            ShaderValue.From(g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), ShaderValue.From(g.Input<ShaderFloat4>("auxColor", ShaderSemantic.LinearColor)),
            ShaderValue.From(fd), ShaderValue.From(bd), ShaderValue.From(g.Uniform<ShaderFloat>("opacity"))));
        return Shader(id, front, program, new Dictionary<string, float[]> { ["opacity"] = [opacity] }, back,
            new Dictionary<string, RenderAuthoringSample> { ["frontDepth"] = frontDepth, ["backDepth"] = backDepth });
    }

    private void ValidateLayerResources(string[] geometryPrepasses, string[] materialPrepasses)
    {
        foreach (string id in geometryPrepasses.Concat(materialPrepasses))
            if (passes.Single(p => p.Id == id).Samples.Values.Any(s => layers.Values.Any(l => s.ResourceId == l.Color.ResourceId || s.ResourceId == l.Depth.ResourceId)))
                throw new RenderContractException("AUTHORING_LAYER_PREPASS_DEPENDENCY");
    }
}

public sealed partial class RenderAuthoringSample
{
    public static RenderAuthoringSample Depth(RenderAuthoringLayer layer)
    { ArgumentNullException.ThrowIfNull(layer); return Depth(layer.Depth); }
    public static RenderAuthoringSample Depth(RenderAuthoringDepth depth)
    { ArgumentNullException.ThrowIfNull(depth); return new(depth.Owner, RenderLayerSampling.DepthBufferKind, depth.ResourceId, ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp); }
}

public sealed partial class ShaderGraphBuilder
{
    public ShaderSampled2D LayerDepthBuffer(string name) => Resource(name, RenderLayerSampling.DepthBufferKind, ShaderValueType.Float, ShaderSemantic.None);
    public ShaderExpr<ShaderFloat> SampleLayerDepth(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv,
        ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var binding = Own(resource);
        if (binding.Kind != RenderLayerSampling.DepthBufferKind) throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE", "SampleLayerDepth requires layerDepthBuffer.", actual: binding.Kind);
        return Append<ShaderFloat>(ShaderOperation.Sample2D, ShaderSemantic.None, [Own(uv).Id, Constant(0f, source, file, line).NodeId], [], binding.Name, Source(source, file, line));
    }
}

/// <summary>CPU diagnostic reference for the public opaque depth/opacity composite, without GPU execution claims.</summary>
public static class RenderAuthoringLayerComposition
{
    public static Vector4 CompositeOver(Vector4 front, float frontDepth, Vector4 back, float backDepth, float opacity)
    {
        static bool Finite(Vector4 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
        if (!Finite(front) || !Finite(back) || !float.IsFinite(frontDepth) || frontDepth is < 0 or > 1
            || !float.IsFinite(backDepth) || backDepth is < 0 or > 1 || !float.IsFinite(opacity) || opacity is < 0 or > 1)
            throw new RenderContractException("AUTHORING_LAYER_COMPOSITE_VALUE");
        var color = frontDepth < 1 && (backDepth == 1 || frontDepth < backDepth) ? Vector4.Lerp(back, front, opacity) : back;
        return new(color.X, color.Y, color.Z, 1);
    }
}
