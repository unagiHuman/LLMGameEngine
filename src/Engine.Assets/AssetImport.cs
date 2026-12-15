using System.Security.Cryptography;
using System.Text.Json;
using Engine.Gameplay;

namespace Engine.Assets;

public sealed class AssetImportException(string code, string location, string detail = "")
    : Exception(code + " at " + location + (detail.Length == 0 ? "" : ": " + detail))
{
    public string Code { get; } = code;
    public string Location { get; } = location;
    public string Detail { get; } = detail;
}

public sealed record AssetDependency(string Uri, string Sha256, int Bytes);

internal static class AssetInput
{
    internal const int MaximumSourceBytes = 64 * 1024 * 1024;
    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static byte[] ReadFile(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaximumSourceBytes) throw new AssetImportException("ASSET_SOURCE_BUDGET", path);
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes); return bytes;
    }
    internal static byte[] RelativeFile(string root, string uri)
    {
        try
        {
            string relative = Uri.UnescapeDataString(uri);
            if (relative.Contains('?') || relative.Contains('#')) throw new AssetImportException("ASSET_URI", uri);
            return ReadFile(AssetCache.SafePath(root, relative));
        }
        catch (GameException error) { throw new AssetImportException("ASSET_PATH_ESCAPE", uri, error.Code); }
    }
    internal static JsonDocument Json(ReadOnlyMemory<byte> bytes, int maximum = MaximumSourceBytes)
    {
        try { return GameFormat.ParseStrict(bytes, maximum); }
        catch (GameException error) { throw new AssetImportException("ASSET_JSON", "$", error.Code); }
    }
}
