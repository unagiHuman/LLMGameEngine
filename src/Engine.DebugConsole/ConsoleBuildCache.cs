using System.Diagnostics;
using System.ComponentModel;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.DebugConsole;

internal sealed record ConsoleBuildProductFile(string Path, long Bytes, string Sha256);
internal sealed record ConsoleBuildCopyTiming(double ProcessMs, double CopyMs);
internal sealed record ConsoleBuildCacheResult(int Schema, string Status, string? Products, bool CacheHit,
    string? InputKey, string Runtime, bool ReuseSupported, double TotalMs, double RestoreMs, double BuildMs,
    ConsoleBuildProductFile[]? Files);

/// <summary>Only the accepted cache product is copied into the immutable Console attempt.</summary>
internal static class ConsoleBuildCache
{
    internal static async Task<bool?> Build(string root, string candidateProject, string originalProject,
        string runtime, string restoreMode, string output, string? dotnet = null)
    {
        root = Path.GetFullPath(root);
        string helper = Path.Combine(root, "eng", "private", "development-build-cache.ps1");
        if (!File.Exists(helper) || (dotnet is not null && !Path.GetFullPath(dotnet).Equals(
            Path.Combine(root, ".tools", "dotnet", "dotnet.exe"), StringComparison.OrdinalIgnoreCase))) return null;
        var start = new ProcessStartInfo("pwsh") { WorkingDirectory = root, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[] { "-NoProfile", "-File", helper, "-Root", root,
            "-CandidateProject", candidateProject, "-OriginalProject", originalProject, "-Runtime", runtime,
            "-RestoreMode", restoreMode, "-OutputDirectory", output }) start.ArgumentList.Add(argument);
        start.Environment["DOTNET_CLI_HOME"] = Path.Combine(root, ".cache", "dotnet-home");
        start.Environment["NUGET_PACKAGES"] = Path.Combine(root, ".cache", "nuget", "packages");
        start.Environment["DOTNET_NOLOGO"] = "1"; start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        var processTimer = Stopwatch.StartNew(); Process? started;
        try { started = Process.Start(start); }
        catch (Win32Exception error) when (error.NativeErrorCode is 2 or 3) { return null; }
        using var process = started ?? throw new InvalidOperationException("CONSOLE_BUILD_CACHE_START");
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(10)); }
        catch { if (!process.HasExited) process.Kill(true); throw; }
        File.WriteAllText(Path.Combine(output, "build-cache.stdout.log"), await stdout, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "build-cache.stderr.log"), await stderr, new UTF8Encoding(false));
        processTimer.Stop();
        string receipt = Path.Combine(output, "build-cache.json");
        if (!File.Exists(receipt)) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_RECEIPT: " + receipt);
        var result = JsonSerializer.Deserialize(File.ReadAllBytes(receipt), ConsoleBuildCacheJson.Default.ConsoleBuildCacheResult)
            ?? throw new InvalidOperationException("CONSOLE_BUILD_CACHE_RECEIPT");
        if (result.Schema != 1 || result.Runtime != runtime) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_RECEIPT");
        if (process.ExitCode == 3 && result.Status == "unsupported" && !result.ReuseSupported) return null;
        if (process.ExitCode != 0 || result.Status != "passed" || !result.ReuseSupported ||
            string.IsNullOrEmpty(result.InputKey) || string.IsNullOrEmpty(result.Products) || result.Files is not { Length: > 0 })
            throw new InvalidOperationException("CONSOLE_BUILD_CACHE_FAILED: " + receipt);
        string products = Path.GetFullPath(result.Products);
        string cacheRoot = Path.GetFullPath(Path.Combine(root, ".cache", "console-build", "cache")) + Path.DirectorySeparatorChar;
        if (!products.StartsWith(cacheRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_PATH");
        var copyTimer = Stopwatch.StartNew();
        CopyProducts(products, Path.Combine(output, "products"), result.Files);
        copyTimer.Stop();
        File.WriteAllText(Path.Combine(output, "build-cache-copy.json"), JsonSerializer.Serialize(
            new ConsoleBuildCopyTiming(processTimer.Elapsed.TotalMilliseconds, copyTimer.Elapsed.TotalMilliseconds),
            ConsoleBuildCacheJson.Default.ConsoleBuildCopyTiming) + "\n", new UTF8Encoding(false));
        return result.CacheHit;
    }

    private static void CopyProducts(string source, string target, ConsoleBuildProductFile[] files)
    {
        source = Path.GetFullPath(source); target = Path.GetFullPath(target);
        if (Directory.Exists(target) || File.Exists(target)) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_OUTPUT_EXISTS");
        var expected = new Dictionary<string, ConsoleBuildProductFile>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            string path = Path.GetFullPath(Path.Combine(target, file.Path));
            if (Path.IsPathRooted(file.Path) || !path.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                file.Bytes < 0 || file.Sha256.Length != 64 || !expected.TryAdd(file.Path.Replace('\\', '/'), file))
                throw new InvalidOperationException("CONSOLE_BUILD_CACHE_MANIFEST");
        }
        var targetDirectories = new List<string> { target };
        var copies = new List<(string Source, string Target, ConsoleBuildProductFile File)>();

        static void RejectLinkAncestors(string directory)
        {
            for (DirectoryInfo? parent = new(directory); parent is not null; parent = parent.Parent)
                if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_LINK");
        }
        void CheckTree(string tree, bool prepareCopies)
        {
            RejectLinkAncestors(tree);
            var observed = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>(); pending.Push(tree);
            while (pending.TryPop(out string? directory))
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_LINK");
                foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_LINK");
                    string relative = Path.GetRelativePath(tree, entry);
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (prepareCopies) targetDirectories.Add(Path.Combine(target, relative));
                        pending.Push(entry);
                    }
                    else
                    {
                        if (!expected.TryGetValue(relative.Replace('\\', '/'), out var file) || !observed.Add(relative.Replace('\\', '/')))
                            throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_SET");
                        if (new FileInfo(entry).Length != file.Bytes) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_COPY");
                        if (prepareCopies) copies.Add((entry, Path.Combine(target, relative), file));
                    }
                }
            }
            if (!observed.SetEquals(expected.Keys)) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_SET");
        }

        // Validate the complete source layout before copying anything. The task
        // list and expected manifest are read-only during bounded parallel work.
        CheckTree(source, true);
        foreach (string directory in targetDirectories) Directory.CreateDirectory(directory);
        RejectLinkAncestors(target);
        var writtenHandles = new ConcurrentBag<FileStream>();
        try
        {
            Parallel.ForEach(copies, new ParallelOptions { MaxDegreeOfParallelism = 4 }, copy =>
            {
                if ((File.GetAttributes(copy.Source) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_LINK");
                const int bufferBytes = 1024 * 1024;
                // CopyTo rents a buffer only for active workers. Retained target
                // handles have no internal buffer proportional to the file count.
                using var input = new FileStream(copy.Source, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
                var written = new FileStream(copy.Target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.SequentialScan);
                try { writtenHandles.Add(written); }
                catch { written.Dispose(); throw; }
                if (input.Length != copy.File.Bytes) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_COPY");
                input.CopyTo(written, bufferBytes); written.Flush();
                if (written.Length != copy.File.Bytes) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_COPY");
                // Read the actual target bytes while the same exclusive handle
                // remains open, avoiding a second path-based open after Copy.
                written.Position = 0;
                if (!Convert.ToHexStringLower(SHA256.HashData(written)).Equals(copy.File.Sha256, StringComparison.Ordinal))
                    throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_COPY");
            });
            // Every verified target remains exclusive until both final layouts
            // have passed, so same-length edits cannot slip between these checks.
            CheckTree(source, false); CheckTree(target, false);
        }
        catch (AggregateException error)
        {
            // Physics converts InvalidOperationException into a failed candidate,
            // preserving its current Runner rather than accepting a partial copy.
            throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_COPY", error);
        }
        finally
        {
            Exception? closeFailure = null;
            foreach (var written in writtenHandles)
            {
                try { written.Dispose(); }
                catch (Exception error) { closeFailure ??= error; }
            }
            if (closeFailure is not null) throw new InvalidOperationException("CONSOLE_BUILD_CACHE_PRODUCT_COPY", closeFailure);
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConsoleBuildCacheResult))]
[JsonSerializable(typeof(ConsoleBuildCopyTiming))]
internal partial class ConsoleBuildCacheJson : JsonSerializerContext;
