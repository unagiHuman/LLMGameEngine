using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>Update numeric values of the same accepted Shader/Pass/resource declaration.
    /// Changes to IR, samples or History clock/state-input declarations require a complete candidate.</summary>
    public void SetShaderParameters(string passId, RenderShaderDefinition values)
    {
        Own(); ArgumentNullException.ThrowIfNull(values);
        if(values.Kind is not(RenderShaderKind.Color or RenderShaderKind.Compute))throw new RenderContractException("AUTHORING_SHADER_KIND");
        if(!_legacyUniformPreparation)
        {
            var accepted=FindUniformPass(passId,allowUserPrefix:true);
            RenderUniformPreparationState.ValidateBinding(accepted,values,_uniformShadowValidation??=SameAcceptedShadowSample);
            SetOwnedShaderUniforms(accepted,values);return;
        }
        var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("COLOR_PLAN_NOT_CONFIGURED");
        var pass=plan.Passes.SingleOrDefault(p=>p.Id==passId)??plan.Passes.SingleOrDefault(p=>p.Id=="user-"+passId)
            ??throw new RenderContractException("COLOR_PLAN_PASS");
        var shader=pass.Shader??throw new RenderContractException("COLOR_PLAN_SHADER_PASS");
        var exported=RenderUniformPreparationState.ExportLegacyBinding(shader.Program,pass.Kind=="compute",pass.Samples,
            pass.HistoryClockUniforms,pass.NumericHistoryInputUniforms,values,_uniformShadowValidation??=SameAcceptedShadowSample);
        _uniformLegacyExports++;SetColorUniforms(pass.Id,exported);
        _uniformDefinitionUpdates++;
    }
}
