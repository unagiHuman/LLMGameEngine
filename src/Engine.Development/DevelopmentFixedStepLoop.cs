using Engine.Gameplay;

namespace Engine.Development;

public readonly record struct DevelopmentFixedStepFrame(int StepCount, double InterpolationAlpha,
    double ElapsedSeconds, double CappedElapsedSeconds, double DiscardedElapsedSeconds);

/// <summary>Compatible development adapter over the shared game host accumulator.</summary>
public sealed class DevelopmentFixedStepLoop
{
    private readonly GameFixedStepClock clock;
    public DevelopmentFixedStepLoop(long timestampFrequency, int tickHz, int maximumCatchUpSteps = 8)
        => clock = new(timestampFrequency, tickHz, maximumCatchUpSteps);
    public long TimestampFrequency => clock.TimestampFrequency;
    public int TickHz => clock.TickHz;
    public int MaximumCatchUpSteps => clock.MaximumCatchUpSteps;
    public bool IsPaused => clock.IsPaused;
    public int PendingStepCount => clock.PendingStepCount;
    public double InterpolationAlpha => clock.InterpolationAlpha;
    public double TotalDiscardedElapsedSeconds => clock.TotalDiscardedElapsedSeconds;
    public DevelopmentFixedStepFrame Advance(long timestamp)
    {
        try
        {
            var f = clock.Advance(timestamp);
            return new(f.StepCount, f.InterpolationAlpha, f.ElapsedSeconds, f.CappedElapsedSeconds, f.DiscardedElapsedSeconds);
        }
        catch (ArgumentOutOfRangeException e) when (e.Message.Contains("FIXED_STEP_CLOCK_REVERSED", StringComparison.Ordinal))
        { throw new ArgumentOutOfRangeException(nameof(timestamp), "DEVELOPMENT_FIXED_STEP_CLOCK_REVERSED"); }
    }
    public void ConsumeStep() => ConsumeSteps(1);
    public void ConsumeSteps(int count)
    {
        try { clock.ConsumeSteps(count); }
        catch (InvalidOperationException) { throw new InvalidOperationException("DEVELOPMENT_FIXED_STEP_NOT_DUE"); }
    }
    public void Reset(long timestamp, bool paused = false) => clock.Reset(timestamp, paused);
    public void Pause(long timestamp)
    {
        try { clock.Pause(timestamp); }
        catch (ArgumentOutOfRangeException e) when (e.Message.Contains("FIXED_STEP_CLOCK_REVERSED", StringComparison.Ordinal))
        { throw new ArgumentOutOfRangeException(nameof(timestamp), "DEVELOPMENT_FIXED_STEP_CLOCK_REVERSED"); }
    }
    public void Resume(long timestamp)
    {
        try { clock.Resume(timestamp); }
        catch (ArgumentOutOfRangeException e) when (e.Message.Contains("FIXED_STEP_CLOCK_REVERSED", StringComparison.Ordinal))
        { throw new ArgumentOutOfRangeException(nameof(timestamp), "DEVELOPMENT_FIXED_STEP_CLOCK_REVERSED"); }
    }
}
