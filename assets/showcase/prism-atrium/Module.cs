using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.PrismAtrium;

/// <summary>Game-side PRISM ATRIUM entry point for the public CoreCLR Live authoring host.</summary>
public sealed class PrismAtriumLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumLiveModule(string identity) => scene = new(identity);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.Camera, scene.Lighting, scene.Sky, scene.Environment,
            imageGuides: true, reuseSpatialCenter: true);
}

/// <summary>Same optimized public recipe, with a deterministic eye-height walk and yaw/pitch.</summary>
public sealed class PrismAtriumFirstPersonLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumFirstPersonLiveModule(string identity) => scene = new(identity, firstPerson: true);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.ShadowSelectionCamera, scene.Lighting, scene.Sky, scene.Environment,
            imageGuides: true, reuseSpatialCenter: true);
}

/// <summary>Explicit packed cloud lighting volume, atmosphere transmission and named world Shadow with a moving Eye.</summary>
public sealed class PrismAtriumCloudLightingLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumCloudLightingLiveModule(string identity) => scene = new(identity, firstPerson: true);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.ShadowSelectionCamera, scene.Lighting, scene.Sky, scene.Environment,
            imageGuides: true, reuseSpatialCenter: true, cloudLightingLut: true);
}

/// <summary>Same Scene and effects, with direct full-resolution atmosphere/cloud integration for comparison.</summary>
public sealed class PrismAtriumReferenceLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumReferenceLiveModule(string identity) => scene = new(identity);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.Camera, scene.Lighting, scene.Sky, scene.Environment, optimized: false);
}

/// <summary>Same low-resolution recipe, retaining two transport dispatches for timing comparison.</summary>
public sealed class PrismAtriumSplitTransportLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumSplitTransportLiveModule(string identity) => scene = new(identity);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.Camera, scene.Lighting, scene.Sky, scene.Environment, pairTransport: false);
}

/// <summary>Use the public same-G-buffer guide images without the numerical guide copy.</summary>
public sealed class PrismAtriumImageGuidesLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumImageGuidesLiveModule(string identity) => scene = new(identity);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.Camera, scene.Lighting, scene.Sky, scene.Environment, imageGuides: true);
}

/// <summary>Keep nine spatial taps and share their already-fetched center records.</summary>
public sealed class PrismAtriumSpatialCenterLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumSpatialCenterLiveModule(string identity) => scene = new(identity);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.Camera, scene.Lighting, scene.Sky, scene.Environment,
            imageGuides: true, reuseSpatialCenter: true);
}

/// <summary>Explicit conditional fetch comparison; sample counts and signal contracts stay the same.</summary>
public sealed class PrismAtriumConditionalLiveModule : IRenderLiveModule
{
    private readonly PrismAtriumScene scene;
    public string SceneId => "world";
    public PrismAtriumConditionalLiveModule(string identity) => scene = new(identity);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)
        => PrismAtriumPipeline.Compose(composer, scene.Camera, scene.Lighting, scene.Sky, scene.Environment,
            imageGuides: true, reuseSpatialCenter: true, conditionalFetches: true);
}
