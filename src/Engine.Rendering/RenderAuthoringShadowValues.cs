namespace Engine.Rendering;

public sealed partial class RenderAuthoringPlan
{
    /// <summary>Copy CPU intent with new values for one existing Shadow producer. No layout, shader or resource ownership changes.</summary>
    public RenderAuthoringPlan WithDirectionalShadowValues(RenderDirectionalShadow values)
    {
        ArgumentNullException.ThrowIfNull(values);RenderDirectionalShadow.RejectForwardDrawOptions(values,"render authoring shadow values");
        var declared=shadows.SingleOrDefault(s=>s.Id==values.Id)??throw new RenderContractException("RENDER_SHADOW_ID");
        if(!declared.Definition.HasSameLayout(values))throw new RenderContractException("RENDER_SHADOW_VALUES_LAYOUT");
        if(declared.Definition.ContentSha256==values.ContentSha256)return this;
        return new(passes,OutputResource,requiredFeatures,ResourceProfile,StorageBufferBudget,buffers,histories,geometryInputs,geometryPrepassIds,
            materialPrograms,materialInputs,materialPrepassIds,gbuffer,layers,lightingBindings,cubes,
            shadows.Select(s=>s.Id==values.Id?s with{Definition=values}:s).ToArray(),shadowBindings,cubeBindings,textures);
    }
}
