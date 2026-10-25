using System.Security.Cryptography;

namespace Engine.Gameplay.Scene;

public sealed partial class SpriteFlipbookPlayer
{
    public byte[] Save()
    {
        Outside();using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);writer.Write("FLIPB001"u8);writer.Write(clipHash);writer.Write(settingsHash);writer.Write(speed);
        byte[] state=clock.Save();writer.Write(state.Length);writer.Write(state);writer.Flush();byte[] payload=stream.ToArray();return [..payload,..SHA256.HashData(payload)];
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside();if(bytes.Length!=200)throw new GameException("FLIPBOOK_SNAPSHOT_BOUNDS");
        if(!bytes[..8].SequenceEqual("FLIPB001"u8))throw new GameException("FLIPBOOK_SNAPSHOT_VERSION");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..168]),bytes[168..]))throw new GameException("FLIPBOOK_SNAPSHOT_HASH");
        if(!bytes.Slice(8,32).SequenceEqual(clipHash))throw new GameException("FLIPBOOK_SNAPSHOT_CLIP");if(!bytes.Slice(40,32).SequenceEqual(settingsHash))throw new GameException("FLIPBOOK_SNAPSHOT_SETTINGS");
        using var reader=new BinaryReader(new MemoryStream(bytes.Slice(72,96).ToArray(),false));double nextSpeed=reader.ReadDouble();Speed(nextSpeed);
        int length=reader.ReadInt32();if(length!=84)throw new GameException("FLIPBOOK_SNAPSHOT_FORMAT");
        var candidate=new TweenPlayer(clockSettings);candidate.Restore(reader.ReadBytes(length));var next=Sample(candidate.Frame,nextSpeed);
        clock=candidate;speed=nextSpeed;Volatile.Write(ref frame,next);
    }
}
