using System.Collections.ObjectModel;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit current-surface History acceptance and linear HDR resolve values.</summary>
public sealed record TemporalSurfaceHistoryOptions
{
    public float HistoryWeight { get; init; } = .8f;
    public float DeviceDepthTolerance { get; init; } = .002f;
    /// <summary>The author threshold is never relaxed. Octahedral quantization subtracts a .003 dot margin; above .997 no donor is accepted.</summary>
    public float NormalCosThreshold { get; init; } = .8f;
    /// <summary>AllAppearance is the existing reset contract. TransparentLayer is an explicit, structural selection for transparent recipes only.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public RenderHistoryAppearanceScope AppearanceScope { get; init; }
    internal void Validate()
    {
        if (!Enum.IsDefined(AppearanceScope) || !float.IsFinite(HistoryWeight) || HistoryWeight is < 0 or > TemporalAntiAliasing.MaximumHistoryWeight
            || !float.IsFinite(DeviceDepthTolerance) || DeviceDepthTolerance is <= 0 or >= 1
            || !float.IsFinite(NormalCosThreshold) || NormalCosThreshold is < 0 or > 1)
            throw new RenderContractException("TEMPORAL_SURFACE_OPTIONS");
    }
}

/// <summary>Two public histories: packed numerical Surface and resolved linear HDR. Neither is a serialized pixel checkpoint.</summary>
public sealed class TemporalSurfaceHistoryComposition
{
    public RenderStorageBuffer PackedSurface { get; }
    public RenderHistory SurfaceHistory { get; }
    public RenderHistory ColorHistory { get; }
    public RenderColor Color { get; }
    /// <summary>Imported current premultiplied transparent emission layer; null for direct-image and ordinary opaque recipes.</summary>
    public RenderColor? CurrentLayer { get; }
    /// <summary>Current premultiplied transparent emission image for the direct-image recipe; null for imported and ordinary opaque recipes.</summary>
    public RenderImage? CurrentLayerImage { get; }
    /// <summary>Resolved transparent emission stored in ColorHistory; null for the ordinary opaque recipe.</summary>
    public RenderColor? ResolvedLayer { get; }
    public string PackedPassId { get; }
    public string ResolvePassId { get; }
    public RenderShaderDefinition PackedShader { get; }
    public RenderShaderDefinition ResolveShader { get; }
    public IReadOnlyDictionary<string, RenderShaderParameter<ShaderFloat>> Parameters { get; }
    public TemporalSurfaceHistoryOptions Options { get; }
    internal TemporalSurfaceHistoryComposition(RenderStorageBuffer packedSurface, RenderHistory surfaceHistory, RenderHistory colorHistory,
        RenderColor color, string packedPassId, string resolvePassId, RenderShaderDefinition packedShader, RenderShaderDefinition resolveShader,
        Dictionary<string, RenderShaderParameter<ShaderFloat>> parameters, TemporalSurfaceHistoryOptions options,
        RenderColor? currentLayer = null, RenderColor? resolvedLayer = null, RenderImage? currentLayerImage = null)
    {
        PackedSurface = packedSurface; SurfaceHistory = surfaceHistory; ColorHistory = colorHistory; Color = color;
        PackedPassId = packedPassId; ResolvePassId = resolvePassId; PackedShader = packedShader; ResolveShader = resolveShader;
        Parameters = new ReadOnlyDictionary<string, RenderShaderParameter<ShaderFloat>>(parameters); Options = options;
        CurrentLayer = currentLayer; ResolvedLayer = resolvedLayer; CurrentLayerImage = currentLayerImage;
    }
    /// <summary>Return a same-IR resolve definition. Accepted changes follow the existing conservative appearance History reset policy.</summary>
    public RenderShaderDefinition WithOptions(TemporalSurfaceHistoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        if(options.AppearanceScope!=Options.AppearanceScope)throw new RenderContractException("TEMPORAL_SURFACE_APPEARANCE_SCOPE_REQUIRES_PLAN");
        return ResolveShader.WithParameter(Parameters["historyWeight"], options.HistoryWeight)
            .WithParameter(Parameters["deviceDepthTolerance"], options.DeviceDepthTolerance)
            .WithParameter(Parameters["normalCosThreshold"], options.NormalCosThreshold);
    }
}

