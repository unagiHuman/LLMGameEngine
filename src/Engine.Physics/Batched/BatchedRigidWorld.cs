using Engine.Core.Numerics.Prototypes;
using Engine.Core.Jobs;

namespace Engine.Physics.Batched;

public enum BatchedJointSolveMode { ScalarRows = 0, LocalBlocks = 1 }
public enum BatchedConstraintSchedule { Canonical = 0, Colored = 1 }
public enum BatchedCollisionMode { FullSubsteps = 0, SweptPairs = 1 }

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
    public BatchedJointSolveMode JointSolveMode { get; init; } = BatchedJointSolveMode.LocalBlocks;
    public BatchedConstraintSchedule ConstraintSchedule { get; init; }
    public BatchedCollisionMode CollisionMode { get; init; }
    internal void Validate()
    {
        const long s = Fix64.Scale;
        if (Substeps is not (1 or 2 or 4 or 8) || VelocityIterations is < 1 or > 32
            || CorrectionFractionRaw <= 0 || CorrectionFractionRaw > s / 2
            || SoftnessRaw < 0 || SoftnessRaw > s / 16 || MaximumRecoverySpeedRaw <= 0 || MaximumRecoverySpeedRaw > 8 * s
            || FrictionRaw < 0 || FrictionRaw > 2 * s || RestitutionRaw < 0 || RestitutionRaw > s
            || JointSolveMode is not (BatchedJointSolveMode.ScalarRows or BatchedJointSolveMode.LocalBlocks)
            || ConstraintSchedule is not (BatchedConstraintSchedule.Canonical or BatchedConstraintSchedule.Colored)
            || CollisionMode is not (BatchedCollisionMode.FullSubsteps or BatchedCollisionMode.SweptPairs))
            throw new RigidBodyException("BATCHED_SETTINGS");
    }
}

public readonly record struct BatchedSolverStatistics(int BodyCount, int ContactCount, int ConstraintCount,
    int RowCount, int Substeps, int VelocityIterations, int LocalBlockCount = 0, int BlockFallbackCount = 0,
    int ColorCount = 0, int MaximumColorWidth = 0, int ScheduledJobCount = 0, bool ScheduleReused = false,
    int BroadphaseBuilds = 0, int NarrowphasePasses = 0, int CandidatePairCount = 0, int NonconflictProofCount = 0);

/// <summary>
/// Persistent numerical bodies and typed local constraints. A complete Tick writes a detached,
/// reusable candidate; publication swaps owners only after bounds and fresh geometry pass.
/// Fixed topology and explicit scalar/block/color execution; no CCD, Sleep, kinematics, controllers or motors.
/// </summary>
public sealed partial class BatchedRigidWorld
{
    public const string ContractId = "physics-batched-block-color-swept-q32-v2-experimental";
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
    private int _snapshotVersion = 2;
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

    public void Step(IEnumerable<BodyImpulse>? impulses = null) => StepCore(impulses, null);

    /// <summary>Executes the same colored contract as serial Step; worker count is not authority.</summary>
    public void StepJobs(JobScheduler scheduler, IEnumerable<BodyImpulse>? impulses = null)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        // Check disposed/busy/worker reentry even when a small graph will use serial fallback.
        scheduler.Schedule(new JobGraph()).Complete();
        StepCore(impulses, scheduler);
    }

    private void StepCore(IEnumerable<BodyImpulse>? impulses, JobScheduler? scheduler)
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
            int blockCount = 0, blockFallbacks = 0, colors = 0, width = 0, jobs = 0, proofChecks = 0;
            bool reused = true;
            int broadphaseBuilds = 0, narrowphasePasses = 0;
            if (_settings.CollisionMode == BatchedCollisionMode.SweptPairs) PrepareSweptPairs(_candidate);
            for (int substep = 0; substep < _settings.Substeps; substep++)
            {
                for (int i = 0; i < _candidate.Count; i++) if (!_candidate.Templates[i].IsStatic)
                    _candidate.Velocity[i] += _gravity * h;
                _candidate.Prepare();
                var contacts = _settings.CollisionMode == BatchedCollisionMode.SweptPairs
                    ? BuildSweptContacts(_candidate) : BuildContacts(_candidate);
                narrowphasePasses++;
                if (_settings.CollisionMode == BatchedCollisionMode.FullSubsteps) broadphaseBuilds++;
                _candidateSolver.Prepare(_candidate, contacts, _settings, hRaw);
                _candidateSolver.WarmStart(_candidate);
                _candidateSolver.Solve(_candidate, _settings.VelocityIterations, scheduler);
                if (_settings.JointSolveMode == BatchedJointSolveMode.LocalBlocks)
                    blockCount = Math.Max(blockCount, _candidateSolver.BallBlockCount + _candidateSolver.HingeBlockCount);
                blockFallbacks += _candidateSolver.BlockFallbackCount;
                colors = Math.Max(colors, _candidateSolver.ColorCount); width = Math.Max(width, _candidateSolver.MaximumColorWidth);
                jobs += _candidateSolver.ScheduledJobCount; reused &= _candidateSolver.ScheduleReused;
                proofChecks += _candidateSolver.NonconflictProofCount;
                contactCount = Math.Max(contactCount, _candidateSolver.ContactCount);
                constraints = Math.Max(constraints, _candidateSolver.ConstraintCount); rows = Math.Max(rows, _candidateSolver.RowCount);
                _candidate.RefreshAdapter();
                // The swept-pair proof uses the validated velocity cap before every drift.
                if (_settings.CollisionMode == BatchedCollisionMode.SweptPairs)
                    foreach (var velocity in _candidate.Velocity) DynamicsMath.Bound(velocity, 32 * S);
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
            Tick = nextTick; LastStatistics = new(_accepted.Count, contactCount, constraints, rows,
                _settings.Substeps, _settings.VelocityIterations, blockCount, blockFallbacks, colors, width, jobs, reused,
                broadphaseBuilds + (_settings.CollisionMode == BatchedCollisionMode.SweptPairs ? 1 : 0) + 1,
                narrowphasePasses + 1, _settings.CollisionMode == BatchedCollisionMode.SweptPairs ? _sweptPairCount : 0, proofChecks);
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
