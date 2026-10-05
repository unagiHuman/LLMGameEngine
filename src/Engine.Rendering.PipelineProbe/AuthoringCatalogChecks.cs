using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void AuthoringCatalogCpuChecks()
    {
        string json=ShaderCommands.AuthoringCatalogJson();using var all=JsonDocument.Parse(json);var root=all.RootElement;
        var entries=root.GetProperty("entries").EnumerateArray().ToArray();
        Check("catalog-version-bounded",root.GetProperty("schemaVersion").GetInt32()==1&&root.GetProperty("apiVersion").GetString()==RenderingAuthoringCatalog.ApiVersion&&Encoding.UTF8.GetByteCount(json)<32768,
            "The small contract registry is versioned and bounded; UTF8 bytes="+Encoding.UTF8.GetByteCount(json));
        Check("catalog-stable-unique-ids",entries.Select(e=>e.GetProperty("id").GetString()).Distinct(StringComparer.Ordinal).Count()==entries.Length&&entries.All(e=>e.GetProperty("documentation").GetArrayLength()>0&&e.GetProperty("exampleCode").GetString() is {Length:>0}),
            "Every registered contract has a stable unique ID, an example scope and local reference.");
        using var selected=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson("pipeline.numeric-buffer"));
        Check("catalog-local-context",selected.RootElement.GetProperty("entryCount").GetInt32()==1&&selected.RootElement.GetProperty("entries")[0].GetProperty("id").GetString()=="pipeline.numeric-buffer"&&Encoding.UTF8.GetByteCount(selected.RootElement.GetRawText())<8192,
            "A caller obtains one relevant contract rather than the entire API description.");
        using var selectedImage=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson("resource.image"));
        var imageContract=RenderingAuthoringCatalog.Get("resource.image");
        Check("catalog-image-resource-registration",selectedImage.RootElement.GetProperty("entryCount").GetInt32()==1&&Encoding.UTF8.GetByteCount(selectedImage.RootElement.GetRawText())<8192&&
            imageContract.PublicApi.Contains("ColorPipelineBuilder.Image")&&imageContract.PublicApi.Contains("ForwardRenderer.ReadPipelineImage")&&imageContract.RequiredCapabilities.Contains("sampled-image-v1")&&
            imageContract.Limits.Single(l=>l.Name=="images").Value==8&&imageContract.Limits.Single(l=>l.Name=="extended-passes").Value==24&&RenderingAuthoringCatalog.ColorPlanSchemaVersion==13,
            "The new Image producer, retained readback, Device capability and explicit capacity limits are available as bounded local context.");
        var buffer=RenderingAuthoringCatalog.Get("pipeline.numeric-buffer");var material=RenderingAuthoringCatalog.Get("material.program-binding");
        Check("catalog-buffer-material-boundary",buffer.ResourceKinds.Contains("storageBuffer")&&buffer.Stages.Contains("Compute")&&!material.ResourceKinds.Contains("storageBuffer")&&material.Unsupported.Any(s=>s.Contains("storageBuffer",StringComparison.Ordinal)),
            "Numerical Buffer reads are advertised for Color/Compute; Material Buffer binding is explicitly unsupported.");
        Check("catalog-material-stage",material.Stages.SequenceEqual(new[]{"Fragment"}),"User Material Uniform/Texture bindings are Fragment Surface inputs; Vertex uses the existing fixed position contract.");
        var shadowContract=RenderingAuthoringCatalog.Get("material.directional-shadow");
        Check("catalog-directional-shadow-registration",RenderingAuthoringCatalog.ApiVersion=="render-authoring-v17"&&entries.Length==21&&
            shadowContract.ResourceKinds.SequenceEqual(new[]{RenderShadowSampling.Kind,RenderShadowSampling.CascadeKind})&&shadowContract.Stages.Contains("G-buffer Lighting Compute")&&
            shadowContract.RequiredCapabilities.Contains(RenderShadowSampling.CascadeCapability)&&shadowContract.PublicApi.Contains("RenderAuthoringComposer.DirectionalShadow/DirectionalCascades")&&
            shadowContract.PublicApi.Contains("ShaderGraphBuilder.ShadowVisibility")&&shadowContract.PublicApi.Contains("ColorSampleBinding.Shadow")&&shadowContract.Stages.Contains("Color")&&shadowContract.Stages.Contains("Compute")&&shadowContract.Unsupported.Contains("MATERIAL_SHADOW_LIGHT")&&
            shadowContract.Limits.Single(l=>l.Name=="cascades").Value==RenderDirectionalShadow.MaximumCascades&&
            shadowContract.Limits.Single(l=>l.Name=="maximumSize").Value==RenderDirectionalShadow.MaximumSize&&
            shadowContract.Limits.Single(l=>l.Name=="cascadeParameters").Value==RenderDirectionalShadow.CascadeParameterBytes,
            "The registered named producer, Fragment visibility, actual bounds and repair Codes match the public Directional Shadow contract.");
        using var selectedShadow=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson("material.directional-shadow"));
        Check("catalog-shadow-local-context",selectedShadow.RootElement.GetProperty("entryCount").GetInt32()==1&&Encoding.UTF8.GetByteCount(selectedShadow.RootElement.GetRawText())<8192,
            "Named Shadow creation and repair can be requested as bounded local context.");
        var fogContract=RenderingAuthoringCatalog.Get("volume.fog");var probeContract=RenderingAuthoringCatalog.Get("material.specular-probe");
        Check("catalog-fog-probe-registration",fogContract.PublicApi.Contains("VolumeFogAuthoring.Build")&&
            fogContract.ResourceKinds.Contains("storageBuffer")&&fogContract.Limits.Single(l=>l.Name=="steps").Value==VolumeFogShader.MaximumSteps&&
            probeContract.PublicApi.Contains("MaterialSpecularProbe.Radiance")&&probeContract.Stages.Contains("G-buffer Lighting Compute")&&
            probeContract.Limits.Single(l=>l.Name=="combinedTextures").Value==MaterialProgramBinding.MaximumTextures,
            "Fog numerical output and Forward/Deferred specular composition expose the actual public API and resource limits.");
        Check("catalog-each-entry-bounded",entries.All(e=>Encoding.UTF8.GetByteCount(ShaderCommands.AuthoringCatalogJson(e.GetProperty("id").GetString()!))<8192),
            "Every new and existing contract can be acquired independently within the local context budget.");
        Check("catalog-new-authoring-registration",RenderingAuthoringCatalog.Get("scene.change").PublicApi.Contains("RenderSceneBuilder.TryEdit")&&RenderingAuthoringCatalog.Get("shader.intent").PublicApi.Contains("RenderShaderBuilder.MaterialSurface")&&
            RenderingAuthoringCatalog.Get("development.cook").Limits.Single(l=>l.Name=="cacheEntries").Value==ShaderDevelopmentCooker.MaximumEntries&&
            RenderingAuthoringCatalog.Get("development.cook").Limits.Single(l=>l.Name=="cacheBytes").Value==ShaderDevelopmentCooker.MaximumCacheBytes&&
            RenderingAuthoringCatalog.Get("development.authoring-job").PublicApi.Contains("RenderAuthoringJob.SaveCurrent"),
            "Natural edits, owned Shader intent, real development Cook bounds and accepted-state save are discoverable through registered contracts.");
        var copy=RenderingAuthoringCatalog.Entries;copy[0].PublicApi[0]="mutated";copy[0].Limits[0]=new("mutated",0,"unknown");
        Check("catalog-owned-array-isolation",RenderingAuthoringCatalog.Get("scene.forward").PublicApi[0]!="mutated"&&RenderingAuthoringCatalog.Get("scene.forward").Limits[0].Name!="mutated",
            "Public registry metadata cannot modify private registered contracts.");
        Reject("catalog-unknown-id",()=>RenderingAuthoringCatalog.Get("missing"));Reject("catalog-unknown-layer",()=>RenderingAuthoringCatalog.Write(layer:"missing"));Reject("catalog-filter-conflict",()=>RenderingAuthoringCatalog.Write("pipeline.color","authoring"));
        var targets=root.GetProperty("targetStates").EnumerateArray().ToArray();
        Check("catalog-target-source-consistency",targets.Length==RenderTargetCatalog.All.Length&&targets.All(target=>
        {
            var actual=RenderTargetCatalog.Get(target.GetProperty("target").GetString()!);
            return target.GetProperty("compilerImplemented").GetBoolean()==actual.CompilerImplemented&&target.GetProperty("runtimeImplemented").GetBoolean()==actual.RuntimeImplemented&&target.GetProperty("verificationStatus").GetString()==actual.VerificationStatus;
        }),"Target routes come from RenderTargetCatalog; offline compilation, runtime implementation and device certification are separate.");
        Check("catalog-does-not-query-device",!root.GetProperty("deviceQueried").GetBoolean()&&root.GetProperty("gpuStatus").GetString()=="unverified-by-catalog",
            "Reading the catalog cannot certify a GPU or turn caller declarations into queried device facts.");
        using var capabilities=JsonDocument.Parse(ShaderCommands.CapabilitiesJson());var caps=capabilities.RootElement;
        Check("capabilities-preserve-and-correct-scope",caps.GetProperty("schemaVersion").GetInt32()==1&&caps.GetProperty("materialProgramLimit").GetInt32()==MaterialProgramLibrary.MaximumPrograms&&caps.GetProperty("colorPlanSchemaVersion").GetInt32()==RenderingAuthoringCatalog.ColorPlanSchemaVersion&&
            caps.GetProperty("colorPlanScope").GetString()!.Contains("schema5",StringComparison.Ordinal)&&!caps.GetProperty("colorPlanScope").GetString()!.Contains("general Buffer/Image",StringComparison.Ordinal),
            "Legacy fields remain while ColorPlan exploration now describes owned schema5 numerical Compute/Copy resources.");
        var graph=new ShaderGraphBuilder();var color=graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);var gain=graph.Uniform<ShaderFloat>("gain");var program=graph.Build("grade",graph.Scale(color,gain));
        Check("catalog-color-example-real-generation",ColorShaderAuthoring.Generate(program).Success,"The registry's typed Color example uses the actual supported C# graph contract.");
        var numeric=new ShaderGraphBuilder();var compute=numeric.Build("constantData",numeric.Constant(new Vector4(1,2,3,4)));
        Check("catalog-compute-stage-real-generation",ComputeShaderAuthoring.Generate(compute).Success,"Float4/None numerical Compute is validated by its actual authoring ABI.");
        var intent=new RenderShaderBuilder(RenderShaderKind.Color);var intentColor=intent.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);var intentGain=intent.Uniform("gain",1f);
        var definition=intent.Build("grade",intent.Graph.Scale(intentColor,intentGain.Expression));var changed=definition.WithParameter(intentGain,.8f);
        Check("catalog-intent-example-unchanged-ir",changed.Program.IrSha256==definition.Program.IrSha256&&changed.Uniforms["gain"][0]==.8f&&definition.Uniforms["gain"][0]==1f&&ColorShaderAuthoring.Generate(changed.Program).Success,
            "The registered C# intent example changes owned values while retaining validated IR and the original definition.");
        var materialIntent=new RenderShaderBuilder(RenderShaderKind.Material);var emissionGain=materialIntent.Uniform("emissionGain",.2f);var surface=materialIntent.MaterialSurface();
        var glowing=materialIntent.BuildSurface("glowing",surface with{Emission=materialIntent.Graph.Scale(materialIntent.Graph.Rgb(surface.BaseColor),emissionGain.Expression)});
        Check("catalog-material-intent-example-real-binding",glowing.MaterialBinding("glowing").Uniforms["emissionGain"][0]==.2f&&MaterialShaderAuthoring.UserUniforms(glowing.Program).Length==1,
            "The Surface helper supplies fixed Scene inputs and generates matching custom Parameter binding through the existing Material ABI.");
        var catalogSun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.One,2f,castShadow:true);
        var catalogShadow=new RenderDirectionalShadow("sunmap","world",catalogSun,Matrix4x4.CreateScale(1,1,-1),64);
        var shadowIntent=new RenderShaderBuilder(RenderShaderKind.Material);shadowIntent.SetLighting(new RenderLighting([catalogSun]));
        var shadowMap=shadowIntent.Shadow("sunShadow",catalogShadow);var shadowSurface=shadowIntent.MaterialSurface();
        var shadowDefinition=shadowIntent.BuildSurface("catalogShadow",MaterialLighting.Lit(shadowIntent.Graph,shadowSurface,shadowMap));
        var shadowBinding=shadowDefinition.MaterialBinding("catalog_shadow");MaterialShaderAuthoring.ValidateBinding(shadowDefinition.Program,shadowBinding);
        Check("catalog-shadow-example-real-binding",ReferenceEquals(shadowBinding.Shadows["sunShadow"],catalogShadow)&&
            RenderShadowSampling.RequiresShadow(shadowDefinition.Program)&&MaterialShaderAuthoring.AbiFor(shadowDefinition.Program)==MaterialShaderAuthoring.ShadowSurfaceBindingAbi&&
            ShaderCompiler.Generate(shadowDefinition.Program,bindingAbi:MaterialShaderAuthoring.ShadowSurfaceBindingAbi).Success&&
            RenderDirectionalShadow.ParseJson(catalogShadow.ToJson()).ContentSha256==catalogShadow.ContentSha256,
            "The documented Material builder creates matching Light/Map inputs and a valid shadow ABI; owned declaration JSON preserves identity.");
        SurfaceReject("catalog-shadow-missing-map-diagnostic",()=>MaterialShaderAuthoring.ValidateBinding(shadowDefinition.Program,
            new MaterialProgramBinding("catalog_shadow",lighting:new RenderLighting([catalogSun]))),"MATERIAL_SHADOW_BINDING");
        var exampleScene=new RenderSceneBuilder();var exampleGeometry=exampleScene.CreateGeometry(ForwardGeometry.Quad("catalog-quad"));var exampleMaterial=exampleScene.CreateOpaqueMaterial("stone",new(.5f,.5f,.5f,1));
        var exampleInstance=exampleScene.CreateInstance("object",exampleGeometry,exampleMaterial,Matrix4x4.Identity,1);
        long sceneRevision=exampleScene.Revision;var edited=exampleScene.TryEdit(sceneRevision,edit=>{edit.SetMaterialColor(exampleMaterial,new(.8f,.5f,.2f,1));edit.SetTransform(exampleInstance,Matrix4x4.CreateTranslation(2,0,0));});
        Check("catalog-scene-edit-example-real-transaction",edited.Applied&&edited.Revision==sceneRevision+1&&edited.Change is{Impact:RenderSceneChangeImpact.Values,RequiresShaderCook:false}&&exampleScene.InspectAuthoring().Elements.Count(e=>e.Kind==RenderSceneElementKind.Instance)==1,
            "The registered typed Scene edit example is one accepted CPU transaction; its Revision is separate from GPU rendering.");
        var source=new ShaderSourceSpan("game/Effects.cs",42,7,"Grade");var original=new ShaderDiagnostic("SHADER_COLOR_SPACE","error","Expected linear color.",3,source,"LinearColor","None","Annotate the producer.");
        string[] path=["resource:scene", "pass:grade", "node:3"];
        var diagnostic=RenderingAuthoringDiagnostics.FromException(new ShaderBuildException(original),"pass:grade",9,"windows",path);path[0]="mutated";
        Check("diagnostic-shader-preservation",diagnostic.Code==original.Code&&diagnostic.NodeId==3&&diagnostic.Source==source&&diagnostic.Expected==original.Expected&&diagnostic.Actual==original.Actual&&diagnostic.Hint==original.Hint&&diagnostic.Revision==9&&diagnostic.ConnectionPath[0]=="resource:scene",
            "Existing Shader repair fields and supplied connection/revision context survive conversion with isolated arrays.");
        var unknown=RenderingAuthoringDiagnostics.FromException(new RenderContractException("SCENE_BUILDER_MATERIAL_MISSING"));using var failure=JsonDocument.Parse(RenderingAuthoringDiagnostics.Write(unknown));
        Check("diagnostic-no-invented-context",unknown.Code=="SCENE_BUILDER_MATERIAL_MISSING"&&failure.RootElement.GetProperty("source").ValueKind==JsonValueKind.Null&&failure.RootElement.GetProperty("expected").ValueKind==JsonValueKind.Null&&failure.RootElement.GetProperty("revision").ValueKind==JsonValueKind.Null&&unknown.ConnectionPath.Length==0,
            "A Code-only failure keeps unknown source/expected/revision null instead of inventing context.");
        var bounded=RenderingAuthoringDiagnostics.Create("TEST",new string('x',6000),hint:new string('h',6000),connectionPath:Enumerable.Range(0,40).Select(i=>new string('p',2000)));
        Check("diagnostic-bounded-repair-context",bounded.Message.Length==4096&&bounded.Hint!.Length==4096&&bounded.ConnectionPath.Length==RenderingAuthoringDiagnostics.MaximumPathEntries&&bounded.ConnectionPath.All(p=>p.Length==1024),
            "Context/prose are bounded separately while existing machine Code remains unchanged.");
    }
}
