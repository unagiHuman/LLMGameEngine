using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceRefinedFixtureReport(bool Passed, int ApiCases, int CompatibleCodecCases,
    int RefinedCodecCases, int RejectedCases, int ReplayTicks, int RefusalCases, string[] Failures);
[JsonSerializable(typeof(RiceRefinedFixtureReport))]
internal partial class RiceRefinedJson : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunRefinedFixtures(string output)
    {
        const long unit = 65536;
        const BindingFlags access = BindingFlags.Instance | BindingFlags.NonPublic;
        var failures = new List<string>();
        int apiCases = 0, compatibleCodecs = 0, refinedCodecs = 0, rejected = 0, replayTicks = 0, refusals = 0;
        void Check(bool value, string name) { if (!value && failures.Count < 40) failures.Add(name); }
        static string Header(byte[] bytes)
        { using var reader = new BinaryReader(new MemoryStream(bytes)); return reader.ReadString(); }
        static byte[] Int32(byte[] source, int offset, int value)
        { var bytes = (byte[])source.Clone(); BitConverter.GetBytes(value).CopyTo(bytes, offset); return bytes; }
        static byte[] Int64(byte[] source, int offset, long value)
        { var bytes = (byte[])source.Clone(); BitConverter.GetBytes(value).CopyTo(bytes, offset); return bytes; }
        void Reject(Action operation, string name, string? expectedCode = null)
        {
            string? code = null; try { operation(); } catch (RigidBodyException error) { code = error.Code; }
            Check(code is not null && (expectedCode is null || code == expectedCode), name + ":" + code); rejected++;
        }
        RiceGrainWorld Refined(int count = 8) => new(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere,
            50, RiceBowlMotionProfile.TickAligned50, RiceAdaptiveSolverProfile.Refined);

        var refined = Refined();
        Check(refined.AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined
            && refined.SimulationContract == RiceGrainWorld.Refined50ContractId && refined.FixedTicksPerSecond == 50
            && refined.BowlMotionProfile == RiceBowlMotionProfile.TickAligned50, "refined-api-contract"); apiCases++;
        foreach (var old in new RiceGrainWorld[] { new(1), new(1, RiceSolverMode.CachedContacts),
            new(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere),
            new(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50),
            new(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.Continuous),
            new(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.TickAligned50) })
        { Check(old.AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Compatible, "old-constructor-compatible"); apiCases++; }
        Reject(() => _ = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50,
            RiceBowlMotionProfile.TickAligned50, (RiceAdaptiveSolverProfile)(-1)), "negative-profile", "RICE_ADAPTIVE_PROFILE");
        Reject(() => _ = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50,
            RiceBowlMotionProfile.TickAligned50, (RiceAdaptiveSolverProfile)2), "unknown-profile", "RICE_ADAPTIVE_PROFILE");
        foreach (var input in new[] {
            (RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64, RiceBowlMotionProfile.Continuous),
            (RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.Continuous),
            (RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 64, RiceBowlMotionProfile.Continuous),
            (RiceSolverMode.Legacy, RiceCollisionShape.Capsule, 64, RiceBowlMotionProfile.Continuous) })
            Reject(() => _ = new RiceGrainWorld(1, input.Item1, input.Item2, input.Item3, input.Item4,
                RiceAdaptiveSolverProfile.Refined), "unsupported-refined-contract", "RICE_ADAPTIVE_PROFILE_CONTRACT");

        // Old constructors and their explicit Compatible equivalents retain each old wire format.
        foreach (var input in new[] {
            ("RICEW02", RiceSolverMode.Legacy, RiceCollisionShape.Capsule, 64, RiceBowlMotionProfile.Continuous),
            ("RICEW03", RiceSolverMode.CachedContacts, RiceCollisionShape.Capsule, 64, RiceBowlMotionProfile.Continuous),
            ("RICEW04", RiceSolverMode.PersistentContacts, RiceCollisionShape.Capsule, 64, RiceBowlMotionProfile.Continuous),
            ("RICEW05", RiceSolverMode.LocalContacts, RiceCollisionShape.Capsule, 64, RiceBowlMotionProfile.Continuous),
            ("RICEW06", RiceSolverMode.PersistentContacts, RiceCollisionShape.Sphere, 64, RiceBowlMotionProfile.Continuous),
            ("RICEW07", RiceSolverMode.SphereContacts, RiceCollisionShape.Sphere, 64, RiceBowlMotionProfile.Continuous),
            ("RICEW08", RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 64, RiceBowlMotionProfile.Continuous),
            ("RICEW09", RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64, RiceBowlMotionProfile.Continuous),
            ("RICEW10", RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.Continuous),
            ("RICEW11", RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.TickAligned50) })
        {
            var old = new RiceGrainWorld(2, input.Item2, input.Item3, input.Item4, input.Item5);
            var explicitCompatible = new RiceGrainWorld(2, input.Item2, input.Item3, input.Item4, input.Item5,
                RiceAdaptiveSolverProfile.Compatible);
            for (int tick = 0; tick < 5; tick++)
            {
                byte[] bytes = old.Save(); var loaded = RiceGrainWorld.Load(bytes);
                Check(Header(bytes) == input.Item1 && loaded.AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Compatible
                    && loaded.Save().AsSpan().SequenceEqual(bytes) && explicitCompatible.Save().AsSpan().SequenceEqual(bytes)
                    && loaded.SimulationContract == old.SimulationContract && loaded.Bowl == old.Bowl,
                    input.Item1 + "-compatible-roundtrip-" + tick); compatibleCodecs++;
                old.Step(); explicitCompatible.Step();
            }
        }

        byte[] initial = refined.Save();
        Check(Header(initial) == "RICEW12" && SnapshotDataOffset(initial) == 60 && initial.Length == 60 + 96 * refined.Count
            && BitConverter.ToInt32(initial, 28) == 50 && BitConverter.ToInt32(initial, 32) == 1
            && BitConverter.ToInt32(initial, 36) == 1 && BitConverter.ToInt32(initial, 40) == (int)RiceSolverMode.SphereAdaptive
            && BitConverter.ToInt32(initial, 44) == (int)RiceCollisionShape.Sphere && BitConverter.ToInt32(initial, 48) == 0
            && BitConverter.ToInt64(initial, 52) == 0, "w12-canonical-prefix"); refinedCodecs++;
        var initialLoaded = RiceGrainWorld.Load(initial);
        Check(initialLoaded.AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined && initialLoaded.Bowl == refined.Bowl
            && initialLoaded.SimulationContract == refined.SimulationContract && initialLoaded.Save().AsSpan().SequenceEqual(initial),
            "w12-cold-roundtrip"); refinedCodecs++;
        foreach ((int offset, int value, string name, string code) in new[] {
            (28, 64, "rate", "RICE_SNAPSHOT_FIXED_RATE"), (32, 0, "continuous", "RICE_SNAPSHOT_BOWL_PROFILE"),
            (32, 2, "unknown-motion", "RICE_SNAPSHOT_BOWL_PROFILE"), (36, 0, "compatible", "RICE_SNAPSHOT_ADAPTIVE_PROFILE"),
            (36, -1, "negative-profile", "RICE_SNAPSHOT_ADAPTIVE_PROFILE"), (36, 2, "unknown-profile", "RICE_SNAPSHOT_ADAPTIVE_PROFILE"),
            (40, (int)RiceSolverMode.SphereCcd, "solver", "RICE_SNAPSHOT_SOLVER"),
            (44, (int)RiceCollisionShape.Capsule, "shape", "RICE_SNAPSHOT_SHAPE"), (8, 0, "count", "RICE_COUNT"),
            (48, -1, "negative-warm-count", "RICE_SNAPSHOT_CONTACT_COUNT") })
            Reject(() => _ = RiceGrainWorld.Load(Int32(initial, offset, value)), "w12-reject-" + name, code);
        Reject(() => _ = RiceGrainWorld.Load(Int64(initial, 52, 1)), "w12-cold-with-step", "RICE_SNAPSHOT_CONTACT_STEP");
        Reject(() => _ = RiceGrainWorld.Load(Int64(initial, 12, -1)), "w12-negative-clock", "RICE_SNAPSHOT_CLOCK");
        Reject(() => _ = RiceGrainWorld.Load(initial[..^1]), "w12-truncated", "RICE_SNAPSHOT_LENGTH");
        Reject(() => _ = RiceGrainWorld.Load([.. initial, 0]), "w12-trailing", "RICE_SNAPSHOT_LENGTH");
        Reject(() => _ = RiceGrainWorld.Load(initial, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Capsule), "w12-no-implicit-shape-conversion");
        Reject(() => _ = RiceGrainWorld.Load(initial, RiceSolverMode.SphereCcd), "w12-no-implicit-solver-conversion");

        // Synthetic valid warm state isolates the unchanged contact layout from solver convergence.
        byte[] warm = new byte[initial.Length + 172]; initial.CopyTo(warm, 0);
        BitConverter.GetBytes(1).CopyTo(warm, 48); BitConverter.GetBytes(1311L).CopyTo(warm, 52);
        int contact = initial.Length;
        BitConverter.GetBytes(-1).CopyTo(warm, contact + 4); // A=0, bowl, feature=0.
        BitConverter.GetBytes(unit).CopyTo(warm, contact + 36); // Normal=(0,1,0).
        BitConverter.GetBytes(unit).CopyTo(warm, contact + 68); // AxisA=(0,0,1).
        BitConverter.GetBytes(unit).CopyTo(warm, contact + 92); // AxisB=(0,0,1).
        BitConverter.GetBytes(unit).CopyTo(warm, contact + 148);
        var warmLoaded = RiceGrainWorld.Load(warm);
        Check(warmLoaded.AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined && warmLoaded.Save().AsSpan().SequenceEqual(warm),
            "w12-warm-roundtrip-172-byte-contact"); refinedCodecs++;
        foreach (long step in new long[] { 20, 21, 40, 41, 81, 82, 163, 164, 327, 328, 655, 656, 1310, 1311 })
        {
            byte[] valid = Int64(warm, 52, step);
            Check(RiceGrainWorld.Load(valid).Save().AsSpan().SequenceEqual(valid), "w12-preserved-warm-dt-" + step); refinedCodecs++;
        }
        Reject(() => _ = RiceGrainWorld.Load(Int64(warm, 52, 3)), "w12-invalid-warm-dt", "RICE_SNAPSHOT_CONTACT_STEP");
        Reject(() => _ = RiceGrainWorld.Load(Int64(warm, contact + 148, -1)), "w12-invalid-warm-impulse", "RICE_SNAPSHOT_CONTACT_IMPULSE");
        Reject(() => _ = RiceGrainWorld.Load(Int32(warm, contact + 4, refined.Count)), "w12-invalid-warm-key", "RICE_SNAPSHOT_CONTACT_KEY");
        Reject(() => _ = RiceGrainWorld.Load(warm[..^1]), "w12-warm-truncated", "RICE_SNAPSHOT_LENGTH");

        for (int tick = 0; tick < 12; tick++) refined.Step();
        var fork = RiceGrainWorld.Load(refined.Save());
        for (int tick = 0; tick < 28; tick++)
        {
            refined.Step(tick == 0); fork.Step(tick == 0); replayTicks++;
            byte[] bytes = refined.Save(); var loaded = RiceGrainWorld.Load(bytes);
            Check(bytes.AsSpan().SequenceEqual(fork.Save()) && refined.LastStatistics == fork.LastStatistics
                && refined.LastAdaptiveWork == fork.LastAdaptiveWork && refined.LastAdaptiveCoverageWork == fork.LastAdaptiveCoverageWork
                && refined.LastAdaptiveGeometryWork == fork.LastAdaptiveGeometryWork && refined.Bowl == fork.Bowl
                && loaded.AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined && loaded.Bowl == refined.Bowl
                && loaded.Save().AsSpan().SequenceEqual(bytes), "w12-replay-load-" + tick); refinedCodecs++;
        }
        var reset = new RiceGrainWorld(refined.Count, refined.SolverMode, refined.CollisionShape, refined.FixedTicksPerSecond,
            refined.BowlMotionProfile, refined.AdaptiveSolverProfile);
        Check(reset.Tick == 0 && reset.AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined
            && reset.Save().AsSpan().SequenceEqual(initial), "reset-constructor-preserves-profile"); apiCases++;

        var refusal = Refined(1); var type = typeof(RiceGrainWorld);
        ((GrainVector[])type.GetField("position", access)!.GetValue(refusal)!)[0] = new(63 * unit, 20 * unit, 0);
        ((GrainVector[])type.GetField("velocity", access)!.GetValue(refusal)!)[0] = new(20 * unit, 0, 0);
        refusal.Step(); refusal.Step();
        byte[] before = refusal.Save(); var grains = refusal.Grains; var bowl = refusal.Bowl;
        var lastProperties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.Name.StartsWith("Last", StringComparison.Ordinal)).ToArray();
        object?[] beforeLast = lastProperties.Select(p => p.GetValue(refusal)).ToArray();
        string? refusalCode = null; try { refusal.Step(true); } catch (RigidBodyException error) { refusalCode = error.Code; }
        var candidate = (GrainVector[])type.GetField("candidatePosition", access)!.GetValue(refusal)!;
        Check(refusalCode == "RICE_POSITION" && candidate[0].XRaw > 64 * unit && refusal.Save().AsSpan().SequenceEqual(before)
            && refusal.AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined && refusal.Grains.AsSpan().SequenceEqual(grains)
            && refusal.Bowl == bowl && lastProperties.Select((p, i) => Equals(p.GetValue(refusal), beforeLast[i])).All(v => v),
            "w12-late-refusal-retains-authority-" + refusalCode); refusals++;

        var report = new RiceRefinedFixtureReport(failures.Count == 0, apiCases, compatibleCodecs, refinedCodecs,
            rejected, replayTicks, refusals, failures.ToArray());
        File.WriteAllText(Path.Combine(output, "refined-fixtures.json"), JsonSerializer.Serialize(report, RiceRefinedJson.Default.RiceRefinedFixtureReport));
        Console.WriteLine($"refined {report.Passed} api={apiCases} oldCodecs={compatibleCodecs} codecs={refinedCodecs} rejected={rejected} replay={replayTicks}");
        return report.Passed ? 0 : 1;
    }
}
