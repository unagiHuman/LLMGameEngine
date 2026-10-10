using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxFire;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const string VfxCampfireScopeFeature=ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability;
    private static RenderTargetProfile VfxCampfireProfile()=>new("windows-vfx-campfire",1,"windows",["forward-v1"],
        requiredFeatures:["forward-premultiplied-hdr-v1",ColorPipelinePlan.ForwardMaterialFieldCapability,
            ColorPipelinePlan.ScopedHistoryCapability,MaterialShaderAuthoring.TransparentTemporalCapability,VfxCampfireScopeFeature]);
    private static RenderDeviceCapabilities VfxCampfireFacts()=>new("declared campfire fixture","1.3",true,true,true,true,true,
        8,128u*1024*1024,1024,256,"D32_SFLOAT",false,
        features:["forward-premultiplied-hdr-v1",MaterialShaderAuthoring.TransparentTemporalCapability,VfxCampfireScopeFeature]);

    private static int VfxCampfireRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false,heatOnly=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(args[i]=="--heat-only"){heatOnly=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        string product=RuntimeFeature.IsDynamicCodeSupported?Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")
            :Environment.ProcessPath??throw new RenderContractException("VERIFY_CAMPFIRE_PRODUCT_MISSING");
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,
            HostPath=Environment.ProcessPath!,BuildHash=Hash(File.ReadAllBytes(product))};
        try
        {
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"),null,ShaderCookReflectionEncoding.CompactJson);var job=new RenderAuthoringJob(cooker);
            Check("campfire-explicit-compact-reflection",cooker.ReflectionEncoding==ShaderCookReflectionEncoding.CompactJson,
                "Full Campfire owned/cold checks explicitly use the same compact reflection encoding as Live; the engine's default CompilerJson setting is retained.");
            if(!heatOnly)VfxCampfireCpu(job,output,cooker);cooker.BeginJob();VfxHeatCpu(job,output);
            if(gpu)
            {
                if(!heatOnly){cooker.BeginJob();VfxCampfireGpu(job,options["--shaders"],output,report);}
                cooker.BeginJob();VfxHeatGpu(job,options["--shaders"],output,report);report.GpuStatus="passed";
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static float VfxCampfireHeatReference(CampfireLabScene scene,float time)
    {
        var births=VfxCompositeReference(scene.Options,scene.Controller.Frame());var flame=scene.Options.Emitters[0].Geometry.Emitter;
        int count=births.Count(b=>b is{} p&&p.Emitter==0&&time>=p.Time&&time-p.Time<flame.LifetimeSeconds);
        return Math.Clamp(count/(flame.Rate*flame.LifetimeSeconds),0,1);
    }
    private static float VfxCampfireLightReference(float time,float heat)
        =>2.4f*heat*(.85f+.08f*MathF.Sin(6.7f*time)+.045f*MathF.Sin(11.3f*time+.8f)+.025f*MathF.Sin(17.1f*time+2.1f));

    private static void VfxCampfireCpu(RenderAuthoringJob job,string output,ShaderDevelopmentCooker? cooker=null)
    {
        var scene=new CampfireLabScene(new string('a',64));var options=scene.Options;
        Check("campfire-three-partition-recipe",options.TotalCapacity==128&&options.Emitters.Select(e=>e.Id).SequenceEqual(["flame","embers","smoke"])
            &&options.Emitters.Select(e=>e.Geometry.Emitter.Capacity).SequenceEqual([64,32,32])&&options.SlotOffset(0)==0&&options.SlotOffset(1)==64&&options.SlotOffset(2)==96
            &&options.Emitters.Select(e=>e.Atlas.ContentSha256).Distinct().Count()==3&&options.Emitters.All(e=>e.Atlas.ColorSpace==TextureColorSpace.Data),
            "Flame, embers and smoke use one 128-slot owner with fixed 64/32/32 partitions and three independently owned atlas assets.");
        var mesh=GpuParticleEffectAuthoring.CreateMesh("camp-particles",options);mesh.Validate();
        Check("campfire-combined-mesh-abi",mesh.Vertices.Length==512&&mesh.Indices.Length==768&&Marshal.SizeOf<ForwardVertex>()==32,
            "The maximum shared recipe remains one fixed indexed quad mesh using the existing 32-byte vertex ABI.");
        float previousHeat=1;bool tail=false,zero=false,restarted=false;
        foreach(float time in new[]{3.75f,4f,4.125f,4.5f,5.125f,5.79f,5.81f,6.25f})
        {
            var input=scene.Frame(time,192,128).ToForwardFrameInput();ForwardFrameValidation.Validate(input);
            float expected=VfxCampfireHeatReference(scene,time),actual=scene.HeatAmount(time);
            var solids=input.Scene.Materials.Where(m=>m.Blend==ForwardMaterialBlend.Opaque).ToArray();
            Check("campfire-light-live-window-"+time,MathF.Abs(actual-expected)<.000001f&&solids.Length==5&&solids.All(m=>m.ProgramBinding is{} b
                &&b.Uniforms["campTime"][0]==time&&MathF.Abs(b.Uniforms["campHeat"][0]-expected)<.000001f
                &&b.Lighting is{} rig&&rig.Count==2&&rig.Lights.Single(l=>l.Id=="flame") is var light
                &&light.Type==RenderLightType.Point&&!light.CastShadow&&light.Position==new Vector3(0,.34f,0)&&light.Range==2.5f
                &&light.LinearColor==new Vector3(1,.29f,.055f)&&MathF.Abs(light.Intensity-VfxCampfireLightReference(time,expected))<.000001f&&light.Intensity<2.5f),
                "Independently enumerated surviving flame births drive every fuel material and a finite modest local PointLight.");
            if(time>=4&&time<5.8f)
            {
                tail|=time>4&&actual>0&&actual<.95f;zero|=time>5&&actual==0;
                Check("campfire-stop-residual-decay-"+time,actual<=previousHeat+.000001f,"Stop retains earlier flame packets while their finite lifetimes steadily remove heat.");
                previousHeat=actual;
            }
            if(time>6)restarted=actual>.35f;
        }
        Check("campfire-stop-tail-zero-restart",tail&&zero&&restarted,"Stop keeps a fading live tail, reaches zero before restart, and resumed births restore local illumination.");
        Reject("campfire-frame-nan",()=>scene.Frame(float.NaN));Reject("campfire-frame-negative",()=>scene.Frame(-1));Reject("campfire-frame-extent",()=>scene.Frame(0,0,65));
        var source=scene.Frame(.8f,192,128).ToForwardFrameInput();
        Check("campfire-one-premultiplied-instance",source.Scene.Materials.Count(m=>m.Blend==ForwardMaterialBlend.Premultiplied)==1
            &&source.Scene.Instances.Count(i=>source.Scene.Materials[i.MaterialIndex].Id=="camp-effect")==1
            &&source.Scene.Instances.Single(i=>source.Scene.Materials[i.MaterialIndex].Id=="camp-effect").World==Matrix4x4.Identity,
            "All three appearances render through one identity-World premultiplied material and one combined particle instance.");
        var built=job.Build(scene.Compose,VfxCampfireProfile(),VfxCampfireFacts());
        Check("campfire-public-cook",built.Succeeded,string.Join(';',built.Diagnostics.Select(d=>d.Code+":"+d.Message)));
        var plan=built.RequirePlan();var histories=plan.InspectHistory();
        Check("campfire-nineteen-pass-four-history",plan.Passes.Count==19&&histories.Length==4&&plan.InspectBuffers().Length==19
            &&plan.Inspect().Count(p=>p.Kind=="compute")==14&&plan.Inspect().Count(p=>p.Id.Contains("camp-bloom",StringComparison.Ordinal))==6
            &&histories.Count(h=>h.ResetScope==RenderHistoryResetScope.Shared)==2&&histories.Count(h=>h.ResetScope==RenderHistoryResetScope.View)==2
            &&scene.Particles is not null&&scene.Heat is not null&&scene.Bloom is not null&&scene.Bloom.Options.MaximumPrefilterLevel==1&&scene.Temporal is not null
            &&MaterialShaderAuthoring.IsPremultiplied(scene.Material.Program)&&scene.Material.Program.Resources.Count(r=>r.Kind=="texture2D")==3
            &&scene.Material.Program.Resources.Count(r=>r.Kind=="storageBuffer")==4,
            "Eight shared particle stages, direct transparent Temporal, bounded heat, explicit 2x2 bright prefilter with two reductions, two separable blurs, HDR Bloom composition and tone mapping fit nineteen Passes, fourteen Computes, nineteen buffers and four Histories.");
        Check("campfire-transparent-history-appearance-scope",histories.Where(h=>h.ResetScope==RenderHistoryResetScope.View)
            .All(h=>h.AppearanceScope==RenderHistoryAppearanceScope.TransparentLayer),
            "Both View caches explicitly track the transparent emission layer's appearance dependency closure.");
        string Reference(PostShaderPackage p)=>"owned/"+p.Manifest.CacheKey+"/package.json";
        var packages=plan.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!).GroupBy(Reference).ToDictionary(g=>g.Key,g=>g.First().ExportFiles(),StringComparer.Ordinal);
        string json=ColorPipelineJson.Write(plan,Reference,_=>throw new RenderContractException("VERIFY_CAMPFIRE_PLAN_NO_TEXTURE"));
        var restored=ColorPipelineJson.Read(Encoding.UTF8.GetBytes(json),output,r=>PostShaderPackage.LoadFiles(packages[r]));
        Check("campfire-owned-plan-roundtrip",ColorPipelineJson.Write(restored,Reference,_=>throw new RenderContractException("VERIFY_CAMPFIRE_PLAN_NO_TEXTURE"))==json,
            "The owned plan retains all nineteen products, scoped History declarations and finite defaults without diagnostic Cook paths.");
        File.WriteAllText(Path.Combine(output,"campfire-plan.json"),json);
        cooker?.BeginJob();
        VfxHistoryScopeCpu(job,output);
    }

    private static void VfxCampfireStateOracle(string name,CampfireLabScene scene,Func<string,float[]> read)
    {
        var frame=scene.Controller.Frame();var reference=VfxCompositeReference(scene.Options,frame);var p=scene.Particles!;
        var velocity=read(p.Velocities.ResourceId);var birth=read(p.Births.ResourceId);var centers=read(p.Centers.ResourceId);var ranks=read(p.Ranks.ResourceId);
        bool match=velocity.Length==128*4&&birth.All(float.IsFinite)&&centers.All(float.IsFinite);int[] alive=new int[3];
        for(int s=0;s<128;s++)
        {
            var expected=reference[s];if(expected is{} b)
            {
                float id=(b.Ordinal*3L+b.Emitter+1);bool live=frame.Time-b.Time<scene.Options.Emitters[b.Emitter].Geometry.Emitter.LifetimeSeconds;
                match&=velocity[s*4+3]==id&&MathF.Abs(birth[s*4+3]-b.Time)<.00002f&&ranks[s*4+3]==(live?1:0);
                if(live)alive[b.Emitter]++;
            }
            else match&=velocity[s*4+3]==0&&ranks[s*4+3]==0;
        }
        Check(name,match,"An independent finite birth oracle matches all global identities, birth times and alive flags; partition live counts="+string.Join(',',alive));
    }

    private static void VfxCampfireGpu(RenderAuthoringJob job,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
            Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(192,128,192,128);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var camp=new CampfireLabScene(report.BuildHash);var source=camp.Frame(3.75f,192,128);var camera=source.Camera;
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        try
        {
            var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,camp.Compose,VfxCampfireProfile());AtmosphereTeardowns(applied,report);
            Check("campfire-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            byte[] initialSaved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"campfire-initial.dpv"),initialSaved);
            var particles=camp.Particles!;var heat=camp.Heat!;ForwardFrameInput current=source.ToForwardFrameInput();
            void DrawTime(float time)
            {
                current=camp.Frame(time,192,128).ToForwardFrameInput();current=current with{Scene=current.Scene with{Camera=camera}};
                job.SetParameters(session,session.Revision,particles.PassId,particles.WithFrame(camp.Controller.Frame()));
                job.SetParameters(session,session.Revision,heat.PassId,heat.WithValues(time,camp.HeatAmount(time)));session.Draw(current);
            }
            DrawTime(3.75f);VfxCampfireStateOracle("campfire-all-three-live-gpu",camp,session.ReadPipelineTensor);
            var layer=session.ReadPipelineImage(camp.View!.TransparentColor.ResourceId);
            Check("campfire-finite-hdr-layer",layer.All(float.IsFinite)&&layer.Where((_,i)=>i%4!=3).Max()>1
                &&layer.Where((_,i)=>i%4==3).All(v=>v>=0&&v<=1),"Three globally sorted atlases produce finite premultiplied emission with linear HDR energy above one.");
            VfxCampfireColdOwned("campfire-initial-owned",initialSaved,camp,current,session.ReadPipelineTensor(particles.PackedState.ResourceId),
                layer,session.ReadPipelineTensor(camp.View.Color.ResourceId),report);
            var generation=session.InspectColorHistory().ToDictionary(h=>h.Id,h=>h.Generation,StringComparer.Ordinal);
            foreach(float time in new[]{3.8f,4f,4.5f,5.125f,5.79f,5.81f,6.25f})
            {
                DrawTime(time);VfxCampfireStateOracle("campfire-state-at-"+time,camp,session.ReadPipelineTensor);
                Check("campfire-animated-opaque-and-heat-keep-history-"+time,session.InspectColorHistory().All(h=>h.Generation==generation[h.Id]&&h.Valid),
                    "Ordinary opaque fuel uniforms, local-light flicker and downstream heat values retain both View cache generations and both shared particle generations.");
                if(time==3.8f)Check("campfire-warm-transparent-correspondence",session.ReadPipelineImage(camp.View.TransparentMotion.ResourceId).Where((_,i)=>i%4==3).Count(v=>v==1)>=4,
                    "A real advancing integrated frame retains valid prior particle/camera correspondence while opaque lighting and heat animate.");
            }
            DrawTime(6.3f);var withLight=session.ReadPipelineTensor(camp.View!.Color.ResourceId);var coverage=session.ReadPipelineImage(camp.View.TransparentCoverage.ResourceId);
            var dark=current with{Scene=current.Scene with{Materials=current.Scene.Materials.Select(m=>m.Blend!=ForwardMaterialBlend.Opaque?m:m with
                {ProgramBinding=m.ProgramBinding!.WithLighting(m.ProgramBinding.Lighting!.WithLight(m.ProgramBinding.Lighting.Lights.Single(l=>l.Id=="flame").WithIntensity(0)))}).ToArray()}};
            session.Draw(dark);var noLight=session.ReadPipelineTensor(camp.View.Color.ResourceId);int changed=0;
            for(int p=0;p<coverage.Length/4;p++)if(coverage[p*4]==0&&withLight[p*4]-noLight[p*4]>.0001f)changed++;
            Check("campfire-point-light-affects-opaque-pixels",changed>=8&&session.InspectColorHistory().All(h=>h.Generation==generation[h.Id]),
                "Removing only the flame PointLight changes visible opaque red radiance without resetting transparent appearance history; changed pixels="+changed);
            job.SetParameters(session,session.Revision,heat.PassId,heat.WithValues(6.3f,0));session.Draw(current);
            Check("campfire-downstream-heat-keeps-view-history",session.InspectColorHistory().All(h=>h.Generation==generation[h.Id]),"Changing only post-Temporal heat strength leaves every history generation intact.");
            var before=session.ReadPipelineTensor(particles.PackedState.ResourceId);var changedAppearance=current with{Scene=current.Scene with{Materials=current.Scene.Materials.Select(m=>
            {
                if(m.Blend!=ForwardMaterialBlend.Premultiplied)return m;var b=m.ProgramBinding!;var textures=b.Textures.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
                string key=textures.Keys.First();var old=textures[key];textures[key]=new Texture2DAsset(old.Width,old.Height,new byte[old.Width*old.Height*4],TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp);
                return m with{ProgramBinding=new MaterialProgramBinding(b.ProgramId,b.Uniforms,textures,b.Lighting,b.Cubes,b.Shadows,b.Fields)};
            }).ToArray()}};
            session.Draw(changedAppearance);var after=session.InspectColorHistory();
            Check("campfire-transparent-atlas-change-resets-only-view",after.All(h=>h.Generation==generation[h.Id]+(h.Id.StartsWith("camp-view-",StringComparison.Ordinal)?1:0))
                &&SameBits(before,session.ReadPipelineTensor(particles.PackedState.ResourceId)),"A changed transparent atlas invalidates both View appearance caches while exact shared particle state remains accepted.");
            session.Draw(current);var normal=session.Draw(current);
            Check("campfire-normal-transfer-zero",normal.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Ordinary combined particles, lighting, Temporal, heat and Bloom frames transfer no images or particle records to the CPU.");
            byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"campfire.dpv"),saved);File.WriteAllText(Path.Combine(output,"campfire-input.json"),camp.Controller.Save());
            var package=DevelopmentPipelinePackage.Load(saved);var defaults=package.MaterialPrograms!.Defaults;
            Check("campfire-owned-three-atlases",defaults.Values.Any(b=>b.Textures.Count==3&&camp.Options.Emitters.All(e=>b.Textures.Values.Any(t=>t.ContentSha256==e.Atlas.ContentSha256))),
                "Saved material defaults own all three exact recipe atlas assets.");
            VfxCampfireColdOwned("campfire-save-current-owned",saved,camp,current,session.ReadPipelineTensor(particles.PackedState.ResourceId),
                session.ReadPipelineImage(camp.View.TransparentColor.ResourceId),session.ReadPipelineTensor(camp.View.Color.ResourceId),report);
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("campfire-native-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),"Every tracked native allocation and handle is reclaimed after the focused integrated owner closes.");
    }

    private static void VfxCampfireColdOwned(string name,byte[] saved,CampfireLabScene camp,ForwardFrameInput source,
        float[] expectedPacked,float[] expectedLayer,float[] expectedHdr,PipelineReport report)
    {
        var package=DevelopmentPipelinePackage.Load(saved);var defaults=package.MaterialPrograms!.Defaults;
        Check(name+"-bounded-three-atlas-defaults",saved.Length<=DevelopmentPipelinePackage.MaximumBytes&&defaults.TryGetValue("camp-effect",out var binding)
            &&binding.Textures.Count==3&&binding.Fields.Count==4&&camp.Options.Emitters.All(e=>binding.Textures.Values.Any(t=>t.ContentSha256==e.Atlas.ContentSha256
                &&t.Width==e.Atlas.Width&&t.Height==e.Atlas.Height&&t.ColorSpace==e.Atlas.ColorSpace&&t.MipCount==e.Atlas.MipCount)),
            "A bounded full nineteen-Pass package owns all three exact atlas assets and four field declarations in the particle Material-ID default; bytes="+saved.Length);
        using var cold=package.CreateRenderer();
        try
        {
            Check(name+"-four-cold-histories",cold.InspectColorHistory().Length==4&&cold.InspectColorHistory().All(h=>!h.Valid),
                "A fresh full Campfire owner begins with four invalid Histories and no GPU pixel or particle checkpoint.");
            var input=source with{Scene=source.Scene with{Materials=source.Scene.Materials.Select(m=>m with{ProgramBinding=null}).ToArray()}};
            cold.DrawPipeline(input);VfxCampfireStateOracle(name+"-independent-state",camp,cold.ReadPipelineTensor);
            var materials=cold.InspectMaterialPrograms();var effect=materials.SingleOrDefault(m=>m.MaterialId=="camp-effect");
            Check(name+"-defaults-only-gpu-atlases",input.Scene.Materials.All(m=>m.ProgramBinding is null)&&effect is{DrawnForward:true,Textures.Length:3}
                &&camp.Options.Emitters.All(e=>effect.Textures.Any(t=>t.ContentSha256==e.Atlas.ContentSha256&&t.Image!=0&&t.ImageView!=0))
                &&source.Scene.Materials.Where(m=>m.ProgramBinding is not null).All(m=>materials.Any(o=>o.MaterialId==m.Id&&o.DrawnForward
                    &&defaults.TryGetValue(m.Id,out var savedBinding)&&o.BindingSha256==savedBinding.ContentSha256)),
                "With every incoming binding removed, saved Material-ID defaults bind the three actual GPU atlas images and every opaque fuel/light program.");
            var packed=cold.ReadPipelineTensor(camp.Particles!.PackedState.ResourceId);var layer=cold.ReadPipelineImage(camp.View!.TransparentColor.ResourceId);
            var hdr=cold.ReadPipelineTensor(camp.View.Color.ResourceId);var post=cold.ReadPipelineTensor(camp.Heat!.Color.ResourceId);
            Check(name+"-exact-state-and-current-hdr",SameBits(expectedPacked,packed)&&layer.Length==expectedLayer.Length&&hdr.Length==expectedHdr.Length
                &&layer.All(float.IsFinite)&&hdr.All(float.IsFinite)&&post.All(float.IsFinite)
                &&layer.Zip(expectedLayer,(a,b)=>Math.Abs(a-b)).Max()<.00003f&&hdr.Zip(expectedHdr,(a,b)=>Math.Abs(a-b)).Max()<.00003f
                &&layer.Where((_,i)=>i%4!=3).Any(v=>v>0)&&cold.ReadPipelineImage(camp.View.TransparentMotion.ResourceId).Where((_,i)=>i%4==3).All(v=>v==0),
                "Saved finite controls reconstruct exact packed particle bits and matching raw transparent/opaque HDR through owned atlases, fuel and lights; first prior-camera motion is invalid and heat output is finite.");
            var normal=cold.DrawPipeline(input);
            Check(name+"-normal-transfer-zero",normal.ColorRgba.Length==0&&cold.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                "The restored full Temporal/heat/Bloom pipeline draws an ordinary frame without host pixel or particle transfer.");
        }
        finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
    }
}
