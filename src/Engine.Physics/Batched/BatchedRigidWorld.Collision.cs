using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

public sealed partial class BatchedRigidWorld
{
    private readonly record struct SweepEntry(int Slot, uint Id, PhysicsAabb Envelope);
    private readonly record struct TypedPair(int A, int B, int Type);
    private SweepEntry[] _sweepEntries = [];
    private PhysicsAabb[] _tickEnvelopes = [], _currentBounds = [];
    private TypedPair[] _sweptPairs = [];
    private int _sweptPairCount;
    private readonly List<RigidContact> _collisionContacts = [];
    private readonly List<BatchedManifoldSeed> _manifoldSeeds = [];
    private RigidCollision.PreparedBox[] _preparedBoxes = [];
    private RigidCollision.BoxWorkspace? _boxWorkspace;
    private RigidContact[] _contactBuffer = [];
    private int _contactBufferCount;
    private static readonly Comparer<RigidContact> ContactOrder = Comparer<RigidContact>.Create(static (a, b) =>
    {
        int order = a.BodyA.CompareTo(b.BodyA); if (order != 0) return order;
        order = a.BodyB.CompareTo(b.BodyB); if (order != 0) return order;
        order = a.ChildA.CompareTo(b.ChildA); if (order != 0) return order;
        order = a.ChildB.CompareTo(b.ChildB); return order != 0 ? order : a.FeatureId.CompareTo(b.FeatureId);
    });

    private static long MaximumComponent(PhysicsVector3 value) => checked((long)Int128.Max(
        Int128.Max(Int128.Abs((Int128)value.XRaw), Int128.Abs((Int128)value.YRaw)), Int128.Abs((Int128)value.ZRaw)));

    private long PredictedComponentSpeed(BatchedBodyStore store)
    {
        long speed = 0;
        for (int i = 0; i < store.Count; i++) if (!store.Templates[i].IsStatic)
            speed = Math.Max(speed, MaximumComponent(store.Velocity[i]));
        return Math.Min(32 * S, checked(speed + (_settings.MaximumRecoverySpeedRaw + 7) / 8 + (MaximumComponent(_gravity) + 63) / 64));
    }

    private static long PredictedAngularSpeed(BatchedBodyStore store)
    {
        long speed = 0;
        for (int i = 0; i < store.Count; i++) if (!store.Templates[i].IsStatic)
            speed = Math.Max(speed, RigidShapeGeometry.LengthCeiling(store.Omega[i]));
        return Math.Min(16 * S, checked(speed + S));
    }

    private static long PrimitiveRadius(ContactBody body) => body.Geometry is { } geometry
        ? RigidShapeGeometry.BoundingRadiusRaw(geometry)
        : body.State.Definition.Shape == RigidShape.Sphere ? body.State.Definition.Dimensions.XRaw
        : RigidShapeGeometry.LengthCeiling(body.State.Definition.Dimensions);

    private BatchedManifoldSeed[] BuildSpeculativeSeeds(BatchedBodyStore store, long predictedSpeed, long predictedAngularSpeed)
    {
        store.RefreshAdapter(); _manifoldSeeds.Clear();
        // Every drift is checked against both predictions (angular cap16rad/s).
        // Ceil and skin cover rounded drifts/rotations. No velocity extrapolation is
        // treated as unconditional authority: a failed proof triggers a full restart.
        long translation = (RigidShapeGeometry.LengthCeiling(new(predictedSpeed, predictedSpeed, predictedSpeed)) + 63) / 64;
        long Margin(ContactBody a, ContactBody? b)
        {
            long radius = a.IsStatic ? 0 : PrimitiveRadius(a);
            if (b is { IsStatic: false } other) radius = checked(radius + PrimitiveRadius(other));
            long linear = checked((a.IsStatic ? 0 : translation) + (b is { IsStatic: false } ? translation : 0));
            long angular = checked((long)(((Int128)radius * predictedAngularSpeed + 64 * (Int128)S - 1) / (64 * S)));
            long margin = checked(linear + angular + S / 2048 + 64);
            if (margin > 8 * S) throw new RigidBodyException("BATCHED_SPECULATIVE_GEOMETRY_FALLBACK");
            return margin;
        }
        for (int i = 0; i < store.Count; i++) _currentBounds[i] = CurrentBounds(store.Adapter[i]);
        for (int i = 0; i < _sweptPairCount; i++)
        {
            var pair = _sweptPairs[i]; var a = store.Adapter[pair.A]; var b = store.Adapter[pair.B];
            long margin = Margin(a, b);
            if (!BoundsWithinMargin(_currentBounds[pair.A], _currentBounds[pair.B], margin)) continue;
            AppendSeeds(BatchedSpeculativeGeometry.Generate(a, b, margin));
        }
        foreach (var body in store.Adapter) if (!body.IsStatic)
            foreach (var plane in _planes)
                AppendSeeds(BatchedSpeculativeGeometry.AgainstPlane(body, plane, Margin(body, null)));
        _manifoldSeeds.Sort(static (a, b) =>
        {
            int order = a.Geometry.BodyA.CompareTo(b.Geometry.BodyA); if (order != 0) return order;
            order = a.Geometry.BodyB.CompareTo(b.Geometry.BodyB); return order != 0 ? order : a.Geometry.FeatureId.CompareTo(b.Geometry.FeatureId);
        });
        return _manifoldSeeds.ToArray();
    }

