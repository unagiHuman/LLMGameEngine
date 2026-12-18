using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed record SleepSettings(long LinearThresholdRaw = Fix64.Scale / 128,
    long AngularThresholdRaw = Fix64.Scale / 128, uint QuietTicks = 64);
public readonly record struct BodySleepState(uint BodyId, uint IslandId, uint QuietTicks, bool IsSleeping);
public readonly record struct PhysicsIsland(uint Id, uint[] BodyIds, uint[] JointIds, bool IsSleeping);

public sealed partial class RigidDynamicsWorld
{
    public const string ActivityContractId = "physics-island-minid-sleep-tick64-wake-component-limitcache-atomic-v3";
    private readonly SleepSettings? _sleepSettings;
    private BodySleepState[] _sleepStates = [];
    public SleepSettings? SleepConfiguration => _sleepSettings;
    public BodySleepState[] SleepStates => (BodySleepState[])_sleepStates.Clone();
    public PhysicsIsland[] Islands => BuildIslands(_bodies).Select(ids => new PhysicsIsland(ids[0], (uint[])ids.Clone(),
        _joints.Where(j => ids.Contains(j.BodyA) || ids.Contains(j.BodyB)).Select(j => j.Id).ToArray(),
        _sleepSettings is not null && ids.All(id => _sleepStates[_indices[id]].IsSleeping))).ToArray();
    private bool ExtendedProfile => _sleepSettings is not null || _continuousBodies.Length != 0 && (_meshes.Length != 0 || _bodies.Any(b => b.Geometry is not null));
    private static void ValidateSleepSettings(SleepSettings? settings)
    {
        if (settings is not null && (settings.LinearThresholdRaw < 0 || settings.LinearThresholdRaw > S / 16
            || settings.AngularThresholdRaw < 0 || settings.AngularThresholdRaw > S / 16 || settings.QuietTicks is 0 or > 4096))
            throw new RigidBodyException("ACTIVITY_SETTINGS");
    }
    private uint[][] BuildIslands(ContactBody[] bodies, RigidContact[]? contacts = null)
    {
        bool suppliedContacts = contacts is not null;
        if (_activityGraphCache is { } previous && SameActivityGraphOwner(previous, bodies.Length))
        {
            // Unchanged owner/index bounds and the complete Joint witness prove
            // the old pre-contact Join loop is pure and cannot reject this input.
            // Retain its one complete contact call before reusing any graph.
            contacts ??= ContactsFor(bodies);
            if (TryReuseActivityGraph(bodies, contacts, suppliedContacts, out var prepared)) return prepared;
        }
        var parent = Enumerable.Range(0, bodies.Length).ToArray();
        int Find(int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
        void Join(uint a, uint b)
        {
            if (!_indices.TryGetValue(a, out int ai) || !_indices.TryGetValue(b, out int bi) || bodies[ai].IsStatic || bodies[bi].IsStatic) return;
            int ar = Find(ai), br = Find(bi); if (ar == br) return;
            if (bodies[ar].State.Definition.Id < bodies[br].State.Definition.Id) parent[br] = ar; else parent[ar] = br;
        }
        foreach (var joint in _joints) Join(joint.BodyA, joint.BodyB);
        contacts ??= ContactsFor(bodies);
        foreach (var contact in contacts) Join(contact.BodyA, contact.BodyB);
        var graph = Enumerable.Range(0, bodies.Length).Where(i => !bodies[i].IsStatic).GroupBy(Find)
            .Select(g => g.Select(i => bodies[i].State.Definition.Id).Order().ToArray()).OrderBy(g => g[0]).ToArray();
        RememberActivityGraph(bodies, contacts, suppliedContacts, graph);
        return graph;
    }
    private static bool Sleeping(BodySleepState[]? state, Dictionary<uint, int> indices, uint id)
        => state is not null && indices.TryGetValue(id, out int i) && state[i].IsSleeping;
    private bool ConstraintSleeping(BodySleepState[]? state, uint a, uint b)
        => state is not null && (!_indices.TryGetValue(a, out int ai) || _bodies[ai].IsStatic && !ActiveKinematic(a) || state[ai].IsSleeping)
            && (!_indices.TryGetValue(b, out int bi) || _bodies[bi].IsStatic && !ActiveKinematic(b) || state[bi].IsSleeping);
    private uint[][]? WakeComponents(ContactBody[] bodies, BodySleepState[]? state, IEnumerable<uint>? requested = null,
        bool reusePositionGeometry = false)
    {
        if (state is null) return null;
        var wake = requested is null ? new HashSet<uint>() : requested.ToHashSet();
        RigidContact[]? contacts = null;
        if (KinematicProfile)
        {
            // Joint18 position prefix only: no body or geometry changes precede the graph consumer.
            if (reusePositionGeometry) contacts = ContactsFor(bodies);
            wake.UnionWith(KinematicAffected(bodies, contacts));
        }
        foreach (var joint in _joints) if (RigidJointSolver.HasActiveDrive(joint)) { wake.Add(joint.BodyA); wake.Add(joint.BodyB); }
        var islands = BuildIslands(bodies, contacts);
        var memberCounts = ActivityMemberCounts(state);
        foreach (var ids in islands)
        {
            bool hasSleep = ids.Any(id => state[_indices[id]].IsSleeping);
            bool hasAwake = ids.Any(id => !state[_indices[id]].IsSleeping);
            bool changed = ids.Any(id => state[_indices[id]].IslandId != ids[0]) || memberCounts.GetValueOrDefault(ids[0]) != ids.Length;
            if (!ids.Any(wake.Contains) && !(hasSleep && hasAwake) && !changed) continue;
            foreach (uint id in ids) StoreActivityMember(state, _indices[id], new(id, ids[0], 0, false), memberCounts);
        }
        return islands;
    }
    private uint ConstraintIsland(BodySleepState[] state, uint a, uint b)
    {
        uint ai = _indices.TryGetValue(a, out int ax) ? state[ax].IslandId : 0;
        uint bi = _indices.TryGetValue(b, out int bx) ? state[bx].IslandId : 0;
        return ai == 0 ? bi : bi == 0 ? ai : Math.Min(ai, bi);
    }
    private void RefreshActivityLimits(ContactBody[] bodies, JointState[] states)
    {
        for(int i=0;i<_joints.Length;i++)
        {
            if(RigidJointSolver.AdvancedKind(_joints[i].Kind))
            { var advancedDefinition=_joints[i];RigidJointSolver.RefreshAdvancedLimits(advancedDefinition,Read(bodies,advancedDefinition.BodyA),Read(bodies,advancedDefinition.BodyB),ref states[i]);continue; }
            if(states[i].LimitImpulseRaw==0)continue;
            var d=_joints[i];var a=Read(bodies,d.BodyA);var b=Read(bodies,d.BodyB);
            try{RigidJointSolver.ValidateState(d,states[i],a,b,HRaw);}
            catch(RigidBodyException e)when(e.Code=="JOINT_STATE_LIMIT")
            {
                // Position projection can move away from a predictive velocity
                // limit. Its already applied impulse remains in v/L; only the
                // incompatible future warm-start accumulator is discarded.
                states[i]=states[i] with{LimitImpulseRaw=0};
                RigidJointSolver.ValidateState(d,states[i],a,b,HRaw);
            }
        }
    }
    private void PositionActivityIteration(ContactBody[] candidate, BodySleepState[] state, uint[][]? samePoseIslands = null)
    {
        // With no Joint rows and no contacts the entire iteration is a no-op.
        // Keep the full contact validation, and never reuse nonempty contacts
        // across island corrections that can change later geometry.
        if (LargeScaleProfileEnabled && _joints.Length == 0 && ContactsFor(candidate).Length == 0) return;
        foreach (var ids in samePoseIslands ?? BuildIslands(candidate))
        {
            if (ids.All(id => state[_indices[id]].IsSleeping)) continue;
            var members = ids.ToHashSet();
            var local = candidate.Where(b => b.IsStatic || members.Contains(b.State.Definition.Id)).ToArray();
            var joints = _joints.Where(j => members.Contains(j.BodyA) || members.Contains(j.BodyB)).ToArray();
            RigidShapeJointProjection.Projection? projection = null;
            if (joints.Length != 0 && RigidShapeJointProjection.TryCreate(local, joints, out var block,JointCcdProfile || ManifoldCcdActive ? GuardCcdPosition : null))
            {
                block!.CorrectJoints(local, _angularClamps);
                if(!RigidShapeJointProjection.TryCreate(local, joints, out projection,JointCcdProfile || ManifoldCcdActive ? GuardCcdPosition : null)&&JointCcdProfile)
                    throw new RigidBodyException("JOINT_CCD_METRIC");
            }
            else if(JointCcdProfile&&joints.Length!=0)throw new RigidBodyException("JOINT_CCD_METRIC");
            else foreach (var j in joints)
            {
                int ai = Array.FindIndex(local, b => b.State.Definition.Id == j.BodyA), bi = Array.FindIndex(local, b => b.State.Definition.Id == j.BodyB);
                var a = local[ai]; var b = local[bi]; var prior=CcdPositionGuardActive?new[]{a,b}:null;RigidJointSolver.SolvePosition(j, ref a, ref b, _angularClamps);if(prior is not null)GuardCcdPosition(prior,[a,b]); local[ai] = a; local[bi] = b;
            }
            foreach (var b in local) Store(candidate, b);
            PositionSolveShapesIteration(candidate, projection, members, projection is null ? null : local);
        }
    }
    private void FinishSleepTick(ContactBody[] bodies, BodySleepState[]? state, ref PersistentContact[] cache, JointState[] joints)
    {
        if (state is null || _sleepSettings is null) return;
        var driven=KinematicProfile?KinematicAffected(bodies):[];
        var memberCounts = ActivityMemberCounts(state);
        foreach (var ids in BuildIslands(bodies))
        {
            bool sameMembers = ids.All(id => state[_indices[id]].IslandId == ids[0])
                && memberCounts.GetValueOrDefault(ids[0]) == ids.Length;
            bool quiet = ids.All(id => bodies[_indices[id]].State.Velocity.LengthRaw() <= _sleepSettings.LinearThresholdRaw
                && RigidContactSolver.AngularVelocity(bodies[_indices[id]]).LengthRaw() <= _sleepSettings.AngularThresholdRaw)
                && !ids.Any(driven.Contains) && !_joints.Any(j => RigidJointSolver.HasActiveDrive(j) && (ids.Contains(j.BodyA) || ids.Contains(j.BodyB)));
            // Sleep removes the outgoing velocity certificate used by one-way
            // curve CCD. Do not freeze a body while that certificate is still
            // required to pass through the back of a mesh.
            if (quiet && MeshCcdProfile)
                quiet = MeshStoppedIslandSupported(bodies,ids);
            uint count = quiet ? Math.Min(_sleepSettings.QuietTicks, sameMembers ? checked(ids.Min(id => state[_indices[id]].QuietTicks) + 1) : 1) : 0;
            bool asleep = count == _sleepSettings.QuietTicks;
            foreach (uint id in ids)
            {
                int i = _indices[id]; StoreActivityMember(state, i, new(id, ids[0], count, asleep), memberCounts);
                if (asleep) bodies[i] = bodies[i] with { State = bodies[i].State with { Velocity = default, AngularMomentum = default } };
            }
        }
        cache = cache.Where(p => !ConstraintSleeping(state, p.BodyA, p.BodyB)).ToArray();
        for (int i = 0; i < _joints.Length; i++) if (ConstraintSleeping(state, _joints[i].BodyA, _joints[i].BodyB)) joints[i] = new(_joints[i].Id, default, default, 0, 0);
    }
    private bool MeshStoppedIslandSupported(ContactBody[] bodies,uint[] ids) => ids.All(id => _meshes.All(mesh => !PhysicalPairAllowed(id,mesh.Id) || RigidMeshCollision.AgainstMesh(
        bodies[_indices[id]] with { State = bodies[_indices[id]].State with { Velocity = default, AngularMomentum = default } }, mesh, true)
        .All(c => c.PenetrationRaw <= MeshCcdPositionTargetRaw)));
    private void ValidateActivity(ContactBody[] bodies, BodySleepState[] state, long tick, PersistentContact[]? cache=null, JointState[]? jointStates=null)
    {
        if (_sleepSettings is null) { if (state.Length != 0) throw new RigidBodyException("ACTIVITY_STATE"); return; }
        if (state.Length != bodies.Length) throw new RigidBodyException("ACTIVITY_COUNT");
        var graph = BuildIslands(bodies);
        foreach (var ids in graph)
        {
            var first = state[_indices[ids[0]]];
            foreach (uint id in ids)
            {
                var s = state[_indices[id]]; var b = bodies[_indices[id]];
                if (s.BodyId != id || s.IslandId != ids[0] || s.QuietTicks != first.QuietTicks || s.IsSleeping != first.IsSleeping
                    || s.QuietTicks > _sleepSettings.QuietTicks || s.QuietTicks > (ulong)tick || s.IsSleeping != (s.QuietTicks == _sleepSettings.QuietTicks)
                    || s.IsSleeping && (b.State.Velocity != default || b.State.AngularMomentum != default)
                    || s.QuietTicks > 0 && (b.State.Velocity.LengthRaw() > _sleepSettings.LinearThresholdRaw || RigidContactSolver.AngularVelocity(b).LengthRaw() > _sleepSettings.AngularThresholdRaw)) throw new RigidBodyException("ACTIVITY_STATE");
            }
            if (first.QuietTicks > 0 && _joints.Any(j => RigidJointSolver.HasActiveDrive(j) && (ids.Contains(j.BodyA) || ids.Contains(j.BodyB)))) throw new RigidBodyException("ACTIVITY_MOTOR_STATE");
            if(KinematicProfile&&first.QuietTicks>0&&ids.Any(KinematicAffected(bodies).Contains))throw new RigidBodyException("ACTIVITY_KINEMATIC_STATE");
            if (MeshCcdProfile && first.QuietTicks > 0 && !MeshStoppedIslandSupported(bodies,ids)) throw new RigidBodyException("ACTIVITY_MESH_STOP");
        }
        for (int i = 0; i < bodies.Length; i++) if (bodies[i].IsStatic && state[i] != new BodySleepState(bodies[i].State.Definition.Id, 0, 0, false)) throw new RigidBodyException("ACTIVITY_STATIC");
        if ((cache??_cache).Any(p => ConstraintSleeping(state,p.BodyA,p.BodyB)) || (jointStates??_jointStates).Where((s,i)=>ConstraintSleeping(state,_joints[i].BodyA,_joints[i].BodyB)).Any(s=>s.LinearImpulse!=default||s.AlignmentImpulse!=default||s.LimitImpulseRaw!=0||s.MotorImpulseRaw!=0||s.Advanced!=default)) throw new RigidBodyException("ACTIVITY_SLEEP_ACCUMULATOR");
    }
}
