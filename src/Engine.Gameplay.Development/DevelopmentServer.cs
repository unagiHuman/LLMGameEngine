using System.Diagnostics;
using System.Text.Json;

namespace Engine.Gameplay.Development;

public sealed class DevCodeRejectedException(DevCodeResult result) : Exception(result.Code)
{
    public DevCodeResult Result { get; } = result;
}
public sealed record DevOperationObservation(int Ordinal, DevRequest Request, DevSnapshot BeforeSnapshot,
    DevReply Reply, DevSnapshot AfterSnapshot, string BeforeCanonicalState, string AfterCanonicalState)
{
    public DevTiming[] AssetCommitPhases { get; init; } = [];
}
public sealed record DevOperationIndex(int Ordinal, string File, string Sha256, string Action, string Status,
    string BeforeStateSha256, string AfterStateSha256, long Tick);
public sealed record DevAdvanceObservation(int SchemaVersion, int Ordinal, DevRequest Request,
    int ActualAdvancedTicks, long BeforeTick, long AfterTick, string Status, string? Code,
    string BeforeStateSha256, string AfterStateSha256, string BeforeGameStateSha256,
    string AfterGameStateSha256, int ProcessId, string BuildHash, string SourceRevision,
    string SourceScopeSha256, string ActiveCodeSha256, long CodeEpoch, long SimEpoch, long RenderEpoch,
    string RunMode, string GamePhase, DevFrameKey? FrameKey, DevTiming[] Timings);
public sealed record DevPreviewObservation(int SchemaVersion, int Ordinal, DevRequest Request,
    string Status, string? Code, string BeforeGameStateSha256, DevPreviewState View,
    DevPreviewKey? FrameKey, DevTiming[] Timings);

