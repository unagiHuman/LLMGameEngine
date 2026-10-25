using Engine.Assets;

namespace Engine.Gameplay.Scene;

public sealed record SpriteFlipbookSettings
{
    public double Speed {get;init;}=1;
    public double Delay {get;init;}
    public int Iterations {get;init;}
    public TweenLoopMode Loop {get;init;}
    public bool Reverse {get;init;}
    public bool AutoPlay {get;init;}=true;
}
public sealed record SpriteFlipbookFrame(int FrameIndex,SpriteAsset Sprite,double ClipSeconds,double Speed,TweenFrame Clock,bool FrameChanged=false);

/// <summary>Sprite sampling over the existing Tween clock. Applying a frame to a current sprite is an explicit separate operation.</summary>
public sealed partial class SpriteFlipbookPlayer
{
    private readonly SpriteFlipbookClip clip;
    private readonly TweenSettings clockSettings;
    private readonly byte[] clipHash,settingsHash;
    private readonly int thread=Environment.CurrentManagedThreadId;
    private TweenPlayer clock;
    private double speed;
    private SpriteFlipbookFrame frame;
    public SpriteFlipbookClip Clip=>clip;
    public SpriteFlipbookFrame Frame=>Volatile.Read(ref frame);
    public SpriteFlipbookPlayer(SpriteFlipbookClip clip,SpriteFlipbookSettings? settings=null)
    {
        ArgumentNullException.ThrowIfNull(clip);this.clip=clip;settings??=new();Speed(settings.Speed);speed=settings.Speed;
        clockSettings=new(){Duration=clip.Duration,Delay=settings.Delay,Iterations=settings.Iterations,Loop=settings.Loop,Reverse=settings.Reverse,AutoPlay=settings.AutoPlay,Ease=TweenEase.Linear};
        try{clock=new(clockSettings);}catch(GameException e)when(e.Code=="TWEEN_SETTINGS"){throw new GameException("FLIPBOOK_SETTINGS");}
        clipHash=Convert.FromHexString(clip.ContentSha256);settingsHash=clockSettings.Signature();frame=Sample(clock.Frame,speed);
    }
    public SpriteFlipbookFrame Advance(double deltaSeconds)
    {
        Outside();if(!double.IsFinite(deltaSeconds)||deltaSeconds<0||deltaSeconds>TweenSettings.MaximumElapsedSeconds)throw new GameException("FLIPBOOK_DELTA_TIME");
        double scaled=deltaSeconds*speed;if(!double.IsFinite(scaled)||scaled>TweenSettings.MaximumElapsedSeconds)throw new GameException("FLIPBOOK_TIME_BOUNDS");
        return Publish(clock.Advance(scaled));
    }
    public SpriteFlipbookFrame SetSpeed(double value)
    {
        Outside();Speed(value);var candidate=Sample(clock.Frame with{CyclesCrossed=0,JustCompleted=false},value);speed=value;Volatile.Write(ref frame,candidate);return candidate;
    }
    public SpriteFlipbookFrame Pause(){Outside();return Publish(clock.Pause());}
    public SpriteFlipbookFrame Play(){Outside();return Publish(clock.Play());}
    public SpriteFlipbookFrame Restart(){Outside();return Publish(clock.Restart());}
    public SpriteFlipbookFrame Cancel(){Outside();return Publish(clock.Cancel());}
    /// <summary>Absolute clock seconds including initial Delay, independent of the current speed. No skipped-frame events are replayed.</summary>
    public SpriteFlipbookFrame Seek(double elapsedSeconds){Outside();return Publish(clock.Seek(elapsedSeconds));}
    public SpriteFlipbookFrame SampleAt(double elapsedSeconds)=>Sample(clock.SampleAt(elapsedSeconds),Frame.Speed);
    public void Apply(SpriteScene scene,SpriteHandle target)
    {Outside();ArgumentNullException.ThrowIfNull(scene);scene.SetFrame(target,Frame.Sprite);}
    private SpriteFlipbookFrame Publish(TweenFrame value)
    {var candidate=Sample(value,speed);candidate=candidate with{FrameChanged=candidate.FrameIndex!=Frame.FrameIndex};Volatile.Write(ref frame,candidate);return candidate;}
    private SpriteFlipbookFrame Sample(TweenFrame value,double rate)
    {
        bool ended=clockSettings.Iterations>0&&value.ElapsedSeconds>=clockSettings.Delay+clip.Duration*clockSettings.Iterations;
        // Derive clip seconds directly from elapsed, not from the float eased value or a normalized multiply.
        double local=ended?clip.Duration:Math.Clamp(Math.Max(0,value.ElapsedSeconds-clockSettings.Delay)-value.CycleIndex*clip.Duration,0,clip.Duration);
        double seconds=value.Reversed?clip.Duration-local:local;int index=clip.FrameIndexAt(seconds,value.Reversed);
        return new(index,clip.Frames[index].Sprite,seconds,rate,value);
    }
    private static void Speed(double value){if(!double.IsFinite(value)||value<0||value>1e6)throw new GameException("FLIPBOOK_SPEED");}
    private void Outside(){if(Environment.CurrentManagedThreadId!=thread)throw new GameException("FLIPBOOK_THREAD");}
}
