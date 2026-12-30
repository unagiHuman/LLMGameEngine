using System.Text.Json;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using Microsoft.JavaScript.NodeApi;
using PointerSample = Engine.Gameplay.PointerSample;

namespace Engine.Js.Game;

/// <summary>A game's files and hooks for <see cref="JsScreenGame"/>.</summary>
public sealed record JsScreenGameOptions
{
    /// <summary>The packed game (eng/ios/build-js-game-package.sh): page.bundle.js, shaders.pkg, src/, js/ and shaders/.</summary>
    public string Folder { get; init; }
#if ENGINE_ANDROID
    public bool StartAudioAllowed { get; init; } = true;
#endif
#if ENGINE_ANDROID_DIAGNOSTICS
    public bool TestWithoutGraphics { get; init; }
#endif
    /// <summary>Pixels the game draws per CSS pixel (a point on iPhone), never more than the screen has. The image is enlarged to the
    /// screen's pixels, evenly or by <see cref="JsGameOptions.Upscale"/> (in <see cref="Game"/>); with the latter the visible HTML has all the screen's pixels.</summary>
    public double PixelRatio { get; init; } = 2;
    /// <summary>More than 0: when the GPU makes frames late, the page draws fewer pixels, down to this many per CSS pixel, and more again
    /// when there is room (<see cref="JsResolution"/>). The page learns it as in a browser: devicePixelRatio changes and a resize event
    /// comes; its handler calls renderer.setPixelRatio(devicePixelRatio). The visible HTML keeps its full resolution.</summary>
    public double LeastPixelRatio { get; init; }
    /// <summary>The page's location.search, with its "?".</summary>
    public string Query { get; init; } = "";
    /// <summary>Where the page's localStorage is saved (<see cref="JsStorage"/>); null, or with <see cref="FixedSteps"/>: it starts empty and is gone with the game.</summary>
    public string StorageFolder { get; init; }
    /// <summary>Checks: the page's clock is the frame count (60 a second) and its sound renders into no device.</summary>
    public bool FixedSteps { get; init; }
    /// <summary>One long frame leaves an extra image waiting for the display, and it never leaves by itself while the game keeps the
    /// display's pace: every later frame waits and touches show one image later. true: skip one frame when that wait lasts.</summary>
    public bool CatchUp { get; init; } = true;
    /// <summary>On the developer's machine: remember the pipelines for <see cref="JsScreenGame.WritePipelineList"/>.</summary>
    public bool RecordPipelines { get; init; }
    /// <summary>Diagnostics: <see cref="JsScreenGame.PassTimes"/> gets the GPU time of each pass. The measuring itself slows the GPU.</summary>
    public bool PassTimes { get; init; }
    /// <summary>The page file, HtmlUi and the C# simulation hooks. Step runs on the calling thread between Tick and AfterStep.</summary>
    public JsGameOptions Game { get; init; } = new();
}

/// <summary>A JS game on a CAMetalLayer that belongs to someone else (an iPhone app): no window, no command line, the page on
/// JavaScriptCore from one packed file, shaders already translated. The owner calls every method on one thread; the renderer
/// and the presenter live on a thread of their own, which draws frame N while the page writes frame N+1.</summary>
public sealed class JsScreenGame : IDisposable
{
    private readonly JsScreenGameOptions options;
    private readonly WebGl2Backend backend;
    private readonly JsPresentThread present = new();
    private readonly RenderSceneFrame placeholder = JsGameHost.Placeholder();
    private readonly JsHtmlUi ui = new() { Note = n => Console.WriteLine("warn: " + n) };
    private readonly JsGameContext context = new();
    private readonly Action presentFrame;
    private ForwardRenderer renderer;
    private ForwardWindowPresenter presenter;
    private JsWebGl2Host js;
    private Audio.WebAudioHost audio;
    private JsStorage storage, sessionStorage;
    private RenderSceneFrame current, frameScene;
    private bool frameWait, uiForce = true, disposed;
    private double scale, lastTick, clock;
    private int width, height;

