using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Js;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using Microsoft.JavaScript.NodeApi;
using PointerSample = Engine.Gameplay.PointerSample;

namespace Samples.ThreeJs;

// J3 sample: three.js r174 (unmodified) drawn by the engine. The minimum public C# use is in ThreeJsSession:
//   var backend = new WebGl2Backend(800, 600);                       // WebGL2 commands -> engine Vulkan device
//   var presenter = RenderThreadWindowPresenter.CreateDefault(window.Handle, paths,
//       new() { Width = 800, Height = 600, FrameRecorder = backend }); // the product window path, render thread, 2 GPU frame slots
//   var js = new JsWebGl2Host(backend, submit, libnode); js.Run("js/host-entry.js"); // ES modules, three.js on this (game) thread
//   per frame: presenter.WaitForFrameSlot(); backend.Enqueue(js.CallFrame("frame", t, i)); presenter.TrySubmit(input);
// Modes (args):
//   check <mode 1..5> <frames> <out.png> <out.json> [flipY]   readPixels PNG after the frames (hidden window)
//   window <outDir> [frames]                                  T3 shown 600 frames; window capture vs readPixels; WM_CLOSE
//   overlap <mode> <slots 1|2> <frames> <out.json>            game/render/GPU timing (hidden window, Immediate if offered)
//   lifetime <out.json>                                       T4 with 10 canvas sizes and 100 texture recreations
//   orbit <outDir>                                            T3 + OrbitControls; drag and wheel from GameWindow-shaped values
// Shaders: THREEJS_SAMPLE_SHADERS (engine SDK shaders directory), else <exe>/shaders.
internal static class Program
{
    internal const int W = 800, H = 600, N5 = 100000;
    // Engine output / window client (the engine output minimum is 960x540). The canvas is copied over it.
    internal const int OW = 960, OH = 720;

