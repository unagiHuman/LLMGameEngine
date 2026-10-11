using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class SourceContractProbe
{
    public static int Run(string output,string legacyPackages)
    {
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("Use a new probe output directory.");Directory.CreateDirectory(output);
        var checks=new List<object>();void Check(string id,bool passed){checks.Add(new{id,passed});if(!passed)throw new InvalidOperationException(id);}
        ShaderProgram Layer(bool enabled)
        {
            var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var sampled=g.SampleDepthWhen(g.LayerDepthBuffer("layer"),uv,g.Constant(enabled),g.Constant(.25f));return g.Build("layerConditional",g.Compose(g.Broadcast(sampled),g.Constant(1f)));
        }
        var disabled=Layer(false);int reads=0;Vector4 value=ShaderEvaluator.Evaluate(disabled,new Dictionary<string,Vector4>{{"uv",new(.5f,.5f,0,0)}},(_,_,_)=>{reads++;throw new InvalidOperationException("disabled fetch");});
        Check("layer-disabled-no-fetch-exact-fallback",reads==0&&value==new Vector4(.25f,.25f,.25f,1));
        value=ShaderEvaluator.Evaluate(Layer(true),new Dictionary<string,Vector4>{{"uv",new(.5f,.5f,0,0)}},(_,_,lod)=>{reads++;if(lod!=0)throw new InvalidOperationException();return new(.75f,0,0,0);});
        Check("layer-enabled-one-fetch-lod0",reads==1&&value==new Vector4(.75f,.75f,.75f,1));
        var generated=ComputeShaderAuthoring.Generate(disabled);Check("layer-hlsl-branch-and-finite-guards",generated.Success&&generated.GeneratedSource!.Contains("[branch] if",StringComparison.Ordinal)&&generated.GeneratedSource.Contains("_engineConditionalCoordinates",StringComparison.Ordinal)&&generated.GeneratedSource.Contains("_engineConditionalFallback",StringComparison.Ordinal));
        void Reject(string id,ShaderProgram program,Action<JsonObject> change,string expected)
        {
            var json=JsonNode.Parse(program.CanonicalJson)!.AsObject();change(json);bool refused=false;try{_ = ShaderProgram.ParseJson(json.ToJsonString());}catch(ShaderBuildException error){refused=error.Diagnostic.Code==expected;}Check(id,refused);
        }
        Reject("layer-nonzero-lod-refused",disabled,j=>{var nodes=j["nodes"]!.AsArray();var sample=nodes.Single(n=>n!["operation"]!.GetValue<string>()=="Sample2DWhen")!;int lod=sample["arguments"]![1]!.GetValue<int>();nodes[lod]!["values"]![0]=1;},"SHADER_SURFACE_LOD");
        var normal=new ShaderGraphBuilder();var scalarFallback=normal.Constant(1f);var normalSample=normal.SampleNormalWhen(normal.NormalBuffer("normal"),normal.Input<ShaderFloat2>("uv"),normal.Constant(false),normal.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal));
        normal.RegisterNative(new("packNormal",ShaderValueType.Float4,ShaderSemantic.None,[new("v",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("a",ShaderValueType.Float)],"float4(v,a)",[ShaderStage.Compute],["float32"]));
        var normalProgram=normal.Build("normalConditional",normal.Call<ShaderFloat4>("packNormal",null,ShaderValue.From(normalSample),ShaderValue.From(scalarFallback)));
        Check("normal-typed-guard-generated",ShaderCompiler.Generate(normalProgram,bindingAbi:ComputeShaderAuthoring.AbiFor(normalProgram)).GeneratedSource!.Contains("_engineConditionalFallback(float3 v)",StringComparison.Ordinal));
        Reject("normal-nonzero-lod-refused",normalProgram,j=>{var nodes=j["nodes"]!.AsArray();var sample=nodes.Single(n=>n!["operation"]!.GetValue<string>()=="Sample2DWhen")!;int lod=sample["arguments"]![1]!.GetValue<int>();nodes[lod]!["values"]![0]=1;},"SHADER_SURFACE_LOD");
        Reject("normal-fallback-type-refused",normalProgram,j=>{var nodes=j["nodes"]!.AsArray();var sample=nodes.Single(n=>n!["operation"]!.GetValue<string>()=="Sample2DWhen")!;sample["arguments"]![3]=nodes.Single(n=>n!["type"]!.GetValue<string>()=="Float"&&n["values"]!.AsArray().Count==1&&n["values"]![0]!.GetValue<float>()==1)!["id"]!.GetValue<int>();},"SHADER_CONDITIONAL_SAMPLE_TYPE");
        bool owner=false;try{var g=new ShaderGraphBuilder();var other=new ShaderGraphBuilder();g.SampleDepthWhen(g.LayerDepthBuffer("layer"),other.Constant(Vector2.One),g.Constant(false),g.Constant(1));}catch(ShaderBuildException e){owner=e.Diagnostic.Code=="SHADER_GRAPH_OWNER";}Check("layer-foreign-owner-refused",owner);
        var roughness=new ShaderGraphBuilder();var r=roughness.SampleRoughnessWhen(roughness.RoughnessBuffer("roughness"),roughness.Constant(Vector2.One),roughness.Constant(false),roughness.Constant(.5f));Check("roughness-typed-program-roundtrip",ShaderProgram.ParseJson(roughness.Build("roughConditional",roughness.Compose(roughness.Broadcast(r),roughness.Constant(1))).CanonicalJson).Resources.Single().Kind==RenderSurfaceSampling.RoughnessBufferKind);
        var surface=new ShaderGraphBuilder();var s=surface.SampleSurfaceUvWhen(surface.SurfaceUvBuffer("surface"),surface.Constant(Vector2.One),surface.Constant(false),surface.Constant(Vector2.Zero));surface.RegisterNative(new("packSurface",ShaderValueType.Float4,ShaderSemantic.None,[new("v",ShaderValueType.Float2)],"float4(v,0,1)",[ShaderStage.Compute],["float32"]));var surfaceProgram=surface.Build("surfaceConditional",surface.Call<ShaderFloat4>("packSurface",null,ShaderValue.From(s)));Check("surfaceuv-typed-guard-generated",ComputeShaderAuthoring.Generate(surfaceProgram).GeneratedSource!.Contains("_engineConditionalFallback(float2 v)",StringComparison.Ordinal));
        string? legacy=null;int legacyNodes=0,legacyScalarNodes=0;
        foreach(string directory in Directory.GetDirectories(legacyPackages,"post-*"))
        {
            var program=ShaderProgram.ParseJson(File.ReadAllText(Path.Combine(directory,"program.ir.json")));int n=program.Nodes.Count(n=>n.Operation=="Sample2DWhen"&&n.Type==ShaderValueType.Float4),scalar=program.Nodes.Count(n=>n.Operation=="Sample2DWhen"&&n.Type==ShaderValueType.Float);if(n==0||scalar==0)continue;
            var package=PostShaderPackage.Load(Path.Combine(directory,"package.json"));legacy=directory;legacyNodes=n;legacyScalarNodes=scalar;
            Check("existing-scalar-and-float4-windows-wrapper-byte-identical",package.Program.IrSha256==program.IrSha256);break;
        }
        Check("existing-conditional-scalar-and-float4-product-present",legacy is not null&&legacyNodes>0&&legacyScalarNodes>0);
        var result=new{schemaVersion=1,status="passed",scope="Focused public conditional Layer/Surface buffer contracts and byte-identical regeneration of a saved Windows scalar/float4 product; CPU source evidence, no new GPU draw.",legacy,legacyNodes,legacyScalarNodes,legacySourceSha256=legacy is null?null:Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(legacy,"post.slang")))),checks};
        File.WriteAllText(Path.Combine(output,"result.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(output);return 0;
    }
}
