namespace Engine.Rendering;

public sealed partial class RenderAuthoringPass
{
    public RenderAuthoringSceneSelection? TransparentSelection { get; internal set; }
}

public sealed partial class RenderAuthoringBuilder
{
    /// <summary>Explicit same-view sorted straight-alpha raster over linear Deferred color, before Tone.
    /// Primary opaque Depth and ObjectId are borrowed read-only. One identity-vertex layer; bound programs must also be explicitly registered.</summary>
    public RenderAuthoringColor SortedAlphaLayer(string id,RenderAuthoringColor input,RenderAuthoringGBuffer depth,
        RenderAuthoringSceneSelection selection,ShaderProgram? fragment=null)
    {
        Own(input);OwnGBuffer(depth);ArgumentNullException.ThrowIfNull(selection);
        if(input.ColorSpace!=ShaderSemantic.LinearColor)throw new RenderContractException("SORTED_ALPHA_LINEAR_REQUIRED");
        if(selection.Mode!=RenderAuthoringSceneSelectionMode.Include||selection.ObjectIds.Count==0)throw new RenderContractException("SORTED_ALPHA_INCLUDE_REQUIRED");
        if(passes.Any(p=>p.TransparentSelection is not null))throw new RenderContractException("SORTED_ALPHA_LAYER_CAPACITY");
        fragment??=MaterialShaderAuthoring.StraightAlphaFragment();
        MaterialShaderAuthoring.Validate(fragment,MaterialShaderAuthoring.Vertex());
        if(!MaterialShaderAuthoring.IsStraightAlpha(fragment))throw new RenderContractException("SORTED_ALPHA_SURFACE_REQUIRED");
        var color=Add(id,"sorted-alpha-layer",input,null,ShaderSemantic.LinearColor,fragment);
        passes[^1].TransparentSelection=RenderAuthoringSceneSelection.Include(selection.ObjectIds.ToArray());return color;
    }
    private void ValidateSortedAlphaLayers()
    {
        if(!passes.Any(p=>p.TransparentSelection is not null)){if(materialPrograms.Values.Any(p=>MaterialShaderAuthoring.IsStraightAlpha(p.Fragment)))throw new RenderContractException("SORTED_ALPHA_LAYER_REQUIRED");return;}
        if(gbuffer is null||layers.Count!=0||histories.Count!=0||gbuffer.Layout.UsesDeformationMotion)throw new RenderContractException("SORTED_ALPHA_PLAN_UNSUPPORTED");
        var alpha=passes.Single(p=>p.TransparentSelection is not null);
        foreach(var program in materialPrograms.Values.Where(p=>MaterialShaderAuthoring.IsStraightAlpha(p.Fragment)))
            if(program.Id!=alpha.Id||program.Fragment.IrSha256!=alpha.Program!.IrSha256)throw new RenderContractException("SORTED_ALPHA_PROGRAM_OWNERSHIP");
        if(MaterialShaderAuthoring.IsBound(alpha.Program!)&&(!materialPrograms.TryGetValue(alpha.Id,out var bound)||bound.Fragment.IrSha256!=alpha.Program!.IrSha256))throw new RenderContractException("SORTED_ALPHA_NAMED_PROGRAM_REQUIRED");
        if(shadows.Count!=0&&alpha.Program!.SurfaceOutputs!.LightingRadiance is null)throw new RenderContractException("SORTED_ALPHA_SHADOW_EXPLICIT_RADIANCE_REQUIRED");
        if(!passes.Any(p=>p.Kind=="gbuffer-lighting"&&p.Output==alpha.Input))throw new RenderContractException("SORTED_ALPHA_PRIMARY_LIGHTING_REQUIRED");
    }
}