    private static int Main(string[] args)
    {
        try
        {
            return args[0] switch
            {
                "check" => Check(args),
                "window" => Window(args),
                "overlap" => Overlap(args),
                "lifetime" => Lifetime(args),
                "orbit" => Orbit(args),
                _ => 2,
            };
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    private static int Check(string[] args)
    {
        int mode = int.Parse(args[1]), frames = int.Parse(args[2]);
        bool flipY = args.Length > 5 && args[5] == "flipY";
        using var s = new ThreeJsSession(mode, visible: false, flipY: flipY);
        s.Frame(0); s.Drain();
        double firstFrameMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        for (int i = 1; i < frames; i++) s.Frame(i);
        s.Capture(args[3]);
        s.Drain();
        File.WriteAllText(args[4], s.Summary(new() { ["frames"] = frames, ["startup"] = new Dictionary<string, object> { ["processToScriptLoadedMs"] = s.ScriptLoadedMs, ["scriptLoadMs"] = s.ScriptLoadMs, ["processToFirstFrameMs"] = firstFrameMs }, ["png"] = args[3], ["sha256"] = Sha(File.ReadAllBytes(args[3])) }));
        return 0;
    }

    private static int Window(string[] args)
    {
        string dir = args[1]; int frames = args.Length > 2 ? int.Parse(args[2]) : 600;
        Directory.CreateDirectory(dir);
        using var s = new ThreeJsSession(3, visible: true, flipY: false, present: RenderPresentMode.Fifo);
        // The canvas follows the window (like a page): 960x720, so the engine copy is 1:1.
        s.Submit(s.Js.CallFrame("setSize", OW, OH), false);
        const int W = OW, H = OH;
        int captureAt = frames / 2; bool equal = false; int diff = -1;
        var times = new List<double>();
        long last = Stopwatch.GetTimestamp();
        for (int i = 0; i < frames && s.Window.IsOpen; i++)
        {
            if (i == captureAt)
            {
                // The same frame through both paths: engine window capture (CaptureDiagnosticRgba) and three.js readPixels.
                s.Presenter.Drain();
                s.Frame(i, present: false);
                if (!s.Presenter.TryPresentNext(true, out _, captureDiagnostic: true)) throw new InvalidOperationException("PRESENT");
                var window = s.Presenter.CaptureDiagnosticRgba();
                s.Capture(Path.Combine(dir, "readpixels-t3.png"));
                var gl = s.Js.LastReadback; // bottom row first
                var top = new byte[gl.Length];
                for (int y = 0; y < H; y++) gl.AsSpan((H - 1 - y) * W * 4, W * 4).CopyTo(top.AsSpan(y * W * 4));
                if (window.Length == top.Length) { diff = 0; for (int k = 0; k < top.Length; k++) if (window[k] != top[k]) diff++; equal = diff == 0; }
                PngCapture.Write(Path.Combine(dir, "window-t3.png"), window, W, H);
                File.WriteAllText(Path.Combine(dir, "window-capture.json"), J.Write(new Dictionary<string, object>
                { ["frame"] = i, ["windowBytes"] = window.Length, ["readPixelsBytes"] = gl.Length, ["differentBytes"] = diff, ["equal"] = equal,
                  ["windowSha256"] = Sha(window), ["readPixelsTopDownSha256"] = Sha(top) }));
            }
            else s.Frame(i);
            long now = Stopwatch.GetTimestamp(); times.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds); last = now;
        }
        // Close like a user: WM_CLOSE to the window; GameWindow.BeforeClose drains the presenter.
        PostMessageW(s.Window.Handle, 0x0010, 0, 0);
        for (int k = 0; k < 200 && s.Window.IsOpen; k++) { s.Window.PumpEvents(); Thread.Sleep(5); }
        bool closed = !s.Window.IsOpen;
        File.WriteAllText(Path.Combine(dir, "window.json"), s.Summary(new()
        { ["frames"] = frames, ["closedByWmClose"] = closed, ["frameMs"] = Stats(times.Skip(60)), ["windowCaptureEqualsReadPixels"] = equal }));
        return closed && equal ? 0 : 3;
    }

    private static int Overlap(string[] args)
    {
        int mode = int.Parse(args[1]), slots = int.Parse(args[2]), frames = int.Parse(args[3]);
        using var s = new ThreeJsSession(mode, visible: false, flipY: false, present: RenderPresentMode.Immediate) { DrainEachFrame = slots == 1 };
        var rows = new List<(long start, long jsEnd, long callback, WebGl2CommandFrame frame, long submitted)>();
        for (int i = 0; i < frames; i++)
        {
            long cb0 = s.Js.CallbackTicks;
            long start = Stopwatch.GetTimestamp();
            s.Presenter.WaitForFrameSlot();
            long ready = Stopwatch.GetTimestamp();
            var f = s.Js.CallFrame("frame", i * 1000.0 / 60, i);
            long jsEnd = Stopwatch.GetTimestamp();
            s.Submit(f, false);
            s.Js.RunEventLoop();
            if (mode == 5) s.FillNext(i + 1);
            rows.Add((ready, jsEnd, s.Js.CallbackTicks - cb0, f, Stopwatch.GetTimestamp()));
            _ = start;
        }
        s.Drain();
        double ms(long t) => t * 1000.0 / Stopwatch.Frequency;
        var list = new List<Dictionary<string, double>>();
        int overlapped = 0, measured = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            double next = i + 1 < rows.Count ? ms(rows[i + 1].start - rows[0].start) : double.NaN;
            list.Add(new()
            {
                ["jsStart"] = ms(r.start - rows[0].start), ["jsEnd"] = ms(r.jsEnd - rows[0].start),
                ["js"] = ms(r.jsEnd - r.start - r.callback), ["csCopy"] = ms(r.callback),
                ["recordStart"] = ms(r.frame.RecordStartTicks - rows[0].start), ["recordEnd"] = ms(r.frame.RecordEndTicks - rows[0].start),
                ["render"] = ms(r.frame.RecordEndTicks - r.frame.RecordStartTicks),
                ["fenceObserved"] = ms(r.frame.CompletedTicks - rows[0].start), ["gpu"] = r.frame.GpuMilliseconds,
                ["frame"] = i + 1 < rows.Count ? ms(rows[i + 1].start - r.start) : double.NaN,
            });
            // Overlap: the next frame's JS ran while this frame was on the render thread or GPU.
            if (i >= 30 && i + 1 < rows.Count)
            {
                measured++;
                var n = rows[i + 1];
                if (n.start < r.frame.CompletedTicks && n.jsEnd > r.frame.RecordStartTicks) overlapped++;
            }
            _ = next;
        }
        var warm = list.Skip(30).Where(x => !double.IsNaN(x["frame"])).ToList();
        var summary = new Dictionary<string, object>
        {
            ["mode"] = mode, ["gpuFrameSlots"] = slots, ["slot1IsEmulated"] = slots == 1, ["frames"] = frames,
            ["median"] = new[] { "js", "csCopy", "render", "gpu", "frame" }.ToDictionary(k => k, k => Median(warm.Select(x => x[k]))),
            ["framesWithNextJsOverlappingThisFrame"] = overlapped, ["framesMeasured"] = measured,
            ["timeline"] = list.Skip(100).Take(6).ToList(),
        };
        File.WriteAllText(args[4], s.Summary(summary));
        return 0;
    }

