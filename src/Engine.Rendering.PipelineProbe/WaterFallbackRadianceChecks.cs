using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void WaterFallbackRadianceCpuChecks()
    {
        Check("water-fallback-radiance-default-preserved", new WaterSurfaceAppearance().FallbackRadiance is null,
            "Null retains the existing same-UV background RGB baseline and graph.");
        var b = new RenderShaderBuilder(); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv");
        var world = RenderViewShader.Reconstruct(g, uv, g.Constant(.5f)).WorldPosition;
        var incident = RenderViewShader.IncidentDirection(g, world);
        var radiance = b.Uniform("groundRadiance", new Vector4(.3f, .25f, .15f, 1), ShaderSemantic.LinearColor);
        var value = WaterSurfaceAuthoring.AppearanceFallbackRadiance(b, (shader, position, direction) => radiance.Expression, world, incident);
        var definition = b.Build("fallbackRadianceFixture", value);
        var generated = ShaderCompiler.Generate(definition.Program, bindingAbi: ColorShaderAuthoring.AbiFor(definition.Program));
        var guard = definition.Program.NativeFunctions.Single();
        Check("water-fallback-radiance-compute-product", generated.Success && guard.Stages.SequenceEqual(new[] { ShaderStage.Compute })
            && guard.ReturnSemantic == ShaderSemantic.LinearColor && guard.Expression.Contains("all(radiance.rgb>=0.0)", StringComparison.Ordinal)
            && guard.Expression.Contains("all(radiance.rgb<=65536.0)", StringComparison.Ordinal)
            && guard.Expression.Contains("radiance.a>=0.0&&radiance.a<=1.0", StringComparison.Ordinal)
            && guard.Expression.Contains("2139095040", StringComparison.Ordinal) && guard.Expression.Contains("asfloat(2143289344)", StringComparison.Ordinal),
            "One Compute-only guard preserves linear HDR meaning and rejects negative/nonfinite/oversized RGB and invalid alpha.");
        var changed = definition.WithParameter(radiance, new Vector4(.35f, .2f, .1f, 1));
        Check("water-fallback-radiance-value-update-ir", ReferenceEquals(changed.Program, definition.Program)
            && changed.Program.IrSha256 == definition.Program.IrSha256,
            "Ground radiance values change through ordinary authoring values without replacing the IR.");
        try
        {
            var wrong = new RenderShaderBuilder(RenderShaderKind.Compute); var q = wrong.Graph;
            WaterSurfaceAuthoring.AppearanceFallbackRadiance(wrong, (shader, position, direction) => q.Constant(Vector4.One, ShaderSemantic.LinearColor),
                q.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), q.Constant(-Vector3.UnitY, ShaderSemantic.WorldDirection));
            Check("water-fallback-radiance-stage", false, "No refusal");
        }
        catch (RenderContractException error) { Check("water-fallback-radiance-stage", error.Message.Contains("WATER_SURFACE_FALLBACK_RADIANCE_STAGE", StringComparison.Ordinal), error.Message); }
        try
        {
            var host = new RenderShaderBuilder(); var q = host.Graph;
            WaterSurfaceAuthoring.AppearanceFallbackRadiance(host, (shader, position, direction) => new ShaderGraphBuilder().Constant(Vector4.One, ShaderSemantic.LinearColor),
                q.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), q.Constant(-Vector3.UnitY, ShaderSemantic.WorldDirection));
            Check("water-fallback-radiance-owner", false, "No refusal");
        }
        catch (ShaderBuildException error) { Check("water-fallback-radiance-owner", error.Diagnostic.Code == "SHADER_GRAPH_OWNER", error.Diagnostic.Code); }
        try
        {
            var host = new RenderShaderBuilder(); var q = host.Graph;
            WaterSurfaceAuthoring.AppearanceFallbackRadiance(host, (shader, position, direction) => q.Constant(Vector4.One),
                q.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), q.Constant(-Vector3.UnitY, ShaderSemantic.WorldDirection));
            Check("water-fallback-radiance-meaning", false, "No refusal");
        }
        catch (ShaderBuildException error) { Check("water-fallback-radiance-meaning", error.Diagnostic.Code == "SHADER_NATIVE_SIGNATURE", error.Diagnostic.Code); }
        foreach (var stage in new[] { ShaderStage.Fragment, ShaderStage.Vertex })
        {
            var q = new ShaderGraphBuilder(); q.RegisterNative(guard);
            var result = q.Call<ShaderFloat4>(guard.Name, null, ShaderValue.From(q.Constant(Vector4.One, ShaderSemantic.LinearColor)));
            var refused = ShaderCompiler.Generate(q.Build("fallbackRadianceStageFixture", result, stage));
            Check("water-fallback-radiance-native-stage-" + stage, !refused.Success && refused.Diagnostics.Any(d => d.Code == "SHADER_STAGE_UNSUPPORTED"),
                "The generated optical fallback radiance guard cannot be transplanted to Vertex or Fragment.");
        }
    }
}
