using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Js.Ecs;
using Engine.Simulation;
using Microsoft.JavaScript.NodeApi;

namespace Samples.ThreeJs;

// J12 modes: many boids moved by EcsWorld systems (Q32.32), drawn by three.js InstancedMesh through EcsRenderBridge.
//   ecs-scale <out.json> --count N [--camera full|half] [--immediate] [--present-path DxgiFlip] [--min-ticks 600] [--max-ticks 4] [--shot png]
//       shown 1920x1080, real time (64 Hz, at most --max-ticks per frame): tick / frame breakdown, bytes, allocation, GC, CPU use
//   ecs-scale-cpu <out.json> --count N [--min-ticks 600] [--hash-ticks T] [--noop-ticks T]
//       no JS and no GPU: ECS step + bridge Apply + bridge Write per tick (reference); per-tick Save() hashes; an empty system
//   ecs-scale-limits <out.json>   what one EcsWorld holds (profiles) and where it stops
// One EcsWorld holds at most 8192 entities (EcsScaleProfile.Test8192, the largest). N above that is split into shards of at
// most 8192 (worlds of the same schema and system); each shard has its own bridge and InstancedMesh. Boids see the boids of
// every shard: at the start of a tick the accepted state of all shards is read (NumericChunks) into one grid, then each
// shard's system writes only its own entities (SetNumericRows).
internal static class EcsScale
{
    internal static readonly ComponentId BoidId = ComponentId.Parse("a1200000-0000-4000-8000-000000000001");
    private static FieldId F(int n) => FieldId.Parse($"a1200000-0000-4000-8000-{n:x12}");
    // Logical order: position xyz, velocity xyz, orientation xyzw (Q32.32 raw).
    internal static readonly FieldId[] Fields = [F(0x101), F(0x102), F(0x103), F(0x104), F(0x105), F(0x106), F(0x107), F(0x108), F(0x109), F(0x10a)];
    private static readonly string[] Names = ["px", "py", "pz", "vx", "vy", "vz", "qx", "qy", "qz", "qw"];
    internal static readonly EcsComponentSchema Schema = new(BoidId, "boid", 1,
        Fields.Select((f, i) => new EcsFieldSchema(f, Names[i], EcsValueKind.Int64, EcsValue.FromInt64(i == 9 ? Q.One : 0))));
    internal static readonly EcsSystemDefinition FlockSystem = new("flock", [BoidId], [BoidId]);
    internal static readonly EcsRenderPose Pose = new(new(BoidId, Fields[0]), new(BoidId, Fields[1]), new(BoidId, Fields[2]))
    { OrientationX = new(BoidId, Fields[6]), OrientationY = new(BoidId, Fields[7]), OrientationZ = new(BoidId, Fields[8]), OrientationW = new(BoidId, Fields[9]) };
    internal const int ShardMax = 8192;

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    private static string Arg(string[] all, string name, string fallback) { int i = Array.IndexOf(all, name); return i >= 0 && i + 1 < all.Length ? all[i + 1] : fallback; }

