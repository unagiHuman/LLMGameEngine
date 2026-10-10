using System.Collections.Generic;
using System.Linq;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxMagic;

public sealed class MagicModule(string identity) : IRenderLiveModule, IRenderLiveParameters, IRenderLiveTargetProfile, IRenderLiveSourceInspection
{
    private readonly MagicLabScene scene = new(identity);
    public string SceneId => "world";
    // The public recipe already owns Bloom; the Target only appends its normal Tone pass.
    public RenderTargetProfile Profile => new("windows-vfx-magic", 1, "windows", ["forward-v1"], requiredFeatures: ["forward-premultiplied-hdr-v1",
        ColorPipelinePlan.ForwardMaterialFieldCapability, ColorPipelinePlan.ScopedHistoryCapability, MaterialShaderAuthoring.TransparentTemporalCapability,
        ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability]);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (scene.Particles is { } particles) yield return new(particles.PassId, particles.WithFrame(scene.Input(elapsed)));
    }
    public RenderLiveSourceInspection InspectSource() => new("Finite magic shot: blue-white core, violet afterglow and timed impact",
        new Dictionary<string, double> { {"capacity", scene.Options.TotalCapacity}, {"activePartitions", 112}, {"emitterCount", 3},
            {"coreCapacity", 16}, {"trailCapacity", 64}, {"impactCapacity", 32}, {"atlasBytes", scene.Options.Emitters.Sum(e => (double)e.Atlas.LogicalBytes)},
            {"shotStartSeconds", MagicLabScene.ShotStart}, {"shotDurationSeconds", MagicLabScene.ShotDuration}, {"impactSeconds", MagicLabScene.ImpactTime},
            {"finishedSeconds", MagicLabScene.FinishedTime}, {"trailRate", 60}, {"trailLifeSeconds", .65}, {"impactBurst", 24},
            {"particleComputePasses", 8}, {"transparentTemporalPasses", 3}, {"multiscaleBloomPasses", 6}, {"targetTonePasses", 1},
            {"declaredTotalPasses", 18}, {"declaredComputePasses", 14}, {"declaredBuffers", 19}, {"totalHistories", 4}, {"maximumPasses", 24} },
        new Dictionary<string, string> { {"shape", "one identity-World 128-slot globally sorted premultiplied mesh; 112 partition slots plus 16 dead padding slots"},
            {"path", "core uses the ballistic coefficients of one quadratic Bezier; trail samples the same bounded path at each birth clock and leaves the birth location stationary"},
            {"time", "one shot starts .45s, arrives 2.05s, trail stops at arrival, impact burst24 at arrival and all authored particles expire by 2.85s; no modulo or automatic repeat"},
            {"appearance", "blue-white core, blue/violet particle afterglow and blue radial burst; three small owned procedural Data atlases"},
            {"lighting", "blue Point Light follows one authored shot position and a separate finite impact pulse; ordinary PBR floor/target/box; no local shadow"},
            {"post", "HDR Forward then direct transparent Temporal3 then explicit multiscale Bloom6 then Target Tone; no second Target Bloom"},
            {"camera", "camera sweeps -10 to +15 degrees from .25s to3.2s while the whole trajectory stays framed; effect time never loops"},
            {"save", "SaveCurrent after accepted Draw owns the actual three atlas/default bindings; new owner reconstructs the finite schedule without a GPU checkpoint"},
            {"scope", "Windows CoreCLR/HDR Forward/GPU1; scheduled presentation-only impact, no Scene collision, connected ribbon, homing, GPU2 or fluid simulation"} });
}
