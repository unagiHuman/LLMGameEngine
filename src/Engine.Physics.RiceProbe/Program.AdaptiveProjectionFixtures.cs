using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveProjectionFixtureReport(bool Passed, string Scope, int Cases,
    int FastCases, int FallbackCases, int ZeroMoveCases, int IndependentParameterCases,
    int LowerEndpointCases, int UpperEndpointCases, int InteriorDivisionCases, int ClampBoundaryCases,
    int IndependentDistanceCases, int RoundingTieCases, int ObservedOverflowCases, string[] Failures);
[JsonSerializable(typeof(RiceAdaptiveProjectionFixtureReport))]
internal partial class RiceAdaptiveProjectionJson : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunAdaptiveProjectionFixtures(string output)
    {
        var access = new PreparationAccess(); var failures = new List<string>();
        var actual = access.Method("SphereSweepDistanceLower", 2).CreateDelegate<Func<GrainVector, GrainVector, long>>();
        var wide = access.Method("SphereSweepDistanceLowerWide", 2).CreateDelegate<Func<GrainVector, GrainVector, long>>();
        var fits = access.Method("SphereSweepProjectionFitsInt64", 2).CreateDelegate<Func<GrainVector, GrainVector, bool>>();
        var parameter = access.Method("SphereSweepClosestParameterBounded", 3).CreateDelegate<Func<GrainVector, GrainVector, long, long>>();
        int cases = 0, fast = 0, fallback = 0, zeros = 0, parameters = 0, distances = 0, ties = 0, overflowCases = 0;
        int lowerEndpoints = 0, upperEndpoints = 0, interiorDivisions = 0, clampBoundaries = 0;
        const long deltaLimit = 1L << 24, moveLimit = 1L << 16;
        void Check(string name, bool passed) => PreparationCheck(failures, name, passed);
        void Case(string name, GrainVector delta, GrainVector move, bool independent = true, bool tie = false, bool expectOverflow = false)
        {
            bool expectedFast = BigInteger.Abs(delta.XRaw) <= deltaLimit && BigInteger.Abs(delta.YRaw) <= deltaLimit
                && BigInteger.Abs(delta.ZRaw) <= deltaLimit && BigInteger.Abs(move.XRaw) <= moveLimit
                && BigInteger.Abs(move.YRaw) <= moveLimit && BigInteger.Abs(move.ZRaw) <= moveLimit;
            bool bounded = fits(delta, move);
            Check(name + "-range", bounded == expectedFast);
            if (bounded) fast++; else fallback++;
            long result = 0, expected = 0;
            string? error = PreparationError(() => result = actual(delta, move));
            string? wideError = PreparationError(() => expected = wide(delta, move));
            Check(name + "-old-wide", error == wideError && (error is not null || result == expected));
            Check(name + "-expected-error", (error == nameof(OverflowException)) == expectOverflow);
            if (error == nameof(OverflowException)) overflowCases++;
            if (move == default) zeros++;
            if (bounded && move != default)
            {
                BigInteger square = (BigInteger)move.XRaw * move.XRaw + (BigInteger)move.YRaw * move.YRaw + (BigInteger)move.ZRaw * move.ZRaw;
                BigInteger dot = (BigInteger)delta.XRaw * move.XRaw + (BigInteger)delta.YRaw * move.YRaw + (BigInteger)delta.ZRaw * move.ZRaw;
                BigInteger truth = BigInteger.Clamp(-dot * FixtureUnit / square, BigInteger.Zero, FixtureUnit);
                Check(name + "-bounded-division", parameter(delta, move, (long)square) == (long)truth); parameters++;
                if (dot >= 0) lowerEndpoints++;
                else if (dot <= -square) upperEndpoints++;
                else interiorDivisions++;
            }
            if (independent)
            {
                long truth = 0; string? oracleError = PreparationError(() => truth = AdaptiveProjectionDistanceOracle(delta, move));
                Check(name + "-independent-distance", oracleError == error && (error is not null || truth == result)); distances++;
            }
            if (tie) ties++;
            cases++;
        }
        GrainVector Axis(int axis, long value) => axis switch { 0 => new(value, 0, 0), 1 => new(0, value, 0), _ => new(0, 0, value) };

        Case("zero-origin", default, default);
        Case("zero-bounded-delta", new(deltaLimit, -deltaLimit, deltaLimit), default);
        Case("zero-fallback-delta", new(deltaLimit + 1, 0, 0), default);
        Case("clamp-lower", new(1, 0, 0), new(3, 0, 0));
        Case("clamp-upper", new(-2 * FixtureUnit, 0, 0), new(FixtureUnit, 0, 0));
        Case("positive-fraction", new(-1, 0, 0), new(3, 0, 0));
        Case("negative-fraction", new(1, 0, 0), new(3, 0, 0));
        // square=5: dot=0/-square and their immediate neighbors test the
        // division-free clamp endpoints with either sign of the move.
        foreach (long dot in new long[] { -6, -5, -4, -1, 0, 1 })
        foreach (long sign in new long[] { -1, 1 })
        {
            Case($"clamp-dot-boundary-{dot}-{sign}", new(sign * dot, 0, 0), new(sign, 2 * sign, 0));
            clampBoundaries++;
        }
        // t=S/2: odd product coefficients exercise positive/negative half ties
        // rounding to both an even zero and an even two in the original tail.
        Case("half-tie-positive-even-zero", new(-1, 0, -1), new(1, 1, 2), tie: true);
        Case("half-tie-negative-even-zero", new(1, 0, 1), new(-1, -1, -2), tie: true);
        Case("half-tie-positive-even-two", new(-1, 0, -2), new(3, 1, 2), tie: true);
        Case("half-tie-negative-even-two", new(1, 0, 2), new(-3, -1, -2), tie: true);
        for (int axis = 0; axis < 3; axis++)
        foreach (long value in new[] { -deltaLimit - 1, -deltaLimit, -deltaLimit + 1, deltaLimit - 1, deltaLimit, deltaLimit + 1 })
            Case($"delta-boundary-{axis}-{value}", Axis(axis, value), Axis(axis, value < 0 ? moveLimit : -moveLimit));
        for (int axis = 0; axis < 3; axis++)
        foreach (long value in new[] { -moveLimit - 1, -moveLimit, -moveLimit + 1, moveLimit - 1, moveLimit, moveLimit + 1 })
            Case($"move-boundary-{axis}-{value}", Axis(axis, -12345), Axis(axis, value));
        for (int sign = 0; sign < 8; sign++)
            Case($"max-square-and-dot-{sign}", new(deltaLimit, -deltaLimit, deltaLimit),
                new((sign & 1) == 0 ? moveLimit : -moveLimit, (sign & 2) == 0 ? moveLimit : -moveLimit,
                    (sign & 4) == 0 ? moveLimit : -moveLimit));
        var random = new Random(0x50524F4A);
        for (int index = 0; index < 64; index++)
            Case($"bounded-random-{index}", new(random.NextInt64(-deltaLimit, deltaLimit + 1), random.NextInt64(-deltaLimit, deltaLimit + 1),
                random.NextInt64(-deltaLimit, deltaLimit + 1)), new(random.NextInt64(-moveLimit, moveLimit + 1),
                random.NextInt64(-moveLimit, moveLimit + 1), random.NextInt64(-moveLimit, moveLimit + 1)));

        // These outside-range cases have exact Int128 projection intermediates;
        // the independent oracle preserves every old checked tail operation.
        Case("point-length-before-move-length", new(4_000_000_000, 0, 0), new(4_000_000_000, 0, 0), expectOverflow: true);
        Case("move-length-after-safe-point", default, new(4_000_000_000, 0, 0), expectOverflow: true);
        // The wide projection gives t=S, then the first Q16 move product is
        // 2^48*S=2^64 and must throw before point addition or either length.
        Case("checked-move-product", new(-(1L << 48), 0, 0), new(1L << 48, 0, 0), expectOverflow: true);
        // The wide projection gives t=S and safe rounded move=(1,2,0), then
        // the first point addition is MaxValue+1 and must throw before length.
        Case("checked-point-addition", new(long.MaxValue, long.MinValue, 0), new(1, 2, 0), expectOverflow: true);
        foreach (long value in new[] { long.MinValue, long.MinValue + 1, long.MaxValue - 1, long.MaxValue })
        {
            Case($"delta-extreme-zero-{value}", new(value, 0, 0), default, expectOverflow: true);
            Case($"delta-extreme-unit-{value}", new(value, 0, 0), new(1, 0, 0), expectOverflow: true);
            Case($"move-extreme-{value}", default, new(value, 0, 0), expectOverflow: true);
        }
        // Numerator/sum wrapping outside the proven range belongs to the old
        // wide contract. Compare only that exact reference, not unbounded truth.
        Case("wide-unchecked-max-components", new(long.MaxValue, long.MaxValue, long.MaxValue),
            new(long.MaxValue, long.MaxValue, long.MaxValue), independent: false, expectOverflow: true);
        Case("wide-unchecked-min-components", new(long.MinValue, long.MinValue, long.MinValue),
            new(long.MinValue, long.MinValue, long.MinValue), independent: false, expectOverflow: true);
        Check("projection-covers-both-routes", fast > 0 && fallback > 0 && zeros > 0 && parameters > 0 && ties == 4 && overflowCases > 0);
        Check("projection-covers-clamp-endpoints", lowerEndpoints > 0 && upperEndpoints > 0 && interiorDivisions > 0
            && clampBoundaries == 12 && lowerEndpoints + upperEndpoints + interiorDivisions == parameters);
        var report = new RiceAdaptiveProjectionFixtureReport(failures.Count == 0,
            "Pure projection differential against the original Int128 arithmetic; independent BigInteger bounded division including division-free clamp endpoints, and checked/RNE/integer-root distance oracle. No timing or whole-scene quality claim.",
            cases, fast, fallback, zeros, parameters, lowerEndpoints, upperEndpoints, interiorDivisions, clampBoundaries,
            distances, ties, overflowCases, failures.ToArray());
        string json = JsonSerializer.Serialize(report, RiceAdaptiveProjectionJson.Default.RiceAdaptiveProjectionFixtureReport);
        File.WriteAllText(Path.Combine(output, "projection-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }

    private static long AdaptiveProjectionChecked(BigInteger value)
    {
        if (value < long.MinValue || value > long.MaxValue) throw new OverflowException();
        return (long)value;
    }
    private static long AdaptiveProjectionRound(BigInteger value)
    {
        BigInteger floor = BigInteger.DivRem(value, FixtureUnit, out var remainder);
        if (remainder < 0) { floor--; remainder += FixtureUnit; }
        if (2 * remainder > FixtureUnit || 2 * remainder == FixtureUnit && !floor.IsEven) floor++;
        return AdaptiveProjectionChecked(floor);
    }
    private static BigInteger AdaptiveProjectionSquare(GrainVector value)
    {
        long x = AdaptiveProjectionChecked((BigInteger)value.XRaw * value.XRaw);
        long y = AdaptiveProjectionChecked((BigInteger)value.YRaw * value.YRaw);
        BigInteger xy = (BigInteger)x + y;
        if (xy > ulong.MaxValue) throw new OverflowException();
        long z = AdaptiveProjectionChecked((BigInteger)value.ZRaw * value.ZRaw);
        BigInteger square = xy + z;
        if (square > ulong.MaxValue) throw new OverflowException();
        return square;
    }
    private static long AdaptiveProjectionRootFloor(BigInteger square)
    {
        BigInteger low = 0, high = BigInteger.One << 32;
        while (low + 1 < high)
        {
            BigInteger mid = (low + high) / 2;
            if (mid * mid <= square) low = mid; else high = mid;
        }
        return (long)low;
    }
    private static long AdaptiveProjectionDistanceOracle(GrainVector delta, GrainVector move)
    {
        BigInteger square = (BigInteger)move.XRaw * move.XRaw + (BigInteger)move.YRaw * move.YRaw + (BigInteger)move.ZRaw * move.ZRaw;
        if (square == 0) return AdaptiveProjectionRootFloor(AdaptiveProjectionSquare(delta));
        BigInteger dot = (BigInteger)delta.XRaw * move.XRaw + (BigInteger)delta.YRaw * move.YRaw + (BigInteger)delta.ZRaw * move.ZRaw;
        long t = (long)BigInteger.Clamp(-dot * FixtureUnit / square, BigInteger.Zero, FixtureUnit);
        long x = AdaptiveProjectionRound(AdaptiveProjectionChecked((BigInteger)move.XRaw * t));
        long y = AdaptiveProjectionRound(AdaptiveProjectionChecked((BigInteger)move.YRaw * t));
        long z = AdaptiveProjectionRound(AdaptiveProjectionChecked((BigInteger)move.ZRaw * t));
        var point = new GrainVector(AdaptiveProjectionChecked((BigInteger)delta.XRaw + x),
            AdaptiveProjectionChecked((BigInteger)delta.YRaw + y), AdaptiveProjectionChecked((BigInteger)delta.ZRaw + z));
        long floor = AdaptiveProjectionRootFloor(AdaptiveProjectionSquare(point));
        BigInteger moveSquare = AdaptiveProjectionSquare(move);
        long moveFloor = AdaptiveProjectionRootFloor(moveSquare);
        long ceiling = (BigInteger)moveFloor * moveFloor == moveSquare ? moveFloor : moveFloor + 1;
        return floor - (ceiling + FixtureUnit - 1) / FixtureUnit - 4;
    }
}
