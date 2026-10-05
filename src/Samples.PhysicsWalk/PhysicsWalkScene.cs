using System.Globalization;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsWalk;

/// <summary>A fixed playable scene authored through the public physics APIs.</summary>
public static class PhysicsWalkScene
{
    public const long S = Fix64.Scale;
    public const uint ActorId = 1, FloorId = 100, StepId = 101, WallId = 102, TriggerId = 150, PlaneId = 200;
    public static readonly EntityId ActorEntity = Entity(ActorId);
    public static readonly EntityId FloorEntity = Entity(FloorId);
    public static readonly EntityId StepEntity = Entity(StepId);
    public static readonly EntityId WallEntity = Entity(WallId);
    public static readonly EntityId TriggerEntity = Entity(TriggerId);
    public static readonly EntityId PlaneEntity = Entity(PlaneId);

    public static EntityId Entity(uint colliderId)
    {
        if (colliderId == 0 || colliderId >= 1000) throw new InvalidDataException("PHYSICS_WALK_ENTITY_ID");
        return EntityId.Parse("00000000-0000-0000-0000-" + (1000 - colliderId).ToString("x12", CultureInfo.InvariantCulture));
    }

    public static PhysicsSession CreateSession()
    {
        ContactBody Body(uint id, RigidGeometry geometry, PhysicsVector3 position)
            => RigidShapeMassProperties.CreateBody(id, S, geometry, position, isStatic: true);
        var world = new RigidDynamicsWorld([
            Body(ActorId, RigidGeometry.Capsule(S / 8, S / 4), new(0, 5 * S / 8 + S / 4096, 0)),
            Body(FloorId, RigidGeometry.Box(new(S, S / 8, S / 2)), new(0, S / 8, 0)),
            Body(StepId, RigidGeometry.Box(new(S / 4, S / 8, S / 2)), new(5 * S / 4, 3 * S / 16, 0)),
            Body(WallId, RigidGeometry.Box(new(S / 8, S, S)), new(2 * S, S / 2, 0)),
            Body(TriggerId, RigidGeometry.Box(new(S / 4, S / 2, S / 2)), new(S / 2, 3 * S / 4, 0))],
            planes: [new(PlaneId, PhysicsVector3.UnitY, 0)],
            collision: new([new(TriggerId, 1, uint.MaxValue, true)]), kinematicBodies: [ActorId, FloorId]);
        var controller = new CapsuleControllerWorld(world, new(ActorId));
        return new(controller, new uint[] { ActorId, FloorId, StepId, WallId, TriggerId, PlaneId }
            .Select(id => new PhysicsEntityBinding(Entity(id), id)));
    }

    /// <summary>Optional deterministic demonstration input; manual Step defaults to zero input.</summary>
    public static CapsuleControllerInput ScriptedInput(long tick, bool jump = false)
    {
        if (tick < 0 || tick > PhysicsWalkGame.MaximumTicks) throw new InvalidDataException("PHYSICS_WALK_TICK_LIMIT");
        return new(new(tick < 80 ? S / 64 : 0, 0, tick >= 64 && tick < 96 ? S / 128 : 0), jump);
    }
}
