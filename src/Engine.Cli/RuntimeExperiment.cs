using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Authoring;
using Engine.Commands;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Cli;

internal static class RuntimeExperiment
{
    internal static RuntimeExperimentReport Run(string scenePath, string entity, string expectedTick, RuntimeEditValues values, string output)
    {
        byte[] source = ReadBytes(scenePath);
        SceneIr scene = Compile(source);
        var session = new RuntimeSession(scene);
        CanonicalWorldState before = session.CaptureState();
        RuntimeEditResult edit = session.Edit(entity, expectedTick, values);
        CanonicalWorldState edited = session.CaptureState();
        session.Reset();
        CanonicalWorldState reset = session.CaptureState();
        byte[] after = ReadBytes(scenePath);
        var report = new RuntimeExperimentReport
        {
            Success = edit.Success && source.AsSpan().SequenceEqual(after), Status = edit.Success ? "applied" : "rejected",
            SceneRevision = scene.Revision.ToString(CultureInfo.InvariantCulture), SourceSha256Before = Hash(source),
            SourceSha256After = Hash(after), SourceBytesUnchanged = source.AsSpan().SequenceEqual(after),
            Edit = edit, BeforeState = before, EditedState = edited, ResetState = reset
        };
        if (!report.SourceBytesUnchanged) { report.Success = false; report.Status = "source-changed-externally"; }
        Directory.CreateDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "before-state.json"), Encoding.UTF8.GetBytes(before.CanonicalJson));
        File.WriteAllBytes(Path.Combine(output, "state.json"), Encoding.UTF8.GetBytes(edited.CanonicalJson));
        File.WriteAllBytes(Path.Combine(output, "reset-state.json"), Encoding.UTF8.GetBytes(reset.CanonicalJson));
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, CliJsonContext.Default.RuntimeExperimentReport) + "\n");
        return report;
    }
    internal static byte[] ReadBytes(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > SceneSchema.MaximumInputBytes) throw new InvalidDataException("Scene source exceeds the byte limit.");
        byte[] bytes = new byte[(int)input.Length]; input.ReadExactly(bytes); return bytes;
    }
    internal static SceneIr Compile(byte[] source)
    {
        int offset = source.Length >= 3 && source[0] == 0xef && source[1] == 0xbb && source[2] == 0xbf ? 3 : 0;
        SceneCompilation compiled = SceneCompiler.Compile(new UTF8Encoding(false, true).GetString(source.AsSpan(offset)));
        if (!compiled.Success) throw new InvalidDataException("Invalid Scene: " + string.Join(",", compiled.Diagnostics.Select(d => d.Code)));
        return compiled.Scene!;
    }
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

internal sealed class RuntimeExperimentReport
{
    public string Event { get; set; } = "engine.cli.runtime";
    public string ContractId { get; set; } = "w10-runtime-experiment-v1";
    public string Handler { get; set; } = "Engine.Commands.RuntimeSession.Edit";
    public bool Success { get; set; }
    public string Status { get; set; } = "rejected";
    public string Mode { get; set; } = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();
    public string RuntimeIdentifier { get; set; } = RuntimeInformation.RuntimeIdentifier;
    public string Architecture { get; set; } = RuntimeInformation.ProcessArchitecture.ToString();
    public string SceneRevision { get; set; } = "";
    public string SourceSha256Before { get; set; } = "";
    public string SourceSha256After { get; set; } = "";
    public bool SourceBytesUnchanged { get; set; }
    public RuntimeEditResult Edit { get; set; } = null!;
    public CanonicalWorldState BeforeState { get; set; } = null!;
    public CanonicalWorldState EditedState { get; set; } = null!;
    public CanonicalWorldState ResetState { get; set; } = null!;
    public string Scope { get; set; } = "Runtime-only fixed-point experiment; no authoring write. Reset returns saved motion and advances handle generations.";
}
