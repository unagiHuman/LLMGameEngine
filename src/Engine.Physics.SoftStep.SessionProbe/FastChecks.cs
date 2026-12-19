using Engine.Physics.SoftStep.Fast;
using Engine.Simulation.Fast;

namespace Engine.Physics.SoftStep.SessionProbe;

// S5 F6 and entry checks of SoftFastSession: fcheck --out DIR
//  1. A game system that throws at one tick: the tick is discarded (tick, fast Save, physics Save, queue unchanged);
//     the next tick after the fault is gone equals a run without the fault (hash).
//  2. A physics error inside the tick (a queued velocity above the world limit passes the entry but the step clamps
//     nothing: use an impulse at a point that overflows): same checks.
//  3. Entry diagnostics: duplicate id, destroy twice, a static body's velocity, a session column in a creation, a game
//     system writing soft.body, a row destroyed by the game, Save with queued commands, Load of another declaration.
internal static class FastChecks
{
    private sealed class Pusher(SoftFastBodies b) : IFastSystem
    {
        public long FailAt = -1;
        public void Run(in FastChunk chunk)
        {
            if (chunk.Tick + 1 == FailAt) throw new InvalidOperationException("the game system fails at this tick");
            var py = chunk.Read(b.PositionY);
            var fy = chunk.Write(b.ForceY!.Value);
            for (int k = 0; k < chunk.Count; k++) fy[k] = py[chunk.Start + k] < 1f ? 12f : 0f;   // lift bodies near the floor a little
        }
    }

    private static (SoftFastSession Session, Pusher Pusher, FastColumn<int> Look) Make(int threads)
    {
        var b = new FastWorldBuilder();
        var t = b.Table("bodies", 512);
        var bodies = SoftFastBodies.Declare(t, forces: true);
        var look = t.Int("look");
        var pusher = new Pusher(bodies);
        b.System("push", t.Handle, pusher, [bodies.PositionY], [bodies.ForceY!.Value, bodies.ForceX!.Value, bodies.ForceZ!.Value], 64);
        var s = SoftFastSession.Create(b, bodies, new SoftWorldSettings { SleepEnabled = true }, [new SoftPlane(1000, new(0f, 1f, 0f), 0f, SoftMaterial.Default)], threads);
        return (s, pusher, look);
    }

    private static void Births(SoftFastSession s, FastColumn<int> look, long tick)
    {
        if (tick > 40) return;
        for (int i = 0; i < 4; i++)
        {
            uint id = (uint)(tick * 4 + i + 1);
            s.QueueCreateBody(SoftBodyDefinition.Box(id, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default),
                new SoftBodyState(new((i - 1.5f) * 0.6f, 2f + tick * 0.02f, (tick % 5) * 0.3f - 0.6f), SoftQuaternion.Identity)).Set(look, (int)(tick % 3));
        }
    }

    private static string Hash(SoftFastSession s) => Program.Sha(s.Save());

