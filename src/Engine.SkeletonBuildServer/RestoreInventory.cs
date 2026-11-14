using System.Security.Cryptography;
using System.Text;

namespace Engine.SkeletonBuildServer;

/// <summary>Session-only read locks and a bounded inventory of restore tool and package files.</summary>
public sealed class RestoreInventory : IDisposable
{
    private const int MaximumEntries = 16384, MaximumFiles = 8192;
    private readonly string[] roots;
    private readonly List<FileStream> handles;
    private readonly string stamp;
    private readonly int entries;
    private bool disposed;

    private RestoreInventory(string[] roots, List<FileStream> handles, string stamp, int entries)
    { this.roots = roots; this.handles = handles; this.stamp = stamp; this.entries = entries; }

    /// <summary>Number of locked files. The caller retains the returned object for the whole session.</summary>
    public int Count => handles.Count;
    /// <summary>Number of entries counted against the existing inventory limit.</summary>
    public int EntryCount { get { ObjectDisposedException.ThrowIf(disposed, this); return entries; } }

    /// <summary>Open only read-shared files and verify their inventory again after acquiring every lock.</summary>
    public static RestoreInventory Acquire(string[] roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        string[] stableRoots = roots.Select(Path.GetFullPath).ToArray();
        var before = Scan(stableRoots); var handles = new List<FileStream>(before.Files.Length);
        try
        {
            foreach (string path in before.Files) handles.Add(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
            var after = Scan(stableRoots);
            if (after.Stamp != before.Stamp || after.Entries != before.Entries) throw new IOException("GAME_DEV_RESTORE_PROOF_CHANGED");
            return new(stableRoots, handles, before.Stamp, before.Entries);
        }
        catch { foreach (var handle in handles) handle.Dispose(); throw; }
    }

    /// <summary>Recheck paths, metadata, links and open handles before reuse and after Build.</summary>
    public bool Matches()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!handles.All(handle => handle.CanRead)) return false;
        var current = Scan(roots); return current.Stamp == stamp && current.Entries == entries;
    }

    /// <summary>Whether this proof owns a read lock for this exact normalized file path.</summary>
    public bool ContainsFile(string path)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string full = Path.GetFullPath(path);
        return handles.Any(handle => handle.CanRead && StringComparer.OrdinalIgnoreCase.Equals(handle.Name, full));
    }

    /// <summary>Release only handles acquired by this proof.</summary>
    public void Dispose()
    {
        if (disposed) return;
        foreach (var handle in handles) handle.Dispose();
        handles.Clear(); disposed = true;
    }

    private static (string[] Files, string Stamp, int Entries) Scan(string[] roots)
    {
        var pending = new Stack<string>(); var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase); int entries = 0;
        foreach (string root in roots)
        {
            for (var directory = new DirectoryInfo(root); directory is not null; directory = directory.Parent)
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("GAME_DEV_RESTORE_PROOF_LINK");
            pending.Push(root);
        }
        while (pending.TryPop(out string? directory))
        {
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (++entries > MaximumEntries) throw new IOException("GAME_DEV_RESTORE_PROOF_BOUNDS");
                FileAttributes attributes = entry.Attributes;
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("GAME_DEV_RESTORE_PROOF_LINK");
                if ((attributes & FileAttributes.Directory) != 0) { directories.Add(Path.GetFullPath(entry.FullName)); pending.Push(entry.FullName); continue; }
                files.Add(Path.GetFullPath(entry.FullName));
                if (files.Count > MaximumFiles) throw new IOException("GAME_DEV_RESTORE_PROOF_BOUNDS");
            }
        }
        string[] ordered = files.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            foreach (string path in directories.OrderBy(path => path, StringComparer.Ordinal)) { writer.Write("D"); writer.Write(path); }
            foreach (string path in ordered)
            {
                var info = new FileInfo(path);
                if (!info.Exists) throw new IOException("GAME_DEV_RESTORE_PROOF_MISSING");
                writer.Write("F"); writer.Write(path); writer.Write(info.Length); writer.Write(info.LastWriteTimeUtc.Ticks);
            }
        }
        return (ordered, Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)))), entries);
    }
}
