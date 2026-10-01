using System.Globalization;
using System.Text;
using System.Text.Json;
using Engine.Repository;

namespace Engine.Repository.Indexer;

internal static class IndexerAcceptance
{
    internal static RepositoryTestReport Run(string fixturePath, string outputDirectory)
    {
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory)) throw new RepositoryException("REPOSITORY_OUTPUT_EXISTS");
        Directory.CreateDirectory(outputDirectory); var extras = new List<RepositoryCheck>();
        byte[] fixtureBytes = File.ReadAllBytes(fixturePath); using var parsed = RepositoryFiles.StrictJson(fixtureBytes);
        var fixture = JsonSerializer.Deserialize(fixtureBytes, RepositoryJsonContext.Default.RepositoryFixture) ?? throw new RepositoryException("REPOSITORY_FIXTURE");
        if (fixture.SchemaVersion != 1 || fixture.SuiteVersion != "w13-w16-repository-v1" || fixture.RequiredSourceFiles is null || fixture.RequiredSourceFiles.Length > 16) throw new RepositoryException("REPOSITORY_FIXTURE");
        string fixtureRoot = Path.GetDirectoryName(Path.GetFullPath(fixturePath))!;
        string templateRoot = RepositoryFiles.Resolve(fixtureRoot, fixture.Workspace); string workspace = Path.Combine(outputDirectory, "workspace"); Directory.CreateDirectory(workspace);
        void CopyDirectory(string source, string target)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(source).Order(StringComparer.Ordinal))
            {
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) throw new RepositoryException("REPOSITORY_REPARSE");
                string destination = Path.Combine(target, Path.GetFileName(entry));
                if (Directory.Exists(entry)) { Directory.CreateDirectory(destination); CopyDirectory(entry, destination); }
                else { if (new FileInfo(entry).Length > RepositoryLimits.MaximumFileBytes) throw new RepositoryException("REPOSITORY_SIZE"); File.Copy(entry, destination); }
            }
        }
        CopyDirectory(templateRoot, workspace);
        foreach (string path in fixture.RequiredSourceFiles)
        {
            byte[] bytes = RepositoryFiles.Read(Environment.CurrentDirectory, path); string destination = RepositoryFiles.Resolve(workspace, path, true);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.WriteAllBytes(destination, bytes);
        }
        string first = Path.Combine(outputDirectory, "index-a"); string second = Path.Combine(outputDirectory, "index-b");
        var cookedA = RepositoryCooker.Cook(workspace, fixture.Profile); RepositoryFiles.SaveIndex(cookedA, first);
        var cookedB = RepositoryCooker.Cook(workspace, fixture.Profile); RepositoryFiles.SaveIndex(cookedB, second);
        byte[] firstBytes = RepositoryFiles.Read(first, "index.json", RepositoryLimits.MaximumIndexBytes); byte[] secondBytes = RepositoryFiles.Read(second, "index.json", RepositoryLimits.MaximumIndexBytes);
        extras.Add(new("independent-cook-all-bytes", firstBytes.AsSpan().SequenceEqual(secondBytes), RepositoryFiles.Hash(firstBytes), RepositoryFiles.Hash(secondBytes)));
        void Reject(string id, Action action, string expected)
        { string actual = "accepted"; try { action(); } catch (RepositoryException error) { actual = error.Code; } extras.Add(new(id, actual == expected, actual, expected)); }
        string mapPath = cookedA.Profile.SourceMaps.Single(); string mapAbsolute = RepositoryFiles.Resolve(workspace, mapPath); byte[] originalMap = File.ReadAllBytes(mapAbsolute);
        string mapText = RepositoryFiles.StrictUtf8.GetString(originalMap); using (var document = RepositoryFiles.StrictJson(originalMap))
        {
            string oldHash = document.RootElement.GetProperty("definitionSha256").GetString()!;
            File.WriteAllText(mapAbsolute, mapText.Replace(oldHash, new string('0', 64), StringComparison.Ordinal), RepositoryFiles.StrictUtf8);
            Reject("source-map-corrupt-definition-hash", () => RepositoryCooker.Cook(workspace, fixture.Profile), "INDEXER_SOURCE_MAP_HASH"); File.WriteAllBytes(mapAbsolute, originalMap);
            string sourcePath = document.RootElement.GetProperty("sourceFile").GetString()!;
            File.WriteAllText(mapAbsolute, mapText.Replace(sourcePath, "../outside.cs", StringComparison.Ordinal), RepositoryFiles.StrictUtf8);
            Reject("source-map-outside-root", () => RepositoryCooker.Cook(workspace, fixture.Profile), "REPOSITORY_PATH"); File.WriteAllBytes(mapAbsolute, originalMap);
            File.WriteAllText(mapAbsolute, mapText.Replace("\"generatedLine\":14", "\"generatedLine\":1", StringComparison.Ordinal), RepositoryFiles.StrictUtf8);
            Reject("source-map-wrong-generated-line", () => RepositoryCooker.Cook(workspace, fixture.Profile), "INDEXER_SOURCE_MAP_LINE"); File.WriteAllBytes(mapAbsolute, originalMap);
        }
        if (cookedA.SourceRevision is { } revision)
        {
            string different = revision[0] == '0' ? "1" + revision[1..] : "0" + revision[1..];
            Reject("caller-revision-disagreement", () => RepositoryCooker.Cook(workspace, fixture.Profile, different), "REPOSITORY_REVISION_MISMATCH");
        }
        else extras.Add(new("revision-unavailable-explicit", cookedA.SourceRevisionReason is not null, cookedA.SourceRevisionReason ?? "missing reason", "reason required"));
        var report = RepositorySelfTest.Run(workspace, first, fixturePath, Path.Combine(outputDirectory, "query"));
        report.Checks = report.Checks.Concat(extras).ToArray(); report.PassedCases = report.Checks.Count(c => c.Passed); report.FailedCases = report.Checks.Length - report.PassedCases; report.Status = report.FailedCases == 0 ? "passed" : "failed";
        report.RawPayload = report.SuiteVersion + "\n" + report.FixtureSha256 + "\n" + report.IndexRevision + "\n" + string.Join("\n", report.Checks.Select(c => c.Id + "|" + c.Passed + "|" + RepositoryFiles.Hash(c.Actual) + "|" + RepositoryFiles.Hash(c.Expected))) + "\n"; report.RawFingerprint = RepositoryFiles.Hash(report.RawPayload);
        File.WriteAllBytes(Path.Combine(outputDirectory, "report.json"), JsonSerializer.SerializeToUtf8Bytes(report, RepositoryJsonContext.Default.RepositoryTestReport)); return report;
    }
    internal static void Synthetic(string outputDirectory)
    {
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory)) throw new RepositoryException("REPOSITORY_OUTPUT_EXISTS");
        Directory.CreateDirectory(outputDirectory); Directory.CreateDirectory(Path.Combine(outputDirectory, "Code"));
        for (int file = 0; file < 100; file++)
        {
            var text = new StringBuilder(); text.Append("namespace Synthetic; // file ").Append(file.ToString("D3", CultureInfo.InvariantCulture)).Append('\n');
            for (int line = 1; line < 1000; line++) text.Append("// fixed100kLOC ").Append(file.ToString("D3", CultureInfo.InvariantCulture)).Append(' ').Append(line.ToString("D4", CultureInfo.InvariantCulture)).Append(line % 10 == 0 ? " AlphaNeedle\n" : " ordinary text\n");
            File.WriteAllText(Path.Combine(outputDirectory, "Code", "Source" + file.ToString("D3", CultureInfo.InvariantCulture) + ".cs"), text.ToString(), RepositoryFiles.StrictUtf8);
        }
        var profile = new RepositoryProfile { SchemaVersion = 1, Roots = ["Code"], Extensions = [".cs"], RootFiles = ["profile.json"] };
        File.WriteAllBytes(Path.Combine(outputDirectory, "profile.json"), JsonSerializer.SerializeToUtf8Bytes(profile, RepositoryJsonContext.Default.RepositoryProfile));
        Directory.CreateDirectory(Path.Combine(outputDirectory, "Code", "obj")); File.WriteAllText(Path.Combine(outputDirectory, "Code", "obj", "Excluded.cs"), "// excluded AlphaNeedle\n", RepositoryFiles.StrictUtf8);
    }
}
