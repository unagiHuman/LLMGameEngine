using Engine.Core.Numerics.Prototypes;
using Engine.Core.Jobs;

namespace Engine.Physics;

public readonly record struct DynamicsStepResult(DynamicsImpulseEvent[] Events, int WarmContactCount, int ContinuousImpactCount, int DiscardedJointWarmStartCount = 0, int DiscardedContactWarmStartCount = 0)
{
    public TriggerEvent[] TriggerEvents { get; init; } = [];
}

/// <summary>Fixed-order friction, persistent impulses, joints and explicitly enabled sphere CCD.</summary>
public sealed partial class RigidDynamicsWorld
{
    public const string ContractId = "physics-dynamics-warm-joint-sphereccd-sub4-iter12-pos16-v1";
    public const string ShapeContractId = "physics-dynamics-capsule-compound-angularpose-coldwarm-fullsave-v2";
    public const string ShapeVelocityPhaseContractId = "physics-shape-private-iter12-final-omega16-substep-v2";
    public const int MaximumJoints = 64, MaximumCache = 8192, VelocityIterations = 12, PositionIterations = 16;
    private const long S = Fix64.Scale, HRaw = S / 256;
    private FrozenBodyPages _bodyPages = FrozenBodyPages.Empty;
    // Accepted pages and their dense read adapter are immutable. All solver
    // writes target a detached dense candidate and reconcile only on acceptance.
    private ContactBody[] _bodies
    {
        get => _bodyPages.Dense;
        set { _bodyPages = FrozenBodyPages.Accept(value, _bodyPages); ClearIdleTickProof(); }
    }
    private readonly RigidPlane[] _planes;
    private readonly DynamicsSettings _settings;
    private readonly JointDefinition[] _joints;
    private JointState[] _jointStates;
    private PersistentContact[] _cache = [];
    private readonly uint[] _continuousBodies;
    private readonly Dictionary<uint, int> _indices;
    private readonly HashSet<(uint, uint)> _connected;
    public bool ContactManifoldCcdProfile { get; private set; }
    private bool ManifoldCcdActive => ContactManifoldCcdProfile && (_continuousBodies.Length != 0 || KinematicProfile);
    public long Tick { get; private set; }
    private readonly AngularClampTracker _angularClamps = new();
    public RigidStepStatistics LastStatistics { get; private set; }
    public ContactBody[] Bodies => (ContactBody[])_bodies.Clone();
    public RigidPlane[] Planes => (RigidPlane[])_planes.Clone();
    public JointDefinition[] Joints => (JointDefinition[])_joints.Clone();
    public JointState[] JointStates => (JointState[])_jointStates.Clone();
    public PersistentContact[] ContactCache => (PersistentContact[])_cache.Clone();
    public uint[] ContinuousBodies => (uint[])_continuousBodies.Clone();
    public DynamicsSettings Settings => _settings;
    public RigidContact[] Contacts => (RigidContact[])ContactsFor(_bodies).Clone();
    public JointDiagnostic[] JointDiagnostics => _joints.Select(j => RigidJointSolver.Evaluate(j, Read(_bodies, j.BodyA), Read(_bodies, j.BodyB))).ToArray();
    /// <summary>PGS fallback iterations in the last successful coupled-mode Tick. Not saved.</summary>
    public int LastCoupledPositionFallbackCount { get; private set; }
    private int _coupledPositionFallbacks;
    // Derived, diagnostic-only adoption count; excluded from public state/save.
    private int _coupledContactPreparationBatches;

