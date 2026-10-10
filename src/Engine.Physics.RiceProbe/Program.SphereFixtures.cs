using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Jobs;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceSphereFixtureStep(long Tick, bool Accepted, string? Failure, bool WorkerExact,
    bool LoadExact, bool Atomic, bool GeometryValid, bool SingleFeatureValid, double PairMillimetres,
    double BowlMillimetres, int Contacts, int JobBatches);
internal sealed record RiceSphereFixtureResult(string Name, bool Passed, RiceSphereFixtureStep[] Steps);
internal sealed record RiceSphereFixtureReport(string Contract, string Solver, string Shape, long RadiusRaw,
    long HalfSegmentRaw, int[] Workers, bool FormatAndConversionChecks, bool Passed, RiceSphereFixtureResult[] Fixtures);
[JsonSerializable(typeof(RiceSphereFixtureReport))]
internal partial class SphereFixtureJson : JsonSerializerContext { }

internal static partial class Program
{
    // One common center layout avoids attributing different initial packing densities to shape arithmetic.
    // Capsule length is 5 mm; sphere diameter is about 2.962 mm. These .31/.31/.55 cm spacings fit both.
    private static RiceGrainWorld MatchedPacking(int count, RiceSolverMode solver, RiceCollisionShape shape)
    {
        byte[] bytes = new RiceGrainWorld(count, solver, shape).Save(); int data = SnapshotDataOffset(bytes), placed = 0;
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
        byte[] bytes = new RiceGrainWorld(bodies.Length, solver, RiceCollisionShape.Sphere).Save();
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
        var prototype = new RiceGrainWorld(2, solver, RiceCollisionShape.Sphere);
        long radius = prototype.RadiusRaw >> 16;
        var z = new FixtureVector(0, 0, s);
        FixtureBody Body(long x, long y, long zz = 0, FixtureVector? direction = null)
            => new(new(x, y, zz), direction ?? z);
        (string Name, FixtureBody[] Bodies, int ExpectedB, int Feature)[] inputs =
        [
            // Keep the normal-only pair clear of the bowl throughout this four-Tick free fall.
            ("sphere-pair-single-point", [Body(0, 4 * s), Body(2 * radius - s / 100, 4 * s, direction: new(s, 0, 0))], 1, 0),
            ("sphere-bowl-single-point", [Body(0, radius - s / 100)], -1, 0),
            ("sphere-floor-single-point", [Body(12 * s, -4 * s + radius - s / 100)], -1, 2)
        ];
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
                if (input.ExpectedB >= 0 && accepted)
                {
                    // A normal force through sphere centers must not create spin, even with different visual axes.
                    geometry &= first.Grains.All(g => g.AngularVelocity.XRaw == 0 && g.AngularVelocity.YRaw == 0 && g.AngularVelocity.ZRaw == 0);
                }
                steps.Add(new(first.Tick, accepted, failure, worker, load, atomic, geometry, features,
                    oracle.Pair, oracle.Bowl, first.LastStatistics.Contacts, first.LastStatistics.JobBatches));
                if (!accepted || otherFailure is not null) break;
            }
            results.Add(new(input.Name, steps.Count == 4 && steps.All(t => t.Accepted && t.WorkerExact && t.LoadExact
                && t.Atomic && t.GeometryValid && t.SingleFeatureValid), steps.ToArray()));
        }
        bool format = SphereSnapshotChecks(solver);
        var report = new RiceSphereFixtureReport("physics-rice-sphere-fixtures-v1", solver.ToString(), "Sphere",
            prototype.RadiusRaw, prototype.HalfSegmentRaw, solver == RiceSolverMode.LocalContacts ? [1, 4] : [1],
            format, format && results.All(t => t.Passed), results.ToArray());
        string json = JsonSerializer.Serialize(report, SphereFixtureJson.Default.RiceSphereFixtureReport);
        File.WriteAllText(Path.Combine(output, "sphere-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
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
        var original = new RiceGrainWorld(2, solver, RiceCollisionShape.Sphere); byte[] cold = original.Save();
        var copy = original.Grains; copy[0] = default;
        var restored = RiceGrainWorld.Load(cold);
        if (!original.Save().AsSpan().SequenceEqual(cold) || restored.CollisionShape != RiceCollisionShape.Sphere
            || restored.SolverMode != solver || !restored.Save().AsSpan().SequenceEqual(cold)) return false;
        static byte[] Mutate(byte[] bytes, int offset, long value, bool integer = false)
        {
            byte[] copy = (byte[])bytes.Clone();
            (integer ? BitConverter.GetBytes(checked((int)value)) : BitConverter.GetBytes(value)).CopyTo(copy, offset); return copy;
        }
        bool Refused(byte[] bytes, RiceSolverMode mode, RiceCollisionShape shape)
        { try { RiceGrainWorld.Load(bytes, mode, shape); return false; } catch (RigidBodyException) { return true; } }
        byte[] badAxis = (byte[])cold.Clone(); Array.Clear(badAxis, 48 + 24, 24);
        foreach (byte[] malformed in new[] { Mutate(cold, 32, 0, true), Mutate(cold, 32, 99, true), Mutate(cold, 28, 0, true), badAxis, [..cold, 0] })
            if (!Refused(malformed, RiceSolverMode.PersistentContacts, RiceCollisionShape.Capsule)) return false;
        // Invalid source spin must not become valid merely because the target capsule has larger transverse inertia.
        if (!Refused(Mutate(cold, 48 + 72, 6 * s), RiceSolverMode.PersistentContacts, RiceCollisionShape.Capsule)) return false;
        foreach (var unsupported in new[] { RiceSolverMode.Legacy, RiceSolverMode.CachedContacts })
        {
            try { RiceGrainWorld.Load(cold, unsupported); return false; } catch (RigidBodyException) { }
            try { _ = new RiceGrainWorld(2, unsupported, RiceCollisionShape.Sphere); return false; } catch (RigidBodyException) { }
        }
        long radius = original.RadiusRaw >> 16;
        var z = new FixtureVector(0, 0, s);
        byte[] input = ColdSphereSnapshot(solver, [new(new(0, s, 0), z), new(new(2 * radius - s / 100, s, 0), z)]);
        restored = RiceGrainWorld.Load(input); restored.Step(); byte[] warm = restored.Save();
        int contacts = BitConverter.ToInt32(warm, 36), contactData = 48 + restored.Count * 96;
        if (contacts < 1 || !SphereFeatureState(warm, solver, 1, 0, true)) return false;
        foreach (var mode in new[] { RiceSolverMode.PersistentContacts, RiceSolverMode.LocalContacts })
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
