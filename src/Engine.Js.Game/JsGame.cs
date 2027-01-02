using System.Security.Cryptography;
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
    /// <summary>J28: the folder name of the page's localStorage: %LOCALAPPDATA%\LLMGameEngine\Games\&lt;StorageId&gt; (a
    /// development session: its dev folder). Default: the game's assembly name. Players keep their data while it stays.</summary>
    public string StorageId { get; init; }
    /// <summary>Before each page load (also after a development reload): set globals, expose an ECS bridge.</summary>
    public Action<JsGameContext> Setup { get; init; }
    /// <summary>A fixed simulation step (<see cref="TicksPerSecond"/>), before the frames that follow it. With
    /// <see cref="Step"/> (J17b): only the main-thread part at the tick boundary before the step (take the page's requests,
    /// <c>world.Set</c> them).</summary>
    public Action<JsGameContext> Tick { get; init; }
    /// <summary>J17b: the simulation step, run on a tick thread of its own so that it overlaps the page, the drawing and the
    /// present of the frames before it (live play, --stats, --dev; --capture and --self-test run it at once, as before).
    /// Order per tick: <see cref="Tick"/> (main thread) → Step (tick thread) → <see cref="AfterStep"/> (main thread). In
    /// live play the step of the next tick starts right after AfterStep (one tick ahead; the first tick runs at once), so
    /// the page's requests enter one tick later than without Step. Between Tick and AfterStep the main thread
    /// (<see cref="BeforeFrame"/>, the page, Setup) does not touch what Step changes: for the ECS fast path, Step is
    /// <c>world.Step(); bridge.Snapshot();</c>, AfterStep is <c>bridge.Sync()</c> and BeforeFrame's
    /// <c>bridge.Write(alpha)</c> reads the snapshot. A development reload and the end wait for a running step.</summary>
    public Action<JsGameContext> Step { get; init; }
    /// <summary>J17b: on the main thread after <see cref="Step"/> finished (before the tick counts): bring what the page
    /// reads up to the step (bridge.Sync()).</summary>
    public Action<JsGameContext> AfterStep { get; init; }
    /// <summary>J17b, optional, for --stats: managed bytes allocated so far by the threads <see cref="Step"/> uses besides
    /// the tick thread (FastWorld.WorkerAllocatedBytes). --stats adds the change over each step.</summary>
    public Func<long> StepWorkerAllocatedBytes { get; init; }
    /// <summary>Before each page frame, with the fraction of a tick since the last <see cref="Tick"/> (0..1).</summary>
    public Action<JsGameContext, double> BeforeFrame { get; init; }
    public int TicksPerSecond { get; init; } = 60;
    /// <summary>Draw the page's visible HTML (panels, text, buttons, range, checkbox, select; the CSS subset of
    /// docs/js-backend.md) with the engine UI over the canvas, and send pointer events to the element under the pointer.
    /// false: only the canvas is drawn and every pointer event goes to the canvas.</summary>
    public bool HtmlUi { get; init; } = true;
    /// <summary>How a canvas with fewer pixels than the window is enlarged. <c>CanvasUpscale.Fsr1</c>: along its edges and sharpened,
    /// so that a page may draw half the pixels each way (<c>renderer.setPixelRatio(devicePixelRatio / 2)</c>; on an iPhone
    /// JsScreenGameOptions.PixelRatio) and stay crisp. The page needs nothing else; its HTML keeps the window's pixels.</summary>
    public Engine.Rendering.WebGL2.CanvasUpscale Upscale { get; init; }
    /// <summary>0..1: how sharp <see cref="Upscale"/> makes the picture. Less when thin things flicker.</summary>
    public double UpscaleSharpness { get; init; } = 0.8;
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
/// <item><c>--capture out.png --frames B --capture-from A</c>: one run, the window image of every frame from A to B - 1 as
/// out-000123.png and so on (and out.png.json): a film of a recorded run, 60 images a second. ENGINE_JS_AUDIO_PCM has its sound
/// from frame 0.</item>
/// <item><c>--query "?a=1"</c>: the page's location.search (and hash).</item>
/// <item><c>--self-test [--frames 120]</c>: hidden; fails on a load error, an uncaught exception, console.error or no draw.</item>
/// <item><c>--storage folder</c>: where the page's localStorage and the driver's compiled pipelines are saved. Without it, play and --dev use the game's own
/// folder (<see cref="JsGameOptions.StorageId"/>); --capture, --self-test and --stats start empty and save nothing.</item>
/// <item><c>--stats out.json [--seconds 10]</c>: shown, real time; frame intervals, the page's frame time, the GPU time
/// of the whole engine frame (gpuFrameMs) and of the page's drawing in it (gpuPageMs), the time in
/// BeforeFrame and in the present call, and with a <see cref="JsGameOptions.Tick"/> or <see cref="JsGameOptions.Step"/> the
/// tick time, ticks per second and the managed bytes allocated while ticking (with Step: the wait for it, and the bytes of
/// the main-thread hooks, the tick thread and <see cref="JsGameOptions.StepWorkerAllocatedBytes"/>).</item>
/// <item><c>--dev &lt;gameDir&gt;</c>: play, and reload the page when a file under gameDir/src changes (dev-game.ps1).</item>
/// <item><c>--present-path rendererdevice|dxgiflip</c>: how the engine output reaches the window. Default DxgiFlip: it keeps
/// 60 Hz pacing when another window is in front (shown through a hardware overlay), where RendererDevice's presents stop
/// waiting for vblank once DWM composes the window. Without the flag, a system that cannot create the DXGI path (no D3D11
/// texture import) uses RendererDevice and says so on stderr and in --stats (presentPathFallback); an explicit path is
/// never replaced. SeparateDevice cannot follow the window size and stops with GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED.</item>
/// <item><c>--present-overlap on|off</c>: J21, default on. A present thread owns the window, the renderer and the presenter
/// (macOS: the window stays on the main thread); it pumps the window's messages, then records and presents frame N while the page writes frame N+1 (the frame interval is
/// the larger of the two, not their sum). off: the page waits for each frame (the earlier order). --stats has presentOverlap
/// and presentWaitMs (the page thread's wait for the previous frame).</item>
/// <item>Power throttling: at start the game asks Windows not to slow its process for power saving (EcoQoS, the
/// execution-speed power throttling that also places threads on efficiency cores), so its threads keep their speed when
/// another window is in front. Only this process changes; no system setting. <c>--allow-power-throttling</c> leaves
/// Windows' choice (for comparison). --stats writes the outcome as powerThrottling.</item>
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
        if (a.ComputeConvert != null)
        {
            try { return JsCompute.Main(a.ComputeConvert, a.ComputeTools); }
            catch (Exception e) { Console.Error.WriteLine(e is InvalidOperationException or IOException or JsGameException ? e.Message : e.ToString()); return 1; }
        }
        if (a.TypeScript != null)
        {
            try { return JsTypeScript.Main(a.TypeScript, a.TypeScriptTarget, a.TypeScriptCheck, a.TypeScriptTools); }
            catch (Exception e) { Console.Error.WriteLine(e is InvalidOperationException or IOException or JsGameException ? e.Message : e.ToString()); return 1; }
        }
        if (a.Packages != null)
        {
            try { return JsPackages.Main(a.Packages, a.PackagesTools); }
            catch (Exception e) { Console.Error.WriteLine(e is InvalidOperationException or IOException or JsGameException ? e.Message : e.ToString()); return 1; }
        }
        a.PowerThrottling = a.AllowPowerThrottling ? "allowed (--allow-power-throttling)" : JsProcessPower.KeepExecutionSpeed();
        try
        {
            using var host = new JsGameHost(options, a);
            return host.Run();
        }
        catch (Exception e)
        {
            // A JS error's stack is read from its JS value, which is gone once the page is disposed (J23): its message only.
            Console.Error.WriteLine(e is InvalidOperationException or IOException or JsGameException ? e.Message
                : e is Microsoft.JavaScript.NodeApi.JSException ? "JS_GAME_FAILED: " + e.Message : e.ToString());
            if (Hint(e.Message) is { } hint) Console.Error.WriteLine(hint);
            return 1;
        }
    }

    /// <summary>One line after a failure: how to look its code up (docs/errors.md in the SDK). A page that did not load has its
    /// own code in the text (JS_BRAIN_SETTING), which says more than the game's.</summary>
    internal static string Hint(string message)
    {
        string code = null;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(message, "(?<![A-Z0-9_])(?!ERR_)[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+(?=: )"))
            if (code == null || (code.StartsWith("JS_GAME_", StringComparison.Ordinal) && !m.Value.StartsWith("JS_GAME_", StringComparison.Ordinal))) code = m.Value;
        return code == null ? null : "What to do: engine explain " + code;
    }
}

