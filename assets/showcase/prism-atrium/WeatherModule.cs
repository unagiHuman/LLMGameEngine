using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.PrismAtrium;

/// <summary>Opt-in public weather recipe: moving first-person Camera, retained XYZ cloud lighting, selected-Sun
/// ground/geometry Shadow and three low-resolution S/T/world-anchor histories. Cloud density is static-world.</summary>
public sealed class PrismAtriumWeatherLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumWeatherLiveModule(string identity) => scene = new(identity, firstPerson: true);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.ShadowSelectionCamera, scene.Lighting, scene.Sky, scene.Environment,
            imageGuides: true, reuseSpatialCenter: true, cloudLightingLut: true, cloudGroundShadow: true, cloudTemporal: true);
}
