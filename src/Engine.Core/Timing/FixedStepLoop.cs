using System.Diagnostics;

namespace Engine.Core.Timing;

/// <summary>Host scheduling information; wall-time credit is never saved simulation state.</summary>
public readonly record struct FixedStepFrame(int StepCount, double InterpolationAlpha,
    double ElapsedSeconds, double CappedElapsedSeconds, double DiscardedElapsedSeconds);

/// <summary>
/// Integer-credit fixed updates on one owning host thread, independent of rendering.
/// Wall time schedules bounded fixed steps and never changes their timestep.
/// </summary>
public sealed class FixedStepLoop
{
    public const int DefaultTickHz = 50;
    private readonly Int128 _maximumCredit;
    private Int128 _credit, _discardedCredit;
    private long _lastTimestamp;
    private bool _anchored, _updating;

    public FixedStepLoop() : this(Stopwatch.Frequency) { }
    public FixedStepLoop(long timestampFrequency, int tickHz = DefaultTickHz, int maximumCatchUpSteps = 8)
    {
        if (timestampFrequency <= 0) throw new ArgumentOutOfRangeException(nameof(timestampFrequency));
        if (tickHz <= 0) throw new ArgumentOutOfRangeException(nameof(tickHz));
        if (maximumCatchUpSteps <= 0) throw new ArgumentOutOfRangeException(nameof(maximumCatchUpSteps));
        TimestampFrequency = timestampFrequency; TickHz = tickHz; MaximumCatchUpSteps = maximumCatchUpSteps;
        _maximumCredit = (Int128)timestampFrequency * maximumCatchUpSteps;
    }
    public long TimestampFrequency { get; }
    public int TickHz { get; }
    public int MaximumCatchUpSteps { get; }
    public double FixedDeltaSeconds => 1d / TickHz;
    public bool IsPaused { get; private set; }
    public int PendingStepCount => (int)(_credit / TimestampFrequency);
    public double InterpolationAlpha => Math.Min((double)(_credit % TimestampFrequency) / TimestampFrequency, Math.BitDecrement(1d));
    public double TotalDiscardedElapsedSeconds => Seconds(_discardedCredit);

    /// <summary>
    /// Offers fixed steps without running them. The first timestamp only anchors the
    /// clock. Outstanding credit includes the old remainder and is capped; excess is
    /// discarded. ConsumeSteps acknowledges a successful external atomic batch.
    /// </summary>
    public FixedStepFrame Advance(long timestamp)
    { EnsureNotUpdating(); return Offer(timestamp); }

    /// <summary>
    /// Runs and consumes fixed updates after each successful callback. A throwing
    /// callback keeps its credit; earlier successful updates remain consumed.
    /// Callbacks may read diagnostics but cannot mutate or recursively advance this loop.
    /// </summary>
    public FixedStepFrame Advance(long timestamp, Action fixedUpdate)
    {
        EnsureNotUpdating(); ArgumentNullException.ThrowIfNull(fixedUpdate);
        return Run(timestamp, fixedUpdate, null);
    }
    /// <summary>
    /// Runs true-returning updates. False stops normally without consuming that step;
    /// earlier successes remain consumed. The returned StepCount is the completed count.
    /// </summary>
    public FixedStepFrame Advance(long timestamp, Func<bool> tryFixedUpdate)
    {
        EnsureNotUpdating(); ArgumentNullException.ThrowIfNull(tryFixedUpdate);
        return Run(timestamp, null, tryFixedUpdate);
    }
    /// <summary>Checks the simulation's saved rate before changing clock or credit.</summary>
    public FixedStepFrame Advance(long timestamp, int simulationTickHz, Action fixedUpdate)
    { CheckRate(simulationTickHz); return Advance(timestamp, fixedUpdate); }
    public FixedStepFrame Advance(long timestamp, int simulationTickHz, Func<bool> tryFixedUpdate)
    { CheckRate(simulationTickHz); return Advance(timestamp, tryFixedUpdate); }

    private FixedStepFrame Run(long timestamp, Action? update, Func<bool>? tryUpdate)
    {
        var frame = Offer(timestamp); int completed = 0;
        _updating = true;
        try
        {
            for (int step = 0; step < frame.StepCount; step++)
            {
                if (tryUpdate is not null) { if (!tryUpdate()) break; }
                else update!();
                _credit -= TimestampFrequency; completed++;
            }
        }
        finally { _updating = false; }
        return frame with { StepCount = completed };
    }
    private FixedStepFrame Offer(long timestamp)
    {
        ValidateTimestamp(timestamp);
        if (!_anchored)
        { _lastTimestamp = timestamp; _anchored = true; return new(0, 0, 0, 0, 0); }
        Int128 elapsed = (Int128)timestamp - _lastTimestamp;
        _lastTimestamp = timestamp;
        double elapsedSeconds = (double)elapsed / TimestampFrequency;
        if (IsPaused) return new(0, 0, elapsedSeconds, 0, 0);
        Int128 addedCredit = elapsed * TickHz, candidate = _credit + addedCredit;
        Int128 discarded = candidate > _maximumCredit ? candidate - _maximumCredit : 0;
        _credit = candidate - discarded; _discardedCredit += discarded;
        return new(PendingStepCount, InterpolationAlpha, elapsedSeconds, Seconds(addedCredit - discarded), Seconds(discarded));
    }
    private void CheckRate(int simulationTickHz)
    {
        EnsureNotUpdating();
        if (simulationTickHz != TickHz) throw new ArgumentException("FIXED_STEP_RATE_MISMATCH", nameof(simulationTickHz));
    }
    public void ConsumeStep() => ConsumeSteps(1);
    public void ConsumeSteps(int count)
    {
        EnsureNotUpdating();
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        Int128 consumedCredit = (Int128)TimestampFrequency * count;
        // Preserve the original Development facade's diagnostics.
        if (IsPaused || _credit < consumedCredit) throw new InvalidOperationException("DEVELOPMENT_FIXED_STEP_NOT_DUE");
        _credit -= consumedCredit;
    }
    /// <summary>Starts a new host epoch, clearing wall-time debt and discard diagnostics.</summary>
    public void Reset(long timestamp, bool paused = false)
    {
        EnsureNotUpdating();
        if (timestamp < 0) throw new ArgumentOutOfRangeException(nameof(timestamp));
        _lastTimestamp = timestamp; _anchored = true; _credit = _discardedCredit = 0; IsPaused = paused;
    }
    public void Pause(long timestamp)
    { EnsureNotUpdating(); Rebase(timestamp); IsPaused = true; }
    public void Resume(long timestamp)
    { EnsureNotUpdating(); Rebase(timestamp); IsPaused = false; }
    private void Rebase(long timestamp)
    { ValidateTimestamp(timestamp); _lastTimestamp = timestamp; _anchored = true; _credit = 0; }
    private void ValidateTimestamp(long timestamp)
    {
        if (timestamp < 0) throw new ArgumentOutOfRangeException(nameof(timestamp));
        if (_anchored && timestamp < _lastTimestamp)
            throw new ArgumentOutOfRangeException(nameof(timestamp), "DEVELOPMENT_FIXED_STEP_CLOCK_REVERSED");
    }
    private void EnsureNotUpdating()
    { if (_updating) throw new InvalidOperationException("FIXED_STEP_REENTRANT_MUTATION"); }
    private double Seconds(Int128 credit) => (double)credit / TimestampFrequency / TickHz;
}
