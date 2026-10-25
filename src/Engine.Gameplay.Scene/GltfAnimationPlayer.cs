using System.Security.Cryptography;
using Engine.Assets;

namespace Engine.Gameplay.Scene;

public sealed record GltfAnimationSettings
{
    public double Speed { get; init; } = 1;
    public int Iterations { get; init; }
    public TweenLoopMode Loop { get; init; }
    public bool Reverse { get; init; }
    public bool AutoPlay { get; init; } = true;
}
public sealed record GltfAnimationFrame(double ClipSeconds, double Speed, TweenFrame Clock);

/// <summary>Explicit presentation playback over the shared Tween clock. Apply to an owned instance separately.</summary>
public sealed class GltfAnimationPlayer
{
    private readonly GltfSceneAsset asset;
    private readonly int clipIndex, thread = Environment.CurrentManagedThreadId;
    private readonly TweenSettings clockSettings;
    private readonly byte[] assetHash, settingsHash;
    private TweenPlayer clock;
    private double speed;
    private GltfAnimationFrame frame;
    internal GltfAnimationSettings Settings { get; }
    public GltfAnimationClip Clip => asset.Animations[clipIndex];
    public GltfAnimationFrame Frame => Volatile.Read(ref frame);
    public GltfAnimationPlayer(GltfSceneAsset asset, int clipIndex = 0, GltfAnimationSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (clipIndex < 0 || clipIndex >= asset.Animations.Count) throw new GameException("ANIMATION_CLIP");
        this.asset = asset; this.clipIndex = clipIndex; settings ??= new(); Settings = settings; Speed(settings.Speed); speed = settings.Speed;
        clockSettings = new() { Duration = Clip.Duration, Iterations = settings.Iterations, Loop = settings.Loop, Reverse = settings.Reverse, AutoPlay = settings.AutoPlay, Ease = TweenEase.Linear };
        clock = new(clockSettings); assetHash = Convert.FromHexString(asset.ContentSha256);
        using var bytes = new MemoryStream(); using var writer = new BinaryWriter(bytes); writer.Write(clockSettings.Signature()); writer.Write(clipIndex); writer.Flush(); settingsHash = SHA256.HashData(bytes.ToArray());
        frame = Sample(clock.Frame, speed);
    }
    public GltfAnimationFrame Advance(double deltaSeconds)
    {
        Outside(); if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0 || deltaSeconds > TweenSettings.MaximumElapsedSeconds) throw new GameException("ANIMATION_DELTA_TIME");
        double next = deltaSeconds * speed; if (!double.IsFinite(next) || next > TweenSettings.MaximumElapsedSeconds) throw new GameException("ANIMATION_TIME_BOUNDS");
        return Publish(clock.Advance(next));
    }
    public GltfAnimationFrame SetSpeed(double value)
    { Outside(); Speed(value); var next = Sample(clock.Frame with { JustCompleted = false, CyclesCrossed = 0 }, value); speed = value; Volatile.Write(ref frame, next); return next; }
    public GltfAnimationFrame Pause() { Outside(); return Publish(clock.Pause()); }
    public GltfAnimationFrame Play() { Outside(); return Publish(clock.Play()); }
    public GltfAnimationFrame Restart() { Outside(); return Publish(clock.Restart()); }
    public GltfAnimationFrame Cancel() { Outside(); return Publish(clock.Cancel()); }
    public GltfAnimationFrame Seek(double seconds) { Outside(); return Publish(clock.Seek(seconds)); }
    public void Apply(GltfAnimatedInstance instance)
    {
        Outside(); ArgumentNullException.ThrowIfNull(instance);
        if (instance.Asset.ContentSha256 != asset.ContentSha256) throw new GameException("ANIMATION_ASSET");
        instance.ApplyClip(clipIndex, Frame.ClipSeconds);
    }
    public byte[] Save()
    {
        Outside(); using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream); writer.Write("SKELP001"u8); writer.Write(assetHash); writer.Write(settingsHash); writer.Write(speed);
        byte[] state = clock.Save(); writer.Write(state.Length); writer.Write(state); writer.Flush(); byte[] payload = stream.ToArray(); return [..payload, ..SHA256.HashData(payload)];
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); if (bytes.Length != 200) throw new GameException("ANIMATION_SNAPSHOT_BOUNDS");
        if (!bytes[..8].SequenceEqual("SKELP001"u8)) throw new GameException("ANIMATION_SNAPSHOT_VERSION");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..168]), bytes[168..])) throw new GameException("ANIMATION_SNAPSHOT_HASH");
        if (!bytes.Slice(8, 32).SequenceEqual(assetHash)) throw new GameException("ANIMATION_SNAPSHOT_ASSET");
        if (!bytes.Slice(40, 32).SequenceEqual(settingsHash)) throw new GameException("ANIMATION_SNAPSHOT_SETTINGS");
        using var reader = new BinaryReader(new MemoryStream(bytes.Slice(72, 96).ToArray(), false)); double nextSpeed = reader.ReadDouble(); Speed(nextSpeed);
        if (reader.ReadInt32() != 84) throw new GameException("ANIMATION_SNAPSHOT_FORMAT");
        var candidate = new TweenPlayer(clockSettings); candidate.Restore(reader.ReadBytes(84)); var next = Sample(candidate.Frame, nextSpeed);
        clock = candidate; speed = nextSpeed; Volatile.Write(ref frame, next);
    }
    private GltfAnimationFrame Publish(TweenFrame value) { var next = Sample(value, speed); Volatile.Write(ref frame, next); return next; }
    private GltfAnimationFrame Sample(TweenFrame value, double rate)
    {
        bool ended = clockSettings.Iterations > 0 && value.ElapsedSeconds >= Clip.Duration * clockSettings.Iterations;
        double local = ended ? Clip.Duration : Math.Clamp(value.ElapsedSeconds - value.CycleIndex * Clip.Duration, 0, Clip.Duration);
        return new(value.Reversed ? Clip.Duration - local : local, rate, value);
    }
    private void Outside() { if (Environment.CurrentManagedThreadId != thread) throw new GameException("ANIMATION_THREAD"); }
    private static void Speed(double value) { if (!double.IsFinite(value) || value < 0 || value > 1e6) throw new GameException("ANIMATION_SPEED"); }
}
