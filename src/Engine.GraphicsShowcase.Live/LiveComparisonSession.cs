using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal sealed record LiveSessionRequest(string Id, long ExpectedRevision, string Command,
    string? Name = null, string? Other = null, float? Time = null,
    float StartTime = 0, float StepSeconds = 1f / 60, int WarmupFrames = 60);
internal sealed record LiveSessionReply(string Id, string Status, long Revision, string? Code = null, string? Path = null);
internal sealed record LiveSessionPose(float[] Eye, float[] Direction, float[] ViewProjection, bool Orthographic)
{
    internal static LiveSessionPose Capture(ForwardCamera camera)
    {
        camera.Validate(); var m = camera.ViewProjection;
        return new([camera.Eye.X, camera.Eye.Y, camera.Eye.Z],
            [camera.ViewDirection.X, camera.ViewDirection.Y, camera.ViewDirection.Z],
            [m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44], camera.Orthographic);
    }
    internal ForwardCamera Apply(ForwardCamera authored)
    {
        if (Eye.Length != 3 || Direction.Length != 3 || ViewProjection.Length != 16
            || Eye.Concat(Direction).Concat(ViewProjection).Any(v => !float.IsFinite(v)))
            throw new RenderContractException("LIVE_SESSION_CAMERA");
        var v = ViewProjection;
        var matrix = new Matrix4x4(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],v[9],v[10],v[11],v[12],v[13],v[14],v[15]);
        if (!Matrix4x4.Invert(matrix, out var inverse) || !RenderMath.Finite(inverse))
            throw new RenderContractException("LIVE_SESSION_CAMERA");
        var camera = authored with { Eye = new(Eye[0],Eye[1],Eye[2]), ViewDirection = new(Direction[0],Direction[1],Direction[2]),
            ViewProjection = matrix, Orthographic = Orthographic, JitterPixels = Vector2.Zero };
        camera.Validate(); return camera;
    }
    internal bool Matches(LiveSessionPose other) => Orthographic == other.Orthographic
        && Eye.SequenceEqual(other.Eye) && Direction.SequenceEqual(other.Direction) && ViewProjection.SequenceEqual(other.ViewProjection);
}
internal sealed record LiveSessionCapture(string RequestId, string Label, long Revision, string SourceSha256,
    float StartTime, float StepSeconds, int WarmupFrames, float Time, LiveSessionPose Camera, bool ModuleReset,
    string HistoryPolicy = "all-cold-clock-replay", LiveSessionGenerationSnapshot? GenerationSnapshot = null);
internal sealed record LiveSessionHistoryGeneration(string Id, string Resource, string Source, ShaderSemantic Space,
    long Generation, long Frames);
internal sealed record LiveSessionHistoryClock(float Time, long? Sequence, LiveSessionHistoryGeneration[] Histories);
internal sealed record LiveSessionGenerationSnapshot(string ClockPolicy, LiveSessionHistoryClock Cold,
    LiveSessionHistoryClock? Completed);
internal sealed record LiveSessionBookmark(string Name, LiveSessionPose Pose);
internal sealed record LiveSessionImage(LiveSessionCapture Capture, long Sequence, string Path, string Sha256, int Width, int Height);
internal sealed record LiveSessionComparison(string Left, string Right, LiveSessionImage A, LiveSessionImage B, string Path);

