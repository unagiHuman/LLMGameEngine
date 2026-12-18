using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public enum JointKind : uint { BallSocket = 1, Hinge = 2, Fixed = 3, Distance = 4, Slider = 5, Spring = 6, SixDof = 7 }
public readonly record struct JointDefinition(uint Id, JointKind Kind, uint BodyA, uint BodyB,
    PhysicsVector3 LocalAnchorA, PhysicsVector3 LocalAnchorB,
    PhysicsVector3 LocalAxisA, PhysicsVector3 LocalAxisB,
    PhysicsVector3 LocalReferenceA, PhysicsVector3 LocalReferenceB,
    long LowerAngleRaw = 0, long UpperAngleRaw = 0, long MotorSpeedRaw = 0,
    long MaximumMotorTorqueRaw = 0, bool LimitEnabled = false, bool MotorEnabled = false)
{ public JointAdvancedSettings? Advanced { get; init; } }
/// <summary>World-space accumulated impulses; limit is positive at the lower and negative at the upper bound.</summary>
public readonly record struct JointState(uint JointId, PhysicsVector3 LinearImpulse,
    PhysicsVector3 AlignmentImpulse, long LimitImpulseRaw, long MotorImpulseRaw)
{ public JointAdvancedState Advanced { get; init; } }
public readonly record struct JointDiagnostic(uint JointId, long AnchorErrorRaw, long AxisErrorRaw, long AngleRaw)
{ public long SoftErrorRaw { get; init; } public PhysicsVector3 LinearCoordinate { get; init; } public PhysicsVector3 AngularCoordinate { get; init; } }

/// <summary>Fixed-order ball socket and hinge constraints; no floating point or hidden persistent state.</summary>
public static partial class RigidJointSolver
{
    public const string ContractId = "physics-joint-ball-hinge-cordic-gauss-q32.32-v1";
    public const string ShapeVelocityContractId = "physics-shape-joint-atomic-world-substep-omega16-gate-v2";
    public const long PiRaw = 13_493_037_705;
    private const long S = Fix64.Scale;
    private const long MaximumAccumulator = 512 * S;
    private static readonly long[] AtanTable = [3373259426, 1991351318, 1052175346, 534100635, 268086748,
        134174063, 67103403, 33553749, 16777131, 8388597, 4194303, 2097152, 1048576, 524288, 262144,
        131072, 65536, 32768, 16384, 8192, 4096, 2048, 1024, 512, 256, 128, 64, 32, 16, 8, 4, 2, 1];
    internal readonly record struct Frame(PhysicsVector3 OffsetA, PhysicsVector3 OffsetB, PhysicsVector3 Error,
        PhysicsVector3 AxisA, PhysicsVector3 AxisB, PhysicsVector3 Tangent, PhysicsVector3 Bitangent, long AngleRaw);

    public static void Validate(JointDefinition definition, ContactBody a, ContactBody b) => ValidateCore(definition,a,b,true);
    private static void ValidateCore(JointDefinition definition, ContactBody a, ContactBody b,bool validateAngularSpeed)
    {
        if (AdvancedKind(definition.Kind)) { ValidateAdvanced(definition, a, b, validateAngularSpeed); return; }
        if (definition.Advanced is not null) throw new RigidBodyException("JOINT_ADVANCED_LEGACY_DEFINITION");
        RigidContactSolver.Validate(a,validateAngularSpeed); RigidContactSolver.Validate(b,validateAngularSpeed);
        if (definition.Id == 0 || definition.BodyA != a.State.Definition.Id || definition.BodyB != b.State.Definition.Id
            || definition.BodyA == definition.BodyB || a.IsStatic && b.IsStatic)
            throw new RigidBodyException("JOINT_BODY");
        Bound(definition.LocalAnchorA, 16 * S); Bound(definition.LocalAnchorB, 16 * S);
        if (definition.Kind == JointKind.BallSocket)
        {
            if (definition.LocalAxisA != default || definition.LocalAxisB != default || definition.LocalReferenceA != default
                || definition.LocalReferenceB != default || definition.LimitEnabled || definition.MotorEnabled
                || definition.LowerAngleRaw != 0 || definition.UpperAngleRaw != 0 || definition.MotorSpeedRaw != 0 || definition.MaximumMotorTorqueRaw != 0)
                throw new RigidBodyException("JOINT_BALL_DEFINITION");
        }
        else if (definition.Kind == JointKind.Hinge)
        {
            Unit(definition.LocalAxisA); Unit(definition.LocalAxisB); Unit(definition.LocalReferenceA); Unit(definition.LocalReferenceB);
            if (Abs(Dot(definition.LocalAxisA, definition.LocalReferenceA)) > 64 || Abs(Dot(definition.LocalAxisB, definition.LocalReferenceB)) > 64)
                throw new RigidBodyException("JOINT_REFERENCE");
            if (definition.LowerAngleRaw < -PiRaw || definition.UpperAngleRaw > PiRaw || definition.LowerAngleRaw > definition.UpperAngleRaw
                || definition.MotorSpeedRaw < -8 * S || definition.MotorSpeedRaw > 8 * S
                || definition.MaximumMotorTorqueRaw < 0 || definition.MaximumMotorTorqueRaw > 128 * S)
                throw new RigidBodyException("JOINT_LIMIT_MOTOR");
        }
        else throw new RigidBodyException("JOINT_KIND");
    }

