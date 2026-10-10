using System.Globalization;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

public enum PhysicsLargeMutableProfile : uint { Large1000 = 1, Large4000 = 2 }
public enum PhysicsLargeMutableRecipe : uint { Burst = 1, NaturalSleep = 2 }
public readonly record struct LargeMutableBodyLifetime(EntityId Entity, EcsEntityHandle Handle,
    uint ColliderId, int Slot, ulong BirthOrdinal, RigidShape Shape);

/// <summary>Bounded reusable placement slots, independent from monotonically allocated UUIDs.</summary>
public static class LargeMutableScene
{
    public const ulong DefaultSeed = 0x6c617267655f6d31;
    public const uint FloorColliderId = 1_000_000;
    public const long S = Fix64.Scale;
    public const string ContractId = "large-mutable-raw-spherebox-mass1-radius-eighth-grid64-pitchhalf-sentinel-plane-zero-gravity-burst-or-naturalquiet64-v1";

    public static int BodyCapacity(PhysicsLargeMutableProfile profile) => profile switch
    {
        PhysicsLargeMutableProfile.Large1000 => 1024,
        PhysicsLargeMutableProfile.Large4000 => 4000,
        _ => throw new DevelopmentException("LARGE_MUTABLE_GAME_PROFILE")
    };
    public static int DefaultCount(PhysicsLargeMutableProfile profile) => profile switch
    {
        PhysicsLargeMutableProfile.Large1000 => 1000,
        PhysicsLargeMutableProfile.Large4000 => 4000,
        _ => throw new DevelopmentException("LARGE_MUTABLE_GAME_PROFILE")
    };
    public static RigidWorldScaleProfile WorldProfile(PhysicsLargeMutableProfile profile) => profile switch
    {
        PhysicsLargeMutableProfile.Large1000 => RigidWorldScaleProfile.Test1024,
        PhysicsLargeMutableProfile.Large4000 => RigidWorldScaleProfile.Test4096,
        _ => throw new DevelopmentException("LARGE_MUTABLE_GAME_PROFILE")
    };
    internal static void CheckRecipe(PhysicsLargeMutableRecipe recipe)
    {
        if (recipe is not (PhysicsLargeMutableRecipe.Burst or PhysicsLargeMutableRecipe.NaturalSleep))
            throw new DevelopmentException("LARGE_MUTABLE_GAME_RECIPE");
    }

    public static EntityId Entity(ulong sceneEpoch, ulong ordinal)
    {
        if (sceneEpoch == 0 || ordinal == 0) throw new DevelopmentException("LARGE_MUTABLE_GAME_IDENTITY");
        // EntityId accepts the complete nonzero UUID space. The two independent
        // uint64 fields therefore retain identity without a truncated hash.
        ulong lowOrdinal = ordinal & 0x0000ffffffffffffUL;
        return EntityId.Parse(string.Create(CultureInfo.InvariantCulture,
            $"{(uint)(sceneEpoch >> 32):x8}-{(ushort)(sceneEpoch >> 16):x4}-{(ushort)sceneEpoch:x4}-{(ushort)(ordinal >> 48):x4}-{lowOrdinal:x12}"));
    }
    internal static EntityId FloorEntity(ulong epoch, ulong startOrdinal) => Entity(epoch, checked(startOrdinal + 1));
    internal static RigidShape Shape(int slot) => slot == 0 || (slot & 1) != 0 ? RigidShape.Sphere : RigidShape.Box;
    internal static ContactBody Body(int slot)
    {
        var shape = Shape(slot);
        var dimensions = shape == RigidShape.Sphere ? new PhysicsVector3(S / 8, 0, 0) : new(S / 8, S / 8, S / 8);
        var position = slot == 0 ? new PhysicsVector3(-17 * S, 4 * S, -17 * S)
            : new(((slot - 1) % 64 - 32) * (S / 2), 4 * S, ((slot - 1) / 64 - 32) * (S / 2));
        return new(new(new(checked((uint)slot + 1), shape, S, dimensions), position,
            default, PhysicsQuaternion.Identity, default), IsStatic: slot == 0);
    }
    internal static string Name(LargeMutableBodyLifetime body) => "large/body/" + body.BirthOrdinal.ToString(CultureInfo.InvariantCulture);
    internal static LargeMutableBodyLifetime Reservation(ulong epoch, ulong ordinal, int slot)
        => new(Entity(epoch, ordinal), new(-1, 0), checked((uint)slot + 1), slot, ordinal, Shape(slot));
    internal static MutableRigidBodyCreation Creation(LargeMutableBodyLifetime body)
        => new(new(body.Entity, Name(body)), new(Body(body.Slot)));

    public static MutableRigidSession CreateSession(PhysicsLargeMutableProfile profile,
        PhysicsLargeMutableRecipe recipe, int initialCount, ulong seed = DefaultSeed,
        ulong sceneEpoch = 1, ulong sceneStartOrdinal = 1)
    {
        int capacity = BodyCapacity(profile); CheckRecipe(recipe);
        if (initialCount < 1 || initialCount > capacity) throw new DevelopmentException("LARGE_MUTABLE_GAME_BODY_COUNT");
        if (sceneEpoch == 0 || sceneStartOrdinal == 0 || sceneStartOrdinal > ulong.MaxValue - (ulong)initialCount - 1)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_IDENTITY");
        var bodies = Enumerable.Range(0, initialCount).Select(Body).ToArray();
        var world = new RigidDynamicsWorld(bodies, [new(FloorColliderId, PhysicsVector3.UnitY, 0)],
            settings: new(default, WarmStart: false),
            sleep: recipe == PhysicsLargeMutableRecipe.NaturalSleep ? new SleepSettings() : null,
            scaleProfile: WorldProfile(profile));
        var bindings = Enumerable.Range(0, initialCount).Select(slot => new PhysicsEntityBinding(
            Entity(sceneEpoch, slot == 0 ? sceneStartOrdinal : checked(sceneStartOrdinal + (ulong)slot + 1)), checked((uint)slot + 1)))
            .Append(new(FloorEntity(sceneEpoch, sceneStartOrdinal), FloorColliderId));
        return new(world, bindings, seed: seed);
    }
}
