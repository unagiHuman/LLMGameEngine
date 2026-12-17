using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;

namespace Samples.ThreeJs;

// J3b modes: recorder rejections (diagnostics), window resize (resize), key and resize events (events).
internal static class Extra
{
    // ---- step 5: each recorder rejection, triggered for real (CoreCLR: internal entry points by reflection) ----
    internal static int Diagnostics(string[] all)
    {
        var args = Program.Positional(all);
        var paths = ThreeJsSession.ShaderPaths();
        var (input, sceneFrame) = ThreeJsSession.PlaceholderScene();
        var results = new List<Dictionary<string, object>>();
        void Case(string name, string how, Action run)
        {
            var row = new Dictionary<string, object> { ["case"] = name, ["how"] = how };
            try { run(); row["code"] = null; row["message"] = "(no rejection)"; }
            catch (Exception e)
            {
                while (e is TargetInvocationException { InnerException: { } inner }) e = inner;
                row["code"] = (e as RenderContractException)?.Code ?? e.GetType().Name;
                row["message"] = e.Message;
            }
            results.Add(row);
            Console.WriteLine($"{name}: {row["code"]}");
        }
        static WebGl2Backend Backend(IReadOnlyList<string> extensions = null) => new(new WebGl2BackendOptions { DrawsWholeFrame = true, AdditionalDeviceExtensions = extensions });
        // The internal constructor every public renderer factory reaches (settings, presentation, donor, recorder).
        var ctor = typeof(ForwardRenderer).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(c => c.GetParameters().Any(p => p.Name == "developmentDonor"));
        ForwardRenderer Construct(Dictionary<string, object> named) => (ForwardRenderer)ctor.Invoke(ctor.GetParameters().Select(p =>
            named.TryGetValue(p.Name!, out var v) ? v : p.HasDefaultValue ? p.DefaultValue : p.ParameterType == typeof(bool) ? false : null).ToArray());

        Case("synchronous presenter", "GPU1: ForwardRenderer.CreateWindowRenderer + CreateWindowPresenter, one frame (BeginPresent/EndPresent)", () =>
        {
            using var window = new GameWindow(new InputActionMap([new InputActionBinding("close", InputSource.Keyboard, "Escape")]), new GameWindowOptions("diagnostics", 960, 720, false) { DeviceSizedClient = true });
            var backend = Backend();
            using var renderer = ForwardRenderer.CreateWindowRenderer(paths, 960, 720, backend);
            using var presenter = renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Fifo);
            presenter.BeginPresent(sceneFrame); presenter.EndPresent();
        });
        Case("synchronous CPU capture frame", "GPU1 renderer with the recorder: renderer.Capture(input) (a CPU readback frame)", () =>
        {
            var backend = Backend();
            using var renderer = ForwardRenderer.CreateWindowRenderer(paths, 960, 720, backend);
            renderer.Capture(input);
        });
        Case("pipeline settings", "internal ForwardRenderer constructor with RenderPipelineSettings and the recorder", () =>
        {
            using var r = Construct(new() { ["paths"] = paths, ["settings"] = new RenderPipelineSettings(960, 720, 960, 720), ["gpuPresentation"] = true, ["presentationExtent"] = (960, 720), ["frameRecorder"] = Backend() });
        });
        Case("no GPU presentation", "internal ForwardRenderer constructor with gpuPresentation=false and the recorder", () =>
        {
            using var r = Construct(new() { ["paths"] = paths, ["gpuPresentation"] = false, ["frameRecorder"] = Backend() });
        });
        Case("development donor", "internal ForwardRenderer constructor borrowing another renderer's device (developmentDonor) with the recorder", () =>
        {
            using var donor = ForwardRenderer.CreateDefaultPresentation(paths, 960, 720);
            using var r = Construct(new() { ["paths"] = paths, ["gpuPresentation"] = true, ["presentationExtent"] = (960, 720), ["developmentDonor"] = donor, ["frameRecorder"] = Backend() });
        });
        Case("device missing a feature", "WebGl2BackendOptions.AdditionalDeviceExtensions = [VK_TEST_missing_extension]; CreateWindowRenderer", () =>
        {
            using var r = ForwardRenderer.CreateWindowRenderer(paths, 960, 720, Backend(["VK_TEST_missing_extension"]));
        });
        Case("Vulkan loader < 1.3", "private ForwardRenderer.FrameRecorderInstanceApi(loaderVersion) on a recorder renderer, called with 1.2.0", () =>
        {
            using var r = ForwardRenderer.CreateWindowRenderer(paths, 960, 720, Backend());
            var method = typeof(ForwardRenderer).GetMethod("FrameRecorderInstanceApi", BindingFlags.Instance | BindingFlags.NonPublic)!;
            method.Invoke(r, [(1u << 22) | (2u << 12)]);
        });
        Case("window output resize", "GPU1 ForwardWindowPresenter.ReplaceWindowResolution(1280, 720) on the recorder renderer", () =>
        {
            using var window = new GameWindow(new InputActionMap([new InputActionBinding("close", InputSource.Keyboard, "Escape")]), new GameWindowOptions("diagnostics", 960, 720, false) { DeviceSizedClient = true });
            using var renderer = ForwardRenderer.CreateWindowRenderer(paths, 960, 720, Backend());
            using var presenter = renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Fifo);
            presenter.BeginPresent(sceneFrame); presenter.EndPresent();
            var replaced = presenter.ReplaceWindowResolution(1280, 720, _ => sceneFrame, null, null, true, out _);
            replaced.Dispose();
        });
        File.WriteAllText(args[1], J.Write(new Dictionary<string, object> { ["cases"] = results }));
        return 0;
    }

    // ---- step 4: the window changes size (SetWindowPos on this process's own window) ----
    internal static int Resize(string[] all)
    {
        var args = Program.Positional(all);
        string dir = args[1]; Directory.CreateDirectory(dir);
        var o = SessionOptions.Parse(all, new() { Scenario = 3, Visible = true, Width = Program.OW, Height = Program.OH });
        var stats = new List<Dictionary<string, object>>();
        WebGl2Backend backend;
        using (var s = new ThreeJsSession(o))
        {
            backend = s.Backend;
            s.Window.PumpEvents();
            s.FollowWindow();
            int i = 0;
            for (; i < 30; i++) s.Frame(i);
            s.Capture(Path.Combine(dir, $"canvas-start-{o.Width}x{o.Height}.png"));
            s.Drain();
            long ledgerStart = backend.LedgerBytes;
            foreach (var (w, h) in new[] { (1280, 720), (800, 600), (1600, 900), (960, 720) })
            {
                SetClientSize(s.Window.Handle, w, h);
                for (int k = 0; k < 100 && (s.Window.Width, s.Window.Height) != (w, h); k++) { s.Window.PumpEvents(); Thread.Sleep(2); }
                s.FollowWindow();
                for (int k = 0; k < 30; k++, i++) s.Frame(i);
                var events = JsonDocument.Parse(s.Events()).RootElement;
                var window = s.FrameWithWindowCapture(i++);
                var size = WindowCaptureSize(window.Length, s);
                PngCapture.Write(Path.Combine(dir, $"window-{w}x{h}.png"), window, size.W, size.H);
                s.Capture(Path.Combine(dir, $"canvas-{w}x{h}.png"));
                s.Drain();
                // What the screen shows: this window's client area as DWM composed it (the presenter's scaling included).
                for (int k = 0; k < 5; k++, i++) s.Frame(i);
                s.Drain();
                var screen = CaptureClient(s.Window.Handle, out int cw, out int ch);
                PngCapture.Write(Path.Combine(dir, $"screen-{w}x{h}.png"), screen, cw, ch);
                stats.Add(new()
                {
                    ["requestedClient"] = $"{w}x{h}", ["client"] = $"{s.Window.Width}x{s.Window.Height}", ["jsEvents"] = events,
                    ["windowCapture"] = $"{size.W}x{size.H}", ["engineOutput"] = $"{o.Width}x{o.Height}", ["drawsDirectly"] = backend.DrawsDirectly,
                    ["ledgerBytes"] = backend.LedgerBytes, ["canvasResizes"] = backend.CanvasResizes,
                });
            }
            stats.Add(new() { ["ledgerBytesAtStart"] = ledgerStart, ["ledgerBytesAtEnd"] = backend.LedgerBytes });
        }
        stats.Add(new() { ["ledgerBytesAfterClose"] = backend.LedgerBytes, ["backendDetached"] = backend.Detached });
        File.WriteAllText(Path.Combine(dir, "resize.json"), J.Write(new Dictionary<string, object>
        {
            ["setup"] = o.Describe(),
            ["approach"] = "fallback: the engine output keeps its first size; the swapchain follows the client; the canvas follows the window through the page's resize event and is scaled into the output",
            ["sizes"] = stats,
        }));
        return backend.LedgerBytes == 0 ? 0 : 3;
    }
    private static (int W, int H) WindowCaptureSize(int bytes, ThreeJsSession s)
    {
        foreach (var (w, h) in new[] { (s.Window.Width, s.Window.Height), (s.Options.Width, s.Options.Height) })
            if (w * h * 4 == bytes) return (w, h);
        throw new InvalidOperationException($"WINDOW_CAPTURE_SIZE {bytes}");
    }

    // ---- step 7: key and resize events from GameWindow-shaped values ----
    internal static int Events(string[] all)
    {
        var args = Program.Positional(all);
        var o = SessionOptions.Parse(all, new() { Scenario = 3, Visible = true, Width = Program.OW, Height = Program.OH });
        using var s = new ThreeJsSession(o);
        // Real key messages of this window take the same path (GameWindow.Keyboard); the run below sends values from C#.
        void Deliver(WindowKeyEvent e) => s.Js.Key(e.Down, e.Key, e.Code, e.Repeat);
        s.Window.Keyboard += Deliver;
        var plan = new Dictionary<int, object[]>
        {
            [2] = [new WindowKeyEvent(true, "KeyW", "w", false)],
            [3] = [new WindowKeyEvent(true, "KeyW", "w", true), new WindowKeyEvent(true, "KeyW", "w", true)],
            [4] = [new WindowKeyEvent(false, "KeyW", "w", false)],
            [5] = [new WindowKeyEvent(true, "ShiftLeft", "Shift", false), new WindowKeyEvent(true, "KeyA", "A", false), new WindowKeyEvent(false, "KeyA", "A", false), new WindowKeyEvent(false, "ShiftLeft", "Shift", false)],
            [6] = [new WindowKeyEvent(true, "ArrowLeft", "ArrowLeft", false), new WindowKeyEvent(false, "ArrowLeft", "ArrowLeft", false), new WindowKeyEvent(true, "Space", " ", false), new WindowKeyEvent(false, "Space", " ", false)],
            [7] = [(1024, 768)],
            [8] = [(Program.OW, Program.OH)],
        };
        var frames = new List<Dictionary<string, object>>();
        for (int i = 0; i < 12; i++)
        {
            var sent = new List<string>();
            if (plan.TryGetValue(i, out var items))
                foreach (var item in items)
                    if (item is WindowKeyEvent k) { sent.Add($"{(k.Down ? "down" : "up")} code={k.Code} key={k.Key} repeat={k.Repeat}"); Deliver(k); }
                    else if (item is (int w, int h)) { sent.Add($"client {w}x{h}"); SetClientSize(s.Window.Handle, w, h); for (int n = 0; n < 100 && (s.Window.Width, s.Window.Height) != (w, h); n++) { s.Window.PumpEvents(); Thread.Sleep(2); } s.FollowWindow(); }
            s.Frame(i);
            frames.Add(new() { ["frame"] = i, ["sentFromCSharp"] = sent, ["js"] = JsonDocument.Parse(s.Events()).RootElement });
        }
        s.Drain();
        s.Window.Keyboard -= Deliver;
        File.WriteAllText(args[1], s.Summary(new() { ["frames"] = frames }));
        return 0;
    }

    // Client size of this process's own window via SetWindowPos (no input synthesis, no other window touched).
    internal static void SetClientSize(nint hwnd, int w, int h)
    {
        GetWindowRect(hwnd, out var wr); GetClientRect(hwnd, out var cr);
        int dx = (wr.Right - wr.Left) - (cr.Right - cr.Left), dy = (wr.Bottom - wr.Top) - (cr.Bottom - cr.Top);
        if (!SetWindowPos(hwnd, 0, 0, 0, w + dx, h + dy, 0x0002 | 0x0004 | 0x0010)) throw new InvalidOperationException("SetWindowPos");
    }
    // PrintWindow(PW_CLIENTONLY | PW_RENDERFULLCONTENT) of this process's own window: RGBA, top row first.
    internal static byte[] CaptureClient(nint hwnd, out int w, out int h)
    {
        GetClientRect(hwnd, out var cr); w = cr.Right - cr.Left; h = cr.Bottom - cr.Top;
        nint screenDc = GetDC(hwnd), dc = CreateCompatibleDC(screenDc), bmp = CreateCompatibleBitmap(screenDc, w, h), old = SelectObject(dc, bmp);
        try
        {
            if (!PrintWindow(hwnd, dc, 3)) throw new InvalidOperationException("PrintWindow");
            var info = new BitmapInfoHeader { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
            var px = new byte[w * h * 4];
            SelectObject(dc, old);
            if (GetDIBits(dc, bmp, 0, (uint)h, px, ref info, 0) != h) throw new InvalidOperationException("GetDIBits");
            for (int k = 0; k < px.Length; k += 4) { (px[k], px[k + 2]) = (px[k + 2], px[k]); px[k + 3] = 255; }
            return px;
        }
        finally { DeleteObject(bmp); DeleteDC(dc); ReleaseDC(hwnd, screenDc); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfoHeader { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bmp, uint start, uint lines, byte[] bits, ref BitmapInfoHeader info, uint usage);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
}
