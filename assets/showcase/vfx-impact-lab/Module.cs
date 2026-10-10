using System.Collections.Generic;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxImpact;
public sealed class ImpactModule(string identity) : IRenderLiveModule, IRenderLiveParameters, IRenderLiveTargetProfile, IRenderLiveSourceInspection
{
    private readonly ImpactLabScene scene = new(identity);
    public string SceneId => "world";
    public RenderTargetProfile Profile => new("windows-vfx-impact", 1, "windows", ["forward-v1"], requiredFeatures: ["forward-additive-hdr-v1"]);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    { if (scene.Vertices is not null) yield return new(scene.Geometry.PassId, scene.Input(elapsed)); }
    public RenderLiveSourceInspection InspectSource() => new("Two finite surface hits: tracer, sharp flash, unequal directional sparks and expanding rings",
        new Dictionary<string, double> { {"hitCount", 2}, {"sparksPerHit", 32}, {"ringSegments", 48}, {"vertexCapacity", 512}, {"start1Seconds", .65}, {"start2Seconds", 3}, {"finishedSeconds", 3.85}, {"histories", 0}, {"atlasBytes", 0} },
        new Dictionary<string, string> { {"geometry", "fixed GPU mesh with two connected rings, directional spark quads, flash and tracer"},
            {"time", "two finite hits at .65 and3.0 seconds; no modulo/repeat"}, {"appearance", "warm metal hit then cool energy hit, very short white ignition and unequal sparks"},
            {"depth", "target in front of an opaque metal plate; artistic horizontal floor kill at8cm, no general collision/bounce"},
            {"scope", "Windows CoreCLR HDR Forward GPU1; authored hit location/time, no gameplay damage or automatic Scene collision"} });
}
