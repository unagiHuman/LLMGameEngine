using System.Diagnostics;
using System.Text.Json;
using Engine.Rendering.PipelineProbe;
using Samples.LanternTrail;
using Engine.Rendering;

namespace Samples.LanternTrail.Windows;

internal sealed class TrailWindow : IDisposable
{
    private readonly TrailRuntime runtime;
    internal readonly TrailGpuView View;
    private readonly string output;
    private int[] keys = [];
    private readonly Queue<PrimaryAction> primary=[];
    private PointerSample pointer=new(32768,32768);
    private long actionSequence;
    internal readonly List<object> InputTape=[];
    private readonly List<object> inputEvents=[];private int droppedInputTicks;
    private bool paused, previewing, closed;
    private bool focused = true;
    private string? pauseReason;
    internal (string State, string? Reason) Playback => !focused ? ("paused", "focus-lost") : previewing ? ("previewing", "preview") : paused ? ("paused", pauseReason) : ("running", null);
    private int captures;
    private string? error;
    internal Response? LastCommand { get; private set; }
    private long requestSequence;
    private string? requestHash;
    private long requestWrite = -1, requestLength = -1;
    internal sealed record Request(long Sequence, string Action, TrailLook? Look = null, string? Name = null, long? ExpectedRevision = null,string? Payload=null);
    internal sealed record Response(long? Sequence, string Status, string? Reason, object Current);
    internal TrailWindow(TrailRuntime runtime, string output)
    {
        this.runtime = runtime; this.output = output;
        View = new(runtime.Package(), runtime.Frame(), Path.Combine(output, "gpu-view")); runtime.View = View;
        runtime.Playback = () => Playback;
    }
    private void Action(int key)
    {
        if (!focused && key != 27) return;
        string? action=key switch {27=>"close",32=>"toggle-pause",49 or 50=>"preview",13=>"accept",8=>"revert",82=>"retire",78=>"next-layout",80=>"capture",73=>"inspect",116=>"save",120=>"load",_=>null};
        if(action is not null) Execute(action,key is 49 or 50?new(0,action,key==49?TrailLook.Day:TrailLook.Night):null);
    }
    internal ShowcaseMessage Draw(bool capture = false)
    {
        using var state = JsonDocument.Parse(runtime.Code.State());var progress=state.RootElement;
        string phase=progress.GetProperty("won").GetBoolean()?"CLEAR!":progress.TryGetProperty("summary",out var summary)?summary.GetString()!:$"LIGHTS {progress.GetProperty("count").GetInt64()}/3";
        var reply = View.Present(runtime.Frame(), $"{runtime.Code.Title} | {phase} | {(error is not null ? error[..Math.Min(error.Length,100)] : paused || previewing ? "PAUSED" : "PLAYING")} | Tick {runtime.TickNumber} | {runtime.Shown.Id} | {(runtime.Code.UsesPointer?"LMB fire / R return / N next":"WASD/Shift")} | Space pause | 1/2 preview | Enter accept | Backspace revert | P capture | I inspect | Esc", capture);
        closed |= reply.Close;
        if (reply.Input is { } input)
        {
            keys = input.Held;pointer=new(input.PointerX,input.PointerY,input.PointerInside);
            foreach (var item in input.Events)
            {
                if (item.Kind == "focus") { focused = item.Active; if (!focused) { paused = true; pauseReason = "focus-lost";primary.Clear(); } }
                else if (item.Kind == "press") Action(item.Key);
                else if(item.Kind=="primary"&&runtime.Code.UsesPointer&&focused&&!paused&&!previewing)
                {
                    using var s=JsonDocument.Parse(runtime.Code.State());actionSequence=Math.Max(actionSequence,s.RootElement.GetProperty("lastSequence").GetInt64());
                    var target=runtime.Code.Aim(new(item.X,item.Y));primary.Enqueue(new(++actionSequence,target));
                    inputEvents.Add(new {tick=runtime.TickNumber+1,sequence=actionSequence,pointerX=item.X,pointerY=item.Y,aim=target,cameraRevision=runtime.Revision});
                }
                else if(item.Kind=="primary") {}
                else throw new InvalidDataException("INPUT_EVENT_KIND");
            }
            focused = input.Active;
            if (!focused) { paused = true; pauseReason = "focus-lost"; keys = []; }
        }
        if (reply.Paused) paused = true; // Includes focus loss: the consumer clears its held keys.
        if (reply.Capture) Execute("capture");
        return reply;
    }
    internal void Run()
    {
        var clock = Stopwatch.StartNew(); double previous = 0, accumulator = 0;
        while (!closed)
        {
            ReadRequest();
            double now = clock.Elapsed.TotalSeconds; accumulator += Math.Min(now - previous, .125); previous = now;
            int catchup = 0;
            while (accumulator >= 1d / TrailGame.TicksPerSecond && catchup++ < 8)
            {
                accumulator -= 1d / TrailGame.TicksPerSecond;
                Advance();
            }
            if (accumulator >= 1d / TrailGame.TicksPerSecond) accumulator = 0;
            Draw();
        }
    }
    internal void StepKeys()
    {
        if(runtime.Code.UsesPointer)
        {
            var aim=pointer.Inside?runtime.Code.Aim(pointer):new QuantizedAim(0,-350,0);
            PrimaryAction? shot=primary.TryDequeue(out var action)?action:null;
            InputTape.Add(new{tick=runtime.TickNumber+1,aim,primary=shot is {} p?new{sequence=p.Sequence,aim=p.Target}:null,cameraRevision=runtime.Revision});
            if(InputTape.Count>8192){InputTape.RemoveAt(0);droppedInputTicks++;}
            runtime.Code.PointerTick(aim,shot);return;
        }
        bool Held(int key) => keys.Contains(key);
        runtime.Code.SetLook(runtime.Shown==TrailLook.Night?1:0);
        runtime.Code.Controls((Held(68)||Held(39)?1:0)-(Held(65)||Held(37)?1:0),
            (Held(87)||Held(38)?1:0)-(Held(83)||Held(40)?1:0),Held(16));
    }
    internal void Advance(TrailInput? input = null)
    {
        if (paused || previewing || !focused) return;
        if (input is { } value) runtime.Code.Tick(value.X,value.Z,value.Dash); else StepKeys();
    }
    internal Response Apply(Request request)
    {
        try
        {
            if (request.Sequence <= requestSequence) return Reply(request.Sequence, "duplicate", "SEQUENCE_ALREADY_SEEN");
            requestSequence = request.Sequence;
            if (request.Action is "preview" or "accept" or "revert" or "pause" or "resume")
            {
                if (!request.ExpectedRevision.HasValue) throw new InvalidOperationException("EXPECTED_REVISION_REQUIRED");
                if (request.ExpectedRevision != runtime.Revision) throw new InvalidOperationException("STALE_REVISION: inspect and retry with the current revision");
            }
            return Execute(request.Action, request);
        }
        catch (Exception e) when (ExpectedFailure(e))
        { error = e.Message; return Reply(request.Sequence, "rejected", error); }
    }
    private static bool ExpectedFailure(Exception e) => e is not TrailGpuView.DisconnectedException
        && e is KeyNotFoundException or FormatException or JsonException or IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;
    private Response Execute(string action, Request? request = null)
    {
        try
        {
            if(action!="inspect")primary.Clear();
            switch (action)
            {
                case "game": if(request!.Name is "trial" or "restart" or "next-layout"&&(previewing||runtime.Pending))throw new InvalidOperationException("ACCEPT_OR_REVERT_FIRST");runtime.Code.Command(request!.Name??"",request.Payload??"{}");File.WriteAllText(Path.Combine(output,"trial-result.json"),runtime.Code.State());break;
                case "retire": runtime.Code.Command("retire","{}");File.WriteAllText(Path.Combine(output,"trial-result.json"),runtime.Code.State());paused=true;pauseReason="retired";break;
                case "next-layout": if(previewing||runtime.Pending)throw new InvalidOperationException("ACCEPT_OR_REVERT_FIRST");runtime.Code.Command("next-layout","{}");paused=previewing=false;pauseReason=null;break;
                case "inspect": File.WriteAllText(Path.Combine(output,"current.json"),JsonSerializer.Serialize(runtime.Inspect(),TrailRuntime.Json)); break;
                case "close": closed=true;break;
                case "toggle-pause": if(!focused)throw new InvalidOperationException("FOCUS_REQUIRED");paused=!paused;pauseReason=paused?"user":null;break;
                case "pause": paused = true; pauseReason = "user"; break;
                case "resume":
                    if (!focused) throw new InvalidOperationException("FOCUS_REQUIRED");
                    if (runtime.Pending) throw new InvalidOperationException("ACCEPT_OR_REVERT_FIRST");
                    paused = previewing = false; pauseReason = null; break;
                case "preview":
                    if (!runtime.Preview(request!.Look ?? throw new InvalidDataException("LOOK_REQUIRED"))) throw new InvalidOperationException(runtime.Error);
                    previewing = true; break;
                case "accept": runtime.Commit(); previewing = false; break;
                case "revert": if (!runtime.Revert()) throw new InvalidOperationException(runtime.Error); previewing = false; break;
                case "capture": paused = true; pauseReason = "capture"; runtime.Capture(request?.Name ?? (request is null?"manual-"+(++captures):"request-"+request.Sequence), native1080: true); break;
                case "save": runtime.SaveGame(); break;
                case "load": paused = true; pauseReason = "user"; runtime.LoadGame(); break;
                default: throw new InvalidDataException("REQUEST_ACTION");
            }
            error = null; return Reply(request?.Sequence, "applied", null);
        }
        catch (Exception e) when (ExpectedFailure(e))
        { error = e.Message; return Reply(request?.Sequence, "rejected", error); }
    }
    internal void ReadRequest()
    {
        string path = Path.Combine(output, "request.json");
        if (!File.Exists(path)) return;
        try
        {
            var info = new FileInfo(path);
            if (info.LastWriteTimeUtc.Ticks == requestWrite && info.Length == requestLength) return;
            requestWrite = info.LastWriteTimeUtc.Ticks; requestLength = info.Length;
            if (requestLength > 64 * 1024) throw new InvalidDataException("REQUEST_TOO_LARGE");
            byte[] bytes = File.ReadAllBytes(path); string hash = TrailRuntime.Hash(bytes);
            if (hash == requestHash) return;
            requestHash = hash;
            Apply(JsonSerializer.Deserialize<Request>(bytes, TrailRuntime.Json) ?? throw new InvalidDataException("REQUEST_NULL"));
        }
        catch (Exception e) when (ExpectedFailure(e))
        { error = e.Message; Reply(null, "rejected", error); }
    }
    private Response Reply(long? sequence, string status, string? reason)
    {
        runtime.Operations.Add(new { operation = "host-request", sequence, status, reason, tick = runtime.TickNumber, revision = runtime.Revision });
        var result = LastCommand = new Response(sequence, status, reason, runtime.Inspect());
        string path = Path.Combine(output, "response.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(result, TrailRuntime.Json)); File.Move(path + ".tmp", path, overwrite: true);
        return result;
    }
    public void Dispose() { File.WriteAllText(Path.Combine(output,"pointer-tape.json"),JsonSerializer.Serialize(new{ticks=InputTape,events=inputEvents,droppedInputTicks},TrailRuntime.Json));runtime.Playback = null; runtime.View = null; View.Dispose(); }
}
