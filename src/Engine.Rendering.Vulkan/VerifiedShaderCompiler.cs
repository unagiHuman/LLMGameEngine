using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Windows development Job owns read locks on every verified tool byte, rather than trusting only metadata.</summary>
internal sealed class VerifiedShaderCompiler : IDisposable
{
    internal const string ArchiveSha256 = "fc922f214b5d115f663932e59e80e0f6b6cc6fae140979cf307da6459b6f8f33";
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
    private void Verify(string root)
    {
        if (!OperatingSystem.IsWindows()) throw new RenderContractException("SHADER_COMPILER_HOST");
        var manifest = Lock(Path.Combine(root, "eng/shader-toolchain.json"));
        if (manifest.Length is <= 0 or > 65536) throw new RenderContractException("SHADER_COMPILER_ID");
        using var document = JsonDocument.Parse(manifest); var t = document.RootElement;
        if (t.GetProperty("schemaVersion").GetInt32() != 1 || t.GetProperty("version").GetString() != "2026.19" ||
            t.GetProperty("host").GetString() != "windows-x86_64" || t.GetProperty("archive").GetString() != "slang-2026.19-windows-x86_64.zip" ||
            t.GetProperty("sha256").GetString() != ArchiveSha256 || t.GetProperty("target").GetString() != "spirv" || t.GetProperty("profile").GetString() != "spirv_1_3")
            throw new RenderContractException("SHADER_COMPILER_ID");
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
