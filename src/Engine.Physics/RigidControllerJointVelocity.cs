using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

// Opt-in Joint18 ordinary velocity phase, with dynamic contact connectivity.
public sealed partial class RigidDynamicsWorld
{
    private void SolveJointControllerVelocityPhase(ContactBody[] bodies, JointState[] states,
        RigidContact[] allContacts, long[] baseTargets, long[] allNormal,
        PhysicsVector3[] allTangent, int[] jointOrder, ref int warmCount, ref int coldContactCount)
    {
        if (_controllerExecutionPolicy != ControllerExecutionPolicy.Joint18 || _joints.Length == 0)
            throw new RigidBodyException("JNTCTL_EXECUTION_POLICY");
        var connectedBodies = new HashSet<uint>();
        foreach (int j in jointOrder)
        {
            foreach (uint id in new[] { _joints[j].BodyA, _joints[j].BodyB })
                if (!Read(bodies, id).IsStatic) connectedBodies.Add(id);
        }
        // allContacts are the caller's current physical rows, already filtered
        // for masks, disabled pairs, triggers and sleep. Only responsive dynamic
        // endpoints propagate connectivity; the Actor/Plane/static body cannot
        // bridge separate groups which happen to touch the same terrain.
        bool changed;
        do
        {
            changed = false;
            foreach (var c in allContacts)
            {
                if (!connectedBodies.Contains(c.BodyA) && !connectedBodies.Contains(c.BodyB)) continue;
                if (!Read(bodies, c.BodyA).IsStatic) changed |= connectedBodies.Add(c.BodyA);
                if (!Read(bodies, c.BodyB).IsStatic) changed |= connectedBodies.Add(c.BodyB);
            }
        } while (changed);
        var coupledRows = Enumerable.Range(0, allContacts.Length).Where(i =>
            connectedBodies.Contains(allContacts[i].BodyA) || connectedBodies.Contains(allContacts[i].BodyB)).ToArray();
        var coupled = coupledRows.ToHashSet();
        var freeRows = Enumerable.Range(0, allContacts.Length).Where(i => !coupled.Contains(i)).ToArray();
        if (!RigidShapeJointProjection.TryCreate(bodies, jointOrder.Select(j => _joints[j]).ToArray(),
            out var block, velocityMetric: true)) throw new RigidBodyException("JOINT_CCD_METRIC");
        var metric = block!;
        // IndependentNormalIndices retains the existing 32-row bound for this
        // projected connected solve. Do not add that bound to independent free
        // islands, whose ordinary scalar/cache budgets remain unchanged.
        var rows = metric.IndependentNormalIndices(bodies, coupledRows.Select(i => allContacts[i]).ToArray())
            .Select(i => coupledRows[i]).ToArray();
        var retained = rows.ToHashSet();
        var contacts = rows.Select(i => allContacts[i]).ToArray();
        var normal = rows.Select(i => allNormal[i]).ToArray();
        var tangent = rows.Select(i => allTangent[i]).ToArray();
        var allTargets = new long[allContacts.Length];
        var target = new long[contacts.Length];

        void RefreshTargets()
        {
            foreach (int i in coupledRows)
            {
                var c = allContacts[i];
                allTargets[i] = Math.Max(baseTargets[i],
                    ControllerPredictiveNormalTarget(Read(bodies, c.BodyA), Read(bodies, c.BodyB), c, HRaw));
            }
            for (int i = 0; i < rows.Length; i++) target[i] = allTargets[rows[i]];
        }

        // WarmStart used free mass division for combined N+T. Remove exactly
        // that tangent contribution before projecting velocity through Joints;
        // later passes use the Joint-projected response and reaction instead.
        var connectedContacts = coupledRows.Select(i => allContacts[i]).ToArray();
        var warmNormals = coupledRows.Select(i => allNormal[i]).ToArray();
        var warmTangents = coupledRows.Select(i => allTangent[i]).ToArray();
        metric.ResetJointControllerTangents(bodies, states, connectedContacts, warmNormals, warmTangents, true);
        foreach (int i in coupledRows) allTangent[i] = default;
        Array.Clear(tangent);

        // Keep the existing twelve passes and the existing ordinary Joint solver:
        // motors retain one accumulated h*torque cap for the substep; unilateral
        // limits retain the ordinary remaining-h calculation. CCD adds no motor.
        for (int iteration = 0; iteration < VelocityIterations; iteration++)
        {
            if (iteration != 0)
                metric.ResetJointControllerTangents(bodies, states, contacts, normal, tangent);
            // A contact partition with no dynamic Joint path retains exactly
            // the old scalar normal/friction ordering and accumulated cache.
            // It shares this same twelve-pass loop, not an additional phase.
            foreach (int i in freeRows)
            {
                var c = allContacts[i]; var a = Read(bodies, c.BodyA); var b = Read(bodies, c.BodyB);
                var change = (Fix64.FromRaw(baseTargets[i]) - RigidContactSolver.NormalVelocity(a, b, c))
                    / RigidContactSolver.EffectiveMass(a, b, c);
                long next = Math.Max(0, checked(allNormal[i] + change.Raw));
                if (next > 512 * S) throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
                var impulse = c.Normal * Fix64.FromRaw(next - allNormal[i]); allNormal[i] = next;
                a = RigidContactSolver.Apply(a, -impulse, c.Point, true);
                b = RigidContactSolver.Apply(b, impulse, c.Point, true);
                RigidFrictionSolver.Solve(ref a, ref b, c, next, _settings.FrictionRaw, ref allTangent[i], true);
                Store(bodies, a); Store(bodies, b);
            }
            foreach (int j in jointOrder)
            {
                var d = _joints[j]; var a = Read(bodies, d.BodyA); var b = Read(bodies, d.BodyB);
                RigidJointSolver.SolveVelocityCandidate(d, ref a, ref b, ref states[j], HRaw);
                Store(bodies, a); Store(bodies, b);
            }
            metric.CorrectVelocity(bodies, states);

            if (iteration == 0)
            {
                // WarmStart has already applied every cached free contact row.
                // CorrectVelocity projects their total response into the Joint
                // nullspace. A dropped basis row must therefore undo that
                // projected response before clearing its accumulated cache;
                // clearing amounts alone would leave a physical warm impulse.
                for (int i = 0; i < allContacts.Length; i++)
                {
                    if (!coupled.Contains(i) || retained.Contains(i) || allNormal[i] == 0 && allTangent[i] == default) continue;
                    var c = allContacts[i];
                    var impulse = c.Normal * Fix64.FromRaw(allNormal[i]) + allTangent[i];
                    metric.ContactVelocityImpulse(bodies, states, c, -impulse);
                    allNormal[i] = 0; allTangent[i] = default;
                    warmCount--; coldContactCount++;
                }
            }
            RefreshTargets();
            metric.SolveContactNormals(bodies, states, contacts, target, normal);
            metric.SolveJointControllerFriction(bodies, states, contacts, target, normal, tangent,
                connectedContacts, coupledRows.Select(i => allTargets[i]).ToArray(), _settings.FrictionRaw);
        }

        // A dependent connected contact is omitted only from the solve basis.
        // Check every row in that connected partition, including omitted rows.
        // Free partitions retain the old ordinary solver contract; the caller
        // still checks complete body/CCD/path/position/state invariants.
        RefreshTargets();
        foreach (int i in coupledRows)
        {
            var c = allContacts[i];
            long actual = RigidContactSolver.NormalVelocity(Read(bodies, c.BodyA), Read(bodies, c.BodyB), c).Raw;
            if (actual < allTargets[i] - S / 65536)
                throw new RigidBodyException("JNTCTL_ORDINARY_FULL_NORMAL_RESIDUAL",
                    $"tick={Tick},pair={c.BodyA}/{c.BodyB},feature={c.FeatureId},target={allTargets[i]},actual={actual}");
        }
        for (int i = 0; i < contacts.Length; i++)
        {
            var c = contacts[i];
            long actual = RigidContactSolver.NormalVelocity(Read(bodies, c.BodyA), Read(bodies, c.BodyB), c).Raw;
            if (normal[i] > 0 && Int128.Abs((Int128)actual - target[i]) > S / 65536)
                throw new RigidBodyException("JNTCTL_ORDINARY_NORMAL_RESIDUAL",
                    $"tick={Tick},pair={c.BodyA}/{c.BodyB},normal={normal[i]},target={target[i]},actual={actual}");
            allNormal[rows[i]] = normal[i]; allTangent[rows[i]] = tangent[i];
        }
        foreach (int j in jointOrder)
        {
            var d = _joints[j]; var a = Read(bodies, d.BodyA); var b = Read(bodies, d.BodyB);
            RigidJointSolver.ValidateVelocityCcd(d, a, b, states[j], HRaw);
            var wa = RigidContactSolver.AngularVelocity(a); var wb = RigidContactSolver.AngularVelocity(b);
            var va = a.State.Velocity + PhysicsVector3.Cross(wa, a.State.Orientation.Rotate(d.LocalAnchorA));
            var vb = b.State.Velocity + PhysicsVector3.Cross(wb, b.State.Orientation.Rotate(d.LocalAnchorB));
            long error = (va - vb).LengthRaw();
            if (d.Kind == JointKind.Hinge)
                error = Math.Max(error, PhysicsVector3.Cross(wb - wa, a.State.Orientation.Rotate(d.LocalAxisA)).LengthRaw());
            if ((Fix64.FromRaw(error) * Fix64.FromRaw(HRaw)).Raw > RigidContactWorld.SlopRaw)
                throw new RigidBodyException("JNTCTL_ORDINARY_JOINT_VELOCITY_RESIDUAL",
                    $"tick={Tick},joint={d.Id},velocityRaw={error},remainingRaw={HRaw}");
        }
        // The caller retains its complete final angular/body validation,
        // ordinary cache/event publication, CCD and guarded position solve.
    }
}
