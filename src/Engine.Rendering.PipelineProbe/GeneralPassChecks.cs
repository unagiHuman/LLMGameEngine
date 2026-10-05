using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;
internal static partial class Program
{
    private static ShaderProgram GeneralDataProgram(bool sampled=false,bool invalid=false,bool overflow=false)
    {
        var b=new ShaderGraphBuilder();var uv=b.Input<ShaderFloat2>("uv");ShaderExpr<ShaderFloat4> data;
        if(sampled)data=b.Sample(b.StorageBuffer("source"),uv,b.Constant(0f));
        else
        {
            b.RegisterNative(new("uvData",ShaderValueType.Float4,ShaderSemantic.None,[new("coord",ShaderValueType.Float2,ShaderSemantic.None)],"float4(coord.x,coord.y,coord.x*coord.y,1.0)",[ShaderStage.Compute],[]));
            data=b.Call<ShaderFloat4>("uvData",null,ShaderValue.From(uv));
        }
        if(invalid)data=b.Saturate(b.Divide(data,b.Constant(Vector4.Zero)));
        if(overflow){_=b.Exp(b.Uniform<ShaderFloat>("overflow"));}
        return b.Build(sampled?"transformData":"createData",b.Scale(data,b.Uniform<ShaderFloat>("gain")));
    }
    private static ShaderProgram GeneralConsumerProgram(bool history=false)
    {
        var b=new ShaderGraphBuilder();var uv=b.Input<ShaderFloat2>("uv");var result=b.Multiply(b.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),b.Sample(b.StorageBuffer("mask"),uv,b.Constant(0f)));
        if(history)result=b.Lerp(result,b.Sample(b.ColorBuffer("previous"),uv,b.Constant(0f)),b.Constant(.5f));return b.Build("useData",result);
    }
    private static PostShaderPackage CookGeneral(string root,string output,string name,ShaderProgram program,bool compute=true)
    {
        string ir=Path.Combine(output,name+".ir.json"),folder=Path.Combine(output,"cook-"+name);File.WriteAllText(ir,program.CanonicalJson,new UTF8Encoding(false));
        var saved=Console.Out;using var text=new StringWriter();int code;try{Console.SetOut(text);code=ShaderCommands.Run([compute?"compute":"color","build","--graph",ir,"--output",folder,"--engine-root",root]);}finally{Console.SetOut(saved);}
        File.WriteAllText(Path.Combine(output,"cook-"+name+".json"),text.ToString());Check("general-cook-"+name,code==0,text.ToString());return PostShaderPackage.Load(Path.Combine(folder,"package.json"));
    }
    private static ColorPipelinePlan GeneralPlan(PostShaderPackage generator,PostShaderPackage transform,PostShaderPackage consumer,RenderDeviceCapabilities caps,bool history=false,float gain=.8f,bool overflow=false)
    {
        var b=new RenderTargetCompositionBuilder();var scene=b.Forward("geometry","main-scene","main-view");
        var a=b.Colors.StorageBuffer("generated",new(13,7));var c=b.Colors.StorageBuffer("processed",new(21,13));var d=b.Colors.StorageBuffer("copied",new(21,13));
        var uniforms=new Dictionary<string,float[]>{{"gain",[gain]}};if(overflow)uniforms.Add("overflow",[1000]);b.Colors.Compute("create",generator,a,uniforms);
        b.Colors.Compute("transform",transform,c,new Dictionary<string,float[]>{{"gain",[.5f]}},new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Buffer(a)}});b.Colors.Copy("copy",c,d);
        var samples=new Dictionary<string,ColorSampleBinding>{{"mask",ColorSampleBinding.Buffer(d,TextureFilter.Linear,TextureAddress.Repeat)}};RenderHistory? previous=null;
        if(history){previous=b.Colors.History("trail",initial:new(.05f,.1f,.2f,1));samples.Add("previous",ColorSampleBinding.History(previous));}
        var result=b.Colors.Shader("display",scene.Color,consumer,samples:samples);if(previous is not null)b.Colors.StoreHistory(previous,result);
        return b.Compile(result,RenderTargetProfile.WindowsLight,caps,TargetOptionalEffects());
    }
    private static int GeneralPassRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>new PipelineFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();report.BuildHash=Hash(Encoding.UTF8.GetBytes(string.Join('\n',report.BuildFiles.Select(f=>f.Path+"="+f.Sha256))));
        try
        {
            string root=options["--engine-root"];var generator=CookGeneral(root,output,"data",GeneralDataProgram());var transform=CookGeneral(root,output,"transform",GeneralDataProgram(true));var consumer=CookGeneral(root,output,"consumer",GeneralConsumerProgram(),false);
            var temporal=CookGeneral(root,output,"temporal",GeneralConsumerProgram(true),false);var bad=CookGeneral(root,output,"bad",GeneralDataProgram(invalid:true));var overflow=CookGeneral(root,output,"overflow",GeneralDataProgram(overflow:true));
            GeneralCpuChecks(generator,transform,consumer,output);
            var fog=CookSampling(root,output,"portable-fog",TargetFogProgram());var fogHistory=CookSampling(root,output,"portable-temporal",TargetFogProgram(true));TargetPortabilityCpuChecks(fog,fogHistory,output);
            if(gpu){var material=CookSurface(root,output,"general-material",MaterialShaderAuthoring.SurfaceFragment("surface-glow"));string shaders=options["--shaders"];var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json")){MaterialPackage=material};GeneralGpuChecks(paths,new(Path.Combine(shaders,"effects.comp.spv")),generator,transform,consumer,temporal,bad,overflow,material,report,output);report.GpuStatus="passed";}report.Status="passed";
        }catch(Exception e){report.Status="failed";report.Failure=e.GetType().Name+": "+e.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static void GeneralCpuChecks(PostShaderPackage generator,PostShaderPackage transform,PostShaderPackage consumer,string output)
    {
        var caps=TargetDeclaredCapabilities();var plan=GeneralPlan(generator,transform,consumer,caps);string path=Path.Combine(output,"general-plan.json");File.WriteAllText(path,ColorPipelineJson.Write(plan));var restored=ColorPipelineJson.Load(path);
        Check("general-json-owned-schema5",ColorPipelineJson.Write(restored)==ColorPipelineJson.Write(plan)&&restored.InspectBuffers().Length==3&&restored.Composition!.Identity==plan.Composition!.Identity,"Independent extents, typed storage bindings, copy and profile retain exact canonical declaration.");
        Check("general-declaration-no-fake-read",plan.Composition!.InspectPasses().Single(p=>p.Kind=="compute"&&p.Id=="user-create").Inputs.Length==0,"Unused compatibility descriptor slots are not public data dependencies.");
        Check("general-declaration-typed-buffer",plan.Composition.InspectResources().Single(r=>r.Id=="user-buffer-generated") is {Meaning:"None",Extent:"13x7"},"Numeric buffer meaning/extent remain separate from scene color.");
        var b=new ColorPipelineBuilder();var a=b.StorageBuffer("a",new(13,7));var c=b.StorageBuffer("c",new(13,7));
        Reject("general-read-before-producer",()=>b.Copy("early",a,c));Reject("general-foreign-output",()=>b.Compute("foreign",generator,new ColorPipelineBuilder().StorageBuffer("a",new(13,7)),new Dictionary<string,float[]>{{"gain",[1]}}));
        b.Compute("create",generator,a,new Dictionary<string,float[]>{{"gain",[1]}});Reject("general-duplicate-writer",()=>b.Compute("duplicate",generator,a,new Dictionary<string,float[]>{{"gain",[1]}}));Reject("general-feedback",()=>b.Copy("feedback",a,a));
        Reject("general-copy-mismatched-extent",()=>b.Copy("wrong",a,b.StorageBuffer("wrong",new(14,7))));Reject("general-unproduced-build",()=>b.Build(b.ToneMap("tone",b.SceneColor)));
        Reject("general-invalid-extent",()=>b.StorageBuffer("invalid",new(0,7)));Reject("general-invalid-usage",()=>b.StorageBuffer("invalid",new(1,1),(RenderBufferUsage)16));
        var restricted=new ColorPipelineBuilder();var writeOnly=restricted.StorageBuffer("write",new(2,3),RenderBufferUsage.StorageWrite);restricted.Compute("create",generator,writeOnly,new Dictionary<string,float[]>{{"gain",[1]}});
        Reject("general-copy-usage",()=>restricted.Copy("copy",writeOnly,restricted.StorageBuffer("dest",new(2,3))));Reject("general-sample-usage",()=>restricted.Shader("sample",restricted.SceneColor,consumer,samples:new Dictionary<string,ColorSampleBinding>{{"mask",ColorSampleBinding.Buffer(writeOnly)}}));
        var incompatible=new RenderDeviceCapabilities("fixture","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false,caps.Implementations.Where(i=>i!="numeric-compute-v1"));Reject("general-required-capability",()=>GeneralPlan(generator,transform,consumer,incompatible));
        var light=RenderTargetCompositionBuilder.Recompile(plan,RenderTargetProfile.WindowsStandard,caps);Check("general-recompile-preserves-author-passes",light.Inspect().Take(4).Select(p=>p.Kind).SequenceEqual(new[]{"compute","compute","copy","shader"})&&light.InspectBuffers().SequenceEqual(plan.InspectBuffers()),"Profile recompilation preserves data topology and buffer declarations.");
        var invalid=new ShaderGraphBuilder();Reject("general-automatic-input-rejected",()=>ComputeShaderAuthoring.Generate(invalid.Build("invalid",invalid.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor))));
        File.WriteAllText(Path.Combine(output,"general-unknown-field.json"),ColorPipelineJson.Write(plan).Replace("\"buffers\":", "\"unknown\": 1, \"buffers\":"));Reject("general-json-strict-fields",()=>ColorPipelineJson.Load(Path.Combine(output,"general-unknown-field.json")));
        ColorPipelinePlan Writers(bool swap)
        {
            var composition=new RenderTargetCompositionBuilder();var forward=composition.Forward("geometry","main-scene","main-view");var first=composition.Colors.StorageBuffer("first",new(13,7));var second=composition.Colors.StorageBuffer("second",new(13,7));
            composition.Colors.Compute("one",generator,swap?second:first,new Dictionary<string,float[]>{{"gain",[.2f]}});composition.Colors.Compute("two",generator,swap?first:second,new Dictionary<string,float[]>{{"gain",[.7f]}});
            var color=composition.Colors.Shader("display",forward.Color,consumer,samples:new Dictionary<string,ColorSampleBinding>{{"mask",ColorSampleBinding.Buffer(first)}});return composition.Compile(color,RenderTargetProfile.WindowsLight,caps);
        }
        Check("general-identity-owns-writer-edges",Writers(false).Composition!.Identity!=Writers(true).Composition!.Identity,"Changing producer/output edges changes topology identity even with equal extents and shader cache keys.");
        var large=new ColorPipelineBuilder();for(int i=0;i<3;i++)large.Compute("create"+i,generator,large.StorageBuffer("relative"+i,RenderBufferExtent.Render),new Dictionary<string,float[]>{{"gain",[1]}});var overBudget=large.Build(large.ToneMap("tone",large.SceneColor));
        string? code=null;try{using var _=new ForwardRenderer(new("","","","","",""),new(1920,1080,1920,1080),new(""){ColorPipeline=overBudget},gpuPresentation:true);}catch(RenderContractException error){code=error.Code;}
        Check("general-relative-budget-before-native",code=="RENDER_BUFFER_MEMORY_BUDGET","1080p-relative declarations exceeding 64MiB fail before any shader path or native device is touched.");
    }
    private static float[] GeneralExpected(float gain)
    {var result=new float[13*7*4];for(int y=0;y<7;y++)for(int x=0;x<13;x++){float u=(x+.5f)/13,v=(y+.5f)/7;int i=(y*13+x)*4;result[i]=u*gain;result[i+1]=v*gain;result[i+2]=u*v*gain;result[i+3]=gain;}return result;}
    private static float[] GeneralTransformExpected(float[] source)
    {var result=new float[21*13*4];for(int y=0;y<13;y++)for(int x=0;x<21;x++){var value=SampleBuffer(source,13,7,new((x+.5f)/21,(y+.5f)/13),TextureFilter.Linear,TextureAddress.Clamp)*.5f;int i=(y*21+x)*4;result[i]=value.X;result[i+1]=value.Y;result[i+2]=value.Z;result[i+3]=value.W;}return result;}
    private static void GeneralGpuChecks(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,PostShaderPackage generator,PostShaderPackage transform,PostShaderPackage consumer,PostShaderPackage temporal,PostShaderPackage bad,PostShaderPackage overflow,MaterialShaderPackage material,PipelineReport report,string output)
    {
        var settings=new RenderPipelineSettings(40,26,40,26);var scene=TargetScene(report.BuildHash);var input=scene.ToForwardFrameInput();RenderDeviceCapabilities caps;
        using(var probe=new ForwardRenderer(paths,settings,effects)){caps=probe.Capabilities;report.Device=probe.DeviceInfo;probe.Dispose();report.Teardowns.Add(probe.Resources());}
        var plan=GeneralPlan(generator,transform,consumer,caps);byte[] image;
        File.WriteAllText(Path.Combine(output,"general-console-plan.json"),ColorPipelineJson.Write(plan));File.WriteAllText(Path.Combine(output,"general-alternate-plan.json"),ColorPipelineJson.Write(GeneralPlan(generator,transform,consumer,caps,gain:.6f)));File.WriteAllText(Path.Combine(output,"general-failure-plan.json"),ColorPipelineJson.Write(GeneralPlan(bad,transform,consumer,caps)));
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan}))
        {
            var capture=renderer.CaptureComposition(scene,"main-scene");image=capture.ColorRgba;float[] generated=renderer.ReadPipelineTensor("user-buffer-generated"),processed=renderer.ReadPipelineTensor("user-buffer-processed"),copy=renderer.ReadPipelineTensor("user-buffer-copied");
            Close("general-independent-generator",GeneralExpected(.8f),generated);Close("general-independent-transform",GeneralTransformExpected(GeneralExpected(.8f)),processed);Check("general-copy-exact-bytes",MemoryMarshal.AsBytes(processed.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(copy.AsSpan())),"Actual GPU transfer preserves every bit of all 21x13 Float4 elements.");
            var hdr=renderer.ReadPipelineTensor("extracted");var expected=new float[hdr.Length];for(int y=0;y<26;y++)for(int x=0;x<40;x++){int i=(y*40+x)*4;var mask=SampleBuffer(GeneralTransformExpected(GeneralExpected(.8f)),21,13,new((x+.5f)/40,(y+.5f)/26),TextureFilter.Linear,TextureAddress.Repeat);var value=new Vector4(hdr[i],hdr[i+1],hdr[i+2],hdr[i+3])*mask;expected[i]=value.X;expected[i+1]=value.Y;expected[i+2]=value.Z;expected[i+3]=value.W;}Close("general-independent-color-consumer",expected,renderer.ReadPipelineTensor("user-color-display"));
            var cg=capture.Graph.Passes.Single(p=>p.Id=="user-copy");Check("general-real-transfer-graph",cg.SourceSymbol=="ColorPipelineBuilder.Copy"&&cg.Accesses.Select(a=>a.Access).SequenceEqual(new[]{"transfer-read","transfer-write"})&&capture.ExecutedBarriers.Any(b=>b.Plan.BeforePass=="user-copy"&&b.Plan.DestinationStage=="transfer")&&capture.ExecutedBarriers.Any(b=>b.Plan.BeforePass=="user-display"&&b.Plan.SourceStage=="transfer"),"GPU copies use compute-to-transfer and transfer-to-compute barriers.");
            Check("general-no-dummy-graph-read",capture.Graph.Passes.Single(p=>p.Id=="user-create").Accesses.All(a=>a.ResourceId is not("dummy" or "extracted" or "depth")),"Procedural data pass declares only its output and uniforms.");
            SaveCompositionCapture("general",capture,report,output);long created=renderer.Resources().Created;renderer.SetColorUniforms("user-create",new Dictionary<string,float[]>{{"gain",[.6f]}});renderer.DrawComposition(scene,"main-scene");Check("general-normal-no-image-transfer",renderer.LastReadbackObservation()!.HostMappedBytes==0&&renderer.Resources().Created==created,"Uniform update and normal GPU chain allocate no new native resources and transfer no image pixels.");Close("general-uniform-update",GeneralExpected(.6f),renderer.ReadPipelineTensor("user-buffer-generated"));
            var exported=renderer.ExportColorPipeline();Check("general-export-owned-buffer-values",exported.InspectBuffers().SequenceEqual(plan.InspectBuffers())&&exported.Inspect().Single(p=>p.Id=="user-create").Uniforms["gain"][0]==.6f,"Export preserves buffer declarations and current compute uniforms.");renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        var library=new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>{{"default_surface",material}});byte[] payload=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,plan,library);File.WriteAllBytes(Path.Combine(output,"general-pipeline.dpv3"),payload);var owned=DevelopmentPipelinePackage.Load(payload);
        File.WriteAllText(Path.Combine(output,"general-material-library.json"),MaterialProgramLibraryJson.Write(library));
        Check("general-owned-budget",payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&owned.ColorPipeline!.InspectBuffers().Length==3,"Existing compressed DPV3 owns all shaders and independent typed buffers inside the 512KiB wire budget.");
        foreach(string target in new[]{"linux","android","quest3"})
        {
            var declared=new RenderDeviceCapabilities("offline declared","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false,target:target);byte[] compiled=owned.RecompileTarget(RenderTargetCatalog.Profile(target),declared);var other=DevelopmentPipelinePackage.Load(compiled);File.WriteAllBytes(Path.Combine(output,"general-"+target+".dpv3"),compiled);Check("general-owned-offline-"+target,other.ColorPipeline!.Composition!.Profile.Target==target&&other.ColorPipeline.InspectBuffers().SequenceEqual(plan.InspectBuffers()),"Owned recompile keeps generic data topology without GPU or authoring source access.");Reject("general-runtime-target-"+target,()=>{using var _=other.CreateRenderer();});
        }
        string[] folders=new[]{"data","transform","consumer"}.Select(n=>Path.Combine(output,"cook-"+n)).ToArray();foreach(string folder in folders)Directory.Move(folder,folder+"-detached");
        try{using var restored=owned.CreateRenderer();Check("general-detached-restore",restored.CaptureComposition(scene,"main-scene").ColorRgba.SequenceEqual(image),"New renderer restores the exact GPU color from an owned closure after all data/consumer authoring folders are detached.");restored.Dispose();report.Teardowns.Add(restored.Resources());}finally{foreach(string folder in folders)Directory.Move(folder+"-detached",folder);}
        var warm=GeneralPlan(generator,transform,temporal,caps,true);using(var session=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=warm}))using(var control=new ForwardRenderer(paths,settings,effects with{ColorPipeline=warm}))
        {
            for(int i=0;i<2;i++){_=session.Capture(input);_=control.CapturePipeline(input);}foreach(var item in new[]{(bad,false),(overflow,true)})
            {
                var candidate=GeneralPlan(item.Item1,transform,temporal,caps,true,overflow:item.Item2);var rejected=session.TryApplyComposition(1,candidate,settings,effects,scene,"main-scene");Check("general-failure-warm-"+item.Item2,!rejected.Applied&&rejected.Code=="COLOR_PASS_NONFINITE_RESULT"&&rejected.Revision==1&&rejected.CandidateTeardown?.Live==0&&session.Capture(input).ColorRgba.SequenceEqual(control.CapturePipeline(input).ColorRgba),"Hidden zero divide or unused overflow rejects candidate, preserves old warm history and reclaims native candidate resources.");if(rejected.CandidateTeardown is {} r)report.Teardowns.Add(r);
            }session.Dispose();control.Dispose();report.Teardowns.Add(session.Resources());report.Teardowns.Add(control.Resources());
        }
        Check("general-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"All successful renderers and failed candidates reclaimed.");
    }
}
