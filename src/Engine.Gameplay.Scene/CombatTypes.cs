using System.Collections.ObjectModel;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Engine.Gameplay.Scene;

public enum CombatAttackKind { Hitbox, Projectile }
public enum CombatRequestStatus { Started, Cooldown, Capacity, SourceUnavailable, Paused }
public sealed record CombatAttackDefinition(string Id, CombatAttackKind Kind, long Damage, Fix64 Radius, Fix64 Lifetime,
    Fix64 Cooldown, Fix64 Speed = default, Fix64 Knockback = default, bool FriendlyFire = false, bool FollowSource = true,
    uint Layer = 1, uint Mask = uint.MaxValue);
public sealed record CombatLimits(int ActiveAttacks = 64, int HitsPerStep = 256, int Cooldowns = 256);
/// <summary>Current game-authored source pose/team and eligibility. Target geometry is always queried from the current physics World.</summary>
public sealed record Combatant(PhysicsQueryOwner Owner, int Team, PhysicsVector3 Position, bool Damageable = true, bool Enabled = true);
public sealed record CombatRequest(string Definition, PhysicsQueryOwner Source, PhysicsVector3 Origin, PhysicsVector3 Direction);
public sealed record CombatRequestResult(int Index, CombatRequestStatus Status, long AttackId = 0);
public sealed record CombatHit(long AttackId, string Definition, PhysicsQueryOwner Source, PhysicsQueryOwner Target,
    long Damage, PhysicsVector3 Impulse, PhysicsVector3 Point, PhysicsVector3 Normal);
public sealed record CombatImpact(long AttackId, PhysicsQueryOwner Target, PhysicsVector3 Point, bool Damaged);
public sealed record CombatAttackView(long Id, string Definition, PhysicsQueryOwner Source, PhysicsVector3 Position, long RemainingRaw);

public sealed class CombatFrame
{
    public long Tick { get; }
    public long PhysicsTick { get; }
    public ReadOnlyCollection<CombatHit> Hits { get; }
    public ReadOnlyCollection<CombatImpact> Impacts { get; }
    public ReadOnlyCollection<CombatRequestResult> Requests { get; }
    public ReadOnlyCollection<CombatAttackView> Active { get; }
    public ReadOnlyCollection<GameplayEvent> Events { get; }
    internal CombatFrame(long tick, long physicsTick, IEnumerable<CombatHit> hits, IEnumerable<CombatImpact> impacts,
        IEnumerable<CombatRequestResult> requests, IEnumerable<CombatAttackView> active)
    {
        Tick = tick; PhysicsTick = physicsTick; Hits = Array.AsReadOnly(hits.ToArray()); Impacts = Array.AsReadOnly(impacts.ToArray());
        Requests = Array.AsReadOnly(requests.ToArray()); Active = Array.AsReadOnly(active.ToArray());
        Events = Array.AsReadOnly(Hits.Select(h => new GameplayEvent(GameplayEventCategory.Custom, "combat.damage", "hit", h.Damage, tick,
            new(h.Source.Entity, h.Source.Handle), new(h.Target.Entity, h.Target.Handle))).ToArray());
    }
    public GameplayEventBatch ToEvents(string scope) => new(Tick, scope, Events);
}

internal static class CombatMath
{
    internal const long S = Fix64.Scale;
    internal static void Point(PhysicsVector3 p)
    { if (p.XRaw < -1024*S || p.XRaw > 1024*S || p.YRaw < -1024*S || p.YRaw > 1024*S || p.ZRaw < -1024*S || p.ZRaw > 1024*S) throw new GameException("COMBAT_POSITION"); }
    internal static void Owner(PhysicsQueryOwner o)
    { if (!o.Entity.IsValid || o.Handle.Index < 0 || o.Handle.Generation == 0 || o.ColliderId == 0) throw new GameException("COMBAT_OWNER"); }
    internal static void Vector(PhysicsVector3 p, long maximum, string code)
    { if (p.XRaw < -maximum || p.XRaw > maximum || p.YRaw < -maximum || p.YRaw > maximum || p.ZRaw < -maximum || p.ZRaw > maximum) throw new GameException(code); }
    internal static void Name(string s)
    { if (string.IsNullOrEmpty(s) || s.Length > 64 || s.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_'))) throw new GameException("COMBAT_DEFINITION_ID"); }
}
