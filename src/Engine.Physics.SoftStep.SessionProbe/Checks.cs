using System.Diagnostics;
using System.Globalization;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Physics.SoftStep;
using Engine.Physics.SoftStep.Session;
using Engine.Simulation;

namespace Engine.Physics.SoftStep.SessionProbe;

internal static class Checks
{
    private const long S = 1L << 32;
    private const int DropAt = 600, RemoveAt = 1200, End = 1800;
    private static readonly EntityId DropEntity = Entity(999);
    private static EntityId Entity(int k) => EntityId.Parse($"5e000000-0000-4000-8000-{k:x12}");

    // ------------------------------------------------------------------ partial wake

    /// <summary>
    /// The probe's pyramid20 (210 boxes of 0.4 m, rows 20..1, centred on x = 0) and its tower10 placed apart at x = 8, on a
    /// floor plane, friction 0.6, gravity -9.81 (separate islands). Tick 1: created. They sleep. Tick 600: one box is
    /// dropped onto the pyramid's top (only the pyramid's island may wake; it sleeps again).
    /// Tick 1200: that box is destroyed (its neighbours wake, then sleep again). Then Save→Load at 590 (asleep), 610
    /// (waking) and 1205 (after the removal): every later Save hash equals the straight run.
    /// </summary>
    internal static int Wake(string dir)
    {
        Directory.CreateDirectory(dir);
        var straight = RunWake(-1, out var rows, out var tower, out var pyramid, dir);
        File.WriteAllLines(Path.Combine(dir, "hashes.txt"), straight);
        using (var csv = new StreamWriter(Path.Combine(dir, "ticks.csv")))
        {
            csv.WriteLine("tick,awake,pyramidAwake,towerAwake,woken,slept,stepMs");
            foreach (var r in rows) csv.WriteLine(FormattableString.Invariant($"{r.Tick},{r.Awake},{r.PyramidAwake},{r.TowerAwake},{r.Woken},{r.Slept},{r.Ms:F4}"));
        }
        int FirstAllAsleep(int from, int to) => rows.FirstOrDefault(r => r.Tick >= from && r.Tick < to && r.Awake == 0).Tick;
        int sleep1 = FirstAllAsleep(1, DropAt), sleep2 = FirstAllAsleep(DropAt, RemoveAt), sleep3 = FirstAllAsleep(RemoveAt, End + 1);
        int towerWokeAfterSleep = rows.Count(r => r.Tick > sleep1 && sleep1 > 0 && r.TowerAwake > 0);
        int pyramidWokeAtDrop = rows.FirstOrDefault(r => r.Tick > DropAt && r.PyramidAwake > 0).Tick;
        int pyramidWokeAtRemove = rows.FirstOrDefault(r => r.Tick >= RemoveAt && r.PyramidAwake > 0).Tick;
        var resumes = new List<Dictionary<string, object>>();
        foreach (int at in new[] { 590, 610, 1205 })
        {
            var resumed = RunWake(at, out _, out _, out _);
            int same = resumed.Zip(straight).Count(p => p.First == p.Second);
            resumes.Add(new() { ["at"] = at, ["sameTicks"] = same, ["ticks"] = straight.Count, ["ok"] = same == straight.Count });
        }
        double[] allAsleepMs = rows.Where(r => r.Awake == 0).Select(r => r.Ms).ToArray();
        double[] partialMs = rows.Where(r => r.TowerAwake == 0 && r.PyramidAwake > 0 && r.Tick > sleep1).Select(r => r.Ms).ToArray();
        bool ok = sleep1 > 0 && sleep2 > 0 && sleep3 > 0 && towerWokeAfterSleep == 0 && pyramidWokeAtDrop > 0 && pyramidWokeAtRemove > 0
            && resumes.All(r => (bool)r["ok"]);
        var summary = new Dictionary<string, object>
        {
            ["runtime"] = Program.Runtime(), ["pyramidBodies"] = pyramid, ["towerBodies"] = tower,
            ["allAsleepTick"] = sleep1, ["dropAt"] = DropAt, ["pyramidWokeTick"] = pyramidWokeAtDrop, ["allAsleepAgainTick"] = sleep2,
            ["removeAt"] = RemoveAt, ["pyramidWokeAfterRemoveTick"] = pyramidWokeAtRemove, ["allAsleepAfterRemoveTick"] = sleep3,
            ["towerAwakeTicksAfterFirstSleep"] = towerWokeAfterSleep,
            ["mostAwakeAfterDrop"] = rows.Where(r => r.Tick >= DropAt && r.Tick < RemoveAt).Max(r => r.Awake),
            ["mostAwakeAfterRemove"] = rows.Where(r => r.Tick >= RemoveAt).Max(r => r.Awake), ["stepMsAllAsleep"] = Program.Stats(allAsleepMs),
            ["stepMsPyramidAwakeTowerAsleep"] = Program.Stats(partialMs), ["resume"] = resumes, ["ok"] = ok,
        };
        File.WriteAllText(Path.Combine(dir, "wake.json"), Program.Json(summary));
        Console.WriteLine($"wake: asleep {sleep1}, drop woke {pyramidWokeAtDrop}, asleep {sleep2}, remove woke {pyramidWokeAtRemove}, asleep {sleep3}, tower woke {towerWokeAfterSleep} ticks, resume {string.Join(' ', resumes.Select(r => r["sameTicks"]))} -> {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 3;
    }

    private readonly record struct WakeRow(int Tick, int Awake, int PyramidAwake, int TowerAwake, int Woken, int Slept, double Ms);

    private static List<string> RunWake(int reloadAt, out List<WakeRow> rows, out int towerCount, out int pyramidCount, string? picturesTo = null)
    {
        var session = new SoftRigidSession(null, [new SoftPlane(1000, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);
        var creations = new List<SoftBodyCreation>();
        var pyramidIds = new HashSet<uint>(); var towerIds = new HashSet<uint>();
        var box = new SoftVector3(0.2f, 0.2f, 0.2f);
        for (int row = 0, k = 0; row < 20; row++)
            for (int i = 0; i < 20 - row; i++, k++)
            {
                uint id = (uint)(100 + k);
                creations.Add(new(new EcsEntityDefinition(Entity(1000 + k), "pyramid/" + k, []), SoftBodyDefinition.Box(id, box, 1f, SoftMaterial.Default),
                    SoftBodyState.At(new((i - (19 - row) * 0.5f) * 0.4f, 0.2f + 0.4f * row, 0f))));
                pyramidIds.Add(id);
            }
        for (int level = 0; level < 10; level++)
        {
            uint id = (uint)(2000 + level);
            creations.Add(new(new EcsEntityDefinition(Entity(2000 + level), "tower/" + level, []), SoftBodyDefinition.Box(id, box, 1f, SoftMaterial.Default),
                SoftBodyState.At(new(8f, 0.2f + 0.4f * level, 0f))));
            towerIds.Add(id);
        }
        towerCount = towerIds.Count; pyramidCount = pyramidIds.Count;
        session.QueueCreateBodies(creations);
        var hashes = new List<string>(End);
        rows = new List<WakeRow>(End);
        while (session.Tick < End)
        {
            if (session.Tick == reloadAt) session = SoftRigidSession.Load(session.Save());
            long next = session.Tick + 1;
            if (next == DropAt)
                session.QueueCreateBody(new EcsEntityDefinition(DropEntity, "drop", []), SoftBodyDefinition.Box(999, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default),
                    new SoftBodyState(new(0f, 9.5f, 0f), SoftQuaternion.FromAxisAngle(new(0f, 1f, 0f), 0.3f)));
            if (next == RemoveAt && session.TryGetHandle(DropEntity, out var drop)) session.QueueDestroy(drop);
            long t0 = Stopwatch.GetTimestamp();
            var result = session.Step();
            double ms = Program.Ms(Stopwatch.GetTimestamp() - t0);
            int pyramidAwake = 0, towerAwake = 0;
            foreach (var s in session.SleepStates)
            {
                if (s.Asleep) continue;
                if (pyramidIds.Contains(s.ColliderId)) pyramidAwake++;
                else if (towerIds.Contains(s.ColliderId)) towerAwake++;
            }
            var st = result.Physics;
            rows.Add(new((int)session.Tick, st.AwakeBodyCount, pyramidAwake, towerAwake, st.WokenIslandCount, st.SleptIslandCount, ms));
            hashes.Add(session.Tick + " " + Program.Sha(session.Save()));
            if (reloadAt < 0 && picturesTo is { } dir && session.Tick is 590 or 1190 or 1800)
                Program.Picture(Path.Combine(dir, $"wake-t{session.Tick}.png"), session.Physics, floorY: 0f, extraWide: false, half: _ => box);
        }
        return hashes;
    }

    // ------------------------------------------------------------------ entry diagnostics

    /// <summary>Unsupported features stop at the entry with their code; the session (Save hash, queue) is unchanged and
    /// steps on.</summary>
    internal static int Diagnostics(string dir)
    {
        Directory.CreateDirectory(dir);
        var session = new SoftRigidSession(null, [new SoftPlane(1, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);
        var box = new ContactBody(new FreeRigidBody(new(10, RigidShape.Box, S, new(S / 4, S / 4, S / 4)), new(0, S, 0), default, PhysicsQuaternion.Identity, default));
        session.QueueCreateBody(new EcsEntityDefinition(Entity(10), "box", []), new BodyTopologyAddition(box));
        for (int i = 0; i < 5; i++) session.Step();
        session.TryGetHandle(Entity(10), out var handle);
        string before = Program.Sha(session.Save());
        var cases = new (string Name, string Expected, Action Act)[]
        {
            ("capsule", "SOFT_SOLVER_UNSUPPORTED_CAPSULE", () => session.QueueCreateBody(new EcsEntityDefinition(Entity(20), "capsule", []),
                new BodyTopologyAddition(new ContactBody(new FreeRigidBody(new(20, RigidShape.Capsule, S, new(S / 4, S / 2, 0)), new(0, 3 * S, 0), default, PhysicsQuaternion.Identity, default))))),
            ("joint", "SOFT_SOLVER_UNSUPPORTED_JOINT", () => session.QueueCreateJoint(new JointDefinition(1, JointKind.Hinge, 10, 1, default, default,
                PhysicsVector3.UnitY, PhysicsVector3.UnitY, PhysicsVector3.UnitX, PhysicsVector3.UnitX), handle, handle)),
            ("ccd", "SOFT_SOLVER_UNSUPPORTED_CCD", () => session.QueueCreateBody(new EcsEntityDefinition(Entity(21), "fast", []),
                new BodyTopologyAddition(new ContactBody(new FreeRigidBody(new(21, RigidShape.Box, S, new(S / 4, S / 4, S / 4)), new(0, 3 * S, 0), new(0, -40 * S, 0), PhysicsQuaternion.Identity, default)), Continuous: true))),
            ("kinematic", "SOFT_SOLVER_UNSUPPORTED_KINEMATIC", () => session.SetKinematicTargets([new KinematicTarget(10, new(0, S, 0), PhysicsQuaternion.Identity)])),
            ("pose-write", "SOFT_SESSION_PROTECTED_COMPONENT", () => session.QueueSet(handle, EcsPhysicsSession.PoseSchema.DefaultComponent())),
            ("duplicate-id", "SOFT_BODY_DUPLICATE", () => session.QueueCreateBody(new EcsEntityDefinition(Entity(22), "again", []),
                SoftBodyDefinition.Box(10, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0f, 5f, 0f)))),
        };
        var results = new List<Dictionary<string, object>>();
        foreach (var (name, expected, act) in cases)
        {
            string code;
            try { act(); code = "(none)"; }
            catch (SoftPhysicsException e) { code = e.Code; }
            catch (Exception e) { code = e.GetType().Name + ": " + e.Message; }
            string after = Program.Sha(session.Save());
            results.Add(new() { ["case"] = name, ["expected"] = expected, ["code"] = code, ["pending"] = session.PendingCount, ["saveUnchanged"] = after == before,
                ["ok"] = code == expected && session.PendingCount == 0 && after == before });
        }
        long tick = session.Tick; session.Step();
        bool steps = session.Tick == tick + 1;
        bool ok = results.All(r => (bool)r["ok"]) && steps;
        File.WriteAllText(Path.Combine(dir, "diag.json"), Program.Json(new Dictionary<string, object> { ["cases"] = results, ["stepsAfter"] = steps, ["ok"] = ok }));
        foreach (var r in results) Console.WriteLine($"{r["case"],-14} {r["code"],-36} pending {r["pending"]} saveUnchanged {r["saveUnchanged"]}");
        Console.WriteLine(ok ? "diag ok" : "diag FAILED");
        return ok ? 0 : 3;
    }
}
