using System.Runtime.CompilerServices;
using System.Text;

[assembly: InternalsVisibleTo("Engine.Physics.Session")]

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // The flat writer performs the same complete validation as SaveScale while
    // counting the exact encoded bytes. Old nested codecs retain eager validation
    // until each wrapper can share its payload writer and child-length contract.
    internal int MeasureSnapshotLength()
    {
        if (!ScaleProfileEnabled || _discreteJointPosition64Enabled)
        { int eagerLength = Save().Length; LastSnapshotLengthReused = false; return eagerLength; }
        if (TryIdleSnapshotLength(out int reusedLength)) return reusedLength;
        using var stream = new SnapshotCountingStream(ScaleSnapshotByteCapacity - 32); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        WriteScalePayload(writer); writer.Flush(); long length = stream.Length + 32;
        if (length > ScaleSnapshotByteCapacity) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH");
        int measuredLength = checked((int)length);
        RememberIdleSnapshotLength(measuredLength);
        return measuredLength;
    }
}

/// <summary>Counts bytes through the real codec writer without retaining its output.</summary>
internal sealed class SnapshotCountingStream(long maximum = long.MaxValue) : Stream
{
    private long _length;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _length;
    public override long Position { get => _length; set => throw new NotSupportedException(); }
    public void Advance(long count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        _length = checked(_length + count);
        if (_length > maximum) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH");
    }
    public override void Flush() { }
    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0 || count < 0 || offset > buffer.Length - count) throw new ArgumentOutOfRangeException(nameof(count));
        Advance(count);
    }
    public override void Write(ReadOnlySpan<byte> buffer) => Advance(buffer.Length);
    public override void WriteByte(byte value) => Advance(1);
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

internal sealed class ScaleSnapshotBudgetStream(int maximum) : MemoryStream
{
    private void Check(int count)
    { if (count < 0 || Position > maximum - (long)count) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH"); }
    public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
    public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
    public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
}