    // ---------------------------------------------------------------------------------------------------------------
    internal static int Window(string[] all)
    {
        var args = Program.Positional(all);
        int count = int.Parse(Arg(all, "--count", "10000")), minTicks = int.Parse(Arg(all, "--min-ticks", "600")), maxTicks = int.Parse(Arg(all, "--max-ticks", "4"));
        int warmTicks = int.Parse(Arg(all, "--warm-ticks", "64"));
        string camera = Arg(all, "--camera", "full"), shot = Arg(all, "--shot", null);
        // --draw-only: after the warm-up ticks the ECS stops; every frame still writes all matrices (alpha moves) and draws.
        bool drawOnly = all.Contains("--draw-only");
        double maxSeconds = double.Parse(Arg(all, "--max-seconds", "240"), CultureInfo.InvariantCulture);
        var flock = new BoidFlock(count);
        var bridges = flock.Worlds.Select(w => new EcsRenderBridge(w.Schemas, Pose, [EcsRenderKind.WithComponent(0, "boid", BoidId, w.Count)])).ToArray();
        foreach (var (b, w) in bridges.Zip(flock.Worlds)) b.Rebuild(w);
        var timing = GC.AllocateArray<double>(4, pinned: true);
        var gpu = new Engine.Rendering.Vulkan.GpuFrameStatistics();
        var o = SessionOptions.Parse(all, new()
        {
            Entry = "ecs-scale-entry.js", Width = 1920, Height = 1080, Visible = true, GpuStatistics = gpu,
            Globals = g =>
            {
                g["scaleConfig"] = J.Write(new Dictionary<string, object> { ["count"] = count, ["side"] = flock.Side, ["camera"] = camera, ["shards"] = flock.Shards });
                var arr = JSValue.CreateArray(bridges.Length);
                for (int i = 0; i < bridges.Length; i++) arr[i] = Shared(bridges[i]);
                g["__ecsShards"] = arr;
                g["__timing"] = JSValue.CreateExternalArrayBuffer(timing.AsMemory());
            },
        });
        var rows = new List<Row>(8192);
        var proc = Process.GetCurrentProcess();
        string visible = null;
        int gc0 = 0, gc1 = 0, gc2 = 0; long allocStep = 0; double cpuStart = 0; TimeSpan pause0 = TimeSpan.Zero;
        using (var s = new ThreeJsSession(o))
        {
            long t0 = Stopwatch.GetTimestamp(), last = t0, measureFrom = 0, measureTick = 0; int frame = 0;
            long copied0 = s.Js.CopiedBytes, cb0 = s.Js.CallbackTicks;
            while (s.Window.IsOpen)
            {
                double now = Ms(Stopwatch.GetTimestamp() - t0) / 1000;
                if (measureFrom == 0 && flock.Tick >= warmTicks)
                {
                    measureFrom = Stopwatch.GetTimestamp(); measureTick = flock.Tick;
                    gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2); pause0 = GC.GetTotalPauseDuration();
                    proc.Refresh(); cpuStart = proc.TotalProcessorTime.TotalMilliseconds;
                    s.Js.Call("resetGc");
                }
                if (measureFrom != 0 && (drawOnly ? rows.Count >= minTicks : flock.Tick - measureTick >= minTicks && rows.Count >= 120)) break;
                if (Ms(Stopwatch.GetTimestamp() - t0) > maxSeconds * 1000) break;
                // Game time follows the clock; at most maxTicks per frame (behind the clock when a tick costs more).
                long target = drawOnly && measureFrom != 0 ? flock.Tick : (long)(now * 64); int n = 0;
                var r = new Row();
                while (flock.Tick < target && n < maxTicks)
                {
                    long a0 = GC.GetAllocatedBytesForCurrentThread();
                    long b0 = Stopwatch.GetTimestamp(); var ch = flock.Step(); long b1 = Stopwatch.GetTimestamp();
                    long a1 = GC.GetAllocatedBytesForCurrentThread();
                    for (int k = 0; k < bridges.Length; k++) bridges[k].Apply(ch[k]);
                    long b2 = Stopwatch.GetTimestamp();
                    r.BridgeAlloc += GC.GetAllocatedBytesForCurrentThread() - a1; r.StepAlloc += a1 - a0;
                    r.Step += Ms(b1 - b0); r.Apply += Ms(b2 - b1); r.Gather += flock.Last.Gather; r.Grid += flock.Last.Grid; r.System += flock.Last.System;
                    r.Chunks += flock.Last.Chunks; r.SetRows += flock.Last.SetRows; n++;
                }
                r.Ticks = n;
                double alpha = drawOnly && measureFrom != 0 ? (frame % 60) / 59.0 : Math.Clamp(now * 64 - flock.Tick, 0, 1);
                long w0 = Stopwatch.GetTimestamp(); long g1 = GC.GetAllocatedBytesForCurrentThread();
                foreach (var b in bridges) b.Write(alpha);
                r.BridgeAlloc += GC.GetAllocatedBytesForCurrentThread() - g1; long w1 = Stopwatch.GetTimestamp();
                s.Window.PumpEvents();
                long cbBefore = s.Js.CallbackTicks, copiedBefore = s.Js.CopiedBytes;
                var f = s.CallFrame(frame++); long w2 = Stopwatch.GetTimestamp();
                s.SubmitFrame(f, false); long w3 = Stopwatch.GetTimestamp();
                s.Js.RunEventLoop();
                long d = Stopwatch.GetTimestamp();
                r.Write = Ms(w1 - w0); r.Js = Ms(w2 - w1); r.Submit = Ms(w3 - w2); r.Interval = Ms(d - last);
                r.EcsUpdate = timing[0]; r.Render = timing[1]; r.Copied = s.Js.CopiedBytes - copiedBefore; r.Callback = Ms(s.Js.CallbackTicks - cbBefore); r.Frame = f;
                if (measureFrom != 0) { rows.Add(r); allocStep += r.StepAlloc; }
                last = d;
            }
            long end = Stopwatch.GetTimestamp();
            visible = s.Js.Call("visibleFraction"); // the matrices of the last frame
            proc.Refresh(); double cpuMs = proc.TotalProcessorTime.TotalMilliseconds - cpuStart;
            if (shot != null) { s.Capture(Path.GetFullPath(shot)); }
            s.Drain();
            var (gi, gi95, gm, gp95) = gpu.Summarize(measureFrom, end);
            var done = rows.Where(x => x.Frame?.Completed == true).ToList();
            double seconds = Ms(end - measureFrom) / 1000;
            long ticks = rows.Sum(x => x.Ticks);
            var jsGc = s.Js.Call("gcStats");
            File.WriteAllText(args[1], s.Summary(new()
            {
                ["j12"] = Common(flock, camera), ["drawOnly"] = drawOnly,
                ["visibleFraction"] = System.Text.Json.JsonDocument.Parse(visible).RootElement, ["motionAtEnd"] = flock.Metrics(),
                ["measuredSeconds"] = seconds, ["frames"] = rows.Count, ["ticks"] = ticks, ["ticksPerSecond"] = ticks / seconds, ["framesPerSecond"] = rows.Count / seconds,
                ["keepsUpWithRealTime"] = ticks / seconds >= 63, ["maxTicksPerFrame"] = maxTicks, ["framesAtTickCap"] = rows.Count(x => x.Ticks == maxTicks),
                ["msPerFrame"] = new Dictionary<string, object>
                {
                    ["interval"] = Program.Stats(rows.Select(x => x.Interval)),
                    ["ecsStep (all ticks of the frame)"] = Program.Stats(rows.Select(x => x.Step)),
                    ["bridgeApply (all ticks)"] = Program.Stats(rows.Select(x => x.Apply)),
                    ["bridgeWrite (interpolate + matrices)"] = Program.Stats(rows.Select(x => x.Write)),
                    ["js (ecs.update + render + C# callbacks)"] = Program.Stats(rows.Select(x => x.Js)),
                    ["js.ecsUpdate"] = Program.Stats(rows.Select(x => x.EcsUpdate)),
                    ["js.render"] = Program.Stats(rows.Select(x => x.Render)),
                    ["js.csCallbacks (bufferSubData copy into the arena)"] = Program.Stats(rows.Select(x => x.Callback)),
                    ["submitAndPresent (record + present wait)"] = Program.Stats(rows.Select(x => x.Submit)),
                    ["record (WebGL2 commands -> Vulkan, incl. staging copy)"] = Program.Stats(done.Select(x => Ms(x.Frame.RecordEndTicks - x.Frame.RecordStartTicks))),
                    ["backendGpu (per frame)"] = Program.Stats(done.Select(x => x.Frame.GpuMilliseconds).Where(v => v > 0)),
                },
                ["msPerTick"] = new Dictionary<string, object>
                {
                    ["ecsStep"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => x.Step / x.Ticks)),
                    ["gather (NumericChunks of all shards -> grid arrays)"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => x.Gather / x.Ticks)),
                    ["grid (counting sort)"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => x.Grid / x.Ticks)),
                    ["system callbacks (chunks + boids + SetNumericRows)"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => x.System / x.Ticks)),
                    ["system.ctxNumericChunks"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => x.Chunks / x.Ticks)),
                    ["system.setNumericRows"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => x.SetRows / x.Ticks)),
                    ["stepChanges rest (candidate, validation, change capture)"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => (x.Step - x.Gather - x.Grid - x.System) / x.Ticks)),
                    ["bridgeApply"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => x.Apply / x.Ticks)),
                },
                ["matrixBytesPerFrame (JS -> C# arena)"] = Program.Stats(rows.Select(x => (double)x.Copied)),
                ["allocBytes"] = new Dictionary<string, object>
                {
                    ["bridgePerFrame"] = Program.Stats(rows.Select(x => (double)x.BridgeAlloc)),
                    ["ecsStepPerTick"] = Program.Stats(rows.Where(x => x.Ticks > 0).Select(x => (double)x.StepAlloc / x.Ticks)),
                },
                ["dotnetGc"] = new Dictionary<string, object> { ["gen0"] = GC.CollectionCount(0) - gc0, ["gen1"] = GC.CollectionCount(1) - gc1, ["gen2"] = GC.CollectionCount(2) - gc2, ["pauseMsTotal"] = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds },
                ["jsGc"] = System.Text.Json.JsonDocument.Parse(jsGc).RootElement,
                ["cpu"] = new Dictionary<string, object> { ["processCpuMs"] = cpuMs, ["wallMs"] = seconds * 1000, ["coresBusy"] = cpuMs / (seconds * 1000), ["logicalProcessors"] = Environment.ProcessorCount,
                    ["ecsThreads"] = "1: EcsWorld.StepChanges runs on the game thread, shards one after another (StepChangesJobs would split systems, not entities: one system per world here)" },
                ["engineGpu"] = new Dictionary<string, object> { ["gpuMeanMs"] = gm, ["gpuP95Ms"] = gp95, ["gpuIntervalMeanMs"] = gi, ["gpuIntervalP95Ms"] = gi95 },
                ["shot"] = shot == null ? null : new Dictionary<string, object> { ["png"] = Path.GetFullPath(shot), ["tick"] = flock.Tick, ["sha256"] = Program.Sha(File.ReadAllBytes(Path.GetFullPath(shot))) },
            }));
        }
        foreach (var b in bridges) b.Dispose();
        return 0;
    }

    private sealed class Row
    {
        public double Interval, Step, Apply, Write, Js, Submit, EcsUpdate, Render, Callback, Gather, Grid, System, Chunks, SetRows;
        public int Ticks; public long Copied, BridgeAlloc, StepAlloc;
        public Engine.Rendering.WebGL2.WebGl2CommandFrame Frame;
    }

    private static JSValue Shared(EcsRenderBridge b)
    {
        var o = JSValue.CreateObject();
        o["describe"] = b.Describe();
        var m = JSValue.CreateArray(b.KindCount); var e = JSValue.CreateArray(b.KindCount);
        for (int i = 0; i < b.KindCount; i++) { m[i] = JSValue.CreateExternalArrayBuffer(b.Matrices(i)); e[i] = JSValue.CreateExternalArrayBuffer(b.Entities(i)); }
        o["matrices"] = m; o["entities"] = e;
        o["counts"] = JSValue.CreateExternalArrayBuffer(b.Counts); o["events"] = JSValue.CreateExternalArrayBuffer(b.Events); o["requests"] = JSValue.CreateExternalArrayBuffer(b.Requests);
        return o;
    }

    private static Dictionary<string, object> Common(BoidFlock f, string camera) => new()
    {
        ["count"] = f.Count, ["shards"] = f.Shards, ["shardSizes"] = f.Worlds.Select(w => w.Count).ToArray(), ["ecsProfile"] = "Test8192 (EntityCapacity 8192 per world)",
        ["side"] = f.Side, ["grid"] = f.G, ["camera"] = camera, ["rules"] = BoidFlock.Rules,
    };

    // ---------------------------------------------------------------------------------------------------------------
    internal static int Cpu(string[] all)
    {
        var args = Program.Positional(all);
        int count = int.Parse(Arg(all, "--count", "10000")), minTicks = int.Parse(Arg(all, "--min-ticks", "600"));
        int hashTicks = int.Parse(Arg(all, "--hash-ticks", "0")), noopTicks = int.Parse(Arg(all, "--noop-ticks", "64"));
        var flock = new BoidFlock(count);
        var result = new Dictionary<string, object> { ["j12"] = Common(flock, "none") };
        if (hashTicks > 0)
        {
            // Determinism: per tick, SHA-256 over every shard's Save() in shard order (no bridge, no JS).
            var hashes = new List<string>(); var saveMs = new List<double>(); long bytes = 0;
            for (int t = 0; t < hashTicks; t++)
            {
                flock.Step();
                long a = Stopwatch.GetTimestamp();
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                bytes = 0;
                foreach (var w in flock.Worlds) { var b = w.Save(); bytes += b.Length; sha.AppendData(b); }
                saveMs.Add(Ms(Stopwatch.GetTimestamp() - a));
                hashes.Add(flock.Tick + " " + Convert.ToHexStringLower(sha.GetHashAndReset()));
            }
            File.WriteAllLines(Path.ChangeExtension(args[1], ".hashes.txt"), hashes);
            result["hashTicks"] = hashTicks; result["saveBytesAllShards"] = bytes; result["saveAndHashMs"] = Program.Stats(saveMs);
            result["hashesSha256"] = Program.Sha(Encoding.UTF8.GetBytes(string.Join('\n', hashes)));
            File.WriteAllText(args[1], J.Write(result));
            return 0;
        }
        var bridges = flock.Worlds.Select(w => new EcsRenderBridge(w.Schemas, Pose, [EcsRenderKind.WithComponent(0, "boid", BoidId, w.Count)])).ToArray();
        foreach (var (b, w) in bridges.Zip(flock.Worlds)) b.Rebuild(w);
        var step = new List<double>(); var apply = new List<double>(); var write = new List<double>(); var gather = new List<double>(); var grid = new List<double>();
        var system = new List<double>(); var chunks = new List<double>(); var setRows = new List<double>(); var stepAlloc = new List<double>(); var bridgeAlloc = new List<double>();
        int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
        var metrics = new List<Dictionary<string, object>>();
        TimeSpan pause0 = TimeSpan.Zero;
        long wall0 = Stopwatch.GetTimestamp();
        for (int t = 0; t < minTicks + 16; t++)
        {
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            long b0 = Stopwatch.GetTimestamp(); var ch = flock.Step(); long b1 = Stopwatch.GetTimestamp();
            long a1 = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < bridges.Length; k++) bridges[k].Apply(ch[k]);
            long b2 = Stopwatch.GetTimestamp();
            foreach (var b in bridges) b.Write(0.5);
            long b3 = Stopwatch.GetTimestamp(); long a2 = GC.GetAllocatedBytesForCurrentThread();
            if (t + 1 is 64 or 300 or 600) metrics.Add(flock.Metrics());
            if (t == 15) { pause0 = GC.GetTotalPauseDuration(); gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2); wall0 = Stopwatch.GetTimestamp(); }
            if (t < 16) continue;
            step.Add(Ms(b1 - b0)); apply.Add(Ms(b2 - b1)); write.Add(Ms(b3 - b2)); gather.Add(flock.Last.Gather); grid.Add(flock.Last.Grid);
            system.Add(flock.Last.System); chunks.Add(flock.Last.Chunks); setRows.Add(flock.Last.SetRows); stepAlloc.Add(a1 - a0); bridgeAlloc.Add(a2 - a1);
        }
        double wall = Ms(Stopwatch.GetTimestamp() - wall0); double pauseMs = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds;
        // An empty system on the same worlds: what StepChanges costs when nothing changes (candidate copy, validation, size).
        var noop = new List<double>();
        var empty = new EcsSystemInvocation[] { new("flock", _ => { }) };
        for (int t = 0; t < noopTicks; t++) { long a = Stopwatch.GetTimestamp(); foreach (var w in flock.Worlds) w.StepChanges(empty); noop.Add(Ms(Stopwatch.GetTimestamp() - a)); }
        result["ticks"] = minTicks; result["wallMs"] = wall; result["motion"] = metrics;
        result["msPerTick"] = new Dictionary<string, object>
        {
            ["ecsStep"] = Program.Stats(step), ["gather"] = Program.Stats(gather), ["grid"] = Program.Stats(grid), ["system callbacks"] = Program.Stats(system),
            ["system.ctxNumericChunks"] = Program.Stats(chunks), ["system.setNumericRows"] = Program.Stats(setRows),
            ["system.boids (math)"] = Program.Stats(system.Zip(chunks, setRows).Select(x => x.First - x.Second - x.Third)),
            ["stepChanges rest (candidate, validation, change capture)"] = Program.Stats(step.Zip(gather, grid).Zip(system).Select(x => x.First.First - x.First.Second - x.First.Third - x.Second)),
            ["bridgeApply"] = Program.Stats(apply), ["bridgeWrite"] = Program.Stats(write),
            ["stepChanges with an empty system (all shards)"] = Program.Stats(noop),
        };
        result["allocBytesPerTick"] = new Dictionary<string, object> { ["ecsStep"] = Program.Stats(stepAlloc), ["bridgeApplyAndWrite"] = Program.Stats(bridgeAlloc) };
        result["dotnetGc"] = new Dictionary<string, object> { ["gen0"] = GC.CollectionCount(0) - gc0, ["gen1"] = GC.CollectionCount(1) - gc1, ["gen2"] = GC.CollectionCount(2) - gc2,
            ["pauseMsTotal"] = pauseMs, ["pauseMsPerTick"] = pauseMs / minTicks, ["serverGc"] = System.Runtime.GCSettings.IsServerGC, ["latencyMode"] = System.Runtime.GCSettings.LatencyMode.ToString() };
        result["ticksPerSecondPossible"] = 1000 / (Program.Stats(step)["median"] + Program.Stats(apply)["median"]);
        File.WriteAllText(args[1], J.Write(result));
        foreach (var b in bridges) b.Dispose();
        return 0;
    }

    // ---------------------------------------------------------------------------------------------------------------
    internal static int Limits(string[] all)
    {
        var args = Program.Positional(all);
        var r = new Dictionary<string, object>();
        foreach (var (name, profile) in new (string, EcsScaleProfile?)[] { ("default (null)", null), ("Test2048", EcsScaleProfile.Test2048), ("Test8192", EcsScaleProfile.Test8192) })
        {
            var lim = EcsWorld.GetScaleLimits(profile);
            var e = new Dictionary<string, object> { ["entityCapacity"] = lim.EntityCapacity, ["pendingCapacity"] = lim.PendingCapacity, ["snapshotByteCapacity"] = lim.SnapshotByteCapacity };
            foreach (int n in new[] { lim.EntityCapacity, lim.EntityCapacity + 1, 10000 })
            {
                var w = new EcsWorld([Schema], [FlockSystem], 1, profile);
                long a = Stopwatch.GetTimestamp();
                try { w.CreateEntities(BoidFlock.Definitions(0, n, 30)); e[$"create {n}"] = $"ok in {Ms(Stopwatch.GetTimestamp() - a):F1} ms, Save {w.Save().Length} bytes"; }
                catch (EcsException x) { e[$"create {n}"] = "stopped: " + x.Message; }
            }
            r[name] = e;
        }
        r["bridgeKindCapacityMax"] = 1 << 20;
        r["note"] = "EcsScaleProfile has no value above Test8192; adding one changes the public API and the save format (out of J12 scope).";
        File.WriteAllText(args[1], J.Write(r));
        return 0;
    }
}

