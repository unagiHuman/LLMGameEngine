using System.Collections.ObjectModel;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum ScreenReflectionTraceMode { Refined, Projected }
public enum ScreenReflectionFilterMode { Bilateral, Ggx }

/// <summary>Explicit reflection signal recipe. It neither selects a Probe nor adds reflection to the Scene.</summary>
public sealed record ScreenReflectionOptions(long StorageBufferBudget)
{
    public ScreenReflectionTraceMode Trace { get; init; } = ScreenReflectionTraceMode.Projected;
    public ScreenSurfaceGuideStorage GuideStorage { get; init; } = ScreenSurfaceGuideStorage.Image;
    public int Steps { get; init; } = 32;
    public int RefinementSteps { get; init; } = 4;
    public float MaxDistance { get; init; } = 8;
    public float Thickness { get; init; } = .12f;
    public float MaxRoughness { get; init; } = .55f;
    public bool Spatial { get; init; } = true;
    public ScreenReflectionFilterMode Filter { get; init; } = ScreenReflectionFilterMode.Bilateral;
    public int GgxSamples { get; init; } = 8;
    public float GgxSourceDistanceTolerance { get; init; } = .25f;
    public float GgxSourceNormalCosine { get; init; } = .8f;
    public float GgxMaxRadiusPixels { get; init; } = 32;
    public bool FilterReflectedSource { get; init; } = true;
    public bool ShareHitInformation { get; init; } = true;
    public bool Temporal { get; init; } = true;
    public bool ValidateReflectedSource { get; init; } = true;
    public bool ValidateReflectedPoint { get; init; } = true;
    public float TemporalSourcePixelTolerance { get; init; } = 1.5f;
    public float TemporalSourceDepthTolerance { get; init; } = .002f;
    public float SpatialDepthTolerance { get; init; } = .12f;
    public float SpatialNormalCosine { get; init; } = .95f;
    public float TemporalDepthTolerance { get; init; } = .002f;
    public float TemporalNormalCosine { get; init; } = .95f;
    public float HistoryWeight { get; init; } = .8f;
    internal void Validate()
    {
        ColorPipelineBuilder.ValidateStorageBudget(StorageBufferBudget);
        if (!Enum.IsDefined(Trace) || !Enum.IsDefined(GuideStorage) || !Enum.IsDefined(Filter)) throw new RenderContractException("SCREEN_REFLECTION_OPTIONS");
        if (Filter == ScreenReflectionFilterMode.Ggx)
        {
            if (!Spatial || !FilterReflectedSource || !ShareHitInformation) throw new RenderContractException("SCREEN_GGX_REQUIRES_SHARED_SOURCE");
            if (GgxSamples is not (8 or 16)) throw new RenderContractException("SCREEN_GGX_SAMPLES");
            if (!float.IsFinite(GgxSourceDistanceTolerance) || GgxSourceDistanceTolerance <= 0 || !Unit(GgxSourceNormalCosine)
                || !float.IsFinite(GgxMaxRadiusPixels) || GgxMaxRadiusPixels <= 0 || GgxMaxRadiusPixels > 256)
                throw new RenderContractException("SCREEN_GGX_SETTINGS");
        }
        if (Temporal && ValidateReflectedSource && ValidateReflectedPoint)
        {
            if (!ShareHitInformation) throw new RenderContractException("SCREEN_TEMPORAL_POINT_REQUIRES_SHARED_HITS");
            if (!float.IsFinite(TemporalSourcePixelTolerance) || TemporalSourcePixelTolerance <= 0 || TemporalSourcePixelTolerance > 64
                || !float.IsFinite(TemporalSourceDepthTolerance) || TemporalSourceDepthTolerance <= 0 || TemporalSourceDepthTolerance >= 1)
                throw new RenderContractException("SCREEN_TEMPORAL_POINT_SETTINGS");
        }
        if (Steps is < 8 or > 64) throw new RenderContractException("SCREEN_SSR_STEPS");
        if (RefinementSteps is < 1 or > 8) throw new RenderContractException("SCREEN_SSR_REFINEMENT_STEPS");
        if (!float.IsFinite(MaxDistance) || MaxDistance <= 0 || !float.IsFinite(Thickness) || Thickness <= 0 || Thickness >= MaxDistance
            || !float.IsFinite(MaxRoughness) || MaxRoughness <= 0 || MaxRoughness > 1) throw new RenderContractException("SCREEN_EFFECTS_REFLECTION_SETTINGS");
        if (!float.IsFinite(SpatialDepthTolerance) || SpatialDepthTolerance <= 0 || !Unit(SpatialNormalCosine)) throw new RenderContractException("SCREEN_EFFECTS_SPATIAL_SETTINGS");
        if (!float.IsFinite(TemporalDepthTolerance) || TemporalDepthTolerance <= 0 || TemporalDepthTolerance >= 1 || !Unit(TemporalNormalCosine)
            || !float.IsFinite(HistoryWeight) || HistoryWeight < 0 || HistoryWeight > TemporalScreenSpaceEffects.MaximumHistoryWeight) throw new RenderContractException("SCREEN_EFFECTS_TEMPORAL_SETTINGS");
    }
    private static bool Unit(float v) => float.IsFinite(v) && v >= 0 && v <= 1;
}

