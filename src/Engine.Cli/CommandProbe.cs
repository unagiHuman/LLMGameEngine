using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Commands;

namespace Engine.Cli;

internal static class CommandProbe
{
    internal static CommandProbeReport Run(string fixturePath, string output)
    {
        var report = new CommandProbeReport
        {
            Mode = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", RuntimeVersion = Environment.Version.ToString(),
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(), RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
            FixtureSha256 = Hash(File.ReadAllBytes(fixturePath))
        };
        try
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The save-lock failure fixture is Windows-specific; other platforms are unverified.");
            CommandFixture fixture = JsonSerializer.Deserialize(SceneCommands.ReadText(fixturePath, 65536), CliJsonContext.Default.CommandFixture)!;
            if (fixture.SchemaVersion != 1 || fixture.Cases.Length is < 1 or > 128 || fixture.Cases.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != fixture.Cases.Length)
                throw new InvalidDataException("Invalid command fixture version/case count/duplicate id.");
            string root = Path.GetDirectoryName(Path.GetFullPath(fixturePath))!;
            byte[] before = File.ReadAllBytes(Contained(root, fixture.Scene));
            foreach (CommandCase item in fixture.Cases)
            {
                if (item.Id.Length is < 1 or > 64 || item.Id.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
                    throw new InvalidDataException("Fixture id must be a short filesystem-safe ASCII name.");
                string caseOutput = Path.Combine(output, item.Id); Directory.CreateDirectory(caseOutput);
                string scene = Path.Combine(caseOutput, "scene.jsonc"); File.WriteAllBytes(scene, before);
                string patch = SceneCommands.ReadText(Contained(root, item.Patch), CommandLimits.MaximumPatchBytes);
                SceneCommandResult result;
                using (FileStream? fault = item.Fault switch
                {
                    "none" => null,
                    "writer-lock" => new FileStream(scene + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None),
                    "save-lock" => new FileStream(scene, FileMode.Open, FileAccess.Read, FileShare.Read),
                    _ => throw new InvalidDataException("Unknown fixture fault.")
                }) result = SceneCommands.Patch(scene, patch);
                byte[] after = File.ReadAllBytes(scene);
                SceneCommandResult inspect = SceneCommands.Inspect(scene);
                SceneEntityView? first = inspect.Scene?.Entities.FirstOrDefault(e => e.Id == "20000000-0000-4000-8000-000000000001");
                SceneEntityView? second = inspect.Scene?.Entities.FirstOrDefault(e => e.Id == "20000000-0000-4000-8000-000000000002");
                bool preserved = before.AsSpan().SequenceEqual(after);
                bool diagnosticsMatch = item.ExpectedCode is null ? result.Diagnostics.Length == 0 : result.Diagnostics.Length == 1 && result.Diagnostics[0].Code == item.ExpectedCode;
                bool passed = result.Status == item.ExpectedStatus && result.Success == (item.ExpectedStatus != "rejected") &&
                    diagnosticsMatch && preserved == item.PreserveBytes && inspect.Success && inspect.CurrentRevision == item.ExpectedRevision &&
                    first?.PositionRaw == item.ExpectedPositionRaw && first?.Name == item.ExpectedName && first?.Reference == item.ExpectedReference &&
                    second?.Reference == "20000000-0000-4000-8000-000000000001" && second.Name == "Anchor" && second.PositionRaw == "42949672960";
                File.WriteAllText(Path.Combine(caseOutput, "command.json"), JsonSerializer.Serialize(result, CliJsonContext.Default.SceneCommandResult) + "\n");
                report.Observations.Add(new(item.Id, passed, result.Status, result.Diagnostics.Select(d => d.Code).ToArray(), preserved,
                    inspect.CurrentRevision, Hash(before), Hash(after), first?.PositionRaw, first?.Name, first?.Reference));
            }
            report.PassedCases = report.Observations.Count(o => o.Passed); report.FailedCases = report.Observations.Count - report.PassedCases;
            report.Status = report.FailedCases == 0 ? "passed" : "failed";
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.GetType().Name + ": " + e.Message; }
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, CliJsonContext.Default.CommandProbeReport) + "\n");
        return report;
    }
    private static string Contained(string root, string file)
    {
        string path = Path.GetFullPath(Path.Combine(root, file));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Fixture path escapes its directory.");
        return path;
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

internal sealed class CommandFixture
{
    public required int SchemaVersion { get; set; }
    public required string Scene { get; set; }
    public required CommandCase[] Cases { get; set; }
}
internal sealed class CommandCase
{
    public required string Id { get; set; }
    public required string Patch { get; set; }
    public required string ExpectedStatus { get; set; }
    public required string? ExpectedCode { get; set; }
    public required bool PreserveBytes { get; set; }
    public required string ExpectedRevision { get; set; }
    public required string ExpectedPositionRaw { get; set; }
    public required string ExpectedName { get; set; }
    public required string? ExpectedReference { get; set; }
    public required string Fault { get; set; }
}
internal sealed class CommandProbeReport
{
    public string Event { get; set; } = "engine.commands.probe";
    public string SuiteVersion { get; set; } = "w7-scene-commands-probe-v1";
    public string Status { get; set; } = "failed";
    public string Mode { get; set; } = "";
    public string RuntimeVersion { get; set; } = "";
    public string Architecture { get; set; } = "";
    public string RuntimeIdentifier { get; set; } = "";
    public string FixtureSha256 { get; set; } = "";
    public int PassedCases { get; set; }
    public int FailedCases { get; set; }
    public List<CommandObservation> Observations { get; set; } = [];
    public string? Failure { get; set; }
    public string[] Limitations { get; set; } = ["Single-file authoring transactions with cooperating sidecar-lock writers.", "Save-lock failure fixture executed only on Windows.", "Successful changed saves canonicalize formatting/comments and exact represented decimals."];
}
internal sealed record CommandObservation(string Id, bool Passed, string Status, string[] DiagnosticCodes, bool BytesPreserved,
    string? Revision, string BeforeSha256, string AfterSha256, string? PositionRaw, string? Name, string? Reference);
