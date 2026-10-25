#if ENABLE_PROBE_AUTHORING
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record DevelopmentProbeAuthoringManifest(string Type, string[] Files, string ProbeId, StaticProbePairBakeBudget Budget);
internal sealed record DevelopmentProbeAuthoringAttempt(string Operation, string Status, string? Code, string ProbeId,
    string PriorArchiveSha256, string? CandidateArchiveSha256, string? SourceSha256, long RenderEpoch,
    double CompileMilliseconds, double TotalMilliseconds, RenderLiveDiagnostic[] CompilerDiagnostics,
    StaticProbeAuthoringInspection? Inspection = null, StaticProbeAuthoringTimings? BakeTimings = null,
    ForwardNativeResources? CaptureTeardown = null, bool CandidateSourceCurrentVerified = false);
internal sealed record DevelopmentPreparedProbeAuthoring(DevelopmentProbeAuthoringAttempt Attempt, byte[]? Candidate);

internal sealed partial class DevelopmentGameViewHost
{
    internal const int InspectProbeId = 422, BakeProbeId = 423;
    private RenderLiveCompiler? probeAuthorCompiler;
    private DevelopmentProbeAuthoringManifest? probeAuthorManifest;
    private readonly Dictionary<string, nint> probeAuthorFields = new(StringComparer.Ordinal);
    private readonly List<DevelopmentProbeAuthoringAttempt> probeAuthorAttempts = [];
    private string probeAuthorStatus = "";
    private int probeAuthorOrdinal;
    private void DisposeProbeAuthoring() { DisposeProbeAuthoringBackground(); probeAuthorCompiler?.Dispose(); }
    internal DevelopmentProbeAuthoringAttempt? LastProbeAuthoringAttempt { get; private set; }

    private void CreateProbeAuthoringControls(string? manifestPath)
    {
        if (manifestPath is null) return;
        if (!config.GpuDisplay) throw new GameException("DEV_PROBE_AUTHORING_REQUIRES_GPU_VIEW");
        var archive = DevelopmentProbePipelineAssets.Archive(Controller.Client.Accepted);
        if (archive.Visibilities.Count == 0) throw new GameException("DEV_PROBE_AUTHORING_REQUIRES_TPB2");
        string full = Path.GetFullPath(manifestPath);
        var manifest = JsonSerializer.Deserialize(DevelopmentProbePipelineAssets.ReadBounded(full, 65536),
            DevelopmentProbeAuthoringJson.Default.DevelopmentProbeAuthoringManifest) ?? throw new GameException("DEV_PROBE_AUTHORING_MANIFEST");
        if (manifest.Files is null || manifest.Budget is null || string.IsNullOrWhiteSpace(manifest.ProbeId)) throw new GameException("DEV_PROBE_AUTHORING_MANIFEST");
        string folder = Path.GetDirectoryName(full)!;
        probeAuthorCompiler = new(manifest.Files.Select(f => Path.GetFullPath(f, folder)).ToArray(), manifest.Type, typeof(IStaticProbePipelineAuthor));
        probeAuthorManifest = manifest;
        var probe = archive.Probes.SingleOrDefault(p => p.DiffuseProbe.Id == manifest.ProbeId) ?? throw new GameException("DEV_PROBE_AUTHORING_ID");
        var options = probe.DiffuseOptions;
        int x = 1945, y = 465;
        controls.Add(InspectProbeId, Child("BUTTON", "Inspect Probe", x, y, 135, 30, InspectProbeId));
        controls.Add(BakeProbeId, Child("BUTTON", "Bake and Apply", x + 145, y, 145, 30, BakeProbeId));
        void Field(string key, string label, string value, int column, int row)
        {
            int px = x + column * 150, py = y + 40 + row * 55;
            _ = Child("STATIC", label, px, py, 145, 20, 0);
            probeAuthorFields.Add(key, Child("EDIT", value, px, py + 20, 140, 26, 440 + probeAuthorFields.Count, 0x00800000));
        }
        string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        Field("id", "Probe ID", options.Id, 0, 0);
        Field("capture", "Capture face size", options.CaptureSize.ToString(CultureInfo.InvariantCulture), 1, 0);
        Field("samples", "Integration samples", options.Samples.ToString(CultureInfo.InvariantCulture), 2, 0);
        Field("x", "Position X", F(options.Position.X), 0, 1); Field("y", "Position Y", F(options.Position.Y), 1, 1); Field("z", "Position Z", F(options.Position.Z), 2, 1);
        Field("near", "Near plane", F(options.NearPlane), 0, 2); Field("far", "Far plane", F(options.FarPlane), 1, 2); Field("radius", "Influence radius", F(options.InfluenceRadius), 2, 2);
        Field("diffuse", "Diffuse Cube size", options.DiffuseSize.ToString(CultureInfo.InvariantCulture), 0, 3);
        Field("specular", "Specular Cube size", probe.SpecularOptions?.SpecularSize.ToString(CultureInfo.InvariantCulture) ?? "", 1, 3);
        _ = Child("STATIC", "Explicit author Source; no automatic Bake.\r\nBudget limits come from the authoring manifest.", x, y + 267, 445, 45, 0);
        probeAuthorStatus = "\r\nProbe authoring ready: Inspect checks placement and budget without GPU Capture.";
    }

