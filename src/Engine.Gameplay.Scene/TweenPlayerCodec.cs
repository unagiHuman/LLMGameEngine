using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay.Scene;

public sealed partial class TweenPlayer
{
    /// <summary>Clock/state only; curve, endpoints, target, and other game owners have separate lifetimes.</summary>
    public byte[] Save()
    {
        Outside(); using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("TWEEN001"u8); writer.Write(signature); writer.Write(elapsed); writer.Write((int)state); writer.Flush();
        byte[] payload = stream.ToArray(); return [..payload, ..SHA256.HashData(payload)];
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside();
        if (bytes.Length != 84) throw new GameException("TWEEN_SNAPSHOT_BOUNDS");
        if (!bytes[..8].SequenceEqual("TWEEN001"u8)) throw new GameException("TWEEN_SNAPSHOT_VERSION");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..52]), bytes[52..])) throw new GameException("TWEEN_SNAPSHOT_HASH");
        if (!bytes.Slice(8, 32).SequenceEqual(signature)) throw new GameException("TWEEN_SNAPSHOT_SETTINGS");
        using var stream = new MemoryStream(bytes.Slice(40, 12).ToArray(), false); using var reader = new BinaryReader(stream);
        double next = reader.ReadDouble(); var nextState = (TweenPlaybackState)reader.ReadInt32();
        if (!double.IsFinite(next) || next < 0 || next > TweenSettings.MaximumElapsedSeconds || !Enum.IsDefined(nextState)
            || settings.Iterations > 0 && next > End || nextState == TweenPlaybackState.Completed && (settings.Iterations == 0 || next != End)
            || settings.Iterations > 0 && next == End && nextState is TweenPlaybackState.Playing or TweenPlaybackState.Paused)
            throw new GameException("TWEEN_SNAPSHOT_FORMAT");
        Publish(next, nextState);
    }
}
