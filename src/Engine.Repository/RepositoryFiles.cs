using System.Globalization;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Engine.Repository;

public static class RepositoryFiles
{
    private static readonly ConditionalWeakTable<RepositoryFile, int[]> LineStarts = new();
    public static readonly UTF8Encoding StrictUtf8 = new(false, true);
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string Hash(string text) => Hash(StrictUtf8.GetBytes(text));
    public static bool ValidHash(string? hash) => hash is { Length: 64 } && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public static string Relative(string path)
    {
        if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path) || path.Contains(':') || path.Contains('\0')) throw new RepositoryException("REPOSITORY_PATH", path);
        string value = path.Replace('\\', '/');
        if (value.Split('/').Any(part => part is "" or "." or "..")) throw new RepositoryException("REPOSITORY_PATH", path);
        return value;
    }
    public static string Resolve(string root, string relative, bool allowMissing = false)
    {
        string normalized = Relative(relative); string absoluteRoot = Path.GetFullPath(root);
        // Reparse points anywhere in an input's ancestry are rejected, including the supplied root.
        for (string? ancestor = absoluteRoot; ancestor is not null; ancestor = Path.GetDirectoryName(ancestor))
            if (Directory.Exists(ancestor) && (File.GetAttributes(ancestor) & FileAttributes.ReparsePoint) != 0)
                throw new RepositoryException("REPOSITORY_REPARSE", relative);
        string current = absoluteRoot;
        foreach (string part in normalized.Split('/'))
        {
            current = Path.Combine(current, part);
            if (!File.Exists(current) && !Directory.Exists(current))
            { if (allowMissing) continue; throw new RepositoryException("REPOSITORY_MISSING", relative); }
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new RepositoryException("REPOSITORY_REPARSE", relative);
        }
        return current;
    }
    public static byte[] Read(string root, string relative, int limit = RepositoryLimits.MaximumFileBytes)
    {
        string path = Resolve(root, relative); var info = new FileInfo(path);
        if (info.Length < 0 || info.Length > limit) throw new RepositoryException("REPOSITORY_SIZE", relative);
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length > limit) throw new RepositoryException("REPOSITORY_SIZE", relative);
        return bytes;
    }
    public static JsonDocument StrictJson(byte[] bytes, int maximumDepth = 32)
    {
        try
        {
            _ = StrictUtf8.GetString(bytes);
            var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = maximumDepth });
            try { Walk(document.RootElement); return document; } catch { document.Dispose(); throw; }
        }
        catch (Exception error) when (error is JsonException or DecoderFallbackException or InvalidOperationException)
        { throw new RepositoryException("REPOSITORY_JSON"); }
    }
    private static void Walk(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            { if (!keys.Add(property.Name)) throw new RepositoryException("REPOSITORY_DUPLICATE_PROPERTY"); ValidateUnicode(property.Name); Walk(property.Value); }
        }
        else if (element.ValueKind == JsonValueKind.Array) foreach (var value in element.EnumerateArray()) Walk(value);
        else if (element.ValueKind == JsonValueKind.String) ValidateUnicode(element.GetString()!);
    }
    public static void ValidateUnicode(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i])) { if (++i >= text.Length || !char.IsLowSurrogate(text[i])) throw new RepositoryException("REPOSITORY_UNICODE"); }
            else if (char.IsLowSurrogate(text[i])) throw new RepositoryException("REPOSITORY_UNICODE");
        }
    }
    public static RepositoryProfile LoadProfile(string root, string profilePath)
    {
        byte[] bytes = Read(root, profilePath, 65536); using var parsed = StrictJson(bytes);
        var profile = JsonSerializer.Deserialize(bytes, RepositoryJsonContext.Default.RepositoryProfile) ?? throw new RepositoryException("REPOSITORY_PROFILE");
        ValidateProfile(profile); return profile;
    }
    public static void ValidateProfile(RepositoryProfile profile)
    {
        if (profile.SchemaVersion != 1 || profile.Roots is not { Length: >= 1 and <= 32 } || profile.Extensions is not { Length: >= 1 and <= 32 } ||
            profile.RootFiles is null || profile.RootFiles.Length > 64 || profile.Projects is null || profile.Projects.Length > 32 ||
            profile.SourceMaps is null || profile.SourceMaps.Length > 32 || profile.SceneRoots is null || profile.SceneRoots.Length > 32 || profile.ScenarioManifests is null || profile.ScenarioManifests.Length > 64 || profile.DomainBindings is null || profile.DomainBindings.Length > 128 || profile.DomainBindings.Any(b => b is null || b.DomainId is not { Length: > 0 and <= 512 } || b.ProjectId is not { Length: > 0 and <= 128 } || b.QualifiedSymbol is not { Length: > 0 and <= 512 }))
            throw new RepositoryException("REPOSITORY_PROFILE");
        foreach (string path in profile.Roots.Concat(profile.RootFiles).Concat(profile.SourceMaps).Concat(profile.SceneRoots).Concat(profile.ScenarioManifests))
        { _ = Relative(path); if (path.Replace('\\', '/').Split('/').Any(IsExcluded)) throw new RepositoryException("REPOSITORY_EXCLUDED", path); }
        if (profile.Extensions.Any(e => e is null || e.Length is < 2 or > 16 || e[0] != '.' || e.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-')))) throw new RepositoryException("REPOSITORY_PROFILE");
        if (profile.Roots.Distinct(StringComparer.OrdinalIgnoreCase).Count() != profile.Roots.Length) throw new RepositoryException("REPOSITORY_PROFILE");
        if (profile.Projects.Any(p => p is null || p.Id is not { Length: > 0 and <= 128 } || p.AssemblyName is not { Length: > 0 and <= 128 } || p.SourceDirectories is null || p.SourceDirectories.Length > 32 || p.SourceFiles is null || p.SourceFiles.Length > 4096 || p.ProjectReferences is null || p.ProjectReferences.Length > 32 || p.ImplicitUsings is null || p.Defines is null)) throw new RepositoryException("REPOSITORY_PROFILE");
    }
    public static bool IsExcluded(string name) => RepositoryLimits.ExcludedNames.Contains(name, StringComparer.OrdinalIgnoreCase) || name.Equals("AGENTS.md", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".", StringComparison.Ordinal);
    public static RepositoryFile[] Snapshot(string root, RepositoryProfile profile)
    {
        ValidateProfile(profile); var paths = new SortedSet<string>(StringComparer.Ordinal); long total = 0;
        void Add(string path)
        {
            string relative = Path.GetRelativePath(Path.GetFullPath(root), path).Replace('\\', '/');
            if (paths.Count >= RepositoryLimits.MaximumFiles && !paths.Contains(relative)) throw new RepositoryException("REPOSITORY_FILE_LIMIT");
            paths.Add(Relative(relative));
        }
        void Visit(string directory, int depth = 0)
        {
            if (depth > 64) throw new RepositoryException("REPOSITORY_DEPTH");
            foreach (var item in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(item); if (IsExcluded(name)) continue;
                if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0) throw new RepositoryException("REPOSITORY_REPARSE", Path.GetRelativePath(root, item));
                if (Directory.Exists(item)) Visit(item, depth + 1); else if (profile.Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)) Add(item);
            }
        }
        foreach (string relative in profile.Roots) { string directory = Resolve(root, relative); if (!Directory.Exists(directory)) throw new RepositoryException("REPOSITORY_SCOPE", relative); Visit(directory); }
        foreach (string relative in profile.RootFiles) Add(Resolve(root, relative));
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Count) throw new RepositoryException("REPOSITORY_CASE_COLLISION");
        var files = new List<RepositoryFile>();
        foreach (string relative in paths)
        {
            byte[] bytes = Read(root, relative); total += bytes.Length; if (total > RepositoryLimits.MaximumSourceBytes) throw new RepositoryException("REPOSITORY_TOTAL_SIZE");
            string text; try { text = StrictUtf8.GetString(bytes); } catch (DecoderFallbackException) { throw new RepositoryException("REPOSITORY_ENCODING", relative); }
            if (text.Contains('\0')) throw new RepositoryException("REPOSITORY_BINARY", relative);
            ValidateUnicode(text);
            files.Add(new(relative, Hash(bytes), bytes.Length, text, relative.Split('/').Contains("Generated", StringComparer.OrdinalIgnoreCase) || text.StartsWith("// <auto-generated", StringComparison.Ordinal) ? "generated" : "source"));
        }
        return files.ToArray();
    }
    public static string ScopeHash(IEnumerable<RepositoryFile> files) => Hash(string.Concat(files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => f.Path + "\0" + f.Sha256 + "\0" + f.ByteLength.ToString(CultureInfo.InvariantCulture) + "\n")));
    public static RepositoryLocation Location(RepositoryFile file, int start, int length)
    {
        if (start < 0 || length < 0 || start > file.Text.Length - length) throw new RepositoryException("REPOSITORY_RANGE", file.Path);
        int[] starts = LineStarts.GetValue(file, value => { var lines = new List<int> { 0 }; for (int i = 0; i < value.Text.Length; i++) if (value.Text[i] == '\n') lines.Add(i + 1); return lines.ToArray(); });
        int Line(int offset) { int found = Array.BinarySearch(starts, offset); return found >= 0 ? found : ~found - 1; }
        int first = Line(start), last = Line(start + length);
        return new(file.Path, file.Sha256, start, length, first + 1, start - starts[first] + 1, last + 1, start + length - starts[last] + 1);
    }
    public static string[] TrigramKeys(string text)
    {
        string[] runes = text.EnumerateRunes().Select(r => r.ToString()).ToArray(); var keys = new SortedSet<string>(StringComparer.Ordinal);
        for (int i = 0; i + 2 < runes.Length; i++) keys.Add(runes[i] + runes[i + 1] + runes[i + 2]);
        return keys.ToArray();
    }
    public static string ComputeIndexRevision(RepositoryIndex index)
    {
        string previous = index.IndexRevision; index.IndexRevision = "";
        try { return Hash(JsonSerializer.SerializeToUtf8Bytes(index, RepositoryJsonContext.Default.RepositoryIndex)); }
        finally { index.IndexRevision = previous; }
    }
    public static void SaveIndex(RepositoryIndex index, string outputDirectory)
    {
        if (File.Exists(outputDirectory) || Directory.Exists(outputDirectory)) throw new RepositoryException("REPOSITORY_OUTPUT_EXISTS");
        index.IndexRevision = ComputeIndexRevision(index);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(index, RepositoryJsonContext.Default.RepositoryIndex);
        if (bytes.Length > RepositoryLimits.MaximumIndexBytes) throw new RepositoryException("REPOSITORY_INDEX_SIZE");
        Directory.CreateDirectory(outputDirectory); File.WriteAllBytes(Path.Combine(outputDirectory, "index.json"), bytes);
    }
}
