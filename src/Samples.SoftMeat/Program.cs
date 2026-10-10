using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.PipelineProbe;

namespace Samples.SoftMeat;

internal sealed record Wire(string Kind, SharedGpuConnection? Connection=null, SharedGpuFrame? Frame=null,
    SharedGpuRelease? Release=null, MouseState? Input=null, SharedGpuResources? Resources=null,
    SharedGpuPresentObservation? Present=null, bool Capture=false, string? Title=null, string? Failure=null);
internal sealed record FrameRow(int Frame, bool Warmup, bool Cutting, bool CutAccepted, string CutReason,
    int AffectedTets, int Nodes, int Tets, int Pieces, bool Grabbed, int CutTriangles, double InputMs, double CutMs, double PhysicsMs,
    double MeshMs, double DrawMs, double PresentReplyMs, double WorkMs, double IntervalMs,
    double MinimumVolumeRatio, double MaximumStrain, long AppliedSteps, long RejectedSteps);

internal static class Program
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented=false };
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented=true };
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
            var checks=SoftMeatChecks.Run();
            File.WriteAllText(Path.Combine(checkOutput,"checks.json"),JsonSerializer.Serialize(checks,Pretty));
            Console.WriteLine($"{checks.Count(c=>c.Passed)}/{checks.Length} checks passed");
            return checks.All(c=>c.Passed)?0:1;
        }
        var options=new Dictionary<string,string>();
        var flags=new HashSet<string>();
        for(int i=0;i<args.Length;i++)
        {
            if(args[i] is "--consumer" or "--bench" or "--record" or "--progressive" or "--stroke-end" or "--pace60") { flags.Add(args[i]); continue; }
            if(i+1>=args.Length || args[i] is not ("--output" or "--shaders" or "--frames" or "--warmup"))
                throw new ArgumentException("Use --output <new> --shaders <path> [--bench --frames 1800 --warmup 180] [--record].");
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
        bool paced=!bench||flags.Contains("--pace60");
        int limit=int.Parse(options.GetValueOrDefault("--frames",bench?"1800":"0"));
        int warmup=int.Parse(options.GetValueOrDefault("--warmup","180"));
        if(limit<0||limit>36000||warmup<0||warmup>1200) throw new ArgumentException("MEAT_FRAME_LIMIT");
        var rows=new List<FrameRow>(limit>0?limit:4096);
        var cuts=new List<object>();
        var inputEvents=new List<object>();
        string product=Path.Combine(AppContext.BaseDirectory,"Samples.SoftMeat.dll");
        string hash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(product)));
        var scene=new MeatScene(hash); var model=new SoftMeatModel();
        ForwardRenderer? renderer=null; Process? child=null; Task<string>? errors=null;
        SharedGpuResources? consumerResources=null; SharedGpuPresentObservation? finalPresent=null;
        ForwardNativeResources? producerResources=null;
        string status="failed",device="",failure=""; long ordinaryImageBytes=0;
        var start=Stopwatch.StartNew(); double runMs=0;
        try
        {
            string shaders=Path.GetFullPath(options["--shaders"]);
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),
                Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),
                Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            renderer=new(paths,null,null,gpuPresentation:true);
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
            long previousStart=0;
            using var pacer=new MeatFramePacer(paced);
            var run=Stopwatch.StartNew();
            for(int frame=0;limit==0||frame<limit+warmup;frame++)
            {
                pacer.Wait();
                long frameStart=Stopwatch.GetTimestamp();
                double interval=previousStart==0?0:Stopwatch.GetElapsedTime(previousStart,frameStart).TotalMilliseconds;
                previousStart=frameStart;
                long stage=Stopwatch.GetTimestamp(); bool cutting=false;
                if(!bench && inputEvents.Count<40000 && (mouse.Cancelled||mouse.Reset||mouse.Edges is {Length:>0}))
                    inputEvents.Add(new { frame,Input=mouse });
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
                        cuts.Add(new { frame,result.Reason,result.AffectedTets,model.NodeCount,model.TetCount,
                            model.PieceCount,BladeDepth=Vector3.Distance(a,b) });
                    }
                    cutMs+=Ms(cutStart);
                }
                if(bench)
                {
                    int phase=frame%600;
                    if(phase==0) { model=new(); tick=0; grabbed=false; }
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
                else
                {
                    if(mouse.Cancelled) { model.ReleaseGrab();grabbed=blade=false; }
                    if(mouse.Reset) { model=new();tick=0;accumulator=0;grabbed=blade=false;cutFeedback=""; }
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
                            bladeDepth=edge.Shallow? .10f:.60f;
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
                while(accumulator>=1.0/120-.0000001) { model.Step(1.0/120);accumulator-=1.0/120;tick++; }
                var diagnostics=model.Inspect();
                int pieces=model.PieceCount;
                if(!diagnostics.IsFinite || diagnostics.MinimumVolumeRatio<.199999 || diagnostics.MaximumStrain>2)
                    throw new InvalidOperationException($"MEAT_PHYSICS_QUALITY frame={frame} volume={diagnostics.MinimumVolumeRatio} strain={diagnostics.MaximumStrain}");
                double physicsMs=Ms(stage);stage=Stopwatch.GetTimestamp();
                var input=scene.Frame(model,tick,displayA,displayB);
                double meshMs=Ms(stage); stage=Stopwatch.GetTimestamp();
                var gpu=renderer.DrawSharedGpuFrame(input,frame+1L);
                double drawMs=Ms(stage);
                var readback=renderer.LastReadbackObservation();
                ordinaryImageBytes+=checked((long)(readback?.HostMappedBytes??0));
                stage=Stopwatch.GetTimestamp();
                bool capture=record && frame%15==0 || !bench && mouse.Capture;
                Send(child.StandardInput,new("frame",Frame:gpu,Capture:capture,
                    Title:frame%30==0?$"Soft meat | {pieces} pieces | Left grab / Right cut / Shift shallow / Middle orbit / R reset | {cutFeedback}":null));
                var presented=Receive(child.StandardOutput);
                renderer.AcknowledgeSharedGpuRelease(presented.Release??throw new IOException("MEAT_RELEASE"));
                finalPresent=presented.Present;previous=mouse;mouse=presented.Input??throw new IOException("MEAT_INPUT");
                double presentMs=Ms(stage),workMs=Ms(frameStart);
                // Buffer observations in memory; file I/O and screenshots are outside the main benchmark.
                if(rows.Count<40000) rows.Add(new(frame,frame<warmup,cutting,cut.Accepted,cut.Reason,cut.AffectedTets,
                    model.NodeCount,model.TetCount,pieces,model.IsGrabbed,diagnostics.CutTriangles,inputMs,cutMs,physicsMs,meshMs,drawMs,presentMs,workMs,interval,
                    diagnostics.MinimumVolumeRatio,diagnostics.MaximumStrain,model.AppliedSteps-appliedBefore,model.RejectedSteps-rejectedBefore));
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
            CutMode=progressive?"per-frame finite swept blade":"one finite swept blade per right-button release",
            FrameLimit=limit,PhysicsHz=120,All=Summary(measured),Cutting=Summary(measured.Where(r=>r.Cutting)),
            ActualTopologyChanges=Summary(measured.Where(r=>r.CutAccepted)),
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
}
