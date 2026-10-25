using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering.Live;

namespace Engine.Rendering.PipelineProbe;

internal static partial class LiveShowcaseProgram
{
    private static int InspectSource(Dictionary<string, string> options)
    {
        string output = Path.GetFullPath(options["--output"]);
        if (File.Exists(output) || Directory.Exists(output))
        {
            Console.Error.WriteLine("LIVE_INSPECTION_OUTPUT_EXISTS: Choose a new JSON output path."); return 2;
        }
        var report = new LiveSourceInspectionReport();
        try { CompileSourceInspection(options, report); }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        { report.Status = "failed"; report.Failure = error.ToString(); }
        string json = JsonSerializer.Serialize(report, LiveInspectionJson.Default.LiveSourceInspectionReport) + "\n";
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(Encoding.UTF8.GetBytes(json));
        Console.Write(json);
        return report.Status == "passed" ? 0 : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CompileSourceInspection(Dictionary<string, string> options, LiveSourceInspectionReport report)
    {
        var source = Sources(options, Path.GetFullPath(options["--engine-root"]));
        report.SourcePaths = source.Files; report.ModuleType = source.Type;
        string identity = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("live-source-inspection-v1\n" + source.Type)));
        using var compiler = new RenderLiveCompiler(source.Files, source.Type);
        var result = compiler.Compile(identity);
        report.SourceSha256 = result.SourceSha256; report.Diagnostics = result.Diagnostics;
        report.CompileMilliseconds = result.CompileMilliseconds; report.InstantiationMilliseconds = result.InstantiationMilliseconds;
        report.ModuleLoadTiming = result.ModuleLoadTiming;
        report.CompileSucceeded = result.Succeeded;
        if (!result.Succeeded || result.Candidate is null)
        { report.Status = "failed"; report.Failure = "LIVE_INSPECTION_COMPILE_FAILED: No instantiated source candidate."; return; }
        var candidate = result.Candidate;
        try
        {
            report.ModuleVersionId = candidate.ModuleVersionId; report.SceneId = candidate.Instance.SceneId;
            if (candidate.Instance is not IRenderLiveSourceInspection inspection)
                throw new InvalidOperationException("LIVE_SOURCE_INSPECTION_UNAVAILABLE: Module must implement IRenderLiveSourceInspection.");
            var observed = inspection.InspectSource() ?? throw new InvalidDataException("LIVE_SOURCE_INSPECTION_EMPTY");
            report.Inspection = CopySourceInspection(observed); report.Status = "passed";
        }
        finally { candidate.Dispose(); report.CandidateDisposed = candidate.IsDisposed; }
    }

    private static RenderLiveSourceInspection CopySourceInspection(RenderLiveSourceInspection source)
    {
        if (source.View is not { Length: > 0 and <= 128 } || source.Scalars is null || source.Metadata is null
            || source.Scalars.Count > 512 || source.Metadata.Count > 128)
            throw new InvalidDataException("LIVE_SOURCE_INSPECTION_CONTRACT: Supply a bounded view, scalar map and metadata map.");
        // Copy into shared BCL dictionaries before candidate retirement; no collectible module object escapes.
        var scalars = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var pair in source.Scalars)
        {
            if (pair.Key is not { Length: > 0 and <= 128 } || !double.IsFinite(pair.Value))
                throw new InvalidDataException("LIVE_SOURCE_INSPECTION_SCALAR: Scalar names must be bounded and values finite.");
            scalars.Add(pair.Key, pair.Value);
        }
        var metadata = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in source.Metadata)
        {
            if (pair.Key is not { Length: > 0 and <= 128 } || pair.Value is not { Length: <= 4096 })
                throw new InvalidDataException("LIVE_SOURCE_INSPECTION_METADATA: Metadata names and text must be bounded.");
            metadata.Add(pair.Key, pair.Value);
        }
        return new(source.View, scalars, metadata);
    }
}

internal sealed class LiveSourceInspectionReport
{
    public int SchemaVersion { get; init; } = 1;
    public string Scope { get; init; } = "CPU source inspection; no host Compose, Cook, Device, Frame or GPU execution; not rendering acceptance or measured image quality";
    public string Status { get; set; } = "pending";
    public bool CompileSucceeded { get; set; }
    public bool CandidateDisposed { get; set; }
    public string SourceSha256 { get; set; } = "";
    public string ModuleType { get; set; } = "";
    public string ModuleVersionId { get; set; } = "";
    public string SceneId { get; set; } = "";
    public string[] SourcePaths { get; set; } = [];
    public double CompileMilliseconds { get; set; }
    public double InstantiationMilliseconds { get; set; }
    public RenderLiveModuleLoadTiming? ModuleLoadTiming { get; set; }
    public RenderLiveDiagnostic[] Diagnostics { get; set; } = [];
    public RenderLiveSourceInspection? Inspection { get; set; }
    public string? Failure { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LiveSourceInspectionReport))]
internal sealed partial class LiveInspectionJson : JsonSerializerContext;
