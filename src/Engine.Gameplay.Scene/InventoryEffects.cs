using Engine.Physics.Session;
using Engine.Simulation;
using Engine.Simulation.Authoring;

namespace Engine.Gameplay.Scene;

public sealed record InventoryHealthBinding(GameplayEventEntity Entity, LogicActor Actor);

/// <summary>Pure effect preparation. Publish inventory and Logic/Combat in one game-owned candidate.</summary>
public static class InventoryEffects
{
    public static LogicInputBatch CreateHealingInput(InventoryPlan plan, LogicWorld world, GameplayHealth health,
        EntityPhysicsQueries queries, IEnumerable<InventoryHealthBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(plan); ArgumentNullException.ThrowIfNull(world); ArgumentNullException.ThrowIfNull(health); ArgumentNullException.ThrowIfNull(queries); ArgumentNullException.ThrowIfNull(bindings);
        plan.Inventory.ValidatePlan(plan); if (!Current(plan.Owner)) throw new GameException("INVENTORY_STALE_OWNER");
        var input = world.CreateInput(); if (input.Tick != queries.Tick + 1) throw new GameException("INVENTORY_EFFECT_TICK");
        var owned = bindings.Take(65).ToArray(); if (owned.Length > 64) throw new GameException("INVENTORY_BINDINGS");
        var map = new Dictionary<GameplayEventEntity, LogicActor>(); var actors = new HashSet<Engine.Contracts.EntityId>();
        foreach (var b in owned) { if (b is null || b.Actor is null || b.Entity.Lifetime is null || !Current(b.Entity) || !map.TryAdd(b.Entity, b.Actor) || !actors.Add(b.Actor.Id)) throw new GameException("INVENTORY_BINDINGS"); }
        foreach (var group in plan.Effects.GroupBy(e => e.Target))
        {
            if (!Current(group.Key) || !map.TryGetValue(group.Key, out var actor)) throw new GameException("INVENTORY_EFFECT_TARGET");
            if (!actor.Read(health.Enabled) || actor.Read(health.Value) == 0 || actor.Read(health.Value) >= actor.Read(health.Maximum)) throw new GameException("INVENTORY_HEAL_INELIGIBLE");
            input = input.With(actor, health.HealRequest, checked(group.Sum(e => e.Healing) + actor.Read(health.HealRequest)));
        }
        return input;
        bool Current(GameplayEventEntity e)
        { try { var owner = queries.Owner(e.Id); return owner.Handle == e.Lifetime && queries.IsSameLifetime(owner); } catch (EcsException) { return false; } }
    }
    public static CombatAttackDefinition ModifyAttack(CombatAttackDefinition definition, ItemStats stats)
    {
        ArgumentNullException.ThrowIfNull(definition); Validate(stats); long damage = checked(definition.Damage + stats.AttackBonus);
        if (damage is < 1 or > 1_000_000_000) throw new GameException("INVENTORY_DAMAGE"); return definition with { Damage = damage };
    }
    public static long ReduceDamage(long damage, ItemStats stats)
    { Validate(stats); if (damage is < 0 or > 1_000_000_000) throw new GameException("INVENTORY_DAMAGE"); return Math.Max(0, damage - stats.ArmorBonus); }
    private static void Validate(ItemStats stats)
    { if (stats is null || stats.AttackBonus is < 0 or > 30000 || stats.ArmorBonus is < 0 or > 30000) throw new GameException("INVENTORY_STATS"); }
}
