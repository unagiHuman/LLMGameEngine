using System.Numerics;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private int FixedTossTicks => FixedTicksPerSecond == 50 ? 25 : 32;
    private long FixedTossKeyWidth => FixedTicksPerSecond == 50 ? 25 * S / 8 : 4 * S;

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
    // prescribed-velocity change. At 50 Hz each keyframe is 25/8 Ticks.
    private int Fixed50RemainingWidth(int clock, long start)
    {
        long absolute = checked(Tick * S + clock), remaining = S - clock;
        if (FixedTossActive(absolute, start))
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
        int key = (int)((clock - start * S) / FixedTossKeyWidth);
        long du = (Math.Abs(TossTilt[key + 1] - TossTilt[key]) * width + FixedTossKeyWidth - 1) / FixedTossKeyWidth + 1;
        return (long)(((Int128)BowlRadius * du * du + 2 * S * S - 1) / (2 * S * S));
    }

    private bool FixedSphereCcdMotionFits(GrainScalar dt, long clock, long start, int width,
        RiceCcdSubdivisionContext context, bool adaptivePendingPrepared)
        => FixedTicksPerSecond == 64 ? SphereCcdMotionFits(dt, clock, start, context, adaptivePendingPrepared)
            : AdaptiveSphereMotionFitsAtWidth(dt, clock, start, adaptivePendingPrepared, width);
}
