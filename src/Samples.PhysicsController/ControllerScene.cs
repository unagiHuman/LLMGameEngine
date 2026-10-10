using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Contracts;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

public enum PhysicsControllerProfile { Dynamic16 = 16, Yaw17 = 17, Joint18 = 18, Locomotion23 = 23, Integrated24 = 24, Route25 = 25, Coupled26 = 26, Material27 = 27, Joint28 = 28 }

/// <summary>Small authored examples using only public numeric factories. Game constructors also accept any compatible owned numeric scene.</summary>
public static class ControllerScene
{
    public const long S = Fix64.Scale;
    public const uint ActorId = 1, GroundId = 100;
    public static EntityId Entity(uint collider) => EntityId.Parse("7e000000-0000-4000-8000-"+collider.ToString("x12",System.Globalization.CultureInfo.InvariantCulture));
    public static PhysicsEntityBinding[] Bindings(RigidDynamicsWorld world) => world.Bodies.Select(b=>b.State.Definition.Id)
        .Concat(world.Planes.Select(p=>p.Id)).Concat(world.Meshes.Select(m=>m.Id)).Order().Select(id=>new PhysicsEntityBinding(Entity(id),id)).ToArray();
    public static DynamicCapsuleControllerWorld Dynamic(bool stabilized = false)
    {
        var world = PushWorld(false);
        return stabilized ? DynamicCapsuleControllerWorld.CreateStabilized(world, new(ActorId)) : new(world, new(ActorId));
    }
    public static JointCapsuleControllerWorld Joint(bool stabilized = false)
    {
        var world = PushWorld(true);
        return stabilized ? JointCapsuleControllerWorld.CreateStabilized(world, new(ActorId)) : new(world, new(ActorId));
    }
    private static RigidDynamicsWorld PushWorld(bool joint)
    {
        var actor = RigidShapeMassProperties.CreateBody(ActorId, S, RigidGeometry.Capsule(S / 8, S / 4), new(0, 3 * S / 8 + S / 4096, 0), isStatic: true);
        long x = S / 4 + S / 128;
        var a = RigidShapeMassProperties.CreateBody(2, S, RigidGeometry.Sphere(S / 8), new(x, actor.State.Position.YRaw, 0));
        var b = RigidShapeMassProperties.CreateBody(3, 2 * S, RigidGeometry.Sphere(S / 8), new(x + S / 4, actor.State.Position.YRaw, 0));
        return new(joint ? [actor, a, b] : [actor, a], [new(GroundId, PhysicsVector3.UnitY, 0)], new(default, 0, 0, true),
            joint ? [new(10, JointKind.BallSocket, 2, 3, new(S / 8, 0, 0), new(-S / 8, 0, 0), default, default, default, default)] : [],
            continuousBodies: joint ? [2, 3] : [2], kinematicBodies: [ActorId], contactManifoldCcd: true);
    }
    /// <summary>An authored finite floor; callers may instead supply their own World, UUIDs and settings.</summary>
    public static LocomotionControllerSession Locomotion()
    {
        var actor=RigidShapeMassProperties.CreateBody(ActorId,S,RigidGeometry.Capsule(S/8,S/4),new(0,S/8+3*S/8+S/4096,0),isStatic:true);
        var floor=RigidShapeMassProperties.CreateBody(GroundId,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default,isStatic:true);
        var world=new RigidDynamicsWorld([actor,floor],settings:new(default,0,0,true),kinematicBodies:[ActorId,GroundId]);
        return new(world,Bindings(world),Entity(ActorId),new(ActorId));
    }
    public static IntegratedControllerSession Integrated()
    {
        var actor=RigidShapeMassProperties.CreateBody(ActorId,S,RigidGeometry.Capsule(S/8,S/4),new(0,S/2+S/4096,0),isStatic:true);
        var floor=RigidShapeMassProperties.CreateKinematicBody(GroundId,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default);
        long x=S/4+S/128;
        var a=RigidShapeMassProperties.CreateBody(2,S,RigidGeometry.Sphere(S/8),new(x,actor.State.Position.YRaw,0));
        var b=RigidShapeMassProperties.CreateBody(3,2*S,RigidGeometry.Sphere(S/8),new(x+S/4,actor.State.Position.YRaw,0));
        var joint=new JointDefinition(10,JointKind.BallSocket,2,3,new(S/8,0,0),new(-S/8,0,0),default,default,default,default);
        var world=new RigidDynamicsWorld([actor,a,b,floor],settings:new(default,0,0,true),joints:[joint],continuousBodies:[2,3],kinematicBodies:[ActorId,GroundId],contactManifoldCcd:true);
        return new(world,Bindings(world),Entity(ActorId),new(ActorId));
    }
    public static RoutedControllerSession Routed() => new(Integrated());
    public static CoupledControllerSession Coupled() => Coupled(false);
    public static CoupledControllerSession Material() => Coupled(true);
    public static CoupledControllerSession JointTypes() => Coupled(true,true);
    private static CoupledControllerSession Coupled(bool materials,bool jointTypes=false)
    {
        var a=RigidShapeMassProperties.CreateKinematicBody(1,S,RigidGeometry.Capsule(S/8,S/4),new(S/4,S/2+S/4096,S/4));
        var b=RigidShapeMassProperties.CreateKinematicBody(4,S,RigidGeometry.Capsule(S/8,S/4),new(-S/2,S/2+S/4096,S/4));
        var c=RigidShapeMassProperties.CreateKinematicBody(5,S,RigidGeometry.Capsule(S/8,S/4),new(4*S+S/4,S/2+S/4096,0));
        var floor=RigidShapeMassProperties.CreateKinematicBody(100,S,RigidGeometry.Box(new(2*S,S/8,2*S)),default);
        var support=RigidShapeMassProperties.CreateBody(101,16*S,RigidGeometry.Box(new(S,S/8,S)),new(4*S,0,0));
        support=support with{State=support.State with{Velocity=new(S/4,0,0)}};
        var extraA=RigidShapeMassProperties.CreateBody(102,S,RigidGeometry.Sphere(S/8),new(-3*S,2*S,0));
        var extraB=RigidShapeMassProperties.CreateBody(103,S,RigidGeometry.Sphere(S/8),new(-5*S/2,2*S,0));
        var world=new RigidDynamicsWorld(jointTypes?[a,b,c,floor,support,extraA,extraB]:[a,b,c,floor,support],settings:new(default,0,0,true),continuousBodies:jointTypes?[101,102,103]:[101],kinematicBodies:[1,4,5,100],contactManifoldCcd:true,materials:materials?[]:null,jointTypes:jointTypes);
        return new(world,Bindings(world),[new(Entity(1),new(1)),new(Entity(4),new(4)),new(Entity(5),new(5))]);
    }
    public static YawBoxCarryWorld Yaw()
    {
        const long halfY = S / 8;
        var actor = RigidShapeMassProperties.CreateBody(ActorId, S, RigidGeometry.Capsule(S / 8, S / 4),
            new(S, halfY + 3 * S / 8 + S / 4096, 0), isStatic: true);
        var floor = RigidShapeMassProperties.CreateBody(GroundId, S, RigidGeometry.Box(new(2 * S, halfY, 2 * S)), default, isStatic: true);
        return new(new([actor, floor], settings: new(default, 0, 0, true)), new(ActorId, GroundId, new(S, 0, 0)));
    }
}
