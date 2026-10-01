using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Silk.NET.Core.Contexts;

namespace Engine.Rendering.Vulkan;

/// <summary>Windows prototype loader; bypasses Silk's assembly-file resolver for NativeAOT.</summary>
internal sealed class SystemVulkanContext : INativeContext
{
    private nint _library;
    internal string LibraryPath { get; }
    internal string LibrarySha256 { get; }

    internal SystemVulkanContext()
    {
        if (!OperatingSystem.IsWindows())
            throw new NotSupportedException("W3/W4 system-loader adapter currently supports Windows only; other platforms are unverified.");
        LibraryPath = Path.Combine(Environment.SystemDirectory, "vulkan-1.dll");
        LibrarySha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(LibraryPath)));
        _library = NativeLibrary.Load(LibraryPath);
    }

    public nint GetProcAddress(string proc, int? slot = null)
    {
        ObjectDisposedException.ThrowIf(_library == 0, this);
        return NativeLibrary.GetExport(_library, proc);
    }

    public bool TryGetProcAddress(string proc, out nint address, int? slot = null)
    {
        ObjectDisposedException.ThrowIf(_library == 0, this);
        return NativeLibrary.TryGetExport(_library, proc, out address);
    }

    public void Dispose()
    {
        nint library = Interlocked.Exchange(ref _library, 0);
        if (library != 0) NativeLibrary.Free(library);
    }
}
