using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using System.Runtime.ExceptionServices;

namespace Engine.Physics;

[Flags]
public enum RigidSolverJobFallback
{
    None = 0,
    SingleActiveIsland = 1,
    StabilizedVelocity = 2,
    JointControllerVelocity = 4,
    ActivityPosition = 8,
    JointPosition = 16,
    MeshPosition = 32,
    CcdPosition = 64,
    UnownedConstraint = 128,
    ExactPositionMemo = 256
}

/// <summary>Derived observations from the last successful StepJobs; not part of saved state.</summary>
public readonly record struct RigidSolverJobStatistics(int WorkerCount, int VelocityIslandJobs,
    int PositionIslandJobs, int MaxIslandCount, int SerialVelocityPhases, int SerialPositionIterations,
    RigidSolverJobFallback FallbackReasons)
{
    /// <summary>Actual scheduled jobs; a large-world job can solve several independent islands.</summary>
    public int VelocityJobRanges { get; init; }
    public int PositionJobRanges { get; init; }
    /// <summary>Dependency waves actually scheduled; counts phase structure, not repeated dispatches.</summary>
    public int VelocityWaves { get; init; }
    public int VelocityWaveJobRanges { get; init; }
    /// <summary>Position contact dependency graph structure; not repeated dispatch count.</summary>
    public int PositionWaves { get; init; }
    public int PositionWaveJobRanges { get; init; }
    public int PositionWaveGroups { get; init; }
    /// <summary>Maximum number of writable bodies packed for one velocity phase across all islands.</summary>
    public int VelocityColumnBodies { get; init; }
    /// <summary>Same-worker successful immutable Box pose checks reused during velocity phases.</summary>
    public int VelocityPoseValidationReuses { get; init; }
    public long NarrowphaseBodyPairs { get; init; }
    public int NarrowphaseJobRanges { get; init; }
}

public sealed partial class RigidDynamicsWorld
{
    public RigidSolverJobStatistics LastSolverJobStatistics { get; private set; }

    /// <summary>
    /// Batches body-pair Narrowphase and runs independent velocity components or
    /// conflict-free canonical dependency waves on caller-owned workers.
    /// Independent position islands retain their existing execution. Contact position
    /// waves require the explicit trial API. Publication stays atomic.
    /// </summary>
    public DynamicsStepResult StepJobs(JobScheduler scheduler, IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null)
        => StepJobsCore(scheduler, wrenches, impulses, forceVelocityWaves: false, forcePositionWaves: false);

    /// <summary>
    /// Explicit trial of narrower canonical velocity dependency waves. Preserves
    /// ordinary numerical order; synchronization may outweigh parallel work.
    /// </summary>
    public DynamicsStepResult StepJobsWithVelocityWaves(JobScheduler scheduler, IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null)
        => StepJobsCore(scheduler, wrenches, impulses, forceVelocityWaves: true, forcePositionWaves: false);

    /// <summary>Explicit trial of contact position dependency waves. Synchronization
    /// may outweigh parallel work. Joint projection and CCD retain owner execution.</summary>
    public DynamicsStepResult StepJobsWithPositionWaves(JobScheduler scheduler, IEnumerable<BodyWrench>? wrenches = null,
        IEnumerable<BodyImpulse>? impulses = null)
        => StepJobsCore(scheduler, wrenches, impulses, forceVelocityWaves: false, forcePositionWaves: true);

