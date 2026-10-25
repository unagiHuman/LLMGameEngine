using System.Collections.ObjectModel;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Engine.Gameplay.Scene;

/// <summary>Single-writer combat state. Queries are read-only; applying HP/physics effects is an explicit second operation.</summary>
public sealed partial class CombatSystem
{
    public const int MaximumDefinitions = 64, MaximumActors = 64, MaximumRequests = 64;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly Dictionary<string, CombatAttackDefinition> definitions;
    private readonly CombatLimits limits;
    private readonly string signature;
    private List<Attack> attacks = [];
    private List<Cooldown> cooldowns = [];
    private long tick, serial;
    private bool paused;
    private CombatFrame frame;
    private sealed record Cooldown(PhysicsQueryOwner Source, string Definition, long Remaining);
    private sealed record Attack(long Id, string Definition, PhysicsQueryOwner Source, PhysicsVector3 Position,
        PhysicsVector3 Direction, PhysicsVector3 Offset, long Remaining, HashSet<PhysicsQueryOwner> Hit);
    public ReadOnlyCollection<CombatAttackDefinition> Definitions { get; }
    public CombatFrame Frame { get { Outside(); return frame; } }
    public bool Paused { get { Outside(); return paused; } }
    public CombatSystem(IEnumerable<CombatAttackDefinition> definitions, CombatLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(definitions); this.limits = limits ?? new();
        if (this.limits.ActiveAttacks is < 1 or > 64 || this.limits.HitsPerStep is < 1 or > 256 || this.limits.Cooldowns is < 1 or > 256) throw new GameException("COMBAT_LIMITS");
        var items = definitions.Take(MaximumDefinitions + 1).ToArray(); if (items.Length is 0 or > MaximumDefinitions || items.Any(d => d is null)) throw new GameException("COMBAT_DEFINITIONS");
        this.definitions = new(StringComparer.Ordinal);
        foreach (var d in items)
        {
            CombatMath.Name(d.Id);
            if (!Enum.IsDefined(d.Kind) || d.Damage is < 1 or > 1_000_000_000 || d.Radius.Raw < CombatMath.S/8 || d.Radius.Raw > 4*CombatMath.S
                || d.Lifetime.Raw < CombatMath.S/64 || d.Lifetime.Raw > 30*CombatMath.S || d.Cooldown.Raw < 0 || d.Cooldown.Raw > 3600*CombatMath.S
                || d.Speed.Raw < 0 || d.Speed.Raw > 64*CombatMath.S || d.Kind == CombatAttackKind.Hitbox && d.Speed.Raw != 0
                || d.Kind == CombatAttackKind.Projectile && d.Speed.Raw == 0 || d.Knockback.Raw < 0 || d.Knockback.Raw > 32*CombatMath.S
                || d.Layer == 0 || (d.Layer & (d.Layer - 1)) != 0 || !this.definitions.TryAdd(d.Id, d)) throw new GameException("COMBAT_DEFINITION");
        }
        Definitions = Array.AsReadOnly(items.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray()); signature = DefinitionHash(); frame = NewFrame(0, [], [], []);
    }
    public void Pause() { Outside(); paused = true; }
    public void Resume() { Outside(); paused = false; }
    public CombatFrame Step(Fix64 seconds, EntityPhysicsQueries queries, IEnumerable<Combatant> actors, IEnumerable<CombatRequest>? requests = null)
    {
        Outside(); ArgumentNullException.ThrowIfNull(queries); ArgumentNullException.ThrowIfNull(actors);
        if (seconds.Raw < 0 || seconds.Raw > CombatMath.S/4) throw new GameException("COMBAT_STEP");
        if (queries.Tick != tick) throw new GameException("COMBAT_PHYSICS_TICK");
        var roster = actors.Take(MaximumActors + 1).ToArray(); var commands = (requests ?? []).Take(MaximumRequests + 1).ToArray();
        if (roster.Length > MaximumActors || commands.Length > MaximumRequests) throw new GameException("COMBAT_CAPACITY");
        var people = new Dictionary<PhysicsQueryOwner, Combatant>(); var ids = new HashSet<Engine.Contracts.EntityId>();
        foreach (var a in roster)
        {
            if (a is null) throw new GameException("COMBAT_ACTOR"); CombatMath.Owner(a.Owner); CombatMath.Point(a.Position);
            if (!ids.Add(a.Owner.Entity) || !people.TryAdd(a.Owner, a) || !queries.IsSameLifetime(a.Owner)) throw new GameException("COMBAT_ACTOR");
        }
        foreach (var c in commands)
        {
            if (c is null || c.Definition is null || !definitions.ContainsKey(c.Definition)) throw new GameException("COMBAT_REQUEST"); CombatMath.Owner(c.Source); CombatMath.Point(c.Origin); CombatMath.Vector(c.Direction, 1024*CombatMath.S, "COMBAT_DIRECTION");
            if (c.Direction == default) throw new GameException("COMBAT_DIRECTION");
            if (people.TryGetValue(c.Source, out var a)) CombatMath.Vector(c.Origin - a.Position, 8*CombatMath.S, "COMBAT_ORIGIN_OFFSET");
        }
        if (paused || seconds.Raw == 0) return frame = NewFrame(queries.Tick, [], [], commands.Select((_, i) => new CombatRequestResult(i, CombatRequestStatus.Paused)));
        var next = attacks.Where(a => people.TryGetValue(a.Source, out var p) && p.Enabled).Select(a => a with { Hit = new(a.Hit) }).ToList();
        var timers = cooldowns.Where(c => people.ContainsKey(c.Source) && c.Remaining > seconds.Raw).Select(c => c with { Remaining = c.Remaining - seconds.Raw }).ToList();
        long nextSerial = serial, nextTick = checked(tick + 1); var results = new List<CombatRequestResult>(); var hits = new List<CombatHit>(); var impacts = new List<CombatImpact>();
        for (int i = 0; i < commands.Length; i++)
        {
            var c = commands[i]; var d = definitions[c.Definition];
            if (!people.TryGetValue(c.Source, out var p) || !p.Enabled) { results.Add(new(i, CombatRequestStatus.SourceUnavailable)); continue; }
            if (timers.Any(t => t.Source == c.Source && t.Definition == c.Definition)) { results.Add(new(i, CombatRequestStatus.Cooldown)); continue; }
            if (next.Count >= limits.ActiveAttacks || d.Cooldown.Raw > 0 && timers.Count >= limits.Cooldowns) { results.Add(new(i, CombatRequestStatus.Capacity)); continue; }
            c.Direction.TryNormalize(out var direction); long id = checked(++nextSerial);
            next.Add(new(id, d.Id, c.Source, c.Origin, direction, c.Origin - p.Position, d.Lifetime.Raw, []));
            if (d.Cooldown.Raw > 0) timers.Add(new(c.Source, d.Id, d.Cooldown.Raw)); results.Add(new(i, CombatRequestStatus.Started, id));
        }
        var survivors = new List<Attack>();
        foreach (var attack in next.OrderBy(a => a.Id))
        {
            var d = definitions[attack.Definition]; var source = people[attack.Source]; var filter = new EntityQueryFilter(RigidQueryFilter.Solid(d.Layer, d.Mask), attack.Source);
            long dt = Math.Min(seconds.Raw, attack.Remaining); var position = attack.Position; bool retire = false;
            if (d.Kind == CombatAttackKind.Projectile)
            {
                var translation = attack.Direction * (d.Speed * Fix64.FromRaw(dt)); var end = position + translation; CombatMath.Point(end);
                // <=0.124m per component leaves a guard under the existing +/-1/8m ShapeCast contract.
                int segments = Math.Max(1, (int)((translation.LengthRaw() + 532575944L - 1) / 532575944L)); var start = position;
                for (int i = 1; i <= segments; i++)
                {
                    var endpoint = start + new PhysicsVector3(Part(translation.XRaw), Part(translation.YRaw), Part(translation.ZRaw));
                    var contacts = queries.ShapeCastAll(RigidQueryShape.Sphere(position, d.Radius), endpoint - position, filter);
                    if (contacts.Length != 0)
                    {
                        var h = contacts[0]; bool damaged = Hit(h, attack, source, d, false); impacts.Add(new(attack.Id, h.Owner, h.Point, damaged));
                        position += (endpoint - position) * h.Fraction; retire = true; break;
                    }
                    position = endpoint;
                    long Part(long v) => checked((long)((Int128)v * i / segments));
                }
            }
            else
            {
                if (d.FollowSource) position = source.Position + attack.Offset; CombatMath.Point(position);
                foreach (var h in queries.OverlapAll(RigidQueryShape.Sphere(position, d.Radius), filter)) Hit(h, attack, source, d, true);
            }
            long remaining = attack.Remaining - dt;
            if (!retire && remaining > 0) survivors.Add(attack with { Position = position, Remaining = remaining });
        }
        var accepted = new CombatFrame(nextTick, queries.Tick, hits, impacts, results, Views(survivors));
        attacks = survivors; cooldowns = timers; serial = nextSerial; tick = nextTick; frame = accepted; return accepted;
        bool Hit(EntityQueryHit hit, Attack attack, Combatant source, CombatAttackDefinition d, bool sight)
        {
            if (!people.TryGetValue(hit.Owner, out var target) || !target.Enabled || !target.Damageable || target.Owner == source.Owner
                || !d.FriendlyFire && target.Team == source.Team || attack.Hit.Contains(target.Owner)) return false;
            if (sight)
            {
                var delta = target.Position - source.Position; long distance = delta.LengthRaw();
                if (distance > 64*CombatMath.S) return false;
                if (distance > 0)
                {
                    var ray = queries.RaycastAll(source.Position, delta, Fix64.FromRaw(distance), new(RigidQueryFilter.Solid(d.Layer, d.Mask), source.Owner));
                    if (ray.Length > 0 && ray[0].Owner != target.Owner) return false;
                }
            }
            if (hits.Count >= limits.HitsPerStep) throw new GameException("COMBAT_HIT_CAPACITY");
            if (attack.Hit.Count >= MaximumActors) throw new GameException("COMBAT_LEDGER_CAPACITY");
            attack.Hit.Add(target.Owner); hits.Add(new(attack.Id, d.Id, source.Owner, target.Owner, d.Damage, attack.Direction * d.Knockback,
                sight ? target.Position : hit.Point, hit.Normal)); return true;
        }
    }
    private IEnumerable<CombatAttackView> Views(IEnumerable<Attack> values) => values.Select(a => new CombatAttackView(a.Id, a.Definition, a.Source, a.Position, a.Remaining));
    private CombatFrame NewFrame(long physicsTick, IEnumerable<CombatHit> hits, IEnumerable<CombatImpact> impacts, IEnumerable<CombatRequestResult> requests) => new(tick, physicsTick, hits, impacts, requests, Views(attacks));
    private void Outside() { if (Environment.CurrentManagedThreadId != thread) throw new GameException("COMBAT_THREAD"); }
}
