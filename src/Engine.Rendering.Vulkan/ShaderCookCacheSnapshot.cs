using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>An immutable, bounded copy of one development job's Cook products. It carries no
/// compiler, authoring actor or runtime owner. Product bytes remain private and may be shared
/// between owner threads. Bytes without a validated receipt pass ordinary byte/IR checks;
/// immutable validated receipts are reused after exact dependency matching.</summary>
public sealed class ShaderCookCacheSnapshot
{
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, byte[]>>> families;
    private readonly Dictionary<string, ShaderCookValidatedPackageReceipt> receipts;
    private readonly Dictionary<string, ShaderCookDependencyReceipt> dependencies;
    public string Recipe { get; }
    private readonly ShaderCookCacheBudget budget;
    public string DependencyRecipe { get; }
    public ShaderCookReflectionEncoding ReflectionEncoding { get; }
    public int EntryCount { get; }
    public long StorageBytes { get; }
    /// <summary>Validated decoded packages shared by exact-key reuse. Their accounted payload
    /// has a separate bound using the job's cache entry and byte limits. This excludes managed object/node overhead.</summary>
    public int ValidatedPackageEntries { get; }
    public long ValidatedPackagePayloadBytes { get; }
    /// <summary>Successful static generation descriptors. Separate 32-entry/4-MiB logical
    /// UTF-16 payload bound; object/dictionary overhead is not a measured heap cap.</summary>
    public int DependencyEntries { get; }
    public long DependencyPayloadBytes { get; }

    internal ShaderCookCacheSnapshot(string recipe, ShaderCookReflectionEncoding encoding,ShaderCookCacheBudget budget,
        IReadOnlyDictionary<string, ShaderCookValidatedPackageReceipt> validated,
        IReadOnlyDictionary<string, ShaderCookDependencyReceipt> generatedDependencies,
        params (string Name, Dictionary<string, Dictionary<string, byte[]>> Entries)[] source)
    {
        this.budget=budget;Recipe = recipe; ReflectionEncoding = encoding; DependencyRecipe = ShaderDevelopmentCooker.DependencyRecipe;
        EntryCount = source.Sum(f => f.Entries.Count);
        StorageBytes = source.Sum(f => f.Entries.Values.Sum(files => files.Values.Sum(bytes => (long)bytes.Length)));
        ValidateBudget();
        families = source.ToDictionary(f => f.Name, f => f.Entries.ToDictionary(p => p.Key,
            p => p.Value.ToDictionary(file => file.Key, file => file.Value.ToArray(), StringComparer.Ordinal),
            StringComparer.Ordinal), StringComparer.Ordinal);
        // Immutable dictionary envelope. Receipts contain only immutable sealed engine packages;
        // no lazy validation or writes take place on this cross-thread snapshot.
        receipts = validated.Where(p => families[p.Value.Family].ContainsKey(p.Value.DependencyKey))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        ValidatedPackageEntries = receipts.Count;
        ValidatedPackagePayloadBytes = receipts.Values.Sum(p => p.PayloadBytes);
        dependencies = generatedDependencies.Where(p => families.TryGetValue(p.Value.Family, out var family)
            && family.ContainsKey(p.Value.DependencyKey)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        DependencyEntries = dependencies.Count;
        DependencyPayloadBytes = dependencies.Values.Sum(p => p.PayloadBytes);
        ValidateBudget();
    }

    internal void ValidateBudget()
    {
        if (EntryCount > budget.MemoryEntries)
            throw CapacityError(EntryCount, budget.MemoryEntries);
        if (StorageBytes > budget.MemoryBytes)
            throw new RenderContractException("AUTHORING_COOK_CACHE_BYTES");
        if (ValidatedPackageEntries > budget.MemoryEntries
            || ValidatedPackagePayloadBytes > budget.MemoryBytes)
            throw new RenderContractException("AUTHORING_COOK_RECEIPT_CAPACITY");
        if (DependencyEntries > ShaderDevelopmentCooker.MaximumDependencyEntries
            || DependencyPayloadBytes > ShaderDevelopmentCooker.MaximumDependencyPayloadBytes)
            throw new RenderContractException("AUTHORING_COOK_DEPENDENCY_CAPACITY");
    }

    internal static RenderContractException CapacityError(int requested, int limit)
        => new("AUTHORING_COOK_CACHE_CAPACITY",
            $"The shader Cook cache needs {requested} distinct shader entries; its limit is {limit}. " +
            "Reuse materials and shader layouts, and vary colors or other uniform values instead of creating shader variants.");

    internal bool TryLoad<T>(string family, string key, Func<IReadOnlyDictionary<string, byte[]>, T> load,
        out T? product) where T : class
    {
        product = null;
        if (!families[family].TryGetValue(key, out var files)) return false;
        product = load(files); return true;
    }
    internal bool TryReuse<T>(string family, string key, out T? product) where T : class
    {
        product = null;
        return receipts.TryGetValue(family + ":" + key, out var receipt) && receipt.TryGet(family, key, out product);
    }
    internal bool TryDependency(string request, out ShaderCookDependencyReceipt? receipt)
        => dependencies.TryGetValue(request, out receipt);
}

public sealed partial class ShaderDevelopmentCooker
{
    private ShaderCookCacheSnapshot? restoredCookCache;

