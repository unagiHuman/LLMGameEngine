using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxLab;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int VfxParticlesRun(string[] args)
    {
        var opts=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!opts.TryAdd(args[i],args[++i]))return 2;}
        if(!opts.ContainsKey("--output")||!opts.ContainsKey("--engine-root")||gpu&&!opts.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(opts["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!,
            BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")))};
        try
        {
            VfxParticleCpuChecks();using var cooker=new ShaderDevelopmentCooker(opts["--engine-root"],Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker);var lab=new VfxLabScene(report.BuildHash,64);
            var built=job.Build(c=>lab.Compose(c),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
            Check("vfx-public-cook-plan",built.Succeeded,string.Join(';',built.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var plan=built.RequirePlan();string json=ColorPipelineJson.Write(plan);File.WriteAllText(Path.Combine(output,"plan.json"),json);
            using var declared=JsonDocument.Parse(json);
            Check("vfx-history-geometry-version",plan.UsesGeometryHistory&&declared.RootElement.GetProperty("schemaVersion").GetInt32()==25&&plan.InspectHistory().Length==2,
                "Numeric previous-frame state is an explicit pre-Raster geometry capability with opt-in JSON25.");
            var loaded=ColorPipelineJson.Load(Path.Combine(output,"plan.json"));
            Check("vfx-plan-roundtrip",ColorPipelineJson.Write(loaded)==json&&loaded.UsesGeometryHistory,"Cooked state, geometry, clock and Bounds survive exact owned plan reload.");
            var noHistoryCaps=new RenderDeviceCapabilities("fixture","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false,
                TargetDeclaredCapabilities().Implementations.Where(i=>i!="compute-geometry-history-v1"));
            var unsupported=job.Build(c=>lab.Compose(c),RenderTargetProfile.WindowsLight,noHistoryCaps);
            Check("vfx-explicit-capability-rejection",!unsupported.Succeeded&&unsupported.Diagnostics.Any(d=>d.Message.Contains("compute-geometry-history-v1")),"Missing geometry History capability is refused.");
            if(gpu){VfxParticleGpu(job,cooker,opts["--shaders"],output,report);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static void VfxParticleCpuChecks()
    {
        var o=new GpuParticleBurstOptions{Capacity=8192};o.Validate();var mesh=GpuParticleAuthoring.CreateMesh("sparks",o);mesh.Validate();
        Check("vfx-static-topology",mesh.Vertices.Length==32768&&mesh.Indices.Length==98304&&Marshal.SizeOf<ForwardVertex>()==32
            &&o.StateExtent==new RenderBufferExtent(128,64)&&o.VertexExtent==new RenderBufferExtent(512,128)&&o.LogicalStateAndVertexBytes==2883584,
            "8,192 mesh particles use four vertices/twelve indices each, fixed 32-byte ABI and bounded state/vertex allocation.");
        Reject("vfx-invalid-capacity",()=>new GpuParticleBurstOptions{Capacity=100}.Validate());
        Reject("vfx-invalid-lifetime",()=>new GpuParticleBurstOptions{LifetimeSeconds=float.NaN}.Validate());
        Reject("vfx-invalid-seed",()=>new GpuParticleBurstOptions{Seed=1024}.Validate());
        Reject("vfx-invalid-gravity",()=>new GpuParticleBurstOptions{Gravity=new(100,0,0)}.Validate());
        Reject("vfx-invalid-radiance",()=>GpuParticleAuthoring.EmissiveMaterial(new(-1,0,0)));
        var profile=new RenderTargetProfile("windows-vfx",1,"windows",["forward-v1"],requiredFeatures:["forward-additive-hdr-v1"]);
        Reject("vfx-additive-profile-feature-unavailable",()=>RenderTargetCatalog.ValidateCompilation(profile,TargetDeclaredCapabilities()));
        var additiveFacts=new RenderDeviceCapabilities("fixture","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false,
            features:["forward-additive-hdr-v1"]);
        RenderTargetCatalog.ValidateCompilation(profile,additiveFacts);
        Check("vfx-additive-profile-feature-available",additiveFacts.Supports("forward-additive-hdr-v1"),"Declared compilation and actual execution distinguish the optional HDR blend capability from the Forward template.");
        var material=GpuParticleAuthoring.EmissiveMaterial(new(12,3,.25f));
        Check("vfx-typed-emission",ShaderCompiler.Generate(material.Program,bindingAbi:MaterialShaderAuthoring.AbiFor(material.Program)).Success,"Public Surface emission and age fade compile through the typed Material contract.");
        var lab=new VfxLabScene(new string('a',64),8);var scene=lab.Frame(0,192,128,false).ToForwardFrameInput();
        Reject("vfx-additive-shadow-rejected",()=>ForwardFrameValidation.Validate(scene with{Scene=scene.Scene with{Instances=scene.Scene.Instances.Select(i=>i.ObjectId==3?i with{CastShadow=true}:i).ToArray()}}));
    }
    private static Vector3 VfxInitialVelocity(int slot,GpuParticleBurstOptions o)
    {
        float Random(uint salt)
        {
            unchecked
            {
                uint x=BitConverter.SingleToUInt32Bits(slot+1f)^(BitConverter.SingleToUInt32Bits(o.Seed+1f)+salt);
                x=(x^61u)^(x>>16);x*=9u;x^=x>>4;x*=668265261u;x^=x>>15;
                return (x>>8)/16777216f;
            }
        }
        float a=Random(17)*6.28318531f;float radius=.3f+.7f*Random(31);
        return new Vector3(MathF.Cos(a)*radius,.5f+.5f*Random(53),MathF.Sin(a)*radius)*(o.Speed*.7f);
    }
    private static bool SameBits(float[] a,float[] b)=>MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));
    private static void VfxParticleGpu(RenderAuthoringJob job,ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
            Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(192,128,192,128);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var lab=new VfxLabScene(report.BuildHash,64);var scene=lab.Frame(0,192,128,false);var input=scene.ToForwardFrameInput();
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        try
        {
            var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>lab.Compose(c),RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied,report);Check("vfx-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var particles=lab.Particles!;var first=session.Capture(input);SaveCompositionCapture("vfx-cold",first,report,output);
            var p0=session.ReadPipelineTensor(particles.Positions.ResourceId);var v0=session.ReadPipelineTensor(particles.Velocities.ResourceId);
            double initialError=0;for(int s=0;s<lab.Options.Capacity;s++){var v=VfxInitialVelocity(s,lab.Options);initialError=Math.Max(initialError,Vector3.Distance(v,new(v0[s*4],v0[s*4+1],v0[s*4+2])));}
            Check("vfx-gpu-independent-initial",initialError<.0001&&p0.Where((_,i)=>i%4==3).All(v=>v==0),"All initial velocities match an independent CPU formula; error="+initialError);
            var generations=session.InspectColorHistory().Select(h=>h.Generation).ToArray();int cooks=cooker.CookCount;long created=session.Resources().Created;
            for(int step=1;step<=3;step++)
            {job.SetParameters(session,session.Revision,particles.PassId,particles.WithTime(step*.1f));var draw=session.Draw(input);
                Check("vfx-normal-gpu-only-"+step,draw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}&&cooker.CookCount==cooks&&session.Resources().Created==created,
                    "Clock value updates reuse Cook/native resources and transfer no usual image or particle data.");}
            var p=session.ReadPipelineTensor(particles.Positions.ResourceId);var v1=session.ReadPipelineTensor(particles.Velocities.ResourceId);double motionError=0,velocityError=0;
            for(int s=0;s<lab.Options.Capacity;s++)
            {var velocity=VfxInitialVelocity(s,lab.Options);var expected=lab.Options.Origin+velocity*.3f+lab.Options.Gravity*(.5f*.3f*.3f);
                motionError=Math.Max(motionError,Vector3.Distance(expected,new(p[s*4],p[s*4+1],p[s*4+2])));
                velocityError=Math.Max(velocityError,Vector3.Distance(velocity+lab.Options.Gravity*.3f,new(v1[s*4],v1[s*4+1],v1[s*4+2])));}
            Check("vfx-gpu-independent-ballistic",motionError<.0002&&velocityError<.0002&&p.Where((_,i)=>i%4==3).All(a=>MathF.Abs(a-.3f)<.000001),"GPU position/velocity/age match the independent ballistic formula; positionError="+motionError+" velocityError="+velocityError);
            var animated=session.Capture(input);SaveCompositionCapture("vfx-030",animated,report,output);
            session.Capture(input);session.Draw(input);
            Check("vfx-same-clock-bits",SameBits(p,session.ReadPipelineTensor(particles.Positions.ResourceId))&&SameBits(v1,session.ReadPipelineTensor(particles.Velocities.ResourceId)),"Repeated Draw/Capture at the same clock preserves both state records exactly.");
            var moved=lab.Frame(.5f,192,128,true).ToForwardFrameInput();
            moved=moved with{Binding=moved.Binding with{Tick=input.Binding.Tick}};session.Draw(moved);
            Check("vfx-camera-keeps-state",SameBits(p,session.ReadPipelineTensor(particles.Positions.ResourceId))&&generations.SequenceEqual(session.InspectColorHistory().Select(h=>h.Generation)),"Camera movement does not reset numerical particle state.");
            byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"vfx.dpv"),saved);
            var owned=DevelopmentPipelinePackage.Load(saved);using(var cold=owned.CreateRenderer())
            {
                try{cold.DrawComposition(scene,"world");var cp=cold.ReadPipelineTensor(particles.Positions.ResourceId);
                    Check("vfx-owned-cold-policy",owned.ColorPipeline!.UsesGeometryHistory&&cp.Where((_,i)=>i%4==3).All(a=>a==0)&&owned.ColorPipeline.Inspect().Any(pass=>pass.HistoryClockUniforms?.Contains("particleTime")==true),"Owned products restore current declarations/clock and intentionally restart GPU state at age zero.");}
                finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
            }
            long revision=session.Revision;var bad=job.TryApply(session,revision,scene,"world",settings,effects,c=>
            {
                var broken=new RenderShaderBuilder(RenderShaderKind.Compute);var stream=c.Resources.StorageBuffer("broken",lab.Options.VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
                c.Compute("broken",stream,broken.Build("zeroVertices",broken.Graph.Constant(Vector4.Zero)));c.Resources.GeometryVertices("sparks",stream,lab.Options.Bounds);
                c.Material("sparkSurface",lab.Material);return c.Forward("scene","world","view").Color;
            },RenderTargetProfile.WindowsLight);AtmosphereTeardowns(bad,report);
            Check("vfx-failed-guard-keeps-warm",!bad.Applied&&bad.Diagnostics.Any(d=>d.Message.Contains("RENDER_GEOMETRY_GPU_INVALID"))&&session.Revision==revision
                &&job.SaveCurrent(session).SequenceEqual(saved)&&SameBits(p,session.ReadPipelineTensor(particles.Positions.ResourceId))
                &&session.Capture(input).ColorRgba.SequenceEqual(animated.ColorRgba),"A zero-normal generated-stream candidate is rejected while the old state/revision/products/pixels remain usable.");
            job.SetParameters(session,session.Revision,particles.PassId,particles.WithTime(.1f));session.Draw(input);
            Check("vfx-rewind-restarts",session.ReadPipelineTensor(particles.Positions.ResourceId).Where((_,i)=>i%4==3).All(a=>a==0),"Rewind starts a new bounded burst.");
            job.SetParameters(session,session.Revision,particles.PassId,particles.WithTime(1));session.Draw(input);
            Check("vfx-gap-restarts",session.ReadPipelineTensor(particles.Positions.ResourceId).Where((_,i)=>i%4==3).All(a=>a==0),"A gap above the declared maximum restarts without unbounded integration.");
            for(int s=1;s<=21;s++){job.SetParameters(session,session.Revision,particles.PassId,particles.WithTime(1+s*.1f));session.Draw(input);}
            var dead=session.ReadPipelineTensor(particles.Vertices.ResourceId);bool collapsed=true;
            for(int s=0;s<lab.Options.Capacity;s++)for(int k=1;k<4;k++)for(int a=0;a<3;a++)collapsed&=dead[s*32+a]==dead[s*32+k*8+a];
            Check("vfx-expired-slots-collapse",collapsed&&dead.Where((_,i)=>i%8==6).All(age=>age==1)&&dead.All(float.IsFinite),"Dead fixed slots emit finite zero-area tetrahedra and zero radiance; capacity vertex cost remains.");
            var deadFrame=session.Capture(input);SaveCompositionCapture("vfx-dead",deadFrame,report,output);
            Check("vfx-visible-motion",!animated.ColorRgba.SequenceEqual(first.ColorRgba)&&!animated.ColorRgba.SequenceEqual(deadFrame.ColorRgba),"The actual raster changes as the burst expands and expires.");
            VfxBlendGpu(job,paths,settings,effects,output,report);
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("vfx-native-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),"Accepted, rejected and owned-cold owners reclaim every tracked native resource.");
    }
    private static void VfxBlendGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,string output,PipelineReport report)
    {
        var o=new GpuParticleBurstOptions{Capacity=8,Origin=new(0,0,.6f),Radius=.12f,Speed=0,Gravity=Vector3.Zero};
        var material=GpuParticleAuthoring.EmissiveMaterial(new(2,1,.25f));
        var b=new RenderSceneBuilder().AddMesh(GpuParticleAuthoring.CreateMesh("sparks",o)).AddMesh(ForwardGeometry.Quad("wall",.3f))
            .AddMaterial(new("particle",new(0,0,0,1),0,.5f,[0,0,0,255],report.BuildHash,"blend fixture"){Blend=ForwardMaterialBlend.Additive,ProgramBinding=material.MaterialBinding("sparkSurface")})
            .AddOpaqueMaterial("wall-material",new(.01f,.02f,.03f,1)).AddInstance("particles","sparks","particle",Matrix4x4.Identity,3,false).AddCamera("view",ForwardCamera.Patch);
        b.AddInstance("back-wall","wall","wall-material",Matrix4x4.CreateTranslation(0,0,.6f),2,false);
        var source=b.BuildFrame(Input(report.BuildHash).Binding,"view",shadowEnabled:false);using var s=job.CreateSession(paths,settings,effects);
        try
        {
            var applied=job.TryApply(s,s.Revision,source,"world",settings,effects,c=>{GpuParticleAuthoring.BuildBurst(c,"blend","sparks",o);c.Material("sparkSurface",material);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied,report);Check("vfx-blend-fixture",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Message)));
            var single=s.Capture(source.ToForwardFrameInput());var one=s.ReadPipelineTensor("extracted");
            var reference=source.ToForwardFrameInput();reference=reference with{Scene=reference.Scene with{Instances=reference.Scene.Instances.Where(i=>i.MaterialIndex==1).ToArray()}};
            s.Capture(reference);var baseHdr=s.ReadPipelineTensor("extracted");
            b.AddInstance("particles-2","sparks","particle",Matrix4x4.CreateTranslation(0,0,.1f),4,false);
            var twoScene=b.BuildFrame(Input(report.BuildHash).Binding,"view",shadowEnabled:false);s.Capture(twoScene.ToForwardFrameInput());var two=s.ReadPipelineTensor("extracted");
            double error=0;int lit=0;bool alpha=true;for(int i=0;i<one.Length;i+=4){alpha&=one[i+3]==two[i+3]&&one[i+3]==baseHdr[i+3];if(one[i]-baseHdr[i]>.1){lit++;for(int c=0;c<3;c++)error=Math.Max(error,Math.Abs(two[i+c]-(2*one[i+c]-baseHdr[i+c])));}}
            Check("vfx-additive-readonly-depth",lit>10&&error<.001&&alpha,"A second overlapping instance contributes exactly twice HDR radiance, including its farther triangles; opaque alpha is retained; error="+error);
            VfxBlendSwitchGpu(s,twoScene.ToForwardFrameInput(),two);
            b.AddInstance("wall-object","wall","wall-material",Matrix4x4.Identity,1,false);
            var blocked=b.BuildFrame(Input(report.BuildHash).Binding,"view",shadowEnabled:false).ToForwardFrameInput();var blockedFrame=s.Capture(blocked);
            var background=blocked with{Scene=blocked.Scene with{Instances=blocked.Scene.Instances.Where(i=>i.MaterialIndex==1).ToArray()}};var noParticles=s.Capture(background);
            Check("vfx-opaque-occlusion",blockedFrame.ColorRgba.SequenceEqual(noParticles.ColorRgba),"The opaque wall registered after the particles occludes both additive instances with the same depth attachment.");
            SaveCompositionCapture("vfx-overlap",single,report,output);
        }
        finally{s.Dispose();report.Teardowns.Add(s.Resources());}
    }
    private static void VfxBlendSwitchGpu(PipelineDevelopmentSession session,ForwardFrameInput additiveInput,float[] additiveHdr)
    {
        // Do not Apply a new candidate/owner: warm native material and managed hash state must see
        // the same Material ID change its explicit Raster mode, then return to the original mode.
        long revision=session.Revision;
        var additive=session.InspectMaterialPrograms().Single(p=>p.MaterialId=="particle");
        var opaqueInput=additiveInput with{Scene=additiveInput.Scene with{Materials=additiveInput.Scene.Materials
            .Select(m=>m.Id==additive.MaterialId?m with{Blend=ForwardMaterialBlend.Opaque}:m).ToArray()}};
        session.Capture(opaqueInput);var opaqueHdr=session.ReadPipelineTensor("extracted");
        var opaque=session.InspectMaterialPrograms().Single(p=>p.MaterialId==additive.MaterialId);
        var opaqueWarm=session.Resources();session.Draw(opaqueInput);var opaqueRepeated=session.Resources();
        var opaqueAgain=session.InspectMaterialPrograms().Single(p=>p.MaterialId==additive.MaterialId);
        session.Capture(additiveInput);var restoredHdr=session.ReadPipelineTensor("extracted");
        var restored=session.InspectMaterialPrograms().Single(p=>p.MaterialId==additive.MaterialId);
        var additiveWarm=session.Resources();session.Draw(additiveInput);var additiveRepeated=session.Resources();
        var additiveAgain=session.InspectMaterialPrograms().Single(p=>p.MaterialId==additive.MaterialId);
        bool pipelines=additive.Blend==ForwardMaterialBlend.Additive&&opaque.Blend==ForwardMaterialBlend.Opaque&&restored.Blend==ForwardMaterialBlend.Additive
            &&additive.Pipeline!=0&&opaque.Pipeline!=0&&restored.Pipeline!=0&&additive.DrawnForward&&opaque.DrawnForward&&restored.DrawnForward
            &&additive.PipelineLayout==opaque.PipelineLayout&&additive.PipelineLayout==restored.PipelineLayout
            &&additive.ProgramId==opaque.ProgramId&&additive.ProgramId==restored.ProgramId
            &&additive.BindingSha256==opaque.BindingSha256&&additive.BindingSha256==restored.BindingSha256;
        bool repeats=opaqueAgain.Blend==ForwardMaterialBlend.Opaque&&opaqueAgain.Pipeline==opaque.Pipeline
            &&additiveAgain.Blend==ForwardMaterialBlend.Additive&&additiveAgain.Pipeline==restored.Pipeline
            &&opaqueRepeated.Created==opaqueWarm.Created&&opaqueRepeated.Destroyed==opaqueWarm.Destroyed&&opaqueRepeated.AllocationBytes==opaqueWarm.AllocationBytes
            &&additiveRepeated.Created==additiveWarm.Created&&additiveRepeated.Destroyed==additiveWarm.Destroyed&&additiveRepeated.AllocationBytes==additiveWarm.AllocationBytes;
        int brighter=0;for(int i=0;i<additiveHdr.Length;i+=4)if(additiveHdr[i]>opaqueHdr[i])brighter++;
        bool hdr=brighter>10&&SameBits(additiveHdr,restoredHdr);
        Check("vfx-same-owner-blend-switch",session.Revision==revision&&pipelines&&repeats&&hdr,
            "Same owner/Material ID Additive->Opaque->Additive selects the corresponding native pipeline, restores exact HDR and keeps repeated-mode Draw allocation stable; pipelines="+pipelines+" repeats="+repeats+" hdr="+hdr+" brighterPixels="+brighter+". The enclosing fixture teardown is included in vfx-native-reclaimed.");
    }
}