/// <summary>Q32.32 helpers (raw Int64, 1.0 = 2^32). Multiplication floors (arithmetic shift); square root is the exact floor.</summary>
internal static class Q
{
    public const long One = 1L << 32;
    public static long From(double v) => (long)Math.Round(v * One);
    public static long Mul(long a, long b) { long hi = Math.BigMul(a, b, out long lo); return (hi << 32) | (long)((ulong)lo >> 32); }
    /// <summary>sqrt(x) for x >= 0: floor(sqrt(raw * 2^32)).</summary>
    public static long Sqrt(long x)
    {
        if (x <= 0) return 0;
        UInt128 v = (UInt128)(ulong)x << 32;
        ulong r = (ulong)Math.Sqrt((double)x * One);
        while ((UInt128)r * r > v) r--;
        while ((UInt128)(r + 1) * (r + 1) <= v) r++;
        return (long)r;
    }
    /// <summary>1/x for x in [2^28, 2^62] (0.0625 .. 2^30): 2^64 / x with a 64-bit division.</summary>
    public static long Recip(long x) => (long)((1UL << 63) / (ulong)x) << 1;
}

/// <summary>The J12 flock: N boids in shards of at most 8192 entities (one EcsWorld each, Test8192).</summary>
internal sealed class BoidFlock
{
    // Rules (the Chrome page uses the same numbers in float64).
    public const double Density = 2.0, Radius = 1.0, SepRadius = 0.35, WSep = 20, WAlign = 1.0, WCoh = 0.8, KBound = 2.0, VMax = 3.0, VMin = 1.0, Dt = 1.0 / 64;
    public const int MaxNeighbours = 8;
    public static readonly Dictionary<string, object> Rules = new()
    {
        ["density per m3"] = Density, ["neighbourRadius"] = Radius, ["separationRadius"] = SepRadius, ["wSeparation"] = WSep, ["wAlignment"] = WAlign, ["wCohesion"] = WCoh,
        ["kBound"] = KBound, ["vMax"] = VMax, ["vMin"] = VMin, ["dt"] = Dt, ["maxNeighbours"] = MaxNeighbours, ["cell"] = 1.0,
        ["order"] = "27 cells z,y,x from -1 to 1; in a cell by global index; first 8 within the radius",
    };
    private static readonly long R2 = Q.From(Radius * Radius), RS2 = Q.From(SepRadius * SepRadius), WS = Q.From(WSep), WA = Q.From(WAlign), WC = Q.From(WCoh),
        KB = Q.From(KBound), VMAX = Q.From(VMax), VMIN = Q.From(VMin), DT = Q.From(Dt), VMAX2 = Q.From(VMax * VMax), VMIN2 = Q.From(VMin * VMin), Q01 = Q.From(0.01);
    private static readonly long[] Inv = Enumerable.Range(0, MaxNeighbours + 1).Select(k => k == 0 ? 0 : Q.From(1.0 / k)).ToArray();

