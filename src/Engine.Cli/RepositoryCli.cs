using System.Globalization;
using System.Text.Json;
using Engine.Repository;

namespace Engine.Cli;

internal static class RepositoryCli
{
    internal static int Run(string[] args)
    {
        try
        {
            if (args is ["code", "--help"] or ["project", "--help"] or ["context", "--help"] or ["repository", "--help"] or ["mcp", "--help"])
            { Console.WriteLine("code search|symbols --root <dir> --index <dir> --query <text> [--pageSize <1..128>] [--cursor <token>]; code definition|references|hierarchy|calls --root --index --symbol; project impact --root --index --id; context build --root --index --id --maxBytes --maxTokens [--cursor]; repository test --root --index --fixture --output; mcp --root --index"); return 0; }
            bool mcp = args.Length > 0 && args[0] == "mcp"; int start = mcp ? 1 : 2;
            if (args.Length < start || (args.Length - start) % 2 != 0) return Usage();
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = start; i < args.Length; i += 2) if (!options.TryAdd(args[i], args[i + 1])) return Usage();
            if (mcp)
            {
                if (!Exact(options, ["--root", "--index"], [])) return Usage();
                var session = new RepositoryMcp(RepositoryQuery.OpenVerified(options["--root"], options["--index"]));
                string? line; while ((line = RepositoryMcp.ReadBoundedLine(Console.In)) is not null) { string? reply = session.Dispatch(line); if (reply is not null) Console.WriteLine(reply); } return 0;
            }
            if (args[0] == "repository" && args[1] == "test")
            {
                if (!Exact(options, ["--root", "--index", "--fixture", "--output"], [])) return Usage();
                var report = RepositorySelfTest.Run(options["--root"], options["--index"], options["--fixture"], options["--output"]);
                Console.WriteLine(JsonSerializer.Serialize(report, RepositoryJsonContext.Default.RepositoryTestReport)); return report.Status == "passed" ? 0 : 1;
            }
            if (args[0] == "repository" && args[1] == "benchmark")
            {
                if (!Exact(options, ["--root", "--index", "--query"], [])) return Usage();
                var measured = RepositoryBenchmark.Measure(options["--root"], options["--index"], options["--query"]);
                Console.WriteLine(JsonSerializer.Serialize(measured, RepositoryJsonContext.Default.RepositoryBenchmarkReport)); return 0;
            }
            if (!options.ContainsKey("--root") || !options.ContainsKey("--index")) return Usage();
            var query = RepositoryQuery.OpenVerified(options["--root"], options["--index"]); RepositoryReply response;
            int pageSize = options.TryGetValue("--pageSize", out string? page) ? Number(page, 1, 128) : 32; string? cursor = options.GetValueOrDefault("--cursor");
            if (args[0] == "code" && args[1] is "search" or "symbols")
            {
                if (!Exact(options, ["--root", "--index", "--query"], args[1] == "search" ? ["--pageSize", "--cursor", "--includeGenerated"] : ["--pageSize", "--cursor"])) return Usage();
                bool generated = options.TryGetValue("--includeGenerated", out string? value) && (value switch { "true" => true, "false" => false, _ => throw new RepositoryException("COMMAND_USAGE") });
                response = args[1] == "search" ? query.Search(options["--query"], pageSize, cursor, generated) : query.Symbols(options["--query"], pageSize, cursor);
            }
            else if (args[0] == "code" && args[1] is "definition" or "references" or "hierarchy" or "calls")
            {
                if (!Exact(options, ["--root", "--index", "--symbol"], args[1] == "definition" ? [] : ["--pageSize", "--cursor"])) return Usage();
                response = args[1] switch { "definition" => query.Definition(options["--symbol"]), "references" => query.References(options["--symbol"], pageSize, cursor), "hierarchy" => query.Hierarchy(options["--symbol"], pageSize, cursor), _ => query.Calls(options["--symbol"], pageSize, cursor) };
            }
            else if (args[0] == "project" && args[1] == "impact")
            {
                if (!Exact(options, ["--root", "--index", "--id"], ["--pageSize", "--cursor"])) return Usage(); response = query.Impact(options["--id"], pageSize, cursor);
            }
            else if (args[0] == "context" && args[1] == "build")
            {
                if (!Exact(options, ["--root", "--index", "--id", "--maxBytes", "--maxTokens"], ["--cursor"])) return Usage();
                response = query.BuildContext(options["--id"], Number(options["--maxBytes"], 2048, 1048576), Number(options["--maxTokens"], 2048, 1048576), cursor);
            }
            else return Usage();
            Console.WriteLine(RepositoryFiles.StrictUtf8.GetString(RepositoryQuery.Serialize(response))); return 0;
        }
        catch (Exception error) when (error is RepositoryException or IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            string code = error is RepositoryException repository ? repository.Code : "REPOSITORY_IO";
            var reply = new RepositoryReply { Status = "rejected", Operation = "error", Query = code };
            Console.WriteLine(RepositoryFiles.StrictUtf8.GetString(RepositoryQuery.Serialize(reply))); Console.Error.WriteLine(code); return code == "COMMAND_USAGE" ? 2 : 1;
        }
    }
    private static int Number(string text, int minimum, int maximum)
    { if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < minimum || value > maximum || value.ToString(CultureInfo.InvariantCulture) != text) throw new RepositoryException("COMMAND_USAGE"); return value; }
    private static bool Exact(Dictionary<string, string> options, string[] required, string[] optional) => required.All(options.ContainsKey) && options.Keys.All(key => required.Contains(key, StringComparer.Ordinal) || optional.Contains(key, StringComparer.Ordinal));
    private static int Usage() { Console.Error.WriteLine("Repository command requires exact option/value pairs. Use code --help."); Console.WriteLine("{\"status\":\"rejected\",\"error\":\"COMMAND_USAGE\"}"); return 2; }
}
