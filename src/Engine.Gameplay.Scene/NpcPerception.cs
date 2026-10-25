using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Gameplay.Scene;

public sealed record NpcTarget(GameplayEventEntity Entity, PhysicsVector3 Position, bool Active = true);
public sealed record NpcSound(GameplayEventEntity Source, PhysicsVector3 Position, Fix64 Radius);
public sealed record NpcObservation(NpcTarget? Target = null, bool Visible = false, bool Heard = false);
public readonly record struct NpcSightProbe(PhysicsVector3 Eye, PhysicsVector3 Target, GameplayEventEntity Entity);
public sealed record NpcPerceptionSettings(Fix64 Range, Fix64 CosineHalfFieldOfView);

public static class NpcPerception
{
    /// <summary>Read current candidate lifetimes each call. Sounds are facts for this call only. Visibility callbacks must be read-only.</summary>
    public static NpcObservation Observe(PhysicsVector3 eye, PhysicsVector3 forward, NpcPerceptionSettings settings,
        IEnumerable<NpcTarget> targets, IEnumerable<NpcSound>? sounds = null, Func<NpcSightProbe, bool>? visible = null)
    {
        ArgumentNullException.ThrowIfNull(settings); ArgumentNullException.ThrowIfNull(targets); NavigationMath.Point(eye); NavigationMath.Point(forward);
        if (settings.Range.Raw < 0 || settings.Range.Raw > 64 * Fix64.Scale || settings.CosineHalfFieldOfView.Raw < -Fix64.Scale || settings.CosineHalfFieldOfView.Raw > Fix64.Scale || !forward.TryNormalize(out var direction)) throw new GameException("NPC_PERCEPTION_SETTINGS");
        var candidates = targets.Take(129).ToArray(); var stimuli = (sounds ?? []).Take(65).ToArray();
        if (candidates.Length > 128 || stimuli.Length > 64) throw new GameException("NPC_PERCEPTION_CAPACITY");
        var ids = new HashSet<Engine.Contracts.EntityId>();
        foreach (var t in candidates) { Validate(t); if (!ids.Add(t.Entity.Id)) throw new GameException("NPC_TARGET_DUPLICATE"); }
        foreach (var s in stimuli)
        {
            if (s is null) throw new GameException("NPC_SOUND"); s.Source.Validate(); NavigationMath.Point(s.Position);
            if (s.Radius.Raw < 0 || s.Radius.Raw > 64 * Fix64.Scale) throw new GameException("NPC_SOUND");
        }
        NpcTarget? best = null; bool bestVisible = false, bestHeard = false; Int128 bestDistance = Int128.MaxValue;
        foreach (var t in candidates.Where(t => t.Active).OrderBy(t => t.Entity.Id))
        {
            var delta = t.Position - eye; long distance = delta.LengthRaw(); bool inView = false;
            if (distance <= settings.Range.Raw)
            {
                long dot = PhysicsVector3.Dot(delta, direction).Raw;
                long threshold = checked((long)((Int128)distance * settings.CosineHalfFieldOfView.Raw / Fix64.Scale));
                inView = dot >= threshold && (visible?.Invoke(new(eye, t.Position, t.Entity)) ?? true);
            }
            // An unseen sound exposes the reported sound position, not the source's current hidden position.
            var sound = stimuli.Where(s => s.Source == t.Entity && NavigationMath.DistanceSquared(eye, s.Position) <= (Int128)s.Radius.Raw * s.Radius.Raw)
                .OrderBy(s => NavigationMath.DistanceSquared(eye, s.Position)).ThenBy(s => s.Position.XRaw).ThenBy(s => s.Position.YRaw).ThenBy(s => s.Position.ZRaw).FirstOrDefault();
            bool heard = sound is not null; if (!inView && !heard) continue;
            var detected = inView ? t : t with { Position = sound!.Position }; var d = NavigationMath.DistanceSquared(eye, detected.Position);
            if (best is null || inView && !bestVisible || inView == bestVisible && d < bestDistance)
            { best = detected; bestVisible = inView; bestHeard = heard; bestDistance = d; }
        }
        return new(best, bestVisible, bestHeard);
    }
    internal static void Validate(NpcTarget t)
    { if (t is null) throw new GameException("NPC_TARGET"); t.Entity.Validate(); NavigationMath.Point(t.Position); }
}

/// <summary>Uses a caller-supplied current World; no retained session/world reference across restore.</summary>
public static class NavigationPhysics
{
    public static bool HasLineOfSight(RigidDynamicsWorld world, PhysicsVector3 eye, PhysicsVector3 target, RigidQueryFilter? filter = null, uint targetCollider = 0)
    {
        ArgumentNullException.ThrowIfNull(world); NavigationMath.Point(eye); NavigationMath.Point(target);
        var delta = target - eye; long distance = delta.LengthRaw(); if (distance > 64 * Fix64.Scale) throw new GameException("NPC_SIGHT_RANGE");
        if (distance == 0) return true;
        return !world.Queries.RaycastAll(eye, delta, Fix64.FromRaw(distance), filter ?? RigidQueryFilter.Solid()).Any(h => h.TargetId != targetCollider);
    }
}
