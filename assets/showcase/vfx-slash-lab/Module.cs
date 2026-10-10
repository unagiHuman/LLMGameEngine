using System.Collections.Generic;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxSlash;

public sealed class SlashModule(string identity) : IRenderLiveModule, IRenderLiveParameters, IRenderLiveTargetProfile, IRenderLiveSourceInspection
{
    private readonly SlashLabScene scene = new(identity);
    public string SceneId => "world";
    public RenderTargetProfile Profile => new("windows-vfx-slash", 1, "windows", ["forward-v1"], requiredFeatures: ["forward-additive-hdr-v1"]);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (scene.Vertices is not null) yield return new(scene.Ribbon.PassId, scene.Input(elapsed));
    }
    public RenderLiveSourceInspection InspectSource() => new("Three finite sword slashes with tapered connected ribbons, white blade lines, blue-violet edges and detached sparks",
        new Dictionary<string, double> { {"slashCount", 3}, {"segmentsPerSlash", 64}, {"vertexCapacity", 512},
            {"start1Seconds", .55}, {"start2Seconds", 2.3}, {"start3Seconds", 4.1}, {"tailSeconds", .22}, {"atlasBytes", 0}, {"histories", 0} },
        new Dictionary<string, string> {
            {"geometry", "three fixed-topology connected strips and finite sparks generated on GPU; a CPU-driven sword uses the same authored sweep"},
            {"appearance", "tapered crescent, narrow white cutting edge, blue and violet interior, short separated sparks; procedural material"},
            {"stage", "dark training stage and opaque target make the swing scale and depth readable"},
            {"post", "HDR Forward, explicit restrained multiscale Bloom and Target Tone"},
            {"time", "three finite events from .55 seconds, fully finished by4.86 seconds; no clock modulo or automatic repeat"},
            {"scope", "Windows CoreCLR/HDR Forward/GPU1; authored sword motion, no character animation attachment history, collision, damage or rigidbody sparks"} });
}
