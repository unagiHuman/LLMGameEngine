using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.Lightning;

public sealed class LightningModule(string identity) : IRenderLiveModule, IRenderLiveTargetProfile, IRenderLiveSourceInspection
{
    private readonly LightningLabScene scene = new(identity);
    public string SceneId => "world";
    public RenderTargetProfile Profile => new("windows-lightning", 1, "windows", ["forward-v1"], requiredFeatures: ["forward-additive-hdr-v1"]);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => scene.Compose(composer);
    public RenderLiveSourceInspection InspectSource() => new("Two finite branched lightning strikes with leaders, restrikes, ground arcs, ballistic spark streaks and synchronized illumination",
        new Dictionary<string, double> { {"strikeEvents", 2}, {"mainPoints", 35}, {"branchesPerStrike", 6}, {"sparkStreaks", 20}, {"histories", 0} },
        new Dictionary<string, string> {
            {"api", "RenderLineDefinition builds camera-facing white channels / blue halos and fixed-ground impact arcs"},
            {"clock", "Explicit finite events at .7 and 3.25 seconds; strikes after .22 seconds; inactive before / after each 1.5-second event"},
            {"appearance", "Dark stone stage, stepped leader, white-blue flash, two restrikes, expanding contact ring and warm sparks, explicit multiscale Bloom"},
            {"update", "All mesh and material candidates are generated before one atomic Scene edit. Scalar gains and light values update without Material re-Cook"},
            {"scope", "Windows CoreCLR Forward GPU1; CPU-authored point lines / ballistic streaks with ordinary mesh uploads; finite presentation, no physical electrical solver"} });
}
