using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct CollisionPair(uint BodyA, uint BodyB);

/// <summary>
/// Single-thread bounded frictionless Sphere/OBB/Plane world. Contact constraints
/// are substep-local; a failed Tick never swaps authoritative body state.
/// </summary>
public sealed partial class RigidContactWorld
{
    public const string ContractId = "physics-contact-world-sphere-obb-plane-v0";
    public const int MaximumBodies = 64, MaximumPlanes = 16, VelocityIterations = 8, PositionIterations = 16;
    public const long SlopRaw = Fix64.Scale / 4096, MaximumResidualRaw = Fix64.Scale / 2048, MaximumOverlapRaw = Fix64.Scale / 2;
    private const long S = Fix64.Scale;
    private ContactBody[] _bodies;
    private readonly RigidPlane[] _planes;
    private readonly ContactSettings _settings;
    private readonly Dictionary<uint, int> _indices;
    private readonly int _bodyCapacity;
    private readonly RigidSpatialIndex _bodySpatialIndex = new();
    public long Tick { get; private set; }
    public ContactBody[] Bodies => (ContactBody[])_bodies.Clone();
    public RigidPlane[] Planes => (RigidPlane[])_planes.Clone();
    public ContactSettings Settings => _settings;
    public RigidContact[] Contacts => BuildContacts(_bodies);
    internal RigidContact[] ContactsExcluding(IReadOnlySet<(uint, uint)> excluded,
        Func<uint, uint, bool>? physicalAllowed = null, RigidSpatialIndex? index = null,
        int contactCapacity = RigidDynamicsWorld.MaximumCache, int candidateCapacity = int.MaxValue)
        => BuildContacts(_bodies, excluded, physicalAllowed, index, contactCapacity, candidateCapacity);
    public CollisionPair[] CandidatePairs
    { get { ValidatePairBodies(_bodies); _bodySpatialIndex.Sync(_bodies); return _bodySpatialIndex.Pairs(); } }

    public RigidContactWorld(IEnumerable<ContactBody> bodies, IEnumerable<RigidPlane>? planes = null, ContactSettings settings = default)
        : this(bodies, planes, settings, false) { }
    internal RigidContactWorld(IEnumerable<ContactBody> bodies, IEnumerable<RigidPlane>? planes, ContactSettings settings, bool allowKinematic, int bodyCapacity = MaximumBodies)
    {
        ArgumentNullException.ThrowIfNull(bodies);
        _bodyCapacity = bodyCapacity;
        _bodies = bodies.Take(bodyCapacity + 1).OrderBy(x => x.State.Definition.Id).ToArray();
        _planes = (planes ?? []).Take(MaximumPlanes + 1).OrderBy(x => x.Id).ToArray();
        if (_bodies.Length > bodyCapacity || _planes.Length > MaximumPlanes) throw new RigidBodyException("CONTACT_COUNT");
        Bound(settings.Gravity, 16 * S);
        if (settings.RestitutionRaw < 0 || settings.RestitutionRaw > S) throw new RigidBodyException("CONTACT_RESTITUTION");
        _settings = settings; _indices = new(); var ids = new HashSet<uint>();
        for (int i = 0; i < _bodies.Length; i++)
        {
            var b = _bodies[i];
            if (b.IsKinematic && !allowKinematic) throw new RigidBodyException("CONTACT_KINEMATIC_WORLD");
            if (b.State.Definition.Id == 0 || !ids.Add(b.State.Definition.Id)) throw new RigidBodyException("CONTACT_ID");
            b = b with { State = b.State with { Orientation = b.State.Orientation.Canonicalize() } };
            RigidContactSolver.Validate(b); _bodies[i] = b; _indices.Add(b.State.Definition.Id, i);
        }
        foreach (var plane in _planes)
        {
            if (plane.Id == 0 || !ids.Add(plane.Id)) throw new RigidBodyException("CONTACT_ID");
            ValidatePlane(plane);
        }
    }

