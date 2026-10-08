using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void WaterFallbackPathCpuChecks()
    {
        Check("water-fallback-path-default-preserved", new WaterSurfaceAppearance().FallbackOpticalPath is null,
            "Null keeps the existing screen-depth distance / maximum fallback.");
        var b = new RenderShaderBuilder(); var g = b.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var world = RenderViewShader.Reconstruct(g, uv, g.Constant(.5f)).WorldPosition;
        var incident = RenderViewShader.IncidentDirection(g, world);
        var maximum = b.Uniform("maximumPath", 24f); var selected = b.Uniform("selectedPath", 3f);
        var path = WaterSurfaceAuthoring.AppearanceFallbackOpticalPath(b, (shader, position, direction, bound) => selected.Expression,
            world, incident, maximum.Expression);
        var definition = b.Build("fallbackPathFixture", g.Compose(g.Scale(g.Constant(Vector3.One, ShaderSemantic.LinearColor), path), g.Constant(1f)));
        var generated = ShaderCompiler.Generate(definition.Program, bindingAbi: ColorShaderAuthoring.AbiFor(definition.Program));
        var guard = definition.Program.NativeFunctions.Single();
        Check("water-fallback-path-compute-product", generated.Success && guard.Stages.SequenceEqual(new[] { ShaderStage.Compute })
            && guard.Expression.Contains("path>=0.0&&path<=maximum", StringComparison.Ordinal)
            && guard.Expression.Contains("2139095040", StringComparison.Ordinal)
            && guard.Expression.Contains("asfloat(2143289344)", StringComparison.Ordinal),
            "One Compute-only guard rejects nonfinite, negative, oversized paths and invalid bounds; there is no silent clamp.");
        var changed = definition.WithParameter(selected, 5f).WithParameter(maximum, 30f);
        Check("water-fallback-path-value-update-ir", ReferenceEquals(changed.Program, definition.Program)
            && changed.Program.IrSha256 == definition.Program.IrSha256,
            "Optical values change without replacing the guard IR or requiring a new Pass.");
        try
        {
            var wrong = new RenderShaderBuilder(RenderShaderKind.Compute); var q = wrong.Graph;
            WaterSurfaceAuthoring.AppearanceFallbackOpticalPath(wrong, (shader, position, direction, bound) => q.Constant(1f),
                q.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), q.Constant(-Vector3.UnitY, ShaderSemantic.WorldDirection), q.Constant(24f));
            Check("water-fallback-path-stage", false, "No refusal");
        }
        catch (RenderContractException error) { Check("water-fallback-path-stage", error.Message.Contains("WATER_SURFACE_OPTICAL_PATH_STAGE", StringComparison.Ordinal), error.Message); }
        try
        {
            var host = new RenderShaderBuilder(); var q = host.Graph;
            WaterSurfaceAuthoring.AppearanceFallbackOpticalPath(host, (shader, position, direction, bound) => new ShaderGraphBuilder().Constant(1f),
                q.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), q.Constant(-Vector3.UnitY, ShaderSemantic.WorldDirection), q.Constant(24f));
            Check("water-fallback-path-owner", false, "No refusal");
        }
        catch (ShaderBuildException error) { Check("water-fallback-path-owner", error.Diagnostic.Code == "SHADER_GRAPH_OWNER", error.Diagnostic.Code); }
        foreach (var stage in new[] { ShaderStage.Fragment, ShaderStage.Vertex })
        {
            var q = new ShaderGraphBuilder(); q.RegisterNative(guard);
            var value = q.Call<ShaderFloat>(guard.Name, null, ShaderValue.From(q.Constant(3f)), ShaderValue.From(q.Constant(24f)));
            var generatedWrong = ShaderCompiler.Generate(q.Build("fallbackStageFixture", q.Compose(q.Scale(q.Constant(Vector3.One), value), q.Constant(1f)), stage));
            Check("water-fallback-path-native-stage-" + stage, !generatedWrong.Success && generatedWrong.Diagnostics.Any(d => d.Code == "SHADER_STAGE_UNSUPPORTED"),
                "The generated path guard cannot be transplanted to Vertex or Fragment.");
        }
    }
}
