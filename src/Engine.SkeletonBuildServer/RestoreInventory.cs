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
    private bool disposed;

    private RestoreInventory(string[] roots, List<FileStream> handles, string stamp)
    { this.roots = roots; this.handles = handles; this.stamp = stamp; }

    /// <summary>Number of locked files. The caller retains the returned object for the whole session.</summary>
    public int Count => handles.Count;

    /// <summary>Open only read-shared files and verify their inventory again after acquiring every lock.</summary>
    public static RestoreInventory Acquire(string[] roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        string[] stableRoots = roots.Select(Path.GetFullPath).ToArray();
        var before = Scan(stableRoots); var handles = new List<FileStream>(before.Files.Length);
        try
        {
            foreach (string path in before.Files) handles.Add(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
            if (Scan(stableRoots).Stamp != before.Stamp) throw new IOException("GAME_DEV_RESTORE_PROOF_CHANGED");
            return new(stableRoots, handles, before.Stamp);
        }
        catch { foreach (var handle in handles) handle.Dispose(); throw; }
    }

    /// <summary>Recheck paths, metadata, links and open handles before reuse and after Build.</summary>
    public bool Matches()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return handles.All(handle => handle.CanRead) && Scan(roots).Stamp == stamp;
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

    private static (string[] Files, string Stamp) Scan(string[] roots)
    {
        var pending = new Stack<string>(); var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase); int entries = 0;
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
                if ((attributes & FileAttributes.Directory) != 0) { pending.Push(entry.FullName); continue; }
                files.Add(Path.GetFullPath(entry.FullName));
                if (files.Count > MaximumFiles) throw new IOException("GAME_DEV_RESTORE_PROOF_BOUNDS");
            }
        }
        string[] ordered = files.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            foreach (string path in ordered)
            {
                var info = new FileInfo(path);
                if (!info.Exists) throw new IOException("GAME_DEV_RESTORE_PROOF_MISSING");
                writer.Write(path); writer.Write(info.Length); writer.Write(info.LastWriteTimeUtc.Ticks);
            }
        return (ordered, Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)))));
    }
}
