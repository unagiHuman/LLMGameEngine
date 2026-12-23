using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Js;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using Microsoft.JavaScript.NodeApi;

namespace Samples.ThreeJs;

/// <summary>How a sample run is set up (from the command line flags).</summary>
internal sealed class SessionOptions
{
    public int Scenario = 1;
    public bool Visible, FlipY, Orbit;
    public RenderPresentMode Present = RenderPresentMode.Fifo;
    /// <summary>GPU2: render thread with two GPU frame slots. Default GPU1 (the template's default): owner-thread renderer.</summary>
    public bool Gpu2;
    /// <summary>J3 shape: the engine Forward pass runs and the canvas is copied over the output.</summary>
    public bool CopyCanvas;
    /// <summary>No recorder and no JS: the engine's placeholder scene only (pacing baseline).</summary>
    public bool Baseline;
    /// <summary>Engine output and window client size.</summary>
    public int Width = Program.W, Height = Program.H;
    public string PipelineCacheDirectory, SpirvCacheDirectory;
    public long SpirvCacheMaxBytes = SpirvDiskCache.DefaultMaxBytes;
    public GpuFrameStatistics GpuStatistics;
    /// <summary>Page mode (J4): a game folder whose src/shell.html and src/index.js run unchanged; the URL query.</summary>
    public string PageDir, PageQuery = "";
    /// <summary>J9b-2: PageDir is an .html file whose own scripts run (import map, module scripts); a harness module imported
    /// first; exceptions in animation frame callbacks reported as console errors (the other callbacks still run).</summary>
    public string Preload;
    public bool ReportErrors;
    /// <summary>requestAnimationFrame receives performance.now() (a browser's frame time) instead of frame * 1000/60.</summary>
    public bool RealTime;
    /// <summary>Diagnostic: a PNG that WebGL receives instead of the page's 2D canvas pixels (same size).</summary>
    public string AtlasFrom;
    /// <summary>J5: another entry module under js/ (the canvas is then the output size) and extra globals before it loads.</summary>
    public string Entry;
    public Action<JSValue> Globals;
    /// <summary>J6 diagnostics: GPU timestamps per section (WebGl2BackendOptions.PassTimestamps).</summary>
    public bool PassTimestamps, DrawTimestamps;
    /// <summary>J21 diagnostics: the record time by part (WebGl2BackendOptions.RecordBreakdown).</summary>
    public bool RecordBreakdown;
    /// <summary>J7: GPU1 window presentation on a second device (default) or on the renderer's own device.</summary>
    public WindowPresentPath PresentPath = WindowPresentPath.SeparateDevice;
    /// <summary>The GPU1 presenter accepts SetPresentMode (CreateWindowPresenter enableDynamicPresentModes).</summary>
    public bool DynamicPresentModes;
    /// <summary>J7: the engine output follows the window client (WindowOutputSize.FollowClient); Dpr is a diagnostic
    /// device pixel ratio override (output = client x Dpr, devicePixelRatio = window DPI / 96 x Dpr).</summary>
    public bool FollowWindow;
    public double Dpr = 1;

