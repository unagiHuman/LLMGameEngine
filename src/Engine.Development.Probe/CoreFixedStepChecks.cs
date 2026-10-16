using System.Diagnostics;
using System.Numerics;
using Engine.Core.Timing;
using Engine.Development;

namespace Engine.Development.Probe;

internal static partial class Program
{
    // Synthetic clocks and an independent BigInteger boundary oracle only.
    // No sleeping, rendering, physics engine or process timing measurement.
    private static void CoreFixedStepChecks()
    {
        static bool Near(double a, double b) => Math.Abs(a - b) < 1e-12;
        static bool Refuses(Action action, Func<Exception, bool> matches)
        {
            try { action(); return false; }
            catch (Exception error) { return matches(error); }
        }
        static bool Argument(Exception error) => error is ArgumentException;
        static bool Reentrant(Exception error) => error is InvalidOperationException { Message: "FIXED_STEP_REENTRANT_MUTATION" };
        static long Oracle(long tick, int divisions, int part, int bits, int hz)
        {
            BigInteger denominator = (BigInteger)hz * divisions;
            BigInteger numerator = ((BigInteger)tick * divisions + part) * (BigInteger.One << bits);
            BigInteger quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
            if (2 * remainder > denominator || 2 * remainder == denominator && !quotient.IsEven) quotient++;
            return checked((long)quotient);
        }

        var defaults = new FixedStepLoop(); var facade = new DevelopmentFixedStepLoop();
        Check("core-fixed.default50", FixedStepLoop.DefaultTickHz == 50 && defaults.TickHz == 50 && defaults.FixedDeltaSeconds == .02
            && defaults.TimestampFrequency == Stopwatch.Frequency && defaults.MaximumCatchUpSteps == 8
            && facade.TickHz == 50 && facade.FixedDeltaSeconds == .02 && facade.TimestampFrequency == Stopwatch.Frequency);
        Check("core-fixed.invalid-settings", Refuses(() => _ = new FixedStepLoop(0), Argument)
            && Refuses(() => _ = new FixedStepLoop(1000, 0), Argument) && Refuses(() => _ = new FixedStepLoop(1000, 50, 0), Argument));

        const long frequency = 1009;
        foreach (int hz in new[] { 50, 64 })
        {
            var loop = new FixedStepLoop(frequency, hz); int calls = 0, frames = 0, multiple = 0, empty = 0; long timestamp = 0;
            int[] parts = [3, 21, 70, 2, 40, 12, 100, 1, 33, 83];
            Check("core-fixed.anchor-" + hz, loop.Advance(0, hz, () => calls++) == default);
            bool valid = true;
            while (timestamp < frequency)
            {
                timestamp = Math.Min(frequency, timestamp + parts[frames++ % parts.Length]); int before = calls;
                var frame = loop.Advance(timestamp, hz, () => calls++);
                int expected = (int)((BigInteger)timestamp * hz / frequency);
                valid &= calls == expected && frame.StepCount == calls - before && loop.PendingStepCount == 0
                    && Near(frame.InterpolationAlpha, (double)(timestamp * hz % frequency) / frequency) && frame.DiscardedElapsedSeconds == 0;
                if (frame.StepCount == 0) empty++; if (frame.StepCount > 1) multiple++;
            }
            Check("core-fixed.irregular-render-independent-one-second-" + hz,
                valid && calls == hz && loop.InterpolationAlpha == 0 && empty > 0 && multiple > 0);
        }

        {
            var loop = new FixedStepLoop(1000); loop.Reset(0); int calls = 0;
            var marker = new InvalidOperationException("callback-fixture-third"); Exception? observed = null;
            try { loop.Advance(95, () => { if (++calls == 3) throw marker; }); } catch (Exception error) { observed = error; }
            Check("core-fixed.failed-callback-retains-own-credit", ReferenceEquals(marker, observed) && calls == 3
                && loop.PendingStepCount == 2 && Near(loop.InterpolationAlpha, .75));
            var retry = loop.Advance(95, () => calls++);
            Check("core-fixed.failed-callback-can-retry", calls == 5 && retry.StepCount == 2 && loop.PendingStepCount == 0 && Near(loop.InterpolationAlpha, .75));
            loop.Reset(0); int attempts = 0;
            var stopped = loop.Advance(95, 50, () => ++attempts < 3);
            Check("core-fixed.false-is-normal-unconsumed-stop", attempts == 3 && stopped.StepCount == 2
                && loop.PendingStepCount == 2 && Near(loop.InterpolationAlpha, .75));
            var remainder = loop.Advance(95, () => true);
            Check("core-fixed.false-remainder-resumes", remainder.StepCount == 2 && loop.PendingStepCount == 0 && Near(loop.InterpolationAlpha, .75));
            loop.Reset(0); var immediate = loop.Advance(20, () => false);
            Check("core-fixed.false-first-step-is-not-consumed", immediate.StepCount == 0 && loop.PendingStepCount == 1);
            loop.Pause(20); Check("core-fixed.external-pause-can-discard-false-credit", loop.IsPaused && loop.PendingStepCount == 0);
        }

        Action<FixedStepLoop>[] mutations = [loop => loop.Advance(40), loop => loop.Advance(40, () => { }),
            loop => loop.Advance(40, () => true), loop => loop.Advance(40, 50, () => { }), loop => loop.Advance(40, 50, () => true),
            loop => loop.ConsumeStep(), loop => loop.ConsumeSteps(1), loop => loop.Pause(40), loop => loop.Resume(40), loop => loop.Reset(0)];
        for (int i = 0; i < mutations.Length; i++)
        {
            var loop = new FixedStepLoop(1000); loop.Reset(0); bool rejected = false, held = false;
            loop.Advance(20, () =>
            {
                rejected = Refuses(() => mutations[i](loop), Reentrant);
                held = loop.PendingStepCount == 1 && !loop.IsPaused && loop.TotalDiscardedElapsedSeconds == 0;
            });
            Check("core-fixed.reentrant-mutation-held-" + i, rejected && held && loop.PendingStepCount == 0 && loop.Advance(40).StepCount == 1);
        }
        {
            var loop = new FixedStepLoop(1000); loop.Reset(0); loop.Advance(10);
            Check("core-fixed.rate-mismatch-argument", Refuses(() => loop.Advance(9000, 64, () => { }),
                error => error is ArgumentException && error.Message.Contains("FIXED_STEP_RATE_MISMATCH", StringComparison.Ordinal)));
            Check("core-fixed.rate-mismatch-boolean-credit-held", Refuses(() => loop.Advance(9000, 64, () => true), Argument)
                && loop.PendingStepCount == 0 && loop.InterpolationAlpha == .5 && loop.TotalDiscardedElapsedSeconds == 0 && !loop.IsPaused);
            Check("core-fixed.rate-mismatch-anchor-held", loop.Advance(20, 50, () => { }).StepCount == 1 && loop.PendingStepCount == 0);
            Check("core-fixed.null-callback-before-clock", Refuses(() => loop.Advance(9000, (Action)null!), Argument)
                && Refuses(() => loop.Advance(9000, (Func<bool>)null!), Argument) && loop.Advance(40).StepCount == 1);
            Check("core-fixed.reversed-clock-before-mutation", Refuses(() => loop.Advance(39), Argument) && loop.PendingStepCount == 1
                && Refuses(() => loop.Pause(39), Argument) && !loop.IsPaused && loop.PendingStepCount == 1);
        }
        {
            var loop = new FixedStepLoop(1000); loop.Reset(0); int calls = 0;
            var capped = loop.Advance(1000, () => calls++);
            Check("core-fixed.catchup-cap-eight-and-drop", calls == 8 && capped.StepCount == 8 && Near(capped.CappedElapsedSeconds, .16)
                && Near(capped.DiscardedElapsedSeconds, .84) && loop.PendingStepCount == 0);
            loop.Pause(1000); loop.Advance(9000, () => calls++); loop.Resume(9000);
            Check("core-fixed.pause-resume-debt-cleared", calls == 8 && loop.Advance(9000).StepCount == 0 && loop.Advance(9020, () => calls++).StepCount == 1);
            loop.Reset(0, true); Check("core-fixed.reset-new-epoch", loop.IsPaused && loop.PendingStepCount == 0 && loop.TotalDiscardedElapsedSeconds == 0);
            var wide = new FixedStepLoop(long.MaxValue, int.MaxValue, int.MaxValue); wide.Advance(0);
            Check("core-fixed.wide-integer-credit", wide.Advance(long.MaxValue).StepCount == int.MaxValue);
            wide.ConsumeSteps(int.MaxValue); Check("core-fixed.wide-consume-exact", wide.PendingStepCount == 0);
        }
        {
            var loop = new DevelopmentFixedStepLoop(64000, 64); loop.Reset(0);
            var offered = loop.Advance(3500); loop.ConsumeSteps(2);
            Check("core-fixed.facade-legacy64-offer-consume", offered == new DevelopmentFixedStepFrame(3, .5, 3500d/64000, 3500d/64000, 0)
                && loop.PendingStepCount == 1 && loop.InterpolationAlpha == .5);
            int calls = 0; var completed = loop.Advance(4000, 64, () => calls++);
            Check("core-fixed.facade-callback-and-rate-binding", completed.StepCount == 2 && calls == 2 && loop.PendingStepCount == 0
                && Refuses(() => loop.Advance(8000, 50, () => true), Argument) && loop.Advance(4000).StepCount == 0);
            Check("core-fixed.facade-boolean-stop", loop.Advance(5000, 64, () => false).StepCount == 0 && loop.PendingStepCount == 1);
        }

        foreach (int hz in new[] { 50, 64 }) foreach (int bits in new[] { 16, 32 }) foreach (int divisions in new[] { 1, 2, 3, 4, 5, 8 })
        {
            long second = 0; bool exact = true;
            for (int tick = 0; tick < hz; tick++)
            {
                long total = 0;
                for (int part = 0; part < divisions; part++)
                {
                    long first = Oracle(tick, divisions, part, bits, hz), last = Oracle(tick, divisions, part + 1, bits, hz);
                    long interval = FixedStepTime.IntervalRaw(tick, divisions, part, bits, hz);
                    exact &= FixedStepTime.BoundaryRaw(tick, divisions, part, bits, hz) == first && interval == last - first;
                    total += interval;
                    if (hz == 64 && (divisions & (divisions-1)) == 0) exact &= interval == (1L << bits) / (64 * divisions);
                }
                exact &= total == FixedStepTime.IntervalRaw(tick, fractionBits: bits, tickHz: hz); second += total;
            }
            Check($"core-fixed.time-independent-rne-and-one-second-{hz}-{bits}-{divisions}", exact && second == 1L << bits);
        }
        foreach (int divisions in new[] { 65536, int.MaxValue }) foreach (int part in new[] { 0, 1, divisions/2, divisions-1, divisions })
            Check($"core-fixed.time-large-denominator-{divisions}-{part}",
                FixedStepTime.BoundaryRaw(123456, divisions, part) == Oracle(123456, divisions, part, 32, 50));
        Check("core-fixed.time-defaults", FixedStepTime.BoundaryRaw(50) == 1L << 32 && FixedStepTime.IntervalRaw(0) == 85899346);
        Check("core-fixed.time-rne-half-ties", FixedStepTime.BoundaryRaw(32, fractionBits: 0, tickHz: 64) == 0
            && FixedStepTime.BoundaryRaw(96, fractionBits: 0, tickHz: 64) == 2 && FixedStepTime.BoundaryRaw(160, fractionBits: 0, tickHz: 64) == 2);
        Action[] invalidTimes = [() => FixedStepTime.BoundaryRaw(-1), () => FixedStepTime.BoundaryRaw(0, 0),
            () => FixedStepTime.BoundaryRaw(0, part: -1), () => FixedStepTime.BoundaryRaw(0, part: 2),
            () => FixedStepTime.IntervalRaw(0, part: 1), () => FixedStepTime.BoundaryRaw(0, fractionBits: -1),
            () => FixedStepTime.BoundaryRaw(0, fractionBits: 63), () => FixedStepTime.BoundaryRaw(0, tickHz: 0)];
        for (int i = 0; i < invalidTimes.Length; i++) Check("core-fixed.time-invalid-" + i, Refuses(invalidTimes[i], Argument));
        Check("core-fixed.time-long-result-overflow", Refuses(() => FixedStepTime.BoundaryRaw(long.MaxValue), error => error is OverflowException));
        Check("core-fixed.time-int128-product-overflow", Refuses(() => FixedStepTime.BoundaryRaw(long.MaxValue, int.MaxValue, int.MaxValue, 62), error => error is OverflowException));
        Check("core-fixed.time-last-long-boundary", FixedStepTime.BoundaryRaw(long.MaxValue, fractionBits: 0, tickHz: 1) == long.MaxValue
            && Refuses(() => FixedStepTime.BoundaryRaw(long.MaxValue, part: 1, fractionBits: 0, tickHz: 1), error => error is OverflowException));
    }
}
