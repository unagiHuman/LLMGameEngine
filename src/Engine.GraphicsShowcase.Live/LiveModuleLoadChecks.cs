using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering.Live;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Limited checks for fresh candidate construction and shared host dependency loading.
/// No Compose, Cook, frame rendering or GPU is performed.</summary>
internal static class LiveModuleLoadChecks
{
    internal static int Run(string output)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new LiveModuleLoadCheckReport();
        var retired = new List<WeakReference>();
        try { Exercise(output, report, retired); }
        catch (Exception error) { report.Failure = error.ToString(); }
        // Exercise has returned, so candidate Types and constructor exceptions are no longer
        // live locals on its stack. The report keeps only immutable timing/diagnostic DTOs.
        for (int i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        report.RetiredContexts = retired.Count;
        report.LiveContexts = retired.Count(context => context.IsAlive);
        if (report.Failure is null)
        {
            try { Check(report, report.LiveContexts == 0, "all successful and rejected contexts retire"); report.Status = "passed"; }
            catch (Exception error) { report.Failure = error.ToString(); }
        }
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report,
            LiveModuleLoadCheckJson.Default.LiveModuleLoadCheckReport));
        Console.WriteLine($"Module load {report.Status}: {report.Checks.Count} checks, {report.RetiredContexts} contexts, {report.LiveContexts} live");
        return report.Status == "passed" ? 0 : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Exercise(string output, LiveModuleLoadCheckReport report, List<WeakReference> retired)
    {
        string source = Path.Combine(output, "Module.cs"), events = Path.Combine(output, "constructor-events.txt");
        File.WriteAllText(source, Source(events, background: true));
        using var compiler = new RenderLiveCompiler([source], "ModuleLoadProbe");
        var first = compiler.Compile("first", requireBackgroundHandoff: true);
        Record(report, retired, "first", first); using var old = first.Candidate;
        Check(report, first.Succeeded && old is not null, "marked ordinary C# candidate loads");
        int emits = compiler.EmitCount, parses = compiler.ParseCount;
        var second = compiler.Compile("second", requireBackgroundHandoff: true);
        Record(report, retired, "same-emission", second); using var fresh = second.Candidate;
        Check(report, second.Succeeded && fresh is not null && second.EmitReused
            && compiler.EmitCount == emits && compiler.ParseCount == parses, "second identity uses the same emission");
        Check(report, !ReferenceEquals(old!.Instance, fresh!.Instance)
            && !ReferenceEquals(old.LoadContextWeakReference.Target, fresh.LoadContextWeakReference.Target)
            && old.ModuleVersionId == fresh.ModuleVersionId, "same PE creates independent instances and collectible contexts");
        Check(report, File.ReadAllLines(events).SequenceEqual(["first", "second"])
            && Marker(old) == "first" && Marker(fresh) == "second", "constructor executes for both new identities and preserves old state");
        CheckTiming(report, first, "first"); CheckTiming(report, second, "same-emission");
        Check(report, second.ModuleLoadTiming!.SharedAssemblyHits > 0
            && second.ModuleLoadTiming.DependencyResolutionCalls
                == second.ModuleLoadTiming.SharedAssemblyHits + second.ModuleLoadTiming.DefaultResolverLoads,
            "fresh context resolves shared host assemblies through the exact-identity cache");

        // A constructor with visible effects must never execute before the explicit background
        // marker check. Retrying its successful emission on Main still runs a new constructor.
        File.WriteAllText(source, Source(events, background: false));
        var unmarked = compiler.Compile("blocked", requireBackgroundHandoff: true);
        Record(report, retired, "unmarked", unmarked);
        Check(report, !unmarked.Succeeded && unmarked.Candidate is null && unmarked.RejectedLoadContext is not null
            && unmarked.Diagnostics.Any(d => d.Code == "LIVE_BACKGROUND_HANDOFF_NOT_DECLARED")
            && unmarked.ModuleLoadTiming?.ConstructorInvocationMilliseconds == 0
            && File.ReadAllLines(events).SequenceEqual(["first", "second"]),
            "background rejection precedes constructor effects and reports the current load stages");
        CheckTiming(report, unmarked, "unmarked");

        var failureOne = compiler.Compile("failure-one");
        Record(report, retired, "constructor-failure-one", failureOne);
        var failureTwo = compiler.Compile("failure-two");
        Record(report, retired, "constructor-failure-two", failureTwo);
        Check(report, ConstructorFailure(failureOne, "failure-one") && ConstructorFailure(failureTwo, "failure-two")
            && failureOne.EmitReused && failureTwo.EmitReused
            && File.ReadAllLines(events).SequenceEqual(["first", "second", "failure-one", "failure-two"]),
            "failed constructors execute afresh with exact current identity diagnostics");
        CheckTiming(report, failureOne, "constructor-failure-one");
        CheckTiming(report, failureTwo, "constructor-failure-two");
        Check(report, Marker(old) == "first" && Marker(fresh) == "second", "failed candidates leave both accepted instances intact");
        report.ParseCount = compiler.ParseCount; report.EmitCount = compiler.EmitCount;
    }

    private static bool ConstructorFailure(RenderLiveCompilationResult result, string identity)
        => !result.Succeeded && result.Candidate is null && result.RejectedLoadContext is not null
            && result.Diagnostics.Any(d => d.Code == "LIVE_MODULE_CONSTRUCTOR_FAILED"
                && d.Message == "InvalidOperationException: ctor:" + identity)
            && result.ModuleLoadTiming is { ConstructorInvocationMilliseconds: > 0 };

    private static void CheckTiming(LiveModuleLoadCheckReport report, RenderLiveCompilationResult result, string label)
    {
        var timing = result.ModuleLoadTiming;
        Check(report, timing is not null && new[] { timing.ContextCreationMilliseconds, timing.AssemblyLoadMilliseconds,
            timing.TypeValidationMilliseconds, timing.ConstructorLookupMilliseconds, timing.ConstructorInvocationMilliseconds,
            timing.CandidateCreationMilliseconds, timing.RejectedRetirementMilliseconds, timing.DependencyResolutionMilliseconds,
            timing.TotalMilliseconds }.All(value => double.IsFinite(value) && value >= 0)
            && timing.TotalMilliseconds == result.InstantiationMilliseconds
            && timing.SharedAssemblyCacheEntries is >= 0 and <= RenderLiveCompiler.MaximumSharedAssemblyEntries,
            label + " has finite current load timing and bounded host cache");
        // Resolver work occurs inside load/validation/invocation; it is deliberately excluded
        // from this disjoint-stage sum rather than added to the reported total a second time.
        double sum = timing!.ContextCreationMilliseconds + timing.AssemblyLoadMilliseconds + timing.TypeValidationMilliseconds
            + timing.ConstructorLookupMilliseconds + timing.ConstructorInvocationMilliseconds
            + timing.CandidateCreationMilliseconds + timing.RejectedRetirementMilliseconds;
        Check(report, sum <= timing.TotalMilliseconds + .5, label + " stage accounting keeps resolver time nested");
    }

    private static void Record(LiveModuleLoadCheckReport report, List<WeakReference> retired,
        string name, RenderLiveCompilationResult result)
    {
        if (result.Candidate is { } candidate) retired.Add(candidate.LoadContextWeakReference);
        if (result.RejectedLoadContext is { } rejected) retired.Add(rejected);
        report.Observations.Add(new(name, result.Succeeded, result.EmitReused, result.CompileMilliseconds,
            result.InstantiationMilliseconds, result.ModuleLoadTiming, [.. result.Diagnostics]));
    }

    private static string Marker(RenderLiveCandidate candidate)
    {
        try { candidate.Instance.Frame(0); throw new InvalidOperationException("MISSING_MARKER"); }
        catch (InvalidOperationException error) { return error.Message; }
    }
    private static void Check(LiveModuleLoadCheckReport report, [DoesNotReturnIf(false)] bool condition, string name)
    { if (!condition) throw new InvalidOperationException(name); report.Checks.Add(name); }

    private static string Source(string events, bool background) => $$"""
        using Engine.Rendering;
        using Engine.Rendering.Vulkan;
        using Engine.Rendering.Live;
        public sealed class ModuleLoadProbe : {{(background ? "IRenderLiveBackgroundModule" : "IRenderLiveModule")}}
        {
          private readonly string identity;
          public string SceneId => "module-load-probe";
          public ModuleLoadProbe(string value)
          {
            File.AppendAllText({{Literal(events)}}, value + "\n");
            identity = value;
            if (value.StartsWith("failure-", StringComparison.Ordinal)) throw new InvalidOperationException("ctor:" + value);
          }
          public RenderSceneFrame Frame(float elapsed) => throw new InvalidOperationException(identity);
          public RenderColor Compose(RenderAuthoringComposer composer) => throw new InvalidOperationException("unused");
        }
        """;
    private static string Literal(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}

internal sealed class LiveModuleLoadCheckReport
{
    public string Status { get; set; } = "failed";
    public string Scope { get; set; } = "Fresh module loading only; no Compose/Cook/GPU. Resolver time is nested; shared entries are host noncollectible assemblies.";
    public List<string> Checks { get; set; } = [];
    public List<LiveModuleLoadCheckObservation> Observations { get; set; } = [];
    public int ParseCount { get; set; }
    public int EmitCount { get; set; }
    public int RetiredContexts { get; set; }
    public int LiveContexts { get; set; }
    public string? Failure { get; set; }
}
internal sealed record LiveModuleLoadCheckObservation(string Name, bool Succeeded, bool EmitReused,
    double CompileMilliseconds, double InstantiationMilliseconds, RenderLiveModuleLoadTiming? Timing,
    RenderLiveDiagnostic[] Diagnostics);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(LiveModuleLoadCheckReport))]
internal partial class LiveModuleLoadCheckJson : JsonSerializerContext { }
