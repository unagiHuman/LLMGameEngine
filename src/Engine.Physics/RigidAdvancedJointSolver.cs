using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidJointSolver
{
    internal static bool AdvancedKind(JointKind kind) => kind is JointKind.Fixed or JointKind.Distance or JointKind.Slider or JointKind.Spring or JointKind.SixDof;
    public static int MaximumConstraintRows(JointDefinition definition) => definition.Kind switch
    {
        JointKind.BallSocket => 3, JointKind.Hinge => 6, JointKind.Fixed => 6, JointKind.Distance => 1,
        JointKind.Spring => 0, JointKind.Slider or JointKind.SixDof => definition.Advanced?.Axes.Count(a => a.Motion != JointAxisMotion.Free) ?? 6,
        _ => throw new RigidBodyException("JOINT_KIND")
    };
    internal static bool HasActiveDrive(JointDefinition definition) => definition.MotorEnabled && definition.MaximumMotorTorqueRaw > 0
        || definition.Advanced is { } advanced && advanced.Axes.Any(a => a.DriveEnabled && a.MaximumForceRaw > 0);

    internal readonly record struct AdvancedRow(PhysicsVector3 LinearA, PhysicsVector3 AngularA,
        PhysicsVector3 LinearB, PhysicsVector3 AngularB, long CoordinateRaw, int Axis);

    private static void ValidateAdvanced(JointDefinition d, ContactBody a, ContactBody b, bool angularSpeed)
    {
        RigidContactSolver.Validate(a, angularSpeed); RigidContactSolver.Validate(b, angularSpeed);
        if (d.Id == 0 || d.BodyA != a.State.Definition.Id || d.BodyB != b.State.Definition.Id || d.BodyA == d.BodyB || a.IsStatic && b.IsStatic)
            throw new RigidBodyException("JOINT_BODY");
        Bound(d.LocalAnchorA, 16*S); Bound(d.LocalAnchorB, 16*S);
        if (d.Advanced is not { } settings) throw new RigidBodyException("JOINT_ADVANCED_REQUIRED");
        if (d.LocalAxisA != default || d.LocalAxisB != default || d.LocalReferenceA != default || d.LocalReferenceB != default
            || d.LowerAngleRaw != 0 || d.UpperAngleRaw != 0 || d.MotorSpeedRaw != 0 || d.MaximumMotorTorqueRaw != 0 || d.LimitEnabled || d.MotorEnabled)
            throw new RigidBodyException("JOINT_ADVANCED_LEGACY_FIELDS");
        ValidateFrame(settings.LocalFrameA); ValidateFrame(settings.LocalFrameB);
        var axes = settings.Axes;
        for (int i = 0; i < axes.Length; i++) ValidateAxis(axes[i], i >= 3);
        if (d.Kind is JointKind.Distance or JointKind.Spring)
        {
            if (settings.RestLengthRaw < S/1024 || settings.RestLengthRaw > 32*S || settings.LocalFrameA != PhysicsQuaternion.Identity
                || settings.LocalFrameB != PhysicsQuaternion.Identity || axes.Skip(1).Any(x => x != default))
                throw new RigidBodyException("JOINT_RADIAL_DEFINITION");
            if (d.Kind == JointKind.Distance && axes[0] != new JointAxisSettings(JointAxisMotion.Locked)
                || d.Kind == JointKind.Spring && (axes[0].Motion != JointAxisMotion.Free || !axes[0].DriveEnabled
                    || axes[0].LowerRaw != 0 || axes[0].UpperRaw != 0 || axes[0].TargetPositionRaw != 0 || axes[0].TargetVelocityRaw != 0))
                throw new RigidBodyException("JOINT_RADIAL_DEFINITION");
        }
        else
        {
            if (settings.RestLengthRaw != 0) throw new RigidBodyException("JOINT_REST_LENGTH_UNUSED");
            if (d.Kind == JointKind.Fixed && axes.Any(x => x != new JointAxisSettings(JointAxisMotion.Locked))
                || d.Kind == JointKind.Slider && axes.Skip(1).Any(x => x != new JointAxisSettings(JointAxisMotion.Locked)))
                throw new RigidBodyException("JOINT_FIXED_SLIDER_DEFINITION");
        }
    }
    private static void ValidateFrame(PhysicsQuaternion q)
    {
        try { if (q != q.Canonicalize() || Int128.Abs((Int128)q.SquaredNormRaw()-S) > PhysicsQuaternion.UnitSquaredNormToleranceRaw)
            throw new RigidBodyException("JOINT_LOCAL_FRAME"); }
        catch (OverflowException) { throw new RigidBodyException("JOINT_LOCAL_FRAME"); }
    }
    private static void ValidateAxis(JointAxisSettings x, bool angular)
    {
        long extent = angular ? PiRaw-S/1024 : 32*S;
        if (!Enum.IsDefined(x.Motion) || x.LowerRaw < -extent || x.UpperRaw > extent || x.LowerRaw > x.UpperRaw
            || x.TargetPositionRaw < -extent || x.TargetPositionRaw > extent || x.TargetVelocityRaw < -8*S || x.TargetVelocityRaw > 8*S
            || x.SpringRaw < 0 || x.SpringRaw > 128*S || x.DampingRaw < 0 || x.DampingRaw > 128*S
            || x.MaximumForceRaw < 0 || x.MaximumForceRaw > 128*S) throw new RigidBodyException("JOINT_AXIS_SETTINGS");
        if (x.Motion != JointAxisMotion.Limited && (x.LowerRaw != 0 || x.UpperRaw != 0)
            || !x.DriveEnabled && (x.TargetPositionRaw != 0 || x.TargetVelocityRaw != 0 || x.SpringRaw != 0 || x.DampingRaw != 0 || x.MaximumForceRaw != 0))
            throw new RigidBodyException("JOINT_AXIS_UNUSED");
        if(x.DriveEnabled && (x.SpringRaw!=0 || x.DampingRaw!=0))
        {
            var h=Fix64.FromRaw(S/256);var denominator=Fix64.FromRaw(x.DampingRaw)+h*Fix64.FromRaw(x.SpringRaw);
            if((h*denominator).Raw==0)throw new RigidBodyException("JOINT_SOFT_ROW_QUANTIZATION");
        }
    }

    private static AdvancedRow[] AdvancedRows(JointDefinition d, ContactBody a, ContactBody b)
    {
        var settings = d.Advanced!.Value;
        var ra = a.State.Orientation.Rotate(d.LocalAnchorA); var rb = b.State.Orientation.Rotate(d.LocalAnchorB);
        var delta = b.State.Position+rb-a.State.Position-ra;
        if (d.Kind is JointKind.Distance or JointKind.Spring)
        {
            long length = delta.LengthRaw();
            if (length < S/1024) throw new RigidBodyException("JOINT_RADIAL_AXIS_UNDEFINED");
            var n = delta/Fix64.FromRaw(length);
            return [new(-n,-PhysicsVector3.Cross(ra,n),n,PhysicsVector3.Cross(rb,n),checked(length-settings.RestLengthRaw),0)];
        }
        var fa = NormalizeFrame(a.State.Orientation*settings.LocalFrameA); var fb = NormalizeFrame(b.State.Orientation*settings.LocalFrameB);
        var coordinate = fa.Conjugate().Rotate(delta);
        var (angle, gradients) = RotationCoordinate(fa,fb);
        var rows = new AdvancedRow[6];
        for (int i=0;i<3;i++)
        {
            var n = fa.Rotate(AxisUnit(i));
            // The A frame rotates with body A; its derivative is part of the
            // Cartesian coordinate, including translation along a Slider axis.
            rows[i]=new(-n,-PhysicsVector3.Cross(ra,n)+PhysicsVector3.Cross(n,delta),n,PhysicsVector3.Cross(rb,n),Component(coordinate,i),i);
            var angular = fa.Rotate(gradients[i]);
            rows[i+3]=new(default,-angular,default,angular,Component(angle,i),i+3);
        }
        return rows;
    }
    private static PhysicsQuaternion NormalizeFrame(PhysicsQuaternion q)
    { if(!q.TryNormalize(out q)) throw new RigidBodyException("JOINT_LOCAL_FRAME"); return q.Canonicalize(); }
    private static (PhysicsVector3 Angle,PhysicsVector3[] Gradients) RotationCoordinate(PhysicsQuaternion a, PhysicsQuaternion b)
    {
        var q=NormalizeFrame(a.Conjugate()*b); var v=new PhysicsVector3(q.XRaw,q.YRaw,q.ZRaw); long sine=v.LengthRaw();
        long theta = sine==0?0:checked(2*Atan2(sine,q.WRaw));
        if(theta>=PiRaw-S/1024) throw new RigidBodyException("JOINT_ROTATION_CHART_PI");
        var phi=sine==0?default:v*(Fix64.FromRaw(theta)/Fix64.FromRaw(sine));
        Fix64 coefficient;
        var t=Fix64.FromRaw(theta); var t2=t*t;
        if(theta<S/16) coefficient=Fix64.FromRaw(DynamicsMath.Divide(S,12))+t2/Fix64.FromRaw(720*S)+(t2*t2)/Fix64.FromRaw(30240*S);
        else coefficient=(Fix64.One-t*Fix64.FromRaw(q.WRaw)/(Fix64.FromRaw(2*sine)))/t2;
        // J_left^-1 = I - 1/2[phi]x + A[phi]x^2. Rows are
        // coordinate gradients of log(Ra^-1 Rb), in the rotating A frame.
        var columns=new PhysicsVector3[3];
        for(int i=0;i<3;i++)
        {
            var unit=AxisUnit(i);var cross=PhysicsVector3.Cross(phi,unit);
            columns[i]=unit-cross*Fix64.FromRaw(S/2)+PhysicsVector3.Cross(phi,cross)*coefficient;
        }
        return (phi,[new(columns[0].XRaw,columns[1].XRaw,columns[2].XRaw),new(columns[0].YRaw,columns[1].YRaw,columns[2].YRaw),new(columns[0].ZRaw,columns[1].ZRaw,columns[2].ZRaw)]);
    }
    private static PhysicsVector3 AxisUnit(int axis) => axis switch {0=>PhysicsVector3.UnitX,1=>PhysicsVector3.UnitY,_=>PhysicsVector3.UnitZ};
    private static long Component(PhysicsVector3 v,int axis) => axis switch {0=>v.XRaw,1=>v.YRaw,_=>v.ZRaw};
    private static PhysicsVector3 SetComponent(PhysicsVector3 v,int axis,long value) => axis switch {0=>v with{XRaw=value},1=>v with{YRaw=value},_=>v with{ZRaw=value}};
    private static long Accumulator(JointAdvancedState s,int axis,bool drive) => Component(drive?(axis<3?s.DriveLinearImpulse:s.DriveAngularImpulse):(axis<3?s.HardLinearImpulse:s.HardAngularImpulse),axis%3);
    private static JointAdvancedState SetAccumulator(JointAdvancedState s,int axis,bool drive,long value)
    {
        if(drive)return axis<3?s with{DriveLinearImpulse=SetComponent(s.DriveLinearImpulse,axis,value)}:s with{DriveAngularImpulse=SetComponent(s.DriveAngularImpulse,axis-3,value)};
        return axis<3?s with{HardLinearImpulse=SetComponent(s.HardLinearImpulse,axis,value)}:s with{HardAngularImpulse=SetComponent(s.HardAngularImpulse,axis-3,value)};
    }
    internal static JointState AddAdvancedHardImpulse(JointState s,int axis,long lambda)
    { var next=s with{Advanced=SetAccumulator(s.Advanced,axis,false,checked(Accumulator(s.Advanced,axis,false)+lambda))};CheckAdvancedBounds(next);return next; }
    private static void CheckAdvancedBounds(JointState s)
    {
        Bound(s.Advanced.HardLinearImpulse,MaximumAccumulator);Bound(s.Advanced.HardAngularImpulse,MaximumAccumulator);
        Bound(s.Advanced.DriveLinearImpulse,MaximumAccumulator);Bound(s.Advanced.DriveAngularImpulse,MaximumAccumulator);
    }
    private static void CheckAdvancedHeader(JointDefinition d,JointState s)
    {
        if(s.JointId!=d.Id || s.LinearImpulse!=default || s.AlignmentImpulse!=default || s.LimitImpulseRaw!=0 || s.MotorImpulseRaw!=0)
            throw new RigidBodyException("JOINT_ADVANCED_STATE");
        CheckAdvancedBounds(s);
    }
    private static (int Side,long Error,long AllowedSpeed) AxisLimit(JointAxisSettings x,long coordinate,long speed,long time,long lambda=0)
    {
        if(x.Motion==JointAxisMotion.Free)return default;
        if(x.Motion==JointAxisMotion.Locked)return(2,coordinate,0);
        if(x.LowerRaw==x.UpperRaw)return(2,checked(coordinate-x.LowerRaw),0);
        long lower=checked(coordinate-x.LowerRaw),upper=checked(coordinate-x.UpperRaw);
        if(lower<0)return(1,lower,0);
        if(upper>0)return(-1,upper,0);
        // Preserve the previously applied side within an iteration so its
        // multiplier can decrease. Warm-start eligibility is checked separately.
        int side=lambda>0?1:lambda<0?-1:0;
        if(side==0)
        {
            long future=checked(coordinate+(Fix64.FromRaw(speed)*Fix64.FromRaw(time)).Raw);
            if(speed<0&&future<x.LowerRaw)side=1;
            else if(speed>0&&future>x.UpperRaw)side=-1;
        }
        if(side==0)return default;
        long distance=side==1?checked(x.LowerRaw-coordinate):checked(x.UpperRaw-coordinate);
        return(side,0,(Fix64.FromRaw(distance)/Fix64.FromRaw(time)).Raw);
    }
    private static long Speed(AdvancedRow r,ContactBody a,ContactBody b) => checked(Dot(r.LinearA,a.State.Velocity)+Dot(r.AngularA,RigidContactSolver.AngularVelocity(a))+Dot(r.LinearB,b.State.Velocity)+Dot(r.AngularB,RigidContactSolver.AngularVelocity(b)));
    private static long Mass(AdvancedRow r,ContactBody a,ContactBody b) => checked(
        (PhysicsVector3.Dot(r.LinearA,r.LinearA)*RigidContactSolver.InverseMass(a)).Raw+Dot(r.AngularA,RigidContactSolver.WorldInverseInertia(a,r.AngularA))
        +(PhysicsVector3.Dot(r.LinearB,r.LinearB)*RigidContactSolver.InverseMass(b)).Raw+Dot(r.AngularB,RigidContactSolver.WorldInverseInertia(b,r.AngularB)));
    private static void ApplyAdvanced(AdvancedRow r,ref ContactBody a,ref ContactBody b,long lambda,bool defer)
    {
        var amount=Fix64.FromRaw(lambda);
        if(!a.IsStatic)a=a with{State=a.State with{Velocity=a.State.Velocity+r.LinearA*amount*RigidContactSolver.InverseMass(a),AngularMomentum=a.State.AngularMomentum+r.AngularA*amount}};
        if(!b.IsStatic)b=b with{State=b.State with{Velocity=b.State.Velocity+r.LinearB*amount*RigidContactSolver.InverseMass(b),AngularMomentum=b.State.AngularMomentum+r.AngularB*amount}};
        RigidContactSolver.Validate(a,!defer);RigidContactSolver.Validate(b,!defer);
    }
    private static void ValidateAdvancedState(JointDefinition d,JointState s,ContactBody a,ContactBody b,long h)
    {
        Validate(d,a,b);StepSize(h);
        CheckAdvancedHeader(d,s);var axes=d.Advanced!.Value.Axes;var rows=AdvancedRows(d,a,b);
        for(int i=0;i<6;i++)
        {
            long hard=Accumulator(s.Advanced,i,false),drive=Accumulator(s.Advanced,i,true);var x=axes[i];
            long cap=(Fix64.FromRaw(h)*Fix64.FromRaw(x.MaximumForceRaw)).Raw;
            if(x.Motion==JointAxisMotion.Free && hard!=0 || !x.DriveEnabled && drive!=0 || Int128.Abs((Int128)drive)>(Int128)cap+64)
                throw new RigidBodyException("JOINT_AXIS_STATE");
            if(x.Motion==JointAxisMotion.Limited && x.LowerRaw!=x.UpperRaw && hard!=0)
            {
                long coordinate=rows.Single(r=>r.Axis==i).CoordinateRaw;
                if(hard>0 && Abs(checked(coordinate-x.LowerRaw))>S/512 || hard<0 && Abs(checked(coordinate-x.UpperRaw))>S/512)
                    throw new RigidBodyException("JOINT_AXIS_STATE_LIMIT");
            }
        }
    }
    private static JointDiagnostic EvaluateAdvanced(JointDefinition d,ContactBody a,ContactBody b)
    {
        Validate(d,a,b);var rows=AdvancedRows(d,a,b);var axes=d.Advanced!.Value.Axes;
        PhysicsVector3 linear=default,angular=default,linearError=default,angularError=default;long soft=0;
        foreach(var r in rows)
        {
            var x=axes[r.Axis];var limit=AxisLimit(x,r.CoordinateRaw,0,1);
            if(r.Axis<3){linear=SetComponent(linear,r.Axis,r.CoordinateRaw);linearError=SetComponent(linearError,r.Axis,limit.Error);}
            else{angular=SetComponent(angular,r.Axis-3,r.CoordinateRaw);angularError=SetComponent(angularError,r.Axis-3,limit.Error);}
            if(x.DriveEnabled)soft=Math.Max(soft,Abs(checked(r.CoordinateRaw-x.TargetPositionRaw)));
        }
        return new(d.Id,linearError.LengthRaw(),angularError.LengthRaw(),0){SoftErrorRaw=soft,LinearCoordinate=linear,AngularCoordinate=angular};
    }
    private static bool WarmAdvanced(JointDefinition d,ref ContactBody a,ref ContactBody b,ref JointState state,long h,bool discardOverspeed)
    {
        ValidateAdvanced(d,a,b,false);StepSize(h);CheckAdvancedHeader(d,state);
        var ca=a;var cb=b;var next=state;var axes=d.Advanced!.Value.Axes;
        foreach(var r in AdvancedRows(d,ca,cb))
        {
            var x=axes[r.Axis];long hard=Accumulator(next.Advanced,r.Axis,false);var limit=AxisLimit(x,r.CoordinateRaw,Speed(r,ca,cb),h,hard);
            if(limit.Side==0 || limit.Side==1 && (hard<0 || Abs(checked(r.CoordinateRaw-x.LowerRaw))>S/512)
                || limit.Side==-1 && (hard>0 || Abs(checked(r.CoordinateRaw-x.UpperRaw))>S/512))hard=0;
            long cap=(Fix64.FromRaw(h)*Fix64.FromRaw(x.MaximumForceRaw)).Raw;
            long drive=x.DriveEnabled?Math.Clamp(Accumulator(next.Advanced,r.Axis,true),-cap,cap):0;
            next=next with{Advanced=SetAccumulator(SetAccumulator(next.Advanced,r.Axis,false,hard),r.Axis,true,drive)};
            ApplyAdvanced(r,ref ca,ref cb,checked(hard+drive),true);
        }
        if (discardOverspeed && (RigidAngularLimit.Exceeds(ca) || RigidAngularLimit.Exceeds(cb))) return false;
        CheckAdvancedBounds(next);a=ca;b=cb;state=next;
        return true;
    }
    private static void SolveAdvancedVelocity(JointDefinition d,ref ContactBody a,ref ContactBody b,ref JointState state,long h,bool candidate,long remaining,bool drives)
    {
        ValidateAdvanced(d,a,b,!candidate);StepSize(h);CheckAdvancedHeader(d,state);
        var ca=a;var cb=b;var next=state;var axes=d.Advanced!.Value.Axes;var rows=AdvancedRows(d,ca,cb);
        // Drives precede hard rows, so limits get the final say in an iteration.
        if(drives)foreach(var r in rows)
        {
            var x=axes[r.Axis];if(!x.DriveEnabled)continue;long mass=Mass(r,ca,cb);if(mass<=0)throw new RigidBodyException("JOINT_EFFECTIVE_MASS");
            long old=Accumulator(next.Advanced,r.Axis,true),speed=Speed(r,ca,cb);
            var step=Fix64.FromRaw(h);var denominator=Fix64.FromRaw(x.DampingRaw)+step*Fix64.FromRaw(x.SpringRaw);
            long delta;
            if(denominator.Raw==0)delta=(Fix64.FromRaw(checked(x.TargetVelocityRaw-speed))/Fix64.FromRaw(mass)).Raw;
            else
            {
                // Multiply the implicit gamma equation by h*(c+h*k), avoiding
                // an overflowing reciprocal for a small representable softness.
                var softness=step*denominator;
                delta=((softness*Fix64.FromRaw(checked(x.TargetVelocityRaw-speed))-step*Fix64.FromRaw(x.SpringRaw)*Fix64.FromRaw(checked(r.CoordinateRaw-x.TargetPositionRaw))-Fix64.FromRaw(old))
                    /(Fix64.One+softness*Fix64.FromRaw(mass))).Raw;
            }
            long cap=(Fix64.FromRaw(h)*Fix64.FromRaw(x.MaximumForceRaw)).Raw;long value=Math.Clamp(checked(old+delta),-cap,cap);
            ApplyAdvanced(r,ref ca,ref cb,checked(value-old),true);next=next with{Advanced=SetAccumulator(next.Advanced,r.Axis,true,value)};
        }
        foreach(var r in rows)
        {
            long old=Accumulator(next.Advanced,r.Axis,false),speed=Speed(r,ca,cb);var limit=AxisLimit(axes[r.Axis],r.CoordinateRaw,speed,remaining,old);
            if(limit.Side==0){next=next with{Advanced=SetAccumulator(next.Advanced,r.Axis,false,0)};continue;}
            long mass=Mass(r,ca,cb);if(mass<=0)throw new RigidBodyException("JOINT_EFFECTIVE_MASS");
            long delta=(Fix64.FromRaw(checked(limit.AllowedSpeed-speed))/Fix64.FromRaw(mass)).Raw;long value=checked(old+delta);
            if(limit.Side==1)value=Math.Max(0,value);else if(limit.Side==-1)value=Math.Min(0,value);
            ApplyAdvanced(r,ref ca,ref cb,checked(value-old),true);next=next with{Advanced=SetAccumulator(next.Advanced,r.Axis,false,value)};
        }
        CheckAdvancedBounds(next);if(!candidate)FinishVelocity(ref ca, ref cb);a=ca;b=cb;state=next;
    }
    private static void SolveAdvancedPosition(JointDefinition d,ref ContactBody a,ref ContactBody b,AngularClampTracker? tracker)
    {
        Validate(d,a,b);var ca=a;var cb=b;var axes=d.Advanced!.Value.Axes;
        for(int i=0;i<(d.Kind is JointKind.Distance or JointKind.Spring?1:6);i++)
        {
            var r=AdvancedRows(d,ca,cb)[i];var limit=AxisLimit(axes[i],r.CoordinateRaw,0,1);if(limit.Error==0)continue;
            long mass=Mass(r,ca,cb);if(mass<=0)throw new RigidBodyException("JOINT_EFFECTIVE_MASS");
            var lambda=Fix64.FromRaw(Math.Clamp(-limit.Error,-S/4,S/4))/Fix64.FromRaw(mass);
            if(!ca.IsStatic)ca=ca with{State=ca.State with{Position=ca.State.Position+r.LinearA*lambda*RigidContactSolver.InverseMass(ca),Orientation=Rotate(ca.State.Orientation,RigidContactSolver.WorldInverseInertia(ca,r.AngularA*lambda))}};
            if(!cb.IsStatic)cb=cb with{State=cb.State with{Position=cb.State.Position+r.LinearB*lambda*RigidContactSolver.InverseMass(cb),Orientation=Rotate(cb.State.Orientation,RigidContactSolver.WorldInverseInertia(cb,r.AngularB*lambda))}};
        }
        ca = RigidAngularLimit.Finish(ca, tracker);
        cb = RigidAngularLimit.Finish(cb, tracker);
        RigidContactSolver.Validate(ca);RigidContactSolver.Validate(cb);a=ca;b=cb;
    }
    internal static (AdvancedRow Row,long Error)[] AdvancedProjectionRows(JointDefinition d,ContactBody a,ContactBody b,bool velocityMetric)
    {
        var axes=d.Advanced!.Value.Axes;var result=new List<(AdvancedRow,long)>();
        foreach(var r in AdvancedRows(d,a,b))
        {
            var x=axes[r.Axis];if(velocityMetric && x.Motion==JointAxisMotion.Limited && x.LowerRaw!=x.UpperRaw)continue;
            var limit=AxisLimit(x,r.CoordinateRaw,0,1);if(limit.Side!=0)result.Add((r,limit.Error));
        }
        return result.ToArray();
    }
    internal static void RefreshAdvancedLimits(JointDefinition d,ContactBody a,ContactBody b,ref JointState state)
    {
        var axes=d.Advanced!.Value.Axes;foreach(var r in AdvancedRows(d,a,b))
        {
            var x=axes[r.Axis];if(x.Motion!=JointAxisMotion.Limited || x.LowerRaw==x.UpperRaw)continue;long value=Accumulator(state.Advanced,r.Axis,false);
            if(value>0 && Abs(checked(r.CoordinateRaw-x.LowerRaw))>S/512 || value<0 && Abs(checked(r.CoordinateRaw-x.UpperRaw))>S/512)
                state=state with{Advanced=SetAccumulator(state.Advanced,r.Axis,false,0)};
        }
    }
    internal static long HardVelocityResidual(JointDefinition d,ContactBody a,ContactBody b)
    {
        if(AdvancedKind(d.Kind))
        {
            long residual=0;foreach(var r in AdvancedProjectionRows(d,a,b,true))residual=Math.Max(residual,Abs(Speed(r.Row,a,b)));return residual;
        }
        var ra=a.State.Orientation.Rotate(d.LocalAnchorA);var rb=b.State.Orientation.Rotate(d.LocalAnchorB);
        long value=(b.State.Velocity+PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(b),rb)-a.State.Velocity-PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(a),ra)).LengthRaw();
        if(d.Kind==JointKind.Hinge){var axis=a.State.Orientation.Rotate(d.LocalAxisA);var relative=RigidContactSolver.AngularVelocity(b)-RigidContactSolver.AngularVelocity(a);value=Math.Max(value,PhysicsVector3.Cross(relative,axis).LengthRaw());}
        return value;
    }
    private static void ValidateAdvancedVelocityCcd(JointDefinition d,ContactBody a,ContactBody b,long remaining)
    {
        var axes=d.Advanced!.Value.Axes;foreach(var r in AdvancedRows(d,a,b))
        {
            long speed=Speed(r,a,b);var limit=AxisLimit(axes[r.Axis],r.CoordinateRaw,speed,Math.Max(1,remaining));long error=checked(speed-limit.AllowedSpeed),epsilon=S/65536;
            if(limit.Side==2 && Abs(error)>epsilon || limit.Side==1 && error< -epsilon || limit.Side==-1 && error>epsilon)throw new RigidBodyException("JOINT_CCD_AXIS_VELOCITY");
        }
    }
}
