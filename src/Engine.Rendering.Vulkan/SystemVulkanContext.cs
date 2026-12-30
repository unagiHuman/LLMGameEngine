using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Silk.NET.Core.Contexts;

namespace Engine.Rendering.Vulkan;

/// <summary>The systems whose Vulkan is MoltenVK and whose window handle is a CAMetalLayer.</summary>
internal static class AppleHost
{
    internal static bool IsCurrent => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();
}

// The NativeAOT host targets linux-bionic-arm64. OperatingSystem.IsAndroid()
// is not a reliable test for that build.
internal static class AndroidHost
{
#if ENGINE_ANDROID
    internal static bool IsCurrent => true;
#else
    internal static bool IsCurrent => false;
#endif
}

/// <summary>System loader; bypasses Silk's assembly-file resolver for NativeAOT.</summary>
internal sealed class SystemVulkanContext : INativeContext
{
    private nint _library;
    internal string LibraryPath { get; }
    internal string LibrarySha256 { get; }

    internal SystemVulkanContext()
    {
#if ENGINE_ANDROID
        // Android owns the loader and selects the driver in the app's linker namespace.
        // Do not resolve a private filesystem path or report a digest of an unrelated file.
        LibraryPath = "libvulkan.so";
        LibrarySha256 = string.Empty;
#else
        if (OperatingSystem.IsMacOS()) LibraryPath = MoltenVkPath();
        else if (OperatingSystem.IsIOS()) LibraryPath = BundledMoltenVkPath();
        else if (OperatingSystem.IsWindows()) LibraryPath = Path.Combine(Environment.SystemDirectory, "vulkan-1.dll");
        else throw new NotSupportedException("W3/W4 system-loader adapter currently supports Windows, macOS and iOS only; other platforms are unverified.");
        LibrarySha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(LibraryPath)));
#endif
        _library = NativeLibrary.Load(LibraryPath);
    }

    /// <summary>macOS has no system Vulkan: MoltenVK beside the product, else the Homebrew installation.</summary>
    private static string MoltenVkPath()
    {
        string[] candidates = [Path.Combine(AppContext.BaseDirectory, "libMoltenVK.dylib"), "/opt/homebrew/lib/libMoltenVK.dylib", "/usr/local/lib/libMoltenVK.dylib"];
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new NotSupportedException("MoltenVK 1.3 or later is required on macOS. Looked in: " + string.Join(", ", candidates));
    }

    /// <summary>iOS loads only code signed with the app: the MoltenVK framework inside the app bundle.</summary>
    private static string BundledMoltenVkPath()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Frameworks", "MoltenVK.framework", "MoltenVK");
        return File.Exists(path) ? path
            : throw new NotSupportedException("MoltenVK 1.3 or later is required on iOS as Frameworks/MoltenVK.framework of the app. Looked in: " + path);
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
