using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Physics.Session;

namespace Engine.Physics.Authoring.Probe;

internal static class Program
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static int Main(string[] args)
    {
        string? output = null, resume = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--output" && i + 1 < args.Length) output = Path.GetFullPath(args[++i]);
            else if (args[i] == "--resume" && i + 1 < args.Length) resume = Path.GetFullPath(args[++i]);
            else throw new ArgumentException("Expected --output <new> [--resume <mixed pending snapshot>].");
        }
        if (output is null || Path.Exists(output)) throw new ArgumentException("A fresh output directory is required.");
        Directory.CreateDirectory(output);
        var checks = new List<(string Name, bool Passed)>();
        var numericStates = new List<string>();
        void Capture(string name, byte[] bytes) => numericStates.Add(name + "\t" + Convert.ToBase64String(bytes));
        string? failure = null;
        void Check(string name, bool passed)
        {
            checks.Add((name, passed));
            if (!passed) throw new InvalidOperationException("Check failed: " + name);
        }
        try
        {
            if (resume is null)
            {
                BodyDefinitionChecks.Run(Check, Capture);
                TerrainChecks.Run(Check, Capture);
                MutableAuthoringChecks.Run(Check, output);
            }
            else MutableAuthoringChecks.Resume(Check, resume, output);
        }
        catch (Exception e) { failure = e.ToString(); }
        string payload = string.Join('\n', checks.Select(c => c.Name + "\t" + (c.Passed ? "passed" : "failed"))) + "\n";
        File.WriteAllText(Path.Combine(output, "checks.tsv"), payload, Utf8);
        if (resume is null) File.WriteAllText(Path.Combine(output, "numeric-states.tsv"), string.Join('\n', numericStates) + "\n", Utf8);
        using var report = File.Create(Path.Combine(output, "report.json"));
        using var json = new Utf8JsonWriter(report, new() { Indented = true });
        json.WriteStartObject();
        json.WriteNumber("schemaVersion", 1);
        json.WriteString("status", failure is null ? "passed" : "failed");
        json.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT");
        json.WriteNumber("processId", Environment.ProcessId);
        json.WriteString("contract", MutableRigidSession.AuthoringContractId);
        json.WriteNumber("checks", checks.Count);
        json.WriteString("payloadSha256", Convert.ToHexStringLower(SHA256.HashData(Utf8.GetBytes(payload))));
        json.WriteString("failure", failure);
        json.WriteStartArray("results");
        foreach (var check in checks)
        {
            json.WriteStartObject(); json.WriteString("name", check.Name); json.WriteBoolean("passed", check.Passed); json.WriteEndObject();
        }
        json.WriteEndArray(); json.WriteEndObject(); json.Flush();
        Console.WriteLine(failure is null ? "Authoring CPU checks passed: " + checks.Count.ToString(CultureInfo.InvariantCulture) : failure);
        return failure is null ? 0 : 1;
    }
}
