using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Gameplay;
using Microsoft.Win32.SafeHandles;

namespace Engine.Gameplay.SdkGenerator;

// The development wrapper holds SDK read locks while issuing and using the
// ordinary per-invocation receipt. This cache is local to the same user.
internal static class BinarySdkDevelopmentVerification
{
    internal static void Verify(string root, string profile, string hash, string receipt, string cache)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string? path = null, stamp = null;
        bool matched = false;
        try
        {
            if (!Path.IsPathFullyQualified(cache)) throw new ArgumentException("SDK_DEV_VERIFICATION_CACHE_PATH");
            cache = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cache));
            if (string.Equals(cache, root, StringComparison.OrdinalIgnoreCase) ||
                cache.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("SDK_DEV_VERIFICATION_CACHE_PATH");
            NoLinks(cache);
            path = Path.Combine(cache, Digest(root.ToUpperInvariant() + "\n" + profile) + ".sha256");
            stamp = Snapshot(root, profile, hash);
            NoLinks(path);
            using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length == 64)
            {
                Span<byte> saved = stackalloc byte[64];
                input.ReadExactly(saved);
                matched = Encoding.ASCII.GetString(saved) == stamp;
            }
        }
        catch (Exception e) when (CacheUnavailable(e)) { }
        if (matched)
        {
            BinarySdkReceipt.Write(receipt, root, hash, profile);
            Console.WriteLine("SDK_BINARY_DEVELOPMENT_VERIFICATION_MATCH");
            return;
        }

        var binding = BinarySdkBinding.Load(root, profile, hash);
        Console.WriteLine("SDK_BINARY_FULL_VERIFICATION");
        BinarySdkReceipt.Write(receipt, binding.Root, binding.ManifestSha256, profile);
        if (path is null || stamp is null) return;
        try
        {
            if (Snapshot(root, profile, hash) != stamp) return;
            NoLinks(path);
            Directory.CreateDirectory(cache);
            string pending = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var output = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    output.Write(Encoding.ASCII.GetBytes(stamp));
                File.Move(pending, path, overwrite: true);
            }
            finally { File.Delete(pending); }
        }
        catch (Exception e) when (CacheUnavailable(e)) { }
    }

    private static string Snapshot(string root, string profile, string hash)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        writer.Write("engine-binary-sdk-development-verification-v1");
        writer.Write(root);
        writer.Write(profile);
        writer.Write(hash);
        foreach (var entry in BinarySdkReceipt.Snapshot(root))
        {
            string file = Path.Combine(root, entry.Path);
            using var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            // NTFS ChangeTime covers same-length writes even if LastWriteTime is restored.
            if (!ReadBasicInfo(handle, 0, out var basic, Marshal.SizeOf<BasicInfo>()) || basic.ChangeTime <= 0 ||
                !ReadFileId(handle, 18, out var id, Marshal.SizeOf<FileId>()) || (id.Low | id.High) == 0)
                throw new IOException("SDK_DEV_VERIFICATION_CACHE_FILE_VERSION");
            writer.Write(entry.Path);
            writer.Write(entry.Bytes);
            writer.Write(entry.ModifiedUtcTicks);
            writer.Write(basic.ChangeTime);
            writer.Write(id.Volume);
            writer.Write(id.Low);
            writer.Write(id.High);
        }
        writer.Flush();
        return Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length))));
    }

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void NoLinks(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("SDK_DEV_VERIFICATION_CACHE_LINK");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private static bool CacheUnavailable(Exception error) =>
        error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or GameException;

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        internal long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
        internal uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileId
    {
        internal ulong Volume, Low, High;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadBasicInfo(SafeFileHandle file, int informationClass, out BasicInfo information, int bytes);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFileId(SafeFileHandle file, int informationClass, out FileId information, int bytes);
}
