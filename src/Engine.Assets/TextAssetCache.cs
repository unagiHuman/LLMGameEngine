using Engine.Gameplay;

namespace Engine.Assets;

public sealed record TextCacheObservation(int Entries, long RetainedTextureBytes, long Hits, long Misses, long CookCalls, long Evictions, long Bypassed);
public sealed record CachedTextAsset(bool Hit, string Key, string ManifestPath, TextAsset Asset);

/// <summary>Thread-safe paragraph LRU for one fixed cooker/font environment. Returned immutable assets may outlive eviction.
/// The byte budget counts retained RGBA texture payload, not CLR overhead or assets retained by callers/GPU caches.</summary>
public sealed class TextAssetCache
{
    private readonly record struct Key(string Text, TextCookOptions Options);
    private sealed record Entry(Key Key, TextAsset Asset, long TextureBytes);
    private readonly object gate = new();
    private readonly int capacity;
    private readonly long maximumTextureBytes;
    private readonly Func<string, TextCookOptions, TextAsset>? cooker;
    private readonly Dictionary<Key, LinkedListNode<Entry>> entries = [];
    private readonly LinkedList<Entry> lru = new();
    private long bytes, hits, misses, calls, evictions, bypassed;
    private bool cooking;
    public TextAssetCache(int capacity = 128, long maximumTextureBytes = 16 * 1024 * 1024,
        Func<string, TextCookOptions, TextAsset>? cooker = null)
    {
        if (capacity is < 1 or > 4096 || maximumTextureBytes is < 1 or > 256 * 1024 * 1024) throw new TextAssetException("TEXT_CACHE_LIMITS");
        this.capacity = capacity; this.maximumTextureBytes = maximumTextureBytes; this.cooker = cooker;
    }
    /// <summary>The default cache fits overflowing labels inside the requested canvas. Asset.Options
    /// reports the effective font size. Supply WindowsTextRasterizer.Cook as cooker for strict sizing.</summary>
    public TextAsset GetOrCook(string text, TextCookOptions? options = null)
    {
        options ??= new(); options.Validate(); if (!TextAsset.ValidString(text, 16_384, true)) throw new TextAssetException("TEXT_STRING");
        var key = new Key(text, options);
        lock (gate)
        {
            if (cooking) throw new TextAssetException("TEXT_CACHE_REENTRANT");
            if (entries.TryGetValue(key, out var existing))
            { hits++; lru.Remove(existing); lru.AddFirst(existing); return existing.Value.Asset; }
            misses++; calls++; TextAsset asset;
            cooking = true;
            try
            {
                if (cooker is not null) asset = cooker(text, options);
                else
                {
                    try { asset = WindowsTextRasterizer.Cook(text, options); }
                    catch (TextAssetException error) when (error.Code == "TEXT_LAYOUT_OVERFLOW" && !options.AllowClipping)
                    {
                        // Keep the requested size in the cache key so repeated draws do not remeasure.
                        options = WindowsTextRasterizer.Fit(text, options);
                        asset = WindowsTextRasterizer.Cook(text, options);
                    }
                }
            }
            finally { cooking = false; }
            if (asset is null || asset.Text != text || asset.Options != options) throw new TextAssetException("TEXT_CACHE_COOK_RESULT");
            long size = checked((long)asset.Texture.Width * asset.Texture.Height * 4);
            if (size > maximumTextureBytes) { bypassed++; return asset; }
            // No eviction before a successful, matching cook: a failed candidate retains all accepted entries.
            while (entries.Count >= capacity || bytes + size > maximumTextureBytes)
            { var old = lru.Last!; lru.RemoveLast(); entries.Remove(old.Value.Key); bytes -= old.Value.TextureBytes; evictions++; }
            entries.Add(key, lru.AddFirst(new Entry(key, asset, size))); bytes += size; return asset;
        }
    }
    public void Clear()
    {
        lock (gate)
        {
            if (cooking) throw new TextAssetException("TEXT_CACHE_REENTRANT");
            entries.Clear(); lru.Clear(); bytes = 0;
        }
    }
    public TextCacheObservation Observation()
    { lock (gate) return new(entries.Count, bytes, hits, misses, calls, evictions, bypassed); }

    /// <summary>Imports already-cooked TEXTA001 through the common atomic, content-addressed AssetCache.
    /// No system font lookup occurs. Use explicit AssetCacheLimits for payloads above the legacy 1 MiB ceiling.</summary>
    public static CachedTextAsset ImportCooked(AssetCache cache, string source)
    {
        ArgumentNullException.ThrowIfNull(cache);
        var result = cache.GetOrImport(new(source, "texta-001", "{}", "render", "portable-texta-v1", []),
            static (bytes, _) => TextAsset.FromBytes(bytes).ToBytes());
        return new(result.Hit, result.Manifest.Key, result.ManifestPath, TextAsset.FromBytes(result.CookedBytes));
    }
}