    /// <param name="layer">The CAMetalLayer. It must stay until <see cref="Dispose"/>.</param>
    /// <param name="width">Width in the layer's pixels.</param>
    /// <param name="height">Height in the layer's pixels.</param>
    /// <param name="scale">The layer's pixels per CSS pixel (contentsScale).</param>
    public JsScreenGame(nint layer, int width, int height, double scale, JsScreenGameOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); ArgumentNullException.ThrowIfNull(options.Folder);
        this.options = options; this.width = width; this.height = height; this.scale = scale;
        string root = Path.GetFullPath(options.Folder), html = Path.Combine(root, options.Game.Html);
        if (!File.Exists(html)) throw new JsGameException("JS_GAME_HTML_MISSING: " + html);
        CollectDropped();
        JsWebGl2Host.AppRoot = root;
#if ENGINE_ANDROID
        JsWebGl2Host.Bundle = null; // libnode resolves the game's own modules from the unpacked tree.
#else
        JsWebGl2Host.Bundle = Path.Combine(root, "page.bundle.js");
#endif
        backend = new WebGl2Backend(new WebGl2BackendOptions { CanvasWidth = 300, CanvasHeight = 150, DrawsWholeFrame = true, Upscale = options.Game.Upscale, UpscaleSharpness = options.Game.UpscaleSharpness, PassTimestamps = options.PassTimes, ShaderPackage = Path.Combine(root, "shaders.pkg"), PipelineList = Path.Combine(root, "pipelines.txt"), OutputHeight = Output(height), RecordPipelines = options.RecordPipelines });
        current = placeholder; presentFrame = PresentFrame;
        try
        {
#if ENGINE_ANDROID_DIAGNOSTICS
            if (!options.TestWithoutGraphics)
#endif
            present.Invoke(() =>
            {
                renderer = ForwardRenderer.CreateWindowRenderer(JsGameHost.Shaders(root), Output(width), Output(height), backend, WindowPresentPath.RendererDevice);
                presenter = renderer.CreateWindowPresenter(layer, RenderPresentMode.Fifo, WindowOutputSize.FollowClient, OutputScale);
            });
            Load(root, html);
            if (options.LeastPixelRatio > 0 && !options.FixedSteps && options.LeastPixelRatio < Ratio) resolution = new(options.LeastPixelRatio, Ratio);
        }
        catch { Dispose(); throw; }
    }

    // A dropped page is hundreds of MiB of C# objects, some only free after their finalizers. The collector alone lets them stay
    // beside the next page's, and an iPhone's memory for one app is limited: the next page can end with "Insufficient memory".
    private static int dropped;
    private static void CollectDropped()
    {
        if (Interlocked.Exchange(ref dropped, 0) == 0) return;
        for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        GC.Collect();
    }

    private double Ratio => Math.Min(options.PixelRatio, scale);
    private JsResolution resolution;
    private int resolutionCheck, canvasBefore;
    /// <summary>window.devicePixelRatio now: less than the game's own ratio while <see cref="JsScreenGameOptions.LeastPixelRatio"/> saves GPU time.</summary>
    public double PagePixelRatio => resolution?.Ratio ?? Ratio;
    // With an upscaler the engine's output has the screen's pixels and the canvas is enlarged into it.
    private double OutputRatio => options.Game.Upscale != CanvasUpscale.Linear ? scale : Ratio;
    private double OutputScale => OutputRatio / scale;
    private int Output(int pixels) => (int)Math.Round(pixels * OutputScale, MidpointRounding.AwayFromZero);
    private int CssWidth => (int)Math.Round(width / scale, MidpointRounding.AwayFromZero);
    private int CssHeight => (int)Math.Round(height / scale, MidpointRounding.AwayFromZero);
    /// <summary>The size of the picture before the display: what the page draws at <see cref="JsScreenGameOptions.PixelRatio"/>, with
    /// <see cref="JsGameOptions.Upscale"/> the screen's.</summary>
    public (int Width, int Height) RenderSize => (Output(width), Output(height));
    public long Frames => context.Frame;
    /// <summary>The page's errors so far (console.error and uncaught exceptions).</summary>
    public int Errors => int.Parse(js.Call("errorCount"), System.Globalization.CultureInfo.InvariantCulture);
    public int Draws => backend.Draws;
    /// <summary>With <see cref="JsScreenGameOptions.RecordPipelines"/>: writes the pipelines used so far. As pipelines.txt in the packed game they
    /// are made on several threads from the app's start on, while the page loads, instead of one by one when they are first drawn with. Returns how many are in the list.</summary>
    public int WritePipelineList(string path) { present.Wait(); return backend.WritePipelineList(path); }
    /// <summary>What came of the packed game's pipelines.txt so far, null without one.</summary>
    public string PipelineListSummary => backend.PipelineListSummary;
    /// <summary>The page's animation frame alone (JavaScript with its gl calls), last frame, ms.</summary>
    public double ScriptMilliseconds { get; private set; }
    /// <summary>The game's own C# before the page's frame (Tick, Step, AfterStep, BeforeFrame), last frame, ms.</summary>
    public double HookMilliseconds { get; private set; }
    /// <summary>How long the last frame waited for the previous image to reach the display, ms.</summary>
    public double WaitMilliseconds { get; private set; }
    /// <summary>GPU milliseconds of each pass of a recent frame, in order (<see cref="JsScreenGameOptions.PassTimes"/>).</summary>
    public IReadOnlyList<KeyValuePair<string, double>> PassTimes { get; private set; } = [];
    /// <summary>Simulation steps left out because the steps themselves take longer than the time they stand for.</summary>
    public long DroppedSteps { get; private set; }
    /// <summary>Frames left out to empty the display's queue (<see cref="JsScreenGameOptions.CatchUp"/>).</summary>
    public int SkippedFrames { get; private set; }
    private readonly List<PointerSample> held = [];
    private int waited, sinceSkip, patience = MinimumPatience;
    private const int MinimumPatience = 30, MaximumPatience = 3600;
    /// <summary>GPU time of the page's drawing in a recent finished frame, ms (0: not known yet).</summary>
    public double GpuMilliseconds { get; private set; }
    private readonly Queue<WebGl2CommandFrame> recent = new();
    /// <summary>Frames of sound given to the device so far.</summary>
    public long SoundFrames => audio?.DeviceFrames ?? 0;

    private JsPageExtensionContext Extension(JSValue global) => new(global, folder, page, false, options.FixedSteps, 1, new Dictionary<string, string>());
    private void Load(string root, string html)
    {
        (folder, page) = (root, html);
        string config = JsonSerializer.Serialize(new JsGameConfig
        {
            Html = File.ReadAllText(html), Url = new Uri(html).AbsoluteUri + options.Query, Width = CssWidth, Height = CssHeight, DevicePixelRatio = Ratio,
            RealTime = !options.FixedSteps, Ui = options.Game.HtmlUi, Seed = options.FixedSteps ? 1u : 0u,
        }, JsGameJson.Default.JsGameConfig);
#if ENGINE_ANDROID
        string node = JsWebGl2Host.LibNodeFileName;
#else
        string node = null;
#endif
        js = new JsWebGl2Host(backend, Submit, node, ringParts: 2, partBytes: 2 << 20) { LoadTimeout = TimeSpan.FromMinutes(5) };
        audio = new Audio.WebAudioHost(options.FixedSteps); storage = new JsStorage(options.FixedSteps ? null : options.StorageFolder); sessionStorage = new JsStorage(null);
#if ENGINE_ANDROID
        SoundAllowed(options.StartAudioAllowed);
#endif
        try
        {
            js.Run(Path.Combine(root, "js", "engine", "game.js"), g =>
            {
                g["__gameConfig"] = config;
                g["__audio"] = audio.Bind(); g["__storage"] = storage.Bind(); g["__sessionStorage"] = sessionStorage.Bind();
                if (options.Game.HtmlUi) g["__uiMeasure"] = JSValue.CreateFunction("uiMeasure", a => JSValue.CreateStringUtf16(JsHtmlUi.Measure((string)a[0], a[1].GetValueDouble(), a[2].GetValueInt32(), a.Length > 3 ? a[3].GetValueInt32() : 0)));
#if ENGINE_ANDROID
                // game.js uses performance.now() for requestAnimationFrame. Freeze the same
                // clock for games that also sample it themselves (e.g. THREE.Clock).
                g["__holdPageClock"] = JSValue.RunScript("""
                    (() => {
                        const now = performance.now.bind(performance);
                        let stopped = null, elapsed = 0;
                        Object.defineProperty(performance, 'now', {
                            configurable: true, writable: true, value: () => (stopped ?? now()) - elapsed
                        });
                        return hold => {
                            if (hold) stopped ??= now();
                            else if (stopped !== null) { elapsed += now() - stopped; stopped = null; }
                        };
                    })()
                    """);
                if (options.Game.HtmlUi) g["__uiAdvances"] = JSValue.CreateFunction("uiAdvances", a => JSValue.CreateStringUtf16(JsHtmlUi.Advances((string)a[0], a[1].GetValueDouble(), a[2].GetValueInt32(), a.Length > 3 ? a[3].GetValueInt32() : 0)));
#endif
                if (options.Game.HtmlUi) g["__uiImage"] = JSValue.CreateFunction("uiImage", ui.Image);
                foreach (var x in JsPageExtensions.All) x.Setup(Extension(g));
                if (options.Game.Setup is { } setup) { context.Enter(g); try { setup(context); } finally { context.Leave(); } }
            });
        }
        catch (InvalidOperationException e) { PrintLogs(); throw new JsGameException("JS_GAME_LOAD_FAILED: " + e.Message); }
        PrintLogs();
    }

    /// <summary>One displayed frame. Pointers are in the layer's pixels; seconds since the last frame (0 after a start or a pause).</summary>
    public void Frame(IReadOnlyList<PointerSample> pointers, double seconds)
    {
        AdaptResolution(seconds);
        if (Behind()) { held.AddRange(pointers); heldSeconds += seconds; return; }
        if (held.Count > 0) { held.AddRange(pointers); pointers = [.. held]; held.Clear(); }
        seconds += heldSeconds; heldSeconds = 0;
        foreach (var p in pointers)
            Guard(() => { var at = p with { Position = p.Position / (float)scale }; if (p.Pointer.Source == InputSource.Touch) js.Touch(at); else js.Pointer(at); });
        Guard(js.RunMicrotasks);
        var game = options.Game; double tick = 1.0 / Math.Max(1, game.TicksPerSecond);
        clock += options.FixedSteps ? 1.0 / 60 : Math.Clamp(seconds, 0, .25);
        bool ticks = game.Tick != null || game.Step != null; long hooks = System.Diagnostics.Stopwatch.GetTimestamp();
        while (ticks && clock - lastTick >= tick - 1e-9)
        {
            game.Tick?.Invoke(context); game.Step?.Invoke(context); game.AfterStep?.Invoke(context); context.Tick++; lastTick += tick;
            // Steps slower than real time: catching up would make the next frame later still. The game runs slower instead.
            if (!options.FixedSteps && System.Diagnostics.Stopwatch.GetElapsedTime(hooks).TotalSeconds > tick && clock - lastTick >= tick) { DroppedSteps += (long)((clock - lastTick) / tick); lastTick = clock; }
        }
        game.BeforeFrame?.Invoke(context, ticks ? Math.Clamp((clock - lastTick) / tick, 0, 1) : 1);
        HookMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(hooks).TotalMilliseconds;
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        var words = js.CallFrame("frame", context.Frame * 1000.0 / 60, (int)context.Frame);
        ScriptMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        UpdateUi(); Submit(words, false); js.RunEventLoop(); context.Frame++;
        if (options.FixedSteps) audio.Step(1 / 60.0);
        PrintLogs();
    }

    private void AdaptResolution(double seconds)
    {
        if (resolution == null) return;
        if (resolutionCheck > 0 && --resolutionCheck == 0 && CanvasWidth() == canvasBefore)
        {
            Console.WriteLine("warn: JS_SCREEN_RESOLUTION_IGNORED: the page draws as many pixels as before devicePixelRatio changed. Call renderer.setPixelRatio(devicePixelRatio) and renderer.setSize(innerWidth, innerHeight) in its resize handler. LeastPixelRatio is off now.");
            resolution = null; Guard(() => js.Resize(CssWidth, CssHeight, Ratio)); return;
        }
        if (!resolution.Frame(seconds, GpuMilliseconds)) return;
        canvasBefore = CanvasWidth(); resolutionCheck = 3; // some pages change their size in the next frame
        Guard(() => js.Resize(CssWidth, CssHeight, resolution.Ratio));
    }
    private int CanvasWidth() => int.Parse(js.Call("canvasWidth"), System.Globalization.CultureInfo.InvariantCulture);
    private double heldSeconds; private string folder, page;
    // The wait lasted for half a second. A skip that did not help (the GPU itself is late) makes the next try wait twice as long.
    private bool Behind()
    {
        sinceSkip++;
        waited = WaitMilliseconds > 5 ? waited + 1 : 0;
        if (!options.CatchUp || options.FixedSteps || waited < patience) return false;
        patience = SkippedFrames > 0 && sinceSkip < patience + 60 ? Math.Min(patience * 2, MaximumPatience) : MinimumPatience;
        waited = sinceSkip = 0; SkippedFrames++; WaitMilliseconds = 0; return true;
    }

    /// <summary>Runs C# that works with the page's script values (JSValue), between two frames.</summary>
    public T InPage<T>(Func<T> work) { ArgumentNullException.ThrowIfNull(work); return js.InScope(work); }

    /// <summary>The next page frame as RGBA (top row first) at <see cref="RenderSize"/>: the canvas with the visible HTML.</summary>
    public byte[] Capture()
    {
        var words = js.CallFrame("frame", context.Frame * 1000.0 / 60, (int)context.Frame); UpdateUi(); var scene = current;
        var rgba = present.Invoke(() => { presenter.EndPresent(); backend.Enqueue(words); presenter.Present(scene, captureDiagnostic: true); return presenter.CaptureDiagnosticRgba(); });
        js.RunEventLoop(); context.Frame++; PrintLogs();
        return rgba;
    }

    /// <summary>The layer changed its size or scale. The page keeps running and gets a resize event.</summary>
    public void Resize(int width, int height, double scale)
    {
#if ENGINE_ANDROID
        UpdateAndroidSurface(0, width, height, scale);
    }

    /// <summary>After Suspend, return the old display to Android. The page and renderer stay alive.</summary>
    public void DetachAndroidSurface() => present.Invoke(() => presenter?.DetachAndroidSurface());

    /// <summary>Bind the new display on the render thread before running any JS resize handler.</summary>
    public void AttachAndroidSurface(nint window, int width, int height, double scale)
    {
        if (window == 0) throw new ArgumentException("ANDROID_WINDOW", nameof(window));
        UpdateAndroidSurface(window, width, height, scale);
    }

    private void UpdateAndroidSurface(nint window, int width, int height, double scale)
    {
        bool changed = this.width != width || this.height != height || this.scale != scale;
        this.width = width; this.height = height; this.scale = scale;
        present.Invoke(() =>
        {
            if (window != 0) presenter?.AttachAndroidSurface(window, (uint)width, (uint)height, OutputScale);
            else presenter?.ResizeAndroidSurface((uint)width, (uint)height, OutputScale);
        });
        if (!changed) return;
#else
        if (scale != this.scale) throw new JsGameException("JS_SCREEN_SCALE: the layer's pixels per point cannot change while the game runs");
        this.width = width; this.height = height;
        present.Invoke(() => presenter?.Resize((uint)width, (uint)height));
#endif
        uiForce = true; Guard(() => js.Resize(CssWidth, CssHeight, PagePixelRatio));
    }

    /// <summary>Before the app loses the screen: the page gets blur, its localStorage is written (the system may end the app without a word), and all GPU work is finished when this returns.</summary>
    public void Suspend()
    {
        held.Clear(); heldSeconds = 0; waited = sinceSkip = 0; patience = MinimumPatience; WaitMilliseconds = 0; // fingers and time of before the pause
        backend.HoldPipelineList(true);
#if ENGINE_ANDROID
        js.Call("__holdPageClock", 1);
#endif
        Guard(() => { js.Touch(new(0, new(InputSource.Touch, "touch0"), PointerEventKind.CancelAll, default)); js.Focus(false); js.RunEventLoop(); });
        PrintLogs(); storage.Flush();
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        if (presenter != null) present.Invoke(presenter.DiscardForPause);
        if (System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds is > 500 and var ms) Console.WriteLine($"warn: JS_SCREEN_PAUSE_SLOW: the GPU needed {ms:F0} ms to finish");
    }
    /// <summary>The app is back; the page gets focus.</summary>
    public void Resume()
    {
        backend.HoldPipelineList(false);
#if ENGINE_ANDROID
        js.Call("__holdPageClock", 0);
#endif
        Guard(() => { js.Focus(true); js.RunEventLoop(); });
    }
    /// <summary>Stops or restarts the device's sound; the page's audio time waits meanwhile.</summary>
    public void SoundAllowed(bool allowed) { int status = audio?.Hold(!allowed) ?? 0; if (status != 0) Console.WriteLine("JS_AUDIO_HOLD " + status); }
    /// <summary>The system's sound service restarted: open the device again for the same sound.</summary>
    public void SoundLost() => audio?.Reopen();

    private void Submit(WebGl2CommandFrame frame, bool wait)
    {
#if ENGINE_ANDROID_DIAGNOSTICS
        // The diagnostic-only path has no presentation device. Never fake a successful readback.
        if (options.TestWithoutGraphics)
        {
            if (wait) throw new NotSupportedException("ANDROID_DIAGNOSTIC_GPU_READBACK");
            return;
        }
#endif
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        present.Wait(); // the previous frame: its ring part is free after this
        WaitMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        recent.Enqueue(frame); if (recent.Count > 4 && recent.Dequeue() is { GpuMilliseconds: > 0 } done) { GpuMilliseconds = done.GpuMilliseconds; PassTimes = done.GpuSections; }
        backend.Enqueue(frame); frameScene = current; frameWait = wait;
        present.Begin(presentFrame);
        if (wait) present.Wait();
    }
    private void PresentFrame() { presenter.BeginPresent(frameScene); if (frameWait) presenter.EndPresent(); }

    private void UpdateUi()
    {
        if (!options.Game.HtmlUi) return;
        string json = js.Call("uiTake", uiForce); uiForce = false;
        if (json != null) { var (w, h) = RenderSize; current = placeholder.WithOverlay(ui.Build(json, w, h, OutputRatio)); }
    }
    private void PrintLogs()
    {
        string json; try { json = js.Call("takeLogs"); } catch (JSException) { return; } // the page failed before it had one
        if (json is null or "[]") return;
        using var log = JsonDocument.Parse(json);
        foreach (var e in log.RootElement.EnumerateArray())
            Console.WriteLine((e.GetProperty("level").GetString() is var level && level is "log" or "info" ? "" : level + ": ") + e.GetProperty("text").GetString());
    }
    private static void Guard(Action a) { try { a(); } catch (JSException e) { Console.WriteLine("JS_GAME_EVENT_FAILED: " + e.Message); } }

    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try { present.Invoke(() => presenter?.EndPresent()); } catch (Exception e) { Console.WriteLine("JS_SCREEN_LAST_FRAME: " + e.Message); }
        // Each by itself: after a lost device the rest is still let go.
        Close(() => present.Invoke(() => presenter?.Dispose())); Close(() => present.Invoke(() => renderer?.Dispose()));
        // As JsGame does at its end: extensions let go of what they hold of the page.
        if (js != null && folder != null) foreach (var x in JsPageExtensions.All) try { js.InScope(() => x.Finish(Extension(JSValue.Global), [])); } catch (Exception e) { Console.WriteLine("JS_SCREEN_EXTENSION: " + e.Message); }
        Close(() => js?.Dispose()); Close(() => storage?.Dispose()); Close(() => sessionStorage?.Dispose()); Close(() => audio?.Dispose()); Close(backend.DisposeCompiler); Close(present.Dispose);
        Volatile.Write(ref dropped, 1);
    }
    private static void Close(Action part) { try { part(); } catch (Exception e) { Console.WriteLine("JS_SCREEN_CLOSE: " + e.Message); } }
}
