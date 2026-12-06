using System.Security.Cryptography;

namespace Engine.Rendering.Live;

/// <summary>The optional shared scene file for the game skeleton's Three.js material module.</summary>
public static class ThreeShaderSources
{
    /// <summary>Return the fixed companion path when the game opts in by supplying ThreeScene.cs.</summary>
    public static string? Companion(string materialModule)
    {
        if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(materialModule), "MaterialModule.cs.txt")) return null;
        string path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(materialModule))!, "ThreeScene.cs");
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
