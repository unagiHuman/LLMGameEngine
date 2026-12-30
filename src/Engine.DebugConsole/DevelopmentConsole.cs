using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;

namespace Engine.DebugConsole;

internal sealed record DevelopmentConsoleReport(string Status, string Scope, int ConsoleProcessId,
    string Runtime, bool Gpu, GameCheck[] Checks, DevelopmentBuildAttempt[] Builds, DevelopmentSwitch[] Switches,
    string[] Captures, string? Failure, string[] Unverified);
internal sealed record DevelopmentPairedState(long Tick,int OldProcessId,int ResumedProcessId,string OldSnapshot,string ResumedSnapshot,string? OldColorSha256,string? ResumedColorSha256);
internal static class DevelopmentConsole
{
    internal static int Run(string[] args)
    {
        bool waterProbe=false,renderThreadProbe=false,budgetPipelineProbe=false;
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool probe=false,cpu=false,realtimeProbe=false,longRealtimeProbe=false,textureProbe=false,gpuDisplay=false,gpuProbe=false,gpuPerformance=false,gpuProfile=false,gpuProfileLocal=false,gpuMemoryProbe=false,screenPipelineProbe=false,deferredPipelineProbe=false,deferredPerformanceProbe=false,probePipelineProbe=false,probeAuthoringProbe=false,probeBackgroundProbe=false,automaticGiProbe=false,atmosphereProbe=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu-recreate-consumer"){options["--gpu-recreate-consumer"]="true";continue;}
            if(args[i]=="--budget-pipeline-probe"){gpuDisplay=true;budgetPipelineProbe=true;continue;}
            if(args[i]=="--render-thread-console-probe"){gpuDisplay=true;renderThreadProbe=true;probe=true;continue;}
            if(args[i]=="--water-probe"){gpuDisplay=true;waterProbe=true;probe=true;continue;}
            if(args[i]=="--atmosphere-probe"){gpuDisplay=true;atmosphereProbe=true;continue;}
            if(args[i]=="--automatic-gi-probe"){gpuDisplay=true;automaticGiProbe=true;continue;}
            if(args[i]=="--probe-authoring-probe"){gpuDisplay=true;probeAuthoringProbe=true;continue;}
            if(args[i]=="--probe-background-probe"){gpuDisplay=true;probeBackgroundProbe=true;continue;}
            if(args[i]=="--probe-pipeline-probe"){gpuDisplay=true;probePipelineProbe=true;continue;}
            if(args[i]=="--probe-visibility-probe"){gpuDisplay=true;probePipelineProbe=true;continue;}
            if(args[i]=="--deferred-performance-probe"){gpuDisplay=true;deferredPerformanceProbe=true;continue;}
            if(args[i]=="--deferred-pipeline-probe"){gpuDisplay=true;screenPipelineProbe=true;deferredPipelineProbe=true;continue;}
            if(args[i]=="--screen-pipeline-probe"){gpuDisplay=true;screenPipelineProbe=true;continue;}if(args[i]=="--gpu-pipeline-memory-probe"){gpuDisplay=true;gpuMemoryProbe=true;continue;}if(args[i]=="--gpu-profile-local-buffers"){gpuProfileLocal=true;continue;}if(args[i]=="--gpu-game-view-profile"){gpuDisplay=true;gpuProfile=true;continue;}if(args[i]=="--gpu-game-view-performance"){gpuDisplay=true;gpuProbe=true;gpuPerformance=true;continue;}if(args[i]=="--gpu-game-view"){gpuDisplay=true;continue;}if(args[i]=="--gpu-game-view-probe"){gpuDisplay=true;gpuProbe=true;continue;}if(args[i]=="--game-development")continue;if(args[i]=="--probe"){probe=true;continue;}if(args[i]=="--realtime-probe"){realtimeProbe=true;continue;}if(args[i]=="--long-realtime-probe"){longRealtimeProbe=true;continue;}if(args[i]=="--texture-probe"){textureProbe=true;continue;}if(args[i]=="--cpu"){cpu=true;continue;}
            if(i+1>=args.Length||!new[]{"--root","--dotnet","--project","--runtime","--input","--closed-input","--shaders","--development-shaders","--output","--source-revision","--pipeline","--pipeline-input-bytes","--pipeline-probe","--pipeline-settings-probe","--pipeline-failure-probe","--gpu-present-contexts","--probe-file","--probe-baseline-file","--probe-pipeline-update","--visibility-file","--visibility-baseline-file","--probe-authoring","--automatic-gi","--atmosphere","--water","--pipeline-reload","--built-runner"}.Contains(args[i],StringComparer.Ordinal)||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!new[]{"--root","--dotnet","--project","--input","--shaders","--development-shaders","--output"}.All(options.ContainsKey))return 2;
        string runtime=options.GetValueOrDefault("--runtime","CoreCLR");if(runtime is not("CoreCLR" or "NativeAOT"))return 2;
        if(options.ContainsKey("--built-runner")&&!(renderThreadProbe||budgetPipelineProbe)||(renderThreadProbe||budgetPipelineProbe)&&(runtime!="CoreCLR"||cpu||!options.ContainsKey("--built-runner")||!options.ContainsKey("--pipeline")))return 2;
        int presentContexts=options.GetValueOrDefault("--gpu-present-contexts") switch{null=>0,"2"=>2,"3"=>3,_=>-1};
        if(presentContexts<0||presentContexts!=0&&(!gpuDisplay||cpu))return 2;
        if(options.ContainsKey("--probe-file")&&(!gpuDisplay||cpu||!options.ContainsKey("--pipeline")))return 2;
        if(options.ContainsKey("--visibility-file")&&!options.ContainsKey("--probe-file"))return 2;
        if(options.ContainsKey("--automatic-gi")&&(!gpuDisplay||cpu||!options.ContainsKey("--pipeline")))return 2;
        if(options.ContainsKey("--atmosphere")&&(!gpuDisplay||cpu||!options.ContainsKey("--pipeline")||options.ContainsKey("--automatic-gi")))return 2;
        if(atmosphereProbe&&!options.ContainsKey("--atmosphere"))return 2;
        if(options.ContainsKey("--water")&&(!gpuDisplay||cpu||!options.ContainsKey("--pipeline")||options.ContainsKey("--atmosphere")||options.ContainsKey("--automatic-gi")))return 2;
        if(waterProbe&&(!options.ContainsKey("--water")||!options.ContainsKey("--pipeline-settings-probe")))return 2;
        if(automaticGiProbe&&!options.ContainsKey("--automatic-gi"))return 2;
        if(options.ContainsKey("--probe-authoring")&&(!gpuDisplay||cpu||!options.ContainsKey("--pipeline")))return 2;
        if((probeAuthoringProbe||probeBackgroundProbe)&&!options.ContainsKey("--pipeline"))return 2;
        if(probePipelineProbe&&(!options.ContainsKey("--probe-file")||!options.ContainsKey("--probe-baseline-file")||!options.ContainsKey("--probe-pipeline-update")))return 2;
        if(probePipelineProbe&&options.ContainsKey("--visibility-file")&&!options.ContainsKey("--visibility-baseline-file"))return 2;
        if(args.Contains("--probe-visibility-probe",StringComparer.Ordinal)&&!options.ContainsKey("--visibility-file"))return 2;
        string output=Path.GetFullPath(options["--output"]);bool owned=false;string? failure=null;var checks=new List<GameCheck>();var captures=new List<string>();DevelopmentController? controller=null;DevelopmentController? dataController=null;
        var builds=new List<DevelopmentBuildAttempt>();var switches=new List<DevelopmentSwitch>();
        try
        {
            GameFormat.NewDirectory(output);owned=true;
            if(options.TryGetValue("--pipeline-input-bytes",out var inputBytes))Environment.SetEnvironmentVariable(DevRenderPipelineBudget.EnvironmentName,inputBytes);
            _=DevRenderPipelineBudget.InputBytes;
            var config=new DevelopmentConfiguration(Path.GetFullPath(options["--root"]),Path.GetFullPath(options["--dotnet"]),Path.GetFullPath(options["--project"]),runtime,
                Path.GetFullPath(options["--input"]),Path.GetFullPath(options["--shaders"]),Path.GetFullPath(options["--development-shaders"]),output,options.GetValueOrDefault("--source-revision","working-tree-preflight"),cpu){GpuDisplay=gpuDisplay,GpuPresentContexts=presentContexts,ReuseGpuConnection=!options.ContainsKey("--gpu-recreate-consumer"),AutomaticGi=options.TryGetValue("--automatic-gi",out var gi)?Path.GetFullPath(gi):null,Atmosphere=options.TryGetValue("--atmosphere",out var atmosphere)?Path.GetFullPath(atmosphere):null};
            config=config with{Water=options.TryGetValue("--water",out var water)?Path.GetFullPath(water):null,
                PipelineReloadPath=options.TryGetValue("--pipeline-reload",out var reload)?Path.GetFullPath(reload):waterProbe?Path.GetFullPath(options["--pipeline-settings-probe"]):renderThreadProbe?Path.GetFullPath(options["--pipeline"]):null,
                BuiltRunner=renderThreadProbe||budgetPipelineProbe?Path.GetFullPath(options["--built-runner"]):null};
            if(gpuDisplay&&cpu)throw new GameException("DEV_GPU_DISPLAY_REQUIRES_GPU");
            if(options.ContainsKey("--probe-file"))
            {
                var archive=Engine.Rendering.Vulkan.RenderPipelineArchive.LoadProbe(Engine.Rendering.Vulkan.RenderPipelineArchive.Read(options["--pipeline"],DevRenderPipelineBudget.InputBytes),DevRenderPipelineBudget.InputBytes);
                if((archive.Visibilities.Count>0)!=options.ContainsKey("--visibility-file"))throw new GameException("DEV_PROBE_VISIBILITY_PIPELINE_REQUIRED");
            }
            if(!output.StartsWith(config.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new GameException("DEV_CONSOLE_OUTPUT_WORKSPACE");
            if(gpuProbe||gpuProfile||gpuMemoryProbe||deferredPerformanceProbe||probeBackgroundProbe||automaticGiProbe||atmosphereProbe)config=DevelopmentLongRealtimeProbe.PrepareConfiguration(config);
            if(waterProbe||renderThreadProbe)config=DevelopmentLongRealtimeProbe.PrepareConfiguration(config);
            if(gpuProfileLocal&&!gpuProfile)throw new GameException("DEV_GPU_PROFILE_LOCAL_REQUIRES_PROFILE");
            if(gpuProfile){Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",Path.Combine(output,"timing"));Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LOCAL_BUFFERS",gpuProfileLocal?"1":null);Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LEGACY_BUFFERS",null);}
            if(deferredPerformanceProbe){Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",Path.Combine(output,"timing"));Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LOCAL_BUFFERS",null);Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LEGACY_BUFFERS",null);}
            if(longRealtimeProbe)config=DevelopmentLongRealtimeProbe.PrepareConfiguration(config);
            if(gpuMemoryProbe){Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY",null);Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LOCAL_BUFFERS",null);Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_LEGACY_BUFFERS",null);}
            controller=new(config);controller.Start().GetAwaiter().GetResult();
            if(budgetPipelineProbe)DevelopmentBudgetPipelineProbe.Run(controller,config,checks,captures,options["--pipeline"]);
            else if(renderThreadProbe)DevelopmentRenderThreadProbe.Run(controller,config,checks,captures,options["--pipeline"]);
            else if(waterProbe)DevelopmentWaterProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"),options.GetValueOrDefault("--pipeline-settings-probe"));
            else if(atmosphereProbe)DevelopmentAtmosphereProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"));
            else if(automaticGiProbe)DevelopmentAutomaticGiProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"));
            else if(probeBackgroundProbe)DevelopmentProbeBackgroundProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"),options.GetValueOrDefault("--probe-authoring"));
            else if(probeAuthoringProbe)DevelopmentProbeAuthoringProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"),options.GetValueOrDefault("--probe-authoring"));
            else if(probePipelineProbe)DevelopmentProbePipelineProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"),options.GetValueOrDefault("--probe-pipeline-update"),options.GetValueOrDefault("--probe-baseline-file"),options.GetValueOrDefault("--probe-file"),options.GetValueOrDefault("--visibility-baseline-file"),options.GetValueOrDefault("--visibility-file"));
            else if(deferredPerformanceProbe)DevelopmentDeferredPerformanceProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"));
            else if(screenPipelineProbe)DevelopmentScreenPipelineProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"),deferredPipelineProbe).GetAwaiter().GetResult();
            else if(gpuMemoryProbe)DevelopmentGpuPipelineMemoryProbe.Run(controller,config,checks,captures,options.GetValueOrDefault("--pipeline"));
            else if(gpuProfile)DevelopmentGpuFrameProfileProbe.Run(controller,config,checks,options.GetValueOrDefault("--pipeline"));
            else if(gpuProbe)DevelopmentGpuGameViewProbe.Run(controller,config,checks,captures,gpuPerformance,options.GetValueOrDefault("--pipeline"));
            else if(options.TryGetValue("--pipeline-probe",out string? pipelineProbe))DevelopmentPipelineProbe.Run(controller,config,pipelineProbe,options.GetValueOrDefault("--pipeline-settings-probe"),options.GetValueOrDefault("--pipeline-failure-probe"),checks,captures).GetAwaiter().GetResult();
            else if(textureProbe)DevelopmentTextureProbe.Run(controller,config,checks,captures).GetAwaiter().GetResult();
            else if(longRealtimeProbe) DevelopmentLongRealtimeProbe.Run(controller,config,checks,captures);
            else if(realtimeProbe) DevelopmentRealtimeProbe.Run(controller,config,checks,captures);
            else if(probe)
            {
                Probe(controller,config,checks,captures).GetAwaiter().GetResult();
                if(options.TryGetValue("--closed-input",out string? closed))
                {
                    string dataOutput=Path.Combine(output,"data-case");Directory.CreateDirectory(dataOutput);dataController=new(config with{Input=Path.GetFullPath(closed),Output=dataOutput});
                    dataController.Start().GetAwaiter().GetResult();DataProbe(dataController,checks).GetAwaiter().GetResult();builds.AddRange(dataController.Builds.Attempts);switches.AddRange(dataController.Switches);
                }
            }
            else {if(options.TryGetValue("--pipeline",out string? pipeline)){if(cpu)throw new GameException("DEV_PIPELINE_GPU_REQUIRED");var reply=controller.Client.Request("asset",asset:DevelopmentProbePipelineAssets.PipelineCandidate(Engine.Rendering.Vulkan.RenderPipelineArchive.Read(pipeline,DevRenderPipelineBudget.InputBytes),controller.Client.Accepted.Snapshot.State.RenderEpoch)).GetAwaiter().GetResult();if(reply.Status!="ok")throw new GameException(reply.Code??"DEV_PIPELINE_APPLY");}if(options.ContainsKey("--probe-file"))_=DevelopmentProbePipelineAssets.Archive(controller.Client.Accepted);using var host=new DevelopmentGameViewHost(config,controller,false,options.GetValueOrDefault("--probe-file"),options.GetValueOrDefault("--visibility-file"),options.GetValueOrDefault("--probe-authoring"));host.MessageLoop();if(host.LastError is not null)failure=host.LastError;}
            builds.AddRange(controller.Builds.Attempts);switches.AddRange(controller.Switches);
        }
        catch(Exception error){failure=error.GetType().Name+":"+error.Message;if(owned)File.WriteAllText(Path.Combine(output,"failure.log"),error.ToString(),DevelopmentFormat.Utf8);}
        finally {if(controller is not null&&builds.Count==0){builds.AddRange(controller.Builds.Attempts);switches.AddRange(controller.Switches);}dataController?.Dispose();controller?.Dispose();}
        string status=failure is null&&checks.All(c=>c.Passed)?budgetPipelineProbe||probe||realtimeProbe||longRealtimeProbe||textureProbe||gpuProbe||gpuProfile||gpuMemoryProbe||screenPipelineProbe||deferredPerformanceProbe||probePipelineProbe||probeAuthoringProbe||probeBackgroundProbe||automaticGiProbe||atmosphereProbe||options.ContainsKey("--pipeline-probe")?"passed":"closed":"failed";
        var report=new DevelopmentConsoleReport(status,"P6 public opt-in game development / actual separate process",Environment.ProcessId,runtime,!cpu,checks.ToArray(),builds.ToArray(),switches.ToArray(),captures.ToArray(),failure,
            ["Human-visible usability, physical input, DPI/accessibility and audibility remain unverified.","Windows x64 subset; other CPU/platform/GPU and general physics are unverified.","NativeAOT method update is unsupported; changes use real compile and process restore."]);
        string json=JsonSerializer.Serialize(report,DevelopmentConsoleJson.Default.DevelopmentConsoleReport);if(owned)File.WriteAllText(Path.Combine(output,"report.json"),json+"\n",DevelopmentFormat.Utf8);Console.WriteLine(json);return status is "passed" or "closed"?0:1;
    }
    private static void Check(List<GameCheck> checks,string name,bool passed,string detail)
    {checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_PROBE_"+name);}
    private static async Task<DevReply> Send(DevelopmentController controller,string action,List<GameCheck> checks,DevDataTransaction? transaction=null,string? undo=null,DevMethodCandidate? method=null,DevAssetCandidate? asset=null,bool reject=false)
    {var reply=await controller.Client.Request(action,transaction,undo,method,asset);Check(checks,action+"-"+controller.Client.ProcessId+"-"+reply.Sequence,reply.Status==(reject?"rejected":"ok"),reply.Code??"accepted");return reply;}
    private static string GameBytes(DevReply reply)=>JsonSerializer.Serialize(reply.Snapshot.State.Game,GameJson.Default.GameSave);
    private static async Task Prefix(DevelopmentController controller,List<GameCheck> checks,int ticks)
    {await Send(controller,"play",checks);await Send(controller,"pause",checks);for(int i=0;i<ticks;i++)await Send(controller,"step",checks);}
    private static async Task Probe(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,List<string> captures)
    {
        var client=controller.Client;Check(checks,"actual-separate-process",client.ProcessId!=Environment.ProcessId&&client.Accepted.ProcessId==client.ProcessId,"Observed real child PID and full Build files/host SHA.");
        await Send(controller,"step",checks,reject:true);await Prefix(controller,checks,64);
        var paused=client.Accepted;Check(checks,"prefix64-pending65",paused.Snapshot.State.Game.State is { Tick:64, PhysicsContract:SpherePhysics.Fixed50Contract, Body.Position.XRaw:-44667660 }&&paused.Snapshot.State.Game.Pending is [{Tick:65}],"Frozen open-input prefix retains next complete input frame.");
        await TransportProbe(controller,config,checks);
        for(int i=0;i<3;i++){var observed=await Send(controller,"snapshot",checks);Check(checks,"paused-hold-"+i,DevelopmentFormat.SnapshotJson(observed.Snapshot)==DevelopmentFormat.SnapshotJson(paused.Snapshot),"Diagnostics preserve full State and physical Tick.");}
        using(var peer=await controller.StartPeer(paused.Snapshot))
        {
            Check(checks,"same-source-peer-ready64-exact",peer.ProcessId!=client.ProcessId&&DevelopmentFormat.SnapshotJson(peer.Accepted.Snapshot)==DevelopmentFormat.SnapshotJson(paused.Snapshot),"Actual separate PID restored saved64 including pending65, journal and full tape.");
            var pairs=new List<DevelopmentPairedState>();
            for(int tick=65;tick<=103;tick++)
            {
                var old=await Send(controller,"step",checks);var resumed=await peer.Request("step");
                string first=DevelopmentFormat.SnapshotJson(old.Snapshot),second=DevelopmentFormat.SnapshotJson(resumed.Snapshot);
                Check(checks,"same-source-whole-suffix-pair-"+tick,first==second&&resumed.Status=="ok"&&old.Snapshot.State.Game.State.Tick==tick,"Full persisted State bytes match old/new actual PID under identical fixed command stream.");
                pairs.Add(new(tick,old.ProcessId,resumed.ProcessId,first,second,old.Frame?.Key.ColorSha256,resumed.Frame?.Key.ColorSha256));
            }
            File.WriteAllText(Path.Combine(config.Output,"paired-suffix.json"),JsonSerializer.Serialize(pairs.ToArray(),DevelopmentConsoleJson.Default.DevelopmentPairedStateArray)+"\n",DevelopmentFormat.Utf8);
        }
        var same=await controller.Rebuild(null,"exact");Check(checks,"same-source-actual-new-pid-exact-restore",same.Status=="passed"&&same.OldProcessId!=same.NewProcessId&&same.BeforeSnapshotSha256==same.AfterSnapshotSha256,same.Diagnostic??"Full State restored after paired suffix.");
        Check(checks,"old-goal103",controller.Client.Accepted.Snapshot.State.Game is
            {State:{Tick:103,Phase:"goal",InputCursor:103,InputSequence:2,HeldDriveRaw:4294967296,Body.Position.XRaw:12970801235},Pending:[]},
            "Restored default 50 Hz goal3 stops before release113.");
        await Send(controller,"reset",checks);await Prefix(controller,checks,64);string beforeGame=GameBytes(controller.Client.Accepted);int beforePid=controller.Client.ProcessId;
        if(config.Runtime=="CoreCLR")
        {
            var hot=await Send(controller,"method",checks,method:DevelopmentGameViewHost.Method(controller.Client.Accepted.Snapshot.State.CodeEpoch));
            Check(checks,"real-method-same-pid-game-held",hot.ProcessId==beforePid&&hot.CodeUpdate is{Applied:true,Generation:1}&&GameBytes(hot)==beforeGame&&hot.Snapshot.State.CodeEpoch==2&&hot.Snapshot.State.SimEpoch==2,"Actual MetadataUpdater delta, unchanged MVID process and full physical GameSave.");
            byte[] broken=DevelopmentFormat.Utf8.GetBytes("public static class ReloadGameplay { public static long Step(long a,long b) => ; }\n");
            string held=hot.StateSha256;var bad=await Send(controller,"method",checks,method:new(Convert.ToBase64String(broken),GameFormat.Hash(broken),2,"invalid compiler candidate"),reject:true);
            Check(checks,"actual-method-compile-failure-held",bad.CodeUpdate is{Applied:false}&&bad.CodeUpdate.Diagnostics.Length>0&&bad.StateSha256==held,"Actual candidate compiler failure leaves same live module/State/frame.");
            byte[] unsupportedSource=DevelopmentFormat.Utf8.GetBytes("public static class ReloadGameplay { public static long Step(long a,long b) => a >= 21474836480L ? 1L : 0L; }\n");
            var unsupportedShape=await Send(controller,"method",checks,method:new(Convert.ToBase64String(unsupportedSource),GameFormat.Hash(unsupportedSource),2,"unsupported valid source"),reject:true);
            Check(checks,"unsupported-method-rebuild-guidance-held",unsupportedShape.CodeUpdate is{Classification:"unsupported",Applied:false}&&unsupportedShape.CodeUpdate.NextAction.Contains("rebuild",StringComparison.OrdinalIgnoreCase)&&unsupportedShape.StateSha256==held,"Actual successful candidate PE compile followed by unsupported-body policy, no live delta.");
            var hotRestart=await controller.Rebuild(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold),"exact");
            Check(checks,"hot-to-actual-compiled4-exact-restart",hotRestart.Status=="passed"&&hotRestart.BeforeSnapshotSha256==hotRestart.AfterSnapshotSha256&&controller.Client.Accepted.SourceIdentity.GoalCompiledSourceSha256==controller.Client.Accepted.Snapshot.State.Goal.ActiveSourceSha256&&controller.Client.Accepted.Snapshot.State.Goal.CompiledSourceSha256!=controller.Client.Accepted.SourceIdentity.GoalCompiledSourceSha256,hotRestart.Diagnostic??"Snapshot lineage3 remains distinct from actual rebuilt4 Source receipt.");
        }
        else
        {
            string held=controller.Client.Accepted.StateSha256;var unsupported=await Send(controller,"method",checks,method:DevelopmentGameViewHost.Method(1),reject:true);
            Check(checks,"native-method-explicit-unsupported",unsupported.Code=="DEV_METHOD_UNSUPPORTED_RUNTIME"&&unsupported.StateSha256==held,"NativeAOT has no dynamic method update claim.");
            var changed=await controller.Rebuild(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold),"code-change");
            Check(checks,"native-actual-compiled4-code-change",changed.Status=="passed"&&GameBytes(controller.Client.Accepted)==beforeGame&&controller.Client.Accepted.Snapshot.State.CodeEpoch==2&&controller.Client.ProcessId!=beforePid,changed.Diagnostic??"Actual NativeAOT publish of changed Source, new executable PID and single Code branch.");
        }
        string hold=controller.Client.Accepted.StateSha256;string holdSnapshot=DevelopmentFormat.SnapshotJson(controller.Client.Accepted.Snapshot);string holdFrame=JsonSerializer.Serialize(controller.Client.Accepted.Frame,DevelopmentJson.Default.DevFrameBundle);int livePid=controller.Client.ProcessId;var failed=await controller.Rebuild("public static class ReloadGameplay { broken syntax }","exact");
        Check(checks,"real-rebuild-failure-old-process-held",failed.Status=="failed"&&controller.Client.ProcessId==livePid&&!controller.Client.Exited&&controller.Client.Accepted.StateSha256==hold,failed.Diagnostic??"Expected compile failure.");
        var afterCompileFailure=await Send(controller,"snapshot",checks);
        Check(checks,"real-rebuild-failure-old-live-reply-held",afterCompileFailure.ProcessId==livePid&&DevelopmentFormat.SnapshotJson(afterCompileFailure.Snapshot)==holdSnapshot&&JsonSerializer.Serialize(afterCompileFailure.Frame,DevelopmentJson.Default.DevFrameBundle)==holdFrame,"Actual old PID replied after compile failure with full Snapshot and cached GPU frame bytes unchanged.");
        var incompatible=DevelopmentFormat.Seal(controller.Client.Accepted.Snapshot.State with{ContractId="unsupported-migration-control"});
        var restoreFailure=await controller.Rebuild(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold),"exact",incompatible);
        Check(checks,"actual-candidate-restore-failure-old-held",restoreFailure.Status=="failed"&&controller.Client.ProcessId==livePid&&!controller.Client.Exited&&controller.Client.Accepted.StateSha256==hold,restoreFailure.Diagnostic??"Actual new PID rejected incompatible self-hashed full snapshot before Ready.");
        var afterRestoreFailure=await Send(controller,"snapshot",checks);
        Check(checks,"actual-candidate-restore-failure-old-live-reply-held",afterRestoreFailure.ProcessId==livePid&&DevelopmentFormat.SnapshotJson(afterRestoreFailure.Snapshot)==holdSnapshot&&JsonSerializer.Serialize(afterRestoreFailure.Frame,DevelopmentJson.Default.DevFrameBundle)==holdFrame,"Actual old PID replied after candidate restore failure with full Snapshot and cached GPU frame bytes unchanged.");
        var journal=controller.Client.Accepted.Snapshot.State.CommandJournal;
        string DifferentHash(string hash)=>(hash[0]=='0'?"1":"0")+hash[1..];
        DevCommandRecord[] chain=[..journal];chain[1]=chain[1] with{BeforeGameStateSha256=DifferentHash(chain[1].BeforeGameStateSha256)};
        DevCommandRecord[] frontier=[..journal];frontier[^1]=frontier[^1] with{AfterGameStateSha256=DifferentHash(frontier[^1].AfterGameStateSha256)};
        DevCommandRecord[] boundary=[..journal];int firstStep=Array.FindIndex(boundary,row=>row.Action=="step");boundary[firstStep]=boundary[firstStep] with{AppliedTick=boundary[firstStep].AppliedTick+1};
        int firstPause=Array.FindIndex(journal,row=>row.Action=="pause");var missingPause=journal.Where((_,index)=>index!=firstPause).Select((row,index)=>row with{Ordinal=index+1L}).ToArray();
        foreach(var control in new[]{(Name:"chain",Code:"DEV_COMMAND_CHAIN",Rows:chain),(Name:"frontier",Code:"DEV_COMMAND_FRONTIER",Rows:frontier),(Name:"tick",Code:"DEV_COMMAND_TICK",Rows:boundary),(Name:"run-mode",Code:"DEV_COMMAND_RUN_MODE",Rows:missingPause)})
        {
            var candidate=DevelopmentFormat.Seal(controller.Client.Accepted.Snapshot.State with{CommandJournal=control.Rows});
            var failure=await controller.Rebuild(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold),"exact",candidate);
            string rejectedConnection=Directory.EnumerateDirectories(config.Output,"connection-*").Order(StringComparer.Ordinal).Last();
            string diagnostic=File.ReadAllText(Path.Combine(rejectedConnection,"runner.stderr.log"),DevelopmentFormat.Utf8).Trim();
            var alive=await Send(controller,"snapshot",checks);
            Check(checks,"actual-self-hashed-journal-rejected-"+control.Name,failure.Status=="failed"&&diagnostic==control.Code&&alive.ProcessId==livePid&&DevelopmentFormat.SnapshotJson(alive.Snapshot)==holdSnapshot&&JsonSerializer.Serialize(alive.Frame,DevelopmentJson.Default.DevFrameBundle)==holdFrame,"Actual candidate PID rejected semantic history corruption before Ready; old PID replied with complete Snapshot and all cached GPU bytes held.");
        }
        var heldState=controller.Client.Accepted.Snapshot.State;string gameHash=GameFormat.Hash(GameFormat.Canonical(heldState.Game.State));
        var readyDifferent=DevelopmentFormat.Seal(heldState with{RunMode="playing",CommandJournal=[..heldState.CommandJournal,new(heldState.CommandJournal.Length+1L,"play","play",heldState.Game.State.Tick,gameHash,gameHash,"{}")]});
        var postReadyFailure=await controller.Rebuild(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold),"exact",readyDifferent);
        string discardedConnection=Directory.EnumerateDirectories(config.Output,"connection-*").Order(StringComparer.Ordinal).Last();
        var afterDiscard=await Send(controller,"snapshot",checks);
        Check(checks,"actual-ready-different-snapshot-discarded-old-held",postReadyFailure.Status=="failed"&&postReadyFailure.NewProcessId==0&&postReadyFailure.BeforeSnapshotSha256==postReadyFailure.AfterSnapshotSha256&&postReadyFailure.Diagnostic!.Contains("DEV_SWITCH_EXACT_STATE",StringComparison.Ordinal)&&File.Exists(Path.Combine(discardedConnection,"ready-observation.json"))&&afterDiscard.ProcessId==livePid&&DevelopmentFormat.SnapshotJson(afterDiscard.Snapshot)==holdSnapshot&&JsonSerializer.Serialize(afterDiscard.Frame,DevelopmentJson.Default.DevFrameBundle)==holdFrame,"Actual valid candidate reached Ready then failed old-state binding; candidate PID remains in launch/ready/shutdown, while failed switch and real old reply retain the accepted pair.");
        // The new rule crosses x=3 at 103, coasts after release113 and first reaches x=4 at 116.
        for(int tick=65;tick<=116;tick++)
        {
            var game=(await Send(controller,"step",checks)).Snapshot.State.Game;
            long? expected=tick switch {65=>202722457,103=>12970801235,112=>16063177687,113=>16406775071,115=>17093969839,116=>17437567223,_=>null};
            if(expected is not null)
                Check(checks,"goal4-raw-"+tick,game.State.Tick==tick&&game.State.Body.Position.XRaw==expected&&game.State.Phase==(tick==116?"goal":"playing"),"50 Hz Q32 position with the new compiled goal rule.");
            if(tick==112)
                Check(checks,"release-pending113",game.State is {InputSequence:2,HeldDriveRaw:4294967296}&&game.Pending is [{Tick:113,Events.Length:1}],"Release must still be queued.");
            if(tick==113)
                Check(checks,"release-consumed113",game.State is {InputSequence:3,HeldDriveRaw:0}&&game.Pending is [{Tick:114}],"Release changes held input without stopping the sphere.");
        }
        Check(checks,"goal4-release-and-cursor116",controller.Client.Accepted.Snapshot.State.Game is {State:{InputCursor:116,InputSequence:3,HeldDriveRaw:0},Pending:[]},"No queued input after goal4.");
        string restartSnapshot=DevelopmentFormat.SnapshotJson(controller.Client.Accepted.Snapshot);
        for(int cycle=0;cycle<52;cycle++)
        {
            int retiredPid=controller.Client.ProcessId;var switched=await controller.Rebuild(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold),"exact");
            Check(checks,"same-state-restart-cycle-"+cycle,switched.Status=="passed"&&switched.NewProcessId!=retiredPid&&DevelopmentFormat.SnapshotJson(controller.Client.Accepted.Snapshot)==restartSnapshot,switched.Diagnostic??"52 actual new-PID exact restores of full goal116 State; first20 warm operations and32 measured restore/switch operations. Actual build/cache timing stays separate.");
        }
        if(!config.Cpu)
        {
            await Send(controller,"reset",checks);await Prefix(controller,checks,64);await AssetProbe(controller,config,checks);
            if(config.Runtime=="CoreCLR")
            {
                string gameHeld=GameBytes(controller.Client.Accepted);
                for(int cycle=0;cycle<52;cycle++)
                {string source=DevelopmentGoalSource.Create(cycle%2==0?DevelopmentGoalSource.DefaultThreshold:DevelopmentGoalSource.ChangedThreshold);byte[] bytes=DevelopmentFormat.Utf8.GetBytes(source);var changed=await Send(controller,"method",checks,method:new(Convert.ToBase64String(bytes),GameFormat.Hash(bytes),controller.Client.Accepted.Snapshot.State.CodeEpoch,"fixed rule cycle "+cycle));Check(checks,"method-cycle-game-held-"+cycle,GameBytes(changed)==gameHeld&&changed.CodeUpdate is{Applied:true},"52 actual method exchanges: first20 warm operations and32 measured operations; same physical State.");}
            }
            using var host=new DevelopmentGameViewHost(config,controller,true);
            host.Click(DevelopmentGameViewHost.PlayId);host.WaitPending();host.RebuildForProbe("public static class ReloadGameplay { broken syntax }");bool failedUiBuild=false;try{host.WaitPending();}catch(GameException){failedUiBuild=true;}
            Check(checks,"native-failed-rebuild-publishes-valid-paused-pair",failedUiBuild&&host.LastError is not null&&host.Accepted.Snapshot.State.RunMode=="paused"&&DevelopmentFormat.SnapshotJson(host.Accepted.Snapshot)==DevelopmentFormat.SnapshotJson(controller.Client.Accepted.Snapshot)&&JsonSerializer.Serialize(host.Accepted.Frame,DevelopmentJson.Default.DevFrameBundle)==JsonSerializer.Serialize(controller.Client.Accepted.Frame,DevelopmentJson.Default.DevFrameBundle),"Actual native timer completion publishes the validated pause performed before failed compile; diagnostic remains visible and the current full State/frame stay together.");
            host.Click(DevelopmentGameViewHost.PauseId);long uiTick=host.Accepted.Snapshot.State.Game.State.Tick;host.TimerMessage();host.TimerMessage();
            Check(checks,"native-play-pause-timers-hold",uiTick==64&&host.Accepted.Snapshot.State.RunMode=="paused","Real Play/Pause controls and paused timer messages preserve Tick64.");
            host.Click(DevelopmentGameViewHost.StepId);Check(checks,"native-step-exact65",host.Accepted.Snapshot.State.Game.State.Tick==65,"Actual Step WM_COMMAND advances exactly one recorded input/Physics tick.");
            host.Click(DevelopmentGameViewHost.GateId);Check(checks,"native-data-gate-applied",!host.Accepted.Snapshot.State.RuntimeScene.Boxes.Single().Enabled,"Real Inspector gate transaction applied at nonadvancing boundary65.");
            host.Click(DevelopmentGameViewHost.UndoId);Check(checks,"native-data-undo-applied",host.Accepted.Snapshot.State.RuntimeScene.Boxes.Single().Enabled&&host.Accepted.Snapshot.State.PendingData.Length==0,"Real Undo button derives and applies inverse while paused.");
            host.Click(DevelopmentGameViewHost.ResetId);Check(checks,"native-reset-edited-state0",host.Accepted.Snapshot.State.Game.State is{Tick:0,Phase:"title"},"Actual Reset button restores authoring Scene and defaults.");
            string full=host.Accepted.StateSha256;int count=controller.Client.Exchanges.Count;
            host.Click(DevelopmentGameViewHost.SelectSphereId);host.Click(DevelopmentGameViewHost.SourceId);host.Click(DevelopmentGameViewHost.SelectGoalId);host.Click(DevelopmentGameViewHost.SourceId);host.Click(DevelopmentGameViewHost.CaptureId);
            Check(checks,"native-controls-source-capture-cache-hold",host.HasNativeWindow&&host.ControlCount==23&&controller.Client.Exchanges.Count==count&&host.Accepted.StateSha256==full&&host.SourceText.Contains("17179869184L",StringComparison.Ordinal)&&host.InspectorText.Contains("RenderGraph / Profiler",StringComparison.Ordinal),"Real HWND/WM_COMMAND, actual verified source, Inspector/pass packets and immutable accepted GPU frame.");
            captures.AddRange(host.Captures);host.PaintMessage();Check(checks,"native-real-gdi-canvas",host.PaintCalls>0&&host.GdiScanlines>0,"Real GPU pixels drawn through native GDI DC.");
            host.Click(DevelopmentGameViewHost.KillId);host.Click(DevelopmentGameViewHost.PingId);Check(checks,"console-survives-runner-stop",host.PingCount==1&&host.Accepted.StateSha256==full&&controller.Client.Exited,"Last accepted full pair retained after actual process termination.");
            host.Click(DevelopmentGameViewHost.RestartId);Check(checks,"native-control-restart-exact",!controller.Client.Exited&&host.Accepted.StateSha256==full,"Actual Restart button restores saved whole State and GPU contract into new PID.");
            // Host owns the controller; its disposal occurs only after all final operations above.
        }
    }
    private static async Task DataProbe(DevelopmentController controller,List<GameCheck> checks)
    {
        await Prefix(controller,checks,32);var tx=new DevDataTransaction("66000000-0000-4000-8000-000000000001",0,"frozen gate disable",[new("65000000-0000-4000-8000-000000000002",4,"bool",false)]);
        await Send(controller,"queueData",checks,transaction:tx);var applied=await Send(controller,"step",checks);Check(checks,"data-applied33",applied.Transactions is[{AppliedTick:33,BeforeRevision:0,AfterRevision:1}],"Whole transaction and physical step share advanced boundary33.");
        for(int i=34;i<=40;i++)await Send(controller,"step",checks);await Send(controller,"undo",checks,undo:tx.TxId);var inverse=await Send(controller,"step",checks);
        Check(checks,"frozen-deterministic-inverse41",inverse.Transactions is[{TxId:"6d77dee8-77cb-8e1b-aba7-c15e27099cca",AppliedTick:41,AfterRevision:2}],"Independent pre-test inverse derivation, no random transaction identity.");
        for(int i=42;i<=64;i++)await Send(controller,"step",checks);var current=controller.Client.Accepted;string held=current.StateSha256;
        var bad=tx with{TxId="66000000-0000-4000-8000-000000000003",ExpectedRevision=2,Changes=[new("65000000-0000-4000-8000-000000000002",4,"bool",null,"2")]};
        var rejected=await Send(controller,"queueData",checks,transaction:bad,reject:true);Check(checks,"invalid-bool-whole-hold",rejected.StateSha256==held,"Raw2 cannot masquerade as bool; old State and frame remain exact.");
        DevDataTransaction Negative(string id,DevFieldChange[] changes,long revision=2,string reason="frozen invalid candidate")=>new(id,revision,reason,changes);
        var negatives=new[]{
            Negative("66000000-0000-4000-8000-000000000011",[new("65000000-0000-4000-8000-000000000002",99,"bool",false)]),
            Negative("66000000-0000-4000-8000-000000000012",[new("65000000-0000-4000-8000-000000000005",4,"bool",false)]),
            Negative("66000000-0000-4000-8000-000000000013",[new("65000000-0000-4000-8000-000000000002",4,"bool",false),new("65000000-0000-4000-8000-000000000002",4,"bool",true)]),
            Negative("66000000-0000-4000-8000-000000000014",[new("65000000-0000-4000-8000-000000000002",4,"bool",false)],1),
            tx with{ExpectedRevision=2},
            Negative("66000000-0000-4000-8000-000000000016",[new("65000000-0000-4000-8000-000000000002",4,"bool",false),new("65000000-0000-4000-8000-000000000099",4,"bool",false)]),
            Negative("66000000-0000-4000-8000-000000000017",[new("65000000-0000-4000-8000-000000000002",4,"bool",false)],long.MaxValue),
            Negative("66000000-0000-4000-8000-000000000018",[new("65000000-0000-4000-8000-000000000002",4,"bool",false)],2,"bad\nreason")};
        foreach(var negative in negatives){var response=await Send(controller,"queueData",checks,transaction:negative,reject:true);Check(checks,"invalid-data-full-hold-"+negative.TxId,response.StateSha256==held,"Wrong target/field/duplicate/revision/transaction/partial batch/overflow/control reason rejects whole candidate.");}
        var stale=await Send(controller,"undo",checks,undo:tx.TxId,reject:true);Check(checks,"stale-inverse-whole-hold",stale.StateSha256==held,"Original revision1 transaction cannot be undone after inverse revision2.");
        var disable=tx with{TxId="66000000-0000-4000-8000-000000000004",ExpectedRevision=2};await Send(controller,"queueData",checks,transaction:disable);var effect=await Send(controller,"step",checks);
        Check(checks,"data-disabled65-real-physics",effect.Snapshot.State.Game.State.Body.Position.XRaw==-2133739753&&effect.Snapshot.State.Game.State.Body.Velocity.XRaw==687194768,"Historical gate contact retained for candidate validation; disabled gate changes actual physics.");
        string disabled=effect.StateSha256;var overlap=await Send(controller,"undo",checks,undo:disable.TxId,reject:true);Check(checks,"overlap-undo-no-partial-state",overlap.StateSha256==disabled,"Re-enabling intersecting collider rejects before whole publication.");
        for(int tick=66;tick<=120;tick++)await Send(controller,"step",checks);
        Check(checks,"disabled-goal120",controller.Client.Accepted.Snapshot.State.Game is
            {State:{Tick:120,Phase:"goal",InputCursor:120,InputSequence:2,HeldDriveRaw:0,Body.Position.XRaw:12970801232},Pending:[]},
            "50 Hz acceleration from rest at the disabled gate reaches goal3 at 120.");
        await Send(controller,"reset",checks);Check(checks,"reset-edited-scene-defaults",controller.Client.Accepted.Snapshot.State.Game.State is{Tick:0,InputCursor:0,InputSequence:0,UiSequence:0,Phase:"title",HeldDriveRaw:0}&&controller.Client.Accepted.Snapshot.State.Game.Pending.Length==0&&controller.Client.Accepted.Snapshot.State.PendingData.Length==0&&controller.Client.Accepted.Snapshot.State.RuntimeScene.Boxes.Single().Enabled,"Explicit reset restores saved authoring Scene and default settings, retaining complete journal and tape.");
        for(int cycle=0;cycle<52;cycle++)
        {
            var state=controller.Client.Accepted.Snapshot.State;var transaction=new DevDataTransaction(Guid.NewGuid().ToString("D"),state.DataRevision,"fixed gate cycle "+cycle,[new("65000000-0000-4000-8000-000000000002",4,"bool",cycle%2==1)]);
            await Send(controller,"queueData",checks,transaction:transaction);var result=await Send(controller,"applyData",checks);Check(checks,"data-cycle-boundary0-"+cycle,result.Snapshot.State.Game.State.Tick==0&&result.Transactions is[{AppliedTick:0,Applied:true}],"52 whole Data publications at paused title boundary0; warm20/measured32; no implicit Tick advancement.");
        }
    }
    private static async Task AssetProbe(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks)
    {
        DevAssetCandidate Candidate(string kind,string id,byte[] bytes,string? source=null)=>new(Guid.NewGuid().ToString("D"),kind,id,1,source??GameFormat.Hash(bytes),GameFormat.Hash(bytes),bytes.Length,"frozen Console GPU subset",Convert.ToBase64String(bytes),controller.Client.Accepted.Snapshot.State.RenderEpoch,"frozen asset reload");
        async Task<DevReply> Reload(string kind,string id,byte[] bytes,string? source=null)=>await Send(controller,"asset",checks,asset:Candidate(kind,id,bytes,source));
        var old=controller.Client.Accepted;string game=GameBytes(old);long epoch=old.Snapshot.State.RenderEpoch;
        byte[] quadA=ForwardReloadPayload.EncodeMesh(ForwardReloadPayload.FixtureQuad("game-sphere",1));await Reload("mesh","game-sphere",quadA);
        byte[] quadB=ForwardReloadPayload.EncodeMesh(ForwardReloadPayload.FixtureQuad("game-sphere",.75f));var mesh=await Reload("mesh","game-sphere",quadB);
        Check(checks,"mesh-real-image-and-render-only",mesh.Frame!.Key.ObjectIdsSha256!=old.Frame!.Key.ObjectIdsSha256&&mesh.Snapshot.State.RenderEpoch==epoch+2&&GameBytes(mesh)==game&&mesh.Snapshot.State.CodeEpoch==old.Snapshot.State.CodeEpoch&&mesh.Snapshot.State.SimEpoch==old.Snapshot.State.SimEpoch,"Actual native mesh replacement changes raster geometry, Physics/Code/Sim held.");
        var a=await Reload("texture","gltf-material-0",[32,96,224,255]);var b=await Reload("texture","gltf-material-0",[224,64,32,255]);
        Check(checks,"texture-real-color-depth-id-held",a.Frame!.Key.ColorSha256!=b.Frame!.Key.ColorSha256&&a.Frame.Key.DepthSha256==b.Frame.Key.DepthSha256&&a.Frame.Key.ObjectIdsSha256==b.Frame.Key.ObjectIdsSha256&&GameBytes(b)==game,"Frozen opaque one-texel A/B affects shading while geometry/depth remain exact.");
        byte[] shader=File.ReadAllBytes(Path.Combine(config.DevelopmentShaders,"forward-swap-rb.payload.json"));var swap=await Reload("forward-fragment","forward-fragment",shader,ForwardReloadPayload.SwapSourceSha256);
        byte[] pixels=Convert.FromBase64String(b.Frame!.ColorRgbaBase64),changed=Convert.FromBase64String(swap.Frame!.ColorRgbaBase64),ids=Convert.FromBase64String(b.Frame.ObjectIdsUInt32LittleEndianBase64);bool channels=true;for(int i=0;i<pixels.Length;i+=4){bool background=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(ids.AsSpan(i))==0;channels&=background?pixels.AsSpan(i,4).SequenceEqual(changed.AsSpan(i,4)):Math.Abs(pixels[i]-changed[i+2])<=8&&Math.Abs(pixels[i+2]-changed[i])<=8&&Math.Abs(pixels[i+1]-changed[i+1])<=8;}
        Check(checks,"actual-pinned-shader-rb-and-depth-id-held",channels&&swap.Frame.Key.ColorSha256!=b.Frame.Key.ColorSha256&&swap.Frame.Key.DepthSha256==b.Frame.Key.DepthSha256&&swap.Frame.Key.ObjectIdsSha256==b.Frame.Key.ObjectIdsSha256,"Real compiled fragment exchanges encoded R/B within frozen8 tolerance.");
        string held=swap.StateSha256;var bad=Candidate("mesh","game-sphere",[0,1,2,3]);var reject=await Send(controller,"asset",checks,asset:bad,reject:true);
        Check(checks,"invalid-asset-old-all-planes-held",reject.StateSha256==held&&JsonSerializer.Serialize(reject.Frame,DevelopmentJson.Default.DevFrameBundle)==JsonSerializer.Serialize(swap.Frame,DevelopmentJson.Default.DevFrameBundle),"Candidate rejected before allocation/publication; entire accepted frame retained.");
        var fragment=DevelopmentFormat.Parse(shader,ForwardReloadJson.Default.ForwardFragmentPayload);byte[] spirv=Convert.FromBase64String(fragment.SpirvBase64);spirv[^4]^=1;
        byte[] invalidSpirv=JsonSerializer.SerializeToUtf8Bytes(fragment with{SpirvBase64=Convert.ToBase64String(spirv),SpirvSha256=GameFormat.Hash(spirv)},ForwardReloadJson.Default.ForwardFragmentPayload);
        string reflection=fragment.ReflectionJson+" ";byte[] invalidReflection=JsonSerializer.SerializeToUtf8Bytes(fragment with{ReflectionJson=reflection,ReflectionSha256=GameFormat.Hash(reflection)},ForwardReloadJson.Default.ForwardFragmentPayload);
        foreach(var candidate in new[]{Candidate("texture","gltf-material-0",[32,96,224,0]),Candidate("forward-fragment","forward-fragment",invalidSpirv,ForwardReloadPayload.SwapSourceSha256),Candidate("forward-fragment","forward-fragment",invalidReflection,ForwardReloadPayload.SwapSourceSha256)})
        {var failed=await Send(controller,"asset",checks,asset:candidate,reject:true);Check(checks,"invalid-gpu-full-pair-held-"+candidate.TxId,failed.StateSha256==held&&JsonSerializer.Serialize(failed.Frame,DevelopmentJson.Default.DevFrameBundle)==JsonSerializer.Serialize(swap.Frame,DevelopmentJson.Default.DevFrameBundle),"Opaque texture / independently rehashed unknown SPIR-V / rehashed reflection rejected with all old pixels and native observations held.");}
        var start=new ProcessStartInfo("pwsh"){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=config.Root,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string argument in new[]{"-NoProfile","-File",Path.Combine(config.Root,"eng","build-development-shaders.ps1"),"-InvalidOnly","-OutputDirectory",Path.Combine(config.Output,"live-invalid-slang")})start.ArgumentList.Add(argument);
        using(var compiler=Process.Start(start)??throw new GameException("DEV_SHADER_CONTROL_START"))
        {var stdout=compiler.StandardOutput.ReadToEndAsync();var stderr=compiler.StandardError.ReadToEndAsync();await compiler.WaitForExitAsync();File.WriteAllText(Path.Combine(config.Output,"live-invalid-slang.stdout.log"),await stdout,DevelopmentFormat.Utf8);File.WriteAllText(Path.Combine(config.Output,"live-invalid-slang.stderr.log"),await stderr,DevelopmentFormat.Utf8);Check(checks,"actual-slang-failure-no-candidate-old-held",compiler.ExitCode==0&&controller.Client.Accepted.StateSha256==held,"Real fixed compiler rejects invalid source and emits no upload candidate while original Runner/full State/all pixels remain accepted.");}
        byte[] originalShader=File.ReadAllBytes(Path.Combine(config.DevelopmentShaders,"forward-original.payload.json"));var original=await Reload("forward-fragment","forward-fragment",originalShader,ForwardReloadPayload.OriginalSourceSha256);
        using var baselineObservation=JsonDocument.Parse(original.AssetUpdate!.RetirementObservationJson);var baseline=baselineObservation.RootElement.GetProperty("resources");long live=baseline.GetProperty("live").GetInt64(),allocation=baseline.GetProperty("allocationBytes").GetInt64();
        for(int cycle=0;cycle<52;cycle++)
        {
            var active=controller.Client.Accepted.Snapshot.State.Visual.Assets;
            byte[] texture=active.Single(a=>a.Kind=="texture"&&a.StableId=="gltf-material-0").CookedSha256==GameFormat.Hash(new byte[]{32,96,224,255})?[224,64,32,255]:[32,96,224,255];
            byte[] geometry=active.Single(a=>a.Kind=="mesh"&&a.StableId=="game-sphere").CookedSha256==GameFormat.Hash(quadA)?quadB:quadA;
            bool useOriginal=active.Single(a=>a.Kind=="forward-fragment").SourceSha256!=ForwardReloadPayload.OriginalSourceSha256;
            DevReply result=(cycle%3) switch{0=>await Reload("texture","gltf-material-0",texture),1=>await Reload("mesh","game-sphere",geometry),_=>await Reload("forward-fragment","forward-fragment",useOriginal?originalShader:shader,useOriginal?ForwardReloadPayload.OriginalSourceSha256:ForwardReloadPayload.SwapSourceSha256)};
            using var observed=JsonDocument.Parse(result.AssetUpdate!.RetirementObservationJson);var resources=observed.RootElement.GetProperty("resources");Check(checks,"native-resources-bounded-cycle-"+cycle,resources.GetProperty("live").GetInt64()==live&&resources.GetProperty("allocationBytes").GetInt64()==allocation&&GameBytes(result)==game,"Actual native handle/live allocation plateau over52 replacements; warm20/measured32 asset operations.");
        }
        using var obs=JsonDocument.Parse(swap.AssetUpdate!.RetirementObservationJson);var root=obs.RootElement;Check(checks,"actual-fence-before-native-retirement",root.GetProperty("retired").EnumerateArray().All(r=>r.GetProperty("destroyed").GetBoolean()&&r.GetProperty("lastUseSerial").GetInt64()<=r.GetProperty("completedSerial").GetInt64()),"Native resource handles and actual completed submission/fence precede retirement.");
    }
    private static async Task TransportProbe(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks)
    {
        var client=controller.Client;var before=client.Accepted;string held=before.StateSha256;
        var candidates=new[]{before with{RunId=Guid.NewGuid().ToString("D")},before with{ProcessId=before.ProcessId+1},before with{Sequence=before.Sequence-1},before with{Sequence=before.Sequence+1},
            before with{StateSha256=new string('0',64)},before with{BuildIdentity=before.BuildIdentity with{BuildHash=new string('0',64)}},before with{SourceIdentity=before.SourceIdentity with{GoalCompiledSourceSha256=new string('0',64)}}};
        int ordinal=0;foreach(var candidate in candidates)
        {
            bool rejected=false;try{client.ValidateControl(candidate);}catch{rejected=true;}
            File.WriteAllText(Path.Combine(config.Output,"binding-control-"+(++ordinal).ToString("D2",System.Globalization.CultureInfo.InvariantCulture)+".json"),JsonSerializer.Serialize(candidate,DevelopmentJson.Default.DevReply)+"\n",DevelopmentFormat.Utf8);
            Check(checks,"synthetic-bound-evidence-rejected-"+ordinal,rejected&&client.Accepted.StateSha256==held,"Deliberately invalid observation is validation-only, never applied or treated as an execution result.");
        }
        if(before.Frame is{} frame)
        {
            foreach(var invalid in new[]{frame with{Key=frame.Key with{ActiveCodeSha256=new string('0',64)}},frame with{Key=frame.Key with{RenderEpoch=frame.Key.RenderEpoch+1}},frame with{ColorRgbaBase64=Convert.ToBase64String(new byte[frame.Width*frame.Height*4])}})
            {bool rejected=false;try{client.ValidateControl(before with{Frame=invalid});}catch{rejected=true;}Check(checks,"synthetic-frame-binding-rejected-"+(++ordinal),rejected&&client.Accepted.StateSha256==held,"Old full frame remains accepted; mixed code/epoch/image rejected.");}
        }
        bool busy=false;var outstanding=client.Request("snapshot");try{await client.Request("snapshot");}catch(GameException error){busy=error.Code=="DEV_CONSOLE_BUSY";}await outstanding;
        Check(checks,"actual-concurrent-request-rejected",busy&&client.Accepted.StateSha256==held,"Exactly one bounded request owns actual child stdout; concurrent request cannot poison the accepted operation.");
        bool managed=System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;string runner=managed?Path.Combine(AppContext.BaseDirectory,"Engine.DebugConsole.dll"):Environment.ProcessPath!;
        foreach(string kind in new[]{"malformed","duplicate","unknown","utf8","partial","oversize","eof","timeout"})
        {
            bool rejected=false;try{using var child=await DevelopmentClient.StartControl(config with{Runtime=managed?"CoreCLR":"NativeAOT"},runner,before.SourceIdentity.SourceScopeSha256,before.SourceIdentity.GoalCompiledSourceSha256,1,Guid.NewGuid().ToString("D"),Path.Combine(config.Output,"transport-"+kind),null,"exact",kind);}catch{rejected=true;}
            Check(checks,"actual-stdio-hostile-"+kind,rejected&&!client.Exited&&client.Accepted.StateSha256==held,"Separate hostile stdout child rejected/terminated; original real Runner and full accepted diagnostics remain alive.");
        }
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(DevelopmentExchange[]))]
[JsonSerializable(typeof(DevelopmentPreviewExchange[]))]
[JsonSerializable(typeof(DevelopmentLaunch))]
[JsonSerializable(typeof(DevelopmentProcessObservation))]
[JsonSerializable(typeof(DevelopmentPairedState[]))]
[JsonSerializable(typeof(DevelopmentBuildAttempt))]
[JsonSerializable(typeof(DevelopmentBuildAttempt[]))]
[JsonSerializable(typeof(DevelopmentSourceFile[]))]
[JsonSerializable(typeof(DevelopmentSwitch[]))]
[JsonSerializable(typeof(DevelopmentConsoleReport))]
[JsonSerializable(typeof(DevelopmentRealtimeReport))]
[JsonSerializable(typeof(DevelopmentLongRealtimeReport))]
[JsonSerializable(typeof(DevelopmentStreamReport))]
internal partial class DevelopmentConsoleJson:JsonSerializerContext;
