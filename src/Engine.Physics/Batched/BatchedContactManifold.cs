using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

/// <summary>Current contact geometry and the distinct numerical arms of its cached witnesses.</summary>
internal readonly record struct BatchedManifoldContact(RigidContact Geometry,
    PhysicsVector3 OffsetA, PhysicsVector3 OffsetB, long SignedSeparationRaw);

/// <summary>
/// Tick-local fixed-normal contact models. Separated seeds provide surface witnesses;
/// overlapping seeds retain the old shared solver point and calibrate its initial depth.
/// This refresh does not find new features. Rotation or excessive tangential drift asks
/// the owner to discard the candidate and restart with current-pose narrowphase.
/// No body, geometry, solver, or store reference is retained by this scratch owner.
/// </summary>
internal sealed class BatchedContactManifold
{
    private const long S = Fix64.Scale;
    private const long MinimumOrientationDot = 999 * S / 1000;
    private const long MaximumTangentialDrift = S / 16;
    private readonly Dictionary<uint, int> _indices;
    private readonly HashSet<uint> _planeIds;
    private readonly uint[] _bodyIds;
    private Entry[] _entries = [];
    private BatchedManifoldContact[] _updated = [];
    private PhysicsQuaternion[] _initialOrientation = [];
    private PhysicsMatrix3[] _rotation = [];
    private bool[] _rotates = [];
    private bool _ready;

    private readonly record struct Entry(RigidContact Geometry, int A, int B,
        PhysicsVector3 AnchorA, PhysicsVector3 AnchorB, PhysicsVector3 InitialDifference,
        long InitialProjectionRaw, long InitialGapRaw);

    internal BatchedContactManifold(Dictionary<uint, int> indices, uint[] planeIds)
    {
        _indices = new(indices); _planeIds = new(planeIds); _bodyIds = new uint[indices.Count];
        var occupied = new bool[indices.Count];
        foreach (var pair in _indices)
        {
            if (pair.Key == 0 || (uint)pair.Value >= (uint)_bodyIds.Length || occupied[pair.Value])
                throw new RigidBodyException("BATCHED_MANIFOLD_TOPOLOGY");
            occupied[pair.Value] = true; _bodyIds[pair.Value] = pair.Key;
        }
        foreach (uint plane in _planeIds)
            if (plane == 0 || _indices.ContainsKey(plane)) throw new RigidBodyException("BATCHED_MANIFOLD_TOPOLOGY");
    }

