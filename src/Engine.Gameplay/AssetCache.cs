using System.Text;
using System.Text.Json;

namespace Engine.Gameplay;

public sealed record CacheRecipe(string Source, string ImporterVersion, string Settings, string Domain, string Target, string[] Dependencies);
public sealed record CacheDependency(string Path, string Sha256, int Bytes);
public sealed record AssetCacheManifest(int SchemaVersion, string Key, string Source, string SourceSha256, string ImporterVersion, string SettingsCanonical,
    string Domain, string Target, CacheDependency[] Dependencies, string CookedSha256, int CookedBytes);
public sealed record AssetCacheResult(bool Hit, string ManifestPath, AssetCacheManifest Manifest, byte[] CookedBytes);
/// <summary>Explicit opt-in file/cook bounds. Existing callers retain the original 1 MiB limits; dependency and manifest limits do not change.</summary>
public sealed record AssetCacheLimits(int MaximumSourceBytes = 1_048_576, int MaximumCookedBytes = 1_048_576)
{
    internal void Validate()
    { if (MaximumSourceBytes is < 1 or > 67_108_864 || MaximumCookedBytes is < 1 or > 67_108_864) throw new GameException("CACHE_LIMITS"); }
}
/// <summary>CPU file cook cache. Physics and presentation recipes are distinct domains; no implicit GPU upload or general glTF support.</summary>
public sealed class AssetCache
{
    private readonly string sourceRoot, cacheRoot;
    private readonly AssetCacheLimits limits;
    internal List<CachePublishAttempt> PublicationAttempts { get; } = [];
    public int ImportCalls { get; private set; }
    public AssetCache(string sourceRoot, string cacheRoot) : this(sourceRoot, cacheRoot, new()) { }
    public AssetCache(string sourceRoot, string cacheRoot, AssetCacheLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits); limits.Validate(); this.limits = limits;
        this.sourceRoot = Path.GetFullPath(sourceRoot); this.cacheRoot = Path.GetFullPath(cacheRoot);
        NoReparse(this.sourceRoot); NoReparse(this.cacheRoot); Directory.CreateDirectory(this.cacheRoot); NoReparse(this.cacheRoot);
    }
    private static void NoReparse(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new GameException("CACHE_PATH_ESCAPE");
    }
    public static string SafePath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Length > 256 || Path.IsPathRooted(relative) || relative.Contains(':') || relative.Replace('\\', '/').Split('/').Any(x => x is "" or "." or "..")) throw new GameException("CACHE_PATH_ESCAPE");
        string absoluteRoot = Path.GetFullPath(root), path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(absoluteRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new GameException("CACHE_PATH_ESCAPE");
        NoReparse(absoluteRoot); string current = absoluteRoot;
        foreach (string part in relative.Replace('\\', '/').Split('/')) { current = Path.Combine(current, part); if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new GameException("CACHE_PATH_ESCAPE"); }
        return path;
    }
    private static byte[] Read(string path, int maximum = 1_048_576)
    {
        if (!File.Exists(path)) throw new GameException("CACHE_MISSING_DEPENDENCY");
        using var file = File.OpenRead(path); if (file.Length > maximum) throw new GameException("CACHE_BOUNDS");
        byte[] data = new byte[checked((int)file.Length)]; file.ReadExactly(data); return data;
    }
    public AssetCacheResult GetOrImport(CacheRecipe recipe, Func<byte[], IReadOnlyDictionary<string, byte[]>, byte[]> importer)
    {
        if (recipe is null || string.IsNullOrWhiteSpace(recipe.ImporterVersion) || recipe.ImporterVersion.Length > 128 || recipe.Domain is not ("render" or "physics" or "audio") || recipe.Target is null || recipe.Target.Length is < 1 or > 128 || recipe.Dependencies is null || recipe.Dependencies.Length > 32) throw new GameException("CACHE_RECIPE");
        string settings = CanonicalSettings(recipe.Settings); byte[] source = Read(SafePath(sourceRoot, recipe.Source), limits.MaximumSourceBytes);
        var names = recipe.Dependencies.Order(StringComparer.Ordinal).ToArray(); if (names.Distinct(StringComparer.Ordinal).Count() != names.Length) throw new GameException("CACHE_DUPLICATE_DEPENDENCY");
        var dependencies = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string name in names) dependencies.Add(name, Read(SafePath(sourceRoot, name)));
        var entries = dependencies.Select(x => new CacheDependency(x.Key, GameFormat.Hash(x.Value), x.Value.Length)).ToArray();
        var candidate = new AssetCacheManifest(1, "", recipe.Source, GameFormat.Hash(source), recipe.ImporterVersion, settings, recipe.Domain, recipe.Target, entries, "", 0);
        string key = GameFormat.Hash(JsonSerializer.Serialize(candidate, GameJson.Default.AssetCacheManifest));
        string directory = SafePath(cacheRoot, key), manifestPath = SafePath(cacheRoot, key + "/manifest.json"), cookedPath = SafePath(cacheRoot, key + "/cooked.bin");
        if (Directory.Exists(directory))
        {
            if (!File.Exists(manifestPath) || !File.Exists(cookedPath)) throw new GameException("CACHE_CORRUPT");
            byte[] manifestBytes = Read(manifestPath); using var strict = GameFormat.ParseStrict(manifestBytes);
            var manifest = JsonSerializer.Deserialize(manifestBytes, GameJson.Default.AssetCacheManifest) ?? throw new GameException("CACHE_CORRUPT");
            byte[] cooked = Read(cookedPath, limits.MaximumCookedBytes);
            if (manifest.Key != key || manifest.SchemaVersion != 1 || manifest.CookedSha256 != GameFormat.Hash(cooked) || manifest.CookedBytes != cooked.Length || JsonSerializer.Serialize(manifest with { Key = "", CookedSha256 = "", CookedBytes = 0 }, GameJson.Default.AssetCacheManifest) != JsonSerializer.Serialize(candidate, GameJson.Default.AssetCacheManifest)) throw new GameException("CACHE_CORRUPT");
            return new(true, manifestPath, manifest, cooked);
        }
        byte[] imported = importer(source, dependencies); if (imported is null || imported.Length > limits.MaximumCookedBytes) throw new GameException("CACHE_COOK_BOUNDS");
        ImportCalls++; var completed = candidate with { Key = key, CookedSha256 = GameFormat.Hash(imported), CookedBytes = imported.Length };
        string temporaryName = ".pending-" + Guid.NewGuid().ToString("N"); string temporary = SafePath(cacheRoot, temporaryName); Directory.CreateDirectory(temporary);
        // Publish only a fully cooked immutable directory; corrupt entries are rejected, never overwritten by a hit.
        File.WriteAllBytes(SafePath(cacheRoot, temporaryName + "/cooked.bin"), imported); File.WriteAllText(SafePath(cacheRoot, temporaryName + "/manifest.json"), JsonSerializer.Serialize(completed, GameJson.Default.AssetCacheManifest) + "\n", new UTF8Encoding(false));
        AtomicCachePublication.Publish(temporary, directory, PublicationAttempts); return new(false, manifestPath, completed, imported);
    }
    public static string CanonicalSettings(string json)
    {
        using var document = GameFormat.ParseStrict(Encoding.UTF8.GetBytes(json), 16384); using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) WriteCanonical(writer, document.RootElement); return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object) { writer.WriteStartObject(); foreach (var p in value.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal)) { writer.WritePropertyName(p.Name); WriteCanonical(writer, p.Value); } writer.WriteEndObject(); }
        else if (value.ValueKind == JsonValueKind.Array) { writer.WriteStartArray(); foreach (var item in value.EnumerateArray()) WriteCanonical(writer, item); writer.WriteEndArray(); }
        else if (value.ValueKind == JsonValueKind.Number) { if (!value.TryGetDecimal(out decimal number)) throw new GameException("CACHE_SETTINGS_NUMBER"); writer.WriteRawValue(number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)); }
        else value.WriteTo(writer);
    }
}
/// <summary>Bounded local byte streaming. Complete hash validation precedes exposure; Dispose cancels pending reads and unloads CPU bytes.</summary>
public sealed class AssetStream : IDisposable
{
    private FileStream? file;
    private readonly byte[] buffer;
    private readonly string expectedHash;
    private int read;
    private bool disposed, completed;
    public int ReadBytes => read;
    public bool Completed => completed;
    public AssetStream(string path, string expectedHash) { if (!GameFormat.IsHash(expectedHash)) throw new GameException("STREAM_HASH"); this.expectedHash = expectedHash; file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); if (file.Length is < 0 or > 1_048_576) { file.Dispose(); throw new GameException("STREAM_BOUNDS"); } buffer = new byte[checked((int)file.Length)]; }
    public bool Pump(int byteBudget)
    {
        if (disposed) throw new GameException("STREAM_DISPOSED"); if (byteBudget is < 1 or > 65536) throw new GameException("STREAM_BUDGET"); if (completed) return true;
        int wanted = Math.Min(byteBudget, buffer.Length - read); int actual = file!.Read(buffer.AsSpan(read, wanted)); if (actual == 0 && wanted != 0) throw new GameException("STREAM_TRUNCATED"); read += actual;
        if (read == buffer.Length) { if (GameFormat.Hash(buffer) != expectedHash) throw new GameException("STREAM_CORRUPT"); completed = true; file.Dispose(); file = null; } return completed;
    }
    public byte[] CaptureBytes() => completed && !disposed ? [..buffer] : throw new GameException("STREAM_NOT_READY");
    public void Dispose() { file?.Dispose(); file = null; Array.Clear(buffer); disposed = true; completed = false; }
}