public sealed record ScreenReflectionHistories(RenderHistory Guide, RenderHistory Identity, RenderHistory Reflection, RenderHistory? ReflectedSource)
{
    /// <summary>Lossless ScreenReflectionHitRecord history for central reflected-point correspondence.</summary>
    public RenderHistory? ReflectedPoint { get; init; }
}

/// <summary>Public signal producers and actual Pass definitions. RGB is incident HDR; alpha is confidence, not opacity.</summary>
public sealed record ScreenReflectionCompositionPlan(IRenderScreenOutputs Source, ScreenReflectionOptions Options,
    RenderColor Raw, RenderColor Filtered, RenderColor Resolved, RenderStorageBuffer Guide, RenderStorageBuffer Identity,
    RenderStorageBuffer? ReflectedSource, ScreenReflectionHistories? Histories,
    IReadOnlyDictionary<string, ScreenSpaceEffectsPass> Passes)
{
    public RenderStorageBuffer? Hits { get; init; }

    /// <summary>Prepare a checked correspondence-threshold update for the public Temporal Pass.</summary>
    public RenderShaderDefinition WithTemporalPointSettings(float pixelTolerance, float deviceDepthTolerance)
    {
        if (!Options.Temporal || !Options.ValidateReflectedSource || !Options.ValidateReflectedPoint)
            throw new RenderContractException("SCREEN_TEMPORAL_POINT_REQUIRED");
        if (!float.IsFinite(pixelTolerance) || pixelTolerance <= 0 || pixelTolerance > 64
            || !float.IsFinite(deviceDepthTolerance) || deviceDepthTolerance <= 0 || deviceDepthTolerance >= 1)
            throw new RenderContractException("SCREEN_TEMPORAL_POINT_SETTINGS");
        var pass = Passes["resolved"];
        return pass.Definition.WithParameter(pass.Parameters["sourcePixels"], pixelTolerance)
            .WithParameter(pass.Parameters["sourceDepth"], deviceDepthTolerance);
    }

    /// <summary>Prepare one range-checked value update for the public GGX filtered Pass; no Cook is required.</summary>
    public RenderShaderDefinition WithGgxSettings(float sourceDistanceTolerance, float sourceNormalCosine, float maxRadiusPixels)
    {
        if (Options.Filter != ScreenReflectionFilterMode.Ggx) throw new RenderContractException("SCREEN_GGX_FILTER_REQUIRED");
        if (!float.IsFinite(sourceDistanceTolerance) || sourceDistanceTolerance <= 0
            || !float.IsFinite(sourceNormalCosine) || sourceNormalCosine < 0 || sourceNormalCosine > 1
            || !float.IsFinite(maxRadiusPixels) || maxRadiusPixels <= 0 || maxRadiusPixels > 256)
            throw new RenderContractException("SCREEN_GGX_SETTINGS");
        var pass = Passes["filtered"];
        return pass.Definition.WithParameter(pass.Parameters["sourceDistanceTolerance"], sourceDistanceTolerance)
            .WithParameter(pass.Parameters["sourceNormalCos"], sourceNormalCosine)
            .WithParameter(pass.Parameters["maxRadiusPixels"], maxRadiusPixels);
    }
}

