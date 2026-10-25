using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Engine.Rendering;

// The Browser SDK statically links an unchanged, public-domain musl SHA256 implementation.
// Ownership stays in C#: one pinned input, one stack digest, no native allocation or retained pointer.
internal static partial class RenderMeshHashBackend
{
    internal static unsafe string Compute(ReadOnlySpan<byte> bytes)
    {
        if (!OperatingSystem.IsBrowser()) return Convert.ToHexStringLower(SHA256.HashData(bytes));
        Span<byte> digest = stackalloc byte[32];
        fixed (byte* input = bytes)
        fixed (byte* output = digest)
            if (ComputeNative(input, bytes.Length, output) != 1) throw new RenderContractException("MESH_HASH_NATIVE");
        return Convert.ToHexStringLower(digest);
    }

    [LibraryImport("__Internal", EntryPoint = "engine_mesh_sha256")]
    private static unsafe partial int ComputeNative(byte* data, int length, byte* digest);
}