    public static int Run(string dir)
    {
        Directory.CreateDirectory(dir);
        var results = new List<Dictionary<string, object>>();
        bool ok = true;
        void Record(string name, bool pass, string detail) { results.Add(new() { ["check"] = name, ["ok"] = pass, ["detail"] = detail }); ok &= pass; Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {name}: {detail}"); }

        // Reference: 120 ticks with an impulse at tick 60.
        var refHashes = new List<string>();
        {
            var (s, _, look) = Make(1);
            using (s)
                for (long k = 1; k <= 120; k++)
                {
                    Births(s, look, k);
                    if (k == 60) s.QueueImpulse(s.World.EntityAt(s.Bodies.Table, 3), new(0f, 2f, 0f));
                    s.Step(); refHashes.Add(Hash(s));
                }
        }
        // 1. The game system fails at tick 50 (once); then the same commands are stepped again.
        foreach (int threads in new[] { 1, 6 })
        {
            var (s, pusher, look) = Make(threads);
            using (s)
            {
                pusher.FailAt = 30;
                int same = 0; string detail = "";
                for (long k = 1; k <= 120; k++)
                {
                    Births(s, look, k);
                    if (k == 60) s.QueueImpulse(s.World.EntityAt(s.Bodies.Table, 3), new(0f, 2f, 0f));
                    if (k == 30)
                    {
                        string before = Hash2(s); int pending = s.PendingCount; long tick = s.Tick;
                        try { s.Step(); detail = "no exception"; }
                        catch (Exception e) { detail = e.GetType().Name + " " + First(e.Message); }
                        bool kept = Hash2(s) == before && s.PendingCount == pending && s.Tick == tick;
                        Record($"system-throws w{threads}", kept && detail != "no exception", $"{detail}; state kept {kept}, queue {s.PendingCount}/{pending}");
                        pusher.FailAt = -1;
                    }
                    s.Step();
                    if (Hash(s) == refHashes[(int)k - 1]) same++;
                }
                Record($"after-failure w{threads}", same == 120, $"{same}/120 ticks equal to the run without the failure");
            }
        }
        // 2. A physics error inside the tick: an impulse that passes the entry but whose speed is above the limit.
        {
            var (s, _, look) = Make(1);
            using (s)
            {
                for (long k = 1; k <= 30; k++) { Births(s, look, k); s.Step(); }
                string before = Hash2(s);
                s.QueueImpulse(s.World.EntityAt(s.Bodies.Table, 2), new(0f, 1e6f, 0f));
                string detail;
                try { s.Step(); detail = "no exception"; }
                catch (SoftPhysicsException e) { detail = e.Code; }
                catch (Exception e) { detail = e.GetType().Name + " " + First(e.Message); }
                Record("physics-error", detail == "SOFT_VELOCITY_RANGE" && Hash2(s) == before && s.PendingCount == 1 && s.Tick == 30, $"{detail}; state kept {Hash2(s) == before}, queue {s.PendingCount}");
                s.ClearPending();
                s.Step();
                Record("physics-error-then-step", s.Tick == 31, $"tick {s.Tick}");
            }
        }
        // 3. Entry diagnostics.
        {
            var (s, _, look) = Make(1);
            using (s)
            {
                for (long k = 1; k <= 3; k++) { Births(s, look, k); s.Step(); }
                string before = Hash2(s);
                Code("duplicate-id", () => s.QueueCreateBody(SoftBodyDefinition.Box(5, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default), new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.Identity)), "SOFT_BODY_DUPLICATE");
                Code("plane-id", () => s.QueueCreateBody(SoftBodyDefinition.Box(1000, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default), new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.Identity)), "SOFT_BODY_DUPLICATE");
                var e0 = s.World.EntityAt(s.Bodies.Table, 0);
                s.QueueDestroy(e0);
                Code("destroy-twice", () => s.QueueDestroy(e0), "SOFT_SESSION_DESTROY_TWICE");
                Code("velocity-of-destroyed", () => s.QueueSetVelocity(e0, default), "SOFT_FAST_ENTITY");
                Code("save-with-queue", () => s.Save(), "SOFT_SESSION_PENDING");
                s.ClearPending();
                Code("session-column", () => s.QueueCreateBody(SoftBodyDefinition.Box(900, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default), new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.Identity)).Set(s.Bodies.PositionX, 1f), "SOFT_FAST_COLUMN_OWNED");
                s.ClearPending();
                Code("game-destroys-row", () => { s.World.Destroy(s.World.EntityAt(s.Bodies.Table, 1)); s.Step(); }, "SOFT_FAST_ROWS");
                Record("entry-diagnostics-keep-physics", Program.Sha(s.Physics.Save()) == before.Split('|')[1], "the physics world is unchanged by the rejected entries");
                // Load of a save of another declaration (a world without the push system).
                var b2 = new FastWorldBuilder(); var t2 = b2.Table("bodies", 512); var bodies2 = SoftFastBodies.Declare(t2, forces: true); t2.Int("look");
                using var other = SoftFastSession.Create(b2, bodies2);
                other.Step();
                var (s3, _, look3) = Make(1);
                using (s3)
                {
                    for (long k = 1; k <= 3; k++) { Births(s3, look3, k); s3.Step(); }
                    string h3 = Hash(s3);
                    Code("load-other-declaration", () => s3.Load(other.Save()), "ECS_FAST_SAVE_DEFINITION", typeof(FastWorldException));
                    Record("load-rejected-keeps-state", Hash(s3) == h3, "state unchanged after the rejected Load");
                }
            }
        }
        // 4. A game system that writes soft.body is refused at Create.
        {
            var b = new FastWorldBuilder(); var t = b.Table("bodies", 64); var bodies = SoftFastBodies.Declare(t);
            b.System("bad", t.Handle, new Pusher(bodies), [], [bodies.Body]);
            Code("system-writes-body", () => SoftFastSession.Create(b, bodies).Dispose(), "SOFT_FAST_COLUMN_OWNED");
        }
        // 5. What SoftRigidSession offers besides its ECS: static bodies, sleep and wake, collider id allocation, pose reads.
        {
            var b = new FastWorldBuilder(); var t = b.Table("bodies", 64); var bodies = SoftFastBodies.Declare(t);
            using var s = SoftFastSession.Create(b, bodies, new SoftWorldSettings { SleepEnabled = true }, [new SoftPlane(1000, new(0f, 1f, 0f), 0f, SoftMaterial.Default)]);
            s.QueueCreateBody(SoftBodyDefinition.StaticBox(500, new(1f, 0.5f, 1f), SoftMaterial.Default), SoftBodyState.At(new(3f, 0.5f, 0f)));
            s.QueueCreateBody(SoftBodyDefinition.Box(1, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0f, 1f, 0f)));
            s.QueueCreateBody(SoftBodyDefinition.Box(2, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0f, 1.6f, 0f)));
            var first = s.AllocateColliderIds(2);
            Record("allocate-with-queue", first.SequenceEqual(new uint[] { 3, 4 }), string.Join(",", first));
            s.Step();
            FastEntity st = s.EntityOf(500), e1 = s.EntityOf(1), e2 = s.EntityOf(2);
            Code("static-velocity", () => s.QueueSetVelocity(st, default), "SOFT_BODY_STATIC");
            Code("static-wake", () => s.QueueWake(st), "SOFT_BODY_STATIC");
            Record("static-row", s.World.Get(st, bodies.PositionY) == 0.5f && s.GetPose(st).Position.Y == 0.5f && s.GetColliderId(st) == 500, $"py {s.World.Get(st, bodies.PositionY)}");
            int k = 1; while (s.AwakeBodyCount > 0 && k < 600) { s.Step(); k++; }
            bool asleep = s.GetSleepState(e1).Asleep && s.GetSleepState(e2).Asleep;
            var pose = s.GetPose(e2);
            bool same = pose.Position.Y == s.World.Get(e2, bodies.PositionY) && pose.Rotation.W == s.World.Get(e2, bodies.RotationW) && s.GetVelocity(e2).Linear.Y == s.World.Get(e2, bodies.LinearY);
            Record("sleep", asleep && same, $"asleep at tick {s.Tick}: {asleep}; pose and velocity equal to the columns: {same}");
            s.QueueWake(e1); s.Step();
            Record("wake", !s.GetSleepState(e1).Asleep && !s.GetSleepState(e2).Asleep && s.AwakeBodyCount == 2, $"awake {s.AwakeBodyCount} after QueueWake (the island of 1 and 2)");
            s.QueueDestroy(e1); s.Step();
            var reuse = s.AllocateColliderIds(3);
            Record("allocate-reuse", reuse.SequenceEqual(new uint[] { 1, 3, 4 }), string.Join(",", reuse));
        }
        File.WriteAllText(Path.Combine(dir, "fcheck.json"), Program.Json(new Dictionary<string, object> { ["ok"] = ok, ["checks"] = results }));
        return ok ? 0 : 3;

        void Code(string name, Action a, string code, Type? type = null)
        {
            string got;
            try { a(); got = "no exception"; }
            catch (SoftPhysicsException e) { got = e.Code; }
            catch (FastWorldException e) { got = e.Code; }
            catch (Exception e) { got = e.GetType().Name + " " + First(e.Message); }
            Record(name, got == code, got);
        }
    }

    private static string Hash2(SoftFastSession s) => Program.Sha(s.World.Save()) + "|" + Program.Sha(s.Physics.Save());
    private static string First(string m) => m.Length > 160 ? m[..160] : m;
}

