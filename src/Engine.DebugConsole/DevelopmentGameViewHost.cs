using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Core.Timing;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;

namespace Engine.DebugConsole;

internal sealed partial class DevelopmentGameViewHost : IDisposable
{
    internal const int PlayId=401, PauseId=402, StepId=403, ResetId=404, CaptureId=405, RestartId=406,
        HotId=407, RebuildId=408, GateId=409, UndoId=410, TextureId=411, MeshId=412, ShaderId=413,
        KillId=414, PingId=415, SourceId=416, SelectSphereId=417, SelectGateId=418, SelectGoalId=419, OpenId=420;
    private static readonly Dictionary<nint, DevelopmentGameViewHost> Hosts=[];
    private readonly Dictionary<int,nint> controls=[];
    private readonly string className="LlmGameDevelopment-"+Guid.NewGuid().ToString("N");
    private readonly nint module;
    private readonly DevelopmentConfiguration config;
    private bool automaticTicks;
    private nint window, inspector, sourceEditor, projectEditor;
    private Task? pending;
    private Action? pendingCompleted, diagnosticRequested;
    private DevReply? accepted;
    private DevPreviewReply? preview;
    private DevPreviewReply? exportedPreview;
    private byte[]? displayedBgra;
    private bool playing, disposed;
    private bool pauseRequested;
    private FixedStepLoop fixedLoop = new();
    private long fixedClockEpoch;
    private readonly Stopwatch realtime = new();
    private long realtimeStartTick;
    private bool resumeClock;
    private bool pendingMayResumeClock;
    private (int ProcessId, long Sequence, bool Preview) paintedFrame = (-1, -1, false);
    internal int UniqueFramePaints { get; private set; }
    private List<long>? paintTimingTimestamps;
    internal IReadOnlyList<long> PaintTimingTimestamps => paintTimingTimestamps is { } timestamps ? timestamps : Array.Empty<long>();
    internal bool PaintTimingCapacityExceeded { get; private set; }
    internal void EnablePaintTimingForProbe() { paintTimingTimestamps = new(4096); PaintTimingCapacityExceeded = false; }
    internal long MaximumTickDebt { get; private set; }
    internal double RealtimeSeconds => realtime.Elapsed.TotalSeconds;
    internal long RealtimeTicks => accepted is null ? 0 : CurrentGameState.Tick - realtimeStartTick;
    internal GameState CurrentGameState => CurrentView.Game;
    internal DevPreviewReply? Preview
    {
        get
        {
            if(preview is null)return null;
            if(exportedPreview is not null)return exportedPreview;
            DevPreviewFrame? owned=null;
            if(preview.Frame is{} frame)
            {
                byte[]? rgba=null;
                if(frame.ColorRgbaBase64=="")
                {rgba=(displayedBgra??throw new GameException("DEV_UI_COLOR")).ToArray();for(int i=0;i<rgba.Length;i+=4)(rgba[i],rgba[i+2])=(rgba[i+2],rgba[i]);}
                owned=frame with{ColorRgbaBytes=rgba,Passes=[..frame.Passes]};
            }
            return exportedPreview=preview with{Frame=owned,Timings=[..preview.Timings]};
        }
    }
    private DevPreviewState CurrentView => Controller.Client.CurrentView;
    private DevelopmentController? nextController;
    private uint selected=1;
    private int captures, openedGames;
    private string? undo;
    internal DevelopmentController Controller {get; private set;}
    internal string? LastError {get; private set;}
    internal DevReply Accepted => accepted ?? throw new GameException("DEV_UI_NOT_READY");
    internal int PingCount {get; private set;}
    internal int PaintCalls {get; private set;}
    internal int GdiScanlines {get; private set;}
    internal bool HasNativeWindow => window!=0 && NativeWindow.IsWindow(window)!=0;
    internal int ControlCount => controls.Count+3+(probeEditor==0?0:1)+(visibilityEditor==0?0:1);
    internal List<int> Routes {get;}=[];
    internal List<string> Captures {get;}=[];
    internal unsafe DevelopmentGameViewHost(DevelopmentConfiguration config, DevelopmentController controller, bool hidden,string? probeFile=null,string? visibilityFile=null,string? probeAuthoring=null)
    {
        this.config=config; automaticTicks=!hidden; Controller=controller; module=NativeWindow.Module(null); nint name=Marshal.StringToHGlobalUni(className);
        try
        {
            var cls=new NativeWindow.WindowClass {Procedure=(nint)(delegate* unmanaged[Stdcall]<nint,uint,nuint,nint,nint>)&Procedure,Instance=module,ClassName=name,Background=(nint)6};
            if(NativeWindow.Register(ref cls)==0)throw new GameException("DEV_UI_REGISTER");
            window=NativeWindow.Create(hidden?0x08000000u:0,className,"C# Game Development Console",0x02cf0000,80,50,config.GpuDisplay?2440:1420,config.GpuDisplay?1280:960,0,0,module,0);
            if(window==0)throw new GameException("DEV_UI_CREATE"); Hosts.Add(window,this);
            string[] buttons=["Play","Pause","Step","Reset","Capture","Restart","Hot goal 4","Build goal 4","Gate enabled","Undo gate","Texture B","Mesh B","Shader B","Stop Runner","Ping UI","Jump source","Sphere","Gate","Goal","Open game"];
            for(int i=0;i<buttons.Length;i++) controls.Add(PlayId+i,Child("BUTTON",buttons[i],10+(i%10)*137,8+(i/10)*40,130,34,PlayId+i));
            CreateProbeControls(probeFile,visibilityFile);
            CreatePipelineReloadControls();
            projectEditor=Child("EDIT",config.Project,config.GpuDisplay?1945:550,visibilityFile is null?95:108,config.GpuDisplay?450:825,26,430,0x00800000);
            inspector=Child("EDIT","",config.GpuDisplay?1945:550,visibilityFile is null?130:140,config.GpuDisplay?450:825,visibilityFile is null?320:310,431,0x00200844);
            sourceEditor=Child("EDIT","Select an object and jump to its verified source.",config.GpuDisplay?1945:550,probeAuthoring is null?465:900,config.GpuDisplay?450:825,probeAuthoring is null?410:255,432,0x00300844);
            CreateProbeAuthoringControls(probeAuthoring);
            if(config.GpuDisplay){gpuWindow=NativeWindow.Create(0,className,"GPU Game View",0x50000000,10,100,gpuWidth,gpuHeight,window,0,module,0);if(gpuWindow==0)throw new GameException("DEV_GPU_VIEW_CREATE");Hosts.Add(gpuWindow,this);}
            Publish(); if(!hidden){NativeWindow.Show(window,1);NativeWindow.SetTimer(window,1,16,0);NativeWindow.Update(window);}
        }
        catch{Dispose();throw;}finally{Marshal.FreeHGlobal(name);}
    }
    private nint Child(string type,string text,int x,int y,int width,int height,int id,uint extra=0)
    {nint child=NativeWindow.Create(0,type,text,0x50000000|extra,x,y,width,height,window,(nint)id,module,0);if(child==0)throw new GameException("DEV_UI_CONTROL");return child;}
    private void Begin(Func<Task> action, bool automatic = false, Action? completed = null)
    {
        if(DeferGpuControl(action,automatic,completed))return;
        BeginNow(action,automatic,completed);
    }
    private void BeginNow(Func<Task> action,bool automatic=false,Action? completed=null)
    {
        if(pending is not null)throw new GameException("DEV_UI_BUSY");
        if(!automatic){realtime.Stop();resumeClock=playing;RebasePlaybackClock();}
        LastError=null;pendingCompleted=completed;pendingMayResumeClock=!automatic||executingGpuControl;pending=action();
        nint target=window;
        _=pending.ContinueWith(_=>NativeWindow.Post(target,NativeWindow.WorkCompleted,0,0),CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    }
    private async Task Request(string action,DevDataTransaction? transaction=null,string? undoId=null,DevMethodCandidate? method=null,DevAssetCandidate? asset=null)
    {await Controller.Client.Request(action,transaction,undoId,method,asset);}
    private void Publish()
    {
        accepted=Controller.Client.Accepted;if(config.GpuDisplay){displayedBgra=null;preview=null;exportedPreview=null;if(!Controller.Client.Exited)PublishGpu();UpdateInspector();return;}var nextPreview=Controller.Client.PreviewMetadata;
        if(!ReferenceEquals(preview,nextPreview))exportedPreview=null;
        preview=nextPreview;
        string? color=preview?.Frame?.ColorRgbaBase64??accepted.Frame?.ColorRgbaBase64;
        bool raw=preview?.Frame is{ColorRgbaBase64:""};
        int bytes=color is null?0:checked((preview?.Frame?.Width??accepted.Frame!.Width)*(preview?.Frame?.Height??accepted.Frame!.Height)*4);
        if(bytes==0)displayedBgra=null;
        else{if(displayedBgra?.Length!=bytes)displayedBgra=new byte[bytes];if(raw)Controller.Client.CopyPreviewColorTo(preview!,displayedBgra);else if(!Convert.TryFromBase64String(color!,displayedBgra,out int written)||written!=bytes)throw new GameException("DEV_UI_COLOR");}
        if(displayedBgra is{} pixels)for(int i=0;i<pixels.Length;i+=4)(pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);
        UpdateInspector();NativeWindow.Invalidate(window,0,0);
    }
    private void Poll()
    {
        PollGpuPresents();
        if(pending is not null&&pending.IsCompleted)
        {
            var task=pending;pending=null;var completed=pendingCompleted;pendingCompleted=null;
            bool mayResume=pendingMayResumeClock;pendingMayResumeClock=false;
            try
            {
                task.GetAwaiter().GetResult();
                if(nextController is not null)
                {
                    var old=Controller;RetireGpuPresenter();Controller=nextController;nextController=null;
                    try{old.Dispose();}catch(Exception error){File.WriteAllText(Path.Combine(config.Output,"old-game-retirement.log"),error.ToString(),DevelopmentFormat.Utf8);}
                }
                Publish();completed?.Invoke();
                if(mayResume&&resumeClock){realtime.Start();resumeClock=false;RebasePlaybackClock();}
            }
            catch(Exception error){LastError=error.GetType().Name+":"+error.Message;playing=false;realtime.Stop();resumeClock=false;Publish();RebasePlaybackClock();}
        }
        if(AsyncGpu&&pending is null&&gpuControls.Count>0&&PollAsyncGpu())return;
        PollProbeAuthoringBackground();
        PollPipelineReload();PollAutomaticAssets();
        if(pending is null&&playing&&(Controller.Client.GpuReply?.Timings??preview?.Timings??Accepted.Timings).Any(t=>t.ActualAdvancedTicks==0&&(!config.GpuDisplay||t.Operation is "gpuAdvance" or "gpuSubmit")))
        {playing=false;realtime.Stop();resumeClock=false;pauseRequested=true;} // Finite input: stop rather than spin on zero-tick batches.
        if(pauseRequested&&pending is null&&!Controller.Client.Exited){pauseRequested=false;Begin(()=>Request("pause"));}
        if(Controller.Client.Exited){playing=false;realtime.Stop();DrainGpuPresents();UpdateInspector();return;}
        if(diagnosticRequested is not null&&pending is null){var callback=diagnosticRequested;diagnosticRequested=null;Begin(async()=>{await Controller.Client.Synchronize();},completed:callback);}
        if(AsyncGpu){PollAsyncGpu();if(Controller.Client.ScheduledView.Game.Phase=="goal"){playing=false;realtime.Stop();}}
        else if(automaticTicks&&playing&&pending is null&&CurrentView.RunMode=="playing"&&CurrentGameState.Phase=="playing")
        {
            // Core owns bounded wall-time credit; the accepted wire batch stays atomic.
            var loop=OfferPlaybackSteps(CurrentView);
            int count=Math.Min(loop.PendingStepCount,DevelopmentSession.MaximumAdvanceTicks);
            if(count>0)
            {
                long epoch=fixedClockEpoch,before=CurrentGameState.Tick,simulationEpoch=CurrentView.SimEpoch;
                Begin(()=>Controller.Client.AdvancePlayback(count),automatic:true,
                    completed:()=>CompletePlaybackSteps(loop,epoch,before,count,simulationEpoch,CurrentView));
            }
        }
        else if(pending is null&&CurrentGameState.Phase=="goal"){playing=false;realtime.Stop();}
        if(!playing&&!fixedLoop.IsPaused)RebasePlaybackClock();
        if(config.GpuPresentContexts!=0&&!playing&&pending is null)DrainGpuPresents();
    }
    private FixedStepLoop GetPlaybackLoop(DevPreviewState view)
    {
        int hz=SpherePhysics.TicksPerSecond(view.Game.PhysicsContract);
        if(fixedLoop.TickHz!=hz)
        {
            fixedLoop=new(Stopwatch.Frequency,hz);fixedLoop.Reset(realtime.ElapsedTicks,!playing||!realtime.IsRunning);fixedClockEpoch++;
        }
        return fixedLoop;
    }
    private void RebasePlaybackClock()
    {
        var view=AsyncGpu?Controller.Client.ScheduledView:CurrentView;
        GetPlaybackLoop(view).Reset(realtime.ElapsedTicks,!playing||!realtime.IsRunning);fixedClockEpoch++;
    }
    private FixedStepLoop OfferPlaybackSteps(DevPreviewState view)
    {
        var loop=GetPlaybackLoop(view);
        if(loop.IsPaused) {loop.Resume(realtime.ElapsedTicks);fixedClockEpoch++;}
        loop.Advance(realtime.ElapsedTicks);
        MaximumTickDebt=Math.Max(MaximumTickDebt,loop.PendingStepCount);
        return loop;
    }
    private void CompletePlaybackSteps(FixedStepLoop offered,long epoch,long before,int requested,long simulationEpoch,DevPreviewState after)
    {
        // A pause/control/profile epoch abandons the old host debt. Never let an
        // older asynchronous receipt consume a new epoch's credit.
        if(!ReferenceEquals(offered,fixedLoop)||epoch!=fixedClockEpoch||!playing||offered.IsPaused
            ||after.RunMode!="playing"||after.Game.Phase!="playing"||after.SimEpoch!=simulationEpoch)return;
        if(SpherePhysics.TicksPerSecond(after.Game.PhysicsContract)!=offered.TickHz)throw new GameException("FIXED_STEP_RATE_MISMATCH");
        long advanced=after.Game.Tick-before;
        if(advanced<0||advanced>requested)throw new GameException("DEV_UI_FIXED_STEP_RECEIPT");
        if(advanced>0)offered.ConsumeSteps(checked((int)advanced));
    }
    internal void WaitPending()
    {var watch=System.Diagnostics.Stopwatch.StartNew();while(pending is not null||ProbeAuthoringBackgroundPending||gpuControls.Count>0||AsyncGpu&&(Controller.Client.PendingGpuFrames>0||!playing&&NeedsGpuControlDrain)){NativeWindow.Send(window,NativeWindow.Timer,1,0);if(watch.Elapsed>TimeSpan.FromMinutes(12))throw new GameException("DEV_UI_TIMEOUT");Thread.Sleep(5);}if(LastError is not null)throw new GameException(LastError);}
    internal void Click(int id){NativeWindow.Send(controls[id],NativeWindow.ButtonClick,0,0);if(id!=PlayId)WaitPending();}
    internal void TimerMessage()=>NativeWindow.Send(window,NativeWindow.Timer,1,0);
    internal void BeginProbeAuthoringForProbe(bool bake)=>StartProbeAuthoringBackground(bake);
    internal bool ProbeAuthoringInProgress=>ProbeAuthoringBackgroundPending;
    internal void StopAutomaticForProbe(){playing=false;realtime.Stop();resumeClock=false;WaitPending();DrainGpuPresents();}
    internal void PaintMessage()=>NativeWindow.Send(window,NativeWindow.Paint,0,0);
    private void QueueRebuild(string? source,string mode)
    {playing=false;Begin(async()=>{var result=await Controller.Rebuild(source,mode);if(result.Status!="passed")throw new GameException(result.Diagnostic??"DEV_REBUILD_FAILED");});}
    internal void RebuildForProbe(string source)=>QueueRebuild(source,"exact");
    internal void SetProject(string project)=>NativeWindow.Text(projectEditor,project);
    internal string InspectorText=>ReadText(inspector);
    internal string SourceText=>ReadText(sourceEditor);
    private static unsafe string ReadText(nint handle){char[] chars=new char[65536];fixed(char* pointer=chars){int count=NativeWindow.GetText(handle,pointer,chars.Length);return new string(chars,0,count);}}
    private void QueueDiagnostic(Action callback){if(AsyncGpu){Begin(async()=>await Controller.Client.Synchronize(),completed:callback);return;}diagnosticRequested=callback;if(pending is null)Poll();}
    private void Route(int id)
    {
        Routes.Add(id);
        if(id==PingId){PingCount++;return;}
        if(id is SelectSphereId or SelectGateId or SelectGoalId){QueueDiagnostic(()=>{selected=id==SelectSphereId?1u:id==SelectGateId?3u:4u;UpdateInspector();});return;}
        if(id==SourceId){QueueDiagnostic(JumpSource);return;}
        if(id==CaptureId){QueueDiagnostic(()=>{string path=Path.Combine(config.Output,"capture-"+(++captures).ToString("D4",CultureInfo.InvariantCulture));CaptureAccepted(path);Captures.Add(path);});return;}
        if(AsyncGpu&&!executingGpuControl&&(pending is not null||NeedsGpuControlDrain||gpuControls.Count>0))
        {if(id is PauseId or RestartId or ResetId or StepId or KillId or OpenId){playing=false;resumeClock=false;}QueueGpuControl(()=>Route(id),true);return;}
        if(id==InspectProbeId){StartProbeAuthoringBackground(false);return;}
        if(id==BakeProbeId){StartProbeAuthoringBackground(true);return;}
        if(id==PauseId&&pending is not null){playing=false;realtime.Stop();resumeClock=false;pauseRequested=true;return;}
        if(pending is not null)return;
        if(id==PipelineReloadId){StartPipelineReload();return;}
        if(id==ProbeId){Begin(ApplyProbeFile);return;}
        switch(id)
        {
            case PlayId:playing=true;realtimeStartTick=CurrentGameState.Tick;MaximumTickDebt=0;realtime.Reset();Begin(async()=>{await Controller.Play();},completed:ResetGpuPresentRate);break;
            case PauseId:playing=false;realtime.Stop();Begin(()=>Request("pause"));break;
            case StepId:playing=false;Begin(()=>Request("step"));break;
            case ResetId:playing=false;Begin(()=>Request("reset"));break;
            case RestartId:QueueRebuild(config.BuiltRunner is not null?null:DevelopmentGoalSource.Create(Accepted.Snapshot.State.Goal.GoalThresholdRaw),"exact");break;
            case HotId:playing=false;Begin(async()=>{await Controller.Client.Request("pause");await Request("method",method:Method(Controller.Client.Accepted.Snapshot.State.CodeEpoch));});break;
            case RebuildId:QueueRebuild(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold),Accepted.Snapshot.State.Goal.GoalThresholdRaw==DevelopmentGoalSource.ChangedThreshold?"exact":"code-change");break;
            case GateId:undo=Guid.NewGuid().ToString("D");string txId=undo;
                Begin(async()=>{if(Controller.Client.Preview is not null||Controller.Client.GpuReply is not null)await Controller.Client.Synchronize();var state=Controller.Client.Accepted.Snapshot.State;bool enabled=!state.RuntimeScene.Boxes.Single(b=>b.Id=="65000000-0000-4000-8000-000000000002").Enabled;var transaction=new DevDataTransaction(txId,state.DataRevision,"Console gate Enabled edit",[new("65000000-0000-4000-8000-000000000002",4,"bool",enabled)]);var queued=await Controller.Client.Request("queueData",transaction);if(queued.Status=="ok")await Controller.Client.Request("applyData");});break;
            case UndoId:if(undo is null)throw new GameException("DEV_UI_UNDO_MISSING");Begin(async()=>{var queued=await Controller.Client.Request("undo",undo:undo);if(queued.Status=="ok")await Controller.Client.Request("applyData");});break;
            case TextureId:Begin(()=>Request("asset",asset:Asset("texture","gltf-material-0",[224,64,32,255],"Console opaque RGBA texel B")));break;
            case MeshId:byte[] mesh=ForwardReloadPayload.EncodeMesh(ForwardReloadPayload.FixtureQuad("game-sphere",.75f));Begin(()=>Request("asset",asset:Asset("mesh","game-sphere",mesh,"Console FMV1 quad B")));break;
            case ShaderId:byte[] shader=File.ReadAllBytes(Path.Combine(config.DevelopmentShaders,"forward-swap-rb.payload.json"));Begin(()=>Request("asset",asset:Asset("forward-fragment","forward-fragment",shader,"Console pinned fragment R/B exchange",ForwardReloadPayload.SwapSourceSha256)));break;
            case KillId:playing=false;Begin(async()=>{await Controller.Client.Synchronize();Controller.Client.Kill();});break;
            case OpenId:playing=false;string project=Path.GetFullPath(ReadText(projectEditor));Begin(async()=>{var next=new DevelopmentController(config with{Project=project,Output=Path.Combine(config.Output,"game-"+(++openedGames).ToString("D4",CultureInfo.InvariantCulture))});Directory.CreateDirectory(Path.Combine(config.Output,"game-"+openedGames.ToString("D4",CultureInfo.InvariantCulture)));try{await next.Start();nextController=next;}catch{next.Dispose();throw;}});break;
        }
        UpdateInspector();
    }
    internal static DevMethodCandidate Method(long epoch)
    {byte[] bytes=DevelopmentFormat.Utf8.GetBytes(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold));return new(Convert.ToBase64String(bytes),GameFormat.Hash(bytes),epoch,"Console goal x >= 4");}
    private DevAssetCandidate Asset(string kind,string id,byte[] bytes,string reason,string? source=null)=>new(Guid.NewGuid().ToString("D"),kind,id,1,source??GameFormat.Hash(bytes),GameFormat.Hash(bytes),bytes.Length,reason,Convert.ToBase64String(bytes),Accepted.Snapshot.State.RenderEpoch,reason);
    private void UpdateInspector()
    {
        if(config.GpuDisplay&&Controller.Client.GpuReply is{} gpu)
        {
            var view=gpu.View;var gpuItem=accepted?.Frame?.Objects.SingleOrDefault(o=>o.ObjectId==selected);
            NativeWindow.Text(inspector,$"Game: {view.Game.GameId} / {view.RunMode} / {view.Game.Phase}\r\nTick {view.Game.Tick}  Runner PID {gpu.ProcessId}\r\nGPU Game View: 1920 x 1080\r\n{gpuRateText}\r\nGame State {view.GameStateSha256}\r\nVisual {view.VisualManifestSha256}\r\nSelected {selected}: {gpuItem?.Name} / {gpuItem?.EntityId}\r\nCapture and selection obtain bounded current diagnostics.\r\n{LastError}{ProbeFileStatus}{PipelineReloadStatus}\r\nAutomatic GI: {AutomaticObservation?.Stage} / {AutomaticObservation?.Code}; source {AutomaticObservation?.SourceRevision}; published {AutomaticObservation?.PublishedGenerations}");return;
        }
        if(preview is{} p)
        {
            var view=p.View;var game=view.Game;
            string timing=p.Frame is null?"GPU unverified":string.Join("\r\n",p.Frame.Passes.Select(pass=>$"{pass.PassId}: CPU {pass.CpuRecordMilliseconds:F4} ms, GPU {pass.GpuMilliseconds?.ToString("F4",CultureInfo.InvariantCulture)??pass.GpuUnavailableReason}"));
            NativeWindow.Text(inspector,$"Game: {game.GameId}   Runner PID {p.ProcessId} {(Controller.Client.Exited?"stopped":"alive")}   Console PID {Environment.ProcessId}\r\nPreview: {view.RunMode} / {game.Phase}   Tick {game.Tick}   Input cursor {game.InputCursor}\r\nFixed simulation: {SpherePhysics.TicksPerSecond(game.PhysicsContract)} ticks/s; bounded catch-up debt peak {MaximumTickDebt} ticks\r\nCode/Sim/Render {view.CodeEpoch}/{view.SimEpoch}/{view.RenderEpoch}   Data {view.DataRevision}\r\nGame State {view.GameStateSha256}\r\nBuild {p.BuildHash}\r\nVisual {view.VisualManifestSha256}\r\nBody raw {game.Body.Position.XRaw}, {game.Body.Position.YRaw}, {game.Body.Position.ZRaw}\r\nLast complete recovery Snapshot: Tick {Accepted.Snapshot.State.Game.State.Tick}\r\nSelect / Jump source / Capture obtains current complete diagnostics.\r\nPreview pass timings\r\n{timing}\r\n{LastError}{ProbeFileStatus}{PipelineReloadStatus}\r\nAutomatic GI: {AutomaticObservation?.Stage} / {AutomaticObservation?.Code}; source {AutomaticObservation?.SourceRevision}; published {AutomaticObservation?.PublishedGenerations}");
            return;
        }
        if(accepted is null)return;var state=accepted.Snapshot.State;var item=accepted.Frame?.Objects.SingleOrDefault(o=>o.ObjectId==selected);
        string fields=item?.FieldProvenanceJson??"CPU mode: GPU object selection unavailable";
        string passes=accepted.Frame is null?"GPU unverified":string.Join("\r\n",accepted.Frame.Passes.Select(p=>$"{p.PassId}: CPU record {p.CpuRecordMilliseconds:F4} ms, GPU {(p.GpuMilliseconds is null?p.GpuUnavailableReason:p.GpuMilliseconds.Value.ToString("F4",CultureInfo.InvariantCulture)+" ms")}"));
        NativeWindow.Text(inspector,$"Game: {state.Game.State.GameId}   Runner PID {accepted.ProcessId} {(Controller.Client.Exited?"stopped":"alive")}   Console PID {Environment.ProcessId}\r\nMode {state.RunMode} / {state.Game.State.Phase}   Tick {state.Game.State.Tick}   Input cursor {state.Game.State.InputCursor}\r\nFixed simulation: {SpherePhysics.TicksPerSecond(state.Game.State.PhysicsContract)} ticks/s; bounded catch-up debt peak {MaximumTickDebt} ticks; preview is independently updated\r\nCode/Sim/Render {state.CodeEpoch}/{state.SimEpoch}/{state.RenderEpoch}   Data {state.DataRevision}\r\nFull State {accepted.StateSha256}\r\nBuild {accepted.BuildIdentity.BuildHash}\r\nVisual {state.Visual.ManifestSha256}\r\nSelected {selected}: {item?.Name} / {item?.EntityId}\r\nSaved gate {state.EditedScene.Boxes.Single(b=>b.Id=="65000000-0000-4000-8000-000000000002").Enabled}, runtime gate {state.RuntimeScene.Boxes.Single(b=>b.Id=="65000000-0000-4000-8000-000000000002").Enabled}\r\n{fields}\r\nRenderGraph / Profiler\r\n{passes}\r\nLast operation: {accepted.Status} {accepted.Code}\r\n{LastError}{ProbeFileStatus}{PipelineReloadStatus}\r\nAutomatic GI: {AutomaticObservation?.Stage} / {AutomaticObservation?.Code}; source {AutomaticObservation?.SourceRevision}; published {AutomaticObservation?.PublishedGenerations}");
    }
    private void JumpSource()
    {
        var item=Accepted.Frame?.Objects.SingleOrDefault(o=>o.ObjectId==selected)??throw new GameException("DEV_UI_OBJECT_NOT_VISIBLE");DevelopmentClient.ValidatePlanesAndSource(Accepted.Frame!);
        string text=File.ReadAllText(item.SourcePath,DevelopmentFormat.Utf8).Replace("\r\n","\n",StringComparison.Ordinal);NativeWindow.Text(sourceEditor,text.Replace("\n","\r\n",StringComparison.Ordinal));
        string[] lines=text.Split('\n');int start=lines.Take(item.SourceLine-1).Sum(l=>l.Length+2);int end=start+lines[item.SourceLine-1].Length;
        NativeWindow.Send(sourceEditor,0x00b1,(nuint)start,(nint)end);NativeWindow.Send(sourceEditor,0x00b7,0,0);
    }
    private void CaptureAccepted(string path)
    {
        // This copy is the UI's accepted pair; a worker completion cannot replace half of it.
        GameFormat.NewDirectory(path);var reply=Accepted;DevelopmentFormat.WriteSnapshot(Path.Combine(path,"snapshot.json"),reply.Snapshot);
        File.WriteAllText(Path.Combine(path,"reply.json"),JsonSerializer.Serialize(reply,DevelopmentJson.Default.DevReply)+"\n",DevelopmentFormat.Utf8);
        if(reply.Frame is null)return;
        foreach(var plane in new[]{("color.rgba",reply.Frame.ColorRgbaBase64),("depth.f32",reply.Frame.DepthFloat32LittleEndianBase64),("object-ids.u32",reply.Frame.ObjectIdsUInt32LittleEndianBase64)})File.WriteAllBytes(Path.Combine(path,plane.Item1),Convert.FromBase64String(plane.Item2));
        File.WriteAllText(Path.Combine(path,"bundle.json"),JsonSerializer.Serialize(reply.Frame,DevelopmentJson.Default.DevFrameBundle)+"\n",DevelopmentFormat.Utf8);
        if(config.GpuDisplay)CaptureGpuDiagnostic(path);else CaptureWindow(Path.Combine(path,"console.bmp"));
    }
    private unsafe void Draw(nint dc)
    {
        if(config.GpuDisplay||displayedBgra is not{} bgra)return;
        int width=preview?.Frame?.Width??accepted?.Frame?.Width??0,height=preview?.Frame?.Height??accepted?.Frame?.Height??0;
        if(width==0||height==0)return;
        var bitmap=new NativeWindow.BitmapInfo{Size=40,Width=width,Height=-height,Planes=1,Bits=32,ImageBytes=(uint)bgra.Length};int copied;
        fixed(byte* pointer=bgra)copied=NativeWindow.Stretch(dc,10,100,512,512,0,0,width,height,pointer,ref bitmap,0,0x00cc0020);
        if(copied<=0)throw new GameException("DEV_UI_PAINT");GdiScanlines+=copied;
    }
    private void Paint()
    {nint dc=NativeWindow.BeginPaint(window,out var paint);PaintCalls++;try{if(dc==0)throw new GameException("DEV_UI_DC");Draw(dc);var current=preview?.Frame is{} p?(preview.ProcessId,p.Key.PreviewFrameSequence,true):accepted?.Frame is{} full?(accepted.ProcessId,full.Key.FrameSequence,false):paintedFrame;if(current!=paintedFrame){paintedFrame=current;UniqueFramePaints++;if(paintTimingTimestamps is{} timestamps){if(timestamps.Count<8192)timestamps.Add(Stopwatch.GetTimestamp());else PaintTimingCapacityExceeded=true;}}}finally{NativeWindow.EndPaint(window,ref paint);}}
    internal void CaptureWindow(string path)
    {
        const int width=1400,height=900;var bitmap=new NativeWindow.BitmapInfo{Size=40,Width=width,Height=-height,Planes=1,Bits=32,ImageBytes=width*height*4};nint dc=NativeWindow.CreateDc(0);if(dc==0)throw new GameException("DEV_UI_CAPTURE");nint dib=NativeWindow.CreateBitmap(dc,ref bitmap,0,out nint bits,0,0);if(dib==0){NativeWindow.DeleteDc(dc);throw new GameException("DEV_UI_CAPTURE");}nint old=NativeWindow.SelectObject(dc,dib);
        try
        {
            NativeWindow.Send(window,0x0318,(nuint)dc,0x00000004|0x00000010); // WM_PRINTCLIENT: real canvas and native children.
            // Each actual child paints at its native client coordinates into a temporary DC, then copies to the parent.
            for(int i=0;i<=OpenId-PlayId;i++)PrintChild(controls[PlayId+i],dc,10+(i%10)*137,8+(i/10)*40,130,34);
            PrintChild(projectEditor,dc,550,95,825,26);PrintChild(inspector,dc,550,130,825,320);PrintChild(sourceEditor,dc,550,465,825,410);
            if(NativeWindow.Flush()==0)throw new GameException("DEV_UI_GDI_FLUSH");
            byte[] pixels=new byte[width*height*4];Marshal.Copy(bits,pixels,0,pixels.Length);byte[] result=new byte[54+pixels.Length];result[0]=(byte)'B';result[1]=(byte)'M';BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(2),result.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(10),54);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(14),40);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(18),width);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(22),-height);BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(26),1);BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(28),32);pixels.CopyTo(result,54);File.WriteAllBytes(path,result);
        }
        finally{NativeWindow.SelectObject(dc,old);NativeWindow.DeleteObject(dib);NativeWindow.DeleteDc(dc);}
    }
    private static void PrintChild(nint child,nint parent,int x,int y,int width,int height)
    {
        nint dc=NativeWindow.CreateDc(parent);if(dc==0)throw new GameException("DEV_UI_CHILD_CAPTURE");var bitmap=new NativeWindow.BitmapInfo{Size=40,Width=width,Height=-height,Planes=1,Bits=32,ImageBytes=(uint)(width*height*4)};nint dib=NativeWindow.CreateBitmap(dc,ref bitmap,0,out _,0,0);if(dib==0){NativeWindow.DeleteDc(dc);throw new GameException("DEV_UI_CHILD_CAPTURE");}nint old=NativeWindow.SelectObject(dc,dib);
        try{NativeWindow.Send(child,0x0317,(nuint)dc,4);if(NativeWindow.Copy(parent,x,y,width,height,dc,0,0,0x00cc0020)==0)throw new GameException("DEV_UI_CHILD_COPY");}
        finally{NativeWindow.SelectObject(dc,old);NativeWindow.DeleteObject(dib);NativeWindow.DeleteDc(dc);}
    }
    [UnmanagedCallersOnly(CallConvs=[typeof(CallConvStdcall)])]
    private static nint Procedure(nint window,uint message,nuint wParam,nint lParam)
    {
        if(!Hosts.TryGetValue(window,out var host))return NativeWindow.Default(window,message,wParam,lParam);
        try
        {
            if(window==host.gpuWindow)
            {
                if(message==0x0014)return 1;
                if(message==NativeWindow.Paint){var dc=NativeWindow.BeginPaint(window,out var paint);NativeWindow.EndPaint(window,ref paint);return 0;}
                if(message==0x0201){int x=(short)(lParam.ToInt64()&0xffff),y=(short)((lParam.ToInt64()>>16)&0xffff);host.QueueDiagnostic(()=>host.PickGpu(x,y));return 0;}
                return NativeWindow.Default(window,message,wParam,lParam);
            }
            if(message==NativeWindow.Command&&(wParam>>16)==0){host.Route((int)(wParam&0xffff));return 0;}
            if(message is NativeWindow.Timer or NativeWindow.WorkCompleted){host.Poll();return 0;}if(message==NativeWindow.Paint){host.Paint();return 0;}
            if(message==0x0005&&host.config.GpuDisplay){if(NativeWindow.ClientRect(window,out var rect)!=0)host.LayoutGpuView(rect.Right,rect.Bottom);return 0;}
            if(message==0x0318){host.Draw((nint)wParam);return 0;}if(message==NativeWindow.Destroy){NativeWindow.Quit(0);return 0;}
            if(message==0x0201)
            {int x=(short)(lParam.ToInt64()&0xffff),y=(short)((lParam.ToInt64()>>16)&0xffff);if(x>=10&&x<522&&y>=100&&y<612)host.QueueDiagnostic(()=>host.Pick(x,y));return 0;}
        }
        catch(Exception error){host.LastError=error.GetType().Name+":"+error.Message;host.playing=false;host.UpdateInspector();}
        return NativeWindow.Default(window,message,wParam,lParam);
    }
    private void Pick(int x,int y)
    {
        var frame=Accepted.Frame;if(frame is null)return;
        byte[] ids=Convert.FromBase64String(frame.ObjectIdsUInt32LittleEndianBase64);
        uint id=BinaryPrimitives.ReadUInt32LittleEndian(ids.AsSpan(((y-100)*frame.Height/512*frame.Width+(x-10)*frame.Width/512)*4));
        if(id!=0){selected=id;UpdateInspector();}
    }
    internal unsafe void MessageLoop()
    {
        // A high-resolution, one-shot wakeup reaches the next fixed Tick without WM_TIMER rounding.
        // UI input and Runner completion messages still wake the same owning thread immediately.
        using var wakeup=new Microsoft.Win32.SafeHandles.SafeWaitHandle(NativeWindow.CreateWakeup(0,null,2,0x001f0003),true);
        if(wakeup.IsInvalid)throw new GameException("DEV_UI_WAKEUP_CREATE");
        nint handle=wakeup.DangerousGetHandle();
        while(true)
        {
            while(NativeWindow.PeekMessage(out var message,0,0,0,1)!=0)
            {if(message.Id==0x0012)return;NativeWindow.Translate(ref message);NativeWindow.Dispatch(ref message);}
            Poll();
            bool schedule=automaticTicks&&playing&&pending is null&&CurrentView.RunMode=="playing"&&CurrentGameState.Phase=="playing";
            if(schedule)
            {
                var loop=OfferPlaybackSteps(AsyncGpu?Controller.Client.ScheduledView:CurrentView);
                // This only schedules an OS wakeup; integer Core credit decides
                // whether a fixed update is due, independent of wakeup rounding.
                long remaining=loop.PendingStepCount>0?1:Math.Max(1,(long)Math.Ceiling((1-loop.InterpolationAlpha)*Stopwatch.Frequency/loop.TickHz));
                long due=-Math.Max(1,(long)(((Int128)remaining*10_000_000+Stopwatch.Frequency-1)/Stopwatch.Frequency));
                if(NativeWindow.ArmWakeup(handle,in due,0,0,0,0)==0)throw new GameException("DEV_UI_WAKEUP_ARM");
            }
            uint result=NativeWindow.WaitForInput(schedule?1u:0u,schedule?&handle:null,uint.MaxValue,0x04ff,4);
            if(result==uint.MaxValue)throw new GameException("DEV_UI_WAKEUP_WAIT");
        }
    }
    internal void PumpMessages(){while(NativeWindow.PeekMessage(out var message,0,0,0,1)!=0){if(message.Id==0x0012)throw new GameException("DEV_UI_PROBE_CLOSED");NativeWindow.Translate(ref message);NativeWindow.Dispatch(ref message);}}
    public void Dispose(){if(disposed)return;disposed=true;playing=false;if(pending is not null){try{pending.GetAwaiter().GetResult();}catch{}}gpuControls.Clear();try{DrainAsyncGpuForClose();DisposeProbeAuthoring();RetireGpuPresenter();if(gpuWindow!=0){Hosts.Remove(gpuWindow);NativeWindow.DestroyWindow(gpuWindow);gpuWindow=0;}if(window!=0){NativeWindow.KillTimer(window,1);NativeWindow.DestroyWindow(window);Hosts.Remove(window);window=0;}NativeWindow.Unregister(className,module);}finally{try{nextController?.Dispose();nextController=null;}finally{Controller.Dispose();}}}
}
