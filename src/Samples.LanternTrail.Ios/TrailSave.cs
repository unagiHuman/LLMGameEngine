using System.Security.Cryptography;

namespace Samples.LanternTrail.Ios;

/// <summary>Everything a closed game needs to go on: the world, the clock, the best time and the sound switch.</summary>
internal sealed record TrailSave(byte[] World, long PlayTicks, long BestTicks, bool Muted)
{
    private static ReadOnlySpan<byte> Magic => "TRS1"u8;
    internal byte[] Encode()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(Magic); writer.Write(PlayTicks); writer.Write(BestTicks); writer.Write(Muted); writer.Write(World.Length); writer.Write(World); writer.Flush();
        byte[] body = stream.ToArray(); return [.. body, .. SHA256.HashData(body)];
    }
    /// <summary>Null when the file is not a whole, unchanged save.</summary>
    internal static TrailSave? Decode(byte[] bytes)
    {
        if (bytes.Length < 57 || !bytes.AsSpan(0, 4).SequenceEqual(Magic) || !SHA256.HashData(bytes.AsSpan(..^32)).AsSpan().SequenceEqual(bytes.AsSpan(^32..))) return null;
        using var reader = new BinaryReader(new MemoryStream(bytes, 4, bytes.Length - 36));
        long play = reader.ReadInt64(), best = reader.ReadInt64(); bool muted = reader.ReadBoolean(); int length = reader.ReadInt32();
        return length == bytes.Length - 57 && play >= 0 && best >= 0 ? new(reader.ReadBytes(length), play, best, muted) : null;
    }
}
