using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// Explicit diagnostic command. The fixed authoring task uses declared CPU capabilities;
// this does not create a Device or certify those capabilities on hardware.
internal static class LiveAuthoringCpuBenchmark
{
    internal static int Run(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--engine-root") || !options.ContainsKey("--output")
            || !options.ContainsKey("--variants") || !options.ContainsKey("--cook-cache")) return 2;
        string output = Path.GetFullPath(options["--output"]), root = Path.GetFullPath(options["--engine-root"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        int rounds = int.Parse(options.GetValueOrDefault("--rounds", "3"));
        if (rounds is < 1 or > 8) return 2;
        Directory.CreateDirectory(output);
        var retired = new List<WeakReference>(); var records = new List<LiveAuthoringCpuRound>();
        string? failure = null;
        try { Measure(root, output, Path.GetFullPath(options["--variants"]),
            Path.GetFullPath(options["--cook-cache"]), rounds, records, retired); }
        catch (Exception error) { failure = error.ToString(); }
        for (int i = 0; i < 4 && retired.Any(w => w.IsAlive); i++)
        { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        var report = new LiveAuthoringCpuReport(failure is null && retired.All(w => !w.IsAlive) ? "passed" : "failed",
            "CPU-only declared Vulkan capabilities; fixed C/D/E authoring task, no GPU. First prime excluded from steady results. Cook stages are nested in Compose. End-to-end includes Begin/Restore/Export/cleanup; Source compile and module construction are separate.",
            records.ToArray(), retired.Count, retired.Count(w => w.IsAlive), failure);
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, LiveAuthoringCpuJson.Default.LiveAuthoringCpuReport));
        Console.WriteLine($"CPU authoring {report.Status}: {records.Count} rounds, live contexts {report.LiveContexts}");
        return report.Status == "passed" ? 0 : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Measure(string root, string output, string variants, string cache, int rounds,
        List<LiveAuthoringCpuRound> records, List<WeakReference> retired)
    {
        string sources = Path.Combine(output, "source"); Directory.CreateDirectory(sources);
        foreach (var name in new[] { "Scene.cs", "Pipeline.cs", "Module.cs" })
            File.Copy(Path.Combine(variants, "C", name), Path.Combine(sources, name));
        using var compiler = new RenderLiveCompiler(new[] { "Scene.cs", "Pipeline.cs", "Module.cs" }.Select(n => Path.Combine(sources, n)).ToArray(),
            "Engine.Rendering.PipelineProbe.AuthoringEvaluationModule");
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"), cache);
        var caps = new RenderDeviceCapabilities("CPU authoring fixture", "1.3", true, true, true, true, true,
            8, 256u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false, cubeSamplingSupported: true,
            origin: "cpu-fixture");
        ShaderCookCacheSnapshot? seed = null;
        string[] order = new[] { "C", "D", "E" }.Concat(Enumerable.Range(0, rounds).SelectMany(_ => new[] { "D", "E" })).ToArray();
        for (int i = 0; i < order.Length; i++)
        {
            string version = order[i];
            File.Copy(Path.Combine(variants, version, "Pipeline.cs"), Path.Combine(sources, "Pipeline.cs"), true);
            var (record, nextSeed) = Round(compiler, cooker, caps, seed, i, version, retired);
            seed = nextSeed; records.Add(record);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (LiveAuthoringCpuRound, ShaderCookCacheSnapshot) Round(RenderLiveCompiler compiler,
        ShaderDevelopmentCooker cooker, RenderDeviceCapabilities caps, ShaderCookCacheSnapshot? seed,
        int index, string version, List<WeakReference> retired)
    {
        var compiled = compiler.Compile(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("cpu-authoring-benchmark"))), requireBackgroundHandoff: true);
        if (!compiled.Succeeded || compiled.Candidate is null)
            throw new InvalidOperationException(string.Join("\n", compiled.Diagnostics.Select(d => d.Code + ": " + d.Message)));
        var candidate = compiled.Candidate; retired.Add(candidate.LoadContextWeakReference);
        try
        {
            var scene = candidate.Instance.Frame(1.6f);
            var begin = cooker.InspectCpuWork(); long allocated = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew(); cooker.BeginJob(); if (seed is not null) cooker.RestoreCache(seed);
            var profile = (candidate.Instance as IRenderLiveTargetProfile)?.Profile ?? RenderTargetProfile.WindowsDeferred;
            var buildClock = Stopwatch.StartNew();
            var build = new RenderAuthoringJob(cooker).Build(c=>RenderLiveAuthoring.Compose(candidate.Instance,c), profile, caps,
                defaultSurface: MaterialShaderAuthoring.SurfaceFragment());
            double buildMilliseconds = buildClock.Elapsed.TotalMilliseconds;
            var afterBuild = cooker.InspectCpuWork();
            if (!build.Succeeded) throw new InvalidOperationException(string.Join("\n", build.Diagnostics.Select(d => d.Code + ": " + d.Message)));
            var nextSeed = cooker.ExportCache(); cooker.BeginJob();
            double readyMilliseconds = clock.Elapsed.TotalMilliseconds;
            long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            var ready = cooker.InspectCpuWork();
            var plan = build.RequirePlan();
            // Read a number only. Reflection objects/delegates from a collectible Module
            // never enter the report, cache, worker or retained engine declaration.
            double? bake = candidate.Instance.GetType().GetProperty("LastEnvironmentBakeMilliseconds")?.GetValue(candidate.Instance) as double?;
            var descriptor = new RenderThreadRendererDescriptor(new("", "", "", "", "", "") { MaterialPrograms = build.MaterialPrograms },
                new(1920, 1080, 1920, 1080), new("") { ColorPipeline = plan });
            var snapshot = LiveDeclarationDelta.Capture(new(descriptor, new(scene, candidate.Instance.SceneId, 1), ""));
            string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
            return (new(index, version, index == 0 ? "prime" : index < 3 ? "first-change" : "warm-change",
                compiled.SourceSha256, compiled.CompileMilliseconds, compiled.InstantiationMilliseconds,
                buildMilliseconds, readyMilliseconds, allocatedBytes, bake, build.CpuTiming!, begin, afterBuild, ready,
                Hash(snapshot.Structure), Hash(snapshot.SceneStructure + snapshot.SceneValues + snapshot.ShaderReplacementScene),
                nextSeed.EntryCount, nextSeed.StorageBytes, build.ShaderInspections,
                nextSeed.ValidatedPackageEntries, nextSeed.ValidatedPackagePayloadBytes,
                nextSeed.DependencyEntries, nextSeed.DependencyPayloadBytes) { ModuleLoadTiming = compiled.ModuleLoadTiming }, nextSeed);
        }
        finally { candidate.Dispose(); }
    }
}

internal sealed record LiveAuthoringCpuRound(int Index, string Version, string Phase, string SourceSha256,
    double CompileMilliseconds, double InstantiationMilliseconds, double BuildMilliseconds,
    double ReadyMilliseconds, long AllocatedBytes, double? EnvironmentBakeMilliseconds,
    RenderAuthoringCpuTiming Timing, ShaderCookCpuObservation Before, ShaderCookCpuObservation AfterBuild,
    ShaderCookCpuObservation Ready, string PlanSha256, string SceneSha256, int SeedEntries, long SeedBytes,
    RenderAuthoredShaderInspection[] Inspections, int SeedValidatedPackageEntries,
    long SeedValidatedPackagePayloadBytes, int SeedDependencyEntries, long SeedDependencyPayloadBytes)
{
    public RenderLiveModuleLoadTiming? ModuleLoadTiming { get; init; }
}
internal sealed record LiveAuthoringCpuReport(string Status, string Scope, LiveAuthoringCpuRound[] Rounds,
    int RetiredContexts, int LiveContexts, string? Failure);
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(LiveAuthoringCpuReport))]
internal partial class LiveAuthoringCpuJson : JsonSerializerContext;
