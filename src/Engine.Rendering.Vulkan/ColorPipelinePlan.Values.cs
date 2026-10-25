using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class ColorPipelinePlan
{
    /// <summary>CPU-only validation against this declaration's exact resource owners. Returns an
    /// isolated numeric snapshot; it neither installs a candidate nor verifies GPU output domains.</summary>
    public IReadOnlyDictionary<string, float[]> ValidateShaderParameters(string passId, RenderShaderDefinition values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var pass = ValuePass(passId);
        RenderUniformPreparationState.ValidateBinding(pass, values, static (before, next) =>
            before.ShadowProducer is not null && ReferenceEquals(before.ShadowProducer, next.ShadowProducer));
        return ColorPipelineBuilder.ValidateUniforms(pass.Shader!.Program, values.Uniforms).Owned;
    }

    /// <summary>Create numeric values using this declaration's resources and clocks. Callers must
    /// separately prove declaration compatibility before transferring values from another Plan.</summary>
    public RenderShaderDefinition ShaderValues(string passId, IReadOnlyDictionary<string, float[]> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var pass = ValuePass(passId);
        return new(new object(), pass.Kind == "compute" ? RenderShaderKind.Compute : RenderShaderKind.Color,
            pass.Shader!.Program, values, pass.Samples, historyClocks: pass.HistoryClockUniforms,
            numericHistoryInputs: pass.NumericHistoryInputUniforms);
    }

    private ColorPassDefinition ValuePass(string passId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passId);
        var pass = passes.SingleOrDefault(p => p.Id == passId || p.Id == "user-" + passId);
        return pass is { Shader: not null, Kind: "compute" or "shader" } ? pass
            : throw new RenderContractException("COLOR_PLAN_SHADER_PASS");
    }
}
