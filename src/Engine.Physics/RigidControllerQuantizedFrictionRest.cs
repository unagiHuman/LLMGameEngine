namespace Engine.Physics;

// Explicit v19 per-contact rest64 or true-cone quantum1. Legacy refusal is unchanged.
internal static partial class RigidShapeJointProjection
{
    private const long JointFrictionQuantizedRestRaw = 64;

    internal sealed partial class Projection
    {
        // Called only after the existing complete alpha search found no accepted
        // candidate, and after its only refusals were positive work or rounded
        // zero impulses. This reads the unchanged, feasible zero-tangent start.
        private bool JointFrictionQuantizedRest64(ContactBody[] bodies, RigidContact[] contacts,
            int[] active, Motion[] beforeVelocity, long[] normal, long frictionRaw, long[]? coefficients = null)
        {
            if (active.Length == 0) return false;
            foreach (int index in active)
                if (!JointFrictionContactRest64OrConeQuantum1(bodies, contacts[index],
                    beforeVelocity, normal[index], coefficients?[index] ?? frictionRaw)) return false;
            return true;
        }

        // Explicit v19 proposal policy also uses this SAME exact per-contact OR.
        // Skipping a tangent proposal writes no Body/Joint/normal/cache state;
        // complete batch normal/cone/both actual-work guards remain mandatory.
        private bool JointFrictionContactRest64OrConeQuantum1(ContactBody[] bodies,
            RigidContact contact, Motion[] beforeVelocity, long normalRaw, long frictionRaw)
        {
            // No RNE capacity or cone+64 in the true quantum1 predicate.
            Int128 exactConeRadiusNumerator = checked((Int128)frictionRaw * normalRaw);
            if (exactConeRadiusNumerator <= S) return true;
            var (x, y) = RigidFrictionSolver.Tangents(contact.Normal);
            Int128 px = JointFrictionExactRowVelocity(ContactRow(bodies, contact, x), beforeVelocity);
            Int128 py = JointFrictionExactRowVelocity(ContactRow(bodies, contact, y), beforeVelocity);
            if (!JointFrictionWithinQuantizedRest64(px, py)) return false;

            // Cross(omega,arm) and Cross(arm,tangent) have different RNE
            // association. Both original exact numerator disks64 are required.
            var a = bodies[_indices[contact.BodyA]];
            PhysicsVector3 relative;
            if (_indices.TryGetValue(contact.BodyB, out int b))
                relative = RigidFrictionSolver.RelativeVelocity(a, bodies[b], contact);
            else
                relative = -(a.State.Velocity + PhysicsVector3.Cross(
                    RigidContactSolver.AngularVelocity(a), contact.Point - a.State.Position));
            px = JointFrictionExactVectorDot(x, relative);
            py = JointFrictionExactVectorDot(y, relative);
            return JointFrictionWithinQuantizedRest64(px, py);
        }

        private static bool JointFrictionWithinQuantizedRest64(Int128 px, Int128 py)
        {
            // Numerators are Q64.64 raw products. Compare to epsilon*S before
            // any RNE; component checks also bound the subsequent exact squares.
            Int128 limit = checked((Int128)JointFrictionQuantizedRestRaw * S);
            if (Int128.Abs(px) > limit || Int128.Abs(py) > limit) return false;
            return checked(px * px + py * py) <= checked(limit * limit);
        }

        private static Int128 JointFrictionExactVectorDot(PhysicsVector3 a, PhysicsVector3 b)
        {
            Int128 sum = checked((Int128)a.XRaw * b.XRaw);
            sum = checked(sum + (Int128)a.YRaw * b.YRaw);
            return checked(sum + (Int128)a.ZRaw * b.ZRaw);
        }

        private static Int128 JointFrictionExactRowVelocity(Row row, Motion[] velocity)
        {
            // Same terms/order as Projection.Dot, without RoundProductSum.
            Int128 sum = 0;
            void Add(PhysicsVector3 a, PhysicsVector3 b)
            { sum = checked(sum + (Int128)a.XRaw * b.XRaw); sum = checked(sum + (Int128)a.YRaw * b.YRaw); sum = checked(sum + (Int128)a.ZRaw * b.ZRaw); }
            Add(row.LinearA, velocity[row.A].Linear); Add(row.AngularA, velocity[row.A].Angular);
            if (row.B >= 0) { Add(row.LinearB, velocity[row.B].Linear); Add(row.AngularB, velocity[row.B].Angular); }
            return sum;
        }
    }
}
