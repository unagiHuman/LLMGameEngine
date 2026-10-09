using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

/// <summary>Explicit experimental Q32 solver settings. This is a different numerical contract from RigidDynamicsWorld.</summary>
public sealed record BatchedSolverSettings
{
    public int Substeps { get; init; } = 4;
    public int VelocityIterations { get; init; } = 8;
    public long CorrectionFractionRaw { get; init; } = Fix64.Scale / 4;
    public long SoftnessRaw { get; init; } = Fix64.Scale / 1024;
    public long MaximumRecoverySpeedRaw { get; init; } = 2 * Fix64.Scale;
    public long FrictionRaw { get; init; } = Fix64.Scale / 2;
    public long RestitutionRaw { get; init; }
    internal void Validate()
    {
        const long s = Fix64.Scale;
        if (Substeps is not (1 or 2 or 4 or 8) || VelocityIterations is < 1 or > 32
            || CorrectionFractionRaw <= 0 || CorrectionFractionRaw > s / 2
            || SoftnessRaw < 0 || SoftnessRaw > s / 16 || MaximumRecoverySpeedRaw <= 0 || MaximumRecoverySpeedRaw > 8 * s
            || FrictionRaw < 0 || FrictionRaw > 2 * s || RestitutionRaw < 0 || RestitutionRaw > s)
            throw new RigidBodyException("BATCHED_SETTINGS");
    }
}

public readonly record struct BatchedSolverStatistics(int BodyCount, int ContactCount, int ConstraintCount,
    int RowCount, int Substeps, int VelocityIterations);

/// <summary>
/// Persistent numerical bodies and typed local constraints. A complete Tick writes a detached,
/// reusable candidate; publication swaps owners only after bounds and fresh geometry pass.
/// Fixed topology, scalar serial execution, no CCD, Sleep, kinematics, controllers or motors.
/// </summary>
public sealed partial class BatchedRigidWorld
{
    public const string ContractId = "physics-batched-local-q32-bias-softness-sub4-v1-experimental";
    public const int MaximumBodies = 8192, MaximumJoints = 32768, MaximumContacts = 65536, MaximumPairs = 262144;
    public const long MaximumContactResidualRaw = Fix64.Scale / 128;
    public const long MaximumJointResidualRaw = Fix64.Scale / 64;
    private const long S = Fix64.Scale;
    private readonly Dictionary<uint, int> _indices;
    private readonly HashSet<(uint, uint)> _excluded;
    private readonly RigidPlane[] _planes;
    private readonly JointDefinition[] _joints;
    private readonly PhysicsVector3 _gravity;
    private readonly BatchedSolverSettings _settings;
    private readonly RigidSpatialIndex _candidateSpatialIndex = new();
    private BatchedBodyStore _accepted, _candidate;
    private BatchedConstraintSolver _acceptedSolver, _candidateSolver;
    private bool _stepping;
    public long Tick { get; private set; }
    public BatchedSolverStatistics LastStatistics { get; private set; }
    public ContactBody[] Bodies => _accepted.Export();
    public RigidPlane[] Planes => (RigidPlane[])_planes.Clone();
    public JointDefinition[] Joints => (JointDefinition[])_joints.Clone();
    public PhysicsVector3 Gravity => _gravity;
    public BatchedSolverSettings Settings => _settings;
    public RigidContact[] Contacts => BuildContacts(_accepted);

