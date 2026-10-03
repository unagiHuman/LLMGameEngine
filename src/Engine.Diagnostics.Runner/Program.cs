using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Diagnostics;
using Engine.Rendering.Vulkan;

namespace Engine.Diagnostics.Runner;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding=DiagnosticFiles.Utf8;Console.Out.NewLine="\n";
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool serve=false,gpu=false,diagnose=false,skipLogTiming=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--serve"){if(serve)return 2;serve=true;continue;}if(args[i]=="--gpu"){if(gpu)return 2;gpu=true;continue;}
            if(args[i]=="--diagnose"){if(diagnose)return 2;diagnose=true;continue;}
            if(args[i]=="--skip-log-timing"){if(skipLogTiming)return 2;skipLogTiming=true;continue;}
            if(i+1>=args.Length||!new[]{"--suite","--log-output","--recover","--cook","--output","--scene","--input","--vertex","--fragment","--runId","--left","--right","--references","--repositoryRoot","--frame"}.Contains(args[i],StringComparer.Ordinal))return 2;
            string key=args[i];if(!options.TryAdd(key,args[++i]))return 2;
        }
        try
        {
            if(skipLogTiming&&!options.ContainsKey("--log-output"))return 2;
            if(diagnose&&!serve&&!gpu&&new[]{"--left","--right","--input","--references","--repositoryRoot","--output"}.All(options.ContainsKey)&&
                options.Count==(options.ContainsKey("--frame")?9:6))
            {var report=Diagnosis.Save(options["--repositoryRoot"],options["--left"],options["--right"],options["--input"],options["--references"],options["--output"],AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported,
                options.GetValueOrDefault("--frame"),options.GetValueOrDefault("--vertex"),options.GetValueOrDefault("--fragment"));Console.WriteLine(JsonSerializer.Serialize(report,DiagnosticJsonContext.Default.DiagnosisReport));return 0;}
            if(diagnose)return 2;
            if(!serve&&!gpu&&options.Count==1&&options.TryGetValue("--recover",out string? recover))
            {
                var reference=ReplayDiagnostics.Read(Path.Combine(recover,"reference-replay.json"));var saved=LivePrefixJournal.Materialize(recover,reference);
                Console.WriteLine(JsonSerializer.Serialize(new LiveRecoveryReport(saved.Sequence,saved.Epoch,saved.IncompleteTail,saved.Evidence.Kind,saved.Evidence.Complete,saved.Evidence.States.Length,saved.Evidence.States[^1].Sha256),RunnerJsonContext.Default.LiveRecoveryReport));return 0;
            }
            if(!serve&&!gpu&&options.Count==2&&options.TryGetValue("--log-output",out string? logFixture)&&options.TryGetValue("--output",out string? logOutput))
            {var report=LogOutputSuite.Run(logFixture,logOutput,!skipLogTiming);Console.WriteLine(JsonSerializer.Serialize(report,DiagnosticJsonContext.Default.LogOutputReport));return report.Status=="passed"?0:1;}
            if(!serve&&!gpu&&options.Count==2&&options.TryGetValue("--suite",out string? suite)&&options.TryGetValue("--output",out string? output))
            {var report=DiagnosticSuite.Run(suite,output);Console.WriteLine(JsonSerializer.Serialize(report,DiagnosticJsonContext.Default.DiagnosticSuiteReport));return report.Status=="passed"?0:1;}
            if(!serve&&!gpu&&options.Count==2&&options.TryGetValue("--cook",out string? asset)&&options.TryGetValue("--output",out output))
            {var cook=GltfImporter.Cook(asset);DiagnosticFiles.NewOutput(output);File.WriteAllText(Path.Combine(output,"asset-cook.json"),JsonSerializer.Serialize(cook,DiagnosticJsonContext.Default.AssetCook)+"\n",DiagnosticFiles.Utf8);Console.WriteLine(JsonSerializer.Serialize(cook,DiagnosticJsonContext.Default.AssetCook));return 0;}
            if(serve&&new[]{"--scene","--input","--output","--runId"}.All(options.ContainsKey)&&options.Count==(gpu?6:4)&&(!gpu||options.ContainsKey("--vertex")&&options.ContainsKey("--fragment")))return Serve(options,gpu);
            return 2;
        }
        catch(Exception error){Console.Error.WriteLine(error.GetType().Name+":"+error.Message);return 1;}
    }
    private static int Serve(Dictionary<string,string> options,bool gpu)
    {
        string run=options["--runId"];if(!Guid.TryParseExact(run,"D",out Guid id)||id.ToString("D")!=run)throw new DiagnosticException("IPC_RUN");
        string output=Path.GetFullPath(options["--output"]);DiagnosticFiles.NewOutput(output);
        byte[] source=DiagnosticFiles.Read(options["--scene"],65536),input=DiagnosticFiles.Read(options["--input"],65536);
        string scenePath=Path.Combine(output,"scene.jsonc"),inputPath=Path.Combine(output,"input.json");File.WriteAllBytes(scenePath,source);File.WriteAllBytes(inputPath,input);
        BuildFile[] files=DiagnosticBuild.Files(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported);string build=DiagnosticBuild.Hash(files);
        string runtimeHost=Environment.ProcessPath??throw new DiagnosticException("RUNTIME_HOST"),runtimeHash=DiagnosticFiles.Hash(DiagnosticFiles.Read(runtimeHost,64*1024*1024));
        ReplayTrace reference=ReplayDiagnostics.Run(source,input,build);ReplayDiagnostics.Write(Path.Combine(output,"reference-replay.json"),reference);
        var session=new PrefixCheckpointSession(scenePath,inputPath,build);var live=new List<TraceState>{State(session)};
        string liveKind="observed-lossless-prefix";var telemetry=new TelemetryRecorder();int sequence=0,frameNumber=0,epoch=1;
        var telemetryContext=new CourseTelemetryContext(run,session.Session.Scene.Player.Id.ToString(),build);
        using var journal=new LivePrefixJournal(output);
        using BoxSceneRenderer? renderer=gpu?new(options["--vertex"],options["--fragment"]):null;
        LiveRunEvidence Evidence()=>new(1,run,build,reference.SourceSha256,reference.InputSha256,liveKind,session.Session.State.Status!="RUNNING",live.ToArray(),LivePrefixJournal.Scope);
        void SaveLive()
        {
            LivePrefixJournal.SaveComplete(output,Evidence(),telemetry);
        }
        void RecordStep()
        {
            var state=session.Session.State;if(live[^1].Tick!=state.Tick){var observed=State(session);live.Add(observed);journal.State(observed);}
            _=telemetry.RecordCourseStep(telemetryContext,state.Tick,state.Status,state.Player.X,state.Player.Y,state.Player.Z);
            journal.Telemetry(state.Tick,state.Status,state.Player.X,state.Player.Y,state.Player.Z);
        }
        journal.Begin(Evidence());journal.Commit(0,false);SaveLive();
        while(true)
        {
            string? line=DiagnosticIpc.ReadLine(Console.In,DiagnosticIpc.RequestBytes);if(line is null)break;
            RunnerRequest request=DiagnosticIpc.ParseRequest(line);if(request.RunId!=run||request.Sequence!=sequence+1)throw new DiagnosticException("IPC_SEQUENCE");sequence=request.Sequence;
            string status="ok";string? code=null;CourseCheckpoint? checkpoint=null;
            try
            {
                switch(request.Action)
                {
                    case "step":session.Session.Step();RecordStep();break;
                    case "run":while(session.Session.State.Status=="RUNNING"){session.Session.Step();RecordStep();}break;
                    case "reset":
                        SaveLive();
                        File.Copy(Path.Combine(output,"live-prefix.json"),Path.Combine(output,"live-"+(epoch++).ToString("D4",CultureInfo.InvariantCulture)+".json"),false);
                        session.Session.Reset();live.Clear();live.Add(State(session));liveKind="observed-lossless-prefix";telemetry=new();journal.Begin(Evidence());break;
                    case "checkpoint":checkpoint=ReplayDiagnostics.Checkpoint(reference,session.Session.State.Tick);break;
                    case "restore":session.Restore(request.Checkpoint!);live.Clear();live.AddRange(reference.States.Take(session.Session.State.Tick+1));liveKind="verified-reconstructed-prefix-plus-observed-suffix";telemetry=new();journal.Begin(Evidence());break;
                }
            }
            catch(DiagnosticException error){status="rejected";code=error.Code;}
            journal.Commit(sequence,session.Session.State.Status!="RUNNING");
            if(request.Action is "capture" or "checkpoint" or "reset" or "restore" or "exit"||session.Session.State.Status!="RUNNING")SaveLive();
            DiagnosticFrame? frame=null;
            if(renderer is not null)
            {
                var state=session.Session.State;BoxSnapshot[] snapshots=DiagnosticPresentation.Boxes(reference,state.Tick);
                var boxes=snapshots.Select(b=>new RenderBox(b.Id,Number(b.XRaw),Number(b.YRaw),Number(b.ZRaw),Number(b.HalfXRaw),Number(b.HalfYRaw),Number(b.HalfZRaw),new Vector4(b.Color[0],b.Color[1],b.Color[2],b.Color[3]))).ToArray();
                byte[] rgba=renderer.Capture(boxes,PerspectiveCamera.Course),png=FramePng.Encode(rgba);
                frame=new(1,run,sequence,++frameNumber,state.Tick,build,reference.SourceSha256,reference.InputSha256,state.CanonicalJson,state.Sha256,"",renderer.VertexSha256,renderer.ActiveFragmentSha256,
                    DiagnosticPresentation.CameraJson,DiagnosticPresentation.BoxesJson(reference,state.Tick),JsonSerializer.Serialize(renderer.DeviceInfo,RunnerJsonContext.Default.VulkanDeviceInfo),Convert.ToBase64String(rgba),DiagnosticFiles.Hash(rgba),Convert.ToBase64String(png),DiagnosticFiles.Hash(png),"vulkan-gpu-readback","Separate real process owns canonical course Simulation and actual W11 box/depth GPU renderer. Imported glTF is cooked separately, not drawn.")
                    {SourceRevision=session.Session.Scene.Revision.ToString(CultureInfo.InvariantCulture),LiveTraceKind=liveKind,LiveTraceComplete=state.Status!="RUNNING",DepthFormat=renderer.DepthFormat};frame=frame with{AssetHash=FrameBinding.AssetHash(frame)};
                FrameBinding.Validate(frame,reference,build,run,sequence-1,expectedVertexSha256:renderer.VertexSha256,expectedFragmentSha256:renderer.ActiveFragmentSha256);
                File.WriteAllBytes(Path.Combine(output,"last-frame.rgba"),rgba);File.WriteAllBytes(Path.Combine(output,"last-frame.png"),png);File.WriteAllText(Path.Combine(output,"last-frame.json"),JsonSerializer.Serialize(frame,DiagnosticJsonContext.Default.DiagnosticFrame)+"\n",DiagnosticFiles.Utf8);
            }
            var reply=new RunnerReply(1,sequence,run,status,code,build,RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",runtimeHost,runtimeHash,Environment.ProcessId,files,session.Session.State.CanonicalJson,session.Session.State.Sha256,frame,checkpoint,telemetry.Snapshot(),gpu?null:"GPU was explicitly omitted; CPU State is not GPU/frame evidence.");
            string json=JsonSerializer.Serialize(reply,DiagnosticJsonContext.Default.RunnerReply);if(DiagnosticFiles.Utf8.GetByteCount(json)>DiagnosticIpc.ReplyBytes)throw new DiagnosticException("IPC_SIZE");Console.WriteLine(json);Console.Out.Flush();if(request.Action=="exit")break;
        }
        SaveLive();
        return 0;
    }
    private static long Number(string value)=>long.Parse(value,CultureInfo.InvariantCulture);
    private static TraceState State(PrefixCheckpointSession session)=>new(session.Session.State.Tick,session.Session.State.CanonicalJson,session.Session.State.Sha256);
}
internal sealed record LiveRecoveryReport(int Sequence,int Epoch,bool IncompleteTail,string Kind,bool Complete,int StateCount,string StateSha256);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LiveRecoveryReport))]
[JsonSerializable(typeof(VulkanDeviceInfo))]
internal partial class RunnerJsonContext:JsonSerializerContext;
