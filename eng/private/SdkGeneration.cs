using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

// One export per process. Hash every path, including hardlink aliases, on reuse.
public static class SdkGeneration
{
    static IEnumerable<string> Walk(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException(entry.FullName);
        if (entry is DirectoryInfo dir)
        {
            foreach (var child in dir.EnumerateFileSystemInfos())
                foreach (var path in Walk(child)) yield return path;
        }
        else yield return entry.FullName;
    }

    public static string Digest(string[] roots)
    {
        var files = roots.SelectMany(path => Walk(Directory.Exists(path)
            ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path))).ToArray();
        Array.Sort(files, StringComparer.Ordinal);
        var hashes = new byte[files.Length][];
        Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            using var stream = new FileStream(files[i], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            hashes[i] = SHA256.HashData(stream);
        });
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i < files.Length; ++i)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(files[i] + "\0"));
            hash.AppendData(hashes[i]);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string name, string existing, IntPtr reserved);

    public static void Link(string name, string existing)
    {
        if (!CreateHardLinkW(name, existing, IntPtr.Zero))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
}