/// <summary>A JS game stopped with a code (JS_GAME_*).</summary>
public sealed class JsGameException(string message) : Exception(message);

internal sealed class JsGameArgs
{
    public int CaptureFrom = -1;
    public string Capture, Stats, Dev, Query = "";
    /// <summary>J23: --input-replay file.json (with --capture or --self-test): input through the window's own handlers.</summary>
    public string InputReplay;
    /// <summary>--seed N|off: what Math.random gives (0: the browser's, different in each run). In the fixed steps of --capture and --self-test it is 1.</summary>
    public uint? Seed;
    /// <summary>GPU kernels in TypeScript (JsCompute): --compute-convert &lt;game&gt; converts them into this product and exits;
    /// --compute-tools &lt;dir&gt; is the SDK's converter (with it or with --dev).</summary>
    public string ComputeConvert, ComputeTools;
    /// <summary>The page's TypeScript (JsTypeScript): --typescript &lt;game&gt; finishes this product's copy and exits, with --typescript-check
    /// after checking the types; --typescript-tools &lt;dir&gt; is the SDK's tool (with it or with --dev), --typescript-target &lt;dir&gt; another copy of src.</summary>
    public string TypeScript, TypeScriptTools, TypeScriptTarget;
    public bool TypeScriptCheck;
    /// <summary>npm packages (JsPackages): --packages &lt;game&gt; puts them into this product and exits; --packages-tools &lt;dir&gt; is
    /// the SDK's tool (with it or with --dev).</summary>
    public string Packages, PackagesTools;
    public string ShaderPackage, ShaderPackageOut, ShaderCache;
    /// <summary>js/collect.js: a scene that shows things of a new kind is drawn once with everything in it.</summary>
    public bool CollectScenes;
    /// <summary>Names passes and materials for a GPU debugger. ENGINE_GPU_MARKERS=1 does the same for a game that a debugger starts.</summary>
    public bool GpuMarkers = Environment.GetEnvironmentVariable("ENGINE_GPU_MARKERS") == "1";
    /// <summary>J28: --storage folder for localStorage, in every mode.</summary>
    public string Storage;
    public bool SelfTest, Hidden;
    public int Frames = -1, Width, Height;
    public double Seconds = 10;
    // macOS has no DXGI: its one path is the renderer's own device.
    public WindowPresentPath PresentPath = OperatingSystem.IsMacOS() ? WindowPresentPath.RendererDevice : WindowPresentPath.DxgiFlip;
    public bool PresentPathGiven;
    public bool AllowPowerThrottling;
    public string PowerThrottling = "";
    /// <summary>J21: frame N is recorded and presented while the page writes frame N+1 (default). off: one after the other.</summary>
    public bool PresentOverlap = true;
    /// <summary>J18: --offload-&lt;key&gt; &lt;value&gt; for a page extension (Engine.Js.Offload reads them).</summary>
    public readonly Dictionary<string, string> Extension = new(StringComparer.Ordinal);
    public bool Deterministic => Capture != null || SelfTest;
    public static JsGameArgs Parse(string[] args)
    {
        var a = new JsGameArgs();
        string Next(ref int i, string flag) => i + 1 < args.Length ? args[++i] : throw new ArgumentException("JS_GAME_ARGUMENT: " + flag + " needs a value");
        for (int i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--capture": a.Capture = Path.GetFullPath(Next(ref i, "--capture")); break;
                case "--capture-from": a.CaptureFrom = int.Parse(Next(ref i, "--capture-from"), CultureInfo.InvariantCulture); break;
                case "--self-test": a.SelfTest = true; break;
                case "--stats": a.Stats = Path.GetFullPath(Next(ref i, "--stats")); break;
                case "--seconds": a.Seconds = double.Parse(Next(ref i, "--seconds"), CultureInfo.InvariantCulture); break;
                case "--frames": a.Frames = int.Parse(Next(ref i, "--frames"), CultureInfo.InvariantCulture); break;
                case "--dev": a.Dev = Path.GetFullPath(Next(ref i, "--dev")); break;
                case "--plugin-check": JsPlugins.Compare = true; break;
                case "--typescript": a.TypeScript = Path.GetFullPath(Next(ref i, "--typescript")); break;
                case "--typescript-tools": a.TypeScriptTools = Path.GetFullPath(Next(ref i, "--typescript-tools")); break;
                case "--typescript-target": a.TypeScriptTarget = Path.GetFullPath(Next(ref i, "--typescript-target")); break;
                case "--typescript-check": a.TypeScriptCheck = true; break;
                case "--compute-convert": a.ComputeConvert = Path.GetFullPath(Next(ref i, "--compute-convert")); break;
                case "--compute-tools": a.ComputeTools = Path.GetFullPath(Next(ref i, "--compute-tools")); break;
                case "--packages": a.Packages = Path.GetFullPath(Next(ref i, "--packages")); break;
                case "--packages-tools": a.PackagesTools = Path.GetFullPath(Next(ref i, "--packages-tools")); break;
                case "--input-replay": a.InputReplay = Path.GetFullPath(Next(ref i, "--input-replay")); break;
                case "--seed":
                    {
                        string v = Next(ref i, "--seed"); uint n = 0;
                        if (v != "off" && (!uint.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n == 0)) throw new ArgumentException("JS_GAME_ARGUMENT: --seed 1 to 4294967295, or off (got " + v + ")");
                        a.Seed = n; break;
                    }
                case "--storage": a.Storage = Path.GetFullPath(Next(ref i, "--storage")); break;
                case "--hidden": a.Hidden = true; break;
                // macOS: the page on JavaScriptCore from a bundle.mjs file, as on iPhone (JsWebGl2Host.Bundle).
                case "--js-bundle": JsWebGl2Host.Bundle = Path.GetFullPath(Next(ref i, "--js-bundle")); break;
                // The translated shaders this run used, for an iPhone app (an existing file is extended), and a run that uses only such a file.
                case "--shader-package-out": a.ShaderPackageOut = Path.GetFullPath(Next(ref i, "--shader-package-out")); break;
                // With it: everything of a scene at once, also what is hidden, out of view or far away. The pictures are not the game's.
                case "--collect-scenes": a.CollectScenes = true; break;
                // Translated shaders of earlier runs, by their text: only new and changed ones are translated.
                case "--shader-cache": a.ShaderCache = Path.GetFullPath(Next(ref i, "--shader-cache")); break;
                case "--shader-package": a.ShaderPackage = Path.GetFullPath(Next(ref i, "--shader-package")); break;
                case "--gpu-markers": a.GpuMarkers = true; break;
                case "--present-overlap":
                    {
                        string v = Next(ref i, "--present-overlap");
                        if (v is not ("on" or "off")) throw new ArgumentException("JS_GAME_ARGUMENT: --present-overlap on|off (got " + v + ")");
                        a.PresentOverlap = v == "on";
                        break;
                    }
                case "--allow-power-throttling": a.AllowPowerThrottling = true; break;
                case "--query": a.Query = Next(ref i, "--query"); if (a.Query.Length > 0 && a.Query[0] is not ('?' or '#')) a.Query = "?" + a.Query; break;
                case "--present-path":
                    {
                        string v = Next(ref i, "--present-path");
                        a.PresentPathGiven = true;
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
                case var x when (x.StartsWith("--offload-", StringComparison.Ordinal) && x.Length > "--offload-".Length)
                    || (x.StartsWith("--physics-", StringComparison.Ordinal) && x.Length > "--physics-".Length):   // J24: Engine.Js.Physics
                    a.Extension[x[2..]] = Next(ref i, x); break;
                default: throw new ArgumentException("JS_GAME_ARGUMENT: unknown " + args[i] + " (--capture, --capture-from, --self-test, --stats, --frames, --seconds, --size, --dev, --hidden, --present-path, --present-overlap, --allow-power-throttling, --seed, --query, --storage, --offload-*, --physics-*)");
            }
        if ((a.Capture != null ? 1 : 0) + (a.SelfTest ? 1 : 0) + (a.Stats != null ? 1 : 0) + (a.Dev != null ? 1 : 0) > 1)
            throw new ArgumentException("JS_GAME_ARGUMENT: choose one of --capture, --self-test, --stats, --dev");
        if (a.CollectScenes && (a.ShaderPackageOut == null || !a.Deterministic)) throw new ArgumentException("JS_GAME_ARGUMENT: --collect-scenes needs --shader-package-out, and --self-test or --capture");
        if (a.CaptureFrom != -1 && (a.Capture == null || !a.Capture.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || a.CaptureFrom < 0 || a.CaptureFrom >= (a.Frames >= 0 ? a.Frames : 60)))
            throw new ArgumentException("JS_GAME_ARGUMENT: --capture-from needs --capture out.png and 0 <= from < --frames");
        return a;
    }
}

internal sealed class JsGameHost : IDisposable
{
    private readonly JsGameOptions options;
    private readonly JsGameArgs args;
    private readonly string root, html;
    // J21: the window, the renderer and the presenter belong to the present thread (made, called and disposed there).
    private GameWindow window;
    private nint hwnd;
    private readonly WebGl2Backend backend;
    private ForwardRenderer renderer;
    private ForwardWindowPresenter presenter;
    private readonly JsPresentThread present;
    // J21: frame N is recorded and presented on the present thread while the page writes frame N+1 (--present-overlap off:
    // the main thread waits for each frame, as before J21). The frame item and what it reads (set before it starts).
    private readonly bool presentOverlap;
    private readonly Action presentFrame, endPresent;
    private RenderSceneFrame frameScene;
    private bool framePump, frameWait;
    private double presentMs;
    private readonly RenderSceneFrame placeholder;
    private RenderSceneFrame current;
    private UiLayer uiLayer;
    private readonly JsHtmlUi ui;
    private bool uiForce;
    private readonly JsGameContext context = new();
    private double dpr;
    // Filled by the window's event handlers on the present thread, run on the main thread.
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> input = new();
    private JsWebGl2Host js;
    // J22: the page's Web Audio (one per load; a reload disposes the old page's threads and devices).
    private Audio.WebAudioHost audio, loadedAudio; private Audio.MediaHost media, loadedMedia;
    private int generation;
    private readonly JsInputReplay replay;
    // J28: the page's saved values (localStorage), those of this run (sessionStorage), and its gamepads.
    private readonly JsStorage storage, sessionStorage;
    // Where the driver's compiled pipelines are kept for the next start (beside the saved values), or null.
    private readonly string pipelineFolder;
    private readonly JsGamepads gamepads;
    // What the page extensions said while the page loaded (dev status shows them).
    private readonly List<string> loadNotices = [];
    private long sizeRevision;
    private readonly JsDevWatcher dev;
    private string presentPathFallback;
    // J17b: the tick thread (JsGameOptions.Step) and where the current tick is.
    private enum TickState { Idle, Running, Done }
    private readonly JsTickThread tickThread;
    private TickState tickState;
    private long launchMainBytes, launchWorkerBytes; private double launchMainMs;
    private double lastScriptMs, lastPresentMs, lastPresentWaitMs, lastBeforeFrameMs;

