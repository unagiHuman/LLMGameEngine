using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Js.Ecs;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>How <see cref="JsGame.Run"/> runs a JS game: the page, the window and the optional C# simulation hooks.</summary>
public sealed class JsGameOptions
{
    /// <summary>Window title. Default: the page's &lt;title&gt;, else the executable name.</summary>
    public string Title { get; init; }
    /// <summary>The page, relative to the product directory (the game's src/ is copied there). Its
    /// &lt;script type="module" src&gt; is the entry.</summary>
    public string Html { get; init; } = "src/index.html";
    /// <summary>Initial window client size in pixels. The engine output and the page's canvas follow the window.</summary>
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
    /// <summary>Before each page load (also after a development reload): set globals, expose an ECS bridge.</summary>
    public Action<JsGameContext> Setup { get; init; }
    /// <summary>A fixed simulation step (<see cref="TicksPerSecond"/>), before the frames that follow it.</summary>
    public Action<JsGameContext> Tick { get; init; }
    /// <summary>Before each page frame, with the fraction of a tick since the last <see cref="Tick"/> (0..1).</summary>
    public Action<JsGameContext, double> BeforeFrame { get; init; }
    public int TicksPerSecond { get; init; } = 60;
    /// <summary>Draw the page's visible HTML (panels, text, buttons, range, checkbox, select; the CSS subset of
    /// docs/js-backend.md) with the engine UI over the canvas, and send pointer events to the element under the pointer.
    /// false: only the canvas is drawn and every pointer event goes to the canvas.</summary>
    public bool HtmlUi { get; init; } = true;
}

/// <summary>What the C# side of a JS game sees in its hooks.</summary>
public sealed class JsGameContext
{
    private JSValue global;
    private bool inSetup;
    /// <summary>Simulation ticks run so far.</summary>
    public long Tick { get; internal set; }
    /// <summary>Page frames run so far.</summary>
    public long Frame { get; internal set; }
    /// <summary>The page loads again (a development reload): rebuild what the new page reads.</summary>
    public bool Reloading { get; internal set; }
    internal void Enter(JSValue g) { global = g; inSetup = true; }
    internal void Leave() { global = default; inSetup = false; }
    private JSValue Global => inSetup ? global : throw new InvalidOperationException("JS_GAME_SETUP_ONLY: page globals are set in JsGameOptions.Setup");
    /// <summary>globalThis[name] for the page (strings, numbers, booleans).</summary>
    public void SetGlobal(string name, string value) { var g = Global; g[name] = value; }
    public void SetGlobal(string name, double value) { var g = Global; g[name] = value; }
    public void SetGlobal(string name, bool value) { var g = Global; g[name] = value; }
    /// <summary>globalThis[name] for the page: any JS value made in Setup (an object, an external ArrayBuffer). Used by
    /// other bridges, e.g. the ECS fast path's <c>ExposeEcs(FastRenderBridge)</c> (Engine.Js.Ecs.Fast).</summary>
    public void SetGlobal(string name, JSValue value) { var g = Global; g[name] = value; }
    /// <summary>The bridge's shared arrays as globalThis.__ecs, which js/engine/ecs.js (EcsBridge) reads.</summary>
    public void ExposeEcs(EcsRenderBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        var o = JSValue.CreateObject();
        o["describe"] = bridge.Describe();
        var m = JSValue.CreateArray(bridge.KindCount); var e = JSValue.CreateArray(bridge.KindCount);
        for (int i = 0; i < bridge.KindCount; i++) { m[i] = JSValue.CreateExternalArrayBuffer(bridge.Matrices(i)); e[i] = JSValue.CreateExternalArrayBuffer(bridge.Entities(i)); }
        o["matrices"] = m; o["entities"] = e;
        o["counts"] = JSValue.CreateExternalArrayBuffer(bridge.Counts); o["events"] = JSValue.CreateExternalArrayBuffer(bridge.Events);
        o["requests"] = JSValue.CreateExternalArrayBuffer(bridge.Requests);
        var global = Global; global["__ecs"] = o;
    }
}

