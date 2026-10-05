using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsMutable;

/// <summary>Small game-authored scene built entirely through the public rigid/ECS APIs.</summary>
public static class MutableScene
{
    public const long S = Fix64.Scale;
    public const uint ActorId = 1, FloorId = 100, TriggerId = 200;
    public const ulong Seed = 0x6d757461626c6531;
    public static readonly EntityId ActorEntity = Entity(ActorId);
    public static readonly EntityId FloorEntity = Entity(FloorId);
    public static readonly EntityId TriggerEntity = Entity(TriggerId);

    public static EntityId Entity(uint id)
        => EntityId.Parse("76000000-0000-4000-8000-" + id.ToString("x12", System.Globalization.CultureInfo.InvariantCulture));

    public static MutableRigidSession CreateSession(bool jointTopology = true)
        => CreateSession(jointTopology ? PhysicsMutableProfile.Joints : PhysicsMutableProfile.LegacyBodies);

    public static MutableRigidSession CreateSession(PhysicsMutableProfile profile)
    {
        if (profile is not (PhysicsMutableProfile.LegacyBodies or PhysicsMutableProfile.Joints or PhysicsMutableProfile.Authoring))
            throw new Engine.Development.DevelopmentException("MUTABLE_GAME_PROFILE");
        var floor = RigidShapeMassProperties.CreateBody(FloorId, S,
            RigidGeometry.Box(new(4 * S, S / 8, 4 * S)), new(0, -S / 8, 0), isStatic: true);
        var trigger = RigidShapeMassProperties.CreateBody(TriggerId, S,
            RigidGeometry.Box(new(S / 2, S / 2, S / 2)), new(S, S / 2, 0), isStatic: true);
        var actor = CreateDynamicBody(ActorId, "Sphere", new(0, S, 0));
        var world = new RigidDynamicsWorld([actor, floor, trigger],
            settings: new(new(0, -8 * S, 0), 0, S / 2, true), continuousBodies: [ActorId],
            sleep: new(), collision: new([new(TriggerId, 1, uint.MaxValue, true)]));
        return new(world, [new(ActorEntity, ActorId), new(FloorEntity, FloorId), new(TriggerEntity, TriggerId)],
            PhysicsMutableGame.GameSchemas, Seed, jointTopology: profile != PhysicsMutableProfile.LegacyBodies,
            authoringTopology: profile == PhysicsMutableProfile.Authoring);
    }

    public static ContactBody CreateDynamicBody(uint colliderId, string shape, PhysicsVector3 position)
    {
        if (colliderId == 0 || colliderId is FloorId or TriggerId) throw new Engine.Development.DevelopmentException("MUTABLE_GAME_COLLIDER_ID");
        if (position.XRaw < -8 * S || position.XRaw > 8 * S || position.YRaw < -8 * S || position.YRaw > 8 * S
            || position.ZRaw < -8 * S || position.ZRaw > 8 * S) throw new Engine.Development.DevelopmentException("MUTABLE_GAME_POSITION");
        RigidGeometry geometry = shape switch
        {
            "Sphere" => RigidGeometry.Sphere(S / 8),
            "Box" => RigidGeometry.Box(new(S / 8, S / 8, S / 8)),
            "Capsule" => RigidGeometry.Capsule(S / 8, S / 8),
            _ => throw new Engine.Development.DevelopmentException("MUTABLE_GAME_SHAPE")
        };
        return RigidShapeMassProperties.CreateBody(colliderId, S, geometry, position);
    }

    public static bool IsPinned(EntityId id) => id == FloorEntity || id == TriggerEntity;
}
