using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    /// <summary>所有済み製品のまま明示予算を変更する。次の候補受理では実deviceと旧新所有の重複を再検査する。</summary>
    public byte[] WithDeviceBudget(RenderBudgetPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var current=ColorPipeline??throw new RenderContractException("DEV_PIPELINE_COLOR_REQUIRED");
        if(current.ResourceProfile!=RenderResourceProfile.DeviceBudget)throw new RenderContractException("DEV_PIPELINE_DEVICE_BUDGET_REQUIRED");
        var plan=new ColorPipelinePlan(current.Passes,current.OutputResource,current.Histories,current.Buffers,current.StorageBufferBudget,
            current.Images,current.ResourceProfile,current.GeometryInputs,current.MaterialInputs,policy){Deferred=current.Deferred};
        if(current.Composition is {} d)plan=new(plan.Passes,plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,
            plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,policy){Deferred=plan.Deferred,
                Composition=new(d.GeometryId,d.SceneId,d.ViewId,d.Profile,d.CompiledAgainst,d.Requirements,plan)};
        byte[] Fixed(string name)=>(name switch{
            GeometryValidationName=>geometryValidation,TransientValidationName=>transientValidation,ImagePackingName=>imagePacking,
            "effects.comp.spv"=>effects,"ui.vert.spv"=>uiVertex,"ui.frag.spv"=>uiFragment,
            _=>throw new RenderContractException("DEV_PIPELINE_FILENAME")})?.Encode()??(name==TransientValidationName?[]:throw new RenderContractException("AUTHORING_SAVE_OWNERSHIP"));
        var paths=new ForwardShaderPaths("","","","","","");
        if(plan.Deferred is not null)return CreateDeferred(material,Settings,paths,"",plan,MaterialPrograms,Fixed);
        return MaterialPrograms is null?CreateColor(material,Settings,paths,"",plan,Fixed):CreatePrograms(material,null,Settings,paths,"",plan,MaterialPrograms,Fixed);
    }
    /// <summary>Explicit owned budget edit. Keeps products, values and resources; no Cook, GPU or implicit limit increase.</summary>
    public byte[] WithDeferredMemoryBudget(long bytes)
    {
        var current = ColorPipeline ?? throw new RenderContractException("DEV_PIPELINE_DEFERRED_REQUIRED");
        var deferred = current.Deferred ?? throw new RenderContractException("DEV_PIPELINE_DEFERRED_REQUIRED");
        var plan = new ColorPipelinePlan(current.Passes, current.OutputResource, current.Histories, current.Buffers,
            current.StorageBufferBudget, current.Images,current.ResourceProfile,current.GeometryInputs,current.MaterialInputs,current.BudgetPolicy) { Deferred = deferred.WithMemoryBudget(bytes) };
        if (current.Composition is { } declaration)
            plan = new(plan.Passes, plan.OutputResource, plan.Histories, plan.Buffers, plan.StorageBufferBudget, plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy)
            { Deferred = plan.Deferred, Composition = new(declaration.GeometryId, declaration.SceneId, declaration.ViewId,
                declaration.Profile, declaration.CompiledAgainst, declaration.Requirements, plan) };
        byte[] Fixed(string name) => (name switch
        {
            TransientValidationName => transientValidation, ImagePackingName => imagePacking,
            "effects.comp.spv" => effects, "ui.vert.spv" => uiVertex, "ui.frag.spv" => uiFragment,
            _ => throw new RenderContractException("DEV_PIPELINE_FILENAME")
        })?.Encode() ?? (name == TransientValidationName ? [] : throw new RenderContractException("AUTHORING_SAVE_OWNERSHIP"));
        return CreateDeferred(material, Settings, new ForwardShaderPaths("", "", "", "", "", ""), "", plan, MaterialPrograms, Fixed);
    }
}