/// <summary>
/// Runs a JS game: its HTML page and module script (three.js, unmodified) on the engine's WebGL2 backend, in a window
/// whose engine output follows the client size. Command line of the product:
/// <list type="bullet">
/// <item>(none): play.</item>
/// <item><c>--capture out.png [--frames 60] [--size WxH]</c>: hidden window, fixed time steps, then the window image as a PNG
/// (and out.png.json): the canvas, with the page's visible HTML over it when there is any.</item>
/// <item><c>--query "?a=1"</c>: the page's location.search (and hash).</item>
/// <item><c>--self-test [--frames 120]</c>: hidden; fails on a load error, an uncaught exception, console.error or no draw.</item>
/// <item><c>--stats out.json [--seconds 10]</c>: shown, real time; frame intervals and the page's frame time, and with a
/// <see cref="JsGameOptions.Tick"/> the tick time, ticks per second and the managed bytes allocated while ticking.</item>
/// <item><c>--dev &lt;gameDir&gt;</c>: play, and reload the page when a file under gameDir/src changes (dev-game.ps1).</item>
/// <item><c>--present-path rendererdevice|dxgiflip</c>: how the engine output reaches the window (default RendererDevice;
/// SeparateDevice cannot follow the window size and stops with GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED).</item>
/// </list>
/// </summary>
public static class JsGame
{
    public static int Run(string[] args, JsGameOptions options = null)
    {
        options ??= new JsGameOptions();
        JsGameArgs a;
        try { a = JsGameArgs.Parse(args); }
        catch (ArgumentException e) { Console.Error.WriteLine(e.Message); return 2; }
        try
        {
            using var host = new JsGameHost(options, a);
            return host.Run();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e is InvalidOperationException or IOException or JsGameException ? e.Message : e.ToString());
            return 1;
        }
    }
}

/// <summary>A JS game stopped with a code (JS_GAME_*).</summary>
public sealed class JsGameException(string message) : Exception(message);

internal sealed class JsGameArgs
{
    public string Capture, Stats, Dev, Query = "";
    public bool SelfTest, Hidden;
    public int Frames = -1, Width, Height;
    public double Seconds = 10;
    public WindowPresentPath PresentPath = WindowPresentPath.RendererDevice;
    public bool Deterministic => Capture != null || SelfTest;
    public static JsGameArgs Parse(string[] args)
    {
        var a = new JsGameArgs();
        string Next(ref int i, string flag) => i + 1 < args.Length ? args[++i] : throw new ArgumentException("JS_GAME_ARGUMENT: " + flag + " needs a value");
        for (int i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--capture": a.Capture = Path.GetFullPath(Next(ref i, "--capture")); break;
                case "--self-test": a.SelfTest = true; break;
                case "--stats": a.Stats = Path.GetFullPath(Next(ref i, "--stats")); break;
                case "--seconds": a.Seconds = double.Parse(Next(ref i, "--seconds"), CultureInfo.InvariantCulture); break;
                case "--frames": a.Frames = int.Parse(Next(ref i, "--frames"), CultureInfo.InvariantCulture); break;
                case "--dev": a.Dev = Path.GetFullPath(Next(ref i, "--dev")); break;
                case "--hidden": a.Hidden = true; break;
                case "--query": a.Query = Next(ref i, "--query"); if (a.Query.Length > 0 && a.Query[0] is not ('?' or '#')) a.Query = "?" + a.Query; break;
                case "--present-path":
                    {
                        string v = Next(ref i, "--present-path");
                        if (!Enum.TryParse(v, true, out a.PresentPath) || !Enum.IsDefined(a.PresentPath))
                            throw new ArgumentException("JS_GAME_ARGUMENT: --present-path rendererdevice|dxgiflip|separatedevice (got " + v + ")");
                        break;
                    }
                case "--size":
                    {
                        var wh = Next(ref i, "--size").Split('x');
                        if (wh.Length != 2 || !int.TryParse(wh[0], out a.Width) || !int.TryParse(wh[1], out a.Height) || a.Width < 16 || a.Height < 16)
                            throw new ArgumentException("JS_GAME_ARGUMENT: --size WxH (at least 16x16)");
                        break;
                    }
                default: throw new ArgumentException("JS_GAME_ARGUMENT: unknown " + args[i] + " (--capture, --self-test, --stats, --frames, --seconds, --size, --dev, --hidden, --present-path, --query)");
            }
        if ((a.Capture != null ? 1 : 0) + (a.SelfTest ? 1 : 0) + (a.Stats != null ? 1 : 0) + (a.Dev != null ? 1 : 0) > 1)
            throw new ArgumentException("JS_GAME_ARGUMENT: choose one of --capture, --self-test, --stats, --dev");
        return a;
    }
}