    public JsGameHost(JsGameOptions options, JsGameArgs args)
    {
        this.options = options; this.args = args;
        if (options.Step != null) tickThread = new JsTickThread(options.Step, context);
        string storageId = JsStorage.CheckId(options.StorageId ?? System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "game"));
        string saved = args.Storage ?? (args.Deterministic || args.Stats != null ? null : JsStorage.DefaultFolder(storageId, args.Dev != null));
        storage = new JsStorage(saved);
        pipelineFolder = saved == null ? null : Path.Combine(saved, "pipelines");
        sessionStorage = new JsStorage(null);
        root = AppContext.BaseDirectory;
        html = Path.GetFullPath(Path.Combine(root, options.Html));
        if (!File.Exists(html)) throw new JsGameException("JS_GAME_HTML_MISSING: " + html);
        string title = options.Title ?? TitleOf(File.ReadAllText(html)) ?? Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "game");
        int w = args.Width > 0 ? args.Width : options.Width, h = args.Height > 0 ? args.Height : options.Height;
        bool visible = !(args.Deterministic || args.Hidden);
        // build-game.ps1 puts the game's translated shaders here (shader-package.json): they only save time, so a shader that is
        // not among them is translated now. --shader-package names a file that must have them all.
        string packed = Path.Combine(root, "shaders.pkg");
        bool ownPackage = args.ShaderPackage == null && args.ShaderPackageOut == null && File.Exists(packed);
        backend = new WebGl2Backend(new WebGl2BackendOptions { SpirvCacheDirectory = args.ShaderCache, SpirvCacheMaxBytes = 512L << 20, CanvasWidth = 300, CanvasHeight = 150, DrawsWholeFrame = true, Upscale = options.Upscale, UpscaleSharpness = options.UpscaleSharpness, ShaderPackage = ownPackage ? packed : args.ShaderPackage, ShaderPackageOptional = ownPackage,
            // Beside the shaders, the pipelines of the same runs: several threads make them while the page loads.
            PipelineList = ownPackage ? Path.Combine(root, "pipelines.txt") : args.ShaderPackage != null ? Path.Combine(Path.GetDirectoryName(args.ShaderPackage)!, "pipelines.txt") : null, RecordPipelines = args.ShaderPackageOut != null, GpuMarkers = args.GpuMarkers });
        if (backend.ShaderPackageSummary() is { } package && package.TryGetValue("notUsed", out object why)) Console.Error.WriteLine("warn: JS_GAME_SHADER_PACKAGE_NOT_USED " + why);
        placeholder = current = Placeholder();
        ui = new JsHtmlUi { Note = n => Console.Error.WriteLine("warn: " + n) };
        if (args.Stats != null) gpuStatistics = new GpuFrameStatistics();
        presentOverlap = args.PresentOverlap;
        presentFrame = PresentFrame;
        endPresent = () => presenter?.EndPresent();
        present = new JsPresentThread();
        // macOS keeps windows and their events on the process's main thread: there this thread owns the window and pumps it
        // between frames, and the present thread owns the renderer and the presenter.
        if (MainThreadWindow) { CreateWindow(title, w, h, visible); present.Invoke(CreatePresenter); }
        else
        {
            present.Invoke(() => CreateWindow(title, w, h, visible));
            // The GPU's driver and the script runtime take about as long to start: at the same time.
            present.Begin(CreatePresenter);
            try { firstHost = NewHost(1); } finally { try { present.Wait(); } catch { firstHost?.Dispose(); throw; } }
        }
        if (args.Dev != null && JsWebGl2Host.Bundle != null) throw new JsGameException("JS_GAME_DEV_BUNDLE: --dev reloads the game's module files; it does not work with --js-bundle (a file made from them)");
        if (args.Dev != null) dev = new JsDevWatcher(args.Dev, root, options.Html, args.ComputeTools, args.PackagesTools, args.TypeScriptTools);
        if (args.InputReplay != null)
        {
            if (!args.Deterministic) throw new JsGameException("JS_GAME_INPUT_REPLAY_MODE: --input-replay runs with --capture or --self-test");
            replay = JsInputReplay.Load(args.InputReplay);
            OnWindowThread(window.BeginInputReplay);
        }
        gamepads = new JsGamepads(window, replay, real: !args.Deterministic);
        if (dev?.SourceError is { } bad) throw new JsGameException(bad);
        js = Load(1, out string failure);
        if (js == null) throw new JsGameException(failure);
        gamepads.Loaded();
        audio = loadedAudio; media = loadedMedia;
        dev?.Loaded(loadNotices);
    }

    private static bool MainThreadWindow => OperatingSystem.IsMacOS();
    // The window's owner thread (see the constructor).
    private void OnWindowThread(Action a) { if (MainThreadWindow) { present.Wait(); a(); } else present.Invoke(a); }

    private void CreateWindow(string title, int w, int h, bool visible)
    {
        window = new GameWindow(new InputActionMap([new InputActionBinding("unused", InputSource.Keyboard, "Escape")]),
            new GameWindowOptions(title, w, h, visible) { Resizable = !args.Deterministic, DeviceSizedClient = true, PerMonitorDpi = !args.Deterministic });
        hwnd = window.Handle;
        dpr = args.Deterministic ? 1 : WindowScale();
        sizeRevision = window.SizeRevision;
        window.BeforeClose = MainThreadWindow ? () => present.Invoke(endPresent) : endPresent;
        // J23: Escape ends the pointer lock and fullscreen (the browser's gesture for both) and does not reach the page.
        window.Keyboard += k =>
        {
            if (k.Down && k.Code == "Escape" && (window.PointerLocked || window.Fullscreen))
            {
                if (window.PointerLocked) window.RequestPointerLock(false);
                if (window.Fullscreen) window.RequestFullscreen(false);
                return;
            }
            input.Enqueue(() => js?.Key(k.Down, k.Key, k.Code, k.Repeat));
        };
        window.FullscreenChanged += (on, error) => fullscreenAnswers.Enqueue((on, error));
        window.PointerLockChanged += (locked, error) => input.Enqueue(() => js?.PointerLock(locked, error));
        // Text fields (js/edit.js): typed text and the input method, which stays off until a field has the focus.
        window.OwnClipboard = args.Deterministic || args.Hidden;
        window.RequestTextInput("off");
        window.TextInput += t => input.Enqueue(() => { if (t.Kind == "text") js?.Text(t.Text); else js?.Composition(t.Kind, t.Text, t.Caret, t.TargetStart, t.TargetEnd); });
        window.PointerMovement += (dx, dy) => input.Enqueue(() => js?.Movement(dx / dpr, dy / dpr));
        window.PresentationPointer += p => input.Enqueue(() =>
        {
            var at = p with { Position = p.Position / (float)dpr };
            if (p.Pointer.Source == InputSource.Touch) { js?.Touch(at); return; }
            if (p.Kind == PointerEventKind.CancelAll) js?.Touch(at); // the window lost the focus: the fingers too
            js?.Pointer(at);
        });
        window.PresentationWheel += d => { var (x, y) = window.PointerPosition; input.Enqueue(() => js?.Wheel(d, (float)(x / dpr), (float)(y / dpr))); };
    }

    // The window's fullscreen answers go to the page after its new size, as in a browser (resize, then fullscreenchange): they are
    // taken before the size is looked at.
    private readonly System.Collections.Concurrent.ConcurrentQueue<(bool On, string Error)> fullscreenAnswers = new();
    private readonly List<(bool On, string Error)> fullscreenTaken = [];
    private void TakeFullscreenAnswers() { while (fullscreenAnswers.TryDequeue(out var a)) fullscreenTaken.Add(a); }
    private void TellFullscreen()
    {
        if (fullscreenTaken.Count == 0) return;
        foreach (var (on, error) in fullscreenTaken) Guard(() => js.Fullscreen(on, error));
        fullscreenTaken.Clear();
        Guard(js.RunMicrotasks);
    }

    // --stats: GPU times (gpuFrom: when the measured frames begin).
    private readonly GpuFrameStatistics gpuStatistics;
    private long gpuFrom = long.MaxValue;
    private readonly Queue<(WebGl2CommandFrame Frame, bool Measured)> pageGpu = new();
    private readonly List<double> pageGpuMs = [];

    // Present thread: the renderer and the window presenter (their owner thread).
    private void CreatePresenter()
    {
        // The driver's compiled pipelines from the game's last run: without them the first frame creates them one by one (about
        // 0.5 s in a game with 28). Four files (a file is of one GPU and driver version), the oldest goes first.
        var shaders = Shaders(AppContext.BaseDirectory) with { PipelineCacheBudget = new(64 << 20, 128 << 20, 4) };
        try
        {
            renderer = ForwardRenderer.CreateWindowRenderer(shaders, window.Width, window.Height, backend, args.PresentPath, pipelineFolder);
            presenter = renderer.CreateWindowPresenter(hwnd, RenderPresentMode.Fifo, WindowOutputSize.FollowClient, 1);
        }
        catch (RenderContractException e) when (!args.PresentPathGiven && args.PresentPath == WindowPresentPath.DxgiFlip)
        {
            // The default only: this system cannot present through DXGI; the renderer's own device presents instead.
            presentPathFallback = e.Code + ": " + e.Message;
            Console.Error.WriteLine("warn: JS_GAME_PRESENT_PATH_FALLBACK DxgiFlip -> RendererDevice (" + presentPathFallback + ")");
            renderer?.Dispose(); renderer = null;
            args.PresentPath = WindowPresentPath.RendererDevice;
            renderer = ForwardRenderer.CreateWindowRenderer(shaders, window.Width, window.Height, backend, args.PresentPath, pipelineFolder);
            presenter = renderer.CreateWindowPresenter(hwnd, RenderPresentMode.Fifo, WindowOutputSize.FollowClient, 1);
        }
        if (gpuStatistics != null) presenter.MeasureGpuFrames(gpuStatistics);
    }

    // J10: the window is per-monitor DPI aware (GameWindowOptions.PerMonitorDpi), so the Windows DPI is the display's.
    private double WindowScale() => Math.Max(1, OperatingSystem.IsWindows() ? GetDpiForWindow(hwnd) / 96.0 : window.PixelScale);

    private static string TitleOf(string page)
    {
        int a = page.IndexOf("<title>", StringComparison.OrdinalIgnoreCase), b = a < 0 ? -1 : page.IndexOf("</title>", a, StringComparison.OrdinalIgnoreCase);
        string t = a >= 0 && b > a ? System.Net.WebUtility.HtmlDecode(page[(a + 7)..b]).Trim() : null;
        return string.IsNullOrWhiteSpace(t) ? null : t;
    }

    internal static ForwardShaderPaths Shaders(string root)
    {
        string dir = Path.Combine(root, "shaders");
        string S(string name) => Path.Combine(dir, name);
        if (!File.Exists(S("forward.vert.spv"))) throw new JsGameException("JS_GAME_SHADERS_MISSING: " + dir + " (the SDK copies its fixed shaders into the product)");
        return new ForwardShaderPaths(S("forward.vert.spv"), S("forward.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")), OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) { Blur = S("ui-overlay.blur.frag.spv"), Backdrop = S("ui-overlay.backdrop.frag.spv") } };
    }

    // The engine scene of a JS game is empty: the WebGL2 backend draws the whole frame into the engine output.
    internal static RenderSceneFrame Placeholder()
    {
        string state = "js-game";
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        var binding = new ForwardBinding("js-game", new string('c', 64), state, hash, new string('a', 64), 0, 1, 1);
        var material = new ForwardMaterial("unused", new(1, 1, 1, 1), 0, 1, [255, 255, 255, 255], new string('b', 64), "Engine.Js.Game");
        return new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(material).AddCamera("camera", ForwardCamera.Patch)
            .AddInstance("quad", "quad", "unused", Matrix4x4.CreateScale(0.001f), 1u).BuildFrame(binding, "camera", shadowEnabled: false);
    }

    private int CssWidth => (int)Math.Round(presenter.OutputExtent.Width / dpr, MidpointRounding.AwayFromZero);
    private int CssHeight => (int)Math.Round(presenter.OutputExtent.Height / dpr, MidpointRounding.AwayFromZero);

    // One engine frame per command frame. wait: complete it (readPixels). J21: the present thread pumps the window's
    // messages, then records and presents the frame; this returns once the messages are pumped (the page reads their
    // input next) and the page writes its next frame meanwhile. The previous frame is waited for first: its ring part is
    // then free, and the engine queue holds one frame at a time.
    private void Submit(WebGl2CommandFrame frame, bool wait)
    {
        long w0 = Stopwatch.GetTimestamp();
        bool waited = present.Busy;
        present.Wait();
        lastPresentWaitMs = waited ? Stopwatch.GetElapsedTime(w0).TotalMilliseconds : 0;
        lastPresentMs = presentMs;
        if (frame != null) backend.Enqueue(frame);
        frameScene = current; framePump = !wait && !MainThreadWindow; frameWait = wait;
        if (!wait && MainThreadWindow && window.IsOpen) window.PumpEvents();
        present.Begin(presentFrame);
        present.WaitPumped();
        if (wait || !presentOverlap) { present.Wait(); lastPresentMs = presentMs; }
    }

    // Present thread: one frame (the window's messages first; a closed window presents nothing more).
    private void PresentFrame()
    {
        try { if (framePump && window.IsOpen) window.PumpEvents(); }
        finally { present.Pumped(); }
        if (!window.IsOpen) return;
        long p0 = Stopwatch.GetTimestamp();
        presenter.BeginPresent(frameScene);
        if (frameWait) presenter.EndPresent();
        presentMs = Stopwatch.GetElapsedTime(p0).TotalMilliseconds;
    }

    // Main thread: complete the presented frame (after the one in flight).
    private void EndPresent() => present.Invoke(endPresent);

    // Made while the presenter was being made, for the first page.
    private JsWebGl2Host firstHost;
    private JsWebGl2Host NewHost(int gen) => new(backend, Submit, Path.Combine(root, JsWebGl2Host.LibNodeFileName), ringParts: presentOverlap ? 2 : 1, replacesPage: gen > 1);

    // A page in a new Node runtime. A reload loads beside the running page, which is replaced only when this succeeds.
    private JsWebGl2Host Load(int gen, out string failure)
    {
        failure = null;
        string page;
        try { page = File.ReadAllText(html); }
        catch (Exception e) when (gen > 1 && e is IOException or UnauthorizedAccessException)
        {
            failure = "JS_GAME_DEV_READ: " + e.Message;
            dev.RetryRead();
            return null;
        }
        string config = JsonSerializer.Serialize(new JsGameConfig
        {
            Html = page, Url = new Uri(html).AbsoluteUri + args.Query, Width = CssWidth, Height = CssHeight, DevicePixelRatio = dpr, RealTime = !args.Deterministic, Collect = args.CollectScenes,
            Ui = options.HtmlUi, Seed = args.Seed ?? (args.Deterministic ? 1u : 0u),
        }, JsGameJson.Default.JsGameConfig);
        if (gen > 1) backend.BeginContext();
        var next = firstHost ?? NewHost(gen); firstHost = null;
        var pageAudio = new Audio.WebAudioHost(args.Deterministic, gen); var pageMedia = new Audio.MediaHost(pageAudio, args.Deterministic);
        next.LoadTimeout = TimeSpan.FromMinutes(2);
        context.Reloading = gen > 1;
        try
        {
            next.Run(Path.Combine(root, "js", "engine", "game.js"), g =>
            {
                g["__gameConfig"] = config;
                g["__audio"] = pageAudio.Bind(); g["__media"] = pageMedia.Bind();
                g["__storage"] = storage.Bind(); g["__sessionStorage"] = sessionStorage.Bind();
                g["__gamepads"] = gamepads.Bind();
                // J23: the page's requestPointerLock / exitPointerLock (page.js); the answer comes as window.PointerLockChanged.
                g["__pointerLockHost"] = JSValue.CreateFunction("pointerLock", a =>
                {
                    string kind = (string)a[0];
                    window.RequestPointerLock(kind != "unlock", kind == "unadjusted");
                    return JSValue.Undefined;
                });
                // requestFullscreen / exitFullscreen (page.js); the answer comes as window.FullscreenChanged. Not where the window's image
                // cannot follow its size: the page then sees document.fullscreenEnabled false.
                if (!OperatingSystem.IsMacOS() && args.PresentPath != WindowPresentPath.SeparateDevice)
                    g["__fullscreenHost"] = JSValue.CreateFunction("fullscreen", a => { window.RequestFullscreen((bool)a[0]); return JSValue.Undefined; });
                if (options.HtmlUi) g["__uiMeasure"] = JSValue.CreateFunction("uiMeasure", a => JSValue.CreateStringUtf16(JsHtmlUi.Measure((string)a[0], a[1].GetValueDouble(), a[2].GetValueInt32(), a.Length > 3 ? a[3].GetValueInt32() : 0)));
                if (options.HtmlUi && !OperatingSystem.IsMacOS())
                {
                    g["__uiAdvances"] = JSValue.CreateFunction("uiAdvances", a => JSValue.CreateStringUtf16(JsHtmlUi.Advances((string)a[0], a[1].GetValueDouble(), a[2].GetValueInt32(), a.Length > 3 ? a[3].GetValueInt32() : 0)));
                    // The kind and the caret's place in CSS pixels (js/edit.js); its text comes as window.TextInput.
                    g["__textInputHost"] = JSValue.CreateFunction("textInput", a =>
                    {
                        window.RequestTextInput((string)a[0], (int)Math.Round(a[1].GetValueDouble() * dpr), (int)Math.Round(a[2].GetValueDouble() * dpr), (int)Math.Round(a[3].GetValueDouble() * dpr));
                        return JSValue.Undefined;
                    });
                    g["__clipboardHost"] = JSValue.CreateFunction("clipboard", a =>
                    { if (a.Length == 0) return JSValue.CreateStringUtf16(window.ReadClipboard()); window.WriteClipboard((string)a[0]); return JSValue.Undefined; });
                }
                // alert and confirm: the system's box, on the window's thread; the page waits. A replay or a capture has nobody to answer.
                if (OperatingSystem.IsWindows() && !args.Deterministic && args.InputReplay == null)
                    g["__messageHost"] = JSValue.CreateFunction("message", a =>
                    {
                        string kind = (string)a[0], text = (string)a[1], title = a.Length > 2 && (string)a[2] is { Length: > 0 } t ? t : options.Title ?? ""; bool ok = false;
                        OnWindowThread(() => ok = window.ShowMessage(text, title, kind == "confirm")); return ok;
                    });
                if (options.HtmlUi) g["__uiImage"] = JSValue.CreateFunction("uiImage", ui.Image);
                loadNotices.Clear();
                foreach (var x in JsPageExtensions.All) x.Setup(new JsPageExtensionContext(g, root, html, args.Dev != null, args.Deterministic, gen, args.Extension, loadNotices));
                if (options.Setup is { } setup) { context.Enter(g); try { setup(context); } finally { context.Leave(); } }
            });
            PrintLogs(next);
            if (gen > 1) backend.CommitContext();
            generation = gen;
            loadedAudio = pageAudio; loadedMedia = pageMedia;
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
            pageMedia.Dispose(); pageAudio.Dispose();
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
        var scene = current;
        var rgba = present.Invoke(() =>
        {
            presenter.EndPresent();
            backend.Enqueue(f);
            presenter.Present(scene, captureDiagnostic: true);
            return presenter.CaptureDiagnosticRgba();
        });
        js.RunEventLoop();
        context.Frame++;
        PrintLogs(js);
        Directory.CreateDirectory(Path.GetDirectoryName(png)!);
        File.WriteAllBytes(png, Png.Encode(rgba, (int)presenter.OutputExtent.Width, (int)presenter.OutputExtent.Height));
    }

    private int ErrorCount() => int.Parse(js.Call("errorCount"), CultureInfo.InvariantCulture);

    public int Run()
    {
        int result = args.Capture != null ? Capture() : args.SelfTest ? SelfTest() : Play();
        if (args.ShaderPackageOut != null)
        {
            if (args.CollectScenes) Console.WriteLine("JS_GAME_COLLECT_SCENES " + js.Call("collectedScenes"));
            Console.WriteLine($"JS_GAME_SHADER_PACKAGE {backend.WriteShaderPackage(args.ShaderPackageOut)} shaders {args.ShaderPackageOut}");
            if (backend.SpirvCacheSummary() is { } kept) Console.WriteLine($"JS_GAME_SHADER_CACHE {kept["hits"]} reused, {kept["misses"]} translated {args.ShaderCache}");
            string list = Path.Combine(Path.GetDirectoryName(args.ShaderPackageOut)!, "pipelines.txt"); int count = 0;
            present.Invoke(() => count = backend.WritePipelineList(list));
            Console.WriteLine($"JS_GAME_PIPELINES {count} pipelines {list}");
        }
        return result;
    }

    private bool Ticking => options.Tick != null || options.Step != null;

    // J17b: the main-thread part of a tick boundary, then the step on the tick thread.
    private void LaunchTick()
    {
        long m0 = GC.GetAllocatedBytesForCurrentThread(), t0 = Stopwatch.GetTimestamp();
        options.Tick?.Invoke(context);
        launchMainMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        launchMainBytes = GC.GetAllocatedBytesForCurrentThread() - m0;
        launchWorkerBytes = options.StepWorkerAllocatedBytes?.Invoke() ?? 0;
        tickThread.Start();
        tickState = TickState.Running;
    }

    // Wait for a running step (it stays to be applied at its tick). Returns the wait in ms.
    private double FinishStep()
    {
        if (tickState != TickState.Running) return 0;
        long t0 = Stopwatch.GetTimestamp();
        tickState = TickState.Done;   // also when the step threw: the exception ends the game, as from Tick before
        tickThread.Wait();
        return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    // J17b: the tick the clock reached: its step (started earlier, or now), then AfterStep. (work ms, wait ms, bytes)
    private (double Work, double Wait, long Bytes) ApplyTick()
    {
        if (tickState == TickState.Idle) LaunchTick();
        double wait = FinishStep();
        long workers = (options.StepWorkerAllocatedBytes?.Invoke() ?? 0) - launchWorkerBytes;
        long m0 = GC.GetAllocatedBytesForCurrentThread(), t0 = Stopwatch.GetTimestamp();
        options.AfterStep?.Invoke(context);
        double after = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        long bytes = launchMainBytes + tickThread.LastBytes + workers + GC.GetAllocatedBytesForCurrentThread() - m0;
        context.Tick++;
        tickState = TickState.Idle;
        return (launchMainMs + tickThread.LastMs + after, wait, bytes);
    }

    private void Step(int frame, double timeMs, double alpha, bool tick, string png = null)
    {
        if (tick && options.Step != null) ApplyTick();
        else if (tick && options.Tick is { } t) { t(context); context.Tick++; }
        if (options.BeforeFrame is { } before)
        {
            long b0 = Stopwatch.GetTimestamp();
            before(context, alpha);
            lastBeforeFrameMs = Stopwatch.GetElapsedTime(b0).TotalMilliseconds;
        }
        gamepads.Update();
        long script = Stopwatch.GetTimestamp();
        var f = js.CallFrame("frame", timeMs, frame);
        lastScriptMs = Stopwatch.GetElapsedTime(script).TotalMilliseconds;
        // What the page drew goes to the GPU also when its HTML fails: later frames build on it.
        try { UpdateUi(); } catch when (dev != null) { Submit(f, false); throw; }
        if (png == null) Submit(f, false); else SubmitImage(f, png);
        if (gpuStatistics != null && f != null) { CollectPageGpu(); pageGpu.Enqueue((f, gpuFrom != long.MaxValue)); }
        js.RunEventLoop();
        context.Frame++;
        PrintLogs(js);
    }

    // --stats: the GPU time of the page's frames that have completed since (a frame's object is let go then: it refers to its upload memory).
    private void CollectPageGpu()
    {
        while (pageGpu.TryPeek(out var p) && p.Frame.Completed) { pageGpu.Dequeue(); if (p.Measured && p.Frame.GpuMilliseconds > 0) pageGpuMs.Add(p.Frame.GpuMilliseconds); }
    }

    // Fixed steps: one tick and one frame each, at t = frame * 1000/60.
    private int Deterministic(int frames)
    {
        bool replayFocused = true;
        for (int i = 0; i < frames; i++)
        {
            // J23: --input-replay events of this frame through the window's handlers, then what they queued for the page.
            if (replay != null)
            {
                int frame = i;
                OnWindowThread(() => replay.Apply(window, frame));
                if (window.Focused != replayFocused) { replayFocused = window.Focused; Guard(() => js.Focus(replayFocused)); }
            }
            while (input.TryDequeue(out var a)) Guard(a);
            Guard(js.RunMicrotasks); // J23: the promise jobs the input events queued, before the frame (as in a browser)
            TakeFullscreenAnswers(); TellFullscreen(); // the size stays in fixed steps
            // Submit pumps the window's messages
            Step(i, i * 1000.0 / 60, 1, true, args.CaptureFrom >= 0 && i >= args.CaptureFrom ? SequencePath(i) : null);
            // Fixed steps: the page's sound renders here, 1/60 s a frame (no device; ENGINE_JS_AUDIO_PCM gets it).
            audio?.Step(1 / 60.0);
        }
        return frames;
    }

    private string SequencePath(int frame) => args.Capture[..^4] + "-" + frame.ToString("D6", CultureInfo.InvariantCulture) + ".png";

    // --capture-from: the window image of this frame, in order with the fixed steps; the PNG is written by a worker (at most
    // four at a time, so a long run keeps only a few images in memory).
    private void SubmitImage(WebGl2CommandFrame frame, string png)
    {
        if (MainThreadWindow && window.IsOpen) window.PumpEvents();
        var scene = current;
        var (rgba, width, height) = present.Invoke(() =>
        {
            presenter.EndPresent();
            backend.Enqueue(frame);
            presenter.Present(scene, captureDiagnostic: true);
            return (presenter.CaptureDiagnosticRgba(), (int)presenter.OutputExtent.Width, (int)presenter.OutputExtent.Height);
        });
        if (images.Count == 4) { images.Peek().GetAwaiter().GetResult(); images.Dequeue(); }
        images.Enqueue(Task.Run(() => File.WriteAllBytes(png, Png.Encode(rgba, width, height))));
    }

    private readonly Queue<Task> images = new();

    private int CaptureSequence(int frames)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(args.Capture)!);
        Deterministic(frames);
        while (images.Count > 0) images.Dequeue().GetAwaiter().GetResult();
        EndPresent();
        PrintLogs(js);
        var extra = new Dictionary<string, object> { ["mode"] = "capture-sequence", ["frames"] = frames, ["from"] = args.CaptureFrom, ["images"] = frames - args.CaptureFrom };
        if (replay != null) extra["inputReplay"] = replay.ToString();
        bool extOk = FinishExtensions(extra);
        File.WriteAllText(args.Capture + ".json", Summary(extra));
        Console.WriteLine("JS_GAME_CAPTURE_SEQUENCE " + SequencePath(args.CaptureFrom) + " .. " + SequencePath(frames - 1));
        return ErrorCount() == 0 && extOk ? 0 : 1;
    }

    private int Capture()
    {
        int frames = args.Frames >= 0 ? args.Frames : 60;
        if (args.CaptureFrom >= 0) return CaptureSequence(frames);
        Deterministic(frames);
        // A page with visible HTML: the window image of one more frame. Else the canvas (readPixels), as before.
        if (uiLayer != null) CaptureWindow(args.Capture, frames, frames * 1000.0 / 60);
        else Submit(js.CallFrame("capture", args.Capture), false);
        EndPresent();
        PrintLogs(js);
        var extra = new Dictionary<string, object> { ["mode"] = "capture", ["frames"] = frames, ["png"] = args.Capture };
        if (replay != null) extra["inputReplay"] = replay.ToString();
        bool extOk = FinishExtensions(extra);
        File.WriteAllText(args.Capture + ".json", Summary(extra));
        Console.WriteLine("JS_GAME_CAPTURE " + args.Capture);
        return ErrorCount() == 0 && extOk ? 0 : 1;
    }

    private int SelfTest()
    {
        int frames = args.Frames >= 0 ? args.Frames : 120;
        Deterministic(frames);
        EndPresent();
        PrintLogs(js);
        int errors = ErrorCount(), draws = backend.Draws;
        var selfTest = new Dictionary<string, object> { ["mode"] = "self-test", ["frames"] = frames };
        if (replay != null) selfTest["inputReplay"] = replay.ToString();
        string summary = Summary(selfTest);
        bool pass = errors == 0 && draws > 0;
        Console.WriteLine((pass ? "JS_GAME_SELF_TEST PASS " : "JS_GAME_SELF_TEST FAIL ") + $"frames={frames} draws={draws} errors={errors}" + (draws == 0 ? " (the page drew nothing)" : ""));
        Console.WriteLine(summary);
        return pass ? 0 : 1;
    }

    private int Play()
    {
        var clock = Stopwatch.StartNew();
        double tickMs = 1000.0 / Math.Max(1, options.TicksPerSecond), lastTick = 0;
        // Presentation state over the measured span (monitor, foreground, DWM clock, DXGI presentation modes): tells a run
        // whose presents waited for vblank from one whose presents did not (docs: render-diagnostics.md).
        var presentState = args.Stats != null ? new JsPresentState(hwnd, () => window.Focused) : null;
        DxgiPresentationStatistics dxgiStart = null;
        var intervals = new List<double>(4096); var pageMs = new List<double>(4096); var tickTimes = new List<double>(4096);
        var tickWaits = new List<double>(4096); var presentMs = new List<double>(4096); var beforeMs = new List<double>(4096);
        var presentWaits = new List<double>(4096); var scriptMs = new List<double>(4096);
        long tickBytes = 0; double tickFrom = -1;
        double last = 0, statsEnd = args.Stats != null ? args.Seconds * 1000 : double.PositiveInfinity;
        int frame = 0;
        bool overlap = options.Step != null;
        bool pageFocused = true;
        while (window.IsOpen)
        {
            // The window's messages are pumped by the present thread at each frame (Submit).
            while (input.TryDequeue(out var a)) Guard(a);
            Guard(js.RunMicrotasks); // J23: the promise jobs the input events queued, before the frame (as in a browser)
            // J9b: the window's focus as the page's window focus/blur and document.hasFocus() (shown windows only: a hidden
            // capture or self-test window never has the OS focus, and the page keeps hasFocus() true like a headless browser).
            if (!(args.Deterministic || args.Hidden) && window.Focused != pageFocused) { pageFocused = window.Focused; Guard(() => js.Focus(pageFocused)); }
            TakeFullscreenAnswers();
            if (window.SizeRevision != sizeRevision)
            {
                sizeRevision = window.SizeRevision;
                if (!args.Deterministic) dpr = WindowScale(); // moved to a display with another scale
                present.Invoke(() => presenter.Resize((uint)window.Width, (uint)window.Height));
                uiForce = true;
                Guard(() => js.Resize(CssWidth, CssHeight, dpr));
            }
            TellFullscreen();
            if (dev != null && dev.Changed(out var changed)) { FinishStep(); Reload(changed); }
            double now = clock.Elapsed.TotalMilliseconds;
            bool any = false;
            int applied = 0;
            while (now - lastTick >= tickMs && Ticking)
            {
                // J17b: overlapping, at most 2 ticks a frame (the second is waited for); the rest from the next frames.
                // Waiting for 3-4 steps after a long present made that frame long too, and the present stalled again.
                if (overlap && applied == 2) break;
                applied++;
                bool measure = args.Stats != null && frame > 30;
                if (overlap)
                {
                    var (work, wait, bytes) = ApplyTick();
                    if (measure) { tickTimes.Add(work); tickWaits.Add(wait); tickBytes += bytes; if (tickFrom < 0) tickFrom = now; }
                }
                else
                {
                    long a0 = measure ? GC.GetTotalAllocatedBytes(false) : 0, k0 = Stopwatch.GetTimestamp();
                    options.Tick(context); context.Tick++;
                    if (measure)
                    {
                        tickTimes.Add(Stopwatch.GetElapsedTime(k0).TotalMilliseconds);
                        tickBytes += GC.GetTotalAllocatedBytes(false) - a0;
                        if (tickFrom < 0) tickFrom = now;
                    }
                }
                lastTick += tickMs; any = true;
                if (now - lastTick > 250) lastTick = now; // a long stall: do not run every missed tick
            }
            // J17b: the next tick's step runs while this frame is drawn and presented (after the first tick).
            if (overlap && tickState == TickState.Idle && context.Tick > 0) LaunchTick();
            _ = any;
            double alpha = !Ticking ? 1 : Math.Clamp((now - lastTick) / tickMs, 0, 1);
            long t0 = Stopwatch.GetTimestamp();
            lastBeforeFrameMs = 0; lastPresentMs = 0; lastPresentWaitMs = 0;
            try { Step(frame, now, alpha, false); }
            catch (Exception e) when (dev != null)
            {
                Console.Error.WriteLine("JS_GAME_FRAME_FAILED: " + dev.SourcePaths(e.Message));
                // The page's next words go into the part of the frame before this one, which may still be read.
                try { present.Wait(); } catch (Exception late) { Console.Error.WriteLine("JS_GAME_FRAME_FAILED: " + dev.SourcePaths(late.Message)); }
            }
            double page = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            dev?.Presented(clock, context.Frame, generation);
            frame++;
            if (args.Stats != null)
            {
                double t = clock.Elapsed.TotalMilliseconds;
                if (frame == 31) { gpuFrom = Stopwatch.GetTimestamp(); presentState.Begin(); dxgiStart = present.Invoke(() => presenter.DxgiPresentation()); }
                if (frame > 30) { intervals.Add(t - last); pageMs.Add(page); scriptMs.Add(lastScriptMs); presentMs.Add(lastPresentMs); presentWaits.Add(lastPresentWaitMs); beforeMs.Add(lastBeforeFrameMs); presentState.Sample(); }
                last = t;
                if (t >= statsEnd + 500) break;
            }
            if (dev != null && frame % 10 == 0)
            {
                if (!dev.Pending && dev.TakeCapture() is { } request) DevCapture(request);
                if (dev.StopRequested()) break;
            }
        }
        FinishStep();
        present.Invoke(() => { if (window.IsOpen) presenter.EndPresent(); });
        if (args.Stats != null)
        {
            CollectPageGpu();
            var gpuFrames = gpuStatistics.Durations(gpuFrom);
            var summary = new Dictionary<string, object>
            {
                ["mode"] = "stats", ["frames"] = intervals.Count, ["frameIntervalMs"] = Percentiles(intervals), ["pageAndSubmitMs"] = Percentiles(pageMs),
                // The page's animation frame alone (JavaScript with its gl calls), on this script engine.
                ["scriptMs"] = Percentiles(scriptMs), ["scriptEngine"] = JsWebGl2Host.Bundle == null ? "libnode" : "JavaScriptCore",
                ["output"] = $"{presenter.OutputExtent.Width}x{presenter.OutputExtent.Height}",
                // The GPU's own clock. gpuFrameMs: the whole engine frame (the page's drawing, its HTML, the output);
                // gpuPageMs: the page's drawing alone. Empty when the device has no timestamps. Not in either: the copy to
                // the window and the desktop's composition.
                ["gpuFrameMs"] = Percentiles(gpuFrames), ["gpuPageMs"] = Percentiles(pageGpuMs),
                ["beforeFrameMs"] = Percentiles(beforeMs), ["presentCallMs"] = Percentiles(presentMs),
                // J21: presentCallMs is the present thread's record + submit + present of a frame (of the previous frame,
                // as each frame reads it); presentWaitMs the main thread's wait for it before handing over the next one.
                ["presentOverlap"] = presentOverlap, ["presentWaitMs"] = Percentiles(presentWaits),
                ["presentation"] = presentState.Describe(DxgiSpan(dxgiStart, present.Invoke(() => presenter.DxgiPresentation()))),
                ["presenter"] = present.Invoke(PresenterState),
            };
            if (Ticking)
            {
                // Measured over the same window as the frames (after the first 30 frames). Allocation: managed bytes of the
                // whole process (all threads) while Tick ran, so a C# simulation's worker threads count too.
                double seconds = tickFrom < 0 ? 0 : (clock.Elapsed.TotalMilliseconds - tickFrom) / 1000;
                summary["ticks"] = tickTimes.Count;
                summary["ticksPerSecond"] = new Dictionary<string, object> { ["target"] = options.TicksPerSecond, ["measured"] = seconds > 0 ? Math.Round(tickTimes.Count / seconds, 2) : 0 };
                summary["tickMs"] = Percentiles(tickTimes);
                summary["tickAllocatedBytes"] = new Dictionary<string, object> { ["total"] = tickBytes, ["perTick"] = tickTimes.Count > 0 ? Math.Round((double)tickBytes / tickTimes.Count, 1) : 0 };
                // J17b: with Step, tickMs is the work (Tick + Step + AfterStep), tickWaitMs the main thread's wait for the step,
                // and the bytes are those of the main-thread hooks, the tick thread and StepWorkerAllocatedBytes (exact,
                // per thread: the page allocates on the main thread at the same time).
                summary["tickOverlap"] = overlap;
                if (overlap) summary["tickWaitMs"] = Percentiles(tickWaits);
            }
            FinishExtensions(summary);
            File.WriteAllText(args.Stats, Summary(summary));
            Console.WriteLine("JS_GAME_STATS " + args.Stats);
        }
        return 0;
    }

    // J18: page extensions add their part of the summary (and may write their own report); false: a check failed.
    private bool FinishExtensions(Dictionary<string, object> summary)
    {
        bool ok = true;
        foreach (var x in JsPageExtensions.All)
        {
            try { ok &= js.InScope(() => x.Finish(new JsPageExtensionContext(JSValue.Global, root, html, args.Dev != null, args.Deterministic, generation, args.Extension), summary)); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); ok = false; }
        }
        return ok;
    }

    // The presenter's own account of how it presents (present mode it chose, present-fence extension, queue depth).
    private Dictionary<string, object> PresenterState()
    {
        var o = presenter.Observation();
        return new()
        {
            ["presentMode"] = o.PresentMode ?? "", ["presentFenceExtension"] = o.PresentFenceExtension ?? "",
            ["presentFenceWaits"] = o.PresentFenceWaits, ["queuedPresents"] = o.QueuedPresentCount,
            ["peakPendingPresents"] = o.PeakPendingPresentCount, ["presentContexts"] = o.PresentContextCount,
        };
    }

    // The DXGI flip path's presentation modes over the measured span (end minus start); null on the other paths.
    private static Dictionary<string, object> DxgiSpan(DxgiPresentationStatistics a, DxgiPresentationStatistics b)
    {
        if (b == null) return null;
        a ??= new(b.Available, 0, 0, 0, 0, 0, 0, 0, 0);
        return new()
        {
            ["available"] = b.Available, ["composed"] = b.Composed - a.Composed, ["overlay"] = b.Overlay - a.Overlay,
            ["independentFlip"] = b.IndependentFlip - a.IndependentFlip, ["compositionFailure"] = b.CompositionFailure - a.CompositionFailure,
            ["disjoint"] = b.Disjoint - a.Disjoint, ["failed"] = b.Failed - a.Failed, ["occluded"] = b.Occluded - a.Occluded,
            ["refreshesPerPresent"] = b.RefreshesPerPresent,
        };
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
        EndLastFrame();
        string failure = dev.SourceError;
        var next = failure == null ? Load(generation + 1, out failure) : null;
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (next == null)
        {
            string message = dev.SourcePaths(failure);
            Console.Error.WriteLine($"JS_GAME_RELOAD_FAILED (the previous page keeps running): {message}");
            if (JsGame.Hint(message) is { } hint) { Console.Error.WriteLine(hint); message += "\n" + hint; } // engine dev iterate and status show it too
            dev.Report(false, generation, ms, message, changed);
            return;
        }
        var old = js; js = next;
        old.Dispose();
        gamepads.Loaded(); storage.Flush();
        window.RequestPointerLock(false); // J23: a new page starts unlocked, as after a navigation, and not in fullscreen
        if (window.Fullscreen) window.RequestFullscreen(false);
        window.RequestTextInput("cancel"); window.RequestTextInput("off");
        media?.Dispose(); media = loadedMedia; audio?.Dispose(); audio = loadedAudio;
        uiForce = true; current = placeholder; uiLayer = null;
        Guard(() => js.Resize(CssWidth, CssHeight, dpr));
        Console.WriteLine($"JS_GAME_RELOADED generation={generation} load={ms:F0} ms ({string.Join(", ", changed)})");
        dev.Report(true, generation, ms, null, changed, loadNotices);
    }

    // The frame in flight may be one that failed: it is reported, and the edit that repairs the page still loads.
    private void EndLastFrame()
    {
        try { present.Wait(); }
        catch (Exception e) { Console.Error.WriteLine("JS_GAME_FRAME_FAILED: " + dev.SourcePaths(e.Message)); }
        EndPresent();
    }

    private void DevCapture(JsDevCapture request)
    {
        EndLastFrame();
        try
        {
            if (uiLayer != null) CaptureWindow(request.Png, (int)context.Frame, 0);
            else Submit(js.CallFrame("capture", request.Png), false);
            EndPresent();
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

    private Dictionary<string, object> PipelineCache()
    {
        DriverPipelineCacheObservation c = null;
        present.Invoke(() => c = renderer.DriverPipelineCacheObservation());
        return new() { ["enabled"] = c.Enabled, ["loadedBytes"] = c.LoadedBytes, ["rejected"] = c.Rejected, ["diagnostic"] = c.Diagnostic ?? "" };
    }

    private string Summary(Dictionary<string, object> extra)
    {
        var o = new Dictionary<string, object>
        {
            ["runtime"] = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ["output"] = $"{presenter.OutputExtent.Width}x{presenter.OutputExtent.Height}", ["devicePixelRatio"] = dpr, ["presentPath"] = args.PresentPath.ToString(), ["presentPathFallback"] = presentPathFallback ?? "", ["powerThrottling"] = args.PowerThrottling,
            ["draws"] = backend.Draws, ["pipelines"] = backend.PipelinesCreated, ["pipelineCreateMs"] = backend.PipelineCreateMilliseconds, ["pipelineList"] = backend.PipelineListSummary, ["pipelineParts"] = backend.PipelinePartsSummary, ["pipelineCache"] = PipelineCache(), ["shadersCompiled"] = backend.ShadersCompiled, ["shaderPackage"] = backend.ShaderPackageSummary(), ["unfusedArithmetic"] = backend.UnfusedArithmetic,
            ["unsupported"] = backend.Unsupported(), ["linkNotes"] = backend.LinkNotes.Order().ToArray(), ["contextResets"] = backend.ContextResets, ["backendMemoryBytes"] = backend.LedgerBytes,
            ["page"] = JsonDocument.Parse(js.Call("finish")).RootElement,
        };
        if (audio?.Stats() is { } a) o["audio"] = a; if (media?.Stats() is { } m) o["media"] = m;
        if (backend.SharedTargetMemory is { Targets: > 0 } st) o["discardedTargets"] = new Dictionary<string, object> { ["targets"] = st.Targets, ["ownBytes"] = st.OwnBytes, ["bytes"] = st.Bytes, ["transient"] = st.Transient };
        // J23: the page's Workers, when it started any.
        if (js.WorkerStats() is { } ws && JsonDocument.Parse(ws).RootElement is var w && w.GetProperty("started").GetInt32() > 0) o["workers"] = w;
        foreach (var (k, v) in extra) o[k] = v;
        return JsonSerializer.Serialize(o, JsGameJson.Default.DictionaryStringObject);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);

    public void Dispose()
    {
        gamepads?.StopVibration();
        tickThread?.Dispose();
        try { present.Invoke(() => { if (window.IsOpen) presenter.EndPresent(); }); } catch { }
        // Each by itself: after a lost device the saves are still written and the rest is let go. The first failure is thrown at the end.
        Exception first = null;
        void Close(Action part) { try { part(); } catch (Exception e) { if (first == null) first = e; else Console.Error.WriteLine("JS_GAME_CLOSE: " + e.Message); } }
        Close(() => present.Invoke(() => { window.BeforeClose = null; presenter?.Dispose(); })); Close(() => present.Invoke(() => renderer?.Dispose()));
        Close(() => js?.Dispose());
        Close(storage.Dispose); Close(sessionStorage.Dispose);
        Close(() => media?.Dispose()); Close(() => loadedMedia?.Dispose()); Close(() => audio?.Dispose()); Close(() => loadedAudio?.Dispose());
        Close(() => backend?.DisposeCompiler());
        Close(() => dev?.Dispose());
        Close(() => OnWindowThread(window.Dispose));
        Close(present.Dispose);
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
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
    public bool Collect { get; set; }
    public bool Ui { get; set; }
    public uint Seed { get; set; }
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[System.Text.Json.Serialization.JsonSerializable(typeof(JsGameConfig))]
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, object>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, double>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(JsonElement))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(int[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(uint))]
[System.Text.Json.Serialization.JsonSerializable(typeof(ulong))]
[System.Text.Json.Serialization.JsonSerializable(typeof(int))]
[System.Text.Json.Serialization.JsonSerializable(typeof(long))]
[System.Text.Json.Serialization.JsonSerializable(typeof(double))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
[System.Text.Json.Serialization.JsonSerializable(typeof(bool))]
[System.Text.Json.Serialization.JsonSerializable(typeof(JsDevStatus))]
[System.Text.Json.Serialization.JsonSerializable(typeof(JsComputeResult))]
[System.Text.Json.Serialization.JsonSerializable(typeof(JsPackagesResult))]
internal sealed partial class JsGameJson : System.Text.Json.Serialization.JsonSerializerContext { }

/// <summary>J17b: the thread that runs <see cref="JsGameOptions.Step"/>. One step at a time: Start, then Wait on the main
/// thread. Kernel events (as FastJobs): Set and WaitOne allocate nothing. The time and the managed bytes of the last step
/// are measured on this thread.</summary>
internal sealed class JsTickThread : IDisposable
{
    private readonly Thread thread;
    private readonly AutoResetEvent go = new(false), done = new(false);
    private readonly Action<JsGameContext> step;
    private readonly JsGameContext context;
    private Exception error;
    private volatile bool stopping;
    private bool disposed;
    public double LastMs;
    public long LastBytes;

    public JsTickThread(Action<JsGameContext> step, JsGameContext context)
    {
        this.step = step; this.context = context;
        thread = new Thread(Loop) { IsBackground = true, Name = "js-game-tick" };
        thread.Start();
    }

    public void Start() => go.Set();

    /// <summary>Waits for the step Start began; an exception of the step is thrown here.</summary>
    public void Wait()
    {
        done.WaitOne();
        if (error is { } e) { error = null; System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e).Throw(); }
    }

    private void Loop()
    {
        while (true)
        {
            go.WaitOne();
            if (stopping) return;
            long a0 = GC.GetAllocatedBytesForCurrentThread(), t0 = Stopwatch.GetTimestamp();
            try { step(context); }
            catch (Exception e) { error = e; }
            LastMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            LastBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            done.Set();
        }
    }

    /// <summary>Lets a running step finish, then stops the thread.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stopping = true;
        go.Set();
        thread.Join();
        go.Dispose(); done.Dispose();
    }
}

/// <summary>J18: an addition to every JS game page, registered before <see cref="JsGame.Run"/> (Engine.Js.Offload registers
/// one from a game's generated code). <see cref="Setup"/> runs on every load (also a development reload) before the page's
/// scripts; <see cref="Finish"/> after a capture or a stats run, with the summary JSON to add to.</summary>
public interface IJsPageExtension
{
    void Setup(JsPageExtensionContext context);
    /// <returns>false when a check of the extension failed (the capture then exits with 1).</returns>
    bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary);
}

