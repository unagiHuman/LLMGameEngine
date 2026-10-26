using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int EngineLimitsPhase2BRun(string[] args)
    {
        string output=Path.GetFullPath(args[0]),shaders=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,BuildHash=new string('b',64)};
        try
        {
            using var cooker=new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(),Path.Combine(output,"cook"));
            var programs=new Dictionary<string,MaterialShaderPackage>();var defaults=new Dictionary<string,MaterialProgramBinding>();
            Vector3 expected=Vector3.Zero;
            for(int variant=0;variant<9;variant++)
            {
                var graph=new ShaderGraphBuilder(ShaderCapacity.DeviceBudget);
                var sum=graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor);
                var uniforms=new Dictionary<string,float[]>();var textures=new Dictionary<string,Texture2DAsset>();
                Vector3 reference=Vector3.Zero;
                for(int i=0;i<64;i++)
                {
                    string name="u"+i.ToString("D2");float value=(i+1)*.0001f;uniforms.Add(name,[value]);
                    sum=graph.Add(sum,graph.Scale(graph.Constant(new Vector3(.1f,.2f,.3f),ShaderSemantic.LinearColor),graph.Uniform<ShaderFloat>(name)));
                    reference+=new Vector3(.1f,.2f,.3f)*value;
                }
                for(int i=0;i<8;i++)
                {
                    string name="t"+i;byte r=(byte)(16+i*17),g=(byte)(144-i*11),b=(byte)(32+i*9);
                    textures.Add(name,new(1,1,[r,g,b,255],TextureColorSpace.Srgb,TextureFilter.Nearest,TextureAddress.Clamp));
                    var sample=graph.Rgb(graph.Sample(graph.Texture2D(name,ShaderSemantic.LinearColor),graph.Constant(new Vector2(.5f)),graph.Constant(0f)));
                    float weight=(i+1)/36f;sum=graph.Add(sum,graph.Scale(sample,graph.Constant(weight)));
                    float Linear(byte v){float x=v/255f;return x<=.04045f?x/12.92f:MathF.Pow((x+.055f)/1.055f,2.4f);}
                    reference+=new Vector3(Linear(r),Linear(g),Linear(b))*weight;
                }
                var surface=Phase2BSurface(graph) with{LightingRadiance=sum};
                var fragment=graph.BuildSurface("phase2Material"+variant,surface,true);
                string id="p"+variant;programs.Add(id,cooker.CookMaterial(fragment).Package);
                var binding=new MaterialProgramBinding(id,uniforms,textures,null,null,null,null,Phase2Budget);defaults.Add("m"+variant,binding);
                var bytes=MaterialShaderAuthoring.UniformData(fragment,binding);
                Check("UBO可変領域"+variant,bytes.Length==(64+8)*16&&BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(63*16,4))==BitConverter.SingleToInt32Bits(.0064f),"UniformとTexture metadataのoffsetを独立参照と比較。");
                expected=reference;
                if(variant==0)
                {
                    EngineLimitsReject("旧Uniform16・Texture4",()=>_=new MaterialProgramBinding(id,uniforms,textures));
                    EngineLimitsReject("旧Shader ABI拒否",()=>{var result=ShaderCompiler.Generate(fragment,bindingAbi:MaterialShaderAuthoring.BoundSurfaceBindingAbi);if(!result.Success)throw new RenderContractException(result.Diagnostics[0].Code);MaterialShaderAuthoring.ValidateBinding(fragment,new(id));});
                }
            }
            var legacyGraph=new ShaderGraphBuilder();var legacyValue=legacyGraph.Scale(legacyGraph.Constant(Vector3.One,ShaderSemantic.LinearColor),legacyGraph.Uniform<ShaderFloat>("value"));
            var legacy=cooker.CookMaterial(legacyGraph.BuildSurface("phase2Legacy",Phase2BSurface(legacyGraph) with{LightingRadiance=legacyValue})).Package;
            programs.Add("legacy",legacy);defaults.Add("old",new("legacy",new Dictionary<string,float[]>{{"value",[.2f]}}));
            var rig=new RenderLighting(Enumerable.Range(0,64).Select(i=>i%2==0?RenderLight.Directional("l"+i.ToString("D2"),new(.2f,.1f,1),new(.7f,.5f,.3f),.02f+i*.0001f):RenderLight.Point("l"+i.ToString("D2"),new((i%7-3)*.05f,0,1.25f),new(.2f,.4f,.6f),.01f,3)),Phase2Budget);
            EngineLimitsReject("旧Light16",()=>_=new RenderLighting(rig.Lights));
            Check("Light新保存",RenderLighting.ParseJson(rig.ToJson(),Phase2Budget).ExportBuffer().SequenceEqual(rig.ExportBuffer())&&rig.BufferBytes==4112,"64件とheaderを固定strideで保持。");
            EngineLimitsReject("旧Light reader拒否",()=>RenderLighting.ParseJson(rig.ToJson()));
            var lightGraph=new ShaderGraphBuilder(ShaderCapacity.DeviceBudget);var lit=MaterialLighting.Lit(lightGraph,Phase2BSurface(lightGraph));
            programs.Add("lights",cooker.CookMaterial(lightGraph.BuildSurface("phase2Lights",lit,true)).Package);defaults.Add("lit",new("lights",null,null,rig,null,null,null,Phase2Budget));
            var library=new MaterialProgramLibrary(programs,defaults,null,Phase2Budget);
            EngineLimitsReject("旧Program8",()=>_=new MaterialProgramLibrary(programs));
            var fallback=cooker.CookMaterial(MaterialShaderAuthoring.Fragment()).Package;
            var settings=new RenderPipelineSettings(33,25,33,25);var plan=Phase2Plan(Phase2Budget);
            var paths=EngineLimitsPaths(shaders) with{MaterialPackage=fallback,MaterialPrograms=library};
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv")){ColorPipeline=plan};
            var frame=Phase2BFrame(report.BuildHash,defaults);
            var scene=RenderSceneDocument.FromScene(frame.Scene);File.WriteAllText(Path.Combine(output,"scene.json"),scene.CanonicalJson);
            Check("Scene新旧ABI保存",RenderSceneDocumentJson.Parse(scene.CanonicalJson,Phase2Budget).Sha256==scene.Sha256,"同じSceneの旧ABIと新ABIを同時保存。");
            byte[] saved=DevelopmentPipelinePackage.Create(fallback,null,settings,paths,effects.EffectsCompute,plan,library);
            File.WriteAllBytes(Path.Combine(output,"material.dpv7"),saved);
            Check("DPV7可変slot",saved.AsSpan(0,4).SequenceEqual("DPV7"u8)&&DevelopmentPipelinePackage.Load(saved,PipelineArchiveBudget.FromInputBytes(Phase2Budget.InputBytes)).MaterialPrograms!.Programs.Count==11,"9を超える異なるCook製品と混在ABIを保存。");
            EngineLimitsReject("旧DPV reader拒否",()=>DevelopmentPipelinePackage.Load(saved));
            Phase2BFields(cooker,shaders,report,output);
            Phase2BDeferredBudget(cooker);
            foreach(var device in EngineLimitsDevices(output))
            {
                string id=device.VendorId==0x8086?"Intel":"RTX";
                using var renderer=new ForwardRenderer(paths with{PhysicalDeviceIndex=device.Index},settings,effects);
                try
                {
                    _=renderer.CapturePipeline(frame);
                    Check(id+"_混在11Program",renderer.InspectMaterialPrograms().Length==11,"同じSceneで旧UBOと新UBO・storage Lightを描画。");
                    for(int i=0;i<9;i++)
                    {
                        var single=Phase2BSingle(frame,defaults["m"+i]);_=renderer.CapturePipeline(single);var data=renderer.ReadPipelineTensor("extracted");int p=(12*33+16)*4;
                        Check(id+"_Uniform64_Texture8_"+i,Vector3.Distance(new(data[p],data[p+1],data[p+2]),expected)<.003f,"64個の異なる値と8Textureの加重和を独立CPU参照と比較。");
                    }
                    var lightFrame=Phase2BSingle(frame,defaults["lit"]);_=renderer.CapturePipeline(lightFrame);var hdr=renderer.ReadPipelineTensor("extracted");int count=0;float maximum=0;
                    for(int y=0;y<25;y++)for(int x=0;x<33;x++)
                    {
                        var position=new Vector3(2*(x+.5f)/33-1,2*(y+.5f)/25-1,.25f);if(MathF.Abs(position.X)>=.45f||MathF.Abs(position.Y)>=.45f)continue;
                        var oracle=LightOracle(rig,position,Vector3.One,.1f,.6f);int p=(y*33+x)*4;maximum=Math.Max(maximum,Vector3.Distance(oracle,new(hdr[p],hdr[p+1],hdr[p+2])));count++;
                    }
                    Check(id+"_Light64独立参照",count>100&&maximum<.003f,$"全Light・全代表画素のGGX／減衰、最大誤差={maximum}。");
                    File.WriteAllText(Path.Combine(output,id+"-inspect.txt"),string.Join('\n',MaterialShaderAuthoring.InspectDeviceAbi(programs["lights"].Fragment,defaults["lit"])));
                    var limits=renderer.Capabilities.Limits!;
                    EngineLimitsReject(id+"_sampler超過",()=>renderer.ValidateDeviceBindings([new(0,0,DescriptorType.Sampler,limits.MaxPerStageDescriptorSamplers+1,ShaderStageFlags.FragmentBit)],1));
                    EngineLimitsReject(id+"_sampled image超過",()=>renderer.ValidateDeviceBindings([new(0,0,DescriptorType.SampledImage,limits.MaxPerStageDescriptorSampledImages+1,ShaderStageFlags.FragmentBit)],1));
                    var measured=renderer.CapturePipeline(frame);var pixels=measured.ColorRgba;File.WriteAllBytes(Path.Combine(output,id+"-mixed.rgba"),pixels);
                    File.WriteAllText(Path.Combine(output,id+"-resources.json"),JsonSerializer.Serialize(renderer.Resources(),PipelineJson.Default.ForwardNativeResources));
                    File.WriteAllLines(Path.Combine(output,id+"-timings.txt"),measured.PassTimings.Select(t=>$"{t.PassId}: CPU記録={t.CpuRecordMilliseconds}ms、GPU={t.GpuMilliseconds}ms"));
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                using var session=new PipelineDevelopmentSession(paths with{PhysicalDeviceIndex=device.Index},settings,effects);
                try
                {
                    var before=session.Capture(frame);var resources=session.Resources();long revision=session.Revision;
                    var denied=session.TryApply(revision,settings,effects with{ColorPipeline=Phase2Plan(new(1024,Phase2Budget.InputBytes))},frame);
                    Check(id+"_予算拒否旧owner保持",!denied.Applied&&session.Revision==revision&&session.Capture(frame).ColorRgba.SequenceEqual(before.ColorRgba)&&session.Resources().AllocationBytes==resources.AllocationBytes,denied.Code??"診断なし");
                    if(denied.CandidateTeardown is{} teardown)report.Teardowns.Add(teardown);
                }
                finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            }
            Check("全資源回収",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"新旧Material・候補・layout・Lightを全回収。");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));return report.Status=="passed"?0:1;
    }
    private static void Phase2BDeferredBudget(ShaderDevelopmentCooker cooker)
    {
        var geometry = cooker.CookGBuffer(DeferredSurface(), RenderGBufferLayout.Standard).Package;
        var light = DeferredDirect(RenderGBufferLayout.Standard, DeferredRig());
        var lighting = cooker.CookGBufferLighting(light.Definition).Package;
        var programs = Enumerable.Range(0, 9).ToDictionary(i => "p" + i, _ => geometry);
        var layer = new RenderDeferredLayerDefinition("layer", RenderSceneSelection.Include(1), lighting, light.Definition.Binding, geometry, programs, Phase2Budget);
        EngineLimitsReject("旧Deferred layer Program8", () => _ = new RenderDeferredLayerDefinition("layer", RenderSceneSelection.Include(1), lighting, light.Definition.Binding, geometry, programs));
        var layers = new Dictionary<string, RenderDeferredLayerDefinition> { ["layer"] = layer };
        var deferred = new RenderDeferredPipelineDefinition("geometry", "world", "view", geometry, lighting, light.Definition.Binding, programs, RenderDeferredPipelineDefinition.DefaultMemoryBudget, null, null, RenderDeferredGuideStorage.Decoded, layers, Phase2Budget);
        EngineLimitsReject("旧Deferred Program8", () => _ = new RenderDeferredPipelineDefinition("geometry", "world", "view", geometry, lighting, light.Definition.Binding, programs));
        string json = RenderDeferredPipelineJson.Write(deferred, _ => "geometry", _ => "lighting", _ => throw new InvalidOperationException());
        var restored = RenderDeferredPipelineJson.Read(System.Text.Encoding.UTF8.GetBytes(json), geometryResolver: _ => geometry, lightingResolver: _ => lighting);
        Check("Deferred Program9保存復元", restored.GeometryPrograms.Count == 9 && restored.Layers["layer"].GeometryPrograms!.Count == 9, "主描画と独立layerの新schemaを往復し旧入口は拒否。");
    }
    private static ShaderMaterialSurface Phase2BSurface(ShaderGraphBuilder graph)=>new(graph.Constant(Vector4.One,ShaderSemantic.LinearColor),graph.Constant(.1f),graph.Constant(.6f),graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),graph.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal));
    private static ForwardFrameInput Phase2BFrame(string hash,IReadOnlyDictionary<string,MaterialProgramBinding> defaults)
    {
        var source=Input(hash);var materials=defaults.Select(p=>source.Scene.Materials[0] with{Id=p.Key,BaseColorLinear=Vector4.One,Metallic=.1f,Roughness=.6f,ProgramBinding=p.Value}).ToArray();
        var instances=materials.Select((_,i)=>new ForwardInstance((uint)i+1,0,i,Matrix4x4.CreateScale(.25f,.25f,1)*Matrix4x4.CreateTranslation((i%4-1.5f)*.45f,(i/4-1)*.5f,.25f),false,"p"+i)).ToArray();
        return source with{ShadowEnabled=false,Scene=new([ForwardGeometry.Quad("quad",0)],materials,instances,ForwardCamera.Patch){DeviceBudget=Phase2Budget}};
    }
    private static ForwardFrameInput Phase2BSingle(ForwardFrameInput source,MaterialProgramBinding binding)=>source with{Scene=source.Scene with{Materials=[source.Scene.Materials[0] with{Id="single",ProgramBinding=binding}],Instances=[new(1000,0,0,Matrix4x4.CreateScale(1,1,1)*Matrix4x4.CreateTranslation(0,0,.25f),false,"single")]}};
    private static void Phase2BFields(ShaderDevelopmentCooker cooker,string shaders,PipelineReport report,string output)
    {
        var builder=new ColorPipelineBuilder();builder.UseDeviceBudget(Phase2Budget);
        var scalar=cooker.Cook(EngineLimitsScalar(),RenderShaderKind.Compute).Package;
        var material=new RenderShaderBuilder(RenderShaderKind.Material,ShaderCapacity.DeviceBudget);var graph=material.Graph;
        graph.RegisterNative(new("fieldColor",ShaderValueType.Float3,ShaderSemantic.LinearColor,[new("v",ShaderValueType.Float4)],"v.xyz",[ShaderStage.Fragment],["float32"]));
        var color=graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor);
        for(int i=0;i<5;i++)
        {
            var field=builder.StorageBuffer("field"+i,new(2,2));builder.Compute("fill"+i,scalar,field,new Dictionary<string,float[]>{{"gain",[(i+1)*.01f]}});
            builder.MaterialField("fields","f"+i,field);
            var value=graph.Sample(material.Buffer("f"+i,field),graph.Constant(new Vector2(.5f)),graph.Constant(0f));
            color=graph.Add(color,graph.Call<ShaderFloat3>("fieldColor",null,ShaderValue.From(value)));
        }
        var definition=material.BuildSurface("phase2Fields",Phase2BSurface(graph) with{LightingRadiance=color},true);var binding=definition.MaterialBinding("fields");
        Check("Field5_CPU可変領域",MaterialShaderAuthoring.UniformByteCount(definition.Program)==80&&binding.Fields.Count==5,"TextureとField metadataはUniform領域の後へ可変配置。");
        EngineLimitsReject("旧Field4",()=>_=new MaterialProgramBinding("fields",null,null,null,null,null,binding.Fields));
        var library=new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>{{"fields",cooker.CookMaterial(definition.Program).Package}},null,null,Phase2Budget);
        var plan=builder.Build(builder.ToneMap("tone",builder.SceneColor));
        var frame=Phase2BSingle(Phase2BFrame(report.BuildHash,new Dictionary<string,MaterialProgramBinding>{{"single",binding}}),binding);
        foreach(var device in EngineLimitsDevices(output))
        {
            using var renderer=new ForwardRenderer(EngineLimitsPaths(shaders) with{PhysicalDeviceIndex=device.Index,MaterialPrograms=library,MaterialPackage=cooker.CookMaterial(MaterialShaderAuthoring.Fragment()).Package},new(33,25,33,25),new(Path.Combine(shaders,"effects.comp.spv")){ColorPipeline=plan});
            try{_=renderer.CapturePipeline(frame);var data=renderer.ReadPipelineTensor("extracted");int p=(12*33+16)*4;Check(device.Name+"_Field5描画",Vector3.Distance(new(data[p],data[p+1],data[p+2]),new(.15f))<.003f,"5つの異なるCompute fieldを同一ownerのfragmentでsample。");}
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        }
    }
    private static int EngineLimitsPhase2BRestore(string[] args)
    {
        string source=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,BuildHash=new string('b',64)};
        try
        {
            var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(source,"material.dpv7")),PipelineArchiveBudget.FromInputBytes(Phase2Budget.InputBytes));
            var scene=RenderSceneDocumentJson.Parse(File.ReadAllText(Path.Combine(source,"scene.json")),Phase2Budget).ToForwardScene();
            var frame=Input(report.BuildHash) with{ShadowEnabled=false,Scene=scene};using var renderer=package.CreateRenderer();
            try{var actual=renderer.CapturePipeline(frame).ColorRgba;Check("別process復元",actual.SequenceEqual(File.ReadAllBytes(Path.Combine(source,"RTX-mixed.rgba"))),"全新旧Material・Texture・Light・Programの描画を完全一致で確認。");}
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            Check("復元資源回収",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"別processのGPU所有を全回収。");report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));return report.Status=="passed"?0:1;
    }
}