    private static bool BoundsWithinMargin(PhysicsAabb a, PhysicsAabb b, long margin)
    {
        long dx = Math.Max(0, Math.Max(b.Min.XRaw - a.Max.XRaw, a.Min.XRaw - b.Max.XRaw));
        long dy = Math.Max(0, Math.Max(b.Min.YRaw - a.Max.YRaw, a.Min.YRaw - b.Max.YRaw));
        long dz = Math.Max(0, Math.Max(b.Min.ZRaw - a.Max.ZRaw, a.Min.ZRaw - b.Max.ZRaw));
        return checked(checked((Int128)dx * dx + (Int128)dy * dy) + (Int128)dz * dz) <= (Int128)margin * margin;
    }

    private void AppendSeeds(BatchedManifoldSeed[] seeds)
    {
        if (_manifoldSeeds.Count + seeds.Length > MaximumContacts) throw new RigidBodyException("BATCHED_CONTACT_COUNT");
        _manifoldSeeds.AddRange(seeds);
    }

    // A conservative envelope covers every validated substep drift, including solver-created
    // velocity. It does not extrapolate just the incoming velocity. Any orientation lies inside
    // the immutable primitive's circumsphere. Current exact root bounds certify this proof at
    // every use; no approximate manifold replaces the current-pose narrowphase.
    private void PrepareSweptPairs(BatchedBodyStore store)
    {
        store.RefreshAdapter();
        if (_sweepEntries.Length != store.Count)
        {
            _sweepEntries = new SweepEntry[store.Count];
            _tickEnvelopes = new PhysicsAabb[store.Count]; _currentBounds = new PhysicsAabb[store.Count];
        }
        _sweptPairCount = 0;
        const long translation = 32 * S / 64 + 16;
        for (int i = 0; i < store.Count; i++)
        {
            var body = store.Adapter[i]; PhysicsAabb bounds;
            if (!body.IsStatic)
            {
                var dimensions = body.State.Definition.Dimensions;
                long radius = body.Geometry is { } geometry ? RigidShapeGeometry.BoundingRadiusRaw(geometry)
                    : body.State.Definition.Shape == RigidShape.Sphere ? dimensions.XRaw : RigidShapeGeometry.LengthCeiling(dimensions);
                // Headroom for fixed-point normalized rotation, root skin and rounded drift.
                long extent = checked(radius + translation + S / 4096);
                var padding = new PhysicsVector3(extent, extent, extent);
                bounds = new(body.State.Position - padding, body.State.Position + padding);
            }
            else bounds = CurrentBounds(body);
            _tickEnvelopes[i] = bounds; _sweepEntries[i] = new(i, body.State.Definition.Id, bounds);
        }
        Array.Sort(_sweepEntries, static (a, b) =>
        {
            int order = a.Envelope.Min.XRaw.CompareTo(b.Envelope.Min.XRaw); return order != 0 ? order : a.Id.CompareTo(b.Id);
        });
        for (int i = 0; i < _sweepEntries.Length; i++)
        for (int j = i + 1; j < _sweepEntries.Length && _sweepEntries[j].Envelope.Min.XRaw <= _sweepEntries[i].Envelope.Max.XRaw; j++)
        {
            var first = _sweepEntries[i]; var second = _sweepEntries[j];
            if (store.Templates[first.Slot].IsStatic && store.Templates[second.Slot].IsStatic
                || !BoundsOverlap(first.Envelope, second.Envelope)) continue;
            if (_excluded.Contains((Math.Min(first.Id, second.Id), Math.Max(first.Id, second.Id)))) continue;
            int a = first.Id < second.Id ? first.Slot : second.Slot, b = first.Id < second.Id ? second.Slot : first.Slot;
            if (_sweptPairCount == MaximumPairs) throw new RigidBodyException("BATCHED_SWEPT_PAIR_COUNT");
            if (_sweptPairs.Length == _sweptPairCount)
                Array.Resize(ref _sweptPairs, Math.Min(MaximumPairs, Math.Max(16, _sweptPairs.Length * 2)));
            int kindA = ShapeType(store.Templates[a]), kindB = ShapeType(store.Templates[b]);
            _sweptPairs[_sweptPairCount++] = new(a, b, Math.Min(kindA, kindB) * 3 + Math.Max(kindA, kindB));
        }
        // Shape batches improve locality; canonical contact publication remains independent.
        Array.Sort(_sweptPairs, 0, _sweptPairCount, Comparer<TypedPair>.Create(static (a, b) =>
        {
            int order = a.Type.CompareTo(b.Type); if (order != 0) return order;
            order = a.A.CompareTo(b.A); return order != 0 ? order : a.B.CompareTo(b.B);
        }));
    }