    public static SessionOptions Parse(IEnumerable<string> args, SessionOptions o = null)
    {
        o ??= new SessionOptions();
        var a = args.ToList();
        for (int i = 0; i < a.Count; i++)
            switch (a[i])
            {
                case "--gpu2": o.Gpu2 = true; break;
                case "--node-args": Engine.Js.JsWebGl2Host.NodeArgs = a[++i].Split(' ', StringSplitOptions.RemoveEmptyEntries); break; // J20: e.g. "--trace-opt --trace-deopt"
                case "--double-slot-wait": ThreeJsSession.DoubleSlotWait = true; break;
                case "--gpu1": o.Gpu2 = false; break;
                case "--copy": o.CopyCanvas = true; if (o.Width < 960) (o.Width, o.Height) = (Program.OW, Program.OH); break;
                case "--baseline": o.Baseline = true; break;
                case "--immediate": o.Present = RenderPresentMode.Immediate; break;
                case "--mailbox": o.Present = RenderPresentMode.Mailbox; break;
                case "--present-path": o.PresentPath = Enum.Parse<WindowPresentPath>(a[++i], ignoreCase: true); break;
                case "--follow-window": o.FollowWindow = true; break;
                case "--dpr": o.Dpr = double.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--pass-timestamps": o.PassTimestamps = true; break;
                case "--draw-timestamps": o.PassTimestamps = o.DrawTimestamps = true; break;
                case "--record-breakdown": o.RecordBreakdown = true; break;
                case "--size": { var wh = a[++i].Split('x'); o.Width = int.Parse(wh[0]); o.Height = int.Parse(wh[1]); break; }
                case "--pipeline-cache": o.PipelineCacheDirectory = a[++i]; break;
                case "--spirv-cache": o.SpirvCacheDirectory = a[++i]; break;
                case "--spirv-cache-max": o.SpirvCacheMaxBytes = long.Parse(a[++i]); break;
                case "--atlas-from": o.AtlasFrom = Path.GetFullPath(a[++i]); break;
            }
        return o;
    }
    public string Describe() => $"{(Gpu2 ? "GPU2" : "GPU1")}{(PresentPath != WindowPresentPath.SeparateDevice ? " " + PresentPath : "")}{(FollowWindow ? $" follow-window(dpr x{Dpr})" : "")} {(Baseline ? "baseline (no recorder)" : CopyCanvas ? "copy (J3 shape)" : "whole frame")} {Width}x{Height}";
}

/// <summary>One window + engine presenter (GPU1 or GPU2) + WebGL2 backend + three.js host.</summary>
internal sealed class ThreeJsSession : IDisposable
{
    public GameWindow Window { get; }
    public WebGl2Backend Backend { get; }
    public JsWebGl2Host Js { get; }
    public SessionOptions Options { get; }
    public RenderThreadWindowPresenter Threaded { get; private set; }
    public ForwardRenderer Renderer { get; private set; }
    public ForwardWindowPresenter Synchronous { get; private set; }
    public bool DrainEachFrame { get; init; }
    public string PresentMode { get; private set; }
    public double ScriptLoadMs { get; }
    public double ScriptLoadedMs { get; }
    private readonly ForwardFrameInput input;
    private readonly RenderSceneFrame sceneFrame;
    private readonly float[] matrices;
    private readonly int mode;

