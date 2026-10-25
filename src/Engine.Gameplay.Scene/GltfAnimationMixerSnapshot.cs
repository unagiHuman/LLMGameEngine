using System.Security.Cryptography;

namespace Engine.Gameplay.Scene;

public sealed partial class GltfAnimationMixer
{
    public byte[] Save()
    {
        Outside(); using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
        bool extended = !SameClock(primary.Settings, settings) || incoming is not null && !SameClock(incoming.Settings, settings);
        w.Write(extended ? "SKELM002"u8 : "SKELM001"u8); w.Write(Convert.FromHexString(asset.ContentSha256)); w.Write(signature);
        w.Write(clip); w.Write(incomingClip); w.Write(duration); w.Write(elapsed); w.Write(paused);
        if (extended) WritePlayback(w, primary); w.Write(primary.Save());
        if (incoming is not null) { if (extended) WritePlayback(w, incoming); w.Write(incoming.Save()); } w.Flush(); byte[] payload = stream.ToArray();
        return [..payload, ..SHA256.HashData(payload)];
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); if (bytes.Length is not (329 or 529 or 347 or 565)) throw new GameException("ANIMATION_MIX_SNAPSHOT_BOUNDS");
        bool extended = bytes[..8].SequenceEqual("SKELM002"u8);
        if (!extended && !bytes[..8].SequenceEqual("SKELM001"u8)) throw new GameException("ANIMATION_MIX_SNAPSHOT_VERSION");
        var payload = bytes[..^32]; if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(payload), bytes[^32..])) throw new GameException("ANIMATION_MIX_SNAPSHOT_HASH");
        if (!bytes.Slice(8, 32).SequenceEqual(Convert.FromHexString(asset.ContentSha256))) throw new GameException("ANIMATION_MIX_SNAPSHOT_ASSET");
        if (!bytes.Slice(40, 32).SequenceEqual(signature)) throw new GameException("ANIMATION_MIX_SNAPSHOT_SETTINGS");
        using var r = new BinaryReader(new MemoryStream(payload[72..].ToArray(), false)); int nextClip = r.ReadInt32(), nextIndex = r.ReadInt32();
        double nextDuration = r.ReadDouble(), nextElapsed = r.ReadDouble(); byte pausedByte = r.ReadByte();
        if (nextClip < 0 || nextClip >= asset.Animations.Count || nextIndex < -1 || nextIndex >= asset.Animations.Count || pausedByte > 1
            || !double.IsFinite(nextDuration) || !double.IsFinite(nextElapsed) || nextElapsed < 0 || nextDuration < 0 || nextDuration > TweenSettings.MaximumElapsedSeconds
            || (nextIndex == -1 ? nextDuration != 0 || nextElapsed != 0 || bytes.Length != (extended ? 347 : 329) : nextElapsed >= nextDuration || bytes.Length != (extended ? 565 : 529))) throw new GameException("ANIMATION_MIX_SNAPSHOT_FORMAT");
        var a = new GltfAnimationPlayer(asset, nextClip, extended ? ReadPlayback(r) : settings); a.Restore(r.ReadBytes(200));
        GltfAnimationPlayer? b = null; if (nextIndex >= 0) { b = new(asset, nextIndex, extended ? ReadPlayback(r) : settings); b.Restore(r.ReadBytes(200)); }
        bool nextPaused = pausedByte == 1;
        if (nextPaused && (a.Frame.Clock.State == TweenPlaybackState.Playing || b?.Frame.Clock.State == TweenPlaybackState.Playing)) throw new GameException("ANIMATION_MIX_SNAPSHOT_FORMAT");
        primary = a; incoming = b; clip = nextClip; incomingClip = nextIndex; duration = nextDuration; elapsed = nextElapsed; paused = nextPaused; Publish([]);
    }
    internal static bool SameClock(GltfAnimationSettings a, GltfAnimationSettings b)
        => a.Iterations == b.Iterations && a.Loop == b.Loop && a.Reverse == b.Reverse && a.AutoPlay == b.AutoPlay;
    private static void WritePlayback(BinaryWriter w, GltfAnimationPlayer player)
    { var p = player.Settings; w.Write(player.Frame.Speed); w.Write(p.Iterations); w.Write((int)p.Loop); w.Write(p.Reverse); w.Write(p.AutoPlay); }
    private static GltfAnimationSettings ReadPlayback(BinaryReader r)
    {
        double speed = r.ReadDouble(); int iterations = r.ReadInt32(); var loop = (TweenLoopMode)r.ReadInt32(); byte reverse = r.ReadByte(), auto = r.ReadByte();
        if (reverse > 1 || auto > 1) throw new GameException("ANIMATION_MIX_SNAPSHOT_FORMAT");
        return new() { Speed = speed, Iterations = iterations, Loop = loop, Reverse = reverse == 1, AutoPlay = auto == 1 };
    }
}
