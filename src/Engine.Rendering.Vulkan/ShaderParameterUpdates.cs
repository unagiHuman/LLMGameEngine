using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>Update numeric values of the same accepted Shader/Pass/resource declaration.
    /// Changes to IR, samples or History clock declarations require a complete candidate.</summary>
    public void SetShaderParameters(string passId, RenderShaderDefinition values)
    {
        Own(); ArgumentNullException.ThrowIfNull(values);
        if(values.Kind is not(RenderShaderKind.Color or RenderShaderKind.Compute))throw new RenderContractException("AUTHORING_SHADER_KIND");
        var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("COLOR_PLAN_NOT_CONFIGURED");
        var pass=plan.Passes.SingleOrDefault(p=>p.Id==passId)??plan.Passes.SingleOrDefault(p=>p.Id=="user-"+passId)
            ??throw new RenderContractException("COLOR_PLAN_PASS");
        var shader=pass.Shader??throw new RenderContractException("COLOR_PLAN_SHADER_PASS");
        if(shader.Program.IrSha256!=values.Program.IrSha256||((pass.Kind=="compute")!=(values.Kind==RenderShaderKind.Compute)))throw new RenderContractException("AUTHORING_PARAMETER_PROGRAM");
        if(!(pass.HistoryClockUniforms??[]).SequenceEqual(values.HistoryClockUniforms,StringComparer.Ordinal))
            throw new RenderContractException("AUTHORING_PARAMETER_HISTORY_CLOCKS_CHANGED");
        var nextSamples=values.Samples;
        var previousSamples=pass.Samples;
        if(previousSamples.Count!=nextSamples.Count||previousSamples.Any(p=>!nextSamples.TryGetValue(p.Key,out var next)
            ||p.Value.Kind!=next.Kind||p.Value.Resource!=next.Resource||p.Value.Semantic!=next.Semantic||(p.Value.ContentSha256!=next.ContentSha256&&!SameAcceptedShadowSample(p.Value,next))
            ||p.Value.Filter!=next.Filter||p.Value.Address!=next.Address))throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        if(previousSamples.Any(p=>!ReferenceEquals(p.Value.Producer,nextSamples[p.Key].Producer)
            ||!ReferenceEquals(p.Value.BufferProducer,nextSamples[p.Key].BufferProducer)
            ||(!ReferenceEquals(p.Value.ShadowProducer,nextSamples[p.Key].ShadowProducer)&&!SameAcceptedShadowSample(p.Value,nextSamples[p.Key]))
            ||!ReferenceEquals(p.Value.ImageProducer,nextSamples[p.Key].ImageProducer)
            ||!ReferenceEquals(p.Value.DepthProducer,nextSamples[p.Key].DepthProducer)
            ||!ReferenceEquals(p.Value.NormalProducer,nextSamples[p.Key].NormalProducer)
            ||!ReferenceEquals(p.Value.RoughnessProducer,nextSamples[p.Key].RoughnessProducer)
            ||!ReferenceEquals(p.Value.MotionProducer,nextSamples[p.Key].MotionProducer)
            ||!ReferenceEquals(p.Value.HistoryHandle,nextSamples[p.Key].HistoryHandle)))throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        SetColorUniforms(pass.Id,values.Uniforms);
    }
}
