using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.RenderLine;

public sealed class LineModule(string identity) : IRenderLiveModule, IRenderLiveTargetProfile, IRenderLiveSourceInspection
{
    private readonly LineLabScene scene = new(identity);
    public string SceneId => "world";
    public RenderTargetProfile Profile => new("windows-line-renderer", 1, "windows", ["forward-v1"], requiredFeatures: ["forward-additive-hdr-v1"]);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => scene.Compose(composer);
    public RenderLiveSourceInspection InspectSource() => new("Dynamic point-list lines: a varying-width wave, round-corner lightning and a closed transformed ring",
        new Dictionary<string, double> { {"lineCount", 3}, {"wavePoints", 33}, {"boltPoints", 7}, {"ringPoints", 64}, {"histories", 0} },
        new Dictionary<string, string> {
            {"api", "Engine.Rendering.Vulkan.RenderLineDefinition: point list, width/color curves, View/FixedNormal, loop, Stretch/Tile UV, caps/corners"},
            {"update", "CPU constructs arbitrary immutable point lists and mesh candidates; one atomic Scene edit installs owned geometry and length uniforms, without Material re-Cook"},
            {"coordinate", "world points or local points baked with WithTransform; identity instance preserves world-metre width"},
            {"appearance", "cyan/violet varying-width wave, violet rounded lightning, gold fixed-plane closed line, explicit Bloom and opaque depth"},
            {"scope", "Windows CoreCLR/Forward/GPU1; ordinary CPU mesh uploads, no automatic trail history or GPU particle simulation"} });
}
