using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed record DevelopmentConfiguration(string Root, string Dotnet, string Project, string Runtime,
    string Input, string Shaders, string DevelopmentShaders, string Output, string SourceRevision, bool Cpu)
{internal bool ReuseGpuConnection{get;init;}=true; internal bool GpuDisplay{get;init;} internal int GpuPresentContexts{get;init;} internal string? AutomaticGi{get;init;} internal string? Atmosphere{get;init;} internal string? Water{get;init;} internal string? PipelineReloadPath{get;init;} internal string? BuiltRunner{get;init;}};
internal sealed record DevelopmentExchange(int Sequence, string Action, long Started, long Completed, long Frequency,
    string RequestFile, string ReplyFile, string Status, string BeforeStateSha256, string AfterStateSha256);
internal sealed record DevelopmentPreviewExchange(int Sequence, long Started, long Completed, long Frequency,
    string RequestFile, string ReplyFile, string Status, string BeforeGameStateSha256, string AfterGameStateSha256,
    int AdvancedTicks, int ReplyBytes, string Scope, long RequestOffset = 0, int RequestBytes = 0,
    long ReplyOffset = 0, int ReplyMetadataBytes = 0);
internal sealed record DevelopmentLaunch(int ProcessId,string RunId,int RunnerGeneration,string Launcher,string LauncherSha256,string Runner,string BuildHash,string SourceScopeSha256,string GoalCompiledSourceSha256,string? SnapshotPath,string RestoreMode);
internal sealed record DevelopmentProcessObservation(int ProcessId,long Started,long Completed,long Frequency,bool Exited,int? ExitCode,string? StateSha256,string Operation);

