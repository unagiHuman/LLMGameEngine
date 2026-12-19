using System.Diagnostics;
using System.Text;
using Engine.Physics.SoftStep.Fast;

namespace Engine.Physics.SoftStep.SessionProbe;

// S5 runs of SoftFastSession (spec/physics-softstep-world-v1.md §12).
//   fe2 --out DIR [--ticks 600] [--threads N] [--hash] [--physhash] [--checkbirths] [--heap] [--nosleep]
//       E2 on the fast ECS: per-tick times, parts, allocation; --hash: session Save hash per tick (hashes.txt),
//       --physhash: physics Save hash per tick (physics-hashes.txt), both outside the timed part.
//   fe2resume --out DIR --at 300 [--ticks 600] --compare hashes.txt   Save -> Load into a new session at a tick
internal static class FastRuns
{
    public static int E2(string dir, int ticks, int threads, Engine.Core.Jobs.JobScheduler? scheduler, bool hash, bool physHash, bool checkBirths, bool heap, bool sleep)
    {
        Directory.CreateDirectory(dir);
        using var game = new SoftFastE2(threads, scheduler, heap, sleep: sleep) { CheckBirths = checkBirths };
        var hashes = new List<string>(); var phys = new List<string>();
        var stepMs = new double[ticks]; var allocTick = new long[ticks]; var allocSession = new long[ticks];
        var timings = new SoftFastTimings[ticks]; var fast = new Engine.Simulation.Fast.FastStepStatistics[ticks]; var stats = new SoftStepStatistics[ticks]; var live = new int[ticks];
        for (int k = 0; k < ticks; k++)
        {
            long t0 = Stopwatch.GetTimestamp();
            game.Step();
            stepMs[k] = Program.Ms(Stopwatch.GetTimestamp() - t0);
            allocTick[k] = game.LastTickAllocBytes; allocSession[k] = game.LastSessionAllocBytes;
            timings[k] = game.Session.LastTimings; fast[k] = game.LastFast; stats[k] = game.Session.LastPhysicsStatistics; live[k] = game.BodyCount;
            if (hash) hashes.Add(game.Tick + " " + game.SaveHash());
            if (physHash) phys.Add(game.Tick + " " + game.PhysicsHash());
        }
        double F(long t) => Program.Ms(t);
        using (var csv = new StreamWriter(Path.Combine(dir, "ticks.csv")))
        {
            csv.WriteLine("tick,live,bodies,awake,manifolds,points,stepMs,physicsMs,copyMs,commandsMs,sessionPhysicsMs,fastStepMs,fastPrepareMs,fastRunMs,fastCommitMs,rowsMs,tickAllocBytes,sessionAllocBytes,broadMs,narrowMs,prepareMs,solveMs,integrateMs,colors,overflow,workers");
            for (int k = 0; k < ticks; k++)
            {
                var st = stats[k]; var tm = timings[k]; var f = fast[k];
                csv.WriteLine(FormattableString.Invariant($"{k + 1},{live[k]},{st.BodyCount},{st.AwakeBodyCount},{st.ManifoldCount},{st.PointCount},{stepMs[k]:F4},{F(st.TotalTicks):F4},{F(tm.CopyTicks):F4},{F(tm.CommandsTicks):F4},{F(tm.PhysicsTicks):F4},{F(tm.FastStepTicks):F4},{F(f.PrepareTicks):F4},{F(f.RunTicks):F4},{F(f.CommitTicks):F4},{F(tm.RowsTicks):F4},{allocTick[k]},{allocSession[k]},{F(st.BroadTicks):F4},{F(st.NarrowTicks):F4},{F(st.PrepareTicks):F4},{F(st.SolveTicks):F4},{F(st.IntegrateTicks):F4},{st.ColorCount},{st.OverflowPairCount},{st.Workers}"));
            }
        }
        if (hash) File.WriteAllLines(Path.Combine(dir, "hashes.txt"), hashes);
        if (physHash) File.WriteAllLines(Path.Combine(dir, "physics-hashes.txt"), phys);
        var with = Enumerable.Range(20, Math.Max(0, Math.Min(ticks, 540) - 20)).ToArray();
        var summary = new Dictionary<string, object>
        {
            ["runtime"] = Program.Runtime(), ["threads"] = threads, ["physicsWorkers"] = scheduler?.WorkerCount ?? 1, ["ticks"] = ticks, ["sleep"] = sleep, ["heap"] = heap,
            ["spawned"] = game.Spawned, ["destroyed"] = game.Destroyed,
            ["stepMsWithBodies"] = Program.Stats(with.Select(i => stepMs[i])),
            ["tickAllocBytesWithBodies"] = Program.Stats(with.Select(i => (double)allocTick[i])),
            ["sessionAllocBytesWithBodies"] = Program.Stats(with.Select(i => (double)allocSession[i])),
            ["hashesSha256"] = hash ? Program.Sha(Encoding.UTF8.GetBytes(string.Join('\n', hashes))) : "",
            ["physicsHashesSha256"] = physHash ? Program.Sha(Encoding.UTF8.GetBytes(string.Join('\n', phys))) : "",
        };
        File.WriteAllText(Path.Combine(dir, "fe2.json"), Program.Json(summary));
        Console.WriteLine($"fe2 ticks {ticks} threads {threads} step median {((Dictionary<string, object>)summary["stepMsWithBodies"])["median"]:F3} ms alloc median {((Dictionary<string, object>)summary["tickAllocBytesWithBodies"])["median"]} B");
        return 0;
    }

    public static int Resume(string dir, int at, int ticks, int threads, Engine.Core.Jobs.JobScheduler? scheduler, string? compare, bool heap)
    {
        Directory.CreateDirectory(dir);
        var game = new SoftFastE2(threads, scheduler, heap);
        var hashes = new List<string>();
        try
        {
            while (game.Tick < ticks)
            {
                if (game.Tick == at)
                {
                    // A new session of the same declaration loads the save; the game's own counters carry over.
                    byte[] save = game.Session.Save();
                    var next = new SoftFastE2(threads, scheduler, heap);
                    next.Session.ClearPending();   // the ramp queued by the constructor: the save has it
                    next.Session.Load(save);
                    game.Dispose();
                    game = next;
                }
                game.Step();
                hashes.Add(game.Tick + " " + game.SaveHash());
            }
        }
        finally { game.Dispose(); }
        File.WriteAllLines(Path.Combine(dir, "hashes.txt"), hashes);
        if (compare == null) return 0;
        var other = File.ReadAllLines(compare);
        int same = hashes.Zip(other).Count(p => p.First == p.Second);
        Console.WriteLine($"fe2resume at {at}: {same}/{hashes.Count} ticks equal");
        File.WriteAllText(Path.Combine(dir, "resume.json"), Program.Json(new Dictionary<string, object> { ["at"] = at, ["sameTicks"] = same, ["ticks"] = hashes.Count }));
        return same == hashes.Count && other.Length == hashes.Count ? 0 : 3;
    }
}
