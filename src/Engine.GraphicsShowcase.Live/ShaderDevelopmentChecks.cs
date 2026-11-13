using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering.Live;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Focused development-worker probe. Preparation is not GPU installation or Present.</summary>
internal static class ShaderDevelopmentChecks
{
    internal static int Run(string root, string output)
    {
        output = Path.GetFullPath(output); root = Path.GetFullPath(root);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new ShaderDevelopmentCheckReport(); var retired = new List<WeakReference>();
        try
        {
            Exercise(root, output, report, retired);
            ExerciseMaterial(root, output, report, retired);
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
            report.LiveContexts = retired.Count(x => x.IsAlive);
            Check(report, report.LiveContexts == 0, "retired candidate contexts unload");
            report.Status = "passed";
        }
        catch (Exception error) { report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, ShaderDevelopmentCheckJson.Default.ShaderDevelopmentCheckReport));
        Console.WriteLine($"Shader development preparation: {report.Status}; {report.Checks.Count} checks");
        return report.Status == "passed" ? 0 : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ExerciseMaterial(string root, string output, ShaderDevelopmentCheckReport report, List<WeakReference> retired)
    {
        string file = Path.Combine(output, "MaterialModule.cs");
        string example = File.ReadAllText(Path.Combine(root, "assets/showcase/shader-development/MaterialModule.cs.txt"));
        if (!example.Contains("graph.Constant(.1f)", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("SHADER_DEV_MATERIAL_FIXTURE");
        File.WriteAllText(file, example);
        using var service = new ShaderDevelopmentReload(file, "MaterialModule", root, Path.Combine(output, "material-cook"),
            Path.Combine(output, "material-cache"), ShaderDevelopmentKind.Material);
        service.Ready.GetAwaiter().GetResult();
        ShaderDevelopmentResult Get(string text, string label)
        {
            File.WriteAllText(file, text);
            var result = service.RequestAsync(file).GetAwaiter().GetResult();
            if (result.RetiredContext is not null) retired.Add(result.RetiredContext);
            report.Timings.Add(new(label, result.Prepared, result.Code, result.Timing.TotalMilliseconds,
                result.Timing.CSharpMilliseconds, result.Timing.ModuleLoadMilliseconds, result.Timing.AuthoringMilliseconds,
                result.Timing.CookMilliseconds, result.Timing.CompilerMilliseconds, result.Timing.CompilerStarts, result.Timing.DiskHits));
            return result;
        }
        var first = Get(example, "material-initial");
        Check(report, first.Prepared && first.Material is not null, "initial Material Shader prepared");
        for (int i = 1; i <= 5; i++)
        {
            var next = Get(example.Replace(".1f", $".{10+i}f", StringComparison.Ordinal), "material-edit-" + i);
            Check(report, next.Prepared && next.Material is not null && next.Material.Manifest.CacheKey != first.Material!.Manifest.CacheKey,
                "edited source builds a distinct Material Shader " + i);
        }
        var reverted = Get(example, "material-revert");
        Check(report, reverted.Prepared && reverted.Material?.Manifest.CacheKey == first.Material!.Manifest.CacheKey
            && reverted.Timing.DiskHits > 0 && reverted.Timing.CompilerStarts == 0, "material revert uses the validated disk product");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Exercise(string root, string output, ShaderDevelopmentCheckReport report, List<WeakReference> retired)
    {
        string file = Path.Combine(output, "PostModule.cs");
        File.WriteAllText(file, Source(".50f"));
        using var service = new ShaderDevelopmentReload(file, "PostModule", root, Path.Combine(output, "cook"),
            Path.Combine(output, "cache"), ShaderDevelopmentKind.Color);
        service.Ready.GetAwaiter().GetResult();
        ShaderDevelopmentResult Get(string text, string label)
        {
            File.WriteAllText(file, text);
            var result = service.RequestAsync(file).GetAwaiter().GetResult();
            if (result.RetiredContext is not null) retired.Add(result.RetiredContext);
            report.Timings.Add(new(label, result.Prepared, result.Code, result.Timing.TotalMilliseconds,
                result.Timing.CSharpMilliseconds, result.Timing.ModuleLoadMilliseconds, result.Timing.AuthoringMilliseconds,
                result.Timing.CookMilliseconds, result.Timing.CompilerMilliseconds, result.Timing.CompilerStarts, result.Timing.DiskHits));
            return result;
        }
        var first = Get(Source(".50f"), "initial");
        Check(report, first.Prepared && first.Color is not null, "initial Color Shader prepared");
        for (int i = 1; i <= 5; i++)
        {
            var next = Get(Source($".{50+i}f"), "edit-" + i);
            Check(report, next.Prepared && next.Color is not null && next.Color.Manifest.CacheKey != first.Color!.Manifest.CacheKey,
                "edited source builds a distinct Color Shader " + i);
        }
        var reverted = Get(Source(".50f"), "revert");
        Check(report, reverted.Prepared && reverted.Color?.Manifest.CacheKey == first.Color!.Manifest.CacheKey
            && reverted.Timing.DiskHits > 0 && reverted.Timing.CompilerStarts == 0, "revert uses the validated disk product");
        var syntax = Get(Source(".50f") + "\nnot valid C#", "csharp-error");
        Check(report, !syntax.Prepared && syntax.Code == "SHADER_DEV_CSHARP_FAILED"
            && syntax.Diagnostics.Any(x => x.File == file && x.Line > 0 && x.Code.StartsWith("CS", StringComparison.Ordinal)),
            "C# diagnostic contains the changed file and line");
        var invalid = Get(Source(".50f").Replace("\"color\"", "\"unsupportedInput\"", StringComparison.Ordinal), "shader-error");
        Check(report, !invalid.Prepared && invalid.Diagnostics.Any(x => x.File == file), "invalid Shader is rejected with source file");
        var recovered = Get(Source(".50f"), "recover");
        Check(report, recovered.Prepared && recovered.Color?.Manifest.CacheKey == first.Color!.Manifest.CacheKey,
            "valid source recovers after failed candidates");
    }

    private static string Source(string factor) => $$"""
        using Engine.Rendering;
        using Engine.Rendering.Live;
        public sealed class PostModule : IShaderDevelopmentModule {
          public PostModule(string identity) { }
          public ShaderProgram BuildShader() {
            var graph = new ShaderGraphBuilder();
            var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
            return graph.Build("shaderDevExample", graph.Scale(color, graph.Constant({{factor}})));
          }
        }
        """;

    private static void Check(ShaderDevelopmentCheckReport report, bool passed, string name)
    { if (!passed) throw new InvalidOperationException(name); report.Checks.Add(name); }
}

internal sealed class ShaderDevelopmentCheckReport
{
    public string Status { get; set; } = "failed";
    public string? Failure { get; set; }
    public List<string> Checks { get; set; } = [];
    public List<ShaderDevelopmentCheckTiming> Timings { get; set; } = [];
    public int LiveContexts { get; set; }
}
internal sealed record ShaderDevelopmentCheckTiming(string Name, bool Prepared, string? Code, double TotalMs,
    double CSharpMs, double ModuleMs, double AuthorMs, double CookMs, double CompilerMs, int CompilerStarts, int DiskHits);
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ShaderDevelopmentCheckReport))]
internal partial class ShaderDevelopmentCheckJson : JsonSerializerContext;
