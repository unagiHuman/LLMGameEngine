using System.Text;
using Engine.Gameplay;

internal static class LegacyCache
{
    internal static AssetCacheResult Import(string directory)
    {
        string source = Path.Combine(directory, "source"); Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "source.txt"), "old-source", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(source, "dep.txt"), "old-dependency", new UTF8Encoding(false));
        var cache = new AssetCache(source, Path.Combine(directory, "cache"));
        return cache.GetOrImport(new("source.txt", "legacy-text-test-1", "{\"b\":2,\"a\":1}", "render", "win-x64", ["dep.txt"]),
            static (bytes, dependencies) => [.. bytes, .. dependencies["dep.txt"]]);
    }
}