    /// <summary>Replaces the Tick model; a failed reset leaves no usable partial model.</summary>
    internal void Reset(BatchedBodyStore store, BatchedManifoldSeed[] seeds)
    {
        _ready = false; CheckStore(store);
        if (seeds.Length > BatchedRigidWorld.MaximumContacts) throw new RigidBodyException("BATCHED_CONTACT_COUNT");
        if (_entries.Length != seeds.Length)
        {
            _entries = new Entry[seeds.Length]; _updated = new BatchedManifoldContact[seeds.Length];
        }
        if (_rotation.Length != store.Count)
        {
            _rotation = new PhysicsMatrix3[store.Count]; _initialOrientation = new PhysicsQuaternion[store.Count];
            _rotates = new bool[store.Count];
        }
        for (int i = 0; i < store.Count; i++)
        {
            _rotates[i] = store.Templates[i].State.Definition.Shape switch
            {
                RigidShape.Sphere => false,
                RigidShape.Box or RigidShape.Capsule => true,
                _ => throw new RigidBodyException("BATCHED_SHAPE_UNSUPPORTED")
            };
            _initialOrientation[i] = store.Orientation[i];
            _rotation[i] = _rotates[i] ? store.Orientation[i].ToMatrix3() : PhysicsMatrix3.Identity;
        }
        RigidContact previous = default;
        for (int i = 0; i < seeds.Length; i++)
        {
            var seed = seeds[i]; var contact = seed.Geometry;
            if (!_indices.TryGetValue(contact.BodyA, out int a) || contact.BodyA == contact.BodyB
                || contact.ChildA != 0 || contact.ChildB != 0)
                throw new RigidBodyException("BATCHED_MANIFOLD_PAIR");
            int b = _indices.TryGetValue(contact.BodyB, out int slot) ? slot : -1;
            if (b >= 0 ? contact.BodyA >= contact.BodyB : !_planeIds.Contains(contact.BodyB))
                throw new RigidBodyException("BATCHED_MANIFOLD_PAIR");
            if (i != 0 && Compare(previous, contact) >= 0) throw new RigidBodyException("BATCHED_MANIFOLD_ORDER");
            previous = contact;
            CheckNormal(contact.Normal); DynamicsMath.Bound(contact.Point, 1040 * S);
            DynamicsMath.Bound(seed.WitnessA, 1040 * S); DynamicsMath.Bound(seed.WitnessB, 1040 * S);
            if (seed.SignedSeparationRaw < -32 * S || seed.SignedSeparationRaw > 8 * S
                || contact.PenetrationRaw != Math.Max(0, checked(-seed.SignedSeparationRaw)))
                throw new RigidBodyException("BATCHED_MANIFOLD_GEOMETRY");
            var armA = seed.WitnessA - store.Position[a];
            var armB = b < 0 ? seed.WitnessB : seed.WitnessB - store.Position[b];
            var anchorA = _rotates[a] ? _rotation[a].Transpose().Transform(armA) : armA;
            var anchorB = b >= 0 && _rotates[b] ? _rotation[b].Transpose().Transform(armB) : armB;
            DynamicsMath.Bound(anchorA, 1040 * S); DynamicsMath.Bound(anchorB, 1040 * S);
            // Calibrate against the initialized, rounded local anchors. The first
            // refresh therefore retains the seed's signed gap exactly, also at a
            // rotated pose where world -> local -> world has fixed-point error.
            var worldA = store.Position[a] + TransformArm(a, anchorA);
            var worldB = b < 0 ? anchorB : store.Position[b] + TransformArm(b, anchorB);
            var difference = worldB - worldA;
            _entries[i] = new(contact, a, b, anchorA, anchorB, difference,
                PhysicsVector3.Dot(difference, contact.Normal).Raw, seed.SignedSeparationRaw);
        }
        _ready = true;
    }

    /// <summary>The exact-count returned buffer is private scratch and replaced by the next refresh.</summary>
    internal BatchedManifoldContact[] Update(BatchedBodyStore store)
    {
        ValidateOrientation(store);
        for (int i = 0; i < store.Count; i++)
            if (_rotates[i]) _rotation[i] = store.Orientation[i].ToMatrix3();
        for (int i = 0; i < _entries.Length; i++)
        {
            var entry = _entries[i]; var normal = entry.Geometry.Normal;
            var armA = TransformArm(entry.A, entry.AnchorA);
            var armB = entry.B < 0 ? default : TransformArm(entry.B, entry.AnchorB);
            var worldA = store.Position[entry.A] + armA;
            var worldB = entry.B < 0 ? entry.AnchorB : store.Position[entry.B] + armB;
            var difference = worldB - worldA;
            CheckDrift(entry, difference);
            long projection = PhysicsVector3.Dot(difference, normal).Raw;
            long gap = checked(checked(entry.InitialGapRaw - entry.InitialProjectionRaw) + projection);
            long penetration = gap < 0 ? checked(-gap) : 0;
            if (penetration > 32 * S) throw new RigidBodyException("BATCHED_MANIFOLD_GEOMETRY");
            var point = Midpoint(worldA, worldB); DynamicsMath.Bound(point, 1040 * S);
            _updated[i] = new(entry.Geometry with { Point = point, PenetrationRaw = penetration }, armA, armB, gap);
        }
        return _updated;
    }

