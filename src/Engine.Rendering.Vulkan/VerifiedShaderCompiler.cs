using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Windows development Job owns read locks on every verified tool byte, rather than trusting only metadata.</summary>
internal sealed class VerifiedShaderCompiler : IDisposable
{
    private const string WindowsArchiveSha256 = "fc922f214b5d115f663932e59e80e0f6b6cc6fae140979cf307da6459b6f8f33";
    private const string MacArchiveSha256 = "fa46822c92d81404a7951de3746093985c1e6f520f4b533e2aa3bea576f0f2f0";
    internal static string ArchiveSha256 => OperatingSystem.IsMacOS() ? MacArchiveSha256 : WindowsArchiveSha256;
    private readonly List<FileStream> retained = [];
    internal string CompilerPath { get; private set; } = "";
    private VerifiedShaderCompiler() { }
    internal static VerifiedShaderCompiler Open(string engineRoot)
    {
        var snapshot = new VerifiedShaderCompiler();
        try { snapshot.Verify(Path.GetFullPath(engineRoot)); return snapshot; }
        catch { snapshot.Dispose(); throw; }
    }
    private FileStream Lock(string path)
    {
        for (string? p = Path.GetFullPath(path); p is not null; p = Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new RenderContractException("SHADER_COMPILER_PATH");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); retained.Add(stream); return stream;
    }
    private static string Hash(FileStream stream)
    { stream.Position = 0; string hash = Convert.ToHexStringLower(SHA256.HashData(stream)); stream.Position = 0; return hash; }
    // SHA-256 of the files of the pinned slang-2026.19-macos-aarch64.tar.gz that slangc loads.
    private void VerifyMac(string root)
    {
        (string Name, string Sha256)[] pins =
        [
            ("bin/slangc", "d1d7dd986a765023b269efae76442107e521f2497f5145245dd87cd6e25e22cc"),
            ("lib/libslang-compiler.0.2026.19.dylib", "4647f4bfa92233fc3aa65d855bb6ec8b454bb57e64b3f8c6c60349cc139b0f48"),
            ("lib/libslang-glsl-module-2026.19.dylib", "b1b0b54055b5ac5f49972fc8eabbeedaaa8ee6459e4453d64cbab39cc5693f7b"),
            ("lib/libslang-glslang-2026.19.dylib", "f8bf5f42b89d2dfd56a0d77738057b0b2a988306b2577b7d08118c89299ad9e1"),
            ("lib/libslang-llvm.dylib", "25c46256a3b39d4c06d10ace26525b3c9a752d64ba59ba9d6c3d5f6b31e65b01"),
            ("lib/libslang-rt.0.2026.19.dylib", "b865febe1bfd87f713e6ccfd3a049360673ba56d64ab2768ca4b687f8399ac80"),
        ];
        string install = Path.Combine(root, ".tools/slang-2026.19-macos-aarch64");
        foreach (var pin in pins)
            if (Hash(Lock(Path.Combine(install, pin.Name))) != pin.Sha256)
                throw new RenderContractException("SHADER_COMPILER_BYTES");
        CompilerPath = Path.Combine(install, "bin/slangc");
    }
    private void Verify(string root)
    {
        if (OperatingSystem.IsMacOS()) { VerifyMac(root); return; }
        if (!OperatingSystem.IsWindows()) throw new RenderContractException("SHADER_COMPILER_HOST");
        var manifest = Lock(Path.Combine(root, "eng/shader-toolchain.json"));
        if (manifest.Length is <= 0 or > 65536) throw new RenderContractException("SHADER_COMPILER_ID");
        using var document = JsonDocument.Parse(manifest); var t = document.RootElement;
        if (t.GetProperty("schemaVersion").GetInt32() != 1 || t.GetProperty("version").GetString() != "2026.19" ||
            t.GetProperty("host").GetString() != "windows-x86_64" || t.GetProperty("archive").GetString() != "slang-2026.19-windows-x86_64.zip" ||
            t.GetProperty("sha256").GetString() != ArchiveSha256 || t.GetProperty("target").GetString() != "spirv" || t.GetProperty("profile").GetString() != "spirv_1_3")
            throw new RenderContractException("SHADER_COMPILER_ID");
        if (t.TryGetProperty("sdkBinaries", out var binaries) && binaries.GetBoolean())
        {
            // SHA-256 of each bin/*.dll and bin/*.exe entry of the pinned archive.
            // Never use a digest supplied by the installation being checked.
            (string Name, string Sha256)[] pins =
            [
                ("gfx.dll", "940bb626b182c284ce8cc7a3ff5cc868d85698595fed9ae830618efd42403a64"),
                ("slang-compiler.dll", "26cc5c10d7b7fd4e160f11a7bcef835a9fb42a240e6265d28b0f8ab587de057c"),
                ("slang-glsl-module.dll", "46aaeb00345b6042f92d1969cadee1d9dce61bec9337121296bce6742365310c"),
                ("slang-glslang.dll", "33949342117f8d195a581d5a23689c2819400f5a161706d73148f0dc0db1c13a"),
                ("slang-rt.dll", "4f4689e199e3748dcbdf7f0ccd6baffb07d0d3edc19928563f3ea047711f6dc0"),
                ("slang.dll", "1bac13fe0e09e52d0359e8263dba80f744d61f26f2c3be11db0ea1464e428525"),
                ("slang.exe", "9749e676520c4a438c33876b03c0890011da4784ba8c2515f93b7e87a69a0cd5"),
                ("slangc.exe", "ed6092430562bfe4d82696abcef23134efdc15caff1f7cfc730b8bb26d930ddb"),
                ("slangd.exe", "8a5ff464deebcc816931de3a68ee295a35a00084f584d25f6eb85279710fa862"),
                ("slangi.exe", "ba4063c77f07d6be87f4563138d59591909fde6797be288b863adc2f4f324e1a"),
                ("slang-llvm.dll", "833d4f62e08e4720ca0b7edb176058f6b445c6ae23a124a345086937ec09cc13"),
            ];
            string bin = Path.Combine(root, ".tools/slang-2026.19/bin");
            foreach (var pin in pins)
                if (Hash(Lock(Path.Combine(bin, pin.Name))) != pin.Sha256)
                    throw new RenderContractException("SHADER_COMPILER_BYTES");
            CompilerPath = Path.Combine(bin, "slangc.exe");
            return;
        }
        var archive = Lock(Path.Combine(root, ".tools/downloads/slang-2026.19-windows-x86_64.zip"));
        if (Hash(archive) != ArchiveSha256) throw new RenderContractException("SHADER_COMPILER_ARCHIVE");
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true); int checkedFiles = 0;
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("bin/", StringComparison.Ordinal) && e.FullName.Count(c => c == '/') == 1 &&
            (e.FullName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))))
        {
            if (Path.GetFileName(entry.FullName).Contains("..", StringComparison.Ordinal)) throw new RenderContractException("SHADER_COMPILER_PATH");
            using var source = entry.Open(); string expected = Convert.ToHexStringLower(SHA256.HashData(source));
            var installed = Lock(Path.Combine(root, ".tools/slang-2026.19", entry.FullName));
            if (Hash(installed) != expected) throw new RenderContractException("SHADER_COMPILER_BYTES");
            checkedFiles++;
        }
        if (checkedFiles == 0) throw new RenderContractException("SHADER_COMPILER_BYTES");
        CompilerPath = Path.Combine(root, ".tools/slang-2026.19/bin/slangc.exe");
        // Compilation also checks the fixed executable identity immediately before every Process.Start.
    }
    public void Dispose() { foreach (var stream in retained) stream.Dispose(); retained.Clear(); }
}
