using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Engine.Rendering;

if(args.Length==2 && args[0]=="scan")
{
    foreach(string path in Directory.EnumerateFiles(Path.GetFullPath(args[1]),"program.ir.json",SearchOption.AllDirectories).Order(StringComparer.Ordinal))
    {
        string raw=File.ReadAllText(path);var parsed=ShaderProgram.ParseJson(raw);
        if(parsed.CanonicalJson!=raw)throw new InvalidOperationException("legacy canonical mismatch: "+path);
        Console.WriteLine(Path.GetFileName(Path.GetDirectoryName(path))+" "+parsed.IrSchemaVersion+" "+parsed.IrSha256);
    }
    return 0;
}
if(args.Length!=2 || args[0] is not ("write" or "read"))return 2;
Console.WriteLine($"process={Environment.ProcessId} mode={args[0]}");
string directory=Path.GetFullPath(args[1]);
static string Hash(string value)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
static void Check(bool condition,string name){if(!condition)throw new InvalidOperationException(name);Console.WriteLine("passed "+name);}
static ShaderProgram Build(int schema,bool buffer=false,bool roughness=false)
{
    var g=new ShaderGraphBuilder();
    if(schema is 14 or 15)_=g.GBufferSurface("gbuffer");
    if(schema==15)_=g.ShadowCascades2D("shadow");
    var uv=g.Input<ShaderFloat2>("uv");
    ShaderExpr<ShaderFloat4> value;
    if(roughness)
    {
        var r=g.SampleRoughness(buffer?g.RoughnessBuffer("roughness"):g.Roughness2D("roughness"),uv);
        value=g.Scale(g.Constant(Vector4.One),r);
    }
    else
    {
        var n=g.SampleNormal(buffer?g.NormalBuffer("normal"):g.Normal2D("normal"),uv);
        g.RegisterNative(new("packNormal",ShaderValueType.Float4,ShaderSemantic.None,[new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"float4(n,1.0)",[ShaderStage.Compute],["float32"]));
        value=g.Call<ShaderFloat4>("packNormal",null,ShaderValue.From(n));
    }
    return schema==19?g.BuildComputePair("schema19Witness",new("first",value),new("second",roughness?g.Scale(value,g.Constant(2f)):value)):g.Build("surfaceWitness",value);
}
static string RoughnessRootResults(ShaderProgram paired)
{
    var pair=paired.ComputePairOutputs ?? throw new InvalidOperationException("pair required");
    Vector4 Evaluate(int node)
    {
        var json=JsonNode.Parse(paired.CanonicalJson)!.AsObject();json.Remove("computePairOutputs");
        json["schemaVersion"]=6;json["outputNodeId"]=node;
        var single=ShaderProgram.ParseJson(json.ToJsonString());
        return ShaderEvaluator.Evaluate(single,new Dictionary<string,Vector4>{{"uv",new(.25f,.75f,0,0)}},(_,_,_)=>new(.25f));
    }
    var first=Evaluate(pair.First.NodeId);var second=Evaluate(pair.Second.NodeId);
    if(first!=new Vector4(.25f)||second!=new Vector4(.5f))throw new InvalidOperationException("roughness root values");
    return $"{first.X:R},{first.Y:R},{first.Z:R},{first.W:R};{second.X:R},{second.Y:R},{second.Z:R},{second.W:R}";
}
if(args[0]=="write")
{
    Directory.CreateDirectory(directory);
    var cases=new[]{("schema14",Build(14),"99ca4f01f38db59163fe016a61dec4446da08856ef9c901987a554e727f8049a"),
        ("schema15",Build(15),"80ab5a0fd6fc4c75f93808f3beb5a092abd0718953ab511a95b040ff3649d604"),
        ("schema19",Build(19),"6a67543ad2d911c9b7ef7e35241c2f4004a16de0bc69e713ebe86262818cfebe"),
        ("schema19-normal-buffer",Build(19,buffer:true),""),("schema19-roughness",Build(19,roughness:true),""),
        ("schema19-roughness-buffer",Build(19,buffer:true,roughness:true),""),("legacy-schema6",Build(6),"")};
    foreach(var (name,program,golden) in cases)
    {
        int version=name.StartsWith("schema14")?14:name.StartsWith("schema15")?15:name.StartsWith("schema19")?19:6;
        Check(program.IrSchemaVersion==version,name+"/writer-version");
        if(golden.Length>0)Check(program.IrSha256==golden,name+"/original-writer-hash");
        File.WriteAllText(Path.Combine(directory,name+".json"),program.CanonicalJson,new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(directory,name+".sha256"),program.IrSha256,new UTF8Encoding(false));
        if(version==19)
        {
            var generated=ComputeShaderAuthoring.Generate(program);Check(generated.Success,name+"/generate");
            File.WriteAllText(Path.Combine(directory,name+".source.sha256"),Hash(generated.GeneratedSource),new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(directory,name+".cachekey"),generated.Manifest!.CacheKey,new UTF8Encoding(false));
            if(name=="schema19-roughness")File.WriteAllText(Path.Combine(directory,name+".values"),RoughnessRootResults(program),new UTF8Encoding(false));
        }
    }
}
else
{
    var names=new[]{"schema14","schema15","schema19","schema19-normal-buffer","schema19-roughness","schema19-roughness-buffer","legacy-schema6"};
    foreach(var name in names)
    {
        string json=File.ReadAllText(Path.Combine(directory,name+".json"));var parsed=ShaderProgram.ParseJson(json);
        Check(parsed.CanonicalJson==json&&parsed.IrSha256==File.ReadAllText(Path.Combine(directory,name+".sha256")),name+"/cold-canonical");
        if(name.StartsWith("schema19"))
        {
            var generated=ComputeShaderAuthoring.Generate(parsed);
            Check(generated.Success&&Hash(generated.GeneratedSource)==File.ReadAllText(Path.Combine(directory,name+".source.sha256"))
                &&generated.Manifest!.CacheKey==File.ReadAllText(Path.Combine(directory,name+".cachekey")),name+"/cold-source-cache");
            if(name=="schema19-roughness")Check(RoughnessRootResults(parsed)==File.ReadAllText(Path.Combine(directory,name+".values")),name+"/cold-root-values");
        }
    }
    const string old="{\"schemaVersion\":1,\"stage\":\"compute\",\"entryPoint\":\"legacyPairWitness\",\"outputNodeId\":0,\"nodes\":[{\"id\":0,\"operation\":\"Constant\",\"type\":\"Float4\",\"semantic\":\"None\",\"arguments\":[],\"values\":[1.25,2.5,3.75,5],\"name\":null}],\"nativeFunctions\":[]}";
    var legacy=ShaderProgram.ParseJson(old);
    Check(legacy.CanonicalJson==old&&legacy.IrSha256=="a92e181223c7267e4e843319ba324ac5866d2ed6bf1c0964e82a59d90d413253","legacy-schema1-frozen-hash");
    string invalid=File.ReadAllText(Path.Combine(directory,"legacy-schema6.json")).Replace("\"schemaVersion\":6","\"schemaVersion\":3",StringComparison.Ordinal);
    try{_ = ShaderProgram.ParseJson(invalid);throw new InvalidOperationException("invalid schema3 was accepted");}
    catch(ShaderBuildException e){Check(e.Diagnostic.Code=="SHADER_SCHEMA_UNSUPPORTED","schema3-surface-rejected");}
}
return 0;
