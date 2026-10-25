namespace Engine.Core.Timing;

/// <summary>Round absolute fixed-step boundaries once, then subtract; no cumulative quantization drift.</summary>
public static class FixedStepTime
{
    /// <summary>
    /// RNE((tick + part/divisions) * 2^fractionBits / tickHz). Part may include
    /// the final boundary (part==divisions). Intermediates and long results are
    /// checked; no wrapped product or floating-point timestep is used.
    /// </summary>
    public static long BoundaryRaw(long tick, int divisions = 1, int part = 0, int fractionBits = 32,
        int tickHz = FixedStepLoop.DefaultTickHz)
    {
        Validate(tick, divisions, part, fractionBits, tickHz, endpoint: true);
        Int128 numerator = checked(checked((Int128)tick * divisions + part) * ((Int128)1 << fractionBits));
        Int128 denominator = checked((Int128)tickHz * divisions);
        Int128 quotient = numerator / denominator, remainder = numerator % denominator;
        Int128 twiceRemainder = checked(remainder * 2);
        if (twiceRemainder > denominator || twiceRemainder == denominator && (quotient & 1) != 0)
            quotient = checked(quotient + 1);
        return checked((long)quotient);
    }
    /// <summary>Difference of rounded absolute boundaries for part→part+1.</summary>
    public static long IntervalRaw(long tick, int divisions = 1, int part = 0, int fractionBits = 32,
        int tickHz = FixedStepLoop.DefaultTickHz)
    {
        Validate(tick, divisions, part, fractionBits, tickHz, endpoint: false);
        long first = BoundaryRaw(tick, divisions, part, fractionBits, tickHz);
        long last = BoundaryRaw(tick, divisions, part + 1, fractionBits, tickHz);
        return checked(last - first);
    }
    private static void Validate(long tick, int divisions, int part, int fractionBits, int tickHz, bool endpoint)
    {
        if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
        if (divisions <= 0) throw new ArgumentOutOfRangeException(nameof(divisions));
        if (part < 0 || part > divisions || !endpoint && part == divisions) throw new ArgumentOutOfRangeException(nameof(part));
        if (fractionBits is < 0 or > 62) throw new ArgumentOutOfRangeException(nameof(fractionBits));
        if (tickHz <= 0) throw new ArgumentOutOfRangeException(nameof(tickHz));
    }
}
