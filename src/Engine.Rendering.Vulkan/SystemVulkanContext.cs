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
        if (OperatingSystem.IsMacOS()) LibraryPath = MoltenVkPath();
        else if (OperatingSystem.IsWindows()) LibraryPath = Path.Combine(Environment.SystemDirectory, "vulkan-1.dll");
        else throw new NotSupportedException("W3/W4 system-loader adapter currently supports Windows and macOS only; other platforms are unverified.");
        LibrarySha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(LibraryPath)));
        _library = NativeLibrary.Load(LibraryPath);
    }

    /// <summary>macOS has no system Vulkan: MoltenVK beside the product, else the Homebrew installation.</summary>
    private static string MoltenVkPath()
    {
        string[] candidates = [Path.Combine(AppContext.BaseDirectory, "libMoltenVK.dylib"), "/opt/homebrew/lib/libMoltenVK.dylib", "/usr/local/lib/libMoltenVK.dylib"];
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new NotSupportedException("MoltenVK 1.3 or later is required on macOS. Looked in: " + string.Join(", ", candidates));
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
