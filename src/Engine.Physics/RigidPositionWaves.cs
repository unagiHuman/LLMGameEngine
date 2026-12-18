using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // One position phase owns a plan. Geometry identity proves exactly the
    // same ordered groups; poses and originals are read anew each iteration.
    private sealed class PositionWavePlan(RigidContact[] geometry, bool shapes, RigidContact[][] groups,
        RigidConstraintWaves waves)
    {
        internal readonly RigidContact[] Geometry = geometry;
        internal readonly bool Shapes = shapes;
        internal readonly RigidContact[][] Groups = groups;
        internal readonly RigidConstraintWaves Waves = waves;
        internal PositionWitnessMemo[]? Witnesses;
        internal bool Reported;
    }

    private bool PositionWavesEligible(JobScheduler? scheduler, RigidContact[] geometry)
        => scheduler is { WorkerCount: > 1 } && geometry.Length >= 64
            && !RigidSolverPreparationPolicy.Legacy && _sleepSettings is null && _meshes.Length == 0
            && !CcdPositionGuardActive && _continuousBodies.Length == 0
            && _controllerExecutionPolicy == ControllerExecutionPolicy.Legacy;

    private PositionWavePlan PlanPositionWaves(ContactBody[] candidate, RigidContact[] geometry, bool shapes,
        JobScheduler scheduler, SolverJobStatisticsBuilder statistics, TickPositionWorkspace? workspace)
    {
        if (workspace?.WavePlan is { } held && ReferenceEquals(held.Geometry, geometry) && held.Shapes == shapes)
            return held;
        RigidContact[][] groups = shapes
            ? geometry.OrderBy(c => _indices.ContainsKey(c.BodyB) ? 1 : 0)
                .GroupBy(c => (c.BodyA, c.BodyB, c.ChildA, c.ChildB)).Select(g => g.ToArray()).ToArray()
            : geometry.GroupBy(c => (c.BodyA, c.BodyB)).Select(g => new[]
                { g.OrderByDescending(c => c.PenetrationRaw).ThenBy(c => c.ChildA).ThenBy(c => c.ChildB).ThenBy(c => c.FeatureId).First() }).ToArray();
        var slots = new Dictionary<uint, int>(); var writable = new List<bool>();
        int Slot(uint id)
        {
            if (slots.TryGetValue(id, out int prior)) return prior;
            int index = slots.Count; slots.Add(id, index); writable.Add(!Read(candidate, id).IsStatic); return index;
        }
        var endpoints = new (int A, int B)[groups.Length];
        for (int row = 0; row < groups.Length; row++) endpoints[row] = (Slot(groups[row][0].BodyA), Slot(groups[row][0].BodyB));
        var plan = new PositionWavePlan(geometry, shapes, groups,
            new(endpoints, writable.ToArray(), scheduler, statistics.MinimumPositionWaveWidth));
        if (workspace is not null) workspace.WavePlan = plan;
        return plan;
    }

    private static void ReportPositionWaves(PositionWavePlan plan, SolverJobStatisticsBuilder statistics)
    {
        if (!plan.Reported)
        {
            statistics.PositionWaves += plan.Waves.ParallelWaveCount;
            statistics.PositionWaveJobRanges += plan.Waves.JobRanges;
            statistics.PositionWaveGroups = Math.Max(statistics.PositionWaveGroups, plan.Groups.Length);
            plan.Reported = true;
        }
        // Both hooks are reached after PositionSolve counted one owner fallback
        // iteration. This completed graph replaces precisely that increment.
        statistics.SerialPositionIterations--;
    }

    private bool TrySolveShapePositionWaves(ContactBody[] candidate, RigidContact[] geometry,
        PositionWitnessMemo? ownerMemo, TickPositionWorkspace? workspace,
        JobScheduler? scheduler, SolverJobStatisticsBuilder? statistics)
    {
        if (statistics is null || !statistics.PositionWavesEnabled || !PositionWavesEligible(scheduler, geometry)) return false;
        var plan = PlanPositionWaves(candidate, geometry, true, scheduler!, statistics, workspace);
        if (plan.Waves.ParallelWaveCount == 0) return false;
        var originals = workspace?.Originals(candidate) ?? (ContactBody[])candidate.Clone();
        if (plan.Witnesses is null)
        {
            if (workspace is not null) plan.Witnesses = workspace.GroupWitnesses(plan.Groups);
            else
            {
                plan.Witnesses = new PositionWitnessMemo[plan.Groups.Length];
                for (int row = 0; row < plan.Groups.Length; row++)
                { var memo = new PositionWitnessMemo(); memo.BeginGeometry(plan.Groups[row]); plan.Witnesses[row] = memo; }
            }
        }
        var witnesses = plan.Witnesses;
        plan.Waves.Execute(row =>
        {
            // Each group has one writer and owns its pure witness scratch.
            // Never transfer the owner's ThreadStatic validation receipt.
            var contacts = plan.Groups[row]; var first = contacts[0];
            var originalA = Read(originals, first.BodyA); var originalB = Read(originals, first.BodyB);
            var a = Read(candidate, first.BodyA); var b = Read(candidate, first.BodyB);
            var memo = witnesses[row];
            (PhysicsVector3 A, PhysicsVector3 B, long Depth) Witness(RigidContact contact, ContactBody ca, ContactBody cb)
            {
                if (memo.TryRead(contact, originalA, originalB, ca, cb, out var held)) return held;
                var pa = ca.State.Position + PositionRotate(ca, PositionLocal(originalA, contact.Point));
                var pb = cb.State.Position + PositionRotate(cb, PositionLocal(originalB, contact.Point));
                var result = (pa, pb, MeshCorrectionDepth(contact, checked(contact.PenetrationRaw - PhysicsVector3.Dot(pb - pa, contact.Normal).Raw)));
                memo.Remember(contact, originalA, originalB, ca, cb, result); return result;
            }
            if (contacts.Length == 2)
            {
                var p0 = Witness(first, a, b); var p1 = Witness(contacts[1], a, b);
                RigidShapePositionSolver.CorrectPair(ref a, ref b, p0.A, p0.B, first.Normal, p0.Depth,
                    p1.A, p1.B, contacts[1].Normal, p1.Depth, MeshPositionActivation(first));
            }
            else foreach (var contact in contacts)
            {
                var p = Witness(contact, a, b);
                RigidShapePositionSolver.Correct(ref a, ref b, p.A, p.B, contact.Normal, p.Depth, MeshPositionActivation(contact));
            }
            // Static/kinematic bodies and synthetic supports are shared reads.
            // A same-value struct assignment is still a concurrent write.
            if (!a.IsStatic) Store(candidate, RigidAngularLimit.Finish(a, _angularClamps));
            if (!b.IsStatic) Store(candidate, RigidAngularLimit.Finish(b, _angularClamps));
        });
        ownerMemo?.RememberIteration(originals, candidate);
        ReportPositionWaves(plan, statistics); return true;
    }

    private bool TrySolvePrimitivePositionWaves(ContactBody[] candidate, RigidContact[] geometry,
        JobScheduler? scheduler, SolverJobStatisticsBuilder? statistics, TickPositionWorkspace? workspace)
    {
        if (statistics is null || !statistics.PositionWavesEnabled || !PositionWavesEligible(scheduler, geometry)) return false;
        var plan = PlanPositionWaves(candidate, geometry, false, scheduler!, statistics, workspace);
        if (plan.Waves.ParallelWaveCount == 0) return false;
        plan.Waves.Execute(row =>
        {
            var contact = plan.Groups[row][0];
            if (contact.PenetrationRaw > RigidContactWorld.MaximumOverlapRaw) throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
            if (contact.PenetrationRaw <= RigidContactWorld.SlopRaw) return;
            var a = Read(candidate, contact.BodyA); var b = Read(candidate, contact.BodyB);
            var ia = RigidContactSolver.InverseMass(a); var ib = RigidContactSolver.InverseMass(b); var sum = ia + ib;
            var correction = Fix64.FromRaw(Math.Min(S / 4,
                (Fix64.FromRaw(contact.PenetrationRaw - RigidContactWorld.SlopRaw) * Fix64.FromRaw(3 * S / 4)).Raw));
            if (!a.IsStatic) a = a with { State = a.State with { Position = a.State.Position - contact.Normal * (correction * ia / sum) } };
            if (!b.IsStatic) b = b with { State = b.State with { Position = b.State.Position + contact.Normal * (correction * ib / sum) } };
            if (!a.IsStatic) Store(candidate, a);
            if (!b.IsStatic) Store(candidate, b);
        });
        ReportPositionWaves(plan, statistics); return true;
    }
}
