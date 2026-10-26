using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

// Sphere CCD speed uses both Jacobians; its symmetric Apply uses only A's
// response. The denominator is needed during preparation, not afterward.
internal struct GrainSphereTangentRow
{
    internal GrainVector Direction, JacobianA, JacobianB, ResponseA;
    internal GrainScalar InverseMass, Impulse;
}

public sealed partial class RiceGrainWorld
{
    private GrainSphereTangentRow[] sphereTangentVelocity0 = [], sphereTangentVelocity1 = [];

    private void InitializeSphereTangents()
    {
        sphereTangentVelocity0 = new GrainSphereTangentRow[PersistentContactCapacity];
        sphereTangentVelocity1 = new GrainSphereTangentRow[PersistentContactCapacity];
    }

    private GrainSphereTangentRow SphereTangentAxis(int b, GrainVector armA, GrainVector direction)
    {
        bool pair = b >= 0;
        var ja = GrainVector.Cross(armA, direction); var ra = ja * inverseTransverse;
        var angular = GrainVector.Dot(ja, ra);
        var k = F(pair ? 2 * S : S) * GrainVector.Dot(direction, direction) + angular;
        if (pair) k += angular;
        // Keep both old checked negations before inverse mass, even though
        // the second result and k itself need no permanent row storage.
        var jb = pair ? -ja : default;
        _ = pair ? -ra : default;
        return new() { Direction = direction, JacobianA = ja, JacobianB = jb,
            ResponseA = ra, InverseMass = GrainScalar.One / k };
    }

    private void EnsureSphereTangents(int index)
    {
        if (frictionPrepared[index]) return;
        ref var contact = ref contactPlanes[index];
        var old0 = sphereTangentVelocity0[index].Impulse; var old1 = sphereTangentVelocity1[index].Impulse;
        var reference = Math.Abs(contact.Normal.XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitY;
        var t0 = Normalize(GrainVector.Cross(contact.Normal, reference)); var t1 = Normalize(GrainVector.Cross(contact.Normal, t0));
        // Preserve each old immediate assignment. If t1 preparation refuses,
        // t0 already has new coefficients and zero Impulse; warm restoration
        // and Prepared publication happen only after both rows succeed.
        sphereTangentVelocity0[index] = SphereTangentAxis(contact.B, contact.ArmA, t0);
        sphereTangentVelocity1[index] = SphereTangentAxis(contact.B, contact.ArmA, t1);
        sphereTangentVelocity0[index].Impulse = old0; sphereTangentVelocity1[index].Impulse = old1;
        frictionPrepared[index] = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private GrainScalar SphereTangentRelativeSpeed(int a, int b, GrainVector relative, ref GrainSphereTangentRow row)
        => GrainVector.Dot(relative, row.Direction)
            + (b >= 0 ? GrainVector.Dot(solverOmega[b], row.JacobianB) : GrainScalar.Zero)
            - GrainVector.Dot(solverOmega[a], row.JacobianA);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ApplySphereTangentPrepared(int a, int b, ref GrainSphereTangentRow row, GrainScalar change)
    {
        // RNE(-x)=-RNE(x). Keep A/B mutation and raw-product overflow order,
        // and register each successful velocity write before later arithmetic.
        var linear = row.Direction * change;
        candidateVelocity[a] -= linear;
        TrackAdaptiveSupportVelocityWrite(a);
        var angular = SphereFrictionProduct(row.JacobianA, change, out bool angularOverflow);
        candidateMomentum[a] -= angular;
        var response = SphereFrictionProduct(row.ResponseA, change, out bool responseOverflow);
        solverOmega[a] -= response;
        if (b >= 0)
        {
            candidateVelocity[b] += linear;
            TrackAdaptiveSupportVelocityWrite(b);
            if (angularOverflow) throw new OverflowException();
            candidateMomentum[b] -= angular;
            if (responseOverflow) throw new OverflowException();
            solverOmega[b] -= response;
        }
    }
}
