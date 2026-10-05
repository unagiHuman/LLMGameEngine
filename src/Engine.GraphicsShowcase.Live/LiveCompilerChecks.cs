using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering.Live;

namespace Engine.Rendering.PipelineProbe;

internal static class LiveCompilerChecks
{
    internal static int Run(string directory)
    {
        directory = Path.GetFullPath(directory); if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory); var report = new LiveCompilerCheckReport();
        var retired = new List<WeakReference>();
        try
        {
            Exercise(directory, report, retired);
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
            report.LiveContexts = retired.Count(w => w.IsAlive);
            Check(report, report.LiveContexts == 0, "all candidate contexts unloaded"); report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); }
        File.WriteAllText(Path.Combine(directory, "report.json"), JsonSerializer.Serialize(report, LiveJson.Default.LiveCompilerCheckReport));
        Console.WriteLine($"Live compiler: {report.Status}, {report.Checks.Count} checks, warm {string.Join(", ", report.WarmCompileMilliseconds.Select(v => v.ToString("F1")))} ms");
        return report.Status == "passed" ? 0 : 1;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Exercise(string directory, LiveCompilerCheckReport report, List<WeakReference> retired)
    {
        string path = Path.Combine(directory, "Module.cs"); File.WriteAllText(path, Source("old"));
        using var compiler = new RenderLiveCompiler([path], "LiveProbe");
        var first = compiler.Compile("first"); Check(report, first.Succeeded && first.Candidate is not null, "initial standard C# compiled");
        using var old = first.Candidate!; retired.Add(old.LoadContextWeakReference);
        Check(report, Marker(old) == "old", "initial method executes shared contracts");
        int emits = compiler.EmitCount, parses = compiler.ParseCount;
        var same = compiler.Compile("new identity"); Check(report, same.Succeeded && same.EmitReused && compiler.EmitCount == emits && compiler.ParseCount == parses, "same bytes skips parse and emit");
        using var sameModule = same.Candidate!; retired.Add(sameModule.LoadContextWeakReference);
        Check(report, sameModule.ModuleVersionId == old.ModuleVersionId && !ReferenceEquals(sameModule.Instance, old.Instance), "cached image still creates isolated candidate");
        File.WriteAllText(path, Source("edited", "private readonly int value = 42;"));
        var edited = compiler.Compile("edited"); Check(report, edited.Succeeded && edited.Candidate is not null, "new field and method edit supported");
        using var changed = edited.Candidate!; retired.Add(changed.LoadContextWeakReference); report.WarmCompileMilliseconds.Add(edited.CompileMilliseconds);
        Check(report, Marker(changed) == "edited42" && Marker(old) == "old", "candidate and prior code remain independent");
        File.WriteAllText(path, Source("syntax") + "invalid C#");
        var syntax = compiler.Compile("invalid"); report.WarmCompileMilliseconds.Add(syntax.CompileMilliseconds);
        Check(report, !syntax.Succeeded && syntax.Candidate is null && syntax.Diagnostics.Any(d => d.File == path && d.Line > 0 && d.Code.StartsWith("CS", StringComparison.Ordinal)), "syntax diagnostic carries exact file and line");
        Check(report, Marker(changed) == "edited42" && Marker(old) == "old", "syntax failure preserves both accepted candidates");
        File.WriteAllText(path, Source("ctor").Replace("public LiveProbe(string identity) { }", "public LiveProbe(string identity) { throw new InvalidOperationException(\"ctor failure\"); }", StringComparison.Ordinal));
        var constructor = compiler.Compile("ctor"); report.WarmCompileMilliseconds.Add(constructor.CompileMilliseconds);
        Check(report, !constructor.Succeeded && constructor.Candidate is null && constructor.RejectedLoadContext is not null, "constructor failure retires its private context");
        if (constructor.RejectedLoadContext is not null) retired.Add(constructor.RejectedLoadContext);
        File.WriteAllText(path, Source("restored")); var restored = compiler.Compile("restored");
        Check(report, restored.Succeeded && restored.Candidate is not null, "compiler recovers after failed edits");
        using var final = restored.Candidate!; retired.Add(final.LoadContextWeakReference); report.WarmCompileMilliseconds.Add(restored.CompileMilliseconds);
        Check(report, Marker(final) == "restored", "restored method executes");
        report.ParseCount = compiler.ParseCount; report.EmitCount = compiler.EmitCount;
    }
    private static string Source(string marker, string field = "") => $$"""
        using Engine.Rendering;
        using Engine.Rendering.Vulkan;
        using Engine.Rendering.Live;
        public sealed class LiveProbe : IRenderLiveModule {
          public string SceneId => "probe";
          {{field}}
          public LiveProbe(string identity) { }
          public RenderSceneFrame Frame(float elapsed) => throw new InvalidOperationException("{{marker}}"{{(field.Length > 0 ? " + value" : "")}});
          public RenderColor Compose(RenderAuthoringComposer composer) => throw new InvalidOperationException("unused");
        }
        """;
    private static string Marker(RenderLiveCandidate candidate)
    { try { candidate.Instance.Frame(0); throw new Exception("EXPECTED_MARKER_EXCEPTION"); } catch (InvalidOperationException error) { return error.Message; } }
    private static void Check(LiveCompilerCheckReport report, bool condition, string name)
    { if (!condition) throw new InvalidOperationException(name); report.Checks.Add(name); }
}
internal sealed class LiveCompilerCheckReport
{
    public string Status { get; set; } = "failed";
    public List<string> Checks { get; set; } = [];
    public List<double> WarmCompileMilliseconds { get; set; } = [];
    public int ParseCount { get; set; }
    public int EmitCount { get; set; }
    public int LiveContexts { get; set; }
    public string? Failure { get; set; }
}
