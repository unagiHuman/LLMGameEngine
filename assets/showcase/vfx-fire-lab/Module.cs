using System.Collections.Generic;
using System.Linq;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxFire;

public sealed class FireModule(string identity):IRenderLiveModule,IRenderLiveParameters,IRenderLiveTargetProfile,IRenderLiveSourceInspection
{
    private readonly CampfireLabScene scene=new(identity,volume:true,flow:true);
    public string SceneId=>"world";
    // Bloom is already authored after the layer resolve; omit the optional Target Bloom to avoid running it twice.
    public RenderTargetProfile Profile=>new("windows-vfx-fire",1,"windows",["forward-v1"],requiredFeatures:["forward-premultiplied-hdr-v1",
        ColorPipelinePlan.ForwardMaterialFieldCapability,ColorPipelinePlan.ScopedHistoryCapability,MaterialShaderAuthoring.TransparentTemporalCapability,
        ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability]);
    public RenderSceneFrame Frame(float elapsed)=>scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer)=>scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if(scene.Particles is {} particles)yield return new(particles.PassId,particles.WithFrame(scene.Input(elapsed)));
        if(scene.Volume is {} volume)yield return new(volume.IntegratePass.Id,volume.WithValues(elapsed,scene.HeatAmount(elapsed)));
        if(scene.Heat is {} heat)yield return new(heat.PassId,heat.WithValues(elapsed,scene.HeatAmount(elapsed)));
    }
    public RenderLiveSourceInspection InspectSource()=>new("GPU campfire: volume flame, flowing smoke and embers",new Dictionary<string,double>
        {{"capacity",scene.Options.TotalCapacity},{"emitterCount",scene.Options.Emitters.Count},
         {"maximumSortedCapacity",GpuParticleEffectOptions.MaximumCapacity},{"atlasBytes",scene.Options.Emitters.Sum(e=>(double)e.Atlas.LogicalBytes)},
         {"particleComputePasses",8},{"transparentTemporalPasses",3},{"boundedVolumePasses",2},{"volumeSteps",scene.VolumeSteps},
         {"multiscaleBloomPasses",6},{"maximumBloomPrefilterLevel",1},{"heatPasses",1},{"targetTonePasses",1},
         {"declaredTotalPasses",21},{"declaredComputePasses",15},{"declaredBuffers",20},
         {"sharedNumericHistories",2},{"viewHistories",2},{"totalHistories",4},{"maximumPasses",24},{"maximumOwnedPipelineBytes",512*1024}},
        new Dictionary<string,string>{{"atlas","three straight RGBA Data/Linear/Clamp atlases: transparent 4x4 flame placeholder, 16 torn smoke wisps and a small ember; imported flame artwork remains in the default recipe"},
            {"shape","one 128-slot globally depth-sorted mesh; 64 hidden flame controls, 32 ember and 32 smoke slots; bounded analytic curl displacement with wind; stable identities and conservative union Bounds"},
            {"volume","sixteen actual ellipsoid-ray segments over three asymmetric rising 3D tongues and a warm inner core; emission/absorption clipped by same-view opaque Depth, bottom .10m and upper 1.12m; no combustion simulation"},
            {"lighting","PBR floor, fuel, coals and wall receive a warm finite Point Light; its intensity follows finite flame controls; no local-light shadow"},
            {"blend","one premultiplied particle family with per-emitter age curves, atlas and same-view soft intersection; smoke/volume joint optics are approximate because the volume composites after the resolved transparent layer"},
            {"time","fire and embers stop4; smoke stop5.2; all restart5.8; embers burst8; shared clock and one atomic packet"},
            {"temporal","direct image layer, history weight .20; global original-slot identity; shared particle Histories survive camera-only reset"},
            {"camera","volume recipe sweeps yaw -60 to +60 degrees over 12 seconds; FrameAt can hold particle time while moving Camera time independently; default recipe retains the prior Camera"},
            {"post","Forward then transparent Temporal then two-pass volume then bounded same-view heat then explicit multiscale Bloom then Target Tone; volume owns no History; legacy Bloom unchanged"},
            {"save","initial Live Create uses an empty Material-ID Defaults library and owns zero atlas textures; draw-time SaveCurrent owns the three current atlases and accepted Material/light defaults for independent cold replay with all game bindings removed; existing 512KiB limit applies; GPU histories restart without a checkpoint"},
            {"scope","Windows CoreCLR/HDR Forward/GPU1; artistic volume flame and smoke flow; bounded analytic curl displacement is not iterative fluid advection; no indirect, GPU2 or other Target claim"}});
}
