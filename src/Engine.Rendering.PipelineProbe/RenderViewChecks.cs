using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static ShaderProgram ViewWitness(bool metrics=false)
    {
        var b=new ShaderGraphBuilder();
        if(metrics)
        {
            b.RegisterNative(new("showMetrics",ShaderValueType.Float4,ShaderSemantic.LinearColor,
                [new("z",ShaderValueType.Float),new("d",ShaderValueType.Float),new("valid",ShaderValueType.Bool),new("deviceZ",ShaderValueType.Float)],
                "float4(z,d,valid?1.0:0.0,deviceZ)",[ShaderStage.Compute],[]));
            return b.Build("viewMetrics",b.Call<ShaderFloat4>("showMetrics",null,ShaderValue.From(b.Input<ShaderFloat>("viewDepth")),ShaderValue.From(b.Input<ShaderFloat>("cameraDistance")),ShaderValue.From(b.Input<ShaderBool>("surfaceValid")),ShaderValue.From(b.Input<ShaderFloat>("depth"))));
        }
        b.RegisterNative(new("showWorld",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("position",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"float4(position,1.0)",[ShaderStage.Compute],[]));
        return b.Build("viewWorld",b.Call<ShaderFloat4>("showWorld",null,ShaderValue.From(b.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition))));
    }
    private static ShaderProgram ViewFog(bool sampled=false,bool invalid=false)
    {
        var b=new ShaderGraphBuilder();var color=sampled?b.Sample(b.ColorBuffer("source"),b.Input<ShaderFloat2>("uv"),b.Constant(0f)):b.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var distance=b.Input<ShaderFloat>("cameraDistance");if(invalid)distance=b.Divide(distance,b.Constant(0f));
        // A game-authored Beer-Lambert expression; there is no engine-specific Fog pass.
        var amount=b.Subtract(b.Constant(1f),b.Exp(b.Multiply(b.Constant(-1f),b.Multiply(distance,b.Uniform<ShaderFloat>("density")))));
        var fog=b.Lerp(color,b.Uniform<ShaderFloat4>("fogColor",ShaderSemantic.LinearColor),amount);
        return b.Build("distanceFog",b.Select(b.Input<ShaderBool>("surfaceValid"),fog,color));
    }
    private static Dictionary<string,float[]> ViewFogUniforms(float density=.18f)=>new(){{"density",[density]},{"fogColor",[.2f,.3f,.5f,1]}};
    private static ColorPipelinePlan ViewFogPlan(PostShaderPackage package,float density=.18f)
    {
        var b=new ColorPipelineBuilder();var samples=package.Program.Resources.Length==0?null:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Color(b.SceneColor)}};
        var fog=b.Shader("fog",b.SceneColor,package,ViewFogUniforms(density),samples:samples);return b.Build(b.ToneMap("encode",fog));
    }
    private static int ViewRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>new PipelineFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();report.BuildHash=Hash(Encoding.UTF8.GetBytes(string.Join('\n',report.BuildFiles.Select(f=>f.Path+"="+f.Sha256))));
        try
        {
            var view=RenderViewInputs.Create(ForwardCamera.Patch);var sample=view.Sample(new(.7f,.2f),.25f);
            Check("view-cpu-orthographic",sample.SurfaceValid&&Vector3.Distance(sample.WorldPosition,new(.4f,-.6f,.25f))<1e-6&&MathF.Abs(sample.ViewDepth-3.75f)<1e-6&&MathF.Abs(sample.CameraDistance-new Vector3(.4f,-.6f,-3.75f).Length())<1e-6,"Independent identity projection and eye-distance formulas.");
            var background=view.Sample(new(.7f,.2f),1);Check("view-background",!background.SurfaceValid&&background.WorldPosition==Vector3.Zero&&background.ViewDepth==0&&background.CameraDistance==0,"Device depth 1 reserves the background convention.");
            Reject("view-singular-camera",()=>RenderViewInputs.Create(ForwardCamera.Patch with{ViewProjection=default}));Reject("view-nan-sample",()=>view.Sample(new(float.NaN,0),0));
            var data=view.ExportUniforms();data[0]=999;Check("view-owned-data",view.ExportUniforms()[0]==1,"CPU data export is isolated.");
            var wrong=new ShaderGraphBuilder();wrong.Input<ShaderFloat3>("worldPosition");var wrongProgram=wrong.Build("wrong",wrong.Constant(Vector4.One,ShaderSemantic.LinearColor));Reject("view-wrong-semantic",()=>ColorShaderAuthoring.Generate(wrongProgram));
            var uniform=new ShaderGraphBuilder();uniform.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);var reserved=uniform.Build("reserved",uniform.Scale(uniform.Constant(Vector4.One,ShaderSemantic.LinearColor),uniform.Uniform<ShaderFloat>("cameraDistance")));Reject("view-uniform-name-reserved",()=>ColorShaderAuthoring.Generate(reserved));
            var legacyNames=new ShaderGraphBuilder();var legacyColor=legacyNames.Scale(legacyNames.Constant(Vector4.One,ShaderSemantic.LinearColor),legacyNames.Uniform<ShaderFloat>("cameraDistance"));legacyNames.RegisterNative(new("worldPosition",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor)],"color",[ShaderStage.Compute],[]));var legacyProgram=legacyNames.Build("legacyNames",legacyNames.Call<ShaderFloat4>("worldPosition",null,ShaderValue.From(legacyColor)));var legacyPackage=CookSampling(options["--engine-root"],output,"legacy-view-names",legacyProgram);Check("view-legacy-names-preserved",legacyPackage.Manifest.BindingAbi==ColorShaderAuthoring.BindingAbi,"New View names do not retroactively invalidate uniforms or native functions in older ABI programs.");
            try{ShaderEvaluator.Evaluate(ViewFog(false,true),new Dictionary<string,Vector4>{{"color",Vector4.One},{"cameraDistance",new(4,0,0,0)},{"density",new(.18f,0,0,0)},{"fogColor",new(.2f,.3f,.5f,1)},{"surfaceValid",new(1,0,0,0)}});throw new RenderContractException("VERIFY_view-cpu-hidden-division");}catch(ShaderBuildException error){Check("view-cpu-hidden-division",error.Diagnostic.Code=="SHADER_REFERENCE_NONFINITE","CPU reference rejects division before exponent can hide infinity.");}
            var world=CookSampling(options["--engine-root"],output,"view-world",ViewWitness());var metrics=CookSampling(options["--engine-root"],output,"view-metrics",ViewWitness(true));var fog=CookSampling(options["--engine-root"],output,"view-fog",ViewFog());var sampled=CookSampling(options["--engine-root"],output,"view-sampled-fog",ViewFog(true));var invalid=CookSampling(options["--engine-root"],output,"view-invalid-fog",ViewFog(true,true));var invalidPure=CookSampling(options["--engine-root"],output,"view-invalid-pure-fog",ViewFog(false,true));
            Check("view-distinct-abi",world.Manifest.BindingAbi==ColorShaderAuthoring.ViewBindingAbi&&sampled.Manifest.BindingAbi==ColorShaderAuthoring.ViewSampledBindingAbi,"View data is part of the Cook identity without changing older programs.");
            var old=ColorShaderAuthoring.Preset("tint");var oldGenerated=ColorShaderAuthoring.Generate(old);Check("view-old-abi",oldGenerated.Manifest!.BindingAbi==ColorShaderAuthoring.BindingAbi,"Legacy resource-free ABI is preserved.");
            var legacy=Path.Combine(options["--engine-root"],"artifacts/development-history/direct-v2/run-CoreCLR/cook-tint/post.slang");if(File.Exists(legacy))Check("view-old-source-bytes",File.ReadAllText(legacy)==ColorShaderAuthoring.Wrap(old,oldGenerated),"Legacy Cook wrapper is byte-identical to the prior completed fixture.");
            foreach(var fixture in new[]{("view-plan.json",sampled,.18f),("view-alternate-plan.json",sampled,.4f),("view-failure-plan.json",invalid,.18f)})File.WriteAllText(Path.Combine(output,fixture.Item1),ColorPipelineJson.Write(ViewFogPlan(fixture.Item2,fixture.Item3)),new UTF8Encoding(false));
            var plan=ColorPipelineJson.Load(Path.Combine(output,"view-plan.json"));Check("view-plan-manifest",plan.Inspect()[0].ReadsDepth&&plan.Inspect()[0].ViewInputs.SequenceEqual(new[]{"cameraDistance","surfaceValid"})&&plan.Inspect()[0].Samples.Length==1,"Portable plan discovers typed View dependency and named sample together.");
            var inputs=plan.Inspect()[0].ViewInputs;inputs[0]="mutated";Check("view-inspect-owned",plan.Inspect()[0].ViewInputs[0]=="cameraDistance","View input inspection cannot mutate the plan.");
            if(gpu)
            {
                string shaders=Path.GetFullPath(options["--shaders"]);var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));ViewGpuChecks(paths,effects,world,metrics,fog,sampled,invalid,invalidPure,report,output);report.GpuStatus="passed";
            }
            report.Status="passed";
        }catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n",new UTF8Encoding(false));Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static ForwardFrameInput ViewScene(string hash,ForwardCamera camera,float scale)
    {
        return new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("plane",0)).AddOpaqueMaterial("paint",new(.8f,.4f,.2f,1)).AddInstance("fixture/plane","plane","paint",Matrix4x4.CreateScale(scale,scale,1)*Matrix4x4.CreateTranslation(0,0,.25f),101,false).AddCamera("view",camera with{Ambient=1,LightIntensity=0}).BuildFrame(SceneBuilderBinding(hash),"view",shadowEnabled:false).ToForwardFrameInput();
    }
    private static void ViewGpuChecks(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,PostShaderPackage world,PostShaderPackage metrics,PostShaderPackage fog,PostShaderPackage sampled,PostShaderPackage invalid,PostShaderPackage invalidPure,PipelineReport report,string output)
    {
        var settings=new RenderPipelineSettings(40,26,40,26);var b=new ColorPipelineBuilder();var w=b.Shader("world",b.SceneColor,world);var m=b.Shader("metrics",w,metrics);var plan=b.Build(b.ToneMap("encode",m));
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan}))
        {
            report.Device=renderer.DeviceInfo;var eye=new Vector3(2,1.5f,4);var target=new Vector3(0,0,.25f);const float fov=.7f,aspect=1.5f;
            var projection=Matrix4x4.CreatePerspectiveFieldOfView(fov,aspect,.1f,100);projection.M22=-projection.M22;
            var camera=ForwardCamera.Patch with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY)*projection,Eye=eye,ViewDirection=Vector3.Normalize(eye-target),Orthographic=false};
            foreach(var fixture in new[]{("orthographic",ForwardCamera.Patch,1.4f),("perspective",camera,4f),("moved",camera with{Eye=eye+new Vector3(.3f,0,0),ViewProjection=Matrix4x4.CreateLookAt(eye+new Vector3(.3f,0,0),target,Vector3.UnitY)*projection,ViewDirection=Vector3.Normalize(eye+new Vector3(.3f,0,0)-target)},4f)})
            {
                var input=ViewScene(report.BuildHash,fixture.Item2,fixture.Item3);var frame=renderer.CapturePipelineDevelopment(input);var positions=renderer.ReadPipelineTensor("user-color-world");var values=renderer.ReadPipelineTensor("user-color-metrics");double maxPosition=0,maxMetric=0;int covered=0,background=0;
                var forward=Vector3.Normalize(-fixture.Item2.ViewDirection);var right=Vector3.Normalize(Vector3.Cross(forward,Vector3.UnitY));var up=Vector3.Cross(right,forward);
                for(int y=0;y<26;y++)for(int x=0;x<40;x++)
                {
                    int pixel=y*40+x,index=pixel*4;bool valid=frame.Depth[pixel]<1;
                    if(!valid){background++;maxPosition=Math.Max(maxPosition,Math.Max(Math.Abs(positions[index]),Math.Max(Math.Abs(positions[index+1]),Math.Abs(positions[index+2]))));maxMetric=Math.Max(maxMetric,Math.Abs(values[index])+Math.Abs(values[index+1])+Math.Abs(values[index+2]));continue;}
                    covered++;double nx=2*(x+.5)/40-1,ny=2*(y+.5)/26-1,wx=nx,wy=ny,wz=.25;
                    if(!fixture.Item2.Orthographic)
                    {
                        double rx=forward.X+right.X*nx*Math.Tan(fov/2)*aspect-up.X*ny*Math.Tan(fov/2),ry=forward.Y+right.Y*nx*Math.Tan(fov/2)*aspect-up.Y*ny*Math.Tan(fov/2),rz=forward.Z+right.Z*nx*Math.Tan(fov/2)*aspect-up.Z*ny*Math.Tan(fov/2);double t=(.25-fixture.Item2.Eye.Z)/rz;wx=fixture.Item2.Eye.X+t*rx;wy=fixture.Item2.Eye.Y+t*ry;
                    }
                    maxPosition=Math.Max(maxPosition,Math.Max(Math.Abs(positions[index]-wx),Math.Max(Math.Abs(positions[index+1]-wy),Math.Abs(positions[index+2]-wz))));double dx=wx-fixture.Item2.Eye.X,dy=wy-fixture.Item2.Eye.Y,dz=wz-fixture.Item2.Eye.Z;
                    maxMetric=Math.Max(maxMetric,Math.Max(Math.Abs(values[index]-(dx*forward.X+dy*forward.Y+dz*forward.Z)),Math.Max(Math.Abs(values[index+1]-Math.Sqrt(dx*dx+dy*dy+dz*dz)),Math.Abs(values[index+2]-1))));
                }
                Check("view-world-oracle-"+fixture.Item1,covered>50&&background>0&&maxPosition<.001,"Ray/known-plane double oracle, no inverseVP helper; maximum world error="+maxPosition);
                Check("view-metric-oracle-"+fixture.Item1,maxMetric<.001,"Distance and signed forward depth independently verified; maximum error="+maxMetric);
                Check("view-depth-native-barrier-"+fixture.Item1,frame.Graph.Barriers.Any(v=>v.ResourceId=="depth"&&v.DestinationMask=="shader-read")&&frame.ExecutedBarriers.Length==frame.Graph.Barriers.Length,"Derived View reads same-frame depth through declared and executed synchronization.");
            }
            var observed=renderer.InspectRenderView()!;observed.Eye[0]=999;Check("view-runtime-inspect-owned",renderer.InspectRenderView()!.Eye[0]!=999&&renderer.InspectRenderView()!.Width==40,"Completed-frame camera data is owned and inspectable.");
            renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        var source=ViewScene(report.BuildHash,ForwardCamera.Patch,1.4f);
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=ViewFogPlan(sampled)}))
        {
            var frame=renderer.CapturePipelineDevelopment(source);var scene=renderer.ReadPipelineTensor("extracted");var result=renderer.ReadPipelineTensor("user-color-fog");float max=0;
            for(int i=0;i<40*26;i++){float depth=frame.Depth[i];float distance=depth==1?0:new Vector3((float)(2*(i%40+.5)/40-1),(float)(2*(i/40+.5)/26-1),.25f-4).Length();float amount=1-MathF.Exp(-distance*.18f);for(int c=0;c<4;c++){float expected=scene[i*4+c]+(new[]{.2f,.3f,.5f,1f}[c]-scene[i*4+c])*amount;max=Math.Max(max,Math.Abs(expected-result[i*4+c]));}}
            Check("view-authored-fog-oracle",max<.0003,"Public Shader expression, View data and sampled scene agree with independent Beer-Lambert formula.");
            SaveCompositionCapture("view-distance-fog",renderer.CapturePipeline(source),report,output,view:renderer.InspectRenderView());
            renderer.SetColorUniforms("user-fog",ViewFogUniforms(.4f));_=renderer.CapturePipeline(source);var changed=renderer.ReadPipelineTensor("user-color-fog");float prefixError=0;
            for(int i=0;i<40*26;i++){float distance=frame.Depth[i]==1?0:new Vector3((float)(2*(i%40+.5)/40-1),(float)(2*(i/40+.5)/26-1),.25f-4).Length();float amount=1-MathF.Exp(-distance*.4f);for(int c=0;c<4;c++)prefixError=Math.Max(prefixError,Math.Abs(changed[i*4+c]-(scene[i*4+c]+(new[]{.2f,.3f,.5f,1f}[c]-scene[i*4+c])*amount)));}
            Check("view-uniform-sampling-view-separated",prefixError<.0003,"Changed density uses the unchanged sample metadata and updated camera suffix without Cook.");
            renderer.SetColorUniforms("user-fog",ViewFogUniforms(0));_=renderer.CapturePipeline(source);Close("view-uniform-prefix-keeps-sampling",scene,renderer.ReadPipelineTensor("user-color-fog"));
            var draw=renderer.DrawPipeline(source);Check("view-gpu-only",draw.ColorRgba.Length==0&&renderer.LastReadbackObservation()!.HostMappedBytes==0,"Normal display reconstructs positions entirely on GPU and transfers no pixels.");renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        using(var session=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=ViewFogPlan(fog)}))
        {
            var before=session.Capture(source);var badInput=source with{Scene=source.Scene with{Camera=source.Scene.Camera with{ViewProjection=default}}};var rejected=session.TryApply(1,settings,effects with{ColorPipeline=ViewFogPlan(fog)},badInput);
            Check("view-failed-camera-candidate",!rejected.Applied&&rejected.Code=="COLOR_VIEW_CAMERA"&&rejected.Revision==1&&rejected.CandidateTeardown?.Live==0&&session.Capture(source).ColorRgba.SequenceEqual(before.ColorRgba),"Invalid Camera candidate is reclaimed and previous image/pipeline remains usable.");if(rejected.CandidateTeardown is {} teardown)report.Teardowns.Add(teardown);
            var invalidResult=session.TryApply(1,settings,effects with{ColorPipeline=ViewFogPlan(invalid)},source);Check("view-failed-expression-candidate",!invalidResult.Applied&&invalidResult.Code=="COLOR_PASS_NONFINITE_RESULT"&&invalidResult.CandidateTeardown?.Live==0,"Sampled View shader retains nonfinite guard and transactional rejection.");if(invalidResult.CandidateTeardown is {} failure)report.Teardowns.Add(failure);session.Dispose();report.Teardowns.Add(session.Resources());
        }
        using(var session=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=ViewFogPlan(fog)}))
        {
            var result=session.TryApply(1,settings,effects with{ColorPipeline=ViewFogPlan(invalidPure)},source);Check("view-pure-hidden-division-rejected",!result.Applied&&result.Code=="COLOR_PASS_NONFINITE_RESULT"&&result.CandidateTeardown?.Live==0,"Resource-free View shader rejects zero division before Exp can hide infinity.");if(result.CandidateTeardown is {} failure)report.Teardowns.Add(failure);session.Dispose();report.Teardowns.Add(session.Resources());
        }
        var temporal=new ColorPipelineBuilder();var history=temporal.History("trail",initial:new(.1f,.2f,.3f,1));var blended=temporal.Shader("fog",temporal.SceneColor,sampled,ViewFogUniforms(),samples:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.History(history)}});temporal.StoreHistory(history,blended);
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=temporal.Build(temporal.ToneMap("encode",blended))}))
        {
            _=renderer.CapturePipelineDevelopment(source);var advanced=source with{Binding=source.Binding with{Tick=1}};var preview=renderer.CapturePipelineDevelopmentPreview(advanced);var state=renderer.InspectColorHistory()[0];var view=renderer.InspectRenderView()!;
            var bad=advanced with{Binding=advanced.Binding with{SimEpoch=2},Scene=advanced.Scene with{Camera=advanced.Scene.Camera with{ViewProjection=default}}};Reject("view-invalid-camera-before-history-reset",()=>renderer.CapturePipelineDevelopment(bad));
            var held=renderer.CapturePipelineDevelopment(advanced);Check("view-invalid-camera-keeps-warm",renderer.InspectColorHistory()[0]==state&&held.ColorRgba.SequenceEqual(preview.ColorRgba)&&renderer.InspectRenderView()!.Eye.SequenceEqual(view.Eye)&&held.Graph.Passes.All(p=>!p.Id.StartsWith("user-",StringComparison.Ordinal)),"Rejected View cannot advance/reset cache or discard the retained preview; full diagnostics copy that same frame.");renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        Check("view-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"All successful and rejected candidate native resources reclaimed.");
    }
}
