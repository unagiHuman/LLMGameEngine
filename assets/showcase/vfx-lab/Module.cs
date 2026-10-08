using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxLab;

public sealed class VfxLabLiveModule : IRenderLiveModule,IRenderLiveParameters,IRenderLiveSourceInspection,IRenderLiveTargetProfile
{
    private readonly VfxLabScene scene;
    public string SceneId=>"world";
    public RenderTargetProfile Profile=>new("windows-vfx",1,"windows",["forward-v1"],requiredFeatures:["forward-additive-hdr-v1"]);
    public VfxLabLiveModule(string identity)=>scene=new(identity);
    public RenderSceneFrame Frame(float elapsed)=>scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)=>scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        // This demonstration deliberately restarts the finite burst with a rewind every three seconds.
        // The reusable authoring API itself contains no automatic periodic emitter or hidden clock.
        if(scene.Particles is {} particles)yield return new(particles.PassId,particles.WithTime(elapsed%3));
    }
    public RenderLiveSourceInspection InspectSource()=>new("GPU mesh sparks",
        new Dictionary<string,double>{{"capacity",scene.Options.Capacity},{"lifetimeSeconds",scene.Options.LifetimeSeconds},
            {"stateAndVertexBytes",scene.Options.LogicalStateAndVertexBytes},{"maximumDeltaSeconds",scene.Options.MaximumDeltaSeconds}},
        new Dictionary<string,string>{{"renderer","HDR Forward additive; read-only opaque depth; tetrahedral mesh"},
            {"clock","same-clock hold; explicit demonstration rewind every 3 seconds"},{"save","owned declaration/current clock; GPU state restarts cold"}});
}
