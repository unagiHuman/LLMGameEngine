namespace Engine.Physics;

// One ordinary velocity phase owns these successful pure-math receipts. They
// do not certify Body validity and never cross a phase, worker or snapshot.
internal sealed class RigidBodyMathPreparation
{
    [ThreadStatic] private static RigidBodyMathPreparation? _current;
    internal static RigidBodyMathPreparation? Current => _current;

    private readonly Dictionary<uint, int> _indices;
    private Entry[] _entries;
    private int _activeLength;
    private bool _busy;

    private struct Entry
    {
        internal ContactBody PoseBody;
        internal PhysicsMatrix3 Rotation, Transpose, Inverse;
        internal PhysicsVector3 Momentum, Omega;
        internal PhysicsVector3 ResponseVector, Response;
        internal bool HasPose, HasOmega, HasResponse;
    }

    private RigidBodyMathPreparation(ContactBody[] candidate)
    {
        _indices = new(candidate.Length);
        _entries = [];
        BeginPhase(candidate);
    }

    internal static Scope Begin(ContactBody[] candidate, bool eligible)
        => new(eligible && candidate.Length != 0 ? new(candidate) : null);

    // The caller owns one serial phase or one island slot within this Step.
    // Only the buffers survive disposal; every receipt and roster is cleared.
    internal static Scope BeginReusable(ContactBody[] candidate, bool eligible,
        ref RigidBodyMathPreparation? reuse)
    {
        if (!eligible || candidate.Length == 0) return new(null);
        if (reuse is null)
        {
            var selected = new RigidBodyMathPreparation(candidate);
            reuse = selected;
            return new(selected);
        }
        // A nested use cannot overwrite the still-active outer receipt, and
        // does not replace the owner's retained buffers with its temporary.
        if (reuse._busy) return new(new RigidBodyMathPreparation(candidate));
        reuse.BeginPhase(candidate);
        return new(reuse);
    }

    private void BeginPhase(ContactBody[] candidate)
    {
        _busy = true;
        try
        {
            if (_entries.Length < candidate.Length) _entries = new Entry[candidate.Length];
            // Assign only after growth succeeds, so failure cleanup always
            // clears a span within the actual retained array.
            _activeLength = candidate.Length;
            _indices.EnsureCapacity(candidate.Length);
            for (int i = 0; i < candidate.Length; i++)
                _indices.TryAdd(candidate[i].State.Definition.Id, i);
        }
        catch
        {
            EndPhase();
            throw;
        }
    }

    private void EndPhase()
    {
        // ContactBody retains Geometry references; clearing flags alone
        // would retain a previous phase's Body and numerical receipts.
        Array.Clear(_entries, 0, _activeLength);
        _activeLength = 0;
        _indices.Clear();
        _busy = false;
    }

    // A disabled nested phase also suspends the previous receipt. Restoring the
    // previous scope prevents either its receipt or this phase's from leaking.
    internal struct Scope : IDisposable
    {
        private readonly RigidBodyMathPreparation? _previous, _selected;
        private bool _disposed;

        internal Scope(RigidBodyMathPreparation? selected)
        {
            _previous = _current;
            _selected = selected;
            _disposed = false;
            _current = selected;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _current = _previous;
            _selected?.EndPhase();
            _disposed = true;
        }
    }

    internal bool TryWorldInverseInertia(ContactBody body, PhysicsVector3 vector, out PhysicsVector3 result)
    {
        if (!TryIndex(body, out int index)) { result = default; return false; }
        ref var entry = ref _entries[index];
        Prepare(ref entry, body);
        // The last successful response has the exact same pose and raw input.
        // In particular, the friction y/y and x/y metrics apply inverse inertia
        // to the same second-direction arm immediately in that order.
        if (entry.HasResponse && entry.ResponseVector == vector) { result = entry.Response; return true; }
        // Keep the three original rounded transforms; forming a world inverse
        // tensor or an incremental omega would change their fixed-point result.
        result = entry.Rotation.Transform(entry.Inverse.Transform(entry.Transpose.Transform(vector)));
        // No failed transform can replace the successful response receipt.
        entry.ResponseVector = vector;
        entry.Response = result;
        entry.HasResponse = true;
        return true;
    }

    internal bool TryAngularVelocity(ContactBody body, out PhysicsVector3 result)
    {
        if (!TryIndex(body, out int index)) { result = default; return false; }
        ref var entry = ref _entries[index];
        Prepare(ref entry, body);
        var momentum = body.State.AngularMomentum;
        if (entry.HasOmega && entry.Momentum == momentum) { result = entry.Omega; return true; }
        result = entry.Rotation.Transform(entry.Inverse.Transform(entry.Transpose.Transform(momentum)));
        // A transform overflow cannot publish an omega receipt.
        entry.Momentum = momentum;
        entry.Omega = result;
        entry.HasOmega = true;
        return true;
    }

    private bool TryIndex(ContactBody body, out int index)
    {
        index = 0;
        return !body.IsStatic && !body.IsKinematic && body.Geometry is not null
            && _indices.TryGetValue(body.State.Definition.Id, out index);
    }

    private static void Prepare(ref Entry entry, ContactBody body)
    {
        if (entry.HasPose && SamePose(entry.PoseBody, body)) return;
        // Match the original operand evaluation: orientation matrix first,
        // then body inverse inertia. Neither failed calculation is adopted.
        var rotation = body.Geometry!.MatrixForOrientation(body.State.Orientation);
        var inverse = RigidShapeMassProperties.BodyInverseInertia(body);
        var transpose = rotation.Transpose();
        entry.PoseBody = body;
        entry.Rotation = rotation;
        entry.Transpose = transpose;
        entry.Inverse = inverse;
        entry.HasPose = true;
        entry.HasOmega = false;
        entry.HasResponse = false;
    }

    private static bool SamePose(ContactBody a, ContactBody b)
        => a.State.Definition == b.State.Definition && a.State.Position == b.State.Position
            && a.State.Orientation == b.State.Orientation && ReferenceEquals(a.Geometry, b.Geometry)
            && a.IsStatic == b.IsStatic && a.IsKinematic == b.IsKinematic
            && a.KinematicYawRateRaw == b.KinematicYawRateRaw
            && a.KinematicAngularVelocity == b.KinematicAngularVelocity
            && a.CoupledControllerContext == b.CoupledControllerContext;
}