    private ReadOnlySpan<RigidContact> BuildSweptContacts(BatchedBodyStore store)
    {
        if (_legacyBoxCollisionForProbe) return BuildSweptContactsLegacy(store);
        store.RefreshAdapter(); _contactBufferCount = 0;
        if (_preparedBoxes.Length != store.Count) _preparedBoxes = new RigidCollision.PreparedBox[store.Count];
        for (int i = 0; i < store.Count; i++)
        {
            var body = store.Adapter[i];
            var bounds = CurrentBounds(body); var envelope = _tickEnvelopes[i];
            if (bounds.Min.XRaw < envelope.Min.XRaw || bounds.Min.YRaw < envelope.Min.YRaw || bounds.Min.ZRaw < envelope.Min.ZRaw
                || bounds.Max.XRaw > envelope.Max.XRaw || bounds.Max.YRaw > envelope.Max.YRaw || bounds.Max.ZRaw > envelope.Max.ZRaw)
                throw new RigidBodyException("BATCHED_SWEPT_COVERAGE");
            _currentBounds[i] = bounds;
            // CurrentBounds validates each canonical root. This fixed-topology backend
            // accepts only single primitives, so a Box child has the same pose/dimensions
            // and Child0 as its legacy root. Only raw axes are prepared ahead of SAT.
            if (body.State.Definition.Shape == RigidShape.Box)
            {
                _preparedBoxes[i] = RigidCollision.PrepareBoxUnchecked(body.State);
                _boxWorkspace ??= new();
            }
        }
        for (int i = 0; i < _sweptPairCount; i++)
        {
            var pair = _sweptPairs[i];
            if (!BoundsOverlap(_currentBounds[pair.A], _currentBounds[pair.B])) continue;
            if (pair.Type == 4)
            {
                var workspace = _boxWorkspace!;
                int count = RigidCollision.BetweenPreparedBoxes(_preparedBoxes[pair.A], _preparedBoxes[pair.B], workspace, workspace.Output);
                AppendBufferedContacts(workspace.Output[..count]);
            }
            else
            {
                var a = store.Adapter[pair.A]; var b = store.Adapter[pair.B];
                AppendBufferedContacts(a.Geometry is null && b.Geometry is null ? RigidCollision.Between(a.State, b.State)
                    : RigidShapeCollision.BetweenOverlappingRoots(a, b));
            }
        }
        for (int i = 0; i < store.Count; i++) if (!store.Adapter[i].IsStatic)
            foreach (var plane in _planes)
            {
                var body = store.Adapter[i];
                if (body.State.Definition.Shape == RigidShape.Box)
                {
                    var workspace = _boxWorkspace!;
                    int count = RigidCollision.AgainstPlanePreparedBox(_preparedBoxes[i], plane, workspace, workspace.Output);
                    AppendBufferedContacts(workspace.Output[..count]);
                }
                else AppendBufferedContacts(body.Geometry is null ? RigidCollision.AgainstPlane(body.State, plane)
                    : RigidShapeCollision.AgainstPlane(body, plane));
            }
        Array.Sort(_contactBuffer, 0, _contactBufferCount, ContactOrder);
        // Solver.Prepare consumes synchronously and keeps its own rows, never this
        // borrowed range. Failed attempts/reset/retry rebuild every prepared pose/count.
        return _contactBuffer.AsSpan(0, _contactBufferCount);
    }