    private static int Lifetime(string[] args)
    {
        var ledger = new List<Dictionary<string, object>>();
        ThreeJsSession s = new(4, visible: false, flipY: false);
        WebGl2Backend backend = s.Backend;
        try
        {
            int i = 0;
            void Note(string what) => ledger.Add(new() { ["after"] = what, ["frame"] = i, ["ledgerBytes"] = s.Backend.LedgerBytes, ["canvasResizes"] = s.Backend.CanvasResizes });
            for (; i < 30; i++) s.Frame(i);
            s.Drain(); Note("warm-up");
            (int w, int h)[] sizes = [(640, 480), (1024, 768), (800, 600), (960, 540), (1280, 720), (700, 500), (1100, 650), (820, 620), (1000, 700), (800, 600)];
            foreach (var (w, h) in sizes)
            {
                s.Submit(s.Js.CallFrame("setSize", w, h), false);
                for (int k = 0; k < 3; k++, i++) s.Frame(i);
                s.Drain(); Note($"canvas {w}x{h}");
            }
            for (int n = 1; n <= 100; n++)
            {
                s.Js.Call("recreateTexture");
                s.Frame(i++);
                if (n % 10 == 0) { s.Drain(); Note($"texture recreation {n}"); }
            }
            s.Capture(null);
            s.Drain(); Note("end");
            string summary = s.Summary(new() { ["ledger"] = ledger });
            s.Dispose(); s = null;
            long afterClose = backend.LedgerBytes;
            var o = JsonDocument.Parse(summary).RootElement;
            File.WriteAllText(args[1], J.Write(new Dictionary<string, object>
            { ["summary"] = o, ["ledgerBytesAfterClose"] = afterClose, ["backendDetached"] = backend.Detached }));
            return afterClose == 0 ? 0 : 3;
        }
        finally { s?.Dispose(); }
    }

    private static int Orbit(string[] args)
    {
        string dir = args[1]; Directory.CreateDirectory(dir);
        using var s = new ThreeJsSession(3, visible: false, flipY: false, orbit: true);
        int i = 0;
        for (; i < 30; i++) s.Frame(i);
        string before = s.Js.Call("cameraState");
        s.Capture(Path.Combine(dir, "orbit-before.png"));
        // Pointer drag and wheel as GameWindow delivers them (PointerSample, Windows wheel units). No OS input synthesis.
        var mouse = new PointerKey(InputSource.Mouse, "mouse0");
        long seq = 0;
        var events = new List<string>();
        void P(PointerEventKind kind, float x, float y) { events.Add($"{kind} {x},{y}"); s.Js.Pointer(new PointerSample(++seq, mouse, kind, new Vector2(x, y), PointerButton.Primary, W, H)); }
        P(PointerEventKind.Move, 400, 300);
        P(PointerEventKind.Down, 400, 300);
        s.Frame(i++);
        for (int k = 1; k <= 10; k++) { P(PointerEventKind.Move, 400 + 16 * k, 300 + 4 * k); s.Frame(i++); }
        P(PointerEventKind.Up, 560, 340);
        s.Frame(i++);
        string afterDrag = s.Js.Call("cameraState");
        for (int k = 0; k < 3; k++) { events.Add("wheel 120"); s.Js.Wheel(120, 560, 340); s.Frame(i++); }
        for (int k = 0; k < 5; k++) s.Frame(i++);
        string after = s.Js.Call("cameraState");
        s.Capture(Path.Combine(dir, "orbit-after.png"));
        s.Drain();
        File.WriteAllText(Path.Combine(dir, "orbit.json"), s.Summary(new()
        { ["cameraBefore"] = JsonDocument.Parse(before).RootElement, ["cameraAfterDrag"] = JsonDocument.Parse(afterDrag).RootElement,
          ["cameraAfterWheel"] = JsonDocument.Parse(after).RootElement, ["events"] = events }));
        return before != after ? 0 : 3;
    }

