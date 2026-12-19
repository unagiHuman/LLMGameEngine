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

// Sample: three.js r174 (unmodified, plain ES modules) drawn by the engine. The minimum public C# use (GPU1, the template default):
//   var backend = new WebGl2Backend(new() { CanvasWidth = 800, CanvasHeight = 600, DrawsWholeFrame = true });
//   var renderer = ForwardRenderer.CreateWindowRenderer(paths, 800, 600, backend);   // engine device, backend features on
//   var presenter = renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Fifo);
//   var js = new JsWebGl2Host(backend, submit, libnode, ringParts: 1); js.Run("js/host-entry.js");
//   per frame: backend.Enqueue(js.CallFrame("frame", t, i)); presenter.BeginPresent(sceneFrame);
// GPU2 (--gpu2): RenderThreadWindowPresenter.CreateDefault(..., new() { FrameRecorder = backend }), two ring parts.
// Modes (args), flags anywhere after the mode: --gpu2 --copy (J3 shape) --baseline (no recorder) --immediate --size WxH
//   check <mode 1..5> <frames> <out.png> <out.json> [flipY]   readPixels PNG after the frames (hidden window)
//   window <outDir> [frames]                                  T3 shown, FIFO; window capture vs readPixels; WM_CLOSE
//   pace <out.json> [frames]                                  T3 shown, FIFO: frame interval distribution and waits
//   overlap <mode> <frames> <out.json>                        game/render/GPU timing (hidden window, Immediate if offered)
//   lifetime <out.json>                                       T4 with 10 canvas sizes and 100 texture recreations
//   orbit <outDir>                                            T3 + OrbitControls; drag and wheel from GameWindow-shaped values
//   page-passes <gameDir> <query> <out.json> [--frames N] [--warm N] [--immediate] [--draw-timestamps]   J6: GPU time per section
//   page / page-controls / page-stats <gameDir> ...             J4: a game page (HTML + entry module) unchanged; see Page.cs
//   ecs-e1 / ecs-e2 / ecs-only / ecs-speed ...                  J5: EcsWorld drawn by three.js (Engine.Js.Ecs); see EcsSample.cs
//   ecs-scale / ecs-scale-cpu / ecs-scale-limits ...           J12: 10k-100k boids (EcsWorld shards, Q32.32) drawn by InstancedMesh; see EcsScale.cs
//   ecs-fast <out.json> --count N [--threads K] ...            J14: the same boids on the ECS fast path (float32, one table, one InstancedMesh); see EcsFast.cs
//   envlight-check <out.json> [--save dir]                     J17a: scene.environment (PMREM) against Chrome baselines; see EnvLight.cs
//   j9b-check <out.json> [--save dir] [--gltf file]            J9b-1: GLTFLoader, Canvas 2D text, CubeTextureLoader, mouse events vs Chrome; see J9b.cs
//   js-bench <out.json> [--v8 "<flags>"] [--affinity hex] [--per-call]   J20: the engine V8 alone, pure-JS bench; see J20.cs
//   j9b-example <page.html> <query> <out.png> <out.json> [--preload m.js] [--input e.json]  J9b-2: an unchanged HTML page (three.js example); see J9b2.cs
// Shaders: THREEJS_SAMPLE_SHADERS (engine SDK shaders directory), else <exe>/shaders.
internal static class Program
{
    internal const int W = 800, H = 600, N5 = 100000;
    // Engine output / window client of the J3 shape and the pacing runs (the engine output minimum without a whole-frame recorder is 960x540).
    internal const int OW = 960, OH = 720;