    public static void ValidateState(JointDefinition definition, JointState state, ContactBody a, ContactBody b, long hRaw)
    {
        if (AdvancedKind(definition.Kind)) { ValidateAdvancedState(definition, state, a, b, hRaw); return; }
        if (state.Advanced != default) throw new RigidBodyException("JOINT_ADVANCED_LEGACY_STATE");
        Validate(definition, a, b); StepSize(hRaw);
        if (state.JointId != definition.Id) throw new RigidBodyException("JOINT_STATE_ID");
        Bound(state.LinearImpulse, MaximumAccumulator); Bound(state.AlignmentImpulse, MaximumAccumulator);
        if (Abs(state.LimitImpulseRaw) > MaximumAccumulator || Abs(state.MotorImpulseRaw) > MaximumAccumulator)
            throw new RigidBodyException("JOINT_STATE_BOUNDS");
        long cap = (Fix64.FromRaw(definition.MaximumMotorTorqueRaw) * Fix64.FromRaw(hRaw)).Raw;
        if ((!definition.MotorEnabled && state.MotorImpulseRaw != 0) || (Int128)Abs(state.MotorImpulseRaw) > (Int128)cap + 64
            || (!definition.LimitEnabled && state.LimitImpulseRaw != 0)) throw new RigidBodyException("JOINT_STATE_MOTOR_LIMIT");
        if (definition.Kind == JointKind.BallSocket && (state.AlignmentImpulse != default || state.LimitImpulseRaw != 0 || state.MotorImpulseRaw != 0))
            throw new RigidBodyException("JOINT_STATE_BALL");
        if (definition.Kind == JointKind.Hinge && definition.LimitEnabled && definition.LowerAngleRaw != definition.UpperAngleRaw)
        {
            long angle = MakeFrame(definition, a, b).AngleRaw;
            var limit = GeometricLimit(definition, angle);
            if (IsFullRange(definition) && state.LimitImpulseRaw != 0
                || state.LimitImpulseRaw > 0 && (Abs(WrapAngle((Int128)angle - definition.LowerAngleRaw)) > S / 512 || limit.Side == -1)
                || state.LimitImpulseRaw < 0 && (Abs(WrapAngle((Int128)angle - definition.UpperAngleRaw)) > S / 512 || limit.Side == 1))
                throw new RigidBodyException("JOINT_STATE_LIMIT");
        }
    }

    public static JointDiagnostic Evaluate(JointDefinition definition, ContactBody a, ContactBody b)
    {
        if (AdvancedKind(definition.Kind)) return EvaluateAdvanced(definition, a, b);
        Validate(definition, a, b);
        var f = MakeFrame(definition, a, b);
        return new(definition.Id, f.Error.LengthRaw(), definition.Kind == JointKind.Hinge ? (f.AxisA - f.AxisB).LengthRaw() : 0, f.AngleRaw);
    }

    /// <summary>
    /// Distance to the closest allowed endpoint on the angle circle. Numeric
    /// interval members and the full [-pi,pi] range have zero violation. Outside
    /// endpoint-distance ties choose the lower endpoint. Locked endpoints are
    /// bilateral and -pi/+pi denote the same direction.
    /// </summary>
    public static long LimitViolationRaw(JointDefinition definition, long angleRaw) => AdvancedKind(definition.Kind) ? 0 : Abs(GeometricLimit(definition, angleRaw).Error);

    public static void WarmStart(JointDefinition definition, ref ContactBody a, ref ContactBody b, ref JointState state, long hRaw)
    {
        Validate(definition, a, b);
        var ca = a; var cb = b; var next = state;
        _ = TryWarmStart(definition, ref ca, ref cb, ref next, hRaw, false);
        FinishVelocity(ref ca, ref cb);
        a = ca; b = cb; state = next;
    }

