using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

internal sealed class Registry
{
    private readonly Dictionary<EntityId,EcsEntityHandle> entries=[];
    private int index;
    internal bool Current(GameplayEventEntity e)=>entries.TryGetValue(e.Id,out var h)&&h==e.Lifetime;
    internal SpawnReceipt[] Create(SpawnDirector d)=>d.Pending.Select(p=>{var handle=new EcsEntityHandle(index++,1);entries.Add(p.Entity,handle);return new SpawnReceipt(p.Ticket,new(p.Entity,handle));}).ToArray();
    internal void Remove(EntityId id)=>entries.Remove(id);
    internal void Clear()=>entries.Clear();
}
internal static class Fixture
{
    internal static Fix64 F(string value)=>Fix64.Parse(value);
    internal static PhysicsVector3 P(string x,string z="0")=>new(F(x).Raw,F("1").Raw,F(z).Raw);
    internal static SpawnWaveDefinition Wave(int count=3,string id="wave",bool clear=true)=>new(id,[new("sphere",count,F("0.1"),SpawnRegion.Box(P("2","-2"),P("5","2")))],waitForClear:clear);
    internal static MutableRigidSession Physics()
    {
        var asset=PrimitiveFactory.Sphere("anchor",F("0.5"));var body=PrimitivePhysics.CreateBody(asset,1,F("1"),P("0"),isStatic:true);
        return new(new RigidDynamicsWorld([body],settings:new(default)),[new(EntityId.Parse("00000000-0000-0000-0000-000000000001"),1)]);
    }
    internal static MutableRigidBodyCreation Create(SpawnRequest request,uint collider=2)=>new(new(request.Entity,"spawn-"+request.Ticket,[]),new(PrimitivePhysics.CreateBody(PrimitiveFactory.Sphere("spawn-shape",F("0.25")),collider,F("1"),request.Position)));
}
