using Engine.Core.Timing;

namespace Engine.Development;

/// <summary>Compatibility frame; scheduling diagnostics are never saved simulation state.</summary>
public readonly record struct DevelopmentFixedStepFrame(int StepCount, double InterpolationAlpha,
    double ElapsedSeconds, double CappedElapsedSeconds, double DiscardedElapsedSeconds);

/// <summary>Development facade over the engine's common fixed-update owner.</summary>
public sealed class DevelopmentFixedStepLoop
{
    public const int DefaultTickHz = FixedStepLoop.DefaultTickHz;
    private readonly FixedStepLoop loop;
    public DevelopmentFixedStepLoop() => loop = new();
    public DevelopmentFixedStepLoop(long timestampFrequency, int tickHz = DefaultTickHz, int maximumCatchUpSteps = 8)
        => loop = new(timestampFrequency, tickHz, maximumCatchUpSteps);
    public long TimestampFrequency => loop.TimestampFrequency;
    public int TickHz => loop.TickHz;
    public int MaximumCatchUpSteps => loop.MaximumCatchUpSteps;
    public double FixedDeltaSeconds => loop.FixedDeltaSeconds;
    public bool IsPaused => loop.IsPaused;
    public int PendingStepCount => loop.PendingStepCount;
    public double InterpolationAlpha => loop.InterpolationAlpha;
    public double TotalDiscardedElapsedSeconds => loop.TotalDiscardedElapsedSeconds;
    public DevelopmentFixedStepFrame Advance(long timestamp) => Frame(loop.Advance(timestamp));
    public DevelopmentFixedStepFrame Advance(long timestamp, Action fixedUpdate) => Frame(loop.Advance(timestamp, fixedUpdate));
    public DevelopmentFixedStepFrame Advance(long timestamp, Func<bool> tryFixedUpdate) => Frame(loop.Advance(timestamp, tryFixedUpdate));
    public DevelopmentFixedStepFrame Advance(long timestamp, int simulationTickHz, Action fixedUpdate)
        => Frame(loop.Advance(timestamp, simulationTickHz, fixedUpdate));
    public DevelopmentFixedStepFrame Advance(long timestamp, int simulationTickHz, Func<bool> tryFixedUpdate)
        => Frame(loop.Advance(timestamp, simulationTickHz, tryFixedUpdate));
    public void ConsumeStep() => loop.ConsumeStep();
    public void ConsumeSteps(int count) => loop.ConsumeSteps(count);
    public void Reset(long timestamp, bool paused = false) => loop.Reset(timestamp, paused);
    public void Pause(long timestamp) => loop.Pause(timestamp);
    public void Resume(long timestamp) => loop.Resume(timestamp);
    private static DevelopmentFixedStepFrame Frame(FixedStepFrame frame) => new(frame.StepCount, frame.InterpolationAlpha,
        frame.ElapsedSeconds, frame.CappedElapsedSeconds, frame.DiscardedElapsedSeconds);
}
