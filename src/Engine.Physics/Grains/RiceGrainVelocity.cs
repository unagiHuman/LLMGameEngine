using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

internal struct GrainVelocityAxis
{
    internal GrainVector Direction, JacobianA, JacobianB, ResponseA, ResponseB;
    internal GrainScalar Denominator, InverseMass, Impulse;
}

internal struct GrainNormalVelocityRow
{
    internal int A, B;
    internal GrainVector WallVelocity;
    internal GrainScalar Target;
    internal GrainVelocityAxis Axis;
    internal bool ResponsePrepared;
}

public sealed partial class RiceGrainWorld
{
    private GrainVelocityAxis VelocityAxis(int a, int b, GrainVector armA, GrainVector armB, GrainVector direction)
    {
        var ja = GrainVector.Cross(armA, direction); var jb = GrainVector.Cross(armB, direction);
        var ra = Response(ja, candidateAxis[a]); var rb = b >= 0 ? Response(jb, candidateAxis[b]) : default;
        var k = F(b >= 0 ? 2 * S : S) * GrainVector.Dot(direction, direction) + GrainVector.Dot(ja, ra) + GrainVector.Dot(jb, rb);
        return new() { Direction = direction, JacobianA = ja, JacobianB = jb, ResponseA = ra, ResponseB = rb,
            Denominator = k, InverseMass = GrainScalar.One / k };
    }

    private GrainVelocityAxis SphereFrictionAxis(int b, GrainVector armA, GrainVector direction)
    {
        // SphereCcd rows have opposite pair arms and isotropic inertia. RNE is
        // odd, so the B Jacobian/response are exact negations of A and their
        // rounded dot products are identical. Wall B arms/responses are zero.
        bool pair = b >= 0;
        var ja = GrainVector.Cross(armA, direction); var ra = ja * inverseTransverse;
        var angular = GrainVector.Dot(ja, ra);
        // Keep the generic denominator's left-associated rounded additions.
        var k = F(pair ? 2 * S : S) * GrainVector.Dot(direction, direction) + angular;
        if (pair) k += angular;
        return new() { Direction = direction, JacobianA = ja, JacobianB = pair ? -ja : default,
            ResponseA = ra, ResponseB = pair ? -ra : default, Denominator = k, InverseMass = GrainScalar.One / k };
    }

    private void PrepareVelocity(ref GrainContactPlane row, GrainScalar dt)
    {
        row.VelocityPrepared = true;
        normalVelocity[row.VelocityIndex] = new() { A = row.A, B = row.B, WallVelocity = row.WallVelocity,
            Axis = new() { Direction = row.Normal, JacobianA = GrainVector.Cross(row.ArmA, row.Normal),
                JacobianB = GrainVector.Cross(row.ArmB, row.Normal) } };
        tangentVelocity0[row.VelocityIndex].Impulse = tangentVelocity1[row.VelocityIndex].Impulse = GrainScalar.Zero;
        frictionPrepared[row.VelocityIndex] = false;
        UpdateTarget(ref row, dt);
    }

    private void EnsureNormalPrepared(int index)
    {
        ref var normal = ref normalVelocity[index];
        if (normal.ResponsePrepared) return;
        ref var a = ref normal.Axis;
        if (CollisionShape == RiceCollisionShape.Sphere)
        {
            // Sphere normal impulses pass through COM. Retain the rounded normal norm.
            a.ResponseA = a.ResponseB = default;
            a.Denominator = F(normal.B >= 0 ? 2 * S : S) * GrainVector.Dot(a.Direction, a.Direction);
            a.InverseMass = GrainScalar.One / a.Denominator;
            normal.ResponsePrepared = true;
            return;
        }
        a.ResponseA = Response(a.JacobianA, candidateAxis[normal.A]);
        a.ResponseB = normal.B >= 0 ? Response(a.JacobianB, candidateAxis[normal.B]) : default;
        a.Denominator = F(normal.B >= 0 ? 2 * S : S) * GrainVector.Dot(a.Direction, a.Direction)
            + GrainVector.Dot(a.JacobianA, a.ResponseA) + GrainVector.Dot(a.JacobianB, a.ResponseB);
        a.InverseMass = GrainScalar.One / a.Denominator;
        normal.ResponsePrepared = true;
    }

