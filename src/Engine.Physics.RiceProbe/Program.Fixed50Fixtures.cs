using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceFixed50FixtureReport(bool Passed, int ClockCases, int PoseCases, int CodecCases,
    int ReplayTicks, int RefusalCases, string[] Failures);
[JsonSerializable(typeof(RiceFixed50FixtureReport))]
internal partial class RiceFixed50Json : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunFixed50Fixtures(string output)
    {
        const long unit = 65536;
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        var failures = new List<string>(); int clockCases = 0, poseCases = 0, codecCases = 0, replayTicks = 0, refusalCases = 0;
        var world = new RiceGrainWorld(8, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.Continuous);
        var type = typeof(RiceGrainWorld);
        var stepMethod = type.GetMethod("FixedSegmentStep", instance)!;
        var poseMethod = type.GetMethod("FixedPoseAt", instance)!;
        var remainingMethod = type.GetMethod("Fixed50RemainingWidth", instance)!;
        var tickProperty = type.GetProperty(nameof(RiceGrainWorld.Tick))!;
        void Check(bool condition, string label) { if (!condition && failures.Count < 40) failures.Add(label); }
        static long RoundRatio(BigInteger numerator, BigInteger denominator)
        {
            bool negative = numerator.Sign < 0; numerator = BigInteger.Abs(numerator);
            BigInteger q = BigInteger.DivRem(numerator, denominator, out var r);
            if (r * 2 > denominator || r * 2 == denominator && !q.IsEven) q++;
            return (long)(negative ? -q : q);
        }
        long Dt(long clock, int width) => ((GrainScalar)stepMethod.Invoke(world, [clock, width])!).Raw;
        GrainBowlPose Pose(long clock, long start) => (GrainBowlPose)poseMethod.Invoke(world, [clock, start])!;
        Check(world.FixedTicksPerSecond == 50 && world.FixedDeltaSeconds == 0.02
            && world.SimulationContract == RiceGrainWorld.Fixed50ContractId, "public-rate-contract");
        long second = 0;
        for (int tick = 0; tick < 100; tick++)
        {
            long at = tick * unit;
            long expected = RoundRatio(at + unit, 50) - RoundRatio(at, 50);
            Check(Dt(at, (int)unit) == expected, "tick-boundary-" + tick); clockCases++;
            if (tick < 50) second += Dt(at, (int)unit);
            for (int width = 1024; width <= unit; width *= 2)
            {
                long sum = 0;
                for (int clock = 0; clock < unit; clock += width)
                {
                    long actual = Dt(at + clock, width);
                    Check(actual == RoundRatio(at + clock + width, 50) - RoundRatio(at + clock, 50),
                        $"segment-{tick}-{clock}-{width}");
                    sum += actual; clockCases++;
                }
                Check(sum == expected, $"telescoping-{tick}-{width}"); clockCases++;
            }
        }
        Check(second == unit, "fifty-ticks-one-second"); clockCases++;
        foreach (long at in new[] { 25L, 75, 125, 175, (long.MaxValue / unit - 64) * unit })
        {
            Check(Dt(at, 2048) == RoundRatio((BigInteger)at + 2048, 50) - RoundRatio(at, 50), "large-or-tie-" + at);
            clockCases++;
        }

        long[] x = [0, -unit / 2, -unit, unit / 2, unit, unit / 2, 0, 0, 0];
        long[] y = [0, unit / 2, 2 * unit, 3 * unit / 2, unit, unit / 2, 0, 0, 0];
        long[] tilt = [0, -unit / 20, -unit / 10, -unit / 20, unit / 20, unit / 20, 0, 0, 0];
        GrainBowlPose ReferencePose(long clock, long start)
        {
            long elapsed = clock - start * unit, keyWidth = 25 * unit / 8;
            if (start < 0 || elapsed < 0 || elapsed >= 25 * unit) return new(default, unit, 0, default, default);
            int key = (int)(elapsed / keyWidth);
            long fraction = (long)((BigInteger)(elapsed % keyWidth) * unit / keyWidth);
            long Interpolate(long a, long b) => a + RoundRatio((BigInteger)(b - a) * fraction, unit);
            long u = Interpolate(tilt[key], tilt[key + 1]);
            long square = RoundRatio((BigInteger)u * u, unit), denominator = unit + square;
            return new(new(Interpolate(x[key], x[key + 1]), Interpolate(y[key], y[key + 1]), 0),
                RoundRatio((BigInteger)(unit - square) * unit, denominator),
                RoundRatio((BigInteger)2 * u * unit, denominator),
                new((x[key + 1] - x[key]) * 16, (y[key + 1] - y[key]) * 16, 0),
                new(0, 0, RoundRatio((BigInteger)32 * (tilt[key + 1] - tilt[key]) * unit, denominator)));
        }
        const long tossStartTick = 100;
        long tossStartClock = tossStartTick * unit;
        for (long elapsed = -1024; elapsed <= 25 * unit + 1024; elapsed += 1024)
        {
            long absolute = tossStartClock + elapsed;
            Check(Pose(absolute, tossStartTick) == ReferencePose(absolute, tossStartTick), "pose-" + elapsed); poseCases++;
            if (elapsed < 0 || elapsed >= 25 * unit) continue;
            tickProperty.SetValue(world, absolute / unit);
            int clock = (int)(absolute % unit);
            int width = (int)remainingMethod.Invoke(world, [clock, tossStartTick])!;
            long nextKey = (elapsed / (25 * unit / 8) + 1) * (25 * unit / 8);
            Check(width > 0 && (width & (width - 1)) == 0 && clock + width <= unit && elapsed + width <= nextKey,
                "keyframe-clip-" + elapsed); clockCases++;
        }
        foreach (long elapsed in new[] { 25 * unit / 8 - 1, 25 * unit / 8, 25 * unit / 8 + 1, 25 * unit - 1 })
        { Check(Pose(tossStartClock + elapsed, tossStartTick) == ReferencePose(tossStartClock + elapsed, tossStartTick), "edge-pose-" + elapsed); poseCases++; }
        tickProperty.SetValue(world, 0L);

        void Reject(byte[] bytes, string label)
        {
            bool rejected = false; try { _ = RiceGrainWorld.Load(bytes); } catch (RigidBodyException) { rejected = true; }
            Check(rejected, label); codecCases++;
        }
        byte[] initial = world.Save();
        using (var reader = new BinaryReader(new MemoryStream(initial))) Check(reader.ReadString() == "RICEW10", "new-header");
        var initialCopy = RiceGrainWorld.Load(initial);
        Check(initialCopy.FixedTicksPerSecond == 50 && initialCopy.Save().AsSpan().SequenceEqual(initial), "cold-load"); codecCases++;
        foreach ((int offset, int value, string name) in new[] { (28, 64, "rate"), (28, 0, "zero-rate"),
            (32, (int)RiceSolverMode.SphereCcd, "solver"), (36, (int)RiceCollisionShape.Capsule, "shape"),
            (8, 0, "count"), (40, 1, "warm-count"), (44, 1, "cold-step") })
        {
            byte[] bad = (byte[])initial.Clone(); BitConverter.GetBytes(value).CopyTo(bad, offset); Reject(bad, "invalid-" + name);
        }
        Reject(initial[..^1], "truncated"); Reject([.. initial, 0], "trailing");
        byte[] badClock = (byte[])initial.Clone(); BitConverter.GetBytes(-1L).CopyTo(badClock, 12); Reject(badClock, "negative-clock");
        var old = new RiceGrainWorld(8, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        using (var reader = new BinaryReader(new MemoryStream(old.Save()))) Check(reader.ReadString() == "RICEW09", "old-header");
        Check(old.FixedTicksPerSecond == 64 && RiceGrainWorld.Load(old.Save()).Save().AsSpan().SequenceEqual(old.Save()), "old-codec"); codecCases++;
        foreach (Action invalid in new Action[] {
            () => _ = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 60),
            () => _ = new RiceGrainWorld(1, RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 50) })
        { bool rejected = false; try { invalid(); } catch (RigidBodyException) { rejected = true; } Check(rejected, "unsupported-rate-or-solver"); codecCases++; }

        // A short numerical trajectory verifies warm time persistence and
        // deterministic replay through a real 50 Hz Toss, separately from the
        // independent algebra/clock/pose checks above.
        for (int tick = 0; tick < 24; tick++) world.Step();
        byte[] middle = world.Save(); var fork = RiceGrainWorld.Load(middle);
        Check(fork.FixedTicksPerSecond == 50 && fork.Save().AsSpan().SequenceEqual(middle) && fork.Bowl == world.Bowl, "warm-load"); codecCases++;
        for (int tick = 0; tick < 28; tick++)
        {
            world.Step(tick == 0); fork.Step(tick == 0); replayTicks++;
            Check(world.Save().AsSpan().SequenceEqual(fork.Save()) && world.LastStatistics == fork.LastStatistics
                && world.LastAdaptiveWork == fork.LastAdaptiveWork && world.LastAdaptiveCoverageWork == fork.LastAdaptiveCoverageWork
                && world.LastAdaptiveGeometryWork == fork.LastAdaptiveGeometryWork && world.Bowl == fork.Bowl, "replay-" + tick);
        }
        int contacts = BitConverter.ToInt32(middle, 40);
        if (contacts > 0)
        {
            byte[] bad = (byte[])middle.Clone(); BitConverter.GetBytes(1024L).CopyTo(bad, 44); Reject(bad, "invalid-warm-step");
        }
        else { Check(false, "warm-contact-path-not-reached"); codecCases++; }

        var refusal = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.Continuous);
        var positions = (GrainVector[])type.GetField("position", instance)!.GetValue(refusal)!;
        var velocities = (GrainVector[])type.GetField("velocity", instance)!.GetValue(refusal)!;
        positions[0] = new(63 * unit, 20 * unit, 0); velocities[0] = new(20 * unit, 0, 0);
        refusal.Step(); refusal.Step();
        byte[] before = refusal.Save(); var beforeGrains = refusal.Grains; var beforeBowl = refusal.Bowl;
        var beforeStats = refusal.LastStatistics; var beforeTimings = refusal.LastTimings;
        var beforeWork = refusal.LastAdaptiveWork; var beforeCoverage = refusal.LastAdaptiveCoverageWork;
        var beforeGeometry = refusal.LastAdaptiveGeometryWork; var beforeDiagnostic = refusal.LastCcdSubdivisionDiagnostics;
        string? failure = null; try { refusal.Step(true); } catch (RigidBodyException error) { failure = error.Code; }
        var candidate = (GrainVector[])type.GetField("candidatePosition", instance)!.GetValue(refusal)!;
        Check(failure == "RICE_POSITION" && candidate[0].XRaw > 64 * unit && refusal.Save().AsSpan().SequenceEqual(before)
            && refusal.Grains.AsSpan().SequenceEqual(beforeGrains) && refusal.Bowl == beforeBowl && refusal.LastStatistics == beforeStats
            && refusal.LastTimings == beforeTimings && refusal.LastAdaptiveWork == beforeWork
            && refusal.LastAdaptiveCoverageWork == beforeCoverage && refusal.LastAdaptiveGeometryWork == beforeGeometry
            && ReferenceEquals(refusal.LastCcdSubdivisionDiagnostics, beforeDiagnostic), "refused-step-retains-authority-" + failure);
        refusalCases++;
        var report = new RiceFixed50FixtureReport(failures.Count == 0, clockCases, poseCases, codecCases, replayTicks, refusalCases, failures.ToArray());
        File.WriteAllText(Path.Combine(output, "fixed50-fixtures.json"), JsonSerializer.Serialize(report, RiceFixed50Json.Default.RiceFixed50FixtureReport));
        Console.WriteLine($"fixed50 {report.Passed} clocks={clockCases} poses={poseCases} codecs={codecCases} replay={replayTicks} refusal={refusalCases}");
        return report.Passed ? 0 : 1;
    }
}
