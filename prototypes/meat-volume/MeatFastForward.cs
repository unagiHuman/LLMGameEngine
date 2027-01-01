namespace MeatVolumePrototype;

internal sealed partial class MeatFastForward
{
    internal bool Active { get; private set; }
    internal string? Reason { get; private set; }
    internal int Ticks { get; private set; } = 1;
    // Sparks, smoke and sound accents can follow the heat without replaying
    // several particle systems or producing a frame's worth of audio per tick.
    internal float Effects => Active ? Ticks : 1;
#if !WEB
    private int remaining;
    internal void Toggle()
    {
        Active = !Active;
        Ticks = Active ? 2 : 1;
        Reason = null;
    }
    internal void Cancel()
    {
        Ticks = 1;
        Active = false;
        Reason = null;
    }

    // Finish at most one heat interval per fire. A grate interval is split
    // across six ticks; the spit has its own coarser twenty-tick intervals.
    internal int Begin(MeatPole? pole, bool grate, float speed)
    {
        if (remaining > 0 && --remaining == 0) Reason = null;
        if (!Active) return Ticks = 1;
        int ticks = grate || pole is not { Occupied: true } ? 2 : 10;
        if (pole != null)
        {
            if (pole.Busy) return Ticks = 1;
            foreach (var load in pole.Loads)
                ticks = Math.Min(ticks, load.Heat.Batch(speed));
        }
        return Ticks = ticks;
    }

    internal void ObservePit(bool steaming, bool ready, bool hot, MeatEarthOven pit)
    {
        if (steaming && (!ready && pit.Ready || hot && !pit.Hot)) Cancel();
    }
    internal void Controls(bool enabled, bool atFire)
    {
        if (Active && (!enabled || !atFire)) Cancel();
    }
#endif

    internal bool AdvancePole(MeatPole pole, float speed)
    {
        bool attached = pole.Step(Ticks, out float sample);
        foreach (var load in pole.Loads)
        {
            if (!load.Prepared) continue;
            load.Heat.Step(speed, sample, Ticks);
            Observe(load.Card, true, pole.Auto);
        }
        return attached;
    }

#if !WEB
    // Remember crossings also while time is running normally. Pressing again
    // after "turn now" advances to the next event rather than repeating it.
    internal void Observe(MeatGauge.Lump meat, bool onSpit, bool turning)
    {
        var reading = meat.Reading;
        int marks = (!turning && reading.Turn ? 1 : 0) | (reading.Ready ? 2 : 0) | (reading.Dark ? 4 : 0);
        int crossed = marks & ~meat.Marks;
        meat.Marks = marks;
        if (!Active || crossed == 0) return;
        Active = false;
        Reason = (crossed & 4) != 0 ? "もうすぐ焦げる" :
                 (crossed & 2) != 0 ? "食べごろ" : onSpit ? "竿を回すころ" : "裏返しどき";
        remaining = 120;
    }
#endif
}