    internal void SetProbeAuthoringField(string key, string value)
    {
        if (!probeAuthorFields.TryGetValue(key, out var handle)) throw new GameException("DEV_PROBE_AUTHORING_FIELD");
        NativeWindow.Text(handle, value);
    }
    private StaticProbeAuthoringRequest ProbeAuthoringRequest()
    {
        string Text(string key) => ReadText(probeAuthorFields[key]);
        float Float(string key) => float.TryParse(Text(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && float.IsFinite(number)
            ? number : throw new GameException("DEV_PROBE_AUTHORING_NUMBER_" + key);
        int Int(string key) => int.TryParse(Text(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number : throw new GameException("DEV_PROBE_AUTHORING_NUMBER_" + key);
        return new(Text("id"), new Vector3(Float("x"), Float("y"), Float("z")), Int("capture"), Float("near"), Float("far"))
        { InfluenceRadius = Float("radius"), DiffuseSize = Int("diffuse"), Samples = Int("samples"), SpecularSize = Text("specular").Length == 0 ? null : Int("specular") };
    }

    private async Task RunProbeAuthoring(bool bake)
    {
        var clock = Stopwatch.StartNew();
        var prior = DevelopmentProbePipelineAssets.Archive(Controller.Client.Accepted);
        StaticProbeAuthoringRequest request;
        try { request = ProbeAuthoringRequest(); }
        catch (GameException error)
        {
            RecordProbeAuthoring(new(bake ? "bake" : "inspect", "rejected", error.Code, ReadText(probeAuthorFields["id"]),
                prior.ContentSha256, null, null, Controller.Client.CurrentView.RenderEpoch, 0, clock.Elapsed.TotalMilliseconds, []));
            throw;
        }
        int ordinal = ++probeAuthorOrdinal;
        var prepared = await Task.Run(() => PrepareProbeAuthoring(prior, request, bake, ordinal));
        var attempt = prepared.Attempt;
        if (prepared.Candidate is not null)
        {
            if (Controller.Client.GpuReply is not null) await Controller.Client.Synchronize();
            if (DevelopmentProbePipelineAssets.Archive(Controller.Client.Accepted).ContentSha256 != prior.ContentSha256)
                attempt = attempt with { Status = "rejected", Code = "DEV_PROBE_PIPELINE_CHANGED" };
            else if (attempt.CandidateArchiveSha256 == prior.ContentSha256)
                attempt = attempt with { Status = "unchanged" };
            else
            {
                var reply = await Controller.Client.Request("asset", asset: DevelopmentProbePipelineAssets.Candidate(prepared.Candidate, Controller.Client.Accepted.Snapshot.State.RenderEpoch));
                bool applied = reply.Status == "ok" && reply.AssetUpdate is { Applied: true };
                attempt = attempt with { Status = applied ? "applied" : "rejected", Code = applied ? null : reply.Code ?? "DEV_PROBE_AUTHORING_APPLY", RenderEpoch = reply.Snapshot.State.RenderEpoch };
            }
        }
        attempt = attempt with { TotalMilliseconds = clock.Elapsed.TotalMilliseconds };
        RecordProbeAuthoring(attempt);
        if (attempt.Status == "rejected") throw new GameException(attempt.Code ?? "DEV_PROBE_AUTHORING_REJECTED");
    }

    private void RecordProbeAuthoring(DevelopmentProbeAuthoringAttempt attempt)
    {
        LastProbeAuthoringAttempt = attempt; probeAuthorAttempts.Add(attempt);
        probeAuthorStatus = FormatProbeAuthoring(attempt);
        File.WriteAllText(Path.Combine(config.Output, "probe-authoring-attempts.json"), JsonSerializer.Serialize(probeAuthorAttempts.ToArray(),
            DevelopmentProbeAuthoringJson.Default.DevelopmentProbeAuthoringAttemptArray) + "\n", DevelopmentFormat.Utf8);
    }

    private DevelopmentPreparedProbeAuthoring PrepareProbeAuthoring(StaticProbePipelineAsset prior, StaticProbeAuthoringRequest request, bool bake, int ordinal, long? renderEpoch = null)
    {
        var compiler = probeAuthorCompiler ?? throw new GameException("DEV_PROBE_AUTHORING_MODULE_MISSING");
        var manifest = probeAuthorManifest ?? throw new GameException("DEV_PROBE_AUTHORING_MANIFEST");
        var compilation = compiler.Compile(prior.ContentSha256);
        var attempt = new DevelopmentProbeAuthoringAttempt(bake ? "bake" : "inspect", "rejected", null, request.ProbeId,
            prior.ContentSha256, null, compilation.SourceSha256, renderEpoch ?? Controller.Client.CurrentView.RenderEpoch, compilation.CompileMilliseconds, 0, compilation.Diagnostics);
        using var module = compilation.Candidate;
        if (!compilation.Succeeded || module is null) return new(attempt with { Code = "DEV_PROBE_AUTHORING_COMPILE" }, null);
        try
        {
            using var cooker = new ShaderDevelopmentCooker(config.Root, Path.Combine(config.Output, "probe-authoring-cook-" + ordinal.ToString("D4", CultureInfo.InvariantCulture)),
                Path.Combine(config.Root, ".cache", "shader-cook"));
            cooker.BeginJob(); var job = new StaticProbeAuthoringJob(cooker);
            var author = module.RequireModule<IStaticProbePipelineAuthor>();
            if (!bake)
            {
                var inspection = job.Inspect(prior, request, manifest.Budget, author);
                return new(attempt with { Status = inspection.Succeeded ? "inspected" : "rejected", Code = inspection.Code, Inspection = inspection }, null);
            }
            var result = job.Bake(prior, request, manifest.Budget, author);
            return new(attempt with { Status = result.Succeeded ? "prepared" : "rejected", Code = result.Code, Inspection = result.Inspection,
                BakeTimings = result.Timings, CaptureTeardown = result.CaptureTeardown, CandidateArchiveSha256 = result.Candidate?.ContentSha256,
                CandidateSourceCurrentVerified = result.SourceCurrentVerified }, result.Candidate?.Save());
        }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        { return new(attempt with { Code = error is Engine.Rendering.RenderContractException contract ? contract.Code : error.GetType().Name }, null); }
    }

    private static string FormatProbeAuthoring(DevelopmentProbeAuthoringAttempt attempt)
    {
        var inspection = attempt.Inspection; var placement = inspection?.Placement; var estimate = inspection?.Estimate;
        var lines = new List<string> { "\r\nProbe authoring " + attempt.Operation + ": " + attempt.Status + " " + attempt.Code };
        if (placement is not null) lines.Add($"Clearance {placement.NearestSurfaceDistance?.ToString("F4", CultureInfo.InvariantCulture) ?? "unknown"} / Near clip risk {placement.NearClipRisk}\r\nNearest {placement.NearestSurface?.MeshId} / triangle {placement.NearestSurface?.TriangleIndex}");
        if (estimate is not null) lines.Add($"Capture {estimate.TotalCaptureFaces} faces / {estimate.TotalCapturePixels} pixels\r\nHDR {estimate.Probe.CaptureRadianceTensorBytes} B / Depth {estimate.Visibility.DepthReadbackBytes} B\r\nConvolution {estimate.Probe.ConvolutionIterations} / SPB+SPV {estimate.CombinedSavedBytes} B");
        if (inspection is not null) lines.Add($"Prior receipt vs explicit Source: {inspection.UpdateState} / verified {inspection.SourceCurrentVerified}");
        if (attempt.BakeTimings is { } timing) lines.Add($"Candidate vs explicit Source verified {attempt.CandidateSourceCurrentVerified}\r\nBake {timing.TotalMilliseconds:F1} ms / Capture {timing.CaptureMilliseconds:F1} / Convolution {timing.ConvolutionMilliseconds:F1}\r\nVisibility {timing.VisibilityMilliseconds:F1} / Reauthor {timing.ReauthorMilliseconds:F1} ms");
        lines.Add($"Compile {attempt.CompileMilliseconds:F1} ms / operation {attempt.TotalMilliseconds:F1} ms");
        foreach (var diagnostic in attempt.CompilerDiagnostics.Where(d => d.Severity == "Error").Take(3)) lines.Add($"{diagnostic.File}({diagnostic.Line},{diagnostic.Column}): {diagnostic.Code}: {diagnostic.Message}");
        return string.Join("\r\n", lines);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(DevelopmentProbeAuthoringManifest))]
[JsonSerializable(typeof(DevelopmentProbeAuthoringAttempt[]))]
internal partial class DevelopmentProbeAuthoringJson : JsonSerializerContext;
#else
namespace Engine.DebugConsole;
internal sealed partial class DevelopmentGameViewHost
{
    internal const int InspectProbeId = 422, BakeProbeId = 423;
    private const string probeAuthorStatus = "";
    private void CreateProbeAuthoringControls(string? path)
    { if (path is not null) throw new Engine.Gameplay.GameException("DEV_PROBE_AUTHORING_CORECLR_CONSOLE_REQUIRED"); }
    private Task RunProbeAuthoring(bool bake) => throw new Engine.Gameplay.GameException("DEV_PROBE_AUTHORING_CORECLR_CONSOLE_REQUIRED");
    private void DisposeProbeAuthoring() { }
}
#endif
