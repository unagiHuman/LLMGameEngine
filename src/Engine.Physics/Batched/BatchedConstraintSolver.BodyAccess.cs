using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

internal sealed partial class BatchedConstraintSolver
{
    // Derived execution choice for same-product probes; it is not persistent solver state.
    internal bool LegacySurfaceBodyAccess { get; set; }

    private struct SurfaceBodyState
    {
        internal int Index;
        internal bool IsStatic;
        internal Fix64 InverseMass;
        internal PhysicsVector3 Velocity, Momentum, Omega;
    }
    private struct SurfaceBodyPair
    {
        internal SurfaceBodyState A, B;
    }

    private static SurfaceBodyState GatherSurfaceBody(BatchedBodyStore store, int index)
    {
        if (index < 0) return new() { Index = index, IsStatic = true };
        return new()
        {
            Index = index, IsStatic = store.Templates[index].IsStatic, InverseMass = store.InverseMass[index],
            Velocity = store.Velocity[index], Momentum = store.Momentum[index], Omega = store.Omega[index]
        };
    }
    private static void ScatterSurfaceBody(BatchedBodyStore store, in SurfaceBodyState body)
    {
        // Static endpoints can be shared by groups in the same color and must never be written.
        if (body.Index < 0 || body.IsStatic) return;
        store.Velocity[body.Index] = body.Velocity;
        store.Momentum[body.Index] = body.Momentum;
        store.Omega[body.Index] = body.Omega;
    }
    private static void ScatterSurfaceBodies(BatchedBodyStore store, in SurfaceBodyPair bodies)
    {
        ScatterSurfaceBody(store, bodies.A);
        ScatterSurfaceBody(store, bodies.B);
    }
    private static long SurfaceVelocity(in SurfaceBodyPair bodies, in ScalarRow row)
    {
        var result = row.A < 0 ? Fix64.Zero : PhysicsVector3.Dot(row.LinearA, bodies.A.Velocity) + PhysicsVector3.Dot(row.AngularA, bodies.A.Omega);
        if (row.B >= 0) result += PhysicsVector3.Dot(row.LinearB, bodies.B.Velocity) + PhysicsVector3.Dot(row.AngularB, bodies.B.Omega);
        return result.Raw;
    }
    private static void ApplySurfaceBody(ref SurfaceBodyState body, PhysicsVector3 linearJacobian,
        PhysicsVector3 angularJacobian, PhysicsVector3 angularResponse, long delta)
    {
        if (body.Index < 0 || body.IsStatic || delta == 0) return;
        var impulse = Fix64.FromRaw(delta);
        body.Velocity += linearJacobian * body.InverseMass * impulse;
        body.Momentum += angularJacobian * impulse;
        body.Omega += angularResponse * impulse;
    }
    private static void ApplySurface(ref SurfaceBodyPair bodies, in ScalarRow row, long delta)
    {
        ApplySurfaceBody(ref bodies.A, row.LinearA, row.AngularA, row.ResponseA, delta);
        ApplySurfaceBody(ref bodies.B, row.LinearB, row.AngularB, row.ResponseB, delta);
    }
    private static void SolveSurfaceRow(ref SurfaceBodyPair bodies, in ScalarRow row, ref long impulse, long minimum, long maximum)
    {
        var residual = Fix64.FromRaw(row.TargetVelocity) - Fix64.FromRaw(SurfaceVelocity(bodies, row)) - Fix64.FromRaw(row.Softness) * Fix64.FromRaw(impulse);
        long delta = (Fix64.FromRaw(row.InverseEffectiveMass) * residual).Raw;
        long next = Math.Clamp(checked(impulse + delta), minimum, maximum);
        ApplySurface(ref bodies, row, checked(next - impulse)); impulse = next;
    }

    private void SolveSurfaceLocal(BatchedBodyStore store, int index)
    {
        ref var surface = ref _surfaces[index];
        ref readonly var firstNormal = ref _contacts[surface.Start].Normal;
        var bodies = new SurfaceBodyPair
        {
            A = GatherSurfaceBody(store, firstNormal.A), B = GatherSurfaceBody(store, firstNormal.B)
        };
        for (int i = surface.Start; i < surface.Start + surface.Count; i++)
            SolveSurfaceRow(ref bodies, _contacts[i].Normal, ref _contacts[i].NormalImpulse, 0, MaximumImpulse);
        if (surface.EligibleMask == 0)
        {
            ScatterSurfaceBodies(store, bodies);
            return;
        }
        long x = surface.XImpulse, y = surface.YImpulse;
        if (surface.Coupled)
        {
            var residualX = -Fix64.FromRaw(SurfaceVelocity(bodies, surface.X)) - Fix64.FromRaw(surface.X.Softness) * Fix64.FromRaw(x);
            var residualY = -Fix64.FromRaw(SurfaceVelocity(bodies, surface.Y)) - Fix64.FromRaw(surface.Y.Softness) * Fix64.FromRaw(y);
            BatchedSurfaceFriction.Multiply(surface.InverseXX, surface.InverseXY, surface.InverseYY, residualX.Raw, residualY.Raw,
                out long deltaX, out long deltaY);
            x = checked(x + deltaX); y = checked(y + deltaY);
            BatchedSurfaceFriction.ClampDisk(ref x, ref y, SurfaceFrictionRadius(surface));
            ApplySurface(ref bodies, surface.X, checked(x - surface.XImpulse)); ApplySurface(ref bodies, surface.Y, checked(y - surface.YImpulse));
        }
        else
        {
            // Preserve the legacy feasibility correction and X then Y coordinate descent.
            long radius = SurfaceFrictionRadius(surface);
            BatchedSurfaceFriction.ClampDisk(ref x, ref y, radius);
            ApplySurface(ref bodies, surface.X, checked(x - surface.XImpulse)); ApplySurface(ref bodies, surface.Y, checked(y - surface.YImpulse));
            long bound = BatchedSurfaceFriction.CoordinateBound(radius, y);
            SolveSurfaceRow(ref bodies, surface.X, ref x, -bound, bound);
            bound = BatchedSurfaceFriction.CoordinateBound(radius, x);
            SolveSurfaceRow(ref bodies, surface.Y, ref y, -bound, bound);
        }
        surface.XImpulse = x; surface.YImpulse = y;
        long twistLimit = SurfaceTwistLimit(surface);
        SolveSurfaceRow(ref bodies, surface.Twist, ref surface.TwistImpulse, -twistLimit, twistLimit);
        ScatterSurfaceBodies(store, bodies);
    }
}