    public BatchedRigidWorld(IEnumerable<ContactBody> bodies, IEnumerable<RigidPlane>? planes,
        IEnumerable<JointDefinition>? joints, PhysicsVector3 gravity, BatchedSolverSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(bodies);
        _settings = settings ?? new(); _settings.Validate(); _gravity = gravity;
        DynamicsMath.Bound(gravity, 16 * S);
        var authored = bodies.Take(MaximumBodies + 1).ToArray();
        foreach (var body in authored)
        {
            if (body.IsKinematic || body.KinematicAngularVelocity != default || body.KinematicYawRateRaw != 0 || body.CoupledControllerContext)
                throw new RigidBodyException("BATCHED_KINEMATIC_UNSUPPORTED");
            if (body.State.Definition.Shape is not (RigidShape.Sphere or RigidShape.Box or RigidShape.Capsule)
                || body.Geometry is { ShapeKind: not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule) })
                throw new RigidBodyException("BATCHED_SHAPE_UNSUPPORTED");
        }
        var validator = new RigidContactWorld(authored, planes, new(gravity, _settings.RestitutionRaw), false, MaximumBodies);
        var canonical = validator.Bodies; _planes = validator.Planes;
        _indices = new(canonical.Length);
        for (int i = 0; i < canonical.Length; i++) _indices.Add(canonical[i].State.Definition.Id, i);
        _joints = (joints ?? []).Take(MaximumJoints + 1).OrderBy(joint => joint.Id).ToArray();
        if (_joints.Length > MaximumJoints) throw new RigidBodyException("BATCHED_JOINT_COUNT");
        _excluded = []; uint previous = 0;
        foreach (var joint in _joints)
        {
            if (joint.Kind is not (JointKind.BallSocket or JointKind.Hinge) || joint.Advanced is not null || joint.MotorEnabled)
                throw new RigidBodyException("BATCHED_JOINT_UNSUPPORTED");
            if (joint.Id <= previous || !_indices.TryGetValue(joint.BodyA, out int ai) || !_indices.TryGetValue(joint.BodyB, out int bi))
                throw new RigidBodyException("BATCHED_JOINT_ID");
            RigidJointSolver.Validate(joint, canonical[ai], canonical[bi]); previous = joint.Id;
            _excluded.Add((Math.Min(joint.BodyA, joint.BodyB), Math.Max(joint.BodyA, joint.BodyB)));
        }
        _accepted = new(canonical); _candidate = new(canonical);
        var planeIds = _planes.Select(plane => plane.Id).ToArray();
        _acceptedSolver = new(_indices, _joints, planeIds); _candidateSolver = new(_indices, _joints, planeIds);
    }

    private RigidContact[] BuildContacts(BatchedBodyStore store)
    {
        store.RefreshAdapter();
        // The spatial index is derived scratch. Every call synchronizes the complete input,
        // including after failure, Load or a diagnostic read of accepted authority.
        return RigidContactWorld.ContactsForAcceptedTopology(store.Adapter, _planes, _indices, _excluded,
            MaximumBodies, index: _candidateSpatialIndex, contactCapacity: MaximumContacts, candidateCapacity: MaximumPairs);
    }

    public void Step(IEnumerable<BodyImpulse>? impulses = null)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _stepping = true;
        try
        {
            long nextTick = checked(Tick + 1);
            var inputs = (impulses ?? []).Take(MaximumBodies + 1).OrderBy(input => input.BodyId).ToArray();
            if (inputs.Length > MaximumBodies) throw new RigidBodyException("BATCHED_INPUT_COUNT");
            uint previous = 0;
            foreach (var input in inputs)
            {
                if (input.BodyId <= previous || !_indices.TryGetValue(input.BodyId, out int slot) || _accepted.Templates[slot].IsStatic)
                    throw new RigidBodyException("BATCHED_INPUT_BODY");
                DynamicsMath.Bound(input.Impulse, 32 * S); DynamicsMath.Bound(input.WorldOffset, 16 * S); previous = input.BodyId;
            }
            _candidate.ResetFrom(_accepted); _candidateSolver.ResetFrom(_acceptedSolver);
            foreach (var input in inputs)
            {
                int slot = _indices[input.BodyId];
                _candidate.Velocity[slot] += input.Impulse * _candidate.InverseMass[slot];
                _candidate.Momentum[slot] += PhysicsVector3.Cross(input.WorldOffset, input.Impulse);
            }
            long hRaw = S / (64 * _settings.Substeps); var h = Fix64.FromRaw(hRaw);
            int contactCount = 0, constraints = 0, rows = 0;
            for (int substep = 0; substep < _settings.Substeps; substep++)
            {
                for (int i = 0; i < _candidate.Count; i++) if (!_candidate.Templates[i].IsStatic)
                    _candidate.Velocity[i] += _gravity * h;
                _candidate.Prepare();
                var contacts = BuildContacts(_candidate);
                _candidateSolver.Prepare(_candidate, contacts, _settings, hRaw);
                _candidateSolver.WarmStart(_candidate);
                _candidateSolver.Solve(_candidate, _settings.VelocityIterations);
                contactCount = Math.Max(contactCount, _candidateSolver.ContactCount);
                constraints = Math.Max(constraints, _candidateSolver.ConstraintCount); rows = Math.Max(rows, _candidateSolver.RowCount);
                _candidate.RefreshAdapter();
                for (int i = 0; i < _candidate.Count; i++) if (!_candidate.Templates[i].IsStatic)
                {
                    // Recompute from conserved world angular momentum at the phase boundary.
                    // The prepared incremental omega is only a private velocity-Solver value.
                    var omega = RigidContactSolver.AngularVelocity(_candidate.Adapter[i]);
                    var derivative = new PhysicsQuaternion(omega.XRaw, omega.YRaw, omega.ZRaw, 0) * _candidate.Orientation[i];
                    var orientation = _candidate.Orientation[i] + derivative * (h / Fix64.FromInt64(2));
                    if (!orientation.TryNormalize(out orientation)) throw new RigidBodyException("BATCHED_ORIENTATION");
                    _candidate.Orientation[i] = orientation.Canonicalize();
                    _candidate.Position[i] += _candidate.Velocity[i] * h;
                }
                _candidate.RefreshAdapter();
                foreach (var body in _candidate.Adapter) RigidContactSolver.Validate(body);
            }
            ValidateQuality(_candidate);
            (_accepted, _candidate) = (_candidate, _accepted);
            (_acceptedSolver, _candidateSolver) = (_candidateSolver, _acceptedSolver);
            Tick = nextTick; LastStatistics = new(_accepted.Count, contactCount, constraints, rows, _settings.Substeps, _settings.VelocityIterations);
        }
        finally { _stepping = false; }
    }

    private void ValidateQuality(BatchedBodyStore store)
    {
        foreach (var contact in BuildContacts(store))
            if (contact.PenetrationRaw > MaximumContactResidualRaw)
                throw new RigidBodyException("BATCHED_CONTACT_RESIDUAL", $"tick={Tick},pair={contact.BodyA}/{contact.BodyB},depthRaw={contact.PenetrationRaw}");
        foreach (var joint in _joints)
        {
            var diagnostic = RigidJointSolver.Evaluate(joint, store.Adapter[_indices[joint.BodyA]], store.Adapter[_indices[joint.BodyB]]);
            if (diagnostic.AnchorErrorRaw > MaximumJointResidualRaw || diagnostic.AxisErrorRaw > MaximumJointResidualRaw
                || RigidJointSolver.LimitViolationRaw(joint, diagnostic.AngleRaw) > MaximumJointResidualRaw)
                throw new RigidBodyException("BATCHED_JOINT_RESIDUAL", $"tick={Tick},joint={joint.Id},anchorRaw={diagnostic.AnchorErrorRaw},axisRaw={diagnostic.AxisErrorRaw}");
        }
    }

    public BatchedRigidWorld Fork() => Load(Save());
}
