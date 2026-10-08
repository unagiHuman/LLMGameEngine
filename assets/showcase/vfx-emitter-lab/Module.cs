using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxEmitters;

public abstract class EmitterLabModule : IRenderLiveModule,IRenderLiveParameters,IRenderLiveTargetProfile,IRenderLiveSourceInspection
{
    private readonly EmitterLabScene scene;
    protected EmitterLabModule(string identity,EmitterExample example)=>scene=new(identity,example);
    public string SceneId=>"world";
    public RenderTargetProfile Profile=>new("windows-vfx",1,"windows",["forward-v1"],requiredFeatures:["forward-additive-hdr-v1"]);
    public RenderSceneFrame Frame(float elapsed)=>scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)=>scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {if(scene.Emitter is {} emitter)yield return new(emitter.PassId,emitter.WithFrame(scene.Input(elapsed)));}
    public RenderLiveSourceInspection InspectSource()=>new(scene.Example+" finite GPU emitter",
        new Dictionary<string,double>{{"capacity",scene.Options.Capacity},{"rate",scene.Options.Rate},{"lifetimeSeconds",scene.Options.LifetimeSeconds},
            {"logicalStateAndVertexBytes",scene.Options.LogicalStateAndVertexBytes},{"maximumSections",GpuParticleEmitterOptions.MaximumSections}},
        new Dictionary<string,string>{{"space","world birth positions with identity Instance.World"},{"overflow","replace oldest scheduled birth at ordinal % capacity"},
            {"controls","rate/burst; stop2s/resume3s; move3.5s/burst4s; kill5s/start5.5s; pause2.5..3 host seconds"},
            {"save","finite schedule/clock/epoch; analytical cold reconstruction, no GPU checkpoint"}});
}
public sealed class SparksModule(string identity):EmitterLabModule(identity,EmitterExample.Sparks);
public sealed class RainModule(string identity):EmitterLabModule(identity,EmitterExample.Rain);
public sealed class DustModule(string identity):EmitterLabModule(identity,EmitterExample.Dust);
