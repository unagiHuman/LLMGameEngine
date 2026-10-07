using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

// Joint18 constrained friction. Call only with at least one affected Joint.
internal static partial class RigidShapeJointProjection
{
    internal const string JointControllerFrictionContractId =
        "physics-joint18-friction-jointnormal-batchschur32-cone64-alpha32-reset-counterlambda-relativework-atomic-v1";
    private const int JointFrictionAlphaIterations = 32;
    private const long JointFrictionVelocityResidualRaw = S / 65536;

    internal sealed partial class Projection
    {
        // Ordinary warm tangents were applied as free contact impulses, combined
        // with their cached normals. Undo that exact rounded combined warm, and
        // reapply the same normal through the same mass division. This leaves
        // normal warm amounts and existing free Joint warm contributions intact.
        // Later tangents were Joint-projected: undo their projected contribution
        // plus Joint reaction. Counter normals stay in normal[] and in physics.
        internal void ResetJointControllerTangents(ContactBody[] bodies, JointState[] states,
            RigidContact[] contacts, long[] normal, PhysicsVector3[] tangent, bool freeWarmStart = false)
        {
            CheckIndices(bodies);
            if (contacts.Length > 32 || normal.Length != contacts.Length || tangent.Length != contacts.Length)
                throw new RigidBodyException("JNTCTL_FRICTION_LAYOUT");
            if (tangent.All(t => t == default)) return;
            if (freeWarmStart)
            {
                var next = (ContactBody[])bodies.Clone();
                for (int i = 0; i < contacts.Length; i++)
                {
                    if (tangent[i] == default) continue;
                    var c = contacts[i];
                    var n = c.Normal * Fix64.FromRaw(normal[i]); var combined = n + tangent[i];
                    void RemoveWarm(uint id, bool bodyA)
                    {
                        if (!_indices.TryGetValue(id, out int b) || next[b].IsStatic) return;
                        var state = next[b].State; var mass = Fix64.FromRaw(state.Definition.MassRaw);
                        // Do not replace division by multiplication with a
                        // rounded inverse mass, or combine separate divides.
                        var velocity = combined / mass - n / mass;
                        var arm = c.Point - state.Position;
                        var angular = PhysicsVector3.Cross(arm, combined) - PhysicsVector3.Cross(arm, n);
                        if (!bodyA) { velocity = -velocity; angular = -angular; }
                        next[b] = next[b] with { State = state with
                            { Velocity = state.Velocity + velocity, AngularMomentum = state.AngularMomentum + angular } };
                    }
                    RemoveWarm(c.BodyA, true); RemoveWarm(c.BodyB, false);
                }
                foreach (var body in next) RigidContactSolver.Validate(body, false);
                Array.Copy(next, bodies, bodies.Length);
            }
            else
            {
                var rows = contacts.Select((c, i) => ContactRow(bodies, c, -tangent[i])).ToArray();
                var free = JointFrictionFreeResponse(rows, bodies.Length);
                var reaction = Solve(_inverse, _rows.Select(r => checked(-Dot(r, free))).ToArray());
                ApplyVelocity(bodies, states, reaction, rows);
            }
            Array.Clear(tangent);
        }

