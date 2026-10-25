using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay.Scene;

public enum TweenLoopMode { Restart, PingPong }
public enum TweenPlaybackState { Playing, Paused, Completed, Cancelled }

public sealed record TweenSettings
{
    public const double MaximumElapsedSeconds = 1_000_000_000;
    public double Duration { get; init; } = 1;
    public double Delay { get; init; }
    /// <summary>Number of traversals. Zero repeats indefinitely within MaximumElapsedSeconds.</summary>
    public int Iterations { get; init; } = 1;
    public TweenLoopMode Loop { get; init; }
    public TweenEase Ease { get; init; }
    public bool Reverse { get; init; }
    public bool AutoPlay { get; init; } = true;
    internal void Validate()
    {
        if (!double.IsFinite(Duration) || Duration < .000001 || Duration > MaximumElapsedSeconds || !double.IsFinite(Delay) || Delay < 0 || Delay > MaximumElapsedSeconds
            || Iterations < 0 || Iterations > 1_000_000 || !Enum.IsDefined(Loop) || !Enum.IsDefined(Ease)
            || Iterations > 0 && Delay + Duration * Iterations > MaximumElapsedSeconds) throw new GameException("TWEEN_SETTINGS");
    }
    internal byte[] Signature()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(Duration); writer.Write(Delay); writer.Write(Iterations); writer.Write((int)Loop); writer.Write((int)Ease); writer.Write(Reverse); writer.Write(AutoPlay);
        writer.Flush(); return SHA256.HashData(stream.ToArray());
    }
}

/// <summary>Completion/cycle edges belong to this operation only; Save/Restore/Seek do not replay events.</summary>
public sealed record TweenFrame(double ElapsedSeconds, double NormalizedTime, float Value, long CycleIndex, bool Reversed,
    bool Waiting, TweenPlaybackState State, long CyclesCrossed = 0, bool JustCompleted = false);

/// <summary>Explicit presentation clock. The host chooses scaled/unscaled dt and applies sampled values to current targets.</summary>
public sealed partial class TweenPlayer
{
    private readonly TweenSettings settings;
    private readonly byte[] signature;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private double elapsed;
    private TweenPlaybackState state;
    private TweenFrame frame;
    public TweenFrame Frame => Volatile.Read(ref frame);
    public TweenPlayer(TweenSettings? settings = null)
    {
        this.settings = settings ?? new(); this.settings.Validate(); signature = this.settings.Signature();
        state = this.settings.AutoPlay ? TweenPlaybackState.Playing : TweenPlaybackState.Paused; frame = Sample(0, state);
    }
    public TweenFrame Advance(double deltaSeconds)
    {
        Outside();
        if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0 || deltaSeconds > TweenSettings.MaximumElapsedSeconds) throw new GameException("TWEEN_DELTA_TIME");
        if (state != TweenPlaybackState.Playing) return Publish(elapsed, state);
        double next = elapsed + deltaSeconds;
        if (settings.Iterations > 0) next = Math.Min(next, End);
        if (!double.IsFinite(next) || next > TweenSettings.MaximumElapsedSeconds) throw new GameException("TWEEN_TIME_BOUNDS");
        bool complete = settings.Iterations > 0 && next == End;
        var candidate = Sample(next, complete ? TweenPlaybackState.Completed : state) with
        { CyclesCrossed = CompletedCycles(next) - CompletedCycles(elapsed), JustCompleted = complete };
        elapsed = next; state = candidate.State; Volatile.Write(ref frame, candidate); return candidate;
    }
    public TweenFrame Seek(double elapsedSeconds)
    {
        Outside();
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0 || elapsedSeconds > TweenSettings.MaximumElapsedSeconds) throw new GameException("TWEEN_TIME_BOUNDS");
        double next = settings.Iterations == 0 ? elapsedSeconds : Math.Min(elapsedSeconds, End);
        var nextState = settings.Iterations > 0 && next == End ? TweenPlaybackState.Completed
            : state == TweenPlaybackState.Playing ? state : TweenPlaybackState.Paused;
        return Publish(next, nextState);
    }
    public TweenFrame Pause() { Outside(); return Publish(elapsed, state == TweenPlaybackState.Playing ? TweenPlaybackState.Paused : state); }
    public TweenFrame Play() { Outside(); return state is TweenPlaybackState.Completed or TweenPlaybackState.Cancelled ? Publish(0, TweenPlaybackState.Playing) : Publish(elapsed, TweenPlaybackState.Playing); }
    public TweenFrame Restart() { Outside(); return Publish(0, TweenPlaybackState.Playing); }
    public TweenFrame Cancel() { Outside(); return Publish(elapsed, TweenPlaybackState.Cancelled); }
    /// <summary>Pure absolute sampling; does not advance the player or produce edges.</summary>
    public TweenFrame SampleAt(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0 || elapsedSeconds > TweenSettings.MaximumElapsedSeconds) throw new GameException("TWEEN_TIME_BOUNDS");
        double next = settings.Iterations == 0 ? elapsedSeconds : Math.Min(elapsedSeconds, End);
        return Sample(next, settings.Iterations > 0 && next == End ? TweenPlaybackState.Completed : TweenPlaybackState.Paused);
    }
    private double End => settings.Delay + settings.Duration * settings.Iterations;
    private long CompletedCycles(double time)
    {
        if (settings.Iterations > 0 && time >= End) return settings.Iterations;
        return (long)Math.Floor(Math.Max(0, time - settings.Delay) / settings.Duration);
    }
    private TweenFrame Sample(double time, TweenPlaybackState status)
    {
        bool ended = settings.Iterations > 0 && time >= End;
        double active = Math.Max(0, time - settings.Delay), traversal = active / settings.Duration;
        long cycle = ended ? settings.Iterations - 1 : (long)Math.Floor(traversal);
        double t = ended ? 1 : Math.Clamp(traversal - cycle, 0, 1);
        bool reverse = settings.Reverse ^ (settings.Loop == TweenLoopMode.PingPong && (cycle & 1) != 0);
        if (reverse) t = 1 - t;
        return new(time, t, TweenEasing.Evaluate(settings.Ease, t), cycle, reverse, time < settings.Delay, status);
    }
    private TweenFrame Publish(double time, TweenPlaybackState status)
    { var candidate = Sample(time, status); elapsed = time; state = status; Volatile.Write(ref frame, candidate); return candidate; }
    private void Outside()
    { if (Environment.CurrentManagedThreadId != thread) throw new GameException("TWEEN_THREAD"); }
}
