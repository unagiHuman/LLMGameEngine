#if SHADER_DEVELOPMENT_WORKER
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;
internal static class BoundMaterialPresentChecks
{
    internal static int Run(string root,string shaders,string output,string worker)
    {
        root=Path.GetFullPath(root);shaders=Path.GetFullPath(shaders);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("SHADER_DEV_OUTPUT_EXISTS");Directory.CreateDirectory(output);
        const string source="""
            using Engine.Rendering;
            using Engine.Rendering.Live;
            using Engine.Rendering.Vulkan;
            public sealed class BoundModule : IShaderDevelopmentModule
            {
                public BoundModule(string identity) { }
                public ShaderProgram BuildShader()
                {
                    var shader=new RenderShaderBuilder(RenderShaderKind.Material);
                    var surface=shader.MaterialSurface();
                    var sample=shader.Graph.Sample(shader.Graph.Texture2D("image"),shader.Graph.Input<ShaderFloat2>("uv"),shader.Graph.Constant(0f));
                    var emission=shader.Graph.Scale(shader.Graph.Rgb(sample),shader.Graph.Constant(.1f));
                    return shader.Graph.BuildSurface("shaderDevBound",surface with{Emission=emission});
                }
            }
            """;
        string file=Path.Combine(output,"BoundModule.cs");File.WriteAllText(file,source);
        using var service=new ShaderDevelopmentReload(file,"BoundModule",root,Path.Combine(output,"cook"),Path.Combine(output,"cache"),ShaderDevelopmentKind.Material,worker);
        service.Ready.GetAwaiter().GetResult();var first=service.RequestAsync(file).GetAwaiter().GetResult();
        if(!first.Prepared||first.Material is null)throw new InvalidOperationException("initial bound shader: "+first.Code);
        using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"standard-cook"));
        var fallback=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(),MaterialShaderAuthoring.Vertex()).Package;
        var library=new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>{{"sampled",first.Material}});
        string S(string name)=>Path.Combine(shaders,name);
        var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("hdr.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json")){MaterialPackage=fallback,MaterialPrograms=library};
        var target=new RenderTargetCompositionBuilder();target.Forward("geometry","scene","camera");
        var plan=target.Compile(target.Colors.SceneColor,RenderTargetProfile.WindowsLight,
            new RenderDeviceCapabilities("declared probe","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false),
            [new RenderRequirement("geometry",true,["forward-v1"])]);
        var settings=new RenderPipelineSettings(1920,1080,1920,1080);var effects=new RenderPipelineShaderPaths(S("effects.comp.spv")){ColorPipeline=plan};
        var scene=new RenderSceneBuilder();const string hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        scene.AddMesh(new("mesh",[new(new(-.5f,-.5f,0),Vector3.UnitZ,Vector2.Zero),new(new(.5f,-.5f,0),Vector3.UnitZ,Vector2.UnitX),new(new(0,.5f,0),Vector3.UnitZ,Vector2.UnitY)],[0,1,2],hash,"ShaderDev.Mesh"));
        scene.AddOpaqueMaterial("material",Vector4.One);var texture=new Texture2DAsset(1,1,[180,80,30,255],TextureColorSpace.Srgb,TextureFilter.Linear,TextureAddress.Repeat,false);
        scene.BindMaterialProgram("material",new("sampled",textures:new Dictionary<string,Texture2DAsset>{{"image",texture}}));
        scene.AddCamera("camera",ForwardCamera.Patch);scene.AddInstance("one","mesh","material",Matrix4x4.Identity,1u);
        string stateHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{}")));var frame=scene.BuildFrame(new("shader-dev",hash,"{}",stateHash,hash,0,1,1),"camera");
        using var window=new ShowcaseWindow();using var renderer=ForwardRenderer.CreatePipeline(paths,settings,effects,gpuPresentation:true);using var presenter=renderer.CreateWindowPresenter(window.Image);
        void Present(){ShowcaseWindow.Pump();presenter.Present(frame,"scene");}
        Present();var beforeImage=renderer.CaptureComposition(frame,"scene").ColorRgba;var before=renderer.InspectMaterialPrograms().Single();
        File.WriteAllText(file,source.Replace(".1f",".2f",StringComparison.Ordinal));var request=service.RequestAsync(file);int oldPresents=0;
        while(!request.IsCompleted){Present();oldPresents++;}var next=request.GetAwaiter().GetResult();
        if(!next.Prepared||next.Material is null)throw new InvalidOperationException("changed bound shader: "+next.Code);
        var pending=renderer.BeginBackgroundBoundMaterialShader("sampled",next.Material,paths,settings,effects,frame,S("finite-validation.comp.spv"));
        while(!pending.Ready.IsCompleted){Present();oldPresents++;}
        library=renderer.FinishBackgroundBoundMaterialShader(pending);paths=paths with{MaterialPrograms=library};Present();
        var afterImage=renderer.CaptureComposition(frame,"scene").ColorRgba;var after=renderer.InspectMaterialPrograms().Single();
        static string Describe(MaterialProgramObservation observation)=>$"pool={observation.DescriptorPool}\nset={observation.DescriptorSet}\nuniform={observation.UniformBuffer}\nbinding={observation.BindingSha256}\npipeline={observation.Pipeline}\n"+
            string.Join('\n',observation.Textures.Select(t=>$"texture={t.Name} image={t.Image} view={t.ImageView} hash={t.ContentSha256}"));
        File.WriteAllText(Path.Combine(output,"bindings-before.txt"),Describe(before));
        File.WriteAllText(Path.Combine(output,"bindings-after.txt"),Describe(after));
        bool retained=before.DescriptorPool==after.DescriptorPool&&before.DescriptorSet==after.DescriptorSet&&before.UniformBuffer==after.UniformBuffer
            &&before.BindingSha256==after.BindingSha256&&before.Textures.Length==after.Textures.Length
            &&before.Textures.Zip(after.Textures).All(p=>p.First.Image==p.Second.Image&&p.First.ImageView==p.Second.ImageView&&p.First.ContentSha256==p.Second.ContentSha256);
        var normal=cooker.CookMaterial(next.Material.Fragment,next.Material.Vertex).Package;
        var normalLibrary=new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>{{"sampled",normal}});
        byte[] normalImage;using(var cold=ForwardRenderer.CreatePipeline(paths with{MaterialPrograms=normalLibrary},settings,effects,gpuPresentation:true))
        {normalImage=cold.CaptureComposition(frame,"scene").ColorRgba;cold.Dispose();var resources=cold.Resources();if(resources.Live!=0||resources.AllocationBytes!=0||resources.Poisoned)throw new InvalidOperationException("bound cold teardown");}
        bool equal=afterImage.AsSpan().SequenceEqual(normalImage),changed=!beforeImage.AsSpan().SequenceEqual(afterImage);
        string invalid=source.Replace("shader.Graph.Scale(shader.Graph.Rgb(sample),shader.Graph.Constant(.1f))",
            "shader.Graph.Constant(new System.Numerics.Vector3(-.1f,0,0),ShaderSemantic.LinearColor)",StringComparison.Ordinal);
        File.WriteAllText(file,invalid);var badRequest=service.RequestAsync(file);while(!badRequest.IsCompleted)Present();var bad=badRequest.GetAwaiter().GetResult();
        if(!bad.Prepared||bad.Material is null)throw new InvalidOperationException("invalid bound shader: "+bad.Code);
        string? rejection=null;
        try
        {
            var rejected=renderer.BeginBackgroundBoundMaterialShader("sampled",bad.Material,paths,settings,effects,frame,S("finite-validation.comp.spv"));
            while(!rejected.Ready.IsCompleted)Present();renderer.FinishBackgroundBoundMaterialShader(rejected);
        }
        catch(RenderContractException error){rejection=error.Code;}
        bool preserved=afterImage.AsSpan().SequenceEqual(renderer.CaptureComposition(frame,"scene").ColorRgba);
        File.WriteAllText(file,source.Replace("Texture2D(\"image\")","Texture2D(\"other\")",StringComparison.Ordinal));
        var shapeRequest=service.RequestAsync(file);while(!shapeRequest.IsCompleted)Present();var shape=shapeRequest.GetAwaiter().GetResult();
        if(!shape.Prepared||shape.Material is null)throw new InvalidOperationException("changed binding preparation: "+shape.Code);
        string? shapeRejection=null;
        try{renderer.BeginBackgroundBoundMaterialShader("sampled",shape.Material,paths,settings,effects,frame,S("finite-validation.comp.spv"));}
        catch(RenderContractException error){shapeRejection=error.Code;}
        bool shapePreserved=afterImage.AsSpan().SequenceEqual(renderer.CaptureComposition(frame,"scene").ColorRgba);
        var stale=renderer.BeginBackgroundBoundMaterialShader("sampled",first.Material,paths,settings,effects,frame,S("finite-validation.comp.spv"));
        while(!stale.Ready.IsCompleted)Present();
        scene.AddOpaqueMaterial("second",Vector4.One);scene.BindMaterialProgram("second",new("sampled",textures:new Dictionary<string,Texture2DAsset>{{"image",texture}}));
        scene.AddInstance("two","mesh","second",Matrix4x4.CreateTranslation(.35f,0,0),2u);
        var changedFrame=scene.BuildFrame(new("shader-dev",hash,"{}",stateHash,hash,0,1,1),"camera");presenter.Present(changedFrame,"scene");
        string? targetRejection=null;try{renderer.FinishBackgroundBoundMaterialShader(stale);}catch(RenderContractException error){targetRejection=error.Code;}
        Present();bool targetPreserved=afterImage.AsSpan().SequenceEqual(renderer.CaptureComposition(frame,"scene").ColorRgba);
        presenter.Dispose();renderer.Dispose();var final=renderer.Resources();
        File.WriteAllText(Path.Combine(output,"result.txt"),$"oldPresents={oldPresents}\nchanged={changed}\nnormalEqual={equal}\nrgbaSha256={Convert.ToHexStringLower(SHA256.HashData(afterImage))}\nresourcesRetained={retained}\nrejection={rejection}\nimagePreserved={preserved}\nshapeRejection={shapeRejection}\nshapePreserved={shapePreserved}\ntargetRejection={targetRejection}\ntargetPreserved={targetPreserved}\nlive={final.Live}\nallocationBytes={final.AllocationBytes}\npoisoned={final.Poisoned}\n");
        if(!changed||!equal||!retained||rejection is not("MATERIAL_NONFINITE_RESULT" or "PIPELINE_NONFINITE_RESULT: resource=extracted")
            ||!preserved||shapeRejection!="SHADER_DEV_MATERIAL_CONTRACT_CHANGED"||!shapePreserved
            ||targetRejection!="SHADER_DEV_MATERIAL_TARGET_CHANGED"||!targetPreserved
            ||final.Live!=0||final.AllocationBytes!=0||final.Poisoned)throw new InvalidOperationException("BOUND_MATERIAL_CHECK_FAILED");
        return 0;
    }
}
#endif
