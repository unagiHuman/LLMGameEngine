using System.Collections.Generic;
using System.Linq;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxExplosion;

public sealed class ExplosionModule(string identity) : IRenderLiveModule, IRenderLiveParameters, IRenderLiveTargetProfile, IRenderLiveSourceInspection
{
    private readonly ExplosionLabScene scene = new(identity);
    public string SceneId => "world";
    public RenderTargetProfile Profile => new("windows-vfx-explosion", 1, "windows", ["forward-v1"], requiredFeatures: [
        "forward-premultiplied-hdr-v1", "forward-additive-hdr-v1", ColorPipelinePlan.ForwardMaterialFieldCapability,
        ColorPipelinePlan.ScopedHistoryCapability, MaterialShaderAuthoring.TransparentTemporalCapability,
        ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability]);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (scene.Particles is { } particles) yield return new(particles.PassId, particles.WithFrame(scene.Input(elapsed)));
        if (scene.Volume is { } volume) yield return new(volume.IntegratePass.Id, volume.WithValues(elapsed, scene.VolumeAmount(elapsed)));
    }
    public RenderLiveSourceInspection InspectSource() => new("Finite expanding fireball with rising broken smoke, warm embers and a ground shockwave",
        new Dictionary<string, double> { { "capacity", scene.Options.TotalCapacity }, { "emitterCount", scene.Options.Emitters.Count },
            { "atlasBytes", scene.Options.Emitters.Sum(e => (double)e.Atlas.LogicalBytes) }, { "volumeSteps", 16 },
            { "startSeconds", ExplosionVolume.StartSeconds }, { "fireEndSeconds", ExplosionVolume.StartSeconds + ExplosionVolume.FireDurationSeconds },
            { "smokeEndSeconds", 3.95 }, { "particleHistories", 2 }, { "viewHistories", 2 }, { "totalHistories", 4 } },
        new Dictionary<string, string> {
            { "geometry", "one globally sorted 128-slot GPU billboard stream; 64 smoke slots and 32 ember slots, 32 unused; ordinary CPU Line Renderer uploads for a thin shockwave" },
            { "volume", "16 ray segments in one bounded ellipsoid; four asymmetrically expanding lobes, eroding holes, white ignition and orange cooling; deterministic artistic density, no combustion simulation" },
            { "smoke", "original four-frame 64x64 procedural atlas, delayed births, expanding eroded billows, finite bounded curl and wind" },
            { "lighting", "finite warm Point Light on ordinary opaque floor and blocks; no particle collision or local-light shadows" },
            { "time", "one event at .65 seconds, volume ends1.85, embers end2.30, smoke ends3.95; no modulo or automatic repeat" },
            { "post", "HDR Forward, transparent Temporal .15, volume integration, explicit multiscale Bloom, Target Tone; volume after transparent smoke has approximate joint optics" },
            { "scope", "Windows CoreCLR/HDR Forward/GPU1; finite authored single explosion with caller supplied Scene; no gameplay hit detection, force, damage, rigidbody fragments or fluid solver" } });
}