/// <summary>Actual JSONL Runner protocol. No renderer object or delegate crosses the full State graph.</summary>
public sealed partial class DevelopmentServer : IDisposable
{
    private readonly DevelopmentSession session;
    private readonly IDevCodeProvider code;
    private readonly IDevAssetProvider? assets;
    private readonly GameBuildIdentity build;
    private readonly DevSourceIdentity source;
    private readonly string runId, output;
    private readonly int generation, owner = Environment.CurrentManagedThreadId;
    private int sequence;
    private long frameSequence;
    private long previewFrameSequence;
    private DevFrameBundle? acceptedFrame;
    private DevPreviewFrame? acceptedPreviewFrame;
    private int previewObservationOrdinal;
    private readonly DevelopmentUtf8Writer metadataWriter = new();
    private DevelopmentLogJournal? previewLog;
    private bool disposed;
    private readonly List<DevOperationIndex> observations = [];
    public DevelopmentServer(DevelopmentSession session, IDevCodeProvider code, IDevAssetProvider? assets,
        GameBuildIdentity build, DevSourceIdentity source, string runId, int generation, string output,bool deferInitialDiagnostics=false)
    {
        this.deferInitialDiagnostics=deferInitialDiagnostics;
        if (!Guid.TryParseExact(runId, "D", out _) || generation is < 1 or > 10000 || build.ProcessId != Environment.ProcessId) throw new GameException("DEV_RUNNER_IDENTITY");
        this.session = session; this.code = code; this.assets = assets; this.build = build with { ApplicationFiles = [..build.ApplicationFiles] }; this.source = source with { GoalSourceFiles = [..source.GoalSourceFiles] };
        this.runId = runId; this.generation = generation; this.output = output;
        GameFormat.NewDirectory(output);
    }
    private void Owner() { ObjectDisposedException.ThrowIf(disposed,this); if (Environment.CurrentManagedThreadId != owner) throw new GameException("DEV_WRONG_EXECUTION_THREAD"); }
    private bool compactResponse;
    private DevCaptureContext Context(int requestSequence,DevDataResult[]? transactions=null,DevCodeResult? method=null,DevTiming[]? timings=null)
        => new(runId, generation, Environment.ProcessId, requestSequence, frameSequence + 1, build, source)
        {ReplyCompactWire=compactResponse,ReplyCapabilities=Capabilities,ReplyTransactions=transactions??[],ReplyCodeUpdate=method,ReplyTimings=timings??[]};
    private DevCapabilities Capabilities => new(true, code.MethodUpdateSupported, assets is not null, assets is not null, true,
        ["Single execution owner; fixed Gravity Gate goal ABI and gate Enabled Field4 subset.", "CPU-only mode does not certify GPU frames or visual asset reload.", "Other platforms, general physics, native method hot update are outside this Windows subset."], assets is null || assets is IDevPreviewProvider, assets is null || assets is IDevRawPreviewProvider, true,deferInitialDiagnostics?true:null,assets is IDevStagedAssetProvider?true:null,assets is IDevAutomaticAssetProvider { AutomaticAssetUpdatesEnabled: true }?true:null,assets is IDevGpuConnectionReplacementProvider?true:null,assets is IDevAsyncGpuPresentationProvider{GpuFrameCapacity:2}?2:null);
    public DevReply Ready()
    {
        Owner();compactResponse=Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_COMPACT_READY")=="1"; var snapshot = session.Snapshot();
        if (assets is not null&&!deferInitialDiagnostics) { acceptedFrame = Capture(Context(0), snapshot); frameSequence++; }
        return Reply(0, "ready", null, [], null, null, []);
    }
    private DevFrameBundle Capture(DevCaptureContext context, DevSnapshot snapshot)
    {
        var frame = assets!.Capture(context, snapshot); ValidateFrame(frame, context, snapshot); return CloneFrame(frame);
    }
    public DevReply Execute(DevRequest request)
    {
        FlushEvidence();
        Owner(); var before = session.Snapshot(); var clock = Stopwatch.StartNew();
        if (request.Action == "assetCommit") stagedCommitTimings.Clear();
        DevReply reply; DevCodeResult? codeResult = null; DevAssetResult? assetResult = null; DevDataResult[] results = [];
        bool uncertain = false;
        try
        {
            ValidateRequest(request);compactResponse=request.CompactReply==true;
            DevPreparedState prepared;
            if (request.Action == "method")
            {
                if (!code.MethodUpdateSupported) throw new GameException("DEV_METHOD_UNSUPPORTED_RUNTIME");
                if (request.MethodCandidate!.ExpectedCodeEpoch != before.State.CodeEpoch) throw new GameException("DEV_CODE_EPOCH");
                var identity = code.Prepare(request.MethodCandidate); prepared = session.PrepareGoal(identity, request.MethodCandidate.Reason);
                if (prepared.Snapshot.StateSha256 == before.StateSha256)
                {
                    uncertain = true; RefreshStrictFrame(request.Sequence, before); uncertain = false;
                    return Observe(request, before, Reply(request.Sequence, "ok", null, [], null, null, []));
                }
                uncertain = true; codeResult = code.Apply(request.MethodCandidate, Path.Combine(output, "method-" + request.Sequence.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)));
                if (!codeResult.Applied) { uncertain = false; throw new DevCodeRejectedException(codeResult); }
                if (code.Identity.ActiveCodeSha256 != identity.ActiveCodeSha256) throw new GameException("DEV_METHOD_RESULT_IDENTITY");
            }
            else if (request.Action == "assetCommit")
            {
                ValidateStagedAssetCommit(request, before);
                uncertain = true; var staged = CommitStagedAsset(request, before); assetResult = staged.Apply.Result;
                if (!assetResult.Applied) { uncertain = false; throw new GameException(assetResult.Code ?? "DEV_ASSET_REJECTED"); }
                uncertain = true; ValidateFrame(staged.Apply.Frame, Context(request.Sequence), staged.Prepared.Snapshot);
                acceptedFrame = CloneFrame(staged.Apply.Frame); frameSequence++; session.CommitPrepared(staged.Prepared);
                FinishAutomaticAsset(true, null);
                uncertain = false; clock.Stop();
                return Observe(request, before, Reply(request.Sequence, "ok", null, [], null, assetResult,
                    [new(request.Action, clock.Elapsed.TotalMilliseconds, "latest full-State capture and prepared native owner publication")]));
            }
            else if (request.Action == "asset")
            {
                if (assets is null) throw new GameException("DEV_ASSET_UNSUPPORTED_RUNTIME");
                uncertain = true; RefreshStrictFrame(request.Sequence, before); uncertain = false;
                var visual = assets.Prepare(request.AssetCandidate!, before); prepared = session.PrepareVisual(visual, before.State.RenderEpoch + 1);
                // Whole State and command history are validated before any irreversible native work.
                var candidate = prepared.Snapshot; var context = Context(request.Sequence);
                uncertain = true; var result = assets.Apply(context, before, candidate, request.AssetCandidate!);
                assetResult = result.Result;
                if (!result.Result.Applied) { uncertain = false; throw new GameException(result.Result.Code ?? "DEV_ASSET_REJECTED"); }
                ValidateFrame(result.Frame, context, candidate); acceptedFrame = CloneFrame(result.Frame); frameSequence++;
                session.CommitPrepared(prepared); uncertain = false; clock.Stop();
                return Observe(request, before, Reply(request.Sequence, "ok", null, [], null, assetResult, [new(request.Action, clock.Elapsed.TotalMilliseconds, "prepare, real frame, whole-State publication")]));
            }
            else prepared = request.Action == "advance" ? session.PrepareTicks(request.TickCount!.Value)
                : session.PrepareCommand(request.Action, request.Transaction, request.UndoTxId);
            var after = prepared.Snapshot;
            if (after.StateSha256 == before.StateSha256)
            {
                uncertain = true; RefreshStrictFrame(request.Sequence, after); uncertain = false;
                uncertain = false; clock.Stop(); reply = Reply(request.Sequence, "ok", null, [], codeResult, null, [new(request.Action, clock.Elapsed.TotalMilliseconds, "validated cached accepted State/frame", request.Action == "advance" ? prepared.AdvancedTicks : null)], request.Action == "advance" ? after : null);
            }
            else
            {
                // Successful queue/pause/data actions also capture the exact new full envelope.
                DevFrameBundle? frame = null;
                if (assets is not null)
                {
                    uncertain = true;
                    try{frame=Capture(Context(request.Sequence,prepared.Transactions,codeResult,
                        [new(request.Action,clock.Elapsed.TotalMilliseconds,"whole-State candidate and accepted frame publication",request.Action=="advance"?prepared.AdvancedTicks:null)]),after);}
                    catch(GameException error)when(error.Code=="DEV_PIPELINE_REPLY_BUDGET"&&codeResult is not{Applied:true})
                    {uncertain=false;throw;}
                }
                session.CommitPrepared(prepared); results = prepared.Transactions;
                if (frame is not null) { acceptedFrame = frame; frameSequence++; }
                uncertain = false; clock.Stop(); reply = Reply(request.Sequence, "ok", null, results, codeResult, null, [new(request.Action, clock.Elapsed.TotalMilliseconds, "whole-State candidate and accepted frame publication", request.Action == "advance" ? prepared.AdvancedTicks : null)], request.Action == "advance" ? after : null);
            }
        }
        catch (DevCodeRejectedException error) when (!uncertain)
        {
            uncertain = true; RefreshStrictFrame(request?.Sequence is >= 0 ? request.Sequence : sequence, before); uncertain = false;
            clock.Stop(); reply = Reply(request?.Sequence ?? sequence, "rejected", error.Result.Code ?? "DEV_METHOD_COMPILE", [], error.Result, null, [new("method", clock.Elapsed.TotalMilliseconds, "actual candidate compiler; no live method publication")]);
        }
        catch (GameException error) when (!uncertain)
        {
            if(error.Code=="DEV_GPU_PENDING_DRAIN_REQUIRED")
            {
                clock.Stop();return Observe(request,before,Reply(request.Sequence,"rejected",error.Code,[],null,null,
                    [new(request.Action,clock.Elapsed.TotalMilliseconds,"drain GPU tickets and exact shared Releases before this control")]) with{Frame=null});
            }
            uncertain = true; RefreshStrictFrame(request?.Sequence is >= 0 ? request.Sequence : sequence, before); uncertain = false;
            clock.Stop(); reply = Reply(request?.Sequence ?? sequence, "rejected", error.Code, [], codeResult, assetResult, [new(request?.Action ?? "invalid", clock.Elapsed.TotalMilliseconds, "old full State/frame retained", request?.Action == "advance" ? 0 : null)], request?.Action == "advance" ? before : null);
        }
        // An exception after actual method/native mutation is deliberately not reported as rollback.
        return Observe(request!, before, reply);
    }
    private void RefreshStrictFrame(int requestSequence, DevSnapshot snapshot)
    {
        if (assets is not null && acceptedFrame?.Key.FullStateSha256 != snapshot.StateSha256)
        { acceptedFrame = Capture(Context(requestSequence), snapshot); frameSequence++; }
    }
    public DevPreviewReply ExecutePreview(DevRequest request) => ExecutePreviewCore(request, true);
    private DevPreviewReply ExecutePreviewCore(DevRequest request, bool exportCopy)
    {
        Owner(); var before = session.PreviewState(); var clock = Stopwatch.StartNew();
        DevPreviewReply reply; bool uncertain = false;
        try
        {
            ValidateRequest(request); if (request.Action is not("previewAdvance" or "previewAdvanceBinary")) throw new GameException("DEV_IPC_ACTION");
            bool binary=request.Action=="previewAdvanceBinary";
            if(binary&&assets is not null&&assets is not IDevRawPreviewProvider)throw new GameException("DEV_PREVIEW_BINARY_UNSUPPORTED");
            if (assets is not null && assets is not IDevPreviewProvider) throw new GameException("DEV_PREVIEW_UNSUPPORTED_RUNTIME");
            var prepared = session.PreparePreviewTicks(request.TickCount!.Value); var view = prepared.View;
            DevPreviewFrame? frame = null;
            if (assets is IDevPreviewProvider preview)
            {
                var context = new DevPreviewCaptureContext(runId, generation, Environment.ProcessId, request.Sequence,
                    previewFrameSequence + 1, build.BuildHash, source.SourceScopeSha256);
                uncertain = true; frame = binary?((IDevRawPreviewProvider)preview).CaptureRawPreview(context, view, prepared.Scene):preview.CapturePreview(context, view, prepared.Scene);
                ValidatePreviewFrame(frame, context, view);
            }
            session.CommitPreview(prepared);
            if (frame is not null) { StoreAcceptedPreview(frame); previewFrameSequence++; }
            uncertain = false; clock.Stop(); reply = PreviewReply(request.Sequence, "ok", null, before.GameStateSha256, view,
                [new("previewAdvance", clock.Elapsed.TotalMilliseconds, "fixed ticks and color preview publication; no full snapshot claim", prepared.AdvancedTicks)], exportCopy);
        }
        catch (GameException error) when (!uncertain)
        {
            clock.Stop(); reply = PreviewReply(request?.Sequence ?? sequence, "rejected", error.Code, before.GameStateSha256,
                before, [new("previewAdvance", clock.Elapsed.TotalMilliseconds, "authoritative state retained", 0)], exportCopy);
        }
        // Native/capture failures after touching the renderer poison the runner rather than claiming rollback.
        int ordinal = ++previewObservationOrdinal;
        var row = new DevPreviewObservation(1, ordinal, request!, reply.Status, reply.Code, before.GameStateSha256,
            reply.View, reply.Frame?.Key, reply.Timings);
        previewLog ??= new(Path.Combine(output, "previews.ndjson"));
        metadataWriter.AppendJson(previewLog, row, DevelopmentJson.Default.DevPreviewObservation);
        if (reply.Status == "rejected") previewLog.Flush();
        return reply;
    }
    private DevPreviewReply PreviewReply(int requestSequence, string status, string? error, string beforeGameHash,
        DevPreviewState view, DevTiming[] timings, bool exportCopy)
    {
        var frame = acceptedPreviewFrame;
        if (frame is not null && frame.Key.PreviewStateSha256 != DevelopmentFormat.PreviewHash(view)) frame = null;
        return new(1, requestSequence, runId, generation, status, error, Environment.ProcessId, build.BuildHash,
            source.SourceRevision, source.SourceScopeSha256, beforeGameHash, view,
            frame is null ? null : exportCopy ? ClonePreview(frame) : frame, timings)
            {Memory=new(GC.GetTotalAllocatedBytes(false),GC.GetTotalMemory(false),GC.CollectionCount(0),GC.CollectionCount(1),GC.CollectionCount(2))};
    }
    private static DevPreviewFrame ClonePreview(DevPreviewFrame frame)=>frame with{Passes=[..frame.Passes],ColorRgbaBytes=frame.ColorRgbaBytes?.ToArray()};
    private void StoreAcceptedPreview(DevPreviewFrame frame)
    {
        byte[]? owned = null;
        if (frame.ColorRgbaBytes is { } incoming)
        {
            owned = acceptedPreviewFrame?.ColorRgbaBytes is { } previous && previous.Length == incoming.Length
                ? previous : new byte[incoming.Length];
            incoming.AsSpan().CopyTo(owned);
        }
        // This storage never crosses the public ExecutePreview boundary. Serve consumes it synchronously
        // and flushes before reading the next request, so later success may safely overwrite its bytes.
        acceptedPreviewFrame = frame with { Passes = [..frame.Passes], ColorRgbaBytes = owned };
    }
    private DevReply Observe(DevRequest request, DevSnapshot before, DevReply reply)
    {
        if (request.Action == "advance") return ObserveAdvance(request, before, reply);
        var after = session.Snapshot(); int ordinal = observations.Count + 1; string file = "operation-" + ordinal.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + ".json";
        var row = new DevOperationObservation(ordinal, request, before, reply, after, DevelopmentFormat.Canonical(before.State), DevelopmentFormat.Canonical(after.State))
            { AssetCommitPhases = request.Action == "assetCommit" ? stagedCommitTimings.ToArray() : [] };
        byte[] bytes = DevelopmentFormat.Utf8.GetBytes(JsonSerializer.Serialize(row, DevelopmentJson.Default.DevOperationObservation) + "\n"); File.WriteAllBytes(Path.Combine(output, file), bytes);
        observations.Add(new(ordinal, file, GameFormat.Hash(bytes), request.Action, reply.Status, before.StateSha256, after.StateSha256, after.State.Game.State.Tick));
        File.WriteAllText(Path.Combine(output, "operation-observations.json"), JsonSerializer.Serialize(observations.ToArray(), DevelopmentJson.Default.DevOperationIndexArray) + "\n", DevelopmentFormat.Utf8);
        DevelopmentFormat.WriteSnapshot(Path.Combine(output, "last-snapshot.json"), after); return reply;
    }
    private DevReply ObserveAdvance(DevRequest request, DevSnapshot before, DevReply reply)
    {
        // Playback has one complete reply/capture at the batch boundary. Keep only bounded identity
        // and timing evidence here; explicit snapshot/capture/reload operations retain their full audit.
        var after = reply.Snapshot; int ordinal = observations.Count + 1;
        string file = "advance-" + ordinal.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + ".json";
        var row = new DevAdvanceObservation(1, ordinal, request, reply.Timings.Single().ActualAdvancedTicks ?? 0,
            before.State.Game.State.Tick, after.State.Game.State.Tick, reply.Status, reply.Code,
            before.StateSha256, after.StateSha256, before.State.Game.StateSha256, after.State.Game.StateSha256,
            reply.ProcessId, reply.BuildIdentity.BuildHash, reply.SourceIdentity.SourceRevision,
            reply.SourceIdentity.SourceScopeSha256, after.State.Goal.ActiveCodeSha256, after.State.CodeEpoch,
            after.State.SimEpoch, after.State.RenderEpoch, after.State.RunMode, after.State.Game.State.Phase,
            reply.Frame?.Key, reply.Timings);
        byte[] bytes = DevelopmentFormat.Utf8.GetBytes(JsonSerializer.Serialize(row, DevelopmentJson.Default.DevAdvanceObservation) + "\n");
        File.WriteAllBytes(Path.Combine(output, file), bytes);
        observations.Add(new(ordinal, file, GameFormat.Hash(bytes), request.Action, reply.Status, before.StateSha256, after.StateSha256, after.State.Game.State.Tick));
        File.WriteAllText(Path.Combine(output, "operation-observations.json"), JsonSerializer.Serialize(observations.ToArray(), DevelopmentJson.Default.DevOperationIndexArray) + "\n", DevelopmentFormat.Utf8);
        return reply;
    }
    private DevReply Reply(int requestSequence, string status, string? error, DevDataResult[] transactions, DevCodeResult? method, DevAssetResult? asset, DevTiming[] timings, DevSnapshot? acceptedSnapshot = null)
    {
        var snapshot = acceptedSnapshot ?? session.Snapshot(); return new(1, requestSequence, runId, generation, status, error, Environment.ProcessId, build, source, Capabilities, snapshot, DevelopmentFormat.Canonical(snapshot.State), snapshot.StateSha256, transactions, method, asset, acceptedFrame is null ? null : CloneFrame(acceptedFrame), timings);
    }
    public void Serve(Stream input, Stream outputStream)
    {
        try
        {
            Owner(); var ready=Ready();Write(outputStream,Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_COMPACT_READY")=="1"?CompactReply(ready):ready);
            while (true)
            {
                byte[]? line = ReadLine(input); if (line is null) break;
                var request = DevelopmentFormat.Parse(line, DevelopmentJson.Default.DevRequest);
                if(request.Action is "assetPrepare" or "assetPoll" or "assetCancel" or "automaticAssetPoll")
                {metadataWriter.WriteJson(outputStream,ExecuteStagedAsset(request),DevelopmentJson.Default.DevStagedAssetReply,65536,"DEV_STAGED_ASSET_METADATA_BOUNDS");continue;}
                if(request.Action.StartsWith("gpu",StringComparison.Ordinal)){metadataWriter.WriteJson(outputStream,ExecuteGpu(request),DevelopmentJson.Default.DevGpuReply,65536,"DEV_GPU_METADATA_BOUNDS");continue;}
                if (request.Action is "previewAdvance" or "previewAdvanceBinary") { var preview=ExecutePreviewCore(request,false);if(request.Action=="previewAdvanceBinary")WriteBinaryPreview(outputStream,preview);else WritePreview(outputStream,preview);continue; }
                var reply = Execute(request); Write(outputStream, request.CompactReply==true?CompactReply(reply):reply);
                if (reply.Status != "rejected" && request.Action == "exit") break;
            }
        }
        finally { Dispose(); }
    }
    public void FlushEvidence() { Owner(); gpuLog?.Flush();previewLog?.Flush(); }
    public void Dispose()
    {
        if(disposed)return;Owner();
        try{gpuLog?.Dispose();gpuLog=null;previewLog?.Dispose();}
        finally{previewLog=null;disposed=true;}
    }
    private static byte[]? ReadLine(Stream input)
    {
        using var line = new MemoryStream();
        while (true) { int value = input.ReadByte(); if (value < 0) return line.Length == 0 ? null : throw new GameException("DEV_IPC_TRUNCATED"); if (value == 10) break; if (line.Length >= DevelopmentFormat.MaximumBytes) throw new GameException("DEV_IPC_BOUNDS"); line.WriteByte((byte)value); }
        return line.ToArray();
    }
    private void Write(Stream stream, DevReply reply)
    {
        metadataWriter.WriteJson(stream, reply, DevelopmentJson.Default.DevReply, DevelopmentFormat.MaximumBytes, "DEV_IPC_BOUNDS");
    }
    public static DevReply CompactReply(DevReply reply)=>reply with{CanonicalState="",Frame=reply.Frame is{} frame?frame with{CanonicalFullState=""}:null};
    public static DevReply ExpandCompactReply(DevReply reply)
    {
        if(reply.CanonicalState!=""||reply.Frame is{} compactFrame&&compactFrame.CanonicalFullState!="")throw new GameException("DEV_COMPACT_CANONICAL");
        string canonical=DevelopmentFormat.Canonical(reply.Snapshot.State);
        return reply with{CanonicalState=canonical,Frame=reply.Frame is{} frame?frame with{CanonicalFullState=canonical}:null};
    }
    private void WritePreview(Stream stream, DevPreviewReply reply)
    {
        if(reply.Frame?.ColorRgbaBytes is{} raw)reply=reply with{Frame=reply.Frame with{ColorRgbaBase64=Convert.ToBase64String(raw),ColorRgbaBytes=null}};
        metadataWriter.WriteJson(stream, reply, DevelopmentJson.Default.DevPreviewReply, DevelopmentFormat.MaximumBytes, "DEV_IPC_BOUNDS");
    }
    private void WriteBinaryPreview(Stream stream, DevPreviewReply reply) => metadataWriter.WriteBinaryPreview(stream, reply);
    private void ValidateRequest(DevRequest request)
    {
        if (request is null || request.SchemaVersion != 1 || request.Sequence != sequence + 1 || request.RunId != runId || request.RunnerGeneration != generation) throw new GameException("DEV_IPC_REQUEST");
        sequence++; // A valid envelope consumes its sequence even when semantic payload validation rejects it.
        if (request.Action is not ("snapshot" or "capture" or "pause" or "play" or "exit" or "queueData" or "undo" or "applyData" or "step" or "tick" or "advance" or "previewAdvance" or "previewAdvanceBinary" or "reset" or "method" or "asset" or "assetPrepare" or "automaticAssetPoll" or "assetPoll" or "assetCommit" or "assetCancel" or "gpuConnect" or "gpuReplacePrepare" or "gpuReplaceCommit" or "gpuReplaceRetire" or "gpuReplaceCancel" or "gpuImported" or "gpuFrame" or "gpuAdvance" or "gpuDisconnect" or "gpuPlay" or "gpuPause" or "gpuSubmit" or "gpuComplete" or "gpuRelease")) throw new GameException("DEV_IPC_ACTION");
        if ((request.Action == "queueData") != (request.Transaction is not null) || (request.Action == "undo") != (request.UndoTxId is not null) || (request.Action == "method") != (request.MethodCandidate is not null) || (request.Action is "asset" or "assetPrepare") != (request.AssetCandidate is not null)) throw new GameException("DEV_IPC_PAYLOAD");
        if (request.Action is "advance" or "previewAdvance" or "previewAdvanceBinary" or "gpuAdvance" or "gpuSubmit" && request.TickCount is not (>= 1 and <= DevelopmentSession.MaximumAdvanceTicks)) throw new GameException("DEV_ADVANCE_BOUNDS");
        if (request.Action is not ("advance" or "previewAdvance" or "previewAdvanceBinary" or "gpuAdvance" or "gpuSubmit") && request.TickCount is not null) throw new GameException("DEV_IPC_PAYLOAD");
        if(request.CompactReply is not null&&request.Action is("previewAdvance" or "previewAdvanceBinary"))throw new GameException("DEV_IPC_PAYLOAD");
        if((request.Action is "gpuConnect" or "gpuReplacePrepare")!=(request.GpuConnect is not null)||(request.Action is "gpuImported" or "gpuReplaceCommit" or "gpuReplaceCancel" or "assetPoll" or "assetCommit" or "assetCancel")!=(request.GpuToken is not null)||request.GpuReleaseJson is not null&&request.Action is not("gpuAdvance" or "gpuFrame" or "gpuDisconnect" or "gpuReplacePrepare" or "gpuSubmit" or "gpuComplete" or "gpuRelease")||request.GpuReleaseJson is{Length:>4096}||request.GpuToken is{Length:>64})throw new GameException("DEV_IPC_PAYLOAD");
        if((request.Action=="gpuComplete")!=(request.GpuFrameTicket is not null)||request.GpuFrameTicket is <=0
            ||request.GpuWaitForCompletion is not null&&request.Action!="gpuComplete")throw new GameException("DEV_IPC_PAYLOAD");
        if(OutstandingGpuFrames>0&&request.Action is not("gpuSubmit" or "gpuComplete" or "gpuRelease"))throw new GameException("DEV_GPU_PENDING_DRAIN_REQUIRED");
        if ((request.Action is "gpuReplaceCommit" or "gpuReplaceRetire") != (request.GpuRetiredConnectionId is not null) || request.GpuRetiredConnectionId is { } retired && !Guid.TryParseExact(retired,"D",out _)) throw new GameException("DEV_IPC_PAYLOAD");
        if (request.MethodCandidate is { } method && (!DevelopmentSession.Reason(method.Reason) || !GameFormat.IsHash(method.SourceSha256) || GameFormat.Hash(DevelopmentSession.Decode(method.SourceUtf8Base64, 65536)) != method.SourceSha256)) throw new GameException("DEV_METHOD_CANDIDATE");
        if (request.AssetCandidate is { } asset && (!DevelopmentSession.Reason(asset.Reason) || !Guid.TryParseExact(asset.TxId, "D", out _))) throw new GameException("DEV_ASSET_CANDIDATE");
    }
    public static DevFrameBundle CloneFrame(DevFrameBundle frame) => frame with{Objects=[..frame.Objects],Passes=[..frame.Passes]};
    public static void ValidatePreviewFrame(DevPreviewFrame frame, DevPreviewCaptureContext context, DevPreviewState view)
    {
        if (frame is null || frame.Key is null || frame.Width is < 1 or > 512 || frame.Height is < 1 or > 512 || frame.Passes is null) throw new GameException("DEV_PREVIEW_FRAME");
        var key = frame.Key;
        if (key.RunId != context.RunId || key.RunnerGeneration != context.RunnerGeneration || key.ProcessId != context.ProcessId || key.RequestSequence != context.RequestSequence || key.PreviewFrameSequence != context.PreviewFrameSequence || key.Tick != view.Game.Tick || key.PreviewStateSha256 != DevelopmentFormat.PreviewHash(view) || key.GameStateSha256 != view.GameStateSha256 || view.GameStateSha256 != GameFormat.Hash(GameFormat.Canonical(view.Game)) || key.BuildHash != context.BuildHash || key.SourceScopeSha256 != context.SourceScopeSha256 || key.ActiveCodeSha256 != view.ActiveCodeSha256 || key.CodeEpoch != view.CodeEpoch || key.SimEpoch != view.SimEpoch || key.RenderEpoch != view.RenderEpoch || key.VisualManifestSha256 != view.VisualManifestSha256) throw new GameException("DEV_PREVIEW_KEY");
        if(frame.ColorRgbaBytes is not null&&frame.ColorRgbaBase64!="")throw new GameException("DEV_PREVIEW_ENCODING");
        byte[] bytes = frame.ColorRgbaBytes??DevelopmentSession.Decode(frame.ColorRgbaBase64, 512 * 512 * 4);
        if (bytes.Length != checked(frame.Width * frame.Height * 4) || GameFormat.Hash(bytes) != key.ColorSha256) throw new GameException("DEV_PREVIEW_COLOR");
    }
    public static void ValidateFrame(DevFrameBundle frame, DevCaptureContext context, DevSnapshot snapshot)
    {
        if (frame is null || frame.Key is null || frame.Width is < 1 or > 512 || frame.Height is < 1 or > 512 || frame.CanonicalFullState != DevelopmentFormat.Canonical(snapshot.State) || frame.CanonicalGameState != GameFormat.Canonical(snapshot.State.Game.State)) throw new GameException("DEV_FRAME_STATE");
        var key = frame.Key;
        if (key.RunId != context.RunId || key.RunnerGeneration != context.RunnerGeneration || key.ProcessId != context.ProcessId || key.RequestSequence != context.RequestSequence || key.FrameSequence != context.FrameSequence || key.Tick != snapshot.State.Game.State.Tick || key.FullStateSha256 != snapshot.StateSha256 || key.GameStateSha256 != snapshot.State.Game.StateSha256 || key.BuildHash != context.Build.BuildHash || key.ActiveCodeSha256 != snapshot.State.Goal.ActiveCodeSha256 || key.CodeEpoch != snapshot.State.CodeEpoch || key.SimEpoch != snapshot.State.SimEpoch || key.RenderEpoch != snapshot.State.RenderEpoch || key.VisualManifestSha256 != snapshot.State.Visual.ManifestSha256) throw new GameException("DEV_FRAME_KEY");
        int expected = checked(frame.Width * frame.Height * 4);
        foreach (var plane in new[] { (frame.ColorRgbaBase64, key.ColorSha256), (frame.DepthFloat32LittleEndianBase64, key.DepthSha256), (frame.ObjectIdsUInt32LittleEndianBase64, key.ObjectIdsSha256) }) { byte[] bytes = DevelopmentSession.Decode(plane.Item1, 512 * 512 * 4); if (bytes.Length != expected || GameFormat.Hash(bytes) != plane.Item2) throw new GameException("DEV_FRAME_PLANE"); }
        if (frame.Objects is null || frame.Passes is null || frame.RendererObservationJson is null) throw new GameException("DEV_FRAME_OBSERVATIONS");
    }
}
