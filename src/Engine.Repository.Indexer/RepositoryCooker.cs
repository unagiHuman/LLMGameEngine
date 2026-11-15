using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Repository;
using Microsoft.CodeAnalysis.CSharp;

namespace Engine.Repository.Indexer;

public static class RepositoryCooker
{
    public static RepositoryIndex Cook(string root, string profilePath, string? declaredRevision = null)
    {
        string? sdk = typeof(RepositoryCooker).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(a => a.Key == "CompilerSdkVersion")?.Value;
        if (!RuntimeFeature.IsDynamicCodeSupported || sdk != "10.0.403" || typeof(CSharpCompilation).Assembly.GetName().Version?.ToString() != "5.9.0.0") throw new RepositoryException("INDEXER_TOOLCHAIN");
        profilePath = RepositoryFiles.Relative(profilePath); var profile = RepositoryFiles.LoadProfile(root, profilePath);
        var files = RepositoryFiles.Snapshot(root, profile);
        if (!files.Any(f => f.Path == profilePath)) throw new RepositoryException("INDEXER_PROFILE_OUTSIDE_SCOPE", profilePath);
        var index = new RepositoryIndex { ProfilePath = profilePath, ProfileHash = RepositoryFiles.Hash(RepositoryFiles.Read(root, profilePath, 65536)), Profile = profile, Files = files, ScopeHash = RepositoryFiles.ScopeHash(files) };
        GitProvenance(root, index, declaredRevision);
        var postings = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < files.Length; i++) foreach (string key in RepositoryFiles.TrigramKeys(files[i].Text))
        { if (!postings.TryGetValue(key, out var list)) postings[key] = list = []; list.Add(i); }
        index.Trigrams = postings.Select(p => new RepositoryTrigram(p.Key, p.Value.ToArray())).ToArray();
        RepositorySemantics.Build(index);
        RepositoryDomain.Build(index);
        // Refuse to publish a mixed capture if any file changed while semantic cooking ran.
        if (RepositoryFiles.ScopeHash(RepositoryFiles.Snapshot(root, profile)) != index.ScopeHash || RepositoryFiles.Hash(RepositoryFiles.Read(root, profilePath, 65536)) != index.ProfileHash) throw new RepositoryException("INDEX_STALE");
        index.IndexRevision = RepositoryFiles.ComputeIndexRevision(index); return index;
    }
    private static byte[]? Git(string root, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = Path.GetFullPath(root), UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            string safeRoot = Path.GetFullPath(root);
            for (string? ancestor = safeRoot; ancestor is not null; ancestor = Path.GetDirectoryName(ancestor))
                if (Directory.Exists(Path.Combine(ancestor, ".git")) || File.Exists(Path.Combine(ancestor, ".git"))) { safeRoot = ancestor; break; }
            start.ArgumentList.Add("-c"); start.ArgumentList.Add("safe.directory=" + safeRoot.Replace('\\', '/'));
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!; using var output = new MemoryStream(); byte[] buffer = new byte[8192]; int read;
            while ((read = process.StandardOutput.BaseStream.Read(buffer)) > 0)
            { if (output.Length + read > RepositoryLimits.MaximumFileBytes) { process.Kill(); return null; } output.Write(buffer, 0, read); }
            _ = process.StandardError.ReadToEnd(); process.WaitForExit(); return process.ExitCode == 0 ? output.ToArray() : null;
        }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }
    private static void GitProvenance(string root, RepositoryIndex index, string? declared)
    {
        if (declared is not null && (declared.Length != 40 || !declared.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))) throw new RepositoryException("REPOSITORY_REVISION");
        index.CallerDeclaredRevision = declared; byte[]? head = Git(root, "rev-parse", "HEAD"); byte[]? top = Git(root, "rev-parse", "--show-toplevel");
        string? revision = head is null ? null : Encoding.UTF8.GetString(head).Trim();
        if (revision is not { Length: 40 } || top is null)
        {
            index.SourceRevision = null; index.SourceRevisionReason = "Git HEAD/root unavailable; caller declaration is not treated as an observed commit";
            index.RevisionOrigin = "unavailable"; index.WorktreeStatus = "unknown"; return;
        }
        if (declared is not null && declared != revision) throw new RepositoryException("REPOSITORY_REVISION_MISMATCH");
        index.SourceRevision = revision; index.SourceRevisionReason = null; index.RevisionOrigin = "observed git rev-parse HEAD; current file state compared separately";
        string gitRoot = Path.GetFullPath(Encoding.UTF8.GetString(top).Trim()); string prefix = Path.GetRelativePath(gitRoot, Path.GetFullPath(root)).Replace('\\', '/');
        var committed = new List<RepositoryReferenceFile>(); bool equal = true;
        foreach (var file in index.Files)
        {
            string gitPath = (prefix == "." ? "" : prefix + "/") + file.Path; byte[]? bytes = Git(root, "show", revision + ":" + gitPath);
            if (bytes is null) { equal = false; continue; }
            string hash = RepositoryFiles.Hash(bytes); committed.Add(new(file.Path, hash)); if (hash != file.Sha256) equal = false;
        }
        index.CommittedFileHashes = committed.ToArray(); index.WorktreeStatus = equal && committed.Count == index.Files.Length ? "indexed files match observed commit" : "indexed scope differs from commit; scopeHash/fileHashes bind worktree content";
    }
}
