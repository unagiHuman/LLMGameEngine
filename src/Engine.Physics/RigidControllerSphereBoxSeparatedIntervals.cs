namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // Each interval uses a fixed support plane and ORIGINAL q0 + rounded dq*t.
    // All accepted leaves cover the original duration without gaps. A failed
    // or exhausted proof never skips a separated pair's possible impact.
    private static bool CertifiedControllerSphereBoxIntervals(Motion a, Motion b,
        Leaf la, Leaf lb, long duration, long depth, bool requireSeparation)
    {
        if(duration<=0 || duration>H || ControllerSphereBoxSupportNormal(a,b,la,lb,0)==default) return false;
        var pending=new Stack<(long Start,long End)>();pending.Push((0,duration));
        for(int attempt=0;attempt<MaximumBisectionIterations && pending.Count>0;attempt++)
        {
            var interval=pending.Pop();long span=interval.End-interval.Start;
            long middle=interval.Start+span/2;
            var normal=ControllerSphereBoxSupportNormal(a,b,la,lb,middle);
            if(CertifiedControllerSphereBoxFixedNormal(a,b,la,lb,span,depth,normal,
                requireSeparation:requireSeparation,startTime:interval.Start)) continue;
            if(span<=1) return false;
            pending.Push((middle,interval.End));pending.Push((interval.Start,middle));
        }
        return pending.Count==0;
    }
}