    public ThreeJsSession(SessionOptions o)
    {
        Options = o; mode = o.Scenario;
        Window = new GameWindow(new InputActionMap([new InputActionBinding("close", InputSource.Keyboard, "Escape")]),
            new GameWindowOptions("Samples.ThreeJs (three.js r174 on the engine)", o.Width, o.Height, o.Visible) { Resizable = false, DeviceSizedClient = true });
        if (!o.Baseline)
            Backend = new WebGl2Backend(new WebGl2BackendOptions
            {
                // A page's canvas starts at the HTML default 300x150; the sample scenes' at 800x600.
                CanvasWidth = o.PageDir != null ? 300 : o.Entry != null ? o.Width : Program.W, CanvasHeight = o.PageDir != null ? 150 : o.Entry != null ? o.Height : Program.H, DrawsWholeFrame = !o.CopyCanvas,
                GlslDirectory = Environment.GetEnvironmentVariable("THREEJS_SAMPLE_GLSL"), SpirvCacheDirectory = o.SpirvCacheDirectory, SpirvCacheMaxBytes = o.SpirvCacheMaxBytes,
                PassTimestamps = o.PassTimestamps, DrawTimestamps = o.DrawTimestamps, RecordBreakdown = o.RecordBreakdown,
            });
        var paths = ShaderPaths();
        (input, sceneFrame) = PlaceholderScene();
        DevicePixelRatio = (OperatingSystem.IsWindows() ? GetDpiForWindow(Window.Handle) : 96) / 96.0 * (o.FollowWindow ? o.Dpr : 1);
        try { CreatePresenter(paths, o.Present); PresentMode = o.Present.ToString(); }
        catch (RenderContractException e) when (e.Code == "GPU_PRESENT_MODE_UNSUPPORTED" && o.Present != RenderPresentMode.Fifo)
        { DisposePresenter(); CreatePresenter(paths, RenderPresentMode.Fifo); PresentMode = "Fifo (" + o.Present + " not offered)"; }
        Window.BeforeClose = () => { Threaded?.Drain(); Synchronous?.EndPresent(); };
        matrices = mode == 5 ? GC.AllocateArray<float>(Program.N5 * 16, pinned: true) : [];
        if (mode == 5) Fill(matrices, 0);
        if (o.Baseline) return;
        // GPU1 records each frame inside BeginPresent on this thread: one ring part is enough. GPU2 overlaps two.
        Js = new JsWebGl2Host(Backend, SubmitFrame, Path.Combine(AppContext.BaseDirectory, JsWebGl2Host.LibNodeFileName), ringParts: o.Gpu2 ? 2 : 1);
        long scriptStart = Stopwatch.GetTimestamp();
        if (o.PageDir != null)
        {
            Js.LoadTimeout = TimeSpan.FromMinutes(5);
            bool htmlFile = o.PageDir.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && File.Exists(o.PageDir);
            string html = htmlFile ? o.PageDir : Path.Combine(o.PageDir, "src", "shell.html"), entry = htmlFile ? null : Path.Combine(o.PageDir, "src", "index.js");
            string config = J.Write(new Dictionary<string, object>
            {
                ["html"] = File.ReadAllText(html), ["url"] = new Uri(Path.GetFullPath(html)).AbsoluteUri + o.PageQuery, ["entry"] = entry == null ? null : Path.GetFullPath(entry),
                ["width"] = o.FollowWindow ? Css(Synchronous.OutputExtent.Width) : o.Width, ["height"] = o.FollowWindow ? Css(Synchronous.OutputExtent.Height) : o.Height,
                ["devicePixelRatio"] = o.FollowWindow ? DevicePixelRatio : 1, ["realTime"] = o.RealTime,
                ["atlasFrom"] = o.AtlasFrom,
                ["preload"] = o.Preload == null ? null : Path.GetFullPath(o.Preload), ["reportErrors"] = o.ReportErrors,
            });
            Js.Run(Path.Combine(AppContext.BaseDirectory, "js", "page-entry.js"), g => g["__pageConfig"] = config);
        }
        else Js.Run(Path.Combine(AppContext.BaseDirectory, "js", o.Entry ?? "host-entry.js"), g =>
        {
            g["scenario"] = mode; g["flipY"] = o.FlipY; g["orbit"] = o.Orbit;
            g["outputWidth"] = o.Width; g["outputHeight"] = o.Height;
            if (mode == 5) g["shared"] = JSValue.CreateExternalArrayBuffer<float>(matrices.AsMemory());
            o.Globals?.Invoke(g);
        });
        ScriptLoadMs = Stopwatch.GetElapsedTime(scriptStart).TotalMilliseconds;
        ScriptLoadedMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
    }

