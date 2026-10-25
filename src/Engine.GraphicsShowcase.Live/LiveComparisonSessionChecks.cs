using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static class LiveComparisonSessionChecks
{
    internal static int Run(string output)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var checks = new List<string>();
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        void Reject(Action action, string name)
        { try { action(); } catch (RenderContractException) { checks.Add(name); return; } throw new InvalidOperationException(name); }
        try
        {
            var session = new LiveComparisonSession(output); int resets = 0;
            var camera = ForwardCamera.Game;
            void Run(LiveSessionRequest request) => session.Execute(request, 2, camera, 1, "source", _ => resets++, null);
            Reject(() => Run(new("bad-revision",2,"seek",Time:4)), "stale revision is rejected before History or clock mutation");
            Check(resets == 0 && session.Elapsed(2) == 2 && !session.Paused, "rejected seek retains preview state");
            Reject(() => Run(new("bad-time",1,"seek",Time:float.NaN)), "nonfinite clock rejected");
            Reject(() => Run(new("out-of-range",1,"seek",Time:90000)), "clock outside the common 86400-second contract rejected before reset");
            Reject(() => Run(new("past-end",1,"capture","late",StartTime:86400,WarmupFrames:1)), "replay end outside the time contract rejected");
            Run(new("bookmark",1,"bookmark-save","shore"));
            Run(new("restore",1,"bookmark-restore","shore"));
            Check(session.Camera(camera with { Exposure = 2 }).Exposure == 2, "bookmark retains current lighting and exposure");
            Run(new("free",1,"camera-free"));
            Check(!session.HasCameraOverride, "free camera control can be restored after a bookmark");
            Run(new("authored",1,"camera-authored"));
            Check(session.UseAuthoredCamera, "authored camera explicitly bypasses free-camera pose");
            Run(new("free-again",1,"camera-free"));
            Reject(() => Run(new("bad-name",1,"bookmark-save","../escape")), "path-like names rejected");
            Run(new("pause",1,"pause")); session.Advance(.1f,false);
            Check(session.Elapsed(0) == 2, "pause retains its own clock independently of consumer pause");
            Run(new("play",1,"play")); session.Advance(.1f,false);
            Check(session.Elapsed(0) > 2, "play continues from retained clock");
            Run(new("seek",1,"seek",Time:3));
            Check(session.Elapsed(0) == 3 && session.Paused, "seek sets an explicit held clock");
            Run(new("capture-a",1,"capture","A",StartTime:1,StepSeconds:.02f,WarmupFrames:2));
            Check(session.Busy && session.Elapsed(0) == 1 && session.CaptureForFrame(1,"source",camera) is null, "replay starts cold before final capture");
            session.Submitted(); Check(session.Elapsed(0) == 1.02f,"replay clock advances by its declared step");
            session.Submitted(); var token = session.CaptureForFrame(1,"source",camera)!;
            Check(token.Time == 1.04f && token.WarmupFrames == 2 && !token.ModuleReset, "capture carries frame-specific schedule and reset scope");
            Reject(() => session.CaptureForFrame(2,"source",camera), "revision drift during replay is rejected");
            session.Submitted(); Check(session.WaitingCapture,"replay holds adoption until capture acknowledgement");
            string missing = Path.Combine(output,"missing.png"); session.Complete(token,1,missing);
            Check(!session.Busy && session.CompletedCaptures == 0,"failed capture releases session without installing a label");
            Check(!session.HasCameraOverride, "capture releases its temporary camera lock even after image failure");
            var pose = LiveSessionPose.Capture(camera);
            var a = new LiveSessionImage(token,1,missing,"hash",16,16);
            var b = a with { Capture = token with { WarmupFrames = 3 } };
            Reject(() => LiveComparisonSession.ValidatePair(a,b),"different warmup conditions are rejected before image IO");
            Reject(() => (pose with { ViewProjection = new float[16] }).Apply(camera),"singular camera rejected");
            File.WriteAllText(Path.Combine(output,"session.request.json"),"{\"id\":\"../escape\",\"expectedRevision\":1,\"command\":\"pause\"}");
            Check(!session.TryProcess(3,camera,1,"source",_=>resets++,null)
                && File.Exists(Path.Combine(output,"session","invalid.reply.json")),"invalid request ID cannot escape session directory");
            File.WriteAllText(Path.Combine(output,"session.request.json"),"{\"id\":\"duplicate\",\"id\":\"shadow\",\"expectedRevision\":1,\"command\":\"pause\"}");
            Check(!session.TryProcess(3,camera,1,"source",_=>resets++,null),"duplicate JSON fields rejected");
            File.WriteAllText(Path.Combine(output,"checks.json"),JsonSerializer.Serialize(new LiveSessionCheckReport("passed",checks.ToArray(),null),LiveSessionJson.Default.LiveSessionCheckReport));
            Console.WriteLine("comparison session checks: " + checks.Count); return 0;
        }
        catch(Exception error)
        {
            File.WriteAllText(Path.Combine(output,"checks.json"),JsonSerializer.Serialize(new LiveSessionCheckReport("failed",checks.ToArray(),error.ToString()),LiveSessionJson.Default.LiveSessionCheckReport));
            Console.Error.WriteLine(error); return 1;
        }
    }
}
internal sealed record LiveSessionCheckReport(string Status,string[] Checks,string? Failure);
