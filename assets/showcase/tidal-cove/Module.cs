using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Public game-side coastal scene with clock-only GPU wave, event and foam updates.</summary>
public sealed class TidalCoveLiveModule : IRenderLiveBackgroundModule, IRenderLiveParameters
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public TidalCoveLiveModule(string identity) { scene = new(identity); pipeline = new(scene); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
}

/// <summary>Separate mean-plane underwater view using the water-excluded Layer Color/Depth pair.</summary>
public sealed class TidalCoveUnderwaterLiveModule : IRenderLiveBackgroundModule, IRenderLiveParameters
{
    private readonly TidalCoveScene scene;
    private readonly TidalCovePipeline pipeline;
    public string SceneId => "world";
    public TidalCoveUnderwaterLiveModule(string identity)
    { scene = new(identity, underwater: true); pipeline = new(scene, underwater: true); }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed) => pipeline.Parameters(elapsed);
}