    /// <summary>Copy only the products actually used by the current job. This does not reset
    /// cache entries, counters or the verified compiler. The returned object exposes no bytes.</summary>
    public ShaderCookCacheSnapshot ExportCache()
    {
        Own(); using var measurement = MeasureCpu(CookCpuStage.SnapshotExport);
        var snapshot = new ShaderCookCacheSnapshot(CookRecipe, ReflectionEncoding,CacheBudget, validatedCookPackages, dependencyReceipts, ("post", postCache), ("material", materialCache),
            ("gbuffer", gBufferCache), ("gbuffer-lighting", gBufferLightingCache));
        cpuStageBytes[(int)CookCpuStage.SnapshotExport] += snapshot.StorageBytes;
        return snapshot;
    }

    /// <summary>Use a previous bounded job as an exact-key source, independently of disk-cache
    /// capacity. Only requested products enter the current job cache, within its entry and byte limits.
    /// The immutable source retains its own limits. Validated decoded receipt payload is separately bounded and
    /// reported; object/node overhead is not a measured heap cap. BeginJob (including
    /// an explicit ReleaseCookCache phase) drops this source; restore after beginning the next job.</summary>
    public void RestoreCache(ShaderCookCacheSnapshot snapshot)
    {
        Own(); using var measurement = MeasureCpu(CookCpuStage.SnapshotRestore); ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Recipe != CookRecipe || snapshot.ReflectionEncoding != ReflectionEncoding
            || snapshot.DependencyRecipe != DependencyRecipe)
            throw new RenderContractException("AUTHORING_COOK_CACHE_RECIPE");
        snapshot.ValidateBudget();
        restoredCookCache = snapshot;
    }

    private bool TryRestoredCookCache<T>(string family, string key,
        Dictionary<string, Dictionary<string, byte[]>> current,
        Func<IReadOnlyDictionary<string, byte[]>, T> load, Func<T, bool> matchesRequest,
        Func<T, Dictionary<string, byte[]>> export, out T? product, string? subject = null) where T : class
    {
        product = null;
        if (restoredCookCache is null) return false;
        T? restored;
        if (restoredCookCache.TryReuse(family, key, out restored))
        {
            using var measurement = MeasureCpu(CookCpuStage.RestoredReuse);
            if (!matchesRequest(restored!)) throw new RenderContractException("AUTHORING_COOK_CACHE_DEPENDENCY");
        }
        else
        {
            if (!restoredCookCache.TryLoad(family, key, files => LoadCookPackage(files, load, restored: true), out restored)) return false;
            if (!matchesRequest(restored!)) throw new RenderContractException("AUTHORING_COOK_CACHE_DEPENDENCY");
        }
        // A previous job may use every slot. Only this job's requested subset counts against
        // Capacity, so one replacement can displace an unused previous key without eviction.
        Capacity(subject); var files = ExportCookProduct(restored!, export);
        Store(current, key, files, subject); RetainCookPackage(family, key, restored!, files); CacheHits++; product = restored; return true;
    }
}
