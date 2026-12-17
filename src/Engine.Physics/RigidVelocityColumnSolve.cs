using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    private bool TrySolveColumnVelocityPhase(ContactBody[] candidate, JointState[] states,
        RigidContact[] contacts, long[] target, long[] normal, PhysicsVector3[] tangent,
        int[] jointOrder, bool shapeMode, int[]? contactOrder, VelocityPhaseWorkspace workspace,
        IslandBodyLayout? layout, JobScheduler? scheduler, SolverJobStatisticsBuilder? statistics)
    {
        if (RigidSolverPreparationPolicy.Legacy || _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy
            || _jointTypesProfileEnabled || _continuousBodies.Length != 0 || CcdPositionGuardActive
            || contacts.Length + jointOrder.Length == 0) return false;
        int contactCount = contactOrder?.Length ?? contacts.Length, count = checked(contactCount + jointOrder.Length);
        var columns = workspace.Columns ??= new();
        columns.Begin(Math.Min(checked(candidate.Length + _planes.Length + _meshes.Length), checked(count * 2)),
            reuseBoxPoseValidation: shapeMode && jointOrder.Length == 0 && layout is null
                && (scheduler is null || scheduler.WorkerCount == 1));
        var endpoints = workspace.Endpoints(count);
        int Slot(uint id)
        {
            if (columns.TrySlot(id, out int held)) return held;
            var body = Read(candidate, id, layout);
            int candidateIndex = _indices.TryGetValue(id, out int world) ? layout is null ? world : layout.LocalIndex(world) : -1;
            return columns.Add(body, candidateIndex);
        }
        for (int row = 0; row < count; row++)
        {
            if (row < contactCount)
            { var c = contacts[contactOrder is null ? row : contactOrder[row]]; endpoints[row] = (Slot(c.BodyA), Slot(c.BodyB)); }
            else { var d = _joints[jointOrder[row - contactCount]]; endpoints[row] = (Slot(d.BodyA), Slot(d.BodyB)); }
        }
        var preparations = workspace.Begin(contacts.Length, jointOrder.Length, shapeMode && jointOrder.Length != 0, false);
        var normalMetrics = workspace.NormalMetrics; var frictionMetrics = workspace.FrictionMetrics;
        var memo = _joints.Length == 0 && contacts.Length != 0 ? workspace.Iterations(candidate, normal, tangent) : null;
        // Joint kernels still consume the established BodyMath preparation.
        // Columns serve contact arithmetic; never silently remove Joint reuse.
        using var bodyMath = RigidBodyMathPreparation.BeginReusable(candidate,
            shapeMode && jointOrder.Length != 0, ref workspace.BodyMath);
        RigidConstraintWaves? waves = null;
        if (scheduler is { WorkerCount: > 1 } && count >= 64)
        {
            var writable = workspace.Writable(columns.Count);
            for (int i = 0; i < writable.Length; i++) writable[i] = columns.Writable(i);
            waves = new(endpoints, writable, scheduler, statistics?.MinimumVelocityWaveWidth ?? 16);
        }
        void Row(int row)
        {
            var (ai, bi) = endpoints[row];
            if (row >= contactCount)
            {
                int local = row - contactCount, j = jointOrder[local], stateIndex = layout is null ? j : local;
                var a = columns.Body(ai); var b = columns.Body(bi); var state = states[stateIndex];
                if (shapeMode)
                {
                    if (preparations is null) RigidJointSolver.SolveVelocityCandidate(_joints[j], ref a, ref b, ref state, HRaw);
                    else RigidJointSolver.SolveVelocityCandidate(_joints[j], ref a, ref b, ref state, HRaw, ref preparations[local]);
                }
                else RigidJointSolver.SolveVelocity(_joints[j], ref a, ref b, ref state, HRaw);
                if (columns.Writable(ai)) columns.Write(ai, a.State.Velocity, a.State.AngularMomentum);
                if (columns.Writable(bi)) columns.Write(bi, b.State.Velocity, b.State.AngularMomentum);
                states[stateIndex] = state;
                return;
            }
            int i = contactOrder is null ? row : contactOrder[row]; var c = contacts[i];
            var va = columns.Velocity(ai); var vb = columns.Velocity(bi);
            var la = columns.Momentum(ai); var lb = columns.Momentum(bi);
            var at = va + PhysicsVector3.Cross(columns.Omega(ai, la), c.Point - columns.Position(ai));
            var bt = vb + PhysicsVector3.Cross(columns.Omega(bi, lb), c.Point - columns.Position(bi));
            var error = Fix64.FromRaw(target[i]) - PhysicsVector3.Dot(bt - at, c.Normal);
            if (normalMetrics[i].Raw == 0)
            {
                var sa = PhysicsVector3.Cross(c.Point - columns.Position(ai), c.Normal);
                var sb = PhysicsVector3.Cross(c.Point - columns.Position(bi), c.Normal);
                var k = (columns.InverseMass(ai) + columns.InverseMass(bi)) * PhysicsVector3.Dot(c.Normal, c.Normal)
                    + PhysicsVector3.Dot(sa, columns.InverseResponse(ai, sa)) + PhysicsVector3.Dot(sb, columns.InverseResponse(bi, sb));
                if (k.Raw <= 0) throw new RigidBodyException("CONTACT_EFFECTIVE_MASS"); normalMetrics[i] = k;
            }
            var change = error / normalMetrics[i]; long next = Math.Max(0, checked(normal[i] + change.Raw));
            if (next > 512 * S) throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
            var impulse = c.Normal * Fix64.FromRaw(next - normal[i]);
            try
            {
                columns.Apply(ai, ref va, ref la, -impulse, c.Point, shapeMode);
                columns.Apply(bi, ref vb, ref lb, impulse, c.Point, shapeMode);
            }
            catch (RigidBodyException) when (RigidCostSample.Current is { } sample)
            {
                int pairs = contacts.Count(other => other.BodyA == c.BodyA && other.BodyB == c.BodyB);
                sample.Failure = $"pairRows={pairs} contact={c} impulse={impulse} k={normalMetrics[i].Raw} error={error.Raw} rows={contactCount} a={columns.Body(ai)} b={columns.Body(bi)}";
                throw;
            }
            bool authored = AuthoredContactMaterial(c);
            var material = authored ? ContactMaterial(c) : new PhysicsMaterial(_settings.FrictionRaw, _settings.FrictionRaw);
            var metric = frictionMetrics[i];
            var (x, y) = metric.Determinant == 0 ? RigidFrictionSolver.Tangents(c.Normal) : (metric.X, metric.Y);
            var relative = vb + PhysicsVector3.Cross(columns.Omega(bi, lb), c.Point - columns.Position(bi))
                - va - PhysicsVector3.Cross(columns.Omega(ai, la), c.Point - columns.Position(ai));
            long Metric(PhysicsVector3 first, PhysicsVector3 second)
            {
                var xa = PhysicsVector3.Cross(c.Point - columns.Position(ai), first); var xb = PhysicsVector3.Cross(c.Point - columns.Position(bi), first);
                var ya = PhysicsVector3.Cross(c.Point - columns.Position(ai), second); var yb = PhysicsVector3.Cross(c.Point - columns.Position(bi), second);
                return ((columns.InverseMass(ai) + columns.InverseMass(bi)) * PhysicsVector3.Dot(first, second)
                    + PhysicsVector3.Dot(xa, columns.InverseResponse(ai, ya)) + PhysicsVector3.Dot(xb, columns.InverseResponse(bi, yb))).Raw;
            }
            long kxx = metric.Determinant == 0 ? Metric(x, x) : metric.Kxx;
            long kyy = metric.Determinant == 0 ? Metric(y, y) : metric.Kyy;
            long kxy = metric.Determinant == 0 ? Metric(x, y) : metric.Kxy;
            long vx = PhysicsVector3.Dot(relative, x).Raw, vy = PhysicsVector3.Dot(relative, y).Raw;
            Int128 determinant = metric.Determinant == 0 ? checked((Int128)kxx * kyy - (Int128)kxy * kxy) : metric.Determinant;
            if (determinant <= 0) throw new RigidBodyException("DYNAMICS_TANGENT_MASS");
            long dx = DynamicsMath.Divide(checked(((Int128)vy * kxy - (Int128)vx * kyy) * S), determinant);
            long dy = DynamicsMath.Divide(checked(((Int128)vx * kxy - (Int128)vy * kxx) * S), determinant);
            var nextTangent = RigidFrictionSolver.ClampMaterial(tangent[i] + x * Fix64.FromRaw(dx) + y * Fix64.FromRaw(dy), c.Normal, next, material.StaticFrictionRaw, material.DynamicFrictionRaw);
            DynamicsMath.Bound(nextTangent, 512 * S); var tangentChange = nextTangent - tangent[i];
            columns.Apply(ai, ref va, ref la, -tangentChange, c.Point, shapeMode);
            columns.Apply(bi, ref vb, ref lb, tangentChange, c.Point, shapeMode);
            // A failed row never publishes a partial normal/friction update.
            if (columns.Writable(ai)) columns.Write(ai, va, la); if (columns.Writable(bi)) columns.Write(bi, vb, lb);
            normal[i] = next; tangent[i] = nextTangent; frictionMetrics[i] = new(x, y, kxx, kyy, kxy, determinant);
        }
        for (int iteration = 0; iteration < VelocityIterations; iteration++)
        {
            memo?.Begin(candidate, normal, tangent);
            if (waves is { ParallelWaveCount: > 0 }) waves.Execute(Row);
            else for (int row = 0; row < count; row++) Row(row);
            columns.Flush(candidate); // The old unchanged proof sees current V/L.
            if (memo?.Unchanged(candidate, normal, tangent) == true) break;
        }
        if (statistics is not null)
        {
            if (waves is not { ParallelWaveCount: > 0 }) statistics.SerialVelocity();
            statistics.VelocityColumnBodies = Math.Max(statistics.VelocityColumnBodies, columns.ActiveCount);
            statistics.VelocityPoseValidationReuses += columns.PoseValidationReuses;
            statistics.VelocityWaves += waves?.ParallelWaveCount ?? 0;
            statistics.VelocityWaveJobRanges += waves?.JobRanges ?? 0;
        }
        return true;
    }
}