    internal static ForwardShaderPaths ShaderPaths()
    {
        string shaders = Environment.GetEnvironmentVariable("THREEJS_SAMPLE_SHADERS") ?? Path.Combine(AppContext.BaseDirectory, "shaders");
        string S(string name) => Path.Combine(shaders, name);
        return new ForwardShaderPaths(S("forward.vert.spv"), S("forward.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")), OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) };
    }
    /// <summary>The engine scene: one tiny quad (the whole-frame backend skips it; the J3 shape and the baseline draw it).</summary>
    internal static (ForwardFrameInput Input, RenderSceneFrame Frame) PlaceholderScene()
    {
        string state = "threejs-sample";
        var binding = new ForwardBinding("threejs", new string('c', 64), state, Program.Sha(Encoding.UTF8.GetBytes(state)), new string('a', 64), 0, 1, 1);
        var material = new ForwardMaterial("unused", new(1, 1, 1, 1), 0, 1, [255, 255, 255, 255], new string('b', 64), "Samples.ThreeJs");
        var input = new ForwardFrameInput(binding, new ForwardScene([ForwardGeometry.Quad()], [material], [new(1, 0, 0, Matrix4x4.CreateScale(0.001f), false, "unused")], ForwardCamera.Patch), "Desktop", false, true, []);
        var frame = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(material).AddCamera("camera", ForwardCamera.Patch)
            .AddInstance("quad", "quad", "unused", Matrix4x4.CreateScale(0.001f), 1u).BuildFrame(binding, "camera", shadowEnabled: false);
        return (input, frame);
    }

    /// <summary>The window client changed size: the presenter's swapchain follows it; the engine output keeps its size
    /// (a recorder's output is not replaced) and the canvas follows the window through the page's resize event.</summary>
    public void FollowWindow()
    {
        int w = Window.Width, h = Window.Height;
        if (Threaded is { } t) t.Resize((uint)w, (uint)h); else Synchronous.Resize((uint)w, (uint)h);
        // J7 --follow-window: the output is now client x Dpr; the page sees CSS pixels and devicePixelRatio (like a browser).
        if (Options.FollowWindow) Js?.Resize(Css(Synchronous.OutputExtent.Width), Css(Synchronous.OutputExtent.Height), DevicePixelRatio);
        else Js?.Resize(w, h);
    }
    /// <summary>window.devicePixelRatio the page sees (1 without --follow-window).</summary>
    public double DevicePixelRatio { get; }
    private int Css(int devicePixels) => (int)Math.Round(devicePixels / DevicePixelRatio, MidpointRounding.AwayFromZero);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    public string Events() => Js.Call("takeEvents");

    private void CreatePresenter(ForwardShaderPaths paths, RenderPresentMode present)
    {
        var o = Options;
        if (o.Gpu2)
        {
            Threaded = RenderThreadWindowPresenter.CreateDefault(Window.Handle, paths, new()
            { Width = o.Width, Height = o.Height, PresentMode = present, FrameRecorder = Backend, PipelineCacheDirectory = o.PipelineCacheDirectory, GpuStatistics = o.GpuStatistics });
            return;
        }
        // GPU1 as the game template builds it: an owner-thread renderer and CreateWindowPresenter (local frames).
        Renderer = Backend is null ? ForwardRenderer.CreateDefaultPresentation(paths, o.Width, o.Height, o.PresentPath, pipelineCacheDirectory: o.PipelineCacheDirectory)
                                   : ForwardRenderer.CreateWindowRenderer(paths, o.Width, o.Height, Backend, o.PresentPath, o.PipelineCacheDirectory);
        Synchronous = o.FollowWindow ? Renderer.CreateWindowPresenter(Window.Handle, present, WindowOutputSize.FollowClient, o.Dpr, o.DynamicPresentModes)
                                     : Renderer.CreateWindowPresenter(Window.Handle, present, o.DynamicPresentModes);
        if (o.GpuStatistics is { } stats) Synchronous.MeasureGpuFrames(stats);
    }
    private void DisposePresenter()
    {
        Threaded?.Dispose(); Threaded = null;
        Synchronous?.Dispose(); Synchronous = null;
        Renderer?.Dispose(); Renderer = null;
    }

    /// <summary>One engine frame per command frame. wait: complete it before returning (readPixels).</summary>
    public void SubmitFrame(WebGl2CommandFrame frame, bool wait)
    {
        if (Threaded is { } t)
        {
            // One WaitForFrameSlot per submitted frame (the engine contract): a second call before TrySubmit would
            // present the next ready frame early and pair frames up under FIFO (J7 step 7).
            if (!slotWaited || DoubleSlotWait) t.WaitForFrameSlot();
            slotWaited = false;
            if (frame != null) Backend.Enqueue(frame);
            if (!t.TrySubmit(input)) throw new InvalidOperationException("ENGINE_FRAME_NOT_ACCEPTED");
            if (wait || DrainEachFrame) t.Drain();
            return;
        }
        if (frame != null) Backend.Enqueue(frame);
        Synchronous.BeginPresent(sceneFrame);
        if (wait || DrainEachFrame) Synchronous.EndPresent();
    }

    /// <summary>Wait time before JS may write the next frame (GPU2: a free GPU frame slot; GPU1: none).</summary>
    public void WaitForFrameSlot() { if (Threaded is { } t) { t.WaitForFrameSlot(); slotWaited = true; } }
    private bool slotWaited;
    /// <summary>Diagnostic (--double-slot-wait): the J3b–J6 loop, which waited again inside SubmitFrame.</summary>
    public static bool DoubleSlotWait;

    // GPU2: JS writes the frame into a ring part that must be free, so the frame slot is waited for first (once).
    public WebGl2CommandFrame CallFrame(int i)
    {
        if (Threaded != null && !slotWaited) WaitForFrameSlot();
        return Js?.CallFrame("frame", i * 1000.0 / 60, i);
    }

    public void Frame(int i)
    {
        WaitForFrameSlot();
        Window.PumpEvents();
        var f = CallFrame(i);
        SubmitFrame(f, false);
        Js?.RunEventLoop();
        if (mode == 5) Fill(matrices, i + 1);
    }
    public void FillNext(int frame) { if (mode == 5) Fill(matrices, frame); }
    public void Capture(string png) => SubmitFrame(Js.CallFrame("capture", png), false);
    public void Drain() { Threaded?.Drain(); Synchronous?.EndPresent(); }

    /// <summary>Draw frame i and present it with a diagnostic capture of the window image (RGBA, top row first).</summary>
    public byte[] FrameWithWindowCapture(int i)
    {
        Drain();
        var f = CallFrame(i);
        if (Threaded is { } t)
        {
            t.WaitForFrameSlot(); Backend.Enqueue(f);
            if (!t.TrySubmit(input)) throw new InvalidOperationException("ENGINE_FRAME_NOT_ACCEPTED");
            if (!t.TryPresentNext(true, out _, captureDiagnostic: true)) throw new InvalidOperationException("PRESENT");
            return t.CaptureDiagnosticRgba();
        }
        Backend.Enqueue(f);
        Synchronous.BeginPresent(sceneFrame);
        Synchronous.EndPresent(captureDiagnostic: true);
        return Synchronous.CaptureDiagnosticRgba();
    }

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
            ["mode"] = mode, ["setup"] = Options.Describe(), ["presentMode"] = PresentMode,
            ["output"] = Synchronous is { } p ? $"{p.OutputExtent.Width}x{p.OutputExtent.Height}" : $"{Options.Width}x{Options.Height}", ["devicePixelRatio"] = DevicePixelRatio,
            ["outputResizes"] = Renderer?.OutputResizes ?? 0,
        };
        if (Backend != null)
        {
            o["backend"] = JsonDocument.Parse(Backend.Info).RootElement;
            o["drawsDirectlyIntoEngineOutput"] = Backend.DrawsDirectly;
            o["shadersCompiled"] = Backend.ShadersCompiled; o["unfusedArithmetic"] = Backend.UnfusedArithmetic; o["shaderCompileMs"] = Backend.ShaderCompileMilliseconds;
            o["spirvCache"] = Backend.SpirvCacheSummary(); o["driverPipelineCache"] = Options.PipelineCacheDirectory; o["backendUsesDriverPipelineCache"] = Backend.UsesDriverPipelineCache;
            o["pipelines"] = Backend.PipelinesCreated; o["pipelineCreateMs"] = Backend.PipelineCreateMilliseconds;
            o["canvasResizes"] = Backend.CanvasResizes; o["multisampleResolves"] = Backend.MultisampleResolves; o["flippedPipelines"] = Backend.FlippedPipelines; o["ledgerBytes"] = Backend.LedgerBytes;
            if (Backend.SharedTargetMemory is { Targets: > 0 } st) o["discardedTargets"] = new Dictionary<string, object> { ["targets"] = st.Targets, ["ownBytes"] = st.OwnBytes, ["bytes"] = st.Bytes };
            o["copiedBytes"] = Js.CopiedBytes; o["unsupported"] = Backend.Unsupported(); o["linkNotes"] = Backend.LinkNotes.Order().ToArray();
            o["js"] = JsonDocument.Parse(Js.Call("finish")).RootElement;
        }
        if (Threaded != null) { o["gpuInFlight"] = Threaded.InspectGpuInFlight(); o["presentObservation"] = Threaded.Observation(); }
        if (Synchronous != null) { o["framePacing"] = Synchronous.InspectFramePacing(); o["presentObservation"] = Synchronous.Observation(); }
        foreach (var (k, v) in extra) o[k] = v;
        return J.Write(o);
    }

    public void Dispose()
    {
        if (Window.IsOpen) { try { Drain(); } catch { } }
        Window.BeforeClose = null;
        DisposePresenter();
        Js?.Dispose();
        Backend?.DisposeCompiler();
        Window.Dispose();
    }
}