    public RigidDynamicsWorld(IEnumerable<ContactBody> bodies, IEnumerable<RigidPlane>? planes = null,
        DynamicsSettings settings = default, IEnumerable<JointDefinition>? joints = null, IEnumerable<uint>? continuousBodies = null, SleepSettings? sleep = null, IEnumerable<RigidStaticMeshCollider>? meshes = null, RigidCollisionConfiguration? collision = null, IEnumerable<uint>? kinematicBodies = null, bool contactManifoldCcd = false, IEnumerable<ColliderMaterialBinding>? materials = null, bool jointTypes = false, RigidWorldScaleProfile? scaleProfile = null)
    {
        _scaleProfile = scaleProfile;
        int bodyCapacity = ScaleBodyCapacity(scaleProfile);
        if (!ScaleProfileEnabled && collision?.ScaleProfile is not null) throw new RigidBodyException("WORLD_SCALE_PROFILE_REQUIRED");
        if (collision?.ScaleProfile is { } collisionProfile && collisionProfile != scaleProfile)
            throw new RigidBodyException("WORLD_SCALE_COLLISION_PROFILE");
        ContactManifoldCcdProfile = contactManifoldCcd;
        _jointTypesProfileEnabled = jointTypes;
        // Reuse v0 authoring validation, without changing its schema or integration.
        var authored = PrepareKinematicBodies(bodies, kinematicBodies, out _kinematicBodies, bodyCapacity);
        var baseline = new RigidContactWorld(authored, planes, new(settings.Gravity, settings.RestitutionRaw), true, bodyCapacity);
        if (settings.FrictionRaw < 0 || settings.FrictionRaw > 2 * S) throw new RigidBodyException("DYNAMICS_FRICTION");
        _bodies = baseline.Bodies; _planes = baseline.Planes; _settings = settings; ValidateSleepSettings(sleep); _sleepSettings=sleep;
        _indices = _bodies.Select((b, i) => (b.State.Definition.Id, i)).ToDictionary(x => x.Id, x => x.i);
        _meshes = ValidateMeshes(meshes);
        _materialProfileEnabled = materials is not null; _materialBindings = ValidateMaterialBindings(materials);
        _collision = collision;
        _joints = (joints ?? []).Take(MaximumJoints + 1).OrderBy(j => j.Id).ToArray();
        if (_joints.Length > MaximumJoints) throw new RigidBodyException("DYNAMICS_JOINT_COUNT");
        _connected = []; uint previous = 0;
        foreach (var joint in _joints)
        {
            if (!jointTypes && RigidJointSolver.AdvancedKind(joint.Kind)) throw new RigidBodyException("JOINT_TYPES_PROFILE_REQUIRED");
            if (joint.Id <= previous || !_indices.ContainsKey(joint.BodyA) || !_indices.ContainsKey(joint.BodyB)) throw new RigidBodyException("DYNAMICS_JOINT_ID");
            previous = joint.Id; RigidJointSolver.Validate(joint, Read(_bodies, joint.BodyA), Read(_bodies, joint.BodyB));
            _connected.Add((Math.Min(joint.BodyA, joint.BodyB), Math.Max(joint.BodyA, joint.BodyB)));
        }
        _jointStates = _joints.Select(j => new JointState(j.Id, default, default, 0, 0)).ToArray();
        _physicalExcluded = BuildPhysicalExclusions();
        _continuousBodies = (continuousBodies ?? []).Take(bodyCapacity + 1).Order().ToArray(); previous = 0;
        bool shapeCcd = _meshes.Length != 0 || _bodies.Any(b => b.Geometry is not null);
        if (_continuousBodies.Length > bodyCapacity) throw new RigidBodyException("DYNAMICS_CCD_BODY");
        foreach (uint id in _continuousBodies)
        {
            if (id <= previous || !_indices.TryGetValue(id, out int i) || _bodies[i].IsStatic || !shapeCcd && _bodies[i].State.Definition.Shape != RigidShape.Sphere)
                throw new RigidBodyException("DYNAMICS_CCD_BODY");
            previous = id;
            if (!shapeCcd && _joints.Any(j => j.BodyA == id || j.BodyB == id)) throw new RigidBodyException("DYNAMICS_CCD_JOINT");
        }
        if (_continuousBodies.Length != 0 && !shapeCcd && _bodies.Any(b => !b.IsStatic && b.State.Definition.Shape == RigidShape.Box))
            throw new RigidBodyException("DYNAMICS_CCD_DYNAMIC_BOX");
        // Admit only initial geometry for which the Mesh profile can also
        // validate a complete self-saved state on Load.
        if (_meshes.Length != 0) _ = ContactsFor(_bodies);
        if(sleep is not null)
        {
            _sleepStates=_bodies.Select(b=>new BodySleepState(b.State.Definition.Id,0,0,false)).ToArray();
            foreach(var ids in BuildIslands(_bodies)) foreach(uint id in ids) _sleepStates[_indices[id]]=new(id,ids[0],0,false);
        }
    }
    private ContactBody Read(ContactBody[] bodies, uint id, IslandBodyLayout? layout = null)
    {
        if (_indices.TryGetValue(id, out int i)) return bodies[layout is null ? i : layout.LocalIndex(i)];
        foreach (var mesh in _meshes) if (mesh.Id == id)
            return new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), mesh.Position, default, PhysicsQuaternion.Identity, default), true);
        bool found = false;
        foreach (var plane in _planes) if (plane.Id == id) { found = true; break; }
        if (!found) throw new RigidBodyException("DYNAMICS_UNKNOWN_BODY");
        return new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), default, default, PhysicsQuaternion.Identity, default), true);
    }
    private void Store(ContactBody[] bodies, ContactBody body, IslandBodyLayout? layout = null)
    { if (_indices.TryGetValue(body.State.Definition.Id, out int i)) bodies[layout is null ? i : layout.LocalIndex(i)] = body; }
    private int DynamicIndex(uint id)
    {
        if (!_indices.TryGetValue(id, out int i)) throw new RigidBodyException("DYNAMICS_UNKNOWN_BODY");
        if (_bodies[i].IsStatic) throw new RigidBodyException("DYNAMICS_STATIC_INPUT"); return i;
    }
    private static bool Same(PersistentContact p, RigidContact c) => p.BodyA == c.BodyA && p.BodyB == c.BodyB && p.ChildA == c.ChildA && p.ChildB == c.ChildB && p.FeatureId == c.FeatureId;
    // Keep the original conjugation/point-subtraction order and reuse the same
    // successful geometry matrix as position witnesses. It is pure pose math,
    // never a certificate for warm-contact or Body validity.
    private static PhysicsVector3 Local(ContactBody b, PhysicsVector3 point) => PositionLocal(b, point);
    private static bool Compatible(PersistentContact p, RigidContact c, ContactBody a, ContactBody b) =>
        (p.LocalAnchorA - Local(a, c.Point)).LengthRaw() <= S / 32 && (p.LocalAnchorB - Local(b, c.Point)).LengthRaw() <= S / 32
        && PhysicsVector3.Dot(p.Normal, c.Normal).Raw >= 99 * S / 100;
    private static PersistentContact Cached(RigidContact c, ContactBody a, ContactBody b, long normal, PhysicsVector3 tangent) =>
        new(c.BodyA, c.BodyB, c.FeatureId, Local(a, c.Point), Local(b, c.Point), c.Normal, normal, tangent, c.ChildA, c.ChildB);

    public DynamicsStepResult Step(IEnumerable<BodyWrench>? wrenches = null, IEnumerable<BodyImpulse>? impulses = null)
    {
        try { return StepCandidate(wrenches,impulses); }
        finally { _kinematicStepMoving=null; _kinematicCcdResponders=null; }
    }
    private DynamicsStepResult StepCandidate(IEnumerable<BodyWrench>? wrenches, IEnumerable<BodyImpulse>? impulses,
        JobScheduler? scheduler=null,SolverJobStatisticsBuilder? jobStatistics=null, bool boxFaces=false)
    {
        _angularClamps.Reset();
        int diagnosticSubstep = -1; // -1 means input/pre-step validation.
        try
        {
        var timing = _stepTimingEnabled ? new StepTimingBuilder() : null;
        using var narrowTiming = _stepTimingEnabled ? RigidNarrowTimingScope.Begin() : null;
        if (timing is not null) _positionJointTicks = _positionGeometryTicks = _positionCorrectionTicks = 0;
        _coupledPositionFallbacks = 0;
        _coupledContactPreparationBatches = 0;
        ValidateDiscreteJointPosition64();
        ValidateConvergedBoxPosition16Profile();
        if (Tick == long.MaxValue) throw new RigidBodyException("DYNAMICS_TICK");
        var forces = (wrenches ?? []).Take(BodyCapacity + 1).OrderBy(x => x.BodyId).ToArray(); var kicks = (impulses ?? []).Take(BodyCapacity + 1).OrderBy(x => x.BodyId).ToArray();
        if (forces.Length > BodyCapacity || kicks.Length > BodyCapacity) throw new RigidBodyException("DYNAMICS_INPUT_COUNT");
        uint previous = 0;
        foreach (var f in forces)
        {
            if (f.BodyId <= previous) throw new RigidBodyException("DYNAMICS_INPUT_ID"); previous = f.BodyId; _ = DynamicIndex(f.BodyId);
            DynamicsMath.Bound(f.Force, 128 * S, "force", f.BodyId); DynamicsMath.Bound(f.Torque, 128 * S, "torque", f.BodyId);
        }
        previous = 0;
        foreach (var k in kicks)
        {
            if (k.BodyId <= previous) throw new RigidBodyException("DYNAMICS_INPUT_ID"); previous = k.BodyId; _ = DynamicIndex(k.BodyId);
            DynamicsMath.Bound(k.Impulse, 32 * S, "impulse", k.BodyId); DynamicsMath.Bound(k.WorldOffset, 16 * S, "worldOffset", k.BodyId);
        }
        if (forces.Length == 0 && kicks.Length == 0 && TrySkipIdleTick(timing, out var idleResult))
        {
            LastPlaneContactRowBuildCount = LastPlaneContactRowReuseCount = 0;
            ResetRawSphereCcdCounters(); PublishRawSphereCcdCounters();
            LastStatistics = default;
            return idleResult;
        }
        _planeContactRowBuildCount = _planeContactRowReuseCount = 0;
        _staticEmptyPositionIterations = 0;
        ResetRawSphereCcdCounters();
        bool largePrimitivePreparation = LargePrimitivePreparationProfile();
        // Only exact successful Body arithmetic is reused. Global geometry,
        // activity, warm state and final residual checks retain their old calls.
        // This scope ends on every return/exception; workers have a separate
        // ThreadStatic Current and keep the original complete validation.
        using var tickValidationReceipt = largePrimitivePreparation
            ? RigidBodyValidationReceipt.Begin(BodyCapacity + RigidContactWorld.MaximumPlanes) : null;
        var noChangePositionMemo = !_convergedBoxPosition16Enabled && largePrimitivePreparation && (scheduler is null || _sleepSettings is not null)
            ? new NoChangePositionMemo(_bodies.Length, _sleepSettings is not null) : null;
        var candidate = _bodyPages.DetachDense(); var states = (JointState[])_jointStates.Clone(); var cache = (PersistentContact[])_cache.Clone();
        PrepareKinematicStep(candidate);
        var activity=_sleepSettings is null?null:(BodySleepState[])_sleepStates.Clone();
        WakeComponents(candidate,activity,forces.Where(f=>f.Force!=default||f.Torque!=default).Select(f=>f.BodyId).Concat(kicks.Where(k=>k.Impulse!=default).Select(k=>k.BodyId)));
        foreach (var kick in kicks) { int i = _indices[kick.BodyId]; candidate[i] = RigidContactSolver.Apply(candidate[i], kick.Impulse, candidate[i].State.Position + kick.WorldOffset); }
        foreach (var input in forces) RigidAngularLimit.ValidateTorque(candidate[_indices[input.BodyId]], input.Torque);
        var events = new List<DynamicsImpulseEvent>(); int warmCount = 0, continuousCount = 0, coldJointCount = 0, coldContactCount = 0;
        int convergedPositionIterations = 0;
        int convergedBoxPositionIterations = 0;
        var velocityWorkspaces = new VelocitySolveWorkspace();
        bool shapeMode=_meshes.Length != 0 || candidate.Any(b=>b.Geometry is not null);
        // The coordinator owns this scratch for the complete Tick. Ordinary
        // shape iterations need the same original poses, but can refill one
        // buffer instead of allocating a full Body array on every iteration.
        var positionWorkspace = _coupledJointPosition64Enabled || shapeMode ? new TickPositionWorkspace(candidate.Length) : null;
        for (int substep = 0; substep < 4; substep++)
        {
            diagnosticSubstep = substep;
            WakeComponents(candidate,activity);
            var h = Fix64.FromRaw(HRaw); int fIndex = 0;
            for (int i = 0; i < candidate.Length; i++)
            {
                var b = candidate[i]; if (b.IsStatic) continue;
                if(Sleeping(activity,_indices,b.State.Definition.Id))
                {if(fIndex<forces.Length&&forces[fIndex].BodyId==b.State.Definition.Id)fIndex++;continue;}
                var acceleration = _settings.Gravity; PhysicsVector3 torque = default;
                if (fIndex < forces.Length && forces[fIndex].BodyId == b.State.Definition.Id)
                { acceleration += forces[fIndex].Force / Fix64.FromRaw(b.State.Definition.MassRaw); torque = forces[fIndex++].Torque; }
                b = b with { State = b.State with { Velocity = b.State.Velocity + acceleration * h, AngularMomentum = b.State.AngularMomentum + torque * h } };
                if (torque != default) b = RigidAngularLimit.Finish(b, _angularClamps);
                RigidContactSolver.Validate(b); candidate[i] = b;
            }
            var geometryContacts = ContactsFor(candidate);
            _previewObserver?.Invoke(candidate, geometryContacts);
            var contacts = activity is null ? geometryContacts : geometryContacts.Where(c=>!ConstraintSleeping(activity,c.BodyA,c.BodyB)).ToArray();
            if(activity is not null) contacts=contacts.OrderBy(c=>ConstraintIsland(activity,c.BodyA,c.BodyB)).ThenBy(c=>c.BodyA).ThenBy(c=>c.BodyB).ThenBy(c=>c.ChildA).ThenBy(c=>c.ChildB).ThenBy(c=>c.FeatureId).ToArray();
            var jointOrder=Enumerable.Range(0,_joints.Length).Where(j=>!ConstraintSleeping(activity,_joints[j].BodyA,_joints[j].BodyB)).ToArray();
            if(activity is not null)jointOrder=jointOrder.OrderBy(j=>ConstraintIsland(activity,_joints[j].BodyA,_joints[j].BodyB)).ThenBy(j=>_joints[j].Id).ToArray();
            var contactBatch = velocityWorkspaces.Contacts(contacts.Length);
            var normal = contactBatch.Normal; var tangent = contactBatch.Tangent; var target = contactBatch.Target;
            for (int i = 0; i < contacts.Length; i++)
            {
                var c = contacts[i]; var a = Read(candidate, c.BodyA); var b = Read(candidate, c.BodyB);
                if (c.PenetrationRaw > RigidContactWorld.MaximumOverlapRaw) throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
                long vn = RigidContactSolver.NormalVelocity(a, b, c).Raw;
                target[i] = vn < -S / 8 ? (-Fix64.FromRaw(ContactMaterial(c).RestitutionRaw) * Fix64.FromRaw(vn)).Raw : 0;
            }
            if (_settings.WarmStart)
            {
                var warmIdentity = new RigidContactIdentityLookup(cache);
                for (int i = 0; i < contacts.Length; i++)
                {
                    var c = contacts[i]; var a = Read(candidate, c.BodyA); var b = Read(candidate, c.BodyB);
                    for (int cachedIndex = warmIdentity.First(c); cachedIndex >= 0; cachedIndex = warmIdentity.Next(cachedIndex))
                    {
                        var p = cache[cachedIndex];
                        if (!Compatible(p, c, a, b)) continue;
                        normal[i] = p.NormalImpulseRaw; tangent[i] = RigidFrictionSolver.Clamp(p.TangentImpulse, c.Normal, normal[i], ContactMaterial(c).StaticFrictionRaw);
                        var impulse = c.Normal * Fix64.FromRaw(normal[i]) + tangent[i];
                        var warmedA = RigidContactSolver.Apply(a, -impulse, c.Point, true);
                        var warmedB = RigidContactSolver.Apply(b, impulse, c.Point, true);
                        // A stale shape row must still cold-start both endpoints.
                        if (shapeMode && (RigidAngularLimit.Exceeds(warmedA) || RigidAngularLimit.Exceeds(warmedB)))
                        { normal[i] = 0; tangent[i] = default; coldContactCount++; }
                        else { Store(candidate, warmedA); Store(candidate, warmedB); warmCount++; }
                        break;
                    }
                }
                foreach (int j in jointOrder)
                {
                    var d = _joints[j]; var a = Read(candidate, d.BodyA); var b = Read(candidate, d.BodyB);
                    try
                    {
                        if (!RigidJointSolver.TryWarmStart(d, ref a, ref b, ref states[j], HRaw, shapeMode))
                        {
                            states[j] = new(d.Id, default, default, 0, 0);
                            coldJointCount++;
                        }
                    }
                    catch (RigidBodyException e) when (shapeMode && JointCcdProfile && e.Code == "DYNAMICS_BOUNDS")
                    {
                        // WarmStart computes/validates private copies before assigning
                        // its refs. A cached impulse invalid at the current pose may be
                        // discarded, while every freshly solved impulse still obeys all
                        // body bounds. This does not swallow solver/authoring failures.
                        states[j] = new(d.Id,default,default,0,0); coldJointCount++;
                    }
                    Store(candidate, a); Store(candidate, b);
                }
            }
            else for (int j = 0; j < states.Length; j++) states[j] = new(_joints[j].Id, default, default, 0, 0);
            timing?.Boundary(StepTimingPhase.Preparation);
            if (boxFaces && SymmetricFaces(candidate, contacts))
                SolveBoxFaces(candidate, contacts, normal);
            else if (_stabilizationV19Enabled && (_controllerExecutionPolicy == ControllerExecutionPolicy.Dynamic16 || StabilizedPublicPrimitiveContactScope(candidate))
                && _joints.Length == 0 && _meshes.Length == 0 && NoContactRestitution && AnyContactFriction
                && !contacts.Any(c => ActiveKinematic(c.BodyA) || ActiveKinematic(c.BodyB)))
            {
                jobStatistics?.SerialVelocity(RigidSolverJobFallback.StabilizedVelocity);
                SolveStabilizedDynamicVelocityPhase(candidate,states,contacts,target,normal,tangent);
            }
            else if(_jointControllerContactRecovery && _joints.Length!=0)
            {
                jobStatistics?.SerialVelocity(RigidSolverJobFallback.JointControllerVelocity);
                SolveJointControllerVelocityPhase(candidate,states,contacts,target,normal,tangent,jointOrder,
                    ref warmCount,ref coldContactCount);
            }
            else
            {
                if(scheduler is null || !TrySolveVelocityJobs(scheduler,candidate,states,contacts,target,normal,tangent,jointOrder,shapeMode,jobStatistics!,workspaces:velocityWorkspaces))
                {
                    SolveOrdinaryVelocityPhase(candidate,states,contacts,target,normal,tangent,jointOrder,shapeMode,workspace:velocityWorkspaces.Serial,
                        scheduler:scheduler,statistics:jobStatistics);
                }
            }
            timing?.Boundary(StepTimingPhase.Velocity);
            // Workers have drained. Limit the complete velocity solve once,
            // before a drift or an observer can see a private row's overshoot.
            if (shapeMode || contacts.Length != 0 || jointOrder.Length != 0)
                for (int i = 0; i < candidate.Length; i++)
                {
                    candidate[i] = RigidAngularLimit.Finish(candidate[i], _angularClamps);
                    if (shapeMode) RigidContactSolver.Validate(candidate[i]);
                }
            _previewObserver?.Invoke(candidate, contacts);
            var solved = new PersistentContact[contacts.Length];
            for (int i = 0; i < contacts.Length; i++)
            {
                var c = contacts[i]; solved[i] = Cached(c, Read(candidate, c.BodyA), Read(candidate, c.BodyB), normal[i], tangent[i]);
                if (normal[i] > 0 || tangent[i] != default) events.Add(new(substep, c, normal[i], tangent[i]));
            }
            timing?.Boundary(StepTimingPhase.Validation);
            continuousCount += Drift(candidate, HRaw, substep, events,activity,states);
            WakeComponents(candidate,activity);
            timing?.Boundary(StepTimingPhase.Drift);
            int positionIterations = boxFaces && ProjectBoxFaces(candidate) ? 0 : PositionSolve(candidate,activity,substep,events,forces,kicks,scheduler,jobStatistics,positionWorkspace,noChangePositionMemo);
            if (_convergedJointPosition64Enabled) convergedPositionIterations += positionIterations;
            if (_convergedBoxPosition16Enabled) convergedBoxPositionIterations += positionIterations;
            timing?.Boundary(StepTimingPhase.Position);
            if(activity is not null || JointCcdProfile || _jointTypesProfileEnabled || _discreteJointPosition64Enabled)RefreshActivityLimits(candidate,states);
            var refreshed = new List<PersistentContact>(solved.Length);
            var current = ContactsFor(candidate);
            var solvedIdentity = SameUniqueContactOrder(solved, current) ? null : new RigidContactIdentityLookup(solved);
            int ordinal = -1;
            foreach (var c in current)
            {
                var a = Read(candidate, c.BodyA); var b = Read(candidate, c.BodyB);
                ordinal++;
                for (int solvedIndex = solvedIdentity?.First(c) ?? ordinal; solvedIndex >= 0; solvedIndex = solvedIdentity?.Next(solvedIndex) ?? -1)
                {
                    var p = solved[solvedIndex];
                    if (Compatible(p, c, a, b) && (p.NormalImpulseRaw > 0 || p.TangentImpulse != default))
                    { refreshed.Add(Cached(c, a, b, p.NormalImpulseRaw, RigidFrictionSolver.Clamp(p.TangentImpulse, c.Normal, p.NormalImpulseRaw, ContactMaterial(c).StaticFrictionRaw))); break; }
                }
            }
            cache = refreshed.ToArray(); ValidateState(candidate, cache, states);
            if (_previewObserver is { } observe) observe(candidate, ContactsFor(candidate));
            timing?.Boundary(StepTimingPhase.Validation);
        }
        FinishSleepTick(candidate,activity,ref cache,states);
        ValidateState(candidate,cache,states);
        if(activity is not null)ValidateActivity(candidate,activity,checked(Tick+1),cache,states);
        var triggerPairs = FindTriggerPairs(candidate);
        var result = new DynamicsStepResult(events.ToArray(), warmCount, continuousCount, coldJointCount,coldContactCount) { TriggerEvents = TriggerChanges(triggerPairs) };
        if(_controllerExecutionPolicy==ControllerExecutionPolicy.Integrated24)
            for(int i=0;i<candidate.Length;i++)candidate[i]=candidate[i] with { KinematicYawRateRaw=0 };
        if(_controllerExecutionPolicy==ControllerExecutionPolicy.Coupled26)
            for(int i=0;i<candidate.Length;i++)candidate[i]=candidate[i] with { KinematicAngularVelocity=default, CoupledControllerContext=false };
        _bodies = candidate; _cache = cache; _jointStates = states; _triggerPairs = triggerPairs; _pendingKinematicTargets=[]; if(activity is not null)_sleepStates=activity; Tick++;
        LastStatistics = _angularClamps.Result;
        LastConvergedPositionIterationCount = convergedPositionIterations;
        LastConvergedBoxPositionIterationCount = convergedBoxPositionIterations;
        LastCoupledPositionFallbackCount = _coupledPositionFallbacks;
        LastNoChangePositionIterationCount = noChangePositionMemo?.SkippedIterationCount ?? 0;
        LastStaticEmptyPositionIterationCount = _staticEmptyPositionIterations;
        LastPlaneContactRowBuildCount = _planeContactRowBuildCount;
        LastPlaneContactRowReuseCount = _planeContactRowReuseCount;
        PublishRawSphereCcdCounters();
        _lastTickValidationReceiptUsed = tickValidationReceipt is not null;
        if(timing is not null)
        {
            timing.Boundary(StepTimingPhase.Validation);
            double clockScale = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            LastStepTiming=timing.Complete() with {
                PositionJointMilliseconds = _positionJointTicks * clockScale,
                PositionGeometryMilliseconds = _positionGeometryTicks * clockScale,
                PositionCorrectionMilliseconds = _positionCorrectionTicks * clockScale,
                CapsuleBoxMilliseconds = narrowTiming!.BoxMilliseconds,
                CapsuleCapsuleMilliseconds = narrowTiming.CapsuleMilliseconds,
                CapsuleSphereMilliseconds = narrowTiming.SphereMilliseconds,
                PlaneMilliseconds = narrowTiming.PlaneMilliseconds,
                ShapeBoundsMilliseconds = narrowTiming.BoundsMilliseconds };
        }
        StampRagdollSnapshotReceipt();
        LastIdleTickSkipped = false; LastSnapshotLengthReused = false;
        StampIdleTickProof();
        return result;
        }
        catch (RigidBodyException e)
        {
            throw e.WithContext($"tick={Tick}; substep={diagnosticSubstep}; activeProfile={ProfileDescription}; guide=docs/physics-adjustment-guide.md");
        }
    }

    private int PositionSolve(ContactBody[] candidate,BodySleepState[]? activity=null,
        int substep=-1,List<DynamicsImpulseEvent>? events=null,BodyWrench[]? forces=null,BodyImpulse[]? kicks=null,
        JobScheduler? scheduler=null,SolverJobStatisticsBuilder? jobStatistics=null,TickPositionWorkspace? workspace=null,
        NoChangePositionMemo? noChangeMemo=null)
    {
        noChangeMemo?.ResetPhase();
        workspace?.BeginWavePhase();
        _ccdPositionPath = JointCcdProfile || MeshCcdProfile || ManifoldCcdActive ? new long[candidate.Length] : null;
        if (_stabilizationV19Enabled) SettleQuietPlaneSupports(candidate,activity,substep,events,forces,kicks);
        var witnessMemo = activity is null && _meshes.Length == 0 && !CcdPositionGuardActive
            ? workspace?.BeginPositionWitnesses() ?? new PositionWitnessMemo() : null;
        var iterationMemo = !RigidSolverPreparationPolicy.Legacy && activity is null && _meshes.Length == 0
            && !CcdPositionGuardActive && _joints.Length != 0
            && _joints.All(joint => joint.Kind is JointKind.BallSocket or JointKind.Hinge)
            ? workspace?.BeginIterations() ?? new PositionIterationMemo(candidate.Length) : null;
        using var validationReceipt = iterationMemo is not null
            ? RigidBodyValidationReceipt.Begin(BodyCapacity + RigidContactWorld.MaximumPlanes) : null;
        // Fixed accepted Ball/Hinge definitions contribute at least 3/5 rows.
        // An over-capacity metric always falls back without changing any pose;
        // avoid rebuilding its masses/frames on every ordinary position iteration.
        // CCD-required and advanced metrics keep their original creation path.
        bool projectionRowOverflow = false;
        if (!RigidSolverPreparationPolicy.Legacy && !CcdPositionGuardActive && !_jointTypesProfileEnabled)
        {
            int minimumRows = 0;
            foreach (var joint in _joints)
            {
                if (joint.Kind == JointKind.BallSocket) minimumRows += 3;
                else if (joint.Kind == JointKind.Hinge) minimumRows += 5;
                else { minimumRows = 0; break; }
            }
            projectionRowOverflow = minimumRows > RigidShapeJointProjection.MaximumJointRows;
        }
        int iterationCount = 0;
        var coupledSymbolic = _coupledJointPosition64Enabled ? workspace?.Coupled.Symbolic ?? new RigidShapeJointProjection.CoupledSymbolicMemo() : null;
        int iterationBudget = _discreteJointPosition64Enabled ? 64 : PositionIterations;
        for (int iteration = 0; iteration < iterationBudget; iteration++)
        {
            // Preserve the logical iteration budget. Serial/activity passes do
            // not Schedule inside position; no scheduler check is hidden here.
            // After one full reinput match, no private writes occur between the
            // remaining no-op passes. Final residual checks still follow below.
            int remainingIterations = iterationBudget - iteration;
            if (noChangeMemo?.TrySkipRemaining(candidate, activity, remainingIterations) == true)
            {
                iterationCount += remainingIterations;
                break;
            }
            iterationCount++;
            noChangeMemo?.Begin(candidate, activity);
            // The explicit coupled mode accepts an already valid current pose
            // without introducing unnecessary correction or factorization.
            bool coupledJointsCertified = false; RigidContact[]? coupledContacts = null;
            if (_coupledJointPosition64Enabled)
            {
                coupledJointsCertified = CertifyConvergedJointConstraints(candidate);
                if (coupledJointsCertified)
                {
                    long certificateGeometryStarted = StartPositionTiming();
                    coupledContacts = ContactsFor(candidate);
                    FinishPositionTiming(certificateGeometryStarted, ref _positionGeometryTicks);
                    if (coupledContacts.All(contact => contact.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw)) break;
                }
            }
            if(scheduler is not null && TrySolvePositionJobs(scheduler,candidate,activity,witnessMemo,jobStatistics!))
            {
                noChangeMemo?.Complete(candidate, activity);
                if (_convergedBoxPosition16Enabled && CertifyConvergedBoxPosition16(candidate)) break;
                continue;
            }
            if(jobStatistics is not null)jobStatistics.SerialPositionIterations++;
            if (iterationMemo?.TryReplay(candidate) == true)
            {
                if (_positionIterationReuses != long.MaxValue) _positionIterationReuses++;
                if (_convergedJointPosition64Enabled && CertifyConvergedJointPosition(candidate)) break;
                continue;
            }
            iterationMemo?.BeginIteration(candidate);
            if (activity is not null)
            {
                if (_jointControllerContactRecovery && _joints.Length != 0)
                {
                    var samePoseIslands = WakeComponents(candidate, activity, reusePositionGeometry: true);
                    PositionActivityIteration(candidate, activity, samePoseIslands);
                }
                else
                {
                    WakeComponents(candidate, activity);
                    PositionActivityIteration(candidate, activity);
                }
                noChangeMemo?.Complete(candidate, activity);
                continue;
            }
            if (!_convergedBoxPosition16Enabled && iteration == 0 && scheduler is null && StaticEmptyPositionProfile(candidate))
            {
                long geometryStarted = StartPositionTiming();
                var staticContacts = ContactsFor(candidate);
                FinishPositionTiming(geometryStarted, ref _positionGeometryTicks);
                if (staticContacts.Length == 0)
                {
                    // This complete first pass has no rows, Joint corrections,
                    // activity, callbacks or scheduling. No position write can
                    // distinguish the remaining passes on this private input.
                    // Keep the logical budget and the final residual check below.
                    int omitted = iterationBudget - iteration - 1;
                    iterationCount += omitted; _staticEmptyPositionIterations += omitted;
                    break;
                }
            }
            if (_meshes.Length != 0 || candidate.Any(b=>b.Geometry is not null))
            {
                var coupledInput = _coupledJointPosition64Enabled ? workspace?.Rollback(candidate) ?? (ContactBody[])candidate.Clone() : null;
                long jointStarted = StartPositionTiming();
                RigidShapeJointProjection.Projection? projection=null;
                try
                {
                if (_coupledJointPosition64Enabled)
                {
                    bool projected = false;
                    if (RigidShapeJointProjection.TryCreate(candidate, _joints, out var coupledBlock, coupled64: true, coupledSymbolic: coupledSymbolic, coupledWorkspace: workspace?.Coupled))
                    {
                        if (coupledJointsCertified)
                        {
                            // The complete Joint pose already meets its bounds;
                            // this first metric belongs to the unchanged pose.
                            projection = coupledBlock;
                            projected = true;
                        }
                        else
                        {
                        // A failed post-Joint metric restores the full private
                        // input before the deterministic PGS fallback sweep.
                        coupledBlock!.CorrectJoints(candidate, _angularClamps);
                        projected = RigidShapeJointProjection.TryCreate(candidate, _joints, out projection, coupled64: true, coupledSymbolic: coupledSymbolic, coupledWorkspace: workspace?.Coupled);
                        if (!projected) Array.Copy(coupledInput!, candidate, candidate.Length);
                        }
                    }
                    if (!projected)
                    {
                        _coupledPositionFallbacks++;
                        SolveCoupledFallbackJoints(candidate);
                    }
                }
                else if(_joints.Length!=0&&!_convergedJointPosition64Enabled&&!projectionRowOverflow&&RigidShapeJointProjection.TryCreate(candidate,_joints,out var jointBlock,JointCcdProfile || ManifoldCcdActive ? GuardCcdPosition : null))
                {
                    jointBlock!.CorrectJoints(candidate, _angularClamps);
                    if(!RigidShapeJointProjection.TryCreate(candidate,_joints,out projection,JointCcdProfile || ManifoldCcdActive ? GuardCcdPosition : null)&&JointCcdProfile)
                        throw new RigidBodyException("JOINT_CCD_METRIC");
                }
                else if(JointCcdProfile)throw new RigidBodyException("JOINT_CCD_METRIC");
                else foreach(var d in _joints)
                { var a=Read(candidate,d.BodyA);var b=Read(candidate,d.BodyB);var prior=CcdPositionGuardActive?new[]{a,b}:null;RigidJointSolver.SolvePosition(d,ref a,ref b, _angularClamps);if(prior is not null)GuardCcdPosition(prior,[a,b]);Store(candidate,a);Store(candidate,b); }
                FinishPositionTiming(jointStarted, ref _positionJointTicks);
                PositionSolveShapesIteration(candidate,projection,witnessMemo:witnessMemo,
                    suppliedContacts: _coupledJointPosition64Enabled && projection is not null && coupledJointsCertified ? coupledContacts : null,workspace:workspace,contactPreparationScheduler:scheduler,
                    correctionScheduler:scheduler,statistics:jobStatistics);
                }
                catch (RigidBodyException error) when (_coupledJointPosition64Enabled && error.Code == "DYNAMICS_POSITION_LINEAR_RESIDUAL")
                {
                    // A contact RHS is known only after Joint correction. A
                    // failed solve must not retain a partial coupled pose.
                    Array.Copy(coupledInput!, candidate, candidate.Length);
                    _coupledPositionFallbacks++;
                    long fallbackStarted = StartPositionTiming();
                    SolveCoupledFallbackJoints(candidate);
                    FinishPositionTiming(fallbackStarted, ref _positionJointTicks);
                    PositionSolveShapesIteration(candidate, witnessMemo: witnessMemo,workspace:workspace,
                        correctionScheduler:scheduler,statistics:jobStatistics);
                }
                iterationMemo?.CompleteIteration(candidate);
                noChangeMemo?.Complete(candidate, activity);
                if (_convergedJointPosition64Enabled && CertifyConvergedJointPosition(candidate)) break;
                if (_convergedBoxPosition16Enabled && CertifyConvergedBoxPosition16(candidate)) break;
                continue;
            }
            else PositionSolvePrimitiveContacts(candidate,ContactsFor(candidate),scheduler:scheduler,statistics:jobStatistics,workspace:workspace);
            foreach (var d in _joints)
            { var a = Read(candidate, d.BodyA); var b = Read(candidate, d.BodyB); var prior = ManifoldCcdActive ? new[] { a,b } : null; RigidJointSolver.SolvePosition(d, ref a, ref b, _angularClamps); if(prior is not null)GuardCcdPosition(prior,[a,b]); Store(candidate, a); Store(candidate, b); }
            iterationMemo?.CompleteIteration(candidate);
            noChangeMemo?.Complete(candidate, activity);
            if (_convergedJointPosition64Enabled && CertifyConvergedJointPosition(candidate)) break;
            if (_convergedBoxPosition16Enabled && CertifyConvergedBoxPosition16(candidate)) break;
        }
        var residual=ContactsFor(candidate).FirstOrDefault(c=>c.PenetrationRaw>RigidContactWorld.MaximumResidualRaw);
        if (residual.PenetrationRaw>RigidContactWorld.MaximumResidualRaw && RigidCostSample.Current is { } sample)
            sample.Failure = $"residual={residual} a={Read(candidate, residual.BodyA)} b={Read(candidate, residual.BodyB)}";
        if (residual.PenetrationRaw>RigidContactWorld.MaximumResidualRaw)
            throw new RigidBodyException("DYNAMICS_CONTACT_RESIDUAL",candidate.Any(b=>b.Geometry is not null)?$"Tick={Tick},pair={residual.BodyA}/{residual.BodyB},child={residual.ChildA}/{residual.ChildB},depthRaw={residual.PenetrationRaw}":null);
        foreach (var d in _joints)
        {
            var e = RigidJointSolver.Evaluate(d, Read(candidate, d.BodyA), Read(candidate, d.BodyB));
            if (e.AnchorErrorRaw > S / 1024 || e.AxisErrorRaw > S / 1024 || RigidJointSolver.LimitViolationRaw(d, e.AngleRaw) > S / 512)
                throw new RigidBodyException("DYNAMICS_JOINT_RESIDUAL",candidate.Any(b=>b.Geometry is not null)?$"Tick={Tick},joint={d.Id},anchorRaw={e.AnchorErrorRaw},axisRaw={e.AxisErrorRaw},angleRaw={e.AngleRaw}":null);
        }
        return iterationCount;
    }
    private void SolveCoupledFallbackJoints(ContactBody[] candidate)
    {
        foreach (var definition in _joints)
        {
            var a = Read(candidate, definition.BodyA); var b = Read(candidate, definition.BodyB);
            RigidJointSolver.SolvePosition(definition, ref a, ref b, _angularClamps);
            Store(candidate, a); Store(candidate, b);
        }
    }
    private void PositionSolveShapesIteration(ContactBody[] candidate,RigidShapeJointProjection.Projection? projection=null,HashSet<uint>? island=null,ContactBody[]? projectedBodies=null,PositionWitnessMemo? witnessMemo=null,RigidContact[]? suppliedContacts=null,TickPositionWorkspace? workspace=null,IslandBodyLayout? layout=null,JobScheduler? contactPreparationScheduler=null,
        JobScheduler? correctionScheduler=null,SolverJobStatisticsBuilder? statistics=null)
    {
        if (projection is not null) projection.AngularClamps = _angularClamps;
        // Supports first, followed by body contacts in stable identity order.
        long geometryStarted = StartPositionTiming();
        var geometryContacts=suppliedContacts??ContactsFor(candidate); witnessMemo?.BeginGeometry(geometryContacts);
        FinishPositionTiming(geometryStarted, ref _positionGeometryTicks);
        long correctionStarted = StartPositionTiming();
        try
        {
        // Repeat a complete successful, exactly unchanged contact iteration only
        // for the same full inputs. The fixed outer iteration count stays intact.
        if(projection is null && island is null && projectedBodies is null && witnessMemo?.RepeatUnchanged(candidate)==true)
        { return; }
        if (projection is null && island is null && projectedBodies is null && layout is null
            && TrySolveShapePositionWaves(candidate, geometryContacts, witnessMemo, workspace, correctionScheduler, statistics)) return;
        var rows=geometryContacts.OrderBy(c=>_indices.ContainsKey(c.BodyB)?1:0);
        if (_coupledJointPosition64Enabled && projection is not null)
        {
            var batch = workspace?.Batch(geometryContacts.Length) ?? new ContactBatch(geometryContacts.Length);
            var contacts = batch.Contacts;
            // Stable two-way partition is exactly the existing support-first
            // OrderBy. The complete geometry array remains read-only.
            int cursor = 0;
            foreach (var contact in geometryContacts) if (!_indices.ContainsKey(contact.BodyB)) contacts[cursor++] = contact;
            foreach (var contact in geometryContacts) if (_indices.ContainsKey(contact.BodyB)) contacts[cursor++] = contact;
            var pointsA = batch.PointsA; var pointsB = batch.PointsB;
            var depths = batch.Depths; var activations = batch.Activations;
            for (int i = 0; i < contacts.Length; i++)
            {
                var contact = contacts[i]; var a = Read(candidate, contact.BodyA, layout); var b = Read(candidate, contact.BodyB, layout);
                // All witnesses belong to this one unmodified post-Joint pose.
                var pa = a.State.Position + PositionRotate(a, PositionLocal(a, contact.Point));
                var pb = b.State.Position + PositionRotate(b, PositionLocal(b, contact.Point));
                pointsA[i] = pa; pointsB[i] = pb;
                depths[i] = MeshCorrectionDepth(contact, checked(contact.PenetrationRaw - PhysicsVector3.Dot(pb - pa, contact.Normal).Raw));
                activations[i] = MeshPositionActivation(contact);
            }
            if (contactPreparationScheduler is null) projection.CorrectContactBatch(projectedBodies ?? candidate, contacts, pointsA, pointsB, depths, activations);
            else if (projection.CorrectContactBatchJobs(projectedBodies ?? candidate, contacts, pointsA, pointsB, depths, activations, contactPreparationScheduler))
                _coupledContactPreparationBatches++;
            if (projectedBodies is not null) foreach (var body in projectedBodies) Store(candidate, body, layout);
            return;
        }
        var originals=workspace?.Originals(candidate) ?? (ContactBody[])candidate.Clone();
        // A narrow plan may choose the owner loop. Its groups still have the
        // exact stable order, so do not rebuild the same grouping a second time.
        var groups = workspace?.WavePlan is { Shapes: true } plan && ReferenceEquals(plan.Geometry, geometryContacts)
            ? (IEnumerable<RigidContact[]>)plan.Groups
            : rows.GroupBy(c => (c.BodyA, c.BodyB, c.ChildA, c.ChildB)).Select(group => group.ToArray());
        foreach(var contacts in groups)
        {
            var first=contacts[0];var originalA=Read(originals,first.BodyA,layout);var originalB=Read(originals,first.BodyB,layout);
            if(island is not null&&(!originalA.IsStatic&&!island.Contains(first.BodyA)||!originalB.IsStatic&&!island.Contains(first.BodyB)))continue;
            var a=Read(candidate,first.BodyA,layout);var b=Read(candidate,first.BodyB,layout);
            (PhysicsVector3 A,PhysicsVector3 B,long Depth) Witness(RigidContact c,ContactBody ca,ContactBody cb)
            {
                if(witnessMemo is not null && witnessMemo.TryRead(c,originalA,originalB,ca,cb,out var held))return held;
                var pa=ca.State.Position+PositionRotate(ca,PositionLocal(originalA,c.Point));
                var pb=cb.State.Position+PositionRotate(cb,PositionLocal(originalB,c.Point));
                var result=(pa,pb,MeshCorrectionDepth(c,checked(c.PenetrationRaw-PhysicsVector3.Dot(pb-pa,c.Normal).Raw)));
                witnessMemo?.Remember(c,originalA,originalB,ca,cb,result);return result;
            }
            if(projection is not null)
            {
                foreach(var c in contacts)
                {var p=Witness(c,Read(candidate,c.BodyA,layout),Read(candidate,c.BodyB,layout));projection.CorrectContact(projectedBodies??candidate,c,p.A,p.B,p.Depth,MeshPositionActivation(c));
                 if(projectedBodies is not null)foreach(var body in projectedBodies)Store(candidate,body,layout);}
                continue;
            }
            if(contacts.Length==2)
            {
                var prior=CcdPositionGuardActive?new[]{a,b}:null;
                var p0=Witness(first,a,b);var p1=Witness(contacts[1],a,b);
                RigidShapePositionSolver.CorrectPair(ref a,ref b,p0.A,p0.B,first.Normal,p0.Depth,p1.A,p1.B,contacts[1].Normal,p1.Depth,MeshPositionActivation(first));
                if(prior is not null)GuardCcdPosition(prior,[a,b]);
            }
            else foreach(var c in contacts)
            {var prior=CcdPositionGuardActive?new[]{a,b}:null;var p=Witness(c,a,b);RigidShapePositionSolver.Correct(ref a,ref b,p.A,p.B,c.Normal,p.Depth,MeshPositionActivation(c));if(prior is not null)GuardCcdPosition(prior,[a,b]);}
            Store(candidate, RigidAngularLimit.Finish(a, _angularClamps), layout);
            Store(candidate, RigidAngularLimit.Finish(b, _angularClamps), layout);
        }
        if(projection is null && island is null && projectedBodies is null)witnessMemo?.RememberIteration(originals,candidate);
        }
        finally { FinishPositionTiming(correctionStarted, ref _positionCorrectionTicks); }
    }
    private static PhysicsVector3 PositionLocal(ContactBody body, PhysicsVector3 point)
    {
        // Retain the checked conjugation and point difference in their original
        // order. For the same quaternion, its conjugate matrix is exactly the
        // transpose: every signed polynomial and nearest-even result agrees.
        var inverse = body.State.Orientation.Conjugate();
        var relative = point - body.State.Position;
        if (inverse == PhysicsQuaternion.Identity) return relative;
        return !RigidSolverPreparationPolicy.Legacy && body.Geometry is { } geometry
            ? geometry.MatrixForOrientation(body.State.Orientation).Transpose().Transform(relative)
            : inverse.Rotate(relative);
    }
    private static PhysicsVector3 PositionRotate(ContactBody body, PhysicsVector3 local)
        => !RigidSolverPreparationPolicy.Legacy && body.Geometry is { } geometry
            ? geometry.MatrixForOrientation(body.State.Orientation).Transform(local)
            : body.State.Orientation.Rotate(local);
    private void PoseDrift(ContactBody[] candidate, long duration,BodySleepState[]? activity=null)
    {
        if (duration == 0) return;
        AdvanceKinematic(candidate,duration);
        var h = Fix64.FromRaw(duration);
        for (int i = 0; i < candidate.Length; i++)
        {
            var b = candidate[i]; if (b.IsStatic||Sleeping(activity,_indices,b.State.Definition.Id)) continue; var omega = RigidContactSolver.AngularVelocity(b);
            var derivative = new PhysicsQuaternion(omega.XRaw, omega.YRaw, omega.ZRaw, 0) * b.State.Orientation;
            var q = b.State.Orientation + derivative * (h / Fix64.FromInt64(2));
            if (!q.TryNormalize(out q)) throw new RigidBodyException("DYNAMICS_ORIENTATION");
            b = b with { State = b.State with { Position = b.State.Position + b.State.Velocity * h, Orientation = q.Canonicalize() } };
            b = RigidAngularLimit.Finish(b, _angularClamps);
            RigidContactSolver.Validate(b); candidate[i] = b;
        }
    }
    private int Drift(ContactBody[] candidate, long duration, int substep, List<DynamicsImpulseEvent> events,BodySleepState[]? activity=null,JointState[]? jointStates=null)
    {
        if(JointCcdProfile || MeshCcdProfile || ManifoldCcdActive) return DriftJointShapes(candidate,duration,substep,events,activity,jointStates!);
        if ((_continuousBodies.Length != 0 || KinematicProfile) && (_meshes.Length != 0 || candidate.Any(b=>b.Geometry is not null))) return DriftShapes(candidate,duration,substep,events,activity);
        bool pruneSphereCandidates = RawSphereCcdCandidateProfile(candidate);
        int count = 0;
        // Also resolve simultaneous closing impacts at the final endpoint.
        // An event consuming the last raw unit of time must not hide later IDs.
        while (true)
        {
            RigidRawSphereCcdCandidates? sweptCandidates = null;
            (uint Moving, SweepHit Hit)? earliest = null; var time = Fix64.FromRaw(duration);
            foreach (uint id in _continuousBodies)
            {
                if(Sleeping(activity,_indices,id))continue;
                var moving = Read(candidate, id); var displacement = moving.State.Velocity * time;
                void Select(SweepHit? hit)
                {
                    if (hit is not SweepHit s) return; var target = Read(candidate, s.TargetId);
                    // A sweep witness belongs to a future pose. Sphere spin has
                    // zero normal velocity there; using its current COM would
                    // introduce a fictitious omega cross displacement term.
                    if (PhysicsVector3.Dot(target.State.Velocity - moving.State.Velocity, s.Normal).Raw >= -S / 65536) return;
                    if (earliest is not { } e || s.FractionRaw < e.Hit.FractionRaw || s.FractionRaw == e.Hit.FractionRaw && (id < e.Moving || id == e.Moving && s.TargetId < e.Hit.TargetId)) earliest = (id, s);
                }
                uint[]? candidateIds = null;
                if (pruneSphereCandidates)
                {
                    // Build lazily: CCD0 and all-sleep movers create no tree.
                    // Every impact round starts fresh, including duration zero.
                    if (sweptCandidates is null)
                    {
                        sweptCandidates = new RigidRawSphereCcdCandidates(candidate, duration);
                        IncrementPreparationCounter(ref _rawSphereCcdIndexBuildCount);
                    }
                    candidateIds = sweptCandidates.QueryTargets(moving);
                    IncrementPreparationCounter(ref _rawSphereCcdQueryCount);
                    _rawSphereCcdCandidateCount += candidateIds.Length;
                }
                for (int targetIndex = 0; targetIndex < (candidateIds?.Length ?? candidate.Length); targetIndex++)
                {
                    var b = candidateIds is null ? candidate[targetIndex] : candidate[_indices[candidateIds[targetIndex]]];
                    if (b.State.Definition.Id == id || !PhysicalPairAllowed(id,b.State.Definition.Id)) continue;
                    if (candidateIds is not null) IncrementPreparationCounter(ref _rawSphereCcdNarrowPhaseCount);
                    if (b.State.Definition.Shape == RigidShape.Sphere) Select(RigidSweep.SphereAgainstSphere(moving.State, displacement, b.State, b.IsStatic ? default : b.State.Velocity * time));
                    else Select(RigidSweep.SphereAgainstStaticBox(moving.State, displacement, b.State));
                }
                foreach (var plane in _planes) if (PhysicalPairAllowed(id,plane.Id)) Select(RigidSweep.SphereAgainstPlane(moving.State, displacement, plane));
            }
            if (earliest is not { } found) { PoseDrift(candidate, duration,activity); break; }
            if (count == 8) throw new RigidBodyException("DYNAMICS_CCD_IMPACT_LIMIT");
            long advance = (time * Fix64.FromRaw(found.Hit.FractionRaw)).Raw;
            PoseDrift(candidate, advance,activity); duration -= advance;
            WakeComponents(candidate,activity,[found.Moving,found.Hit.TargetId]);
            var a = Read(candidate, found.Moving); var bTarget = Read(candidate, found.Hit.TargetId);
            var contact = new RigidContact(found.Moving, found.Hit.TargetId, 0, found.Hit.Point, found.Hit.Normal, 0);
            var impact = ResolveMaterialImpact(a, bTarget, contact);
            if (impact.NormalImpulseRaw <= 0) throw new RigidBodyException("DYNAMICS_CCD_NO_PROGRESS");
            Store(candidate, impact.BodyA); Store(candidate, impact.BodyB);
            events.Add(new(substep, contact, impact.NormalImpulseRaw, impact.TangentImpulse, true)); count++;
        }
        return count;
    }
    // Contact arrays are sorted by full identity. When every key matches
    // exactly once, ordinal lookup is the same as building singleton chains.
    private static bool SameUniqueContactOrder(PersistentContact[] cache, RigidContact[] contacts)
    {
        if (cache.Length != contacts.Length) return false;
        for (int i = 0; i < cache.Length; i++)
        {
            if (!Same(cache[i], contacts[i])) return false;
            if (i == 0) continue;
            var a = contacts[i - 1]; var b = contacts[i];
            if ((a.BodyA, a.BodyB, a.ChildA, a.ChildB, a.FeatureId)
                .CompareTo((b.BodyA, b.BodyB, b.ChildA, b.ChildB, b.FeatureId)) >= 0) return false;
        }
        return true;
    }

    private void ValidateState(ContactBody[] bodies, PersistentContact[] cache, JointState[] states)
    {
        foreach (var b in bodies) RigidContactSolver.Validate(b);
        if (cache.Length > ContactCacheCapacity || states.Length != _joints.Length) throw new RigidBodyException("DYNAMICS_STATE_COUNT");
        var geometry = ContactsFor(bodies); (uint, uint, uint, uint, ulong)? previous = null;
        var geometryIdentity = cache.Length == 0 || SameUniqueContactOrder(cache, geometry) ? null : new RigidContactIdentityLookup(geometry);
        int ordinal = 0;
        foreach (var p in cache)
        {
            var key = (p.BodyA, p.BodyB, p.ChildA, p.ChildB, p.FeatureId);
            if (previous is { } prior && Comparer<(uint, uint, uint, uint, ulong)>.Default.Compare(prior, key) >= 0) throw new RigidBodyException("DYNAMICS_CACHE_ORDER"); previous = key;
            if (p.NormalImpulseRaw < 0 || p.NormalImpulseRaw > 512 * S) throw new RigidBodyException("DYNAMICS_CACHE_IMPULSE");
            DynamicsMath.Bound(p.TangentImpulse, 512 * S);
            if (Math.Abs(PhysicsVector3.Dot(p.TangentImpulse, p.Normal).Raw) > 64 || p.TangentImpulse.LengthRaw() > (Fix64.FromRaw(p.NormalImpulseRaw) * Fix64.FromRaw(ResolveContactMaterial(p.BodyA, p.BodyB).StaticFrictionRaw)).Raw + 64)
                throw new RigidBodyException("DYNAMICS_CACHE_FRICTION");
            var matching = geometryIdentity?.Matching(p) ?? (Count: 1, First: ordinal++);
            if (matching.Count != 1) throw new RigidBodyException("DYNAMICS_CACHE_GEOMETRY"); var c = geometry[matching.First];
            if (p.Normal != c.Normal || (p.LocalAnchorA - Local(Read(bodies, c.BodyA), c.Point)).LengthRaw() > 64 || (p.LocalAnchorB - Local(Read(bodies, c.BodyB), c.Point)).LengthRaw() > 64)
                throw new RigidBodyException("DYNAMICS_CACHE_GEOMETRY");
        }
        for (int i = 0; i < states.Length; i++)
        {
            var s = states[i]; var j = _joints[i];
            if (s.JointId != j.Id) throw new RigidBodyException("DYNAMICS_JOINT_STATE");
            DynamicsMath.Bound(s.LinearImpulse, 512 * S); DynamicsMath.Bound(s.AlignmentImpulse, 512 * S);
            if (s.LimitImpulseRaw < -512 * S || s.LimitImpulseRaw > 512 * S || s.MotorImpulseRaw < -512 * S || s.MotorImpulseRaw > 512 * S
                || !j.MotorEnabled && s.MotorImpulseRaw != 0 || Math.Abs(s.MotorImpulseRaw) > (Fix64.FromRaw(j.MaximumMotorTorqueRaw) * Fix64.FromRaw(HRaw)).Raw + 64
                || !j.LimitEnabled && s.LimitImpulseRaw != 0 || j.Kind == JointKind.BallSocket && s.AlignmentImpulse != default)
                throw new RigidBodyException("DYNAMICS_JOINT_STATE");
            RigidJointSolver.ValidateState(j, s, Read(bodies, j.BodyA), Read(bodies, j.BodyB), HRaw);
        }
    }
}
