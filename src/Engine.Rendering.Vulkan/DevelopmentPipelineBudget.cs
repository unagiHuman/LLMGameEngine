using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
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
