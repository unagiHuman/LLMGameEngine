using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // These expressions are authored exclusively through the game-facing API.
    private static ShaderProgram SurfaceFixture(string variant="default")
    {
        var b=new ShaderGraphBuilder();
        var color=b.Multiply(b.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),b.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor));
        var metal=b.Uniform<ShaderFloat>("metallic");var rough=b.Uniform<ShaderFloat>("roughness");
        var normal=b.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);var emission=b.Constant(Vector3.Zero,ShaderSemantic.LinearColor);
        switch(variant)
        {
            case "metal":metal=b.Constant(.75f);break;
            case "rough":rough=b.Constant(.8f);break;
            case "normal":normal=b.Add(normal,b.Constant(new Vector3(0,.75f,0),ShaderSemantic.WorldNormal));break;
            case "emission":emission=b.Constant(new Vector3(.4f,.1f,.2f),ShaderSemantic.LinearColor);break;
            case "constant-alpha":color=b.Compose(b.Rgb(color),b.Constant(1f));break;
            case "bad-metal":metal=b.Constant(1.25f);break;
            case "bad-normal":normal=b.Constant(Vector3.Zero,ShaderSemantic.WorldNormal);break;
            case "bad-alpha":color=b.Constant(new Vector4(.7f,.4f,.2f,.5f),ShaderSemantic.LinearColor);break;
            case "bad-emission":emission=b.Constant(new Vector3(-.1f,0,0),ShaderSemantic.LinearColor);break;
            case "bad-divide":metal=b.Saturate(b.Divide(metal,b.Constant(0f)));break;
        }
        return b.BuildSurface("authoredSurface",new(color,metal,rough,emission,normal));
    }
    private static void SurfaceReject(string name,Action action,string? expected=null)
    {
        try{action();}catch(ShaderBuildException e){Check(name,expected is null||e.Diagnostic.Code==expected,e.Diagnostic.Code);return;}
        catch(RenderContractException e){Check(name,expected is null||e.Code==expected,e.Code);return;}
        throw new RenderContractException("VERIFY_REJECTION_"+name);
    }
    private static Dictionary<string,Vector4> SurfaceParameters()=>new(){{"sampled",Vector4.One},{"factor",new(.7f,.4f,.2f,1)},{"metallic",new(.3f,0,0,0)},{"roughness",new(.5f,0,0,0)},{"worldNormal",new(0,0,1,0)}};
    private static MaterialShaderPackage CookSurface(string root,string output,string name,ShaderProgram program)
    {
        string graph=Path.Combine(output,name+".ir.json"),folder=Path.Combine(output,"cook-"+name);File.WriteAllText(graph,program.CanonicalJson,new UTF8Encoding(false));
        Check("cook-"+name,ShaderCommands.Run(["material","build","--graph",graph,"--vertex","identity","--engine-root",root,"--output",folder])==0,"Public schema4 graph compiles, reflects and reloads into an owned package.");
        return MaterialShaderPackage.Load(Path.Combine(folder,"package.json"));
    }
    private static int SurfaceRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>new PipelineFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();report.BuildHash=Hash(Encoding.UTF8.GetBytes(string.Join('\n',report.BuildFiles.Select(f=>f.Path+"="+f.Sha256))));
        try
        {
            var program=SurfaceFixture();var parsed=ShaderProgram.ParseJson(program.CanonicalJson);
            Check("surface-five-output-roundtrip",parsed.IrSchemaVersion==4&&parsed.Stage==ShaderStage.Fragment&&parsed.SurfaceOutputs==program.SurfaceOutputs&&parsed.IrSha256==program.IrSha256,"All five fields are canonical typed outputs rather than an implicit BaseColor-only program.");
            var generated=ShaderCompiler.Generate(program,bindingAbi:MaterialShaderAuthoring.SurfaceBindingAbi);
            Check("surface-generation-manifest",generated.Success&&generated.Manifest!.SurfaceOutputs==program.SurfaceOutputs&&generated.GeneratedSource.Contains("_engineSurface authoredSurface")&&generated.SourceMap.Where(m=>m.NodeId is not null).Select(m=>m.NodeId).Distinct().Count()==program.Nodes.Length,"Manifest and source map discover the multi-output program.");
            Check("surface-abi-rejection",!ShaderCompiler.Generate(program).Success,"Surface compilation requires its explicit Material ABI.");
            SurfaceReject("surface-reference-explicit",()=>ShaderEvaluator.Evaluate(program,SurfaceParameters()),"SHADER_REFERENCE_SURFACE");
            var reference=ShaderEvaluator.EvaluateSurface(program,SurfaceParameters());Check("surface-reference-all-fields",reference.BaseColor==new Vector4(.7f,.4f,.2f,1)&&reference.Metallic==.3f&&reference.Roughness==.5f&&reference.Emission==Vector3.Zero&&reference.Normal==Vector3.UnitZ,"CPU reference inspects every field.");
            var foreign=new ShaderGraphBuilder();var b=new ShaderGraphBuilder();SurfaceReject("surface-ownership",()=>b.BuildSurface("foreignSurface",new(b.Constant(Vector4.One,ShaderSemantic.LinearColor),b.Constant(0f),b.Constant(.5f),b.Constant(Vector3.Zero,ShaderSemantic.LinearColor),foreign.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal))));
            var wrong=new ShaderGraphBuilder();SurfaceReject("surface-normal-semantic",()=>wrong.BuildSurface("wrongSurface",new(wrong.Constant(Vector4.One,ShaderSemantic.LinearColor),wrong.Constant(0f),wrong.Constant(.5f),wrong.Constant(Vector3.Zero,ShaderSemantic.LinearColor),wrong.Constant(Vector3.UnitZ))));
            var changed=JsonNode.Parse(program.CanonicalJson)!;changed["surfaceOutputs"]!["normal"]=9999;SurfaceReject("surface-malformed-node",()=>ShaderProgram.ParseJson(changed.ToJsonString()));
            changed=JsonNode.Parse(program.CanonicalJson)!;changed["surfaceOutputs"]!["surprise"]=0;SurfaceReject("surface-unknown-field",()=>ShaderProgram.ParseJson(changed.ToJsonString()));
            var parameters=SurfaceParameters();parameters["metallic"]=new(float.NaN,0,0,0);SurfaceReject("surface-nonfinite-parameter",()=>ShaderEvaluator.EvaluateSurface(program,parameters));
            foreach(string variant in new[]{"bad-metal","bad-normal","bad-alpha","bad-emission","bad-divide"})SurfaceReject("surface-cpu-"+variant,()=>ShaderEvaluator.EvaluateSurface(SurfaceFixture(variant),SurfaceParameters()));
            var packages=new Dictionary<string,MaterialShaderPackage>(StringComparer.Ordinal);
            foreach(string variant in new[]{"default","metal","rough","normal","emission","bad-metal","bad-normal","bad-alpha","bad-emission","bad-divide","constant-alpha"})packages[variant]=CookSurface(options["--engine-root"],output,variant,SurfaceFixture(variant));
            packages["glow"]=CookSurface(options["--engine-root"],output,"glow",MaterialShaderAuthoring.SurfaceFragment("surface-glow"));
            Check("surface-package-contract",packages.Values.All(p=>p.Manifest.BindingAbi==MaterialShaderAuthoring.SurfaceBindingAbi&&p.Fragment.SurfaceOutputs is not null),"Cook identity and owned IR agree on Surface ABI.");
            var legacyFolder=Path.Combine(output,"cook-legacy");Check("surface-old-material-cook",ShaderCommands.Run(["material","build","--preset","surface","--vertex","identity","--engine-root",options["--engine-root"],"--output",legacyFolder])==0,"Existing Material ABI remains available.");
            var legacy=MaterialShaderPackage.Load(Path.Combine(legacyFolder,"package.json"));Check("surface-legacy-schema",legacy.Fragment.IrSchemaVersion==2&&legacy.Manifest.BindingAbi==MaterialShaderAuthoring.BindingAbi,"Older package and graph semantics preserved.");
            string oldFixture=Path.Combine(options["--engine-root"],"artifacts/render-view/integration-v1/material/material.slang");if(File.Exists(oldFixture))Check("surface-legacy-source-identical",File.ReadAllBytes(oldFixture).SequenceEqual(File.ReadAllBytes(Path.Combine(legacyFolder,"material.slang"))),"Legacy generated source matches the previously completed fixture byte for byte.");
            string corrupt=Path.Combine(output,"forged-package");Directory.CreateDirectory(corrupt);foreach(var file in Directory.EnumerateFiles(Path.GetDirectoryName(packages["default"].PackagePath)!))File.Copy(file,Path.Combine(corrupt,Path.GetFileName(file)));
            var forged=JsonNode.Parse(File.ReadAllText(Path.Combine(corrupt,"package.json")))!;forged["bindingAbi"]=MaterialShaderAuthoring.BindingAbi;File.WriteAllText(Path.Combine(corrupt,"package.json"),forged.ToJsonString());SurfaceReject("surface-package-forged-abi",()=>MaterialShaderPackage.Load(Path.Combine(corrupt,"package.json")));
            if(gpu)
            {
                string shaders=Path.GetFullPath(options["--shaders"]);var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
                SurfaceGpuChecks(paths,new(Path.Combine(shaders,"effects.comp.spv")),packages,legacy,report,output);report.GpuStatus="passed";
            }
            report.Status="passed";
        }catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n",new UTF8Encoding(false));Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static ForwardFrameInput SurfaceScene(string hash,bool emissionOnly=false)=>new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("plane",0)).AddOpaqueMaterial("paint",new(.7f,.4f,.2f,1),.3f,.5f).AddInstance("fixture/plane","plane","paint",Matrix4x4.CreateScale(1.4f,1.4f,1)*Matrix4x4.CreateTranslation(0,0,.25f),101,false).AddCamera("view",ForwardCamera.Patch with{LightColor=new(.7f,.85f,1),LightIntensity=emissionOnly?0:1.3f,Ambient=emissionOnly?0:.07f,Exposure=1.4f}).BuildFrame(SceneBuilderBinding(hash),"view",shadowEnabled:false).ToForwardFrameInput();
    // Independent double GGX calculation for a constant quad with v=l=+Z; no shader/reference implementation calls.
    private static float[] SurfaceLightingOracle(string variant,bool emissionOnly=false)
    {
        double[] color=[.7,.4,.2],light=[.7,.85,1],emission=variant=="emission"?[.4,.1,.2]:[0,0,0];double metal=variant=="metal"?.75:.3,rough=variant=="rough"?.8:.5;
        double nz=variant=="normal"?.8:1,nv=nz,nl=nz,nh=nz,vh=1,alpha=rough*rough,a2=alpha*alpha,denom=nh*nh*(a2-1)+1,d=a2/(Math.PI*denom*denom),k=(rough+1)*(rough+1)/8,g=nv/(nv*(1-k)+k)*nl/(nl*(1-k)+k);
        var result=new float[4];for(int c=0;c<3;c++){double f=.04*(1-metal)+color[c]*metal+(1-(.04*(1-metal)+color[c]*metal))*Math.Pow(1-vh,5),diffuse=(1-f)*(1-metal)*color[c]/Math.PI,spec=d*g*f/Math.Max(4*nv*nl,.0001);result[c]=(float)(((diffuse+spec)*light[c]*(emissionOnly?0:1.3)*nl+color[c]*(emissionOnly?0:.07)+emission[c])*1.4);}result[3]=1;return result;
    }
    private static void SurfaceGpuChecks(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,Dictionary<string,MaterialShaderPackage> packages,MaterialShaderPackage legacy,PipelineReport report,string output)
    {
        var settings=new RenderPipelineSettings(40,26,40,26);var source=SurfaceScene(report.BuildHash);
        SurfaceReject("surface-hdr-required",()=>new ForwardRenderer(paths with{MaterialPackage=packages["default"]}),"MATERIAL_SURFACE_HDR_REQUIRED");
        float[]? baseline=null;
        foreach(string variant in new[]{"default","metal","rough","normal","emission"})
        {
            using var renderer=new ForwardRenderer(paths with{MaterialPackage=packages[variant]},settings,effects);report.Device=renderer.DeviceInfo;
            foreach(bool emissionOnly in variant=="emission"?new[]{false,true}:new[]{false})
            {
                var frame=renderer.CapturePipelineDevelopment(emissionOnly?SurfaceScene(report.BuildHash,true):source);var hdr=renderer.ReadPipelineTensor("extracted");var expected=SurfaceLightingOracle(variant,emissionOnly);double max=0;int covered=0;
                for(int pixel=0;pixel<40*26;pixel++)if(frame.ObjectIds[pixel]==101){covered++;for(int c=0;c<4;c++)max=Math.Max(max,Math.Abs(hdr[pixel*4+c]-expected[c]));}
                Check("surface-gpu-oracle-"+variant+(emissionOnly?"-unlit":""),covered>50&&hdr.All(float.IsFinite)&&max<=.003,"Independent double GGX / emission-before-exposure formula; max="+max);
                if(variant=="default")baseline=hdr;else if(!emissionOnly)Check("surface-field-changes-"+variant,!hdr.SequenceEqual(baseline!),"Changing the authored field affects actual GPU lighting.");
                SaveCompositionCapture("surface-"+variant+(emissionOnly?"-unlit":""),renderer.CapturePipeline(emissionOnly?SurfaceScene(report.BuildHash,true):source),report,output);
            }
            var before=renderer.Resources();_=renderer.DrawPipeline(source);var after=renderer.Resources();Check("surface-normal-draw-"+variant,renderer.LastReadbackObservation()!.HostMappedBytes==0&&before.Created==after.Created,"Normal draw transfers no pixels and reuses GPU resources.");renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        using(var renderer=new ForwardRenderer(paths with{MaterialPackage=legacy},settings,effects)){_=renderer.CapturePipeline(source);Close("surface-legacy-default-image",baseline!,renderer.ReadPipelineTensor("extracted"));renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        using(var session=new PipelineDevelopmentSession(paths with{MaterialPackage=packages["default"]},settings,effects))
        {
            var held=session.Capture(source);
            foreach(string variant in new[]{"bad-metal","bad-normal","bad-alpha","bad-emission","bad-divide"})
            {
                var result=session.TryApplyMaterial(1,packages[variant],settings,effects,source);Check("surface-candidate-"+variant,!result.Applied&&result.Code=="MATERIAL_NONFINITE_RESULT"&&result.Revision==1&&result.CandidateTeardown?.Live==0&&session.Capture(source).ColorRgba.SequenceEqual(held.ColorRgba),"Invalid GPU surface is rejected before replacing the active pipeline.");if(result.CandidateTeardown is {} teardown)report.Teardowns.Add(teardown);
            }
            var applied=session.TryApplyMaterial(1,packages["emission"],settings,effects,source);Check("surface-valid-candidate",applied.Applied&&applied.Revision==2&&applied.PreviousTeardown?.Live==0&&!applied.Frame!.ColorRgba.SequenceEqual(held.ColorRgba),"Valid authored candidate replaces the previous renderer and reclaims it.");report.Teardowns.Add(applied.PreviousTeardown!);session.Dispose();report.Teardowns.Add(session.Resources());
        }
        foreach(string variant in new[]{"glow","constant-alpha"})
        {
            using var renderer=new ForwardRenderer(paths with{MaterialPackage=packages[variant]},new(192,128,192,128),effects);_=renderer.CapturePipeline(PipelineDemoScene.Create(report.BuildHash,.4f));var hdr=renderer.ReadPipelineTensor("extracted");int bad=hdr.Count(v=>!float.IsFinite(v));File.WriteAllText(Path.Combine(output,"perspective-"+variant+".txt"),"Nonfinite components="+bad);Check("surface-perspective-multiple-materials-"+variant,bad==0,"Perspective ground/spheres/cubes and differing instance factors must remain finite; nonfinite components="+bad);SaveCompositionCapture("surface-demo-"+variant,renderer.CapturePipeline(PipelineDemoScene.Create(report.BuildHash,.4f)),report,output);renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        foreach(bool colorPlan in new[]{false,true})
        {
            var b=new ColorPipelineBuilder();var plan=colorPlan?b.Build(b.ToneMap("encode",b.SceneColor)):null;
            byte[] payload=DevelopmentPipelinePackage.Create(packages["emission"],null,settings,paths,effects.EffectsCompute,plan);
            var owned=DevelopmentPipelinePackage.Load(payload);Check("surface-owned-payload-"+(colorPlan?"dpv2":"dpv1"),owned.MaterialBindingAbi==MaterialShaderAuthoring.SurfaceBindingAbi&&owned.MaterialSurfaceOutputs==packages["emission"].Fragment.SurfaceOutputs&&payload.Length<=524288,"Same complete Material closure retained by DPV1 and DPV2 without a schema change.");
            using var renderer=owned.CreateRenderer();var frame=renderer.CapturePipelineDevelopment(source);var hdr=renderer.ReadPipelineTensor("extracted");var expected=SurfaceLightingOracle("emission");double error=0;int covered=0;for(int pixel=0;pixel<40*26;pixel++)if(frame.ObjectIds[pixel]==101){covered++;for(int c=0;c<4;c++)error=Math.Max(error,Math.Abs(hdr[pixel*4+c]-expected[c]));}Check("surface-portable-gpu-"+(colorPlan?"dpv2":"dpv1"),covered>50&&hdr.All(float.IsFinite)&&error<=.003,"Owned payload executes the authored Surface without source folder lookups; max="+error);renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        Check("surface-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"Every normal and rejected renderer releases its native resources.");
    }
}
