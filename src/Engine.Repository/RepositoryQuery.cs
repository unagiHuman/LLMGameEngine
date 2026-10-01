using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Engine.Repository;

/// <summary>Shared read-only query API. Every operation rechecks additions, deletions and all source hashes.</summary>
public sealed class RepositoryQuery
{
    private readonly string root;
    private readonly RepositoryIndex index;
    private readonly Dictionary<string, RepositoryFile> files;
    private readonly Dictionary<string, int[]> trigrams;
    private RepositoryQuery(string root, RepositoryIndex index)
    { this.root = Path.GetFullPath(root); this.index = index; files = index.Files.ToDictionary(f => f.Path, StringComparer.Ordinal); trigrams = index.Trigrams.ToDictionary(t => t.Key, t => t.Files, StringComparer.Ordinal); }
    public string IndexRevision => index.IndexRevision;
    public string ScopeHash => index.ScopeHash;
    public string? SourceRevision => index.SourceRevision;
    public static RepositoryQuery OpenVerified(string root, string indexDirectory)
    {
        byte[] bytes = RepositoryFiles.Read(indexDirectory, "index.json", RepositoryLimits.MaximumIndexBytes);
        using var document = RepositoryFiles.StrictJson(bytes, 64);
        var index = JsonSerializer.Deserialize(bytes, RepositoryJsonContext.Default.RepositoryIndex) ?? throw new RepositoryException("INDEX_FORMAT");
        Validate(index); var query = new RepositoryQuery(root, index); query.VerifyFresh(); return query;
    }
    private static void Validate(RepositoryIndex index)
    {
        if (index.SchemaVersion != 1 || index.ContractId != RepositoryLimits.Contract || !RepositoryFiles.ValidHash(index.IndexRevision) ||
            !RepositoryFiles.ValidHash(index.ScopeHash) || !RepositoryFiles.ValidHash(index.ProfileHash) || index.Profile is null ||
            index.Files is not { Length: > 0 and <= RepositoryLimits.MaximumFiles } || index.Symbols is null || index.Symbols.Length > RepositoryLimits.MaximumSymbols ||
            index.Relations is null || index.Relations.Length > RepositoryLimits.MaximumRelations || index.Nodes is null || index.Edges is null ||
            index.Unresolved is null || index.Coverage is null || index.Trigrams is null || index.CompilerDiagnostics is null)
            throw new RepositoryException("INDEX_FORMAT");
        RepositoryFiles.ValidateProfile(index.Profile);
        if (index.IndexRevision != RepositoryFiles.ComputeIndexRevision(index)) throw new RepositoryException("INDEX_HASH");
        if (index.Files.Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != index.Files.Length ||
            !index.Files.Select(f => f.Path).SequenceEqual(index.Files.Select(f => f.Path).Order(StringComparer.Ordinal))) throw new RepositoryException("INDEX_ORDER");
        long total = 0; var fileMap = index.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var file in index.Files)
        {
            _ = RepositoryFiles.Relative(file.Path); RepositoryFiles.ValidateUnicode(file.Text);
            total += file.ByteLength;
            if (!RepositoryFiles.ValidHash(file.Sha256) || file.ByteLength is < 0 or > RepositoryLimits.MaximumFileBytes || file.Classification is not ("source" or "generated")) throw new RepositoryException("INDEX_FILE");
        }
        if (total > RepositoryLimits.MaximumSourceBytes || index.ScopeHash != RepositoryFiles.ScopeHash(index.Files)) throw new RepositoryException("INDEX_SCOPE");
        void Location(RepositoryLocation? location)
        {
            if (location is null) return;
            if (!fileMap.TryGetValue(location.File, out var file) || location.FileHash != file.Sha256 || location != RepositoryFiles.Location(file, location.Start, location.Length)) throw new RepositoryException("INDEX_LOCATION");
        }
        foreach (var symbol in index.Symbols) Location(symbol.Location);
        foreach (var relation in index.Relations) Location(relation.Location);
        foreach (var node in index.Nodes) Location(node.Location);
        foreach (var edge in index.Edges) Location(edge.Location);
        foreach (var unresolved in index.Unresolved) Location(unresolved.Location);
        if (index.Trigrams.Select(t => t.Key).Distinct(StringComparer.Ordinal).Count() != index.Trigrams.Length || index.Trigrams.Any(t => t.Files is null || t.Files.Any(i => i < 0 || i >= index.Files.Length) || !t.Files.SequenceEqual(t.Files.Distinct().Order()))) throw new RepositoryException("INDEX_TRIGRAM");
    }
    public void VerifyFresh()
    {
        try
        {
            byte[] profile = RepositoryFiles.Read(root, index.ProfilePath, 65536);
            if (RepositoryFiles.Hash(profile) != index.ProfileHash) throw new RepositoryException("INDEX_STALE", index.ProfilePath);
            RepositoryFile[] current = RepositoryFiles.Snapshot(root, index.Profile);
            if (current.Length != index.Files.Length || RepositoryFiles.ScopeHash(current) != index.ScopeHash ||
                current.Zip(index.Files).Any(p => p.First != p.Second)) throw new RepositoryException("INDEX_STALE");
        }
        catch (RepositoryException error) when (error.Code is "REPOSITORY_MISSING" or "REPOSITORY_ENCODING" or "REPOSITORY_BINARY")
        { throw new RepositoryException("INDEX_STALE", error.Path); }
    }
    public RepositoryReply Search(string query, int pageSize = 32, string? cursor = null, bool includeGenerated = false, bool useTrigrams = true)
    {
        VerifyFresh(); Query(query); var results = new List<RepositoryHit>(); var omitted = new List<RepositoryOmission>();
        var candidates = new HashSet<int>(Enumerable.Range(0, index.Files.Length));
        if (useTrigrams) foreach (string key in RepositoryFiles.TrigramKeys(query))
        { if (!trigrams.TryGetValue(key, out var posting)) { candidates.Clear(); break; } candidates.IntersectWith(posting); }
        foreach (int ordinal in candidates.Order())
        {
            var file = index.Files[ordinal]; int position = 0; bool hidden = file.Classification == "generated" && !includeGenerated;
            while (position <= file.Text.Length - query.Length)
            {
                int found = file.Text.IndexOf(query, position, StringComparison.Ordinal); if (found < 0) break;
                if (hidden) { omitted.Add(new(file.Path, "generated output hidden; prefer verified origin in source map")); break; }
                results.Add(new("text", file.Path + ":" + found.ToString(CultureInfo.InvariantCulture), query, RepositoryFiles.Location(file, found, query.Length)));
                if (results.Count > RepositoryLimits.MaximumMatches) throw new RepositoryException("QUERY_RESULT_LIMIT");
                position = found + 1;
            }
        }
        return Page("search", query + "\0" + (includeGenerated ? "generated" : "source"), results, omitted, pageSize, cursor);
    }
    public RepositoryReply Symbols(string query, int pageSize = 32, string? cursor = null)
    {
        VerifyFresh(); Query(query);
        return Page("symbols", query, index.Symbols.Where(s => s.Name.Contains(query, StringComparison.Ordinal) || s.QualifiedName.Contains(query, StringComparison.Ordinal))
            .Select(s => new RepositoryHit("symbol", s.Id, s.Signature, s.Location)), [], pageSize, cursor);
    }
    public RepositoryReply Definition(string symbol) => SymbolPage("definition", symbol, 128, null);
    public RepositoryReply References(string symbol, int pageSize = 32, string? cursor = null) => SymbolPage("references", symbol, pageSize, cursor);
    public RepositoryReply Hierarchy(string symbol, int pageSize = 32, string? cursor = null) => SymbolPage("hierarchy", symbol, pageSize, cursor);
    public RepositoryReply Calls(string symbol, int pageSize = 32, string? cursor = null) => SymbolPage("calls", symbol, pageSize, cursor);
    private RepositoryReply SymbolPage(string operation, string symbol, int pageSize, string? cursor)
    {
        VerifyFresh(); Query(symbol);
        var definition = index.Symbols.Where(s => s.Id == symbol).ToArray();
        if (definition.Length == 0) throw new RepositoryException("SYMBOL_NOT_FOUND", symbol);
        IEnumerable<RepositoryHit> results = operation == "definition" ? definition.Select(s => new RepositoryHit("definition", s.Id, s.Signature, s.Location)) :
            index.Relations.Where(r => operation switch
            {
                "references" => r.Kind == "reference" && r.To == symbol,
                "hierarchy" => r.Kind is "inherits" or "implements" or "overrides" && (r.From == symbol || r.To == symbol),
                "calls" => r.Kind == "calls" && (r.From == symbol || r.To == symbol), _ => false
            }).Select(r => new RepositoryHit(r.Kind, r.From + "→" + r.To + ":" + r.Location.File + ":" + r.Location.Start.ToString(CultureInfo.InvariantCulture), r.Resolution, r.Location, r.From == symbol ? r.To : r.From));
        return Page(operation, symbol, results, [], pageSize, cursor);
    }
    public RepositoryReply Impact(string id, int pageSize = 32, string? cursor = null)
    {
        VerifyFresh(); Query(id); var reachable = Reachable(id);
        return Page("impact", id, index.Nodes.Where(n => reachable.Contains(n.Id)).Select(n => new RepositoryHit(n.Kind, n.Id, n.Name, n.Location)), [], pageSize, cursor);
    }
    private HashSet<string> Reachable(string id)
    {
        if (!index.Nodes.Any(n => n.Id == id) && !index.Symbols.Any(s => s.Id == id)) throw new RepositoryException("DOMAIN_NOT_FOUND", id);
        var found = new HashSet<string>(StringComparer.Ordinal) { id }; var queue = new Queue<string>(); queue.Enqueue(id);
        while (queue.TryDequeue(out string? current))
        {
            foreach (var edge in index.Edges.Where(e => e.From == current).OrderBy(e => e.To, StringComparer.Ordinal)) if (found.Add(edge.To)) queue.Enqueue(edge.To);
            foreach (var edge in index.Relations.Where(e => e.From == current && e.Kind == "calls").OrderBy(e => e.To, StringComparer.Ordinal)) if (found.Add(edge.To)) queue.Enqueue(edge.To);
            if (found.Count > 4096) throw new RepositoryException("GRAPH_RESULT_LIMIT");
        }
        return found;
    }
    public RepositoryReply BuildContext(string id, int maxBytes, int maxTokens, string? cursor = null)
    {
        VerifyFresh(); Query(id);
        if (maxBytes is < 2048 or > RepositoryLimits.MaximumReplyBytes || maxTokens is < 2048 or > RepositoryLimits.MaximumReplyBytes) throw new RepositoryException("CONTEXT_BUDGET");
        int budget = Math.Min(maxBytes, maxTokens); var reachable = Reachable(id); var selected = new List<RepositoryHit>();
        foreach (var node in index.Nodes.Where(n => reachable.Contains(n.Id) && n.Location is not null).OrderBy(n => n.Id, StringComparer.Ordinal))
            selected.Add(Excerpt(node.Kind, node.Id, node.Location!));
        foreach (var symbol in index.Symbols.Where(s => reachable.Contains(s.Id)).OrderBy(s => s.Id, StringComparer.Ordinal)) selected.Add(Excerpt("code", symbol.Id, symbol.Location));
        foreach (var diagnostic in index.CompilerDiagnostics.Where(d => d.Location is not null && selected.Any(s => s.Location!.File == d.Location.File)).Take(8))
            selected.Add(new("diagnostic", diagnostic.ProjectId + ":" + diagnostic.Code, diagnostic.Message, diagnostic.Location));
        var candidates = selected.DistinctBy(s => s.Kind + "\0" + s.Id + "\0" + s.Location?.Start).OrderBy(s => s.Id, StringComparer.Ordinal).ThenBy(s => s.Kind, StringComparer.Ordinal).ToArray();
        string query = id + "\0" + maxBytes.ToString(CultureInfo.InvariantCulture) + "\0" + maxTokens.ToString(CultureInfo.InvariantCulture);
        int offset = DecodeCursor("context", query, cursor, candidates.Length); var reply = Base("context", id); reply.MaximumBytes = maxBytes; reply.MaximumTokens = maxTokens;
        // Keep bounded unresolved/omission metadata inside the exact serialized response budget.
        // At the minimum budget, locations for unresolved diagnostics alone can consume the packet.
        // Keep an explicit short summary; the immutable index retains every full diagnostic/range.
        reply.Unresolved = budget < 4096
            ? index.Unresolved.Take(1).Select(u => u with { Id = Short(u.Id, 64), Reason = Short(u.Reason, 48), Location = null }).ToArray()
            : index.Unresolved.Take(4).Select(u => u with { Reason = Short(u.Reason, 128) }).ToArray();
        if (budget < 4096)
        {
            reply.Coverage = "Partial details and unresolved locations are retained in the index.";
            reply.BudgetPolicy = "Full UTF-8 packet bytes; one byte per conservative unit; actual tokens unmeasured.";
        }
        reply.TotalResults = candidates.Length; var accepted = new List<RepositoryHit>(); int next = offset;
        for (; next < candidates.Length; next++)
        {
            var candidate = candidates[next]; accepted.Add(candidate); reply.Results = accepted.ToArray();
            reply.Cursor = next + 1 < candidates.Length ? EncodeCursor("context", query, next + 1) : null;
            reply.Omitted = next + 1 < candidates.Length ? [new("remaining", "byte/token bound; continue with cursor")] : [];
            if (Serialize(reply).Length > budget)
            {
                accepted.RemoveAt(accepted.Count - 1);
                if (accepted.Count == 0)
                {
                    int remaining = Math.Max(0, candidate.Text.Length - 1);
                    while (remaining > 0)
                    {
                        if (char.IsHighSurrogate(candidate.Text[remaining - 1])) remaining--;
                        var truncated = candidate with { Text = candidate.Text[..remaining], Location = candidate.Kind == "diagnostic" || candidate.Location is null ? candidate.Location :
                            RepositoryFiles.Location(files[candidate.Location.File], candidate.Location.Start, remaining) };
                        reply.Results = [truncated]; reply.Omitted = [new(candidate.Id, "excerpt truncated to fit byte/token bound")];
                        if (Serialize(reply).Length <= budget) { accepted.Add(truncated); next++; break; }
                        remaining /= 2;
                    }
                    if (accepted.Count == 0) throw new RepositoryException("CONTEXT_METADATA_BUDGET");
                }
                break;
            }
        }
        reply.Results = accepted.ToArray(); reply.Cursor = next < candidates.Length ? EncodeCursor("context", query, next) : null;
        if (next < candidates.Length && !reply.Omitted.Any(o => o.Reason.StartsWith("excerpt", StringComparison.Ordinal))) reply.Omitted = [new("remaining", "byte/token bound; continue with cursor")];
        if (Serialize(reply).Length > budget) throw new RepositoryException("CONTEXT_METADATA_BUDGET");
        return reply;
    }
    private RepositoryHit Excerpt(string kind, string id, RepositoryLocation location)
    {
        var file = files[location.File]; int start = location.Start;
        while (start > 0 && file.Text[start - 1] != '\n') start--;
        int end = Math.Min(file.Text.Length, Math.Max(location.Start + location.Length, start + 1));
        while (end < file.Text.Length && file.Text[end] != '\n' && end - start < 4096) end++;
        end = Math.Min(end, start + 4096); if (end > start && char.IsHighSurrogate(file.Text[end - 1])) end--;
        return new(kind, id, file.Text[start..end], RepositoryFiles.Location(file, start, end - start));
    }
    private static string Short(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    private RepositoryReply Page(string operation, string query, IEnumerable<RepositoryHit> source, IEnumerable<RepositoryOmission> omitted, int pageSize, string? cursor)
    {
        if (pageSize is < 1 or > RepositoryLimits.MaximumPageSize) throw new RepositoryException("QUERY_PAGE_SIZE");
        var all = source.Distinct().OrderBy(h => h.Location?.File ?? "", StringComparer.Ordinal).ThenBy(h => h.Location?.Start ?? -1).ThenBy(h => h.Id, StringComparer.Ordinal).ToArray();
        if (all.Length > RepositoryLimits.MaximumMatches) throw new RepositoryException("QUERY_RESULT_LIMIT");
        int offset = DecodeCursor(operation, query, cursor, all.Length); var reply = Base(operation, query);
        reply.TotalResults = all.Length; reply.Results = all.Skip(offset).Take(pageSize).ToArray();
        reply.Cursor = offset + reply.Results.Length < all.Length ? EncodeCursor(operation, query, offset + reply.Results.Length) : null;
        reply.Omitted = omitted.Distinct().Take(32).ToArray();
        if (Serialize(reply).Length > RepositoryLimits.MaximumReplyBytes) throw new RepositoryException("QUERY_REPLY_SIZE");
        return reply;
    }
    private RepositoryReply Base(string operation, string query) => new()
    { SourceRevision = index.SourceRevision, SourceRevisionReason = index.SourceRevisionReason, RevisionOrigin = index.RevisionOrigin, WorktreeStatus = index.WorktreeStatus, IndexRevision = index.IndexRevision, ScopeHash = index.ScopeHash, Operation = operation, Query = query,
        Unresolved = index.Unresolved.Take(16).ToArray(), Coverage = index.Coverage.All(c => c.Status == "complete") ? "explicit compile sets fully bound; domain coverage remains declared/limited" : "partial binding; compiler diagnostics and unresolved entries are retained in index" };
    private static void Query(string query)
    { if (string.IsNullOrEmpty(query) || query.Length > RepositoryLimits.MaximumQueryCharacters) throw new RepositoryException("QUERY_TEXT"); RepositoryFiles.ValidateUnicode(query); }
    private string EncodeCursor(string operation, string query, int offset)
    {
        string hash = RepositoryFiles.Hash(operation + "\0" + query); string value = index.IndexRevision + "\0" + hash + "\0" + offset.ToString(CultureInfo.InvariantCulture);
        var cursor = new RepositoryCursor(1, index.IndexRevision, hash, offset, RepositoryFiles.Hash(value));
        return Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(cursor, RepositoryJsonContext.Default.RepositoryCursor));
    }
    private int DecodeCursor(string operation, string query, string? text, int count)
    {
        if (text is null) return 0; if (text.Length > 2048) throw new RepositoryException("QUERY_CURSOR");
        try
        {
            byte[] bytes = Convert.FromBase64String(text); using var json = RepositoryFiles.StrictJson(bytes);
            var cursor = JsonSerializer.Deserialize(bytes, RepositoryJsonContext.Default.RepositoryCursor) ?? throw new RepositoryException("QUERY_CURSOR");
            string hash = RepositoryFiles.Hash(operation + "\0" + query); string value = index.IndexRevision + "\0" + hash + "\0" + cursor.Offset.ToString(CultureInfo.InvariantCulture);
            if (cursor.Version != 1 || cursor.IndexRevision != index.IndexRevision || cursor.QueryHash != hash || cursor.Checksum != RepositoryFiles.Hash(value) || cursor.Offset < 0 || cursor.Offset >= count)
                throw new RepositoryException("QUERY_CURSOR");
            return cursor.Offset;
        }
        catch (Exception error) when (error is FormatException or JsonException) { throw new RepositoryException("QUERY_CURSOR"); }
    }
    public static byte[] Serialize(RepositoryReply reply) => JsonSerializer.SerializeToUtf8Bytes(reply, RepositoryJsonContext.Default.RepositoryReply);
}
