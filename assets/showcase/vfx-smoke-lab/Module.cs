using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxSmoke;

public sealed class SmokeModule(string identity):IRenderLiveModule,IRenderLiveParameters,IRenderLiveTargetProfile,IRenderLiveSourceInspection
{
    private readonly SmokeLabScene scene=new(identity,new(){InterpolatedAppearance=true,TemporalAppearance=true,
        Emitter=new GpuBillboardParticleOptions().Emitter with{PackStateHistory=true}},
        directTemporalLayer:Environment.GetEnvironmentVariable("ENGINE_VFX_SMOKE_DIRECT_LAYER")!="0");
    public string SceneId=>"world";
    public RenderTargetProfile Profile=>new("windows-vfx",1,"windows",["forward-v1"],requiredFeatures:["forward-premultiplied-hdr-v1",
        ColorPipelinePlan.ForwardMaterialFieldCapability,ColorPipelinePlan.ScopedHistoryCapability,MaterialShaderAuthoring.TransparentTemporalCapability]);
    public RenderSceneFrame Frame(float elapsed)=>scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)=>scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {if(scene.Particles is {} particles)yield return new(particles.Emitter.PassId,particles.WithFrame(scene.Input(elapsed)));}
    public RenderLiveSourceInspection InspectSource()=>new("Bounded GPU billboard smoke",new Dictionary<string,double>
        {{"capacity",scene.Options.Emitter.Capacity},{"maximumSortedCapacity",GpuBillboardParticleOptions.MaximumSortedCapacity},
         {"rate",scene.Options.Emitter.Rate},{"lifetimeSeconds",scene.Options.Emitter.LifetimeSeconds},{"atlasFrames",16},{"softDistanceMetres",.15},
         {"transparentTemporalPasses",scene.DirectTemporalLayer?3:4}},
        new Dictionary<string,string>{{"geometry","Camera-facing quads; runtime View includes roll"},{"sort","stable GPU depth rank; 128-slot maximum"},
            {"blend","explicit premultiplied HDR; GPU snapshot of opaque Depth; same-ray soft distance in metres"},{"time","interpolated atlas frames; continuous age coverage fade"},
            {"temporal","stable-slot previous point and accepted Camera; overlap rejects History; View reset preserves particle state"},
            {"temporalLayer",scene.DirectTemporalLayer?"direct same-View image; no full-size layer import":"explicit layer import for comparison"},
            {"save","finite control input; packed 2-state plus 2-View History; analytical cold replay; no GPU checkpoint"}});
}
