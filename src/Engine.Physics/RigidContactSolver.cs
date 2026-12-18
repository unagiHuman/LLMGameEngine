using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct ContactBody(FreeRigidBody State, bool IsStatic = false, RigidGeometry? Geometry = null)
{
    public bool IsKinematic { get; internal init; }
    // Candidate-only velocity of the explicit Integrated24 execution policy.
    // Cleared before authority is published; old snapshots never encode it.
    internal long KinematicYawRateRaw { get; init; }
    internal PhysicsVector3 KinematicAngularVelocity { get; init; }
    internal bool CoupledControllerContext { get; init; }
}
public readonly record struct ContactSettings(PhysicsVector3 Gravity, long RestitutionRaw = 0);
public readonly record struct ContactImpulseResult(ContactBody BodyA, ContactBody BodyB, long ImpulseRaw, long EffectiveMassRaw);
public readonly record struct ContactImpulseEvent(int Substep, RigidContact Contact, long NormalImpulseRaw);

/// <summary>Frictionless normal impulses with world angular momentum and one shared contact point.</summary>
public static class RigidContactSolver
{
    public const string ContractId = "physics-contact-normal-angular-sub4-iter8-pos16-v0";
    private const long S = Fix64.Scale;
    public static PhysicsVector3 AngularVelocity(ContactBody body)
    {
        if (body.IsKinematic && body.KinematicAngularVelocity != default) return body.KinematicAngularVelocity;
        if (body.IsKinematic && body.KinematicYawRateRaw != 0) return new(0, body.KinematicYawRateRaw, 0);
        if (body.IsStatic) return default;
        if (body.Geometry is null) return FreeRigidBodyWorld.AngularVelocity(body.State);
        if (RigidBodyMathPreparation.Current is { } preparation && preparation.TryAngularVelocity(body, out var prepared)) return prepared;
        return WorldInverseInertia(body, body.State.AngularMomentum);
    }
    public static PhysicsVector3 WorldInverseInertia(ContactBody body, PhysicsVector3 vector)
    {
        if (body.IsStatic) return default;
        if (body.Geometry is not null)
        {
            if (RigidBodyMathPreparation.Current is { } preparation && preparation.TryWorldInverseInertia(body, vector, out var prepared)) return prepared;
            var rotation = body.Geometry.MatrixForOrientation(body.State.Orientation);
            return rotation.Transform(RigidShapeMassProperties.BodyInverseInertia(body).Transform(rotation.Transpose().Transform(vector)));
        }
        var inverse = FreeRigidBodyWorld.BodyInverseInertia(body.State.Definition);
        if (body.State.Definition.Shape == RigidShape.Sphere) return vector * Fix64.FromRaw(inverse.XRaw);
        var r = body.State.Orientation.ToMatrix3();
        return r.Transform(PhysicsMatrix3.Diagonal(inverse.XRaw, inverse.YRaw, inverse.ZRaw).Transform(r.Transpose().Transform(vector)));
    }
    internal static Fix64 InverseMass(ContactBody b) => b.IsStatic ? Fix64.Zero : Fix64.One / Fix64.FromRaw(b.State.Definition.MassRaw);
    internal static void Validate(ContactBody b, bool validateAngularSpeed = true)
    {
        var receipt = RigidBodyValidationReceipt.Current;
        if (receipt?.TryReuse(b, validateAngularSpeed) == true) return;
        try { ValidateCore(b, validateAngularSpeed); }
        catch (RigidBodyException e) when (e.Code is "DYNAMICS_BOUNDS" or "RIGID_BOUNDS")
        {
            throw e.WithContext($"body={b.State.Definition.Id}; shape={b.Geometry?.ShapeKind.ToString() ?? b.State.Definition.Shape.ToString()}");
        }
        receipt?.Remember(b, validateAngularSpeed);
    }

