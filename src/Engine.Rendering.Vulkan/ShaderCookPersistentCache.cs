using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One external compiler invocation; elapsed time includes process startup and reflection output.</summary>
public sealed record ShaderCookCompilerTiming(string EntryPoint, string Stage, string SourceFile, double Milliseconds);

public sealed partial class ShaderDevelopmentCooker
{
    private const string OversizeNoticeKey = "Engine.Rendering.Vulkan.ShaderCookPersistentCache.FileLimitNotice.v1";
    private readonly ShaderCookDiskCache? persistentCache;
    private VerifiedShaderCompiler? compilerSnapshot;
    private bool disposed;
    /// <summary>Actual full toolchain byte verifications, deferred until new compilation is needed.
    /// Opt-in persistent jobs retain verified tool read locks until Dispose; validated disk hits
    /// use their owned products without acquiring or trusting installed tool bytes.</summary>
    public int CompilerVerifications { get; private set; }
    /// <summary>Actual Slang process starts, including any compilation which subsequently fails.</summary>
    public int CompilerStarts { get; private set; }
    public double CompilerMilliseconds { get; private set; }
    public double CompilerVerificationMilliseconds { get; private set; }
    private long spirvPostprocessTicks;
    /// <summary>Time spent checking and finalizing compiler output, summed across entries.</summary>
    public double SpirvPostprocessMilliseconds => Stopwatch.GetElapsedTime(0, Interlocked.Read(ref spirvPostprocessTicks)).TotalMilliseconds;
    private void RecordSpirvPostprocess(long ticks) => Interlocked.Add(ref spirvPostprocessTicks, ticks);
    /// <summary>Validated disk hits. CacheHits retains its existing in-instance memory hit meaning.</summary>
    public int PersistentCacheHits { get; private set; }
    public int PersistentCacheMisses { get; private set; }
    public int PersistentCacheRejected { get; private set; }
    public int PersistentCacheWrites { get; private set; }
    public int PersistentCacheWriteFailures { get; private set; }
    /// <summary>Products not persisted because an individual file exceeds the explicitly selected cache budget.</summary>
    public int PersistentCacheOversizeWrites { get; private set; }
    /// <summary>The latest file-budget diagnostic, retained even if a later cache operation fails for another reason.</summary>
    public string? PersistentCacheLastOversizeDiagnostic { get; private set; }
    public double PersistentCacheReadMilliseconds { get; private set; }
    public double PersistentCacheWriteMilliseconds { get; private set; }
    public string? PersistentCacheLastDiagnostic { get; private set; }

#if SHADER_DEVELOPMENT_WORKER
    private void CompilerStarted() { lock (compilerTimings) CompilerStarts++; }
#else
    private void CompilerStarted() => CompilerStarts++;
#endif
    private readonly List<ShaderCookCompilerTiming> compilerTimings = [];
#if SHADER_DEVELOPMENT_WORKER
    public long CompilerCompletions { get; private set; }
#endif
    /// <summary>At most the most recent 256 invocations, including failed attempts.</summary>
    public ShaderCookCompilerTiming[] InspectCompilerTimings()
    {
        Own();
#if SHADER_DEVELOPMENT_WORKER
        lock (compilerTimings) return compilerTimings.ToArray();
#else
        return compilerTimings.ToArray();
#endif
    }
    private void CompilerCompleted(double milliseconds,string entry,string stage,string source)
    {
#if SHADER_DEVELOPMENT_WORKER
        lock (compilerTimings)
        {
            CompilerMilliseconds += milliseconds;
            CompilerCompletions++;
            if (compilerTimings.Count == 256) compilerTimings.RemoveAt(0);
            compilerTimings.Add(new(entry,stage,Path.GetRelativePath(outputRoot,source).Replace('\\','/'),milliseconds));
        }
#else
        CompilerMilliseconds += milliseconds;
        if (compilerTimings.Count == 256) compilerTimings.RemoveAt(0);
        compilerTimings.Add(new(entry,stage,Path.GetRelativePath(outputRoot,source).Replace('\\','/'),milliseconds));
#endif
    }
    /// <summary>Explicitly verify the development compiler before a later cold Cook. Call only
    /// on this cooker's owner, for example during an idle development worker phase. Uses the
    /// ordinary full toolchain checks and counters; failures propagate normally. With an opt-in
    /// persistent cache, verified read locks are retained through BeginJob until Dispose.
    /// This never starts a compiler process and does not change disk-hit product validation.</summary>
    public void PrepareCompilerForDevelopment()
    {
        Own(); _ = CompilerForJob();
    }
    private string CompilerForJob()
    {
        if (compilerSnapshot is not null) return compilerSnapshot.CompilerPath;
        CompilerVerifications++; long start = Stopwatch.GetTimestamp();
        try
        {
            if (persistentCache is null) return VerifyCompiler(engineRoot);
            compilerSnapshot = VerifiedShaderCompiler.Open(engineRoot); return compilerSnapshot.CompilerPath;
        }
        finally { CompilerVerificationMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
    }
    private bool TryPersistent<T>(string family, string key, Func<IReadOnlyDictionary<string, byte[]>, T> load,
        Func<T, bool> matchesRequest, out T? package, int fileBytes) where T : class
    {
        package = null; if (persistentCache is null) return false;
        long start = Stopwatch.GetTimestamp();
        try
        {
            Dictionary<string, byte[]>? files;
            using (MeasureCpu(CookCpuStage.DiskLookup))
                files = persistentCache.Read(family, key, fileBytes);
            if (files is null) { PersistentCacheMisses++; return false; }
            // A hit is an owned cooked product, so it does not execute the installed compiler.
            // Keep the ordinary hash, regenerated source, IR, Reflection and SPIR-V checks, plus
            // this request's exact identity. A miss/rejection returns to CompilerForJob before Cook.
            using var validation = MeasureCpu(CookCpuStage.DiskValidation);
            T owned = load(files);
            if (!matchesRequest(owned)) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_DEPENDENCY");
            package = owned; PersistentCacheHits++; return true;
        }
        catch (Exception error) when (ShaderCookDiskCache.CacheFailure(error))
        {
            PersistentCacheMisses++; PersistentCacheRejected++;
            PersistentCacheLastDiagnostic = error is RenderContractException ? error.Message : "AUTHORING_PERSISTENT_CACHE_READ";
            return false;
        }
        finally { PersistentCacheReadMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
    }
    private void PublishPersistent(string family, string key, Dictionary<string, byte[]> files)
        => PublishProductPersistent(family, key, files, CacheBudget.FileBytes);
    private int ProductCacheFileBytes(params ShaderProgram[] programs)
        => BudgetedCache ? CacheBudget.FileBytes : (int)Math.Min(Math.Min((long)ShaderProductLimits.For(programs), 33554432L), CacheBudget.EntryBytes);
    private void PublishProductPersistent(string family, string key, Dictionary<string, byte[]> files, int fileBytes)
    {
        if (persistentCache is null) return;
        var oversized = files.Where(p => p.Value.Length > fileBytes).OrderByDescending(p => p.Value.Length).FirstOrDefault();
        if (oversized.Key is not null)
        {
            PersistentCacheWriteFailures++; PersistentCacheOversizeWrites++;
            PersistentCacheLastDiagnostic = $"AUTHORING_PERSISTENT_CACHE_FILE_LIMIT: {oversized.Key} requires {oversized.Value.Length} bytes; fileBytes={fileBytes}. Explicitly select ShaderCookCacheBudget(fileBytes, entryBytes, memoryBytes, persistentBytes, memoryEntries, persistentEntries) with fileBytes >= {oversized.Value.Length}; SDK cook-game.ps1: -ShaderCacheFileBytes {oversized.Value.Length}.";
            PersistentCacheLastOversizeDiagnostic = PersistentCacheLastDiagnostic;
            ReportOversizeOnce(oversized.Key, oversized.Value.Length, fileBytes);
            return;
        }
        long start = Stopwatch.GetTimestamp();
        try { persistentCache.Publish(family, key, files, fileBytes); PersistentCacheWrites++; }
        catch (Exception error) when (ShaderCookDiskCache.CacheFailure(error))
        {
            PersistentCacheWriteFailures++;
            PersistentCacheLastDiagnostic = error is RenderContractException ? error.Message : "AUTHORING_PERSISTENT_CACHE_WRITE";
        }
        finally { PersistentCacheWriteMilliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
    }
    private List<RenderingAuthoringDiagnostic>? oversizeNotices;
    internal sealed class OversizeNoticeScope : IDisposable
    {
        private readonly ShaderDevelopmentCooker owner;
        private readonly List<RenderingAuthoringDiagnostic>? parent;
        internal readonly List<RenderingAuthoringDiagnostic> Notices = [];
        internal OversizeNoticeScope(ShaderDevelopmentCooker owner)
        {
            this.owner = owner;
            parent = owner.oversizeNotices;
            owner.oversizeNotices = Notices;
        }
        public void Dispose() { owner.oversizeNotices = parent; parent?.AddRange(Notices); }
    }
    internal OversizeNoticeScope CollectOversizeNotices() { Own(); return new(this); }
    private void ReportOversizeOnce(string file, int requiredBytes, int selectedBytes)
    {
        // AppContext is shared across assembly load contexts. Cache publication remains
        // best effort, including if a host has closed its diagnostic stream.
        lock (string.Intern(OversizeNoticeKey))
        {
            if (AppContext.GetData(OversizeNoticeKey) is true) return;
            AppContext.SetData(OversizeNoticeKey, true);
        }
        string hint = requiredBytes <= ShaderCookCacheBudget.Compatibility.EntryBytes && requiredBytes <= 33554432
            ? $"Candidate: choose -ShaderCacheFileBytes {requiredBytes} on cook-game.ps1 or invoke-verified-sdk.ps1 when the game's cache budget permits; an explicit C# ShaderCookCacheBudget takes precedence."
            : "The SDK per-file flow option cannot fit this product within its existing entry limit; consider splitting the product.";
        string message = $"{file} requires {requiredBytes} bytes; selected fileBytes={selectedBytes}, compatibility default={ShaderCookCacheBudget.Compatibility.FileBytes}. This product was cooked but not cached.";
        if (oversizeNotices is { } notices)
        {
            notices.Add(new("AUTHORING_PERSISTENT_CACHE_FILE_LIMIT", "warning", message, file, null, null,
                selectedBytes.ToString(System.Globalization.CultureInfo.InvariantCulture), requiredBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "C# ShaderCookCacheBudget: explicitly select fileBytes within existing entry and total budgets. " + hint, [], null, null));
            return;
        }
        try
        {
            Console.Error.WriteLine($"AUTHORING_PERSISTENT_CACHE_FILE_LIMIT: {message} {hint}");
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
    }
    /// <summary>Release the opt-in development Job's compiler read locks. Existing two-argument jobs retain no locks.</summary>
    public void Dispose()
    {
        if (disposed) return; Own(); compilerSnapshot?.Dispose(); compilerSnapshot = null; disposed = true;
    }
}

internal sealed record ShaderCookCacheFile(string Name, int Length, string Sha256);
internal sealed record ShaderCookCacheManifest(int SchemaVersion, string Family, string DependencyKey, string Recipe,
    string CompilerSha256, string Target, string Profile, string Flags, ShaderCookCacheFile[] Files);

/// <summary>Optional development acceleration. A hit restores owned packages; Shipping does not consult this directory.</summary>
internal sealed class ShaderCookDiskCache
{
    internal const string Recipe = "authoring-cook-v3-O2-persistent-v1";
    internal const int MaximumPersistentEntries = 256;
    internal const long MaximumPersistentBytes = 256L * 1024 * 1024;
    private const int MaximumFiles = 64;
    private long MaximumEntryBytes=>budget.EntryBytes;
    private readonly ShaderCookCacheBudget budget;private readonly bool retire;
    private readonly string root;
    private readonly string recipe;
    private string Flags => recipe.EndsWith("-iteration-O0-v1", StringComparison.Ordinal) ? "-O0" : "-O2";
    internal string DirectoryPath => root;
    internal ShaderCookDiskCache(string directory, string recipe,ShaderCookCacheBudget budget,bool retire,bool budgetNamespace)
    {
        this.recipe = recipe;this.budget=budget;this.retire=retire;
        root = Path.GetFullPath(directory);
        if(budgetNamespace)root=Path.Combine(root,"budget-"+PostShaderPackage.Hash(System.Text.Encoding.UTF8.GetBytes(recipe)));
        NoReparseAncestors(root); Directory.CreateDirectory(root); NoReparseAncestors(root);
    }
    internal static bool CacheFailure(Exception error) => error is IOException or UnauthorizedAccessException or
        RenderContractException or ShaderBuildException or JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException;
    private string Entry(string family, string key)
    {
        if (family is not ("post" or "material" or "gbuffer" or "gbuffer-lighting") || !RenderMath.Hash(key))
            throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_KEY");
        return Path.Combine(root, family + "-" + key);
    }
    private static void NoReparse(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_PATH");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
    private static void NoReparseAncestors(string path)
    { for (string? p = Path.GetFullPath(path); p is not null; p = Path.GetDirectoryName(p)) NoReparse(p); }
    private static bool FileName(string? name) => name is { Length: > 0 and <= 100 } && name != "cache.json" &&
        name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-') &&
        name is not ("." or "..") && !name.Contains("..", StringComparison.Ordinal) && Path.GetFileName(name) == name;
    private static byte[] ReadBounded(string path, int maximum)
    {
        NoReparse(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 || stream.Length > maximum) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_SIZE");
        byte[] bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_SIZE");
        return bytes;
    }
    internal Dictionary<string, byte[]>? Read(string family, string key, int fileBytes)
    {
        NoReparseAncestors(root); string entry = Entry(family, key); NoReparse(entry);
        if (!Directory.Exists(entry)) return null;
        var manifest = JsonSerializer.Deserialize(ReadBounded(Path.Combine(entry, "cache.json"), 65536), ShaderCookCacheJson.Default.ShaderCookCacheManifest)
            ?? throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_SCHEMA");
        if (manifest.SchemaVersion != 1 || manifest.Family != family || manifest.DependencyKey != key || manifest.Recipe != recipe ||
            manifest.CompilerSha256 != PostShaderPackage.CompilerBinarySha256 || manifest.Target != "spirv" || manifest.Profile != "spirv_1_3" || manifest.Flags != Flags ||
            manifest.Files is not { Length: > 0 and <= MaximumFiles }) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_CONTRACT");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal); long bytes = 0;
        foreach (var file in manifest.Files)
        {
            if (file is null || !FileName(file.Name) || !RenderMath.Hash(file.Sha256) || (file.Length<=0||file.Length>fileBytes) || files.ContainsKey(file.Name))
                throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_FILE");
            bytes += file.Length; if (bytes > MaximumEntryBytes) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_SIZE");
            byte[] value = ReadBounded(Path.Combine(entry, file.Name), file.Length);
            if (value.Length != file.Length || PostShaderPackage.Hash(value) != file.Sha256) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_HASH");
            files.Add(file.Name, value);
        }
        // Restrict the entry to the declared owned files; a junction or undeclared payload is never followed.
        if (Directory.EnumerateDirectories(entry).Any() || Directory.EnumerateFiles(entry).Take(MaximumFiles + 2).Count() != files.Count + 1 || !files.ContainsKey("package.json"))
            throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_FILE");
        return files;
    }
    internal void Publish(string family, string key, Dictionary<string, byte[]> files, int fileBytes)
    {
        NoReparseAncestors(root); string entry = Entry(family, key);
        if (files.Count is <= 0 or > MaximumFiles || files.Any(p => !FileName(p.Key) || (p.Value.Length<=0||p.Value.Length>fileBytes)))
            throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_FILE");
        long bytes = files.Sum(p => (long)p.Value.Length);
        if (bytes > MaximumEntryBytes) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_SIZE");
        string lockPath = Path.Combine(root, "cache.lock"); NoReparse(lockPath);
        // A concurrent writer may win. Cache publication is best effort; the newly cooked owned package remains usable.
        using var gate = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        NoReparseAncestors(root); NoReparse(entry);
        var directories = Directory.EnumerateDirectories(root).Take(budget.PersistentEntries + 1).ToArray();
        if (directories.Length > budget.PersistentEntries) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_CAPACITY");
        long retained = 0;
        foreach (string folder in directories)
        {
            NoReparse(folder);
            if (Directory.EnumerateDirectories(folder).Any()) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_PATH");
            var entries = Directory.EnumerateFiles(folder).Take(MaximumFiles + 2).ToArray();
            if (entries.Length > MaximumFiles + 1) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_CAPACITY");
            foreach (string file in entries) { NoReparse(file); retained = checked(retained+new FileInfo(file).Length); }
        }
        long replacing = Directory.Exists(entry) ? Directory.EnumerateFiles(entry).Sum(p => new FileInfo(p).Length) : 0;
        int retainedEntries=directories.Length;
        bool Exceeds()=>!Directory.Exists(entry)&&retainedEntries>=budget.PersistentEntries||checked(retained-replacing+bytes+65536)>budget.PersistentBytes;
        if(Exceeds()&&retire)
            foreach(string folder in directories.Where(d=>d!=entry).OrderBy(Directory.GetLastWriteTimeUtc).ThenBy(d=>d,StringComparer.Ordinal))
            {
                if(!Exceeds())break;
                // 全候補のpathとfile数は上で検査済み。再帰削除は使わない。
                long removed=Directory.EnumerateFiles(folder).Sum(p=>new FileInfo(p).Length);
                DeletePrivateEntry(folder);retained-=removed;retainedEntries--;
            }
        if(Exceeds())throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_CAPACITY");
        string pending = Path.Combine(root, ".pending-" + Guid.NewGuid().ToString("N"));
        string? retired = null;
        Directory.CreateDirectory(pending);
        try
        {
            var manifest = new ShaderCookCacheManifest(1, family, key, recipe, PostShaderPackage.CompilerBinarySha256, "spirv", "spirv_1_3", Flags,
                files.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new ShaderCookCacheFile(p.Key, p.Value.Length, PostShaderPackage.Hash(p.Value))).ToArray());
            foreach (var file in files) WriteNew(Path.Combine(pending, file.Key), file.Value);
            WriteNew(Path.Combine(pending, "cache.json"), JsonSerializer.SerializeToUtf8Bytes(manifest, ShaderCookCacheJson.Default.ShaderCookCacheManifest));
            if (Directory.Exists(entry)) { retired = Path.Combine(root, ".retired-" + Guid.NewGuid().ToString("N")); Directory.Move(entry, retired); }
            try { Directory.Move(pending, entry); }
            catch { if (retired is not null && !Directory.Exists(entry)) { Directory.Move(retired, entry); retired = null; } throw; }
        }
        finally
        {
            DeletePrivateEntry(pending);
            if (retired is not null) DeletePrivateEntry(retired);
        }
    }
    private static void WriteNew(string path, byte[] value)
    { using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); stream.Write(value); stream.Flush(flushToDisk: true); }
    private void DeletePrivateEntry(string entry)
    {
        // Only this publication's fresh GUID paths directly below the configured cache are removed, without recursion.
        if (Path.GetDirectoryName(entry) != root || !Directory.Exists(entry)) return;
        NoReparseAncestors(entry); if (Directory.EnumerateDirectories(entry).Any()) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_PATH");
        string[] files = Directory.EnumerateFiles(entry).Take(MaximumFiles + 2).ToArray();
        if (files.Length > MaximumFiles + 1) throw new RenderContractException("AUTHORING_PERSISTENT_CACHE_CAPACITY");
        foreach (string file in files) NoReparse(file);
        foreach (string file in files) File.Delete(file);
        Directory.Delete(entry, recursive: false);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ShaderCookCacheManifest))]
internal partial class ShaderCookCacheJson : JsonSerializerContext;
