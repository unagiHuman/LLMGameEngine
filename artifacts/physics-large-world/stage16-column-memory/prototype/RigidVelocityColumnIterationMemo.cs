namespace Engine.Physics;

// Contact-only column rows preserve all metadata and pose. Compare all six
// mutable raw columns and impulses exactly, including changes that cancel
// within an iteration. Only capacity is reused by the private Step owner.
internal sealed class RigidVelocityColumnIterationMemo(int bodies, int contacts)
{
    private readonly long[] _vx = new long[bodies], _vy = new long[bodies], _vz = new long[bodies];
    private readonly long[] _lx = new long[bodies], _ly = new long[bodies], _lz = new long[bodies];
    private readonly long[] _normal = new long[contacts];
    private readonly PhysicsVector3[] _tangent = new PhysicsVector3[contacts];
    internal void Begin(ReadOnlySpan<long> vx, ReadOnlySpan<long> vy, ReadOnlySpan<long> vz,
        ReadOnlySpan<long> lx, ReadOnlySpan<long> ly, ReadOnlySpan<long> lz,
        ReadOnlySpan<long> normal, ReadOnlySpan<PhysicsVector3> tangent)
    {
        if (vx.Length != _vx.Length || vy.Length != _vy.Length || vz.Length != _vz.Length
            || lx.Length != _lx.Length || ly.Length != _ly.Length || lz.Length != _lz.Length
            || normal.Length != _normal.Length || tangent.Length != _tangent.Length)
            throw new ArgumentException("VELOCITY_COLUMN_MEMO_DIMENSIONS");
        vx.CopyTo(_vx); vy.CopyTo(_vy); vz.CopyTo(_vz);
        lx.CopyTo(_lx); ly.CopyTo(_ly); lz.CopyTo(_lz);
        normal.CopyTo(_normal); tangent.CopyTo(_tangent);
    }
    internal bool Unchanged(ReadOnlySpan<long> vx, ReadOnlySpan<long> vy, ReadOnlySpan<long> vz,
        ReadOnlySpan<long> lx, ReadOnlySpan<long> ly, ReadOnlySpan<long> lz,
        ReadOnlySpan<long> normal, ReadOnlySpan<PhysicsVector3> tangent)
        => _vx.AsSpan().SequenceEqual(vx) && _vy.AsSpan().SequenceEqual(vy) && _vz.AsSpan().SequenceEqual(vz)
            && _lx.AsSpan().SequenceEqual(lx) && _ly.AsSpan().SequenceEqual(ly) && _lz.AsSpan().SequenceEqual(lz)
            && _normal.AsSpan().SequenceEqual(normal) && _tangent.AsSpan().SequenceEqual(tangent);
}
