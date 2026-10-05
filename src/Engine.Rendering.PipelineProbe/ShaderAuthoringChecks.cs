using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void ShaderReject(string name,Action action)
    {
        try{action();}catch(Exception error)when(error is ShaderBuildException or RenderContractException or InvalidDataException or System.Text.Json.JsonException){Check(name,true,error.Message);return;}
        throw new RenderContractException("VERIFY_REJECTION_"+name);
    }
    private static void ShaderCpuChecks()
    {
        var program=PostShaderAuthoring.Preset("tone");var generated=PostShaderAuthoring.Generate(program);var second=PostShaderAuthoring.Generate(PostShaderAuthoring.Preset("tone"));
        Check("shader-deterministic",generated.Success&&generated.GeneratedSource==second.GeneratedSource&&generated.Manifest!.CacheKey==second.Manifest!.CacheKey,"Independent construction emits exact source/cache identity.");
        var parsed=ShaderProgram.ParseJson(program.CanonicalJson);Check("shader-roundtrip",parsed.CanonicalJson==program.CanonicalJson&&parsed.IrSha256==program.IrSha256&&PostShaderAuthoring.Generate(parsed).GeneratedSource==generated.GeneratedSource,"Versioned asset parser preserves validated IR semantics.");
        var nodes=program.Nodes;var constant=nodes.First(n=>n.Values.Length>0);constant.Values[0]=123;nodes[0]=nodes[0] with{Name="mutated"};
        var parameters=program.Parameters;parameters[0]=parameters[0] with{Name="changed"};var manifest=generated.Manifest!;manifest.Parameters[0]=manifest.Parameters[0] with{Name="changed"};
        Check("shader-public-isolation",program.IrSha256==parsed.IrSha256&&program.Parameters[0].Name=="color"&&generated.Manifest!.Parameters[0].Name=="color"&&PostShaderAuthoring.Generate(program).GeneratedSource==generated.GeneratedSource,"Returned node/parameter/manifest arrays cannot mutate program.");
        Check("shader-source-map",generated.SourceMap.Length==program.Nodes.Length&&generated.SourceMap.All(m=>m.GeneratedLineStart>0&&m.Source.File=="src/Engine.Rendering/PostShaderAuthoring.cs"),"Every built-in DSL node maps to its C# authoring symbol.");
        var diagnostic=generated.CompilerDiagnostic("fixture",generated.SourceMap[4].GeneratedLineStart);Check("shader-compiler-source-map",diagnostic.NodeId==generated.SourceMap[4].NodeId&&diagnostic.Source?.Symbol=="Preset","Compiler lines map back to authored nodes.");
        foreach(var settings in new[]{new RenderPipelineSettings(),new RenderPipelineSettings(Exposure:.3f,Contrast:0,Saturation:4),new RenderPipelineSettings(Exposure:16,Contrast:4,Saturation:0)})
        foreach(var color in new[]{new Vector4(0,0,0,1),new Vector4(.2f,2,.6f,1),new Vector4(8,.01f,1,1)})
        {
            var args=ShaderParameters(color,settings);var actual=ShaderEvaluator.Evaluate(program,args);var expected=RenderPipelineReference.ToneColor([color.X,color.Y,color.Z,color.W],1,1,settings);
            Check("shader-independent-reference-"+Checks.Count,Enumerable.Range(0,4).All(i=>MathF.Abs(actual[i]-expected[i])<.00001f),"IR interpreter matches existing separately implemented tone oracle.");
        }
        Check("shader-uniform-no-recompile",PostShaderAuthoring.Generate(program).Manifest!.CacheKey==generated.Manifest!.CacheKey,"Runtime uniform dictionaries are not part of the source/IR cache key.");
        ShaderReject("shader-cross-builder",()=>{var a=new ShaderGraphBuilder();var b=new ShaderGraphBuilder();a.Add(a.Constant(1f),b.Constant(1f));});
        ShaderReject("shader-default-value",()=>new ShaderGraphBuilder().Add(default(ShaderExpr<ShaderFloat>),default));
        ShaderReject("shader-wrong-generation-pair",()=>PostShaderAuthoring.Wrap(PostShaderAuthoring.Preset("warm"),generated));
        ShaderReject("shader-nonfinite-constant",()=>new ShaderGraphBuilder().Constant(float.NaN));
        ShaderReject("shader-encoded-arithmetic",()=>{var b=new ShaderGraphBuilder();var c=b.Input<ShaderFloat3>("c",ShaderSemantic.SrgbColor);b.Add(c,c);});
        ShaderReject("shader-encode-meaning",()=>{var b=new ShaderGraphBuilder();b.LinearToSrgb(b.Constant(Vector3.One));});
        ShaderReject("shader-coordinate-mismatch",()=>{var b=new ShaderGraphBuilder();b.Add(b.Input<ShaderFloat3>("a",ShaderSemantic.WorldNormal),b.Input<ShaderFloat3>("b",ShaderSemantic.ViewNormal));});
        ShaderReject("shader-node-limit",()=>{var b=new ShaderGraphBuilder();for(int i=0;i<=ShaderGraphBuilder.MaximumNodes;i++)b.Constant(1f);});
        ShaderReject("shader-stage",()=>ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"stage\":\"compute\"","\"stage\":\"vertex\"",StringComparison.Ordinal)));
        ShaderReject("shader-unknown-fields",()=>ShaderProgram.ParseJson(program.CanonicalJson.Insert(1,"\"unknown\":0,")));
        ShaderReject("shader-entry-bounds",()=>ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"entryPoint\":\"engineTone\"","\"entryPoint\":\""+new string('a',100000)+"\"",StringComparison.Ordinal)));
        ShaderReject("shader-duplicate-fields",()=>ShaderProgram.ParseJson(program.CanonicalJson.Insert(1,"\"stage\":\"compute\",")));
        var changed=JsonNode.Parse(program.CanonicalJson)!;changed["nodes"]![5]!["type"]="Bool";ShaderReject("shader-forged-node-type",()=>ShaderProgram.ParseJson(changed.ToJsonString()));
        changed=JsonNode.Parse(program.CanonicalJson)!;changed["nodes"]![5]!["arguments"]=new JsonArray(99999);ShaderReject("shader-invalid-dependency",()=>ShaderProgram.ParseJson(changed.ToJsonString()));
        var target=ShaderCompiler.Generate(program,new(Backend:"msl"));Check("shader-target-diagnostic",!target.Success&&target.Diagnostics.Length==1&&target.Diagnostics[0].Code=="SHADER_TARGET_UNSUPPORTED","Unavailable Backend yields structured diagnostic.");
        var warm=ShaderEvaluator.Evaluate(PostShaderAuthoring.Preset("warm"),ShaderParameters(new(.7f,.7f,.7f,1),new()));Check("shader-warm",warm.X>warm.Y&&warm.Y>warm.Z,"Separate authored RGB expression affects actual color response.");
        var gray=ShaderEvaluator.Evaluate(PostShaderAuthoring.Preset("monochrome"),ShaderParameters(new(.2f,2,.6f,1),new()));Check("shader-monochrome",gray.X==gray.Y&&gray.Y==gray.Z,"Independent authored monochrome output.");
    }
    private static Dictionary<string,Vector4> ShaderParameters(Vector4 color,RenderPipelineSettings settings)=>new(StringComparer.Ordinal){["color"]=color,["exposure"]=new(settings.Exposure,0,0,0),["contrast"]=new(settings.Contrast,0,0,0),["saturation"]=new(settings.Saturation,0,0,0)};
    private static void ShaderGpuChecks(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,string? warmPath,string output,PipelineReport report)
    {
        if(effects.AuthoredPost is null||warmPath is null)throw new RenderContractException("VERIFY_POST_REQUIRED");
        var warm=PostShaderPackage.Load(warmPath);var settings=new RenderPipelineSettings(32,24,64,48,true,1,.6f,1.2f,1.1f,.8f,true);var input=Input(report.BuildHash);
        using var session=new PipelineDevelopmentSession(paths,settings,effects);var first=session.Capture(input);
        Check("post-package-binding",first.PostShaderHash==effects.AuthoredPost.Manifest.CacheKey&&first.Graph.Passes.Single(p=>p.Id=="tone-color-pass").ShaderSha256==effects.AuthoredPost.Manifest.BinarySha256,"Frame and actual Graph name the cooked shader identity.");
        var conflict=session.TryApply(0,settings,effects,input);Check("post-revision-conflict",!conflict.Applied&&session.Revision==1&&session.Capture(input).ColorRgba.SequenceEqual(first.ColorRgba),"Stale edit cannot change active revision or pixels.");
        var rejected=session.TryApply(1,settings with{RenderWidth=0},effects,input);Check("post-invalid-settings-retained",!rejected.Applied&&session.Revision==1&&session.Capture(input).ColorRgba.SequenceEqual(first.ColorRgba),"Pre-GPU candidate validation retains old view.");
        var badInput=input with{Binding=input.Binding with{StateSha256="bad"}};var failed=session.TryApply(1,settings,effects,badInput);
        Check("post-candidate-failure-retained",!failed.Applied&&session.Revision==1&&failed.CandidateTeardown?.Live==0&&failed.CandidateTeardown.AllocationBytes==0&&session.Capture(input).ColorRgba.SequenceEqual(first.ColorRgba),"Failure after renderer creation reclaims candidate and preserves current frame.");
        var applied=session.TryApply(1,settings,effects with{AuthoredPost=warm},input);Check("post-candidate-apply",applied.Applied&&applied.Revision==2&&applied.Frame!.Binding==input.Binding&&applied.Frame.PostShaderHash==warm.Manifest.CacheKey&&applied.PreviousTeardown?.Live==0&&applied.PreviousTeardown.AllocationBytes==0,"Candidate frame succeeds before revision exchange; old completed renderer retired.");
        Check("post-authored-visual-change",!applied.Frame!.ColorRgba.SequenceEqual(first.ColorRgba),"Different authored program changes GPU image.");
        PngCapture.Write(Path.Combine(output,"authored-warm.png"),applied.Frame.ColorRgba,64,48);
        var restored=session.TryApply(2,settings,effects with{AuthoredPost=null},input);Check("post-conventional-fallback",restored.Applied&&restored.Frame!.PostShaderHash is null&&restored.Frame.ColorRgba.Zip(first.ColorRgba,(a,b)=>Math.Abs(a-b)).Max()<=2,"Conventional shader remains available with channel2 tolerance.");
        if(applied.PreviousTeardown is not null)report.Teardowns.Add(applied.PreviousTeardown);if(failed.CandidateTeardown is not null)report.Teardowns.Add(failed.CandidateTeardown);if(restored.PreviousTeardown is not null)report.Teardowns.Add(restored.PreviousTeardown);
        session.Dispose();Check("post-session-dispose",session.Resources().Live==0&&session.Resources().AllocationBytes==0,"Active session and all candidate renderers retired.");report.Teardowns.Add(session.Resources());
        string folder=Path.GetDirectoryName(effects.AuthoredPost.PackagePath)!;string bad=Path.Combine(output,"corrupt-post");Directory.CreateDirectory(bad);foreach(string name in new[]{"package.json","program.ir.json","post.slang","post.comp.spv","post.comp.spv.reflection.json"})File.Copy(Path.Combine(folder,name),Path.Combine(bad,name));
        byte[] bytes=File.ReadAllBytes(Path.Combine(bad,"post.comp.spv"));bytes[^1]^=1;File.WriteAllBytes(Path.Combine(bad,"post.comp.spv"),bytes);ShaderReject("post-corrupt-product",()=>PostShaderPackage.Load(Path.Combine(bad,"package.json")));
        File.Copy(Path.Combine(folder,"post.comp.spv"),Path.Combine(bad,"post.comp.spv"),true);var wrongCompiler=effects.AuthoredPost.Manifest with{CompilerSha256=new string('0',64)};wrongCompiler=wrongCompiler with{CacheKey=PostShaderPackage.ComputeKey(wrongCompiler)};
        File.WriteAllText(Path.Combine(bad,"package.json"),System.Text.Json.JsonSerializer.Serialize(wrongCompiler,PostPackageJson.Default.PostShaderManifest));ShaderReject("post-wrong-compiler-hash",()=>PostShaderPackage.Load(Path.Combine(bad,"package.json")));
        string reflection=File.ReadAllText(Path.Combine(folder,"post.comp.spv.reflection.json"));ShaderReject("post-wrong-threads",()=>PostShaderPackage.ValidateReflection(reflection.Replace("8, 8, 1","4, 8, 1",StringComparison.Ordinal).Replace("8,8,1","4,8,1",StringComparison.Ordinal)));
        ShaderReject("post-wrong-offset",()=>PostShaderPackage.ValidateReflection(reflection.Replace("\"offset\": 60","\"offset\": 56",StringComparison.Ordinal).Replace("\"offset\":60","\"offset\":56",StringComparison.Ordinal)));
    }
}
