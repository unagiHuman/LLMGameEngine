using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal sealed partial class TidalCovePipeline
{
    internal const string WaterTemporalEnvironment = "TIDAL_WATER_TEMPORAL";
    internal static bool ReadFineWaveTemporal() => Environment.GetEnvironmentVariable(WaterTemporalEnvironment) switch
    {
        null or "" or "Legacy" => false,
        "FineWave" or "Reflection" => true,
        _ => throw new InvalidOperationException("TIDAL_WATER_TEMPORAL: Expected Legacy, FineWave or Reflection.")
    };
    internal static bool ReadReflectionTemporal() => Environment.GetEnvironmentVariable(WaterTemporalEnvironment) switch
    {
        null or "" or "Legacy" or "FineWave" => false,
        "Reflection" => true,
        _ => throw new InvalidOperationException("TIDAL_WATER_TEMPORAL: Expected Legacy, FineWave or Reflection.")
    };
    internal static readonly TemporalNormalAppearanceOptions FineWaveTemporalNormalOptions = new()
    {
        FullConfidenceDistance = .01f, RejectionDistance = .04f,
        PreviousNormalErrorBound = PackedTemporalSurfaceHistory.NormalVectorErrorBound
    };
    internal static readonly TemporalReflectionAppearanceOptions FineWaveTemporalReflectionOptions = new()
    {
        FullConfidenceLobeScale = .5f, RejectionLobeScale = 2f, MinimumPerceptualRoughness = .02f,
        PreviousNormalErrorBound = PackedTemporalSurfaceHistory.NormalVectorErrorBound
    };
    private TemporalSurfaceHistoryComposition? fineWaveTemporal;
    private readonly List<RenderShaderParameter<ShaderFloat>> fineWaveGuideTimes = [];

    internal static ShaderExpr<ShaderBool> IsTemporalWater(ShaderGraphBuilder g, ShaderExpr<ShaderFloat4> identity)
    {
        // Identity is already checked by the shared guide/donor machinery. Keep finite values
        // observable before reducing to a mask; do not encode appearance in the exact ID channels.
        var checkedIdentity = g.Divide(identity, g.Constant(Vector4.One));
        g.EnsureNative(new("tidalTemporalWaterObject", ShaderValueType.Bool, ShaderSemantic.None,
            [new("v", ShaderValueType.Float4)], "v.w==1.0&&v.x==1.0&&v.y==0.0&&v.z==0.0",
            [ShaderStage.Compute], ["float32"]) { Source = new("<TidalFineWaveTemporal>", Symbol: "WaterObject") });
        return g.Call<ShaderBool>("tidalTemporalWaterObject", null, ShaderValue.From(checkedIdentity));
    }

    internal static ShaderExpr<ShaderFloat> FineWaveAppearanceConfidence(RenderShaderBuilder b,
        TemporalSurfaceAppearanceContext current)
    {
        var g = b.Graph;
        var colorConfidence = TemporalAppearanceAuthoring.ColorConfidence(b, current.CurrentColor, current.PreviousColor,
            new() { AbsoluteColorTolerance = .035f, RelativeColorTolerance = .2f, RejectionMultiplier = 3 });
        var identity = current.CurrentIdentity ?? throw new RenderContractException("TIDAL_TEMPORAL_IDENTITY_REQUIRED");
        var previousGuide = current.PreviousGuide ?? throw new RenderContractException("TIDAL_TEMPORAL_PREVIOUS_GUIDE_REQUIRED");
        var water = IsTemporalWater(g, identity);
        // Cold/background guide is canonical and produces confidence0. The geometry decision
        // remains authoritative; this response can only lower its chosen-guide history weight.
        var normalConfidence = g.When(water, g.Constant(1f), () =>
            TemporalAppearanceAuthoring.NormalConfidence(b, current.CurrentGuide, previousGuide, FineWaveTemporalNormalOptions));
        return g.Multiply(colorConfidence, normalConfidence);
    }

    // Explicit legacy mode retains the old history rejection. The opted-in CPU mesh
    // uses owner-completed vertices interpolated by the current raster triangle,
    // with a stricter appearance response for changing attached pores and necks.
    private ShaderExpr<ShaderFloat> ShoreFoamHistoryConfidence(RenderShaderBuilder b,
        TemporalSurfaceAppearanceContext current,ShaderExpr<ShaderFloat> confidence)
    {
        if(!scene.OpaqueShoreFoamClumps&&!scene.ActiveBreakerFoam&&!scene.IntegratedShoreFoam) return confidence;
        var g=b.Graph;
        var id=current.CurrentIdentity ?? throw new RenderContractException("TIDAL_TEMPORAL_IDENTITY_REQUIRED");
        ShaderExpr<ShaderBool> Match(uint objectId)
        {
            if(objectId==0)return g.Constant(false);
            var low=g.Subtract(g.Component(id,0),g.Constant((float)(objectId&65535u)));
            var high=g.Subtract(g.Component(id,1),g.Constant((float)(objectId>>16)));
            return g.Less(g.Add(g.Multiply(low,low),g.Multiply(high,high)),g.Constant(.25f));
        }
        // This first integration has no previous-world correspondence for the
        // moving contact line. Never reuse static-object motion for these caps.
        foreach(uint foamId in scene.IntegratedFoamObjectIds)
            confidence=g.Select(Match(foamId),g.Constant(0f),confidence);
        var shore=Match(scene.ShoreFoamObjectId);
        var same=g.Select(shore,g.Constant(true),g.Select(Match(scene.BreakerFoamObjectId),g.Constant(true),Match(scene.CoastalFoamSheetObjectId)));
        if(!ShoreFoamClumpRecipe.DeformationMotionEnabled)
            confidence=g.Select(shore,g.Constant(0f),confidence);
        // Current/previous HDR are the existing exact selected donor. This only
        // lowers the geometry-validated weight; it adds no sampler or History.
        // With the ordinary .56 HistoryWeight, stable closed foam is capped at
        // .308. Its changing porous contour can reject more strongly; water and
        // other objects retain their original appearance confidence.
        var strict=TemporalAppearanceAuthoring.ColorConfidence(b,current.CurrentColor,current.PreviousColor,
            new() {AbsoluteColorTolerance=.018f,RelativeColorTolerance=.10f,RejectionMultiplier=3.5f});
        var foamConfidence=g.Min(confidence,g.Scale(strict,g.Constant(.55f)));
        return g.Select(same,foamConfidence,confidence);
    }

    internal RenderColor ApplyWaterTemporal(RenderAuthoringComposer composer, RenderDeferredOutputs view,
        RenderColor merged, RenderStorageBuffer motion)
    {
        fineWaveGuideTimes.Clear(); fineWaveTemporal = null;
        var options = new TemporalSurfaceHistoryOptions { HistoryWeight = .56f, NormalCosThreshold = .8f, DeviceDepthTolerance = .002f };
        if (!ReadFineWaveTemporal())
        {
            var legacy = TemporalSurfaceHistoryAuthoring.Build(composer, view, merged, "tidal-temporal", motion, options,
                appearanceConfidence: (b, current) => ShoreFoamHistoryConfidence(b,current,TemporalAppearanceAuthoring.ColorConfidence(b,
                    current.CurrentColor, current.PreviousColor,
                    new() { AbsoluteColorTolerance = .035f, RelativeColorTolerance = .2f, RejectionMultiplier = 3 })));
            if (cameraLattice is not null)
            {
                composer.Resources.HistoryResetScope(legacy.SurfaceHistory, RenderHistoryResetScope.View);
                composer.Resources.HistoryResetScope(legacy.ColorHistory, RenderHistoryResetScope.View);
            }
            return legacy.Color;
        }

        bool reflection = ReadReflectionTemporal();
        var reflectionInputs = new Dictionary<RenderShaderBuilder, (ShaderExpr<ShaderFloat3> Position, ShaderExpr<ShaderFloat> Footprint)>();
        ShaderExpr<ShaderFloat3> GuideNormal(RenderShaderBuilder b, TemporalSurfaceGuideNormalContext current)
        {
            var g = b.Graph; var water = IsTemporalWater(g, current.CurrentIdentity);
            if (reflection)
            {
                // The footprint belongs to the same selected normal evaluation. Export it through
                // the conditional result rather than referring to an internal branch value later.
                var position = RenderViewShader.Reconstruct(g, current.Uv, current.DeviceDepth);
                g.EnsureNative(new("tidalTemporalPackNormalFootprint", ShaderValueType.Float4, ShaderSemantic.None,
                    [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("footprint", ShaderValueType.Float)],
                    "float4(n,footprint)", [ShaderStage.Compute], ["float32"]));
                ShaderExpr<ShaderFloat4> Pack(ShaderExpr<ShaderFloat3> selectedNormal, ShaderExpr<ShaderFloat> footprint)
                    => g.Call<ShaderFloat4>("tidalTemporalPackNormalFootprint", null, ShaderValue.From(selectedNormal), ShaderValue.From(footprint));
                var packed = g.When(water, Pack(current.GeometricNormal, g.Constant(0f)), () =>
                {
                    if (usesGeometryDetail)
                    {
                        var shared = (sharedWaterShading ?? throw new RenderContractException("TIDAL_TEMPORAL_SHARED_SHADING_REQUIRED"))
                            .Sample(b, current.Uv, "tidalTemporalShading");
                        return Pack(shared.Normal, shared.Footprint);
                    }
                    var detail = DetailNormal(b, position.WorldPosition, current.GeometricNormal, normalizeBaseNormal: true);
                    fineWaveGuideTimes.Add(detail.Time);
                    return Pack(detail.Normal, detail.Footprint);
                });
                g.EnsureNative(new("tidalTemporalUnpackNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
                    [new("v", ShaderValueType.Float4)], "v.xyz", [ShaderStage.Compute], ["float32"]));
                reflectionInputs.Add(b, (position.WorldPosition, g.Component(packed, 3)));
                return g.Call<ShaderFloat3>("tidalTemporalUnpackNormal", null, ShaderValue.From(packed));
            }
            var normal = g.When(water, current.GeometricNormal, () =>
            {
                if (usesGeometryDetail)
                    return (sharedWaterShading ?? throw new RenderContractException("TIDAL_TEMPORAL_SHARED_SHADING_REQUIRED"))
                        .Sample(b, current.Uv, "tidalTemporalShading").Normal;
                var position = RenderViewShader.Reconstruct(g, current.Uv, current.DeviceDepth);
                var detail = DetailNormal(b, position.WorldPosition, current.GeometricNormal, normalizeBaseNormal: true);
                fineWaveGuideTimes.Add(detail.Time);
                return detail.Normal;
            });
            return normal;
        }
        ShaderExpr<ShaderFloat> ReflectionAppearanceConfidence(RenderShaderBuilder b, TemporalSurfaceAppearanceContext current)
        {
            var g = b.Graph;
            var fineWave = FineWaveAppearanceConfidence(b, current);
            var identity = current.CurrentIdentity ?? throw new RenderContractException("TIDAL_TEMPORAL_IDENTITY_REQUIRED");
            var previousGuide = current.PreviousGuide ?? throw new RenderContractException("TIDAL_TEMPORAL_PREVIOUS_GUIDE_REQUIRED");
            var camera = current.MotionContext ?? throw new RenderContractException("TIDAL_TEMPORAL_MOTION_CONTEXT_REQUIRED");
            if (!reflectionInputs.TryGetValue(b, out var inputs)) throw new RenderContractException("TIDAL_TEMPORAL_REFLECTION_INPUT_REQUIRED");
            var water = IsTemporalWater(g, identity);
            var response = g.When(water, g.Constant(1f), () =>
            {
                var oldRay = RenderPreviousViewShader.IncidentDirectionAtUv(g, camera, current.HistoryUv);
                var ray = RenderViewShader.IncidentDirection(g, inputs.Position);
                var roughness = FilteredReflectionRoughness(g, inputs.Position, inputs.Footprint,
                    scene.Sky.Model.Parameters.SolarAngularRadiusRadians);
                return TemporalAppearanceAuthoring.ReflectionConfidence(b, current.CurrentGuide, previousGuide,
                    ray, oldRay.IncidentDirection, oldRay.Valid, roughness, FineWaveTemporalReflectionOptions);
            });
            return ShoreFoamHistoryConfidence(b,current,g.Multiply(fineWave, response));
        }
        ShaderExpr<ShaderFloat> FineWaveConfidence(RenderShaderBuilder b,TemporalSurfaceAppearanceContext current)
            => ShoreFoamHistoryConfidence(b,current,FineWaveAppearanceConfidence(b,current));
        fineWaveTemporal = TemporalSurfaceHistoryAuthoring.BuildWithGuideNormal(composer, view, merged,
            "tidal-temporal", GuideNormal, motion, options, reflection ? ReflectionAppearanceConfidence : FineWaveConfidence);
        if (cameraLattice is not null)
        {
            composer.Resources.HistoryResetScope(fineWaveTemporal.SurfaceHistory, RenderHistoryResetScope.View);
            composer.Resources.HistoryResetScope(fineWaveTemporal.ColorHistory, RenderHistoryResetScope.View);
        }
        if (fineWaveGuideTimes.Count != (usesGeometryDetail ? 0 : 2)) throw new InvalidOperationException("FineWave Temporal clock declarations disagree with shared or authored shading.");
        return fineWaveTemporal.Color;
    }

    internal IEnumerable<RenderLiveParameterUpdate> YieldTemporalUpdates(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed is < 0 or > 86400) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (fineWaveTemporal is null) yield break;
        if (usesGeometryDetail)
        {
            if (fineWaveGuideTimes.Count != 0) throw new InvalidOperationException("Shared Temporal shading must use the Signal clock only.");
            yield break;
        }
        if (fineWaveGuideTimes.Count != 2) throw new InvalidOperationException("FineWave Temporal clock count disagrees with the declared recipe.");
        yield return new(fineWaveTemporal.PackedPassId, fineWaveTemporal.PackedShader.WithParameter(fineWaveGuideTimes[0], elapsed));
        yield return new(fineWaveTemporal.ResolvePassId, fineWaveTemporal.ResolveShader.WithParameter(fineWaveGuideTimes[1], elapsed));
    }
}
