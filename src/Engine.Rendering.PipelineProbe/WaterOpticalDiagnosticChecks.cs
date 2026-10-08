using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int WaterOpticalDiagnosticRun()
    {
        var report = new PipelineReport { GpuStatus = "not-requested", Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT" };
        try
        {
            Check("water-diagnostic-default-preserved", new WaterSurfaceAppearance().DiagnosticView == WaterSurfaceDiagnosticView.None,
                "Diagnostic output is structural opt-in; ordinary appearance keeps its existing path.");
            try { new WaterSurfaceAppearance { DiagnosticView = (WaterSurfaceDiagnosticView)999 }.Validate(); Check("water-diagnostic-invalid-view", false, "No refusal"); }
            catch (RenderContractException error) { Check("water-diagnostic-invalid-view", error.Message.Contains("WATER_SURFACE_DIAGNOSTIC_VIEW", StringComparison.Ordinal), error.Message); }
            var hashes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var view in Enum.GetValues<WaterSurfaceDiagnosticView>().Where(v => v != WaterSurfaceDiagnosticView.None))
            {
                new WaterSurfaceAppearance { DiagnosticView = view }.Validate(); var g = new ShaderGraphBuilder();
                var output = WaterDiagnosticFixture(g, view);
                var program = g.Build("waterDiagnosticFixture", output); var generated = ShaderCompiler.Generate(program);
                hashes.Add(program.IrSha256);
                Check("water-diagnostic-generation-" + view, generated.Success && program.NativeFunctions.Length == 1
                    && program.NativeFunctions[0].Stages.SequenceEqual(new[] { ShaderStage.Compute })
                    && generated.SourceMap.Any(s => s.Source.File == "<WaterSurfaceAuthoring>"),
                    "Diagnostic uses one bounded Compute declaration and carries the source location.");
            }
            Check("water-diagnostic-distinct-views", hashes.Count == 5, "Facing, eligibility, confidence, fallback and path produce separate inspectable products.");
            foreach (var stage in new[] { ShaderStage.Fragment, ShaderStage.Vertex })
            {
                var g = new ShaderGraphBuilder(); var output = WaterDiagnosticFixture(g, WaterSurfaceDiagnosticView.AirSideMask);
                var generated = ShaderCompiler.Generate(g.Build("wrongWaterDiagnosticStage", output, stage));
                Check("water-diagnostic-stage-" + stage, !generated.Success && generated.Diagnostics.Any(d => d.Code == "SHADER_STAGE_UNSUPPORTED"),
                    "Water optical diagnostics execute in Color/numeric Compute, matching their surface-coordinate contract.");
            }
            try
            {
                var g = new ShaderGraphBuilder(); WaterDiagnosticFixture(g, WaterSurfaceDiagnosticView.GeometricFacing,
                    new ShaderGraphBuilder().Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
                Check("water-diagnostic-owner", false, "No refusal");
            }
            catch (ShaderBuildException error) { Check("water-diagnostic-owner", error.Diagnostic.Code == "SHADER_GRAPH_OWNER", error.Diagnostic.Code); }
            try
            {
                var g = new ShaderGraphBuilder(); WaterDiagnosticFixture(g, WaterSurfaceDiagnosticView.GeometricFacing, g.Constant(Vector3.UnitY));
                Check("water-diagnostic-normal-meaning", false, "No refusal");
            }
            catch (ShaderBuildException error) { Check("water-diagnostic-normal-meaning", error.Diagnostic.Code == "SHADER_NATIVE_SIGNATURE", error.Diagnostic.Code); }
            WaterFallbackPathCpuChecks();
            WaterFallbackRadianceCpuChecks();
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); }
        report.Checks = Checks.ToArray(); Console.WriteLine(JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        return report.Status == "passed" ? 0 : 1;
    }

    private static ShaderExpr<ShaderFloat4> WaterDiagnosticFixture(ShaderGraphBuilder g, WaterSurfaceDiagnosticView view,
        ShaderExpr<ShaderFloat3>? normal = null)
        => WaterSurfaceAuthoring.DiagnosticColour(g, view, g.Constant(true), g.Constant(true),
            g.Constant(-Vector3.UnitY, ShaderSemantic.WorldDirection), normal ?? g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal),
            g.Constant(.75f), g.Constant(true), g.Constant(true), g.Constant(new Vector4(.5f, .5f, 3, 0)), g.Constant(4f), g.Constant(24f));
}
