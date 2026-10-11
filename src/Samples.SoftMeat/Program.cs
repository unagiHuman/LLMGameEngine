using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Jobs;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.PipelineProbe;

namespace Samples.SoftMeat;

internal sealed record Wire(string Kind, SharedGpuConnection? Connection=null, SharedGpuFrame? Frame=null,
    SharedGpuRelease? Release=null, MouseState? Input=null, SharedGpuResources? Resources=null,
    SharedGpuPresentObservation? Present=null, bool Capture=false, string? Title=null, string? Failure=null);
internal readonly record struct FrameRow(int Frame, bool Warmup, bool Cutting, bool CutAccepted, string CutReason,
    int AffectedTets, int Nodes, int Tets, int Pieces, bool Grabbed, int CutTriangles, double InputMs, double CutMs, double PhysicsMs,
    double MeshMs, double DrawMs, double PresentReplyMs, double WorkMs, double IntervalMs,
    double MinimumVolumeRatio, double MaximumStrain, long AppliedSteps, long RejectedSteps,
    int CyclePhase, bool SliceActive, bool BladePush, SoftMeatSliceDiagnostics? Slice);

internal static class Program
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented=false,Converters={new Vector3Json()} };
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented=true,Converters={new Vector3Json()} };
    private sealed class Vector3Json:JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
        { using var document=JsonDocument.ParseValue(ref reader);var p=document.RootElement;
            return new(p.GetProperty("X").GetSingle(),p.GetProperty("Y").GetSingle(),p.GetProperty("Z").GetSingle()); }
        public override void Write(Utf8JsonWriter writer,Vector3 value,JsonSerializerOptions options)
        { writer.WriteStartObject();writer.WriteNumber("X",value.X);writer.WriteNumber("Y",value.Y);writer.WriteNumber("Z",value.Z);writer.WriteEndObject(); }
    }
    private static double Ms(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    private static void Send(StreamWriter writer, Wire value) { writer.WriteLine(JsonSerializer.Serialize(value,Json)); writer.Flush(); }
    private static Wire Receive(StreamReader reader)
    {
        var message=JsonSerializer.Deserialize<Wire>(reader.ReadLine()??throw new IOException("MEAT_PEER_EOF"),Json)
            ??throw new IOException("MEAT_PEER_MESSAGE");
        if(message.Kind=="failed") throw new IOException(message.Failure);
        return message;
    }
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture; CultureInfo.CurrentUICulture=CultureInfo.InvariantCulture;
        if(args.Contains("--checks"))
        {
            int index=Array.IndexOf(args,"--output");
            string checkOutput=Path.GetFullPath(args[index+1]);Directory.CreateDirectory(checkOutput);
            int workerIndex=Array.IndexOf(args,"--workers");
            int checkWorkers=workerIndex>=0?int.Parse(args[workerIndex+1]):2;
            if(checkWorkers is not (1 or 2 or 4))throw new ArgumentException("MEAT_WORKER_COUNT");
            using var checkScheduler=checkWorkers>1?new JobScheduler(checkWorkers):null;
            var checks=SoftMeatChecks.Run(checkScheduler);
            File.WriteAllText(Path.Combine(checkOutput,"checks.json"),JsonSerializer.Serialize(checks,Pretty));
            Console.WriteLine($"{checks.Count(c=>c.Passed)}/{checks.Length} checks passed");
            return checks.All(c=>c.Passed)?0:1;
        }
        var options=new Dictionary<string,string>();
        var flags=new HashSet<string>();
        for(int i=0;i<args.Length;i++)
        {
            if(args[i] is "--consumer" or "--bench" or "--record" or "--progressive" or "--stroke-end" or "--pace60" or "--slice" or "--latency" or "--allocations" or "--no-gc-window" or "--job-timing") { flags.Add(args[i]); continue; }
            if(i+1>=args.Length || args[i] is not ("--output" or "--shaders" or "--frames" or "--warmup" or "--thickness-mm" or "--capture-every" or "--workers"))
                throw new ArgumentException("Use --output <new> --shaders <path> [--workers 1|2|4] [--bench --frames 1800 --warmup 180] [--record].");
            options.Add(args[i],args[++i]);
        }
        string output=Path.GetFullPath(options["--output"]);
        if(flags.Contains("--consumer")) return Consume(output);
        return Produce(options,flags,output);
    }
    private static int Consume(string output)
    {
        SharedGpuPresenter? presenter=null; MeatWindow? window=null;
        using var input=new StreamReader(Console.OpenStandardInput());
        using var writer=new StreamWriter(Console.OpenStandardOutput()) { AutoFlush=true };
        try
        {
            var connect=Receive(input).Connection??throw new IOException("MEAT_CONNECT");
            window=new(); Send(writer,new("adopted"));
            presenter=new(window.Image,connect); presenter.PreparePipelinedPresentation(3);
            Send(writer,new("ready",Input:window.TakeInput()));
            int image=0;
            while(true)
            {
                // Pump at every presented frame, then block on the pipe. A Sleep(1)
                // poll can wait a whole Windows timer quantum and cause a missed deadline.
                MeatWindow.Pump();
                var message=JsonSerializer.Deserialize<Wire>(input.ReadLine()??throw new IOException("MEAT_PEER_EOF"),Json)
                    ??throw new IOException("MEAT_MESSAGE");
                if(message.Kind=="close") break;
                var frame=message.Frame??throw new IOException("MEAT_FRAME");
                var release=presenter.PresentPipelined(frame,message.Capture,3);
                if(message.Capture)
                    PngCapture.Write(Path.Combine(output,$"frame-{image++:D4}.png"),presenter.CaptureDiagnosticRgba(),(int)frame.Width,(int)frame.Height);
                MeatWindow.Pump();
                if(message.Title is not null) window.Title(message.Title);
                Send(writer,new("presented",Release:release,Input:window.TakeInput(),Present:presenter.PollPresentCompletions()));
            }
            var present=presenter.DrainPresents();
            presenter.Dispose(); var resources=presenter.Resources(); presenter=null;
            window.Dispose(); window=null;
            Send(writer,new("closed",Resources:resources,Present:present));
            return resources.Live==0 && resources.AllocationBytes==0 ? 0:1;
        }
        catch(Exception error) { try { Send(writer,new("failed",Failure:error.ToString())); } catch(IOException) {} return 1; }
        finally { presenter?.Dispose(); window?.Dispose(); }
    }
    private static int Produce(Dictionary<string,string> options, HashSet<string> flags, string output)
    {
        if(Directory.Exists(output)||File.Exists(output)) throw new IOException("MEAT_OUTPUT_EXISTS");
        Directory.CreateDirectory(output); Directory.CreateDirectory(Path.Combine(output,"captures"));
        bool bench=flags.Contains("--bench"), record=flags.Contains("--record"), progressive=!flags.Contains("--stroke-end");
        bool sliceMode=flags.Contains("--slice");
        double thicknessMm=double.Parse(options.GetValueOrDefault("--thickness-mm","15"));
        int captureEvery=int.Parse(options.GetValueOrDefault("--capture-every",sliceMode?"4":"15"));
        if(!double.IsFinite(thicknessMm)||thicknessMm<10||thicknessMm>20||captureEvery<1||captureEvery>60)
            throw new ArgumentException("MEAT_SLICE_OPTIONS");
        bool paced=!bench||flags.Contains("--pace60");
        int limit=int.Parse(options.GetValueOrDefault("--frames",bench?"1800":"0"));
        int warmup=int.Parse(options.GetValueOrDefault("--warmup","180"));
        int workers=int.Parse(options.GetValueOrDefault("--workers","2"));
        if(workers is not (1 or 2 or 4)) throw new ArgumentException("MEAT_WORKER_COUNT");
        if(limit<0||limit>36000||warmup<0||warmup>1200) throw new ArgumentException("MEAT_FRAME_LIMIT");
        var rows=new List<FrameRow>(limit>0?limit+warmup:4096);
        var cuts=new List<object>();
        var inputEvents=new List<object>();
        var sliceCycles=new List<object>();
        var captureFrames=new List<object>();
        bool latencyDiagnostic=flags.Contains("--latency");
        var drawLatency=new List<(int Frame,FrameLatencyObservation Observation)>();
        bool allocationDiagnostic=flags.Contains("--allocations");
        var allocationRows=new List<object>(allocationDiagnostic?limit+warmup:0);
        bool jobTimingDiagnostic=flags.Contains("--job-timing");
        var jobTimingRows=new List<object>();
        int captureIndex=0;
        string product=Path.Combine(AppContext.BaseDirectory,"Samples.SoftMeat.dll");
        string hash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(product)));
        SoftMeatModel CreateModel()
        {
            var created=sliceMode?SoftMeatModel.CreateSliceBlock(thicknessMm/1000):new();
            created.EnableJobTiming=jobTimingDiagnostic;return created;
        }
        MeatScene? scene=null; MeatAppearance? appearance=null; var model=CreateModel();
        ForwardRenderer? renderer=null; Process? child=null; Task<string>? errors=null;
        JobScheduler? scheduler=null;
        SharedGpuResources? consumerResources=null; SharedGpuPresentObservation? finalPresent=null;
        ForwardNativeResources? producerResources=null;
        string status="failed",device="",failure=""; long ordinaryImageBytes=0;
        var start=Stopwatch.StartNew(); double runMs=0;
        bool noGcStarted=false,noGcEnded=false;
        const long noGcBudget=512L*1024*1024;
        try
        {
            // The owner thread schedules meat jobs and joins before cut/publication.
            // Reuse this pool when the model resets; never schedule inside an ECS worker.
            if(workers>1) scheduler=new(workers);
            string shaders=Path.GetFullPath(options["--shaders"]);
            string toolRoot=FindAppearanceTools();
            using var cooker=new ShaderDevelopmentCooker(toolRoot,Path.Combine(output,"material-cook"),
                Path.Combine(Path.GetDirectoryName(output)!,"appearance-cook-cache"));
            appearance=new(hash,cooker);scene=new(hash,appearance,sliceMode);
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),
                Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),
                Path.Combine(shaders,"forward.frag.spv.reflection.json"))
                {MaterialPackage=appearance.DefaultPackage,MaterialPrograms=appearance.Programs};
            string effects=Path.Combine(shaders,"effects.comp.spv");
            if(!File.Exists(effects))effects=Path.GetFullPath(Path.Combine(shaders,"../a/effects.comp.spv"));
            renderer=new(paths,new RenderPipelineSettings(1920,1080,1920,1080,Bloom:false,Fxaa:false),
                new RenderPipelineShaderPaths(effects),gpuPresentation:true);
            device=renderer.DeviceInfo.Name;
            var psi=new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true };
            if(Path.GetFileNameWithoutExtension(Environment.ProcessPath)=="dotnet") psi.ArgumentList.Add(product);
            foreach(string arg in new[]{"--consumer","--output",Path.Combine(output,"captures")}) psi.ArgumentList.Add(arg);
            child=Process.Start(psi)??throw new IOException("MEAT_START_PRESENTER"); errors=child.StandardError.ReadToEndAsync();
            var connection=renderer.ConfigureGpuSharing(child.Id);
            Send(child.StandardInput,new("connect",Connection:connection));
            if(Receive(child.StandardOutput).Kind!="adopted") throw new IOException("MEAT_ADOPTION");
            renderer.ConnectionImported(connection.Id);
            MouseState mouse=Receive(child.StandardOutput).Input??throw new IOException("MEAT_INPUT");
            MouseState previous=mouse;
            Vector3 dragPoint=default, dragNormal=default, knifePlanePoint=default, knifeNormal=default, lastBladeA=default,lastBladeB=default;
            bool grabbed=false,blade=false; int tick=0; double accumulator=0;
            float bladeDepth=.60f;
            string cutFeedback="";
            int autoSliceStart=-1,stableFrames=0,sliceStarted=-1,sliceDetached=-1,sliceSettled=-1;
            double peakBending=0,peakRigidRms=0,peakRigidMaximum=0;
            long previousStart=0;
            // Optional bounded diagnostic window; never changes the numerical
            // model. Reserve before showing the running loop, including warmup.
            if(flags.Contains("--no-gc-window"))noGcStarted=GC.TryStartNoGCRegion(noGcBudget,disallowFullBlockingGC:true);
            using var pacer=new MeatFramePacer(paced);
            var run=Stopwatch.StartNew();
            for(int frame=0;limit==0||frame<limit+warmup;frame++)
            {
                pacer.Wait();
                long allocatedBefore=allocationDiagnostic?GC.GetTotalAllocatedBytes(false):0;
                TimeSpan pauseBefore=allocationDiagnostic?GC.GetTotalPauseDuration():default;
                int gen0=allocationDiagnostic?GC.CollectionCount(0):0,gen1=allocationDiagnostic?GC.CollectionCount(1):0,gen2=allocationDiagnostic?GC.CollectionCount(2):0;
                long frameStart=Stopwatch.GetTimestamp();
                double interval=previousStart==0?0:Stopwatch.GetElapsedTime(previousStart,frameStart).TotalMilliseconds;
                previousStart=frameStart;
                long stage=Stopwatch.GetTimestamp(); bool cutting=false;
                bool bladePushed=false;
                if(!bench && inputEvents.Count<40000 && (mouse.Cancelled||mouse.Reset||mouse.SliceTrigger||mouse.Edges is {Length:>0}))
                    inputEvents.Add(new { frame,Input=mouse });
                if(sliceMode&&!bench&&mouse.SliceTrigger)
                { model=CreateModel();autoSliceStart=frame;tick=0;accumulator=0;grabbed=blade=false;cutFeedback=""; }
                int slicePhase=sliceMode?(bench?frame%600:autoSliceStart>=0?frame-autoSliceStart:-1):-1;
                if(sliceMode&&slicePhase==0)
                {
                    if(bench)model=CreateModel();
                    tick=0;grabbed=blade=false;stableFrames=0;sliceStarted=sliceDetached=sliceSettled=-1;peakBending=peakRigidRms=peakRigidMaximum=0;
                }
                Vector3? displayA=null,displayB=null;
                Vector3 nextA=default,nextB=default; bool sweep=false;
                CutResult cut=new(false,"no-stroke",0); double cutMs=0;
                void ApplyStroke(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
                {
                    long cutStart=Stopwatch.GetTimestamp();
                    var result=model.CutSweep(a,b,c,d);
                    if(result.Accepted || !cut.Accepted)cut=result;
                    if(result.Accepted)cutFeedback="Cut accepted";
                    else if(result.Reason.Contains("LIMIT",StringComparison.Ordinal)||result.Reason.Contains("BUDGET",StringComparison.Ordinal))cutFeedback="Cut limit reached: R resets";
                    else if(result.Reason!="CUT_NO_NEW_MATERIAL")cutFeedback="Cut held: try a different position or angle";
                    if(result.Accepted)
                    {
                        grabbed=model.IsGrabbed;
                        if(sliceMode&&model.ApplyBladePush())bladePushed=true;
                        cuts.Add(new { frame,result.Reason,result.AffectedTets,model.NodeCount,model.TetCount,
                            model.PieceCount,BladeDepth=Vector3.Distance(a,b),BladePush=bladePushed });
                    }
                    cutMs+=Ms(cutStart);
                }
                if(bench&&!sliceMode)
                {
                    int phase=frame%600;
                    if(phase==0) { model=CreateModel(); tick=0; grabbed=false; }
                    if(phase==30) grabbed=model.TryGrab(new(.25f,.71f,1),-Vector3.UnitZ,out dragPoint);
                    if(phase is >=30 and <100 && grabbed)
                        model.MoveGrab(dragPoint+new Vector3(.07f,.07f,0)*MathF.Sin((phase-30)/70f*MathF.PI/2));
                    if(phase==100) { model.ReleaseGrab(); grabbed=false; }
                    int begin=0,end=0; float x=0,depth=.6f;
                    if(phase is >=110 and <190) { begin=110;end=190;x=-.08f;depth=.12f; }
                    if(phase is >=210 and <330) { begin=210;end=330;x=-.08f; }
                    if(phase is >=360 and <480) { begin=360;end=480;x=.17f; }
                    if(end>0)
                    {
                        cutting=true;
                        float t=(phase-begin)/(float)(end-begin);
                        float y=.86f+t*(depth<.2f?-.18f:-.38f);
                        nextA=new(x,y,.30f);nextB=nextA-new Vector3(0,0,depth);
                        if(phase==begin) { lastBladeA=nextA;lastBladeB=nextB; }
                        // One finite blade stroke is committed as one cut, including its endpoint frame.
                        sweep=progressive?phase>begin:phase==end-1;
                        displayA=nextA;displayB=nextB;
                    }
                    if(phase==510) grabbed=model.TryGrab(new(.25f,.63f,1),-Vector3.UnitZ,out dragPoint);
                    if(phase is >=510 and <570 && grabbed) model.MoveGrab(dragPoint+new Vector3(.08f,.08f,.02f)*(phase-510)/60f);
                    if(phase==570) { model.ReleaseGrab();grabbed=false; }
                }
                else if(!bench)
                {
                    if(mouse.Cancelled) { model.ReleaseGrab();grabbed=blade=false;autoSliceStart=-1; }
                    if(mouse.Reset) { model=CreateModel();tick=0;accumulator=0;grabbed=blade=false;cutFeedback="";autoSliceStart=-1;
                        sliceStarted=sliceDetached=sliceSettled=-1;stableFrames=0;peakBending=peakRigidRms=peakRigidMaximum=0; }
                    if(mouse.Middle)
                    { scene.Yaw+=(mouse.X-previous.X)*.006f;scene.Pitch=Math.Clamp(scene.Pitch-(mouse.Y-previous.Y)*.006f,-1.15f,1.15f); }
                    foreach(var edge in mouse.Edges??[])
                    {
                        var point=mouse with {X=edge.X,Y=edge.Y};
                        if(edge.Kind=="cancel") { model.ReleaseGrab();grabbed=blade=false;continue; }
                        if(edge.Kind=="left-down")
                        {
                            var ray=scene.Ray(point);grabbed=model.TryGrab(ray.Origin,ray.Direction,out dragPoint);
                            dragNormal=scene.Forward;
                        }
                        if(edge.Kind=="left-up") { model.ReleaseGrab();grabbed=false; }
                        if(edge.Kind=="right-down")
                        {
                            // Start in air as well as on the surface. Button edges retain
                            // their order even when several strokes arrive in one reply.
                            scene.Camera();var bounds=model.Bounds;var half=(bounds.Maximum-bounds.Minimum)*.5f;
                            knifeNormal=scene.Forward;
                            knifePlanePoint=(bounds.Maximum+bounds.Minimum)*.5f-knifeNormal*(Vector3.Dot(half,Vector3.Abs(knifeNormal))+.008f);
                            lastBladeA=scene.OnPlane(point,knifePlanePoint,knifeNormal);
                            bladeDepth=edge.Shallow ? (sliceMode ? .025f : .10f) : (sliceMode ? .14f : .60f);
                            lastBladeB=lastBladeA+knifeNormal*bladeDepth;blade=true;
                        }
                        if(edge.Kind=="right-up" && blade)
                        {
                            cutting=true;var endA=scene.OnPlane(point,knifePlanePoint,knifeNormal);
                            var endB=endA+knifeNormal*bladeDepth;
                            if(Vector3.DistanceSquared(endA,lastBladeA)>.000001f)ApplyStroke(lastBladeA,lastBladeB,endA,endB);
                            blade=false;
                        }
                    }
                    if(mouse.Left && grabbed) model.MoveGrab(scene.OnPlane(mouse,dragPoint,dragNormal));
                    if(!mouse.Left && grabbed) { model.ReleaseGrab();grabbed=false; }
                    if(mouse.Right && blade)
                    {
                        cutting=true; nextA=scene.OnPlane(mouse,knifePlanePoint,knifeNormal);
                        nextB=nextA+knifeNormal*bladeDepth;
                        displayA=nextA;displayB=nextB;sweep=progressive&&Vector3.DistanceSquared(nextA,lastBladeA)>.000001f;
                    }
                }
                if(sliceMode&&!bench&&autoSliceStart<0)slicePhase=-1;
                if(sliceMode&&slicePhase is >=60 and <=120)
                {
                    if(sliceStarted<0)sliceStarted=frame;
                    cutting=true;
                    float y=.600f-(slicePhase-60)/60f*.115f;
                    nextA=new((float)model.SlicePlaneX,y,.070f);nextB=nextA-new Vector3(0,0,.140f);
                    if(slicePhase==60){lastBladeA=nextA;lastBladeB=nextB;}
                    sweep=progressive?slicePhase>60:slicePhase==120;
                    displayA=nextA;displayB=nextB;
                }
                if(sliceMode&&cutting&&sliceStarted<0)sliceStarted=frame;
                double inputMs=Ms(stage)-cutMs;
                if(sweep)
                {
                    ApplyStroke(lastBladeA,lastBladeB,nextA,nextB);
                    lastBladeA=nextA;lastBladeB=nextB;
                }
                stage=Stopwatch.GetTimestamp();
                long appliedBefore=model.AppliedSteps,rejectedBefore=model.RejectedSteps;
                if(bench) accumulator=2.0/120;
                else accumulator=Math.Min(.05,accumulator+Math.Min(.05,interval/1000));
                while(accumulator>=1.0/120-.0000001)
                {
                    model.Step(1.0/120,scheduler);accumulator-=1.0/120;tick++;
                    if(jobTimingDiagnostic)jobTimingRows.Add(new {Frame=frame,Tick=tick,Timing=model.LastJobTiming});
                }
                double stepPairMs=allocationDiagnostic?Ms(stage):0;
                long inspectStart=allocationDiagnostic?Stopwatch.GetTimestamp():0;
                var diagnostics=model.Inspect();
                double inspectMs=allocationDiagnostic?Ms(inspectStart):0;
                inspectStart=allocationDiagnostic?Stopwatch.GetTimestamp():0;
                SoftMeatSliceDiagnostics? slice=sliceMode?model.InspectSlice():null;
                double inspectSliceMs=allocationDiagnostic?Ms(inspectStart):0;
                if(slice is {} sd)
                {
                    if(sd.Detached&&!sd.IsFinite)throw new InvalidOperationException("MEAT_SLICE_NONFINITE");
                    if(sd.Detached)
                    {
                        peakBending=Math.Max(peakBending,sd.BendingMetres);
                        peakRigidRms=Math.Max(peakRigidRms,sd.RigidFitRmsMetres);
                        peakRigidMaximum=Math.Max(peakRigidMaximum,sd.RigidFitMaximumMetres);
                    }
                    if(sd.Detached&&sliceDetached<0)sliceDetached=frame;
                    if(sd.Settled&&!cutting&&sd.Detached)stableFrames++;else stableFrames=0;
                    if(stableFrames>=30&&sliceSettled<0)
                    {
                        sliceSettled=frame;
                        sliceCycles.Add(new {StartFrame=sliceStarted,DetachedFrame=sliceDetached,SettledFrame=frame,
                            Warmup=sliceStarted<warmup,PeakBendingMetres=peakBending,
                            PeakRigidFitRmsMetres=peakRigidRms,PeakRigidFitMaximumMetres=peakRigidMaximum,Final=sd});
                    }
                }
                int pieces=model.PieceCount;
                if(!diagnostics.IsFinite || diagnostics.MinimumVolumeRatio<.199999 || diagnostics.MaximumStrain>2)
                    throw new InvalidOperationException($"MEAT_PHYSICS_QUALITY frame={frame} volume={diagnostics.MinimumVolumeRatio} strain={diagnostics.MaximumStrain}");
                double physicsMs=Ms(stage);stage=Stopwatch.GetTimestamp();
                var input=scene.Frame(model,tick,displayA,displayB);
                double meshMs=Ms(stage); stage=Stopwatch.GetTimestamp();
                if(latencyDiagnostic)renderer.BeginFrameLatencyObservation();
                var gpu=renderer.DrawSharedGpuFrame(input,frame+1L);
                double drawMs=Ms(stage);
                FrameLatencyObservation? latency=latencyDiagnostic?renderer.EndFrameLatencyObservation():null;
                var readback=renderer.LastReadbackObservation();
                ordinaryImageBytes+=checked((long)(readback?.HostMappedBytes??0));
                stage=Stopwatch.GetTimestamp();
                bool capture=record && frame%captureEvery==0 || !bench && mouse.Capture;
                if(capture)captureFrames.Add(new {Frame=frame,Tick=tick,File=$"captures/frame-{captureIndex++:D4}.png",Slice=slice});
                Send(child.StandardInput,new("frame",Frame:gpu,Capture:capture,
                    Title:frame%30==0?(sliceMode?$"Slice {thicknessMm:F0} mm | {pieces} pieces | S slice / Left grab / Right cut / Middle orbit / R reset | {cutFeedback}"
                        :$"Soft meat | {pieces} pieces | Left grab / Right cut / Shift shallow / Middle orbit / R reset | {cutFeedback}"):null));
                var presented=Receive(child.StandardOutput);
                renderer.AcknowledgeSharedGpuRelease(presented.Release??throw new IOException("MEAT_RELEASE"));
                finalPresent=presented.Present;previous=mouse;mouse=presented.Input??throw new IOException("MEAT_INPUT");
                double presentMs=Ms(stage),workMs=Ms(frameStart);
                if(allocationDiagnostic)allocationRows.Add(new {Frame=frame,AllocatedBytes=GC.GetTotalAllocatedBytes(false)-allocatedBefore,
                    GcPauseMs=(GC.GetTotalPauseDuration()-pauseBefore).TotalMilliseconds,
                    Gen0=GC.CollectionCount(0)-gen0,Gen1=GC.CollectionCount(1)-gen1,Gen2=GC.CollectionCount(2)-gen2,
                    StepPairMs=stepPairMs,InspectMs=inspectMs,InspectSliceMs=inspectSliceMs});
                // Buffer observations in memory; file I/O and screenshots are outside the main benchmark.
                if(rows.Count<40000) rows.Add(new(frame,frame<warmup,cutting,cut.Accepted,cut.Reason,cut.AffectedTets,
                    model.NodeCount,model.TetCount,pieces,model.IsGrabbed,diagnostics.CutTriangles,inputMs,cutMs,physicsMs,meshMs,drawMs,presentMs,workMs,interval,
                    diagnostics.MinimumVolumeRatio,diagnostics.MaximumStrain,model.AppliedSteps-appliedBefore,model.RejectedSteps-rejectedBefore,
                    slicePhase,sliceMode&&(cutting||sliceStarted>=0&&(sliceSettled<0||sliceSettled==frame)),bladePushed,slice));
                if(latency is not null)drawLatency.Add((frame,latency));
                if(frame%300==0) Console.Error.WriteLine($"frame {frame}: work {workMs:F3}ms, {model.NodeCount} nodes / {model.TetCount} tets / {pieces} pieces");
                if(mouse.Close) break;
            }
            runMs=run.Elapsed.TotalMilliseconds;
            Send(child.StandardInput,new("close"));
            var closed=Receive(child.StandardOutput);consumerResources=closed.Resources;finalPresent=closed.Present;
            if(!child.WaitForExit(10000)||child.ExitCode!=0) throw new IOException("MEAT_PRESENTER_EXIT");
            status="completed";
        }
        catch(Exception error) { failure=error.ToString();Console.Error.WriteLine(error); }
        finally
        {
            if(noGcStarted)
            {
                try{GC.EndNoGCRegion();noGcEnded=true;}
                catch(InvalidOperationException){ }
            }
            scheduler?.Dispose();
            if(child is not null)
            {
                try { if(!child.HasExited) { Send(child.StandardInput,new("close"));if(!child.WaitForExit(5000)) child.Kill(true); } }
                catch(Exception error) { failure+="\ncleanup: "+error;status="failed"; }
                if(errors is not null && child.HasExited) File.WriteAllText(Path.Combine(output,"consumer.stderr.log"),errors.GetAwaiter().GetResult());
                child.Dispose();
            }
            if(renderer is not null) { renderer.Dispose();producerResources=renderer.Resources(); }
        }
        using(var writer=new StreamWriter(Path.Combine(output,"frames.jsonl")))
            foreach(var row in rows) writer.WriteLine(JsonSerializer.Serialize(row,Json));
        File.WriteAllText(Path.Combine(output,"cuts.json"),JsonSerializer.Serialize(cuts,Pretty));
        File.WriteAllText(Path.Combine(output,"slice-cycles.json"),JsonSerializer.Serialize(sliceCycles,Pretty));
        File.WriteAllText(Path.Combine(output,"captures.json"),JsonSerializer.Serialize(captureFrames,Pretty));
        if(allocationDiagnostic)File.WriteAllText(Path.Combine(output,"allocations.json"),JsonSerializer.Serialize(allocationRows,Pretty));
        if(jobTimingDiagnostic)File.WriteAllText(Path.Combine(output,"job-timing.json"),JsonSerializer.Serialize(jobTimingRows,Pretty));
        if(latencyDiagnostic)File.WriteAllText(Path.Combine(output,"draw-latency.json"),
            JsonSerializer.Serialize(drawLatency.Select(r=>new {r.Frame,r.Observation}),Pretty));
        using(var writer=new StreamWriter(Path.Combine(output,"input.jsonl")))
            foreach(var observation in inputEvents)writer.WriteLine(JsonSerializer.Serialize(observation,Json));
        var measured=rows.Where(r=>!r.Warmup).ToArray();
        object Summary(IEnumerable<FrameRow> selected)
        {
            var selectedRows=selected.ToArray();var values=selectedRows.Select(r=>r.WorkMs).Order().ToArray();
            if(values.Length==0) return new { Count=0 };
            return new { Count=values.Length,MeanMs=values.Average(),MedianMs=values[values.Length/2],
                P95Ms=values[(int)((values.Length-1)*.95)],P99Ms=values[(int)((values.Length-1)*.99)],MaximumMs=values[^1],
                Over1667=values.Count(v=>v>1000.0/60),CutAcceptedFrames=selectedRows.Count(r=>r.CutAccepted),
                AppliedSteps=selectedRows.Sum(r=>r.AppliedSteps),RejectedSteps=selectedRows.Sum(r=>r.RejectedSteps),
                MinimumVolumeRatio=selectedRows.Min(r=>r.MinimumVolumeRatio),MaximumStrain=selectedRows.Max(r=>r.MaximumStrain),
                PhysicsMaxMs=selectedRows.Max(r=>r.PhysicsMs),CutMaxMs=selectedRows.Max(r=>r.CutMs),
                DrawMaxMs=selectedRows.Max(r=>r.DrawMs),PresentReplyMaxMs=selectedRows.Max(r=>r.PresentReplyMs) };
        }
        bool cleanup=producerResources is {Live:0,AllocationBytes:0} && consumerResources is {Live:0,AllocationBytes:0};
        var intervals=measured.Where(r=>r.IntervalMs>0).Select(r=>r.IntervalMs).Order().ToArray();
        var seconds=new Dictionary<int,int>();double measuredClock=0;
        foreach(var row in measured){measuredClock+=row.IntervalMs;int second=(int)(measuredClock/1000);seconds[second]=seconds.GetValueOrDefault(second)+1;}
        var completeSeconds=Enumerable.Range(0,(int)(measuredClock/1000)).Select(s=>seconds.GetValueOrDefault(s)).ToArray();
        var report=new { Status=status,Failure=failure,Device=device,Runtime="Windows CoreCLR",Width=1920,Height=1080,
            PresenterWidth=1440,PresenterHeight=810,Visible=true,Benchmark=bench,Recording=record,WarmupFrames=warmup,
            RequestedRenderHz=paced?60:0,
            Scenario=sliceMode?"15mm-class deformable slice cut / blade push / gravity fall / board settle":"free-cut soft block",
            SliceThicknessMm=sliceMode?thicknessMm:(double?)null,CaptureEvery=record?captureEvery:(int?)null,
            CutMode=progressive?"per-frame finite swept blade":"one finite swept blade per right-button release",
            FrameLimit=limit,PhysicsHz=120,All=Summary(measured),Cutting=Summary(measured.Where(r=>r.Cutting)),
            PhysicsWorkers=workers,
            PhysicsExecution=model.InspectJobs(),
            Appearance=appearance?.Inspect(),
            LatencyDiagnostic=latencyDiagnostic,
            AllocationDiagnostic=allocationDiagnostic,
            JobTimingDiagnostic=jobTimingDiagnostic,
            NoGcWindow=new {Requested=flags.Contains("--no-gc-window"),Started=noGcStarted,EndedWithinBudget=noGcEnded,BudgetBytes=noGcBudget},
            ActualTopologyChanges=Summary(measured.Where(r=>r.CutAccepted)),
            SliceCutToSettle=Summary(measured.Where(r=>r.SliceActive)),
            SliceFalling=Summary(measured.Where(r=>r.SliceActive&&!r.Cutting&&r.Slice is {Detached:true})),
            SliceCycles=sliceCycles,FinalSlice=sliceMode?(SoftMeatSliceDiagnostics?)model.InspectSlice():null,
            FrameIntervals= intervals.Length==0?null:new {Count=intervals.Length,MeanMs=intervals.Average(),
                P95Ms=intervals[(int)((intervals.Length-1)*.95)],MaximumMs=intervals[^1],
                MeanFrameStartFps=1000/intervals.Average(),Over1667=intervals.Count(v=>v>1000.0/60)},
            CompleteOneSecondWindows=completeSeconds.Length==0?null:new {Count=completeSeconds.Length,
                MinimumStartedFrames=completeSeconds.Min(),MaximumStartedFrames=completeSeconds.Max()},
            RunMilliseconds=runMs,TotalMilliseconds=start.Elapsed.TotalMilliseconds,
            Presented=finalPresent,ProducerResources=producerResources,ConsumerResources=consumerResources,
            CleanupPassed=cleanup,OrdinaryImageReadbackBytes=ordinaryImageBytes,
            FinalDiagnostics=model.Inspect(),ProductSha256=hash,FinalState=model.StateFingerprint(),
            FinalTopology=model.InspectTopology(),
            Scope="CPU input/cut/solve/quality/surface + 1080p GPU draw/share + consumer Present reply. FIFO, 3 Present contexts. Work time excludes startup, pacing and observation buffering/logging; frame intervals include pacing and observations. Fixed 2x120Hz steps per benchmark frame. Present receipts are resource-retirement fences, not physical scanout measurements. Recording runs are excluded from 60FPS claims." };
        File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,Pretty));
        return status=="completed"&&cleanup&&ordinaryImageBytes==0?0:1;
    }
    private static string FindAppearanceTools()
    {
        for(var directory=new DirectoryInfo(AppContext.BaseDirectory);directory is not null;directory=directory.Parent)
            if(File.Exists(Path.Combine(directory.FullName,".tools/slang-2026.19/bin/slangc.exe"))
                &&File.Exists(Path.Combine(directory.FullName,"assets/shaders/w66-forward/forward.slang")))return directory.FullName;
        throw new IOException("MEAT_APPEARANCE_FIXED_COMPILER_NOT_FOUND");
    }
}
