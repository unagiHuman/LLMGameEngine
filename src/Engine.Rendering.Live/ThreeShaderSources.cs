using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering.Live;

/// <summary>The optional scene sources shared by the game skeleton's Three author modules.</summary>
public static class ThreeShaderSources
{
    /// <summary>Return the fixed companion path when the game opts in by supplying ThreeScene.cs.</summary>
    public static string? Companion(string module)
    {
        string name = Path.GetFileName(module);
        if (!StringComparer.OrdinalIgnoreCase.Equals(name, "MaterialModule.cs.txt") &&
            !StringComparer.OrdinalIgnoreCase.Equals(name, "PostModule.cs.txt")) return null;
        string path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(module))!, "ThreeScene.cs");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Hash the locked module and, when supplied, its shared scene in that order.</summary>
    public static string Hash(Stream module, Stream? scene)
    {
        if (scene is null) return Convert.ToHexString(SHA256.HashData(module));
        Span<byte> hashes = stackalloc byte[64];
        SHA256.HashData(module, hashes[..32]);
        SHA256.HashData(scene, hashes[32..]);
        return Convert.ToHexString(SHA256.HashData(hashes));
    }

    // Keep the entry file first so the original two-file digest remains identical.
    internal static string[] Companions(string scene)
    {
        string root = Path.GetDirectoryName(scene)!;
        if (!File.Exists(scene)) throw new IOException("THREE_SHADER_SOURCE: ThreeScene.cs is missing.");
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("GAME_PRODUCT_SOURCE_LINK: AuthorShaders");
        var extras = new List<string>();
        var directories = new Stack<string>();
        directories.Push(root);
        while (directories.TryPop(out string? directory))
            foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (item.Name.ToLowerInvariant() is "bin" or "obj" or ".git" or ".build" or ".runs" or ".cache") continue;
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"GAME_PRODUCT_SOURCE_LINK: {item.FullName}");
                if ((item.Attributes & FileAttributes.Directory) != 0) directories.Push(item.FullName);
                else if (item.Extension.Equals(".cs", StringComparison.OrdinalIgnoreCase) &&
                    !item.FullName.Equals(scene, StringComparison.OrdinalIgnoreCase))
                {
                    extras.Add(item.FullName);
                    if (extras.Count > RenderLiveCompiler.MaximumSourceFiles - 2)
                        throw new IOException("LIVE_SOURCE_COUNT: AuthorShaders supports ThreeScene.cs and up to 30 additional C# files.");
                }
            }
        return [scene, ..extras.OrderBy(path => Relative(scene, path), StringComparer.Ordinal)];
    }

    private static string Relative(string scene, string path)
        => Path.GetRelativePath(Path.GetDirectoryName(scene)!, path).Replace('\\', '/');

    internal static string Hash(string module, string scene, IEnumerable<string> companions, Func<string, byte[]> fileHash)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(fileHash(module));
        foreach (string path in companions)
        {
            if (path != scene) hash.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(Relative(scene, path))));
            hash.AppendData(fileHash(path));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Keep the whole Three source set read-locked while verifying or cooking modules.</summary>
    public sealed class SourceSet : IDisposable
    {
        private readonly string scene;
        private readonly string[] paths;
        private readonly Dictionary<string, byte[]> hashes = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<FileStream> streams = [];

        public SourceSet(string scene)
        {
            this.scene = Path.GetFullPath(scene);
            paths = Companions(this.scene);
            long total = 0;
            try
            {
                foreach (string path in paths)
                {
                    var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    streams.Add(stream);
                    total = checked(total + stream.Length);
                    if (stream.Length > RenderLiveCompiler.MaximumSourceBytes || total > RenderLiveCompiler.MaximumTotalSourceBytes)
                        throw new IOException($"LIVE_SOURCE_SIZE: {path} exceeds the C# source budget.");
                    hashes.Add(path, SHA256.HashData(stream));
                }
            }
            catch { Dispose(); throw; }
        }

        public void ValidateCurrent()
        {
            if (!paths.SequenceEqual(Companions(scene), StringComparer.Ordinal))
                throw new IOException("SHADER_DEV_SOURCE_CHANGED: AuthorShaders source set changed.");
        }

        public string HashModule(Stream module, string path)
        {
            ValidateCurrent();
            return Hash(path, scene, paths, name => name == path ? SHA256.HashData(module) : hashes[name]);
        }

        public void Dispose()
        {
            foreach (var stream in streams) stream.Dispose();
            streams.Clear();
        }
    }
}