    public readonly int Count, Shards, G;
    public readonly double Side;
    public readonly EcsWorld[] Worlds;
    private readonly int[] shardBase;
    private readonly long half, origin; // bound half size; grid origin (raw)
    private readonly long[] px, py, pz, vx, vy, vz;
    private readonly int[] cellStart, cellItems, cellOf;
    private readonly int[] fieldSlot = new int[10]; // logical field -> sorted schema position
    private readonly EcsSystemInvocation[][] invocations;
    private readonly long[][] values; private readonly EcsEntityHandle[][] handles;
    public long Tick { get; private set; }
    public (double Gather, double Grid, double System, double Chunks, double SetRows) Last;
    private double sysMs, chunkMs, setMs;
    private long foundSum;

    /// <summary>Motion character at the start of the last tick (the Chrome page reports the same numbers): mean speed,
    /// polarisation |mean unit velocity|, mean neighbours found (of 8), share inside the cube, rms distance from the centre.</summary>
    public Dictionary<string, object> Metrics()
    {
        double speed = 0, ux = 0, uy = 0, uz = 0, rms = 0; int inside = 0; double h = Side / 2;
        for (int g = 0; g < Count; g++)
        {
            double x = px[g] / (double)Q.One, y = py[g] / (double)Q.One, z = pz[g] / (double)Q.One, a = vx[g] / (double)Q.One, b = vy[g] / (double)Q.One, c = vz[g] / (double)Q.One;
            double sp = Math.Sqrt(a * a + b * b + c * c); speed += sp; if (sp > 0) { ux += a / sp; uy += b / sp; uz += c / sp; }
            rms += x * x + y * y + z * z; if (Math.Abs(x) <= h && Math.Abs(y) <= h && Math.Abs(z) <= h) inside++;
        }
        return new() { ["tick"] = Tick, ["meanSpeed"] = speed / Count, ["polarisation"] = Math.Sqrt(ux * ux + uy * uy + uz * uz) / Count,
            ["meanNeighbours"] = foundSum / (double)Count, ["insideCube"] = inside / (double)Count, ["rmsRadiusOverSide"] = Math.Sqrt(rms / Count) / Side };
    }

