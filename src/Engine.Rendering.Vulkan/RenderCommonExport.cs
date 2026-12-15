using System.Text.Json.Nodes;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record RenderCommonCapture(RenderAuthoringPlan Plan, int AuthorPassCount, int CompilerInvocations,
    IReadOnlyDictionary<string,string> PassIds);
public sealed record RenderDeclarationInitialization(IReadOnlyDictionary<string,string> PassIds,int CompilerInvocations);

public sealed partial class RenderAuthoringComposer
{
#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Build one owned shader declaration without starting a compiler or creating a device.
    /// The caller must still compare the cooked candidate against the running plan's complete bindings.</summary>
    public static ShaderProgram CaptureDevelopmentShader(Func<RenderAuthoringComposer,RenderShaderDefinition> build,RenderBudgetPolicy? budget=null)
    {
        ArgumentNullException.ThrowIfNull(build);
        using var cooker=ShaderDevelopmentCooker.CreateDeclarationCapture();
        var composer=new RenderAuthoringComposer(cooker,default);
        if(budget is not null)composer.Resources.UseDeviceBudget(budget);
        return (build(composer)??throw new RenderContractException("SHADER_DEV_PROGRAM_REQUIRED")).Program;
    }
#endif
    /// <summary>Initialize only original game declaration handles for later pure Parameters calls.
    /// The SDK publication already owns the complete checked common Plan; it is not serialized again at runtime.</summary>
    public static RenderDeclarationInitialization InitializeDeclarations(Func<RenderAuthoringComposer,RenderColor> compose,ShaderProgram? defaultSurface=null)
    {
        ArgumentNullException.ThrowIfNull(compose);using var cooker=ShaderDevelopmentCooker.CreateDeclarationCapture();
        var composer=new RenderAuthoringComposer(cooker,default,defaultSurface);var output=compose(composer);
        var plan=composer.Resources.BuildLinear(output);
        return new(plan.Passes.ToDictionary(p=>p.Id,p=>p.Id.StartsWith("user-",StringComparison.Ordinal)?p.Id[5..]:p.Id,StringComparer.Ordinal),cooker.CompilerStarts);
    }
    /// <summary>Execute the author's original declarations without Slang, files or device creation.
    /// Internal declaration packages are never GPU products and refuse export/Asset access.</summary>
    public static RenderCommonCapture CaptureCommon(Func<RenderAuthoringComposer,RenderColor> compose,
        RenderTargetProfile profile,ShaderProgram? defaultSurface=null)
    {
        ArgumentNullException.ThrowIfNull(compose);ArgumentNullException.ThrowIfNull(profile);
        if (profile.HdrColor != RenderHdrColorFormat.Rgba32Float)
            throw new RenderContractException("RENDER_HDR_COLOR_FORMAT_UNSUPPORTED", $"{profile.HdrColor} main HDR requires the Windows Vulkan Forward composition.");
        if(profile.Msaa!=RenderMsaaSamples.Disabled)
            throw new RenderContractException("COMMON_EXPORT_MSAA_UNSUPPORTED","Use the Windows Vulkan composition and DevelopmentPipelinePackage for MSAA.");
        using var cooker=ShaderDevelopmentCooker.CreateDeclarationCapture();
        var composer=new RenderAuthoringComposer(cooker,default,defaultSurface);
        var output=compose(composer);
        var source=composer.Resources.BuildLinear(output);
        if(source.UsesGlslPasses)throw new RenderContractException("COMMON_EXPORT_GLSL_PASS_UNSUPPORTED","Use the Windows Vulkan composition and DevelopmentPipelinePackage for GLSL passes.");
        if(source.UsesDataTextures)throw new RenderContractException("COMMON_EXPORT_DATA_TEXTURE_UNSUPPORTED","Use the Windows Vulkan composition and DevelopmentPipelinePackage for CPU data textures.");
        if(source.HasRasterOutputs)throw new RenderContractException("MATERIAL_RASTER_MRT_WEBGPU", "Use the Windows Vulkan composition and DevelopmentPipelinePackage for RasterOutput.");
        if(source.Images.Count!=0)throw new RenderContractException("COMMON_EXPORT_IMAGE_COPY_UNSUPPORTED");
        var builder=new RenderAuthoringBuilder(RenderAuthoringResourceProfile.BoundedComposition);
        builder.StorageBudget(source.StorageBufferBudget);
        var buffers=source.Buffers.ToDictionary(b=>b.Resource,b=>builder.StorageBuffer(b.Id,
            new(b.Extent.Width,b.Extent.Height){RelativeLevel=b.Extent.RelativeLevel},(RenderAuthoringBufferUsage)b.Usage,
            (RenderAuthoringResourceLifetime)b.Lifetime,(RenderAuthoringBufferFormat)b.Format),StringComparer.Ordinal);
        var histories=source.Histories.ToDictionary(h=>h.Resource,h=>h.Space==ShaderSemantic.None
            ?builder.NumericHistory(h.Id,new(h.Extent.Width,h.Extent.Height){RelativeLevel=h.Extent.RelativeLevel},h.Initial)
            :builder.History(h.Id,h.Space,h.Initial),StringComparer.Ordinal);
        foreach(var history in source.Histories)
        {
            builder.HistoryResetScope(histories[history.Resource],(RenderAuthoringHistoryResetScope)history.ResetScope);
            builder.HistoryAppearanceScope(histories[history.Resource],(RenderAuthoringHistoryAppearanceScope)history.AppearanceScope);
        }
        var shadowHandles=composer.shadows.Values.ToDictionary(s=>s.Id,s=>builder.Shadow(s),StringComparer.Ordinal);
        foreach(var program in composer.programs)builder.MaterialProgram(program.Key,program.Value.Fragment,program.Value.Vertex);
        var cubes=new Dictionary<string,RenderAuthoringCube>(StringComparer.Ordinal);
        var textures=new Dictionary<string,RenderAuthoringTexture>(StringComparer.Ordinal);
        RenderAuthoringCube Cube(TextureCubeAsset asset)
        {if(!cubes.TryGetValue(asset.ContentSha256,out var handle)){handle=builder.Cube("cube-"+asset.ContentSha256[..32],asset);cubes.Add(asset.ContentSha256,handle);}return handle;}
        RenderAuthoringTexture Texture(Texture2DAsset asset)
        {if(!textures.TryGetValue(asset.ContentSha256,out var handle)){handle=builder.Texture("texture-"+asset.ContentSha256[..32],asset);textures.Add(asset.ContentSha256,handle);}return handle;}
        Dictionary<string,RenderAuthoringCube> LightingCubes(RenderGBufferLightingBinding binding)
            =>binding.Cubes.ToDictionary(p=>p.Key,p=>Cube(p.Value),StringComparer.Ordinal);
        var colors=new Dictionary<string,RenderAuthoringColor>(StringComparer.Ordinal);
        var layers=new Dictionary<string,RenderAuthoringLayer>(StringComparer.Ordinal);
        RenderAuthoringGBuffer? surface=null;
        if(composer.deferred is {} deferred)
        {
            surface=builder.GBuffer(deferred.Id,deferred.Layout);
            colors.Add("extracted",builder.GBufferLightingBound(deferred.Id+"-lighting",surface,deferred.Lighting.Program,deferred.Binding,LightingCubes(deferred.Binding)));
            foreach(var extra in deferred.Outputs.Values)
                colors.Add(extra.ResourceId,builder.GBufferLightingBound("lighting-"+extra.Id,surface,extra.Package.Program,extra.Binding,LightingCubes(extra.Binding)));
            foreach(var layer in deferred.Layers.Values)
            {
                var selection=new RenderAuthoringSceneSelection((RenderAuthoringSceneSelectionMode)layer.Selection.Mode,layer.Selection.ObjectIds);
                var handle=builder.LayerBound("layer-"+layer.Id,surface,selection,layer.Package.Program,layer.Binding,LightingCubes(layer.Binding),layer.Package.Layout);
                layers.Add(layer.DepthResourceId,handle);colors.Add(layer.ColorResourceId,handle.Color);
            }
        }
        else colors.Add("extracted",builder.SceneColor);
        var passIds=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var pass in source.Passes)
        {
            string id=pass.Id.StartsWith("user-",StringComparison.Ordinal)?pass.Id[5..]:pass.Id;
            passIds.Add(pass.Id,id);
            var samples=new Dictionary<string,RenderAuthoringSample>(StringComparer.Ordinal);
            var resourceKinds=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var pair in pass.Samples)
            {
                var sample=pair.Value;RenderAuthoringSample common;
                if(sample.Asset is {} asset)common=RenderAuthoringSample.Texture(Texture(asset));
                else if(sample.CubeAsset is {} cube)common=RenderAuthoringSample.Cube(Cube(cube));
                else if(sample.ForwardShadowLightId is not null)
                    throw new RenderContractException("COLOR_FORWARD_DIRECTIONAL_SHADOW_TARGET", "Named sun shadow sampling requires the Vulkan Forward scene.");
                else if(sample.ShadowProducer is {} shadow)common=RenderAuthoringSample.Shadow(builderOwnedShadow(shadow));
                else if(histories.TryGetValue(sample.Resource,out var history))common=history.ColorSpace==ShaderSemantic.None
                    ?RenderAuthoringSample.NumericHistory(history,sample.Filter,sample.Address):RenderAuthoringSample.History(history,sample.Filter,sample.Address);
                else if(buffers.TryGetValue(sample.Resource,out var buffer))common=RenderAuthoringSample.Buffer(buffer,sample.Filter,sample.Address);
                else if(colors.TryGetValue(sample.Resource,out var color))common=RenderAuthoringSample.Color(color,sample.Filter,sample.Address);
                else if(layers.TryGetValue(sample.Resource,out var layer))common=RenderAuthoringSample.Depth(layer);
                else if(sample.Kind=="depth2D"&&sample.Resource=="depth")common=RenderAuthoringSample.Depth();
                else if(sample.Kind==RenderMotionSampling.Kind)common=RenderAuthoringSample.Motion();
                else if(sample.ImageProducer?.DeferredAttachment is {} attachment&&surface is not null)
                    common=RenderAuthoringSample.Attachment(surface,attachment.AttachmentId);
                else if(surface is not null&&sample.Kind is RenderSurfaceSampling.NormalKind or RenderSurfaceSampling.NormalBufferKind)common=RenderAuthoringSample.Normal(surface);
                else if(surface is not null&&sample.Kind is RenderSurfaceSampling.RoughnessKind or RenderSurfaceSampling.RoughnessBufferKind)common=RenderAuthoringSample.Roughness(surface);
                else throw new RenderContractException("COMMON_EXPORT_SAMPLE_UNSUPPORTED: "+pass.Id+"/"+pair.Key+"/"+sample.Kind+"/"+sample.Resource);
                samples.Add(pair.Key,common);
                if(common.Kind!=sample.Kind)resourceKinds.Add(pair.Key,common.Kind);
            }
            ShaderProgram? program=pass.Shader?.Program;
            if(program is not null&&resourceKinds.Count!=0)program=RemapKinds(program,resourceKinds);
            if(pass.Kind=="compute")
            {
                if(pass.ComputePair is {} pair)builder.ComputePair(id,program!,new(pair.FirstName,buffers[pass.Output]),new(pair.SecondName,buffers[pair.SecondResource]),(RenderAuthoringComputeUpdateMode)pass.UpdateMode,pass.Uniforms,samples);
                else builder.Compute(id,program!,buffers[pass.Output],(RenderAuthoringComputeUpdateMode)pass.UpdateMode,pass.Uniforms,samples);
            }
            else if(pass.Kind=="copy")builder.Copy(id,buffers[pass.Input],buffers[pass.Output]);
            else
            {
                var input=colors[pass.Input];RenderAuthoringColor result=pass.Kind switch
                {
                    "shader"=>builder.Shader(id,input,program!,pass.Uniforms,pass.AuxiliaryInput is null?null:colors[pass.AuxiliaryInput],samples),
                    "bloom"=>builder.Bloom(id,input),"tone"=>builder.ToneMap(id,input),"fxaa"=>builder.Fxaa(id,input),
                    _=>throw new RenderContractException("COMMON_EXPORT_PASS_UNSUPPORTED: "+pass.Kind)
                };
                colors.Add(pass.Output,result);
            }
            foreach(string clock in pass.HistoryClockUniforms)builder.HistoryClock(id,clock);
            foreach(string uniform in pass.NumericHistoryInputUniforms)builder.NumericHistoryInput(id,uniform);
        }
        foreach(var geometry in source.InspectGeometryInputs())
        {
            var buffer=buffers[geometry.ResourceId];
            builder.GeometryVertices(geometry.MeshId,buffer,new(geometry.Bounds.Minimum,geometry.Bounds.Maximum));
            if(geometry.WorldGrid is {} grid)builder.RequireWorldSpaceFixedGrid(geometry.MeshId,buffer,grid.Width,grid.Height,grid.ObjectId);
        }
        foreach(var field in source.InspectMaterialInputs())builder.MaterialField(field.ProgramId,field.SampleName,buffers[field.ResourceId],field.Filter,field.Address);
        foreach(var history in source.Histories)
        {
            if(buffers.TryGetValue(history.Source,out var buffer))builder.StoreHistory(histories[history.Resource],buffer);
            else builder.StoreHistory(histories[history.Resource],colors[history.Source]);
        }
        var final=colors[source.OutputResource];
        if(final.OutputEncoding==ColorOutputEncoding.DisplaySrgb)
        {
            if(profile.Target!="windows")throw new RenderContractException("COLOR_OUTPUT_DISPLAY_TARGET_UNSUPPORTED");
            if(composer.Graph.ExplicitTone is not null||profile.Implementations.Contains("bloom-v1",StringComparer.Ordinal))
                throw ColorOutputContract.DisplayMustBeFinal();
            if(profile.Implementations.Contains("fxaa-v1",StringComparer.Ordinal))final=builder.Fxaa("target-fxaa",final);
        }
        else if(final.ColorSpace==ShaderSemantic.LinearColor)
        {
            if(profile.Implementations.Contains("bloom-v1",StringComparer.Ordinal))final=builder.Bloom("target-bloom",final);
            final=composer.Graph.ExplicitTone is {} selected
                ?builder.Shader("target-tone",final,selected.Program)
                :builder.ToneMap("target-tone",final);
            if(profile.Implementations.Contains("fxaa-v1",StringComparer.Ordinal))final=builder.Fxaa("target-fxaa",final);
        }
        return new(builder.Build(final),source.Passes.Count,cooker.CompilerStarts,passIds);

        RenderAuthoringShadow builderOwnedShadow(RenderDirectionalShadow shadow)
            =>shadowHandles[shadow.Id];
    }
    private static ShaderProgram RemapKinds(ShaderProgram program,IReadOnlyDictionary<string,string> kinds)
    {
        var root=JsonNode.Parse(program.CanonicalJson)!.AsObject();var json=root;
        while(json["schemaVersion"]!.GetValue<int>() is 34 or 35 or 37 or ShaderProgram.ExtendedBudgetSchema or ShaderProgram.ExtendedMaterialBudgetSchema)json=json["program"]!.AsObject();
        foreach(var resource in json["resources"]!.AsArray())if(kinds.TryGetValue(resource!["name"]!.GetValue<string>(),out var kind))resource["kind"]=kind;
        if(json["schemaVersion"]!.GetValue<int>()<16&&kinds.Values.Any(RenderSurfaceSampling.IsBufferResource))json["schemaVersion"]=16;
        return ShaderProgram.ParseJson(root.ToJsonString());
    }
}
