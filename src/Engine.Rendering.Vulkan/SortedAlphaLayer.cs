using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed class RenderSortedAlphaLayerDefinition
{
    public RenderSceneSelection Selection {get;}
    public string ProgramId {get;}
    public RenderSortedAlphaLayerDefinition(RenderSceneSelection selection,string programId)
    {
        ArgumentNullException.ThrowIfNull(selection);RenderCompositionDeclaration.Id(programId);
        if(selection.Mode!=RenderSceneSelectionMode.Include||selection.ObjectIds.Count==0)throw new RenderContractException("SORTED_ALPHA_INCLUDE_REQUIRED");
        Selection=RenderSceneSelection.Include(selection.ObjectIds.ToArray());ProgramId=programId;
    }
    public long LogicalBytes(int width,int height)=>checked((long)width*height*32);
}
public sealed partial class ColorPipelineBuilder
{
    public RenderColor SortedAlphaLayer(string id,RenderColor input,RenderDepth depth,RenderSceneSelection selection,string programId)
    {
        Own(input);ArgumentNullException.ThrowIfNull(depth);
        if(depth.Owner!=this||depth.ResourceId!="depth")throw new RenderContractException("SORTED_ALPHA_DEPTH_OWNER");
        if(input.ColorSpace!=ShaderSemantic.LinearColor)throw new RenderContractException("SORTED_ALPHA_LINEAR_REQUIRED");
        if(passes.Any(p=>p.SortedAlphaLayer is not null||p.PremultipliedLayer is not null))throw new RenderContractException("SORTED_ALPHA_LAYER_CAPACITY");
        var output=Add(id,"sorted-alpha-layer",input,null,ShaderSemantic.LinearColor,null,[],new(StringComparer.Ordinal));
        passes[^1]=passes[^1] with{SortedAlphaLayer=new(selection,programId)};return output;
    }
}
public sealed partial class ColorPipelinePlan
{
    public bool UsesSortedAlphaLayer=>passes.Any(p=>p.SortedAlphaLayer is not null);
    internal RenderSortedAlphaLayerDefinition? SortedAlphaLayer=>passes.SingleOrDefault(p=>p.SortedAlphaLayer is not null)?.SortedAlphaLayer;
    internal void ValidateSortedAlphaLayerPlan()
    {
        if(!UsesSortedAlphaLayer)return;
        var rows=passes.Where(p=>p.Kind=="sorted-alpha-layer"||p.SortedAlphaLayer is not null).ToArray();
        if(rows.Length!=1||UsesPremultipliedLayer)throw new RenderContractException("SORTED_ALPHA_LAYER_CAPACITY");
        var row=rows[0];
        if(row.Kind!="sorted-alpha-layer"||row.SortedAlphaLayer is null||row.Shader is not null||row.Samples.Count!=0||row.OutputSpace!=ShaderSemantic.LinearColor||row.UpdateMode!=RenderComputeUpdateMode.EveryFrame||Deferred is null||histories.Length!=0||Deferred.Layers.Count!=0)throw new RenderContractException("SORTED_ALPHA_LAYER_CONTRACT");
        if(row.Input!="extracted")throw new RenderContractException("SORTED_ALPHA_PRIMARY_LIGHTING_REQUIRED");
    }
}
public sealed partial class ForwardRenderer
{
    public RenderPremultipliedLayerInspection? InspectSortedAlphaLayer()
    {
        Own();var pass=_pipelinePaths?.ColorPipeline?.Passes.SingleOrDefault(p=>p.SortedAlphaLayer is not null);
        return pass is null?null:new(pass.Id,pass.SortedAlphaLayer!.Selection.ObjectIds.ToArray(),
            checked((long)_renderWidth*_renderHeight*16),checked((long)_renderWidth*_renderHeight*16),"depth","objectId",
            "Common C# camera-depth descending; ObjectId ascending ties; mesh-internal index order.");
    }
    private bool UsesSortedAlphaLayer=>_pipelinePaths?.ColorPipeline?.UsesSortedAlphaLayer==true;
    private bool UsesLateTransparentLayer=>UsesPremultipliedLayer||UsesSortedAlphaLayer;
    private RenderSceneSelection LateTransparentSelection=>_pipelinePaths!.ColorPipeline!.SortedAlphaLayer?.Selection??_pipelinePaths.ColorPipeline.PremultipliedLayer!.Selection;
    private MaterialProgramBinding? _sortedAlphaBinding;
    private bool IsLateMaterial(ForwardMaterial material)=>UsesSortedAlphaLayer&&RenderSceneTransparency.IsSorted(material.Blend)||UsesPremultipliedLayer&&material.Blend==ForwardMaterialBlend.Premultiplied;
}
