using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxSmoke;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int VfxBillboardRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders" or "--scope" or "--legacy-owned")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string scope=options.GetValueOrDefault("--scope","all");if(scope is not("all" or "legacy" or "appearance" or "temporal" or "direct-temporal" or "budget-sort"))return 2;
        if(options.ContainsKey("--legacy-owned")&&scope!="direct-temporal")return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,
            HostPath=Environment.ProcessPath!,BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")))};
        try
        {
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker);
            if(scope is "all" or "legacy")
            {
            VfxBillboardCpu();var lab=new SmokeLabScene(report.BuildHash);
            var built=job.Build(c=>lab.Compose(c),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
            Check("sprite-public-cook",built.Succeeded,string.Join(';',built.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            string json=ColorPipelineJson.Write(built.RequirePlan());File.WriteAllText(Path.Combine(output,"plan.json"),json);
            Check("sprite-owned-plan-roundtrip",ColorPipelineJson.Write(ColorPipelineJson.Load(Path.Combine(output,"plan.json")))==json
                &&built.RequirePlan().InspectHistory().Length==3,"Public Compute/Geometry/Camera and numeric input roles round-trip with three explicit Histories.");
            }
            if(scope is "all" or "appearance"){cooker.BeginJob();VfxBillboardAppearanceCpu(job,output);}
            if(scope is "all" or "temporal"){cooker.BeginJob();VfxBillboardTemporalCpuChecks(job);}
            if(scope=="direct-temporal"){cooker.BeginJob();VfxTransparentDirectCpu(job,output,options.GetValueOrDefault("--legacy-owned"));}
            if(gpu){cooker.BeginJob();VfxBillboardGpu(job,cooker,options["--shaders"],output,report,scope);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static void VfxBillboardCpu()
    {
        var options=new GpuBillboardParticleOptions();var mesh=GpuBillboardParticleAuthoring.CreateMesh("sprite",options);mesh.Validate();
        Check("sprite-quad-abi",mesh.Vertices.Length==256&&mesh.Indices.Length==384&&Marshal.SizeOf<ForwardVertex>()==32,
            "64 slots use four vertices and six indices each, keeping the established Position/Normal/UV 32-byte ABI.");
        Reject("sprite-sort-capacity",()=>new GpuBillboardParticleOptions{Emitter=options.Emitter with{Capacity=256}}.Validate());
        Reject("sprite-atlas-range",()=>new GpuBillboardParticleOptions{AtlasColumns=9}.Validate());
        Reject("sprite-size-finite",()=>new GpuBillboardParticleOptions{InitialSizeFraction=float.NaN}.Validate());
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
        g.EnsureNative(new("cameraProbe",ShaderValueType.Float4,ShaderSemantic.None,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"float4(p,1.0)",[ShaderStage.Compute],["float32"]));
        var cameraOnly=b.Build("eye",g.Call<ShaderFloat4>("cameraProbe",new("<VfxBillboardChecks>"),ShaderValue.From(RenderViewShader.Eye(g))));
        Check("sprite-camera-without-depth-dependency",RenderViewInputs.RequiresView(cameraOnly.Program)&&!RenderViewInputs.RequiresImplicitDepth(cameraOnly.Program),
            "Runtime View supplies Camera coordinates before Geometry without an implicit scene Depth dependency.");
        var smoke=new SmokeLabScene(new string('a',64));var generated=ShaderCompiler.Generate(smoke.Material.Program,bindingAbi:MaterialShaderAuthoring.AbiFor(smoke.Material.Program));
        Check("sprite-explicit-opacity-abi",generated.Success&&MaterialShaderAuthoring.IsPremultiplied(smoke.Material.Program)
            &&MaterialShaderAuthoring.RequiresOpaqueDepth(smoke.Material.Program)&&MaterialShaderAuthoring.AbiFor(smoke.Material.Program)==MaterialShaderAuthoring.PremultipliedSurfaceBindingAbi,
            "Explicit premultiplied Surface and opaque-device-depth inputs have their own retained Material ABI.");
        RenderShaderDefinition ConstantOpacity(bool premultiplied,float alpha)
        {
            var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;
            var surface=new ShaderMaterialSurface(g.Constant(new Vector4(.3f,.4f,.5f,alpha),ShaderSemantic.LinearColor),g.Constant(0f),g.Constant(1f),g.Constant(Vector3.Zero,ShaderSemantic.LinearColor),g.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal));
            return premultiplied?b.BuildPremultipliedSurface("opacity",surface):b.BuildSurface("opacity",surface);
        }
        var explicitAlpha=ConstantOpacity(true,.5f);var empty=new Dictionary<string,Vector4>();
        Check("sprite-reference-opacity",ShaderEvaluator.EvaluateSurface(explicitAlpha.Program,empty).BaseColor.W==.5f,"CPU Surface reference accepts finite explicit opacity without premultiplying author RGB.");
        bool InvalidSurface(Action action){try{action();return false;}catch(ShaderBuildException){return true;}}
        Check("sprite-old-opaque-alpha-one",InvalidSurface(()=>ShaderEvaluator.EvaluateSurface(ConstantOpacity(false,.5f).Program,empty)),"Opaque Surface still requires alpha exactly one.");
        Check("sprite-opacity-range",InvalidSurface(()=>ShaderEvaluator.EvaluateSurface(ConstantOpacity(true,1.01f).Program,empty)),"Explicit opacity above one is refused.");
        Reject("sprite-gbuffer-marker-rejected",()=>MaterialShaderAuthoring.ValidateGBuffer(explicitAlpha.Program,MaterialShaderAuthoring.Vertex(),RenderGBufferLayout.Standard));
        var frame=smoke.Frame(0,192,128).ToForwardFrameInput();
        Reject("sprite-identity-world-required",()=>ForwardFrameValidation.Validate(frame with{Scene=frame.Scene with{Instances=frame.Scene.Instances.Select(i=>i.ObjectId==3?i with{World=Matrix4x4.CreateTranslation(1,0,0)}:i).ToArray()}}));
        Reject("sprite-shadow-rejected",()=>ForwardFrameValidation.Validate(frame with{Scene=frame.Scene with{Instances=frame.Scene.Instances.Select(i=>i.ObjectId==3?i with{CastShadow=true}:i).ToArray()}}));
        Reject("sprite-multiple-transparent-instances",()=>ForwardFrameValidation.Validate(frame with{Scene=frame.Scene with{Instances=frame.Scene.Instances.Append(frame.Scene.Instances.Single(i=>i.ObjectId==3) with{SourceEntityId="second",ObjectId=4}).ToArray()}}));
        var profile=new RenderTargetProfile("windows-vfx",1,"windows",["forward-v1"],requiredFeatures:["forward-premultiplied-hdr-v1"]);
        Reject("sprite-required-blend-fact",()=>RenderTargetCatalog.ValidateCompilation(profile,TargetDeclaredCapabilities()));
    }
    private static void VfxBillboardOracle(string name,SmokeLabScene lab,GpuParticleEmitterFrame frame,ForwardCamera camera,
        Func<string,float[]> read)
    {
        var p=lab.Particles!;var o=lab.Options;var reference=VfxEmitterReference(o.Emitter,frame);
        float[] centers=read(p.Centers.ResourceId),keys=read(p.Keys.ResourceId),ranks=read(p.Ranks.ResourceId),order=read(p.SortedSlots.ResourceId),vertices=read(p.Emitter.Vertices.ResourceId);
        Matrix4x4.Invert(camera.ViewProjection,out var inverse);
        Vector3 Unproject(float x,float y){var h=Vector4.Transform(new Vector4(x*2-1,y*2-1,.5f,1),inverse);return new(h.X/h.W,h.Y/h.W,h.Z/h.W);}
        var midpoint=Unproject(.5f,.5f);var right=Vector3.Normalize(Unproject(.75f,.5f)-midpoint);var up=Vector3.Normalize(Unproject(.5f,.25f)-midpoint);up=Vector3.Normalize(up-right*Vector3.Dot(up,right));
        var normal=Vector3.Normalize(Vector3.Cross(right,up));if(Vector3.Dot(normal,midpoint-camera.Eye)>=0)normal=-normal;
        float CpuAge(int slot)=>reference[slot] is {} birth?Math.Clamp((frame.Time-birth.Time)/o.Emitter.LifetimeSeconds,0,1):1;
        Vector3 CpuCenter(int slot)
        {
            float elapsed=CpuAge(slot)*o.Emitter.LifetimeSeconds;
            return reference[slot] is {} birth?birth.Origin+birth.Velocity*elapsed+o.Emitter.Gravity*(.5f*elapsed*elapsed):o.Emitter.Origin;
        }
        bool CpuAlive(int slot)=>reference[slot] is not null&&CpuAge(slot)<1;
        // Expected ordering is derived only from the CPU event timeline and Camera, never the GPU keys.
        var expectedOrder=Enumerable.Range(0,o.Emitter.Capacity).OrderByDescending(CpuAlive)
            .ThenByDescending(s=>CpuAlive(s)?Vector3.Dot(CpuCenter(s)-camera.Eye,-normal):0).ThenBy(s=>s).ToArray();
        double centerError=0,geometryError=0,keyError=0;bool permutation=true,bounds=true;
        Vector2[] corners=[new(0,0),new(1,0),new(1,1),new(0,1)];var envelope=o.Emitter.Bounds;
        float Smooth(float a,float z,float x){float t=Math.Clamp((x-a)/(z-a),0,1);return t*t*(3-2*t);}
        for(int rank=0;rank<o.Emitter.Capacity;rank++)
        {
            int slot=expectedOrder[rank];var born=reference[slot];float age=born is {} birth?Math.Clamp((frame.Time-birth.Time)/o.Emitter.LifetimeSeconds,0,1):1;
            float elapsed=age*o.Emitter.LifetimeSeconds;var center=born is {} active?active.Origin+active.Velocity*elapsed+o.Emitter.Gravity*(.5f*elapsed*elapsed):o.Emitter.Origin;
            centerError=Math.Max(centerError,Vector3.Distance(center,new(centers[slot*4],centers[slot*4+1],centers[slot*4+2])));
            keyError=Math.Max(keyError,Math.Abs(keys[slot*4]-Vector3.Dot(center-camera.Eye,-normal)));
            int generation=born is {} current?current.Ordinal+1:0;float alive=CpuAlive(slot)?1:0;
            keyError=Math.Max(keyError,Math.Abs(centers[slot*4+3]-age));
            permutation&=order[rank*4]==slot&&ranks[slot*4]==rank&&order[rank*4+1]==generation&&order[rank*4+2]==alive
                &&keys[slot*4+1]==slot&&keys[slot*4+2]==generation&&keys[slot*4+3]==alive;
            float radius=o.Emitter.Radius/MathF.Sqrt(2)*(o.InitialSizeFraction+(1-o.InitialSizeFraction)*age)
                *(o.InterpolatedAppearance?(age<1?1:0):Smooth(0,o.FadeInFraction,age)*(1-Smooth(1-o.FadeOutFraction,1,age)));
            int atlas=Math.Min((int)(age*o.AtlasColumns*o.AtlasRows),o.AtlasColumns*o.AtlasRows-1);
            for(int v=0;v<4;v++)
            {
                int i=rank*32+v*8;var actual=new Vector3(vertices[i],vertices[i+1],vertices[i+2]);var expected=center+((corners[v].X*2-1)*right+(corners[v].Y*2-1)*up)*radius;
                geometryError=Math.Max(geometryError,Vector3.Distance(actual,expected));geometryError=Math.Max(geometryError,Vector3.Distance(normal,new(vertices[i+3],vertices[i+4],vertices[i+5])));
                geometryError=Math.Max(geometryError,Math.Abs(vertices[i+6]-(o.InterpolatedAppearance?rank*2+corners[v].X:(atlas%o.AtlasColumns+corners[v].X)/o.AtlasColumns)));
                geometryError=Math.Max(geometryError,Math.Abs(vertices[i+7]-(o.InterpolatedAppearance?corners[v].Y:(atlas/o.AtlasColumns+corners[v].Y)/o.AtlasRows)));
                bounds&=actual.X>=envelope.Minimum.X&&actual.Y>=envelope.Minimum.Y&&actual.Z>=envelope.Minimum.Z&&actual.X<=envelope.Maximum.X&&actual.Y<=envelope.Maximum.Y&&actual.Z<=envelope.Maximum.Z;
            }
        }
        Check(name,permutation&&bounds&&centerError<.0003&&geometryError<.0005&&keyError<.0005&&vertices.All(float.IsFinite),
            "Independent event/Camera oracle checks permutation, generations, centers, full quad Position/Normal/UV and Bounds; center="+centerError+" geometry="+geometryError+" key="+keyError);
    }
    private static void VfxBillboardGpu(RenderAuthoringJob job,ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report,string scope)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(192,128,192,128);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        if (scope == "budget-sort") { VfxBudgetSortGpu(job, paths, settings, effects, report); return; }
        if(scope=="appearance"){VfxBillboardAppearanceGpu(job,paths,settings,effects,output,report);return;}
        if(scope=="temporal"){VfxBillboardTemporalGpu(job,paths,settings,effects,output,report);return;}
        if(scope=="direct-temporal")
        {
            VfxBillboardTemporalGpu(job,paths,settings,effects,output,report,directLayer:true);
            cooker.BeginJob();VfxTransparentDirectPairGpu(job,paths,settings,effects,output,report);return;
        }
        var lab=new SmokeLabScene(report.BuildHash);var source=lab.Frame(0,192,128);var input=source.ToForwardFrameInput();using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        try
        {
            var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,c=>lab.Compose(c),RenderTargetProfile.WindowsLight);AtmosphereTeardowns(applied,report);
            Check("sprite-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var p=lab.Particles!;session.Capture(input);VfxBillboardOracle("sprite-cold-quad-oracle",lab,lab.Controller.Frame(),source.Camera,session.ReadPipelineTensor);
            lab.Controller.Seek(1.5f);job.SetParameters(session,session.Revision,p.Emitter.PassId,p.WithFrame(lab.Controller.Frame()));
            var animated=session.Capture(input);VfxBillboardOracle("sprite-live-sort-oracle",lab,lab.Controller.Frame(),source.Camera,session.ReadPipelineTensor);SaveCompositionCapture("smoke-015",animated,report,output);
            var births=session.ReadPipelineTensor(p.Emitter.Births.ResourceId);var velocities=session.ReadPipelineTensor(p.Emitter.Velocities.ResourceId);var generations=session.InspectColorHistory().Select(h=>h.Generation).ToArray();
            var moved=lab.Frame(3,192,128).ToForwardFrameInput();moved=moved with{Binding=moved.Binding with{Tick=input.Binding.Tick}};
            var rolled=session.Capture(moved);VfxBillboardOracle("sprite-camera-roll-oracle",lab,lab.Controller.Frame(),moved.Scene.Camera,session.ReadPipelineTensor);
            Check("sprite-camera-preserves-particles",SameBits(births,session.ReadPipelineTensor(p.Emitter.Births.ResourceId))&&SameBits(velocities,session.ReadPipelineTensor(p.Emitter.Velocities.ResourceId))&&generations.SequenceEqual(session.InspectColorHistory().Select(h=>h.Generation)),
                "Camera movement and roll recompute sorting/Geometry without changing accepted particle state or any History generation.");
            int cooks=cooker.CookCount;long created=session.Resources().Created;var normalDraw=session.Draw(moved);
            Check("sprite-normal-gpu-only",normalDraw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}&&cooker.CookCount==cooks&&session.Resources().Created==created,
                "Sorting, vertex stream and opaque-depth snapshot stay on GPU with no normal pixel/particle transfer or resource creation.");
            byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"smoke.dpv"),saved);File.WriteAllText(Path.Combine(output,"smoke-input.json"),lab.Controller.Save());
            using(var cold=DevelopmentPipelinePackage.Load(saved).CreateRenderer())
            {
                try{cold.DrawComposition(source,"world");VfxBillboardOracle("sprite-owned-cold-oracle",lab,lab.Controller.Frame(),source.Camera,cold.ReadPipelineTensor);}
                finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
            }
            long revision=session.Revision;var invalid=job.TryApply(session,revision,source,"world",settings,effects,c=>
            {
                var b=new RenderShaderBuilder(RenderShaderKind.Compute);var stream=c.Resources.StorageBuffer("invalid",lab.Options.Emitter.VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
                c.Compute("invalid",stream,b.Build("zero",b.Graph.Constant(Vector4.Zero)));c.Resources.GeometryVertices("smoke",stream,lab.Options.Emitter.Bounds);
                c.Material("smokeSurface",lab.Material);return c.Forward("scene","world","view").Color;
            },RenderTargetProfile.WindowsLight);AtmosphereTeardowns(invalid,report);
            Check("sprite-failed-geometry-keeps-owner",!invalid.Applied&&invalid.Diagnostics.Any(d=>d.Message.Contains("RENDER_GEOMETRY_GPU_INVALID"))&&session.Revision==revision
                &&job.SaveCurrent(session).SequenceEqual(saved)&&session.Capture(moved).ColorRgba.SequenceEqual(rolled.ColorRgba),
                "Failed Geometry candidate retains the accepted shader/input, revision and exact previous pixels.");
            VfxPremultipliedGpu(job,paths,settings,effects,output,report);
            VfxBillboardAdditionalGpu(job,paths,settings,effects,report);
            if(scope=="all")
            {
                cooker.BeginJob();VfxBillboardAppearanceGpu(job,paths,settings,effects,output,report);
                cooker.BeginJob();VfxBillboardTemporalGpu(job,paths,settings,effects,output,report);
            }
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("sprite-native-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),"Accepted/rejected/replayed owners reclaim all tracked Vulkan resources including opaque-depth snapshots.");
    }
    private static void VfxBudgetSortGpu(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, PipelineReport report)
    {
        var defaults = new GpuBillboardParticleOptions();
        var expanded = defaults with { Emitter = defaults.Emitter with { Capacity = 256, Rate = 160 } };
        Reject("sprite-unbudgeted-capacity", expanded.Validate);
        var budget = new RenderBudgetPolicy();
        var lab = new SmokeLabScene(report.BuildHash, expanded with { DeviceBudget = budget });
        var source = lab.Frame(0, 192, 128);
        using var session = job.CreateSession(paths, settings, effects);
        report.Device = session.DeviceInfo;
        try
        {
            var rejected = job.TryApply(session, session.Revision, source, "world", settings, effects, lab.Compose, RenderTargetProfile.WindowsLight);
            Check("sprite-composer-budget-required", !rejected.Applied && rejected.Diagnostics.Any(d => d.Message.Contains("GPU_BILLBOARD_DEVICE_BUDGET_REQUIRED")), "The expanded sort needs an explicitly budgeted composer.");
            var applied = job.TryApply(session, session.Revision, source, "world", settings, effects, composer =>
            {
                composer.Resources.UseDeviceBudget(budget);
                return lab.Compose(composer);
            }, RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report);
            Check("sprite-bitonic-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var particles = lab.Particles!;
            var input = source.ToForwardFrameInput();
            session.Capture(input);
            VfxBillboardOracle("sprite-bitonic-cold", lab, lab.Controller.Frame(), source.Camera, session.ReadPipelineTensor);
            lab.Controller.Seek(1.5f);
            job.SetParameters(session, session.Revision, particles.Emitter.PassId, particles.WithFrame(lab.Controller.Frame()));
            session.Capture(input);
            VfxBillboardOracle("sprite-bitonic-live", lab, lab.Controller.Frame(), source.Camera, session.ReadPipelineTensor);
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("sprite-bitonic-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0), "All sort resources are reclaimed.");
    }
    private static void VfxPremultipliedGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,string output,PipelineReport report)
    {
        void SaveOracleCapture(string name,ForwardFrameCapture frame)
            =>SaveCompositionCapture(name,new PipelineFrameCapture(settings.RenderWidth,settings.RenderHeight,settings.OutputWidth,settings.OutputHeight,
                frame.ColorRgba,frame.Binding,settings,frame.Graph,frame.PassTimings,frame.Resources,frame.Origin,frame.Scope)
                {ExecutedBarriers=frame.ExecutedBarriers,GpuTimestamps=frame.GpuTimestamps},report,output);
        RenderShaderDefinition Material(bool soft)
        {
            var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
            g.EnsureNative(new("testTint",ShaderValueType.Float3,ShaderSemantic.LinearColor,[new("uv",ShaderValueType.Float2)],
                "uv.x<0.5?float3(2.0,0.4,0.1):float3(0.2,0.5,1.5)",[ShaderStage.Fragment],["float32"]));
            var tint=g.Call<ShaderFloat3>("testTint",new("<VfxPremultipliedGpu>"),ShaderValue.From(uv));var alpha=g.Constant(.5f);
            if(soft)alpha=g.Multiply(alpha,g.Saturate(g.Divide(g.Subtract(b.MaterialOpaqueDeviceDepth(),b.MaterialFragmentDeviceDepth()),g.Constant(.01f))));
            return b.BuildPremultipliedSurface(soft?"softOracle":"blendOracle",new(g.Compose(tint,alpha),g.Constant(0f),g.Constant(1f),g.Constant(Vector3.Zero,ShaderSemantic.LinearColor),g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)){LightingRadiance=tint});
        }
        var mesh=ForwardGeometry.Quad("layers",.6f);var far=mesh.Vertices.Select(v=>v with{Uv=new(.1f,.5f)}).ToArray();
        var near=mesh.Vertices.Select(v=>v with{Position=v.Position with{Z=.3f},Uv=new(.9f,.5f)}).ToArray();
        mesh=mesh with{Vertices=far.Concat(near).ToArray(),Indices=[0,1,2,0,2,3,4,5,6,4,6,7]};
        var material=Material(false);
        var scene=new RenderSceneBuilder().AddMesh(mesh).AddMesh(ForwardGeometry.Quad("wall",.8f))
            .AddMaterial(new("transparent",new(0,0,0,1),0,.5f,[0,0,0,255],report.BuildHash,"blend oracle"){Blend=ForwardMaterialBlend.Premultiplied,ProgramBinding=material.MaterialBinding("surface")})
            .AddOpaqueMaterial("wall-material",new(.02f,.03f,.04f,1)).AddInstance("layers-object","layers","transparent",Matrix4x4.Identity,3,false)
            .AddInstance("wall-object","wall","wall-material",Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch);
        var source=scene.BuildFrame(Input(report.BuildHash).Binding,"view",shadowEnabled:false);var input=source.ToForwardFrameInput();
        using(var session=job.CreateSession(paths,settings,effects))
        {
            try
            {
                var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,c=>{c.Material("surface",material);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight);AtmosphereTeardowns(applied,report);
                Check("sprite-blend-oracle-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Message)));
                var owned=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));session.Dispose();
                using var renderer=owned.CreateRenderer();
                try
                {
                    var full=renderer.CapturePipelineDevelopment(input);var hdr=renderer.ReadPipelineTensor("extracted");var background=input with{Scene=input.Scene with{Instances=input.Scene.Instances.Where(i=>i.ObjectId!=3).ToArray()}};
                    var empty=renderer.CapturePipelineDevelopment(background);var baseHdr=renderer.ReadPipelineTensor("extracted");double error=0;int compared=0;
                    for(int p=0;p<full.ObjectIds.Length;p++)if(full.ObjectIds[p]==1&&full.Depth[p]==.8f)
                    {for(int c=0;c<3;c++){float farColor=new Vector3(2,.4f,.1f)[c],nearColor=new Vector3(.2f,.5f,1.5f)[c];error=Math.Max(error,Math.Abs(hdr[p*4+c]-(nearColor*.5f+farColor*.25f+baseHdr[p*4+c]*.25f)));}compared++;}
                    Check("sprite-premultiplied-over-oracle",compared>10&&error<.002&&full.Depth.SequenceEqual(empty.Depth)&&full.ObjectIds.SequenceEqual(empty.ObjectIds)
                        &&hdr.Where((_,i)=>i%4==3).SequenceEqual(baseHdr.Where((_,i)=>i%4==3)),
                        "Two ordered layers equal independent premultiplied over arithmetic while retaining opaque Depth, IDs and alpha; pixels="+compared+" error="+error);
                    SaveOracleCapture("smoke-over-oracle",full);
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        material=Material(true);scene=new RenderSceneBuilder()
            .AddMesh(ForwardGeometry.Quad("layers",.799f) with{Vertices=ForwardGeometry.Quad("layers",.799f).Vertices.Select(v=>v with{Uv=new(.1f,.5f)}).ToArray()})
            .AddMesh(ForwardGeometry.Quad("wall",.8f)).AddMaterial(input.Scene.Materials[0] with{ProgramBinding=material.MaterialBinding("surface")})
            .AddOpaqueMaterial("wall-material",new(.02f,.03f,.04f,1)).AddInstance("layers-object","layers","transparent",Matrix4x4.Identity,3,false)
            .AddInstance("wall-object","wall","wall-material",Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch);
        source=scene.BuildFrame(Input(report.BuildHash).Binding,"view",shadowEnabled:false);input=source.ToForwardFrameInput();
        using(var session=job.CreateSession(paths,settings,effects))
        {
            try
            {
                var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,c=>{c.Material("surface",material);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight);AtmosphereTeardowns(applied,report);
                Check("sprite-soft-depth-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Message)));
                var owned=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));session.Dispose();
                using var renderer=owned.CreateRenderer();
                try
                {
                    var soft=renderer.CapturePipelineDevelopment(input);var hdr=renderer.ReadPipelineTensor("extracted");renderer.CapturePipelineDevelopment(input with{Scene=input.Scene with{Instances=input.Scene.Instances.Where(i=>i.ObjectId!=3).ToArray()}});var baseHdr=renderer.ReadPipelineTensor("extracted");
                    double error=0;int compared=0;float alpha=.5f*(.8f-.799f)/.01f;
                    for(int p=0;p<soft.ObjectIds.Length;p++)if(soft.ObjectIds[p]==1&&soft.Depth[p]==.8f)
                    {for(int c=0;c<3;c++)error=Math.Max(error,Math.Abs(hdr[p*4+c]-(new Vector3(2,.4f,.1f)[c]*alpha+baseHdr[p*4+c]*(1-alpha))));compared++;}
                    Check("sprite-soft-device-depth-oracle",compared>10&&error<.002,"Same-View opaque snapshot controls coverage at known .001 device-depth gap; alpha="+alpha+" error="+error);
                    Check("sprite-depth-snapshot-graph",soft.Graph.Passes.Any(p=>p.Id.Contains("opaque-depth",StringComparison.Ordinal))
                        &&soft.ExecutedBarriers.Any(b=>b.Execution.Contains("opaque",StringComparison.Ordinal)||b.Plan.ResourceId.Contains("opaque-depth",StringComparison.Ordinal)),
                        "Opaque→Depth copy→transparent phases and their actual Vulkan barriers are visible in Graph diagnostics.");
                    SaveOracleCapture("smoke-soft-oracle",soft);
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
    }
}