    public BoidFlock(int count)
    {
        Count = count; Shards = (count + EcsScale.ShardMax - 1) / EcsScale.ShardMax;
        Side = Math.Cbrt(count / Density);
        half = Q.From(Side / 2);
        double hg = Side / 2 + 2; G = (int)Math.Ceiling(2 * hg); origin = Q.From(-hg);
        px = new long[count]; py = new long[count]; pz = new long[count]; vx = new long[count]; vy = new long[count]; vz = new long[count];
        cellStart = new int[G * G * G + 1]; cellItems = new int[count]; cellOf = new int[count];
        var sorted = EcsScale.Schema.Fields.Select(f => f.Id).ToArray();
        for (int i = 0; i < 10; i++) fieldSlot[i] = Array.IndexOf(sorted, EcsScale.Fields[i]);
        Worlds = new EcsWorld[Shards]; shardBase = new int[Shards]; invocations = new EcsSystemInvocation[Shards][]; values = new long[Shards][]; handles = new EcsEntityHandle[Shards][];
        int start = 0;
        for (int s = 0; s < Shards; s++)
        {
            int n = count / Shards + (s < count % Shards ? 1 : 0);
            shardBase[s] = start;
            var w = new EcsWorld([EcsScale.Schema], [EcsScale.FlockSystem], seed: 1, scaleProfile: EcsScaleProfile.Test8192);
            var h = w.CreateEntities(Definitions(start, n, Side));
            for (int i = 0; i < n; i++) if (h[i].Index != i) throw new InvalidOperationException("J12: handles are expected to be dense");
            Worlds[s] = w; values[s] = new long[n * 10]; handles[s] = new EcsEntityHandle[n];
            int shard = s;
            invocations[s] = [new("flock", ctx => Flock(ctx, shard))];
            start += n;
        }
    }

