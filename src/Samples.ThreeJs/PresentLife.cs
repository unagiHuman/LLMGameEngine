using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;

namespace Samples.ThreeJs;

/// <summary>J7 step 5: the window presentation path's behaviour (T3, GPU1): window capture = readPixels, client resize,
/// minimize and restore, present mode switching (SetPresentMode), close by WM_CLOSE, and the renderer's and presenter's
/// created-destroyed balance after close.
/// present-life &lt;dir&gt; [--present-path name] [--immediate|--mailbox]</summary>
internal static partial class PresentLife
{
    [LibraryImport("user32.dll", EntryPoint = "ShowWindow")] private static partial int ShowWindow(nint hwnd, int command);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] private static partial int PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);
    [LibraryImport("user32.dll", EntryPoint = "IsIconic")] private static partial int IsIconic(nint hwnd);

    internal static int Run(string[] all)
    {
        var args = Program.Positional(all);
        string dir = args[1]; Directory.CreateDirectory(dir);
        var o = SessionOptions.Parse(all, new() { Scenario = 3, Visible = true, Width = Program.OW, Height = Program.OH, DynamicPresentModes = true });
        var steps = new List<Dictionary<string, object>>();
        var failures = new List<string>();
        var s = new ThreeJsSession(o);
        var renderer = s.Renderer; var presenter = s.Synchronous;
        WebGl2Backend backend = s.Backend;
        int i = 0;
        void Frames(int n) { for (int k = 0; k < n && s.Window.IsOpen; k++, i++) s.Frame(i); }
        void Note(string what, Dictionary<string, object> extra = null)
        {
            var r = renderer.Resources(); var p = presenter.Resources();
            var d = new Dictionary<string, object>
            {
                ["after"] = what, ["frame"] = i, ["client"] = $"{s.Window.Width}x{s.Window.Height}", ["presentMode"] = presenter.Observation().PresentMode,
                ["output"] = $"{presenter.OutputExtent.Width}x{presenter.OutputExtent.Height}",
                ["rendererLive"] = r.Live, ["rendererAllocation"] = r.AllocationBytes, ["rendererPeakAllocation"] = r.PeakAllocationBytes,
                ["presenterLive"] = p.Live, ["presenterPresents"] = p.PresentCount, ["ledgerBytes"] = backend.LedgerBytes,
            };
            if (extra != null) foreach (var (k, v) in extra) d[k] = v;
            steps.Add(d);
        }
        bool CaptureEqual(string name)
        {
            var window = s.FrameWithWindowCapture(i++);
            s.Capture(null); s.Drain();
            var gl = s.Js.LastReadback; var (W, H) = presenter.OutputExtent;
            var top = new byte[gl.Length];
            for (int y = 0; y < H; y++) gl.AsSpan((H - 1 - y) * W * 4, W * 4).CopyTo(top.AsSpan(y * W * 4));
            bool equal = window.AsSpan().SequenceEqual(top);
            (W, H) = presenter.OutputExtent;
            if (window.Length == W * H * 4) PngCapture.Write(Path.Combine(dir, name + ".png"), window, W, H);
            Note("capture " + name, new() { ["windowBytes"] = window.Length, ["equalsReadPixels"] = equal, ["sha256"] = Program.Sha(window) });
            if (!equal) failures.Add("capture " + name);
            return equal;
        }
        try
        {
            s.SubmitFrame(s.Js.CallFrame("setSize", o.Width, o.Height), false);
            Frames(30); s.Drain(); Note("start");
            CaptureEqual("start");
            // What the screen shows (PrintWindow of the client, as DWM composed it): the same output through each path.
            for (int k = 0; k < 5; k++) s.Frame(i++);
            s.Drain(); Thread.Sleep(100);
            var screen = Extra.CaptureClient(s.Window.Handle, out int sw, out int sh);
            PngCapture.Write(Path.Combine(dir, "screen-start.png"), screen, sw, sh);
            Note("screen", new() { ["screenSize"] = $"{sw}x{sh}", ["screenSha256"] = Program.Sha(screen) });
            foreach (var (w, h) in new[] { (1280, 720), (1000, 700), (o.Width, o.Height) })
            {
                Extra.SetClientSize(s.Window.Handle, w, h);
                for (int k = 0; k < 100 && (s.Window.Width, s.Window.Height) != (w, h); k++) { s.Window.PumpEvents(); Thread.Sleep(2); }
                s.FollowWindow();
                Frames(30); s.Drain(); Note($"client {w}x{h}");
            }
            ShowWindow(s.Window.Handle, 6); // SW_MINIMIZE
            for (int k = 0; k < 50 && IsIconic(s.Window.Handle) == 0; k++) { s.Window.PumpEvents(); Thread.Sleep(2); }
            // Like a game loop: no presents while the client is 0x0; the queued frames are retired without the surface.
            s.Drain(); presenter.DiscardPendingFrames();
            for (int k = 0; k < 60; k++) { s.Window.PumpEvents(); Thread.Sleep(16); }
            Note("minimized", new() { ["iconic"] = IsIconic(s.Window.Handle) != 0 });
            ShowWindow(s.Window.Handle, 9); // SW_RESTORE
            for (int k = 0; k < 50 && IsIconic(s.Window.Handle) != 0; k++) { s.Window.PumpEvents(); Thread.Sleep(2); }
            s.FollowWindow();
            Frames(30); s.Drain(); Note("restored");
            CaptureEqual("restored");
            foreach (var mode in new[] { RenderPresentMode.Fifo, RenderPresentMode.Mailbox, RenderPresentMode.Immediate, o.Present })
            {
                try { presenter.SetPresentMode(mode); Frames(30); s.Drain(); Note("SetPresentMode " + mode); }
                catch (RenderContractException e) { Note("SetPresentMode " + mode, new() { ["rejected"] = e.Code }); if (mode == RenderPresentMode.Fifo) failures.Add("fifo rejected"); }
            }
            if (o.FollowWindow)
            {
                // A size the device rejects (maxImageDimension2D): a diagnostic, and the previous output keeps working.
                try { presenter.ResizeOutput(100000, 1000); failures.Add("oversized output accepted"); }
                catch (RenderContractException e) { Note("ResizeOutput 100000x1000", new() { ["rejected"] = e.Code, ["message"] = e.Message }); }
                Frames(10); s.Drain();
            }
            CaptureEqual("end");
            PostMessage(s.Window.Handle, 0x0010, 0, 0); // WM_CLOSE like a user; BeforeClose drains the presenter
            for (int k = 0; k < 200 && s.Window.IsOpen; k++) { s.Window.PumpEvents(); Thread.Sleep(5); }
            bool closed = !s.Window.IsOpen;
            if (!closed) failures.Add("WM_CLOSE");
            string summary = s.Summary(new());
            s.Dispose(); s = null;
            var r = renderer.Resources(); var p = presenter.Resources();
            var after = new Dictionary<string, object>
            {
                ["closedByWmClose"] = closed, ["rendererCreated"] = r.Created, ["rendererDestroyed"] = r.Destroyed, ["rendererLive"] = r.Live, ["rendererAllocation"] = r.AllocationBytes,
                ["presenterCreated"] = p.Created, ["presenterDestroyed"] = p.Destroyed, ["presenterLive"] = p.Live, ["presenterDeviceDestroyed"] = p.DeviceDestroyed,
                ["ntHandlesOpened"] = p.NtHandlesOpened, ["ntHandlesClosed"] = p.NtHandlesClosed, ["ledgerBytesAfterClose"] = backend.LedgerBytes,
            };
            if (r.Live != 0 || p.Live != 0 || backend.LedgerBytes != 0) failures.Add("resources not balanced");
            File.WriteAllText(Path.Combine(dir, "present-life.json"), J.Write(new Dictionary<string, object>
            { ["setup"] = o.Describe(), ["steps"] = steps, ["afterClose"] = after, ["failures"] = failures, ["summary"] = System.Text.Json.JsonDocument.Parse(summary).RootElement }));
            Console.WriteLine($"present-life {o.Describe()}: failures={failures.Count} [{string.Join(", ", failures)}] renderer live {r.Live} presenter live {p.Live}");
            return failures.Count == 0 ? 0 : 3;
        }
        finally { s?.Dispose(); }
    }
}
