using System.Text;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Captures the complete source closure before compilation; no ambient include directories are passed to Slang.</summary>
public static class WebGpuShaderInputs
{
    private const string ReferencesPattern = @"^\s*(?:#\s*include\s+""(?<include>[^""\r\n]+)""|import\s+(?<import>[A-Za-z_][A-Za-z0-9_.]*)\s*;)";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static WebGpuShaderRequest FromFile(string sourcePath, string entryPoint, ShaderStage stage, string? sourceRoot = null)
    {
        string path = Path.GetFullPath(sourcePath);
        string root = sourceRoot is null ? FindRoot(Path.GetDirectoryName(path)!) : Path.GetFullPath(sourceRoot);
        string mainName = RelativePath(root, path);
        var captured = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Capture(path);
        string source = captured[mainName];
        captured.Remove(mainName);
        return new(source, entryPoint, stage)
        {
            SourceName = mainName,
            Dependencies = captured.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new WebGpuShaderDependency(p.Key, p.Value)).ToArray()
        };

        void Capture(string file)
        {
            string name = RelativePath(root, file);
            if (captured.ContainsKey(name)) return;
            if (!File.Exists(file)) throw Fail("WEBGPU_DEPENDENCY_MISSING", "The required source dependency was not found: " + name);
            if (new FileInfo(file).Length > 1048576 || captured.Count >= 128) throw Fail("WEBGPU_DEPENDENCY_BOUNDS", "Shader dependencies exceed the bounded source closure.");
            string content = File.ReadAllText(file, Utf8);
            captured.Add(name, content);
            foreach (string reference in References(content))
                Capture(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, reference.Replace('/', Path.DirectorySeparatorChar))));
        }
    }

    internal static WebGpuShaderDependency[] RequiredDependencies(WebGpuShaderRequest request)
    {
        if (request.Dependencies is null || request.Dependencies.Length > 128)
            throw Fail("WEBGPU_DEPENDENCY_BOUNDS", "At most 128 owned dependencies are supported.");
        string root = Path.Combine(Path.GetTempPath(), "webgpu-virtual-source");
        var declared = new Dictionary<string, WebGpuShaderDependency>(StringComparer.OrdinalIgnoreCase);
        int bytes = Utf8.GetByteCount(request.Source);
        foreach (WebGpuShaderDependency dependency in request.Dependencies)
        {
            if (dependency is null || dependency.Source is null) throw Fail("WEBGPU_DEPENDENCY", "Null dependencies are invalid.");
            string path = RelativePath(root, OwnedPath(root, dependency.Path));
            if (!declared.TryAdd(path, dependency with { Path = path }) || path.Equals(request.SourceName, StringComparison.OrdinalIgnoreCase))
                throw Fail("WEBGPU_DEPENDENCY_COLLISION", "Source dependencies have duplicate virtual paths.");
            bytes += Utf8.GetByteCount(dependency.Source);
            if (Utf8.GetByteCount(dependency.Source) > 1048576 || bytes > 4194304)
                throw Fail("WEBGPU_DEPENDENCY_BOUNDS", "Shader dependencies exceed the 4 MiB closure bound.");
        }
        var selected = new Dictionary<string, WebGpuShaderDependency>(StringComparer.OrdinalIgnoreCase);
        Visit(request.SourceName, request.Source);
        return selected.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value).ToArray();
        void Visit(string owner, string content)
        {
            foreach (string reference in References(content))
            {
                string ownerPath = OwnedPath(root, owner);
                string resolved = RelativePath(root, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ownerPath)!, reference)));
                if (resolved.Equals(request.SourceName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!declared.TryGetValue(resolved, out WebGpuShaderDependency? dependency))
                    throw Fail("WEBGPU_DEPENDENCY_MISSING", "The source closure is missing: " + resolved);
                if (selected.TryAdd(resolved, dependency)) Visit(resolved, dependency.Source);
            }
        }
    }

    private static IEnumerable<string> References(string source)
    {
        MatchCollection references = Regex.Matches(source, ReferencesPattern,
            RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(2));
        foreach (Match match in references)
            yield return match.Groups["include"].Success ? match.Groups["include"].Value : match.Groups["import"].Value.Replace('.', '/') + ".slang";
        int includeLines = Regex.Matches(source, @"^\s*#\s*include\b", RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(2)).Count;
        if (includeLines != references.Count(m => m.Groups["include"].Success))
            throw Fail("WEBGPU_DEPENDENCY_SYNTAX", "Only literal quoted includes are supported; every compiler input must be captured.");
        int importLines = Regex.Matches(source, @"^\s*(?:export\s+)?import\b", RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(2)).Count;
        if (importLines != references.Count(m => m.Groups["import"].Success))
            throw Fail("WEBGPU_DEPENDENCY_SYNTAX", "Only explicit named imports are supported; every compiler input must be captured.");
    }

    internal static string OwnedPath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':') || relative.Contains('\n') ||
            relative.Replace('\\', '/').Split('/').Any(p => p is "" or "." or ".."))
            throw Fail("WEBGPU_DEPENDENCY_PATH", "Source paths must be normalized relative files without traversal.");
        string path = Path.GetFullPath(Path.Combine(root, relative));
        _ = RelativePath(root, path);
        return path;
    }

    private static string RelativePath(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            throw Fail("WEBGPU_DEPENDENCY_PATH", "Source dependencies must remain under the explicit source root.");
        return relative;
    }

    private static string FindRoot(string directory)
    {
        for (string? current = directory; current is not null; current = Path.GetDirectoryName(current))
            if (File.Exists(Path.Combine(current, "AGENTS.md")) || File.Exists(Path.Combine(current, ".git")) || Directory.Exists(Path.Combine(current, ".git"))) return current;
        return directory;
    }
    private static WebGpuShaderCookException Fail(string code, string message) => new(code, message);
}