    // This entry point is only for a RigidDynamicsWorld's private, accepted
    // topology. IDs/indices and planes are owned immutable authoring values;
    // current pose, velocity and momentum still receive every original check.
    // No input body array escapes or is modified. A restricted owner's optional
    // Plane-row provider is called only after all current validation/filtering.
    internal static RigidContact[] ContactsForAcceptedTopology(ContactBody[] bodies,
        RigidPlane[] planes, Dictionary<uint, int> indices, IReadOnlySet<(uint, uint)> excluded, int bodyCapacity = MaximumBodies,
        Func<uint, uint, bool>? physicalAllowed = null, RigidSpatialIndex? index = null,
        int contactCapacity = RigidDynamicsWorld.MaximumCache, int candidateCapacity = int.MaxValue,
        Func<ContactBody, RigidPlane, RigidContact[]>? planeRowProvider = null)
    {
        // A subset, reordered ID array, or new topology must keep the original
        // complete construction/validation path and its diagnostic order.
        bool acceptedOrder = bodies.Length <= bodyCapacity && planes.Length <= MaximumPlanes
            && indices.Count == bodies.Length;
        uint previous = 0;
        for (int i = 0; acceptedOrder && i < bodies.Length; i++)
        {
            uint id = bodies[i].State.Definition.Id;
            acceptedOrder = id > previous && indices.TryGetValue(id, out int slot) && slot == i;
            previous = id;
        }
        if (!acceptedOrder)
            return new RigidContactWorld(bodies, planes, default, true, bodyCapacity).ContactsExcluding(excluded, physicalAllowed, index, contactCapacity, candidateCapacity);

        var canonical = bodies;
        for (int i = 0; i < bodies.Length; i++)
        {
            var body = bodies[i];
            var orientation = body.State.Orientation.Canonicalize();
            body = body with { State = body.State with { Orientation = orientation } };
            RigidContactSolver.Validate(body);
            if (orientation != bodies[i].State.Orientation)
            {
                if (ReferenceEquals(canonical, bodies)) canonical = (ContactBody[])bodies.Clone();
                canonical[i] = body;
            }
        }
        return BuildContacts(canonical, planes, indices, excluded, physicalAllowed, index, validatedBodies: true, contactCapacity, candidateCapacity, planeRowProvider);
    }

