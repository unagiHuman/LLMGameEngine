using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Gameplay;
using Engine.Physics.Session;

namespace Engine.Gameplay.Scene;

public sealed partial class Physics2DScene
{
    private const int MaximumSnapshotBytes=16*1024*1024;
    public byte[] Save()
    {
        Outside();var nested=session.Save();if(nested.Length>MaximumSnapshotBytes-44)throw new GameException("PHYSICS2D_SNAPSHOT_CAPACITY");
        var bytes=new byte[nested.Length+44];"PHYS2D01"u8.CopyTo(bytes);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8),nested.Length);nested.CopyTo(bytes,12);SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).CopyTo(bytes,bytes.Length-32);return bytes;
    }
    public static Physics2DScene Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <44 or >MaximumSnapshotBytes||!bytes[..8].SequenceEqual("PHYS2D01"u8)||BinaryPrimitives.ReadInt32LittleEndian(bytes[8..])!=bytes.Length-44||!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw new GameException("PHYSICS2D_SNAPSHOT");
        return new(MutableControllerSession.Load(bytes.Slice(12,bytes.Length-44)));
    }
    /// <summary>Load fully before swapping. Success invalidates every old facade handle; failures preserve the owner.</summary>
    public void Restore(ReadOnlySpan<byte> bytes)
    {Outside();var staged=Load(bytes);session=staged.session;view=staged.view;bodies=staged.bodies;owner=staged.owner;}
}
