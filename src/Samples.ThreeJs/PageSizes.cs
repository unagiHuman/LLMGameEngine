using Engine.Rendering.WebGL2;

namespace Samples.ThreeJs;

/// <summary>J7 step 3: a page whose engine output follows the window (--follow-window). One process goes through
/// client sizes; at each one the page's own canvas readback and the engine's window capture are saved with the
/// output size, the WebGL ledger, shader/pipeline counts and the renderer's native objects and allocation.
/// page-sizes &lt;gameDir&gt; &lt;query&gt; &lt;outDir&gt; [--present-path ..] [--dpr x] [--sizes 1920x1080,1280x720,...]</summary>
internal static class PageSizes
{
    internal static int Run(string[] all)
    {
        var args = Program.Positional(all);
        string dir = args[3]; Directory.CreateDirectory(dir);
        string sizes = "1920x1080,1280x720,1280x1024,1920x1080";
        for (int k = 0; k < all.Length - 1; k++) if (all[k] == "--sizes") sizes = all[k + 1];
        var list = sizes.Split(',').Select(x => x.Split('x')).Select(x => (W: int.Parse(x[0]), H: int.Parse(x[1]))).ToArray();
        var o = SessionOptions.Parse(all, new() { PageDir = args[1], PageQuery = args[2], Width = list[0].W, Height = list[0].H, Visible = true, FollowWindow = true });
        var steps = new List<Dictionary<string, object>>();
        WebGl2Backend backend;
        string first = null; bool lastEqualsFirst = false;
        using (var s = new ThreeJsSession(o))
        {
            backend = s.Backend;
            int i = 0;
            while (s.Js.Call("evaluate", "window.ready === true") != "true")
            {
                if (i > 600) throw new InvalidOperationException("PAGE_NOT_READY after 600 frames");
                s.Frame(i++);
            }
            for (int n = 0; n < list.Length; n++)
            {
                var (w, h) = list[n];
                var before = s.Renderer.Resources();
                if (n > 0)
                {
                    Extra.SetClientSize(s.Window.Handle, w, h);
                    for (int k = 0; k < 100 && (s.Window.Width, s.Window.Height) != (w, h); k++) { s.Window.PumpEvents(); Thread.Sleep(2); }
                    s.FollowWindow();
                }
                for (int k = 0; k < 3; k++) s.Frame(i++);
                s.Drain();
                var window = s.FrameWithWindowCapture(i++);
                var output = s.Synchronous.OutputExtent;
                bool windowSized = window.Length == output.Width * output.Height * 4;
                if (windowSized) PngCapture.Write(Path.Combine(dir, $"window-{n}-{w}x{h}.png"), window, output.Width, output.Height);
                string png = Path.Combine(dir, $"canvas-{n}-{w}x{h}.png");
                s.Capture(png); s.Drain();
                string sha = Program.Sha(File.ReadAllBytes(png));
                if (n == 0) first = sha; else if (n == list.Length - 1) lastEqualsFirst = sha == first && (w, h) == list[0];
                var after = s.Renderer.Resources();
                steps.Add(new()
                {
                    ["client"] = $"{s.Window.Width}x{s.Window.Height}", ["output"] = $"{output.Width}x{output.Height}", ["devicePixelRatio"] = s.DevicePixelRatio,
                    ["windowCaptureMatchesOutput"] = windowSized, ["windowSha256"] = Program.Sha(window), ["canvasSha256"] = sha,
                    ["innerWidth"] = s.Js.Call("evaluate", "innerWidth"), ["innerHeight"] = s.Js.Call("evaluate", "innerHeight"),
                    ["canvas"] = s.Js.Call("evaluate", "(() => { const c = document.querySelector('canvas'); return c.width + 'x' + c.height; })()"),
                    ["drawsDirectly"] = backend.DrawsDirectly, ["ledgerBytes"] = backend.LedgerBytes, ["shadersCompiled"] = backend.ShadersCompiled,
                    ["pipelines"] = backend.PipelinesCreated, ["canvasResizes"] = backend.CanvasResizes, ["outputResizes"] = s.Renderer.OutputResizes,
                    ["rendererCreatedDelta"] = after.Created - before.Created, ["rendererDestroyedDelta"] = after.Destroyed - before.Destroyed,
                    ["rendererLive"] = after.Live, ["rendererAllocation"] = after.AllocationBytes, ["rendererPeakAllocation"] = after.PeakAllocationBytes,
                    ["presenterLive"] = s.Synchronous.Resources().Live,
                });
                Console.WriteLine($"{w}x{h}: output {output.Width}x{output.Height} window capture {(windowSized ? "ok" : "size mismatch")} ledger {backend.LedgerBytes} live {after.Live} alloc {after.AllocationBytes}");
            }
            File.WriteAllText(Path.Combine(dir, "page-sizes.json"), J.Write(new Dictionary<string, object>
            { ["setup"] = o.Describe(), ["query"] = o.PageQuery, ["steps"] = steps, ["lastCanvasEqualsFirst"] = lastEqualsFirst,
              ["summary"] = System.Text.Json.JsonDocument.Parse(s.Summary(new())).RootElement }));
        }
        Console.WriteLine($"last equals first: {lastEqualsFirst}; ledger after close {backend.LedgerBytes}");
        return backend.LedgerBytes == 0 && steps.All(x => (bool)x["windowCaptureMatchesOutput"]) ? 0 : 3;
    }
}
