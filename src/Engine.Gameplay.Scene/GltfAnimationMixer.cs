using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using Engine.Assets;
using Engine.Gameplay;

namespace Engine.Gameplay.Scene;

public sealed record GltfAnimationMarker(int ClipIndex, double Seconds, string Name, int Value = 0);
public sealed record GltfAnimationEvent(int ClipIndex, long CycleIndex, bool Reversed, double ClipSeconds, string Name, int Value, float Weight);
public sealed record GltfAnimationMixFrame(int ClipIndex, GltfAnimationFrame Primary, int? IncomingClipIndex,
    GltfAnimationFrame? Incoming, float Weight, bool Paused, ReadOnlyCollection<GltfAnimationEvent> Events);

/// <summary>Two advancing voices, local TRS crossfade and bounded presentation events. Single writer; explicit Apply.</summary>
public sealed partial class GltfAnimationMixer
{
    private readonly GltfSceneAsset asset;
    private readonly GltfAnimationSettings settings;
    private readonly GltfAnimationMarker[] markers;
    private readonly int capacity, thread = Environment.CurrentManagedThreadId;
    private readonly byte[] signature;
    private GltfAnimationPlayer primary;
    private GltfAnimationPlayer? incoming;
    private int clip, incomingClip = -1;
    private double duration, elapsed;
    private bool paused;
    private GltfAnimationMixFrame frame;
    public GltfAnimationMixFrame Frame => Volatile.Read(ref frame);
    internal GltfAnimationSettings PrimaryPlayback => primary.Settings;
    internal GltfAnimationSettings? IncomingPlayback => incoming?.Settings;
    public GltfAnimationMixer(GltfSceneAsset asset, int initialClip = 0, GltfAnimationSettings? settings = null,
        IEnumerable<GltfAnimationMarker>? events = null, int eventCapacity = 256)
    {
        ArgumentNullException.ThrowIfNull(asset); this.asset = asset; this.settings = settings ?? new();
        if (eventCapacity is < 1 or > 4096) throw new GameException("ANIMATION_EVENT_CAPACITY"); capacity = eventCapacity;
        primary = new(asset, initialClip, this.settings); clip = initialClip; paused = !this.settings.AutoPlay;
        markers = events?.Take(1025).ToArray() ?? [];
        if (markers.Length > 1024 || markers.Any(m => m is null || m.ClipIndex < 0 || m.ClipIndex >= asset.Animations.Count
            || !double.IsFinite(m.Seconds) || m.Seconds < 0 || m.Seconds > asset.Animations[m.ClipIndex].Duration
            || string.IsNullOrWhiteSpace(m.Name) || Encoding.UTF8.GetByteCount(m.Name) > 128)) throw new GameException("ANIMATION_EVENT_DEFINITION");
        using var bytes = new MemoryStream(); using var w = new BinaryWriter(bytes);
        w.Write(new TweenSettings { Duration = 1, Iterations = this.settings.Iterations, Loop = this.settings.Loop,
            Reverse = this.settings.Reverse, AutoPlay = this.settings.AutoPlay }.Signature()); w.Write(capacity); w.Write(markers.Length);
        foreach (var m in markers) { w.Write(m.ClipIndex); w.Write(m.Seconds); w.Write(m.Name); w.Write(m.Value); }
        w.Flush(); signature = SHA256.HashData(bytes.ToArray()); frame = MakeFrame([]);
    }
    public GltfAnimationMixFrame Crossfade(int targetClip, double seconds, double startSeconds = 0)
        => CrossfadeWithPlayback(targetClip, seconds, settings with { Speed = primary.Frame.Speed }, startSeconds);
    /// <summary>Use distinct loop/speed settings for the incoming voice. Existing overload retains its shared settings.</summary>
    public GltfAnimationMixFrame CrossfadeWithPlayback(int targetClip, double seconds, GltfAnimationSettings playback, double startSeconds = 0)
    {
        Outside(); ArgumentNullException.ThrowIfNull(playback);
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > TweenSettings.MaximumElapsedSeconds) throw new GameException("ANIMATION_FADE_DURATION");
        if (incoming is not null && seconds > 0) throw new GameException("ANIMATION_FADE_BUSY");
        var candidate = new GltfAnimationPlayer(asset, targetClip, playback);
        candidate.Seek(startSeconds); if (paused) candidate.Pause(); else if (candidate.Frame.Clock.State == TweenPlaybackState.Paused) candidate.Play();
        if (seconds == 0) { primary = candidate; clip = targetClip; incoming = null; incomingClip = -1; duration = elapsed = 0; }
        else { incoming = candidate; incomingClip = targetClip; duration = seconds; elapsed = 0; }
        return Publish([]);
    }
    public GltfAnimationMixFrame Advance(double deltaSeconds)
    {
        Outside(); if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0 || deltaSeconds > TweenSettings.MaximumElapsedSeconds) throw new GameException("ANIMATION_DELTA_TIME");
        if (paused || deltaSeconds == 0) return Publish([]);
        // Stage clocks and all events. Overflow or an invalid clock leaves the entire accepted state intact.
        var nextPrimary = Copy(primary, clip); var nextIncoming = incoming is null ? null : Copy(incoming, incomingClip);
        double outgoingDt = incoming is null ? deltaSeconds : Math.Min(deltaSeconds, duration - elapsed);
        nextPrimary.Advance(outgoingDt); nextIncoming?.Advance(deltaSeconds);
        var found = new List<(double Offset, int Voice, int Marker, GltfAnimationEvent Event)>();
        Collect(primary, nextPrimary, clip, 0, found); if (incoming is not null) Collect(incoming, nextIncoming!, incomingClip, 1, found);
        var events = found.OrderBy(e => e.Offset).ThenBy(e => e.Voice).ThenBy(e => e.Event.CycleIndex).ThenBy(e => e.Marker).Select(e => e.Event).ToArray();
        primary = nextPrimary; incoming = nextIncoming;
        if (incoming is not null)
        {
            elapsed = Math.Min(duration, elapsed + deltaSeconds);
            if (elapsed == duration) { primary = incoming; clip = incomingClip; incoming = null; incomingClip = -1; duration = elapsed = 0; }
        }
        return Publish(events);
    }
    public GltfAnimationMixFrame Pause() { Outside(); primary.Pause(); incoming?.Pause(); paused = true; return Publish([]); }
    public GltfAnimationMixFrame Play() { Outside(); primary.Play(); incoming?.Play(); paused = false; return Publish([]); }
    internal GltfAnimationMixFrame ResumeClocks()
    {
        Outside(); if (primary.Frame.Clock.State == TweenPlaybackState.Paused) primary.Play();
        if (incoming?.Frame.Clock.State == TweenPlaybackState.Paused) incoming.Play(); paused = false; return Publish([]);
    }
    public GltfAnimationMixFrame SetSpeed(double speed)
    {
        Outside(); var a = Copy(primary, clip); var b = incoming is null ? null : Copy(incoming, incomingClip); a.SetSpeed(speed); b?.SetSpeed(speed);
        primary = a; incoming = b; return Publish([]);
    }
    /// <summary>Silent absolute seek of the single active voice; reject while a fade is active.</summary>
    public GltfAnimationMixFrame Seek(double seconds)
    { Outside(); if (incoming is not null) throw new GameException("ANIMATION_FADE_BUSY"); var next = Copy(primary, clip); next.Seek(seconds); primary = next; return Publish([]); }
    public SceneGraph CreatePose()
    {
        Outside(); return incoming is null ? asset.SampleAnimation(clip, primary.Frame.ClipSeconds)
            : asset.BlendAnimations(clip, primary.Frame.ClipSeconds, incomingClip, incoming.Frame.ClipSeconds, Frame.Weight);
    }
    public void Apply(GltfAnimatedInstance instance)
    {
        Outside(); ArgumentNullException.ThrowIfNull(instance); if (instance.Asset.ContentSha256 != asset.ContentSha256) throw new GameException("ANIMATION_ASSET");
        instance.ApplyPose(CreatePose());
    }
    private GltfAnimationPlayer Copy(GltfAnimationPlayer player, int index)
    { var next = new GltfAnimationPlayer(asset, index, player.Settings); next.Restore(player.Save()); return next; }
    private GltfAnimationMixFrame MakeFrame(GltfAnimationEvent[] events) => new(clip, primary.Frame, incoming is null ? null : incomingClip,
        incoming?.Frame, incoming is null ? 0 : (float)Math.Clamp(elapsed / duration, 0, 1), paused, Array.AsReadOnly(events));
    private GltfAnimationMixFrame Publish(GltfAnimationEvent[] events) { var next = MakeFrame(events); Volatile.Write(ref frame, next); return next; }
    private void Outside() { if (Environment.CurrentManagedThreadId != thread) throw new GameException("ANIMATION_THREAD"); }
}
