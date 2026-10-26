using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Jobs;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceSphereFixtureStep(long Tick, bool Accepted, string? Failure, bool WorkerExact,
    bool LoadExact, bool Atomic, bool GeometryValid, bool SingleFeatureValid, double PairMillimetres,
    double BowlMillimetres, int Contacts, int JobBatches, bool? SpinObserved = null,
    bool CoulombCircleValid = true, bool? NormalReduced = null,
    string? ContactPhase = null, bool? RecontactSupported = null);
internal sealed record RiceSphereFixtureResult(string Name, bool Passed, RiceSphereFixtureStep[] Steps);
internal sealed record RiceSphereFixtureReport(string Contract, string Solver, string Shape, long RadiusRaw,
    long HalfSegmentRaw, int[] Workers, bool FormatAndConversionChecks, bool RootKernelChecks, bool Passed, RiceSphereFixtureResult[] Fixtures);
[JsonSerializable(typeof(RiceSphereFixtureReport))]
internal partial class SphereFixtureJson : JsonSerializerContext { }

internal static partial class Program
{
    // One common center layout avoids attributing different initial packing densities to shape arithmetic.
    // Capsule length is 5 mm; sphere diameter is about 2.962 mm. These .31/.31/.55 cm spacings fit both.
    private static RiceGrainWorld MatchedPacking(int count, RiceSolverMode solver, RiceCollisionShape shape, int fixedHz = 64,
        RiceBowlMotionProfile motion = RiceBowlMotionProfile.Continuous,
        RiceAdaptiveSolverProfile adaptiveProfile = RiceAdaptiveSolverProfile.Compatible)
    {
        byte[] bytes = new RiceGrainWorld(count, solver, shape, fixedHz, motion, adaptiveProfile).Save(); int data = SnapshotDataOffset(bytes), placed = 0;
        const long s = FixtureUnit;
        for (int layer = 0; placed < count; layer++)
        for (int z = -5; z <= 5 && placed < count; z++)
        for (int x = -9; x <= 9 && placed < count; x++)
        {
            long px = x * 31 * s / 100, pz = z * 11 * s / 20;
            if ((Int128)px * px + (Int128)pz * pz > (Int128)9 * s * s) continue;
            PutSphereVector(bytes, data + placed * 96, new(px, (layer + 1) * 31 * s / 100 + 3 * s / 5, pz));
            placed++;
        }
        return RiceGrainWorld.Load(bytes);
    }

    private static void PutSphereVector(byte[] bytes, int offset, FixtureVector vector)
    {
        BitConverter.GetBytes(vector.X).CopyTo(bytes, offset); BitConverter.GetBytes(vector.Y).CopyTo(bytes, offset + 8);
        BitConverter.GetBytes(vector.Z).CopyTo(bytes, offset + 16);
    }

    private static byte[] ColdSphereSnapshot(RiceSolverMode solver, FixtureBody[] bodies)
    {
        byte[] bytes = new RiceGrainWorld(bodies.Length, solver, RiceCollisionShape.Sphere, 64).Save();
        int data = SnapshotDataOffset(bytes);
        if (data != 48 || BitConverter.ToInt32(bytes, 32) != (int)RiceCollisionShape.Sphere
            || BitConverter.ToInt32(bytes, 36) != 0 || BitConverter.ToInt64(bytes, 40) != 0)
            throw new InvalidOperationException("RICE_SPHERE_FIXTURE_COLD_FORMAT");
        for (int i = 0; i < bodies.Length; i++)
        {
            int offset = data + i * 96; var body = bodies[i];
            PutSphereVector(bytes, offset, body.Position); PutSphereVector(bytes, offset + 24, body.Axis);
            PutSphereVector(bytes, offset + 48, body.Velocity); PutSphereVector(bytes, offset + 72, body.Momentum);
        }
        return bytes;
    }

