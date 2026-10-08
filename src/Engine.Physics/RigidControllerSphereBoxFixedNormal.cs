using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    private static PhysicsVector3 ControllerSphereBoxSupportNormal(Motion a, Motion? b, Leaf la, Leaf lb, long time)
    {
        if(b is null) return default;
        Motion box,sphere;Leaf boxLeaf,sphereLeaf;bool sphereIsA;
        if(la.Kind==RigidGeometryKind.Sphere&&lb.Kind==RigidGeometryKind.Box)
        {sphere=a;sphereLeaf=la;box=b;boxLeaf=lb;sphereIsA=true;}
        else if(lb.Kind==RigidGeometryKind.Sphere&&la.Kind==RigidGeometryKind.Box)
        {sphere=b;sphereLeaf=lb;box=a;boxLeaf=la;sphereIsA=false;}
        else return default;
        if(!ControllerBandCenteredPrimitive(box,boxLeaf,RigidGeometryKind.Box)
            ||!ControllerBandCenteredPrimitive(sphere,sphereLeaf,RigidGeometryKind.Sphere))return default;
        var boxPose=box.At(time).State;var spherePose=sphere.At(time).State;
        var matrix=boxPose.Orientation.ToMatrix3();
        var local=matrix.Transpose().Transform(spherePose.Position-boxPose.Position);
        var d=boxLeaf.Dimensions;
        var clamped=new PhysicsVector3(Math.Clamp(local.XRaw,-d.XRaw,d.XRaw),
            Math.Clamp(local.YRaw,-d.YRaw,d.YRaw),Math.Clamp(local.ZRaw,-d.ZRaw,d.ZRaw));
        var direction=boxPose.Position+matrix.Transform(clamped)-spherePose.Position;
        if(direction==default)return default;
        var n=Unit(direction);
        // This is only a proposed direction. All eight interval inequalities
        // remain mandatory; nearest-point accuracy is not used as a proof.
        return sphereIsA?n:-n;
    }

    // Fixed RAW world support direction, all eight Box vertices, and the
    // original rounded Hamilton derivative. Covers finite edge/corner contacts
    // for which none of the six moving Box faces provides a support separator.
    private static bool CertifiedControllerSphereBoxFixedNormal(Motion a, Motion? b,
        Leaf la, Leaf lb, long duration, long initialDepth, PhysicsVector3 initialNormal,
        bool requireSeparation, long startTime=0)
    {
        if (b is null || duration <= 0 || duration > H || startTime<0 || startTime>H-duration || initialDepth < 0
            || initialDepth > ContactBandRaw-DistanceGuardRaw || initialNormal == default) return false;
        Motion box, sphere; Leaf boxLeaf, sphereLeaf; PhysicsVector3 n;
        if (la.Kind == RigidGeometryKind.Sphere && lb.Kind == RigidGeometryKind.Box)
        { sphere=a; sphereLeaf=la; box=b; boxLeaf=lb; n=initialNormal; }
        else if (lb.Kind == RigidGeometryKind.Sphere && la.Kind == RigidGeometryKind.Box)
        { sphere=b; sphereLeaf=lb; box=a; boxLeaf=la; n=-initialNormal; }
        else return false;
        if (!ControllerBandCenteredPrimitive(box,boxLeaf,RigidGeometryKind.Box)
            || !ControllerBandCenteredPrimitive(sphere,sphereLeaf,RigidGeometryKind.Sphere)) return false;
        try
        {
            long normCeiling=RigidShapeGeometry.LengthCeiling(n);
            if (Int128.Abs((Int128)normCeiling-S)>8) return false;
            BigInteger normFloor=normCeiling-1;
            BigInteger normOne=BigInteger.Abs(n.XRaw)+BigInteger.Abs(n.YRaw)+BigInteger.Abs(n.ZRaw);
            var q=box.Body.State.Orientation;
            if (Int128.Abs((Int128)Norm(q)-S)>8) return false;
            var dq=new PhysicsQuaternion(box.Omega.XRaw,box.Omega.YRaw,box.Omega.ZRaw,0)*q;
            BigInteger preError=YawCeil(BigInteger.Abs(dq.XRaw)+BigInteger.Abs(dq.YRaw)
                +BigInteger.Abs(dq.ZRaw)+BigInteger.Abs(dq.WRaw),2*(BigInteger)S)+2;
            if (preError>S/8) return false;
            BigInteger qError=8*preError+16;
            BigInteger matrixError=YawCeil(8*(BigInteger)S*qError+4*qError*qError,S)+1;
            BigInteger extents=(BigInteger)boxLeaf.Dimensions.XRaw+boxLeaf.Dimensions.YRaw+boxLeaf.Dimensions.ZRaw;
            BigInteger vertexError=YawCeil(matrixError*extents,S)+1;
            BigInteger sphereError=YawCeil(8*(BigInteger)sphereLeaf.Dimensions.XRaw,S)+1;
            // Project componentwise vertex, relative COM and rounded Sphere
            // support errors with |n|1. n itself is kept exact and never rotated
            // or normalized during the proof. +16 is outward slack.
            BigInteger projectionError=YawCeil((vertexError+2+sphereError)*normOne,S)+16;
            BigInteger radiusProjection=YawCeil((BigInteger)sphereLeaf.Dimensions.XRaw*normCeiling,S);
            BigInteger bandProjection=((ContactBandRaw-DistanceGuardRaw)*normFloor)/S;
            BigInteger threshold=radiusProjection+projectionError+(requireSeparation?1:-bandProjection);

            BigInteger l=2*(BigInteger)S;
            BigInteger[] x=[l*q.XRaw+(BigInteger)dq.XRaw*startTime,(BigInteger)dq.XRaw*duration];
            BigInteger[] y=[l*q.YRaw+(BigInteger)dq.YRaw*startTime,(BigInteger)dq.YRaw*duration];
            BigInteger[] z=[l*q.ZRaw+(BigInteger)dq.ZRaw*startTime,(BigInteger)dq.ZRaw*duration];
            BigInteger[] w=[l*q.WRaw+(BigInteger)dq.WRaw*startTime,(BigInteger)dq.WRaw*duration];
            var xx=YawMultiply(x,x);var yy=YawMultiply(y,y);var zz=YawMultiply(z,z);var ww=YawMultiply(w,w);
            var denominator=YawAdd(YawAdd(xx,yy),YawAdd(zz,ww));
            var normProof=(BigInteger[])denominator.Clone();var minimumNorm=l*(S/2);
            normProof[0]-=minimumNorm*minimumNorm;
            if (!YawBernsteinNonnegative(normProof)) return false;
            var xy=YawMultiply(x,y);var xz=YawMultiply(x,z);var xw=YawMultiply(x,w);
            var yz=YawMultiply(y,z);var yw=YawMultiply(y,w);var zw=YawMultiply(z,w);
            BigInteger[][] columns=[
                YawAdd(denominator,YawScale(YawAdd(yy,zz),-2)),
                YawScale(YawAdd(xy,zw),2),YawScale(YawAdd(xz,YawScale(yw,-1)),2),
                YawScale(YawAdd(xy,YawScale(zw,-1)),2),
                YawAdd(denominator,YawScale(YawAdd(xx,zz),-2)),YawScale(YawAdd(yz,xw),2),
                YawScale(YawAdd(xz,yw),2),YawScale(YawAdd(yz,YawScale(xw,-1)),2),
                YawAdd(denominator,YawScale(YawAdd(xx,yy),-2))];
            var delta=box.Body.State.Position-sphere.Body.State.Position;
            var velocity=box.Body.State.Velocity-sphere.Body.State.Velocity;
            BigInteger[][] relative=[[(BigInteger)S*delta.XRaw+(BigInteger)velocity.XRaw*startTime,(BigInteger)velocity.XRaw*duration],
                [(BigInteger)S*delta.YRaw+(BigInteger)velocity.YRaw*startTime,(BigInteger)velocity.YRaw*duration],
                [(BigInteger)S*delta.ZRaw+(BigInteger)velocity.ZRaw*startTime,(BigInteger)velocity.ZRaw*duration]];
            // All coefficients are exact integers. Project the common COM and
            // three rotation columns onto the fixed raw normal once, then form
            // each corner with its signed extents. Keep the degree-three array
            // length even when its highest coefficient is zero.
            BigInteger[][]? projectedColumns=null;
            BigInteger[]? comProjection=null;
            BigInteger[]? thresholdProduct=null;
            for (int corner=0;corner<8;corner++)
            {
                BigInteger[] vertex=[(corner&1)==0?-boxLeaf.Dimensions.XRaw:boxLeaf.Dimensions.XRaw,
                    (corner&2)==0?-boxLeaf.Dimensions.YRaw:boxLeaf.Dimensions.YRaw,
                    (corner&4)==0?-boxLeaf.Dimensions.ZRaw:boxLeaf.Dimensions.ZRaw];
                if(projectedColumns is null)
                {
                    BigInteger[] nextCom=[0];
                    for(int row=0;row<3;row++)
                        nextCom=YawAdd(nextCom,YawScale(YawMultiply(relative[row],denominator),Component(n,row)));
                    var nextColumns=new BigInteger[3][];
                    for(int axis=0;axis<3;axis++)
                        nextColumns[axis]=YawAdd(YawAdd(YawScale(columns[axis*3],n.XRaw),
                            YawScale(columns[axis*3+1],n.YRaw)),YawScale(columns[axis*3+2],n.ZRaw));
                    comProjection=nextCom;
                    projectedColumns=nextColumns;
                }
                var rotated=YawAdd(YawAdd(YawScale(projectedColumns[0],vertex[0]),
                    YawScale(projectedColumns[1],vertex[1])),YawScale(projectedColumns[2],vertex[2]));
                var projection=YawAdd(comProjection!,YawScale(rotated,S));
                // gap projection = projection/(S*S*D) - radiusProjection.
                var bandProduct=thresholdProduct??=YawScale(denominator,-threshold*S*S);
                var gapProof=YawAdd(projection,bandProduct);
                if (!YawBernsteinNonnegative(gapProof)) return false;
            }
            return true;
        }
        catch (RigidBodyException) { return false; }
        catch (ArithmeticException) { return false; }
        catch (ArgumentException) { return false; }
    }
}
