using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static (RenderShaderDefinition Shader,RenderShaderParameter<ShaderFloat> Gain) AuthoringData(float gain=.8f,bool invalid=false)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var value=b.Uniform("gain",gain);
        var data=b.Graph.Scale(b.Graph.Constant(Vector4.One),value.Expression);
        if(invalid)data=b.Graph.Saturate(data/b.Graph.Constant(Vector4.Zero));
        return (b.Build("authorData",data),value);
    }
    private static RenderShaderDefinition AuthoringMaterial()
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();var glow=b.Uniform("glow",.2f);
        return b.BuildSurface("authorSurface",surface with{Emission=b.Graph.Scale(b.Graph.Rgb(surface.BaseColor),glow.Expression)});
    }
    private static RenderSceneFrame AuthoringScene(string hash,RenderShaderDefinition material)
    {
        var input=Input(hash);var b=new RenderSceneBuilder();foreach(var mesh in input.Scene.Meshes)b.AddMesh(mesh);
        foreach(var value in input.Scene.Materials)b.AddMaterial(value with{ProgramBinding=material.MaterialBinding("glow")});
        foreach(var instance in input.Scene.Instances)b.AddInstance(instance.SourceEntityId,input.Scene.Meshes[instance.MeshIndex].Id,input.Scene.Materials[instance.MaterialIndex].Id,instance.World,instance.ObjectId,instance.CastShadow);
        return b.AddCamera("main-view",input.Scene.Camera).BuildFrame(input.Binding,"main-view",profile:input.Profile,shadowEnabled:input.ShadowEnabled,instanced:input.Instanced);
    }
    private static RenderColor AuthoringCompose(RenderAuthoringComposer c,RenderShaderDefinition generator,RenderShaderDefinition material,bool temporal=false)
    {
        _=c.Material("glow",material);var scene=c.Forward("geometry","main-scene","main-view");
        var mask=c.Resources.StorageBuffer("mask",new(13,7));c.Compute("create",mask,generator);
        var copied=c.Resources.StorageBuffer("copy",new(13,7));c.Resources.Copy("copy",mask,copied);
        RenderHistory? history=null;if(temporal)history=c.Resources.History("trail",initial:new(.05f,.1f,.2f,1));
        var color=c.Color("display",scene.Color,AuthoringConsumer(copied,history));if(history is not null)c.Resources.StoreHistory(history,color);return color;
    }
    private static RenderShaderDefinition AuthoringConsumer(RenderStorageBuffer copied,RenderHistory? history=null)
    {
        var b=new RenderShaderBuilder();var uv=b.Graph.Input<ShaderFloat2>("uv");
        var result=b.Graph.Multiply(b.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),b.Graph.Sample(b.Buffer("mask",copied),uv,b.Graph.Constant(0f)));
        if(history is not null)result=b.Graph.Lerp(result,b.Graph.Sample(b.History("previous",history),uv,b.Graph.Constant(0f)),b.Graph.Constant(.5f));
        return b.Build("authorDisplay",result);
    }
    private static int AuthoringRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            Checks.AddRange(RenderSceneAuthoringChecks.Run());Checks.AddRange(RenderSceneDeclarationChecks.Run());SceneBuilderCpuChecks();AuthoringCatalogCpuChecks();AuthoringCpuChecks();
            var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            var data=AuthoringData();var material=AuthoringMaterial();
            var build=job.Build(c=>AuthoringCompose(c,data.Shader,material),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities(),TargetOptionalEffects());
            Check("authoring-auto-cook",build.Succeeded&&build.CookCount==3&&build.RequirePlan().InspectBuffers().Length==2,JsonSerializer.Serialize(build.Diagnostics,AuthoringProbeJson.Default.RenderingAuthoringDiagnosticArray));
            int cooked=cooker.CookCount;var changed=data.Shader.WithParameter(data.Gain,.6f);
            var second=job.Build(c=>AuthoringCompose(c,changed,material),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities(),TargetOptionalEffects());
            Check("authoring-values-no-recook",second.Succeeded&&cooker.CookCount==cooked&&second.CacheHits==3,"Same Shader IR/products, new owned Uniform value.");
            var before=second.RequirePlan().Inspect().Single(p=>p.Id=="user-create").Uniforms["gain"][0];var exported=changed.Uniforms;exported["gain"][0]=9;
            Check("authoring-value-isolation",before==.6f&&changed.Uniforms["gain"][0]==.6f,"Changing public dictionaries cannot change the owned definition or plan.");
            using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();var result=job.Build(c=>throw new Exception("Callback must not run"),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities(),cancellation:cancelled.Token);Check("authoring-cancel-before-work",!result.Succeeded&&result.CookCount==0&&result.Diagnostics.Length==1,"Cancellation rejects before authoring callback or compiler.");}
            var missing=new RenderDeviceCapabilities("fixture","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false,TargetDeclaredCapabilities().Implementations.Where(v=>v!="numeric-compute-v1"));
            var unsupported=job.Build(c=>AuthoringCompose(c,data.Shader,material),RenderTargetProfile.WindowsLight,missing,TargetOptionalEffects());
            Check("authoring-capability-diagnostic",!unsupported.Succeeded&&unsupported.Diagnostics[0].Target==RenderTargetProfile.WindowsLight.Target,"Actual capability rejection is returned, without dropping user passes.");
            // Cache owns bytes and revalidates them after the on-disk authoring products have moved.
            var cookFolder=Path.Combine(output,"cook");var detached=Path.Combine(output,"cook-detached");Directory.Move(cookFolder,detached);
            var hit=cooker.Cook(changed);Check("authoring-owned-cache",hit.CacheHit&&hit.Package.Program.IrSha256==data.Shader.Program.IrSha256,"Warm Cook needs no compiler process or post authoring folder.");
            Directory.Move(detached,cookFolder);
            var legacy=ShaderDevelopmentCooker.CookPostToDirectory(PostShaderAuthoring.Preset("tone"),RenderShaderKind.Post,options["--engine-root"],Path.Combine(output,"legacy-post"));
            Check("authoring-legacy-cook",legacy.Manifest.BindingAbi==PostShaderPackage.Abi,"Legacy Post ABI uses the shared Cook service; settings still supply its values.");
            var badNative=new RenderShaderBuilder(RenderShaderKind.Compute);
            badNative.Graph.RegisterNative(new("wrongReturn",ShaderValueType.Float4,ShaderSemantic.None,[new("value",ShaderValueType.Float)],"float3(value,value,value)",[ShaderStage.Compute],[]){Source=new("compiler-failure-example.cs",7)});
            var compilerFailure=badNative.Build("invalidNative",badNative.Graph.Call<ShaderFloat4>("wrongReturn",null,ShaderValue.From(badNative.Graph.Constant(1f))));
            cooked=cooker.CookCount;
            var failedCook=job.Build(c=>{var scene=c.Forward("geometry","main-scene","main-view");c.Compute("bad",c.Resources.StorageBuffer("bad",new(1,1)),compilerFailure);return scene.Color;},RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
            Check("authoring-compiler-repair-diagnostic",!failedCook.Succeeded&&cooker.CookCount==cooked&&failedCook.Diagnostics[0].Code=="SHADER_COMPILER"&&failedCook.Diagnostics[0].Subject=="pass:user-bad"&&failedCook.Diagnostics[0].Source?.File=="compiler-failure-example.cs","Compiler error retains explicit native declaration source and candidate path, without adding a successful cache entry.");
            if(gpu){AuthoringGpuChecks(options["--shaders"],output,report,job,cooker,data,material);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.GetType().Name+": "+e.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static void AuthoringCpuChecks()
    {
        Reject("authoring-post-values-not-ignored",()=>new RenderShaderBuilder(RenderShaderKind.Post));
        var data=AuthoringData();var other=AuthoringData();Reject("authoring-foreign-parameter",()=>data.Shader.WithParameter(other.Gain,.6f));
        Reject("authoring-nonfinite-change",()=>data.Shader.WithParameter(data.Gain,float.NaN));
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);Reject("authoring-nonfinite-declare",()=>b.Uniform("gain",float.NaN));
        var retry=b.Uniform("gain",.4f);var definition=b.Build("retry",b.Graph.Scale(b.Graph.Constant(Vector4.One),retry.Expression));
        Check("authoring-declare-failure-atomic",definition.Uniforms["gain"][0]==.4f,"Rejected values do not add hidden nodes or reserve names.");
        Check("authoring-parameter-source",definition.Program.Nodes.Single(n=>n.Name=="gain").Source.File.EndsWith("RenderAuthoringChecks.cs",StringComparison.Ordinal)&&definition.Program.Nodes.Single(n=>n.Name=="gain").Source.Line>0,"Caller location is carried into the canonical IR and compiler source mapping.");
        var material=new RenderShaderBuilder(RenderShaderKind.Material);Reject("authoring-fixed-material-value",()=>material.Uniform("roughness",.1f));
        Check("authoring-fixed-input-after-reject",material.BuildSurface("surface",material.MaterialSurface()).Program.SurfaceOutputs is not null,"Scene material supplies fixed surface inputs; custom typed Uniforms remain separate.");
        var invalid=RenderingAuthoringDiagnostics.Create("COLOR_PLAN_OWNER","Resource must belong to the composing graph.",subject:"pass:mask",expected:"same composer",actual:"foreign owner",connectionPath:["pass:mask","resource:data"]);
        Check("authoring-common-diagnostic",invalid.Code=="COLOR_PLAN_OWNER"&&invalid.ConnectionPath.Length==2,"Machine-readable cause and connection path, without an invented source location.");
    }
    private static void AuthoringGpuChecks(string shaders,string output,PipelineReport report,RenderAuthoringJob job,ShaderDevelopmentCooker cooker,
        (RenderShaderDefinition Shader,RenderShaderParameter<ShaderFloat> Gain) data,RenderShaderDefinition material)
    {
        var fixedFolder=Path.Combine(output,"fixed");Directory.CreateDirectory(fixedFolder);foreach(var file in new[]{"ui.vert.spv","ui.frag.spv","effects.comp.spv"})File.Copy(Path.Combine(shaders,file),Path.Combine(fixedFolder,file));
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(fixedFolder,"ui.vert.spv"),Path.Combine(fixedFolder,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(fixedFolder,"effects.comp.spv"));var settings=new RenderPipelineSettings(40,26,40,26);
        var scene=AuthoringScene(report.BuildHash,material);var input=scene.ToForwardFrameInput();using var session=job.CreateSession(paths,settings,effects);
        var applied=job.TryApply(session,session.Revision,scene,"main-scene",settings,effects,c=>AuthoringCompose(c,data.Shader,material),RenderTargetProfile.WindowsLight,TargetOptionalEffects());
        Check("authoring-gpu-apply",applied.Applied&&applied.Application!.PreviousTeardown!.Live==0,"Public C# declaration automatically Cooked, bound, GPU validated and published.");report.Teardowns.Add(applied.Application!.PreviousTeardown!);
        Close("authoring-compute-oracle",Enumerable.Repeat(.8f,13*7*4).ToArray(),session.ReadPipelineTensor("user-buffer-mask"));
        Check("authoring-copy-exact",session.ReadPipelineTensor("user-buffer-mask").SequenceEqual(session.ReadPipelineTensor("user-buffer-copy")),"Copy executes on GPU and preserves every numeric f32 component.");
        int cooked=cooker.CookCount;var resources=session.Resources();job.SetParameters(session,session.Revision,"create",data.Shader.WithParameter(data.Gain,.6f));
        _=session.Capture(input);Close("authoring-updated-compute-oracle",Enumerable.Repeat(.6f,13*7*4).ToArray(),session.ReadPipelineTensor("user-buffer-mask"));
        Check("authoring-update-no-cook-or-native-allocation",cooker.CookCount==cooked&&session.Resources().Created==resources.Created&&session.ExportColorPipeline().Inspect().Single(p=>p.Id=="user-create").Uniforms["gain"][0]==.6f,"Uniform update uses existing bindings and exported current values.");
        var revision=session.Revision;var stable=session.Capture(input).ColorRgba;Reject("authoring-stale-values",()=>job.SetParameters(session,revision-1,"create",data.Shader));
        Check("authoring-value-reject-retains",session.Revision==revision&&session.Capture(input).ColorRgba.SequenceEqual(stable),"Stale value updates preserve revision and actual GPU output.");
        var foreignBuffer=new ColorPipelineBuilder().StorageBuffer("copy",new(13,7));var foreignConsumer=AuthoringConsumer(foreignBuffer);
        Check("authoring-sample-same-ir",session.ExportColorPipeline().ShaderPackage("user-display").Program.IrSha256==foreignConsumer.Program.IrSha256,"The same Shader IR does not authorize a resource handle from another composer.");
        Reject("authoring-resource-update-rejected",()=>job.SetParameters(session,revision,"display",foreignConsumer));
        Check("authoring-resource-reject-retains",session.Revision==revision&&session.Capture(input).ColorRgba.SequenceEqual(stable),"Resource topology is changed only through a validated candidate.");
        var owned=session.ExportColorPipeline();var direct=new RenderTargetCompositionBuilder();var geometry=direct.Forward("geometry","main-scene","main-view");
        var mask=direct.Colors.StorageBuffer("mask",new(13,7));var copy=direct.Colors.StorageBuffer("copy",new(13,7));
        direct.Colors.Compute("create",owned.ShaderPackage("user-create"),mask,new Dictionary<string,float[]>{{"gain",[.6f]}});direct.Colors.Copy("copy",mask,copy);
        var display=direct.Colors.Shader("display",geometry.Color,owned.ShaderPackage("user-display"),samples:new Dictionary<string,ColorSampleBinding>{{"mask",ColorSampleBinding.Buffer(copy)}});
        var directPlan=direct.Compile(display,RenderTargetProfile.WindowsLight,session.Capabilities,TargetOptionalEffects());
        using(var control=new ForwardRenderer(paths with{MaterialPackage=session.MaterialPackage,MaterialPrograms=session.MaterialPrograms},settings,effects with{ColorPipeline=directPlan}))
        {Check("authoring-low-level-image-identical",control.CaptureComposition(scene,"main-scene").ColorRgba.SequenceEqual(stable),"Convenient C# authoring reaches the identical GPU image as the public low-level Graph/Package/Binding route.");control.Dispose();report.Teardowns.Add(control.Resources());}
        var stale=job.TryApply(session,revision-1,scene,"main-scene",settings,effects,c=>throw new Exception("Stale callback must not run"),RenderTargetProfile.WindowsLight);
        Check("authoring-stale-candidate-no-work",!stale.Applied&&stale.Build is null&&cooker.CookCount==cooked,"Revision conflict rejects before authoring or compiler.");
        var bad=AuthoringData(invalid:true).Shader;var failed=job.TryApply(session,revision,scene,"main-scene",settings,effects,c=>AuthoringCompose(c,bad,material),RenderTargetProfile.WindowsLight,TargetOptionalEffects());
        Check("authoring-gpu-failure-retains",!failed.Applied&&failed.Diagnostics[0].Code=="COLOR_PASS_NONFINITE_RESULT"&&session.Revision==revision&&session.Capture(input).ColorRgba.SequenceEqual(stable)&&failed.Application!.CandidateTeardown!.Live==0,"Derived NaN is detected on GPU before publication, retaining the previous renderer.");report.Teardowns.Add(failed.Application!.CandidateTeardown!);
        Check("authoring-gpu-failure-pass-path",failed.Diagnostics[0].Subject=="pass:user-create"&&failed.Diagnostics[0].ConnectionPath.SequenceEqual(new[]{"pass:user-create","resource:user-buffer-mask"}),"GPU failure names the failing Pass/output for repair rather than inventing a cause node.");
        var draw=session.Draw(input);Check("authoring-normal-draw-no-pixels",draw.ColorRgba.Length==0,"Normal rendering follows DrawPipeline and returns metadata without image readback.");
        Directory.Move(fixedFolder,fixedFolder+"-detached");
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"accepted.dpv"),saved);
        Check("authoring-save-current-values",DevelopmentPipelinePackage.Load(saved).ColorPipeline!.Inspect().Single(p=>p.Id=="user-create").Uniforms["gain"][0]==.6f&&Encoding.ASCII.GetString(saved,0,4)=="DPV3","Saved owned material library and current color/compute values.");
        var cookFolder=Path.Combine(output,"cook");var detached=Path.Combine(output,"cook-detached");Directory.Move(cookFolder,detached);
        try{using var restored=DevelopmentPipelinePackage.Load(saved).CreateRenderer();Check("authoring-owned-restore",restored.CaptureComposition(scene,"main-scene").ColorRgba.SequenceEqual(stable),"Restored GPU image is identical with no authoring folder.");restored.Dispose();report.Teardowns.Add(restored.Resources());
            AuthoringRestoreProcess(output,report.BuildHash,stable);
        }finally{Directory.Move(detached,cookFolder);Directory.Move(fixedFolder+"-detached",fixedFolder);}
        var temporal=job.TryApply(session,session.Revision,scene,"main-scene",settings,effects,c=>AuthoringCompose(c,data.Shader,material,true),RenderTargetProfile.WindowsLight,TargetOptionalEffects());
        Check("authoring-temporal-apply",temporal.Applied&&session.InspectColorHistory()[0].Frames==1,"Successful candidate begins cold and is validated for one frame.");report.Teardowns.Add(temporal.Application!.PreviousTeardown!);
        _=session.Capture(input);var warm=session.ReadColorHistory("trail");var frames=session.InspectColorHistory()[0].Frames;
        var rejected=job.TryApply(session,session.Revision,scene,"main-scene",settings,effects,c=>AuthoringCompose(c,bad,material,true),RenderTargetProfile.WindowsLight,TargetOptionalEffects());
        Check("authoring-history-failure-retains",!rejected.Applied&&session.ReadColorHistory("trail").SequenceEqual(warm)&&session.InspectColorHistory()[0].Frames==frames,"Warm pixels and frame count stay in the active renderer on failed candidate.");report.Teardowns.Add(rejected.Application!.CandidateTeardown!);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("authoring-all-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"Accepted and rejected renderer resources all reclaimed.");
    }
    private static void AuthoringRestoreProcess(string output,string buildHash,byte[] expected)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(var arg in new[]{"authoring-restore","--package",Path.Combine(output,"accepted.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",buildHash})start.ArgumentList.Add(arg);
        using var process=Process.Start(start)??throw new IOException("AUTHORING_RESTORE_START");var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();process.WaitForExit();
        File.WriteAllText(Path.Combine(output,"restore.log"),stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());
        Check("authoring-separate-process-restore",process.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(expected),"Fresh PID restores owned DPV3/current values; compiler and source folders are not consulted.");
    }
    private static int AuthoringRestore(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        try{Directory.CreateDirectory(options["--output"]);using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--package"])).CreateRenderer();
            var scene=AuthoringScene(options["--build-hash"],AuthoringMaterial());var color=renderer.CaptureComposition(scene,"main-scene").ColorRgba;File.WriteAllBytes(Path.Combine(options["--output"],"color.rgba"),color);renderer.Dispose();
            var resources=renderer.Resources();Console.WriteLine("Restore PID="+Environment.ProcessId+" live="+resources.Live+" bytes="+resources.AllocationBytes);return resources.Live==0&&resources.AllocationBytes==0?0:1;
        }catch(Exception e){Console.Error.WriteLine(e.GetType().Name+": "+e.Message);return 1;}
    }
}
[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy=System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
[System.Text.Json.Serialization.JsonSerializable(typeof(RenderingAuthoringDiagnostic[]))]
internal partial class AuthoringProbeJson:System.Text.Json.Serialization.JsonSerializerContext;