public static class ScreenReflectionAuthoring
{
    /// <summary>
    /// Build a reflection-only signal using public Shader/Pass/Resource/History contracts.
    /// Current misses remain zero. The caller applies receiver response and chooses the fallback and blend.
    /// </summary>
    public static ScreenReflectionCompositionPlan Build(RenderAuthoringComposer composer, IRenderScreenOutputs scene,
        string prefix, ScreenReflectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(scene); ArgumentNullException.ThrowIfNull(options);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new RenderContractException("SCREEN_EFFECTS_PREFIX");
        if (scene.Color.Owner != composer.Resources || scene.Depth.Owner != composer.Resources || scene.Normal.Owner != composer.Resources
            || scene.Roughness.Owner != composer.Resources || scene.Motion.Owner != composer.Resources) throw new RenderContractException("COLOR_PLAN_OWNER");
        if (scene.Color.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
        options.Validate();
        if (options.GuideStorage == ScreenSurfaceGuideStorage.Buffer && scene is not RenderDeferredOutputs) throw new RenderContractException("SURFACE_BUFFER_REQUIRES_DEFERRED");
        composer.Resources.StorageBudget(options.StorageBufferBudget);
        string Name(string role) => prefix + "-" + role;
        var passes = new Dictionary<string, ScreenSpaceEffectsPass>(StringComparer.Ordinal);
        void Pass(string role, RenderShaderDefinition definition, params RenderShaderParameter<ShaderFloat>[] parameters)
            => passes.Add(role, new("user-" + Name(role), definition,
                new ReadOnlyDictionary<string, RenderShaderParameter<ShaderFloat>>(parameters.ToDictionary(p => p.Name, StringComparer.Ordinal))));
        void Compute(string role, RenderStorageBuffer output, RenderShaderDefinition definition, params RenderShaderParameter<ShaderFloat>[] parameters)
        { Pass(role, definition, parameters); composer.Compute(Name(role), output, definition); }
        RenderColor Color(string role, RenderColor input, RenderShaderDefinition definition, params RenderShaderParameter<ShaderFloat>[] parameters)
        { Pass(role, definition, parameters); return composer.Color(Name(role), input, definition); }
        ShaderSampled2D Normal(RenderShaderBuilder b) => options.GuideStorage == ScreenSurfaceGuideStorage.Buffer ? b.NormalBuffer("normal", scene.Normal) : b.Normal("normal", scene.Normal);
        ShaderSampled2D Roughness(RenderShaderBuilder b) => options.GuideStorage == ScreenSurfaceGuideStorage.Buffer ? b.RoughnessBuffer("roughness", scene.Roughness) : b.Roughness("roughness", scene.Roughness);
        ShaderScreenReflection Trace(RenderShaderBuilder b, out RenderShaderParameter<ShaderFloat>[] parameters)
        {
            var distance = b.Uniform("distance", options.MaxDistance); var thickness = b.Uniform("thickness", options.Thickness); var rough = b.Uniform("maxRoughness", options.MaxRoughness);
            parameters = [distance, thickness, rough];
            var color = b.Color("source", scene.Color, TextureFilter.Nearest); var depth = b.Depth("depth", scene.Depth); var normal = Normal(b); var roughness = Roughness(b);
            return options.Trace == ScreenReflectionTraceMode.Projected
                ? ScreenSpaceReflectionProjected.Trace(b.Graph, color, depth, normal, roughness, distance.Expression, thickness.Expression, rough.Expression, options.Steps, options.RefinementSteps)
                : ScreenSpaceReflectionQuality.TraceRefined(b.Graph, color, depth, normal, roughness, distance.Expression, thickness.Expression, rough.Expression, options.Steps, options.RefinementSteps);
        }
        var guide = composer.Resources.StorageBuffer(Name("guide"), RenderBufferExtent.Render);
        var gs = new RenderShaderBuilder(RenderShaderKind.Compute); var guv = gs.Graph.Input<ShaderFloat2>("uv");
        Compute("guide", guide, gs.Build("reflectionGuide", TemporalScreenSpaceEffects.SurfaceGuideRecord(gs.Graph,
            gs.Graph.SampleDepth(gs.Depth("depth", scene.Depth), guv), gs.Graph.SampleNormal(Normal(gs), guv))));
        var identity = composer.Resources.StorageBuffer(Name("identity"), RenderBufferExtent.Render);
        var ids = new RenderShaderBuilder(RenderShaderKind.Compute);
        Compute("identity", identity, ids.Build("reflectionIdentity", RenderMotionShader.SurfaceIdentity(ids.Graph, ids.Motion("motion", scene.Motion), ids.Graph.Input<ShaderFloat2>("uv"))));
        bool pointTemporal = options.Temporal && options.ValidateReflectedSource && options.ValidateReflectedPoint;
        bool needsSource = (options.Spatial && options.FilterReflectedSource && options.Filter != ScreenReflectionFilterMode.Ggx)
            || (options.Temporal && options.ValidateReflectedSource && !pointTemporal);
        RenderStorageBuffer? sharedHits = null;
        if ((needsSource || pointTemporal || options.Filter == ScreenReflectionFilterMode.Ggx) && options.ShareHitInformation)
        {
            sharedHits = composer.Resources.StorageBuffer(Name("hits"), RenderBufferExtent.Render);
            var traceShader = new RenderShaderBuilder(RenderShaderKind.Compute); var traced = Trace(traceShader, out var parameters);
            Compute("hits", sharedHits, traceShader.Build("reflectionHits", ScreenReflectionHitRecord.Encode(traceShader.Graph, traced)), parameters);
        }
        var rawShader = new RenderShaderBuilder(); RenderShaderParameter<ShaderFloat>[] traceParameters;
        ShaderScreenReflection hit;
        if (sharedHits is null) hit = Trace(rawShader, out traceParameters);
        else
        {
            traceParameters = [];
            hit = ScreenReflectionHitRecord.Decode(rawShader.Graph, rawShader.Buffer("hits", sharedHits, TextureFilter.Nearest),
                rawShader.Color("source", scene.Color, TextureFilter.Nearest), rawShader.Graph.Input<ShaderFloat2>("uv"));
        }
        var raw = Color("raw", scene.Color, rawShader.Build("reflectionRaw", TemporalScreenSpaceEffects.ReflectionRecord(rawShader.Graph, hit)), traceParameters);
        RenderStorageBuffer? sourceIdentity = null;
        if (needsSource)
        {
            sourceIdentity = composer.Resources.StorageBuffer(Name("hit-source"), RenderBufferExtent.Render);
            var hs = new RenderShaderBuilder(RenderShaderKind.Compute); var motion = hs.Motion("hitMotion", scene.Motion);
            RenderShaderParameter<ShaderFloat>[] sourceParameters; ShaderExpr<ShaderFloat2> hitUv; ShaderExpr<ShaderBool> hasHit;
            if (sharedHits is null)
            {
                var traced = Trace(hs, out sourceParameters); hitUv = traced.HitUv; hasHit = traced.Hit;
            }
            else
            {
                sourceParameters = [];
                var traced = ScreenReflectionHitRecord.Read(hs.Graph, hs.Buffer("hits", sharedHits, TextureFilter.Nearest), hs.Graph.Input<ShaderFloat2>("uv"));
                hitUv = traced.HitUv; hasHit = traced.Hit;
            }
            var id = RenderMotionShader.SurfaceIdentity(hs.Graph, motion, hitUv); var sourceMotion = RenderMotionShader.Sample(hs.Graph, motion, hitUv);
            Compute("hit-source", sourceIdentity, hs.Build("reflectionSource", ReflectionHistoryValidation.SourceRecord(hs.Graph, id, hasHit, sourceMotion.Valid)), sourceParameters);
        }
        var filtered = raw;
        if (options.Spatial)
        {
            var f = new RenderShaderBuilder();
            var signal = f.Color("signal", raw, TextureFilter.Nearest); var surfaceGuide = f.Buffer("guide", guide, TextureFilter.Nearest); var receiverId = f.Buffer("identity", identity, TextureFilter.Nearest);
            if (options.Filter == ScreenReflectionFilterMode.Ggx)
            {
                var distance = f.Uniform("sourceDistanceTolerance", options.GgxSourceDistanceTolerance);
                var normal = f.Uniform("sourceNormalCos", options.GgxSourceNormalCosine);
                var radius = f.Uniform("maxRadiusPixels", options.GgxMaxRadiusPixels);
                var expression = ReflectionSignalFilter.Ggx(f.Graph, signal, f.Color("source", scene.Color, TextureFilter.Nearest), Roughness(f),
                    surfaceGuide, receiverId, f.Buffer("hits", sharedHits!, TextureFilter.Nearest), distance.Expression, normal.Expression, radius.Expression, options.GgxSamples);
                filtered = Color("filtered", raw, f.Build("reflectionGgxFiltered", expression), distance, normal, radius);
            }
            else
            {
                var depth = f.Uniform("depthTolerance", options.SpatialDepthTolerance); var normal = f.Uniform("normalCos", options.SpatialNormalCosine);
                var expression = options.FilterReflectedSource
                    ? ReflectionSignalFilter.Reflection(f.Graph, signal, surfaceGuide, receiverId, f.Buffer("hitSource", sourceIdentity!, TextureFilter.Nearest), depth.Expression, normal.Expression)
                    : ScreenSpaceDenoise.Reflection(f.Graph, signal, surfaceGuide, receiverId, depth.Expression, normal.Expression);
                filtered = Color("filtered", raw, f.Build("reflectionFiltered", expression), depth, normal);
            }
        }
        var resolved = filtered; ScreenReflectionHistories? histories = null;
        if (options.Temporal)
        {
            histories = new(composer.Resources.NumericHistory(Name("guide-history"), new(1, 0, 0, 0)), composer.Resources.NumericHistory(Name("identity-history")),
                composer.Resources.History(Name("reflection-history")), !options.ValidateReflectedSource || pointTemporal ? null : composer.Resources.NumericHistory(Name("hit-source-history")))
            { ReflectedPoint = pointTemporal ? composer.Resources.NumericHistory(Name("hit-point-history")) : null };
            var t = new RenderShaderBuilder(); var uv = t.Graph.Input<ShaderFloat2>("uv");
            var depth = t.Uniform("depthTolerance", options.TemporalDepthTolerance); var normal = t.Uniform("normalCos", options.TemporalNormalCosine); var weight = t.Uniform("weight", options.HistoryWeight);
            var motion = t.Motion("motion", scene.Motion);
            var currentGuide = t.Buffer("guide", guide, TextureFilter.Nearest);
            var oldGuide = t.NumericHistory("oldGuide", histories.Guide); var oldIdentity = t.NumericHistory("oldIdentity", histories.Identity);
            var receiver = TemporalScreenSpaceEffects.Reproject(t.Graph, motion,
                t.Graph.Sample(currentGuide, uv, t.Graph.Constant(0f)), oldGuide, oldIdentity, depth.Expression, normal.Expression);
            RenderShaderParameter<ShaderFloat>[] pointParameters = [];
            if (pointTemporal)
            {
                var pixels = t.Uniform("sourcePixels", options.TemporalSourcePixelTolerance);
                var sourceDepth = t.Uniform("sourceDepth", options.TemporalSourceDepthTolerance);
                var currentHit = ScreenReflectionHitRecord.Read(t.Graph, t.Buffer("hits", sharedHits!, TextureFilter.Nearest), uv);
                receiver = ReflectionHistoryValidation.RequirePoint(t.Graph, receiver, currentHit, t.NumericHistory("oldHits", histories.ReflectedPoint!),
                    currentGuide, oldGuide, oldIdentity, motion, pixels.Expression, sourceDepth.Expression, normal.Expression);
                pointParameters = [pixels, sourceDepth];
            }
            else if (options.ValidateReflectedSource) receiver = ReflectionHistoryValidation.RequireSource(t.Graph, receiver,
                t.Graph.Sample(t.Buffer("hitSource", sourceIdentity!, TextureFilter.Nearest), uv, t.Graph.Constant(0f)), t.NumericHistory("oldHitSource", histories.ReflectedSource!));
            var temporal = TemporalScreenSpaceEffects.ResolveReflection(t.Graph, t.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor),
                t.Color("current", filtered, TextureFilter.Nearest), t.History("previous", histories.Reflection, TextureFilter.Nearest), receiver, weight.Expression);
            resolved = Color("resolved", filtered, t.Build("reflectionResolved", temporal.Record), [depth, normal, weight, ..pointParameters]);
            composer.Resources.StoreHistory(histories.Guide, guide); composer.Resources.StoreHistory(histories.Identity, identity);
            if (histories.ReflectedPoint is not null) composer.Resources.StoreHistory(histories.ReflectedPoint, sharedHits!);
            composer.Resources.StoreHistory(histories.Reflection, resolved); if (histories.ReflectedSource is not null) composer.Resources.StoreHistory(histories.ReflectedSource, sourceIdentity!);
        }
        return new(scene, options, raw, filtered, resolved, guide, identity, sourceIdentity, histories,
            new ReadOnlyDictionary<string, ScreenSpaceEffectsPass>(passes)) { Hits = sharedHits };
    }
}