/// <summary>A public one-Compute plus one-Color recipe for packed Surface donor validation and HDR Temporal resolve.
/// Authors explicitly select Motion and retain/store the two histories; no dedicated renderer branch or diagnostic Pass is added.</summary>
public static class TemporalSurfaceHistoryAuthoring
{
    /// <summary>
    /// Sample the declared main G-buffer normal channels directly without guide/identity copies. Normalization is explicit,
    /// including Half storage. A supplied numerical Motion is used with same-view exact current identity; null uses rigid Motion.
    /// The resulting packed Surface source stays Retained for StoreHistory, while Motion may be FrameTransient.
    /// Add geometry-vertex and world-foam History outside this helper to use the existing four-slot capacity.
    /// The optional appearanceConfidence callback compares/weights the existing nearest HDR donor before
    /// its ordinary 3x3 clamp. It adds no History/Pass/resource and never relaxes geometry acceptance.
    /// </summary>
    public static TemporalSurfaceHistoryComposition Build(RenderAuthoringComposer composer, RenderDeferredOutputs view,
        RenderColor inputColor, string id, RenderStorageBuffer? deformationMotion = null, TemporalSurfaceHistoryOptions? options = null,
        TemporalSurfaceAppearanceFactory? appearanceConfidence = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(view); ArgumentNullException.ThrowIfNull(inputColor);
        options ??= new(); options.Validate();
        if(options.AppearanceScope!=RenderHistoryAppearanceScope.AllAppearance)throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_FORWARD_RECIPE_REQUIRED");
        if (id is not { Length: > 0 and <= 24 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("TEMPORAL_SURFACE_ID");
        if (view.Color.Owner != composer.Resources || view.Depth.Owner != composer.Resources || view.Motion.Owner != composer.Resources
            || inputColor.Owner != composer.Resources || deformationMotion is not null && deformationMotion.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (inputColor.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
        if (deformationMotion is not null && (deformationMotion.Format != RenderBufferFormat.Rgba32Float
            || deformationMotion.Extent != RenderBufferExtent.Render || (deformationMotion.Usage & RenderBufferUsage.StorageRead) == 0))
            throw new RenderContractException("MOTION_BUFFER_LAYOUT");

        ShaderExpr<ShaderFloat4> CurrentGuide(RenderShaderBuilder shader)
        {
            var graph = shader.Graph; var uv = RenderViewShader.TexelUv(graph, graph.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
            var attachments = view.Layout.Attachments;
            var records = new Dictionary<int, ShaderExpr<ShaderFloat4>>();
            ShaderExpr<ShaderFloat4> Plane(int attachment)
            {
                if (!records.TryGetValue(attachment, out var value))
                {
                    value = graph.Sample(shader.Image("surfaceNormal" + attachment, view.Attachment(attachments[attachment].Id)), uv, graph.Constant(0f));
                    records.Add(attachment, value);
                }
                return value;
            }
            var nx = view.Layout.Find(RenderGBufferChannel.NormalX); var ny = view.Layout.Find(RenderGBufferChannel.NormalY); var nz = view.Layout.Find(RenderGBufferChannel.NormalZ);
            string components = "float3(x." + "xyzw"[nx.Component] + ",y." + "xyzw"[ny.Component] + ",z." + "xyzw"[nz.Component] + ")";
            var depth = graph.SampleDepth(shader.Depth("surfaceDepth", view.Depth), uv);
            string squared = "dot(" + components + "," + components + ")";
            graph.EnsureNative(new("temporalSurfaceWorldNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
                [new("x", ShaderValueType.Float4), new("y", ShaderValueType.Float4), new("z", ShaderValueType.Float4), new("depth", ShaderValueType.Float)],
                "depth==1.0?float3(0.0):(all((asuint(" + components + ")&2139095040)!=2139095040)&&" + squared + ">=0.99&&" + squared + "<=1.01?"
                + components + "*rsqrt(" + squared + "):float3(asfloat(2143289344)))", [ShaderStage.Compute], ["float32"])
            { Source = new("<TemporalSurfaceHistoryAuthoring>", Symbol: "CurrentGuide") });
            var normal = graph.Call<ShaderFloat3>("temporalSurfaceWorldNormal", null, ShaderValue.From(Plane(nx.Attachment)), ShaderValue.From(Plane(ny.Attachment)), ShaderValue.From(Plane(nz.Attachment)), ShaderValue.From(depth));
            return TemporalScreenSpaceEffects.SurfaceGuideRecord(graph, depth, normal);
        }

        string packedId = id + "-surface", resolveId = id + "-resolve";
        var packed = composer.Resources.StorageBuffer(packedId, RenderBufferExtent.Render, lifetime: RenderResourceLifetime.Retained);
        var packBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var pg = packBuilder.Graph;
        var packGuide = CurrentGuide(packBuilder);
        var packIdentity = RenderMotionShader.SurfaceIdentity(pg, packBuilder.Motion("surfaceIdentity", view.Motion),
            RenderViewShader.TexelUv(pg, pg.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None)));
        var packShader = packBuilder.Build("packedTemporalSurfaceMain", PackedTemporalSurfaceHistory.Record(pg, packGuide, packIdentity));
        composer.Compute(packedId, packed, packShader);
        var surfaceHistory = composer.Resources.NumericHistory(id + "-surface-old", PackedTemporalSurfaceHistory.ColdRecord);
        var colorHistory = composer.Resources.History(id + "-color-old");
        var resolveBuilder = new RenderShaderBuilder(); var rg = resolveBuilder.Graph;
        var resolveGuide = CurrentGuide(resolveBuilder);
        var uv = rg.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None);
        var identity = resolveBuilder.Motion("surfaceIdentity", view.Motion);
        var motion = deformationMotion is null ? RenderMotionShader.Sample(rg, identity, uv) : RenderMotionBufferShader.Sample(resolveBuilder, deformationMotion, uv);
        var weight = resolveBuilder.Uniform("historyWeight", options.HistoryWeight);
        var depthTolerance = resolveBuilder.Uniform("deviceDepthTolerance", options.DeviceDepthTolerance);
        var normalThreshold = resolveBuilder.Uniform("normalCosThreshold", options.NormalCosThreshold);
        var surface = PackedTemporalSurfaceHistory.ReprojectMotion(rg, motion, identity, resolveGuide, resolveBuilder.NumericHistory("oldPackedSurface", surfaceHistory),
            depthTolerance.Expression, normalThreshold.Expression);
        var currentColor = rg.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var currentSource = resolveBuilder.Color("currentColor", inputColor, TextureFilter.Nearest);
        var previousColor = resolveBuilder.History("previousColor", colorHistory, TextureFilter.Nearest);
        var effectiveWeight = weight.Expression;
        if (appearanceConfidence is not null)
        {
            var previous = rg.Sample(previousColor, surface.HistoryUv, rg.Constant(0f));
            var confidence = appearanceConfidence(resolveBuilder, new(currentColor, previous, uv, surface.HistoryUv, resolveGuide, surface.HistoryAccepted));
            effectiveWeight = TemporalAppearanceAuthoring.ScaleHistoryWeight(resolveBuilder, effectiveWeight, confidence);
        }
        var temporal = TemporalAntiAliasing.ResolveSurface(rg, currentColor, currentSource, previousColor, surface, effectiveWeight);
        var resolveShader = resolveBuilder.Build("packedTemporalResolveMain", temporal.Color);
        var color = composer.Color(resolveId, inputColor, resolveShader);
        composer.Resources.StoreHistory(surfaceHistory, packed); composer.Resources.StoreHistory(colorHistory, color);
        return new(packed, surfaceHistory, colorHistory, color, "user-" + packedId, "user-" + resolveId, packShader, resolveShader,
            new(StringComparer.Ordinal) { [weight.Name] = weight, [depthTolerance.Name] = depthTolerance, [normalThreshold.Name] = normalThreshold }, options);
    }
}
