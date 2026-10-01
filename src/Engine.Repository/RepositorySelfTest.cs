using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Engine.Repository;

/// <summary>Runtime-independent bounded acceptance; expected semantic sets are frozen before cooking.</summary>
public static class RepositorySelfTest
{
    public static RepositoryTestReport Run(string root, string indexDirectory, string fixturePath, string outputDirectory)
    {
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory)) throw new RepositoryException("REPOSITORY_OUTPUT_EXISTS");
        Directory.CreateDirectory(outputDirectory); var report = new RepositoryTestReport(); var checks = new List<RepositoryCheck>();
        void Check(string id, bool pass, string actual, string expected) => checks.Add(new(id, pass, actual, expected));
        void Reject(string id, Action action, string expected)
        {
            string actual = "accepted"; try { action(); } catch (RepositoryException error) { actual = error.Code; }
            Check(id, actual == expected, actual, expected);
        }
        try
        {
            byte[] fixtureBytes = File.ReadAllBytes(fixturePath); if (fixtureBytes.Length > 65536) throw new RepositoryException("REPOSITORY_FIXTURE"); using var parsed = RepositoryFiles.StrictJson(fixtureBytes);
            report.FixtureSha256 = RepositoryFiles.Hash(fixtureBytes);
            var fixture = JsonSerializer.Deserialize(fixtureBytes, RepositoryJsonContext.Default.RepositoryFixture) ?? throw new RepositoryException("REPOSITORY_FIXTURE");
            if (fixture.SchemaVersion != 1 || fixture.SuiteVersion != "w13-w16-repository-v1" || fixture.ExpectedSymbolIds is not { Length: > 0 and <= 128 } || fixture.ExpectedCallPairs is null || fixture.ExpectedHierarchyPairs is null) throw new RepositoryException("REPOSITORY_FIXTURE");
            var query = RepositoryQuery.OpenVerified(root, indexDirectory); byte[] indexBytes = RepositoryFiles.Read(indexDirectory, "index.json", RepositoryLimits.MaximumIndexBytes);
            var index = JsonSerializer.Deserialize(indexBytes, RepositoryJsonContext.Default.RepositoryIndex)!;
            report.IndexRevision = index.IndexRevision; report.ScopeHash = index.ScopeHash;
            string actualSymbols = string.Join("\n", index.Symbols.Where(s => s.ProjectId == "fixture").Select(s => s.Id).Distinct().Order(StringComparer.Ordinal));
            string expectedSymbols = string.Join("\n", fixture.ExpectedSymbolIds.Order(StringComparer.Ordinal)); Check("exact-symbol-set", actualSymbols == expectedSymbols, actualSymbols, expectedSymbols);
            string[] calls = index.Relations.Where(r => r.Kind == "calls" && r.From.StartsWith("fixture|", StringComparison.Ordinal) && r.To.StartsWith("fixture|", StringComparison.Ordinal)).Select(r => r.From + "→" + r.To).Distinct().Order(StringComparer.Ordinal).ToArray();
            Check("exact-call-set", calls.SequenceEqual(fixture.ExpectedCallPairs.Order(StringComparer.Ordinal)), string.Join("\n", calls), string.Join("\n", fixture.ExpectedCallPairs.Order(StringComparer.Ordinal)));
            string[] hierarchy = index.Relations.Where(r => r.Kind is "inherits" or "overrides" && r.From.StartsWith("fixture|", StringComparison.Ordinal)).Select(r => r.Kind + ":" + r.From + "→" + r.To).Distinct().Order(StringComparer.Ordinal).ToArray();
            Check("exact-hierarchy-set", hierarchy.SequenceEqual(fixture.ExpectedHierarchyPairs.Order(StringComparer.Ordinal)), string.Join("\n", hierarchy), string.Join("\n", fixture.ExpectedHierarchyPairs.Order(StringComparer.Ordinal)));
            Check("fixture-complete-binding", index.Coverage.Single(c => c.ProjectId == "fixture").Status == "complete", index.Coverage.Single(c => c.ProjectId == "fixture").Status, "complete");
            Check("partial-binding-explicit", index.Coverage.Any(c => c.ProjectId == "partial" && c.Status == "partial") && index.CompilerDiagnostics.Any(d => d.ProjectId == "partial" && d.Severity == "Error") && index.Unresolved.Any(u => u.Kind == "semantic"), "partial/error/unresolved", "partial/error/unresolved");
            foreach (string text in new[] { "AlphaNeedle", "Al", "😀", "Agent" })
            {
                var expected = new List<string>();
                foreach (var file in index.Files) for (int offset = 0; offset <= file.Text.Length - text.Length; offset++)
                    if (string.CompareOrdinal(file.Text, offset, text, 0, text.Length) == 0) expected.Add(file.Path + ":" + offset.ToString(CultureInfo.InvariantCulture));
                var hits = new List<RepositoryHit>(); string? cursor = null;
                do { var page = query.Search(text, 128, cursor, true); hits.AddRange(page.Results); cursor = page.Cursor; } while (cursor is not null);
                string actual = string.Join("\n", hits.Select(h => h.Location!.File + ":" + h.Location.Start.ToString(CultureInfo.InvariantCulture)));
                Check("trigram-pages-" + text, actual == string.Join("\n", expected), RepositoryFiles.Hash(actual), RepositoryFiles.Hash(string.Join("\n", expected)));
                var direct = query.Search(text, 128, null, true, false); var filtered = query.Search(text, 128, null, true, true);
                Check("trigram-full-scan-" + text, RepositoryQuery.Serialize(direct).AsSpan().SequenceEqual(RepositoryQuery.Serialize(filtered)), RepositoryFiles.Hash(RepositoryQuery.Serialize(filtered)), RepositoryFiles.Hash(RepositoryQuery.Serialize(direct)));
            }
            var sameName = query.Symbols("Agent", 128); Check("namespace-disambiguation", sameName.Results.Count(r => r.Id.EndsWith("T:Fixture.A.Agent", StringComparison.Ordinal) || r.Id.EndsWith("T:Fixture.B.Agent", StringComparison.Ordinal)) == 2, "2", "2");
            string intMethod = "fixture|RepositoryFixture|M:Fixture.Shared.Overloads.M(System.Int32)";
            Check("overload-reference", query.References(intMethod, 128).Results.Any(r => r.Kind == "reference"), query.References(intMethod, 128).Results.Length.ToString(CultureInfo.InvariantCulture), ">0");
            var hidden = query.Search("MotionComponent", 128); Check("generated-origin-priority", hidden.Omitted.Any(o => o.Reason.Contains("generated", StringComparison.Ordinal)) && hidden.Results.All(r => index.Files.Single(f => f.Path == r.Location!.File).Classification != "generated"), "generated hidden; source returned", "generated hidden; source returned");
            string field = "field:40000000-0000-4000-8000-000000000001";
            var impact = query.Impact(field, 128); Check("typed-domain-chain", impact.Results.Any(r => r.Kind == "component") && impact.Results.Any(r => r.Kind == "scene-v1-motion") && impact.Results.Any(r => r.Kind == "scenario-manifest") && impact.Results.Any(r => r.Kind == "code"), string.Join(",", impact.Results.Select(r => r.Kind).Distinct().Order(StringComparer.Ordinal)), "field/component/scene/system/scenario");
            Check("prefab-unresolved", impact.Unresolved.Any(u => u.Kind == "prefab"), "unresolved", "unresolved");
            string large = "fixture|RepositoryFixture|F:Fixture.Shared.Constants.Large";
            var context = query.BuildContext(large, 2048, 2048); byte[] contextBytes = RepositoryQuery.Serialize(context);
            Check("context-full-response-budget", contextBytes.Length <= 2048 && context.Results.Length > 0 && context.Omitted.Any(o => o.Reason.Contains("truncated", StringComparison.Ordinal)), contextBytes.Length.ToString(CultureInfo.InvariantCulture), "<=2048; truncated excerpt");
            Check("context-utf16-source-slice", context.Results.Where(r => r.Kind != "diagnostic" && r.Location is not null).All(r => index.Files.Single(f => f.Path == r.Location!.File).Text.Substring(r.Location!.Start, r.Location.Length) == r.Text), "exact source slice", "exact source slice");
            var pack = query.BuildContext(field, 4096, 4096); Check("context-domain-budget", RepositoryQuery.Serialize(pack).Length <= 4096, RepositoryQuery.Serialize(pack).Length.ToString(CultureInfo.InvariantCulture), "<=4096 including metadata/cursor");
            var firstPage = query.Search("Agent", 1, null, true); if (firstPage.Cursor is null) throw new RepositoryException("REPOSITORY_FIXTURE_CURSOR");
            Reject("cursor-other-query", () => query.Search("AlphaNeedle", 1, firstPage.Cursor, true), "QUERY_CURSOR"); Reject("cursor-malformed", () => query.Search("Agent", 1, "broken", true), "QUERY_CURSOR");
            var oldCursor = JsonSerializer.Deserialize(Convert.FromBase64String(firstPage.Cursor), RepositoryJsonContext.Default.RepositoryCursor)!;
            string oversizedOffset = query.IndexRevision + "\0" + oldCursor.QueryHash + "\0" + int.MaxValue.ToString(CultureInfo.InvariantCulture);
            string outOfRange = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(oldCursor with { Offset = int.MaxValue, Checksum = RepositoryFiles.Hash(oversizedOffset) }, RepositoryJsonContext.Default.RepositoryCursor));
            Reject("cursor-out-of-range", () => query.Search("Agent", 1, outOfRange, true), "QUERY_CURSOR");
            Reject("context-small-budget", () => query.BuildContext(field, 100, 100), "CONTEXT_BUDGET");
            Reject("query-size-limit", () => query.Search(new string('a', 513)), "QUERY_TEXT"); Reject("page-size-limit", () => query.Search("Agent", 129), "QUERY_PAGE_SIZE");
            var mcp = new RepositoryMcp(query); _ = mcp.Dispatch("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"fixture\",\"version\":\"1\"}}}");
            _ = mcp.Dispatch("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            using (var result = JsonDocument.Parse(mcp.Dispatch("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"repository_search\",\"arguments\":{\"query\":\"Agent\",\"pageSize\":1,\"includeGenerated\":true}}}")!))
                Check("mcp-same-api-bytes", result.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString() == RepositoryFiles.StrictUtf8.GetString(RepositoryQuery.Serialize(firstPage)), "same canonical query packet", "same canonical query packet");
            using (var list = JsonDocument.Parse(mcp.Dispatch("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}")!)) Check("mcp-read-only-eight-tools", list.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength() == 8, "8", "8");
            using (var forbidden = JsonDocument.Parse(mcp.Dispatch("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"shell\",\"arguments\":{}}}")!)) Check("mcp-no-shell", forbidden.RootElement.TryGetProperty("error", out _), "rejected", "rejected");
            var uninitialized = new RepositoryMcp(query);
            using (var invalid = JsonDocument.Parse(uninitialized.Dispatch("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/list\"}")!)) Check("mcp-before-initialization", invalid.RootElement.TryGetProperty("error", out _), "rejected", "rejected");
            using (var invalid = JsonDocument.Parse(uninitialized.Dispatch("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"unsupported\",\"capabilities\":{},\"clientInfo\":{\"name\":\"fixture\",\"version\":\"1\"}}}")!)) Check("mcp-unsupported-protocol", invalid.RootElement.TryGetProperty("error", out _), "rejected", "rejected");
            using (var invalid = JsonDocument.Parse(mcp.Dispatch("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/list\",\"params\":{\"cursor\":\"not-supported\"}}")!)) Check("mcp-list-cursor-rejected", invalid.RootElement.TryGetProperty("error", out _), "rejected", "rejected");
            using (var invalid = JsonDocument.Parse(mcp.Dispatch("{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/call\",\"params\":{\"name\":\"repository_definition\",\"arguments\":{\"symbol\":\"unused\",\"pageSize\":1}}}")!)) Check("mcp-definition-unsupported-option", invalid.RootElement.TryGetProperty("error", out _), "rejected", "rejected");
            string controlledRoot = Path.Combine(outputDirectory, "controlled"); string controlledIndex = Path.Combine(outputDirectory, "controlled-index"); Directory.CreateDirectory(controlledRoot); Directory.CreateDirectory(controlledIndex);
            foreach (var file in index.Files) { string path = RepositoryFiles.Resolve(controlledRoot, file.Path, true); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, RepositoryFiles.Read(root, file.Path)); }
            File.WriteAllBytes(Path.Combine(controlledIndex, "index.json"), indexBytes); var controlled = RepositoryQuery.OpenVerified(controlledRoot, controlledIndex);
            string changed = index.Files.First(f => f.Path.StartsWith("Code/", StringComparison.Ordinal)).Path; byte[] saved = RepositoryFiles.Read(controlledRoot, changed);
            File.AppendAllText(RepositoryFiles.Resolve(controlledRoot, changed), "\n// changed", RepositoryFiles.StrictUtf8); Reject("stale-edit", () => controlled.Search("Agent"), "INDEX_STALE"); File.WriteAllBytes(RepositoryFiles.Resolve(controlledRoot, changed), saved);
            string added = RepositoryFiles.Resolve(controlledRoot, "Code/Added.cs", true); File.WriteAllText(added, "// added", RepositoryFiles.StrictUtf8); Reject("stale-addition", () => controlled.Search("Agent"), "INDEX_STALE"); File.Delete(added);
            File.Delete(RepositoryFiles.Resolve(controlledRoot, changed)); Reject("stale-deletion", () => controlled.Search("Agent"), "INDEX_STALE"); File.WriteAllBytes(RepositoryFiles.Resolve(controlledRoot, changed, true), saved);
            Directory.CreateDirectory(Path.Combine(controlledRoot, "Code", "obj")); File.WriteAllText(Path.Combine(controlledRoot, "Code", "obj", "ignored.cs"), "secret marker", RepositoryFiles.StrictUtf8);
            Directory.CreateDirectory(Path.Combine(controlledRoot, "Code", ".agents")); File.WriteAllText(Path.Combine(controlledRoot, "Code", ".agents", "ignored.cs"), "secret marker", RepositoryFiles.StrictUtf8);
            Check("excluded-paths", controlled.Search("secret marker").TotalResults == 0, "0", "0");
            Reject("outside-root", () => RepositoryFiles.Read(controlledRoot, "../outside.txt"), "REPOSITORY_PATH");
            Reject("profile-scope-limit", () => RepositoryFiles.ValidateProfile(new RepositoryProfile { SchemaVersion = 1, Roots = Enumerable.Range(0, 33).Select(i => "r" + i).ToArray(), Extensions = [".cs"] }), "REPOSITORY_PROFILE");
            string huge = RepositoryFiles.Resolve(controlledRoot, "Code/Huge.cs", true); File.WriteAllBytes(huge, new byte[RepositoryLimits.MaximumFileBytes + 1]); Reject("file-byte-limit", () => controlled.Search("Agent"), "REPOSITORY_SIZE"); File.Delete(huge);
            var tampered = JsonSerializer.Deserialize(indexBytes, RepositoryJsonContext.Default.RepositoryIndex)!; tampered.ScopeHash = new string('0', 64); File.WriteAllBytes(Path.Combine(controlledIndex, "index.json"), JsonSerializer.SerializeToUtf8Bytes(tampered, RepositoryJsonContext.Default.RepositoryIndex));
            Reject("index-corrupt-hash", () => RepositoryQuery.OpenVerified(controlledRoot, controlledIndex), "INDEX_HASH"); File.WriteAllBytes(Path.Combine(controlledIndex, "index.json"), indexBytes);
            var wrongVersion = oldCursor with { IndexRevision = new string('0', 64) }; string wrongCursor = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(wrongVersion, RepositoryJsonContext.Default.RepositoryCursor));
            Reject("cursor-other-index", () => query.Search("Agent", 1, wrongCursor, true), "QUERY_CURSOR");
            File.WriteAllBytes(Path.Combine(outputDirectory, "search.json"), RepositoryQuery.Serialize(firstPage)); File.WriteAllBytes(Path.Combine(outputDirectory, "context.json"), contextBytes); File.WriteAllBytes(Path.Combine(outputDirectory, "impact.json"), RepositoryQuery.Serialize(impact));
        }
        catch (Exception error) when (error is RepositoryException or JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        { Check("suite-completed", false, error is RepositoryException repository ? repository.Code : error.GetType().Name, "completed"); }
        report.Checks = checks.ToArray(); report.PassedCases = checks.Count(c => c.Passed); report.FailedCases = checks.Count - report.PassedCases; report.Status = report.FailedCases == 0 ? "passed" : "failed";
        report.RawPayload = report.SuiteVersion + "\n" + report.FixtureSha256 + "\n" + report.IndexRevision + "\n" + string.Join("\n", checks.Select(c => c.Id + "|" + c.Passed + "|" + RepositoryFiles.Hash(c.Actual) + "|" + RepositoryFiles.Hash(c.Expected))) + "\n";
        report.RawFingerprint = RepositoryFiles.Hash(report.RawPayload); File.WriteAllBytes(Path.Combine(outputDirectory, "report.json"), JsonSerializer.SerializeToUtf8Bytes(report, RepositoryJsonContext.Default.RepositoryTestReport)); return report;
    }
}
