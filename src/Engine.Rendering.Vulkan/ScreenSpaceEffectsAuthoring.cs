using System.Collections.ObjectModel;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Author-selected values for a public AO / SSR composition. The budget covers all numerical Plan buffers.</summary>
public enum ScreenSurfaceGuideStorage { Image, Buffer }

public sealed record ScreenSpaceEffectsOptions(long StorageBufferBudget)
{
    public bool Temporal { get; init; } = true;
    /// <summary>Skip irrelevant AO Depth and SSR hierarchy fetches. False reconstructs the previous public recipe for comparison.</summary>
    public bool ConditionalEffectFetches { get; init; } = false;
    /// <summary>Explicitly reuse the spatial filter's existing center samples and View depth. False preserves the previous declaration; GPU cost is device/compiler dependent.</summary>
    public bool ReuseSpatialCenterFetches { get; init; } = false;
    /// <summary>Explicit same-frame guide storage; Buffer requires Deferred and avoids the sampled-image copy.</summary>
    public ScreenSurfaceGuideStorage GuideStorage {get;init;} = ScreenSurfaceGuideStorage.Image;
    /// <summary>Explicit lifetime of Hi-Z and pre-resolve AO buffers. Stored guide/identity/resolved outputs remain retained.</summary>
    public RenderResourceLifetime IntermediateLifetime { get; init; } = RenderResourceLifetime.Retained;
    public int HierarchyLevels { get; init; } = 3;
    public int AmbientOcclusionSamples { get; init; } = 16;
    public int ReflectionSteps { get; init; } = 16;
    public int ReflectionRefinementSteps { get; init; } = 4;
    public float AmbientOcclusionRadius { get; init; } = .8f;
    public float AmbientOcclusionBias { get; init; } = .02f;
    public float ReflectionMaxDistance { get; init; } = 2.4f;
    public float ReflectionThickness { get; init; } = .02f;
    public float ReflectionMaxRoughness { get; init; } = .5f;
    public float SpatialDepthTolerance { get; init; } = .06f;
    public float SpatialNormalCosine { get; init; } = .9f;
    public float TemporalDepthTolerance { get; init; } = .001f;
    public float TemporalNormalCosine { get; init; } = .9f;
    public float AmbientOcclusionHistoryWeight { get; init; } = .8f;
    public float ReflectionHistoryWeight { get; init; } = .8f;
    public float AmbientOcclusionStrength { get; init; } = .6f;
    public float ReflectionStrength { get; init; } = .6f;

