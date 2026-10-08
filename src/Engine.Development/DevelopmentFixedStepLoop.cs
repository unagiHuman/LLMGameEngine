namespace Engine.Development;

/// <summary>
/// Host scheduling information. InterpolationAlpha is the fractional remainder after all
/// offered steps succeed; none of these values belong to saved simulation state.
/// </summary>
public readonly record struct DevelopmentFixedStepFrame(
    int StepCount,
    double InterpolationAlpha,
    double ElapsedSeconds,
    double CappedElapsedSeconds,
    double DiscardedElapsedSeconds);

/// <summary>
/// A bounded fixed timestep accumulator for a single host thread. The caller supplies
/// monotonic timestamps and runs its existing fixed-dt Step once per offered step.
/// No clock is read here, and elapsed wall time never changes the simulation timestep.
/// </summary>
public sealed class DevelopmentFixedStepLoop
{
    private readonly Int128 _maximumCredit;
    private Int128 _credit;
    private Int128 _discardedCredit;
    private long _lastTimestamp;
    private bool _anchored;

    public DevelopmentFixedStepLoop(long timestampFrequency,int tickHz,int maximumCatchUpSteps=8)
    {
        if(timestampFrequency<=0)throw new ArgumentOutOfRangeException(nameof(timestampFrequency));
        if(tickHz<=0)throw new ArgumentOutOfRangeException(nameof(tickHz));
        if(maximumCatchUpSteps<=0)throw new ArgumentOutOfRangeException(nameof(maximumCatchUpSteps));
        TimestampFrequency=timestampFrequency;
        TickHz=tickHz;
        MaximumCatchUpSteps=maximumCatchUpSteps;
        _maximumCredit=(Int128)timestampFrequency*maximumCatchUpSteps;
    }

    public long TimestampFrequency { get; }
    public int TickHz { get; }
    public int MaximumCatchUpSteps { get; }
    public bool IsPaused { get; private set; }
    public int PendingStepCount=>(int)(_credit/TimestampFrequency);
    public double InterpolationAlpha=>Math.Min((double)(_credit%TimestampFrequency)/TimestampFrequency,
        Math.BitDecrement(1d));
    public double TotalDiscardedElapsedSeconds=>Seconds(_discardedCredit);

    /// <summary>
    /// Adds wall time to the accumulator and offers zero or more fixed steps. The total
    /// outstanding credit is capped, including previous remainder; excess time is dropped
    /// rather than carried as unlimited debt. The first call only establishes the clock anchor.
    /// </summary>
    public DevelopmentFixedStepFrame Advance(long timestamp)
    {
        ValidateTimestamp(timestamp);
        if(!_anchored)
        {
            _lastTimestamp=timestamp;
            _anchored=true;
            return new(0,0,0,0,0);
        }
        Int128 elapsed=(Int128)timestamp-_lastTimestamp;
        _lastTimestamp=timestamp;
        double elapsedSeconds=(double)elapsed/TimestampFrequency;
        if(IsPaused)return new(0,0,elapsedSeconds,0,0);

        Int128 addedCredit=elapsed*TickHz;
        Int128 candidate=_credit+addedCredit;
        Int128 discarded=candidate>_maximumCredit?candidate-_maximumCredit:0;
        _credit=candidate-discarded;
        _discardedCredit+=discarded;
        return new(PendingStepCount,InterpolationAlpha,elapsedSeconds,
            Seconds(addedCredit-discarded),Seconds(discarded));
    }

    /// <summary>
    /// Acknowledges one successful simulation Step. Call after success, so a refused or
    /// failed Step does not consume time. A host can Pause to abandon the remaining debt.
    /// </summary>
    public void ConsumeStep()=>ConsumeSteps(1);

    /// <summary>Acknowledges an atomic successful batch of simulation Steps.</summary>
    public void ConsumeSteps(int count)
    {
        if(count<=0)throw new ArgumentOutOfRangeException(nameof(count));
        Int128 consumedCredit=(Int128)TimestampFrequency*count;
        if(IsPaused||_credit<consumedCredit)
            throw new InvalidOperationException("DEVELOPMENT_FIXED_STEP_NOT_DUE");
        _credit-=consumedCredit;
    }

    /// <summary>Starts a new host epoch without restoring any previous wall-time debt.</summary>
    public void Reset(long timestamp,bool paused=false)
    {
        if(timestamp<0)throw new ArgumentOutOfRangeException(nameof(timestamp));
        _lastTimestamp=timestamp;
        _anchored=true;
        _credit=0;
        _discardedCredit=0;
        IsPaused=paused;
    }

    /// <summary>Rebases the clock and clears credit; paused wall time is never accumulated.</summary>
    public void Pause(long timestamp)
    {
        Rebase(timestamp);
        IsPaused=true;
    }

    /// <summary>Rebases the clock and clears credit, so resuming starts without paused debt.</summary>
    public void Resume(long timestamp)
    {
        Rebase(timestamp);
        IsPaused=false;
    }

    private void Rebase(long timestamp)
    {
        ValidateTimestamp(timestamp);
        _lastTimestamp=timestamp;
        _anchored=true;
        _credit=0;
    }

    private void ValidateTimestamp(long timestamp)
    {
        if(timestamp<0)throw new ArgumentOutOfRangeException(nameof(timestamp));
        if(_anchored&&timestamp<_lastTimestamp)
            throw new ArgumentOutOfRangeException(nameof(timestamp),"DEVELOPMENT_FIXED_STEP_CLOCK_REVERSED");
    }

    private double Seconds(Int128 credit)=>(double)credit/TimestampFrequency/TickHz;
}
