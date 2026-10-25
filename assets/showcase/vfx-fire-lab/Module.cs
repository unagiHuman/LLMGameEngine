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
    public RenderLiveSourceInspection InspectSource()=>new("Night campfire: fine flame sheets, volume base, smoke and embers",new Dictionary<string,double>
        {{"capacity",scene.Options.TotalCapacity},{"emitterCount",scene.Options.Emitters.Count},
         {"maximumSortedCapacity",GpuParticleEffectOptions.MaximumCapacity},{"atlasBytes",scene.Options.Emitters.Sum(e=>(double)e.Atlas.LogicalBytes)},
         {"particleComputePasses",8},{"transparentTemporalPasses",3},{"boundedVolumePasses",2},{"volumeSteps",scene.VolumeSteps},
         {"multiscaleBloomPasses",6},{"maximumBloomPrefilterLevel",1},{"heatPasses",1},{"targetTonePasses",1},
         {"declaredTotalPasses",21},{"declaredComputePasses",15},{"declaredBuffers",20},
         {"sharedNumericHistories",2},{"viewHistories",2},{"totalHistories",4},{"maximumPasses",24},{"maximumOwnedPipelineBytes",512*1024}},
        new Dictionary<string,string>{{"atlas","three straight RGBA Data/Linear/Clamp atlases: retained flame artwork at 128x128 with 16 frames, 64x64 torn smoke wisps and 32x32 ember streak"},
            {"shape","one 128-slot globally depth-sorted mesh; 64 flame, 32 ember and 32 smoke slots; long slow flame sheets around standing logs, bounded analytic curl with wind, stable identities and conservative union Bounds"},
            {"volume","sixteen ellipsoid-ray segments over six swept finite lanes, two-octave continuous 3D noise and erosion; emission/absorption clipped by same-view opaque Depth; ellipsoid y .04.. .60m with density taper ending .421m, upper flame supplied by sprite sheets; no combustion simulation"},
            {"lighting","PBR soil, standing fuel, coals, irregular stones and forest trunks receive a warm finite Point Light and weak moonlight; intensity follows remaining flame lifetime; no local-light shadow"},
            {"blend","one premultiplied particle family with per-emitter age curves, atlas and same-view soft intersection; smoke/volume joint optics are approximate because the volume composites after the resolved transparent layer"},
            {"time","fire and embers stop4; smoke stop5.2; all restart5.8; embers burst8; shared clock and one atomic packet"},
            {"temporal","direct image layer, history weight .20; global original-slot identity; shared particle Histories survive camera-only reset"},
            {"camera","volume recipe sweeps yaw -16 to +16 degrees over 12 seconds, distance 2.6m and eye y1.12m; FrameAt can hold particle time while moving Camera time independently"},
            {"post","Forward then transparent Temporal then two-pass volume then bounded same-view heat then explicit multiscale Bloom then Target Tone; volume owns no History; legacy Bloom unchanged"},
            {"save","initial Live Create uses an empty Material-ID Defaults library and owns zero atlas textures; draw-time SaveCurrent owns the three current atlases and accepted Material/light defaults for independent cold replay with all game bindings removed; existing 512KiB limit applies; GPU histories restart without a checkpoint"},
            {"assets","nine C# files, fire.json and two runtime RGBA gzip files; caller-owned 512x512 sRGB Repeat soil/bark textures with ten mips remain in the caller Scene and outside the owned Pipeline; copy the relative texture folder and recompile at its new location"},
            {"scope","Windows CoreCLR/HDR Forward/GPU1; artistic volume base and flame sheets with smoke flow; reference image remains a quality goal; bounded analytic curl is not iterative fluid advection; no indirect, GPU2 or other Target claim"}});
}