    internal static bool TryWarmStart(JointDefinition definition, ref ContactBody a, ref ContactBody b,
        ref JointState state, long hRaw, bool discardOverspeed)
    {
        if (AdvancedKind(definition.Kind)) return WarmAdvanced(definition, ref a, ref b, ref state, hRaw, discardOverspeed);
        ValidateCore(definition, a, b, false); StepSize(hRaw);
        if (state.JointId != definition.Id) throw new RigidBodyException("JOINT_STATE_ID");
        var ca = a; var cb = b; var next = state; var f = MakeFrame(definition, ca, cb);
        if (definition.Kind == JointKind.Hinge)
        {
            next = next with { AlignmentImpulse = next.AlignmentImpulse - f.AxisA * Fix64.FromRaw(Dot(next.AlignmentImpulse, f.AxisA)) };
            long speed = Dot(RigidContactSolver.AngularVelocity(cb) - RigidContactSolver.AngularVelocity(ca), f.AxisA);
            int limit = VelocityLimit(definition, f.AngleRaw, speed, hRaw, 0).Side;
            if (limit == 0 || limit == 1 && next.LimitImpulseRaw < 0 || limit == -1 && next.LimitImpulseRaw > 0)
                next = next with { LimitImpulseRaw = 0 };
            // Only impulses near the corresponding current endpoint are reusable
            // across substeps. Predictive rows farther away start with zero lambda.
            if (limit == 1 && Abs(WrapAngle((Int128)f.AngleRaw - definition.LowerAngleRaw)) > S / 512
                || limit == -1 && Abs(WrapAngle((Int128)f.AngleRaw - definition.UpperAngleRaw)) > S / 512)
                next = next with { LimitImpulseRaw = 0 };
            long cap = (Fix64.FromRaw(definition.MaximumMotorTorqueRaw) * Fix64.FromRaw(hRaw)).Raw;
            next = next with { MotorImpulseRaw = definition.MotorEnabled ? Math.Clamp(next.MotorImpulseRaw, -cap, cap) : 0 };
        }
        else next = next with { AlignmentImpulse = default, LimitImpulseRaw = 0, MotorImpulseRaw = 0 };
        ApplyPoint(ref ca, ref cb, f.OffsetA, f.OffsetB, next.LinearImpulse, true);
        if (discardOverspeed && (RigidAngularLimit.Exceeds(ca) || RigidAngularLimit.Exceeds(cb))) return false;
        ApplyAngular(ref ca, ref cb, next.AlignmentImpulse + f.AxisA * Fix64.FromRaw(checked(next.LimitImpulseRaw + next.MotorImpulseRaw)), true);
        if (discardOverspeed && (RigidAngularLimit.Exceeds(ca) || RigidAngularLimit.Exceeds(cb))) return false;
        CheckStateBounds(next); a = ca; b = cb; state = next;
        return true;
    }

