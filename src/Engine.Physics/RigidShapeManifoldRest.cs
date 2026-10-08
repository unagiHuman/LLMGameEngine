using Engine.Core.Numerics.Prototypes;
using System.Numerics;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    private static long ControllerProjectedSpeed(Motion a,Motion? b,PhysicsVector3 normal)
    {
        var relative=(b is null||b.Body.IsStatic&&!b.Body.IsKinematic?default:b.Body.State.Velocity)
            -(a.Body.IsStatic&&!a.Body.IsKinematic?default:a.Body.State.Velocity);
        Int128 projection=ExactDot(relative,normal);
        // A lower bound on |normal| keeps inward projection outward-rounded.
        long divisor=Math.Max(1,RigidShapeGeometry.LengthCeiling(normal)-2);
        long inward=projection>=0?0:checked((long)((-projection+divisor-1)/divisor));
        return checked(inward+RotationSpeed(a,true)+(b is null?0:RotationSpeed(b,true)));
    }
    private static bool CertifiedFixedSupportRest(Motion a,Motion? b,Leaf la,Leaf lb,
        RigidPlane? plane,PhysicsVector3 normal,long duration)
    {
        // Sphere spin leaves its support unchanged. For every other leaf the
        // existing support-rate bound must be exactly zero. A fixed support
        // plane then moves only with relative COM translation; tangential speed
        // cannot consume the normal separation budget.
        if(RotationSpeed(a,true)+(b is null?0:RotationSpeed(b,true))!=0)return false;
        long gap=SupportGap(a,b,la,lb,plane,normal);
        var relative=(b is null||b.Body.IsStatic&&!b.Body.IsKinematic?default:b.Body.State.Velocity)
            -(a.Body.IsStatic&&!a.Body.IsKinematic?default:a.Body.State.Velocity);
        Int128 projection=ExactDot(relative,normal);
        long inward=projection>=0?0:checked((long)((-projection+S-1)/S));
        // Outward rounding and the unchanged guard cover support/dot and pose
        // quantization for the entire remaining path, including tiny negative
        // normal rates left by the contact solve. No processed pair is skipped.
        return checked(Math.Max(0,-gap)+DistanceGuardRaw+Travel(inward,duration))
            <=ContactBandRaw-DistanceGuardRaw;
    }
    private static ShapeSweepHit? InitialFaceImpact(Motion a,Motion? b,Leaf la,Leaf lb,RigidPlane? plane,bool startedOverlap,bool controller=false)
    {
        var hit=new ShapeSweepHit(a.Body.State.Definition.Id,b?.Body.State.Definition.Id??lb.Id,
            la.Id,b is null?0:lb.Id,0,0,0,default,default,startedOverlap,true);
        var contacts=controller?RigidShapeCollision.ControllerCcdContacts(a.Body,b?.Body,plane,hit)
            :RigidShapeCollision.PrimitiveCcdContacts(a.Body,b?.Body,plane,hit);
        var target=b?.Body??new ContactBody(new(new(lb.Id,RigidShape.Sphere,S,new(S/8,0,0)),default,default,PhysicsQuaternion.Identity,default),true);
        foreach(var contact in contacts)
        {
            var first=contact.BodyA==a.Body.State.Definition.Id?a.Body:target;
            var second=contact.BodyB==target.State.Definition.Id?target:a.Body;
            if(RigidContactSolver.NormalVelocity(first,second,contact).Raw >= -S/65536)continue;
            var normal=contact.BodyA==a.Body.State.Definition.Id?contact.Normal:-contact.Normal;
            if(SupportGap(a,b,la,lb,plane,normal)<-ContactBandRaw+DistanceGuardRaw)
                throw new RigidBodyException("CCD_MANIFOLD_INITIAL_DEPTH");
            return hit with {FeatureId=contact.FeatureId,Point=contact.Point,
                Normal=normal};
        }
        return null;
    }
    private static bool CertifiedFaceRest(Motion a,Motion? b,Leaf la,Leaf lb,RigidPlane? plane,long duration)
    {
        var hit=new ShapeSweepHit(a.Body.State.Definition.Id,b?.Body.State.Definition.Id??lb.Id,
            la.Id,b is null?0:lb.Id,0,0,0,default,default,false,true);
        var contacts=RigidShapeCollision.CertifiedCcdFaceContacts(a.Body,b?.Body,plane,hit);
        if(contacts.Length==0)return false;
        var target=b?.Body??new ContactBody(new(new(lb.Id,RigidShape.Sphere,S,new(S/8,0,0)),default,default,PhysicsQuaternion.Identity,default),true);
        foreach(var contact in contacts)
        {
            var first=contact.BodyA==a.Body.State.Definition.Id?a.Body:target;
            var second=contact.BodyB==target.State.Definition.Id?target:a.Body;
            if(RigidContactSolver.NormalVelocity(first,second,contact).Raw < -S/65536)return false;
        }
        // Keep this axis fixed throughout the remaining normalized Euler drift.
        // Tangential translation cannot change its support-plane separation.
        // Bound angular support on this fixed axis, including its change over
        // the entire remaining drift, before subtracting outward COM motion.
        var normal=contacts[0].BodyA==a.Body.State.Definition.Id?contacts[0].Normal:-contacts[0].Normal;
        long gap=SupportGap(a,b,la,lb,plane,normal);
        var relative=(b is null||b.Body.IsStatic&&!b.Body.IsKinematic?default:b.Body.State.Velocity)
            -(a.Body.IsStatic&&!a.Body.IsKinematic?default:a.Body.State.Velocity);
        var projection=ExactDot(relative,normal);
        long outward=checked((long)(projection/S));
        if(projection<0&&projection%S!=0)outward=checked(outward-1);
        bool integratedYaw=a.Body.KinematicYawRateRaw!=0 || b is not null && b.Body.KinematicYawRateRaw!=0
            || a.Body.CoupledControllerContext || b is not null && b.Body.CoupledControllerContext;
        long angular=checked(FaceNormalRotationSpeed(a,la,normal,duration,integratedYaw)
            +(b is null?0:FaceNormalRotationSpeed(b,lb,normal,duration,integratedYaw)));
        long rate=Math.Max(0,checked(angular-outward));
        // Reserve the unchanged distance guard for raw support/dot quantization.
        return checked(Math.Max(0,-gap)+DistanceGuardRaw+Travel(rate,duration))<=ContactBandRaw-DistanceGuardRaw;
    }
    private static long FaceNormalRotationSpeed(Motion motion,Leaf leaf,PhysicsVector3 normal,long duration,bool integratedYaw=false)
    {
        if(motion.Body.IsStatic&&!motion.Body.IsKinematic||motion.Omega==default)return 0;
        // Integrated24 only: a primitive sphere is rotation invariant. Pure-yaw
        // upright primitives also have exactly unchanged support on the Y axis,
        // including the actual rounded normalized Euler quaternion matrices.
        if(integratedYaw && leaf.LocalPosition==default && leaf.LocalOrientation==PhysicsQuaternion.Identity
            && (leaf.Kind==RigidGeometryKind.Sphere || normal.XRaw==0 && normal.ZRaw==0
                && Int128.Abs((Int128)normal.YRaw)==S && motion.Omega.XRaw==0 && motion.Omega.ZRaw==0
                && motion.Body.State.Orientation.XRaw==0 && motion.Body.State.Orientation.ZRaw==0))return 0;
        var placed=motion.Place(leaf,0);
        long Projection(PhysicsVector3 arm)
        {
            var omega=motion.Omega;
            var triple=(BigInteger)normal.XRaw*((BigInteger)omega.YRaw*arm.ZRaw-(BigInteger)omega.ZRaw*arm.YRaw)
                +(BigInteger)normal.YRaw*((BigInteger)omega.ZRaw*arm.XRaw-(BigInteger)omega.XRaw*arm.ZRaw)
                +(BigInteger)normal.ZRaw*((BigInteger)omega.XRaw*arm.YRaw-(BigInteger)omega.YRaw*arm.XRaw);
            var divisor=(BigInteger)S*S;
            return checked((long)((BigInteger.Abs(triple)+divisor-1)/divisor));
        }
        long rate=Projection(placed.Position-placed.RootPosition);
        long Axis(PhysicsVector3 axis,long extent)=>checked((long)(((BigInteger)Projection(
            placed.Orientation.Rotate(axis))*extent+S-1)/S));
        if(leaf.Kind==RigidGeometryKind.Box)
            rate=checked(rate+Axis(PhysicsVector3.UnitX,leaf.Dimensions.XRaw)
                +Axis(PhysicsVector3.UnitY,leaf.Dimensions.YRaw)+Axis(PhysicsVector3.UnitZ,leaf.Dimensions.ZRaw));
        else if(leaf.Kind==RigidGeometryKind.Capsule)rate=checked(rate+Axis(PhysicsVector3.UnitY,leaf.Dimensions.YRaw));
        else if(leaf.Kind==RigidGeometryKind.ConvexHull)
            // A different hull vertex may become the support during this drift.
            // Bound every vertex's instantaneous projected arm speed, rather
            // than only the currently clipped/reduced contact points. The
            // existing radius term below bounds its change over the full drift.
            rate=checked(rate+leaf.Hull!.VertexData.Max(v=>Projection(placed.Orientation.Rotate(v))));
        // Normalized Euler follows a fixed angular axis with angular speed at
        // most |omega|. The projected support derivative changes by at most
        // 2*radius*|omega|^2*t, including the change in that angular speed.
        // Outward-rounded products and the separate distance guard cover raw
        // arithmetic; a tangent translation never enters this support bound.
        long omega=RigidShapeGeometry.LengthCeiling(motion.Omega);
        var extra=(BigInteger)2*motion.Radius*omega*omega*duration;
        var denominator=(BigInteger)S*S*S;
        return checked(rate+(long)((extra+denominator-1)/denominator));
    }
    private static long SupportGap(Motion a,Motion? b,Leaf la,Leaf lb,RigidPlane? plane,PhysicsVector3 normal)
    {
        var supportA=Support(a.Place(la,0),normal).Point;
        if(plane is {} p)
        {
            var n=Unit(p.Normal);long offset=(Fix64.FromRaw(p.OffsetRaw)/p.Normal.Length()).Raw;
            return checked(PhysicsVector3.Dot(n,supportA).Raw-offset);
        }
        var supportB=Support(b!.Place(lb,0),-normal).Point;
        return PhysicsVector3.Dot(supportB-supportA,normal).Raw;
    }
}
