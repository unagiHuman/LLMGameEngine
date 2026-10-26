using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    // Reauthoring changes exactly one declared lighting producer. Rebuild its declaration hash from the same
    // profile, capabilities and requirements while retaining every authored Post/Compute/History resource.
    internal byte[] ReauthorProbeLighting(string targetId, RenderGBufferLightingPackage lighting, RenderGBufferLightingBinding binding)
    {
        var current = ColorPipeline ?? throw new RenderContractException("PROBE_AUTHORING_DEFERRED_REQUIRED");
        var deferred = current.Deferred ?? throw new RenderContractException("PROBE_AUTHORING_DEFERRED_REQUIRED");
        if (deferred.Id != targetId) throw new RenderContractException("PROBE_AUTHORING_TARGET");
        var plan = new ColorPipelinePlan(current.Passes, current.OutputResource, current.Histories, current.Buffers,
            current.StorageBufferBudget, current.Images,current.ResourceProfile,current.GeometryInputs,current.MaterialInputs,current.BudgetPolicy)
        { Deferred = deferred.WithLighting(lighting, binding) };
        if (current.Composition is { } declaration)
            plan = new ColorPipelinePlan(plan.Passes, plan.OutputResource, plan.Histories, plan.Buffers,
                plan.StorageBufferBudget, plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy)
            { Deferred = plan.Deferred, Composition = new RenderCompositionDeclaration(declaration.GeometryId,
                declaration.SceneId, declaration.ViewId, declaration.Profile, declaration.CompiledAgainst, declaration.Requirements, plan) };
        byte[] Fixed(string name) => (name switch
        {
            TransientValidationName => transientValidation, ImagePackingName => imagePacking,
            "effects.comp.spv" => effects, "ui.vert.spv" => uiVertex, "ui.frag.spv" => uiFragment,
            _ => throw new RenderContractException("DEV_PIPELINE_FILENAME")
        })?.Encode() ?? (name == TransientValidationName ? [] : throw new RenderContractException("AUTHORING_SAVE_OWNERSHIP"));
        return CreateDeferred(material, Settings, new ForwardShaderPaths("", "", "", "", "", ""), "", plan, MaterialPrograms, Fixed);
    }

    // A save boundary over already owned products. No source path, compiler or GPU work is consulted.
    internal byte[] RebindProbeCubes(MaterialProgramLibrary? programs, RenderGBufferLightingBinding? lighting,
        IReadOnlyDictionary<string, RenderGBufferLightingBinding>? outputs = null)
    {
        byte[] Fixed(string name) => (name switch
        {
            TransientValidationName => transientValidation, ImagePackingName => imagePacking,
            "effects.comp.spv" => effects, "ui.vert.spv" => uiVertex, "ui.frag.spv" => uiFragment,
            _ => throw new RenderContractException("DEV_PIPELINE_FILENAME")
        })?.Encode() ?? (name == TransientValidationName ? [] : throw new RenderContractException("AUTHORING_SAVE_OWNERSHIP"));
        var paths = new ForwardShaderPaths("", "", "", "", "", "");
        var plan = ColorPipeline;
        if (lighting is not null || outputs is not null)
        {
            if (plan?.Deferred is null) throw new RenderContractException("PROBE_PIPELINE_TARGET");
            plan = new ColorPipelinePlan(plan.Passes, plan.OutputResource, plan.Histories, plan.Buffers,
                plan.StorageBufferBudget, plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy)
            { Deferred = plan.Deferred.WithLightingOutputs(binding: lighting, outputs: outputs?.ToDictionary(p => p.Key,
                p => new RenderDeferredLightingOutput(p.Key, plan.Deferred.Outputs[p.Key].Package, p.Value), StringComparer.Ordinal)) };
            if (ColorPipeline!.Composition is { } declaration)
                plan = new(plan.Passes, plan.OutputResource, plan.Histories, plan.Buffers, plan.StorageBufferBudget, plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy)
                { Deferred = plan.Deferred, Composition = new(declaration.GeometryId, declaration.SceneId, declaration.ViewId,
                    declaration.Profile, declaration.CompiledAgainst, declaration.Requirements, plan) };
        }
        if (plan?.Deferred is not null) return CreateDeferred(material, Settings, paths, "", plan, programs, Fixed);
        if (programs is null) throw new RenderContractException("PROBE_PIPELINE_TARGET");
        return CreatePrograms(material, post, Settings, paths, "", plan, programs, Fixed);
    }
}
