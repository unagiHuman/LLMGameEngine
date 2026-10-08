using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Samples.GravityGate;

public sealed record DevelopmentBufferAllocation(int Iterations, int MetadataBytes, long LegacyAllocatedBytes,
    long ReusedAllocatedBytes, int RetainedWriterBytes, string Scope);
public sealed record DevelopmentRequestAllocation(int Iterations, int RequestBytes, long LegacyAllocatedBytes,
    long ReusedAllocatedBytes, int RetainedWriterBytes, string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentBufferAllocation))]
[JsonSerializable(typeof(DevelopmentRequestAllocation))]
[JsonSerializable(typeof(string))]
internal partial class DevelopmentBufferJson : JsonSerializerContext;

/// <summary>Real protocol bytes and public ownership; synthetic color only, no Vulkan device.</summary>
internal static class DevelopmentBufferSuite
{
    internal static void Run(GravityGateModule module, string input, string shaders, string developmentShaders,
        DevSourceIdentity source, string output)
    {
        GameFormat.NewDirectory(output); var checks = new List<GameCheck>();
        void Check(string name, bool passed, string detail = "")
        { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_BUFFER_SUITE_" + name); }
        void Reject(string name, string expected, Action operation)
        {
            string? code = null; try { operation(); } catch (GameException error) { code = error.Code; }
            Check(name, code == expected, code ?? "No rejection");
        }
        using var provider = new DevelopmentNativeCodeProvider(Path.Combine(module.ContentRoot, "GravityGateGoalRule.cs"));
        using var presentation = new DevelopmentPresentation(module, shaders, developmentShaders,
            Path.Combine(output, "renderer-unused"), DevelopmentCompiledIdentity.ModuleSourceSha256);
        var tape = InputRouter.Read(input); var build = GameEvidence.Identity();
        const string runId = "65000000-0000-4000-8000-000000000099";
        DevelopmentSession Session()
        {
            var session = new DevelopmentSession(module, module.CreateScene(), tape, provider.Identity, presentation.InitialVisual);
            session.CommitPrepared(session.PrepareCommand("play")); return session;
        }
        var session = Session(); var synthetic = new SyntheticPreviewProvider(presentation.InitialVisual);
        string operations = Path.Combine(output, "public-operations");
        using var server = new DevelopmentServer(session, provider, synthetic, build, source, runId, 1, operations);
        var ready = server.Ready();
        DevRequest Request(int sequence, int count) => new(1, sequence, runId, 1, "previewAdvanceBinary", TickCount: count);
        var first = server.ExecutePreview(Request(1, 1)); var firstBytes = first.Frame!.ColorRgbaBytes!.ToArray();
        var canonical=JsonSerializer.Serialize(first.View!,DevelopmentJson.Default.DevPreviewState);
        Check("preview-identity-canonical",DevelopmentFormat.PreviewCanonical(first.View!)==canonical);
        Check("preview-identity-domain",DevelopmentFormat.PreviewBindingCanonical(first.View!)=="p6-preview-state-v1\n"+canonical);
        Check("preview-identity-exact-hash",DevelopmentFormat.PreviewHash(first.View!)==GameFormat.Hash("p6-preview-state-v1\n"+canonical));
        var changedView=first.View! with{Game=first.View!.Game with{Settings=first.View.Game.Settings with{Muted=!first.View.Game.Settings.Muted}}};
        Check("preview-identity-new-state",DevelopmentFormat.PreviewHash(changedView)!=DevelopmentFormat.PreviewHash(first.View!));
        _=DevelopmentFormat.PreviewHash(first.View!);
        long hashAllocationStart=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<128;i++){_=DevelopmentFormat.PreviewCanonical(first.View!);_=DevelopmentFormat.PreviewBindingCanonical(first.View!);_=DevelopmentFormat.PreviewHash(first.View!);}
        Check("preview-identity-reuse-allocation-zero",GC.GetAllocatedBytesForCurrentThread()==hashAllocationStart);
        var firstPass = first.Frame.Passes[0];
        synthetic.LastColor![0] ^= 255; synthetic.LastPasses![0] = firstPass with { PassId = "provider-mutation" };
        var rejected = server.ExecutePreview(Request(2, 0));
        Check("provider-storage-isolated", rejected.Frame!.ColorRgbaBytes!.AsSpan().SequenceEqual(firstBytes) && rejected.Frame.Passes[0] == firstPass);
        Check("rejected-retains-image-and-state", rejected.Status == "rejected" && rejected.Code == "DEV_ADVANCE_BOUNDS" && rejected.View == first.View && rejected.Frame.Key == first.Frame.Key);
        first.Frame.ColorRgbaBytes![0] ^= 127; first.Frame.Passes[0] = firstPass with { PassId = "public-mutation" };
        var next = server.ExecutePreview(Request(3, 1));
        Check("public-reply-arrays-independent", !ReferenceEquals(first.Frame.ColorRgbaBytes, rejected.Frame.ColorRgbaBytes) && !ReferenceEquals(next.Frame!.ColorRgbaBytes, rejected.Frame.ColorRgbaBytes) && !ReferenceEquals(first.Frame.Passes, rejected.Frame.Passes));
        Check("held-reply-stable-after-next-success", rejected.Frame.ColorRgbaBytes!.AsSpan().SequenceEqual(firstBytes) && rejected.Frame.Passes[0] == firstPass && next.Frame!.Key.Tick == first.Frame.Key.Tick + 1);
        server.FlushEvidence();
        var observationPath = Path.Combine(operations, "previews.ndjson");
        var observationBytes = DevelopmentFormat.Utf8.GetBytes(DevelopmentLogJournal.ReadLines(observationPath).Last() + "\n");
        var observation = DevelopmentFormat.Parse(observationBytes, DevelopmentJson.Default.DevPreviewObservation);
        Check("observation-exact-legacy-jsonlf", observationBytes.AsSpan().SequenceEqual(DevelopmentFormat.Utf8.GetBytes(JsonSerializer.Serialize(observation, DevelopmentJson.Default.DevPreviewObservation) + "\n")));
        Check("observation-mixed-records-in-one-file", observation.Ordinal == 3 && DevelopmentLogJournal.ReadLines(observationPath).Count() == 3 && Directory.GetFiles(operations, "preview-*.json").Length == 0);
        CheckJournal(output, Check);
        CheckRequests(output, Check);

        var writer = new DevelopmentUtf8Writer();
        string escapedEvidence = new('<', DevelopmentFormat.MaximumBytes / 6 + 1);
        string escapedPath = Path.Combine(output, "synthetic-escaped-observation.json");
        writer.WriteJsonFile(escapedPath, escapedEvidence, DevelopmentBufferJson.Default.String);
        Check("escaped-evidence-can-exceed-wire-budget", new FileInfo(escapedPath).Length == (long)escapedEvidence.Length * 6 + 3);
        Check("large-evidence-storage-not-retained", writer.RetainedCapacity <= DevelopmentUtf8Writer.MaximumRetainedBytes);
        var unicode = next with { SourceRevision = "日本語・🔎\\改行\n", Timings = [new("描画", 1.25, "引用\"と改行\n", 1)] };
        static byte[] Metadata(DevPreviewReply reply) => JsonSerializer.SerializeToUtf8Bytes(reply with { Frame = reply.Frame is { } frame ? frame with { ColorRgbaBase64 = "", ColorRgbaBytes = null } : null }, DevelopmentJson.Default.DevPreviewReply);
        static byte[] LegacyBinary(DevPreviewReply reply)
        {
            byte[] metadata = Metadata(reply);
            byte[] color = reply.Frame?.ColorRgbaBytes ?? (reply.Frame is { } frame ? Convert.FromBase64String(frame.ColorRgbaBase64) : []);
            byte[] all = new byte[DevelopmentPreviewWire.HeaderBytes + metadata.Length + color.Length];
            DevelopmentPreviewWire.Magic.CopyTo(all); BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(8), metadata.Length);
            BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(12), color.Length); metadata.CopyTo(all, DevelopmentPreviewWire.HeaderBytes);
            color.CopyTo(all, DevelopmentPreviewWire.HeaderBytes + metadata.Length); return all;
        }
        byte[] typedDefaultInput = DevelopmentFormat.Utf8.GetBytes("{\"schemaVersion\":1,\"sequence\":1,\"runId\":\"" + runId +
            "\",\"runnerGeneration\":1,\"action\":\"previewAdvanceBinary\",\"tickCount\":1,\"transaction\":{\"changes\":[{},{},{}]}}");
        var typedDefaults = DevelopmentFormat.Parse(typedDefaultInput, DevelopmentJson.Default.DevRequest);
        byte[] typedDefaultExpected = DevelopmentFormat.Utf8.GetBytes(JsonSerializer.Serialize(typedDefaults, DevelopmentJson.Default.DevRequest) + "\n");
        Check("typed-defaults-expand-beyond-input", typedDefaultExpected.Length - 1 > typedDefaultInput.Length);
        var fallbackWriter = new DevelopmentUtf8Writer(typedDefaultInput.Length);
        string fallbackPath = Path.Combine(output, "typed-default-observation.json");
        fallbackWriter.WriteJsonFile(fallbackPath, typedDefaults, DevelopmentJson.Default.DevRequest);
        Check("typed-default-fallback-exact-jsonlf", File.ReadAllBytes(fallbackPath).AsSpan().SequenceEqual(typedDefaultExpected));
        Check("fallback-staging-retention-bounded", fallbackWriter.RetainedCapacity <= DevelopmentUtf8Writer.MaximumRetainedBytes);
        string fallbackJournalPath = Path.Combine(output, "typed-default-observations.ndjson");
        using (var journal = new DevelopmentLogJournal(fallbackJournalPath))
        { fallbackWriter.AppendJson(journal, typedDefaults, DevelopmentJson.Default.DevRequest); }
        Check("journal-expanded-fallback-exact-jsonlf", File.ReadAllBytes(fallbackJournalPath).AsSpan().SequenceEqual(typedDefaultExpected));
        using (var stream = new MemoryStream())
        {
            fallbackWriter.WriteBinaryPreview(stream, unicode);
            Check("fallback-reset-and-wire-budget-independent", stream.ToArray().AsSpan().SequenceEqual(LegacyBinary(unicode)));
        }
        foreach (var (name, reply) in new[] {
            ("unicode-color", unicode), ("rejected-with-held-color", rejected), ("frame-null", unicode with { Frame = null }),
            ("base64-fallback", unicode with { Frame = unicode.Frame! with { ColorRgbaBase64 = Convert.ToBase64String(unicode.Frame!.ColorRgbaBytes!), ColorRgbaBytes = null } }) })
        {
            using var stream = new MemoryStream(); writer.WriteBinaryPreview(stream, reply);
            Check("binary-exact-" + name, stream.ToArray().AsSpan().SequenceEqual(LegacyBinary(reply)));
            Check("binary-flush-" + name, stream.Length == LegacyBinary(reply).Length);
        }
        using (var stream = new MemoryStream())
        {
            writer.WriteJson(stream, ready, DevelopmentJson.Default.DevReply, DevelopmentFormat.MaximumBytes, "DEV_IPC_BOUNDS");
            Check("full-jsonlf-exact", stream.ToArray().AsSpan().SequenceEqual([..JsonSerializer.SerializeToUtf8Bytes(ready, DevelopmentJson.Default.DevReply), (byte)10]));
        }
        using (var stream = new MemoryStream())
        {
            writer.WriteJson(stream, unicode, DevelopmentJson.Default.DevPreviewReply, DevelopmentFormat.MaximumBytes, "DEV_IPC_BOUNDS");
            Check("preview-jsonlf-exact", stream.ToArray().AsSpan().SequenceEqual([..JsonSerializer.SerializeToUtf8Bytes(unicode, DevelopmentJson.Default.DevPreviewReply), (byte)10]));
        }
        var blankCode = unicode with { Code = "" };
        int padding = DevelopmentPreviewWire.MaximumMetadataBytes - Metadata(blankCode).Length;
        var atLimit = blankCode with { Code = new string('x', padding) };
        using (var stream = new MemoryStream())
        {
            writer.WriteBinaryPreview(stream, atLimit);
            Check("exact-metadata-limit-accepted", BinaryPrimitives.ReadInt32LittleEndian(stream.ToArray().AsSpan(8)) == DevelopmentPreviewWire.MaximumMetadataBytes && stream.ToArray().AsSpan().SequenceEqual(LegacyBinary(atLimit)));
        }
        Check("oversize-reservations-not-retained", writer.RetainedCapacity <= DevelopmentUtf8Writer.MaximumRetainedBytes);
        using (var stream = new MemoryStream())
        {
            Reject("metadata-plus-one-rejected", "DEV_BINARY_BOUNDS", () => writer.WriteBinaryPreview(stream, atLimit with { Code = atLimit.Code + "x" }));
            Check("metadata-overflow-publishes-no-prefix", stream.Length == 0);
            writer.WriteBinaryPreview(stream, unicode);
            Check("metadata-reset-after-rejection", stream.ToArray().AsSpan().SequenceEqual(LegacyBinary(unicode)));
        }
        using (var stream = new MemoryStream())
        {
            Reject("color-overflow-rejected", "DEV_BINARY_BOUNDS", () => writer.WriteBinaryPreview(stream, unicode with { Frame = unicode.Frame! with { ColorRgbaBytes = new byte[DevelopmentPreviewWire.MaximumColorBytes + 1] } }));
            Check("color-overflow-publishes-no-prefix", stream.Length == 0);
        }
        using (var stream = new MemoryStream())
        {
            writer.WriteJson(stream, new string('x', 254), DevelopmentBufferJson.Default.String, 256, "DEV_IPC_BOUNDS");
            Check("json-exact-payload-limit-accepted", stream.Length == 257);
            stream.SetLength(0);
            Reject("json-plus-one-rejected", "DEV_IPC_BOUNDS", () => writer.WriteJson(stream, new string('x', 255), DevelopmentBufferJson.Default.String, 256, "DEV_IPC_BOUNDS"));
            Check("json-overflow-publishes-no-line", stream.Length == 0);
            writer.WriteJson(stream, "小", DevelopmentBufferJson.Default.String, 256, "DEV_IPC_BOUNDS");
            Check("json-reset-after-rejection", stream.ToArray().AsSpan().SequenceEqual([..JsonSerializer.SerializeToUtf8Bytes("小", DevelopmentBufferJson.Default.String), (byte)10]));
        }

        using var served = new DevelopmentServer(Session(), provider, new SyntheticPreviewProvider(presentation.InitialVisual), build, source,
            runId, 1, Path.Combine(output, "serve-operations"));
        using (var inputStream = new MemoryStream())
        using (var stream = new MemoryStream())
        {
            foreach (var request in new[] { Request(1, 1), Request(2, 0), Request(3, 1) })
            { inputStream.Write(JsonSerializer.SerializeToUtf8Bytes(request, DevelopmentJson.Default.DevRequest)); inputStream.WriteByte(10); }
            inputStream.Position = 0; served.Serve(inputStream, stream);
            byte[] all = stream.ToArray(); int offset = Array.IndexOf(all, (byte)10) + 1; var captures = new List<(DevPreviewReply Reply, byte[] Color)>();
            for (int i = 0; i < 3; i++)
            {
                Check("served-binary-magic-" + i, all.AsSpan(offset, 8).SequenceEqual(DevelopmentPreviewWire.Magic));
                int metadataLength = BinaryPrimitives.ReadInt32LittleEndian(all.AsSpan(offset + 8)); int colorLength = BinaryPrimitives.ReadInt32LittleEndian(all.AsSpan(offset + 12)); offset += DevelopmentPreviewWire.HeaderBytes;
                var reply = DevelopmentFormat.Parse(all.AsSpan(offset, metadataLength).ToArray(), DevelopmentJson.Default.DevPreviewReply); offset += metadataLength;
                byte[] color = all.AsSpan(offset, colorLength).ToArray(); offset += colorLength;
                captures.Add((reply, color));
                Check("served-color-hash-" + i, color.Length == 16 && GameFormat.Hash(color) == reply.Frame!.Key.ColorSha256);
            }
            Check("served-no-trailing-newline", offset == all.Length);
            Check("served-rejected-retains-private-image", captures[1].Reply.Status == "rejected" && captures[0].Color.AsSpan().SequenceEqual(captures[1].Color));
            Check("served-next-success-has-new-image", !captures[0].Color.AsSpan().SequenceEqual(captures[2].Color) && captures[2].Reply.View.Game.Tick == captures[0].Reply.View.Game.Tick + 1);
            Check("served-eof-flushes-all-observations", File.ReadLines(Path.Combine(output, "serve-operations", "previews.ndjson")).Count() == 3);
            bool disposedRejected=false;try{served.ExecutePreview(Request(4,1));}catch(ObjectDisposedException){disposedRejected=true;}
            Check("served-disposed-owner-cannot-reopen-log",disposedRejected);
        }

        const int iterations = 128;
        var sink = new CountingStream(); var allocationReply = unicode with { SourceRevision = new string('x', 8192) };
        for (int i = 0; i < 16; i++) { writer.WriteBinaryPreview(sink, allocationReply); _ = Metadata(allocationReply); }
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++) _ = Metadata(allocationReply);
        long legacyAllocated = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++) writer.WriteBinaryPreview(sink, allocationReply);
        long reusedAllocated = GC.GetAllocatedBytesForCurrentThread() - start;
        var allocation = new DevelopmentBufferAllocation(iterations, Metadata(allocationReply).Length, legacyAllocated, reusedAllocated, writer.RetainedCapacity,
            "Source-generated metadata only, same immutable reply and 16 warmup iterations, counting sink, no forced GC. Legacy measurement omits stream/header writes; reused measurement includes them. Synthetic 2x2 color; no GPU or whole-engine allocation claim.");
        GameEvidence.Write(Path.Combine(output, "metadata-allocation.json"), allocation, DevelopmentBufferJson.Default.DevelopmentBufferAllocation);
        Check("metadata-steady-allocation-lower", reusedAllocated < legacyAllocated, "Measurement is metadata staging only, not whole Runner or Console.");
        Check("normal-writer-retention-bounded", writer.RetainedCapacity <= DevelopmentUtf8Writer.MaximumRetainedBytes);
        GameEvidence.Write(Path.Combine(output, "report.json"), new DevelopmentSuiteReport("passed", Environment.ProcessId, build, source,
            checks.ToArray(), [operations], "Source-generated metadata byte equality, payload bounds/reset/retention, real Server protocol and public reply/provider isolation with synthetic color. No GPU."), DevelopmentSampleJson.Default.DevelopmentSuiteReport);
    }

    private static void CheckRequests(string output, Action<string, bool, string> check)
    {
        void Check(string name, bool passed) => check(name, passed, "Request JSON/LF, bounded private staging and borrowed asynchronous lifetime; no GPU.");
        var writer = new DevelopmentUtf8Writer();
        const string runId = "65000000-0000-4000-8000-000000000099";
        var preview = new DevRequest(1, 1, runId, 1, "previewAdvanceBinary", TickCount: 16);
        var strict = new DevRequest(1, 2, runId, 1, "data", new("transaction", 0, "日本語・🔎\n引用\"",
            [new("target", 4, "bool", true)]), CompactReply: true);
        var method = new DevRequest(1, 3, runId, 1, "method", MethodCandidate: new("AA==", "hash", 1, "変更理由"));
        string path = Path.Combine(output, "request-staging.ndjson");
        var slices = new List<DevelopmentLogSlice>(); var expectedRows = new List<byte[]>();
        using (var journal = new DevelopmentLogJournal(path))
        {
            foreach (var request in new[] { preview, strict, method })
            {
                byte[] expected = JsonSerializer.SerializeToUtf8Bytes(request, DevelopmentJson.Default.DevRequest);
                var line = writer.StageJsonLine(request, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE");
                try
                {
                    Check("request-exact-jsonlf-" + request.Sequence, line.Span.SequenceEqual([..expected, (byte)10]));
                    slices.Add(journal.Append(line.Span[..^1])); expectedRows.Add(expected);
                    string file = Path.Combine(output, "staged-request-" + request.Sequence + ".json");
                    File.WriteAllBytes(file, line.Span);
                    Check("request-strict-file-exact-" + request.Sequence, File.ReadAllBytes(file).AsSpan().SequenceEqual(line.Span));
                }
                finally { writer.ReleaseStagedJson(); }
            }
            journal.Flush();
            Check("request-journal-owned-through-reuse", Enumerable.Range(0, slices.Count).All(i =>
                DevelopmentLogJournal.ReadRecord(path, slices[i].Offset, slices[i].Length).AsSpan().SequenceEqual(expectedRows[i])));
        }
        var held = writer.StageJsonLine(strict, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE");
        using (var delayed = new DeferredRequestStream())
        {
            var pending = delayed.WriteAsync(held).AsTask();
            bool busy = false;
            try { writer.StageJsonLine(preview, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE"); }
            catch (GameException error) { busy = error.Code == "DEV_WRITER_BUSY"; }
            Check("request-stage-kept-while-write-pending", busy && !pending.IsCompleted);
            using var untouched = new MemoryStream(); busy = false;
            try { writer.WriteJson(untouched, preview, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE"); }
            catch (GameException error) { busy = error.Code == "DEV_WRITER_BUSY"; }
            Check("request-held-stage-blocks-other-writer-path", busy && untouched.Length == 0);
            try
            {
                delayed.Complete(); pending.GetAwaiter().GetResult();
                Check("request-delayed-consumer-exact", delayed.ToArray().AsSpan().SequenceEqual(held.Span));
            }
            finally { writer.ReleaseStagedJson(); }
        }
        var blank = preview with { UndoTxId = "" };
        int padding = DevelopmentFormat.MaximumBytes - 1 - JsonSerializer.SerializeToUtf8Bytes(blank, DevelopmentJson.Default.DevRequest).Length;
        var atLimit = blank with { UndoTxId = new string('x', padding) };
        var limitLine = writer.StageJsonLine(atLimit, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE");
        try { Check("request-existing-exclusive-payload-limit", limitLine.Length == DevelopmentFormat.MaximumBytes && limitLine.Span[^1] == 10); }
        finally { writer.ReleaseStagedJson(); }
        Check("request-large-staging-not-retained", writer.RetainedCapacity <= DevelopmentUtf8Writer.MaximumRetainedBytes);
        bool rejected = false;
        try { writer.StageJsonLine(atLimit with { UndoTxId = atLimit.UndoTxId + "x" }, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE"); }
        catch (GameException error) { rejected = error.Code == "DEV_CONSOLE_REQUEST_SIZE"; }
        Check("request-limit-plus-one-rejected", rejected);
        var afterFailure = writer.StageJsonLine(preview, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE");
        try { Check("request-stage-recovers-after-size-failure", afterFailure.Span.SequenceEqual([..JsonSerializer.SerializeToUtf8Bytes(preview, DevelopmentJson.Default.DevRequest), (byte)10])); }
        finally { writer.ReleaseStagedJson(); }
        using (var failed = new FailingStream())
        {
            var line = writer.StageJsonLine(preview, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE");
            bool failedWrite = false;
            try { failed.Write(line.Span); } catch (IOException) { failedWrite = true; }
            finally { writer.ReleaseStagedJson(); }
            Check("request-send-failure-releases-stage", failedWrite);
        }
        const int iterations = 128;
        var sink = new CountingStream();
        void Reused()
        {
            var line = writer.StageJsonLine(preview, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE");
            try { sink.Write(line.Span); } finally { writer.ReleaseStagedJson(); }
        }
        for (int i = 0; i < 16; i++) { _ = JsonSerializer.SerializeToUtf8Bytes(preview, DevelopmentJson.Default.DevRequest); Reused(); }
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++) _ = JsonSerializer.SerializeToUtf8Bytes(preview, DevelopmentJson.Default.DevRequest);
        long legacy = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++) Reused();
        long reused = GC.GetAllocatedBytesForCurrentThread() - start;
        var allocation = new DevelopmentRequestAllocation(iterations, JsonSerializer.SerializeToUtf8Bytes(preview, DevelopmentJson.Default.DevRequest).Length,
            legacy, reused, writer.RetainedCapacity, "Same immutable preview request; 16 warmup and 128 measured encodings. Reused includes JSON+LF and counting sink. Excludes DTO construction, asynchronous IPC, log I/O and full engine allocation; no forced GC.");
        GameEvidence.Write(Path.Combine(output, "request-allocation.json"), allocation, DevelopmentBufferJson.Default.DevelopmentRequestAllocation);
        Check("request-steady-staging-allocation-lower", reused < legacy);
        Check("request-normal-staging-retention-bounded", writer.RetainedCapacity <= DevelopmentUtf8Writer.MaximumRetainedBytes);
    }

    private static void CheckJournal(string output, Action<string, bool, string> check)
    {
        void Check(string name, bool passed) => check(name, passed, "Bounded synchronous log staging; no GPU or IPC buffering.");
        byte[] original = DevelopmentFormat.Utf8.GetBytes("{\"message\":\"日本語・\\n\",\"ordinal\":1}");
        byte[] borrowed = original.ToArray(); string path = Path.Combine(output, "log-slices.ndjson");
        DevelopmentLogSlice first, second;
        using (var journal = new DevelopmentLogJournal(path))
        {
            first = journal.Append(borrowed); borrowed[0] = 0;
            second = journal.Append(original);
            Check("journal-copies-borrowed-bytes", journal.BufferedBytes == (original.Length + 1) * 2 && new FileInfo(path).Length == 0);
            journal.Flush();
            Check("journal-exact-first-slice", DevelopmentLogJournal.ReadRecord(path, first.Offset, first.Length).AsSpan().SequenceEqual(original));
            Check("journal-exact-second-slice", second.Offset == first.Length + 1 && DevelopmentLogJournal.ReadRecord(path, second.Offset, second.Length).AsSpan().SequenceEqual(original));
            Check("journal-one-flush-for-two-records", journal.Records == 2 && journal.Flushes == 1 && journal.BufferedBytes == 0);
        }
        bool invalid = false; try { DevelopmentLogJournal.ReadRecord(path, 1, first.Length); } catch (GameException error) { invalid = error.Code == "DEV_LOG_LOCATOR"; }
        Check("journal-nonboundary-locator-rejected", invalid);
        File.WriteAllBytes(Path.Combine(output, "torn-log.ndjson"), original);
        invalid = false; try { DevelopmentLogJournal.ReadRecord(Path.Combine(output, "torn-log.ndjson"), 0, original.Length); } catch (GameException error) { invalid = error.Code == "DEV_LOG_INCOMPLETE_RECORD"; }
        Check("journal-torn-tail-is-not-complete", invalid);
        invalid=false;try{_ = DevelopmentLogJournal.ReadLines(Path.Combine(output,"torn-log.ndjson")).ToArray();}catch(GameException error){invalid=error.Code=="DEV_LOG_INCOMPLETE_RECORD";}
        Check("journal-line-reader-rejects-torn-tail",invalid);
        using var sink = new CountingStream(); long time = 0;
        using (var journal = new DevelopmentLogJournal(sink, timestamp: () => time))
        {
            for (int i = 0; i < 256; i++) journal.Append(original);
            Check("journal-size-bounded-and-batched", journal.BufferedBytes <= DevelopmentLogJournal.MaximumBufferBytes && sink.Writes == 0);
            time = System.Diagnostics.Stopwatch.Frequency / 4; journal.Append(original);
            Check("journal-active-time-flush", sink.Writes == 1 && journal.BufferedBytes == 0);
            journal.Append(new byte[DevelopmentLogJournal.MaximumBufferBytes]);
            Check("journal-large-record-streamed-immediately", journal.BufferedBytes == 0 && journal.Records == 258);
            for (int i = 0; i < 4096; i++) journal.Append(original);
            Check("journal-size-flushes-with-fixed-storage", sink.Writes > 2 && journal.BufferedBytes <= DevelopmentLogJournal.MaximumBufferBytes);
        }
        string disposePath = Path.Combine(output, "disposed-log.ndjson");
        using (var journal = new DevelopmentLogJournal(disposePath)) journal.Append(original);
        Check("journal-dispose-flushes-final-record", File.ReadAllBytes(disposePath).AsSpan().SequenceEqual([..original, (byte)10]));
        using var failing = new FailingStream(); using var failureJournal = new DevelopmentLogJournal(failing);
        failureJournal.Append(original); invalid = false;
        try { failureJournal.Flush(); } catch (IOException) { invalid = true; }
        Check("journal-flush-failure-is-visible", invalid && failureJournal.BufferedBytes == original.Length + 1);
        invalid = false; try { failureJournal.Append(original); } catch (GameException error) { invalid = error.Code == "DEV_LOG_WRITE_FAILED"; }
        Check("journal-failed-sink-never-retries-ambiguous-bytes", invalid);
    }

    private class CountingStream : Stream
    {
        internal int Writes { get; private set; }
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => 0; public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) { }
        public override void Write(ReadOnlySpan<byte> buffer) { Writes++; }
        public override void WriteByte(byte value) { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class FailingStream : CountingStream
    {
        internal bool Fail { get; set; } = true;
        public override void Write(ReadOnlySpan<byte> buffer) { if (Fail) throw new IOException("Synthetic log sink failure"); base.Write(buffer); }
    }

    private sealed class DeferredRequestStream : MemoryStream
    {
        private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void Complete() => gate.SetResult();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        { await gate.Task.WaitAsync(cancellationToken); base.Write(buffer.Span); }
    }

    private sealed class SyntheticPreviewProvider(DevVisualContract visual) : IDevAssetProvider, IDevRawPreviewProvider
    {
        internal byte[]? LastColor { get; private set; }
        internal DevFramePass[]? LastPasses { get; private set; }
        public DevVisualContract InitialVisual => visual;
        private static byte[] Color(long tick) => [(byte)tick, 10, 3, 255, 7, 9, 11, 255, 13, 15, 17, 255, 19, 21, 23, 255];
        public DevPreviewFrame CaptureRawPreview(DevPreviewCaptureContext context, DevPreviewState view, GameScene scene)
        {
            LastColor = Color(view.Game.Tick); LastPasses = [new("合成色", 0, null, "CPU fixture")];
            return new(new(context.RunId, context.RunnerGeneration, context.ProcessId, context.RequestSequence,
                context.PreviewFrameSequence, view.Game.Tick, DevelopmentFormat.PreviewHash(view), view.GameStateSha256,
                context.BuildHash, context.SourceScopeSha256, view.ActiveCodeSha256, view.CodeEpoch, view.SimEpoch,
                view.RenderEpoch, view.VisualManifestSha256, GameFormat.Hash(LastColor)), 2, 2, "", LastPasses) { ColorRgbaBytes = LastColor };
        }
        public DevPreviewFrame CapturePreview(DevPreviewCaptureContext context, DevPreviewState view, GameScene scene)
        {
            var frame = CaptureRawPreview(context, view, scene);
            return frame with { ColorRgbaBase64 = Convert.ToBase64String(frame.ColorRgbaBytes!), ColorRgbaBytes = null };
        }
        public DevFrameBundle Capture(DevCaptureContext context, DevSnapshot snapshot)
        {
            var state = snapshot.State; byte[] bytes = Color(state.Game.State.Tick); string hash = GameFormat.Hash(bytes); string encoded = Convert.ToBase64String(bytes);
            return new(new(context.RunId, context.RunnerGeneration, context.ProcessId, context.RequestSequence, context.FrameSequence,
                state.Game.State.Tick, snapshot.StateSha256, state.Game.StateSha256, context.Build.BuildHash, state.Goal.ActiveCodeSha256,
                state.CodeEpoch, state.SimEpoch, state.RenderEpoch, state.Visual.ManifestSha256, hash, hash, hash), 2, 2,
                DevelopmentFormat.Canonical(state), GameFormat.Canonical(state.Game.State), encoded, encoded, encoded, [], [], "{\"scope\":\"CPU synthetic\"}");
        }
        public DevVisualContract Prepare(DevAssetCandidate candidate, DevSnapshot before) => throw new NotSupportedException();
        public DevAssetApply Apply(DevCaptureContext context, DevSnapshot before, DevSnapshot prepared, DevAssetCandidate candidate) => throw new NotSupportedException();
    }
}
