using Engine.Physics.SoftStep;

namespace Engine.Simulation.Fast;

/// <summary>
/// The fixed conversion between the existing ECS's Q32.32 raw Int64 values (EcsWorld components, Fix64) and the fast
/// path's float32 (spec/ecs-fast-path-v1.md section 3). Both directions are single correctly rounded IEEE operations
/// plus exact scaling by powers of two, so they give the same bits on every machine.
/// </summary>
public static class FastQ32
{
    private const float TwoTo32 = 4294967296f;
    private const float TwoToMinus32 = 2.32830644e-10f;   // exactly 2^-32
    private const float LongLimit = 9.22337204e18f;       // exactly 2^63

    /// <summary>raw / 2^32 rounded to the nearest float (ties to even): one int64 to float conversion, then an exact
    /// scaling by 2^-32.</summary>
    public static float ToFloat(long raw) => (float)raw * TwoToMinus32;

    /// <summary>value * 2^32 rounded to the nearest integer (halves away from zero) and saturated to Int64.
    /// A non-finite value stops with ECS_FAST_INPUT_NOT_FINITE (author input at the entry).</summary>
    public static long FromFloat(float value)
    {
        if (!SoftMath.IsFinite(value)) throw new FastWorldException("ECS_FAST_INPUT_NOT_FINITE", $"Q32.32 from {value}");
        float t = value * TwoTo32;   // exact (power of two) unless it overflows to infinity
        if (!(t < LongLimit)) return long.MaxValue;
        if (t < -LongLimit) return long.MinValue;
        long r = (long)t;            // truncation toward zero, exact for |t| < 2^63
        float frac = t - r;          // exact: r and t are within one unit
        if (frac >= 0.5f) r++;
        else if (frac <= -0.5f) r--;
        return r;
    }
}
