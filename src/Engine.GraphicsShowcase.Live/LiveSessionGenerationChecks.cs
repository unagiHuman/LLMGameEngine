using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// New CPU receipt/state checks only. The tiny PNG contains synthetic fixture pixels, never GPU output.
internal static class LiveSessionGenerationChecks
{
    internal static int Run(string output)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var checks = new List<string>();
        void Check(bool value, string name)
        { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        void Reject(Action action, string code, string name)
        {
            try { action(); }
            catch (RenderContractException error) when (error.Code == code) { checks.Add(name); return; }
            throw new InvalidOperationException(name);
        }
        try
        {
            var camera = ForwardCamera.Game;
            var session = new LiveComparisonSession(output);
            int resets = 0;
            Check(!session.ProcessRequest(new("stale", 2, "pause"), 2, camera, 1, "source", _ => resets++, null)
                && session.LastReply is { Id: "stale", Status: "rejected", Code: "LIVE_SESSION_REVISION" },
                "UI stale request uses Execute validation and exposes the rejection without UI file reads");
            Check(resets == 0 && !session.Paused && session.Elapsed(2) == 2
                && File.Exists(Path.Combine(output, "session", "stale.reply.json")),
                "rejection is saved and retains the clock camera and History state");
            Check(!session.ProcessRequest(new("bad-clock", 1, "pause"), float.NaN, camera, 1, "source", _ => resets++, null)
                && session.LastReply?.Code == "LIVE_SESSION_TIME" && !session.Paused,
                "nonfinite incoming preview clock is rejected before state mutation");
            Reject(() => session.Elapsed(float.PositiveInfinity), "LIVE_SESSION_TIME", "nonfinite unheld authored clock is refused");
            Reject(() => session.Advance(float.NaN, false), "LIVE_SESSION_TIME", "nonfinite clock increment is refused");

            Check(session.ProcessRequest(new("bookmark", 1, "bookmark-save", "shore"), 2, camera, 1, "source", _ => resets++, null),
                "UI bookmark uses the common request path");
            var bookmark = session.Bookmarks.Single(); bookmark.Pose.Eye[0] += 100;
            bookmark.Pose.ViewProjection[0] += 100;
            Check(session.Bookmarks.Single().Pose.Matches(LiveSessionPose.Capture(camera)),
                "bookmark getter deep copies camera arrays");

            const int warmup = 2;
            const long sequenceA = 41, sequenceB = 79;
            var order = new List<string>();
            var coldA = Histories(7, 0);
            Check(session.ProcessRequest(new("capture-a", 1, "capture", "A", StartTime: 1, StepSeconds: .02f, WarmupFrames: warmup),
                2, camera, 1, "source-a", _ => { resets++; order.Add("reset"); },
                _ => order.Add("module"), () => { order.Add("inspect"); return coldA; }),
                "capture accepts a bounded fresh History inspection");
            Check(order.SequenceEqual(new[] { "reset", "module", "inspect" }),
                "cold snapshot is inspected after History reset and the optional module reset hook");
            coldA[1] = coldA[1] with { Frames = 999, Generation = 999 };
            for (int i = 0; i < warmup; i++) session.Submitted();
            var tokenA = session.CaptureForFrame(1, "source-a", camera)!;
            Check(tokenA.GenerationSnapshot is { Completed: null }
                && tokenA.GenerationSnapshot.Cold is { Time: 1, Sequence: null }
                && tokenA.GenerationSnapshot.Cold.Histories.All(h => h.Frames == 0 && h.Generation == 7)
                && tokenA.GenerationSnapshot.Cold.Histories.Select(h => h.Id).SequenceEqual(new[] { "foam", "reflection" }),
                "cold receipt owns sorted identities counters and finite start clock without native handles");
            var initialCold = tokenA.GenerationSnapshot?.Cold
                ?? throw new InvalidOperationException("fresh capture omitted its cold snapshot");
            var alteredToken = initialCold.Histories[0] with { Frames = 123 };
            initialCold.Histories[0] = alteredToken;
            tokenA = session.CaptureForFrame(1, "source-a", camera)!;
            Check(tokenA.GenerationSnapshot!.Cold.Histories[0].Frames == 0,
                "returned pending capture cannot mutate the replay cold snapshot");
            session.Submitted();
            Check(session.WaitingCapture && tokenA.ModuleReset && tokenA.Time == 1 + .02f * warmup,
                "final capture retains its declared clock and module reset scope while awaiting completion");

            var completedA = Histories(7, warmup + 1);
            var attachedA = LiveComparisonSession.AttachCaptureGenerations(tokenA, completedA, sequenceA);
            Check(attachedA.GenerationSnapshot!.Completed is { Sequence: sequenceA }
                && attachedA.GenerationSnapshot.Completed.Time == attachedA.Time
                && attachedA.GenerationSnapshot.Completed.Histories.All(h => h.Frames == warmup + 1),
                "completed Draw snapshot records the exact sequence clock and warmup plus capture commits");
            var attachedCompleted = attachedA.GenerationSnapshot?.Completed
                ?? throw new InvalidOperationException("attached capture omitted its completed snapshot");
            completedA[0] = completedA[0] with { Generation = 999 };
            tokenA.GenerationSnapshot!.Cold.Histories[0] = alteredToken;
            tokenA.Camera.Eye[0] += 100;
            Check(attachedA.GenerationSnapshot.Cold.Histories.All(h => h.Frames == 0)
                && attachedCompleted.Histories.All(h => h.Generation == 7)
                && attachedA.Camera.Matches(LiveSessionPose.Capture(camera)),
                "Attach copies both history arrays and camera arrays rather than retaining caller state");
            string fixturePng = Path.Combine(output, "synthetic-fixture.png");
            PngCapture.Write(fixturePng, [32, 80, 120, 255, 64, 96, 140, 255], 2, 1);
            session.Complete(attachedA, sequenceA, fixturePng);
            Check(session.LastReply is { Status: "completed" } && session.CompletedCaptures == 1 && !session.Busy
                && session.LastAcceptedCommand == "capture",
                "completed receipt is published and exposed through LastReply");
            attachedA.Camera.Eye[0] += 100;
            attachedA.GenerationSnapshot.Cold.Histories[0] = alteredToken;
            var a = session.Images.Single();
            Check(a.Capture.Camera.Matches(LiveSessionPose.Capture(camera))
                && a.Capture.GenerationSnapshot!.Cold.Histories.All(h => h.Frames == 0),
                "installed image receipt is isolated from its supplied completion token");
            a.Capture.Camera.Eye[0] += 100;
            a.Capture.GenerationSnapshot!.Completed!.Histories[0] = a.Capture.GenerationSnapshot.Completed.Histories[0] with { Frames = 99 };
            a = session.Images.Single();
            Check(a.Capture.Camera.Matches(LiveSessionPose.Capture(camera))
                && a.Capture.GenerationSnapshot!.Completed!.Histories.All(h => h.Frames == warmup + 1),
                "Images getter deeply isolates stored pose and generation arrays");
            string jsonA = JsonSerializer.Serialize(a, LiveSessionJson.Default.LiveSessionImage);
            var roundtrip = JsonSerializer.Deserialize(jsonA, LiveSessionJson.Default.LiveSessionImage)!;
            Check(JsonSerializer.Serialize(roundtrip, LiveSessionJson.Default.LiveSessionImage) == jsonA
                && jsonA.Contains("\"space\":\"None\"", StringComparison.Ordinal)
                && jsonA.Contains("\"space\":\"LinearColor\"", StringComparison.Ordinal)
                && !jsonA.Contains("readBuffer", StringComparison.OrdinalIgnoreCase)
                && !jsonA.Contains("writeBuffer", StringComparison.OrdinalIgnoreCase),
                "generated JSON preserves only generation DTO identities counters clocks and sequence");

            Check(session.ProcessRequest(new("capture-b", 1, "capture", "B", StartTime: 1, StepSeconds: .02f, WarmupFrames: warmup),
                2, camera, 1, "source-b", _ => resets++, _ => { }, () => Histories(15, 0)),
                "second capture can begin after completion under a new History generation");
            for (int i = 0; i < warmup; i++) session.Submitted();
            var tokenB = session.CaptureForFrame(1, "source-b", camera)!; session.Submitted();
            var attachedB = LiveComparisonSession.AttachCaptureGenerations(tokenB, Histories(15, warmup + 1), sequenceB);
            session.Complete(attachedB, sequenceB, fixturePng);
            var b = session.Images.Single(i => i.Capture.Label == "B");
            LiveComparisonSession.ValidatePair(a, b);
            Check(a.Capture.GenerationSnapshot!.Cold.Histories[0].Generation != b.Capture.GenerationSnapshot!.Cold.Histories[0].Generation,
                "A B comparison accepts different generation numbers with matching cold completed layouts and clocks");
            Check(session.ProcessRequest(new("compare", 1, "compare", "A", "B"), 2, camera, 1, "source-b", _ => resets++, null)
                && File.ReadAllText(session.LastReply!.Path!).Contains("General Simulation rollback is unverified", StringComparison.Ordinal),
                "comparison output states the bounded History observation and unverified Simulation rollback scope");
            int acceptedCount = session.RequestCount;
            string obstructedPending = Path.Combine(output, "session", "comparison.html.pending");
            Directory.CreateDirectory(obstructedPending);
            Check(!session.ProcessRequest(new("compare-io", 1, "compare", "A", "B"), 2, camera, 1, "source-b", _ => resets++, null)
                && session.LastReply is { Status: "rejected", Code: "LIVE_SESSION_REQUEST_IO" }
                && session.RequestCount == acceptedCount && session.LastAcceptedCommand == "compare",
                "request IO is saved as rejection without changing accepted request count or command");
            Directory.Delete(obstructedPending);

            string replyFailureOutput = Path.Combine(output, "reply-failure");
            Directory.CreateDirectory(replyFailureOutput);
            Directory.CreateDirectory(Path.Combine(replyFailureOutput, "session.reply.json.pending"));
            var replyFailureSession = new LiveComparisonSession(replyFailureOutput);
            bool replyFailed = false;
            try { replyFailureSession.ProcessRequest(new("reply-failure", 1, "pause"), 2, camera, 1, "source", _ => { }, null); }
            catch (IOException error) when (error.Message.StartsWith("LIVE_SESSION_REPLY_IO", StringComparison.Ordinal)) { replyFailed = true; }
            Check(replyFailed && replyFailureSession.LastReply is { Status: "accepted" }
                && replyFailureSession.LastAcceptedCommand == "pause" && replyFailureSession.Paused,
                "reply publication failure is surfaced independently from the accepted in-memory result");

            var pendingA = a.Capture with { GenerationSnapshot = a.Capture.GenerationSnapshot! with { Completed = null } };
            Reject(() => LiveComparisonSession.ValidatePair(a, b with { Capture = b.Capture with { GenerationSnapshot = null } }),
                "LIVE_SESSION_COMPARISON_HISTORY_SCOPE", "one fresh and one legacy snapshot cannot be compared");
            Reject(() => LiveComparisonSession.ValidatePair(a with { Capture = pendingA }, b),
                "LIVE_SESSION_HISTORY_SNAPSHOT", "unfinished History receipt is rejected before image reads");
            var badLayout = b.Capture.GenerationSnapshot!.Cold.Histories.Select(h => h with { Source = h.Source + "-changed" }).ToArray();
            var changedLayout = b with { Capture = b.Capture with
            {
                GenerationSnapshot = b.Capture.GenerationSnapshot with
                {
                    Cold = b.Capture.GenerationSnapshot.Cold with { Histories = badLayout },
                    Completed = b.Capture.GenerationSnapshot.Completed! with
                    {
                        Histories = b.Capture.GenerationSnapshot.Completed!.Histories.Select(h => h with { Source = h.Source + "-changed" }).ToArray()
                    }
                }
            } };
            Reject(() => LiveComparisonSession.ValidatePair(a, changedLayout), "LIVE_SESSION_COMPARISON_HISTORY_LAYOUT",
                "different History source layout is refused even with otherwise valid local counters");
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA, Histories(8, warmup + 1), sequenceA),
                "LIVE_SESSION_HISTORY_GENERATION_CHANGED", "a reset between cold and completed Draw is refused");
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA, Histories(7, warmup), sequenceA),
                "LIVE_SESSION_HISTORY_SNAPSHOT", "missing capture Draw commit is refused");
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA, Histories(7, warmup + 2), sequenceA),
                "LIVE_SESSION_HISTORY_SNAPSHOT", "inspection after an extra Draw is refused");
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA, Histories(7, warmup + 1), 0),
                "LIVE_SESSION_HISTORY_SEQUENCE", "nonpositive completed Draw sequence is refused");
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA with { Time = float.NaN }, Histories(7, warmup + 1), sequenceA),
                "LIVE_SESSION_TIME", "nonfinite captured Draw clock is refused");
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA with
                { GenerationSnapshot = pendingA.GenerationSnapshot! with { ClockPolicy = "unknown" } }, Histories(7, warmup + 1), sequenceA),
                "LIVE_SESSION_HISTORY_SNAPSHOT", "unknown clock policy is refused");
            var badCold = pendingA with { GenerationSnapshot = pendingA.GenerationSnapshot! with
                { Cold = pendingA.GenerationSnapshot!.Cold with { Time = float.PositiveInfinity } } };
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(badCold, Histories(7, warmup + 1), sequenceA),
                "LIVE_SESSION_HISTORY_SNAPSHOT", "invalid cold clock snapshot is refused");
            var duplicate = Histories(7, warmup + 1); duplicate[0] = duplicate[1];
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA, duplicate, sequenceA),
                "LIVE_SESSION_HISTORY_SNAPSHOT", "duplicate History identity or resource is refused");
            var badSpace = Histories(7, warmup + 1); badSpace[0] = badSpace[0] with { Space = (ShaderSemantic)999 };
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA, badSpace, sequenceA),
                "LIVE_SESSION_HISTORY_SNAPSHOT", "unknown History space is refused");
            var negative = Histories(-1, warmup + 1);
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA, negative, sequenceA),
                "LIVE_SESSION_HISTORY_SNAPSHOT", "negative generation is refused");
            var twentyFive = Enumerable.Range(0, 25).Select(i => History("h" + i, 7, warmup + 1)).ToArray();
            Reject(() => LiveComparisonSession.AttachCaptureGenerations(pendingA, twentyFive, sequenceA),
                "LIVE_SESSION_HISTORY_CAPACITY", "snapshot beyond the independent 24 History limit is refused");
            Check(!session.ProcessRequest(new("invalid-cold", 1, "capture", "C", StartTime: 1, WarmupFrames: 0),
                2, camera, 1, "source", _ => resets++, null, () => Histories(16, 1))
                && session.LastReply?.Code == "LIVE_SESSION_HISTORY_SNAPSHOT" && !session.Busy,
                "a noncold reset inspection rejects the request without installing a replay");

            var legacyA = a with { Capture = a.Capture with { GenerationSnapshot = null } };
            var legacyB = b with { Capture = b.Capture with { GenerationSnapshot = null } };
            LiveComparisonSession.ValidatePair(legacyA, legacyB);
            var legacyJson = JsonSerializer.Serialize(legacyA, LiveSessionJson.Default.LiveSessionImage);
            using (var parsed = JsonDocument.Parse(legacyJson))
                Check(parsed.RootElement.GetProperty("capture").GetProperty("generationSnapshot").ValueKind == JsonValueKind.Null,
                    "legacy null snapshot is serialized explicitly rather than pretending to have observed counters");
            string oldJson = legacyJson.Replace(",\"generationSnapshot\":null", "", StringComparison.Ordinal);
            Check(JsonSerializer.Deserialize(oldJson, LiveSessionJson.Default.LiveSessionImage)!.Capture.GenerationSnapshot is null,
                "old receipt with the absent optional field remains readable as unobserved legacy scope");
            Check(session.ProcessRequest(new("gpu-only", 1, "capture", "GPU", StartTime: 1, WarmupFrames: 0),
                2, camera, 1, "source", _ => resets++, null, () => []),
                "empty History layout remains a bounded valid GPU-only capture scope");
            var gpuToken = session.CaptureForFrame(1, "source", camera)!; session.Submitted();
            var gpuFinal = LiveComparisonSession.AttachCaptureGenerations(gpuToken, [], 100);
            session.Complete(gpuFinal, 100, fixturePng);
            Check(!session.Images.Single(i => i.Capture.Label == "GPU").Capture.ModuleReset,
                "receipt distinguishes absent Module reset hook from an invoked custom reset");
            if (!session.ProcessRequest(new("generation-failed", 1, "capture", "Fail", StartTime: 1, WarmupFrames: 0),
                2, camera, 1, "source", _ => resets++, null, () => []))
                throw new InvalidOperationException("generation failure fixture capture was not accepted");
            var failedToken = session.CaptureForFrame(1, "source", camera)!; session.Submitted();
            long beforeFailure = session.CompletedCaptures;
            session.Complete(failedToken, 101, fixturePng, generationFailure: "LIVE_SESSION_HISTORY_GENERATION_CHANGED");
            bool releasedFailure = session.LastReply is { Status: "rejected", Code: "LIVE_SESSION_HISTORY_GENERATION_CHANGED" }
                && !session.Busy && !session.HasCameraOverride && session.CompletedCaptures == beforeFailure
                && !session.Images.Any(i => i.Capture.Label == "Fail");
            bool reusable = session.ProcessRequest(new("after-generation-failure", 1, "play"),
                2, camera, 1, "source", _ => resets++, null);
            Check(releasedFailure && reusable && !session.Busy && !session.Paused,
                "acknowledged generation failure rejects only the capture restores camera and releases the session for reuse");
            var maxSession = new LiveComparisonSession(Path.Combine(output, "maximum"));
            Check(maxSession.ProcessRequest(new("maximum", 1, "capture", "Max", WarmupFrames: 0), 2, camera, 1, "source",
                _ => { }, null, () => Enumerable.Range(0, 24).Select(i => History("h" + i, 1, 0)).ToArray()),
                "exactly 24 histories are accepted and copied at the independent bound");
            Save(output, "passed", checks, null);
            Console.WriteLine("session generation checks: " + checks.Count); return 0;
        }
        catch (Exception error)
        { Save(output, "failed", checks, error.ToString()); Console.Error.WriteLine(error); return 1; }
    }

    private static ColorHistoryState[] Histories(long generation, long frames)
        => [History("reflection", generation, frames, ShaderSemantic.LinearColor), History("foam", generation, frames)];
    private static ColorHistoryState History(string id, long generation, long frames, ShaderSemantic space = ShaderSemantic.None)
        => new(id, id + "-resource", id + "-source", space, Vector4.Zero, frames != 0, frames, generation,
            "fixture", 1234567, 7654321, 2, 1);
    private static void Save(string output, string status, List<string> checks, string? failure)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", status); writer.WriteNumber("count", checks.Count);
            writer.WriteString("scope", "New CPU request/generation/deep-copy checks with synthetic PNG pixels; no Cook, GPU, native UI or old-suite replay.");
            writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure);
            writer.WriteEndObject(); writer.Flush();
        }
        File.WriteAllBytes(Path.Combine(output, "checks.json"), stream.ToArray());
    }
}