    internal void Validate()
    {
        ColorPipelineBuilder.ValidateStorageBudget(StorageBufferBudget);
        if(!Enum.IsDefined(GuideStorage))throw new RenderContractException("SCREEN_EFFECTS_GUIDE_STORAGE");
        if(!Enum.IsDefined(IntermediateLifetime))throw new RenderContractException("SCREEN_EFFECTS_RESOURCE_LIFETIME");
        // Three hierarchy levels leave room for the four Store passes and the final Tone pass.
        if (HierarchyLevels is < 1 or > 3) throw new RenderContractException("SCREEN_EFFECTS_HIERARCHY_LEVELS");
        if (AmbientOcclusionSamples is < 8 or > ScreenSpaceAmbientOcclusion.MaximumSamples)
            throw new RenderContractException("SCREEN_AO_SAMPLES");
        if (ReflectionSteps is < 8 or > ScreenSpaceReflection.MaximumSteps)
            throw new RenderContractException("SCREEN_SSR_STEPS");
        if (ReflectionRefinementSteps is < 1 or > 8)
            throw new RenderContractException("SCREEN_SSR_REFINEMENT_STEPS");
        if (!float.IsFinite(AmbientOcclusionRadius) || AmbientOcclusionRadius <= 0
            || !float.IsFinite(AmbientOcclusionBias) || AmbientOcclusionBias < 0 || AmbientOcclusionBias >= AmbientOcclusionRadius)
            throw new RenderContractException("SCREEN_EFFECTS_AO_SETTINGS");
        if (!float.IsFinite(ReflectionMaxDistance) || ReflectionMaxDistance <= 0
            || !float.IsFinite(ReflectionThickness) || ReflectionThickness <= 0 || ReflectionThickness >= ReflectionMaxDistance
            || !float.IsFinite(ReflectionMaxRoughness) || ReflectionMaxRoughness <= 0 || ReflectionMaxRoughness > 1)
            throw new RenderContractException("SCREEN_EFFECTS_REFLECTION_SETTINGS");
        if (!float.IsFinite(SpatialDepthTolerance) || SpatialDepthTolerance <= 0 || !Unit(SpatialNormalCosine))
            throw new RenderContractException("SCREEN_EFFECTS_SPATIAL_SETTINGS");
        if (!float.IsFinite(TemporalDepthTolerance) || TemporalDepthTolerance <= 0 || TemporalDepthTolerance >= 1
            || !Unit(TemporalNormalCosine) || !Weight(AmbientOcclusionHistoryWeight) || !Weight(ReflectionHistoryWeight))
            throw new RenderContractException("SCREEN_EFFECTS_TEMPORAL_SETTINGS");
        if (!Unit(AmbientOcclusionStrength) || !Unit(ReflectionStrength))
            throw new RenderContractException("SCREEN_EFFECTS_COMPOSITE_SETTINGS");
    }
    private static bool Unit(float value) => float.IsFinite(value) && value >= 0 && value <= 1;
    private static bool Weight(float value) => float.IsFinite(value) && value >= 0 && value <= TemporalScreenSpaceEffects.MaximumHistoryWeight;
}

/// <summary>The four public Store targets. These are declarations, not GPU pixel checkpoints.</summary>
public sealed record ScreenSpaceEffectsHistories(RenderHistory Guide, RenderHistory Identity,
    RenderHistory AmbientOcclusion, RenderHistory Reflection);

/// <summary>Actual user Pass ID and owned definition with typed handles for same-IR value changes.</summary>
public sealed record ScreenSpaceEffectsPass(string Id, RenderShaderDefinition Definition,
    IReadOnlyDictionary<string, RenderShaderParameter<ShaderFloat>> Parameters);

/// <summary>Intermediate producers remain available to custom composition and explicit Tensor / History inspection.</summary>
public sealed class ScreenSpaceEffectsComposition
{
    public string Prefix { get; }
    public ScreenSpaceEffectsOptions Options { get; }
    /// <summary>The actual declared Forward or Deferred source; it is never replaced with another producer.</summary>
    public IRenderScreenOutputs Source { get; }
    /// <summary>Legacy Forward-only access. Use Source for effects that accept either Geometry implementation.</summary>
    public RenderForwardOutputs Scene => Source as RenderForwardOutputs ?? throw new RenderContractException("SCREEN_EFFECTS_SOURCE_DEFERRED");
    public IReadOnlyList<RenderStorageBuffer> DepthHierarchy { get; }
    public IReadOnlyList<string> DepthHierarchyPassIds { get; }
    public RenderStorageBuffer Guide { get; }
    public RenderStorageBuffer Identity { get; }
    public RenderStorageBuffer RawAmbientOcclusion { get; }
    public RenderStorageBuffer SpatialAmbientOcclusion { get; }
    /// <summary>Aliases SpatialAmbientOcclusion when Temporal is false.</summary>
    public RenderStorageBuffer ResolvedAmbientOcclusion { get; }
    public RenderColor RawReflection { get; }
    public RenderColor SpatialReflection { get; }
    /// <summary>Aliases SpatialReflection when Temporal is false.</summary>
    public RenderColor ResolvedReflection { get; }
    public ScreenSpaceEffectsHistories? Histories { get; }
    /// <summary>Linear HDR output; the caller can attach other public passes before Target lowering.</summary>
    public RenderColor Output { get; }
    /// <summary>Roles such as hiz-0, ao-raw, ao-spatial, ao-resolved, reflection-resolved and composite.</summary>
    public IReadOnlyDictionary<string, ScreenSpaceEffectsPass> Passes { get; }

