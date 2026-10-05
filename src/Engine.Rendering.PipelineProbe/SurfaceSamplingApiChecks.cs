using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU declaration/owned plan checks. The caller schedules Cook and GPU work.</summary>
internal static class SurfaceSamplingApiChecks
{
    internal static ShaderProgram ColorProgram(bool view=false)
    {
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var color=g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var normal=g.SampleNormal(g.Normal2D("normalRead"),uv);var roughness=g.SampleRoughness(g.Roughness2D("roughnessRead"),uv);
        var depth=g.SampleDepth(g.Depth2D("depthRead"),uv);var amount=g.Multiply(g.Saturate(g.Dot(normal,g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal))),roughness);
        if(view)amount=g.Multiply(amount,g.Input<ShaderFloat>(RenderViewInputs.CameraDistanceInput));
        var result=g.Select(g.Less(depth,g.Constant(1f)),g.Scale(color,amount),color);return g.Build(view?"surfaceViewEffect":"surfaceEffect",result);
    }
    internal static ShaderProgram ComputeProgram()
    {
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var normal=g.SampleNormal(g.Normal2D("normalRead"),uv);
        var roughness=g.SampleRoughness(g.Roughness2D("roughnessRead"),uv);var depth=g.SampleDepth(g.Depth2D("depthRead"),uv);
        var value=g.Add(g.Dot(normal,g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal)),roughness);
        return g.Build("surfaceCompute",g.Select(g.Less(depth,g.Constant(1f)),g.Scale(g.Constant(Vector4.One),value),g.Constant(Vector4.Zero)));
    }
    internal static PipelineCheck[] Run()
    {
        var checks=new List<PipelineCheck>();
        void Check(string name,bool pass,string detail){checks.Add(new("surface-api-"+name,pass,detail));if(!pass)throw new RenderContractException("SURFACE_API_VERIFY_"+name);}
        void Reject(string name,string code,Action action)
        {
            try{action();}catch(ShaderBuildException error){Check(name,error.Diagnostic.Code==code,error.Message);return;}
            catch(RenderContractException error){Check(name,error.Code==code,error.Message);return;}Check(name,false,"Invalid input was accepted.");
        }
        var color=ColorProgram();var view=ColorProgram(true);var compute=ComputeProgram();
        var resources=color.Resources;
        Check("typed-meanings",resources.Single(r=>r.Kind==RenderSurfaceSampling.NormalKind) is {Type:ShaderValueType.Float3,Semantic:ShaderSemantic.WorldNormal}
            &&resources.Single(r=>r.Kind==RenderSurfaceSampling.RoughnessKind) is {Type:ShaderValueType.Float,Semantic:ShaderSemantic.None},"Normal coordinates and scalar authored roughness are explicit IR contracts.");
        Check("new-abi-selection",ColorShaderAuthoring.AbiFor(color)==ColorShaderAuthoring.SurfaceSampledBindingAbi
            &&ColorShaderAuthoring.AbiFor(view)==ColorShaderAuthoring.SurfaceViewSampledBindingAbi&&ComputeShaderAuthoring.AbiFor(compute)==ComputeShaderAuthoring.SurfaceBindingAbi,"Surface consumers have explicit Color/View/Compute ABIs; old descriptor contracts remain separate.");
        foreach(var program in new[]{color,view,compute})
            Check("ir-roundtrip-"+program.EntryPoint,program.IrSchemaVersion==6&&ShaderProgram.ParseJson(program.CanonicalJson).IrSha256==program.IrSha256,"Schema6 retains types, meanings, resources and all expression nodes.");
        var cg=ColorShaderAuthoring.Generate(color);var vg=ColorShaderAuthoring.Generate(view);var dg=ComputeShaderAuthoring.Generate(compute);
        Check("generation",cg.Success&&vg.Success&&dg.Success,"All three surface read ABIs generate typed functions.");
        var source=ColorShaderAuthoring.Wrap(color,cg);var computeSource=ComputeShaderAuthoring.Wrap(compute,dg);
        Check("physical-packed-image",source.Contains("Texture2D<float4> sampleResource",StringComparison.Ordinal)&&source.Contains(".xyz;",StringComparison.Ordinal)&&source.Contains(".w;",StringComparison.Ordinal),"Logical Normal Float3 and Roughness Float are read from RGBA32F xyz/w with separate typed descriptors.");
        Check("fixed-sampling",source.Contains("lod!=0",StringComparison.Ordinal)&&source.Contains("saturate(uv)",StringComparison.Ordinal)&&source.Contains("int2(width-1,height-1)",StringComparison.Ordinal),"Surface samples are clamped nearest reads at LOD zero, including UV edges.");
        Check("compute-strict-guard",computeSource.Contains("_engineComputeBits",StringComparison.Ordinal)&&computeSource.Contains("_engineSampleInvalid",StringComparison.Ordinal),"Numerical Compute retains finite-output/invalid-operation bit guarding.");
        Check("source-provenance",cg.SourceMap.Any(s=>s.Source.Line>0&&s.Source.File.EndsWith("SurfaceSamplingApiChecks.cs",StringComparison.Ordinal)&&s.NodeId.HasValue),"New sample nodes retain concrete C# source locations.");
        var values=new Dictionary<string,Vector4>{{"uv",new(.4f,.6f,0,0)},{"color",new(1,.5f,.25f,1)}};
        Vector4 sample(string name,Vector2 uv,float lod)=>name switch{"normalRead"=>new(0,1,0,0),"roughnessRead"=>new(.25f,0,0,0),_=>new(.4f,0,0,0)};
        Check("cpu-independent-fields",ShaderEvaluator.Evaluate(color,values,sample)==new Vector4(.25f,.125f,.0625f,.25f),"Trusted independent samples consume unit world normal and authored roughness without a lighting floor.");
        Check("background-validity",ShaderEvaluator.Evaluate(color,values,(name,uv,lod)=>name=="depthRead"?new(1,0,0,0):Vector4.Zero)==values["color"],"Explicit same-UV Depth preserves the original background color; zero channels do not imply validity.");
        Check("zero-roughness-valid",ShaderEvaluator.Evaluate(color,values,(name,uv,lod)=>name=="roughnessRead"?Vector4.Zero:sample(name,uv,lod))==Vector4.Zero,"Authored roughness zero is a valid geometry value, independent from GGX lighting floor.");
        Reject("old-ir-kind", "SHADER_SCHEMA_UNSUPPORTED",()=>ShaderProgram.ParseJson(color.CanonicalJson.Replace("\"schemaVersion\":6","\"schemaVersion\":3",StringComparison.Ordinal)));
        var lodTampered=color.CanonicalJson.Replace("\"operation\":\"Constant\",\"type\":\"Float\",\"semantic\":\"None\",\"arguments\":[],\"values\":[0]","\"operation\":\"Constant\",\"type\":\"Float\",\"semantic\":\"None\",\"arguments\":[],\"values\":[1]",StringComparison.Ordinal);
        Check("lod-fixture",lodTampered!=color.CanonicalJson,"The invalid LOD fixture actually changes its constants.");
        Reject("nonzero-lod","SHADER_SURFACE_LOD",()=>ShaderProgram.ParseJson(lodTampered));
        Check("old-abi-rejected",!ShaderCompiler.Generate(color,bindingAbi:ColorShaderAuthoring.SampledBindingAbi).Success,"The old sampled ABI cannot certify a surface-data resource.");
        var g=new ShaderGraphBuilder();var uv0=g.Input<ShaderFloat2>("uv");var n=g.Normal2D("normal");var r=g.Roughness2D("roughness");
        Reject("wrong-sample-method-normal","SHADER_RESOURCE_TYPE",()=>g.SampleDepth(n,uv0));
        Reject("wrong-sample-method-roughness","SHADER_RESOURCE_TYPE",()=>g.SampleNormal(r,uv0));
        Reject("wrong-sample-float4","SHADER_RESOURCE_TYPE",()=>g.Sample(n,uv0,g.Constant(0f)));
        Reject("shader-resource-owner","SHADER_RESOURCE_OWNER",()=>g.SampleNormal(new ShaderGraphBuilder().Normal2D("normal"),uv0));
        Reject("normal-linear","COLOR_SURFACE_SAMPLER",()=>ColorSampleBinding.Normal(new ColorPipelineBuilder().SceneNormal,TextureFilter.Linear));
        Reject("roughness-repeat","COLOR_SURFACE_SAMPLER",()=>ColorSampleBinding.Roughness(new ColorPipelineBuilder().SceneRoughness,address:TextureAddress.Repeat));
        var tampered=color.CanonicalJson.Replace("\"name\":\"roughnessRead\",\"kind\":\"roughness2D\",\"type\":\"Float\"","\"name\":\"roughnessRead\",\"kind\":\"roughness2D\",\"type\":\"Float4\"",StringComparison.Ordinal);
        Check("tamper-fixture",tampered!=color.CanonicalJson,"The invalid logical type fixture actually changes its targeted resource.");
        Reject("tampered-resource-type","SHADER_RESOURCE_DECLARATION",()=>ShaderProgram.ParseJson(tampered));
        var compose=new RenderTargetCompositionBuilder();var outputs=compose.Forward("geometry","world","view");var (oldColor,oldDepth)=outputs;
        Check("forward-compatibility",ReferenceEquals(oldColor,outputs.Color)&&ReferenceEquals(oldDepth,outputs.Depth)&&outputs.Normal.ResourceId==outputs.Roughness.ResourceId&&outputs.Normal.ResourceId==RenderSurfaceSampling.ResourceId,"Legacy constructor/deconstruction stays available; both logical fields refer to one owned surface resource.");
        var shader=new RenderShaderBuilder();var su=shader.Graph.Input<ShaderFloat2>("uv");var normal=shader.Graph.SampleNormal(shader.Normal("normal",outputs.Normal),su);
        var rough=shader.Graph.SampleRoughness(shader.Roughness("roughness",outputs.Roughness),su);
        var intent=shader.Build("intentSurface",shader.Graph.Scale(shader.Graph.Constant(Vector4.One,ShaderSemantic.LinearColor),shader.Graph.Add(shader.Graph.Dot(normal,shader.Graph.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal)),rough)));
        Check("intent-bindings",intent.Samples.Count==2&&ColorShaderAuthoring.Generate(intent.Program).Success,"Standard-C# intent carries matching owned Normal/Roughness bindings without a manual dictionary.");
        var catalog=RenderingAuthoringCatalog.Get("pipeline.surface-data");using var caps=JsonDocument.Parse(ShaderCommands.CapabilitiesJson());
        Check("discoverable-contract",catalog.ResourceKinds.SequenceEqual(new[]{"normal2D","roughness2D"})&&catalog.RequiredCapabilities.Contains("surface-data-v1")&&caps.RootElement.GetProperty("surfaceSamplingIrSchemaVersion").GetInt32()==6,"Catalog and capabilities expose exact field semantics, implementation requirements and schema.");
        Check("bounded-catalog",Encoding.UTF8.GetByteCount(RenderingAuthoringCatalog.Write("pipeline.surface-data"))<8192,"Surface creation/repair metadata can be acquired as bounded local context.");
        return checks.ToArray();
    }
    internal static PipelineCheck[] RunPlan(PostShaderPackage colorPackage,PostShaderPackage computePackage,RenderDeviceCapabilities capabilities,string outputDirectory)
    {
        var checks=new List<PipelineCheck>();
        void Check(string name,bool pass,string detail){checks.Add(new("surface-plan-"+name,pass,detail));if(!pass)throw new RenderContractException("SURFACE_PLAN_VERIFY_"+name);}
        void Reject(string name,string prefix,Action action){try{action();}catch(RenderContractException error){Check(name,error.Code.StartsWith(prefix,StringComparison.Ordinal),error.Message);return;}Check(name,false,"Invalid plan was accepted.");}
        Dictionary<string,float[]> Uniforms(PostShaderPackage package)=>package.Program.Parameters.Where(p=>p.Kind=="uniform").ToDictionary(p=>p.Name,p=>Enumerable.Repeat(1f,p.Type switch{ShaderValueType.Float=>1,ShaderValueType.Float2=>2,ShaderValueType.Float3=>3,_=>4}).ToArray(),StringComparer.Ordinal);
        Dictionary<string,ColorSampleBinding> Bindings(ColorPipelineBuilder builder,PostShaderPackage package)=>package.Program.Resources.ToDictionary(r=>r.Name,r=>r.Kind switch{RenderSurfaceSampling.NormalKind=>ColorSampleBinding.Normal(builder.SceneNormal),RenderSurfaceSampling.RoughnessKind=>ColorSampleBinding.Roughness(builder.SceneRoughness),"depth2D"=>ColorSampleBinding.Depth(),_=>throw new RenderContractException("SURFACE_PLAN_FIXTURE_RESOURCE")},StringComparer.Ordinal);
        var graph=new ColorPipelineBuilder();var samples=Bindings(graph,colorPackage);var output=graph.Shader("surface",graph.SceneColor,colorPackage,Uniforms(colorPackage),samples:samples);var plan=graph.Build(graph.ToneMap("encode",output));
        var json=ColorPipelineJson.Write(plan);var path=Path.Combine(outputDirectory,"surface-api-plan.json");File.WriteAllText(path,json,new UTF8Encoding(false));
        using var document=JsonDocument.Parse(json);Check("owned-schema6",document.RootElement.GetProperty("schemaVersion").GetInt32()==6&&ColorPipelineJson.Write(ColorPipelineJson.Load(path))==json,"Schema6 keeps current Forward resource IDs, typed Shader references and sampler policy.");
        var pass=plan.Inspect()[0];Check("inspect-dependency",pass.ReadsSurface&&pass.Samples.Where(s=>RenderSurfaceSampling.IsSurfaceResource(s.Kind)).All(s=>s.Resource==RenderSurfaceSampling.ResourceId),"Inspect pairs logical field meanings with the actual shared physical resource.");
        var first=pass.Samples.First(s=>s.Kind==RenderSurfaceSampling.NormalKind);samples[first.Name]=ColorSampleBinding.Normal(new ColorPipelineBuilder().SceneNormal);
        Reject("color-owner","COLOR_PLAN_OWNER",()=>graph.Shader("foreign",graph.SceneColor,colorPackage,Uniforms(colorPackage),samples:samples));samples=Bindings(graph,colorPackage);
        var roughName=pass.Samples.First(s=>s.Kind==RenderSurfaceSampling.RoughnessKind).Name;samples[roughName]=ColorSampleBinding.Normal(graph.SceneNormal);
        Reject("wrong-field","COLOR_SAMPLE_KIND",()=>graph.Shader("wrongField",graph.SceneColor,colorPackage,Uniforms(colorPackage),samples:samples));
        var numerical=new ColorPipelineBuilder();var data=numerical.StorageBuffer("data",new(13,7));var numericalSamples=Bindings(numerical,computePackage);var numericalNormal=computePackage.Program.Resources.First(r=>r.Kind==RenderSurfaceSampling.NormalKind).Name;numericalSamples[numericalNormal]=ColorSampleBinding.Normal(graph.SceneNormal);
        Reject("compute-owner","COLOR_PLAN_OWNER",()=>numerical.Compute("foreign",computePackage,data,Uniforms(computePackage),numericalSamples));
        numerical.Compute("surfaceData",computePackage,data,Uniforms(computePackage),Bindings(numerical,computePackage));
        var compose=new RenderTargetCompositionBuilder();var forward=compose.Forward("geometry","world","view");var result=compose.Colors.Shader("surface",forward.Color,colorPackage,Uniforms(colorPackage),samples:Bindings(compose.Colors,colorPackage));
        var composed=compose.Compile(result,RenderTargetProfile.WindowsLight,capabilities);var declaration=composed.Composition!;
        Check("composition-resource",declaration.InspectResources().Single(r=>r.Id==RenderSurfaceSampling.ResourceId) is {Kind:"image2D",Format:"RGBA32_SFLOAT"}&&declaration.InspectPasses().Single(p=>p.Id=="user-surface").RequiredImplementations.Contains("surface-data-v1"),"Forward producer, shared image and consuming Pass capability are declared publicly.");
        var unsupported=new RenderDeviceCapabilities("fixture","1.3",true,true,true,true,true,3,128u*1024*1024,1024,128,capabilities.DepthFormat,false,capabilities.Implementations.Where(i=>i!="surface-data-v1"));
        Reject("capability-required","TARGET_PASS_UNSUPPORTED",()=>compose.Compile(result,RenderTargetProfile.WindowsLight,unsupported));
        var wrongPath=Path.Combine(outputDirectory,"surface-api-invalid-plan.json");File.WriteAllText(wrongPath,json.Replace("\"schemaVersion\": 6","\"schemaVersion\": 2",StringComparison.Ordinal),new UTF8Encoding(false));
        Reject("downgraded-schema","COLOR_SURFACE_JSON_VERSION",()=>ColorPipelineJson.Load(wrongPath));
        File.WriteAllText(wrongPath,json.Replace("\"source\": \"surface-data\"","\"source\": \"wrong\"",StringComparison.Ordinal),new UTF8Encoding(false));Reject("invalid-source","COLOR_SURFACE_REFERENCE",()=>ColorPipelineJson.Load(wrongPath));
        File.WriteAllText(wrongPath,json.Replace("\"filter\": \"Nearest\"","\"filter\": \"Linear\"",StringComparison.Ordinal),new UTF8Encoding(false));Reject("invalid-sampler","COLOR_SURFACE_SAMPLER",()=>ColorPipelineJson.Load(wrongPath));
        return checks.ToArray();
    }
}