/// <summary>The child owns Simulation and GPU. Only a complete validated reply becomes the accepted pair.</summary>
internal sealed partial class DevelopmentClient : IDisposable
{
    private readonly Process child;
    private readonly int processId;
    private readonly Task<string> stderr;
    private readonly Stream replies;
    private readonly DevelopmentReplyReader reader;
    private readonly bool legacyPreview=Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT")=="legacy";
    private readonly string output, launcher, launcherHash, buildHash, sourceHash;
    private readonly BuildFile[] files;
    private readonly bool cpu;
    private readonly string expectedRuntime, expectedRevision, expectedGoalHash;
    private int sequence, inFlight;
    private readonly long launchStarted;
    private bool disconnected, disposed;
    private DevelopmentLogJournal? previewRequests, previewReplies;
    private readonly DevelopmentUtf8Writer requestWriter = new();
    internal string RunId { get; }
    internal int Generation { get; }
    internal int ProcessId => processId;
    internal bool Exited => disposed||child.HasExited;
    internal DevReply Accepted { get; private set; } = null!;
    private readonly DevelopmentPreviewStore previewStore=new();
    internal DevPreviewReply? Preview => previewStore.Export;
    internal DevPreviewReply? PreviewMetadata => previewStore.Metadata;
    internal void CopyPreviewColorTo(DevPreviewReply expected,Span<byte> destination)=>previewStore.CopyColorTo(expected,destination);
    internal List<DevelopmentPreviewExchange> PreviewExchanges { get; } = [];
    internal DevPreviewState CurrentView => GpuReply?.View ?? PreviewMetadata?.View ?? ViewOf(Accepted);
    internal List<DevelopmentExchange> Exchanges { get; } = [];
    internal string RunnerOutput { get; }
    private DevelopmentClient(DevelopmentConfiguration config, string runner, string scopeHash, string goalHash, int generation,
        string runId, string output, string? snapshot, string restoreMode, string? transportControl)
    {
        this.output = output; cpu = config.Cpu;gpuDisplay=config.GpuDisplay; sourceHash = scopeHash; RunId = runId; Generation = generation;
        if(Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT") is{} transport&&transport is not("legacy" or "binary"))throw new GameException("DEV_PREVIEW_TRANSPORT_MODE");
        expectedRuntime=config.Runtime;expectedRevision=config.SourceRevision;expectedGoalHash=goalHash;
        GameFormat.NewDirectory(output); RunnerOutput = Path.Combine(output, "runner");
        bool core = config.Runtime == "CoreCLR";
        launcher = core ? config.Dotnet : runner; launcherHash = GameFormat.Hash(File.ReadAllBytes(launcher));
        files = Directory.EnumerateFiles(Path.GetDirectoryName(runner)!).Where(p => new[] {".exe", ".dll", ".json"}.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).Select(p => new BuildFile(Path.GetFileName(p), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        buildHash = GameFormat.Hash(string.Join("\n", files.Select(f => f.Path + "=" + f.Sha256)));
        var start = new ProcessStartInfo(launcher) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (core) start.ArgumentList.Add(runner);
        foreach (string value in new[] {"--serve-development", "--run-id", RunId, "--generation", generation.ToString(System.Globalization.CultureInfo.InvariantCulture), "--input", config.Input,
            "--output", RunnerOutput, "--source-revision", config.SourceRevision, "--source-scope-sha", scopeHash, "--shaders", config.Shaders, "--development-shaders", config.DevelopmentShaders}) start.ArgumentList.Add(value);
        if (cpu) start.ArgumentList.Add("--cpu");if(gpuDisplay)start.ArgumentList.Add("--gpu-display");
        if (config.AutomaticGi is { } gi) { start.ArgumentList.Add("--automatic-gi"); start.ArgumentList.Add(gi); }
        if (config.Atmosphere is { } atmosphere) { start.ArgumentList.Add("--atmosphere"); start.ArgumentList.Add(atmosphere); }
        if (config.Water is { } water) { start.ArgumentList.Add("--water"); start.ArgumentList.Add(water); }
        if (snapshot is not null) foreach (string value in new[] {"--snapshot", snapshot, "--restore-mode", restoreMode}) start.ArgumentList.Add(value);
        if(transportControl is not null){start.ArgumentList.Add("--development-transport-control");start.ArgumentList.Add(transportControl);}
        start.Environment["DOTNET_MODIFIABLE_ASSEMBLIES"] = "debug";
        start.Environment["ENGINE_DEVELOPMENT_COMPACT_READY"]="1";
        launchStarted=Stopwatch.GetTimestamp();child = Process.Start(start) ?? throw new GameException("DEV_CONSOLE_START"); processId=child.Id;stderr = child.StandardError.ReadToEndAsync(); replies = child.StandardOutput.BaseStream;reader=new(replies);
        File.WriteAllText(Path.Combine(output,"launch.json"),JsonSerializer.Serialize(new DevelopmentLaunch(child.Id,runId,generation,launcher,launcherHash,runner,buildHash,scopeHash,goalHash,snapshot,restoreMode),DevelopmentConsoleJson.Default.DevelopmentLaunch)+"\n",DevelopmentFormat.Utf8);
    }
    internal static async Task<DevelopmentClient> Start(DevelopmentConfiguration config, string runner, string scopeHash, string goalHash,
        int generation, string runId, string output, string? snapshot = null, string restoreMode = "exact")
        => await StartControl(config,runner,scopeHash,goalHash,generation,runId,output,snapshot,restoreMode,null);
    internal static async Task<DevelopmentClient> StartControl(DevelopmentConfiguration config,string runner,string scopeHash,string goalHash,int generation,string runId,string output,string? snapshot,string restoreMode,string? control)
    {
        var client = new DevelopmentClient(config, runner, scopeHash, goalHash, generation, runId, output, snapshot, restoreMode,control);
        try { client.Accepted = await client.Read(0, true);client.ObserveProcess("ready-observation.json",client.launchStarted,"ready"); return client; } catch(Exception error) { File.WriteAllText(Path.Combine(output,"startup-failure.log"),error.ToString(),DevelopmentFormat.Utf8);client.Dispose(); throw; }
    }
    internal async Task<DevReply> Request(string action, DevDataTransaction? transaction = null, string? undo = null,
        DevMethodCandidate? method = null, DevAssetCandidate? asset = null, int? ticks = null, string? token = null)
    {
        if (disconnected || child.HasExited) throw new GameException("DEV_CONSOLE_DISCONNECTED");
        if(PendingGpuFrames!=0)throw new GameException("DEV_GPU_PENDING_DRAIN_REQUIRED");
        if(AsyncGpuFrames)await FlushGpuReleases();
        if(OutstandingGpuFrames!=0)throw new GameException("DEV_GPU_PENDING_DRAIN_REQUIRED");
        if (Interlocked.CompareExchange(ref inFlight, 1, 0) != 0) throw new GameException("DEV_CONSOLE_BUSY");
        try
        {
            // A preview is a display receipt, not a complete checkpoint. Refresh before strict operations.
            if ((PreviewMetadata is not null||GpuReply is not null) && action is not ("snapshot" or "assetCommit")) await RequestFull("snapshot");
            return await RequestFull(action, transaction, undo, method, asset, ticks, token);
        }
        catch { disconnected = true; Kill(); throw; }
        finally { Volatile.Write(ref inFlight, 0); }
    }
    internal Task<DevReply> Synchronize() => Request("snapshot");
    internal static DevPreviewState ViewOf(DevReply reply)
    {
        var s=reply.Snapshot.State;
        return new(s.Game.State,s.Game.StateSha256,s.RunMode,s.DataRevision,s.CodeEpoch,s.SimEpoch,s.RenderEpoch,
            s.BranchId,s.Goal.ActiveCodeSha256,s.Goal.GoalThresholdRaw,s.Visual.ManifestSha256);
    }
    private async Task<(int Sequence,string File,long Started,DevelopmentLogSlice Slice)> WriteRequest(string action,string prefix,
        DevDataTransaction? transaction=null,string? undo=null,DevMethodCandidate? method=null,DevAssetCandidate? asset=null,int? ticks=null,string? token=null)
    {
        int next=checked(++sequence);var request=new DevRequest(1,next,RunId,Generation,action,transaction,undo,method,asset,ticks,prefix=="request-"&&Accepted.Capabilities.CompactFullReply==true?true:null,GpuToken:token);
        var line=requestWriter.StageJsonLine(request,DevelopmentJson.Default.DevRequest,DevelopmentFormat.MaximumBytes-1,"DEV_CONSOLE_REQUEST_SIZE");
        try
        {
            string file; DevelopmentLogSlice slice;
            if(prefix=="preview-request-")
            {
                file="preview-requests.ndjson";previewRequests??=new(Path.Combine(output,file));slice=previewRequests.Append(line.Span[..^1]);
            }
            else
            {
                FlushPreviewLogs();file=prefix+next.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)+".json";
                File.WriteAllBytes(Path.Combine(output,file),line.Span);slice=new(0,line.Length-1);
            }
            long started=Stopwatch.GetTimestamp();
            await child.StandardInput.BaseStream.WriteAsync(line);await child.StandardInput.BaseStream.FlushAsync();
            return(next,file,started,slice);
        }
        finally { requestWriter.ReleaseStagedJson(); }
    }
    private async Task<DevReply> RequestFull(string action,DevDataTransaction? transaction=null,string? undo=null,
        DevMethodCandidate? method=null,DevAssetCandidate? asset=null,int? ticks=null,string? token=null)
    {
        var previousPreview=PreviewMetadata;string before=Accepted.StateSha256;
        var request=await WriteRequest(action,"request-",transaction,undo,method,asset,ticks,token);
        var reply=await Read(request.Sequence,false,Accepted.Capabilities.CompactFullReply==true);long completed=Stopwatch.GetTimestamp();
        if(previousPreview is not null&&action=="snapshot"&&reply.Status=="ok")
        {
            if(ViewOf(reply)!=previousPreview.View||previousPreview.Frame is{} frame&&reply.Frame?.Key.ColorSha256!=frame.Key.ColorSha256)
                throw new GameException("DEV_CONSOLE_PREVIEW_CHECKPOINT");
        }
        Exchanges.Add(new(request.Sequence,action,request.Started,completed,Stopwatch.Frequency,request.File,
            "reply-"+request.Sequence.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)+".json",reply.Status,before,reply.StateSha256));
        File.WriteAllText(Path.Combine(output,"exchanges.json"),JsonSerializer.Serialize(Exchanges.ToArray(),DevelopmentConsoleJson.Default.DevelopmentExchangeArray)+"\n",DevelopmentFormat.Utf8);
        if(GpuReply is{} gpu&&action=="snapshot"&&reply.Status=="ok"&&ViewOf(reply)!=gpu.View)throw new GameException("DEV_GPU_CHECKPOINT_STATE");
        Accepted=reply;GpuReply=null;scheduledGpuView=null;gpuReceipts?.Flush();previewStore.Clear();FlushPreviewExchanges();return reply;
    }
    internal async Task AdvancePlayback(int ticks)
    {
        if(gpuDisplay){if(AsyncGpuFrames){await SubmitGpuFrame(ticks);await CompleteGpuFrame(true);}else await GpuCommand("gpuAdvance",ticks);return;}
        if(Accepted.Capabilities.LightweightPreview!=true)
        {var full=await Request("advance",ticks:ticks);if(full.Status!="ok")throw new GameException(full.Code??"DEV_ADVANCE_FAILED");return;}
        if(disconnected||child.HasExited)throw new GameException("DEV_CONSOLE_DISCONNECTED");
        if(Interlocked.CompareExchange(ref inFlight,1,0)!=0)throw new GameException("DEV_CONSOLE_BUSY");
        string? rejected=null;
        try
        {
            bool binary=!legacyPreview&&Accepted.Capabilities.BinaryPreview==true;
            var request=await WriteRequest(binary?"previewAdvanceBinary":"previewAdvance","preview-request-",ticks:ticks);
            string file="preview-replies.ndjson";
            string individual="preview-reply-"+request.Sequence.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)+".json";
            ReadOnlyMemory<byte> bytes;DevPreviewReply reply;int wireBytes;
            if(binary)
            {var decoded=await reader.ReadBinaryBuffered(Path.Combine(output,individual+".failed.raw")).WaitAsync(TimeSpan.FromSeconds(30));bytes=decoded.Metadata;reply=decoded.Reply;wireBytes=decoded.WireBytes;}
            else{bytes=await reader.ReadJson(Path.Combine(output,individual+".failed.raw")).WaitAsync(TimeSpan.FromSeconds(30));reply=DevelopmentFormat.Parse(bytes,DevelopmentJson.Default.DevPreviewReply);wireBytes=bytes.Length+1;}
            ValidatePreview(reply,request.Sequence,ticks);long completed=Stopwatch.GetTimestamp();
            previewReplies??=new(Path.Combine(output,file));var slice=previewReplies.Append(bytes.Span);
            if(binary&&PreviewExchanges.Count<4&&reply.Frame?.ColorRgbaBytes is{} selectedColor)File.WriteAllBytes(Path.Combine(output,individual+".rgba"),selectedColor);
            PreviewExchanges.Add(new(request.Sequence,request.Started,completed,Stopwatch.Frequency,request.File,file,reply.Status,
                reply.BeforeGameStateSha256,reply.View.GameStateSha256,reply.Timings.Single().ActualAdvancedTicks??0,wireBytes,
                binary?"binary preview metadata receipt in NDJSON byte slice; first4 colors saved only, all bodies validated in process; not full checkpoint":"legacy JSON preview receipt in NDJSON byte slice; not full checkpoint",
                request.Slice.Offset,request.Slice.Length,slice.Offset,slice.Length));
            if(reply.Status=="rejected")FlushPreviewExchanges();
            if(reply.Status!="ok")rejected=reply.Code??"DEV_PREVIEW_FAILED";
            else{previewStore.PublishValidated(reply);if(reply.Frame is{} acceptedFrame)lastPreviewFrame=acceptedFrame.Key.PreviewFrameSequence;}
        }
        catch{disconnected=true;Kill();throw;}
        finally{Volatile.Write(ref inFlight,0);}
        if(rejected is not null)throw new GameException(rejected);
    }
    internal void ValidatePreviewControl(DevPreviewReply reply,int expected,int ticks)=>ValidatePreview(reply,expected,ticks);
    private void ValidatePreview(DevPreviewReply reply,int expected,int requestedTicks)
    {
        var before=CurrentView;var view=reply.View;
        if(reply.SchemaVersion!=1||reply.Sequence!=expected||reply.RunId!=RunId||reply.RunnerGeneration!=Generation||reply.ProcessId!=child.Id||
            reply.BuildHash!=buildHash||reply.SourceRevision!=expectedRevision||reply.SourceScopeSha256!=sourceHash||
            reply.Status is not("ok" or "rejected")||reply.BeforeGameStateSha256!=before.GameStateSha256)
            throw new GameException("DEV_CONSOLE_PREVIEW_BINDING");
        if(view is null||view.Game is null||view.GameStateSha256!=GameFormat.Hash(GameFormat.Canonical(view.Game))||
            view.Game.GameId!=before.Game.GameId||view.Game.LogicId!=before.Game.LogicId||view.Game.PhysicsContract!=before.Game.PhysicsContract||
            view.Game.InputTapeSha256!=before.Game.InputTapeSha256||view.Game.BindingSha256!=before.Game.BindingSha256||
            view.CodeEpoch!=before.CodeEpoch||view.SimEpoch!=before.SimEpoch||view.RenderEpoch!=before.RenderEpoch||view.BranchId!=before.BranchId||
            view.ActiveCodeSha256!=before.ActiveCodeSha256||view.GoalThresholdRaw!=before.GoalThresholdRaw||view.VisualManifestSha256!=before.VisualManifestSha256||
            view.DataRevision<before.DataRevision||view.DataRevision>10000||view.RunMode!=before.RunMode||view.Game.InputCursor!=view.Game.Tick||view.Game.Tick is<0 or>4096||
            view.Game.Phase is not("playing" or "goal"))throw new GameException("DEV_CONSOLE_PREVIEW_STATE");
        if(reply.Timings is not{Length:1}||reply.Timings[0].Operation!="previewAdvance"||reply.Timings[0].ActualAdvancedTicks is not{} count||
            count<0||reply.Status=="ok"&&(requestedTicks is<1 or>DevelopmentSession.MaximumAdvanceTicks||count>requestedTicks)||
            view.Game.Tick-before.Game.Tick!=count||reply.Status=="rejected"&&(count!=0||view!=before))
            throw new GameException("DEV_CONSOLE_PREVIEW_FRONTIER");
        if(count>0&&before.Game.Phase!="playing"||count==0&&reply.Status=="ok"&&before.Game.Tick<Accepted.Snapshot.State.Game.InputTape.Frames.Length)
            throw new GameException("DEV_CONSOLE_PREVIEW_PROGRESS");
        if(cpu){if(reply.Frame is not null)throw new GameException("DEV_CONSOLE_CPU_PREVIEW");return;}
        if(reply.Status=="rejected")
        {
            if(reply.Frame is{} rejectedFrame)
                DevelopmentServer.ValidatePreviewFrame(rejectedFrame,new(RunId,Generation,child.Id,rejectedFrame.Key.RequestSequence,rejectedFrame.Key.PreviewFrameSequence,buildHash,sourceHash),view);
            if(JsonSerializer.Serialize(reply.Frame,DevelopmentJson.Default.DevPreviewFrame)!=JsonSerializer.Serialize(PreviewMetadata?.Frame,DevelopmentJson.Default.DevPreviewFrame))
                throw new GameException("DEV_CONSOLE_PREVIEW_REJECTED_FRAME");
            return;
        }
        var frame=reply.Frame??throw new GameException("DEV_CONSOLE_PREVIEW_FRAME");
        DevelopmentServer.ValidatePreviewFrame(frame,new(RunId,Generation,child.Id,expected,frame.Key.PreviewFrameSequence,buildHash,sourceHash),view);
        long prior=PreviewMetadata?.Frame?.Key.PreviewFrameSequence??lastPreviewFrame;
        if(frame.Key.PreviewFrameSequence!=prior+1)throw new GameException("DEV_CONSOLE_PREVIEW_SEQUENCE");
    }
    private long lastPreviewFrame;
    internal void FlushPreviewLogs(){try{previewRequests?.Flush();}finally{previewReplies?.Flush();}}
    private void FlushPreviewExchanges()
    {
        FlushPreviewLogs();
        File.WriteAllText(Path.Combine(output,"preview-exchanges.json"),JsonSerializer.Serialize(PreviewExchanges.ToArray(),DevelopmentConsoleJson.Default.DevelopmentPreviewExchangeArray)+"\n",DevelopmentFormat.Utf8);
    }
    internal byte[] ReadPreviewReceipt(DevelopmentPreviewExchange exchange)=>DevelopmentLogJournal.ReadRecord(
        Path.Combine(output,exchange.ReplyFile),exchange.ReplyOffset,exchange.ReplyMetadataBytes);
    internal string VerifyPreviewLogs()
    {
        FlushPreviewLogs();
        var observations = DevelopmentLogJournal.ReadLines(Path.Combine(RunnerOutput,"operations","previews.ndjson"))
            .Select(line=>DevelopmentFormat.Parse(DevelopmentFormat.Utf8.GetBytes(line),DevelopmentJson.Default.DevPreviewObservation)).ToArray();
        if(observations.Length!=PreviewExchanges.Count)throw new GameException("DEV_LOG_RECORD_COUNT");
        long requestEnd=0,replyEnd=0;int colors=0;
        for(int index=0;index<PreviewExchanges.Count;index++)
        {
            var exchange=PreviewExchanges[index];
            if(exchange.RequestFile!="preview-requests.ndjson"||exchange.ReplyFile!="preview-replies.ndjson"||exchange.RequestOffset!=requestEnd||exchange.ReplyOffset!=replyEnd)throw new GameException("DEV_LOG_LOCATOR_ORDER");
            var request=DevelopmentFormat.Parse(DevelopmentLogJournal.ReadRecord(Path.Combine(output,exchange.RequestFile),exchange.RequestOffset,exchange.RequestBytes),DevelopmentJson.Default.DevRequest);
            var reply=DevelopmentFormat.Parse(ReadPreviewReceipt(exchange),DevelopmentJson.Default.DevPreviewReply);
            var row=observations[index];
            if(request.Sequence!=exchange.Sequence||request.RunId!=RunId||request.RunnerGeneration!=Generation||
                reply.Sequence!=exchange.Sequence||reply.ProcessId!=child.Id||reply.RunId!=RunId||reply.RunnerGeneration!=Generation||reply.Status!=exchange.Status||
                reply.BuildHash!=buildHash||reply.SourceScopeSha256!=sourceHash||reply.BeforeGameStateSha256!=exchange.BeforeGameStateSha256||reply.View.GameStateSha256!=exchange.AfterGameStateSha256||
                row.Ordinal!=index+1||row.Request!=request||row.Status!=reply.Status||row.View!=reply.View||row.FrameKey!=reply.Frame?.Key)throw new GameException("DEV_LOG_RECORD_BINDING");
            requestEnd+=exchange.RequestBytes+1;replyEnd+=exchange.ReplyMetadataBytes+1;
            if(index<4&&request.Action=="previewAdvanceBinary"&&reply.Frame is{} frame)
            {
                string color=Path.Combine(output,"preview-reply-"+exchange.Sequence.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)+".json.rgba");
                if(GameFormat.Hash(File.ReadAllBytes(color))!=frame.Key.ColorSha256)throw new GameException("DEV_LOG_COLOR_BINDING");colors++;
            }
        }
        if(new FileInfo(Path.Combine(output,"preview-requests.ndjson")).Length!=requestEnd||new FileInfo(Path.Combine(output,"preview-replies.ndjson")).Length!=replyEnd||
            Directory.GetFiles(output,"preview-request-*.json").Length!=0||Directory.GetFiles(output,"preview-reply-*.json").Length!=0)throw new GameException("DEV_LOG_STORAGE_SHAPE");
        return $"{PreviewExchanges.Count} ordered exact byte slices in 2 Console journals + 1 Runner journal; {colors} initial Color files retained; strict boundary flushed before read.";
    }
    private async Task<DevReply> Read(int expected, bool ready, bool compact=false)
    {
        byte[] bytes = await reader.ReadJson(Path.Combine(output,"reply-"+expected.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)+".failed.raw")).WaitAsync(TimeSpan.FromSeconds(30));
        string name = "reply-" + expected.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + ".json"; File.WriteAllBytes(Path.Combine(output, name), [..bytes, (byte)'\n']);
        var reply = DevelopmentFormat.Parse(bytes, DevelopmentJson.Default.DevReply);
        compact=compact||ready&&reply.Capabilities.CompactFullReply==true&&reply.CanonicalState=="";
        if(compact)
        {
            File.WriteAllBytes(Path.Combine(output,name+".wire.json"),bytes);
            reply=DevelopmentServer.ExpandCompactReply(reply);
            File.WriteAllBytes(Path.Combine(output,name),JsonSerializer.SerializeToUtf8Bytes(reply,DevelopmentJson.Default.DevReply));
        }
        Validate(reply, expected, ready); return reply;
    }
    private void Validate(DevReply reply, int expected, bool ready)
    {
        if (reply.SchemaVersion != 1 || reply.Sequence != expected || reply.RunId != RunId || reply.RunnerGeneration != Generation || reply.ProcessId != child.Id ||
            reply.Status != (ready ? "ready" : reply.Status) || !ready && reply.Status is not ("ok" or "rejected") || reply.BuildIdentity.ProcessId != child.Id ||
            reply.BuildIdentity.BuildHash != buildHash || reply.BuildIdentity.HostSha256 != launcherHash || !string.Equals(reply.BuildIdentity.HostPath, launcher, StringComparison.OrdinalIgnoreCase) ||
            !reply.BuildIdentity.ApplicationFiles.SequenceEqual(files) || reply.SourceIdentity.SourceScopeSha256 != sourceHash) throw new GameException("DEV_CONSOLE_BINDING");
        if(reply.BuildIdentity.Runtime!=expectedRuntime||reply.BuildIdentity.Architecture!="X64"||reply.BuildIdentity.Framework!=".NET 10.0.12"||reply.SourceIdentity.SourceRevision!=expectedRevision||reply.SourceIdentity.GoalCompiledSourceSha256!=expectedGoalHash||reply.SourceIdentity.GoalSourceFiles is not{Length:1}||GameFormat.Hash(File.ReadAllBytes(reply.SourceIdentity.GoalSourceFiles[0]))!=expectedGoalHash)throw new GameException("DEV_CONSOLE_SOURCE_BUILD_IDENTITY");
        var sealedState = DevelopmentFormat.Seal(reply.Snapshot.State);
        if (sealedState != reply.Snapshot || reply.StateSha256 != sealedState.StateSha256 || reply.CanonicalState != DevelopmentFormat.Canonical(reply.Snapshot.State)) throw new GameException("DEV_CONSOLE_STATE");
        // Record equality includes the same State reference, so compare envelope hashes explicitly as well.
        if (reply.Snapshot.StateSha256 != sealedState.StateSha256 || reply.Snapshot.ContentSha256 != sealedState.ContentSha256) throw new GameException("DEV_CONSOLE_SNAPSHOT");
        if (reply.Capabilities.ActualGpuFrame != !cpu || reply.Capabilities.AssetReload != !cpu) throw new GameException("DEV_CONSOLE_CAPABILITY");
        if (cpu) { if (reply.Frame is not null) throw new GameException("DEV_CONSOLE_CPU_FRAME"); return; }
        if(ready&&gpuDisplay&&reply.Capabilities.SharedGpuPresentation==true&&reply.Frame is null)return;
        var frame = reply.Frame ?? throw new GameException("DEV_CONSOLE_FRAME_MISSING");
        DevelopmentServer.ValidateFrame(frame, new(RunId, Generation, child.Id, frame.Key.RequestSequence, frame.Key.FrameSequence, reply.BuildIdentity, reply.SourceIdentity), reply.Snapshot);
        ValidatePlanesAndSource(frame);
        if (frame.Key.RequestSequence > expected || frame.Key.RequestSequence < 0) throw new GameException("DEV_CONSOLE_FRAME_SEQUENCE");
        if (Accepted is not null && Accepted.Frame is not null)
        {
            bool held = reply.StateSha256 == Accepted.StateSha256;
            if (held ? JsonSerializer.Serialize(frame, DevelopmentJson.Default.DevFrameBundle) != JsonSerializer.Serialize(Accepted.Frame, DevelopmentJson.Default.DevFrameBundle) :
                frame.Key.FrameSequence != Accepted.Frame.Key.FrameSequence + 1 || frame.Key.RequestSequence != expected) throw new GameException("DEV_CONSOLE_FRAME_PAIR");
        }
    }
    internal void ValidateControl(DevReply candidate)=>Validate(candidate,Accepted.Sequence,false);
    internal static void ValidatePlanesAndSource(DevFrameBundle frame)
    {
        byte[] depth = Convert.FromBase64String(frame.DepthFloat32LittleEndianBase64), ids = Convert.FromBase64String(frame.ObjectIdsUInt32LittleEndianBase64);
        var valid = frame.Objects.Select(o => o.ObjectId).ToHashSet(); if (valid.Count != frame.Objects.Length || valid.Contains(0)) throw new GameException("DEV_CONSOLE_OBJECTS");
        for (int offset = 0; offset < depth.Length; offset += 4)
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(depth.AsSpan(offset)); uint id = BinaryPrimitives.ReadUInt32LittleEndian(ids.AsSpan(offset));
            if (!float.IsFinite(value) || value < 0 || value > 1 || id != 0 && !valid.Contains(id)) throw new GameException("DEV_CONSOLE_PLANES");
        }
        foreach (var item in frame.Objects)
        {
            byte[] source = File.ReadAllBytes(item.SourcePath); if (source.Length > 1024 * 1024 || GameFormat.Hash(source) != item.SourceSha256) throw new GameException("DEV_CONSOLE_SOURCE_HASH");
            string[] lines = DevelopmentFormat.Utf8.GetString(source).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            if (item.SourceLine < 1 || item.SourceLine > lines.Length || string.Join("\n", lines.Skip(item.SourceLine - 1).Take(5)) != item.SourceSnippet) throw new GameException("DEV_CONSOLE_SOURCE_SPAN");
            using var provenance = JsonDocument.Parse(item.FieldProvenanceJson); if (provenance.RootElement.GetProperty("snapshotSha256").GetString() != frame.Key.FullStateSha256) throw new GameException("DEV_CONSOLE_FIELD_PROVENANCE");
        }
    }
    internal void Capture(string directory)
    {
        GameFormat.NewDirectory(directory); var reply = Accepted;
        DevelopmentFormat.WriteSnapshot(Path.Combine(directory, "snapshot.json"), reply.Snapshot);
        File.WriteAllText(Path.Combine(directory, "reply.json"), JsonSerializer.Serialize(reply, DevelopmentJson.Default.DevReply) + "\n", DevelopmentFormat.Utf8);
        if (reply.Frame is not null)
        {
            File.WriteAllText(Path.Combine(directory, "bundle.json"), JsonSerializer.Serialize(reply.Frame, DevelopmentJson.Default.DevFrameBundle) + "\n", DevelopmentFormat.Utf8);
            File.WriteAllBytes(Path.Combine(directory, "color.rgba"), Convert.FromBase64String(reply.Frame.ColorRgbaBase64));
            File.WriteAllBytes(Path.Combine(directory, "depth.f32"), Convert.FromBase64String(reply.Frame.DepthFloat32LittleEndianBase64));
            File.WriteAllBytes(Path.Combine(directory, "object-ids.u32"), Convert.FromBase64String(reply.Frame.ObjectIdsUInt32LittleEndianBase64));
        }
    }
    internal void Kill()
    {
        disconnected=true;
        try{FlushPreviewExchanges();}
        finally{if(!child.HasExited){child.Kill(true);if(!child.WaitForExit(5000))throw new GameException("DEV_CONSOLE_KILL_TIMEOUT");}}
    }
    private void ObserveProcess(string file,long started,string operation)=>File.WriteAllText(Path.Combine(output,file),JsonSerializer.Serialize(new DevelopmentProcessObservation(child.Id,started,Stopwatch.GetTimestamp(),Stopwatch.Frequency,child.HasExited,child.HasExited?child.ExitCode:null,Accepted?.StateSha256,operation),DevelopmentConsoleJson.Default.DevelopmentProcessObservation)+"\n",DevelopmentFormat.Utf8);
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try
        {
            long shutdownStarted=Stopwatch.GetTimestamp();
            if(!disconnected&&!child.HasExited&&Accepted is not null)
            {
                try{if(Accepted.Snapshot.State.RunMode!="stopped")Request("exit").GetAwaiter().GetResult();if(!child.WaitForExit(5000))Kill();}
                catch{Kill();}
            }
            else Kill();
            File.WriteAllText(Path.Combine(output, "runner.stderr.log"), stderr.GetAwaiter().GetResult(), DevelopmentFormat.Utf8);
            ObserveProcess("shutdown.json",shutdownStarted,disconnected?"kill or disconnected":"graceful exit");
        }
        finally
        {
            try{gpuReceipts?.Dispose();FlushPreviewExchanges();}
            finally
            {
                try{previewRequests?.Dispose();}
                finally{try{previewReplies?.Dispose();}finally{replies.Dispose();child.Dispose();}}
            }
        }
    }
}