    private static void ValidateCore(ContactBody b, bool validateAngularSpeed)
    {
        if (b.Geometry is null) FreeRigidBodyWorld.Validate(b.State,validateAngularSpeed); else RigidShapeMassProperties.Validate(b,validateAngularSpeed);
        if (b.IsKinematic && (!b.IsStatic || b.Geometry is null || b.State.AngularMomentum != default)) throw new RigidBodyException("KINEMATIC_BODY");
        if (b.KinematicYawRateRaw != 0 && (!b.IsKinematic || b.Geometry?.ShapeKind != RigidGeometryKind.Box
            || b.State.Orientation.XRaw != 0 || b.State.Orientation.ZRaw != 0
            || Int128.Abs((Int128)b.KinematicYawRateRaw) > 4 * S)) throw new RigidBodyException("INTEGRATED_YAW_RATE");
        if (b.KinematicAngularVelocity != default && (!b.CoupledControllerContext || !b.IsKinematic
            || b.Geometry?.ShapeKind != RigidGeometryKind.Box || RigidShapeGeometry.LengthCeiling(b.KinematicAngularVelocity) > 4 * S))
            throw new RigidBodyException("COUPLED_ANGULAR_RATE");
        if(b.IsKinematic && (Int128.Abs((Int128)b.State.Velocity.XRaw)>8*S || Int128.Abs((Int128)b.State.Velocity.YRaw)>8*S || Int128.Abs((Int128)b.State.Velocity.ZRaw)>8*S
            || b.State.Velocity.XRaw%64!=0 || b.State.Velocity.YRaw%64!=0 || b.State.Velocity.ZRaw%64!=0))throw new RigidBodyException("KINEMATIC_VELOCITY");
        if (b.IsStatic && ((!b.IsKinematic && b.State.Velocity != default) || b.State.AngularMomentum != default)) throw new RigidBodyException("CONTACT_STATIC_STATE");
    }
    internal static void ValidateContact(ContactBody a, ContactBody b, RigidContact contact)
    {
        if (contact.BodyA != a.State.Definition.Id || contact.BodyB != b.State.Definition.Id || contact.BodyA == contact.BodyB)
            throw new RigidBodyException("CONTACT_PAIR");
        static bool Child(ContactBody body, uint id) => body.Geometry is { ShapeKind: RigidGeometryKind.Compound } g
            ? g.Children.Any(c => c.Id == id) : id == 0;
        if (!Child(a,contact.ChildA) || !Child(b,contact.ChildB)) throw new RigidBodyException("SHAPE_CONTACT_CHILD_ID");
        long square = PhysicsVector3.Dot(contact.Normal, contact.Normal).Raw;
        if (Int128.Abs((Int128)square - S) > 64) throw new RigidBodyException("CONTACT_NORMAL");
        if (contact.Point.XRaw < -1040 * S || contact.Point.XRaw > 1040 * S || contact.Point.YRaw < -1040 * S || contact.Point.YRaw > 1040 * S || contact.Point.ZRaw < -1040 * S || contact.Point.ZRaw > 1040 * S || contact.PenetrationRaw < 0)
            throw new RigidBodyException("CONTACT_GEOMETRY");
    }
    internal static Fix64 NormalVelocity(ContactBody a, ContactBody b, RigidContact c)
    {
        var va = a.State.Velocity + PhysicsVector3.Cross(AngularVelocity(a), c.Point - a.State.Position);
        var vb = b.State.Velocity + PhysicsVector3.Cross(AngularVelocity(b), c.Point - b.State.Position);
        return PhysicsVector3.Dot(vb - va, c.Normal);
    }
    public static long NormalEffectiveMass(ContactBody a, ContactBody b, RigidContact c)
    {
        Validate(a); Validate(b); ValidateContact(a, b, c);
        return EffectiveMass(a, b, c).Raw;
    }
    internal static Fix64 EffectiveMass(ContactBody a, ContactBody b, RigidContact c)
    {
        var sa = PhysicsVector3.Cross(c.Point - a.State.Position, c.Normal);
        var sb = PhysicsVector3.Cross(c.Point - b.State.Position, c.Normal);
        var k = (InverseMass(a) + InverseMass(b)) * PhysicsVector3.Dot(c.Normal, c.Normal)
            + PhysicsVector3.Dot(sa, WorldInverseInertia(a, sa)) + PhysicsVector3.Dot(sb, WorldInverseInertia(b, sb));
        if (k.Raw <= 0) throw new RigidBodyException("CONTACT_EFFECTIVE_MASS");
        return k;
    }
    internal static ContactBody Apply(ContactBody body, PhysicsVector3 impulse, PhysicsVector3 point, bool deferAngularSpeed = false)
    {
        if (body.IsStatic) return body;
        if (impulse == default && body.State.Definition.MassRaw > 0)
        {
            // Zero / positive mass and the two zero additions preserve every
            // State bit. Keep the original checked arm subtraction and all
            // validation; nonpositive mass stays on the original arithmetic path.
            _ = point - body.State.Position;
            Validate(body, !deferAngularSpeed);
            return body;
        }
        var state = body.State with
        {
            Velocity = body.State.Velocity + impulse / Fix64.FromRaw(body.State.Definition.MassRaw),
            AngularMomentum = body.State.AngularMomentum + PhysicsVector3.Cross(point - body.State.Position, impulse)
        };
        var result = body with { State = state }; Validate(result,!deferAngularSpeed); return result;
    }
    /// <summary>Resolves one impact without integration/position correction. Inputs remain independently owned.</summary>
    public static ContactImpulseResult ResolveImpact(ContactBody a, ContactBody b, RigidContact contact, long restitutionRaw)
    {
        var normal = ResolveNormalCandidate(a, b, contact, restitutionRaw);
        return normal with { BodyA = RigidAngularLimit.Finish(normal.BodyA, null), BodyB = RigidAngularLimit.Finish(normal.BodyB, null) };
    }

    internal static ContactImpulseResult ResolveNormalCandidate(ContactBody a, ContactBody b, RigidContact contact, long restitutionRaw)
    {
        Validate(a); Validate(b); ValidateContact(a, b, contact);
        if (restitutionRaw < 0 || restitutionRaw > S) throw new RigidBodyException("CONTACT_RESTITUTION");
        var k = EffectiveMass(a, b, contact); var vn = NormalVelocity(a, b, contact);
        if (vn.Raw >= 0) return new(a, b, 0, k.Raw);
        var amount = -(Fix64.One + Fix64.FromRaw(restitutionRaw)) * vn / k;
        var impulse = contact.Normal * amount;
        return new(Apply(a, -impulse, contact.Point, true), Apply(b, impulse, contact.Point, true), amount.Raw, k.Raw);
    }
}