    public static void SolveVelocity(JointDefinition definition, ref ContactBody a, ref ContactBody b, ref JointState state, long hRaw)
        => SolveVelocityCore(definition,ref a,ref b,ref state,hRaw,false);
    // Private world candidates are never integrated/published until the complete
    // velocity sweep has passed the unchanged angular-speed bound.
    internal static void SolveVelocityCandidate(JointDefinition definition, ref ContactBody a, ref ContactBody b, ref JointState state,long hRaw)
        => SolveVelocityCore(definition,ref a,ref b,ref state,hRaw,true);
    internal static void SolveVelocityCcd(JointDefinition definition,ref ContactBody a,ref ContactBody b,ref JointState state,long remainingRaw)
    {
        if(remainingRaw<0||remainingRaw>S/256)throw new RigidBodyException("JOINT_CCD_TIME");
        SolveVelocityCore(definition,ref a,ref b,ref state,S/256,true,Math.Max(1,remainingRaw),false);
    }
    private static void SolveVelocityCore(JointDefinition definition,ref ContactBody a,ref ContactBody b,ref JointState state,long hRaw,bool worldCandidate,long? limitTime=null,bool solveMotor=true,VelocityPreparation? preparation=null)
    {
        if (AdvancedKind(definition.Kind)) { SolveAdvancedVelocity(definition, ref a, ref b, ref state, hRaw, worldCandidate, limitTime ?? hRaw, solveMotor); return; }
        ValidateCore(definition, a, b,!worldCandidate); StepSize(hRaw);
        if (state.JointId != definition.Id) throw new RigidBodyException("JOINT_STATE_ID");
        var ca = a; var cb = b; var next = state;
        var f = preparation is null ? MakeFrame(definition, ca, cb) : preparation.ReadFrame(definition, ca, cb);
        const bool deferAngularSpeed = true;
        var va = ca.State.Velocity + PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(ca), f.OffsetA);
        var vb = cb.State.Velocity + PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(cb), f.OffsetB);
        var linear = preparation is null ? Solve(PointMass(ca, cb, f.OffsetA, f.OffsetB), va - vb)
            : preparation.SolvePoint(preparation.ReadPointMass(ca, cb, f), va - vb);
        next = next with { LinearImpulse = next.LinearImpulse + linear };
        ApplyPoint(ref ca, ref cb, f.OffsetA, f.OffsetB, linear,deferAngularSpeed);
        if (definition.Kind == JointKind.Hinge)
        {
            var relative = RigidContactSolver.AngularVelocity(cb) - RigidContactSolver.AngularVelocity(ca);
            var alignment = preparation is null
                ? SolveAngularPlane(ca, cb, f.Tangent, f.Bitangent, -Dot(relative, f.Tangent), -Dot(relative, f.Bitangent))
                : preparation.SolvePlane(ca, cb, f.Tangent, f.Bitangent, -Dot(relative, f.Tangent), -Dot(relative, f.Bitangent));
            next = next with { AlignmentImpulse = next.AlignmentImpulse + alignment };
            ApplyAngular(ref ca, ref cb, alignment,deferAngularSpeed);
            long axialMass = preparation is null ? Dot(f.AxisA, AngularMass(ca, cb, f.AxisA))
                : preparation.ReadAxialMass(ca, cb, f.AxisA);
            if (axialMass <= 0) throw new RigidBodyException("JOINT_EFFECTIVE_MASS");
            // Motor precedes the unilateral limit, so the final row cannot leave
            // an outward motor velocity at an active bound.
            if (definition.MotorEnabled && solveMotor)
            {
                long speed = Dot(RigidContactSolver.AngularVelocity(cb) - RigidContactSolver.AngularVelocity(ca), f.AxisA);
                long change = (Fix64.FromRaw(definition.MotorSpeedRaw - speed) / Fix64.FromRaw(axialMass)).Raw;
                long cap = (Fix64.FromRaw(definition.MaximumMotorTorqueRaw) * Fix64.FromRaw(hRaw)).Raw;
                long amount = Math.Clamp(checked(next.MotorImpulseRaw + change), -cap, cap);
                ApplyAngular(ref ca, ref cb, f.AxisA * Fix64.FromRaw(checked(amount - next.MotorImpulseRaw)),deferAngularSpeed);
                next = next with { MotorImpulseRaw = amount };
            }
            long limitSpeed = Dot(RigidContactSolver.AngularVelocity(cb) - RigidContactSolver.AngularVelocity(ca), f.AxisA);
            var limit = VelocityLimit(definition, f.AngleRaw, limitSpeed, limitTime??hRaw, next.LimitImpulseRaw);
            int side = limit.Side;
            if (side != 0)
            {
                long change = (Fix64.FromRaw(checked(limit.AllowedSpeed - limitSpeed)) / Fix64.FromRaw(axialMass)).Raw;
                long amount = checked(next.LimitImpulseRaw + change);
                amount = side == 1 ? Math.Max(0, amount) : side == -1 ? Math.Min(0, amount) : amount;
                ApplyAngular(ref ca, ref cb, f.AxisA * Fix64.FromRaw(checked(amount - next.LimitImpulseRaw)),deferAngularSpeed);
                next = next with { LimitImpulseRaw = amount };
            }
            else next = next with { LimitImpulseRaw = 0 };
        }
        if (!worldCandidate) FinishVelocity(ref ca, ref cb);
        CheckStateBounds(next); a = ca; b = cb; state = next;
    }

    // Standalone calls publish both endpoints together. World candidates
    // remain private until every row of the velocity phase has run.
    private static void FinishVelocity(ref ContactBody a, ref ContactBody b)
    {
        a = RigidAngularLimit.Finish(a, null);
        b = RigidAngularLimit.Finish(b, null);
        RigidContactSolver.Validate(a);
        RigidContactSolver.Validate(b);
    }

    public static void SolvePosition(JointDefinition definition, ref ContactBody a, ref ContactBody b)
    {
        SolvePosition(definition, ref a, ref b, null);
    }
    internal static void SolvePosition(JointDefinition definition, ref ContactBody a, ref ContactBody b, AngularClampTracker? tracker)
    {
        if (AdvancedKind(definition.Kind)) { SolveAdvancedPosition(definition, ref a, ref b, tracker); return; }
        Validate(definition, a, b); var ca = a; var cb = b; var f = MakeFrame(definition, ca, cb);
        var relaxation=Fix64.FromRaw(ca.Geometry is not null||cb.Geometry is not null?S:3*S/4);
        var correction = ClampLength(-f.Error * relaxation, S / 4);
        var linear = Solve(PointMass(ca, cb, f.OffsetA, f.OffsetB), correction);
        PosePoint(ref ca, ref cb, f.OffsetA, f.OffsetB, linear);
        if (definition.Kind == JointKind.Hinge)
        {
            f = MakeFrame(definition, ca, cb);
            var cross = PhysicsVector3.Cross(f.AxisA, f.AxisB);
            long sine = cross.LengthRaw(), cosine = Dot(f.AxisA, f.AxisB);
            var direction = sine == 0 ? f.Tangent : UnitVector(cross);
            long angle = Atan2(sine, cosine);
            var desired = direction * Fix64.FromRaw(-Math.Min(S / 4, (Fix64.FromRaw(angle) * relaxation).Raw));
            var alignment = SolveAngularPlane(ca, cb, f.Tangent, f.Bitangent, Dot(desired, f.Tangent), Dot(desired, f.Bitangent));
            PoseAngular(ref ca, ref cb, alignment);
            f = MakeFrame(definition, ca, cb);
            if (definition.LimitEnabled)
            {
                long error = GeometricLimit(definition, f.AngleRaw).Error;
                if (error != 0)
                {
                    long mass = Dot(f.AxisA, AngularMass(ca, cb, f.AxisA));
                    if (mass <= 0) throw new RigidBodyException("JOINT_EFFECTIVE_MASS");
                    var amount = Fix64.FromRaw(Math.Clamp(-error, -S / 4, S / 4)) * relaxation / Fix64.FromRaw(mass);
                    PoseAngular(ref ca, ref cb, f.AxisA * amount);
                }
            }
        }
        ca = RigidAngularLimit.Finish(ca, tracker);
        cb = RigidAngularLimit.Finish(cb, tracker);
        RigidContactSolver.Validate(ca); RigidContactSolver.Validate(cb); a = ca; b = cb;
    }

    private static Frame MakeFrame(JointDefinition d, ContactBody a, ContactBody b)
    {
        if (RigidSolverPreparationPolicy.Legacy) return MakeFrameLegacy(d, a, b);
        // Geometry keeps only a complete successful ToMatrix3 result for this
        // exact quaternion. Reuse that pure calculation, retaining each body's
        // validation and the original matrix/transform evaluation order.
        var rotationA = a.Geometry is { } geometryA
            ? geometryA.MatrixForOrientation(a.State.Orientation) : a.State.Orientation.ToMatrix3();
        var ra = rotationA.Transform(d.LocalAnchorA);
        var rotationB = b.Geometry is { } geometryB
            ? geometryB.MatrixForOrientation(b.State.Orientation) : b.State.Orientation.ToMatrix3();
        var rb = rotationB.Transform(d.LocalAnchorB);
        var error = b.State.Position + rb - a.State.Position - ra;
        if (d.Kind == JointKind.BallSocket) return new(ra, rb, error, default, default, default, default, 0);
        var axisA = UnitVector(rotationA.Transform(d.LocalAxisA));
        var axisB = UnitVector(rotationB.Transform(d.LocalAxisB));
        var refA = rotationA.Transform(d.LocalReferenceA);
        refA = UnitVector(refA - axisA * Fix64.FromRaw(Dot(refA, axisA)));
        var refB = rotationB.Transform(d.LocalReferenceB);
        refB = UnitVector(refB - axisA * Fix64.FromRaw(Dot(refB, axisA)));
        var bitangent = UnitVector(PhysicsVector3.Cross(axisA, refA));
        long angle = Atan2(Dot(axisA, PhysicsVector3.Cross(refA, refB)), Dot(refA, refB));
        return new(ra, rb, error, axisA, axisB, refA, bitangent, angle);
    }

    private static Frame MakeFrameLegacy(JointDefinition d, ContactBody a, ContactBody b)
    {
        var ra = a.State.Orientation.Rotate(d.LocalAnchorA); var rb = b.State.Orientation.Rotate(d.LocalAnchorB);
        var error = b.State.Position + rb - a.State.Position - ra;
        if (d.Kind == JointKind.BallSocket) return new(ra, rb, error, default, default, default, default, 0);
        var axisA = UnitVector(a.State.Orientation.Rotate(d.LocalAxisA));
        var axisB = UnitVector(b.State.Orientation.Rotate(d.LocalAxisB));
        var refA = a.State.Orientation.Rotate(d.LocalReferenceA);
        refA = UnitVector(refA - axisA * Fix64.FromRaw(Dot(refA, axisA)));
        var refB = b.State.Orientation.Rotate(d.LocalReferenceB);
        refB = UnitVector(refB - axisA * Fix64.FromRaw(Dot(refB, axisA)));
        var bitangent = UnitVector(PhysicsVector3.Cross(axisA, refA));
        long angle = Atan2(Dot(axisA, PhysicsVector3.Cross(refA, refB)), Dot(refA, refB));
        return new(ra, rb, error, axisA, axisB, refA, bitangent, angle);
    }

    private static bool IsFullRange(JointDefinition d) => d.LowerAngleRaw == -PiRaw && d.UpperAngleRaw == PiRaw;
    internal static void ValidateVelocityCcd(JointDefinition d,ContactBody a,ContactBody b,JointState state,long remainingRaw)
    {
        if (AdvancedKind(d.Kind)) { ValidateAdvancedVelocityCcd(d, a, b, remainingRaw); return; }
        if(d.Kind!=JointKind.Hinge||!d.LimitEnabled)return;
        var f=MakeFrame(d,a,b);long speed=Dot(f.AxisA,RigidContactSolver.AngularVelocity(b)-RigidContactSolver.AngularVelocity(a));
        var limit=VelocityLimit(d,f.AngleRaw,speed,Math.Max(1,remainingRaw),state.LimitImpulseRaw);
        long error=checked(speed-limit.AllowedSpeed),epsilon=S/65536;
        if(limit.Side==2&&Abs(error)>epsilon||limit.Side==1&&error < -epsilon||limit.Side==-1&&error>epsilon)
            throw new RigidBodyException("JOINT_CCD_LIMIT_VELOCITY");
    }
    private static (int Side, long Error) GeometricLimit(JointDefinition d, long angle)
    {
        if (!d.LimitEnabled || IsFullRange(d)) return (0, 0);
        if (d.LowerAngleRaw == d.UpperAngleRaw) return (2, WrapAngle((Int128)angle - d.LowerAngleRaw));
        if (angle >= d.LowerAngleRaw && angle <= d.UpperAngleRaw) return (0, 0);
        long lower = WrapAngle((Int128)angle - d.LowerAngleRaw), upper = WrapAngle((Int128)angle - d.UpperAngleRaw);
        return Abs(lower) <= Abs(upper) ? (1, lower) : (-1, upper);
    }
    private static (int Side, long AllowedSpeed) VelocityLimit(JointDefinition d, long angle, long speed, long hRaw, long priorImpulse)
    {
        var geometric = GeometricLimit(d, angle);
        if (!d.LimitEnabled || IsFullRange(d)) return (0, 0);
        if (geometric.Side != 0) return (geometric.Side, 0);
        int side = angle == d.LowerAngleRaw ? 1 : angle == d.UpperAngleRaw ? -1
            : priorImpulse > 0 ? 1 : priorImpulse < 0 ? -1 : 0;
        if (side == 0)
        {
            Int128 next = (Int128)angle + (Fix64.FromRaw(speed) * Fix64.FromRaw(hRaw)).Raw;
            // Compare the unwrapped path before principal-angle reduction: even a
            // short excluded arc around pi must not be jumped over into the range.
            // A 64-raw touch guard retains a predictive row through scalar rounding.
            if (speed < 0 && next <= (Int128)d.LowerAngleRaw + 64) side = 1;
            else if (speed > 0 && next >= (Int128)d.UpperAngleRaw - 64) side = -1;
        }
        if (side == 0) return (0, 0);
        long endpoint = side == 1 ? d.LowerAngleRaw : d.UpperAngleRaw;
        long distance = WrapAngle((Int128)endpoint - angle);
        return (side, (Fix64.FromRaw(distance) / Fix64.FromRaw(hRaw)).Raw);
    }
    private static long WrapAngle(Int128 angle)
    {
        Int128 period = 2 * (Int128)PiRaw;
        angle %= period;
        if (angle > PiRaw) angle -= period;
        else if (angle < -PiRaw) angle += period;
        return checked((long)angle);
    }
    private static PhysicsVector3 AngularMass(ContactBody a, ContactBody b, PhysicsVector3 v) =>
        RigidContactSolver.WorldInverseInertia(a, v) + RigidContactSolver.WorldInverseInertia(b, v);
    private static PhysicsMatrix3 PointMass(ContactBody a, ContactBody b, PhysicsVector3 ra, PhysicsVector3 rb)
    {
        var mass = RigidContactSolver.InverseMass(a) + RigidContactSolver.InverseMass(b);
        PhysicsVector3 Column(PhysicsVector3 direction) => direction * mass
            + PhysicsVector3.Cross(RigidContactSolver.WorldInverseInertia(a, PhysicsVector3.Cross(ra, direction)), ra)
            + PhysicsVector3.Cross(RigidContactSolver.WorldInverseInertia(b, PhysicsVector3.Cross(rb, direction)), rb);
        var x = Column(PhysicsVector3.UnitX); var y = Column(PhysicsVector3.UnitY); var z = Column(PhysicsVector3.UnitZ);
        return new(x.XRaw, y.XRaw, z.XRaw, x.YRaw, y.YRaw, z.YRaw, x.ZRaw, y.ZRaw, z.ZRaw);
    }

    private static PhysicsVector3 SolveAngularPlane(ContactBody a, ContactBody b, PhysicsVector3 t, PhysicsVector3 u, long rhsT, long rhsU)
    {
        if (RigidSolverPreparationPolicy.Legacy) return SolveAngularPlaneLegacy(a, b, t, u, rhsT, rhsU);
        var massT = AngularMass(a, b, t);
        long tt = Dot(t, massT);
        var massU = AngularMass(a, b, u);
        long tu = Dot(t, massU);
        long ut = Dot(u, massT), uu = Dot(u, massU);
        var result = Solve(new(tt, tu, 0, ut, uu, 0, 0, 0, S), new(rhsT, rhsU, 0));
        return t * Fix64.FromRaw(result.XRaw) + u * Fix64.FromRaw(result.YRaw);
    }

    private static PhysicsVector3 SolveAngularPlaneLegacy(ContactBody a, ContactBody b, PhysicsVector3 t, PhysicsVector3 u, long rhsT, long rhsU)
    {
        long tt = Dot(t, AngularMass(a, b, t)), tu = Dot(t, AngularMass(a, b, u));
        long ut = Dot(u, AngularMass(a, b, t)), uu = Dot(u, AngularMass(a, b, u));
        // Embed the two-dimensional block in a harmless independent unit row;
        // the same fixed Gaussian contract handles both joint block sizes.
        var result = Solve(new(tt, tu, 0, ut, uu, 0, 0, 0, S), new(rhsT, rhsU, 0));
        return t * Fix64.FromRaw(result.XRaw) + u * Fix64.FromRaw(result.YRaw);
    }

    private static PhysicsVector3 Solve(PhysicsMatrix3 matrix, PhysicsVector3 right)
    {
        if (RigidSolverPreparationPolicy.Legacy) return SolveLegacy(matrix, right);
        Span<Fix64> m = stackalloc Fix64[]
        {
            Fix64.FromRaw(matrix.M11Raw), Fix64.FromRaw(matrix.M12Raw), Fix64.FromRaw(matrix.M13Raw), Fix64.FromRaw(right.XRaw),
            Fix64.FromRaw(matrix.M21Raw), Fix64.FromRaw(matrix.M22Raw), Fix64.FromRaw(matrix.M23Raw), Fix64.FromRaw(right.YRaw),
            Fix64.FromRaw(matrix.M31Raw), Fix64.FromRaw(matrix.M32Raw), Fix64.FromRaw(matrix.M33Raw), Fix64.FromRaw(right.ZRaw)
        };
        for (int column = 0; column < 3; column++)
        {
            int pivot = column;
            for (int row = column + 1; row < 3; row++) if (Abs(m[row * 4 + column].Raw) > Abs(m[pivot * 4 + column].Raw)) pivot = row;
            if (m[pivot * 4 + column].Raw == 0) throw new RigidBodyException("JOINT_EFFECTIVE_MASS");
            if (pivot != column) for (int j = column; j < 4; j++) (m[column * 4 + j], m[pivot * 4 + j]) = (m[pivot * 4 + j], m[column * 4 + j]);
            var divisor = m[column * 4 + column];
            // The validated nonzero pivot divided by itself is exactly One.
            m[column * 4 + column] = Fix64.One;
            for (int j = column + 1; j < 4; j++) m[column * 4 + j] /= divisor;
            for (int row = 0; row < 3; row++) if (row != column)
            {
                var factor = m[row * 4 + column];
                if (factor.Raw == 0) continue;
                // The normalized pivot is One: factor - factor is exactly Zero.
                m[row * 4 + column] = Fix64.Zero;
                for (int j = column + 1; j < 4; j++) m[row * 4 + j] -= factor * m[column * 4 + j];
            }
        }
        return new(m[3].Raw, m[7].Raw, m[11].Raw);
    }

    private static PhysicsVector3 SolveLegacy(PhysicsMatrix3 matrix, PhysicsVector3 right)
    {
        Fix64[,] m = { { Fix64.FromRaw(matrix.M11Raw), Fix64.FromRaw(matrix.M12Raw), Fix64.FromRaw(matrix.M13Raw), Fix64.FromRaw(right.XRaw) },
            { Fix64.FromRaw(matrix.M21Raw), Fix64.FromRaw(matrix.M22Raw), Fix64.FromRaw(matrix.M23Raw), Fix64.FromRaw(right.YRaw) },
            { Fix64.FromRaw(matrix.M31Raw), Fix64.FromRaw(matrix.M32Raw), Fix64.FromRaw(matrix.M33Raw), Fix64.FromRaw(right.ZRaw) } };
        for (int column = 0; column < 3; column++)
        {
            int pivot = column;
            for (int row = column + 1; row < 3; row++) if (Abs(m[row, column].Raw) > Abs(m[pivot, column].Raw)) pivot = row;
            if (m[pivot, column].Raw == 0) throw new RigidBodyException("JOINT_EFFECTIVE_MASS");
            if (pivot != column) for (int j = column; j < 4; j++) (m[column, j], m[pivot, j]) = (m[pivot, j], m[column, j]);
            var divisor = m[column, column]; for (int j = column; j < 4; j++) m[column, j] /= divisor;
            for (int row = 0; row < 3; row++) if (row != column)
            {
                var factor = m[row, column];
                for (int j = column; j < 4; j++) m[row, j] -= factor * m[column, j];
            }
        }
        return new(m[0, 3].Raw, m[1, 3].Raw, m[2, 3].Raw);
    }

    private static void ApplyPoint(ref ContactBody a, ref ContactBody b, PhysicsVector3 ra, PhysicsVector3 rb, PhysicsVector3 impulse, bool deferAngularSpeed = false)
    {
        if (!a.IsStatic) a = a with { State = a.State with { Velocity = a.State.Velocity - impulse / Fix64.FromRaw(a.State.Definition.MassRaw),
            AngularMomentum = a.State.AngularMomentum - PhysicsVector3.Cross(ra, impulse) } };
        if (!b.IsStatic) b = b with { State = b.State with { Velocity = b.State.Velocity + impulse / Fix64.FromRaw(b.State.Definition.MassRaw),
            AngularMomentum = b.State.AngularMomentum + PhysicsVector3.Cross(rb, impulse) } };
        RigidContactSolver.Validate(a,!deferAngularSpeed); RigidContactSolver.Validate(b,!deferAngularSpeed);
    }
    private static void ApplyAngular(ref ContactBody a, ref ContactBody b, PhysicsVector3 impulse, bool deferAngularSpeed = false)
    {
        if (!a.IsStatic) a = a with { State = a.State with { AngularMomentum = a.State.AngularMomentum - impulse } };
        if (!b.IsStatic) b = b with { State = b.State with { AngularMomentum = b.State.AngularMomentum + impulse } };
        RigidContactSolver.Validate(a,!deferAngularSpeed); RigidContactSolver.Validate(b,!deferAngularSpeed);
    }
    private static void PosePoint(ref ContactBody a, ref ContactBody b, PhysicsVector3 ra, PhysicsVector3 rb, PhysicsVector3 impulse)
    {
        if (!a.IsStatic) a = a with { State = a.State with { Position = a.State.Position - impulse * RigidContactSolver.InverseMass(a),
            Orientation = Rotate(a.State.Orientation, -RigidContactSolver.WorldInverseInertia(a, PhysicsVector3.Cross(ra, impulse))) } };
        if (!b.IsStatic) b = b with { State = b.State with { Position = b.State.Position + impulse * RigidContactSolver.InverseMass(b),
            Orientation = Rotate(b.State.Orientation, RigidContactSolver.WorldInverseInertia(b, PhysicsVector3.Cross(rb, impulse))) } };
    }
    private static void PoseAngular(ref ContactBody a, ref ContactBody b, PhysicsVector3 impulse)
    {
        if (!a.IsStatic) a = a with { State = a.State with { Orientation = Rotate(a.State.Orientation, -RigidContactSolver.WorldInverseInertia(a, impulse)) } };
        if (!b.IsStatic) b = b with { State = b.State with { Orientation = Rotate(b.State.Orientation, RigidContactSolver.WorldInverseInertia(b, impulse)) } };
    }
    private static PhysicsQuaternion Rotate(PhysicsQuaternion q, PhysicsVector3 angle)
    {
        angle = ClampLength(angle, S / 4);
        var delta = new PhysicsQuaternion(angle.XRaw, angle.YRaw, angle.ZRaw, 0) * q;
        q += delta * Fix64.FromRaw(S / 2);
        if (!q.TryNormalize(out q)) throw new RigidBodyException("JOINT_ORIENTATION");
        return q.Canonicalize();
    }
    private static PhysicsVector3 ClampLength(PhysicsVector3 v, long maximum) => v.LengthRaw() > maximum ? v * (Fix64.FromRaw(maximum) / v.Length()) : v;
    private static PhysicsVector3 UnitVector(PhysicsVector3 v)
    {
        long maximum = Math.Max(Abs(v.XRaw), Math.Max(Abs(v.YRaw), Abs(v.ZRaw)));
        if (maximum == 0) throw new RigidBodyException("JOINT_AXIS");
        var scaled = v / Fix64.FromRaw(maximum); return scaled / scaled.Length();
    }
    private static long Atan2(long yRaw, long xRaw)
    {
        if (xRaw == 0 && yRaw == 0) throw new RigidBodyException("JOINT_ANGLE");
        Int128 x = (Int128)xRaw << 32, y = (Int128)yRaw << 32; long angle = 0;
        if (x < 0) { angle = y >= 0 ? PiRaw : -PiRaw; x = -x; y = -y; }
        for (int i = 0; i < AtanTable.Length && y != 0; i++)
        {
            var previousX = x;
            if (y > 0) { x += y >> i; y -= previousX >> i; angle = checked(angle + AtanTable[i]); }
            else { x -= y >> i; y += previousX >> i; angle = checked(angle - AtanTable[i]); }
        }
        return Math.Clamp(angle, -PiRaw, PiRaw);
    }
    private static void Unit(PhysicsVector3 v)
    {
        try { if (Int128.Abs((Int128)Dot(v, v) - S) > 8) throw new RigidBodyException("JOINT_AXIS"); }
        catch (OverflowException) { throw new RigidBodyException("JOINT_AXIS"); }
    }
    private static void StepSize(long hRaw) { if (hRaw != S / 256) throw new RigidBodyException("JOINT_STEP"); }
    private static void CheckStateBounds(JointState state)
    {
        Bound(state.LinearImpulse, MaximumAccumulator); Bound(state.AlignmentImpulse, MaximumAccumulator);
        if (Abs(state.LimitImpulseRaw) > MaximumAccumulator || Abs(state.MotorImpulseRaw) > MaximumAccumulator) throw new RigidBodyException("JOINT_STATE_BOUNDS");
    }
    private static void Bound(PhysicsVector3 v, long maximum)
    { if (v.XRaw < -maximum || v.XRaw > maximum || v.YRaw < -maximum || v.YRaw > maximum || v.ZRaw < -maximum || v.ZRaw > maximum) throw new RigidBodyException("JOINT_BOUNDS"); }
    private static long Abs(long value) => value < 0 ? checked(-value) : value;
    private static long Dot(PhysicsVector3 a, PhysicsVector3 b) => PhysicsVector3.Dot(a, b).Raw;
}
