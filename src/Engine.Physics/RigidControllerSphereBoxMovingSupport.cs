using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // A fixed LOCAL raw direction rotates with the exact ideal unit q0+dq*t.
    // Its support on the ideal Box is constant. Rounded actual vertices are
    // enclosed separately. The proposed nearest direction is never the proof.
    private static bool CertifiedControllerSphereBoxMovingSupport(Motion a, Motion? b,
        Leaf la, Leaf lb, long duration, long initialDepth, bool requireSeparation, long directionTime)
    {
        if(b is null||duration<=0||duration>H||directionTime<0||directionTime>duration
            ||initialDepth<0||initialDepth>ContactBandRaw-DistanceGuardRaw)return false;
        Motion box,sphere;Leaf boxLeaf,sphereLeaf;
        if(la.Kind==RigidGeometryKind.Box&&lb.Kind==RigidGeometryKind.Sphere)
        {box=a;boxLeaf=la;sphere=b;sphereLeaf=lb;}
        else if(lb.Kind==RigidGeometryKind.Box&&la.Kind==RigidGeometryKind.Sphere)
        {box=b;boxLeaf=lb;sphere=a;sphereLeaf=la;}
        else return false;
        if(!ControllerBandCenteredPrimitive(box,boxLeaf,RigidGeometryKind.Box)
            ||!ControllerBandCenteredPrimitive(sphere,sphereLeaf,RigidGeometryKind.Sphere))return false;
        try
        {
            var proposedBox=box.At(directionTime).State;var proposedSphere=sphere.At(directionTime).State;
            var local=proposedBox.Orientation.ToMatrix3().Transpose().Transform(proposedSphere.Position-proposedBox.Position);
            var d=boxLeaf.Dimensions;
            var clamped=new PhysicsVector3(Math.Clamp(local.XRaw,-d.XRaw,d.XRaw),
                Math.Clamp(local.YRaw,-d.YRaw,d.YRaw),Math.Clamp(local.ZRaw,-d.ZRaw,d.ZRaw));
            if(local==clamped)return false;
            var n=Unit(local-clamped);
            long normCeiling=RigidShapeGeometry.LengthCeiling(n);
            if(Int128.Abs((Int128)normCeiling-S)>8)return false;
            BigInteger normFloor=normCeiling-1;
            var q=box.Body.State.Orientation;
            if(Int128.Abs((Int128)Norm(q)-S)>8)return false;
            var dq=new PhysicsQuaternion(box.Omega.XRaw,box.Omega.YRaw,box.Omega.ZRaw,0)*q;
            BigInteger preError=YawCeil(BigInteger.Abs(dq.XRaw)+BigInteger.Abs(dq.YRaw)
                +BigInteger.Abs(dq.ZRaw)+BigInteger.Abs(dq.WRaw),2*(BigInteger)S)+2;
            if(preError>S/8)return false;
            BigInteger qError=8*preError+16;
            BigInteger matrixError=YawCeil(8*(BigInteger)S*qError+4*qError*qError,S)+1;
            BigInteger extents=(BigInteger)d.XRaw+d.YRaw+d.ZRaw;
            BigInteger vertexError=YawCeil(matrixError*extents,S)+1;
            BigInteger sphereError=YawCeil(8*(BigInteger)sphereLeaf.Dimensions.XRaw,S)+1;
            // ||Rideal*n||1 < 2||n||2 for every unit quaternion. The bound
            // projects all componentwise actual-vertex/COM/Sphere errors.
            BigInteger projectionError=YawCeil(2*(BigInteger)normCeiling*(vertexError+2+sphereError),S)+16;
            BigInteger boxProjection=YawCeil(BigInteger.Abs(n.XRaw)*d.XRaw
                +BigInteger.Abs(n.YRaw)*d.YRaw+BigInteger.Abs(n.ZRaw)*d.ZRaw,S);
            BigInteger radiusProjection=YawCeil((BigInteger)sphereLeaf.Dimensions.XRaw*normCeiling,S);
            BigInteger bandProjection=((ContactBandRaw-DistanceGuardRaw)*normFloor)/S;
            BigInteger threshold=boxProjection+radiusProjection+projectionError+(requireSeparation?1:-bandProjection);
            BigInteger l=2*(BigInteger)S;
            BigInteger[] x=[l*q.XRaw,(BigInteger)dq.XRaw*duration];
            BigInteger[] y=[l*q.YRaw,(BigInteger)dq.YRaw*duration];
            BigInteger[] z=[l*q.ZRaw,(BigInteger)dq.ZRaw*duration];
            BigInteger[] w=[l*q.WRaw,(BigInteger)dq.WRaw*duration];
            var xx=YawMultiply(x,x);var yy=YawMultiply(y,y);var zz=YawMultiply(z,z);var ww=YawMultiply(w,w);
            var denominator=YawAdd(YawAdd(xx,yy),YawAdd(zz,ww));
            var normProof=(BigInteger[])denominator.Clone();var minimumNorm=l*(S/2);
            normProof[0]-=minimumNorm*minimumNorm;
            if(!YawBernsteinNonnegative(normProof))return false;
            var xy=YawMultiply(x,y);var xz=YawMultiply(x,z);var xw=YawMultiply(x,w);
            var yz=YawMultiply(y,z);var yw=YawMultiply(y,w);var zw=YawMultiply(z,w);
            BigInteger[][] columns=[YawAdd(denominator,YawScale(YawAdd(yy,zz),-2)),
                YawScale(YawAdd(xy,zw),2),YawScale(YawAdd(xz,YawScale(yw,-1)),2),
                YawScale(YawAdd(xy,YawScale(zw,-1)),2),YawAdd(denominator,YawScale(YawAdd(xx,zz),-2)),
                YawScale(YawAdd(yz,xw),2),YawScale(YawAdd(xz,yw),2),
                YawScale(YawAdd(yz,YawScale(xw,-1)),2),YawAdd(denominator,YawScale(YawAdd(xx,yy),-2))];
            var delta=sphere.Body.State.Position-box.Body.State.Position;
            var velocity=sphere.Body.State.Velocity-box.Body.State.Velocity;
            BigInteger[][] relative=[[(BigInteger)S*delta.XRaw,(BigInteger)velocity.XRaw*duration],
                [(BigInteger)S*delta.YRaw,(BigInteger)velocity.YRaw*duration],
                [(BigInteger)S*delta.ZRaw,(BigInteger)velocity.ZRaw*duration]];
            BigInteger[] projection=[0];
            for(int axis=0;axis<3;axis++)
            {
                var localProjection=YawAdd(YawAdd(YawMultiply(columns[axis*3],relative[0]),
                    YawMultiply(columns[axis*3+1],relative[1])),YawMultiply(columns[axis*3+2],relative[2]));
                projection=YawAdd(projection,YawScale(localProjection,Component(n,axis)));
            }
            // Moving unit-rotation normal projection is projection/(S*S*D).
            // Ideal Box support is the constant boxProjection above.
            var gapProof=YawAdd(projection,YawScale(denominator,-threshold*S*S));
            return CertifiedControllerPolynomialNonnegative(gapProof);
        }
        catch(RigidBodyException){return false;}
        catch(ArithmeticException){return false;}
        catch(ArgumentException){return false;}
    }
}