    private static int Main(string[] args)
    {
        try
        {
            return args[0] switch
            {
                "check" => Check(args),
                "window" => Window(args),
                "pace" => Pace(args),
                "overlap" => Overlap(args),
                "lifetime" => Lifetime(args),
                "orbit" => Orbit(args),
                "diagnostics" => Extra.Diagnostics(args),
                "resize" => Extra.Resize(args),
                "events" => Extra.Events(args),
                "page" => Page.Check(args),
                "present-life" => PresentLife.Run(args),
                "page-sizes" => PageSizes.Run(args),
                "page-controls" => Page.Controls(args),
                "page-stats" => Page.Stats(args),
                "page-passes" => Page.Passes(args),
                "ecs-e1" => EcsSample.E1(args),
                "ecs-e2" => EcsSample.E2(args),
                "ecs-only" => EcsSample.Only(args),
                "ecs-speed" => EcsSample.Speed(args),
                "ecs-scale" => EcsScale.Window(args),
                "ecs-scale-cpu" => EcsScale.Cpu(args),
                "ecs-scale-limits" => EcsScale.Limits(args),
                "ecs-fast" => EcsFast.Window(args),
                "envlight-check" => EnvLight.Check(args),
                "j9b-check" => J9b.Check(args),
                "j9b-example" => J9b2.Example(args),
                "js-bench" => J20.Bench(args),
                _ => 2,
            };
        }
        catch (Exception e)
        {
            // A JS error's stack is read from the JS scope, closed here: print the type, the message and the C# stack.
            Console.Error.WriteLine(e.GetType().Name + ": " + e.Message + "\n" + new StackTrace(e, true));
            return 1;
        }
    }
    internal static string[] Positional(string[] args)
    {
        var r = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--size" or "--pipeline-cache" or "--spirv-cache" or "--spirv-cache-max" or "--atlas" or "--atlas-from" or "--replay" or "--fps" or "--ticks" or "--seconds" or "--per-tick" or "--max-ticks" or "--warm-ticks" or "--frames" or "--warm" or "--present-path" or "--dpr" or "--sizes" or "--page" or "--count" or "--camera" or "--min-ticks" or "--shot" or "--hash-ticks" or "--noop-ticks" or "--max-seconds" or "--threads" or "--node-args" or "--js-profile") { i++; continue; }
            if (!args[i].StartsWith("--")) r.Add(args[i]);
        }
        return r.ToArray();
    }

    private static int Check(string[] all)
    {
        var args = Positional(all);
        int mode = int.Parse(args[1]), frames = int.Parse(args[2]);
        var o = SessionOptions.Parse(all, new() { Scenario = mode, FlipY = args.Length > 5 && args[5] == "flipY" });
        using var s = new ThreeJsSession(o);
        s.Frame(0); s.Drain();
        double firstFrameMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        for (int i = 1; i < frames; i++) s.Frame(i);
        s.Capture(args[3]);
        s.Drain();
        File.WriteAllText(args[4], s.Summary(new() { ["frames"] = frames, ["startup"] = new Dictionary<string, object> { ["processToScriptLoadedMs"] = s.ScriptLoadedMs, ["scriptLoadMs"] = s.ScriptLoadMs, ["processToFirstFrameMs"] = firstFrameMs }, ["png"] = args[3], ["sha256"] = Sha(File.ReadAllBytes(args[3])) }));
        return 0;
    }

    private static int Window(string[] all)
    {
        var args = Positional(all);
        string dir = args[1]; int frames = args.Length > 2 ? int.Parse(args[2]) : 600;
        Directory.CreateDirectory(dir);
        var o = SessionOptions.Parse(all, new() { Scenario = 3, Visible = true, Width = OW, Height = OH });
        using var s = new ThreeJsSession(o);
        // The canvas follows the window (like a page), so the backend draws the engine output directly.
        s.SubmitFrame(s.Js.CallFrame("setSize", o.Width, o.Height), false);
        int W = o.Width, H = o.Height;
        int captureAt = frames / 2; bool equal = false; int diff = -1;
        var times = new List<double>();
        long last = Stopwatch.GetTimestamp();
        for (int i = 0; i < frames && s.Window.IsOpen; i++)
        {
            if (i == captureAt)
            {
                // The same frame through both paths: engine window capture (CaptureDiagnosticRgba) and three.js readPixels.
                var window = s.FrameWithWindowCapture(i);
                s.Capture(Path.Combine(dir, "readpixels-t3.png"));
                s.Drain();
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

    // Step 3: T3 shown with FIFO; the frame interval and where the loop waited, for the recorder and the no-recorder baseline.
    private static int Pace(string[] all)
    {
        var args = Positional(all);
        int frames = args.Length > 2 ? int.Parse(args[2]) : 600;
        var stats = new GpuFrameStatistics();
        // --page <dir>: the same loop over a page (e.g. the deer), measured after window.ready (J7 step 7).
        int pageAt = Array.IndexOf(all, "--page");
        var o = pageAt >= 0
            ? SessionOptions.Parse(all, new() { PageDir = all[pageAt + 1], PageQuery = "", Visible = true, RealTime = true, Width = 1920, Height = 1080, GpuStatistics = stats })
            : SessionOptions.Parse(all, new() { Scenario = 3, Visible = true, Width = OW, Height = OH, GpuStatistics = stats });
        using var s = new ThreeJsSession(o);
        if (pageAt >= 0)
        {
            for (int k = 0; s.Window.IsOpen && s.Js.Call("evaluate", "window.ready === true") != "true"; k++) s.Frame(-1 - k);
            frames += 60;
        }
        else if (s.Js != null) s.SubmitFrame(s.Js.CallFrame("setSize", o.Width, o.Height), false);
        var rows = new List<double[]>(); // interval, slotWait, pump, js, submit(+present wait), eventLoop
        var ticks = new System.Text.StringBuilder("frame,loopStart,slotWaitEnd,pumpEnd,jsEnd,submitEnd,end\n"); // raw Stopwatch ticks, same clock as ENGINE_PRESENT_TRACE
        long last = Stopwatch.GetTimestamp(), measureStart = 0;
        for (int i = 0; i < frames && s.Window.IsOpen; i++)
        {
            if (i == 60) measureStart = Stopwatch.GetTimestamp();
            long t0 = Stopwatch.GetTimestamp();
            s.WaitForFrameSlot();
            long t1 = Stopwatch.GetTimestamp();
            s.Window.PumpEvents();
            long t2 = Stopwatch.GetTimestamp();
            var f = s.CallFrame(i);
            long t3 = Stopwatch.GetTimestamp();
            s.SubmitFrame(f, false);
            long t4 = Stopwatch.GetTimestamp();
            s.Js?.RunEventLoop();
            long t5 = Stopwatch.GetTimestamp();
            rows.Add([Ms(t5 - last), Ms(t1 - t0), Ms(t2 - t1), Ms(t3 - t2), Ms(t4 - t3), Ms(t5 - t4)]);
            ticks.Append($"{i},{t0},{t1},{t2},{t3},{t4},{t5}\n");
            last = t5;
        }
        long measureEnd = Stopwatch.GetTimestamp();
        s.Drain();
        if (Environment.GetEnvironmentVariable("ENGINE_PRESENT_TRACE") is not null) File.WriteAllText(Path.ChangeExtension(args[1], ".frames.csv"), ticks.ToString());
        var (intervalMean, intervalP95, gpuMean, gpuP95) = stats.Summarize(measureStart, Stopwatch.GetTimestamp());
        var warm = rows.Skip(60).ToList();
        string[] names = ["frameInterval", "slotWait", "pumpEvents", "jsFrame", "submitAndPresent", "eventLoop"];
        var buckets = new Dictionary<string, object>
        {
            ["<12"] = warm.Count(r => r[0] < 12), ["12-20 (~16.7)"] = warm.Count(r => r[0] >= 12 && r[0] < 20), ["20-28"] = warm.Count(r => r[0] >= 20 && r[0] < 28),
            ["28-40 (~33.3)"] = warm.Count(r => r[0] >= 28 && r[0] < 40), [">=40"] = warm.Count(r => r[0] >= 40),
        };
        File.WriteAllText(args[1], s.Summary(new()
        {
            ["frames"] = frames, ["measuredFrames"] = warm.Count, ["measuredSeconds"] = Ms(measureEnd - measureStart) / 1000,
            ["ms"] = names.Select((n, k) => (n, k)).ToDictionary(x => x.n, x => (object)Stats(warm.Select(r => r[x.k]))),
            ["frameIntervalHistogram"] = buckets,
            ["engineGpu"] = new Dictionary<string, object> { ["gpuMeanMs"] = gpuMean, ["gpuP95Ms"] = gpuP95, ["gpuIntervalMeanMs"] = intervalMean, ["gpuIntervalP95Ms"] = intervalP95 },
            ["note"] = "slotWait: GPU2 waits for a free GPU frame slot (GPU1: none). submitAndPresent: GPU2 TrySubmit; GPU1 BeginPresent, which records this frame and shows the previous one (FIFO waits there).",
        }));
        return 0;
    }
    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private static int Overlap(string[] all)
    {
        var args = Positional(all);
        int mode = int.Parse(args[1]), frames = int.Parse(args[2]);
        var stats = new GpuFrameStatistics();
        var o = SessionOptions.Parse(all, new() { Scenario = mode, Present = RenderPresentMode.Immediate, GpuStatistics = stats });
        using var s = new ThreeJsSession(o);
        if (!o.CopyCanvas && (o.Width, o.Height) != (W, H)) s.SubmitFrame(s.Js.CallFrame("setSize", o.Width, o.Height), false);
        var rows = new List<(long start, long jsEnd, long callback, WebGl2CommandFrame frame, long submitted)>();
        long measureStart = 0;
        for (int i = 0; i < frames; i++)
        {
            if (i == 30) measureStart = Stopwatch.GetTimestamp();
            long cb0 = s.Js.CallbackTicks;
            s.WaitForFrameSlot();
            long ready = Stopwatch.GetTimestamp();
            var f = s.CallFrame(i);
            long jsEnd = Stopwatch.GetTimestamp();
            s.SubmitFrame(f, false);
            s.Js.RunEventLoop();
            if (mode == 5) s.FillNext(i + 1);
            rows.Add((ready, jsEnd, s.Js.CallbackTicks - cb0, f, Stopwatch.GetTimestamp()));
        }
        long measureEnd = Stopwatch.GetTimestamp();
        s.Drain();
        var (intervalMean, intervalP95, gpuMean, gpuP95) = stats.Summarize(measureStart, Stopwatch.GetTimestamp());
        double ms(long t) => t * 1000.0 / Stopwatch.Frequency;
        var list = new List<Dictionary<string, double>>();
        int overlapped = 0, measured = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            list.Add(new()
            {
                ["jsStart"] = ms(r.start - rows[0].start), ["jsEnd"] = ms(r.jsEnd - rows[0].start),
                ["js"] = ms(r.jsEnd - r.start - r.callback), ["csCopy"] = ms(r.callback),
                ["recordStart"] = ms(r.frame.RecordStartTicks - rows[0].start), ["recordEnd"] = ms(r.frame.RecordEndTicks - rows[0].start),
                ["render"] = ms(r.frame.RecordEndTicks - r.frame.RecordStartTicks),
                ["fenceObserved"] = ms(r.frame.CompletedTicks - rows[0].start), ["backendGpu"] = r.frame.GpuMilliseconds,
                ["frame"] = i + 1 < rows.Count ? ms(rows[i + 1].start - r.start) : double.NaN,
            });
            if (i >= 30 && i + 1 < rows.Count)
            {
                measured++;
                var n = rows[i + 1];
                if (n.start < r.frame.CompletedTicks && n.jsEnd > r.frame.RecordStartTicks) overlapped++;
            }
        }
        var warm = list.Skip(30).Where(x => !double.IsNaN(x["frame"])).ToList();
        var summary = new Dictionary<string, object>
        {
            ["frames"] = frames, ["measuredSeconds"] = ms(measureEnd - measureStart) / 1000,
            ["median"] = new[] { "js", "csCopy", "render", "backendGpu", "frame" }.ToDictionary(k => k, k => Median(warm.Select(x => x[k]))),
            ["engineGpu"] = new Dictionary<string, object> { ["gpuMeanMs"] = gpuMean, ["gpuP95Ms"] = gpuP95, ["gpuIntervalMeanMs"] = intervalMean, ["gpuIntervalP95Ms"] = intervalP95 },
            ["framesWithNextJsOverlappingThisFrame"] = overlapped, ["framesMeasured"] = measured,
            ["timeline"] = list.Skip(100).Take(6).ToList(),
        };
        File.WriteAllText(args[3], s.Summary(summary));
        return 0;
    }

    private static int Lifetime(string[] all)
    {
        var args = Positional(all);
        var ledger = new List<Dictionary<string, object>>();
        ThreeJsSession s = new(SessionOptions.Parse(all, new() { Scenario = 4 }));
        WebGl2Backend backend = s.Backend;
        try
        {
            int i = 0;
            void Note(string what) => ledger.Add(new() { ["after"] = what, ["frame"] = i, ["ledgerBytes"] = s.Backend.LedgerBytes, ["canvasResizes"] = s.Backend.CanvasResizes, ["direct"] = s.Backend.DrawsDirectly });
            for (; i < 30; i++) s.Frame(i);
            s.Drain(); Note("warm-up");
            (int w, int h)[] sizes = [(640, 480), (1024, 768), (800, 600), (960, 540), (1280, 720), (700, 500), (1100, 650), (820, 620), (1000, 700), (800, 600)];
            foreach (var (w, h) in sizes)
            {
                s.SubmitFrame(s.Js.CallFrame("setSize", w, h), false);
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

    private static int Orbit(string[] all)
    {
        var args = Positional(all);
        string dir = args[1]; Directory.CreateDirectory(dir);
        using var s = new ThreeJsSession(SessionOptions.Parse(all, new() { Scenario = 3, Orbit = true }));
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
    internal static Dictionary<string, double> Stats(IEnumerable<double> v)
    {
        var a = v.Order().ToArray();
        return a.Length == 0 ? new() : new() { ["median"] = a[a.Length / 2], ["p95"] = a[(int)(a.Length * .95)], ["max"] = a[^1], ["mean"] = a.Average() };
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

