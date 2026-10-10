namespace Engine.Physics;

// One ordinary owner iteration keeps separate original/current matrix receipts
// for each Body. These successful numeric values never certify Body validity.
// Compute callbacks remain at the original lazy sites and are never retained.
internal sealed class RigidPositionPoseMathMemo
{
    [ThreadStatic] private static RigidPositionPoseMathMemo? _current;
    internal static RigidPositionPoseMathMemo? Current => _current;
    private readonly Dictionary<uint, int> _indices = [];
    private Entry[] _entries = [];
    private int _activeLength;
    private bool _busy;

    private struct MatrixEntry
    {
        internal RigidGeometry? Geometry;
        internal RigidBodyDefinition Definition;
        internal PhysicsQuaternion Orientation;
        internal PhysicsMatrix3 Matrix;
        internal bool HasValue;
    }
    private struct InverseEntry
    {
        internal RigidGeometry? Geometry;
        internal RigidBodyDefinition Definition;
        internal PhysicsMatrix3 Matrix;
        internal bool HasValue;
    }
    private struct Entry
    {
        internal MatrixEntry Original, Current;
        internal InverseEntry Inverse;
    }

    internal static Scope Begin(ReadOnlySpan<ContactBody> candidate, bool eligible)
    {
        RigidPositionPoseMathMemo? owner = null;
        return BeginReusable(candidate, eligible, ref owner);
    }
    internal static Scope BeginReusable(ReadOnlySpan<ContactBody> candidate, bool eligible,
        ref RigidPositionPoseMathMemo? reuse)
    {
        if (!eligible || candidate.Length == 0) return new(null);
        // Nested owners cannot overwrite the retained outer iteration.
        var selected = reuse is null || reuse._busy ? new RigidPositionPoseMathMemo() : reuse;
        selected.BeginPhase(candidate);
        reuse ??= selected;
        return new(selected);
    }
    private void BeginPhase(ReadOnlySpan<ContactBody> candidate)
    {
        EndPhase();
        _busy = true;
        try
        {
            if (_entries.Length < candidate.Length) _entries = new Entry[candidate.Length];
            _activeLength = candidate.Length;
            _indices.EnsureCapacity(candidate.Length);
            for (int i = 0; i < candidate.Length; i++) _indices.TryAdd(candidate[i].State.Definition.Id, i);
        }
        catch { EndPhase(); throw; }
    }
    private void EndPhase()
    {
        Array.Clear(_entries, 0, _activeLength);
        _activeLength = 0; _indices.Clear(); _busy = false;
    }

    internal struct Scope : IDisposable
    {
        private readonly RigidPositionPoseMathMemo? _previous, _selected;
        private bool _disposed;
        internal Scope(RigidPositionPoseMathMemo? selected)
        { _previous = _current; _selected = selected; _disposed = false; _current = selected; }
        public void Dispose()
        {
            if (_disposed) return;
            _current = _previous; _selected?.EndPhase(); _disposed = true;
        }
    }

    internal PhysicsMatrix3 Matrix(ContactBody body, bool original, Func<ContactBody, PhysicsMatrix3> compute)
    {
        if (body.Geometry is null || !_indices.TryGetValue(body.State.Definition.Id, out int index)) return compute(body);
        ref var entry = ref (original ? ref _entries[index].Original : ref _entries[index].Current);
        if (entry.HasValue && ReferenceEquals(entry.Geometry, body.Geometry)
            && entry.Definition == body.State.Definition && entry.Orientation == body.State.Orientation) return entry.Matrix;
        var matrix = compute(body);
        // A failed matrix computation cannot replace either successful lane.
        entry = new() { Geometry = body.Geometry, Definition = body.State.Definition,
            Orientation = body.State.Orientation, Matrix = matrix, HasValue = true };
        return matrix;
    }
    internal PhysicsMatrix3 Inverse(ContactBody body, Func<ContactBody, PhysicsMatrix3> compute)
    {
        if (body.Geometry is null || !_indices.TryGetValue(body.State.Definition.Id, out int index)) return compute(body);
        ref var entry = ref _entries[index].Inverse;
        if (entry.HasValue && ReferenceEquals(entry.Geometry, body.Geometry)
            && entry.Definition == body.State.Definition) return entry.Matrix;
        var matrix = compute(body);
        // Orientation does not change the immutable body-space inverse tensor.
        entry = new() { Geometry = body.Geometry, Definition = body.State.Definition, Matrix = matrix, HasValue = true };
        return matrix;
    }
}
