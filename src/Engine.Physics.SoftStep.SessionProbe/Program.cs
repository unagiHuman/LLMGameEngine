using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Js.Ecs;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Physics.SoftStep;
using Engine.Physics.SoftStep.Probe;
using Engine.Physics.SoftStep.Session;
using Engine.Simulation;

namespace Engine.Physics.SoftStep.SessionProbe;

// soft-session e2 --out DIR [--fps 60] [--ticks 600] [--nosleep] [--png 300]   bridge at fps, per-tick Save hash, requests log
// soft-session only --out DIR --replay requests.json [--ticks 600] [--nosleep] [--compare hashes.txt]   ECS only replay
// soft-session e2resume --out DIR --at 300 [--ticks 600]                  E2 Save->Load at a tick, hashes after it
// soft-session wake --out DIR                                             sleeping pile + tower: drop, remove, Save->Load
// soft-session diag --out DIR                                             entry diagnostics, session unchanged
// soft-session example                                                    the docs example
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class JsonContext : System.Text.Json.Serialization.JsonSerializerContext;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            string? Opt(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            int Int(string name, int fallback) => Opt(name) is { } s ? int.Parse(s, CultureInfo.InvariantCulture) : fallback;
            string Out() => Path.GetFullPath(Opt("--out") ?? throw new ArgumentException("--out"));
            bool sleep = !args.Contains("--nosleep"), heap = args.Contains("--heap");
            // S4: --threads N: the physics tick on N workers of an engine JobScheduler (spec §11.1).
            int threads = Int("--threads", 1);
            using var scheduler = threads > 1 ? new Engine.Core.Jobs.JobScheduler(threads) : null;
            SoftE2.Scheduler = scheduler;
            return args.FirstOrDefault() switch
            {
                "e2" => E2Bridge(Out(), Int("--fps", 60), Int("--ticks", 600), sleep, heap, Int("--png", 300)),
                "only" => E2Only(Out(), Opt("--replay") ?? throw new ArgumentException("--replay"), Int("--ticks", 600), sleep, heap, Opt("--compare"), args.Contains("--physhash")),
                "e2resume" => E2Resume(Out(), Opt("--replay") ?? throw new ArgumentException("--replay"), Int("--at", 300), Int("--ticks", 600), heap, Opt("--compare")),
                "fe2" => FastRuns.E2(Out(), Int("--ticks", 600), threads, scheduler, args.Contains("--hash"), args.Contains("--physhash"), args.Contains("--checkbirths"), heap, sleep),
                "fe2resume" => FastRuns.Resume(Out(), Int("--at", 300), Int("--ticks", 600), threads, scheduler, Opt("--compare"), heap),
                "fcheck" => FastChecks.Run(Out()),
                "fdoc" => FastDocExample.Run(),
                "falloc" => FastAllocParts.Run(),
                "wake" => Checks.Wake(Out()),
                "diag" => Checks.Diagnostics(Out()),
                "example" => Example.Run(),
                _ => Usage(),
            };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 2;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("soft-session e2|only|e2resume|wake|diag|example (see Program.cs)");
        return 1;
    }

    internal static string Runtime() => RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    internal static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static Dictionary<string, object> Stats(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToArray();
        if (v.Length == 0) return new() { ["n"] = 0 };
        double P(double q) => v[Math.Min(v.Length - 1, (int)Math.Floor(q * (v.Length - 1) + 0.5))];
        return new() { ["n"] = v.Length, ["median"] = P(0.5), ["p95"] = P(0.95), ["max"] = v[^1], ["mean"] = v.Average() };
    }
    /// <summary>Small JSON writer (trim/AOT safe): dictionaries, sequences, strings, numbers, booleans, null.</summary>
    internal static string Json(object? value)
    {
        var sb = new StringBuilder();
        void W(object? v, int depth)
        {
            string pad = new(' ', depth * 2 + 2), end = new(' ', depth * 2);
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string s: sb.Append(JsonSerializer.Serialize(s, JsonContext.Default.String)); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double d: sb.Append(double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : "null"); break;
                case float f: W((double)f, depth); break;
                case IFormattable n when v is int or long or uint or ulong or short or byte: sb.Append(n.ToString(null, CultureInfo.InvariantCulture)); break;
                case System.Collections.IDictionary map:
                    sb.Append("{\n"); bool first = true;
                    foreach (System.Collections.DictionaryEntry e in map)
                    { if (!first) sb.Append(",\n"); first = false; sb.Append(pad); W(e.Key.ToString(), depth + 1); sb.Append(": "); W(e.Value, depth + 1); }
                    sb.Append('\n').Append(end).Append('}'); break;
                case System.Collections.IEnumerable list:
                    sb.Append('['); bool f1 = true;
                    foreach (var item in list) { if (!f1) sb.Append(", "); f1 = false; W(item, depth + 1); }
                    sb.Append(']'); break;
                default: W(v.ToString(), depth); break;
            }
        }
        W(value, 0);
        return sb.ToString();
    }
    internal static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    // ------------------------------------------------------------------ E2 with the bridge

    private static int E2Bridge(string dir, int fps, int ticks, bool sleep, bool heap, int pngAt)
    {
        Directory.CreateDirectory(dir);
        var game = new SoftE2(heap, sleep: sleep);
        var bridge = SoftE2.Bridge(game);
        bridge.Rebuild(game.Session.World);
        var hashes = new List<string>(); var log = new List<EcsBridgeRequest>(); var reqs = new List<EcsBridgeRequest>();
        var applyAlloc = new List<double>(); var writeAlloc = new List<double>(); var stepMs = new List<double>(); var physicsMs = new List<double>(); var liveCounts = new List<int>(); var timings = new List<SoftSessionTimings>();
        var picks = new List<Dictionary<string, object>>(); var verify = new List<Dictionary<string, object>>();
        int[] pickTicks = [100, 150, 200, 250, 300, 350, 400, 450];
        int[] verifyAt = [60, 200, 300, 480, 545, ticks];
        int nextPick = 0;
        using var csv = new StreamWriter(Path.Combine(dir, "ticks.csv"));
        csv.WriteLine("tick,live,bodies,awake,manifolds,points,stepMs,physicsMs,forkMs,commandsMs,sessionPhysicsMs,mirrorMs,ecsStepMs,mergeMs,publishMs,sessionAllocBytes,broadMs,narrowMs,prepareMs,solveMs,integrateMs,colors,overflow,workers,orderMs,sweepMs,finishMs,colorMs");
        for (int f = 0; game.Tick < ticks; f++)
        {
            long target = Math.Min(ticks, (long)f * 64 / fps); double alpha = (f * 64 % fps) / (double)fps;
            bool check = false, shot = false;
            while (game.Tick < target)
            {
                reqs.Clear();
                bridge.TakeRequests(game.Tick + 1, reqs); log.AddRange(reqs);
                long t0 = Stopwatch.GetTimestamp();
                var step = game.Step(reqs);
                double ms = Ms(Stopwatch.GetTimestamp() - t0);
                stepMs.Add(ms); physicsMs.Add(Ms(step.Physics.TotalTicks));
                long a0 = GC.GetAllocatedBytesForCurrentThread(); bridge.Apply(step.Ecs); applyAlloc.Add(GC.GetAllocatedBytesForCurrentThread() - a0);
                hashes.Add(game.Tick + " " + game.SaveHash());
                var st = step.Physics; var tm = game.Session.LastTimings;
                timings.Add(tm);
                csv.WriteLine(FormattableString.Invariant($"{game.Tick},{game.BodyCount},{st.BodyCount},{st.AwakeBodyCount},{st.ManifoldCount},{st.PointCount},{ms:F4},{Ms(st.TotalTicks):F4},{tm.ForkMs:F4},{tm.CommandsMs:F4},{tm.PhysicsMs:F4},{tm.MirrorMs:F4},{tm.EcsStepMs:F4},{tm.MergeMs:F4},{tm.PublishMs:F4},{game.LastSessionAllocBytes},{Ms(st.BroadTicks):F4},{Ms(st.NarrowTicks):F4},{Ms(st.PrepareTicks):F4},{Ms(st.SolveTicks):F4},{Ms(st.IntegrateTicks):F4},{st.ColorCount},{st.OverflowPairCount},{st.Workers},{Ms(st.BroadOrderTicks):F4},{Ms(st.BroadSweepTicks):F4},{Ms(st.BroadFinishTicks):F4},{Ms(st.ColorTicks):F4}"));
                liveCounts.Add(game.BodyCount);
                if (verifyAt.Contains((int)game.Tick)) check = true;
                if (game.Tick == pngAt) shot = true;
            }
            if (check) alpha = 1;   // the check compares with the current tick's pose
            long w0 = GC.GetAllocatedBytesForCurrentThread(); bridge.Write(alpha); writeAlloc.Add(GC.GetAllocatedBytesForCurrentThread() - w0);
            if (check) verify.Add(Verify(bridge, game));
            if (shot) Picture(Path.Combine(dir, $"e2-t{game.Tick}.png"), game.Session.Physics);
            // The page: a click on a drawn box (the row of a table the bridge wrote) sends 'select' with its entity.
            if (nextPick < pickTicks.Length && game.Tick >= pickTicks[nextPick])
            {
                int at = pickTicks[nextPick++], table = at / 50 % 2, count = bridge.Count(table);
                if (count > 0)
                {
                    int row = at * 7 % count;
                    var e = bridge.Entities(table).Span;
                    int index = e[row * 2], generation = e[row * 2 + 1];
                    PageRequest(bridge, 0, index, generation);
                    picks.Add(new() { ["frameTick"] = game.Tick, ["table"] = table, ["row"] = row, ["entity"] = new[] { index, generation } });
                }
            }
        }
        // The selects took effect: those entities (if still alive) have look 2 and are in the 'selected' table.
        var selected = new HashSet<(int, int)>();
        { var e = bridge.Entities(2).Span; for (int r = 0; r < bridge.Count(2); r++) selected.Add((e[r * 2], e[r * 2 + 1])); }
        File.WriteAllLines(Path.Combine(dir, "hashes.txt"), hashes);
        File.WriteAllText(Path.Combine(dir, "requests.json"), Json(log.Select(r => new Dictionary<string, object> { ["tick"] = r.Tick, ["name"] = r.Name, ["args"] = r.Args }).ToList()));
        var summary = new Dictionary<string, object>
        {
            ["runtime"] = Runtime(), ["threads"] = SoftE2.Scheduler?.WorkerCount ?? 1, ["fps"] = fps, ["ticks"] = game.Tick, ["sleep"] = sleep, ["requests"] = log.Count, ["picks"] = picks,
            ["selectedTableRowsAtEnd"] = selected.Count, ["verify"] = verify,
            ["hashesSha256"] = Sha(Encoding.UTF8.GetBytes(string.Join('\n', hashes))),
            ["stepMs"] = Stats(stepMs), ["stepMsWithBodies"] = Stats(stepMs.Where((_, i) => i >= 20 && i < 540)),
            ["physicsMsWithBodies"] = Stats(physicsMs.Where((_, i) => i >= 20 && i < 540)),
            ["sessionOverheadMsWithBodies"] = Stats(stepMs.Zip(physicsMs, (a, b) => a - b).Where((_, i) => i >= 20 && i < 540)),
            ["partsMsWithBodies"] = new Dictionary<string, object>
            {
                ["fork"] = Stats(timings.Skip(20).Take(520).Select(t => t.ForkMs)), ["commands"] = Stats(timings.Skip(20).Take(520).Select(t => t.CommandsMs)),
                ["physics"] = Stats(timings.Skip(20).Take(520).Select(t => t.PhysicsMs)), ["mirror"] = Stats(timings.Skip(20).Take(520).Select(t => t.MirrorMs)),
                ["ecsStep"] = Stats(timings.Skip(20).Take(520).Select(t => t.EcsStepMs)), ["merge"] = Stats(timings.Skip(20).Take(520).Select(t => t.MergeMs)),
                ["publish"] = Stats(timings.Skip(20).Take(520).Select(t => t.PublishMs)),
            },
            ["liveWithBodies"] = Stats(liveCounts.Where((_, i) => i >= 20 && i < 540).Select(x => (double)x)),
            ["bridgeApplyAllocBytes"] = Stats(applyAlloc.Skip(10)), ["bridgeWriteAllocBytes"] = Stats(writeAlloc.Skip(10)),
            ["ledgerBytes"] = bridge.LedgerBytes, ["eventsWritten"] = bridge.EventsWritten, ["game"] = game.Describe(),
        };
        bridge.Dispose();
        File.WriteAllText(Path.Combine(dir, "e2.json"), Json(summary));
        bool ok = verify.All(v => (bool)v["ok"]);
        Console.WriteLine($"e2 ticks {game.Tick} requests {log.Count} verify {(ok ? "ok" : "FAILED")} step median {Stats(stepMs)["median"]:F3} ms");
        return ok ? 0 : 3;
    }

    // What ecs.js request() does: the request ring is header [written, capacity, -, read] then 10 ints per request.
    private static void PageRequest(EcsRenderBridge bridge, int name, int a0, int a1)
    {
        var q = bridge.Requests.Span;
        int cap = q[1], w = q[0];
        if (w - q[3] >= cap) throw new InvalidOperationException("request ring full");
        int b = EcsRenderBridge.RequestHeader + w % cap * EcsRenderBridge.RequestInts;
        q[b] = name; q[b + 1] = 2; q[b + 2] = a0; q[b + 3] = a1;
        q[0] = w + 1;
    }

    // Every row of every table against the session: entity alive with that look, matrix translation = mirrored pose.
    private static Dictionary<string, object> Verify(EcsRenderBridge bridge, SoftE2 game)
    {
        double maxError = 0; int rows = 0, wrongKind = 0;
        for (int t = 0; t < bridge.KindCount; t++)
        {
            var m = bridge.Matrices(t).Span; var e = bridge.Entities(t).Span;
            for (int r = 0; r < bridge.Count(t); r++)
            {
                var state = game.Session.Get(new EcsEntityHandle(e[r * 2], (uint)e[r * 2 + 1]));
                var pose = state.Components.First(c => c.ComponentId == EcsPhysicsSession.PoseComponentId);
                long kind = state.Components.First(c => c.ComponentId == SoftE2.LookId).Get(SoftE2.LookKind).Raw;
                if (kind != t) wrongKind++;
                double x = pose.Get(EcsPhysicsSession.PositionXField).Raw / 4294967296.0, y = pose.Get(EcsPhysicsSession.PositionYField).Raw / 4294967296.0,
                    z = pose.Get(EcsPhysicsSession.PositionZField).Raw / 4294967296.0;
                maxError = Math.Max(maxError, Math.Max(Math.Abs(m[r * 16 + 12] - x), Math.Max(Math.Abs(m[r * 16 + 13] - y), Math.Abs(m[r * 16 + 14] - z))));
                rows++;
            }
        }
        bool ok = rows == game.BodyCount && wrongKind == 0 && maxError < 1e-4;
        return new() { ["tick"] = game.Tick, ["rows"] = rows, ["rowsPerTable"] = Enumerable.Range(0, bridge.KindCount).Select(bridge.Count).ToArray(), ["live"] = game.BodyCount, ["wrongKind"] = wrongKind, ["maxTranslationError"] = maxError, ["ok"] = ok };
    }

    internal static void Picture(string path, SoftWorld world, float floorY = -8f, bool extraWide = true, Func<uint, SoftVector3>? half = null)
    {
        var ids = world.BodyIds();
        var pos = new SoftVector3[ids.Length]; var rot = new SoftQuaternion[ids.Length]; var halves = new SoftVector3[ids.Length];
        world.CopyPoses(pos, rot);
        for (int i = 0; i < ids.Length; i++)
            halves[i] = half?.Invoke(ids[i]) ?? (ids[i] == 1 ? SoftE2.RampHalf : new SoftVector3(0.2f, 0.2f, 0.2f));
        Render.Boxes(path, pos, rot, halves, floorY, wide: !extraWide, extraWide: extraWide);
    }

    // ------------------------------------------------------------------ E2, ECS only

    private static List<EcsBridgeRequest> ReadRequests(string path) =>
        JsonDocument.Parse(File.ReadAllText(path)).RootElement.EnumerateArray()
            .Select(e => new EcsBridgeRequest(e.GetProperty("tick").GetInt64(), e.GetProperty("name").GetString()!, e.GetProperty("args").EnumerateArray().Select(a => a.GetInt32()).ToArray())).ToList();

    private static int E2Only(string dir, string replay, int ticks, bool sleep, bool heap, string? compare, bool physHash = false)
    {
        Directory.CreateDirectory(dir);
        var recorded = ReadRequests(replay);
        var game = new SoftE2(heap, sleep: sleep);
        var hashes = new List<string>(); var reqs = new List<EcsBridgeRequest>(); var stepMs = new List<double>(); var phys = new List<string>();
        while (game.Tick < ticks)
        {
            reqs.Clear(); reqs.AddRange(recorded.Where(r => r.Tick == game.Tick + 1));
            long t0 = Stopwatch.GetTimestamp(); game.Step(reqs); stepMs.Add(Ms(Stopwatch.GetTimestamp() - t0));
            hashes.Add(game.Tick + " " + game.SaveHash());
            if (physHash) phys.Add(game.Tick + " " + Sha(game.Session.Physics.Save()));
        }
        File.WriteAllLines(Path.Combine(dir, "hashes.txt"), hashes);
        if (physHash) File.WriteAllLines(Path.Combine(dir, "physics-hashes.txt"), phys);
        var summary = new Dictionary<string, object>
        {
            ["runtime"] = Runtime(), ["threads"] = SoftE2.Scheduler?.WorkerCount ?? 1, ["ticks"] = ticks, ["sleep"] = sleep, ["requests"] = recorded.Count,
            ["hashesSha256"] = Sha(Encoding.UTF8.GetBytes(string.Join('\n', hashes))), ["stepMs"] = Stats(stepMs), ["game"] = game.Describe(),
        };
        int code = 0;
        if (compare != null)
        {
            var other = File.ReadAllLines(compare);
            int same = hashes.Zip(other).Count(p => p.First == p.Second);
            summary["compare"] = new Dictionary<string, object> { ["file"] = compare, ["sameTicks"] = same, ["ticks"] = hashes.Count, ["otherTicks"] = other.Length };
            if (same != hashes.Count || other.Length != hashes.Count) code = 3;
            Console.WriteLine($"only: {same}/{hashes.Count} ticks equal to {compare}");
        }
        File.WriteAllText(Path.Combine(dir, "only.json"), Json(summary));
        return code;
    }

    // E2 to tick 'at', session Save -> Load (game state copied), on to 'ticks': hashes after 'at' must equal a straight run.
    private static int E2Resume(string dir, string replay, int at, int ticks, bool heap, string? compare)
    {
        Directory.CreateDirectory(dir);
        var recorded = ReadRequests(replay);
        var game = new SoftE2(heap);
        var hashes = new List<string>(); var reqs = new List<EcsBridgeRequest>();
        while (game.Tick < ticks)
        {
            if (game.Tick == at) game = game.Reloaded();
            reqs.Clear(); reqs.AddRange(recorded.Where(r => r.Tick == game.Tick + 1));
            game.Step(reqs);
            hashes.Add(game.Tick + " " + game.SaveHash());
        }
        File.WriteAllLines(Path.Combine(dir, "hashes.txt"), hashes);
        if (compare == null) return 0;
        var other = File.ReadAllLines(compare);
        int same = hashes.Zip(other).Count(p => p.First == p.Second);
        Console.WriteLine($"e2resume at {at}: {same}/{hashes.Count} ticks equal");
        File.WriteAllText(Path.Combine(dir, "resume.json"), Json(new Dictionary<string, object> { ["at"] = at, ["sameTicks"] = same, ["ticks"] = hashes.Count }));
        return same == hashes.Count && other.Length == hashes.Count ? 0 : 3;
    }
}
