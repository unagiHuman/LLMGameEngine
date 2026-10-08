using System.Numerics;

namespace Engine.Physics;

// Controller numerical contact stabilization, not restitution or a standalone
// path proof. Integrated24 adds prescribed-yaw Box/dynamic Sphere side contacts.
public sealed partial class RigidDynamicsWorld
{
    // Caller must gate this pure helper with _controllerContactRecovery.
    private static long ControllerPredictiveNormalTarget(ContactBody a, ContactBody b,
        RigidContact contact, long remaining)
    {
        if (a.CoupledControllerContext && b.CoupledControllerContext)
            return CoupledPredictiveNormalTarget(a, b, contact, remaining);
        if (remaining <= 0 || remaining > S / 256
            || contact.BodyA != a.State.Definition.Id || contact.BodyB != b.State.Definition.Id
            || contact.ChildA != 0 || contact.ChildB != 0 || contact.Normal.YRaw != 0) return 0;
        ContactBody box, capsule;
        if (a.State.Definition.Shape == RigidShape.Box && (b.State.Definition.Shape == RigidShape.Capsule || b.State.Definition.Shape == RigidShape.Sphere && a.KinematicYawRateRaw!=0))
        { box = a; capsule = b; }
        else if (b.State.Definition.Shape == RigidShape.Box && (a.State.Definition.Shape == RigidShape.Capsule || a.State.Definition.Shape == RigidShape.Sphere && b.KinematicYawRateRaw!=0))
        { box = b; capsule = a; }
        else return 0;
        bool legacyPair=!box.IsStatic && !box.IsKinematic && capsule.IsStatic && capsule.IsKinematic
            && capsule.Geometry is {ShapeKind:RigidGeometryKind.Capsule} && capsule.State.Orientation==PhysicsQuaternion.Identity;
        bool integratedPair=box.IsKinematic && box.KinematicYawRateRaw!=0 && !capsule.IsStatic
            && capsule.Geometry is {ShapeKind:RigidGeometryKind.Sphere};
        if ((!legacyPair && !integratedPair) || box.Geometry is { } geometry && geometry.ShapeKind != RigidGeometryKind.Box
            || box.State.Orientation.XRaw != 0 || box.State.Orientation.ZRaw != 0) return 0;
        var omega = RigidContactSolver.AngularVelocity(box);
        if (omega.XRaw != 0 || omega.ZRaw != 0 || omega.YRaw == 0) return 0;

        // The side contact must use a horizontal Box face, not a curved edge or
        // arbitrary GJK direction. Match either sign of the current X/Z column.
        // This raw alignment tolerance classifies the policy only; it never
        // widens geometry acceptance. Post-solve full-path proof remains required.
        var rotation = box.State.Orientation.ToMatrix3();
        bool Aligned(PhysicsVector3 column)
        {
            if (!column.TryNormalize(out var axis)) return false;
            BigInteger x = (BigInteger)contact.Normal.YRaw * axis.ZRaw - (BigInteger)contact.Normal.ZRaw * axis.YRaw;
            BigInteger y = (BigInteger)contact.Normal.ZRaw * axis.XRaw - (BigInteger)contact.Normal.XRaw * axis.ZRaw;
            BigInteger z = (BigInteger)contact.Normal.XRaw * axis.YRaw - (BigInteger)contact.Normal.YRaw * axis.XRaw;
            BigInteger allowance = 64 * (BigInteger)S;
            BigInteger dot = (BigInteger)contact.Normal.XRaw * axis.XRaw
                + (BigInteger)contact.Normal.YRaw * axis.YRaw + (BigInteger)contact.Normal.ZRaw * axis.ZRaw;
            return BigInteger.Abs(x) <= allowance && BigInteger.Abs(y) <= allowance
                && BigInteger.Abs(z) <= allowance && BigInteger.Abs(BigInteger.Abs(dot) - (BigInteger)S * S) <= 128 * (BigInteger)S;
        }
        if (!Aligned(new(rotation.M11Raw, rotation.M21Raw, rotation.M31Raw))
            && !Aligned(new(rotation.M13Raw, rotation.M23Raw, rotation.M33Raw))) return 0;

        BigInteger speed = RigidShapeGeometry.LengthCeiling(capsule.State.Velocity - box.State.Velocity);
        BigInteger separation = RigidShapeGeometry.LengthCeiling(capsule.State.Position - box.State.Position);
        BigInteger angular = BigInteger.Abs((BigInteger)omega.YRaw);
        BigInteger scale = S;
        BigInteger travel = ControllerPredictiveCeil(speed * remaining, scale);
        // For ideal normalized Euler yaw, |n'|<=omega and |n''|<=2*omega².
        // Thus |g''| <= 2*|relativeV|*omega + 2*|relativeCOM(t)|*omega²,
        // with |relativeCOM(t)| <= initial separation + outward-rounded travel.
        BigInteger acceleration = ControllerPredictiveCeil(
            2 * speed * angular * scale + 2 * (separation + travel) * angular * angular,
            scale * scale);
        return checked((long)ControllerPredictiveCeil(acceleration * remaining, scale));
    }

