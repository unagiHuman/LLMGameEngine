using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using PointerSample = Engine.Gameplay.PointerSample;

namespace Samples.ThreeJs;

// J4 page modes: a game's page (src/shell.html + src/index.js, unchanged) on the engine. The game folder is only read.
//   page <gameDir> <query> <out.png> <out.json> [--atlas atlas.png] [--size WxH] [--copy]   load, wait for window.ready, readPixels
//   page-controls <gameDir> <outDir>        A's checkUI flow with GameWindow-shaped input from C#
//   page-stats <gameDir> <out.json> [--immediate]   ?stats=1 shown 1920x1080: the page's own 30 s mean/p95 and an engine breakdown
//              [--query "?stats=1&..."]  J15: another query (it must keep stats=1); the managed bytes allocated per frame are added
//              [--record-breakdown] [--alloc-types]  J21: the record time by part; the GC's allocation samples by type
internal static class Page
{
    private const int PW = 1920, PH = 1080;

    private static string Eval(ThreeJsSession s, string expr) => s.Js.Call("evaluate", expr);
    private static double Since(long t) => Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    private static double ProcessMs() => (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;

    internal static int Check(string[] all)
    {
        var args = Program.Positional(all);
        string atlas = null;
        for (int k = 0; k < all.Length - 1; k++) if (all[k] == "--atlas") atlas = all[k + 1];
        var o = SessionOptions.Parse(all, new() { PageDir = args[1], PageQuery = args[2], Width = PW, Height = PH });
        long t0 = Stopwatch.GetTimestamp();
        using var s = new ThreeJsSession(o);
        double loadedMs = ProcessMs();
        int i = 0;
        // Frames run the page's requestAnimationFrame callbacks until it sets window.ready (a capture query is ready at load).
        while (Eval(s, "window.ready === true") != "true")
        {
            if (i > 600) throw new InvalidOperationException("PAGE_NOT_READY after 600 frames");
            s.Frame(i++);
        }
        double readyMs = ProcessMs();
        s.Frame(i++); // the frame that carries the load-time drawing (or the next page frame)
        s.Drain();
        double firstFrameMs = ProcessMs();
        s.Capture(args[3]);
        s.Drain();
        string atlasInfo = atlas != null ? s.Js.Call("dumpCanvas2D", atlas) : null;
        var logs = JsonDocument.Parse(s.Js.Call("takeLogs")).RootElement;
        File.WriteAllText(args[4], s.Summary(new()
        {
            ["page"] = Path.GetFullPath(o.PageDir), ["query"] = o.PageQuery, ["framesUntilReady"] = i - 1,
            ["startup"] = new Dictionary<string, object> { ["processToPageLoadedMs"] = loadedMs, ["processToReadyMs"] = readyMs, ["processToFirstFrameDoneMs"] = firstFrameMs, ["pageLoadMs"] = s.ScriptLoadMs },
            ["png"] = args[3], ["sha256"] = Program.Sha(File.ReadAllBytes(args[3])),
            ["atlas"] = atlasInfo is null or "none" ? atlasInfo : JsonDocument.Parse(atlasInfo).RootElement,
            ["three"] = ThreeBuild(o.PageDir), ["console"] = logs,
        }));
        return 0;
    }

    // three.js the page imports: its build files against the engine's r174 copy.
    private static Dictionary<string, object> ThreeBuild(string dir)
    {
        var r = new Dictionary<string, object>();
        string root = Path.Combine(dir, "node_modules", "three");
        r["version"] = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "package.json"))).RootElement.GetProperty("version").GetString();
        foreach (var f in new[] { "three.module.js", "three.core.js" })
        {
            string p = Path.Combine(root, "build", f);
            if (File.Exists(p)) r[f] = Program.Sha(File.ReadAllBytes(p));
        }
        return r;
    }

    // A's checkUI: Space, 3 -> #track 4; ArrowRight -> 4.016667; h -> panel hidden; drag turns, w held 320 ms moves;
    // window 1134x656 -> canvas 1134x656. Keys and pointer as GameWindow values; DOM values read by evaluating JS.
    internal static int Controls(string[] all)
    {
        var args = Program.Positional(all);
        string dir = args[2]; Directory.CreateDirectory(dir);
        var o = SessionOptions.Parse(all, new() { PageDir = args[1], PageQuery = "", Width = PW, Height = PH, Visible = true, RealTime = true });
        using var s = new ThreeJsSession(o);
        int i = 0;
        var steps = new List<Dictionary<string, object>>();
        void Run(double ms) { long t = Stopwatch.GetTimestamp(); do s.Frame(i++); while (Since(t) < ms); }
        void Key(bool down, string key, string code) => s.Js.Key(down, key, code);
        void Press(string key, string code) { Key(true, key, code); Key(false, key, code); }
        double Track() => double.Parse(JsonDocument.Parse(Eval(s, "document.getElementById('track').value")).RootElement.GetString(), System.Globalization.CultureInfo.InvariantCulture);
        string Shot(string name) { string p = Path.Combine(dir, name); s.Capture(p); s.Drain(); return Program.Sha(s.Js.LastReadback); }
        void Step(string name, object value, bool ok) { steps.Add(new() { ["step"] = name, ["value"] = value, ["ok"] = ok }); Console.WriteLine($"{name}: {value} {(ok ? "ok" : "FAILED")}"); }

        while (Eval(s, "window.ready === true") != "true") { if (i > 600) throw new InvalidOperationException("PAGE_NOT_READY"); s.Frame(i++); }
        Run(200);
        Shot("ui.png");
        Press(" ", "Space"); Press("3", "Digit3");
        Run(140);
        double t1 = Track(); Step("Space, 3 -> #track", t1, t1 == 4);
        Press("ArrowRight", "ArrowRight");
        Run(120);
        double t2 = Track(); Step("ArrowRight -> #track", t2, Math.Abs(t2 - 4.016667) < .001);
        Press("h", "KeyH");
        Run(50);
        string hidden = Eval(s, "document.getElementById('panel').hidden");
        Step("h -> panel hidden", hidden, hidden == "true");
        string before = Shot("before.png");
        // Drag from (360,370) to (458,399) in 10 steps, as A's checkUI moves the mouse.
        var mouse = new PointerKey(InputSource.Mouse, "mouse0");
        long seq = 0;
        void P(PointerEventKind kind, float x, float y) => s.Js.Pointer(new PointerSample(++seq, mouse, kind, new Vector2(x, y), PointerButton.Primary, PW, PH));
        P(PointerEventKind.Move, 360, 370); P(PointerEventKind.Down, 360, 370); s.Frame(i++);
        for (int k = 1; k <= 10; k++) { P(PointerEventKind.Move, 360 + 98f * k / 10, 370 + 29f * k / 10); s.Frame(i++); }
        P(PointerEventKind.Up, 458, 399); Run(50);
        string turn = Shot("turn.png");
        Step("drag turns the view (image changes)", turn != before, turn != before);
        Key(true, "w", "KeyW"); Run(320); Key(false, "w", "KeyW"); Run(50);
        string move = Shot("move.png");
        Step("w held 320 ms moves (image changes)", move != turn, move != turn);
        Extra.SetClientSize(s.Window.Handle, 1134, 656);
        for (int k = 0; k < 100 && (s.Window.Width, s.Window.Height) != (1134, 656); k++) { s.Window.PumpEvents(); Thread.Sleep(2); }
        s.FollowWindow();
        Run(350);
        string size = Eval(s, "[document.querySelector('canvas').width, document.querySelector('canvas').height]");
        Step("window 1134x656 -> canvas", size, size.Replace(" ", "").Replace("\n", "") == "[1134,656]");
        s.Drain();
        var logs = JsonDocument.Parse(s.Js.Call("takeLogs")).RootElement;
        File.WriteAllText(Path.Combine(dir, "controls.json"), s.Summary(new() { ["steps"] = steps, ["frames"] = i, ["console"] = logs }));
        return steps.All(x => (bool)x["ok"]) ? 0 : 3;
    }

    // ?stats=1: the page measures 30 s of requestAnimationFrame intervals and console.logs mean/p95 (window.frameStats).
    internal static int Stats(string[] all)
    {
        var args = Program.Positional(all);
        var gpu = new GpuFrameStatistics();
        int qi = Array.IndexOf(all, "--query");
        var o = SessionOptions.Parse(all, new() { PageDir = args[1], PageQuery = qi >= 0 ? all[qi + 1] : "?stats=1", Width = PW, Height = PH, Visible = true, RealTime = true, GpuStatistics = gpu });
        long t0 = Stopwatch.GetTimestamp();
        using var s = new ThreeJsSession(o);
        double loadedMs = ProcessMs();
        var rows = new List<(double interval, double js, double callbacks, double submit, double loop, WebGl2CommandFrame frame)>();
        var allocated = new List<double>();
        // J21: the managed bytes by phase (JS frame, submit = record on GPU1, event loop + the harness's Evals), and with
        // --alloc-types the GC's allocation samples (about one per 100 KB) by type name.
        var allocJs = new List<double>(); var allocSubmit = new List<double>(); var allocRest = new List<double>();
        using var allocTypes = Array.IndexOf(all, "--alloc-types") >= 0 ? new J21AllocTypes() : null;
        int pi = Array.IndexOf(all, "--js-profile");
        string profile = pi >= 0 ? all[pi + 1] : null; // J20: V8 CPU profile (.cpuprofile) of the frames after the page is ready
        var cpus = new List<uint>(); // J20: the game (JS) thread's logical processor at the start and end of each JS frame
        int i = 0; double readyMs = double.NaN; long last = Stopwatch.GetTimestamp(), start = 0;
        KeyValuePair<string, long>[] breakdown0 = null; int draws0 = 0; // J21 --record-breakdown: at the first measured frame
        while (s.Window.IsOpen)
        {
            long a = Stopwatch.GetTimestamp(), bytes0 = GC.GetTotalAllocatedBytes(false);
            s.Window.PumpEvents();
            long cb = s.Js.CallbackTicks;
            uint cpu0 = J20.Cpu();
            var f = s.CallFrame(i++);
            long b = Stopwatch.GetTimestamp(), bytes1 = GC.GetTotalAllocatedBytes(false);
            if (start != 0) { cpus.Add(cpu0); cpus.Add(J20.Cpu()); }
            double callbacks = (s.Js.CallbackTicks - cb) * 1000.0 / Stopwatch.Frequency;
            s.SubmitFrame(f, false);
            long c = Stopwatch.GetTimestamp(), bytes2 = GC.GetTotalAllocatedBytes(false);
            s.Js.RunEventLoop();
            long d = Stopwatch.GetTimestamp();
            if (double.IsNaN(readyMs) && Eval(s, "window.ready === true") == "true")
            {
                readyMs = ProcessMs(); start = d; if (profile != null) ProfileStart(s);
                if (s.Options.RecordBreakdown) { s.Drain(); breakdown0 = s.Backend.RecordBreakdown(); draws0 = s.Backend.Draws; }
                allocTypes?.Start();
            }
            if (start != 0) { rows.Add((Ms(d - last), Ms(b - a) - callbacks, callbacks, Ms(c - b), Ms(d - c), f)); allocated.Add(GC.GetTotalAllocatedBytes(false) - bytes0); }
            last = d;
            bool finished = Eval(s, "window.frameStats !== undefined") == "true";
            if (start != 0) { long e = GC.GetTotalAllocatedBytes(false); allocJs.Add(bytes1 - bytes0); allocSubmit.Add(bytes2 - bytes1); allocRest.Add(e - bytes2); }
            if (finished) break;
            if (start != 0 && Ms(d - start) > 60000) break;
        }
        long end = Stopwatch.GetTimestamp();
        if (profile != null) ProfileStop(s, profile);
        s.Drain();
        Dictionary<string, object> breakdown = null;
        if (breakdown0 != null)
        {
            // Per recorded frame (the frames after the first measured one), and per draw in ns.
            var b1 = s.Backend.RecordBreakdown(); int frames = Math.Max(1, rows.Count - 1), draws = Math.Max(1, s.Backend.Draws - draws0);
            breakdown = new() { ["frames"] = frames, ["drawsPerFrame"] = (double)draws / frames };
            for (int k = 0; k < b1.Length; k++)
                breakdown[b1[k].Key] = new Dictionary<string, object> { ["msPerFrame"] = Math.Round(Ms(b1[k].Value - breakdown0[k].Value) / frames, 4), ["nsPerDraw"] = Math.Round(Ms(b1[k].Value - breakdown0[k].Value) * 1e6 / draws, 1) };
        }
        var frameStats = JsonDocument.Parse(Eval(s, "window.frameStats ?? null")).RootElement;
        var (gi, gi95, gm, gp95) = gpu.Summarize(start, end);
        var done = rows.Where(r => r.frame?.Completed == true).ToList();
        var logs = JsonDocument.Parse(s.Js.Call("takeLogs")).RootElement;
        File.WriteAllText(args[2], s.Summary(new()
        {
            ["pageFrameStats"] = frameStats, ["console"] = logs,
            ["startup"] = new Dictionary<string, object> { ["processToPageLoadedMs"] = loadedMs, ["processToReadyMs"] = readyMs },
            ["frames"] = rows.Count,
            ["engineMs"] = new Dictionary<string, object>
            {
                ["loopInterval"] = Program.Stats(rows.Select(r => r.interval)),
                ["jsFrame (rAF callbacks writing commands)"] = Program.Stats(rows.Select(r => r.js)),
                ["commandCopy (C# callbacks: overflow and large-data copies, links)"] = Program.Stats(rows.Select(r => r.callbacks)),
                ["submitAndPresent (GPU1 BeginPresent: record + present wait)"] = Program.Stats(rows.Select(r => r.submit)),
                ["record (WebGL2 commands -> Vulkan)"] = Program.Stats(done.Select(r => Ms(r.frame.RecordEndTicks - r.frame.RecordStartTicks))),
                ["eventLoop"] = Program.Stats(rows.Select(r => r.loop)),
            },
            ["managedBytesPerFrame"] = Program.Stats(allocated),
            ["managedBytesPerFrameByPhase"] = new Dictionary<string, object> { ["js (pump + rAF)"] = Program.Stats(allocJs), ["submit (record on GPU1)"] = Program.Stats(allocSubmit), ["eventLoop + harness"] = Program.Stats(allocRest) },
            ["allocationSamplesByType"] = allocTypes?.Top(15),
            ["recordBreakdown"] = breakdown,
            ["jsThreadCpus"] = CpuShares(cpus),
            ["engineGpu"] = new Dictionary<string, object> { ["gpuMeanMs"] = gm, ["gpuP95Ms"] = gp95, ["gpuIntervalMeanMs"] = gi, ["gpuIntervalP95Ms"] = gi95 },
        }));
        return frameStats.ValueKind == JsonValueKind.Object ? 0 : 3;
    }
    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    // J20: the V8 CPU profiler through node:inspector in the page's own thread (Session.post answers synchronously there),
    // 100 us sampling, from the first ready frame to the end (the page's warm frames included).
    private static void ProfileStart(ThreeJsSession s) => Eval(s, "(() => { const S = __engineRequire('node:inspector').Session; " +
        "const x = globalThis.__j20prof = new S(); x.connect(); x.post('Profiler.enable'); x.post('Profiler.setSamplingInterval', {interval: 100}); " +
        "x.post('Profiler.start'); return 'ok'; })()");
    private static void ProfileStop(ThreeJsSession s, string path)
    {
        string json = Eval(s, "(() => { let r = null; globalThis.__j20prof.post('Profiler.stop', (e, v) => { r = e ? 'error: ' + e.message : JSON.stringify(v.profile); }); " +
            "globalThis.__j20prof.disconnect(); return r; })()");
        if (json == null || json.StartsWith("error")) throw new InvalidOperationException("J20_PROFILE: " + (json ?? "no answer (asynchronous?)"));
        File.WriteAllText(path, json);
    }
    // J20: how often the JS thread was seen on each efficiency class (hybrid CPU: the lower class is the E-cores).
    private static Dictionary<string, object> CpuShares(List<uint> cpus)
    {
        var cls = J20.EfficiencyClasses();
        var r = new Dictionary<string, object> { ["samples"] = cpus.Count };
        foreach (var g in cpus.GroupBy(c => c < cls.Length ? cls[c] : -1).OrderBy(g => g.Key))
            r["efficiencyClass" + g.Key] = Math.Round(g.Count() * 1.0 / Math.Max(1, cpus.Count), 3);
        r["byCpu"] = cpus.GroupBy(c => c).OrderBy(g => g.Key).ToDictionary(g => g.Key.ToString(), g => (object)g.Count());
        return r;
    }

    // J6: GPU time of every section of the frame (WebGl2BackendOptions.PassTimestamps), shown window 1920x1080, real time.
    // After the page is ready and --warm frames (60), --frames frames (300) are kept; the medians are per section (frames with
    // the most common section list) and per kind (sum over the frame). --draw-timestamps adds a section per draw.
    // (The J6 report's in-process A/B, alternating 20 frames with and without a change, used a temporary switch that is not kept.)
    internal static int Passes(string[] all)
    {
        var args = Program.Positional(all);
        int frames = 300, warm = 60;
        for (int k = 0; k < all.Length - 1; k++) { if (all[k] == "--frames") frames = int.Parse(all[k + 1]); if (all[k] == "--warm") warm = int.Parse(all[k + 1]); }
        var engineGpu = new GpuFrameStatistics();
        var o = SessionOptions.Parse(all, new() { PageDir = args[1], PageQuery = args[2], Width = PW, Height = PH, Visible = true, RealTime = true, GpuStatistics = engineGpu });
        o.PassTimestamps = !all.Contains("--no-timestamps");
        long keptStart = 0;
        using var s = new ThreeJsSession(o);
        var kept = new List<WebGl2CommandFrame>();
        int i = 0; bool ready = false; long t0 = Stopwatch.GetTimestamp();
        while (s.Window.IsOpen && kept.Count < frames)
        {
            s.Window.PumpEvents();
            var f = s.CallFrame(i++);
            s.SubmitFrame(f, false);
            s.Js.RunEventLoop();
            if (!ready) { ready = Eval(s, "window.ready === true") == "true"; if (!ready && Since(t0) > 120000) throw new InvalidOperationException("PAGE_NOT_READY"); continue; }
            if (warm-- > 0) continue;
            if (keptStart == 0) keptStart = Stopwatch.GetTimestamp();
            if (f != null) kept.Add(f);
        }
        long keptEnd = Stopwatch.GetTimestamp();
        s.Drain();
        var (gi, gi95, gm, gp95) = engineGpu.Summarize(keptStart, keptEnd);
        var done = kept.Where(f => f.Completed).ToList();
        static string Kind(string label) => label.StartsWith("pass") ? "pass" : label.Split(' ')[0] switch { "create" => "create image", "output" => "output end", "frame" => "frame start", var k => k };
        var bySignature = done.GroupBy(f => string.Join("|", f.GpuSections.Select(x => x.Key))).OrderByDescending(g => g.Count()).ToList();
        var main = bySignature.FirstOrDefault()?.ToList() ?? [];
        var sections = new List<Dictionary<string, object>>();
        if (main.Count > 0)
            for (int k = 0; k < main[0].GpuSections.Count; k++)
            {
                int kk = k;
                sections.Add(new() { ["index"] = k, ["label"] = main[0].GpuSections[k].Key, ["ms"] = Program.Stats(main.Select(f => f.GpuSections[kk].Value)) });
            }
        var kinds = done.SelectMany(f => f.GpuSections.Select(x => Kind(x.Key))).Distinct().ToList();
        var perKind = kinds.ToDictionary(kind => kind, kind => (object)Program.Stats(done.Select(f => f.GpuSections.Where(x => Kind(x.Key) == kind).Sum(x => x.Value))));
        var logs = JsonDocument.Parse(s.Js.Call("takeLogs")).RootElement;
        File.WriteAllText(args[3], s.Summary(new()
        {
            ["query"] = o.PageQuery, ["timestamps"] = o.PassTimestamps, ["framesKept"] = kept.Count, ["framesCompleted"] = done.Count,
            ["drawsPerFrame (whole run)"] = (double)s.Backend.Draws / Math.Max(1, i),
            ["gpuFrameMs (backend part of the engine frame)"] = Program.Stats(done.Select(f => f.GpuMilliseconds)),
            ["engineGpu (whole engine frame)"] = new Dictionary<string, object> { ["gpuMeanMs"] = gm, ["gpuP95Ms"] = gp95, ["gpuIntervalMeanMs"] = gi, ["gpuIntervalP95Ms"] = gi95 },
            ["sectionSumMs"] = Program.Stats(done.Select(f => f.GpuSections.Sum(x => x.Value))),
            ["perKindMs"] = perKind,
            ["signatures"] = bySignature.Select(g => new Dictionary<string, object> { ["frames"] = g.Count(), ["sections"] = g.First().GpuSections.Count }).ToList(),
            ["sections (most common list)"] = sections, ["console"] = logs,
        }));
        return 0;
    }
}

