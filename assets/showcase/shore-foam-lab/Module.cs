using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.ShoreFoamLab;

/// <summary>A single metre-scale swash; real closed foam geometry, ordinary public rendering contracts.</summary>
public sealed class ShoreFoamLiveModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule,
    IRenderLiveTargetProfile, IRenderLiveView, IRenderLiveSourceInspection
{
    private readonly ShoreFoamScene scene;
    private readonly ShoreFoamPipeline pipeline;
    public string SceneId => "world";
    public RenderTargetProfile Profile => ShoreFoamPipeline.Profile;
    public ShoreFoamLiveModule(string identity)
    {
        pipeline = new();
        scene = new(identity, pipeline);
    }
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => pipeline.Compose(composer);
    public void SetViewCamera(ForwardCamera camera) => scene.SetViewCamera(camera);
    public RenderLiveSourceInspection InspectSource() => scene.Inspect();
}
