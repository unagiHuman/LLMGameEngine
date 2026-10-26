using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

// Private numerical candidate: full unilateral normal amounts for a proposed
// tangent response. No intermediate Body/Joint/cache state is published.
internal static partial class RigidShapeJointProjection
{
    internal sealed partial class Projection
    {
        private long[] SolveStabilizedFrictionNormalAmounts(ContactBody[] bodies,
            RigidContact[] contacts, long[] targets, long[] oldNormal, Motion[] trialVelocity)
        {
            int n = contacts.Length;
            if (n > 32) throw RigidContactDiagnostics.Count(contacts, contacts.Length);
            if (targets.Length != n || oldNormal.Length != n || trialVelocity.Length != bodies.Length)
                throw new RigidBodyException("JNTCTL_FRICTION_LAYOUT");
            CheckIndices(bodies);
            var k = new long[n,n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
                k[i,j] = VelocityMetric(bodies,contacts[i],contacts[i].Normal,
                    contacts[j].Normal,contacts[j]);
            for (int i = 0; i < n; i++) for (int j = 0; j < i; j++)
                k[i,j] = k[j,i] = DynamicsMath.Divide(checked((Int128)k[i,j]+k[j,i]),2);
            var rhs = new long[n];
            for (int i = 0; i < n; i++)
            {
                Int128 sum = 0;
                for (int j = 0; j < n; j++) sum = checked(sum+(Int128)k[i,j]*oldNormal[j]);
                rhs[i] = checked(targets[i]-Dot(ContactRow(bodies,contacts[i],contacts[i].Normal),trialVelocity)
                    + PhysicsMath.RoundProductSum(sum));
            }
            var active = IndependentNormalIndices(bodies,contacts).ToList();
            var next = new long[n]; bool solved = false;
            for (int trial = 0; trial < 64; trial++)
            {
                Array.Clear(next);
                var matrix = new long[active.Count,active.Count];
                for (int i = 0; i < active.Count; i++) for (int j = 0; j < active.Count; j++)
                    matrix[i,j] = k[active[i],active[j]];
                if (!PositiveMetric(matrix) || !TryInverse(matrix,out var inverse))
                    throw new RigidBodyException("JOINT_CCD_CONTACT_METRIC");
                var amounts = Solve(inverse,active.Select(i=>rhs[i]).ToArray());
                int remove = -1; long lowest = 0;
                for (int i = 0; i < active.Count; i++)
                {
                    next[active[i]] = amounts[i];
                    if (amounts[i] < lowest) { lowest = amounts[i]; remove = i; }
                }
                if (remove >= 0) { active.RemoveAt(remove); continue; }
                int zero = Array.FindIndex(amounts,x=>x==0);
                if (zero >= 0) { active.RemoveAt(zero); continue; }
                int add = -1;
                for (int i = 0; i < n; i++)
                {
                    if (active.Contains(i)) continue;
                    Int128 sum = 0;
                    for (int j = 0; j < n; j++) sum = checked(sum+(Int128)k[i,j]*next[j]);
                    if (PhysicsMath.RoundProductSum(sum) < checked(rhs[i]-64)) { add = i; break; }
                }
                if (add >= 0) { active.Add(add); active.Sort(); continue; }
                solved = true; break;
            }
            if (!solved) throw new RigidBodyException("JOINT_CCD_CONTACT_ACTIVE_LIMIT");
            for (int i = 0; i < n; i++)
                if (next[i] < 0 || next[i] > 512*S) throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
            return next;
        }
    }
}
