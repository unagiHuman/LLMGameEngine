using System.Diagnostics;
using System.Globalization;
using Engine.Js.Ecs.Fast;
using Engine.Simulation.Fast;
using Microsoft.JavaScript.NodeApi;
using Samples.FastBoids;

namespace Samples.ThreeJs;

// J14 mode: the J12 boids on the ECS fast path (Samples.FastBoids: one FastWorld table, float32, K threads), drawn by
// one InstancedMesh through FastRenderBridge (same shared layout as EcsRenderBridge, same page: ecs-scale-entry.js with
// one shard).
//   ecs-fast <out.json> --count N [--threads 6] [--camera full|half] [--immediate] [--present-path DxgiFlip]
//            [--min-ticks 600] [--max-ticks 4] [--warm-ticks 64] [--shot png] [--draw-only] [--max-seconds 240]
//       shown 1920x1080, real time (64 Hz, at most --max-ticks per frame): tick / frame breakdown, allocation, GC, CPU use.
internal static class EcsFast
{
    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    private static string Arg(string[] all, string name, string fallback) { int i = Array.IndexOf(all, name); return i >= 0 && i + 1 < all.Length ? all[i + 1] : fallback; }

    internal static int Window(string[] all)
    {
        var args = Program.Positional(all);
        int count = int.Parse(Arg(all, "--count", "100000"), CultureInfo.InvariantCulture), threads = int.Parse(Arg(all, "--threads", "6"), CultureInfo.InvariantCulture);
        int minTicks = int.Parse(Arg(all, "--min-ticks", "600"), CultureInfo.InvariantCulture), maxTicks = int.Parse(Arg(all, "--max-ticks", "4"), CultureInfo.InvariantCulture);
        int warmTicks = int.Parse(Arg(all, "--warm-ticks", "64"), CultureInfo.InvariantCulture);
        string camera = Arg(all, "--camera", "full"), shot = Arg(all, "--shot", null);
        bool drawOnly = all.Contains("--draw-only");
        double maxSeconds = double.Parse(Arg(all, "--max-seconds", "240"), CultureInfo.InvariantCulture);
        using var flock = new Flock(count, threads);
        var pose = new FastRenderPose(flock.Px, flock.Py, flock.Pz) { OrientationX = flock.Qx, OrientationY = flock.Qy, OrientationZ = flock.Qz, OrientationW = flock.Qw };
        using var bridge = new FastRenderBridge(flock.World, [new FastRenderKind(0, "boid", flock.Boids, pose)]);
        bridge.Rebuild();
        var timing = GC.AllocateArray<double>(4, pinned: true);
        var gpu = new Engine.Rendering.Vulkan.GpuFrameStatistics();
        var o = SessionOptions.Parse(all, new()
        {
            Entry = "ecs-scale-entry.js", Width = 1920, Height = 1080, Visible = true, GpuStatistics = gpu,
            Globals = g =>
            {
                g["scaleConfig"] = J.Write(new Dictionary<string, object> { ["count"] = count, ["side"] = (double)flock.Side, ["camera"] = camera, ["shards"] = 1 });
                var arr = JSValue.CreateArray(1);
                arr[0] = Shared(bridge);
                g["__ecsShards"] = arr;
                g["__timing"] = JSValue.CreateExternalArrayBuffer(timing.AsMemory());
            },
        });
        var rows = new List<Row>(8192);
        var proc = Process.GetCurrentProcess();
        string visible;
        int gc0 = 0, gc1 = 0, gc2 = 0; long allocTotal0 = 0; double cpuStart = 0; TimeSpan pause0 = TimeSpan.Zero;
        long tick = 0;
        using (var s = new ThreeJsSession(o))
        {
            long t0 = Stopwatch.GetTimestamp(), last = t0, measureFrom = 0, measureTick = 0; int frame = 0;
            while (s.Window.IsOpen)
            {
                double now = Ms(Stopwatch.GetTimestamp() - t0) / 1000;
                if (measureFrom == 0 && tick >= warmTicks)
                {
                    measureFrom = Stopwatch.GetTimestamp(); measureTick = tick;
                    gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2); pause0 = GC.GetTotalPauseDuration();
                    allocTotal0 = GC.GetTotalAllocatedBytes(true);
                    proc.Refresh(); cpuStart = proc.TotalProcessorTime.TotalMilliseconds;
                    s.Js.Call("resetGc");
                }
                if (measureFrom != 0 && (drawOnly ? rows.Count >= minTicks : tick - measureTick >= minTicks && rows.Count >= 120)) break;
                if (Ms(Stopwatch.GetTimestamp() - t0) > maxSeconds * 1000) break;
                long target = drawOnly && measureFrom != 0 ? tick : (long)(now * 64); int n = 0;
                var r = new Row();
                while (tick < target && n < maxTicks)
                {
                    long a0 = GC.GetTotalAllocatedBytes(true);
                    long b0 = Stopwatch.GetTimestamp(); flock.Step(); long b1 = Stopwatch.GetTimestamp();
                    bridge.Sync(); long b2 = Stopwatch.GetTimestamp();
                    r.StepAlloc += GC.GetTotalAllocatedBytes(true) - a0;
                    var st = flock.World.LastStatistics;
                    r.Step += Ms(b1 - b0); r.Sync += Ms(b2 - b1); r.Prepare += Ms(st.PrepareTicks); r.Run += Ms(st.RunTicks); r.Commit += Ms(st.CommitTicks);
                    tick++; n++;
                }
                r.Ticks = n;
                double alpha = drawOnly && measureFrom != 0 ? (frame % 60) / 59.0 : Math.Clamp(now * 64 - tick, 0, 1);
                long w0 = Stopwatch.GetTimestamp(); long g1 = GC.GetAllocatedBytesForCurrentThread();
                bridge.Write(alpha);
                r.BridgeAlloc += GC.GetAllocatedBytesForCurrentThread() - g1; long w1 = Stopwatch.GetTimestamp();
                s.Window.PumpEvents();
                long cbBefore = s.Js.CallbackTicks, copiedBefore = s.Js.CopiedBytes;
                var f = s.CallFrame(frame++); long w2 = Stopwatch.GetTimestamp();
                s.SubmitFrame(f, false); long w3 = Stopwatch.GetTimestamp();
                s.Js.RunEventLoop();
                long d = Stopwatch.GetTimestamp();
                r.Write = Ms(w1 - w0); r.Js = Ms(w2 - w1); r.Submit = Ms(w3 - w2); r.Interval = Ms(d - last);
                r.EcsUpdate = timing[0]; r.Render = timing[1]; r.Copied = s.Js.CopiedBytes - copiedBefore; r.Callback = Ms(s.Js.CallbackTicks - cbBefore); r.Frame = f;
                if (measureFrom != 0) rows.Add(r);
                last = d;
            }
            long end = Stopwatch.GetTimestamp();
            long allocMeasured = GC.GetTotalAllocatedBytes(true) - allocTotal0;
            visible = s.Js.Call("visibleFraction");
            proc.Refresh(); double cpuMs = proc.TotalProcessorTime.TotalMilliseconds - cpuStart;
            if (shot != null) s.Capture(Path.GetFullPath(shot));
            s.Drain();
            var (gi, gi95, gm, gp95) = gpu.Summarize(measureFrom, end);
            var done = rows.Where(x => x.Frame?.Completed == true).ToList();
            double seconds = Ms(end - measureFrom) / 1000;
            long ticks = rows.Sum(x => x.Ticks);
            var jsGc = s.Js.Call("gcStats");
            var tickRows = rows.Where(x => x.Ticks > 0).ToList();
            File.WriteAllText(args[1], s.Summary(new()
            {
                ["j14"] = new Dictionary<string, object>
                {
                    ["count"] = count, ["threads"] = threads, ["tables"] = 1, ["meshes"] = 1, ["camera"] = camera, ["side"] = (double)flock.Side, ["grid"] = flock.G,
                    ["contract"] = FastWorld.ContractId, ["numbers"] = "float32 (SoftStep rules)",
                },
                ["drawOnly"] = drawOnly,
                ["visibleFraction"] = System.Text.Json.JsonDocument.Parse(visible).RootElement,
                ["measuredSeconds"] = seconds, ["frames"] = rows.Count, ["ticks"] = ticks, ["ticksPerSecond"] = ticks / seconds, ["framesPerSecond"] = rows.Count / seconds,
                ["keepsUpWithRealTime"] = ticks / seconds >= 63, ["maxTicksPerFrame"] = maxTicks, ["framesAtTickCap"] = rows.Count(x => x.Ticks == maxTicks),
                ["msPerFrame"] = new Dictionary<string, object>
                {
                    ["interval"] = Program.Stats(rows.Select(x => x.Interval)),
                    ["ecsStep (all ticks of the frame)"] = Program.Stats(rows.Select(x => x.Step)),
                    ["bridgeSync (all ticks)"] = Program.Stats(rows.Select(x => x.Sync)),
                    ["bridgeWrite (interpolate + matrices)"] = Program.Stats(rows.Select(x => x.Write)),
                    ["js (ecs.update + render + C# callbacks)"] = Program.Stats(rows.Select(x => x.Js)),
                    ["js.ecsUpdate"] = Program.Stats(rows.Select(x => x.EcsUpdate)),
                    ["js.render"] = Program.Stats(rows.Select(x => x.Render)),
                    ["js.csCallbacks (bufferSubData copy into the arena)"] = Program.Stats(rows.Select(x => x.Callback)),
                    ["submitAndPresent (record + present wait)"] = Program.Stats(rows.Select(x => x.Submit)),
                    ["record (WebGL2 commands -> Vulkan, incl. staging copy)"] = Program.Stats(done.Select(x => Ms(x.Frame.RecordEndTicks - x.Frame.RecordStartTicks))),
                },
                ["msPerTick"] = new Dictionary<string, object>
                {
                    ["ecsStep"] = Program.Stats(tickRows.Select(x => x.Step / x.Ticks)),
                    ["prepare (grid, 1 thread)"] = Program.Stats(tickRows.Select(x => x.Prepare / x.Ticks)),
                    ["run (chunks, all threads)"] = Program.Stats(tickRows.Select(x => x.Run / x.Ticks)),
                    ["commit"] = Program.Stats(tickRows.Select(x => x.Commit / x.Ticks)),
                    ["bridgeSync"] = Program.Stats(tickRows.Select(x => x.Sync / x.Ticks)),
                },
                ["matrixBytesPerFrame (JS -> C# arena)"] = Program.Stats(rows.Select(x => (double)x.Copied)),
                ["allocBytes"] = new Dictionary<string, object>
                {
                    ["bridgeWritePerFrame"] = Program.Stats(rows.Select(x => (double)x.BridgeAlloc)),
                    ["stepAndSyncPerTick (all threads)"] = Program.Stats(tickRows.Select(x => (double)x.StepAlloc / x.Ticks)),
                    ["processTotalDuringMeasurement"] = allocMeasured,
                },
                ["dotnetGc"] = new Dictionary<string, object> { ["gen0"] = GC.CollectionCount(0) - gc0, ["gen1"] = GC.CollectionCount(1) - gc1, ["gen2"] = GC.CollectionCount(2) - gc2, ["pauseMsTotal"] = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds },
                ["jsGc"] = System.Text.Json.JsonDocument.Parse(jsGc).RootElement,
                ["cpu"] = new Dictionary<string, object> { ["processCpuMs"] = cpuMs, ["wallMs"] = seconds * 1000, ["coresBusy"] = cpuMs / (seconds * 1000), ["logicalProcessors"] = Environment.ProcessorCount, ["ecsThreads"] = threads },
                ["engineGpu"] = new Dictionary<string, object> { ["gpuMeanMs"] = gm, ["gpuP95Ms"] = gp95, ["gpuIntervalMeanMs"] = gi, ["gpuIntervalP95Ms"] = gi95 },
                ["motionAtEnd"] = Motion(flock),
                ["shot"] = shot == null ? null : new Dictionary<string, object> { ["png"] = Path.GetFullPath(shot), ["tick"] = tick, ["sha256"] = Program.Sha(File.ReadAllBytes(Path.GetFullPath(shot))) },
            }));
        }
        return 0;
    }

    private static Dictionary<string, object> Motion(Flock f)
    {
        var px = f.World.Current(f.Px); var py = f.World.Current(f.Py); var pz = f.World.Current(f.Pz);
        var vx = f.World.Current(f.Vx); var vy = f.World.Current(f.Vy); var vz = f.World.Current(f.Vz);
        double speed = 0, ux = 0, uy = 0, uz = 0, rms = 0, h = f.Side / 2.0; int inside = 0, n = px.Length;
        for (int i = 0; i < n; i++)
        {
            double x = px[i], y = py[i], z = pz[i], a = vx[i], b = vy[i], c = vz[i];
            double sp = Math.Sqrt(a * a + b * b + c * c); speed += sp; if (sp > 0) { ux += a / sp; uy += b / sp; uz += c / sp; }
            rms += x * x + y * y + z * z; if (Math.Abs(x) <= h && Math.Abs(y) <= h && Math.Abs(z) <= h) inside++;
        }
        return new()
        {
            ["tick"] = f.World.Tick, ["meanSpeed"] = speed / n, ["polarisation"] = Math.Sqrt(ux * ux + uy * uy + uz * uz) / n,
            ["meanNeighbours"] = f.LastNeighbours / (double)n, ["insideCube"] = inside / (double)n, ["rmsRadiusOverSide"] = Math.Sqrt(rms / n) / f.Side,
        };
    }

    private sealed class Row
    {
        public double Interval, Step, Sync, Prepare, Run, Commit, Write, Js, Submit, EcsUpdate, Render, Callback;
        public int Ticks; public long Copied, BridgeAlloc, StepAlloc;
        public Engine.Rendering.WebGL2.WebGl2CommandFrame Frame;
    }

    private static JSValue Shared(FastRenderBridge b)
    {
        var o = JSValue.CreateObject();
        o["describe"] = b.Describe();
        var m = JSValue.CreateArray(b.KindCount); var e = JSValue.CreateArray(b.KindCount);
        for (int i = 0; i < b.KindCount; i++) { m[i] = JSValue.CreateExternalArrayBuffer(b.Matrices(i)); e[i] = JSValue.CreateExternalArrayBuffer(b.Entities(i)); }
        o["matrices"] = m; o["entities"] = e;
        o["counts"] = JSValue.CreateExternalArrayBuffer(b.Counts); o["events"] = JSValue.CreateExternalArrayBuffer(b.Events); o["requests"] = JSValue.CreateExternalArrayBuffer(b.Requests);
        return o;
    }
}