/// <summary>J21 page-stats --alloc-types: the runtime's GC AllocationTick events (one per ~100 KB allocated, with the type
/// that crossed the mark) counted by type name, from the first measured frame on. A diagnostic: which types make the
/// managed bytes per frame.</summary>
sealed class J21AllocTypes : System.Diagnostics.Tracing.EventListener
{
    readonly Dictionary<string, (long count, long bytes)> types = new();
    volatile bool on;
    public void Start() => on = true;
    protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
    }
    protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
    {
        if (!on || e.EventName == null || !e.EventName.StartsWith("GCAllocationTick", StringComparison.Ordinal) || e.PayloadNames == null) return;
        int ti = e.PayloadNames.IndexOf("TypeName"), ai = e.PayloadNames.IndexOf("AllocationAmount64");
        string type = ti >= 0 ? e.Payload[ti] as string ?? "?" : "?";
        long amount = ai >= 0 ? Convert.ToInt64(e.Payload[ai]) : 0;
        lock (types) { types.TryGetValue(type, out var v); types[type] = (v.count + 1, v.bytes + amount); }
    }
    public List<Dictionary<string, object>> Top(int n)
    {
        lock (types) return types.OrderByDescending(kv => kv.Value.count).Take(n)
            .Select(kv => new Dictionary<string, object> { ["type"] = kv.Key, ["samples"] = kv.Value.count, ["bytes"] = kv.Value.bytes }).ToList();
    }
}
