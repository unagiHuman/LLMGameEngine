using System.Numerics;
using System.Text.Json;
using Engine.Gameplay;
using PointerSample = Engine.Gameplay.PointerSample;

namespace Samples.ThreeJs;

// J9b-1 check: the browser parts for loading and text (js/pages/j9b, plain three.js r174) against Chrome.
//   j9b-check <out.json> [--save <dir>] [--gltf <file.gltf>]
// Cases: gltf-glb (GLTFLoader, the Fox .glb), parts (fetch, Blob, createImageBitmap), gltf-gltf (the same model as .gltf with an outside .bin and image; only with
// --gltf, a file made from the .glb for the check), text (Canvas 2D text), cube (CubeTextureLoader), mouse (OrbitControls
// and the event list for the input below, sent as GameWindow values: no OS input). Each engine picture is compared with
// chrome/<case>.png when it exists (mean |diff| per channel, pixels over 8 / 32 levels); window.info is kept beside it.
// Exit 1 when a page reports an error or the mouse event list differs from Chrome's (chrome/baselines.json).
internal static class J9b
{
    private const int PW = 640, PH = 360;

    internal static int Check(string[] all)
    {
        var args = Program.Positional(all);
        string save = null, gltf = null;
        for (int k = 0; k < all.Length - 1; k++) { if (all[k] == "--save") save = all[k + 1]; if (all[k] == "--gltf") gltf = all[k + 1]; }
        string page = Path.Combine(AppContext.BaseDirectory, "js", "pages", "j9b");
        string chromeDir = Path.Combine(page, "chrome");
        var baselines = File.Exists(Path.Combine(chromeDir, "baselines.json")) ? JsonDocument.Parse(File.ReadAllText(Path.Combine(chromeDir, "baselines.json"))).RootElement : default;
        string dir = save ?? Path.Combine(Path.GetTempPath(), "j9b-check-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        var cases = new List<(string Name, string Query)> { ("gltf-glb", "stage=gltf") };
        if (gltf != null) cases.Add(("gltf-gltf", "stage=gltf&model=" + Uri.EscapeDataString(new Uri(Path.GetFullPath(gltf)).AbsoluteUri)));
        cases.AddRange([("text", "stage=text"), ("cube", "stage=cube"), ("parts", "stage=parts"), ("mouse", "stage=mouse")]);
        var results = new Dictionary<string, object>();
        bool ok = true;
        foreach (var (name, query) in cases)
        {
            string png = Path.Combine(dir, name + ".png");
            var o = SessionOptions.Parse(all, new() { PageDir = page, PageQuery = "?" + query, Width = 1280, Height = 720 });
            var r = new Dictionary<string, object> { ["query"] = query };
            using (var s = new ThreeJsSession(o))
            {
                int i = 0;
                while (s.Js.Call("evaluate", "window.ready === true") != "true")
                {
                    if (i > 600) throw new InvalidOperationException("PAGE_NOT_READY after 600 frames: " + query);
                    s.Frame(i++);
                }
                r["framesUntilReady"] = i;
                if (name == "mouse") Mouse(s, ref i);
                s.Frame(i++); s.Drain();
                s.Capture(png); s.Drain();
                // C# allocation of the frames after the load (the game thread: JS host, WebGL2 recording, presentation).
                for (int k = 0; k < 10; k++) s.Frame(i++);
                s.Drain();
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                for (int k = 0; k < 30; k++) s.Frame(i++);
                s.Drain();
                r["allocatedBytes30FramesAfterLoad"] = GC.GetAllocatedBytesForCurrentThread() - a0;
                var info = JsonDocument.Parse(s.Js.Call("evaluate", "window.info")).RootElement;
                r["info"] = info;
                if (name == "mouse") r["camera"] = JsonDocument.Parse(s.Js.Call("evaluate", "window.info.camera()")).RootElement;
                var fin = JsonDocument.Parse(s.Js.Call("finish")).RootElement;
                r["pageNotes"] = fin.GetProperty("pageNotes");
                r["console"] = JsonDocument.Parse(s.Js.Call("takeLogs")).RootElement;
                if (info.TryGetProperty("error", out var err)) { ok = false; r["error"] = err.GetString(); }
            }
            string chrome = Path.Combine(chromeDir, name + ".png");
            if (File.Exists(chrome)) r["vsChrome"] = Compare(png, chrome);
            if (name == "mouse" && baselines.ValueKind == JsonValueKind.Object && baselines.TryGetProperty("mouse", out var cm))
            {
                // The first move's movementX/Y is from wherever the OS cursor was before (Chrome): not compared.
                static string Norm(string e, int k) { if (k > 1) return e; var f = e.Split(' '); f[8] = f[9] = "*"; return string.Join(' ', f); }
                var engineEvents = ((JsonElement)r["info"]).GetProperty("events").EnumerateArray().Select(e => e.GetString()).Where(e => !e.StartsWith("focus") && !e.StartsWith("blur")).Select(Norm).ToList();
                var chromeEvents = cm.GetProperty("events").EnumerateArray().Select(e => e.GetString()).Select(Norm).ToList();
                int first = Enumerable.Range(0, Math.Max(engineEvents.Count, chromeEvents.Count)).FirstOrDefault(k => k >= engineEvents.Count || k >= chromeEvents.Count || engineEvents[k] != chromeEvents[k], -1);
                bool same = first < 0;
                ok &= same;
                r["eventsEqualChrome"] = same;
                if (!same) r["firstEventDifference"] = new Dictionary<string, object> { ["index"] = first, ["engine"] = first < engineEvents.Count ? engineEvents[first] : null, ["chrome"] = first < chromeEvents.Count ? chromeEvents[first] : null };
            }
            if (name == "parts" && baselines.ValueKind == JsonValueKind.Object && baselines.TryGetProperty("parts", out var cp))
            {
                var ep = ((JsonElement)r["info"]).GetProperty("parts").EnumerateArray().Select(e => e.GetString()).ToList();
                var chp = cp.GetProperty("parts").EnumerateArray().Select(e => e.GetString()).ToList();
                r["partsDifferentFromChrome"] = ep.Zip(chp).Where(x => x.First != x.Second).Select(x => "engine " + x.First + " | chrome " + x.Second).ToList();
            }
            results[name] = r;
            Console.WriteLine($"{name}: ready after {r["framesUntilReady"]} frames" + (r.TryGetValue("vsChrome", out var v) ? " vs Chrome " + JsonSerializer.Serialize(v, J9bJson.Default.DictionaryStringDouble) : "") +
                (r.TryGetValue("eventsEqualChrome", out var e) ? " events equal Chrome: " + e : "") + (r.TryGetValue("error", out var x) ? " ERROR " + x : ""));
        }
        if (save == null) Directory.Delete(dir, true);
        File.WriteAllText(args[1], J.Write(new Dictionary<string, object> { ["pass"] = ok, ["cases"] = results }));
        Console.WriteLine(ok ? "j9b-check: PASS" : "j9b-check: FAIL");
        return ok ? 0 : 1;
    }

    // The input of the mouse case, as GameWindow values (the same sequence chrome/shot.cjs sends through Chrome's input).
    private static void Mouse(ThreeJsSession s, ref int i)
    {
        var mouse = new PointerKey(InputSource.Mouse, "mouse0");
        long seq = 0;
        int frame = i;
        void P(PointerEventKind kind, float x, float y, PointerButton b = PointerButton.Primary) { s.Js.Pointer(new PointerSample(++seq, mouse, kind, new Vector2(x, y), b, PW, PH)); s.Frame(frame++); }
        P(PointerEventKind.Move, 100, 100); P(PointerEventKind.Move, 120, 110);
        // A left drag: OrbitControls turns the view.
        P(PointerEventKind.Down, 120, 110);
        for (int k = 1; k <= 5; k++) P(PointerEventKind.Move, 120 + 20 * k, 110 + 8 * k);
        P(PointerEventKind.Up, 220, 150);
        // Two quick left clicks (click, click, dblclick), a right click (contextmenu) and a middle click (auxclick).
        P(PointerEventKind.Move, 300, 200); P(PointerEventKind.Down, 300, 200); P(PointerEventKind.Up, 300, 200); P(PointerEventKind.Down, 300, 200); P(PointerEventKind.Up, 300, 200);
        P(PointerEventKind.Move, 310, 210); P(PointerEventKind.Down, 310, 210, PointerButton.Secondary); P(PointerEventKind.Up, 310, 210, PointerButton.Secondary);
        P(PointerEventKind.Move, 320, 220); P(PointerEventKind.Down, 320, 220, PointerButton.Middle); P(PointerEventKind.Up, 320, 220, PointerButton.Middle);
        // One wheel notch toward the screen (zoom in).
        s.Js.Wheel(120, 320, 220); s.Frame(frame++);
        // Shift held: the page cancels pointerdown, so no mouse events until up, but a click (and OrbitControls pans).
        s.Js.Key(true, "Shift", "ShiftLeft"); s.Frame(frame++);
        P(PointerEventKind.Move, 400, 200); P(PointerEventKind.Down, 400, 200); P(PointerEventKind.Move, 410, 205); P(PointerEventKind.Up, 410, 205);
        s.Js.Key(false, "Shift", "ShiftLeft"); s.Frame(frame++);
        // Chorded buttons: right pressed while left is down, then released.
        P(PointerEventKind.Move, 200, 200); P(PointerEventKind.Down, 200, 200); P(PointerEventKind.Down, 200, 200, PointerButton.Secondary);
        P(PointerEventKind.Up, 200, 200, PointerButton.Secondary); P(PointerEventKind.Up, 200, 200);
        // The window loses and regains the OS focus (engine only: window blur / focus, document.hasFocus()).
        s.Js.Focus(false); s.Frame(frame++); s.Js.Focus(true); s.Frame(frame++);
        i = frame;
    }

    private static Dictionary<string, double> Compare(string enginePng, string chromePng)
    {
        var (ew, eh, e) = EnvLight.ReadPng(enginePng);
        var (cw, ch, c) = EnvLight.ReadPng(chromePng);
        if (ew != cw || eh != ch) return new() { ["sizeMismatch"] = 1 };
        long sum = 0; int over8 = 0, over32 = 0, max = 0, n = ew * eh;
        for (int p = 0; p < n; p++)
        {
            int m = 0;
            for (int k = 0; k < 3; k++) { int d = Math.Abs(c[p * 4 + k] - e[p * 4 + k]); sum += d; if (d > m) m = d; }
            if (m > 8) over8++; if (m > 32) over32++; if (m > max) max = m;
        }
        return new() { ["mean"] = Math.Round(sum / (3.0 * n), 3), ["max"] = max, ["over8Share"] = Math.Round((double)over8 / n, 5), ["over32Share"] = Math.Round((double)over32 / n, 5) };
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, double>))]
internal sealed partial class J9bJson : System.Text.Json.Serialization.JsonSerializerContext { }