internal sealed class JsGameHost : IDisposable
{
    private readonly JsGameOptions options;
    private readonly JsGameArgs args;
    private readonly string root, html;
    private readonly GameWindow window;
    private readonly WebGl2Backend backend;
    private readonly ForwardRenderer renderer;
    private readonly ForwardWindowPresenter presenter;
    private readonly RenderSceneFrame placeholder;
    private RenderSceneFrame current;
    private UiLayer uiLayer;
    private readonly JsHtmlUi ui;
    private bool uiForce;
    private readonly JsGameContext context = new();
    private readonly double dpr;
    private readonly Queue<Action> input = new();
    private JsWebGl2Host js;
    private int generation;
    private long sizeRevision;
    private readonly JsDevWatcher dev;

    public JsGameHost(JsGameOptions options, JsGameArgs args)
    {
        this.options = options; this.args = args;
        root = AppContext.BaseDirectory;
        html = Path.GetFullPath(Path.Combine(root, options.Html));
        if (!File.Exists(html)) throw new JsGameException("JS_GAME_HTML_MISSING: " + html);
        string title = options.Title ?? TitleOf(File.ReadAllText(html)) ?? Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "game");
        int w = args.Width > 0 ? args.Width : options.Width, h = args.Height > 0 ? args.Height : options.Height;
        bool visible = !(args.Deterministic || args.Hidden);
        window = new GameWindow(new InputActionMap([new InputActionBinding("unused", InputSource.Keyboard, "Escape")]),
            new GameWindowOptions(title, w, h, visible) { Resizable = !args.Deterministic, DeviceSizedClient = true });
        dpr = args.Deterministic ? 1 : Math.Max(1, GetDpiForWindow(window.Handle) / 96.0);
        backend = new WebGl2Backend(new WebGl2BackendOptions { CanvasWidth = 300, CanvasHeight = 150, DrawsWholeFrame = true });
        placeholder = current = Placeholder();
        ui = new JsHtmlUi { Note = n => Console.Error.WriteLine("warn: " + n) };
        renderer = ForwardRenderer.CreateWindowRenderer(Shaders(), window.Width, window.Height, backend, args.PresentPath);
        presenter = renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Fifo, WindowOutputSize.FollowClient, 1);
        sizeRevision = window.SizeRevision;
        window.BeforeClose = () => presenter.EndPresent();
        window.Keyboard += k => input.Enqueue(() => js?.Key(k.Down, k.Key, k.Code, k.Repeat));
        window.PresentationPointer += p => input.Enqueue(() => js?.Pointer(p with { Position = p.Position / (float)dpr }));
        window.PresentationWheel += d => { var (x, y) = window.PointerPosition; input.Enqueue(() => js?.Wheel(d, (float)(x / dpr), (float)(y / dpr))); };
        if (args.Dev != null) dev = new JsDevWatcher(args.Dev, root, options.Html);
        js = Load(1, out string failure);
        if (js == null) throw new JsGameException(failure);
        dev?.Loaded();
    }

    private static string TitleOf(string page)
    {
        int a = page.IndexOf("<title>", StringComparison.OrdinalIgnoreCase), b = a < 0 ? -1 : page.IndexOf("</title>", a, StringComparison.OrdinalIgnoreCase);
        string t = a >= 0 && b > a ? System.Net.WebUtility.HtmlDecode(page[(a + 7)..b]).Trim() : null;
        return string.IsNullOrWhiteSpace(t) ? null : t;
    }

    private static ForwardShaderPaths Shaders()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "shaders");
        string S(string name) => Path.Combine(dir, name);
        if (!File.Exists(S("forward.vert.spv"))) throw new JsGameException("JS_GAME_SHADERS_MISSING: " + dir + " (the SDK copies its fixed shaders into the product)");
        return new ForwardShaderPaths(S("forward.vert.spv"), S("forward.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")), OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) };
    }

    // The engine scene of a JS game is empty: the WebGL2 backend draws the whole frame into the engine output.
    private static RenderSceneFrame Placeholder()
    {
        string state = "js-game";
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        var binding = new ForwardBinding("js-game", new string('c', 64), state, hash, new string('a', 64), 0, 1, 1);
        var material = new ForwardMaterial("unused", new(1, 1, 1, 1), 0, 1, [255, 255, 255, 255], new string('b', 64), "Engine.Js.Game");
        return new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(material).AddCamera("camera", ForwardCamera.Patch)
            .AddInstance("quad", "quad", "unused", Matrix4x4.CreateScale(0.001f), 1u).BuildFrame(binding, "camera", shadowEnabled: false);
    }

    private int CssWidth => (int)Math.Round(presenter.OutputExtent.Width / dpr, MidpointRounding.AwayFromZero);
    private int CssHeight => (int)Math.Round(presenter.OutputExtent.Height / dpr, MidpointRounding.AwayFromZero);

    // One engine frame per command frame. wait: complete it (readPixels).
    private void Submit(WebGl2CommandFrame frame, bool wait)
    {
        if (frame != null) backend.Enqueue(frame);
        presenter.BeginPresent(current);
        if (wait) presenter.EndPresent();
    }

    // A page in a new Node runtime. A reload loads beside the running page, which is replaced only when this succeeds.
    private JsWebGl2Host Load(int gen, out string failure)
    {
        failure = null;
        string page = File.ReadAllText(html);
        string config = JsonSerializer.Serialize(new JsGameConfig
        {
            Html = page, Url = new Uri(html).AbsoluteUri + args.Query, Width = CssWidth, Height = CssHeight, DevicePixelRatio = dpr, RealTime = !args.Deterministic,
            Ui = options.HtmlUi,
        }, JsGameJson.Default.JsGameConfig);
        if (gen > 1) backend.BeginContext();
        var next = new JsWebGl2Host(backend, Submit, Path.Combine(root, "libnode.dll"), ringParts: 1, replacesPage: gen > 1);
        next.LoadTimeout = TimeSpan.FromMinutes(2);
        context.Reloading = gen > 1;
        try
        {
            next.Run(Path.Combine(root, "js", "engine", "game.js"), g =>
            {
                g["__gameConfig"] = config;
                if (options.HtmlUi) g["__uiMeasure"] = JSValue.CreateFunction("uiMeasure", a => JSValue.CreateStringUtf16(JsHtmlUi.Measure((string)a[0], a[1].GetValueDouble(), a[2].GetValueInt32())));
                if (options.Setup is { } setup) { context.Enter(g); try { setup(context); } finally { context.Leave(); } }
            });
            PrintLogs(next);
            generation = gen;
            return next;
        }
        catch (Exception e)
        {
            // Node's own loader frames say nothing about the page.
            string text = e.Message ?? e.ToString();
            if (text.StartsWith("JS_MODULE_LOAD_FAILED: ", StringComparison.Ordinal))
            {
                int nl = text.IndexOf('\n');
                text = nl < 0 ? text : text[(nl + 1)..];
                if (text.StartsWith("failed: ", StringComparison.Ordinal)) text = text["failed: ".Length..];
            }
            failure = "JS_GAME_LOAD_FAILED: " + html + "\n" + string.Join('\n', text.Split('\n')
                .Where(l => !(l.TrimStart().StartsWith("at ", StringComparison.Ordinal) && l.Contains("node:", StringComparison.Ordinal))));
            try { PrintLogs(next); } catch { }
            next.Dispose();
            if (gen > 1) backend.AbandonContext();
            return null;
        }
    }

    private void PrintLogs(JsWebGl2Host host)
    {
        string json = host.Call("takeLogs");
        if (json is null or "[]") return;
        foreach (var e in JsonDocument.Parse(json).RootElement.EnumerateArray())
        {
            string level = e.GetProperty("level").GetString(), text = e.GetProperty("text").GetString();
            if (dev != null) text = dev.SourcePaths(text);
            (level is "error" or "warn" ? Console.Error : Console.Out).WriteLine((level is "log" or "info" ? "" : level + ": ") + text);
        }
    }

    // The page's visible HTML (ui.js display list) as the engine UI layer over the canvas; kept while unchanged.
    private void UpdateUi()
    {
        if (!options.HtmlUi) return;
        string json = js.Call("uiTake", uiForce);
        uiForce = false;
        if (json == null) return;
        var layer = ui.Build(json, (int)presenter.OutputExtent.Width, (int)presenter.OutputExtent.Height, dpr);
        uiLayer = layer;
        current = placeholder.WithOverlay(layer);
    }

    // One more page frame, presented with the engine's diagnostic readback: the window image (canvas and HTML).
    private void CaptureWindow(string png, int frame, double timeMs)
    {
        var f = js.CallFrame("frame", timeMs, frame);
        UpdateUi();
        presenter.EndPresent();
        backend.Enqueue(f);
        presenter.Present(current, captureDiagnostic: true);
        var rgba = presenter.CaptureDiagnosticRgba();
        js.RunEventLoop();
        context.Frame++;
        PrintLogs(js);
        Directory.CreateDirectory(Path.GetDirectoryName(png)!);
        File.WriteAllBytes(png, Png.Encode(rgba, (int)presenter.OutputExtent.Width, (int)presenter.OutputExtent.Height));
    }

    private int ErrorCount() => int.Parse(js.Call("errorCount"), CultureInfo.InvariantCulture);

    public int Run()
    {
        if (args.Capture != null) return Capture();
        if (args.SelfTest) return SelfTest();
        return Play();
    }

    private void Step(int frame, double timeMs, double alpha, bool tick)
    {
        if (tick && options.Tick is { } t) { t(context); context.Tick++; }
        options.BeforeFrame?.Invoke(context, alpha);
        var f = js.CallFrame("frame", timeMs, frame);
        UpdateUi();
        Submit(f, false);
        js.RunEventLoop();
        context.Frame++;
        PrintLogs(js);
    }

    // Fixed steps: one tick and one frame each, at t = frame * 1000/60.
    private int Deterministic(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            window.PumpEvents();
            Step(i, i * 1000.0 / 60, 1, true);
        }
        return frames;
    }

    private int Capture()
    {
        int frames = args.Frames >= 0 ? args.Frames : 60;
        Deterministic(frames);
        // A page with visible HTML: the window image of one more frame. Else the canvas (readPixels), as before.
        if (uiLayer != null) CaptureWindow(args.Capture, frames, frames * 1000.0 / 60);
        else Submit(js.CallFrame("capture", args.Capture), false);
        presenter.EndPresent();
        PrintLogs(js);
        File.WriteAllText(args.Capture + ".json", Summary(new() { ["mode"] = "capture", ["frames"] = frames, ["png"] = args.Capture }));
        Console.WriteLine("JS_GAME_CAPTURE " + args.Capture);
        return ErrorCount() == 0 ? 0 : 1;
    }

    private int SelfTest()
    {
        int frames = args.Frames >= 0 ? args.Frames : 120;
        Deterministic(frames);
        presenter.EndPresent();
        PrintLogs(js);
        int errors = ErrorCount(), draws = backend.Draws;
        string summary = Summary(new() { ["mode"] = "self-test", ["frames"] = frames });
        bool pass = errors == 0 && draws > 0;
        Console.WriteLine((pass ? "JS_GAME_SELF_TEST PASS " : "JS_GAME_SELF_TEST FAIL ") + $"frames={frames} draws={draws} errors={errors}" + (draws == 0 ? " (the page drew nothing)" : ""));
        Console.WriteLine(summary);
        return pass ? 0 : 1;
    }

    private int Play()
    {
        var clock = Stopwatch.StartNew();
        double tickMs = 1000.0 / Math.Max(1, options.TicksPerSecond), lastTick = 0;
        var intervals = new List<double>(4096); var pageMs = new List<double>(4096); var tickTimes = new List<double>(4096);
        long tickBytes = 0; double tickFrom = -1;
        double last = 0, statsEnd = args.Stats != null ? args.Seconds * 1000 : double.PositiveInfinity;
        int frame = 0;
        while (window.IsOpen)
        {
            window.PumpEvents();
            if (!window.IsOpen) break;
            while (input.TryDequeue(out var a)) Guard(a);
            if (window.SizeRevision != sizeRevision)
            {
                sizeRevision = window.SizeRevision;
                presenter.Resize((uint)window.Width, (uint)window.Height);
                uiForce = true;
                Guard(() => js.Resize(CssWidth, CssHeight, dpr));
            }
            if (dev != null && dev.Changed(out var changed)) Reload(changed);
            double now = clock.Elapsed.TotalMilliseconds;
            bool any = false;
            while (now - lastTick >= tickMs && options.Tick != null)
            {
                bool measure = args.Stats != null && frame > 30;
                long a0 = measure ? GC.GetTotalAllocatedBytes(false) : 0, k0 = Stopwatch.GetTimestamp();
                options.Tick(context); context.Tick++; lastTick += tickMs; any = true;
                if (measure)
                {
                    tickTimes.Add(Stopwatch.GetElapsedTime(k0).TotalMilliseconds);
                    tickBytes += GC.GetTotalAllocatedBytes(false) - a0;
                    if (tickFrom < 0) tickFrom = now;
                }
                if (now - lastTick > 250) lastTick = now; // a long stall: do not run every missed tick
            }
            _ = any;
            double alpha = options.Tick == null ? 1 : Math.Clamp((now - lastTick) / tickMs, 0, 1);
            long t0 = Stopwatch.GetTimestamp();
            try { Step(frame, now, alpha, false); }
            catch (Exception e) when (dev != null) { Console.Error.WriteLine("JS_GAME_FRAME_FAILED: " + dev.SourcePaths(e.Message)); }
            double page = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            dev?.Presented(clock, context.Frame, generation);
            frame++;
            if (args.Stats != null)
            {
                double t = clock.Elapsed.TotalMilliseconds;
                if (frame > 30) { intervals.Add(t - last); pageMs.Add(page); }
                last = t;
                if (t >= statsEnd + 500) break;
            }
            if (dev != null && frame % 10 == 0)
            {
                if (!dev.Pending && dev.TakeCapture() is { } request) DevCapture(request);
                if (dev.StopRequested()) break;
            }
        }
        if (window.IsOpen) presenter.EndPresent();
        if (args.Stats != null)
        {
            var summary = new Dictionary<string, object>
            {
                ["mode"] = "stats", ["frames"] = intervals.Count, ["frameIntervalMs"] = Percentiles(intervals), ["pageAndSubmitMs"] = Percentiles(pageMs),
                ["output"] = $"{presenter.OutputExtent.Width}x{presenter.OutputExtent.Height}",
            };
            if (options.Tick != null)
            {
                // Measured over the same window as the frames (after the first 30 frames). Allocation: managed bytes of the
                // whole process (all threads) while Tick ran, so a C# simulation's worker threads count too.
                double seconds = tickFrom < 0 ? 0 : (clock.Elapsed.TotalMilliseconds - tickFrom) / 1000;
                summary["ticks"] = tickTimes.Count;
                summary["ticksPerSecond"] = new Dictionary<string, object> { ["target"] = options.TicksPerSecond, ["measured"] = seconds > 0 ? Math.Round(tickTimes.Count / seconds, 2) : 0 };
                summary["tickMs"] = Percentiles(tickTimes);
                summary["tickAllocatedBytes"] = new Dictionary<string, object> { ["total"] = tickBytes, ["perTick"] = tickTimes.Count > 0 ? Math.Round((double)tickBytes / tickTimes.Count, 1) : 0 };
            }
            File.WriteAllText(args.Stats, Summary(summary));
            Console.WriteLine("JS_GAME_STATS " + args.Stats);
        }
        return 0;
    }

    private void Guard(Action a)
    {
        try { a(); }
        catch (Exception e) { Console.Error.WriteLine("JS_GAME_EVENT_FAILED: " + e.Message); }
    }

    // Development: the edited page loads in a new runtime beside the running one; a failure keeps the running page.
    private void Reload(IReadOnlyList<string> changed)
    {
        long t0 = Stopwatch.GetTimestamp();
        presenter.EndPresent();
        var next = Load(generation + 1, out string failure);
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (next == null)
        {
            string message = dev.SourcePaths(failure);
            Console.Error.WriteLine($"JS_GAME_RELOAD_FAILED (the previous page keeps running): {message}");
            dev.Report(false, generation, ms, message, changed);
            return;
        }
        var old = js; js = next;
        old.Dispose();
        uiForce = true; current = placeholder; uiLayer = null;
        Guard(() => js.Resize(CssWidth, CssHeight, dpr));
        Console.WriteLine($"JS_GAME_RELOADED generation={generation} load={ms:F0} ms ({string.Join(", ", changed)})");
        dev.Report(true, generation, ms, null, changed);
    }

    private void DevCapture(JsDevCapture request)
    {
        presenter.EndPresent();
        try
        {
            if (uiLayer != null) CaptureWindow(request.Png, (int)context.Frame, 0);
            else Submit(js.CallFrame("capture", request.Png), false);
            presenter.EndPresent();
            dev.CaptureDone(request, null, context.Frame, generation);
        }
        catch (Exception e) { dev.CaptureDone(request, e.Message, context.Frame, generation); }
    }

    private static Dictionary<string, double> Percentiles(List<double> v)
    {
        if (v.Count == 0) return new();
        var s = v.Order().ToArray();
        double P(double q) => s[Math.Min(s.Length - 1, (int)Math.Floor(q * (s.Length - 1) + 0.5))];
        return new() { ["median"] = P(0.5), ["p95"] = P(0.95), ["p99"] = P(0.99), ["max"] = s[^1], ["mean"] = s.Average() };
    }

    private string Summary(Dictionary<string, object> extra)
    {
        var o = new Dictionary<string, object>
        {
            ["runtime"] = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ["output"] = $"{presenter.OutputExtent.Width}x{presenter.OutputExtent.Height}", ["devicePixelRatio"] = dpr, ["presentPath"] = args.PresentPath.ToString(),
            ["draws"] = backend.Draws, ["pipelines"] = backend.PipelinesCreated, ["shadersCompiled"] = backend.ShadersCompiled,
            ["unsupported"] = backend.Unsupported(), ["linkNotes"] = backend.LinkNotes.Order().ToArray(), ["contextResets"] = backend.ContextResets,
            ["page"] = JsonDocument.Parse(js.Call("finish")).RootElement,
        };
        foreach (var (k, v) in extra) o[k] = v;
        return JsonSerializer.Serialize(o, JsGameJson.Default.DictionaryStringObject);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);

    public void Dispose()
    {
        try { if (window.IsOpen) presenter.EndPresent(); } catch { }
        window.BeforeClose = null;
        presenter?.Dispose();
        renderer?.Dispose();
        js?.Dispose();
        backend?.DisposeCompiler();
        dev?.Dispose();
        window.Dispose();
    }
}

internal sealed class JsGameConfig
{
    public string Html { get; set; }
    public string Url { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double DevicePixelRatio { get; set; }
    public bool RealTime { get; set; }
    public bool Ui { get; set; }
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[System.Text.Json.Serialization.JsonSerializable(typeof(JsGameConfig))]
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, object>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, double>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(JsonElement))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(int))]
[System.Text.Json.Serialization.JsonSerializable(typeof(long))]
[System.Text.Json.Serialization.JsonSerializable(typeof(double))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
[System.Text.Json.Serialization.JsonSerializable(typeof(bool))]
[System.Text.Json.Serialization.JsonSerializable(typeof(JsDevStatus))]
internal sealed partial class JsGameJson : System.Text.Json.Serialization.JsonSerializerContext { }