/// <summary>One bounded, host-owned authoring session. No game callback or GPU owner is retained.
/// Replay freezes source adoption until exact capture acknowledgement. Custom module state requires
/// IRenderLivePreviewReplay; receipts state whether that hook was invoked.</summary>
internal sealed class LiveComparisonSession
{
    internal const int MaximumHistories = 24;
    internal const string ClockPolicy = "start-plus-index-times-step-v1";
    private readonly string output, directory;
    private readonly Dictionary<string, LiveSessionPose> bookmarks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LiveSessionImage> images = new(StringComparer.Ordinal);
    private readonly HashSet<string> requests = new(StringComparer.Ordinal);
    private Replay? replay;
    private float? clock;
    private LiveSessionPose? pose;
    internal bool Paused { get; private set; }
    internal bool Busy => replay is not null;
    internal bool WaitingCapture => replay?.Waiting == true;
    internal long CompletedCaptures { get; private set; }
    internal bool UseAuthoredCamera { get; private set; }
    internal bool HasCameraOverride => pose is not null || UseAuthoredCamera;
    internal int RequestCount => requests.Count;
    internal LiveSessionReply? LastReply { get; private set; }
    internal string? LastAcceptedCommand { get; private set; }
    internal LiveSessionImage[] Images => images.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => Copy(p.Value)).ToArray();
    internal LiveSessionBookmark[] Bookmarks => bookmarks.OrderBy(p => p.Key, StringComparer.Ordinal)
        .Select(p => new LiveSessionBookmark(p.Key, Copy(p.Value))).ToArray();
    internal LiveComparisonSession(string output)
    { this.output = output; directory = Path.Combine(output, "session"); }
    internal float Elapsed(float authored)
    {
        float time = replay is { } r ? r.Request.StartTime + r.Index * r.Request.StepSeconds : clock ?? authored;
        ValidateClock(time); return time;
    }
    internal void Advance(float seconds, bool windowPaused)
    {
        if (!float.IsFinite(seconds) || seconds < 0) throw new RenderContractException("LIVE_SESSION_TIME");
        if (clock is { } held && !Paused && !windowPaused && replay is null)
        { float next = held + seconds; ValidateClock(next); clock = next; }
    }
    internal ForwardCamera Camera(ForwardCamera authored) => pose?.Apply(authored) ?? authored;

    internal bool TryProcess(float elapsed, ForwardCamera camera, long revision, string source,
        Action<string> resetHistory, Action<float>? resetModule, Func<ColorHistoryState[]>? inspectHistory = null)
    {
        if (Busy) return false;
        string requestPath = Path.Combine(output, "session.request.json");
        if (!File.Exists(requestPath)) return false;
        string processing = requestPath + ".processing";
        File.Move(requestPath, processing, true);
        LiveSessionRequest? request = null;
        try
        {
            if (new FileInfo(processing).Length > 65536) throw new RenderContractException("LIVE_SESSION_REQUEST_SIZE");
            string json = File.ReadAllText(processing);
            using (var document = JsonDocument.Parse(json))
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || document.RootElement.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count()
                        != document.RootElement.EnumerateObject().Count())
                    throw new RenderContractException("LIVE_SESSION_REQUEST_FIELDS");
            request = JsonSerializer.Deserialize(json, LiveSessionJson.Default.LiveSessionRequest)
                ?? throw new RenderContractException("LIVE_SESSION_REQUEST");
            return ProcessRequest(request, elapsed, camera, revision, source, resetHistory, resetModule, inspectHistory);
        }
        catch (Exception error) when (error is JsonException or RenderContractException or ArgumentException or UnauthorizedAccessException
            || error is IOException && error is not ReplyPublicationException)
        {
            Reply(new(request?.Id ?? "invalid", "rejected", revision,
                error is RenderContractException contract ? contract.Code
                    : error is IOException or UnauthorizedAccessException ? "LIVE_SESSION_REQUEST_IO" : "LIVE_SESSION_REQUEST"));
            return false;
        }
        finally { File.Delete(processing); }
    }

    // UI requests use the same state/validation path as file requests. UI reads LastReply rather than files.
    internal bool ProcessRequest(LiveSessionRequest request, float elapsed, ForwardCamera camera, long revision,
        string source, Action<string> resetHistory, Action<float>? resetModule,
        Func<ColorHistoryState[]>? inspectHistory = null)
    {
        try { Execute(request, elapsed, camera, revision, source, resetHistory, resetModule, inspectHistory); return true; }
        catch (Exception error) when (error is JsonException or RenderContractException or ArgumentException or UnauthorizedAccessException
            || error is IOException && error is not ReplyPublicationException)
        {
            Reply(new(request?.Id ?? "invalid", "rejected", revision,
                error is RenderContractException contract ? contract.Code
                    : error is IOException or UnauthorizedAccessException ? "LIVE_SESSION_REQUEST_IO" : "LIVE_SESSION_REQUEST"));
            return false;
        }
    }

    internal void Execute(LiveSessionRequest request, float elapsed, ForwardCamera camera, long revision,
        string source, Action<string> resetHistory, Action<float>? resetModule,
        Func<ColorHistoryState[]>? inspectHistory = null)
    {
        if (request is null) throw new RenderContractException("LIVE_SESSION_REQUEST");
        Name(request.Id);
        if (request.ExpectedRevision != revision) throw new RenderContractException("LIVE_SESSION_REVISION");
        if (requests.Contains(request.Id)) throw new RenderContractException("LIVE_SESSION_DUPLICATE_REQUEST");
        if (requests.Count >= 256) throw new RenderContractException("LIVE_SESSION_REQUEST_CAPACITY");
        if (Busy) throw new RenderContractException("LIVE_SESSION_BUSY");
        ValidateClock(elapsed);
        var current = LiveSessionPose.Capture(camera); _ = current.Apply(camera);
        string? path = null;
        switch (request.Command)
        {
            case "pause": clock = elapsed; Paused = true; break;
            case "play": Paused = false; break;
            case "seek":
                if (request.Time is not { } time || !float.IsFinite(time) || time is < 0 or > 86400)
                    throw new RenderContractException("LIVE_SESSION_TIME");
                resetHistory("session-seek"); resetModule?.Invoke(time); clock = time; Paused = true; break;
            case "bookmark-save":
                Name(request.Name);
                if (!bookmarks.ContainsKey(request.Name!) && bookmarks.Count >= 16) throw new RenderContractException("LIVE_SESSION_BOOKMARK_CAPACITY");
                bookmarks[request.Name!] = current; break;
            case "bookmark-restore":
                Name(request.Name);
                if (!bookmarks.TryGetValue(request.Name!, out var saved)) throw new RenderContractException("LIVE_SESSION_BOOKMARK_MISSING");
                _ = saved.Apply(camera); resetHistory("session-camera-cut"); UseAuthoredCamera = false; pose = saved; break;
            case "camera-authored": resetHistory("session-camera-cut"); pose = null; UseAuthoredCamera = true; break;
            case "camera-free": resetHistory("session-camera-cut"); pose = null; UseAuthoredCamera = false; break;
            case "capture":
                Name(request.Name);
                if (!float.IsFinite(request.StartTime) || request.StartTime is < 0 or > 86400
                    || !float.IsFinite(request.StepSeconds) || request.StepSeconds is <= 0 or > .1f
                    || request.WarmupFrames is < 0 or > 240
                    || request.StartTime + request.StepSeconds * request.WarmupFrames > 86400)
                    throw new RenderContractException("LIVE_SESSION_REPLAY_SCHEDULE");
                if (!images.ContainsKey(request.Name!) && images.Count >= 8) throw new RenderContractException("LIVE_SESSION_IMAGE_CAPACITY");
                resetHistory("session-replay"); resetModule?.Invoke(request.StartTime);
                var cold = inspectHistory is null ? null : new LiveSessionHistoryClock(request.StartTime, null,
                    CaptureHistories(inspectHistory(), 0));
                replay = new(request, revision, source, current, resetModule is not null, cold)
                    { PreviousPose = pose, PreviousAuthored = UseAuthoredCamera };
                UseAuthoredCamera = false; pose = current; Paused = true; break;
            case "compare":
                Name(request.Name); Name(request.Other);
                if (!images.TryGetValue(request.Name!, out var a) || !images.TryGetValue(request.Other!, out var b))
                    throw new RenderContractException("LIVE_SESSION_IMAGE_MISSING");
                ValidatePair(a, b);
                path = WriteComparison(a, b); break;
            default: throw new RenderContractException("LIVE_SESSION_COMMAND");
        }
        requests.Add(request.Id);
        LastAcceptedCommand = request.Command;
        Reply(new(request.Id, "accepted", revision, Path: path));
    }

    internal LiveSessionCapture? CaptureForFrame(long revision, string source, ForwardCamera camera)
    {
        if (replay is not { Waiting: false } r || r.Index != r.Request.WarmupFrames) return null;
        if (revision != r.Revision || source != r.Source) throw new RenderContractException("LIVE_SESSION_SOURCE_CHANGED");
        return new(r.Request.Id, r.Request.Name!, revision, source, r.Request.StartTime, r.Request.StepSeconds,
            r.Request.WarmupFrames, Elapsed(0), LiveSessionPose.Capture(camera), r.ModuleReset,
            GenerationSnapshot: r.Cold is null ? null : new(ClockPolicy, Copy(r.Cold), null));
    }
    // Called at the completed capture Draw boundary, before another Draw is submitted.
    // The returned receipt owns only copied history identities/counters and camera arrays.
    internal static LiveSessionCapture AttachCaptureGenerations(LiveSessionCapture capture,
        ColorHistoryState[] histories, long sequence)
    {
        ValidateCaptureSchedule(capture);
        if (sequence <= 0) throw new RenderContractException("LIVE_SESSION_HISTORY_SEQUENCE");
        if (capture.GenerationSnapshot is not { Completed: null } snapshot)
            throw new RenderContractException("LIVE_SESSION_HISTORY_SNAPSHOT");
        ValidateCold(capture, snapshot);
        var completed = new LiveSessionHistoryClock(capture.Time, sequence,
            CaptureHistories(histories, capture.WarmupFrames + 1));
        var result = Copy(capture) with { GenerationSnapshot = new(snapshot.ClockPolicy, Copy(snapshot.Cold), completed) };
        ValidateGenerations(result, sequence); return result;
    }
    internal void Submitted()
    {
        if (replay is not { Waiting: false } r) return;
        if (r.Index == r.Request.WarmupFrames) { r.Waiting = true; clock = Elapsed(0); }
        else r.Index++;
    }
    internal void Complete(LiveSessionCapture capture, long sequence, string? capturePath, string? generationFailure = null)
    {
        if (replay is null || replay.Request.Id != capture.RequestId) throw new RenderContractException("LIVE_SESSION_CAPTURE_IDENTITY");
        try
        {
            if (generationFailure is not null) throw new RenderContractException(generationFailure);
            if (capture.GenerationSnapshot is not null) ValidateGenerations(capture, sequence);
            if (capturePath is null) throw new RenderContractException("LIVE_SESSION_CAPTURE_MISSING");
            var bytes = File.ReadAllBytes(capturePath);
            if (bytes.Length < 24 || !bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))
                throw new RenderContractException("LIVE_SESSION_CAPTURE_FORMAT");
            int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16,4));
            int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20,4));
            if (width <= 0 || height <= 0) throw new RenderContractException("LIVE_SESSION_CAPTURE_FORMAT");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, capture.Label + "-" + sequence + ".png");
            string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var image = new LiveSessionImage(Copy(capture), sequence, path, sha, width, height);
            // Failure before these atomic replacements leaves the previous label usable.
            File.WriteAllBytes(path + ".pending", bytes); File.Move(path + ".pending", path, true);
            WriteJson(Path.Combine(directory, capture.Label + ".json"), JsonSerializer.Serialize(image, LiveSessionJson.Default.LiveSessionImage));
            images[capture.Label] = image; CompletedCaptures++;
            Reply(new(capture.RequestId, "completed", capture.Revision, Path: path));
        }
        catch (Exception error) when (error is RenderContractException or UnauthorizedAccessException
            || error is IOException && error is not ReplyPublicationException)
        { Reply(new(capture.RequestId, "rejected", capture.Revision, error is RenderContractException c ? c.Code : "LIVE_SESSION_CAPTURE_IO")); }
        finally { pose = replay.PreviousPose; UseAuthoredCamera = replay.PreviousAuthored; replay = null; }
    }
    internal static void ValidatePair(LiveSessionImage a, LiveSessionImage b)
    {
        var x = a.Capture; var y = b.Capture;
        ValidateCaptureSchedule(x); ValidateCaptureSchedule(y);
        if (a.Width != b.Width || a.Height != b.Height || x.StartTime != y.StartTime || x.StepSeconds != y.StepSeconds
            || x.WarmupFrames != y.WarmupFrames || x.Time != y.Time || x.ModuleReset != y.ModuleReset
            || x.HistoryPolicy != y.HistoryPolicy || !x.Camera.Matches(y.Camera))
            throw new RenderContractException("LIVE_SESSION_COMPARISON_CONDITIONS");
        if ((x.GenerationSnapshot is null) != (y.GenerationSnapshot is null))
            throw new RenderContractException("LIVE_SESSION_COMPARISON_HISTORY_SCOPE");
        if (x.GenerationSnapshot is { } gx && y.GenerationSnapshot is { } gy)
        {
            ValidateGenerations(x, a.Sequence); ValidateGenerations(y, b.Sequence);
            if (gx.ClockPolicy != gy.ClockPolicy || !SameLayout(gx.Cold.Histories, gy.Cold.Histories))
                throw new RenderContractException("LIVE_SESSION_COMPARISON_HISTORY_LAYOUT");
        }
        if (!File.Exists(a.Path) || !File.Exists(b.Path)
            || Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(a.Path))) != a.Sha256
            || Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(b.Path))) != b.Sha256)
            throw new RenderContractException("LIVE_SESSION_COMPARISON_IMAGE_CHANGED");
    }
    private string WriteComparison(LiveSessionImage a, LiveSessionImage b)
    {
        string path = Path.Combine(directory, "comparison.html");
        string aFile = System.Net.WebUtility.HtmlEncode(Path.GetFileName(a.Path));
        string bFile = System.Net.WebUtility.HtmlEncode(Path.GetFileName(b.Path));
        string html = "<!doctype html><meta charset=utf-8><title>Live comparison</title><style>body{margin:24px;background:#181b20;color:#eef;font:16px system-ui}main{display:grid;grid-template-columns:1fr 1fr;gap:12px}img{width:100%}small{display:block;overflow-wrap:anywhere}figure{margin:0}</style>"
            + "<h1>Live A/B</h1><p>Same camera and cold History clock schedule; elapsed " + a.Capture.Time.ToString("R",CultureInfo.InvariantCulture)
            + " s, warmup " + a.Capture.WarmupFrames + " frames. Custom module reset: " + a.Capture.ModuleReset + ". "
            + (a.Capture.GenerationSnapshot is null ? "Legacy receipts: History generation and completed Draw counters were not observed. "
                : "Cold and completed Draw History layouts/counters were observed; generation numbers may differ between A and B. ")
            + "General Simulation rollback is unverified.</p><main>"
            + "<figure><img src='" + aFile + "'><figcaption>" + a.Capture.Label + " · revision " + a.Capture.Revision + "<small>" + a.Capture.SourceSha256 + "</small></figcaption></figure>"
            + "<figure><img src='" + bFile + "'><figcaption>" + b.Capture.Label + " · revision " + b.Capture.Revision + "<small>" + b.Capture.SourceSha256 + "</small></figcaption></figure></main>";
        WriteJson(Path.Combine(directory,"comparison.json"), JsonSerializer.Serialize(new LiveSessionComparison(a.Capture.Label,b.Capture.Label,a,b,path),LiveSessionJson.Default.LiveSessionComparison));
        WriteJson(path,html); return path;
    }
    private void Reply(LiveSessionReply reply)
    {
        if (string.IsNullOrEmpty(reply.Id) || reply.Id.Length > 48 || !reply.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            reply = reply with { Id = "invalid" };
        LastReply = reply;
        try
        {
            Directory.CreateDirectory(directory);
            string json = JsonSerializer.Serialize(reply,LiveSessionJson.Default.LiveSessionReply);
            WriteJson(Path.Combine(output,"session.reply.json"),json);
            WriteJson(Path.Combine(directory,reply.Id + ".reply.json"),json);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new ReplyPublicationException(error); }
    }
    private static void WriteJson(string path, string text)
    { File.WriteAllText(path + ".pending",text + "\n"); File.Move(path + ".pending",path,true); }
    private static void Name(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 48 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("LIVE_SESSION_NAME");
    }
    private static void ValidateClock(float time)
    {
        if (!float.IsFinite(time) || time is < 0 or > 86400) throw new RenderContractException("LIVE_SESSION_TIME");
    }
    private static void ValidateCaptureSchedule(LiveSessionCapture capture)
    {
        ValidateClock(capture.StartTime); ValidateClock(capture.Time);
        if (!float.IsFinite(capture.StepSeconds) || capture.StepSeconds is <= 0 or > .1f
            || capture.WarmupFrames is < 0 or > 240
            || capture.Time != capture.StartTime + capture.StepSeconds * capture.WarmupFrames)
            throw new RenderContractException("LIVE_SESSION_REPLAY_SCHEDULE");
    }
    private static LiveSessionHistoryGeneration[] CaptureHistories(ColorHistoryState[] histories, long frames)
    {
        if (histories is null || histories.Length > MaximumHistories)
            throw new RenderContractException("LIVE_SESSION_HISTORY_CAPACITY");
        var copied = histories.Select(h => h is null ? throw new RenderContractException("LIVE_SESSION_HISTORY_SNAPSHOT")
            : new LiveSessionHistoryGeneration(h.Id, h.Resource, h.Source, h.Space, h.Generation, h.Frames))
            .OrderBy(h => h.Id, StringComparer.Ordinal).ToArray();
        ValidateHistories(copied, frames); return copied;
    }
    private static void ValidateHistories(LiveSessionHistoryGeneration[] histories, long frames)
    {
        if (histories is null || histories.Length > MaximumHistories)
            throw new RenderContractException("LIVE_SESSION_HISTORY_CAPACITY");
        var ids = new HashSet<string>(StringComparer.Ordinal); var resources = new HashSet<string>(StringComparer.Ordinal);
        string? previous = null;
        foreach (var h in histories)
        {
            if (h is null || !HistoryName(h.Id) || !HistoryName(h.Resource) || !HistoryName(h.Source)
                || !Enum.IsDefined(h.Space) || h.Generation < 0 || h.Frames != frames
                || !ids.Add(h.Id) || !resources.Add(h.Resource)
                || previous is not null && StringComparer.Ordinal.Compare(previous, h.Id) >= 0)
                throw new RenderContractException("LIVE_SESSION_HISTORY_SNAPSHOT");
            previous = h.Id;
        }
    }
    private static bool HistoryName(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256
        && !value.Any(char.IsControl);
    private static bool SameLayout(LiveSessionHistoryGeneration[] a, LiveSessionHistoryGeneration[] b)
        => a.Length == b.Length && a.Zip(b).All(p => p.First.Id == p.Second.Id
            && p.First.Resource == p.Second.Resource && p.First.Source == p.Second.Source && p.First.Space == p.Second.Space);
    private static void ValidateGenerations(LiveSessionCapture capture, long sequence)
    {
        ValidateCaptureSchedule(capture);
        var snapshot = capture.GenerationSnapshot;
        if (snapshot is null || snapshot.Completed is not { } completed
            || completed.Sequence != sequence || sequence <= 0 || completed.Time != capture.Time)
            throw new RenderContractException("LIVE_SESSION_HISTORY_SNAPSHOT");
        ValidateCold(capture, snapshot);
        var cold = snapshot.Cold;
        ValidateClock(completed.Time); ValidateHistories(completed.Histories, capture.WarmupFrames + 1);
        if (!SameLayout(cold.Histories, completed.Histories)
            || !cold.Histories.Zip(completed.Histories).All(p => p.First.Generation == p.Second.Generation))
            throw new RenderContractException("LIVE_SESSION_HISTORY_GENERATION_CHANGED");
    }
    private static void ValidateCold(LiveSessionCapture capture, LiveSessionGenerationSnapshot snapshot)
    {
        if (capture.HistoryPolicy != "all-cold-clock-replay" || snapshot.ClockPolicy != ClockPolicy
            || snapshot.Cold is not { } cold || cold.Sequence is not null || cold.Time != capture.StartTime)
            throw new RenderContractException("LIVE_SESSION_HISTORY_SNAPSHOT");
        ValidateClock(cold.Time); ValidateHistories(cold.Histories, 0);
    }
    private static LiveSessionPose Copy(LiveSessionPose value) => value with
        { Eye = value.Eye.ToArray(), Direction = value.Direction.ToArray(), ViewProjection = value.ViewProjection.ToArray() };
    private static LiveSessionHistoryClock Copy(LiveSessionHistoryClock value) => value with { Histories = value.Histories.ToArray() };
    private static LiveSessionGenerationSnapshot Copy(LiveSessionGenerationSnapshot value) => value with
        { Cold = Copy(value.Cold), Completed = value.Completed is null ? null : Copy(value.Completed) };
    private static LiveSessionCapture Copy(LiveSessionCapture value) => value with
        { Camera = Copy(value.Camera), GenerationSnapshot = value.GenerationSnapshot is null ? null : Copy(value.GenerationSnapshot) };
    private static LiveSessionImage Copy(LiveSessionImage value) => value with { Capture = Copy(value.Capture) };
    private sealed class ReplyPublicationException(Exception inner)
        : IOException("LIVE_SESSION_REPLY_IO: reply publication failed after the in-memory result was recorded.", inner) { }
    private sealed class Replay(LiveSessionRequest request, long revision, string source, LiveSessionPose camera, bool moduleReset,
        LiveSessionHistoryClock? cold)
    {
        internal LiveSessionRequest Request = request;
        internal long Revision = revision;
        internal string Source = source;
        internal LiveSessionPose Camera = camera;
        internal LiveSessionPose? PreviousPose;
        internal bool PreviousAuthored;
        internal bool ModuleReset = moduleReset, Waiting;
        internal LiveSessionHistoryClock? Cold = cold;
        internal int Index;
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
    UseStringEnumConverter=true)]
[JsonSerializable(typeof(LiveSessionRequest))]
[JsonSerializable(typeof(LiveSessionReply))]
[JsonSerializable(typeof(LiveSessionImage))]
[JsonSerializable(typeof(LiveSessionComparison))]
[JsonSerializable(typeof(LiveSessionCheckReport))]
internal sealed partial class LiveSessionJson : JsonSerializerContext;
