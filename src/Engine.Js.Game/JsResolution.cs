namespace Engine.Js.Game;

/// <summary>Chooses the pixels a game draws per CSS pixel from the GPU time and the pace of its frames.
/// Fewer pixels only when frames are late and the GPU is what makes them late: a phone's GPU slows its clock when it has
/// little to do, so a long GPU time alone says nothing, and fewer pixels do not help a slow script.
/// More pixels again after a while with room to spare; each time that turns out too much, the next try waits twice as long.</summary>
public sealed class JsResolution
{
    private const int Steps = 12;
    private const double Window = 1, FirstPatience = 10, LongestPatience = 160;
    private readonly double least, most, frame;
    private double seconds, late, gpu, spare, patience = FirstPatience, sinceRaise = double.PositiveInfinity;
    private int frames;

    /// <param name="least">The fewest pixels per CSS pixel.</param>
    /// <param name="most">The most, and what it starts with.</param>
    /// <param name="frameSeconds">The time the display gives one frame.</param>
    public JsResolution(double least, double most, double frameSeconds = 1 / 60.0)
    {
        if (!(least > 0) || !(most >= least)) throw new ArgumentOutOfRangeException(nameof(least), $"JS_RESOLUTION_RANGE: 0 < least <= most (got {least} and {most})");
        if (!(frameSeconds > 0)) throw new ArgumentOutOfRangeException(nameof(frameSeconds));
        (this.least, this.most, frame) = (least, most, frameSeconds); Ratio = most;
    }

    /// <summary>Pixels per CSS pixel to draw with now.</summary>
    public double Ratio { get; private set; }

    /// <summary>One displayed frame: the seconds since the one before and the GPU milliseconds of a recent one. True: <see cref="Ratio"/> changed.</summary>
    public bool Frame(double interval, double gpuMilliseconds)
    {
        // A start, a pause, a load: not the pace of the game.
        if (interval <= 0 || interval > .25 || gpuMilliseconds <= 0) { Restart(); return false; }
        seconds += interval; frames++; gpu += gpuMilliseconds; sinceRaise += interval;
        // By how much each frame is late, so that a single long one among many does not count as a slow game.
        late += Math.Min(Math.Max(0, interval / frame - 1), 1);
        if (seconds < Window) return false;
        double load = gpu / frames / (frame * 1000), lateShare = late / frames, length = seconds; Restart();
        if (load > .8 && lateShare > .04)
        {
            spare = 0;
            if (sinceRaise < 20) patience = Math.Min(patience * 2, LongestPatience);
            // The GPU time follows the number of pixels at most: aim at a little under a frame, one step at least.
            return Set(Math.Min(Ratio - Step, Ratio * Math.Sqrt(.85 / load)));
        }
        double next = Math.Min(most, Ratio + Step) / Ratio;
        spare = lateShare < .02 && load * next * next < .8 ? spare + length : 0;
        if (Ratio >= most || spare < patience) return false;
        spare = 0; sinceRaise = 0; return Set(Ratio + Step);
    }

    private double Step => most / Steps;
    private void Restart() => (seconds, late, gpu, frames) = (0, 0, 0, 0);
    private bool Set(double wanted)
    {
        // Whole steps below the most, so that the same few sizes come back.
        double ratio = Math.Clamp(most - Math.Round((most - wanted) / Step) * Step, least, most);
        if (Math.Abs(ratio - Ratio) < 1e-9) return false;
        Ratio = ratio; return true;
    }
}
