using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Gameplay.SdkGenerator;

internal sealed record BinarySdkReceiptFile(string Path, long Bytes, long ModifiedUtcTicks);
internal sealed record BinarySdkReceiptData(string Root, string ManifestSha256, string? Profile, string Nonce, BinarySdkReceiptFile[] Files);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(BinarySdkReceiptData))]
internal partial class BinarySdkReceiptJson : JsonSerializerContext;

// This is an accident-detection optimisation within one wrapper invocation, not a lock
// or a defence against intentional changes that preserve both size and timestamp.
internal static class BinarySdkReceipt
{
    internal const string PathVariable = "ENGINE_BINARY_SDK_RECEIPT";
    internal const string NonceVariable = "ENGINE_BINARY_SDK_RECEIPT_NONCE";

    internal static void Write(string path, string root, string hash, string? profile)
    {
        string nonce = Environment.GetEnvironmentVariable(NonceVariable) ?? throw new InvalidOperationException("SDK_BINARY_RECEIPT_NONCE");
        if (!Guid.TryParseExact(nonce, "N", out _)) throw new InvalidOperationException("SDK_BINARY_RECEIPT_NONCE");
        var receipt = new BinarySdkReceiptData(root, hash, profile, nonce, Snapshot(root));
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, receipt, BinarySdkReceiptJson.Default.BinarySdkReceiptData);
    }

    internal static bool Matches(string root, string? profile, string? hash)
    {
        try
        {
            string? path = Environment.GetEnvironmentVariable(PathVariable), nonce = Environment.GetEnvironmentVariable(NonceVariable);
            if (string.IsNullOrEmpty(path) || !Guid.TryParseExact(nonce, "N", out _) || hash is null || profile is null) return false;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > 2_097_152) return false;
            var receipt = JsonSerializer.Deserialize(stream, BinarySdkReceiptJson.Default.BinarySdkReceiptData);
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (receipt is null || receipt.Nonce != nonce || receipt.ManifestSha256 != hash || receipt.Profile != profile ||
                !string.Equals(receipt.Root, root, StringComparison.OrdinalIgnoreCase) || receipt.Files is null) return false;
            return receipt.Files.SequenceEqual(Snapshot(root));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or NotSupportedException or Engine.Gameplay.GameException)
        { return false; }
    }

    internal static BinarySdkReceiptFile[] Snapshot(string root)
    {
        for (var directory = new DirectoryInfo(root); directory is not null; directory = directory.Parent)
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("SDK_BINARY_RECEIPT_PATH");
        var files = new List<BinarySdkReceiptFile>();
        var pending = new Stack<DirectoryInfo>(); pending.Push(new DirectoryInfo(root));
        int entries = 0;
        while (pending.Count != 0)
        {
            foreach (var entry in pending.Pop().EnumerateFileSystemInfos())
            {
                if (++entries > 16384) throw new InvalidOperationException("SDK_BINARY_RECEIPT_BOUNDS");
                string relative = Path.GetRelativePath(root, entry.FullName).Replace('\\', '/');
                if (relative.Equals("sources", StringComparison.OrdinalIgnoreCase)) continue;
                BinarySdkBinding.RejectBuildSyntax(relative);
                if (relative.Length > 256 || relative.Contains(':') || (entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("SDK_BINARY_RECEIPT_PATH");
                if (entry is DirectoryInfo child) { pending.Push(child); continue; }
                var info = (FileInfo)entry;
                files.Add(new(relative, info.Length, info.LastWriteTimeUtc.Ticks));
                if (files.Count > 4097) throw new InvalidOperationException("SDK_BINARY_RECEIPT_BOUNDS");
            }
        }
        return files.OrderBy(f => f.Path, StringComparer.Ordinal).ToArray();
    }
}