    private DynamicsStepResult StepJobsCore(JobScheduler scheduler, IEnumerable<BodyWrench>? wrenches,
        IEnumerable<BodyImpulse>? impulses, bool forceVelocityWaves, bool forcePositionWaves)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        // Validate pool lifetime/busy/worker reentrancy even if the phase later has zero jobs.
        scheduler.Schedule(new JobGraph()).Complete();
        using var contactBatch = RigidContactBatchScope.Begin(scheduler);
        var statistics = new SolverJobStatisticsBuilder(scheduler.WorkerCount, forceVelocityWaves, forcePositionWaves);
        try
        {
            var result = StepCandidate(wrenches, impulses, scheduler, statistics);
            LastSolverJobStatistics = statistics.Build() with
            { NarrowphaseBodyPairs = contactBatch.Statistics.BodyPairJobs, NarrowphaseJobRanges = contactBatch.Statistics.JobRanges };
            return result;
        }
        finally { _kinematicStepMoving = null; _kinematicCcdResponders = null; }
    }

    private sealed class SolverJobStatisticsBuilder(int workerCount, bool forceVelocityWaves = false, bool forcePositionWaves = false)
    {
        internal int MinimumVelocityWaveWidth => forceVelocityWaves ? 6 : 16;
        internal bool PositionWavesEnabled => forcePositionWaves;
        internal int MinimumPositionWaveWidth => forcePositionWaves ? 6 : 16;
        internal int VelocityIslandJobs, PositionIslandJobs, MaxIslandCount;
        internal int VelocityJobRanges, PositionJobRanges;
        internal int VelocityWaves, VelocityWaveJobRanges, VelocityColumnBodies;
        internal int VelocityPoseValidationReuses;
        internal int PositionWaves, PositionWaveJobRanges, PositionWaveGroups;
        internal int SerialVelocityPhases, SerialPositionIterations;
        internal RigidSolverJobFallback FallbackReasons;
        internal void SerialVelocity(RigidSolverJobFallback reason = RigidSolverJobFallback.None)
        { SerialVelocityPhases++; FallbackReasons |= reason; }
        internal RigidSolverJobStatistics Build() => new(workerCount, VelocityIslandJobs, PositionIslandJobs,
            MaxIslandCount, SerialVelocityPhases, SerialPositionIterations, FallbackReasons)
            { VelocityJobRanges = VelocityJobRanges, PositionJobRanges = PositionJobRanges,
              VelocityWaves = VelocityWaves, VelocityWaveJobRanges = VelocityWaveJobRanges, VelocityColumnBodies = VelocityColumnBodies,
              VelocityPoseValidationReuses = VelocityPoseValidationReuses,
              PositionWaves = PositionWaves, PositionWaveJobRanges = PositionWaveJobRanges, PositionWaveGroups = PositionWaveGroups };
    }

    // This exact loop is shared by the original serial route and each private island job.
    // Memo eligibility deliberately depends on the whole world's joints, not the local row set.
    private void SolveOrdinaryVelocityPhase(ContactBody[] candidate, JointState[] states,
        RigidContact[] contacts, long[] target, long[] normal, PhysicsVector3[] tangent,
        int[] jointOrder, bool shapeMode, int[]? contactOrder = null, VelocityPhaseWorkspace? workspace = null,
        IslandBodyLayout? layout = null, JobScheduler? scheduler = null, SolverJobStatisticsBuilder? statistics = null)
    {
        workspace ??= new();
        if (TrySolveColumnVelocityPhase(candidate, states, contacts, target, normal, tangent,
            jointOrder, shapeMode, contactOrder, workspace, layout, scheduler, statistics)) return;
        statistics?.SerialVelocity();
        bool prepareBodyMath = shapeMode && (contacts.Length != 0 || jointOrder.Length != 0) && !RigidSolverPreparationPolicy.Legacy
            && _controllerExecutionPolicy == ControllerExecutionPolicy.Legacy && !_jointTypesProfileEnabled
            && _continuousBodies.Length == 0 && !CcdPositionGuardActive;
        using var bodyMath = RigidBodyMathPreparation.BeginReusable(candidate, prepareBodyMath, ref workspace.BodyMath);
        bool prepareJoints = prepareBodyMath && jointOrder.Length != 0;
        bool prepareContacts = !RigidSolverPreparationPolicy.Legacy;
        var jointPreparations = workspace.Begin(contacts.Length, jointOrder.Length, prepareJoints, prepareContacts);
        var normalMetrics = workspace.NormalMetrics; var frictionMetrics = workspace.FrictionMetrics;
        var contactBodyA = workspace.ContactBodyA; var contactBodyB = workspace.ContactBodyB;
        var iterationMemo = _joints.Length == 0 && contacts.Length != 0 ? workspace.Iterations(candidate, normal, tangent) : null;
        bool unchangedIteration = false;
        for (int iteration = 0; iteration < VelocityIterations; iteration++)
        {
            if (unchangedIteration) continue;
            iterationMemo?.Begin(candidate, normal, tangent);
            for (int row = 0; row < (contactOrder?.Length ?? contacts.Length); row++)
            {
                int i = contactOrder is null ? row : contactOrder[row];
                var c = contacts[i];
                int ai = prepareContacts ? contactBodyA[i] : -1, bi = prepareContacts ? contactBodyB[i] : -1;
                // Resolve lazily at the original A then B Read sites. Ordinary
                // velocity iterations preserve IDs, pose and layout; always read
                // the current candidate's velocity and momentum, never a snapshot.
                var a = ai > 0 ? candidate[ai - 1] : Read(candidate, c.BodyA, layout);
                var b = bi > 0 ? candidate[bi - 1] : Read(candidate, c.BodyB, layout);
                if (ai == 0)
                {
                    if (_indices.TryGetValue(c.BodyA, out int worldA) && _indices.TryGetValue(c.BodyB, out int worldB))
                    {
                        ai = (layout is null ? worldA : layout.LocalIndex(worldA)) + 1;
                        bi = (layout is null ? worldB : layout.LocalIndex(worldB)) + 1;
                    }
                    else ai = bi = -1;
                    contactBodyA[i] = ai; contactBodyB[i] = bi;
                }
                var velocityError = Fix64.FromRaw(target[i]) - RigidContactSolver.NormalVelocity(a, b, c);
                if (normalMetrics[i].Raw == 0) normalMetrics[i] = RigidContactSolver.EffectiveMass(a, b, c);
                var change = velocityError / normalMetrics[i];
                long next = Math.Max(0, checked(normal[i] + change.Raw));
                if (next > 512 * S) throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
                var impulse = c.Normal * Fix64.FromRaw(next - normal[i]); normal[i] = next;
                a = RigidContactSolver.Apply(a, -impulse, c.Point, shapeMode); b = RigidContactSolver.Apply(b, impulse, c.Point, shapeMode);
                SolveContactFrictionPrepared(ref a, ref b, c, next, ref tangent[i], shapeMode, ref frictionMetrics[i]);
                if (ai > 0) { candidate[ai - 1] = a; candidate[bi - 1] = b; }
                else { Store(candidate, a, layout); Store(candidate, b, layout); }
            }
            for (int jointRow = 0; jointRow < jointOrder.Length; jointRow++)
            {
                int j = jointOrder[jointRow];
                int stateIndex = layout is null ? j : jointRow;
                var d = _joints[j]; var a = Read(candidate, d.BodyA, layout); var b = Read(candidate, d.BodyB, layout);
                if (shapeMode)
                {
                    if (jointPreparations is null) RigidJointSolver.SolveVelocityCandidate(d, ref a, ref b, ref states[stateIndex], HRaw);
                    else RigidJointSolver.SolveVelocityCandidate(d, ref a, ref b, ref states[stateIndex], HRaw, ref jointPreparations[jointRow]);
                }
                else RigidJointSolver.SolveVelocity(d, ref a, ref b, ref states[stateIndex], HRaw);
                Store(candidate, a, layout); Store(candidate, b, layout);
            }
            unchangedIteration = iterationMemo?.Unchanged(candidate, normal, tangent) == true;
        }
    }

    private bool TrySolveVelocityJobs(JobScheduler scheduler, ContactBody[] candidate, JointState[] states,
        RigidContact[] contacts, long[] target, long[] normal, PhysicsVector3[] tangent, int[] jointOrder,
        bool shapeMode, SolverJobStatisticsBuilder statistics, VelocitySolveWorkspace? workspaces = null)
    {
        if (contacts.Length == 0 && jointOrder.Length == 0)
        {
            statistics.FallbackReasons |= RigidSolverJobFallback.SingleActiveIsland;
            return false;
        }
        var islands = SolverIslands(candidate, contacts, jointOrder, out bool unowned);
        statistics.MaxIslandCount = Math.Max(statistics.MaxIslandCount, islands.Length);
        if (unowned || islands.Length < 2)
        {
            statistics.FallbackReasons |= unowned ? RigidSolverJobFallback.UnownedConstraint : RigidSolverJobFallback.SingleActiveIsland;
            return false;
        }
        var graph = new JobGraph();
        var outputs = new VelocityIslandOutput[islands.Length];
        var jobs = new Action[islands.Length];
        try
        {
            for (int i = 0; i < islands.Length; i++)
            {
                var island = islands[i]; var workspace = workspaces?.Island(i) ?? new();
                var output = CreateVelocityIslandOutput(candidate, island, contacts, target, states, normal, tangent, workspace);
                outputs[i] = output;
                jobs[i] = () => SolveOrdinaryVelocityPhase(output.Bodies, output.States, output.Inputs.Contacts, output.Inputs.Target,
                    output.Normal, output.Tangent, island.JointIndices, shapeMode, workspace: workspace, layout: output.Layout);
            }
            int jobRanges = AddSolverIslandJobs(graph, jobs, scheduler.WorkerCount);
            CompleteSolverGraph(scheduler, graph);
            // Stable minimum body ID order, merging only each island's dynamic authority and rows.
            int columnBodies = 0;
            for (int i = 0; i < islands.Length; i++)
            {
                var island = islands[i]; var output = outputs[i];
                columnBodies += workspaces?.Island(i).Columns?.ActiveCount ?? 0;
                if (island.ContactIndices.Length + island.JointIndices.Length != 0)
                    statistics.VelocityPoseValidationReuses += workspaces?.Island(i).Columns?.PoseValidationReuses ?? 0;
                foreach (int bodyIndex in island.BodyIndices) candidate[bodyIndex] = output.Bodies[output.Layout.LocalIndex(bodyIndex)];
                for (int localIndex = 0; localIndex < island.JointIndices.Length; localIndex++)
                    states[island.JointIndices[localIndex]] = output.States[localIndex];
                for (int localIndex = 0; localIndex < island.ContactIndices.Length; localIndex++)
                {
                    int contactIndex = island.ContactIndices[localIndex];
                    normal[contactIndex] = output.Normal[localIndex]; tangent[contactIndex] = output.Tangent[localIndex];
                }
            }
            statistics.VelocityIslandJobs += islands.Length;
            statistics.VelocityColumnBodies = Math.Max(statistics.VelocityColumnBodies, columnBodies);
            statistics.VelocityJobRanges += jobRanges;
            return true;
        }
        finally
        {
            // Setup has no scheduled workers; Complete drains before returning
            // or rethrowing. Keep Geometry references only through the merge.
            foreach (var output in outputs) output?.Inputs.ClearBodyReferences();
        }
    }

    private VelocityIslandOutput CreateVelocityIslandOutput(ContactBody[] candidate, SolverIsland island,
        RigidContact[] contacts, long[] target, JointState[] states, long[] normal, PhysicsVector3[] tangent,
        VelocityPhaseWorkspace workspace)
    {
        var members = new HashSet<int>(island.BodyIndices);
        void Include(uint id)
        {
            // Plane and Mesh proxies retain their original synthesis in Read.
            // Every rigid endpoint, including a shared Static, is copied here.
            if (_indices.TryGetValue(id, out int worldIndex)) members.Add(worldIndex);
        }
        foreach (int contactIndex in island.ContactIndices)
        { var contact = contacts[contactIndex]; Include(contact.BodyA); Include(contact.BodyB); }
        foreach (int jointIndex in island.JointIndices)
        { var joint = _joints[jointIndex]; Include(joint.BodyA); Include(joint.BodyB); }
        var inputs = workspace.IslandArrays(members.Count, island.ContactIndices.Length, island.JointIndices.Length);
        try
        {
            for (int local = 0; local < inputs.Contacts.Length; local++) inputs.Contacts[local] = contacts[island.ContactIndices[local]];
            for (int local = 0; local < inputs.Target.Length; local++) inputs.Target[local] = target[island.ContactIndices[local]];
            members.CopyTo(inputs.WorldIndices); Array.Sort(inputs.WorldIndices);
            // Exact world-index sorting keeps the coordinator's canonical ID order.
            for (int local = 0; local < inputs.Bodies.Length; local++) inputs.Bodies[local] = candidate[inputs.WorldIndices[local]];
            for (int local = 0; local < inputs.States.Length; local++) inputs.States[local] = states[island.JointIndices[local]];
            for (int local = 0; local < inputs.Normal.Length; local++) inputs.Normal[local] = normal[island.ContactIndices[local]];
            for (int local = 0; local < inputs.Tangent.Length; local++) inputs.Tangent[local] = tangent[island.ContactIndices[local]];
            var layout = new IslandBodyLayout(inputs.Bodies, inputs.WorldIndices);
            return new(inputs.Bodies, inputs.States, inputs.Normal, inputs.Tangent, layout, inputs);
        }
        catch
        {
            // An incompletely filled output has not been registered or scheduled.
            inputs.ClearBodyReferences(); throw;
        }
    }

    private bool TrySolvePositionJobs(JobScheduler scheduler, ContactBody[] candidate, BodySleepState[]? activity,
        PositionWitnessMemo? witnessMemo, SolverJobStatisticsBuilder statistics)
    {
        var reason = RigidSolverJobFallback.None;
        if (activity is not null) reason |= RigidSolverJobFallback.ActivityPosition;
        if (_joints.Length != 0) reason |= RigidSolverJobFallback.JointPosition;
        if (_meshes.Length != 0) reason |= RigidSolverJobFallback.MeshPosition;
        if (CcdPositionGuardActive) reason |= RigidSolverJobFallback.CcdPosition;
        if (reason != RigidSolverJobFallback.None) { statistics.FallbackReasons |= reason; return false; }

        // Geometry is computed once on the coordinator. Workers never call ContactsFor, whose
        // transient caches and CCD state belong to the owner. Rebuild closure every iteration.
        var contacts = ContactsFor(candidate);
        bool shapes = candidate.Any(body => body.Geometry is not null);
        if (shapes)
        {
            witnessMemo?.BeginGeometry(contacts);
            if (witnessMemo?.RepeatUnchanged(candidate) == true)
            {
                statistics.SerialPositionIterations++;
                statistics.FallbackReasons |= RigidSolverJobFallback.ExactPositionMemo;
                return true;
            }
        }
        if (contacts.Length == 0)
        {
            statistics.FallbackReasons |= RigidSolverJobFallback.SingleActiveIsland;
            return false;
        }
        var islands = SolverIslands(candidate, contacts, [], out bool unowned);
        statistics.MaxIslandCount = Math.Max(statistics.MaxIslandCount, islands.Length);
        if (unowned || islands.Length < 2)
        {
            statistics.FallbackReasons |= unowned ? RigidSolverJobFallback.UnownedConstraint : RigidSolverJobFallback.SingleActiveIsland;
            return false;
        }
        var before = shapes && witnessMemo is not null ? (ContactBody[])candidate.Clone() : null;
        var graph = new JobGraph(); var outputs = new IslandBodyLayout[islands.Length];
        var jobs = new Action[islands.Length];
        for (int i = 0; i < islands.Length; i++)
        {
            var island = islands[i]; var layout = CreateIslandBodyLayout(candidate, island, contacts); outputs[i] = layout;
            var rows = island.ContactIndices.Select(index => contacts[index]).ToArray();
            jobs[i] = () =>
            {
                if (shapes) PositionSolveShapesIteration(layout.Bodies, suppliedContacts: rows, layout: layout);
                else PositionSolvePrimitiveContacts(layout.Bodies, rows, layout);
            };
        }
        int jobRanges = AddSolverIslandJobs(graph, jobs, scheduler.WorkerCount);
        CompleteSolverGraph(scheduler, graph);
        for (int i = 0; i < islands.Length; i++)
            foreach (int bodyIndex in islands[i].BodyIndices) candidate[bodyIndex] = outputs[i].Bodies[outputs[i].LocalIndex(bodyIndex)];
        if (before is not null) witnessMemo!.RememberIteration(before, candidate);
        statistics.PositionIslandJobs += islands.Length;
        statistics.PositionJobRanges += jobRanges;
        return true;
    }

    private void PositionSolvePrimitiveContacts(ContactBody[] candidate, RigidContact[] contacts, IslandBodyLayout? layout = null,
        JobScheduler? scheduler = null, SolverJobStatisticsBuilder? statistics = null, TickPositionWorkspace? workspace = null)
    {
        if (layout is null && TrySolvePrimitivePositionWaves(candidate, contacts, scheduler, statistics, workspace)) return;
        var representatives = workspace?.WavePlan is { Shapes: false } plan && ReferenceEquals(plan.Geometry, contacts)
            ? plan.Groups.Select(group => group[0])
            : contacts.GroupBy(c => (c.BodyA, c.BodyB)).Select(pair => pair.OrderByDescending(x => x.PenetrationRaw)
                .ThenBy(x => x.ChildA).ThenBy(x => x.ChildB).ThenBy(x => x.FeatureId).First());
        foreach (var c in representatives)
        {
            if (c.PenetrationRaw > RigidContactWorld.MaximumOverlapRaw) throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
            if (c.PenetrationRaw <= RigidContactWorld.SlopRaw) continue;
            var a = Read(candidate, c.BodyA, layout); var b = Read(candidate, c.BodyB, layout);
            var prior = ManifoldCcdActive ? new[] { a, b } : null;
            var ia = RigidContactSolver.InverseMass(a); var ib = RigidContactSolver.InverseMass(b); var sum = ia + ib;
            var correction = Fix64.FromRaw(Math.Min(S / 4, (Fix64.FromRaw(c.PenetrationRaw - RigidContactWorld.SlopRaw) * Fix64.FromRaw(3 * S / 4)).Raw));
            if (!a.IsStatic) a = a with { State = a.State with { Position = a.State.Position - c.Normal * (correction * ia / sum) } };
            if (!b.IsStatic) b = b with { State = b.State with { Position = b.State.Position + c.Normal * (correction * ib / sum) } };
            if (prior is not null) GuardCcdPosition(prior, [a, b]);
            Store(candidate, a, layout); Store(candidate, b, layout);
        }
    }

    private sealed record VelocityIslandOutput(ContactBody[] Bodies, JointState[] States, long[] Normal, PhysicsVector3[] Tangent,
        IslandBodyLayout Layout, RigidVelocityIslandArrays Inputs);
    private sealed record SolverIsland(int[] BodyIndices, int[] ContactIndices, int[] JointIndices);

    // Explicit private indexing accompanies every compact candidate, including
    // its originals copy. No World field changes meaning while jobs are active.
    private sealed class IslandBodyLayout(ContactBody[] bodies, int[] localWorldIndices)
    {
        internal ContactBody[] Bodies { get; } = bodies;
        internal int LocalIndex(int worldIndex)
        {
            int local = Array.BinarySearch(localWorldIndices, worldIndex);
            if (local < 0) throw new RigidBodyException("DYNAMICS_ISLAND_CLOSURE");
            return local;
        }
    }

    private IslandBodyLayout CreateIslandBodyLayout(ContactBody[] candidate, SolverIsland island, RigidContact[] contacts)
    {
        var members = new HashSet<int>(island.BodyIndices);
        void Include(uint id)
        {
            // Plane and Mesh proxies retain their original synthesis in Read.
            // Every rigid endpoint, including a shared Static, is copied here.
            if (_indices.TryGetValue(id, out int worldIndex)) members.Add(worldIndex);
        }
        foreach (int contactIndex in island.ContactIndices)
        { var contact = contacts[contactIndex]; Include(contact.BodyA); Include(contact.BodyB); }
        foreach (int jointIndex in island.JointIndices)
        { var joint = _joints[jointIndex]; Include(joint.BodyA); Include(joint.BodyB); }
        var localWorldIndices = members.Order().ToArray();
        var bodies = new ContactBody[localWorldIndices.Length];
        // The coordinator candidate has the accepted canonical Body ID order
        // indexed by _indices. Sorting just the closure retains that same order.
        for (int local = 0; local < localWorldIndices.Length; local++)
            bodies[local] = candidate[localWorldIndices[local]];
        return new(bodies, localWorldIndices);
    }

    private int AddSolverIslandJobs(JobGraph graph, Action[] jobs, int workerCount)
    {
        if (!LargeScaleProfileEnabled || jobs.Length < 16)
        {
            foreach (var job in jobs) graph.Add(job);
            return jobs.Length;
        }
        // Canonical islands are independent. Contiguous ranges retain the first
        // failing island's order both within a job and across scheduler job IDs.
        // Every range drains before the coordinator merges any numeric output.
        int ranges = Math.Min(workerCount, jobs.Length);
        for (int range = 0; range < ranges; range++)
        {
            int begin = range * jobs.Length / ranges;
            int end = (range + 1) * jobs.Length / ranges;
            graph.Add(() => { for (int i = begin; i < end; i++) jobs[i](); });
        }
        return ranges;
    }

    private SolverIsland[] SolverIslands(ContactBody[] bodies, RigidContact[] contacts, int[] jointOrder, out bool unowned)
    {
        var parent = Enumerable.Range(0, bodies.Length).ToArray(); var active = new bool[bodies.Length];
        bool Dynamic(uint id, out int index) => _indices.TryGetValue(id, out index) && !bodies[index].IsStatic && !bodies[index].IsKinematic;
        int Find(int index)
        {
            while (parent[index] != index) { parent[index] = parent[parent[index]]; index = parent[index]; }
            return index;
        }
        bool Connect(uint a, uint b)
        {
            bool da = Dynamic(a, out int ai), db = Dynamic(b, out int bi);
            if (da) active[ai] = true; if (db) active[bi] = true;
            if (da && db)
            {
                int ar = Find(ai), br = Find(bi);
                if (ar != br)
                {
                    if (bodies[ar].State.Definition.Id < bodies[br].State.Definition.Id) parent[br] = ar;
                    else parent[ar] = br;
                }
            }
            return da || db;
        }
        unowned = false;
        foreach (var contact in contacts) if (!Connect(contact.BodyA, contact.BodyB)) unowned = true;
        foreach (int jointIndex in jointOrder)
        { var joint = _joints[jointIndex]; if (!Connect(joint.BodyA, joint.BodyB)) unowned = true; }
        int Owner(uint a, uint b) => Dynamic(a, out int index) || Dynamic(b, out index) ? Find(index) : -1;
        var members = Enumerable.Range(0, bodies.Length).Where(index => active[index]).GroupBy(Find)
            .OrderBy(group => bodies[group.Key].State.Definition.Id).ToArray();
        var rootToIsland = new int[bodies.Length]; Array.Fill(rootToIsland, -1);
        var contactRows = new List<int>[members.Length]; var jointRows = new List<int>[members.Length];
        for (int i = 0; i < members.Length; i++)
        { rootToIsland[members[i].Key] = i; contactRows[i] = []; jointRows[i] = []; }
        for (int i = 0; i < contacts.Length; i++)
        {
            int root = Owner(contacts[i].BodyA, contacts[i].BodyB);
            if (root >= 0) contactRows[rootToIsland[root]].Add(i);
        }
        foreach (int jointIndex in jointOrder)
        {
            var joint = _joints[jointIndex]; int root = Owner(joint.BodyA, joint.BodyB);
            if (root >= 0) jointRows[rootToIsland[root]].Add(jointIndex);
        }
        var result = new SolverIsland[members.Length];
        for (int i = 0; i < members.Length; i++)
            result[i] = new(members[i].OrderBy(index => bodies[index].State.Definition.Id).ToArray(),
                contactRows[i].ToArray(), jointRows[i].ToArray());
        return result;
    }

    private static void CompleteSolverGraph(JobScheduler scheduler, JobGraph graph)
    {
        try { scheduler.Schedule(graph).Complete(); }
        catch (JobExecutionException exception)
        {
            // Preserve the physics API's concrete failure after every independent worker drained.
            ExceptionDispatchInfo.Capture(exception.InnerException!).Throw();
            throw;
        }
    }
}