    private static BigInteger ControllerPredictiveCeil(BigInteger numerator, BigInteger denominator)
        => (numerator + denominator - 1) / denominator;

    private static long CoupledPredictiveNormalTarget(ContactBody a, ContactBody b, RigidContact contact, long remaining)
    {
        if (remaining <= 0 || remaining > S / 256 || contact.BodyA != a.State.Definition.Id
            || contact.BodyB != b.State.Definition.Id || contact.ChildA != 0 || contact.ChildB != 0) return 0;
        ContactBody box, round;
        if (a.Geometry?.ShapeKind == RigidGeometryKind.Box && b.Geometry?.ShapeKind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule) { box = a; round = b; }
        else if (b.Geometry?.ShapeKind == RigidGeometryKind.Box && a.Geometry?.ShapeKind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule) { box = b; round = a; }
        else return 0;
        if (round.Geometry!.ShapeKind == RigidGeometryKind.Capsule
            && (round.State.Orientation != PhysicsQuaternion.Identity || RigidContactSolver.AngularVelocity(round) != default)) return 0;
        var omega = RigidContactSolver.AngularVelocity(box); if (omega == default) return 0;
        var matrix = box.State.Orientation.ToMatrix3();
        bool Aligned(PhysicsVector3 column)
        {
            if (!column.TryNormalize(out var n)) return false;
            BigInteger x = (BigInteger)contact.Normal.YRaw * n.ZRaw - (BigInteger)contact.Normal.ZRaw * n.YRaw;
            BigInteger y = (BigInteger)contact.Normal.ZRaw * n.XRaw - (BigInteger)contact.Normal.XRaw * n.ZRaw;
            BigInteger z = (BigInteger)contact.Normal.XRaw * n.YRaw - (BigInteger)contact.Normal.YRaw * n.XRaw;
            BigInteger dot = (BigInteger)contact.Normal.XRaw * n.XRaw + (BigInteger)contact.Normal.YRaw * n.YRaw + (BigInteger)contact.Normal.ZRaw * n.ZRaw;
            return BigInteger.Abs(x) <= 64 * (BigInteger)S && BigInteger.Abs(y) <= 64 * (BigInteger)S
                && BigInteger.Abs(z) <= 64 * (BigInteger)S && BigInteger.Abs(BigInteger.Abs(dot) - (BigInteger)S * S) <= 128 * (BigInteger)S;
        }
        if (!Aligned(new(matrix.M11Raw, matrix.M21Raw, matrix.M31Raw))
            && !Aligned(new(matrix.M12Raw, matrix.M22Raw, matrix.M32Raw))
            && !Aligned(new(matrix.M13Raw, matrix.M23Raw, matrix.M33Raw))) return 0;
        BigInteger speed = RigidShapeGeometry.LengthCeiling(round.State.Velocity - box.State.Velocity);
        BigInteger separation = RigidShapeGeometry.LengthCeiling(round.State.Position - box.State.Position)
            + (round.Geometry.ShapeKind == RigidGeometryKind.Capsule ? round.Geometry.Dimensions.YRaw : 0);
        BigInteger angular = RigidShapeGeometry.LengthCeiling(omega), scale = S;
        BigInteger travel = ControllerPredictiveCeil(speed * remaining, scale);
        BigInteger acceleration = ControllerPredictiveCeil(2 * speed * angular * scale
            + 2 * (separation + travel) * angular * angular, scale * scale);
        return checked((long)ControllerPredictiveCeil(acceleration * remaining, scale));
    }
}
