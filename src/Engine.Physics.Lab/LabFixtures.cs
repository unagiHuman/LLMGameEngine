using Engine.Core.Numerics.Prototypes;
using Engine.Contracts;
using Engine.Physics.Session;

namespace Engine.Physics.Lab;

internal enum LabScenario : uint { Ragdoll = 1, RestingIslands = 2, CapsuleCcd = 3, CompoundCcd = 4, JointCcd = 5, Terrain = 6, MeshCcd = 7, QueryTriggers = 8, KinematicPlatforms = 9, CapsuleController = 10, EntitySession = 11, MutableBodies = 12, MutableController = 13, ControllerProduction = 14, ConvexHull = 15 }

internal static class LabFixtures
{
    internal const long S = Fix64.Scale;
    internal static readonly RigidConvexHull Convex = RigidConvexHull.Cook([
        new(S/2,0,0),new(0,S/2,0),new(0,0,S/2),new(-S/2,-S/2,-S/2)]);
    internal static readonly PhysicsQuaternion RootQ = new PhysicsQuaternion(0, 0, 1672539045, 3955926847).Canonicalize();
    internal static readonly PhysicsQuaternion ChildQ = new PhysicsQuaternion(0, 0, 514160015, 4264080622).Canonicalize();
    internal static readonly PhysicsQuaternion ArmQ = new PhysicsQuaternion(0, 0, 3037000500, 3037000500).Canonicalize();
    internal static readonly RigidGeometry Torso = RigidGeometry.Compound([
        new(7, RigidGeometry.Box(new(R("0.3"), S / 4, S / 5)), new(S / 20, S / 4, 0), ChildQ, S),
        new(uint.MaxValue, RigidGeometry.Box(new(R("0.3"), S / 4, S / 5)), new(-S / 20, -S / 4, 0), ChildQ, S)]);
    internal static readonly RigidGeometry Limb = RigidGeometry.Capsule(S / 8, R("0.325"));
    internal static readonly RigidGeometry CcdCapsule = RigidGeometry.Capsule(S / 4, S / 2);
    internal static readonly RigidGeometry CcdCompound = RigidGeometry.Compound([
        new(11, RigidGeometry.Sphere(S / 4), new(0, S / 2, 0), PhysicsQuaternion.Identity, S),
        new(19, RigidGeometry.Sphere(S / 4), new(0, -S / 2, 0), PhysicsQuaternion.Identity, S)]);
    internal static readonly RigidStaticMesh Terrain = CreateTerrain();
    internal static readonly RigidStaticMesh CcdWall = RigidStaticMesh.Cook([
        new(1,new(-S/8,0,-2*S),new(-S/8,4*S,2*S),new(-S/8,4*S,-2*S)),
        new(2,new(-S/8,0,-2*S),new(-S/8,0,2*S),new(-S/8,4*S,2*S))],RigidMeshSidedness.FrontOnly);
    private static RigidStaticMesh CreateTerrain()
    {
        var triangles = new List<RigidMeshTriangle>(); uint id = 1;
        void Quad(PhysicsVector3 a, PhysicsVector3 b, PhysicsVector3 c, PhysicsVector3 d)
        { triangles.Add(new(id++,a,b,c)); triangles.Add(new(id++,a,c,d)); }
        Quad(new(-4*S,0,-2*S),new(-4*S,0,2*S),new(-S/2,0,2*S),new(-S/2,0,-2*S));
        Quad(new(S/2,0,-2*S),new(S/2,0,2*S),new(4*S,S/2,2*S),new(4*S,S/2,-2*S));
        return RigidStaticMesh.Cook(triangles, RigidMeshSidedness.FrontOnly);
    }
    internal static string Name(LabScenario s) => s == LabScenario.ConvexHull ? "Convex Hull / cooked solid, contacts and full replay" : s switch
    { LabScenario.Ragdoll => "Ragdoll / 6 bodies, 5 joints", LabScenario.RestingIslands => "Resting islands / sleep and wake", LabScenario.CapsuleCcd => "Rotating capsule CCD", LabScenario.CompoundCcd => "Rotating compound CCD",LabScenario.JointCcd=>"Joint CCD / linked capsules", LabScenario.Terrain=>"Terrain / finite mesh, ramp and gap",LabScenario.MeshCcd=>"Mesh CCD / finite triangles and linked capsules",LabScenario.QueryTriggers=>"Queries / filters and sampled triggers",LabScenario.KinematicPlatforms=>"Kinematic / friction platform and moving joint anchor",LabScenario.CapsuleController=>"Capsule controller / sliding, steps and platform carry",LabScenario.EntitySession=>"Entity Session / typed input, trigger and full replay",LabScenario.MutableBodies=>"Mutable Body / topology, generation and full replay", LabScenario.MutableController=>"Mutable Controller / owned support and full replay", LabScenario.ControllerProduction=>"Controller Production / explicit D16, J18, Y17 and mode", _ => throw new InvalidDataException("LAB_SCENARIO") };
    internal static long R(string text) => Fix64.Parse(text).Raw;
    private static ContactBody Body(uint id, RigidGeometry geometry, PhysicsVector3 p, long mass = S,
        PhysicsVector3 velocity = default, PhysicsQuaternion? q = null, PhysicsVector3 momentum = default, bool isStatic = false)
        => RigidShapeMassProperties.CreateBody(id, mass, geometry, p, velocity, q, momentum, isStatic);
    internal static RigidDynamicsWorld Create(LabScenario scenario)
    {
        if (!Enum.IsDefined(scenario)) throw new InvalidDataException("LAB_SCENARIO");
        if (scenario == LabScenario.ConvexHull)
            return new([Body(1,RigidGeometry.ConvexHull(Convex),new(0,S,0),q:RootQ),
                Body(2,RigidGeometry.Sphere(S/4),new(3*S/2,S/4,0))],
                [new(100,PhysicsVector3.UnitY,0)],new(new(0,-2*S,0),0,S/2,true),
                sleep:new SleepSettings());
        if(scenario==LabScenario.EntitySession)
        {
            var original=Create(LabScenario.CapsuleController);
            return new(original.Bodies.Append(Body(150,RigidGeometry.Box(new(S/4,S/2,S/2)),new(S/2,3*S/4,0),isStatic:true)),
                original.Planes,original.Settings,meshes:[new(300,Terrain,new(4*S,0,0))],
                collision:new([new(150,1,uint.MaxValue,true)]),kinematicBodies:original.KinematicBodies);
        }
        if(scenario==LabScenario.CapsuleController)
            return new([Body(1,RigidGeometry.Capsule(S/8,S/4),new(0,5*S/8+S/4096,0),isStatic:true),
                Body(100,RigidGeometry.Box(new(S,S/8,S/2)),new(0,S/8,0),isStatic:true),
                Body(101,RigidGeometry.Box(new(S/4,S/8,S/2)),new(5*S/4,3*S/16,0),isStatic:true),
                Body(102,RigidGeometry.Box(new(S/8,S,S)),new(2*S,S/2,0),isStatic:true)],
                planes:[new(200,PhysicsVector3.UnitY,0)],kinematicBodies:[1,100]);
        if(scenario==LabScenario.KinematicPlatforms)
            return new([Body(1,RigidGeometry.Sphere(S/4),new(0,7*S/8,0)),Body(3,RigidGeometry.Sphere(S/4),new(2*S,S,0)),
                Body(100,RigidGeometry.Box(new(S,S/8,S/2)),new(0,S/2,0),isStatic:true),Body(101,RigidGeometry.Sphere(S/8),new(2*S,2*S,0),isStatic:true)],
                planes:[new(200,PhysicsVector3.UnitY,0)],settings:new(new(0,-8*S,0),0,S/2,true),
                joints:[new(1,JointKind.BallSocket,101,3,new(0,-S,0),default,default,default,default,default)],sleep:new(),kinematicBodies:[100,101]);
        if(scenario==LabScenario.QueryTriggers)
            return new([Body(1,CcdCapsule,new(-S/2,S,0),4*S,new(S,0,0)),
                Body(100,RigidGeometry.Box(new(S/4,S/2,S/2)),new(0,S,0),isStatic:true),
                Body(200,RigidGeometry.Sphere(S/4),new(2*S,S,0),isStatic:true)],sleep:new(),meshes:[new(300,Terrain,default)],
                collision:new([new(100,1,uint.MaxValue,true)]));
        if(scenario==LabScenario.MeshCcd)
            return new([Body(1,CcdCapsule,new(-3*S/2,3*S/2,0),2*S,new(4*S,0,0),ArmQ),Body(2,CcdCapsule,new(-3*S,3*S/2,0),2*S,new(4*S,0,0),ArmQ)],
                settings:new(default,S,S/4,true),joints:[new(1,JointKind.BallSocket,1,2,ArmQ.Conjugate().Rotate(new(-3*S/4,0,0)),ArmQ.Conjugate().Rotate(new(3*S/4,0,0)),default,default,default,default)],continuousBodies:[1],sleep:new(),meshes:[new(100,CcdWall,default)]);
        if(scenario==LabScenario.Terrain)
            return new([Body(1,RigidGeometry.Sphere(S/4),new(-2*S,S,0)),Body(2,RigidGeometry.Box(new(S/4,S/4,S/4)),new(-S,3*S/2,S)),
                Body(3,Limb,new(3*S/2,3*S/2,0)),Body(4,Torso,new(3*S,2*S,0),4*S)],
                settings:new(new(0,-8*S,0),0,S/2,true),sleep:new(),meshes:[new(100,Terrain,default)]);
        if(scenario==LabScenario.JointCcd)
            return new([Body(1,CcdCapsule,new(-3*S/2,3*S/2,0),2*S,new(4*S,0,0),ArmQ),Body(2,CcdCapsule,new(-3*S,3*S/2,0),2*S,new(4*S,0,0),ArmQ),
                Body(100,RigidGeometry.Box(new(S/8,2*S,S)),new(0,3*S/2,0),isStatic:true)],
                settings:new(default,S,S/4,true),joints:[new(1,JointKind.BallSocket,1,2,ArmQ.Conjugate().Rotate(new(-3*S/4,0,0)),ArmQ.Conjugate().Rotate(new(3*S/4,0,0)),default,default,default,default)],continuousBodies:[1],sleep:new());
        if (scenario == LabScenario.Ragdoll)
        {
            var origin = new PhysicsVector3(0, 2 * S, 0);
            PhysicsVector3 Pose(long x, long y) => origin + RootQ.Rotate(new(x, y, 0));
            var bodies = new[] { Body(1,Torso,origin,4*S,new(S/4,0,0),RootQ), Body(2,RigidGeometry.Sphere(S/5),Pose(0,R("0.8")),q:RootQ),
                Body(3,Limb,Pose(-R("0.75"),S/4),q:(RootQ*ArmQ).Canonicalize()), Body(4,Limb,Pose(R("0.75"),S/4),q:(RootQ*ArmQ).Canonicalize()),
                Body(5,Limb,Pose(-R("0.18"),-R("0.95")),q:RootQ), Body(6,Limb,Pose(R("0.18"),-R("0.95")),q:RootQ) };
            JointDefinition Ball(uint id, uint b, PhysicsVector3 a, PhysicsVector3 c) => new(id,JointKind.BallSocket,1,b,a,c,default,default,default,default);
            JointDefinition Hip(uint id, uint b, long x) => new(id,JointKind.Hinge,1,b,new(x,-S/2,0),new(0,R("0.45"),0),
                PhysicsVector3.UnitZ,PhysicsVector3.UnitZ,PhysicsVector3.UnitX,PhysicsVector3.UnitX,-S/2,S/2,LimitEnabled:true);
            JointDefinition[] joints = [Ball(1,2,new(0,R("0.55"),0),new(0,-S/4,0)),Ball(2,3,new(-R("0.3"),S/4,0),new(0,-R("0.45"),0)),
                Ball(3,4,new(R("0.3"),S/4,0),new(0,R("0.45"),0)),Hip(4,5,-R("0.18")),Hip(5,6,R("0.18"))];
            return new(bodies,[new(100,PhysicsVector3.UnitY,0)],new(new(0,-8*S,0),0,S/2,true),joints,sleep:new());
        }
        if (scenario == LabScenario.RestingIslands)
            return new([Body(1,RigidGeometry.Sphere(S/2),new(-S,S/2,0)),Body(2,RigidGeometry.Sphere(S/2),new(-S,3*S/2,0)),
                Body(3,Limb,new(S,S/8+R("0.325"),0)),Body(4,Torso,new(2*S,2*S,0),4*S)],
                [new(100,PhysicsVector3.UnitY,0)],new(new(0,-8*S,0),0,S/2,true),sleep:new());
        var geometry = scenario == LabScenario.CapsuleCcd ? CcdCapsule : CcdCompound;
        var moving = Body(1,geometry,new(-3*S,3*S/2,0),4*S,new(24*S,0,0),ArmQ);
        moving = moving with { State = moving.State with { AngularMomentum = RigidShapeMassProperties.BodyInertia(moving).Transform(new(0,0,S)) } };
        var wall = Body(10,RigidGeometry.Box(new(S/8,2*S,S)),new(0,2*S,0),isStatic:true);
        return new([moving,wall],[new(100,PhysicsVector3.UnitY,0)],new(default,S,S/4,true),continuousBodies:[1],sleep:new());
    }
    internal static void PrepareStep(RigidDynamicsWorld world)
    {
        if(!world.KinematicProfile)return;
        long t=(world.Tick+1)%256;long triangle=t<=128?t:256-t;
        world.SetKinematicTargets([new(100,new(triangle*S/128,S/2,0),PhysicsQuaternion.Identity),
            new(101,new(2*S,2*S+triangle*S/1024,0),PhysicsQuaternion.Identity)]);
    }
    internal static void PrepareControllerStep(CapsuleControllerWorld controller,bool jump)
    {
        var world=controller.World;var platform=world.Bodies.Single(b=>b.State.Definition.Id==100);
        var delta=world.Tick<32?new PhysicsVector3(S/128,0,0):default;
        controller.SetKinematicTargets([new(100,platform.State.Position+delta,PhysicsQuaternion.Identity)]);
        controller.SetInput(new(new(world.Tick<80?S/64:0,0,world.Tick>=64&&world.Tick<96?S/128:0),jump));
    }
    internal static EntityId Entity(uint id)
    {
        if(id==0||id>=1000)throw new InvalidDataException("LAB_ENTITY_ID");
        return EntityId.Parse("00000000-0000-0000-0000-"+(1000-id).ToString("x12",System.Globalization.CultureInfo.InvariantCulture));
    }
    internal static PhysicsSession CreateEntitySession()
    {
        var world=Create(LabScenario.EntitySession);var controller=new CapsuleControllerWorld(world,new(1));
        var ids=world.Bodies.Select(b=>b.State.Definition.Id).Concat(world.Planes.Select(p=>p.Id)).Concat(world.Meshes.Select(m=>m.Id));
        return new(controller,ids.Select(id=>new PhysicsEntityBinding(Entity(id),id)));
    }
    internal static CapsuleControllerInput EntityInput(long tick,bool jump=false)
        =>new(new(tick<80?S/64:0,0,tick>=64&&tick<96?S/128:0),jump);
    internal static void PrepareEntityStep(PhysicsSession session,bool jump)
    {
        if(session.PendingInput is null)session.SetInput(session.ControllerEntity,EntityInput(session.Tick,jump));
        else if(jump&&session.PendingInput is {} input)session.SetInput(input.EntityId,input.Input with { Jump=true });
        if(session.PendingKinematicTargets.Length==0)
        {
            var platform=session.GetPose(Entity(100));var delta=session.Tick<32?new PhysicsVector3(S/128,0,0):default;
            session.SetKinematicTargets([new(Entity(100),platform.Position+delta,platform.Orientation)]);
        }
    }
}
