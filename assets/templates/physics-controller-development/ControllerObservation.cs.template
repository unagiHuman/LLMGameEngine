using System.Globalization;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

/// <summary>Fixed presentation mirror, or an actual ECS lifetime when SceneEditing is enabled.</summary>
public sealed record ControllerMirror(EntityId Entity, int Index, uint Generation, uint ColliderId, string Kind);

public sealed class PhysicsControllerObservation
{
    private readonly byte[] physics;
    private readonly ControllerMirror[] mirrors;
    private readonly MutableJointBinding[] joints;
    private readonly PlatformRoutePlan[] routes;
    internal PhysicsControllerObservation(PhysicsControllerGame game, RigidDynamicsWorld world, uint groundId,
        PhysicsVector3 groundNormal, PhysicsVector3 displacement, PhysicsVector3 carry, CapsuleControllerInput? input,
        YawBoxCarryTarget? target, YawBoxCarryPlan? plan, PhysicsEntityBinding[]? bindings=null,EcsEntityState[]? entities=null,MutableJointBinding[]? jointBindings=null,CapsuleControllerState? locomotionState=null,LocomotionPlatformMotion[]? platformMotions=null,MutableControllerKinematicTarget[]? platformTargets=null,IntegratedPlatformMotion[]? integratedMotions=null,PlatformRoutePlan[]? platformRoutes=null,CoupledControllerActorState[]? coupledControllers=null,CoupledPlatformMotion[]? coupledMotions=null)
    {
        physics=world.Save(); ActorId=game.ActorId; GroundId=groundId; GroundNormal=groundNormal; Displacement=displacement; Carry=carry;
        LocomotionState=locomotionState; PlatformMotions=platformMotions?.ToArray()??[]; PlatformTargets=platformTargets?.ToArray()??[]; IntegratedPlatformMotions=integratedMotions?.ToArray()??[]; routes=platformRoutes?.Select(r=>r with { Legs=r.Legs.ToArray() }).ToArray()??[];
        CoupledControllers=coupledControllers?.ToArray()??[];CoupledPlatformMotions=coupledMotions?.ToArray()??[];
        PendingInput=input; PendingTarget=target; YawPlan=plan; Tick=game.Tick; ControllerProfile=game.ControllerProfile; Stabilized=game.Stabilized;
        ActiveControllerContract=game.ActiveControllerContract; ActiveExecutionContract=game.ActiveExecutionContract;
        var ids=world.Bodies.Select(b=>(b.State.Definition.Id,"Body")).Concat(world.Planes.Select(p=>(p.Id,"Plane"))).Concat(world.Meshes.Select(m=>(m.Id,"Mesh"))).OrderBy(x=>x.Id).ToArray();
        SceneEditing=game.SceneEditing;joints=jointBindings?.ToArray()??[];
        mirrors=ids.Select((x,i)=>{var owner=bindings is null?null:entities!.Single(e=>e.Id==bindings.Single(b=>b.ColliderId==x.Id).EntityId);return owner is null?new ControllerMirror(EntityId.Parse("7e000000-0000-4000-8000-"+x.Id.ToString("x12",CultureInfo.InvariantCulture)),i,1,x.Id,x.Item2):new ControllerMirror(owner.Id,owner.Handle.Index,owner.Handle.Generation,x.Id,x.Item2);}).ToArray();
    }
    public RigidDynamicsWorld Physics=>RigidDynamicsWorld.Load(physics.AsSpan());
    public ControllerMirror[] Entities=>mirrors.ToArray();
    public ControllerMirror Mirror(uint collider)=>mirrors.Single(x=>x.ColliderId==collider);
    public MutableJointBinding[] JointBindings=>joints.ToArray();
    public bool SceneEditing {get;}
    public CoupledControllerActorState[] CoupledControllers {get;}
    public CoupledPlatformMotion[] CoupledPlatformMotions {get;}
    public uint ActorId { get; }
    public uint GroundId { get; }
    public PhysicsVector3 GroundNormal { get; }
    public PhysicsVector3 Displacement { get; }
    public PhysicsVector3 Carry { get; }
    public CapsuleControllerInput? PendingInput { get; }
    public CapsuleControllerState? LocomotionState { get; }
    public LocomotionPlatformMotion[] PlatformMotions { get; }
    public IntegratedPlatformMotion[] IntegratedPlatformMotions { get; }
    public PlatformRoutePlan[] PlatformRoutes => routes.Select(r=>r with { Legs=r.Legs.ToArray() }).ToArray();
    public MutableControllerKinematicTarget[] PlatformTargets { get; }
    public YawBoxCarryTarget? PendingTarget { get; }
    public YawBoxCarryPlan? YawPlan { get; }
    public JointDiagnostic[] JointDiagnostics=>Physics.JointDiagnostics;
    public long Tick { get; }
    public PhysicsControllerProfile ControllerProfile { get; }
    public bool Stabilized { get; }
    public string ActiveControllerContract { get; }
    public string ActiveExecutionContract { get; }
}