/// <summary>Where a page extension runs: the page's global object, the product folder, the page file, the mode and the
/// --offload-&lt;key&gt; &lt;value&gt; arguments (key without "--").</summary>
public sealed class JsPageExtensionContext(JSValue global, string root, string html, bool development, bool deterministic, int generation, IReadOnlyDictionary<string, string> options, List<string> notices = null)
{
    /// <summary>Warnings for the developer (also print them): a development session shows them in its status after the load.</summary>
    public List<string> Notices { get; } = notices ?? [];
    public JSValue Global { get; } = global;
    public string Root { get; } = root;
    public string Html { get; } = html;
    public bool Development { get; } = development;
    public bool Deterministic { get; } = deterministic;
    public int Generation { get; } = generation;
    public IReadOnlyDictionary<string, string> Options { get; } = options;
}

/// <summary>The registered page extensions (in registration order).</summary>
public static class JsPageExtensions
{
    private static readonly List<IJsPageExtension> list = [new JsInstances(), new JsPoses(), new JsRagdolls(), new JsCloths(), new JsFractures(), new JsBounce(), new JsPlugins()];
    internal static IReadOnlyList<IJsPageExtension> All => list;
    public static void Add(IJsPageExtension extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        if (!list.Contains(extension)) list.Add(extension);
    }
}
