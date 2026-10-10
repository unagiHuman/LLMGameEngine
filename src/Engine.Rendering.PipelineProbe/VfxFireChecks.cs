using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxFire;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int VfxFireRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,
            HostPath=Environment.ProcessPath!,BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")))};
        try
        {
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            VfxFireCpu(job,cooker,options["--engine-root"],output);
            if(gpu){cooker.BeginJob();VfxFireGpu(job,options["--shaders"],output,report);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static void VfxFireCpu(RenderAuthoringJob job,ShaderDevelopmentCooker cooker,string engineRoot,string output)
    {
        // Cook and budget the default authored recipe; Live assesses its appearance. GPU radiance uses an explicit numerical fixture below.
        var fire=new FireLabScene(new string('a',64));
        Reject("fire-scalar-curve-order",()=>new RenderScalarCurve4(new(0,0),new(.5f,1),new(.5f,0),new(1,0)).Validate());
        Reject("fire-color-curve-nonfinite",()=>RenderColorCurve4.Constant(new(float.NaN,0,0)).Validate());
        Reject("fire-size-bounds",()=>new GpuBillboardShapeOptions{SizeOverLife=new(new(0,0),new(.2f,5),new(.8f,1),new(1,0))}.Validate());
        Reject("fire-sway-finite",()=>new GpuBillboardShapeOptions{SwayAmplitude=new(float.PositiveInfinity,0,0)}.Validate());
        var curve=new RenderScalarCurve4(new(0,.2f),new(.2f,1),new(.7f,.4f),new(1,0));
        float CurveExpected(float a)=>a<.2f?.2f+.8f*a/.2f:a<.7f?1-.6f*(a-.2f)/.5f:.4f-.4f*(a-.7f)/.3f;
        Check("fire-independent-life-curve",Enumerable.Range(0,101).All(i=>Math.Abs(curve.Evaluate(i/100f)-CurveExpected(i/100f))<.000001f),
            "Independent three-segment numerical values include both joins and endpoints of a nonmonotonic lifetime curve.");
        Reject("fire-radiance-finite",()=>new GpuBillboardAppearanceOptions{RadianceScale=float.NaN}.Validate());
        Reject("fire-radiance-range",()=>new GpuBillboardAppearanceOptions{RadianceScale=65}.Validate());
        Reject("fire-opacity-range",()=>new GpuBillboardAppearanceOptions{Opacity=1.01f}.Validate());
        var build=job.Build(fire.Compose,VfxTemporalProfile(),VfxTemporalFacts());
        Check("fire-public-recipe-cook",build.Succeeded,string.Join(';',build.Diagnostics.Select(d=>d.Code+":"+d.Message)));
        var plan=build.RequirePlan();
        string json=ColorPipelineJson.Write(plan);File.WriteAllText(Path.Combine(output,"fire-plan.json"),json);
        Check("fire-budget-and-lifetime-fields",plan.InspectHistory().Length==4&&plan.Passes.Count<=24
            &&plan.Inspect().Count(p=>p.Kind=="compute")==9&&plan.InspectMaterialInputs().Length==4
            &&plan.Inspect().Any(p=>p.Kind=="bloom"),
            "Particle Compute8 plus View pack1; History="+plan.InspectHistory().Length+" Compute="+plan.Inspect().Count(p=>p.Kind=="compute")
            +" fields="+plan.InspectMaterialInputs().Length+" passes="+plan.Passes.Count+" kinds="+string.Join(',',plan.Inspect().Select(p=>p.Kind)));
        Check("fire-native-hdr-material",MaterialShaderAuthoring.IsPremultiplied(fire.Material.Program)
            &&MaterialShaderAuthoring.IsTemporal(fire.Material.Program)
            &&fire.Material.Program.IrSchemaVersion==26,
            "The new recipe keeps the explicit premultiplied transparent Temporal ABI and IR schema.");
        Check("fire-plan-roundtrip",ColorPipelineJson.Write(ColorPipelineJson.Load(Path.Combine(output,"fire-plan.json")))==json,
            "The default recipe retains typed lifetime constants and field declarations through Plan JSON; atlas pixels come from Material binding.");
        string legacyPath=Path.Combine(engineRoot,"artifacts/vfx-temporal-direct/direct-final/pipeline-revision1.dpv");
        if(File.Exists(legacyPath))
        {
            cooker.BeginJob();var old=new Samples.VfxSmoke.SmokeLabScene(new string('a',64),new(){InterpolatedAppearance=true,TemporalAppearance=true,
                Emitter=new GpuBillboardParticleOptions().Emitter with{PackStateHistory=true}},directTemporalLayer:true);
            var rebuilt=job.Build(old.Compose,VfxTemporalProfile(),VfxTemporalFacts());
            Check("fire-legacy-public-cook",rebuilt.Succeeded,string.Join(';',rebuilt.Diagnostics.Select(d=>d.Message)));
            var baseline=DevelopmentPipelinePackage.Load(File.ReadAllBytes(legacyPath)).ColorPipeline!;
            var oldSources=baseline.Passes.Where(p=>p.Shader is not null).ToDictionary(p=>p.Shader!.Program.EntryPoint,p=>p.Shader!.Manifest.SourceSha256);
            Check("fire-legacy-generated-source-preserved",rebuilt.RequirePlan().Passes.Where(p=>p.Shader is not null)
                .All(p=>oldSources.TryGetValue(p.Shader!.Program.EntryPoint,out var hash)&&hash==p.Shader.Manifest.SourceSha256),
                "All eleven old particle and direct-Temporal generated Source hashes match the previously accepted owned product.");
        }
    }

    private static void VfxFireGpu(RenderAuthoringJob job,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
            Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(256,160,256,160);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var defaultFire=new FireLabScene(report.BuildHash);var options=defaultFire.Options with{Emitter=defaultFire.Options.Emitter with
            {Capacity=8,Rate=0,LifetimeSeconds=4,Origin=Vector3.Zero,OriginMinimum=new(-1),OriginMaximum=new(1),SpawnExtent=Vector3.Zero,
             Velocity=new(.1f,.08f,0),VelocitySpread=Vector3.Zero,Gravity=Vector3.Zero}};
        var fixtureAppearance=new GpuBillboardAppearanceOptions{ColorOverLife=RenderColorCurve4.Constant(Vector3.One),
            RadianceScale=12,Opacity=.5f,SoftDistanceMetres=.08f};
        var fire=new FireLabScene(report.BuildHash,options,fixtureAppearance,scheduleDemo:false);fire.Controller.Burst(0,1,1);fire.Controller.Seek(.5f);
        var camera=VfxTemporalCamera(0,-.12f,settings.RenderWidth,settings.RenderHeight);
        var source=fire.Frame(camera);
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        try
        {
            var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,fire.Compose,VfxTemporalProfile());AtmosphereTeardowns(applied,report);
            Check("fire-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var p=fire.Particles!;session.ResetTemporalHistory("focused-fire-cold");session.Draw(source.ToForwardFrameInput());
            var previous=fire.Controller.Frame();fire.Controller.Seek(.625f);job.SetParameters(session,session.Revision,p.Emitter.PassId,p.WithFrame(fire.Controller.Frame()));
            var movedCamera=VfxTemporalCamera(.03f,.18f,settings.RenderWidth,settings.RenderHeight);var input=fire.Frame(movedCamera).ToForwardFrameInput();
            var capture=session.Capture(input);SaveCompositionCapture("fire-warm",capture,report,output);
            VfxFireGeometryOracle(fire,previous,fire.Controller.Frame(),movedCamera,session.ReadPipelineTensor);
            VfxFireMotionOracle(fire,previous,fire.Controller.Frame(),camera,movedCamera,settings.RenderWidth,settings.RenderHeight,session.ReadPipelineImage);
            var hdr=session.ReadPipelineImage(fire.View!.TransparentColor.ResourceId);
            Check("fire-hdr-energy-and-finite",hdr.All(float.IsFinite)&&hdr.Where((_,i)=>i%4!=3).Max()>1,
                "An explicit scale12 numerical appearance carries finite linear RGB above one; default Scene look and budget are assessed separately by CPU recipe and Live.");
            var before=session.ReadPipelineTensor(p.Emitter.PackedState!.ResourceId);var generation=session.InspectColorHistory().Select(h=>h.Generation).ToArray();
            session.Draw(input);
            Check("fire-same-clock-retains-particles",SameBits(before,session.ReadPipelineTensor(p.Emitter.PackedState.ResourceId))
                &&generation.SequenceEqual(session.InspectColorHistory().Select(h=>h.Generation)),"Repeated clocks retain exact accepted birth state and History generations.");
            var normal=session.Draw(input);
            Check("fire-normal-gpu-only",normal.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                "Ordinary frames transfer neither pixels nor particle data to the host.");
            byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"fire.dpv"),saved);File.WriteAllText(Path.Combine(output,"fire-input.json"),fire.Controller.Save());
            long revision=session.Revision;
            var rejected=job.TryApply(session,revision,source,"world",settings,effects,c=>
                {new GpuBillboardAppearanceOptions{RadianceScale=float.NaN}.Validate();return fire.Compose(c);},VfxTemporalProfile());AtmosphereTeardowns(rejected,report);
            Check("fire-failed-appearance-retains-owner",!rejected.Applied&&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(saved),
                "A nonfinite appearance candidate leaves the accepted owner, revision and owned product untouched.");
            var savedPackage=DevelopmentPipelinePackage.Load(saved);
            var savedDefaults=savedPackage.MaterialPrograms?.Defaults;
            Check("fire-owned-saved-atlas-default",savedDefaults is not null&&savedDefaults.TryGetValue("fire-material",out var savedBinding)
                &&savedBinding.Textures.TryGetValue("appearanceAtlas",out var savedAtlas)&&savedAtlas.ContentSha256==fire.Atlas.ContentSha256
                &&savedAtlas.Width==fire.Atlas.Width&&savedAtlas.Height==fire.Atlas.Height,
                "Draw-time SaveCurrent owns the exact atlas hash and extent in the saved fire-material defaults.");
            using(var cold=savedPackage.CreateRenderer())
            {
                try
                {
                    var coldInput=fire.Frame(movedCamera).ToForwardFrameInput();
                    coldInput=coldInput with{Scene=coldInput.Scene with{Materials=coldInput.Scene.Materials.Select(m=>m with{ProgramBinding=null}).ToArray()}};
                    cold.DrawPipeline(coldInput);
                    Check("fire-owned-cold-state",SameBits(before,cold.ReadPipelineTensor(p.Emitter.PackedState.ResourceId)),
                        "A fresh owner reconstructs exact accepted particle state from saved finite controls with every input Material ProgramBinding removed.");
                    VfxFireGeometryOracle(fire,fire.Controller.Frame(),fire.Controller.Frame(),movedCamera,cold.ReadPipelineTensor,checkPrevious:false);
                    var coldLayer=cold.ReadPipelineImage(fire.View!.TransparentColor.ResourceId);
                    Check("fire-owned-defaults-only-layer",coldLayer.All(float.IsFinite)&&coldLayer.Where((_,i)=>i%4!=3).Any(v=>v>0),
                        "Saved Material defaults alone supply the atlas and four fields, producing a finite nonzero transparent emission layer without game-frame texture bindings.");
                }
                finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
            }
            fire.Controller.Move(.75f,new(.3f,.25f,.1f));fire.Controller.Burst(.75f,2,10);
            foreach(float time in new[]{.875f,1.47f,1.55f,3.55f,4.75f})
            {
                fire.Controller.Seek(time);var frame=fire.Controller.Frame();job.SetParameters(session,session.Revision,p.Emitter.PassId,p.WithFrame(frame));session.Draw(input);
                VfxFireGeometryOracle(fire,frame,frame,movedCamera,session.ReadPipelineTensor,checkPrevious:false);
            }
            fire.Controller.Seek(.25f);job.SetParameters(session,session.Revision,p.Emitter.PassId,p.WithFrame(fire.Controller.Frame()));session.Draw(input);
            Check("fire-rewind-invalidates-prior",session.ReadPipelineTensor(p.Correspondence!.ResourceId).Where((_,i)=>i%4==0).All(v=>v==0),
                "Rewind reconstructs the bounded timeline and refuses prior shape correspondence.");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        var extremeOptions=options with{Emitter=options.Emitter with{Seed=1023,Radius=1},Shape=new()
        {
            Aspect=new(4,4),SizeOverLife=new(new(0,4),new(.18f,4),new(.7f,4),new(1,4)),
            InitialRotationRadians=MathF.Tau,RotationSpreadRadians=MathF.Tau,AngularVelocityRadians=-8,AngularVelocitySpreadRadians=8,
            SwayAmplitude=new(1,-1,1),SwayFrequencyHz=8
        }};
        // A quarter cycle avoids mathematically tied centers whose GPU sin rounding can legitimately reorder depth.
        var extreme=new FireLabScene(report.BuildHash,extremeOptions,fixtureAppearance,scheduleDemo:false);extreme.Controller.Burst(0,7,8);extreme.Controller.Seek(.53125f);
        using(var maxSession=job.CreateSession(paths,settings,effects))
        {
            try
            {
                var frame=extreme.Frame(camera);var applied=job.TryApply(maxSession,maxSession.Revision,frame,"world",settings,effects,extreme.Compose,VfxTemporalProfile());AtmosphereTeardowns(applied,report);
                Check("fire-extreme-shape-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                maxSession.Draw(frame.ToForwardFrameInput());var state=extreme.Controller.Frame();
                VfxFireGeometryOracle(extreme,state,state,camera,maxSession.ReadPipelineTensor,checkPrevious:false);
            }
            finally{maxSession.Dispose();report.Teardowns.Add(maxSession.Resources());}
        }
        Check("fire-native-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),
            "Accepted and owned-cold owners reclaim every tracked native resource.");
    }

    private static float VfxFireCurve(RenderScalarCurve4 curve,float age)
    {
        Vector2[] keys=[curve.P0,curve.P1,curve.P2,curve.P3];age=Math.Clamp(age,0,1);
        int index=0;while(index<2&&age>keys[index+1].X)index++;
        return keys[index].Y+(keys[index+1].Y-keys[index].Y)*(age-keys[index].X)/(keys[index+1].X-keys[index].X);
    }
    private static (Vector3 Center,float Radius,float Angle) VfxFireShape(GpuBillboardParticleOptions options,VfxEmitterBirth? birth,float time)
    {
        if(birth is not{} particle)return(options.Emitter.Origin,0,0);
        var shape=options.Shape!;float elapsed=Math.Clamp(time-particle.Time,0,options.Emitter.LifetimeSeconds),age=elapsed/options.Emitter.LifetimeSeconds;
        // Integer modular phases independently evaluated from stable ordinal, rather than calling authoring helpers.
        long generation=particle.Ordinal+1L;float u=(generation+17L*options.Emitter.Seed)%1021/1021f;
        float v=(17*generation+13L*options.Emitter.Seed)%1031/1031f;
        float angle=shape.InitialRotationRadians+shape.RotationSpreadRadians*(2*u-1)+elapsed*(shape.AngularVelocityRadians+shape.AngularVelocitySpreadRadians*(2*v-1));
        var center=particle.Origin+particle.Velocity*elapsed+options.Emitter.Gravity*(.5f*elapsed*elapsed);
        double phase=2*Math.PI*u,wave=2*Math.PI*shape.SwayFrequencyHz*elapsed;
        center+=new Vector3((float)(shape.SwayAmplitude.X*(Math.Sin(wave+phase)-Math.Sin(phase))),
            (float)(shape.SwayAmplitude.Y*(Math.Sin(wave+phase+2.094395102)-Math.Sin(phase+2.094395102))),
            (float)(shape.SwayAmplitude.Z*(Math.Sin(wave+phase+4.188790205)-Math.Sin(phase+4.188790205))));
        float radius=age<1?options.Emitter.Radius*.707106781f*VfxFireCurve(shape.SizeOverLife,age):0;
        return(center,radius,angle);
    }
    private static Vector2 VfxFireRotate(Vector2 point,float angle)
        =>new(point.X*MathF.Cos(angle)-point.Y*MathF.Sin(angle),point.X*MathF.Sin(angle)+point.Y*MathF.Cos(angle));
    private static void VfxFireGeometryOracle(FireLabScene fire,GpuParticleEmitterFrame previous,GpuParticleEmitterFrame current,
        ForwardCamera camera,Func<string,float[]> read,bool checkPrevious=true)
    {
        var p=fire.Particles!;var options=fire.Options;var births=VfxEmitterReference(options.Emitter,current);var oldBirths=VfxEmitterReference(options.Emitter,previous);
        var centers=read(p.Centers.ResourceId);var vertices=read(p.Emitter.Vertices.ResourceId);var order=read(p.SortedSlots.ResourceId);
        var oldShape=checkPrevious?read(p.PreviousShape!.ResourceId):[];var basis=VfxTemporalBasis(camera);
        var normal=Vector3.Normalize(Vector3.Cross(basis.Right,basis.Up));
        var midpoint=VfxTemporalUnproject(camera,new(.5f),.5f);if(Vector3.Dot(normal,midpoint-camera.Eye)>=0)normal=-normal;
        int[] expectedOrder=Enumerable.Range(0,options.Emitter.Capacity)
            .OrderByDescending(slot=>births[slot] is{} birth&&current.Time-birth.Time<options.Emitter.LifetimeSeconds)
            .ThenByDescending(slot=>births[slot] is{} birth&&current.Time-birth.Time<options.Emitter.LifetimeSeconds
                ?Vector3.Dot(VfxFireShape(options,births[slot],current.Time).Center-camera.Eye,-normal):0)
            .ThenBy(slot=>slot).ToArray();
        bool sorted=expectedOrder.SequenceEqual(Enumerable.Range(0,options.Emitter.Capacity).Select(rank=>(int)order[rank*4]));
        var bounds=options.GeometryBounds;bool inBounds=true;
        double error=0,priorError=0;Vector2[] corners=[new(-1,-1),new(1,-1),new(1,1),new(-1,1)];
        for(int rank=0;rank<options.Emitter.Capacity;rank++)
        {
            int slot=(int)order[rank*4];var shape=VfxFireShape(options,births[slot],current.Time);int record=slot*4;
            error=Math.Max(error,Vector3.Distance(shape.Center,new(centers[record],centers[record+1],centers[record+2])));
            for(int corner=0;corner<4;corner++)
            {
                var local=VfxFireRotate(corners[corner]*options.Shape!.Aspect,shape.Angle)*shape.Radius;
                var expected=shape.Center+basis.Right*local.X+basis.Up*local.Y;int offset=(rank*4+corner)*8;
                var actual=new Vector3(vertices[offset],vertices[offset+1],vertices[offset+2]);error=Math.Max(error,Vector3.Distance(expected,actual));
                inBounds&=actual.X>=bounds.Minimum.X&&actual.Y>=bounds.Minimum.Y&&actual.Z>=bounds.Minimum.Z
                    &&actual.X<=bounds.Maximum.X&&actual.Y<=bounds.Maximum.Y&&actual.Z<=bounds.Maximum.Z;
            }
            if(checkPrevious)
            {
                var before=VfxFireShape(options,oldBirths[slot],previous.Time);
                priorError=Math.Max(priorError,Vector3.Distance(before.Center,new(oldShape[record],oldShape[record+1],oldShape[record+2])));
                priorError=Math.Max(priorError,Math.Abs(before.Radius-oldShape[record+3]));
            }
        }
        Check(checkPrevious?"fire-current-prior-shape-oracle":"fire-current-geometry-oracle-"+current.Time,error<.0005&&priorError<.0005&&vertices.All(float.IsFinite)&&inBounds&&sorted,
            "Independent birth/curve/integer phase/analytic displacement/full rotated quad/Bounds/permutation oracle; current error="+error+" prior error="+priorError+" bounds="+inBounds+" order="+sorted);
    }
    private static void VfxFireMotionOracle(FireLabScene fire,GpuParticleEmitterFrame previous,GpuParticleEmitterFrame current,
        ForwardCamera oldCamera,ForwardCamera camera,int width,int height,Func<string,float[]> read)
    {
        var births=VfxEmitterReference(fire.Options.Emitter,current);var oldBirths=VfxEmitterReference(fire.Options.Emitter,previous);
        var basis=VfxTemporalBasis(camera);var oldBasis=VfxTemporalBasis(oldCamera);var aspect=fire.Options.Shape!.Aspect;
        var motion=read(fire.View!.TransparentMotion.ResourceId);var guide=read(fire.View.TransparentGuide.ResourceId);int count=0;double uvError=0,depthError=0;
        for(int pixel=0;pixel<width*height;pixel++)
        {
            int offset=pixel*4;if(motion[offset+3]!=1||guide[offset+2]<.01f)continue;
            int ordinal=(int)guide[offset+1]-1,slot=ordinal%fire.Options.Emitter.Capacity;
            if(ordinal<0||births[slot] is not{} birth||oldBirths[slot] is not{} old||birth.Ordinal!=ordinal||old.Ordinal!=ordinal)continue;
            var now=VfxFireShape(fire.Options,birth,current.Time);var before=VfxFireShape(fire.Options,old,previous.Time);
            if(now.Radius<=0)continue;
            var uv=new Vector2((pixel%width+.5f)/width,(pixel/width+.5f)/height);var world=VfxTemporalUnproject(camera,uv,guide[offset]);var delta=world-now.Center;
            var currentPlane=new Vector2(Vector3.Dot(delta,basis.Right),Vector3.Dot(delta,basis.Up));
            var local=VfxFireRotate(currentPlane,-now.Angle)/(now.Radius*aspect);
            var oldPlane=VfxFireRotate(local*before.Radius*aspect,before.Angle);var oldPoint=before.Center+oldBasis.Right*oldPlane.X+oldBasis.Up*oldPlane.Y;
            var clip=Vector4.Transform(new Vector4(oldPoint,1),oldCamera.ViewProjection);var expected=new Vector2(clip.X/clip.W,clip.Y/clip.W)*.5f+new Vector2(.5f);
            uvError=Math.Max(uvError,Vector2.Distance(expected,new(motion[offset],motion[offset+1])));depthError=Math.Max(depthError,Math.Abs(clip.Z/clip.W-motion[offset+2]));count++;
        }
        Check("fire-rotated-sway-prior-point-oracle",count>=8&&uvError<.002&&depthError<.0001,
            "Independent inverse current rotation/aspect and old basis predict actual transparent prior points; pixels="+count+" uv="+uvError+" depth="+depthError);
    }
}
