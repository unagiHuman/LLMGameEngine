namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Receipts are scoped to one ordinary position phase. Tick-owned dictionary
    // capacity may survive a substep, but ResetPhase drops every proof. Mesh/CCD/
    // activity retain their old transient-dependent path.
    private sealed class PositionWitnessMemo
    {
        private RigidContact[]? _geometry;
        private ContactBody[]? _unchangedInputs;
        private readonly Dictionary<RigidContact, Witness> _entries = new();
        private readonly record struct Pose(PhysicsVector3 Position, PhysicsQuaternion Orientation)
        {
            internal static Pose From(ContactBody body) => new(body.State.Position, body.State.Orientation);
        }
        private readonly record struct Witness(Pose OriginalA, Pose OriginalB, Pose CurrentA, Pose CurrentB,
            PhysicsVector3 A, PhysicsVector3 B, long Depth);
        internal void ResetPhase()
        {
            // Even the same geometry array can recur in another substep. No
            // witness or unchanged-input receipt may cross that boundary.
            _geometry = null;
            _unchangedInputs = null;
            _entries.Clear();
        }
        internal void BeginGeometry(RigidContact[] geometry)
        {
            if (ReferenceEquals(_geometry, geometry)) return;
            _geometry = geometry; _entries.Clear(); _unchangedInputs = null;
        }
        internal bool RepeatUnchanged(ContactBody[] bodies) => _unchangedInputs is { } prior && Same(prior, bodies);
        internal void RememberIteration(ContactBody[] before, ContactBody[] after)
            => _unchangedInputs = Same(before, after) ? before : null;
        internal static bool Same(ContactBody[] a, ContactBody[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].State != b[i].State || a[i].IsStatic != b[i].IsStatic || !ReferenceEquals(a[i].Geometry, b[i].Geometry)
                    || a[i].IsKinematic != b[i].IsKinematic || a[i].KinematicYawRateRaw != b[i].KinematicYawRateRaw
                    || a[i].KinematicAngularVelocity != b[i].KinematicAngularVelocity
                    || a[i].CoupledControllerContext != b[i].CoupledControllerContext) return false;
            return true;
        }
        internal bool TryRead(RigidContact contact, ContactBody originalA, ContactBody originalB,
            ContactBody currentA, ContactBody currentB, out (PhysicsVector3 A, PhysicsVector3 B, long Depth) result)
        {
            if (_entries.TryGetValue(contact, out var held) && held.OriginalA == Pose.From(originalA)
                && held.OriginalB == Pose.From(originalB) && held.CurrentA == Pose.From(currentA)
                && held.CurrentB == Pose.From(currentB))
            { result = (held.A, held.B, held.Depth); return true; }
            result = default; return false;
        }
        internal void Remember(RigidContact contact, ContactBody originalA, ContactBody originalB,
            ContactBody currentA, ContactBody currentB, (PhysicsVector3 A, PhysicsVector3 B, long Depth) result)
        {
            // Successful exact arithmetic only; storage is bounded by this contact
            // array's capacity. Velocity/momentum are not inputs to this expression.
            if (_entries.Count >= MaximumCache && !_entries.ContainsKey(contact)) return;
            // The completed geometry array bounds the rows this phase can visit.
            // Reserve on the first successful witness, avoiding several large
            // dictionary growth copies. Clear retains capacity for later geometry;
            // no allocation is needed for a phase with no successful witnesses.
            if (_entries.Count == 0) _entries.EnsureCapacity(Math.Min(MaximumCache, _geometry?.Length ?? 0));
            _entries[contact] = new(Pose.From(originalA), Pose.From(originalB), Pose.From(currentA), Pose.From(currentB),
                result.A, result.B, result.Depth);
        }
    }
}