    private static int RunSphereFixtures(string output, RiceSolverMode solver)
    {
        const long s = FixtureUnit;
        var prototype = new RiceGrainWorld(2, solver, RiceCollisionShape.Sphere, 64);
        long radius = prototype.RadiusRaw >> 16;
        var z = new FixtureVector(0, 0, s);
        FixtureBody Body(long x, long y, long zz = 0, FixtureVector? direction = null, FixtureVector velocity = default)
            => new(new(x, y, zz), direction ?? z, velocity);
        List<(string Name, FixtureBody[] Bodies, int ExpectedB, int Feature, bool Spin)> inputs =
        [
            // Keep the normal-only pair clear of the bowl throughout this four-Tick free fall.
            ("sphere-pair-single-point", [Body(0, 4 * s), Body(2 * radius - s / 100, 4 * s, direction: new(s, 0, 0))], 1, 0, false),
            ("sphere-bowl-single-point", [Body(0, radius - s / 100)], -1, 0, false),
            ("sphere-floor-single-point", [Body(12 * s, -4 * s + radius - s / 100)], -1, 2, false)
        ];
        if (solver is RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive)
        {
            inputs.Add(("sphere-bowl-sliding-spin", [Body(0, radius - s / 100, velocity: new(8 * s, 0, 3 * s))], -1, 0, true));
            inputs.Add(("sphere-floor-sliding-spin", [Body(12 * s, -4 * s + radius - s / 100, velocity: new(8 * s, 0, 3 * s))], -1, 2, true));
        }
        using var one = solver == RiceSolverMode.LocalContacts ? new JobScheduler(1) : null;
        using var four = solver == RiceSolverMode.LocalContacts ? new JobScheduler(4) : null;
        var results = new List<RiceSphereFixtureResult>();
        foreach (var input in inputs)
        {
            var first = RiceGrainWorld.Load(ColdSphereSnapshot(solver, input.Bodies)); var second = RiceGrainWorld.Load(first.Save());
            RiceGrainWorld? loaded = null; var steps = new List<RiceSphereFixtureStep>();
            for (int tick = 1; tick <= 4; tick++)
            {
                byte[] before = first.Save(), beforeOther = second.Save(); var stats = first.LastStatistics; var timings = first.LastTimings;
                string? failure = null, otherFailure = null; bool accepted = true;
                try { Advance(first, false, one); } catch (RigidBodyException error) { accepted = false; failure = error.Message; }
                try { Advance(second, false, four); } catch (RigidBodyException error) { otherFailure = error.Message; }
                byte[] save = first.Save(), otherSave = second.Save();
                bool worker = failure == otherFailure && save.AsSpan().SequenceEqual(otherSave);
                bool atomic = accepted || save.AsSpan().SequenceEqual(before) && otherSave.AsSpan().SequenceEqual(beforeOther)
                    && first.LastStatistics == stats && first.LastTimings == timings;
                bool load = true;
                if (loaded is not null)
                {
                    string? loadFailure = null;
                    try { Advance(loaded, false, four); } catch (RigidBodyException error) { loadFailure = error.Message; }
                    load = failure == loadFailure && save.AsSpan().SequenceEqual(loaded.Save());
                }
                else if (accepted) { loaded = RiceGrainWorld.Load(save); load = save.AsSpan().SequenceEqual(loaded.Save()); }
                var oracle = Oracle(first);
                bool geometry = accepted && oracle.Pair <= .2501 && oracle.Bowl <= .2501 && first.HalfSegmentRaw == 0;
                bool features = SphereFeatureState(save, solver, input.ExpectedB, input.Feature, tick == 1);
                bool circle = SphereCoulombCircle(save, solver);
                bool? spin = input.Spin ? first.Grains.Any(g => g.AngularVelocity.XRaw != 0 || g.AngularVelocity.YRaw != 0 || g.AngularVelocity.ZRaw != 0) : null;
                if (input.ExpectedB >= 0 && accepted)
                {
                    // A normal force through sphere centers must not create spin, even with different visual axes.
                    geometry &= first.Grains.All(g => g.AngularVelocity.XRaw == 0 && g.AngularVelocity.YRaw == 0 && g.AngularVelocity.ZRaw == 0);
                }
                steps.Add(new(first.Tick, accepted, failure, worker, load, atomic, geometry, features,
                    oracle.Pair, oracle.Bowl, first.LastStatistics.Contacts, first.LastStatistics.JobBatches, spin, circle));
                if (!accepted || otherFailure is not null) break;
            }
            results.Add(new(input.Name, steps.Count == 4 && steps.All(t => t.Accepted && t.WorkerExact && t.LoadExact
                && t.Atomic && t.GeometryValid && t.SingleFeatureValid && t.SpinObserved != false && t.CoulombCircleValid), steps.ToArray()));
        }
        if (solver is RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive)
        {
            byte[] input = ColdSphereSnapshot(solver,
                [Body(12 * s, -4 * s + radius - s / 100, velocity: new(20 * s, 0, 12 * s))]);
            var supported = RiceGrainWorld.Load(input); supported.Step(); byte[] warm = supported.Save();
            results.Add(RunSphereReleaseFixture(warm, solver));
            if (solver == RiceSolverMode.SphereContacts) results.Add(RunSphereAtomicSpeedFixture(warm, solver));
            results.Add(RunSphereLatePositionFixture(warm, solver));
        }
        bool format = SphereSnapshotChecks(solver), roots = GrainRootChecks();
        var report = new RiceSphereFixtureReport("physics-rice-sphere-fixtures-v1", solver.ToString(), "Sphere",
            prototype.RadiusRaw, prototype.HalfSegmentRaw, solver == RiceSolverMode.LocalContacts ? [1, 4] : [1],
            format, roots, format && roots && results.All(t => t.Passed), results.ToArray());
        string json = JsonSerializer.Serialize(report, SphereFixtureJson.Default.RiceSphereFixtureReport);
        File.WriteAllText(Path.Combine(output, "sphere-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }

    private static bool SphereCoulombCircle(byte[] bytes, RiceSolverMode solver)
    {
        const long s = FixtureUnit;
        int count = BitConverter.ToInt32(bytes, 8), contacts = BitConverter.ToInt32(bytes, 36);
        int start = 48 + count * 96, stride = solver == RiceSolverMode.LocalContacts ? 180 : 172;
        for (int i = 0; i < contacts; i++)
        {
            int at = start + i * stride; long normal = BitConverter.ToInt64(bytes, at + 148);
            long t0 = BitConverter.ToInt64(bytes, at + 156), t1 = BitConverter.ToInt64(bytes, at + 164);
            if (normal < 0) return false;
            Int128 scaled = (Int128)normal * (3 * s / 10);
            long cap = checked((long)(scaled / s)); var remainder = scaled % s;
            if (2 * remainder > s || 2 * remainder == s && (cap & 1) != 0) cap++;
            if ((Int128)t0 * t0 + (Int128)t1 * t1 > (Int128)cap * cap) return false;
        }
        return true;
    }

    private static long SphereNormalSum(byte[] bytes, RiceSolverMode solver)
    {
        int count = BitConverter.ToInt32(bytes, 8), contacts = BitConverter.ToInt32(bytes, 36);
        int start = 48 + count * 96, stride = solver == RiceSolverMode.LocalContacts ? 180 : 172; long sum = 0;
        for (int i = 0; i < contacts; i++) sum += BitConverter.ToInt64(bytes, start + i * stride + 148);
        return sum;
    }

    private static RiceSphereFixtureResult RunSphereReleaseFixture(byte[] warm, RiceSolverMode solver)
    {
        const long s = FixtureUnit;
        byte[] input = (byte[])warm.Clone();
        // Accepted support and friction remain real warm state; the changed input now lifts the sphere off the floor.
        BitConverter.GetBytes(20 * s).CopyTo(input, 48 + 48 + 8);
        long oldNormal = SphereNormalSum(input, solver);
        var first = RiceGrainWorld.Load(input); var second = RiceGrainWorld.Load(input); var loaded = RiceGrainWorld.Load(input);
        var steps = new List<RiceSphereFixtureStep>();
        for (int i = 0; i < 3; i++)
        {
            byte[] before = first.Save(); var stats = first.LastStatistics; var timings = first.LastTimings;
            string? failure = null, otherFailure = null, loadFailure = null;
            try { first.Step(); } catch (RigidBodyException error) { failure = error.Message; }
            try { second.Step(); } catch (RigidBodyException error) { otherFailure = error.Message; }
            try { loaded.Step(); } catch (RigidBodyException error) { loadFailure = error.Message; }
            byte[] save = first.Save(); bool accepted = failure is null;
            bool atomic = accepted || save.AsSpan().SequenceEqual(before) && first.LastStatistics == stats && first.LastTimings == timings;
            bool worker = failure == otherFailure && save.AsSpan().SequenceEqual(second.Save());
            bool load = failure == loadFailure && save.AsSpan().SequenceEqual(loaded.Save());
            var oracle = Oracle(first); bool geometry = accepted && oracle.Pair <= .2501 && oracle.Bowl <= .2501;
            long currentNormal = SphereNormalSum(save, solver);
            bool reduced = oldNormal > 0 && currentNormal < oldNormal;
            // v8 can retain a speculative floor row with zero support while
            // the sphere is physically airborne inside the preparation skin.
            bool airborne = BitConverter.ToInt32(save, 36) == 0 || solver is RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive
                && currentNormal == 0 && (first.Grains[0].Position.YRaw >> 16) - (first.RadiusRaw >> 16) + 4 * s > s / 160;
            bool? supported = airborne ? null : currentNormal > 0;
            steps.Add(new(first.Tick, accepted, failure, worker, load, atomic, geometry,
                SphereFeatureState(save, solver, -1, 2, false), oracle.Pair, oracle.Bowl,
                first.LastStatistics.Contacts, 0, null, SphereCoulombCircle(save, solver), reduced,
                airborne ? "airborne" : "contact", supported));
            if (!accepted) break;
            // Each accepted state is also a genuine warm checkpoint for the next suffix Tick.
            loaded = RiceGrainWorld.Load(save);
        }
        // Gravity returns this finite jump to the floor. Normal support may legitimately exceed
        // the pre-jump value once contact resumes; only airborne warm state must stay reduced.
        int firstAirborne = steps.FindIndex(t => t.ContactPhase == "airborne");
        bool recontact = firstAirborne >= 0 && steps.Skip(firstAirborne + 1).Any(t => t.RecontactSupported == true);
        bool passed = steps.Count == 3 && recontact && steps.All(t => t.Accepted && t.WorkerExact && t.LoadExact && t.Atomic
            && t.GeometryValid && t.SingleFeatureValid && t.CoulombCircleValid
            && (t.ContactPhase == "airborne" ? t.NormalReduced == true : t.RecontactSupported == true));
        return new("sphere-floor-release-warm-clamp", passed, steps.ToArray());
    }

    private static RiceSphereFixtureResult RunSphereAtomicSpeedFixture(byte[] warm, RiceSolverMode solver)
    {
        byte[] input = (byte[])warm.Clone(); BitConverter.GetBytes(399 * FixtureUnit).CopyTo(input, 48 + 48);
        var first = RiceGrainWorld.Load(input); var second = RiceGrainWorld.Load(input);
        byte[] before = first.Save(); var stats = first.LastStatistics; var timings = first.LastTimings; long tick = first.Tick;
        string? failure = null, otherFailure = null;
        try { first.Step(true); } catch (RigidBodyException error) { failure = error.Message; }
        try { second.Step(true); } catch (RigidBodyException error) { otherFailure = error.Message; }
        byte[] save = first.Save(); bool worker = failure == otherFailure && save.AsSpan().SequenceEqual(second.Save());
        bool atomic = failure is not null && save.AsSpan().SequenceEqual(before) && first.Tick == tick
            && first.LastStatistics == stats && first.LastTimings == timings;
        bool load = RiceGrainWorld.Load(save).Save().AsSpan().SequenceEqual(save); var oracle = Oracle(first);
        var step = new RiceSphereFixtureStep(first.Tick, failure is null, failure, worker, load, atomic,
            oracle.Pair <= .2501 && oracle.Bowl <= .2501, SphereFeatureState(save, solver, -1, 2, true),
            oracle.Pair, oracle.Bowl, first.LastStatistics.Contacts, 0, null, SphereCoulombCircle(save, solver));
        return new("sphere-warm-speed-atomic", failure == "RICE_SWEEP_SPEED" && worker && load && atomic
            && step.GeometryValid && step.SingleFeatureValid && step.CoulombCircleValid, [step]);
    }

    private static RiceSphereFixtureResult RunSphereLatePositionFixture(byte[] warm, RiceSolverMode solver)
    {
        const long s = FixtureUnit;
        byte[] input = (byte[])warm.Clone();
        BitConverter.GetBytes(64 * s - 128).CopyTo(input, 48);
        BitConverter.GetBytes(20 * s).CopyTo(input, 48 + 48);
        int contactStart = 48 + BitConverter.ToInt32(input, 8) * 96;
        int contacts = BitConverter.ToInt32(input, 36);
        bool actualWarm = contacts > 0 && SphereNormalSum(input, solver) > 0;
        bool tangent = false;
        for (int i = 0; i < contacts; i++)
            tangent |= BitConverter.ToInt64(input, contactStart + i * 172 + 156) != 0
                || BitConverter.ToInt64(input, contactStart + i * 172 + 164) != 0;
        actualWarm &= tangent;
        var first = RiceGrainWorld.Load(input); var second = RiceGrainWorld.Load(input);
        byte[] before = first.Save(); var statistics = first.LastStatistics; var timings = first.LastTimings; long tick = first.Tick;
        var steps = new List<RiceSphereFixtureStep>();
        // Both attempts use the same World: the second sees the scratch cache filled by the rejected first attempt.
        for (int i = 0; i < 2; i++)
        {
            string? failure = null, otherFailure = null;
            try { first.Step(true); } catch (RigidBodyException error) { failure = error.Message; }
            try { second.Step(true); } catch (RigidBodyException error) { otherFailure = error.Message; }
            byte[] save = first.Save();
            bool worker = failure == otherFailure && save.AsSpan().SequenceEqual(second.Save());
            bool atomic = failure is not null && save.AsSpan().SequenceEqual(before) && first.Tick == tick
                && first.LastStatistics == statistics && first.LastTimings == timings;
            bool load = RiceGrainWorld.Load(save).Save().AsSpan().SequenceEqual(save); var oracle = Oracle(first);
            steps.Add(new(first.Tick, failure is null, failure, worker, load, atomic,
                oracle.Pair <= .2501 && oracle.Bowl <= .2501, SphereFeatureState(save, solver, -1, 2, true),
                oracle.Pair, oracle.Bowl, first.LastStatistics.Contacts, 0, null, SphereCoulombCircle(save, solver)));
            if (!atomic) break;
        }
        bool passed = actualWarm && steps.Count == 2 && steps.All(t => !t.Accepted && t.Failure == "RICE_POSITION"
            && t.WorkerExact && t.LoadExact && t.Atomic && t.GeometryValid && t.SingleFeatureValid && t.CoulombCircleValid);
        return new("sphere-warm-position-late-atomic-retry", passed, steps.ToArray());
    }

    private static bool SphereFeatureState(byte[] bytes, RiceSolverMode solver, int expectedB, int feature, bool requireFeature)
    {
        int count = BitConverter.ToInt32(bytes, 8), contacts = BitConverter.ToInt32(bytes, 36);
        int offset = 48 + count * 96, stride = solver == RiceSolverMode.LocalContacts ? 180 : 172, matching = 0;
        for (int i = 0; i < contacts; i++)
        {
            int at = offset + i * stride, b = BitConverter.ToInt32(bytes, at + 4), f = BitConverter.ToInt32(bytes, at + 8);
            if (b >= 0 ? f != 0 : f is not (0 or 2)) return false;
            if (BitConverter.ToInt64(bytes, at + 12) != 0 || BitConverter.ToInt64(bytes, at + 20) != 0) return false;
            if (b == expectedB && f == feature) matching++;
        }
        return matching <= 1 && (!requireFeature || matching == 1);
    }

    private static bool SphereSnapshotChecks(RiceSolverMode solver)
    {
        const long s = FixtureUnit;
        var original = new RiceGrainWorld(2, solver, RiceCollisionShape.Sphere, 64); byte[] cold = original.Save();
        var copy = original.Grains; copy[0] = default;
        var restored = RiceGrainWorld.Load(cold);
        if (!original.Save().AsSpan().SequenceEqual(cold) || restored.CollisionShape != RiceCollisionShape.Sphere
            || restored.SolverMode != solver || !restored.Save().AsSpan().SequenceEqual(cold)) return false;
        static byte[] Mutate(byte[] bytes, int offset, long value, bool integer = false)
        {
            byte[] copy = (byte[])bytes.Clone();
            (integer ? BitConverter.GetBytes(checked((int)value)) : BitConverter.GetBytes(value)).CopyTo(copy, offset); return copy;
        }
        static byte[] WithSphereHeader(byte[] bytes, char version)
        { byte[] copy = (byte[])bytes.Clone(); copy[7] = (byte)version; return copy; }
        bool Refused(byte[] bytes, RiceSolverMode mode, RiceCollisionShape shape)
        { try { RiceGrainWorld.Load(bytes, mode, shape); return false; } catch (RigidBodyException) { return true; } }
        byte[] badAxis = (byte[])cold.Clone(); Array.Clear(badAxis, 48 + 24, 24);
        foreach (byte[] malformed in new[] { Mutate(cold, 32, 0, true), Mutate(cold, 32, 99, true), Mutate(cold, 28, 0, true), badAxis, [..cold, 0] })
            if (!Refused(malformed, RiceSolverMode.PersistentContacts, RiceCollisionShape.Capsule)) return false;
        char version = solver switch { RiceSolverMode.SphereContacts => '7', RiceSolverMode.SphereCcd => '8', RiceSolverMode.SphereAdaptive => '9', _ => '6' };
        if (cold[7] != (byte)version) return false;
        foreach (char otherVersion in new[] { '6', '7', '8', '9' })
            if (otherVersion != version && !Refused(WithSphereHeader(cold, otherVersion), RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere)) return false;
        var wrongMode = solver is RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive ? RiceSolverMode.PersistentContacts : RiceSolverMode.SphereContacts;
        if (!Refused(Mutate(cold, 28, (int)wrongMode, true), RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere)) return false;
        foreach (var sphereOnly in new[] { RiceSolverMode.SphereContacts, RiceSolverMode.SphereCcd, RiceSolverMode.SphereAdaptive })
        {
            try { _ = new RiceGrainWorld(2, sphereOnly, RiceCollisionShape.Capsule, 64); return false; } catch (RigidBodyException) { }
            if (!Refused(cold, sphereOnly, RiceCollisionShape.Capsule)) return false;
        }
        // Invalid source spin must not become valid merely because the target capsule has larger transverse inertia.
        if (!Refused(Mutate(cold, 48 + 72, 6 * s), RiceSolverMode.PersistentContacts, RiceCollisionShape.Capsule)) return false;
        foreach (var unsupported in new[] { RiceSolverMode.Legacy, RiceSolverMode.CachedContacts })
        {
            try { RiceGrainWorld.Load(cold, unsupported); return false; } catch (RigidBodyException) { }
            try { _ = new RiceGrainWorld(2, unsupported, RiceCollisionShape.Sphere, 64); return false; } catch (RigidBodyException) { }
        }
        long radius = original.RadiusRaw >> 16;
        var z = new FixtureVector(0, 0, s);
        byte[] input = ColdSphereSnapshot(solver, [new(new(0, s, 0), z), new(new(2 * radius - s / 100, s, 0), z)]);
        restored = RiceGrainWorld.Load(input); restored.Step(); byte[] warm = restored.Save();
        int contacts = BitConverter.ToInt32(warm, 36), contactData = 48 + restored.Count * 96;
        if (contacts < 1 || !SphereFeatureState(warm, solver, 1, 0, true)) return false;
        foreach (var mode in new[] { RiceSolverMode.PersistentContacts, RiceSolverMode.LocalContacts, RiceSolverMode.SphereContacts, RiceSolverMode.SphereCcd, RiceSolverMode.SphereAdaptive })
        {
            var converted = RiceGrainWorld.Load(warm, mode); byte[] bytes = converted.Save();
            if (converted.CollisionShape != RiceCollisionShape.Sphere || converted.Tick != restored.Tick
                || !bytes.AsSpan(48, restored.Count * 96).SequenceEqual(warm.AsSpan(48, restored.Count * 96))) return false;
            if (mode == solver ? !bytes.AsSpan().SequenceEqual(warm) : BitConverter.ToInt32(bytes, 36) != 0 || BitConverter.ToInt64(bytes, 40) != 0) return false;
        }
        foreach (var mode in new[] { RiceSolverMode.Legacy, RiceSolverMode.CachedContacts, RiceSolverMode.PersistentContacts, RiceSolverMode.LocalContacts })
        {
            byte[] capsule = RiceGrainWorld.Load(warm, mode, RiceCollisionShape.Capsule).Save(); int data = SnapshotDataOffset(capsule);
            if (!capsule.AsSpan(data, restored.Count * 96).SequenceEqual(warm.AsSpan(48, restored.Count * 96))) return false;
            foreach (var sphereOnly in new[] { RiceSolverMode.SphereContacts, RiceSolverMode.SphereCcd, RiceSolverMode.SphereAdaptive })
            { try { RiceGrainWorld.Load(capsule, sphereOnly); return false; } catch (RigidBodyException) { } }
            byte[] sphere = RiceGrainWorld.Load(capsule, solver, RiceCollisionShape.Sphere).Save();
            if (BitConverter.ToInt32(sphere, 36) != 0 || BitConverter.ToInt64(sphere, 40) != 0) return false;
        }
        var malformedWarm = new List<byte[]>
        {
            Mutate(warm, contactData + 8, 1, true), Mutate(warm, contactData + 12, 1), Mutate(warm, contactData + 20, 1),
            Mutate(warm, contactData + 148, -1), Mutate(warm, 36, -1, true), warm[..^1]
        };
        if (solver == RiceSolverMode.LocalContacts) malformedWarm.Add(Mutate(warm, contactData + 172, 17));
        foreach (byte[] malformed in malformedWarm)
            if (!Refused(malformed, solver, RiceCollisionShape.Sphere) || !Refused(malformed, RiceSolverMode.PersistentContacts, RiceCollisionShape.Capsule)) return false;
        var suffixA = RiceGrainWorld.Load(warm); var suffixB = RiceGrainWorld.Load(warm);
        for (int i = 0; i < 4; i++)
        { suffixA.Step(); suffixB.Step(); if (!suffixA.Save().AsSpan().SequenceEqual(suffixB.Save())) return false; }
        return true;
    }
}
