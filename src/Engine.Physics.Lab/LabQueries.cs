using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Lab;

internal readonly record struct LabQueryObservation(RigidQueryHit[] Ray,RigidQueryHit[] Overlap,RigidQueryHit[] Cast);
internal static class LabQueries
{
    private const long S=Fix64.Scale;
    internal static readonly PhysicsVector3 RayOrigin=new(-2*S,S,0);
    internal static readonly PhysicsVector3 RayEnd=new(3*S,S,0);
    internal static readonly PhysicsVector3 CastStart=new(3*S/2,S,0);
    internal static readonly PhysicsVector3 CastTranslation=new(S/8,0,0);
    internal static readonly PhysicsVector3 OverlapCenter=new(0,S,0);
    internal static ContactBody Probe(PhysicsVector3 position)=>RigidShapeMassProperties.CreateBody(400,S,RigidGeometry.Sphere(S/8),position);
    internal static LabQueryObservation Observe(RigidDynamicsWorld world)
    {
        var filter=new RigidQueryFilter(1,uint.MaxValue,1);
        return new(world.Raycast(RayOrigin,PhysicsVector3.UnitX,5*S,filter),world.Overlap(Probe(OverlapCenter),filter),world.ShapeCast(Probe(CastStart),CastTranslation,filter));
    }
}