    private static void ValidatePlane(RigidPlane plane)
    {
        if (plane.OffsetRaw < -1024 * S || plane.OffsetRaw > 1024 * S || Int128.Abs((Int128)PhysicsVector3.Dot(plane.Normal, plane.Normal).Raw - S) > 64)
            throw new RigidBodyException("CONTACT_PLANE");
    }
    private static void Bound(PhysicsVector3 v, long maximum)
    {
        if (v.XRaw < -maximum || v.XRaw > maximum || v.YRaw < -maximum || v.YRaw > maximum || v.ZRaw < -maximum || v.ZRaw > maximum)
            throw new RigidBodyException("CONTACT_INPUT_BOUNDS");
    }
    private int DynamicIndex(uint id)
    {
        if (!_indices.TryGetValue(id, out int index)) throw new RigidBodyException("CONTACT_UNKNOWN_BODY");
        if (_bodies[index].IsStatic) throw new RigidBodyException("CONTACT_STATIC_INPUT");
        return index;
    }
    private ContactBody Read(ContactBody[] bodies, uint id)
    {
        if (_indices.TryGetValue(id, out int index)) return bodies[index];
        // Infinite planes have zero inverse mass/inertia; their representative COM
        // does not affect k or impulse updates. IDs have already been validated.
        return new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), default, default, PhysicsQuaternion.Identity, default), true);
    }
    private void Store(ContactBody[] bodies, ContactBody body)
    { if (_indices.TryGetValue(body.State.Definition.Id, out int index)) bodies[index] = body; }

    private static bool Overlap(PhysicsAabb a, PhysicsAabb b) =>
        a.Min.XRaw <= b.Max.XRaw && b.Min.XRaw <= a.Max.XRaw && a.Min.YRaw <= b.Max.YRaw && b.Min.YRaw <= a.Max.YRaw && a.Min.ZRaw <= b.Max.ZRaw && b.Min.ZRaw <= a.Max.ZRaw;
    private static CollisionPair[] Pairs(ContactBody[] bodies)
    {
        var entries = bodies.Select(b => (Body: b, Box: b.Geometry is null ? RigidCollision.Bounds(b.State) : RigidShapeCollision.Bounds(b)))
            .OrderBy(x => x.Box.Min.XRaw).ThenBy(x => x.Body.State.Definition.Id).ToArray();
        var pairs = new List<CollisionPair>();
        for (int i = 0; i < entries.Length; i++) for (int j = i + 1; j < entries.Length && entries[j].Box.Min.XRaw <= entries[i].Box.Max.XRaw; j++)
        {
            var a = entries[i]; var b = entries[j]; if (a.Body.IsStatic && b.Body.IsStatic || !Overlap(a.Box, b.Box)) continue;
            uint x = a.Body.State.Definition.Id, y = b.Body.State.Definition.Id; pairs.Add(new(Math.Min(x, y), Math.Max(x, y)));
        }
        return pairs.OrderBy(x => x.BodyA).ThenBy(x => x.BodyB).ToArray();
    }
    private RigidContact[] BuildContacts(ContactBody[] bodies, IReadOnlySet<(uint, uint)>? excluded = null,
        Func<uint, uint, bool>? physicalAllowed = null, RigidSpatialIndex? index = null,
        int contactCapacity = RigidDynamicsWorld.MaximumCache, int candidateCapacity = int.MaxValue)
        => BuildContacts(bodies, _planes, _indices, excluded, physicalAllowed, index ?? _bodySpatialIndex, false, contactCapacity, candidateCapacity);
    private static RigidContact[] BuildContacts(ContactBody[] bodies, RigidPlane[] planes,
        Dictionary<uint, int> indices, IReadOnlySet<(uint, uint)>? excluded,
        Func<uint, uint, bool>? physicalAllowed = null, RigidSpatialIndex? index = null, bool validatedBodies = false,
        int contactCapacity = RigidDynamicsWorld.MaximumCache, int candidateCapacity = int.MaxValue,
        Func<ContactBody, RigidPlane, RigidContact[]>? planeRowProvider = null)
    {
        var contacts = new List<RigidContact>();
        bool boundedShapes = bodies.Any(b=>b.Geometry is not null);
        if (!validatedBodies) ValidatePairBodies(bodies);
        var sample = RigidCostSample.Current;
        long start = sample?.Start() ?? 0;
        index ??= new RigidSpatialIndex(); index.Sync(bodies);
        var pairs = index.PairsBounded(physicalAllowed, false, candidateCapacity);
        if (sample is not null) start = sample.Mark(start, ref sample.Broad);
        if (RigidContactBatchScope.Current is not { } batch
            || !batch.TryAppendPairs(pairs, bodies, indices, excluded, contacts, boundedShapes, contactCapacity))
        {
            foreach (var pair in pairs)
            {
                if (excluded?.Contains((pair.BodyA,pair.BodyB)) == true) continue;
                var a = bodies[indices[pair.BodyA]]; var b = bodies[indices[pair.BodyB]];
                contacts.AddRange(a.Geometry is null && b.Geometry is null ? RigidCollision.Between(a.State, b.State) : RigidShapeCollision.BetweenOverlappingRoots(a, b));
                if ((boundedShapes || contactCapacity != RigidDynamicsWorld.MaximumCache) && contacts.Count > contactCapacity)
                    throw new RigidBodyException(boundedShapes ? "SHAPE_CONTACT_COUNT" : "WORLD_SCALE_CONTACT_COUNT");
            }
        }
        foreach (var body in bodies) if (!body.IsStatic) foreach (var plane in planes)
        {
            if (excluded?.Contains((Math.Min(body.State.Definition.Id,plane.Id),Math.Max(body.State.Definition.Id,plane.Id))) == true) continue;
            if (physicalAllowed is not null && !physicalAllowed(Math.Min(body.State.Definition.Id, plane.Id), Math.Max(body.State.Definition.Id, plane.Id))) continue;
            contacts.AddRange(planeRowProvider is not null ? planeRowProvider(body, plane)
                : body.Geometry is null ? RigidCollision.AgainstPlane(body.State, plane) : RigidShapeCollision.AgainstPlane(body, plane));
            if ((boundedShapes || contactCapacity != RigidDynamicsWorld.MaximumCache) && contacts.Count > contactCapacity)
                throw new RigidBodyException(boundedShapes ? "SHAPE_CONTACT_COUNT" : "WORLD_SCALE_CONTACT_COUNT");
        }
        if (sample is not null) sample.Mark(start, ref sample.Narrow);
        return contacts.OrderBy(x => x.BodyA).ThenBy(x => x.BodyB).ThenBy(x => x.ChildA).ThenBy(x => x.ChildB).ThenBy(x => x.FeatureId).ToArray();
    }
    private static void ValidatePairBodies(ContactBody[] bodies)
    {
        foreach (var body in bodies)
        {
            // The old bounds sweep validated every current raw Body, even when
            // only velocity or momentum changed. Cached spatial witnesses prove
            // pose/geometry bounds and cannot replace those numeric checks.
            var canonical = body with { State = body.State with { Orientation = body.State.Orientation.Canonicalize() } };
            RigidContactSolver.Validate(canonical);
        }
    }

    public RigidStepStatistics LastStatistics { get; private set; }

    public ContactImpulseEvent[] Step(IEnumerable<BodyWrench>? wrenches = null, IEnumerable<BodyImpulse>? impulses = null)
    {
        if (_bodies.Any(b => b.Geometry is not null)) throw new RigidBodyException("CONTACT_NEW_SHAPE_USE_DYNAMICS");
        if (Tick == long.MaxValue) throw new RigidBodyException("CONTACT_TICK");
        var forces = (wrenches ?? []).Take(_bodyCapacity + 1).OrderBy(x => x.BodyId).ToArray();
        var kicks = (impulses ?? []).Take(_bodyCapacity + 1).OrderBy(x => x.BodyId).ToArray();
        if (forces.Length > _bodyCapacity || kicks.Length > _bodyCapacity) throw new RigidBodyException("CONTACT_INPUT_COUNT");
        uint previous = 0;
        foreach (var input in forces)
        {
            if (input.BodyId <= previous) throw new RigidBodyException("CONTACT_INPUT_ID"); previous = input.BodyId; _ = DynamicIndex(input.BodyId);
            Bound(input.Force, 128 * S); Bound(input.Torque, 128 * S);
        }
        previous = 0;
        foreach (var input in kicks)
        {
            if (input.BodyId <= previous) throw new RigidBodyException("CONTACT_INPUT_ID"); previous = input.BodyId; _ = DynamicIndex(input.BodyId);
            Bound(input.Impulse, 32 * S); Bound(input.WorldOffset, 16 * S);
        }
        var candidate = (ContactBody[])_bodies.Clone();
        foreach (var kick in kicks)
        {
            int index = _indices[kick.BodyId]; var b = candidate[index];
            candidate[index] = RigidContactSolver.Apply(b, kick.Impulse, b.State.Position + kick.WorldOffset);
        }
        var clamps = new AngularClampTracker();
        foreach (var input in forces) RigidAngularLimit.ValidateTorque(candidate[_indices[input.BodyId]], input.Torque);
        var events = new List<ContactImpulseEvent>();
        for (int substep = 0; substep < 4; substep++)
        {
            int forceIndex = 0;
            for (int i = 0; i < candidate.Length; i++)
            {
                var b = candidate[i]; if (b.IsStatic) continue;
                var acceleration = _settings.Gravity; PhysicsVector3 torque = default;
                if (forceIndex < forces.Length && forces[forceIndex].BodyId == b.State.Definition.Id)
                { acceleration += forces[forceIndex].Force / Fix64.FromRaw(b.State.Definition.MassRaw); torque = forces[forceIndex].Torque; forceIndex++; }
                candidate[i] = new(FreeRigidBodyWorld.AdvanceSubstep(b.State, acceleration, torque, clamps));
            }
            var contacts = BuildContacts(candidate);
            if (contacts.Any(x => x.PenetrationRaw > MaximumOverlapRaw)) throw new RigidBodyException("CONTACT_DEEP_OVERLAP");
            var lambdas = new Fix64[contacts.Length]; var targets = new Fix64[contacts.Length];
            for (int i = 0; i < contacts.Length; i++)
            {
                var c = contacts[i]; var a = Read(candidate, c.BodyA); var b = Read(candidate, c.BodyB);
                RigidContactSolver.ValidateContact(a, b, c);
                var vn = RigidContactSolver.NormalVelocity(a, b, c);
                targets[i] = vn.Raw < -S / 8 ? -Fix64.FromRaw(_settings.RestitutionRaw) * vn : Fix64.Zero;
            }
            for (int iteration = 0; iteration < VelocityIterations; iteration++) for (int i = 0; i < contacts.Length; i++)
            {
                var c = contacts[i]; var a = Read(candidate, c.BodyA); var b = Read(candidate, c.BodyB);
                var change = (targets[i] - RigidContactSolver.NormalVelocity(a, b, c)) / RigidContactSolver.EffectiveMass(a, b, c);
                var amount = lambdas[i] + change; if (amount.Raw < 0) amount = Fix64.Zero;
                var impulse = c.Normal * (amount - lambdas[i]); lambdas[i] = amount;
                Store(candidate, RigidContactSolver.Apply(a, -impulse, c.Point, true)); Store(candidate, RigidContactSolver.Apply(b, impulse, c.Point, true));
            }
            for (int i = 0; i < contacts.Length; i++) if (lambdas[i].Raw > 0) events.Add(new(substep, contacts[i], lambdas[i].Raw));
            for (int i = 0; i < candidate.Length; i++)
                candidate[i] = RigidAngularLimit.Finish(candidate[i], clamps);
            PositionSolve(candidate);
            foreach (var body in candidate) RigidContactSolver.Validate(body);
        }
        // Materialize the externally returned array BEFORE committing; even an
        // allocation failure cannot acknowledge a partially committed result.
        var returned = events.ToArray(); _bodies = candidate; Tick++; LastStatistics = clamps.Result; return returned;
    }

    private void PositionSolve(ContactBody[] candidate)
    {
        for (int iteration = 0; iteration < PositionIterations; iteration++)
        {
            var contacts = BuildContacts(candidate);
            foreach (var pair in contacts.GroupBy(x => (x.BodyA, x.BodyB)))
            {
                var c = pair.OrderByDescending(x => x.PenetrationRaw).ThenBy(x => x.FeatureId).First();
                if (c.PenetrationRaw > MaximumOverlapRaw) throw new RigidBodyException("CONTACT_DEEP_OVERLAP");
                if (c.PenetrationRaw <= SlopRaw) continue;
                var a = Read(candidate, c.BodyA); var b = Read(candidate, c.BodyB);
                var ia = RigidContactSolver.InverseMass(a); var ib = RigidContactSolver.InverseMass(b);
                var sum = ia + ib; if (sum.Raw <= 0) throw new RigidBodyException("CONTACT_EFFECTIVE_MASS");
                var correction = Fix64.FromRaw(c.PenetrationRaw - SlopRaw) * Fix64.FromRaw(3 * S / 4);
                if (correction.Raw > S / 4) correction = Fix64.FromRaw(S / 4);
                if (!a.IsStatic) a = a with { State = a.State with { Position = a.State.Position - c.Normal * (correction * ia / sum) } };
                if (!b.IsStatic) b = b with { State = b.State with { Position = b.State.Position + c.Normal * (correction * ib / sum) } };
                Store(candidate, a); Store(candidate, b);
            }
        }
        if (BuildContacts(candidate).Any(x => x.PenetrationRaw > MaximumResidualRaw)) throw new RigidBodyException("CONTACT_RESIDUAL");
    }
}
