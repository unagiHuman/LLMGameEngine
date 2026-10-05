using System.Globalization;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsMutableController;

/// <summary>A public C# upright controller scene with separately mutable support lifetimes.</summary>
public static class MutableControllerScene
{
    public const long S = Fix64.Scale;
    public const uint ActorId = 1, PlatformId = 100, StepId = 101, WallId = 102, TriggerId = 150, PlaneId = 200;
    public const ulong Seed = 0x6d757463746c3031;
    public static readonly EntityId ActorEntity = Entity(ActorId), PlatformEntity = Entity(PlatformId),
        StepEntity = Entity(StepId), WallEntity = Entity(WallId), TriggerEntity = Entity(TriggerId), PlaneEntity = Entity(PlaneId);
    public static EntityId Entity(uint id) => EntityId.Parse("7b000000-0000-4000-8000-" + id.ToString("x12", CultureInfo.InvariantCulture));
    public static MutableControllerSession CreateSession()
    {
        ContactBody Body(uint id, RigidGeometry geometry, PhysicsVector3 position)
            => RigidShapeMassProperties.CreateBody(id, S, geometry, position, isStatic: true);
        var world = new RigidDynamicsWorld([
            Body(ActorId, RigidGeometry.Capsule(S / 8, S / 4), new(0, 5 * S / 8 + S / 4096, 0)),
            Body(PlatformId, RigidGeometry.Box(new(S, S / 8, S / 2)), new(0, S / 8, 0)),
            Body(StepId, RigidGeometry.Box(new(S / 4, S / 8, S / 2)), new(5 * S / 4, 3 * S / 16, 0)),
            Body(WallId, RigidGeometry.Box(new(S / 8, S, S)), new(2 * S, S / 2, 0)),
            Body(TriggerId, RigidGeometry.Box(new(S / 4, S / 2, S / 2)), new(S / 2, 3 * S / 4, 0))],
            planes: [new(PlaneId, PhysicsVector3.UnitY, 0)],
            collision: new([new(TriggerId, 1, uint.MaxValue, true)]), kinematicBodies: [ActorId, PlatformId]);
        return new(world, new uint[] { ActorId, PlatformId, StepId, WallId, TriggerId, PlaneId }
            .Select(id => new PhysicsEntityBinding(Entity(id), id)), ActorEntity, new(ActorId),
            PhysicsMutableControllerGame.GameSchemas, Seed);
    }
    public static RigidStaticMesh Mesh(bool ramp = false)
    {
        long h = S / 2, rise = ramp ? S / 4 : 0;
        return RigidStaticMesh.Cook([
            new(1, new(-h, 0, -h), new(-h, 0, h), new(h, rise, -h)),
            new(2, new(h, rise, -h), new(-h, 0, h), new(h, rise, h))], RigidMeshSidedness.FrontOnly);
    }
}