    private void AppendBufferedContacts(ReadOnlySpan<RigidContact> contacts)
    {
        int required = checked(_contactBufferCount + contacts.Length);
        if (required > _contactBufferLimitForProbe) throw new RigidBodyException("BATCHED_CONTACT_COUNT");
        if (_contactBuffer.Length < required)
            Array.Resize(ref _contactBuffer, Math.Min(MaximumContacts, Math.Max(required, Math.Max(16, _contactBuffer.Length * 2))));
        contacts.CopyTo(_contactBuffer.AsSpan(_contactBufferCount));
        _contactBufferCount = required;
    }

    private RigidContact[] BuildSweptContactsLegacy(BatchedBodyStore store)
    {
        store.RefreshAdapter(); _collisionContacts.Clear();
        for (int i = 0; i < store.Count; i++)
        {
            var bounds = CurrentBounds(store.Adapter[i]); var envelope = _tickEnvelopes[i];
            if (bounds.Min.XRaw < envelope.Min.XRaw || bounds.Min.YRaw < envelope.Min.YRaw || bounds.Min.ZRaw < envelope.Min.ZRaw
                || bounds.Max.XRaw > envelope.Max.XRaw || bounds.Max.YRaw > envelope.Max.YRaw || bounds.Max.ZRaw > envelope.Max.ZRaw)
                throw new RigidBodyException("BATCHED_SWEPT_COVERAGE");
            _currentBounds[i] = bounds;
        }
        for (int i = 0; i < _sweptPairCount; i++)
        {
            var pair = _sweptPairs[i];
            if (!BoundsOverlap(_currentBounds[pair.A], _currentBounds[pair.B])) continue;
            var a = store.Adapter[pair.A]; var b = store.Adapter[pair.B];
            AppendContacts(a.Geometry is null && b.Geometry is null ? RigidCollision.Between(a.State, b.State)
                : RigidShapeCollision.BetweenOverlappingRoots(a, b));
        }
        foreach (var body in store.Adapter) if (!body.IsStatic)
            foreach (var plane in _planes)
                AppendContacts(body.Geometry is null ? RigidCollision.AgainstPlane(body.State, plane)
                    : RigidShapeCollision.AgainstPlane(body, plane));
        _collisionContacts.Sort(static (a, b) =>
        {
            int order = a.BodyA.CompareTo(b.BodyA); if (order != 0) return order;
            order = a.BodyB.CompareTo(b.BodyB); if (order != 0) return order;
            order = a.ChildA.CompareTo(b.ChildA); if (order != 0) return order;
            order = a.ChildB.CompareTo(b.ChildB); return order != 0 ? order : a.FeatureId.CompareTo(b.FeatureId);
        });
        return _collisionContacts.ToArray();
    }

    private void AppendContacts(RigidContact[] contacts)
    {
        if (_collisionContacts.Count + contacts.Length > MaximumContacts) throw new RigidBodyException("BATCHED_CONTACT_COUNT");
        _collisionContacts.AddRange(contacts);
    }
    private static PhysicsAabb CurrentBounds(ContactBody body)
    {
        if (body.Geometry is not null) return RigidShapeCollision.Bounds(body);
        RigidContactSolver.Validate(body); return RigidCollision.Bounds(body.State);
    }
    private static int ShapeType(ContactBody body) => body.State.Definition.Shape switch
    { RigidShape.Sphere => 0, RigidShape.Box => 1, RigidShape.Capsule => 2, _ => throw new RigidBodyException("BATCHED_SHAPE_UNSUPPORTED") };
    private static bool BoundsOverlap(PhysicsAabb a, PhysicsAabb b) =>
        a.Min.XRaw <= b.Max.XRaw && b.Min.XRaw <= a.Max.XRaw && a.Min.YRaw <= b.Max.YRaw && b.Min.YRaw <= a.Max.YRaw
        && a.Min.ZRaw <= b.Max.ZRaw && b.Min.ZRaw <= a.Max.ZRaw;
}