    internal ScreenSpaceEffectsComposition(string prefix, ScreenSpaceEffectsOptions options, IRenderScreenOutputs scene,
        RenderStorageBuffer[] hierarchy, RenderStorageBuffer guide, RenderStorageBuffer identity,
        RenderStorageBuffer rawAo, RenderStorageBuffer spatialAo, RenderStorageBuffer resolvedAo,
        RenderColor rawReflection, RenderColor spatialReflection, RenderColor resolvedReflection,
        ScreenSpaceEffectsHistories? histories, RenderColor output, Dictionary<string, ScreenSpaceEffectsPass> passes)
    {
        Prefix = prefix; Options = options; Source = scene;
        DepthHierarchy = Array.AsReadOnly(hierarchy.ToArray());
        DepthHierarchyPassIds = Array.AsReadOnly(Enumerable.Range(0, hierarchy.Length).Select(i => "user-" + prefix + "-hiz-" + i).ToArray());
        Guide = guide; Identity = identity; RawAmbientOcclusion = rawAo; SpatialAmbientOcclusion = spatialAo;
        ResolvedAmbientOcclusion = resolvedAo; RawReflection = rawReflection; SpatialReflection = spatialReflection;
        ResolvedReflection = resolvedReflection; Histories = histories; Output = output;
        Passes = new ReadOnlyDictionary<string, ScreenSpaceEffectsPass>(new Dictionary<string, ScreenSpaceEffectsPass>(passes, StringComparer.Ordinal));
    }
}

/// <summary>
/// A convenience template built exclusively from the public Shader / Compute / Color / Resource API.
/// It does not add private execution branches, replace passes, or reset History implicitly after value changes.
/// </summary>
public static class ScreenSpaceEffectsAuthoring
{
    /// <summary>
    /// Declare Render-relative Hi-Z, raw AO / refined SSR, 3x3 surface filters, optional four-History resolve,
    /// then explicit whole-color AO multiplication and confidence-weighted reflection addition.
    /// The caller owns camera cuts, lighting / effect discontinuity resets and the final Target selection.
    /// </summary>
    public static ScreenSpaceEffectsComposition Build(RenderAuthoringComposer composer, RenderForwardOutputs scene,
        string prefix, ScreenSpaceEffectsOptions options)
        => Build(composer, (IRenderScreenOutputs)scene, prefix, options);

    /// <summary>Use explicit Deferred guides with the same public AO/SSR/History recipe as Forward.</summary>
    public static ScreenSpaceEffectsComposition Build(RenderAuthoringComposer composer, RenderDeferredOutputs scene,
        string prefix, ScreenSpaceEffectsOptions options)
        => Build(composer, (IRenderScreenOutputs)scene, prefix, options);

    public static ScreenSpaceEffectsComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs scene,
        string prefix, ScreenSpaceEffectsOptions options)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(scene); ArgumentNullException.ThrowIfNull(options);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("SCREEN_EFFECTS_PREFIX");
        if (scene.Color is null || scene.Depth is null || scene.Normal is null || scene.Roughness is null || scene.Motion is null
            || scene.Color.Owner != composer.Resources || scene.Depth.Owner != composer.Resources || scene.Normal.Owner != composer.Resources
            || scene.Roughness.Owner != composer.Resources || scene.Motion.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (scene.Color.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
        options.Validate();
        if(options.GuideStorage==ScreenSurfaceGuideStorage.Buffer&&scene is not RenderDeferredOutputs)throw new RenderContractException("SURFACE_BUFFER_REQUIRES_DEFERRED");
        ShaderSampled2D Normal(RenderShaderBuilder shader,string name)=>options.GuideStorage==ScreenSurfaceGuideStorage.Buffer?shader.NormalBuffer(name,scene.Normal):shader.Normal(name,scene.Normal);
        ShaderSampled2D Roughness(RenderShaderBuilder shader,string name)=>options.GuideStorage==ScreenSurfaceGuideStorage.Buffer?shader.RoughnessBuffer(name,scene.Roughness):shader.Roughness(name,scene.Roughness);
        composer.Resources.StorageBudget(options.StorageBufferBudget);
        string Name(string role) => prefix + "-" + role;
        var passes = new Dictionary<string, ScreenSpaceEffectsPass>(StringComparer.Ordinal);
        ScreenSpaceEffectsPass Pass(string role, RenderShaderDefinition definition, params RenderShaderParameter<ShaderFloat>[] parameters)
        {
            var values = parameters.ToDictionary(p => p.Name, StringComparer.Ordinal);
            var result = new ScreenSpaceEffectsPass("user-" + Name(role), definition,
                new ReadOnlyDictionary<string, RenderShaderParameter<ShaderFloat>>(values));
            passes.Add(role, result); return result;
        }
        void Compute(string role, RenderStorageBuffer output, RenderShaderDefinition definition, params RenderShaderParameter<ShaderFloat>[] parameters)
        { Pass(role, definition, parameters); composer.Compute(Name(role), output, definition); }
        RenderColor Color(string role, RenderColor input, RenderShaderDefinition definition, params RenderShaderParameter<ShaderFloat>[] parameters)
        { Pass(role, definition, parameters); return composer.Color(Name(role), input, definition); }

        var hierarchy = new RenderStorageBuffer[options.HierarchyLevels];
        for (int level = 0; level < hierarchy.Length; level++)
        {
            string role = "hiz-" + level;
            hierarchy[level] = composer.Resources.StorageBuffer(Name(role), RenderBufferExtent.RenderLevel(level),lifetime:options.IntermediateLifetime);
            var hs = new RenderShaderBuilder(RenderShaderKind.Compute); var hg = hs.Graph; var huv = hg.Input<ShaderFloat2>("uv");
            var range = level == 0 ? ScreenDepthHierarchy.SeedView(hg, hs.Depth("depth", scene.Depth), huv)
                : ScreenDepthHierarchy.ReduceView(hg, hs.Buffer("previous", hierarchy[level - 1], TextureFilter.Nearest), huv, level - 1);
            Compute(role, hierarchy[level], hs.Build(level == 0 ? "screenHierarchySeed" : "screenHierarchyReduce", range));
        }
        var guide = composer.Resources.StorageBuffer(Name("guide"), RenderBufferExtent.Render);
        var identity = composer.Resources.StorageBuffer(Name("identity"), RenderBufferExtent.Render);
        var gs = new RenderShaderBuilder(RenderShaderKind.Compute); var guv = gs.Graph.Input<ShaderFloat2>("uv");
        Compute("guide", guide, gs.Build("screenGuide", TemporalScreenSpaceEffects.SurfaceGuideRecord(gs.Graph,
            gs.Graph.SampleDepth(gs.Depth("depth", scene.Depth), guv), gs.Graph.SampleNormal(Normal(gs,"normal"), guv))));
        var ids = new RenderShaderBuilder(RenderShaderKind.Compute);
        Compute("identity", identity, ids.Build("screenIdentity", RenderMotionShader.SurfaceIdentity(ids.Graph,
            ids.Motion("motion", scene.Motion), ids.Graph.Input<ShaderFloat2>("uv"))));

        var rawAo = composer.Resources.StorageBuffer(Name("ao-raw"), RenderBufferExtent.Render,lifetime:options.IntermediateLifetime);
        var ao = new RenderShaderBuilder(RenderShaderKind.Compute); var ag = ao.Graph; var auv = ag.Input<ShaderFloat2>("uv");
        var radius = ao.Uniform("radius", options.AmbientOcclusionRadius); var bias = ao.Uniform("bias", options.AmbientOcclusionBias);
        var visibility = ScreenSpaceAmbientOcclusion.Visibility(ag, ao.Depth("depth", scene.Depth), Normal(ao,"normal"),
            radius.Expression, bias.Expression, options.AmbientOcclusionSamples, options.ConditionalEffectFetches);
        Compute("ao-raw", rawAo, ao.Build("screenAoRaw", TemporalScreenSpaceEffects.AmbientOcclusionRecord(ag, visibility,
            ag.Sample(ao.Buffer("guide", guide, TextureFilter.Nearest), auv, ag.Constant(0f)))), radius, bias);

        var ssr = new RenderShaderBuilder(); var rg = ssr.Graph;
        var distance = ssr.Uniform("distance", options.ReflectionMaxDistance); var thickness = ssr.Uniform("thickness", options.ReflectionThickness);
        var roughness = ssr.Uniform("maxRoughness", options.ReflectionMaxRoughness);
        var hit = ScreenSpaceReflectionQuality.TraceRefined(rg, ssr.Color("source", scene.Color, TextureFilter.Nearest),
            ssr.Depth("depth", scene.Depth), Normal(ssr,"normal"), Roughness(ssr,"roughness"),
            distance.Expression, thickness.Expression, roughness.Expression, options.ReflectionSteps, options.ReflectionRefinementSteps,
            ScreenDepthHierarchyAuthoring.BindRender(ssr, "hiz", hierarchy[^1], options.HierarchyLevels - 1), options.ConditionalEffectFetches);
        var rawReflection = Color("reflection-raw", scene.Color, ssr.Build("screenReflectionRaw",
            TemporalScreenSpaceEffects.ReflectionRecord(rg, hit)), distance, thickness, roughness);

        var spatialAo = composer.Resources.StorageBuffer(Name("ao-spatial"), RenderBufferExtent.Render,lifetime:options.Temporal?options.IntermediateLifetime:RenderResourceLifetime.Retained);
        var af = new RenderShaderBuilder(RenderShaderKind.Compute);
        var ad = af.Uniform("depthTolerance", options.SpatialDepthTolerance); var an = af.Uniform("normalCos", options.SpatialNormalCosine);
        Compute("ao-spatial", spatialAo, af.Build("screenAoSpatial", ScreenSpaceDenoise.AmbientOcclusion(af.Graph,
            af.Buffer("signal", rawAo, TextureFilter.Nearest), af.Buffer("guide", guide, TextureFilter.Nearest),
            af.Buffer("identity", identity, TextureFilter.Nearest), ad.Expression, an.Expression, options.ReuseSpatialCenterFetches)), ad, an);
        var rf = new RenderShaderBuilder();
        var rd = rf.Uniform("depthTolerance", options.SpatialDepthTolerance); var rn = rf.Uniform("normalCos", options.SpatialNormalCosine);
        var spatialReflection = Color("reflection-spatial", rawReflection, rf.Build("screenReflectionSpatial", ScreenSpaceDenoise.Reflection(rf.Graph,
            rf.Color("signal", rawReflection, TextureFilter.Nearest), rf.Buffer("guide", guide, TextureFilter.Nearest),
            rf.Buffer("identity", identity, TextureFilter.Nearest), rd.Expression, rn.Expression, options.ReuseSpatialCenterFetches)), rd, rn);

        var resolvedAo = spatialAo; var resolvedReflection = spatialReflection;
        ScreenSpaceEffectsHistories? histories = null;
        if (options.Temporal)
        {
            histories = new(composer.Resources.NumericHistory(Name("guide-history"), new(1, 0, 0, 0)),
                composer.Resources.NumericHistory(Name("identity-history")),
                composer.Resources.NumericHistory(Name("ao-history"), new(1, 0, 0, 0)), composer.Resources.History(Name("reflection-history")));
            ShaderTemporalSurface Surface(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> uv,
                out RenderShaderParameter<ShaderFloat> depthTolerance, out RenderShaderParameter<ShaderFloat> normalCos)
            {
                depthTolerance = shader.Uniform("depthTolerance", options.TemporalDepthTolerance);
                normalCos = shader.Uniform("normalCos", options.TemporalNormalCosine);
                return TemporalScreenSpaceEffects.Reproject(shader.Graph, shader.Motion("motion", scene.Motion),
                    shader.Graph.Sample(shader.Buffer("guide", guide, TextureFilter.Nearest), uv, shader.Graph.Constant(0f)),
                    shader.NumericHistory("oldGuide", histories.Guide), shader.NumericHistory("oldIdentity", histories.Identity),
                    depthTolerance.Expression, normalCos.Expression);
            }
            resolvedAo = composer.Resources.StorageBuffer(Name("ao-resolved"), RenderBufferExtent.Render);
            var ar = new RenderShaderBuilder(RenderShaderKind.Compute); var uv = ar.Graph.Input<ShaderFloat2>("uv");
            var currentAo = ar.Buffer("current", spatialAo, TextureFilter.Nearest);
            var aw = ar.Uniform("weight", options.AmbientOcclusionHistoryWeight);
            var aoSurface = Surface(ar, uv, out var at, out var ac);
            var a = TemporalScreenSpaceEffects.ResolveAmbientOcclusion(ar.Graph,
                ar.Graph.Sample(currentAo, uv, ar.Graph.Constant(0f)), currentAo, ar.NumericHistory("previous", histories.AmbientOcclusion),
                aoSurface, aw.Expression);
            Compute("ao-resolved", resolvedAo, ar.Build("screenAoResolved", a.Record), aw, at, ac);

            var rr = new RenderShaderBuilder(); var rw = rr.Uniform("weight", options.ReflectionHistoryWeight);
            var reflectionSurface = Surface(rr, rr.Graph.Input<ShaderFloat2>("uv"), out var rt, out var rc);
            var r = TemporalScreenSpaceEffects.ResolveReflection(rr.Graph, rr.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor),
                rr.Color("current", spatialReflection, TextureFilter.Nearest), rr.History("previous", histories.Reflection, TextureFilter.Nearest),
                reflectionSurface, rw.Expression);
            resolvedReflection = Color("reflection-resolved", spatialReflection, rr.Build("screenReflectionResolved", r.Record), rw, rt, rc);
            composer.Resources.StoreHistory(histories.Guide, guide); composer.Resources.StoreHistory(histories.Identity, identity);
            composer.Resources.StoreHistory(histories.AmbientOcclusion, resolvedAo); composer.Resources.StoreHistory(histories.Reflection, resolvedReflection);
        }

        var composite = new RenderShaderBuilder(); var cg = composite.Graph; var cuv = cg.Input<ShaderFloat2>("uv");
        var aoStrength = composite.Uniform("aoStrength", options.AmbientOcclusionStrength);
        var reflectionStrength = composite.Uniform("reflectionStrength", options.ReflectionStrength);
        var shaded = TemporalScreenSpaceEffects.ApplyAmbientOcclusion(cg, cg.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor),
            cg.Sample(composite.Buffer("ao", resolvedAo, TextureFilter.Nearest), cuv, cg.Constant(0f)), aoStrength.Expression);
        var output = Color("composite", scene.Color, composite.Build("screenComposite", TemporalScreenSpaceEffects.AddReflection(cg, shaded,
            cg.Sample(composite.Color("reflection", resolvedReflection, TextureFilter.Nearest), cuv, cg.Constant(0f)), reflectionStrength.Expression)),
            aoStrength, reflectionStrength);
        return new(prefix, options, scene, hierarchy, guide, identity, rawAo, spatialAo, resolvedAo,
            rawReflection, spatialReflection, resolvedReflection, histories, output, passes);
    }
}
