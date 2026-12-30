using System.Security.Cryptography;
using Engine.Gameplay;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>A game-relative asset snapshot with content-based image, glTF and Radiance HDR cooking.</summary>
public sealed class GameAssetCollection
{
    // Opaque scene files are opened by the game's own reader. Keep the hash proof
    // without duplicating a large file in the importer. An importer that actually
    // requests the bytes still observes its original source limit.
    private sealed record Source(byte[]? Payload, string Hash, string Path)
    {
        public byte[] Bytes => Payload ?? throw new AssetImportException("ASSET_SOURCE_BUDGET", Path);
    }
    private sealed record Model(GltfSceneAsset Asset, Dictionary<string, string> Dependencies);
    private readonly string root;
    private readonly string? environmentCache;
    private readonly Dictionary<string, Source> sources;
    private readonly Dictionary<(string Hash, TextureColorSpace Space), Texture2DAsset> textures = [];
    private readonly Dictionary<(string Path, int? Scene), Model> models = [];
    private readonly Dictionary<(string Hash, EnvironmentCookOptions Options, RenderBudgetPolicy? Budget), EnvironmentLighting> environments = [];
    private GameAssetCollection? precedingCache;

    private GameAssetCollection(string root, string? environmentCache, Dictionary<string, Source> sources)
    {
        this.root = root;
        this.environmentCache = environmentCache;
        this.sources = sources;
    }

    /// <summary>Snapshot assets from a source game or a built product. Missing assets/ is an empty collection.</summary>
    public static GameAssetCollection Open(string gameDirectory, string? environmentCacheDirectory = null)
        => Snapshot(Path.GetFullPath(Path.Combine(gameDirectory, "assets")), environmentCacheDirectory, null, null, null);