        internal void SolveJointControllerFriction(ContactBody[] bodies, JointState[] states,
            RigidContact[] contacts, long[] targets, long[] normal, PhysicsVector3[] tangent,
            RigidContact[] allContacts, long[] allTargets, long frictionRaw, bool allowQuantizedRest = false, PhysicsMaterial[]? materials = null)
        {
            CheckIndices(bodies);
            int count = contacts.Length;
            if (count > 32 || allContacts.Length > 32 || normal.Length != count
                || targets.Length != count || tangent.Length != count || allTargets.Length != allContacts.Length)
                throw new RigidBodyException("JNTCTL_FRICTION_LAYOUT");
            if (frictionRaw < 0 || frictionRaw > 2 * S) throw new RigidBodyException("DYNAMICS_FRICTION");
            if (materials is not null && materials.Length != count) throw new RigidBodyException("MATERIAL_FRICTION_LAYOUT");
            if (materials is not null) foreach (var material in materials) material.Validate();
            var coefficients = materials is null ? null : materials.Select(m => m.StaticFrictionRaw).ToArray();
            // One batch starts from the zero-cone interior after reset and the
            // existing Joint/normal solve. An earlier coordinate reaching its
            // cone boundary cannot block a later coordinate's counter normal.
            if (tangent.Any(t => t != default)) throw new RigidBodyException("JNTCTL_FRICTION_NOT_RESET");
            if (!JointFrictionFeasible(bodies, contacts, targets, normal, tangent,
                allContacts, allTargets, frictionRaw, coefficients)) throw new RigidBodyException("JNTCTL_FRICTION_START");
            // Explicit v19 full-normal/combined-work is D/public no-Joint only.
            // Body identity/layout has already been checked. A Joint reaction
            // must not escape the actual combined contact-row work certificate.
            if (allowQuantizedRest && (_rows.Length != 0 || states.Length != 0))
                throw new RigidBodyException("STB19_FRICTION_JOINT_SCOPE");
            if (count == 0 || (coefficients is null ? frictionRaw == 0 : coefficients.All(f => f == 0))) return; // Authored zero, never a fallback.

            var active = Enumerable.Range(0, count).Where(i => normal[i] > 0).ToArray();
            var normals = active.Select(i => ContactRow(bodies, contacts[i], contacts[i].Normal)).ToArray();
            var normalResponse = normals.Select(JointFrictionProjectedResponse).ToArray();
            var k = new long[active.Length, active.Length];
            for (int i = 0; i < active.Length; i++)
                for (int j = 0; j < active.Length; j++) k[i, j] = Dot(normals[i], normalResponse[j]);
            for (int i = 0; i < active.Length; i++)
                for (int j = 0; j < i; j++)
                    k[i, j] = k[j, i] = DynamicsMath.Divide(checked((Int128)k[i, j] + k[j, i]), 2);
            // Reuse the existing LDL pivot64/inverse4096 certificates. This
            // matrix contains at most 32 independent active normal rows; there
            // is no enlarged 2*contactCount tangent inverse or Joint row budget.
            if (!PositiveMetric(k) || !TryInverse(k, out var inverse))
                throw new RigidBodyException("JNTCTL_FRICTION_NORMAL_METRIC");

            Motion[] LockedResponse(Row row)
            {
                var response = JointFrictionProjectedResponse(row);
                var counter = Solve(inverse, normals.Select(n => checked(-Dot(n, response))).ToArray());
                var cancel = Combine(normalResponse, counter, bodies.Length);
                for (int i = 0; i < response.Length; i++)
                    response[i] = new(response[i].Linear + cancel[i].Linear, response[i].Angular + cancel[i].Angular);
                return response;
            }
            var beforeVelocity = JointFrictionVelocities(bodies);
            var proposal = new PhysicsVector3[count];
            bool[]? skippedRest = null;
            for (int index = 0; index < count; index++)
            {
                if (normal[index] == 0) continue;
                var c = contacts[index];
                var (x, y) = RigidFrictionSolver.Tangents(c.Normal);
                var rowX = ContactRow(bodies, c, x); var rowY = ContactRow(bodies, c, y);
                var responseX = LockedResponse(rowX); var responseY = LockedResponse(rowY);
                long xx = Dot(rowX, responseX), yy = Dot(rowY, responseY);
                long xy = DynamicsMath.Divide(checked((Int128)Dot(rowX, responseY) + Dot(rowY, responseX)), 2);
                Int128 determinant = checked((Int128)xx * yy - (Int128)xy * xy);
                long trace = checked(xx + yy);
                if (xx < -64 || yy < -64 || determinant < checked(-4096 * (Int128)Math.Max(1, trace)))
                    throw new RigidBodyException("JOINT_CCD_TANGENT_MASS");
                long vx = Dot(rowX, beforeVelocity), vy = Dot(rowY, beforeVelocity);
                long dx, dy;
                if (determinant > 64 && xx > 64 && yy > 64)
                {
                    dx = DynamicsMath.Divide(checked(((Int128)vy * xy - (Int128)vx * yy) * S), determinant);
                    dy = DynamicsMath.Divide(checked(((Int128)vx * xy - (Int128)vy * xx) * S), determinant);
                }
                else if (trace <= 64) { dx = dy = 0; }
                else
                {
                    // Existing bounded rank-one pseudoinverse. A completely
                    // fixed tangent genuinely has no impulse response DOF.
                    dx = DynamicsMath.Divide(checked(-((Int128)xx * vx + (Int128)xy * vy) * S), checked((Int128)trace * trace));
                    dy = DynamicsMath.Divide(checked(-((Int128)xy * vx + (Int128)yy * vy) * S), checked((Int128)trace * trace));
                }
                proposal[index] = x * Fix64.FromRaw(dx) + y * Fix64.FromRaw(dy);
                if (materials is not null && materials[index].StaticFrictionRaw != materials[index].DynamicFrictionRaw)
                {
                    var material = materials[index];
                    long capacity = (Fix64.FromRaw(material.StaticFrictionRaw) * Fix64.FromRaw(normal[index])).Raw;
                    if (proposal[index].LengthRaw() > capacity)
                    {
                        coefficients![index] = material.DynamicFrictionRaw;
                        proposal[index] = RigidFrictionSolver.Clamp(proposal[index], c.Normal, normal[index], material.DynamicFrictionRaw);
                    }
                }
                if(allowQuantizedRest)
                {
                    // Private v19 proposal uses the existing cone64 shell.
                    // This quantized shell differs from the strict authored mu*N disk.
                    // Final exact cones and both actual-work guards remain authority.
                    long capacity=checked((Fix64.FromRaw(coefficients?[index] ?? frictionRaw)*Fix64.FromRaw(normal[index])).Raw+64);
                    long length=RigidShapeGeometry.LengthCeiling(proposal[index]);
                    if(length>capacity)
                        proposal[index]=proposal[index]*Fix64.FromRaw(DynamicsMath.Divide(checked((Int128)capacity*S),length));
                }
                // Keep the original clipped proposal for Candidate(S).
            }
            if (proposal.All(p => p == default)) return;

            ContactBody[]? selectedBodies = null; JointState[]? selectedStates = null;
            long[]? selectedNormal = null; PhysicsVector3[]? selectedTangent = null;
            int roundedZeroRefusals = 0, coneRefusals = 0, normalRefusals = 0, jointRefusals = 0, workRefusals = 0;
            int restRefusals = 0;
            bool originalFullTWorkRejected = false;
            bool Candidate(long alpha)
            {
                // Reconstruct the entire rounded batch at this alpha. Scaling
                // a previously rounded generalized response is not equivalent.
                var delta = proposal.Select(p => p * Fix64.FromRaw(alpha)).ToArray();
                if (delta.All(t => t == default)) { roundedZeroRefusals++; return false; }
                var tangentRows = contacts.Select((c, i) => ContactRow(bodies, c, delta[i])).ToArray();
                var tangentFree = JointFrictionFreeResponse(tangentRows, bodies.Length);
                var tangentReaction = Solve(_inverse, _rows.Select(r => checked(-Dot(r, tangentFree))).ToArray());
                var projected = Combine(_responses, tangentReaction, bodies.Length);
                for (int i = 0; i < projected.Length; i++)
                    projected[i] = new(projected[i].Linear + tangentFree[i].Linear, projected[i].Angular + tangentFree[i].Angular);
                long[] counter;
                long[] nextNormal;
                if (allowQuantizedRest)
                {
                    // No intermediate Apply or bounds validation of tangent-only bodies.
                    var trialVelocity = new Motion[bodies.Length];
                    for (int i = 0; i < trialVelocity.Length; i++)
                        trialVelocity[i] = new(beforeVelocity[i].Linear+projected[i].Linear,
                            beforeVelocity[i].Angular+projected[i].Angular);
                    nextNormal = SolveStabilizedFrictionNormalAmounts(bodies,contacts,targets,normal,trialVelocity);
                    counter = new long[count];
                    for (int i = 0; i < count; i++) counter[i] = checked(nextNormal[i]-normal[i]);
                }
                else
                {
                    counter = Solve(inverse, normals.Select(n => checked(-Dot(n, projected))).ToArray());
                    nextNormal = (long[])normal.Clone();
                    for (int i = 0; i < active.Length; i++)
                        nextNormal[active[i]] = checked(nextNormal[active[i]] + counter[i]);
                }
                if (!JointFrictionCones(contacts, nextNormal, delta, frictionRaw, coefficients)) { coneRefusals++; return false; }

                Row[] rows;
                if (allowQuantizedRest)
                {
                    rows = new Row[count + count]; Array.Copy(tangentRows,rows,count);
                    for (int i = 0; i < count; i++)
                        rows[count+i] = ContactRow(bodies,contacts[i],contacts[i].Normal*Fix64.FromRaw(counter[i]));
                }
                else
                {
                    rows = new Row[count + active.Length]; Array.Copy(tangentRows, rows, count);
                    for (int i = 0; i < active.Length; i++)
                        rows[count + i] = ContactRow(bodies, contacts[active[i]], contacts[active[i]].Normal * Fix64.FromRaw(counter[i]));
                }
                var free = JointFrictionFreeResponse(rows, bodies.Length);
                var reaction = Solve(_inverse, _rows.Select(r => checked(-Dot(r, free))).ToArray());
                var nextBodies = (ContactBody[])bodies.Clone(); var nextStates = (JointState[])states.Clone();
                // Exactly one combined private Apply per tested batch. Existing
                // body/Joint bounds exceptions remain fatal; this candidate does
                // not catch metrics/layout/overflow or reinterpret them as idle.
                ApplyVelocity(nextBodies, nextStates, reaction, rows);
                if (!JointFrictionFeasible(nextBodies, contacts, targets, nextNormal, delta,
                    allContacts, allTargets, frictionRaw, coefficients)) { normalRefusals++; return false; }
                var afterVelocity = JointFrictionVelocities(nextBodies);
                if (skippedRest is not null)
                    for (int i = 0; i < count; i++)
                        if (skippedRest![i] && !JointFrictionContactRest64OrConeQuantum1(
                            nextBodies, contacts[i], afterVelocity, nextNormal[i], coefficients?[i] ?? frictionRaw))
                        { restRefusals++; return false; }
                foreach (var row in _rows)
                    if (Int128.Abs(checked((Int128)Dot(row, afterVelocity) - Dot(row, beforeVelocity))) > JointFrictionVelocityResidualRaw)
                    { jointRefusals++; return false; }

                // Friction relative-work objective: T*v_t + 1/2*T*Wlocked*T.
                // CounterNormal*normalTarget is deliberately excluded; it is
                // normal-constraint/external work, not tangent dissipation.
                // Compare the unrounded Q64.64 numerator of
                // T*(v_before+v_after)/2. A final rounded Dot==0 must not mask
                // small positive relative work. Actual angular velocity is
                // used rather than an ideal symmetric-mass response.
                Int128 work = 0;
                void Work(PhysicsVector3 axis, PhysicsVector3 before, PhysicsVector3 after)
                {
                    work = checked(work + (Int128)axis.XRaw * checked((Int128)before.XRaw + after.XRaw));
                    work = checked(work + (Int128)axis.YRaw * checked((Int128)before.YRaw + after.YRaw));
                    work = checked(work + (Int128)axis.ZRaw * checked((Int128)before.ZRaw + after.ZRaw));
                }
                foreach (var row in tangentRows)
                {
                    Work(row.LinearA, beforeVelocity[row.A].Linear, afterVelocity[row.A].Linear);
                    Work(row.AngularA, beforeVelocity[row.A].Angular, afterVelocity[row.A].Angular);
                    if (row.B < 0) continue;
                    Work(row.LinearB, beforeVelocity[row.B].Linear, afterVelocity[row.B].Linear);
                    Work(row.AngularB, beforeVelocity[row.B].Angular, afterVelocity[row.B].Angular);
                }
                if (work > 0)
                {
                    // Original full-alpha tangent-work positivity permits the
                    // repair below; its hypothetical combined sign is irrelevant.
                    // Every accepted repaired candidate still passes BOTH guards.
                    if (allowQuantizedRest && alpha == S) originalFullTWorkRejected = true;
                    workRefusals++; return false;
                }
                if (allowQuantizedRest)
                {
                    // Switching the full normal active set need not be work-neutral.
                    // Read actual post-Apply V/omega; no target/external work is deducted.
                    work = 0;
                    foreach (var row in rows)
                    {
                        Work(row.LinearA, beforeVelocity[row.A].Linear, afterVelocity[row.A].Linear);
                        Work(row.AngularA, beforeVelocity[row.A].Angular, afterVelocity[row.A].Angular);
                        if (row.B < 0) continue;
                        Work(row.LinearB, beforeVelocity[row.B].Linear, afterVelocity[row.B].Linear);
                        Work(row.AngularB, beforeVelocity[row.B].Angular, afterVelocity[row.B].Angular);
                    }
                    if (work > 0) { workRefusals++; return false; }
                }
                selectedBodies = nextBodies; selectedStates = nextStates;
                selectedNormal = nextNormal; selectedTangent = delta;
                return true;
            }

            long acceptedAlpha = 0;
            if (Candidate(S)) acceptedAlpha = S;
            else
            {
                if (allowQuantizedRest && originalFullTWorkRejected)
                {
                    // No second full-alpha trial: only the existing midpoint
                    // search may omit an actual nonzero original proposal.
                    skippedRest = new bool[count];
                    for (int i = 0; i < count; i++)
                        if (normal[i] > 0 && proposal[i] != default
                            && JointFrictionContactRest64OrConeQuantum1(
                                bodies, contacts[i], beforeVelocity, normal[i], coefficients?[i] ?? frictionRaw))
                        {
                            skippedRest[i] = true;
                            proposal[i] = default;
                        }
                }
                // Q32.32 alpha has 32 fractional bits. Retain only rechecked
                // candidates. Rounded feasibility need not be monotone: this
                // is a bounded safe search, not a maximal-alpha claim.
                long low = 0, high = S;
                for (int trial = 0; trial < JointFrictionAlphaIterations && high - low > 1; trial++)
                {
                    long middle = low + (high - low) / 2;
                    if (Candidate(middle)) { low = middle; acceptedAlpha = middle; }
                    else high = middle;
                }
            }
            if (acceptedAlpha == 0)
            {
                if (allowQuantizedRest && active.Length > 0 && workRefusals > 0
                    && coneRefusals == 0 && normalRefusals == 0 && jointRefusals == 0 && restRefusals == 0
                    && tangent.All(t => t == default)
                    && JointFrictionQuantizedRest64(bodies, contacts, active, beforeVelocity, normal, frictionRaw, coefficients)
                    && JointFrictionFeasible(bodies, contacts, targets, normal, tangent,
                        allContacts, allTargets, frictionRaw, coefficients)) return;
                throw new RigidBodyException("JNTCTL_FRICTION_ALPHA_PROGRESS",
                $"contacts={count},active={active.Length},roundedZero={roundedZeroRefusals},cone={coneRefusals},normal={normalRefusals},joint={jointRefusals},work={workRefusals}");
            }
            Array.Copy(selectedBodies!, bodies, bodies.Length); Array.Copy(selectedStates!, states, states.Length);
            Array.Copy(selectedNormal!, normal, count); Array.Copy(selectedTangent!, tangent, count);
            if (!JointFrictionFeasible(bodies, contacts, targets, normal, tangent,
                allContacts, allTargets, frictionRaw, coefficients)) throw new RigidBodyException("JNTCTL_FRICTION_FINAL");
        }

