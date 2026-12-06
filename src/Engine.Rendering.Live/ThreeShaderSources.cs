using System.Security.Cryptography;

namespace Engine.Rendering.Live;

/// <summary>The optional scene file shared by the game skeleton's Three.js author modules.</summary>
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

    internal static string Hash(ReadOnlySpan<byte> module, ReadOnlySpan<byte> scene)
    {
        Span<byte> hashes = stackalloc byte[64];
        SHA256.HashData(module, hashes[..32]);
        SHA256.HashData(scene, hashes[32..]);
        return Convert.ToHexString(SHA256.HashData(hashes));
    }
}
