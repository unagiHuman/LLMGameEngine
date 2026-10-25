using System.Reflection;
using Engine.Physics.Grains;

internal sealed record RiceAdaptivePredictionFixture(bool Passed, int Cases, bool InitialFallback, bool RefusalFallback,
    bool RoundedMovementBound);

internal static partial class Program
{
    private static RiceAdaptivePredictionFixture RunAdaptivePredictionFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(RiceGrainWorld);
        FieldInfo Field(string name) => type.GetField(name, flags)!;
        var check = type.GetMethod("CheckAdaptiveCoverage", flags, null,
            [typeof(GrainScalar), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType()], null)!;
        var update = type.GetMethod("UpdateAdaptivePendingMovement", flags)!;
        var reuse = type.GetMethod("ReuseAdaptiveCoveragePrediction", flags)!;
        var world = new RiceGrainWorld(8, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        object?[] initial = [new GrainScalar(1024), false, false, false];
        bool initialFallback = (bool)check.Invoke(world, initial)! && !(bool)initial[3]!;
        var velocities = (GrainVector[])Field("candidateVelocity").GetValue(world)!;
        var pending = (long[])Field("adaptivePendingMovement").GetValue(world)!;
        bool roundedBound = GrainScalar.Round(long.MinValue) == -(1L << 47)
            && GrainScalar.Round(long.MaxValue) == 1L << 47 && 3 * (1L << 47) + 8 < long.MaxValue;
        bool passed = initialFallback && roundedBound; int cases = 0;
        // Odd raw residuals exercise positive and negative nearest-even half
        // ties. Non-divisible totals exercise truncation of the common speed.
        foreach (long dtRaw in new long[] { 1, 1024, 32768, 65536 })
        foreach (long common in new long[] { 0, 131072, -131073, 16777216 })
        {
            for (int body = 0; body < velocities.Length; body++)
                velocities[body] = new(common + 2 * body - 7, -common + 3 * body - 10, common + body % 3 - 1);
            var dt = new GrainScalar(dtRaw);
            object?[] arguments = [dt, false, false, false];
            passed &= (bool)check.Invoke(world, arguments)! && (bool)arguments[3]!;
            long[] prepared = (long[])pending.Clone();
            update.Invoke(world, [dt]);
            long[] expected = (long[])pending.Clone();
            passed &= prepared.SequenceEqual(expected);
            Field("adaptiveFutureSubsetReady").SetValue(world, true);
            Field("adaptiveFutureSubsetIncludesActive").SetValue(world, true);
            reuse.Invoke(world, null);
            passed &= pending.SequenceEqual(expected)
                && !(bool)Field("adaptiveFutureSubsetReady").GetValue(world)!
                && !(bool)Field("adaptiveFutureSubsetIncludesActive").GetValue(world)!;
            cases++;
        }
        Field("adaptiveCoverageOverflowed").SetValue(world, true);
        object?[] refused = [new GrainScalar(1024), false, false, true];
        bool refusalFallback = !(bool)check.Invoke(world, refused)! && !(bool)refused[3]!;
        return new(passed && refusalFallback, cases, initialFallback, refusalFallback, roundedBound);
    }
}