        private Motion[] JointFrictionProjectedResponse(Row row)
        {
            var free = Response(row, _mass);
            var reaction = Solve(_inverse, _rows.Select(r => checked(-Dot(r, free))).ToArray());
            var cancel = Combine(_responses, reaction, _mass.Length);
            for (int i = 0; i < free.Length; i++)
                free[i] = new(free[i].Linear + cancel[i].Linear, free[i].Angular + cancel[i].Angular);
            return free;
        }

        private Motion[] JointFrictionFreeResponse(Row[] rows, int bodyCount)
        {
            var free = new Motion[bodyCount];
            foreach (var row in rows)
            {
                var response = Response(row, _mass);
                for (int i = 0; i < free.Length; i++)
                    free[i] = new(free[i].Linear + response[i].Linear, free[i].Angular + response[i].Angular);
            }
            return free;
        }

        private static Motion[] JointFrictionVelocities(ContactBody[] bodies) =>
            bodies.Select(b => new Motion(b.State.Velocity, RigidContactSolver.AngularVelocity(b))).ToArray();

        private static bool JointFrictionCones(RigidContact[] contacts, long[] normal,
            PhysicsVector3[] tangent, long frictionRaw, long[]? coefficients = null)
        {
            for (int i = 0; i < normal.Length; i++)
            {
                long n = normal[i]; var t = tangent[i];
                if (n < 0 || n > 512 * S || t.XRaw < -512 * S || t.XRaw > 512 * S
                    || t.YRaw < -512 * S || t.YRaw > 512 * S || t.ZRaw < -512 * S || t.ZRaw > 512 * S) return false;
                long radius = checked((Fix64.FromRaw(n) * Fix64.FromRaw(coefficients?[i] ?? frictionRaw)).Raw + 64);
                Int128 square = checked((Int128)t.XRaw * t.XRaw + (Int128)t.YRaw * t.YRaw + (Int128)t.ZRaw * t.ZRaw);
                // Existing cache cone64 and orthogonality64. Exact raw squares
                // avoid an additional inward-rounded length allowance.
                if (square > checked((Int128)radius * radius)
                    || Int128.Abs(PhysicsVector3.Dot(t, contacts[i].Normal).Raw) > 64) return false;
            }
            return true;
        }

