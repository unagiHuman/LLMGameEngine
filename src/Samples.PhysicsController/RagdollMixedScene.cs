using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

/// <summary>One numeric world: 15 mapped bones, three ordinary boxes, and a shared floor.</summary>
public static class RagdollMixedScene
{
    private const long S = Fix64.Scale;
    public static HumanoidRagdollRecipe Recipe { get; } = HumanoidRagdollRecipe.Create(100, 1000,
        new(new(0, 3*S/2, 0), PhysicsQuaternion.Identity), 1);
    public static readonly ComponentId SpeedComponent = ComponentId.Parse("79400000-0000-4000-8000-000000000001");
    public static readonly ComponentId CounterComponent = ComponentId.Parse("79400000-0000-4000-8000-000000000002");
    public static readonly FieldId SpeedField = FieldId.Parse("79500000-0000-4000-8000-000000000001");
    public static readonly FieldId CounterField = FieldId.Parse("79500000-0000-4000-8000-000000000002");
    public static EntityId Entity(uint id) => EntityId.Parse($"79200000-0000-4000-8000-{id:000000000000}");
    public static BodyImpulse BoxHit => new(1, new(0, 0, 2*S), default);
    public static BodyImpulse RagdollHit => new(100, new(S, 0, 0), default);
    public static bool IsBox(uint id) => id is >= 1 and <= 3;
    public static bool IsBone(uint id) => id is >= 100 and < 115;

    public static RagdollEcsSession Create() => Create(false);
    public static RagdollEcsSession Create(bool converged, bool coupled = false)
    {
        ContactBody Box(uint id, PhysicsVector3 position) => RigidShapeMassProperties.CreateBody(id, 2*S,
            RigidGeometry.Box(new(S/4, S/4, S/4)), position);
        var world = new RigidDynamicsWorld(Recipe.Bodies.Concat(new[] {
            Box(1, new(0, S/4, -3*S/4)), Box(2, new(3*S/2, S/4, S)), Box(3, new(-3*S/2, S/4, S)) }),
            [new(10000, PhysicsVector3.UnitY, 0)], new(new(0, -2*S, 0), FrictionRaw:S/2),
            Recipe.Joints, collision:Recipe.CollisionConfiguration).WithDiscreteJointPosition64();
        if (coupled) world = world.WithCoupledJointPosition64();
        else if (converged) world = world.WithConvergedJointPosition64();
        var bridge = RagdollPoseBridge.CreateSharedWorld(world, Recipe.BoneBindings, Recipe.InstanceId);
        EcsComponentSchema[] schemas = [
            new(SpeedComponent, "body-speed", 1, [new(SpeedField, "axis-speed-sum", EcsValueKind.Int64, EcsValue.FromInt64(0))]),
            new(CounterComponent, "body-observer", 1, [new(CounterField, "observed-tick", EcsValueKind.Int64, EcsValue.FromInt64(0))])];
        EcsSystemDefinition[] systems = [
            new("speed-observer", reads:[EcsPhysicsSession.PoseComponentId], writes:[SpeedComponent]),
            new("tick-observer", reads:[EcsPhysicsSession.PoseComponentId], writes:[CounterComponent])];
        var session = new RagdollEcsSession(bridge,
            world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id))
                .Append(new(Entity(10000), 10000)), schemas, systems:systems);
        foreach (var body in world.Bodies)
        {
            var handle = session.Get(Entity(body.State.Definition.Id)).Handle;
            session.QueueAdd(handle, new(SpeedComponent, [new(SpeedField, EcsValue.FromInt64(0))]));
            session.QueueAdd(handle, new(CounterComponent, [new(CounterField, EcsValue.FromInt64(0))]));
        }
        return session;
    }
    public static EcsSystemInvocation[] Systems() => [
        new("speed-observer", c => {
            foreach (var entity in c.Query(EcsPhysicsSession.PoseComponentId, SpeedComponent))
            {
                var pose = c.Get(entity, EcsPhysicsSession.PoseComponentId);
                long value = checked(Math.Abs(pose.Get(EcsPhysicsSession.VelocityXField).Raw)
                    + Math.Abs(pose.Get(EcsPhysicsSession.VelocityYField).Raw) + Math.Abs(pose.Get(EcsPhysicsSession.VelocityZField).Raw));
                c.Set(entity, new(SpeedComponent, [new(SpeedField, EcsValue.FromInt64(value))]));
            }
        }),
        new("tick-observer", c => {
            foreach (var entity in c.Query(EcsPhysicsSession.PoseComponentId, CounterComponent))
                c.Set(entity, new(CounterComponent, [new(CounterField, EcsValue.FromInt64(c.Tick))]));
        })];
}