    internal static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
    private static double Median(IEnumerable<double> v) { var a = v.Where(x => !double.IsNaN(x)).Order().ToArray(); return a.Length == 0 ? double.NaN : a[a.Length / 2]; }
    private static Dictionary<string, double> Stats(IEnumerable<double> v)
    {
        var a = v.Order().ToArray();
        return a.Length == 0 ? new() : new() { ["median"] = a[a.Length / 2], ["p95"] = a[(int)(a.Length * .95)], ["max"] = a[^1] };
    }
    [DllImport("user32.dll")] private static extern int PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
}

/// <summary>Small JSON writer (no reflection, NativeAOT-safe).</summary>
internal static class J
{
    internal static string Write(object value)
    {
        using var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) Value(j, value);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
    private static void Value(Utf8JsonWriter j, object v)
    {
        switch (v)
        {
            case null: j.WriteNullValue(); break;
            case string s: j.WriteStringValue(s); break;
            case bool b: j.WriteBooleanValue(b); break;
            case JsonElement e: e.WriteTo(j); break;
            case int or long or double or float: double d = Convert.ToDouble(v); if (double.IsFinite(d)) j.WriteNumberValue(d); else j.WriteNullValue(); break;
            case System.Collections.IDictionary dict:
                j.WriteStartObject();
                foreach (System.Collections.DictionaryEntry kv in dict) { j.WritePropertyName((string)kv.Key); Value(j, kv.Value); }
                j.WriteEndObject(); break;
            case System.Collections.IEnumerable list:
                j.WriteStartArray(); foreach (var x in list) Value(j, x); j.WriteEndArray(); break;
            default: j.WriteStringValue(v.ToString()); break;
        }
    }
}

/// <summary>One window + engine presenter + WebGL2 backend + three.js host.</summary>
internal sealed class ThreeJsSession : IDisposable
{
    public GameWindow Window { get; }
    public WebGl2Backend Backend { get; }
    public RenderThreadWindowPresenter Presenter { get; private set; }
    public JsWebGl2Host Js { get; }
    public bool DrainEachFrame { get; init; }
    private readonly ForwardFrameInput input;
    private readonly float[] matrices;
    private readonly int mode;

