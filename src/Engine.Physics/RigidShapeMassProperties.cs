using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Uniform primitive mass, additive weighted child mass, full central tensors.</summary>
public static class RigidShapeMassProperties
{
    public const string ContractId = "physics-capsule-compound-full-tensor-rne-v2";
    private const long S = Fix64.Scale;
    private static long Rne(BigInteger n, BigInteger d)
    {
        if (d <= 0) throw new RigidBodyException("SHAPE_INERTIA");
        bool negative = n.Sign < 0; var q = BigInteger.DivRem(BigInteger.Abs(n), d, out var r);
        if (2 * r > d || 2 * r == d && !q.IsEven) q++;
        return checked((long)(negative ? -q : q));
    }
    internal static PhysicsMatrix3 ComputeUnitInertia(RigidGeometry geometry)
    {
        if(geometry.Hull is {} hull)return hull.UnitInertia;
        var d = geometry.Dimensions; BigInteger r = d.XRaw, h = d.YRaw;
        if (geometry.ShapeKind == RigidGeometryKind.Sphere)
        {
            long i = Rne(2 * r * r, 5 * S); return PhysicsMatrix3.Diagonal(i, i, i);
        }
        if (geometry.ShapeKind == RigidGeometryKind.Box)
        {
            BigInteger z = d.ZRaw;
            return PhysicsMatrix3.Diagonal(Rne(h * h + z * z, 3 * S), Rne(r * r + z * z, 3 * S), Rne(r * r + h * h, 3 * S));
        }
        if (geometry.ShapeKind == RigidGeometryKind.Capsule)
        {
            BigInteger total = 3 * h + 2 * r;
            long y = Rne(3 * h * 5 * r * r + 2 * r * 4 * r * r, 10 * total * S);
            long x = Rne(3 * h * (15 * r * r + 20 * h * h) + 2 * r * (24 * r * r + 60 * h * h + 45 * h * r), 60 * total * S);
            return PhysicsMatrix3.Diagonal(x, y, x);
        }
        var sums = new BigInteger[9]; BigInteger weight = 0;
        foreach (var child in geometry.Children)
        {
            weight += child.WeightRaw;
            var local = Entries(child.Geometry.UnitInertia); var rotation = Entries(child.LocalOrientation.ToMatrix3());
            long[] offset = [child.LocalPosition.XRaw, child.LocalPosition.YRaw, child.LocalPosition.ZRaw];
            for (int row = 0; row < 3; row++) for (int col = row; col < 3; col++)
            {
                BigInteger rotated = 0;
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) rotated += (BigInteger)rotation[row * 3 + i] * local[i * 3 + j] * rotation[col * 3 + j];
                BigInteger parallel = -(BigInteger)offset[row] * offset[col];
                if (row == col) for (int i = 0; i < 3; i++) parallel += (BigInteger)offset[i] * offset[i];
                // Keep the rotation and parallel-axis terms rational until the weighted sum.
                sums[row * 3 + col] += child.WeightRaw * (rotated + parallel * S);
            }
        }
        var entries = new long[9];
        for (int row = 0; row < 3; row++) for (int col = row; col < 3; col++)
            entries[row * 3 + col] = entries[col * 3 + row] = Rne(sums[row * 3 + col], weight * S * S);
        return Matrix(entries);
    }
    public static PhysicsMatrix3 Inverse(PhysicsMatrix3 tensor)
    {
        var x = Entries(tensor); BigInteger a = x[0], b = x[1], c = x[2], d = x[4], e = x[5], f = x[8];
        BigInteger minor = a * d - b * b, det = a * (d * f - e * e) - b * (b * f - c * e) + c * (b * e - c * d);
        if (x[1] != x[3] || x[2] != x[6] || x[5] != x[7] || a <= 0 || minor <= 0 || det <= 0) throw new RigidBodyException("SHAPE_INERTIA");
        BigInteger factor = (BigInteger)S * S;
        long aa = Rne((d * f - e * e) * factor, det), ab = Rne((c * e - b * f) * factor, det), ac = Rne((b * e - c * d) * factor, det);
        long bb = Rne((a * f - c * c) * factor, det), bc = Rne((b * c - a * e) * factor, det), cc = Rne(minor * factor, det);
        var inverse = new PhysicsMatrix3(aa, ab, ac, ab, bb, bc, ac, bc, cc);
        var product = Entries(tensor * inverse);
        for (int i = 0; i < 9; i++) if (Int128.Abs((Int128)product[i] - (i % 4 == 0 ? S : 0)) > 4096) throw new RigidBodyException("SHAPE_INERTIA_RESIDUAL");
        return inverse;
    }
    public static PhysicsMatrix3 BodyInertia(ContactBody body) => body.Geometry is { } g
        ? Scale(g.UnitInertia, Fix64.FromRaw(body.State.Definition.MassRaw), false)
        : LegacyInertia(body.State.Definition);
    public static PhysicsMatrix3 BodyInverseInertia(ContactBody body) => body.Geometry is { } g
        ? g.InverseInertiaForMass(body.State.Definition.MassRaw)
        : LegacyInverse(body.State.Definition);
    internal static PhysicsMatrix3 ScaleInverseInertia(RigidGeometry geometry, long massRaw)
        => Scale(geometry.UnitInverseInertia, Fix64.FromRaw(massRaw), true);
    private static PhysicsMatrix3 LegacyInertia(RigidBodyDefinition d) { var v = FreeRigidBodyWorld.BodyInertia(d); return PhysicsMatrix3.Diagonal(v.XRaw, v.YRaw, v.ZRaw); }
    private static PhysicsMatrix3 LegacyInverse(RigidBodyDefinition d) { var v = FreeRigidBodyWorld.BodyInverseInertia(d); return PhysicsMatrix3.Diagonal(v.XRaw, v.YRaw, v.ZRaw); }
    private static PhysicsMatrix3 Scale(PhysicsMatrix3 value, Fix64 scalar, bool divide)
    {
        long Raw(long x) => divide ? (Fix64.FromRaw(x)/scalar).Raw : (Fix64.FromRaw(x)*scalar).Raw;
        return new(Raw(value.M11Raw),Raw(value.M12Raw),Raw(value.M13Raw),Raw(value.M21Raw),Raw(value.M22Raw),Raw(value.M23Raw),Raw(value.M31Raw),Raw(value.M32Raw),Raw(value.M33Raw));
    }
    internal static long[] Entries(PhysicsMatrix3 m) => [m.M11Raw,m.M12Raw,m.M13Raw,m.M21Raw,m.M22Raw,m.M23Raw,m.M31Raw,m.M32Raw,m.M33Raw];
    private static PhysicsMatrix3 Matrix(long[] x) => new(x[0],x[1],x[2],x[3],x[4],x[5],x[6],x[7],x[8]);
    public static ContactBody CreateBody(uint id, long massRaw, RigidGeometry geometry, PhysicsVector3 position,
        PhysicsVector3 velocity = default, PhysicsQuaternion? orientation = null, PhysicsVector3 angularMomentum = default, bool isStatic = false)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        var b = new ContactBody(new(new(id, (RigidShape)geometry.ShapeKind, massRaw, geometry.Dimensions), position, velocity,
            (orientation ?? PhysicsQuaternion.Identity).Canonicalize(), angularMomentum), isStatic, geometry);
        RigidContactSolver.Validate(b); return b;
    }
    /// <summary>Create a fixed-orientation, translation-only kinematic body for public topology authoring.</summary>
    public static ContactBody CreateKinematicBody(uint id, long massRaw, RigidGeometry geometry, PhysicsVector3 position,
        PhysicsQuaternion? orientation = null)
    {
        var body = CreateBody(id, massRaw, geometry, position, orientation: orientation, isStatic: true) with { IsKinematic = true };
        RigidContactSolver.Validate(body); return body;
    }
    internal static void Validate(ContactBody body, bool validateAngularSpeed = true)
    {
        var state = body.State; var d = state.Definition; var g = body.Geometry!;
        bool validatedPose = !RigidSolverPreparationPolicy.Legacy
            && RigidBodyValidationReceipt.Current?.TryReuseShapePose(body) == true;
        if (!validatedPose)
        {
            if (d.Id == 0 || d.MassRaw < S || d.MassRaw > 16 * S || d.Shape != (RigidShape)g.ShapeKind || d.Dimensions != g.Dimensions) throw new RigidBodyException("SHAPE_BODY_DEFINITION");
            DynamicsMath.Bound(state.Position, 1024 * S, "Position", d.Id);
        }
        // These mutable fields retain their original validation order. A pose
        // receipt never certifies a new velocity, momentum or angular speed.
        DynamicsMath.Bound(state.Velocity, 32 * S, "Velocity", d.Id); DynamicsMath.Bound(state.AngularMomentum, 4096 * S, "AngularMomentum", d.Id);
        PhysicsMatrix3 rotation = default;
        if (!validatedPose || validateAngularSpeed && state.AngularMomentum != default)
        {
            try
            {
                rotation = g.MatrixForOrientation(state.Orientation);
                if (!validatedPose && state.Orientation != state.Orientation.Canonicalize()) throw new RigidBodyException("RIGID_ORIENTATION");
            }
            catch (ArgumentException) { throw new RigidBodyException("RIGID_ORIENTATION"); }
        }
        // Even a static body must not author a nonzero velocity/momentum (checked by caller).
        if (validateAngularSpeed && state.AngularMomentum != default)
        {
            // Reuse only the matrix just validated for this exact immutable State.
            // Keep the three rounded transforms; do not reassociate a world tensor.
            var omega = rotation.Transform(BodyInverseInertia(body).Transform(rotation.Transpose().Transform(state.AngularMomentum)));
            if (omega.LengthRaw() > 16 * S) throw FreeRigidBodyWorld.AngularSpeedError(state, omega, "shape-" + g.ShapeKind);
        }
    }
}
