using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation.Authoring;

namespace Engine.Gameplay.Scene;

public sealed record CombatHealthBinding(PhysicsQueryOwner Owner, LogicActor Actor);

/// <summary>Pure preparation over current lifetimes. The game commits/stages Logic, Physics and Combat together.</summary>
public static class CombatEffects
{
    /// <summary>Convert one current NPC attack request into a physical attack command. Both source and target lifetimes are checked.</summary>
    public static CombatRequest FromNpcAttack(GameplayEvent request, string definition, EntityPhysicsQueries queries,
        PhysicsQueryOwner source, PhysicsQueryOwner target, PhysicsVector3 origin, PhysicsVector3 targetPosition)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(queries); CombatMath.Name(definition);
        if (request.Category != GameplayEventCategory.Custom || request.Name != "npc.attack" || request.Phase != "request"
            || request.SourceTick != queries.Tick + 1 || request.Source != new GameplayEventEntity(source.Entity, source.Handle)
            || request.Target != new GameplayEventEntity(target.Entity, target.Handle) || !queries.IsSameLifetime(source) || !queries.IsSameLifetime(target)) throw new GameException("COMBAT_NPC_REQUEST");
        CombatMath.Point(origin); CombatMath.Point(targetPosition); var direction = targetPosition - origin;
        if (direction == default) throw new GameException("COMBAT_DIRECTION"); return new(definition, source, origin, direction);
    }
    public static LogicInputBatch CreateDamageInput(LogicWorld world, GameplayHealth health, CombatFrame frame,
        EntityPhysicsQueries queries, IEnumerable<CombatHealthBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(world); ArgumentNullException.ThrowIfNull(health); ArgumentNullException.ThrowIfNull(bindings); Current(frame, queries);
        var input = world.CreateInput(); if (input.Tick != frame.Tick) throw new GameException("COMBAT_EFFECT_TICK");
        var owned = bindings.Take(65).ToArray(); if (owned.Length > 64) throw new GameException("COMBAT_BINDING_CAPACITY");
        var owners = new HashSet<PhysicsQueryOwner>(); var actors = new HashSet<Engine.Contracts.EntityId>();
        foreach (var b in owned)
        {
            if (b is null || b.Actor is null || !owners.Add(b.Owner) || !actors.Add(b.Actor.Id) || !queries.IsSameLifetime(b.Owner)) throw new GameException("COMBAT_BINDING");
            long damage = 0; foreach (var h in frame.Hits.Where(h => h.Target == b.Owner)) damage = checked(damage + h.Damage);
            input = input.With(b.Actor, health.DamageRequest, damage);
        }
        return input;
    }
    /// <summary>Call before Physics Step. Optional eligibility may be derived from committed GameplayHealth.LastDamage to suppress invulnerable/dead knockback.</summary>
    public static BodyImpulse[] CreateImpulses(MutableRigidSession session, CombatFrame frame, IEnumerable<PhysicsQueryOwner>? eligibleTargets = null)
    {
        ArgumentNullException.ThrowIfNull(session); var queries = session.PhysicsQueries; Current(frame, queries);
        var eligible = eligibleTargets?.Take(65).ToHashSet(); if (eligible?.Count > 64) throw new GameException("COMBAT_BINDING_CAPACITY");
        var bodies = session.Physics.Bodies.ToDictionary(b => b.State.Definition.Id); var impulses = new Dictionary<uint, PhysicsVector3>();
        foreach (var h in frame.Hits)
        {
            if (!queries.IsSameLifetime(h.Target) || !queries.IsSameLifetime(h.Source)) throw new GameException("COMBAT_EFFECT_STALE");
            if (eligible is not null && !eligible.Contains(h.Target) || !bodies.TryGetValue(h.Target.ColliderId, out var body) || body.IsStatic || h.Impulse == default) continue;
            var sum = impulses.GetValueOrDefault(h.Target.ColliderId) + h.Impulse; CombatMath.Vector(sum, 32*CombatMath.S, "COMBAT_IMPULSE_BOUNDS"); impulses[h.Target.ColliderId] = sum;
        }
        return impulses.OrderBy(p => p.Key).Select(p => new BodyImpulse(p.Key, p.Value, default)).ToArray();
    }
    private static void Current(CombatFrame frame, EntityPhysicsQueries queries)
    {
        ArgumentNullException.ThrowIfNull(frame); ArgumentNullException.ThrowIfNull(queries);
        if (frame.Tick < 1 || frame.PhysicsTick != queries.Tick || frame.Tick != queries.Tick + 1) throw new GameException("COMBAT_EFFECT_TICK");
        foreach (var h in frame.Hits) if (!queries.IsSameLifetime(h.Source) || !queries.IsSameLifetime(h.Target)) throw new GameException("COMBAT_EFFECT_STALE");
    }
}