    /// <summary>Prepare a new snapshot without changing this collection. Expected hashes are relative to assets/.</summary>
    public GameAssetCollection Prepare(IReadOnlyDictionary<string, string> expected, RenderBudgetPolicy? budget = null)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return Snapshot(root, environmentCache, this, expected, budget);
    }

    private static GameAssetCollection Snapshot(string root, string? cache, GameAssetCollection? previous,
        IReadOnlyDictionary<string, string>? expected, RenderBudgetPolicy? budget)
    {
        _ = AssetCache.SafePath(Path.GetDirectoryName(root)!, "assets");
        var files = new Dictionary<string, Source>(StringComparer.OrdinalIgnoreCase);
        var candidate = new GameAssetCollection(root, cache, files);
        if (Directory.Exists(root))
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.TryPop(out string? directory))
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new AssetImportException("ASSET_PATH_ESCAPE", directory);
                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                    if (Excluded(Path.GetFileName(path))) continue;
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new AssetImportException("ASSET_PATH_ESCAPE", relative);
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        pending.Push(path);
                        continue;
                    }
                    files.Add(relative, ReadSource(path, relative, expected, previous));
                }
            }
        }
        if (expected is not null && expected.Count != files.Count)
            throw new AssetImportException("GAME_DEV_ASSET_INPUT_CHANGED", expected.Keys.FirstOrDefault(key => !files.ContainsKey(key)) ?? "assets/");
        if (previous is null) return candidate;
        var hashes = files.Values.Select(file => file.Hash).ToHashSet(StringComparer.Ordinal);
        candidate.ReuseCooked(previous, hashes);
        if (previous.precedingCache is { } older) candidate.ReuseCooked(older, hashes);
        // Retain one preceding set of cooked values. A/B edits reuse content without chaining generations.
        var preceding = candidate.precedingCache = new(root, cache, []);
        foreach (var (key, value) in previous.textures)
            if (!hashes.Contains(key.Hash)) preceding.textures.Add(key, value);
        foreach (var (key, value) in previous.environments)
            if (!hashes.Contains(key.Hash)) preceding.environments.Add(key, value);
        foreach (var (key, model) in previous.models)
            if (!ReferenceEquals(candidate.models.GetValueOrDefault(key), model)) preceding.models.Add(key, model);
        foreach (var (path, file) in files)
        {
            if (previous.sources.TryGetValue(path, out var old) && old.Hash == file.Hash) continue;
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".png": case ".jpg": case ".jpeg": candidate.Image(path); break;
                case ".glb": case ".gltf": candidate.Gltf(path); break;
                case ".hdr":
                    if (!candidate.environments.Keys.Any(key => key.Hash == file.Hash && Equals(key.Budget, budget)))
                        ReadHdr(path, file, budget);
                    break;
            }
        }
        return candidate;
    }

    private void ReuseCooked(GameAssetCollection cache, HashSet<string> hashes)
    {
        foreach (var (key, value) in cache.textures)
            if (hashes.Contains(key.Hash)) textures.TryAdd(key, value);
        foreach (var (key, value) in cache.environments)
            if (hashes.Contains(key.Hash)) environments.TryAdd(key, value);
        foreach (var (key, model) in cache.models)
            if (model.Dependencies.All(pair => sources.TryGetValue(pair.Key, out var source) && source.Hash == pair.Value))
                models.TryAdd(key, model);
    }

    private static bool Excluded(string name) => name.ToLowerInvariant() is "bin" or "obj" or ".git" or ".build" or ".runs" or ".cache";

    private static Source ReadSource(string path, string relative, IReadOnlyDictionary<string, string>? expected, GameAssetCollection? previous)
    {
        string? hash = null;
        if (expected is not null)
        {
            if (!expected.TryGetValue(relative, out hash)) throw new AssetImportException("GAME_DEV_ASSET_INPUT_CHANGED", relative);
            if (previous!.sources.TryGetValue(relative, out var old) && string.Equals(old.Hash, hash, StringComparison.OrdinalIgnoreCase))
                return old;
        }
        try
        {
            using var stream = File.OpenRead(path);
            byte[]? bytes = null;
            if (stream.Length <= AssetInput.MaximumSourceBytes)
            {
                bytes = new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
            }
            string actual = bytes is null
                ? Convert.ToHexStringLower(SHA256.HashData(stream))
                : AssetInput.Hash(bytes);
            if (hash is not null && !string.Equals(actual, hash, StringComparison.OrdinalIgnoreCase))
                throw new AssetImportException("GAME_DEV_ASSET_INPUT_CHANGED", relative);
            return new(bytes, actual, relative);
        }
        catch (IOException error) { throw new AssetImportException("GAME_DEV_ASSET_READ", relative, error.Message); }
    }

    private Source Find(string path)
    {
        string relative = path.Replace('\\', '/');
        if (relative.Length > 256 || relative.Contains(':') || relative.Split('/').Any(part => part is "" or "." or ".."))
            throw new AssetImportException("ASSET_PATH_ESCAPE", path);
        return sources.TryGetValue(relative, out var source) ? source : throw new AssetImportException("GAME_ASSET_MISSING", path);
    }

    /// <summary>Decode a PNG or JPEG to a mipmapped, repeat-addressed texture.</summary>
    public Texture2DAsset Image(string path, TextureColorSpace colorSpace = TextureColorSpace.Srgb)
    {
        var source = Find(path);
        var key = (source.Hash, colorSpace);
        if (textures.TryGetValue(key, out var result)) return result;
        try { return textures[key] = ImageAssetCooker.Cook(source.Bytes).ToTexture(colorSpace); }
        catch (AssetImportException error) { throw new AssetImportException(error.Code, path, error.Message); }
    }

    /// <summary>Import a glTF or GLB scene including its skins and animation clips. Local dependencies are relative to the model.</summary>
    public GltfSceneAsset Gltf(string path, int? sceneIndex = null)
    {
        var source = Find(path);
        path = path.Replace('\\', '/');
        var key = (path, sceneIndex);
        if (models.TryGetValue(key, out var model)) return model.Asset;
        var dependencies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [path] = source.Hash };
        int slash = path.LastIndexOf('/');
        string directory = path[..(slash + 1)];
        try
        {
            var asset = GltfSceneImporter.Import(source.Bytes, uri =>
            {
                string relative = Uri.UnescapeDataString(uri);
                if (relative.Contains('?') || relative.Contains('#') || Path.IsPathRooted(relative))
                    throw new AssetImportException("ASSET_URI", uri);
                string dependencyPath = directory + relative;
                var dependency = Find(dependencyPath);
                dependencies[dependencyPath.Replace('\\', '/')] = dependency.Hash;
                return dependency.Bytes;
            }, new(sceneIndex, IncludeSkinsAndAnimations: true));
            models.Add(key, new(asset, dependencies));
            return asset;
        }
        catch (AssetImportException error) { throw new AssetImportException(error.Code, path, error.Message); }
    }

    /// <summary>Cook a Radiance HDR file using the standard filtered environment cache.</summary>
    public EnvironmentLighting Hdr(string path, EnvironmentCookOptions? options = null, RenderBudgetPolicy? budget = null)
    {
        var source = Find(path);
        var key = (source.Hash, options ?? new(), budget);
        if (environments.TryGetValue(key, out var value)) return value;
        return environments[key] = EnvironmentLighting.Cook(ReadHdr(path, source, budget), key.Item2, budget, environmentCache).Lighting;
    }

    private static EnvironmentImage ReadHdr(string path, Source source, RenderBudgetPolicy? budget)
    {
        try { return EnvironmentImageCooker.ReadRadiance(source.Bytes, budget); }
        catch (AssetImportException error) { throw new AssetImportException(error.Code, path, error.Message); }
        catch (RenderContractException error) { throw new AssetImportException(error.Code, path, error.Message); }
    }
}
