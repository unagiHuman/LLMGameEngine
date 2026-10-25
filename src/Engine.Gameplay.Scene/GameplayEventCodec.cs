using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Gameplay.Scene;

public sealed partial class GameplayEventBatch
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public byte[] ToBytes()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("GEVENT01"u8); writer.Write(Tick); Text(Scope); writer.Write(Events.Count);
        foreach (var e in Events)
        { writer.Write((int)e.Category); Text(e.Name); Text(e.Phase); writer.Write(e.ValueRaw); writer.Write(e.SourceTick); Entity(e.Source); Entity(e.Target); }
        writer.Flush(); byte[] body = stream.ToArray(); if (body.Length + 32 > MaximumBytes) throw new GameException("EVENT_PAYLOAD_BOUNDS");
        return [.. body, .. SHA256.HashData(body)];
        void Text(string text) { byte[] bytes = Utf8.GetBytes(text); writer.Write(checked((ushort)bytes.Length)); writer.Write(bytes); }
        void Entity(GameplayEventEntity? entity)
        {
            writer.Write((byte)(entity is null ? 0 : 1)); if (entity is not { } e) return;
            writer.Write(Guid.Parse(e.Id.ToString()).ToByteArray()); writer.Write((byte)(e.Lifetime is null ? 0 : 1));
            if (e.Lifetime is { } h) { writer.Write(h.Index); writer.Write(h.Generation); }
        }
    }
    public static GameplayEventBatch FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 55 or > MaximumBytes) throw new GameException("EVENT_PAYLOAD_BOUNDS");
        if (!bytes[..8].SequenceEqual("GEVENT01"u8)) throw new GameException("EVENT_PAYLOAD_VERSION");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("EVENT_PAYLOAD_HASH");
        try
        {
            using var stream = new MemoryStream(bytes[..^32].ToArray(), false); using var reader = new BinaryReader(stream, Utf8);
            stream.Position = 8; long tick = reader.ReadInt64(); string scope = Text(); int count = reader.ReadInt32();
            if (count is < 0 or > MaximumEvents) throw new GameException("EVENT_CAPACITY");
            var events = new GameplayEvent[count];
            for (int i = 0; i < count; i++) events[i] = new((GameplayEventCategory)reader.ReadInt32(), Text(), Text(), reader.ReadInt64(), reader.ReadInt64(), Entity(), Entity());
            if (stream.Position != stream.Length) throw new GameException("EVENT_PAYLOAD_FORMAT");
            return new(tick, scope, events);
            string Text() { int length = reader.ReadUInt16(); if (length > 512) throw new GameException("EVENT_NAME"); return Utf8.GetString(Read(length)); }
            byte[] Read(int length) { var data = reader.ReadBytes(length); if (data.Length != length) throw new EndOfStreamException(); return data; }
            GameplayEventEntity? Entity()
            {
                int present = reader.ReadByte(); if (present == 0) return null; if (present != 1) throw new GameException("EVENT_PAYLOAD_FORMAT");
                var id = EntityId.Parse(new Guid(Read(16)).ToString("D")); int lifetime = reader.ReadByte();
                if (lifetime is not (0 or 1)) throw new GameException("EVENT_PAYLOAD_FORMAT");
                return new(id, lifetime == 0 ? null : new EcsEntityHandle(reader.ReadInt32(), reader.ReadUInt32()));
            }
        }
        catch (Exception e) when (e is EndOfStreamException or DecoderFallbackException or FormatException)
        { throw new GameException("EVENT_PAYLOAD_FORMAT"); }
    }
    public void Save(string path) => File.WriteAllBytes(path, ToBytes());
    public static GameplayEventBatch Load(string path)
    {
        using var stream = File.OpenRead(path); if (stream.Length > MaximumBytes) throw new GameException("EVENT_PAYLOAD_BOUNDS");
        byte[] bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes); return FromBytes(bytes);
    }
}