    /// <summary>Certifies the final pose without discovering features or replacing the solver buffer.</summary>
    internal void ValidateFinal(BatchedBodyStore store)
    {
        ValidateOrientation(store);
        for (int i = 0; i < store.Count; i++)
            if (_rotates[i]) _rotation[i] = store.Orientation[i].ToMatrix3();
        for (int i = 0; i < _entries.Length; i++)
        {
            var entry = _entries[i];
            var worldA = store.Position[entry.A] + TransformArm(entry.A, entry.AnchorA);
            var worldB = entry.B < 0 ? entry.AnchorB : store.Position[entry.B] + TransformArm(entry.B, entry.AnchorB);
            CheckDrift(entry, worldB - worldA);
        }
    }

    /// <summary>Also used after the final drift, before the owner's independent fresh quality check.</summary>
    internal void ValidateOrientation(BatchedBodyStore store)
    {
        if (!_ready) throw new RigidBodyException("BATCHED_MANIFOLD_UNPREPARED");
        CheckStore(store);
        for (int i = 0; i < store.Count; i++)
        {
            if (!_rotates[i]) continue;
            var first = _initialOrientation[i]; var current = store.Orientation[i];
            long dot = PhysicsMath.RoundProductSum(checked(checked(checked((Int128)first.XRaw * current.XRaw
                + (Int128)first.YRaw * current.YRaw) + (Int128)first.ZRaw * current.ZRaw)
                + (Int128)first.WRaw * current.WRaw));
            if (Int128.Abs((Int128)dot) < MinimumOrientationDot)
                throw new RigidBodyException("BATCHED_MANIFOLD_ROTATION_FALLBACK");
        }
    }

    private PhysicsVector3 TransformArm(int slot, PhysicsVector3 anchor) => _rotates[slot]
        ? _rotation[slot].Transform(anchor) : anchor;
    private static void CheckDrift(Entry entry, PhysicsVector3 difference)
    {
        var drift = difference - entry.InitialDifference;
        var normal = entry.Geometry.Normal;
        var tangentialDrift = drift - normal * PhysicsVector3.Dot(drift, normal);
        if (tangentialDrift.LengthRaw() > MaximumTangentialDrift)
            throw new RigidBodyException("BATCHED_MANIFOLD_TANGENT_FALLBACK");
    }
    private void CheckStore(BatchedBodyStore store)
    {
        if (store.Count != _bodyIds.Length) throw new RigidBodyException("BATCHED_MANIFOLD_TOPOLOGY");
        for (int i = 0; i < _bodyIds.Length; i++)
            if (store.Templates[i].State.Definition.Id != _bodyIds[i]) throw new RigidBodyException("BATCHED_MANIFOLD_TOPOLOGY");
    }
    private static void CheckNormal(PhysicsVector3 normal)
    {
        DynamicsMath.Bound(normal, S + 64);
        if (Int128.Abs((Int128)PhysicsVector3.Dot(normal, normal).Raw - S) > 64)
            throw new RigidBodyException("BATCHED_MANIFOLD_NORMAL");
    }
    private static PhysicsVector3 Midpoint(PhysicsVector3 a, PhysicsVector3 b) => new(
        DynamicsMath.Divide((Int128)a.XRaw + b.XRaw, 2), DynamicsMath.Divide((Int128)a.YRaw + b.YRaw, 2),
        DynamicsMath.Divide((Int128)a.ZRaw + b.ZRaw, 2));
    private static int Compare(RigidContact a, RigidContact b)
    {
        int order = a.BodyA.CompareTo(b.BodyA); if (order != 0) return order;
        order = a.BodyB.CompareTo(b.BodyB); if (order != 0) return order;
        order = a.ChildA.CompareTo(b.ChildA); if (order != 0) return order;
        order = a.ChildB.CompareTo(b.ChildB); return order != 0 ? order : a.FeatureId.CompareTo(b.FeatureId);
    }
}
