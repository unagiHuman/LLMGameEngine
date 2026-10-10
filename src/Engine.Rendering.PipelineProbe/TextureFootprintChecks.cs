using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int TextureFootprintRun()
    {
        var report = new PipelineReport { GpuStatus = "not-requested", Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT" };
        try { TextureFootprintCpuChecks(); report.Status = "passed"; }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); }
        report.Checks = Checks.ToArray(); Console.WriteLine(JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        return report.Status == "passed" ? 0 : 1;
    }

    private static void TextureFootprintCpuChecks()
    {
        void Refuse(string name, string code, Action action)
        {
            try { action(); }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == code, "expected=" + code + "; actual=" + error.Diagnostic.Code); return; }
            Check(name, false, "expected=" + code + "; no refusal");
        }
        var builder = new RenderShaderBuilder(RenderShaderKind.Material); var graph = builder.Graph;
        var uv = graph.Input<ShaderFloat2>("uv"); var dimensions = graph.Constant(new Vector2(128, 256));
        var lod = ShaderTextureFootprint.MipLevel(graph, uv, dimensions);
        var repeated = ShaderTextureFootprint.MipLevel(graph, uv, dimensions);
        var surface = builder.MaterialSurface();
        var definition = builder.BuildSurface("footprintSurface", surface with { Roughness = graph.Min(graph.Constant(1f), graph.Scale(graph.Add(lod, repeated), graph.Constant(.1f))) });
        var generated = ShaderCompiler.Generate(definition.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(definition.Program));
        Check("texture-footprint-fragment-generation", generated.Success && generated.GeneratedSource.Contains("ddx(uv)", StringComparison.Ordinal)
            && generated.GeneratedSource.Contains("ddy(uv)", StringComparison.Ordinal) && generated.GeneratedSource.Contains("log2", StringComparison.Ordinal)
            && definition.Program.NativeFunctions.All(f => f.Stages.SequenceEqual(new[] { ShaderStage.Fragment })),
            "Typed LOD reaches the actual Material Fragment source with Fragment-only derivatives.");
        Check("texture-footprint-reuses-declarations", definition.Program.NativeFunctions.Length == 3
            && generated.SourceMap.Any(s => s.Source.File == "<ShaderTextureFootprint>"),
            "Repeated footprint calls reuse three bounded native functions and expose their source location.");
        var runtime = new ShaderGraphBuilder(); var runtimeUv = runtime.Input<ShaderFloat2>("uv"); var runtimeDimensions = runtime.Uniform<ShaderFloat2>("dimensions");
        var runtimeLod = ShaderTextureFootprint.MipLevel(runtime, runtimeUv, runtimeDimensions);
        var runtimeProgram = runtime.Build("runtimeFootprint", runtime.Compose(runtime.Scale(runtime.Constant(Vector3.One), runtimeLod), runtime.Constant(1f)), ShaderStage.Fragment);
        var runtimeGenerated = ShaderCompiler.Generate(runtimeProgram);
        Check("texture-footprint-runtime-guards", runtimeGenerated.Success && runtimeProgram.NativeFunctions.Single(f => f.Name == "engineTextureFootprintMip").Expression.Contains("all(dimensions>0.0)", StringComparison.Ordinal)
            && runtimeGenerated.GeneratedSource.Contains("asfloat(2143289344)", StringComparison.Ordinal),
            "Dynamic dimensions, derivative/dot overflow and nonfinite values produce a sentinel; magnification is bounded at LOD0.");
        Refuse("texture-footprint-owner", "SHADER_GRAPH_OWNER", () => { var a = new ShaderGraphBuilder(); var b = new ShaderGraphBuilder(); ShaderTextureFootprint.MipLevel(a, b.Constant(Vector2.Zero), a.Constant(Vector2.One)); });
        Refuse("texture-footprint-semantic", "SHADER_SEMANTIC_TYPE", () => { var g = new ShaderGraphBuilder(); g.Input<ShaderFloat2>("uv", ShaderSemantic.WorldPosition); });
        Refuse("texture-footprint-zero-dimensions", "TEXTURE_FOOTPRINT_DIMENSIONS", () => { var g = new ShaderGraphBuilder(); ShaderTextureFootprint.MipLevel(g, g.Constant(Vector2.Zero), g.Constant(new Vector2(0, 64))); });
        Refuse("texture-footprint-negative-dimensions", "TEXTURE_FOOTPRINT_DIMENSIONS", () => { var g = new ShaderGraphBuilder(); ShaderTextureFootprint.MipLevel(g, g.Constant(Vector2.Zero), g.Constant(new Vector2(64, -1))); });
        foreach (var stage in new[] { ShaderStage.Compute, ShaderStage.Vertex })
            Refuse("texture-footprint-program-stage-" + stage, "SHADER_DERIVATIVE_STAGE", () =>
            {
                var g = new ShaderGraphBuilder(); var value = ShaderTextureFootprint.MipLevel(g, g.Input<ShaderFloat2>("uv"), g.Constant(new Vector2(64)));
                g.Build("wrongStage", g.Compose(g.Scale(g.Constant(Vector3.One), value), g.Constant(1f)), stage);
            });
        foreach (var derivative in new[] { "ddx", "ddy" }) foreach (var stage in new[] { ShaderStage.Compute, ShaderStage.Vertex })
            Refuse("texture-footprint-native-mixed-stage-" + derivative + "-" + stage, "SHADER_DERIVATIVE_STAGE", () =>
                new ShaderGraphBuilder().RegisterNative(new("mixed", ShaderValueType.Float2, ShaderSemantic.None,
                    [new("uv", ShaderValueType.Float2)], derivative + " (uv)", [ShaderStage.Fragment, stage], ["float32"])));
    }
}