    private void PrepareFriction(ref GrainContactPlane row)
    {
        frictionPrepared[row.VelocityIndex] = true;
        var reference = Math.Abs(row.Normal.XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitY;
        var t0 = Normalize(GrainVector.Cross(row.Normal, reference));
        var t1 = Normalize(GrainVector.Cross(row.Normal, t0));
        tangentVelocity0[row.VelocityIndex] = VelocityAxis(row.A, row.B, row.ArmA, row.ArmB, t0);
        tangentVelocity1[row.VelocityIndex] = VelocityAxis(row.A, row.B, row.ArmA, row.ArmB, t1);
    }

    private void UpdateTarget(ref GrainContactPlane row, GrainScalar dt)
    {
        long gap = row.B >= 0 ? GrainVector.Dot(candidatePosition[row.B] - candidatePosition[row.A], row.Normal).Raw - row.Support
            : row.Support - GrainVector.Dot(candidatePosition[row.A], row.Normal).Raw;
        normalVelocity[row.VelocityIndex].Target = gap > 0 ? -F(gap) / dt : F(Math.Min(2 * S, (F(Math.Max(0, -gap - row.Slop)) * F(S / 5) / F(S / 64)).Raw));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ResetVelocityImpulses(int index)
    {
        normalVelocity[index].Axis.Impulse = tangentVelocity0[index].Impulse = tangentVelocity1[index].Impulse = GrainScalar.Zero;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private GrainScalar RelativeSpeed(int a, int b, GrainVector wallVelocity, ref GrainVelocityAxis row)
        => GrainVector.Dot((b >= 0 ? candidateVelocity[b] : wallVelocity) - candidateVelocity[a], row.Direction)
            + (b >= 0 ? GrainVector.Dot(solverOmega[b], row.JacobianB) : GrainScalar.Zero) - GrainVector.Dot(solverOmega[a], row.JacobianA);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private GrainScalar RelativeNormalSpeed(int a, int b, GrainVector wallVelocity, ref GrainVelocityAxis row)
        => CollisionShape == RiceCollisionShape.Sphere
            ? GrainVector.Dot((b >= 0 ? candidateVelocity[b] : wallVelocity) - candidateVelocity[a], row.Direction)
            : RelativeSpeed(a, b, wallVelocity, ref row);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ApplyNormalPrepared(int a, int b, ref GrainVelocityAxis row, GrainScalar change)
    {
        if (CollisionShape != RiceCollisionShape.Sphere) { ApplyPrepared(a, b, ref row, change); return; }
        var linear = row.Direction * change;
        candidateVelocity[a] -= linear;
        if (b >= 0) candidateVelocity[b] += linear;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ApplyPrepared(int a, int b, ref GrainVelocityAxis row, GrainScalar change)
    {
        var linear = row.Direction * change;
        candidateVelocity[a] -= linear;
        candidateMomentum[a] -= row.JacobianA * change;
        solverOmega[a] -= row.ResponseA * change;
        if (b >= 0)
        {
            candidateVelocity[b] += linear; candidateMomentum[b] += row.JacobianB * change; solverOmega[b] += row.ResponseB * change;
        }
    }

    private void SolvePreparedVelocity(ref GrainContactPlane row, bool friction = true)
    {
        SolvePreparedNormal(row.VelocityIndex);
        if (friction) SolvePreparedFriction(ref row);
    }

    private void SolvePreparedNormal(int index)
    {
        velocitySolveCount++;
        ref var normal = ref normalVelocity[index];
        var correction = normal.Target - RelativeSpeed(normal.A, normal.B, normal.WallVelocity, ref normal.Axis);
        if (normal.Axis.Impulse.Raw == 0 && correction.Raw <= 0) return;
        EnsureNormalPrepared(index);
        var value = normal.Axis.Impulse + correction * normal.Axis.InverseMass;
        value = F(Math.Max(0, value.Raw));
        var change = value - normal.Axis.Impulse; normal.Axis.Impulse = value;
        if (change.Raw != 0) ApplyPrepared(normal.A, normal.B, ref normal.Axis, change);
    }

    private void SolvePreparedFriction(ref GrainContactPlane row)
    {
        int index = row.VelocityIndex;
        ref var normal = ref normalVelocity[index];
        var value = normal.Axis.Impulse;
        ref var t0 = ref tangentVelocity0[index]; ref var t1 = ref tangentVelocity1[index];
        if (value.Raw == 0 && t0.Impulse.Raw == 0 && t1.Impulse.Raw == 0) return;
        if (!frictionPrepared[index]) PrepareFriction(ref row);
        var p = t0.Impulse - RelativeSpeed(normal.A, normal.B, normal.WallVelocity, ref t0) * t0.InverseMass;
        var q = t1.Impulse - RelativeSpeed(normal.A, normal.B, normal.WallVelocity, ref t1) * t1.InverseMass;
        long cap = (value * F(3 * S / 10)).Raw;
        ulong square = checked((ulong)checked(p.Raw * p.Raw + q.Raw * q.Raw));
        if (square > (ulong)checked(cap * cap))
        {
            var scale = F(cap) / F(GrainVector.Root(square)); p *= scale; q *= scale;
        }
        var change = p - t0.Impulse; t0.Impulse = p;
        if (change.Raw != 0) ApplyPrepared(normal.A, normal.B, ref t0, change);
        change = q - t1.Impulse; t1.Impulse = q;
        if (change.Raw != 0) ApplyPrepared(normal.A, normal.B, ref t1, change);
    }

    private void PrepareBowlPlanes(GrainBowlPose pose, GrainScalar dt)
    {
        bowlPlaneCount = 0;
        for (int i = 0; i < Count; i++)
        for (int end = -1; end <= 1; end += 2)
        {
            var offset = halfAxes[i] * F(end * S);
            var point = candidatePosition[i] + offset; var local = pose.InverseRotate(point - pose.Position);
            var radial = local - new GrainVector(0, BowlRadius, 0);
            if (local.YRaw <= BowlDepth)
            {
                long length = radial.LengthRaw(), gap = BowlRadius - Radius - length;
                if (gap <= S / 10 && length <= BowlRadius + 3 * Radius)
                {
                    var normal = pose.Rotate(radial / F(length));
                    int c = bowlPlaneCount++; ref var row = ref bowlPlanes[c];
                    row = new() { A = i, B = -1, VelocityIndex = PairVelocityCapacity + c, Normal = normal, ArmA = offset + normal * F(Radius),
                        WallVelocity = pose.LinearVelocity + GrainVector.Cross(pose.AngularVelocity, point + normal * F(Radius) - pose.Position),
                        Support = checked(GrainVector.Dot(candidatePosition[i], normal).Raw + gap), Slop = PositionSlop };
                    PrepareVelocity(ref row, dt);
                }
            }
            long floorGap = point.YRaw - Radius + 4 * S;
            if (floorGap <= S / 10)
            {
                int c = bowlPlaneCount++; ref var row = ref bowlPlanes[c];
                row = new() { A = i, B = -1, VelocityIndex = PairVelocityCapacity + c, Normal = -GrainVector.UnitY, ArmA = offset - GrainVector.UnitY * F(Radius),
                    Support = checked(-candidatePosition[i].YRaw + floorGap), Slop = PositionSlop };
                PrepareVelocity(ref row, dt);
            }
        }
        PrepareBowlVelocityBlocks();
    }
}
