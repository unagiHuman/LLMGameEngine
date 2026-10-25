using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// Game-side entry point. Edit Scene/Pipeline C# while the --watch host remains running.
public sealed class AureoleLiveModule : IRenderLiveBackgroundModule, IRenderLiveDeltaModule
{
    private readonly GraphicsShowcaseScene scene;
    public string SceneId => "world";
    public AureoleLiveModule(string identity) => scene = new(identity);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => GraphicsShowcasePipeline.Compose(composer, scene.Camera, scene.Lighting, scene.Environment);
}