    // A small integer hash (the Chrome page uses the same with Math.imul): uniform values in [0, 1).
    internal static uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16; return x; }
    internal static double U(int i, int k) => Hash((uint)(i * 8 + k) + 0x9e3779b9u) / 4294967296.0;
    /// <summary>Boid i (global index): uniform in the cube, speed 2 in a random direction, facing it.</summary>
    internal static IEnumerable<EcsEntityDefinition> Definitions(int start, int n, double side)
    {
        for (int i = start; i < start + n; i++)
        {
            double x = (U(i, 0) - 0.5) * side, y = (U(i, 1) - 0.5) * side, z = (U(i, 2) - 0.5) * side;
            double dx = U(i, 3) - 0.5, dy = U(i, 4) - 0.5, dz = U(i, 5) - 0.5, l = Math.Sqrt(dx * dx + dy * dy + dz * dz) + 1e-9;
            double[] v = [x, y, z, 2 * dx / l, 2 * dy / l, 2 * dz / l, 0, 0, 0, 1];
            yield return new EcsEntityDefinition(EntityId.Parse($"a1200000-0000-4000-9000-{i:x12}"), "b/" + i.ToString(CultureInfo.InvariantCulture),
                [new EcsComponent(EcsScale.BoidId, EcsScale.Fields.Select((f, k) => new EcsFieldValue(f, EcsValue.FromInt64(Q.From(v[k])))))]);
        }
    }

    /// <summary>One tick of every shard: read the accepted state of all shards, grid, then StepChanges per shard.</summary>
    public EcsStepChangesResult[] Step()
    {
        long t0 = Stopwatch.GetTimestamp();
        for (int s = 0; s < Shards; s++)
        {
            int b = shardBase[s];
            foreach (var c in Worlds[s].NumericChunks(EcsScale.BoidId))
            {
                var h = c.Handles; var cx = c.Column(EcsScale.Fields[0]); var cy = c.Column(EcsScale.Fields[1]); var cz = c.Column(EcsScale.Fields[2]);
                var ux = c.Column(EcsScale.Fields[3]); var uy = c.Column(EcsScale.Fields[4]); var uz = c.Column(EcsScale.Fields[5]);
                for (int r = 0; r < h.Length; r++) { int g = b + h[r].Index; px[g] = cx[r]; py[g] = cy[r]; pz[g] = cz[r]; vx[g] = ux[r]; vy[g] = uy[r]; vz[g] = uz[r]; }
            }
        }
        long t1 = Stopwatch.GetTimestamp();
        BuildGrid();
        long t2 = Stopwatch.GetTimestamp();
        sysMs = chunkMs = setMs = 0; foundSum = 0;
        var result = new EcsStepChangesResult[Shards];
        for (int s = 0; s < Shards; s++) result[s] = Worlds[s].StepChanges(invocations[s]);
        long t3 = Stopwatch.GetTimestamp();
        Tick++;
        Last = (Ms(t1 - t0), Ms(t2 - t1), sysMs, chunkMs, setMs);
        _ = t3;
        return result;
    }
    private static double Ms(long t) => t * 1000.0 / Stopwatch.Frequency;

    private int CellCoord(long p) { long c = (p - origin) >> 32; return c < 0 ? 0 : c >= G ? G - 1 : (int)c; }
    private void BuildGrid()
    {
        Array.Clear(cellStart);
        for (int g = 0; g < Count; g++)
        {
            int c = (CellCoord(pz[g]) * G + CellCoord(py[g])) * G + CellCoord(px[g]);
            cellOf[g] = c; cellStart[c + 1]++;
        }
        for (int c = 0; c < cellStart.Length - 1; c++) cellStart[c + 1] += cellStart[c];
        // Stable fill (global index order inside a cell): cellStart[c] advances while filling, then shifts back.
        for (int g = 0; g < Count; g++) cellItems[cellStart[cellOf[g]]++] = g;
        for (int c = cellStart.Length - 1; c > 0; c--) cellStart[c] = cellStart[c - 1];
        cellStart[0] = 0;
    }

    private void Flock(EcsSystemContext ctx, int shard)
    {
        long t0 = Stopwatch.GetTimestamp();
        var chunks = ctx.NumericChunks(EcsScale.BoidId);
        long t1 = Stopwatch.GetTimestamp();
        var vals = values[shard]; var hs = handles[shard]; int b = shardBase[shard], row = 0;
        int sx = fieldSlot[0], sy = fieldSlot[1], sz = fieldSlot[2], svx = fieldSlot[3], svy = fieldSlot[4], svz = fieldSlot[5], sqx = fieldSlot[6], sqy = fieldSlot[7], sqz = fieldSlot[8], sqw = fieldSlot[9];
        foreach (var c in chunks)
        {
            var h = c.Handles; var cx = c.Column(EcsScale.Fields[0]); var cy = c.Column(EcsScale.Fields[1]); var cz = c.Column(EcsScale.Fields[2]);
            var ux = c.Column(EcsScale.Fields[3]); var uy = c.Column(EcsScale.Fields[4]); var uz = c.Column(EcsScale.Fields[5]);
            for (int r = 0; r < h.Length; r++, row++)
            {
                int self = b + h[r].Index;
                long x = cx[r], y = cy[r], z = cz[r], ax = 0, ay = 0, az = 0, wx = ux[r], wy = uy[r], wz = uz[r];
                // Neighbours: first 8 within the radius over the 27 cells around (fixed order).
                int found = 0; long sumVx = 0, sumVy = 0, sumVz = 0, sumDx = 0, sumDy = 0, sumDz = 0, sepX = 0, sepY = 0, sepZ = 0;
                int ccx = CellCoord(x), ccy = CellCoord(y), ccz = CellCoord(z);
                for (int dz = -1; dz <= 1 && found < BoidFlock.MaxNeighbours; dz++)
                {
                    int zz = ccz + dz; if ((uint)zz >= (uint)G) continue;
                    for (int dy = -1; dy <= 1 && found < BoidFlock.MaxNeighbours; dy++)
                    {
                        int yy = ccy + dy; if ((uint)yy >= (uint)G) continue;
                        for (int dx = -1; dx <= 1 && found < BoidFlock.MaxNeighbours; dx++)
                        {
                            int xx = ccx + dx; if ((uint)xx >= (uint)G) continue;
                            int cell = (zz * G + yy) * G + xx;
                            for (int k = cellStart[cell], e = cellStart[cell + 1]; k < e; k++)
                            {
                                int j = cellItems[k]; if (j == self) continue;
                                long ex = px[j] - x, ey = py[j] - y, ez = pz[j] - z;
                                if (ex > Q.One || ex < -Q.One || ey > Q.One || ey < -Q.One || ez > Q.One || ez < -Q.One) continue;
                                long d2 = Q.Mul(ex, ex) + Q.Mul(ey, ey) + Q.Mul(ez, ez);
                                if (d2 >= R2) continue;
                                sumVx += vx[j]; sumVy += vy[j]; sumVz += vz[j]; sumDx += ex; sumDy += ey; sumDz += ez;
                                if (d2 < RS2) { sepX -= ex; sepY -= ey; sepZ -= ez; }
                                if (++found == BoidFlock.MaxNeighbours) break;
                            }
                        }
                    }
                }
                foundSum += found;
                if (found > 0)
                {
                    long inv = Inv[found];
                    ax += Q.Mul(WA, Q.Mul(sumVx, inv) - wx) + Q.Mul(WC, Q.Mul(sumDx, inv)) + Q.Mul(WS, sepX);
                    ay += Q.Mul(WA, Q.Mul(sumVy, inv) - wy) + Q.Mul(WC, Q.Mul(sumDy, inv)) + Q.Mul(WS, sepY);
                    az += Q.Mul(WA, Q.Mul(sumVz, inv) - wz) + Q.Mul(WC, Q.Mul(sumDz, inv)) + Q.Mul(WS, sepZ);
                }
                ax += Bound(x); ay += Bound(y); az += Bound(z);
                wx += Q.Mul(ax, DT); wy += Q.Mul(ay, DT); wz += Q.Mul(az, DT);
                long s2 = Q.Mul(wx, wx) + Q.Mul(wy, wy) + Q.Mul(wz, wz);
                long nx = 0, ny = 0, nz = Q.One;
                if (s2 > 0)
                {
                    long sp = Q.Sqrt(s2);
                    if (sp < (Q.One >> 4)) { wx = 0; wy = 0; wz = VMIN; }
                    else
                    {
                        long invS = Q.Recip(sp);
                        nx = Q.Mul(wx, invS); ny = Q.Mul(wy, invS); nz = Q.Mul(wz, invS);
                        if (s2 > VMAX2) { wx = Q.Mul(nx, VMAX); wy = Q.Mul(ny, VMAX); wz = Q.Mul(nz, VMAX); }
                        else if (s2 < VMIN2) { wx = Q.Mul(nx, VMIN); wy = Q.Mul(ny, VMIN); wz = Q.Mul(nz, VMIN); }
                    }
                }
                else wz = VMIN;
                x += Q.Mul(wx, DT); y += Q.Mul(wy, DT); z += Q.Mul(wz, DT);
                // Facing the velocity: the rotation from +Z to n = normalize(-ny, nx, 0, 1 + nz).
                long qx = -ny, qy = nx, qz = 0, qw = Q.One + nz;
                long n2 = Q.Mul(qx, qx) + Q.Mul(qy, qy) + Q.Mul(qw, qw);
                if (n2 < Q01) { qx = 0; qy = Q.One; qw = 0; }
                else { long inv = Q.Recip(Q.Sqrt(n2)); qx = Q.Mul(qx, inv); qy = Q.Mul(qy, inv); qw = Q.Mul(qw, inv); }
                int o = row * 10;
                vals[o + sx] = x; vals[o + sy] = y; vals[o + sz] = z; vals[o + svx] = wx; vals[o + svy] = wy; vals[o + svz] = wz;
                vals[o + sqx] = qx; vals[o + sqy] = qy; vals[o + sqz] = qz; vals[o + sqw] = qw;
                hs[row] = h[r];
            }
        }
        long t2 = Stopwatch.GetTimestamp();
        ctx.SetNumericRows(EcsScale.BoidId, hs.AsSpan(0, row), vals.AsSpan(0, row * 10));
        long t3 = Stopwatch.GetTimestamp();
        sysMs += Ms(t3 - t0); chunkMs += Ms(t1 - t0); setMs += Ms(t3 - t2);
    }
    private long Bound(long p) => p > half ? -Q.Mul(KB, p - half) : p < -half ? Q.Mul(KB, -half - p) : 0;
}
