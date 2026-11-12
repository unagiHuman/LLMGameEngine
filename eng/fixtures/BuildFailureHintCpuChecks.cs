using System.Reflection;
using System.Text.Json;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// CPU-only: no compiler subprocess, shader Cook or GPU is opened.
internal static class BuildFailureHintCpuChecks
{
    static ShaderNativeFunction Native(string expression) => new("probe", ShaderValueType.Float4, ShaderSemantic.None,
        [new("p",ShaderValueType.Float4)], expression, [ShaderStage.Compute,ShaderStage.Fragment], ["float32"]);
    static string NativeFailure(string expression)
    {
        try { new ShaderGraphBuilder().RegisterNative(Native(expression)); throw new Exception("expected native rejection"); }
        catch (ShaderBuildException error) { return string.Join(" | ",error.Diagnostic.Code,error.Diagnostic.Message,error.Diagnostic.Expected,error.Diagnostic.Actual,error.Diagnostic.Hint); }
    }
    static void Check(bool ok,string text) { if (!ok) throw new InvalidOperationException(text); }
    static RenderAuthoringPlan LayerPlan()
    {
        static ShaderProgram Lighting(string name){var g=new ShaderGraphBuilder();var pixel=g.CurrentPixel(g.GBufferSurface());var color=g.Scale(g.Add(g.Rgb(pixel.Surface.BaseColor),pixel.Surface.Emission),g.Uniform<ShaderFloat>("gain"));return g.Build(name,g.Compose(color,g.Constant(1f)));}
        var b=new RenderAuthoringBuilder();var surface=b.GBuffer("primary",RenderGBufferLayout.StandardHalfWithSurfaceUv);
        var g=new ShaderGraphBuilder();b.MaterialProgram("material",g.BuildSurface("surface",new(g.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),g.Constant(.25f),g.Constant(.01f),g.Scale(g.Uniform<ShaderFloat3>("tint",ShaderSemantic.LinearColor),g.Uniform<ShaderFloat>("gain")),g.Constant(new Vector3(0,2,2),ShaderSemantic.WorldNormal))));
        var primary=b.GBufferLighting("lighting",surface,Lighting("primaryLighting"),new Dictionary<string,float[]>{{"gain",[1]}});
        var layer=b.Layer("selected",surface,RenderAuthoringSceneSelection.Exclude(1),Lighting("layerLighting"),new Dictionary<string,float[]>{{"gain",[.6f]}});
        var history=b.History("history");b.StoreHistory(history,layer.Color);
        var color=b.CompositeOver("compose",primary,RenderAuthoringSample.Depth(),layer.Color,RenderAuthoringSample.Depth(layer),.35f);
        return b.Build(b.Fxaa("fxaa",b.ToneMap("tone",color)));
    }
    public static int Main(string[] args)
    {
        string sdk=Path.GetFullPath(args[0]), root=Path.GetFullPath(args[1]); bool changed=args[2]=="candidate";
        Directory.CreateDirectory(root);
        var longNative=NativeFailure("p"+new string(' ',7162));
        var badSymbol=NativeFailure("p + unknown_symbol");
        Check(longNative.Contains("SHADER_NATIVE_DECLARATION")&&longNative.Contains("7163")&&longNative.Contains("4096"),"native length diagnostic");
        Check(badSymbol.Contains("SHADER_NATIVE_EXPRESSION"),"native expression diagnostic");
        if(changed) Check(longNative.Contains("ShaderAuthoringInspection.InspectNative")&&badSymbol.Contains("ShaderExpressionCompiler"),"native hints");
        new ShaderGraphBuilder().RegisterNative(Native("p"));

        var scene=new RenderSceneBuilder();for(int i=0;i<128;i++) scene.AddCamera("c"+i,ForwardCamera.Game);
        string sceneFailure;try { scene.AddCamera("overflow",ForwardCamera.Game); throw new Exception("expected scene rejection"); }
        catch(RenderContractException error){Check(error.Code=="SCENE_BUILDER_CAPACITY","scene code");sceneFailure=error.Message;}
        if(changed)Check(sceneFailure.Contains("128")&&sceneFailure.Contains("reuse")&&sceneFailure.Contains("AddInstance")
            &&sceneFailure.Contains("RenderSceneBuilder(new RenderBudgetPolicy(")&&sceneFailure.Contains("DeviceBudget"),"scene hint");
        scene.RemoveCamera("c0");scene.AddCamera("replacement",ForwardCamera.Game);

        var shader=MaterialShaderAuthoring.SurfaceFragment();
        var fields=new Dictionary<string,RenderMaterialFieldBinding>{{"extra",new("field",1,1)}};
        var invalid=new MaterialProgramBinding("probe",null,null,null,null,null,fields);
        string materialFailure;try { MaterialShaderAuthoring.ValidateBinding(shader,invalid);throw new Exception("expected material rejection"); }
        catch(RenderContractException error){Check(error.Code=="MATERIAL_FIELD_BINDING","material code: "+error.Code);materialFailure=error.Message;var diagnostic=RenderingAuthoringDiagnostics.FromException(error,"pass:user-terrain",target:"windows");Check(diagnostic.Code==error.Code&&diagnostic.Message==error.Message,"authoring diagnostic retains the original failure and message");}
        if(changed)Check(materialFailure.Contains("extra")&&materialFailure.Contains("FieldResources"),"material hint");
        MaterialShaderAuthoring.ValidateBinding(shader,new MaterialProgramBinding("probe"));

        var layerPlan=LayerPlan();var targetFailure=RenderTargetSupport.Check(layerPlan,"windows").Diagnostics.Single(d=>d.Code=="TARGET_COMMON_LAYER_BACKEND_UNIMPLEMENTED");
        Check(targetFailure.Hint is not null&&targetFailure.Hint.Contains("Windows Deferred"),"existing target guidance");
        Check(RenderTargetSupport.Check(layerPlan,"webgpu").Diagnostics.All(d=>d.Code!="TARGET_COMMON_LAYER_BACKEND_UNIMPLEMENTED"),"an explicitly selected implemented Layer target does not take the rejected route");

        string outputExists;string occupied=Path.Combine(root,"occupied");Directory.CreateDirectory(occupied);
        try { using var failed=new ShaderDevelopmentCooker(sdk,occupied);throw new Exception("expected output rejection"); }
        catch(RenderContractException error){Check(error.Code=="SHADER_OUTPUT_EXISTS","output code");outputExists=error.Message;}
        using(var valid=new ShaderDevelopmentCooker(sdk,Path.Combine(root,"new-output"))) { }

        var publish=typeof(ShaderDevelopmentCooker).GetMethod("PublishPersistent",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var oversized=new Dictionary<string,byte[]>{{"post.comp.spv",new byte[1177884]}};
        var previous=Console.Error;using var captured=new StringWriter();Console.SetError(captured);
        string? stored;int failures;
        try {
            var compatibility=ShaderCookCacheBudget.Compatibility;
            Check(compatibility.FileBytes==1048576&&compatibility.EntryBytes==(32L<<20)&&compatibility.MemoryBytes==(64L<<20)&&compatibility.PersistentBytes==(256L<<20),"compatibility cache limits");
            var selected=new ShaderCookCacheBudget(2*1024*1024,compatibility.EntryBytes,compatibility.MemoryBytes,compatibility.PersistentBytes,compatibility.MemoryEntries,compatibility.PersistentEntries);
            var fits=new Dictionary<string,byte[]>(oversized){{"package.json",[123,125]}};
            using(var explicitCooker=new ShaderDevelopmentCooker(sdk,Path.Combine(root,"explicit-owner"),Path.Combine(root,"explicit-cache"),ShaderCookReflectionEncoding.CompilerJson,selected))
            { publish.Invoke(explicitCooker,["post",new string('d',64),fits]);Check(explicitCooker.PersistentCacheWrites==1,"explicit accepted budget publishes"); }
            Check(captured.ToString().Length==0,"successful cache publication is silent");
            using var cooker=new ShaderDevelopmentCooker(sdk,Path.Combine(root,"owner1"),Path.Combine(root,"cache1"));
            publish.Invoke(cooker,["post",new string('a',64),oversized]);publish.Invoke(cooker,["post",new string('b',64),oversized]);
            stored=cooker.PersistentCacheLastOversizeDiagnostic;failures=cooker.PersistentCacheOversizeWrites;
            using var second=new ShaderDevelopmentCooker(sdk,Path.Combine(root,"owner2"),Path.Combine(root,"cache2"));
            publish.Invoke(second,["post",new string('c',64),oversized]);
        } finally { Console.SetError(previous); }
        string notice=captured.ToString();int count=notice.Split("AUTHORING_PERSISTENT_CACHE_FILE_LIMIT",StringSplitOptions.None).Length-1;
        Check(failures==2&&stored is not null&&stored.Contains("1177884")&&stored.Contains("1048576"),"stored cache diagnostics");
        Check(count==(changed?1:0),"one automatic warning per process; baseline silent");
        if(changed)Check(notice.Contains("post.comp.spv")&&notice.Contains("1177884")&&notice.Contains("1048576")&&notice.Contains("invoke-verified-sdk.ps1")&&notice.Contains("-ShaderCacheFileBytes"),"actionable cache notice");
        using var jsonBytes=new MemoryStream();using(var json=new Utf8JsonWriter(jsonBytes)){
            json.WriteStartObject();json.WriteString("status","passed");json.WriteString("scope","CPU only");json.WriteString("longNative",longNative);json.WriteString("badSymbol",badSymbol);json.WriteString("sceneFailure",sceneFailure);json.WriteString("materialFailure",materialFailure);json.WriteString("targetFailure",targetFailure.Code+": "+targetFailure.Message+" "+targetFailure.Hint);json.WriteString("outputExists",outputExists);json.WriteString("cacheNotice",notice);json.WriteNumber("noticeCount",count);json.WriteString("stored",stored);json.WriteNumber("failures",failures);json.WriteEndObject();
        }Console.WriteLine(System.Text.Encoding.UTF8.GetString(jsonBytes.ToArray()));
        return 0;
    }
}
