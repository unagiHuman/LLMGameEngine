using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering.PipelineProbe;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Windows;

/// <summary>Small Windows authoring preview. The readback/GDI cost is explicit; it is not a new engine runtime.</summary>
internal sealed unsafe class TrailWindow : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint Procedure(nint hwnd, uint message, nuint w, nint l);
    private static readonly Dictionary<nint, TrailWindow> windows = [];
    private readonly Procedure procedure = Route;
    private readonly string className = "LanternTrail-" + Guid.NewGuid().ToString("N");
    private readonly nint module = NativeDemo.Module(null);
    private readonly TrailRuntime runtime;
    private readonly HashSet<int> keys = [];
    private readonly string output;
    private nint window, label;
    private byte[] pixels = [];
    private bool paused, previewing, closed, registered, disposed;
    private int captures, frames;
    private string? error;
    private long requestSequence;
    private string? requestHash;
    private long requestWrite = -1, requestLength = -1;
    internal sealed record Request(long Sequence, string Action, TrailLook? Look = null, string? Name = null);
    internal TrailWindow(TrailRuntime runtime, string output)
    {
        this.runtime = runtime; this.output = output;
        nint name = Marshal.StringToHGlobalUni(className);
        try
        {
            var c = new NativeDemo.WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(procedure), Instance = module, ClassName = name, Background = 6 };
            if (NativeDemo.Register(ref c) == 0) throw new InvalidOperationException("WINDOW_REGISTER"); registered = true;
        }
        finally { Marshal.FreeHGlobal(name); }
        window = NativeDemo.Create(0, className, "LANTERN TRAIL | collect 3 lights, unlock the gate", 0x00ca0000, 110, 80, 1060, 760, 0, 0, module, 0);
        if (window == 0) throw new InvalidOperationException("WINDOW_CREATE"); windows.Add(window, this);
        label = NativeDemo.Create(0, "STATIC", "", 0x50000000, 16, 12, 1015, 98, window, 0, module, 0);
        NativeDemo.Show(window, 5); NativeDemo.Update(window); NativeDemo.Foreground(window);
    }
    private static nint Route(nint hwnd, uint message, nuint w, nint l)
    {
        if (!windows.TryGetValue(hwnd, out var view)) return NativeDemo.Default(hwnd, message, w, l);
        try
        {
            if (message is 0x100 or 0x101)
            {
                int key = (int)w; bool down = message == 0x100;
                if (down) view.keys.Add(key); else view.keys.Remove(key);
                if (down && ((long)l & (1L << 30)) == 0) view.Action(key);
                return 0;
            }
            if (message == 0x1c && w == 0) { view.keys.Clear(); view.paused = true; }
            if (message == 0xf)
            {
                nint dc = NativeDemo.BeginPaint(hwnd, out var paint);
                try { view.Paint(dc); } finally { NativeDemo.EndPaint(hwnd, ref paint); }
                return 0;
            }
            if (message == 2) { view.closed = true; windows.Remove(hwnd); view.window = 0; return 0; }
        }
        catch (Exception e) { view.error = e.Message; view.paused = true; }
        return NativeDemo.Default(hwnd, message, w, l);
    }
    private void Action(int key)
    {
        if (key == 27) NativeDemo.Destroy(window);
        else if (key == 32) paused = !paused;
        else if (key is 49 or 50)
        {
            previewing = true; runtime.Preview(key == 49 ? LanternTrail.TrailLook.Day : LanternTrail.TrailLook.Night);
        }
        else if (key == 13) { runtime.Commit(); previewing = false; }
        else if (key == 8) { if (runtime.Revert()) previewing = false; }
        else if (key == 80) { paused = true; runtime.Capture("manual-" + (++captures), native1080: true); }
        else if (key == 73) File.WriteAllText(Path.Combine(output, "current.json"), JsonSerializer.Serialize(runtime.Inspect(), TrailRuntime.Json));
    }
    internal void Run(double seconds = 0, bool smoke = false)
    {
        var clock = Stopwatch.StartNew(); double previous = 0, accumulator = 0; int simulated = 0, smokeStage = 0;
        long previewTick = -1;
        if (smoke) NativeDemo.Send(window, 0x100, 68, 0); // Own window's real key-message route, then the same fixed-step input path.
        while (!closed && (seconds <= 0 || clock.Elapsed.TotalSeconds < seconds))
        {
            while (NativeDemo.Peek(out var message, 0, 0, 0, 1) != 0) { NativeDemo.Translate(ref message); NativeDemo.Dispatch(ref message); }
            if (closed) break;
            ReadRequest();
            double now = clock.Elapsed.TotalSeconds; accumulator += Math.Min(now - previous, .125); previous = now;
            int catchup = 0;
            while (accumulator >= 1d / LanternTrail.TrailGame.TicksPerSecond && catchup++ < 8)
            {
                accumulator -= 1d / LanternTrail.TrailGame.TicksPerSecond;
                if (!paused && !previewing)
                {
                    runtime.Game.Step(new((Held(68) || Held(39) ? 1 : 0) - (Held(65) || Held(37) ? 1 : 0),
                        (Held(87) || Held(38) ? 1 : 0) - (Held(83) || Held(40) ? 1 : 0), Held(16)));
                    simulated++;
                }
            }
            if (accumulator >= 1d / LanternTrail.TrailGame.TicksPerSecond) accumulator = 0;
            var capture = runtime.Draw(); pixels = capture.ColorRgba;
            for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            frames++;
            var progress = runtime.Game.Capture().Get("progress");
            string phase = progress.Read(runtime.Game.State.Won) ? "CLEAR!" : $"LIGHTS {progress.Read(runtime.Game.State.Count)}/3";
            NativeDemo.Text(label, $"LANTERN TRAIL   |   {phase}   |   {(paused || previewing ? "PAUSED" : "PLAYING")}   |   Tick {runtime.Game.World.Tick}\r\n"
                + "WASD / arrows: move   Shift: dash   Space: pause   1: day preview   2: night preview\r\n"
                + "Enter: accept   Backspace: revert   P: pause + 1080p capture   I: inspect   Esc: quit\r\n"
                + (error ?? runtime.Error ?? $"Look {runtime.Shown.Id}; preview 512x288 Vulkan → GDI. Captures: {output}"));
            NativeDemo.Invalidate(window, 0, 0); NativeDemo.Update(window);
            if (smoke && smokeStage == 0 && simulated >= 8)
            {
                NativeDemo.Send(window, 0x101, 68, 0); NativeDemo.Send(window, 0x100, 50, 0);
                previewTick = runtime.Game.World.Tick; smokeStage = 1;
            }
            else if (smoke && smokeStage == 1 && frames >= 12)
            {
                if (runtime.Game.World.Tick != previewTick || runtime.Shown != LanternTrail.TrailLook.Night) throw new InvalidOperationException("WINDOW_PREVIEW_FREEZE_FAILED");
                NativeDemo.Send(window, 0x100, 13, 0); smokeStage = 2;
            }
            else if (smoke && smokeStage == 2 && frames >= 14) { NativeDemo.Send(window, 0x100, 49, 0); smokeStage = 3; }
            else if (smoke && smokeStage == 3 && frames >= 16) { NativeDemo.Send(window, 0x100, 8, 0); smokeStage = 4; }
            else if (smoke && smokeStage == 4 && frames >= 18)
            {
                File.WriteAllText(Path.Combine(output, "request.json"), JsonSerializer.Serialize(new Request(1, "preview", TrailLook.Day with { Id = "file-candidate", Intensity = 2.9f }), TrailRuntime.Json));
                smokeStage = 5;
            }
            else if (smoke && smokeStage == 5 && frames >= 20)
            {
                if (runtime.Shown.Id != "file-candidate" || runtime.Shown.Intensity != 2.9f) throw new InvalidOperationException("FILE_PREVIEW_FAILED");
                File.WriteAllText(Path.Combine(output, "request.json"), JsonSerializer.Serialize(new Request(2, "revert"), TrailRuntime.Json));
                smokeStage = 6;
            }
            else if (smoke && smokeStage == 6 && frames >= 22)
            {
                if (runtime.Shown != TrailLook.Night || runtime.Pending || !File.Exists(Path.Combine(output, "response.json"))) throw new InvalidOperationException("FILE_REVERT_FAILED");
                smokeStage = 7;
            }
            Thread.Sleep(1);
        }
        if (smoke)
        {
            long x = runtime.Game.Capture().Get("player").Read(runtime.Game.State.X);
            if (x <= 0 || smokeStage != 7 || runtime.Shown != LanternTrail.TrailLook.Night || runtime.Pending) throw new InvalidOperationException("WINDOW_INPUT_SMOKE_FAILED");
            File.WriteAllText(Path.Combine(output, "window-smoke.json"), JsonSerializer.Serialize(new { status = "passed", frames, simulated, playerX = x,
                previewTick, accepted = runtime.Accepted.Id, smokeStage,
                path = "WM_KEYDOWN → held keys → fixed Tick → LogicInputBatch → ILogicRule → LogicSnapshot → RenderSceneBuilder → Vulkan → GDI" }, TrailRuntime.Json));
        }
    }
    private bool Held(int key) => keys.Contains(key);
    private void ReadRequest()
    {
        string path = Path.Combine(output, "request.json");
        if (!File.Exists(path)) return;
        string hash;
        Request? request = null;
        try
        {
            var info = new FileInfo(path);
            if (info.LastWriteTimeUtc.Ticks == requestWrite && info.Length == requestLength) return;
            requestWrite = info.LastWriteTimeUtc.Ticks; requestLength = info.Length;
            if (requestLength > 64 * 1024) throw new InvalidDataException("REQUEST_TOO_LARGE");
            byte[] bytes = File.ReadAllBytes(path); hash = TrailRuntime.Hash(bytes);
            if (hash == requestHash) return;
            requestHash = hash;
            request = JsonSerializer.Deserialize<Request>(bytes, TrailRuntime.Json) ?? throw new InvalidDataException("REQUEST_NULL");
            if (request.Sequence <= requestSequence) return;
            requestSequence = request.Sequence;
            switch (request.Action)
            {
                case "inspect": break;
                case "pause": paused = true; break;
                case "resume":
                    if (runtime.Pending) throw new InvalidOperationException("ACCEPT_OR_REVERT_FIRST");
                    paused = previewing = false; break;
                case "preview":
                    previewing = true;
                    if (!runtime.Preview(request.Look ?? throw new InvalidDataException("LOOK_REQUIRED"))) throw new InvalidOperationException(runtime.Error);
                    break;
                case "accept": runtime.Commit(); previewing = false; break;
                case "revert": if (!runtime.Revert()) throw new InvalidOperationException(runtime.Error); previewing = false; break;
                case "capture": paused = true; runtime.Capture(request.Name ?? ("request-" + request.Sequence), native1080: true); break;
                default: throw new InvalidDataException("REQUEST_ACTION");
            }
            Reply(request.Sequence, "applied", null); error = null;
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        { error = e.Message; Reply(request?.Sequence, "rejected", error); }
    }
    private void Reply(long? sequence, string status, string? reason)
    {
        runtime.Operations.Add(new { operation = "host-request", sequence, status, reason, tick = runtime.Game.World.Tick });
        string path = Path.Combine(output, "response.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(new { sequence, status, reason, current = runtime.Inspect() }, TrailRuntime.Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }
    private void Paint(nint dc)
    {
        if (pixels.Length == 0) return;
        var info = new NativeDemo.BitmapInfo { Size = 40, Width = 512, Height = -288, Planes = 1, Bits = 32, ImageBytes = 512 * 288 * 4 };
        NativeDemo.StretchMode(dc, 3);
        fixed (byte* p = pixels) NativeDemo.Stretch(dc, 16, 118, 1024, 576, 0, 0, 512, 288, p, ref info, 0, 0xcc0020);
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        if (window != 0) NativeDemo.Destroy(window);
        if (registered) NativeDemo.Unregister(className, module);
    }
}
