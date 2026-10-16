using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceAligned50FixtureReport(bool Passed, int PoseCases, int GuardCases, int CodecCases,
    int ContinuousMinimumSegments, int AlignedMinimumSegments, int ReplayTicks, int RestartCases, int RefusalCases, string[] Failures);
[JsonSerializable(typeof(RiceAligned50FixtureReport))]
internal partial class RiceAligned50Json : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunAligned50Fixtures(string output)
    {
        const long unit = 65536;
        const BindingFlags access = BindingFlags.Instance | BindingFlags.NonPublic;
        var failures = new List<string>(); int poseCases = 0, guardCases = 0, codecCases = 0, replayTicks = 0, restartCases = 0, refusalCases = 0;
        var type = typeof(RiceGrainWorld);
        var poseMethod = type.GetMethod("FixedPoseAt", access)!;
        var widthMethod = type.GetMethod("Fixed50RemainingWidth", access)!;
        var angleMethod = type.GetMethod("FixedTossAngleRate", access)!;
        var curveMethod = type.GetMethod("FixedAdaptiveBowlCurve", access)!;
        var tickProperty = type.GetProperty(nameof(RiceGrainWorld.Tick))!;
        var aligned = new RiceGrainWorld(8, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
        var continuous = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.Continuous);
        void Check(bool condition, string label) { if (!condition && failures.Count < 40) failures.Add(label); }
        static long Rne(BigInteger numerator, BigInteger denominator)
        {
            bool negative = numerator.Sign < 0; numerator = BigInteger.Abs(numerator);
            BigInteger q = BigInteger.DivRem(numerator, denominator, out var r);
            if (2 * r > denominator || 2 * r == denominator && !q.IsEven) q++;
            return (long)(negative ? -q : q);
        }
        static long Ceil(BigInteger numerator, BigInteger denominator) => (long)((numerator + denominator - 1) / denominator);
        int[] keys = Enumerable.Range(0, 9).Select(i => (int)Rne(25 * i, 8)).ToArray();
        Check(keys.AsSpan().SequenceEqual(new[] { 0, 3, 6, 9, 12, 16, 19, 22, 25 }), "author-key-times");
        Check(aligned.BowlMotionProfile == RiceBowlMotionProfile.TickAligned50 && aligned.FixedTicksPerSecond == 50
            && aligned.FixedDeltaSeconds == 0.02 && aligned.SimulationContract == RiceGrainWorld.TickAligned50ContractId, "new-default");
        long[] x = [0, -unit / 2, -unit, unit / 2, unit, unit / 2, 0, 0, 0];
        long[] y = [0, unit / 2, 2 * unit, 3 * unit / 2, unit, unit / 2, 0, 0, 0];
        long[] tilt = [0, -unit / 20, -unit / 10, -unit / 20, unit / 20, unit / 20, 0, 0, 0];
        GrainBowlPose Pose(long clock, long start) => (GrainBowlPose)poseMethod.Invoke(aligned, [clock, start])!;
        GrainBowlPose Reference(long elapsed)
        {
            if (elapsed < 0 || elapsed >= 25 * unit) return new(default, unit, 0, default, default);
            int key = 0; while (key < 7 && elapsed >= keys[key + 1] * unit) key++;
            int duration = keys[key + 1] - keys[key];
            long fraction = (long)((BigInteger)(elapsed - keys[key] * unit) * unit / (duration * unit));
            long Interpolate(long a, long b) => a + Rne((BigInteger)(b - a) * fraction, unit);
            long u = Interpolate(tilt[key], tilt[key + 1]), square = Rne((BigInteger)u * u, unit), denominator = unit + square;
            return new(new(Interpolate(x[key], x[key + 1]), Interpolate(y[key], y[key + 1]), 0),
                Rne((BigInteger)(unit - square) * unit, denominator), Rne((BigInteger)2 * u * unit, denominator),
                new(Rne((BigInteger)50 * (x[key + 1] - x[key]), duration), Rne((BigInteger)50 * (y[key + 1] - y[key]), duration), 0),
                new(0, 0, Rne((BigInteger)100 * (tilt[key + 1] - tilt[key]) * unit, duration * denominator)));
        }
        const long start = 100;
        var samples = new SortedSet<long>();
        for (long elapsed = -1024; elapsed <= 25 * unit + 1024; elapsed += 1024) samples.Add(elapsed);
        foreach (int key in keys) foreach (long offset in new long[] { -1, 0, 1 }) samples.Add(key * unit + offset);
        foreach (long elapsed in samples)
        {
            long clock = start * unit + elapsed;
            var actual = Pose(clock, start);
            Check(actual == Reference(elapsed), "pose-velocity-omega-" + elapsed); poseCases++;
            if (elapsed < 0 || elapsed >= 25 * unit) continue;
            int key = 0; while (key < 7 && elapsed >= keys[key + 1] * unit) key++;
            int duration = keys[key + 1] - keys[key];
            long delta = Math.Abs(tilt[key + 1] - tilt[key]);
            long bound = (long)angleMethod.Invoke(aligned, [delta, duration * unit])!;
            Check(bound == Ceil((BigInteger)100 * delta, duration) && bound >= Math.Abs(actual.AngularVelocity.ZRaw),
                "angular-upper-bound-" + elapsed); guardCases++;
            int width = (int)Math.Min(2048, keys[key + 1] * unit - elapsed);
            long du = Ceil((BigInteger)delta * width, duration * unit) + 1;
            long expectedCurve = Ceil((BigInteger)10 * unit * du * du, 2 * unit * unit);
            long curve = (long)curveMethod.Invoke(aligned, [new GrainScalar(1), clock, start, width])!;
            Check(curve == expectedCurve, "curve-upper-bound-" + elapsed); guardCases++;
        }
        int MinimumSegments(RiceGrainWorld world)
        {
            int count = 0;
            for (long tick = 0; tick < 25; tick++)
            {
                tickProperty.SetValue(world, tick);
                for (int clock = 0; clock < unit;)
                {
                    int width = (int)widthMethod.Invoke(world, [clock, 0L])!;
                    Check(width > 0 && clock + width <= unit, "legal-segment");
                    if (width <= 0) return -1;
                    clock += width; count++;
                }
            }
            tickProperty.SetValue(world, 0L); return count;
        }
        int oldSegments = MinimumSegments(continuous), newSegments = MinimumSegments(aligned);
        Check(oldSegments == 42 && newSegments == 25, "minimum-segments-42-to-25");

        byte[] initial = aligned.Save();
        using (var reader = new BinaryReader(new MemoryStream(initial))) Check(reader.ReadString() == "RICEW11", "new-header");
        Check(initial.Length == 56 + aligned.Count * 96 && BitConverter.ToInt32(initial, 28) == 50
            && BitConverter.ToInt32(initial, 32) == (int)RiceBowlMotionProfile.TickAligned50, "new-prefix"); codecCases++;
        void Reject(byte[] input, string label)
        {
            bool rejected = false; try { _ = RiceGrainWorld.Load(input); } catch (RigidBodyException) { rejected = true; }
            Check(rejected, label); codecCases++;
        }
        foreach ((int offset, int value, string name) in new[] { (28, 64, "rate"), (32, 0, "continuous-profile"), (32, 2, "unknown-profile"),
            (36, (int)RiceSolverMode.SphereCcd, "solver"), (40, (int)RiceCollisionShape.Capsule, "shape"),
            (8, 0, "count"), (44, 1, "warm-count"), (48, 1, "cold-step") })
        {
            byte[] bad = (byte[])initial.Clone(); BitConverter.GetBytes(value).CopyTo(bad, offset); Reject(bad, "invalid-" + name);
        }
        Reject(initial[..^1], "truncated"); Reject([.. initial, 0], "trailing");
        byte[] malformedClock = (byte[])initial.Clone(); BitConverter.GetBytes(-1L).CopyTo(malformedClock, 12); Reject(malformedClock, "negative-clock");
        foreach (var world in new[] { aligned, continuous, new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64) })
        {
            byte[] bytes = world.Save(); var loaded = RiceGrainWorld.Load(bytes);
            Check(loaded.BowlMotionProfile == world.BowlMotionProfile && loaded.FixedTicksPerSecond == world.FixedTicksPerSecond
                && loaded.Save().AsSpan().SequenceEqual(bytes) && loaded.Bowl == world.Bowl, "all-profile-roundtrip"); codecCases++;
        }
        foreach (Action invalid in new Action[] {
            () => _ = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50, (RiceBowlMotionProfile)2),
            () => _ = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64, RiceBowlMotionProfile.TickAligned50),
            () => _ = new RiceGrainWorld(1, RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 50, RiceBowlMotionProfile.TickAligned50) })
        { bool rejected = false; try { invalid(); } catch (RigidBodyException) { rejected = true; } Check(rejected, "unsupported-profile"); codecCases++; }

        for (int tick = 0; tick < 24; tick++) aligned.Step();
        var fork = RiceGrainWorld.Load(aligned.Save());
        for (int tick = 0; tick < 28; tick++)
        {
            aligned.Step(tick == 0); fork.Step(tick == 0); replayTicks++;
            var loaded = RiceGrainWorld.Load(aligned.Save());
            Check(aligned.Save().AsSpan().SequenceEqual(fork.Save()) && aligned.LastStatistics == fork.LastStatistics
                && aligned.LastAdaptiveWork == fork.LastAdaptiveWork && aligned.LastAdaptiveCoverageWork == fork.LastAdaptiveCoverageWork
                && aligned.LastAdaptiveGeometryWork == fork.LastAdaptiveGeometryWork && aligned.Bowl == fork.Bowl
                && loaded.Bowl == aligned.Bowl && loaded.BowlMotionProfile == RiceBowlMotionProfile.TickAligned50
                && loaded.Save().AsSpan().SequenceEqual(aligned.Save()), "replay-load-" + tick); codecCases++;
        }

        var restart = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
        restart.Step(true);
        for (int tick = 1; tick < 24; tick++) restart.Step();
        restart.Step(true); // Still inside the previous Toss at incoming Tick 24.
        Check(restart.Tick == 25 && (long)type.GetField("tossStart", access)!.GetValue(restart)! == 0
            && restart.Bowl == Pose(0, -1).Export(), "toss-completes-at-25-premature-restart-ignored"); restartCases++;
        restart.Step(true);
        Check(restart.Tick == 26 && (long)type.GetField("tossStart", access)!.GetValue(restart)! == 25
            && restart.Bowl == Pose(26 * unit, 25).Export(), "toss-restarts-at-25"); restartCases++;

        var refusal = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
        var positions = (GrainVector[])type.GetField("position", access)!.GetValue(refusal)!;
        var velocities = (GrainVector[])type.GetField("velocity", access)!.GetValue(refusal)!;
        positions[0] = new(63 * unit, 20 * unit, 0); velocities[0] = new(20 * unit, 0, 0);
        refusal.Step(); refusal.Step();
        byte[] before = refusal.Save(); var grains = refusal.Grains; var bowl = refusal.Bowl; var statistics = refusal.LastStatistics;
        var timings = refusal.LastTimings; var work = refusal.LastAdaptiveWork; var coverage = refusal.LastAdaptiveCoverageWork;
        var geometry = refusal.LastAdaptiveGeometryWork; var diagnostics = refusal.LastCcdSubdivisionDiagnostics;
        string? failure = null; try { refusal.Step(true); } catch (RigidBodyException error) { failure = error.Code; }
        var candidate = (GrainVector[])type.GetField("candidatePosition", access)!.GetValue(refusal)!;
        Check(failure == "RICE_POSITION" && candidate[0].XRaw > 64 * unit && refusal.Save().AsSpan().SequenceEqual(before)
            && refusal.Grains.AsSpan().SequenceEqual(grains) && refusal.Bowl == bowl && refusal.LastStatistics == statistics
            && refusal.LastTimings == timings && refusal.LastAdaptiveWork == work && refusal.LastAdaptiveCoverageWork == coverage
            && refusal.LastAdaptiveGeometryWork == geometry && ReferenceEquals(refusal.LastCcdSubdivisionDiagnostics, diagnostics),
            "late-refusal-preserves-authority-" + failure); refusalCases++;
        var report = new RiceAligned50FixtureReport(failures.Count == 0, poseCases, guardCases, codecCases,
            oldSegments, newSegments, replayTicks, restartCases, refusalCases, failures.ToArray());
        File.WriteAllText(Path.Combine(output, "aligned50-fixtures.json"), JsonSerializer.Serialize(report, RiceAligned50Json.Default.RiceAligned50FixtureReport));
        Console.WriteLine($"aligned50 {report.Passed} poses={poseCases} guards={guardCases} codecs={codecCases} minimum={oldSegments}->{newSegments} replay={replayTicks}");
        return report.Passed ? 0 : 1;
    }
}
