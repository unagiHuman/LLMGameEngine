using System.Diagnostics;

namespace Engine.Rendering.Vulkan;

/// <summary>Cumulative owner elapsed-time counters. Stages include failed attempts. Cold Cook
/// includes external compiler execution; compiler and disk durations are reported separately.
/// Byte counters describe copied/exported product payload, not managed heap or GPU allocation.</summary>
public sealed record ShaderCookCpuStageObservation(string Name, long Calls, long Ticks, long Bytes);
public sealed record ShaderCookCpuObservation(int OwnerThreadId, long ClockFrequency,
    ShaderCookCpuStageObservation[] Stages, int CookCount, int MemoryCacheHits, int CompilerStarts,
    int CompilerVerifications, double CompilerMilliseconds, double CompilerVerificationMilliseconds,
    int PersistentCacheHits, int PersistentCacheMisses, int PersistentCacheRejected,
    int PersistentCacheWrites, int PersistentCacheWriteFailures, double PersistentCacheReadMilliseconds,
    double PersistentCacheWriteMilliseconds, string? PersistentCacheLastDiagnostic,
    int ValidatedPackageReceipts, long ValidatedPackageReceiptPayloadBytes, long ValidatedPackageBudgetFallbacks,
    int DependencyEntries, long DependencyPayloadBytes, long DependencyBudgetFallbacks);

public sealed partial class ShaderDevelopmentCooker
{
    private enum CookCpuStage { Dependency, MemoryLoad, RestoredLoad, ProductExport, ColdCook, SnapshotExport, SnapshotRestore, BeginJob, MemoryReuse, RestoredReuse, DependencyGenerate, DependencyReuse, DiskLookup, DiskValidation, StartupDependency, StartupValidationReuse }
    private static readonly string[] cpuStageNames = ["dependency", "memory-load", "restored-load", "product-export",
        "cold-cook", "snapshot-export", "snapshot-restore", "begin-job", "memory-reuse", "restored-reuse", "dependency-generate", "dependency-reuse", "disk-lookup", "disk-validation", "startup-dependency", "startup-validation-reuse"];
    private readonly long[] cpuStageCalls = new long[cpuStageNames.Length];
    private readonly long[] cpuStageTicks = new long[cpuStageNames.Length];
    private readonly long[] cpuStageBytes = new long[cpuStageNames.Length];

    /// <summary>Take an isolated cumulative receipt on this cooker's owner. BeginJob and explicit
    /// cache release retain these counters, so before/after observations include phase boundaries.</summary>
    public ShaderCookCpuObservation InspectCpuWork()
    {
        Own();
        return new(owner, Stopwatch.Frequency, cpuStageNames.Select((name, i) =>
            new ShaderCookCpuStageObservation(name, cpuStageCalls[i], cpuStageTicks[i], cpuStageBytes[i])).ToArray(),
            CookCount, CacheHits, CompilerStarts, CompilerVerifications, CompilerMilliseconds, CompilerVerificationMilliseconds,
            PersistentCacheHits, PersistentCacheMisses, PersistentCacheRejected, PersistentCacheWrites,
            PersistentCacheWriteFailures, PersistentCacheReadMilliseconds, PersistentCacheWriteMilliseconds,
            PersistentCacheLastDiagnostic, validatedCookPackages.Count, validatedCookPackageBytes, validatedCookPackageBudgetFallbacks,
            dependencyReceipts.Count, dependencyPayloadBytes, dependencyBudgetFallbacks);
    }

    private CookCpuMeasurement MeasureCpu(CookCpuStage stage) => new(this, stage);
    private readonly struct CookCpuMeasurement : IDisposable
    {
        private readonly ShaderDevelopmentCooker cooker;
        private readonly CookCpuStage stage;
        private readonly long start;
        internal CookCpuMeasurement(ShaderDevelopmentCooker cooker, CookCpuStage stage)
        { this.cooker = cooker; this.stage = stage; start = Stopwatch.GetTimestamp(); }
        public void Dispose()
        { int i = (int)stage; cooker.cpuStageCalls[i]++; cooker.cpuStageTicks[i] += Stopwatch.GetTimestamp() - start; }
    }

    private T LoadCookPackage<T>(IReadOnlyDictionary<string, byte[]> files,
        Func<IReadOnlyDictionary<string, byte[]>, T> load, bool restored = false)
    {
        using var measurement = MeasureCpu(restored ? CookCpuStage.RestoredLoad : CookCpuStage.MemoryLoad);
        return load(files);
    }
    private Dictionary<string, byte[]> ExportCookProduct<T>(T product, Func<T, Dictionary<string, byte[]>> export)
    {
        using var measurement = MeasureCpu(CookCpuStage.ProductExport);
        var files = export(product);
        cpuStageBytes[(int)CookCpuStage.ProductExport] += files.Values.Sum(bytes => (long)bytes.Length);
        return files;
    }
}