        private long JointFrictionNormalVelocity(ContactBody[] bodies, RigidContact contact)
        {
            var a = bodies[_indices[contact.BodyA]];
            if (_indices.TryGetValue(contact.BodyB, out int b))
                return RigidContactSolver.NormalVelocity(a, bodies[b], contact).Raw;
            // An immutable plane has zero velocity and no generalized DOF.
            var velocity = a.State.Velocity + PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(a), contact.Point - a.State.Position);
            return checked(-PhysicsVector3.Dot(velocity, contact.Normal).Raw);
        }

        private bool JointFrictionFeasible(ContactBody[] bodies, RigidContact[] contacts,
            long[] targets, long[] normal, PhysicsVector3[] tangent,
            RigidContact[] allContacts, long[] allTargets, long frictionRaw, long[]? coefficients = null)
        {
            if (!JointFrictionCones(contacts, normal, tangent, frictionRaw, coefficients)) return false;
            for (int i = 0; i < allContacts.Length; i++)
                if ((Int128)JointFrictionNormalVelocity(bodies, allContacts[i]) < (Int128)allTargets[i] - JointFrictionVelocityResidualRaw) return false;
            for (int i = 0; i < contacts.Length; i++)
                if (normal[i] > 0 && Int128.Abs((Int128)JointFrictionNormalVelocity(bodies, contacts[i]) - targets[i]) > JointFrictionVelocityResidualRaw) return false;
            return true;
        }
    }
}
