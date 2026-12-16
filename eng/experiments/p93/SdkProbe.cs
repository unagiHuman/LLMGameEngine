// P93: isolated benchmark for a fixed checkout. No build may trust these timings
// or snapshots as a receipt. In particular metadata reuse misses preserved mtimes.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

public static class SdkProbe
{
    public record Entry(long Length, long Modified, string Hash);
    public sealed record Snapshot(Dictionary<string, Entry> Files, string Digest);
    public static Snapshot Read(string root, string[] paths, int width, Snapshot previous = null)
    {
        var files = new ConcurrentDictionary<string, Entry>(StringComparer.Ordinal);
        var options = new ParallelOptions { MaxDegreeOfParallelism = width };
        Parallel.ForEach(paths.SelectMany(path => Walk(Path.Combine(root, path))), options, path =>
        {
            var key = Path.GetRelativePath(root, path).Replace('\\', '/');
            var info = new FileInfo(path);
            Entry old;
            if (previous != null && previous.Files.TryGetValue(key, out old) &&
                old.Modified == info.LastWriteTimeUtc.Ticks && old.Length == info.Length)
                files[key] = old;
            else
            {
                using var stream = File.OpenRead(path);
                files[key] = new Entry(stream.Length, info.LastWriteTimeUtc.Ticks,
                    Convert.ToHexStringLower(SHA256.HashData(stream)));
            }
        });
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var key in files.Keys.Order(StringComparer.Ordinal))
            hash.AppendData(Encoding.UTF8.GetBytes(key + "\0" + files[key].Hash + "\n"));
        return new Snapshot(new Dictionary<string, Entry>(files), Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    static IEnumerable<string> Walk(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException(path);
        if ((attributes & FileAttributes.Directory) == 0) { yield return path; yield break; }
        foreach (var item in Directory.EnumerateFileSystemEntries(path))
            foreach (var file in Walk(item)) yield return file;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string name, string existing, IntPtr reserved);

    // Link only duplicates within one new generation. Never alias a prior SDK.
    public static void Export(string root, Snapshot source, string output, int width, bool link)
    {
        if (Directory.Exists(output)) throw new IOException(output);
        Directory.CreateDirectory(output);
        var files = source.Files.GroupBy(x => link ? x.Value.Hash : x.Key);
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = width }, group =>
        {
            string first = null;
            foreach (var pair in group)
            {
                var target = Path.Combine(output, pair.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (first == null)
                {
                    File.Copy(Path.Combine(root, pair.Key), target);
                    first = target;
                }
                else if (!CreateHardLinkW(target, first, IntPtr.Zero))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
        });
    }
}