// The SDK docs example of SoftFastSession (docs/softstep.md), without the render bridge: fdoc
internal static class FastDocExample
{
    public static int Run()
    {
        var b = new FastWorldBuilder();
        var t = b.Table("box", 4096);
        var body = SoftFastBodies.Declare(t);
        var look = t.Int("look");
        using var session = SoftFastSession.Create(b, body, new SoftWorldSettings(),
            [new SoftPlane(1_000_000, SoftVector3.UnitY, 0f, SoftMaterial.Default)], threads: 6);
        session.QueueCreateBody(SoftBodyDefinition.Box(1, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default),
            SoftBodyState.At(new(0f, 3f, 0f))).Set(look, 2);
        for (int k = 0; k < 128; k++) session.Step();
        FastEntity e = session.EntityOf(1);
        Console.WriteLine($"fdoc y {session.World.Get(e, body.PositionY):R} look {session.World.Get(e, look)} tick {session.Tick}");
        return 0;
    }
}

// jobs zero-alloc: SoftFastSession ticks allocate nothing (CoreCLR and NativeAOT), and SoftSort orders as Array.Sort: falloc
internal static class FastAllocParts
{
    public static int Run()
    {
        int failed = 0;
        void Check(string name, long bytes) { Console.WriteLine($"falloc {Program.Runtime()} {name} {bytes} B"); if (bytes != 0) failed++; }
        long Measure(Action a) { a(); a(); long t0 = GC.GetTotalAllocatedBytes(true); for (int k = 0; k < 100; k++) a(); return (GC.GetTotalAllocatedBytes(true) - t0) / 100; }

        var b = new FastWorldBuilder();
        var t = b.Table("box", 256);
        var body = SoftFastBodies.Declare(t);
        using var s = SoftFastSession.Create(b, body, new SoftWorldSettings { SleepEnabled = false },
            [new SoftPlane(1_000_000, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);
        for (uint i = 1; i <= 64; i++)
            s.QueueCreateBody(SoftBodyDefinition.Box(i, new(0.25f, 0.25f, 0.25f), 1f, SoftMaterial.Default), SoftBodyState.At(new((i % 8) * 0.6f, 0.3f + (i / 8) * 0.6f, 0f)));
        for (int k = 0; k < 200; k++) s.Step();
        var e = s.EntityOf(3);
        Check("session step", Measure(() => s.Step()));
        Check("velocity + session step", Measure(() => { s.QueueSetVelocity(e, default); s.Step(); }));
        var p = s.Physics.Fork();
        Check("SoftWorld.Step", Measure(() => p.Step()));
        var spare = s.Physics.Fork();
        Check("CopyStateFrom", Measure(() => spare.CopyStateFrom(p)));

        // Removal sorts its ids (and wakes islands) every tick: 40 at once, as E2's clear and destroys (102 rounds of 40).
        var w = s.Physics.Fork(); var ids = new uint[40];
        for (uint i = 0; i < 4400; i++) w.AddBody(SoftBodyDefinition.Box(100_000 + i, new(0.1f, 0.1f, 0.1f), 1f, SoftMaterial.Default), SoftBodyState.At(new(-40f + (i % 80) * 0.5f, 10f + (i / 80) * 0.5f, 20f)));
        uint next = 100_000;
        Check("RemoveBodies(40)", Measure(() => { for (int k = 0; k < 40; k++) ids[k] = next + (uint)(39 - k); next += 40; w.RemoveBodies(ids); }));

        // SoftSort gives Array.Sort's order (random ranges with repeats, 0..300 long), and allocates nothing.
        var rng = new Random(12345); var x = new uint[300]; var y = new uint[300]; int differ = 0;
        for (int round = 0; round < 2000; round++)
        {
            int n = rng.Next(0, 301);
            for (int k = 0; k < n; k++) x[k] = y[k] = (uint)rng.Next(0, round % 2 == 0 ? 50 : int.MaxValue);
            SoftSort.Sort(x, n); Array.Sort(y, 0, n);
            if (!x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n))) differ++;
        }
        Console.WriteLine($"falloc {Program.Runtime()} SoftSort == Array.Sort: {2000 - differ}/2000");
        if (differ != 0) failed++;
        Check("SoftSort(300)", Measure(() => { for (int k = 0; k < 300; k++) x[k] = (uint)(300 - k); SoftSort.Sort(x, 300); }));
        Console.WriteLine($"falloc {Program.Runtime()} {(failed == 0 ? "passed" : $"FAILED {failed}")}");
        return failed == 0 ? 0 : 1;
    }
}
