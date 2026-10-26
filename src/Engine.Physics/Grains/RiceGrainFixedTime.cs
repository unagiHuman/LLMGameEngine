using System.Numerics;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private int FixedTossTicks => FixedTicksPerSecond == 50 ? 25 : 32;
    private long FixedTossKeyWidth => FixedTicksPerSecond == 50 ? 25 * S / 8 : 4 * S;
    private static readonly int[] TickAligned50TossKeys = [0, 3, 6, 9, 12, 16, 19, 22, 25];

    // The logical clock is still Q16 fractions of a Tick. Round absolute
    // physical-time boundaries, then subtract; splitting a Tick cannot change
    // its total dt, and every 50 Ticks sum to exactly one Q16 second.
    private static long Fixed50TimeBoundary(long clock)
    {
        long quotient = clock / 50, remainder = clock % 50;
        return checked(quotient + (remainder > 25 || remainder == 25 && (quotient & 1) != 0 ? 1 : 0));
    }

    private GrainScalar FixedSegmentStep(long clock, int width)
        => FixedTicksPerSecond == 64 ? F(width / 64)
            : F(checked(Fixed50TimeBoundary(checked(clock + width)) - Fixed50TimeBoundary(clock)));

    private bool FixedTossActive(long clock, long start)
        => start >= 0 && clock >= start * S && clock < (start + FixedTossTicks) * S;

    // Select dyadic widths on the existing Tick lattice, clipping at every
    // prescribed-velocity change. The preserved continuous profile has 25/8
    // Tick keyframes; the aligned profile changes velocity only between Ticks.
    private int Fixed50RemainingWidth(int clock, long start)
    {
        long absolute = checked(Tick * S + clock), remaining = S - clock;
        if (BowlMotionProfile == RiceBowlMotionProfile.Continuous && FixedTossActive(absolute, start))
        {
            long elapsed = absolute - start * S;
            remaining = Math.Min(remaining, FixedTossKeyWidth - elapsed % FixedTossKeyWidth);
        }
        return 1 << BitOperations.Log2((uint)remaining);
    }

    private static bool ValidFixedWarmStep(long value, int fixedTicksPerSecond)
    {
        if (fixedTicksPerSecond == 64) return value is 16 or 32 or 64 or 128 or 256 or 512 or 1024;
        for (long width = S / 64; width <= S; width *= 2)
            if (value == width / 50 || value == (width + 49) / 50) return true;
        return false;
    }

    private GrainBowlPose FixedPoseAt(long clock, long start)
    {
        if (FixedTicksPerSecond == 64) return PoseAt(clock, start);
        if (!FixedTossActive(clock, start)) return new(default, S, 0, default, default);
        if (BowlMotionProfile == RiceBowlMotionProfile.TickAligned50) return TickAligned50PoseAt(clock, start);
        long t = clock - start * S, keyWidth = FixedTossKeyWidth;
        int segment = (int)(t / keyWidth);
        // A 1/16-second keyframe has the original physical derivative. Only
        // its location on the logical Tick lattice changes from 4 to 25/8.
        var f = F((t - segment * keyWidth) * 8 / 25);
        long Interpolate(long a, long b) => checked(a + (F(b - a) * f).Raw);
        long u = Interpolate(TossTilt[segment], TossTilt[segment + 1]);
        var denominator = GrainScalar.One + F(u) * F(u);
        long omega = (F(32 * (TossTilt[segment + 1] - TossTilt[segment])) / denominator).Raw;
        var v = new GrainVector((TossX[segment + 1] - TossX[segment]) * 16,
            (TossY[segment + 1] - TossY[segment]) * 16, 0);
        return new(new(Interpolate(TossX[segment], TossX[segment + 1]), Interpolate(TossY[segment], TossY[segment + 1]), 0),
            ((GrainScalar.One - F(u) * F(u)) / denominator).Raw, (F(2 * u) / denominator).Raw, v, new(0, 0, omega));
    }

    private int SuggestedFixed50CcdWidth(int clock, long start, int limit)
    {
        int remaining = Fixed50RemainingWidth(clock, start);
        if (clock == 0) return Math.Min(limit, remaining);
        int hint = (int)S / 4;
        if (workingPersistentStepRaw != 0)
        {
            for (int candidate = (int)S / 64; candidate <= S; candidate *= 2)
                if (workingPersistentStepRaw == candidate / 50 || workingPersistentStepRaw == (candidate + 49) / 50)
                { hint = Math.Max((int)S / 32, candidate); break; }
        }
        int width = Math.Min(Math.Min(limit, remaining), hint);
        long absolute = checked(Tick * S + clock);
        while (width * 2 <= limit && width * 2 <= remaining
            && AdaptiveSphereMotionFitsAtWidth(FixedSegmentStep(absolute, width * 2), absolute, start, false, width * 2)) width *= 2;
        return width;
    }

    private long FixedAdaptiveBowlCurve(GrainScalar dt, long clock, long start, int width)
    {
        if (FixedTicksPerSecond == 64) return AdaptiveBowlCurve(dt, clock, start);
        if (!FixedTossActive(clock, start)) return 0;
        long keyWidth = FixedTossSegmentWidth(clock, start, out int key);
        long du = (Math.Abs(TossTilt[key + 1] - TossTilt[key]) * width + keyWidth - 1) / keyWidth + 1;
        return (long)(((Int128)BowlRadius * du * du + 2 * S * S - 1) / (2 * S * S));
    }

    private bool FixedSphereCcdMotionFits(GrainScalar dt, long clock, long start, int width,
        RiceCcdSubdivisionContext context, bool adaptivePendingPrepared)
        => FixedTicksPerSecond == 64 ? SphereCcdMotionFits(dt, clock, start, context, adaptivePendingPrepared)
            : AdaptiveSphereMotionFitsAtWidth(dt, clock, start, adaptivePendingPrepared, width);

    // Only called during the active Toss. All new profile boundaries are exact
    // Tick endpoints, so a single Tick cannot cross a change of derivative.
    private long FixedTossSegmentWidth(long clock, long start, out int segment)
    {
        if (BowlMotionProfile == RiceBowlMotionProfile.Continuous)
        {
            long width = FixedTossKeyWidth;
            segment = (int)((clock - start * S) / width);
            return width;
        }
        long tick = (clock - start * S) / S;
        segment = 0;
        while (segment < 7 && tick >= TickAligned50TossKeys[segment + 1]) segment++;
        return (TickAligned50TossKeys[segment + 1] - TickAligned50TossKeys[segment]) * S;
    }

    private static long TickAligned50Ratio(long numerator, long denominator)
    {
        long quotient = Math.DivRem(numerator, denominator, out long remainder);
        long magnitude = Math.Abs(remainder);
        if (magnitude > denominator - magnitude || magnitude == denominator - magnitude && (quotient & 1) != 0)
            quotient = checked(quotient + (numerator < 0 ? -1 : 1));
        return quotient;
    }

    private GrainBowlPose TickAligned50PoseAt(long clock, long start)
    {
        long keyWidth = FixedTossSegmentWidth(clock, start, out int segment);
        long duration = keyWidth / S;
        long elapsed = clock - start * S - TickAligned50TossKeys[segment] * S;
        var fraction = F(elapsed / duration);
        long Interpolate(long a, long b) => checked(a + (F(b - a) * fraction).Raw);
        long u = Interpolate(TossTilt[segment], TossTilt[segment + 1]);
        var denominator = GrainScalar.One + F(u) * F(u);
        var velocity = new GrainVector(TickAligned50Ratio(50 * (TossX[segment + 1] - TossX[segment]), duration),
            TickAligned50Ratio(50 * (TossY[segment + 1] - TossY[segment]), duration), 0);
        // One nearest-even quotient of the physical angular derivative avoids
        // introducing a second rounding when the key duration is three Ticks.
        long omega = TickAligned50Ratio(checked(100 * (TossTilt[segment + 1] - TossTilt[segment]) * S),
            checked(duration * denominator.Raw));
        return new(new(Interpolate(TossX[segment], TossX[segment + 1]), Interpolate(TossY[segment], TossY[segment + 1]), 0),
            ((GrainScalar.One - F(u) * F(u)) / denominator).Raw, (F(2 * u) / denominator).Raw,
            velocity, new(0, 0, omega));
    }

    private long FixedTossAngleRate(long tilt, long keyWidth)
        => BowlMotionProfile == RiceBowlMotionProfile.TickAligned50
            ? checked(100 * tilt + keyWidth / S - 1) / (keyWidth / S) : 32 * tilt;
}
