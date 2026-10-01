using System.Globalization;
using System.Text.Json;
using Engine.Repository;
using Engine.Repository.Indexer;

if (args is ["--help"])
{
    Console.WriteLine("build --root <repo> --profile <relative.json> --output <newdir> [--sourceRevision <40hex>] | check --root <repo> --index <dir> | selftest --fixture <vectors.json> --output <newdir> | synthetic --output <newdir>"); return 0;
}
if (args.Length < 1 || (args.Length - 1) % 2 != 0) { Console.Error.WriteLine("Indexer requires exact command option/value pairs."); return 2; }
var options = new Dictionary<string, string>(StringComparer.Ordinal);
for (int i = 1; i < args.Length; i += 2) if (!options.TryAdd(args[i], args[i + 1])) return 2;
bool Exact(string[] required, string[] optional) => required.All(options.ContainsKey) && options.Keys.All(key => required.Contains(key, StringComparer.Ordinal) || optional.Contains(key, StringComparer.Ordinal));
try
{
    if (args[0] == "build" && Exact(["--root", "--profile", "--output"], ["--sourceRevision"]))
    {
        var index = RepositoryCooker.Cook(options["--root"], options["--profile"], options.GetValueOrDefault("--sourceRevision")); RepositoryFiles.SaveIndex(index, options["--output"]);
        Console.WriteLine(JsonSerializer.Serialize(new RepositoryCookReport("engine.repository.cooked", "passed", index.IndexRevision, index.ScopeHash, index.Files.Length, index.Symbols.Length, index.Relations.Length, index.Unresolved.Length, null, null), RepositoryJsonContext.Default.RepositoryCookReport)); return 0;
    }
    if (args[0] == "check" && Exact(["--root", "--index"], []))
    {
        var query = RepositoryQuery.OpenVerified(options["--root"], options["--index"]);
        Console.WriteLine(JsonSerializer.Serialize(new RepositoryCookReport("engine.repository.checked", "passed", query.IndexRevision, query.ScopeHash, 0, 0, 0, 0, null, null), RepositoryJsonContext.Default.RepositoryCookReport)); return 0;
    }
    if (args[0] == "selftest" && Exact(["--fixture", "--output"], []))
    {
        var report = IndexerAcceptance.Run(options["--fixture"], options["--output"]); Console.WriteLine(JsonSerializer.Serialize(report, RepositoryJsonContext.Default.RepositoryTestReport)); return report.Status == "passed" ? 0 : 1;
    }
    if (args[0] == "synthetic" && Exact(["--output"], []))
    { IndexerAcceptance.Synthetic(options["--output"]); Console.WriteLine("{\"status\":\"passed\",\"sourceFiles\":100,\"sourceLines\":100000,\"profile\":\"profile.json\"}"); return 0; }
    Console.Error.WriteLine("Unknown indexer command/options. Use --help."); return 2;
}
catch (Exception error) when (error is RepositoryException or IOException or UnauthorizedAccessException or JsonException or ArgumentException)
{
    string code = error is RepositoryException repository ? repository.Code : "INDEXER_IO";
    Console.WriteLine(JsonSerializer.Serialize(new RepositoryCookReport("engine.repository.cooked", "failed", null, null, 0, 0, 0, 0, code, error is RepositoryException detail ? detail.Path : null), RepositoryJsonContext.Default.RepositoryCookReport)); Console.Error.WriteLine(code); return 1;
}
