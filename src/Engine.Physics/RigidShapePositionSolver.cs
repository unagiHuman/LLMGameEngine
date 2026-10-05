using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Position-only contact impulses: preserve v/L, correct COM and rotation.</summary>
internal static class RigidShapePositionSolver
{
    internal const string ContractId = "physics-shape-position-block2-angular-fullprojection-zero-target-planefirst-sub16-v2";
    private const long S = Fix64.Scale;
    // Two witnesses on a parallel capsule manifold share rigid-body rotation.
    // Solve their coupled normal metric before applying either pose change.
    internal static void CorrectPair(ref ContactBody a,ref ContactBody b,
        PhysicsVector3 a0,PhysicsVector3 b0,PhysicsVector3 n0,long d0,
        PhysicsVector3 a1,PhysicsVector3 b1,PhysicsVector3 n1,long d1,long activationRaw=RigidContactWorld.SlopRaw)
    {
        if(d0>RigidContactWorld.MaximumOverlapRaw||d1>RigidContactWorld.MaximumOverlapRaw)throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
        if(d0<=activationRaw||d1<=activationRaw)
        {if(d0>activationRaw)Correct(ref a,ref b,a0,b0,n0,d0,activationRaw);else if(d1>activationRaw)Correct(ref a,ref b,a1,b1,n1,d1,activationRaw);return;}
        var ia=RigidContactSolver.InverseMass(a);var ib=RigidContactSolver.InverseMass(b);
        var sa0=PhysicsVector3.Cross(a0-a.State.Position,n0);var sb0=PhysicsVector3.Cross(b0-b.State.Position,n0);
        var sa1=PhysicsVector3.Cross(a1-a.State.Position,n1);var sb1=PhysicsVector3.Cross(b1-b.State.Position,n1);
        var aa0=RigidContactSolver.WorldInverseInertia(a,sa0);var ab0=RigidContactSolver.WorldInverseInertia(b,sb0);
        var aa1=RigidContactSolver.WorldInverseInertia(a,sa1);var ab1=RigidContactSolver.WorldInverseInertia(b,sb1);
        long k00=((ia+ib)*PhysicsVector3.Dot(n0,n0)+PhysicsVector3.Dot(sa0,aa0)+PhysicsVector3.Dot(sb0,ab0)).Raw;
        long k11=((ia+ib)*PhysicsVector3.Dot(n1,n1)+PhysicsVector3.Dot(sa1,aa1)+PhysicsVector3.Dot(sb1,ab1)).Raw;
        long k01=((ia+ib)*PhysicsVector3.Dot(n0,n1)+PhysicsVector3.Dot(sa0,aa1)+PhysicsVector3.Dot(sb0,ab1)).Raw;
        Int128 det=checked((Int128)k00*k11-(Int128)k01*k01);
        if(k00<=0||k11<=0)throw new RigidBodyException("CONTACT_EFFECTIVE_MASS");
        if(det<=0){if(d0>=d1)Correct(ref a,ref b,a0,b0,n0,d0,activationRaw);else Correct(ref a,ref b,a1,b1,n1,d1,activationRaw);return;}
        long c0=Math.Min(S/4,d0),c1=Math.Min(S/4,d1);
        long l0=DynamicsMath.Divide(checked(((Int128)c0*k11-(Int128)c1*k01)*S),det);
        long l1=DynamicsMath.Divide(checked(((Int128)c1*k00-(Int128)c0*k01)*S),det);
        if(l0<0){l0=0;l1=(Fix64.FromRaw(c1)/Fix64.FromRaw(k11)).Raw;}
        if(l1<0){l1=0;l0=(Fix64.FromRaw(c0)/Fix64.FromRaw(k00)).Raw;}
        var f0=Fix64.FromRaw(l0);var f1=Fix64.FromRaw(l1);var linear=n0*f0+n1*f1;
        if(!a.IsStatic)a=a with {State=a.State with {Position=a.State.Position-linear*ia,Orientation=Rotate(a.State.Orientation,-aa0*f0-aa1*f1)}};
        if(!b.IsStatic)b=b with {State=b.State with {Position=b.State.Position+linear*ib,Orientation=Rotate(b.State.Orientation,ab0*f0+ab1*f1)}};
    }
    internal static void Correct(ref ContactBody a, ref ContactBody b, PhysicsVector3 pointA, PhysicsVector3 pointB, PhysicsVector3 normal, long depth,long activationRaw=RigidContactWorld.SlopRaw)
    {
        if (depth > RigidContactWorld.MaximumOverlapRaw) throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
        if (depth <= activationRaw) return;
        var ia=RigidContactSolver.InverseMass(a);var ib=RigidContactSolver.InverseMass(b);
        var sa=PhysicsVector3.Cross(pointA-a.State.Position,normal);var sb=PhysicsVector3.Cross(pointB-b.State.Position,normal);
        var aa=RigidContactSolver.WorldInverseInertia(a,sa);var ab=RigidContactSolver.WorldInverseInertia(b,sb);
        var k=(ia+ib)*PhysicsVector3.Dot(normal,normal)+PhysicsVector3.Dot(sa,aa)+PhysicsVector3.Dot(sb,ab);
        if(k.Raw<=0)throw new RigidBodyException("CONTACT_EFFECTIVE_MASS");
        // Slop is the activation threshold, not a second persistent target error
        // added to every row in an articulated chain. Active rows target zero.
        var correction=Fix64.FromRaw(Math.Min(S/4,depth));
        var lambda=correction/k;
        if(!a.IsStatic)a=a with {State=a.State with {Position=a.State.Position-normal*(lambda*ia),Orientation=Rotate(a.State.Orientation,-aa*lambda)}};
        if(!b.IsStatic)b=b with {State=b.State with {Position=b.State.Position+normal*(lambda*ib),Orientation=Rotate(b.State.Orientation,ab*lambda)}};
    }
    private static PhysicsQuaternion Rotate(PhysicsQuaternion q,PhysicsVector3 angle)
    {
        long length=angle.LengthRaw();if(length>S/4)angle=angle*(Fix64.FromRaw(S/4)/Fix64.FromRaw(length));
        q+=(new PhysicsQuaternion(angle.XRaw,angle.YRaw,angle.ZRaw,0)*q)*Fix64.FromRaw(S/2);
        if(!q.TryNormalize(out q))throw new RigidBodyException("DYNAMICS_ORIENTATION");return q.Canonicalize();
    }
}
