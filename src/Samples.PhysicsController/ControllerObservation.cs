using System.Globalization;
using Engine.Contracts;
using Engine.Physics;

namespace Samples.PhysicsController;

/// <summary>Stable presentation identifiers for this fixed numeric topology. Index/generation are display mirrors, not an ECS allocator or editable lifetime.</summary>
public sealed record ControllerMirror(EntityId Entity, int Index, uint Generation, uint ColliderId, string Kind);

public sealed class PhysicsControllerObservation
{
    private readonly byte[] physics;
    private readonly ControllerMirror[] mirrors;
    internal PhysicsControllerObservation(PhysicsControllerGame game, RigidDynamicsWorld world, uint groundId,
        PhysicsVector3 groundNormal, PhysicsVector3 displacement, PhysicsVector3 carry, CapsuleControllerInput? input,
        YawBoxCarryTarget? target, YawBoxCarryPlan? plan)
    {
        physics=world.Save(); ActorId=game.ActorId; GroundId=groundId; GroundNormal=groundNormal; Displacement=displacement; Carry=carry;
        PendingInput=input; PendingTarget=target; YawPlan=plan; Tick=game.Tick; ControllerProfile=game.ControllerProfile; Stabilized=game.Stabilized;
        ActiveControllerContract=game.ActiveControllerContract; ActiveExecutionContract=game.ActiveExecutionContract;
        var ids=world.Bodies.Select(b=>(b.State.Definition.Id,"Body")).Concat(world.Planes.Select(p=>(p.Id,"Plane"))).Concat(world.Meshes.Select(m=>(m.Id,"Mesh"))).OrderBy(x=>x.Id).ToArray();
        mirrors=ids.Select((x,i)=>new ControllerMirror(EntityId.Parse("7e000000-0000-4000-8000-"+x.Id.ToString("x12",CultureInfo.InvariantCulture)),i,1,x.Id,x.Item2)).ToArray();
    }
    public RigidDynamicsWorld Physics=>RigidDynamicsWorld.Load(physics.AsSpan());
    public ControllerMirror[] Entities=>mirrors.ToArray();
    public ControllerMirror Mirror(uint collider)=>mirrors.Single(x=>x.ColliderId==collider);
    public uint ActorId { get; }
    public uint GroundId { get; }
    public PhysicsVector3 GroundNormal { get; }
    public PhysicsVector3 Displacement { get; }
    public PhysicsVector3 Carry { get; }
    public CapsuleControllerInput? PendingInput { get; }
    public YawBoxCarryTarget? PendingTarget { get; }
    public YawBoxCarryPlan? YawPlan { get; }
    public JointDiagnostic[] JointDiagnostics=>Physics.JointDiagnostics;
    public long Tick { get; }
    public PhysicsControllerProfile ControllerProfile { get; }
    public bool Stabilized { get; }
    public string ActiveControllerContract { get; }
    public string ActiveExecutionContract { get; }
}