    public ThreeJsSession(int mode, bool visible, bool flipY, bool orbit = false, RenderPresentMode present = RenderPresentMode.Fifo)
    {
        this.mode = mode;
        Window = new GameWindow(new InputActionMap([new InputActionBinding("close", InputSource.Keyboard, "Escape")]),
            new GameWindowOptions("Samples.ThreeJs (three.js r174 on the engine)", Program.OW, Program.OH, visible) { Resizable = false, DeviceSizedClient = true });
        Backend = new WebGl2Backend(Program.W, Program.H, Environment.GetEnvironmentVariable("THREEJS_SAMPLE_GLSL"));
        string shaders = Environment.GetEnvironmentVariable("THREEJS_SAMPLE_SHADERS") ?? Path.Combine(AppContext.BaseDirectory, "shaders");
        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("forward.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")), OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) };
        try { Presenter = Create(paths, present); }
        catch (RenderContractException e) when (e.Code == "GPU_PRESENT_MODE_UNSUPPORTED" && present != RenderPresentMode.Fifo) { Presenter = Create(paths, RenderPresentMode.Fifo); PresentMode = "Fifo (" + present + " not offered)"; }
        PresentMode ??= present.ToString();
        Window.BeforeClose = () => Presenter?.Drain();
        // The engine Forward pass runs with a minimal placeholder scene (one tiny quad); the canvas copy covers the whole output.
        string state = "threejs-sample";
        var binding = new ForwardBinding("threejs", new string('c', 64), state, Program.Sha(Encoding.UTF8.GetBytes(state)), new string('a', 64), 0, 1, 1);
        var material = new ForwardMaterial("unused", new(1, 1, 1, 1), 0, 1, [255, 255, 255, 255], new string('b', 64), "Samples.ThreeJs");
        input = new(binding, new ForwardScene([ForwardGeometry.Quad()], [material], [new(1, 0, 0, Matrix4x4.CreateScale(0.001f), false, "unused")], ForwardCamera.Patch), "Desktop", false, true, []);
        matrices = mode == 5 ? GC.AllocateArray<float>(Program.N5 * 16, pinned: true) : [];
        if (mode == 5) Fill(matrices, 0);
        Js = new JsWebGl2Host(Backend, Submit, Path.Combine(AppContext.BaseDirectory, "libnode.dll"));
        long scriptStart = Stopwatch.GetTimestamp();
        Js.Run(Path.Combine(AppContext.BaseDirectory, "js", "host-entry.js"), g =>
        {
            g["scenario"] = mode; g["flipY"] = flipY; g["orbit"] = orbit;
            if (mode == 5) g["shared"] = JSValue.CreateExternalArrayBuffer<float>(matrices.AsMemory());
        });
        ScriptLoadMs = Stopwatch.GetElapsedTime(scriptStart).TotalMilliseconds;
        ScriptLoadedMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
    }
    public string PresentMode { get; private set; }
    public double ScriptLoadMs { get; }
    public double ScriptLoadedMs { get; }
    private RenderThreadWindowPresenter Create(ForwardShaderPaths paths, RenderPresentMode present)
        => RenderThreadWindowPresenter.CreateDefault(Window.Handle, paths, new() { Width = Program.OW, Height = Program.OH, PresentMode = present, FrameRecorder = Backend });

    /// <summary>One engine frame per command frame. wait: complete it before returning (readPixels).</summary>
    public void Submit(WebGl2CommandFrame frame, bool wait)
    {
        Presenter.WaitForFrameSlot();
        Backend.Enqueue(frame);
        if (!Presenter.TrySubmit(input)) throw new InvalidOperationException("ENGINE_FRAME_NOT_ACCEPTED");
        if (wait || DrainEachFrame) Presenter.Drain();
    }

    public void Frame(int i, bool present = true)
    {
        Presenter.WaitForFrameSlot();
        Window.PumpEvents();
        var f = Js.CallFrame("frame", i * 1000.0 / 60, i);
        if (present) Submit(f, false);
        else { Backend.Enqueue(f); if (!Presenter.TrySubmit(input)) throw new InvalidOperationException("ENGINE_FRAME_NOT_ACCEPTED"); }
        Js.RunEventLoop();
        if (mode == 5) Fill(matrices, i + 1);
    }
    public void FillNext(int frame) { if (mode == 5) Fill(matrices, frame); }
    public void Capture(string png) => Submit(Js.CallFrame("capture", png), false);
    public void Drain() => Presenter.Drain();

    private static void Fill(Span<float> data, int frame) // same as J1 S3 / J2
    {
        float shift = MathF.Sin(frame / 60f) * 0.06f;
        for (int y = 0, k = 0; y < 250; y++)
            for (int x = 0; x < 400; x++, k += 16)
            {
                var m = data.Slice(k, 16); m.Clear();
                m[0] = m[5] = m[10] = m[15] = 1;
                m[12] = (x - 199.5f) * 0.014f + shift; m[13] = (y - 124.5f) * 0.014f; m[14] = frame / 10000f;
            }
    }

    public string Summary(Dictionary<string, object> extra)
    {
        var o = new Dictionary<string, object>
        {
            ["runtime"] = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ["mode"] = mode, ["presentMode"] = PresentMode, ["backend"] = JsonDocument.Parse(Backend.Info).RootElement,
            ["shadersCompiled"] = Backend.ShadersCompiled, ["shaderCompileMs"] = Backend.ShaderCompileMilliseconds,
            ["pipelines"] = Backend.PipelinesCreated, ["canvasResizes"] = Backend.CanvasResizes, ["ledgerBytes"] = Backend.LedgerBytes,
            ["copiedBytes"] = Js.CopiedBytes, ["unsupported"] = Backend.Unsupported(), ["linkNotes"] = Backend.LinkNotes.Order().ToArray(),
            ["js"] = JsonDocument.Parse(Js.Call("finish")).RootElement,
            ["gpuInFlight"] = Presenter.InspectGpuInFlight(),
        };
        foreach (var (k, v) in extra) o[k] = v;
        return J.Write(o);
    }

    public void Dispose()
    {
        if (Window.IsOpen) { try { Presenter?.Drain(); } catch { } }
        Window.BeforeClose = null;
        Presenter?.Dispose(); Presenter = null;
        Js.Dispose();
        Backend.DisposeCompiler();
        Window.Dispose();
    }
}
