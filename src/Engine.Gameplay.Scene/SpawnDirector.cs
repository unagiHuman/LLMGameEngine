using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay.Scene;

/// <summary>Single-writer bounded schedule. Its callbacks are read-only; acknowledging actual creation is a separate transaction.</summary>
public sealed partial class SpawnDirector
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly SpawnLimits limits;
    private readonly string scope, signature;
    private readonly uint seed;
    private uint random;
    private bool busy, paused, armed;
    private long tick, serial, accepted, retired, age, elapsed;
    private int wave, cursor;
    private int[] counts;
    private List<SpawnRequest> pending = [];
    private List<SpawnLease> live = [];
    private SpawnFrame frame;
    public ReadOnlyCollection<SpawnWaveDefinition> Waves { get; }
    public SpawnFrame Frame { get { Outside(); return frame; } }
    public bool Paused { get { Outside(); return paused; } }
    public ReadOnlyCollection<SpawnRequest> Pending { get { Outside(); return Array.AsReadOnly(pending.ToArray()); } }
    public ReadOnlyCollection<SpawnLease> Live { get { Outside(); return Array.AsReadOnly(live.ToArray()); } }
    public SpawnDirector(string scope, IEnumerable<SpawnWaveDefinition> waves, uint seed = 1, SpawnLimits? limits = null)
    {
        SpawnMath.Name(scope); ArgumentNullException.ThrowIfNull(waves); var owned = waves.Take(33).ToArray(); this.limits = limits ?? new();
        if (owned.Length is 0 or > 32 || owned.Any(w => w is null) || owned.Select(w => w.Id).Distinct(StringComparer.Ordinal).Count() != owned.Length || owned.Sum(w => w.Entries.Count) > 128) throw new GameException("SPAWN_WAVES");
        if (seed == 0 || this.limits.Alive is < 1 or > 64 || this.limits.Pending is < 1 or > 64 || this.limits.NewPerStep is < 1 or > 32 || this.limits.PlacementAttempts is < 1 or > 16) throw new GameException("SPAWN_LIMITS");
        this.scope = scope; this.seed = seed; random = seed; Waves = Array.AsReadOnly(owned); counts = new int[owned[0].Entries.Count]; signature = DefinitionHash(); frame = MakeFrame([], []);
    }
    public void Pause() { Outside(); paused = true; }
    public void Resume() { Outside(); paused = false; }
    public SpawnFrame Step(Fix64 seconds, Func<GameplayEventEntity, bool> isCurrent, GameplayEventBatch? events = null, Func<SpawnPlacementProbe, bool>? canPlace = null)
    {
        Outside(); ArgumentNullException.ThrowIfNull(isCurrent); if (seconds.Raw < 0 || seconds.Raw > SpawnMath.S/4) throw new GameException("SPAWN_STEP");
        if (events is not null && events.Tick != checked(tick + 1)) throw new GameException("SPAWN_EVENT_TICK");
        if (paused || seconds.Raw == 0) return frame = MakeFrame([], []);
        busy = true;
        try
        {
            long nextTick = checked(tick + 1), nextSerial = serial, nextRetired = retired, nextAge = age, nextElapsed = elapsed;
            int nextWave = wave, nextCursor = cursor; bool nextArmed = armed; uint nextRandom = random; int[] nextCounts = counts.ToArray();
            var nextPending = pending.ToList(); var nextLive = new List<SpawnLease>(); var emitted = new List<SpawnRequest>(); var facts = new List<GameplayEvent>(); var blocked = SpawnBlockReason.None;
            foreach (var lease in live.OrderBy(l => l.Request.Ticket))
            { if (isCurrent(lease.Entity)) nextLive.Add(lease); else { nextRetired++; facts.Add(new(GameplayEventCategory.Custom, "spawn.retired", lease.Request.Archetype, 1, nextTick, Target: lease.Entity)); } }
            if (nextWave < Waves.Count)
            {
                var definition = Waves[nextWave];
                if (!nextArmed)
                {
                    nextAge = checked(nextAge + seconds.Raw);
                    if (nextAge < definition.Delay.Raw) blocked |= SpawnBlockReason.Delay;
                    else if (definition.Condition is not null && (events is null || !definition.Condition.Matches(events))) blocked |= SpawnBlockReason.Condition;
                    else { nextArmed = true; nextElapsed = 0; facts.Add(new(GameplayEventCategory.Custom, "wave.started", definition.Id, nextWave, nextTick)); }
                }
                else nextElapsed = checked(nextElapsed + seconds.Raw);
                if (nextArmed)
                {
                    var denied = new bool[definition.Entries.Count];
                    while (emitted.Count < limits.NewPerStep)
                    {
                        int index = -1;
                        for (int j = 0; j < definition.Entries.Count; j++)
                        {
                            int i = (nextCursor + j) % definition.Entries.Count; var entry = definition.Entries[i];
                            if (denied[i] || nextCounts[i] == entry.Count) continue;
                            if (nextElapsed < checked(entry.Delay.Raw + (long)nextCounts[i]*entry.Interval.Raw)) { blocked |= SpawnBlockReason.Delay; continue; }
                            if (entry.Condition is not null && (events is null || !entry.Condition.Matches(events))) { blocked |= SpawnBlockReason.Condition; continue; }
                            index = i; break;
                        }
                        if (index < 0) break;
                        if (nextLive.Count + nextPending.Count >= limits.Alive || nextPending.Count >= limits.Pending) { blocked |= SpawnBlockReason.Capacity; break; }
                        var selected = definition.Entries[index]; SpawnRequest? request = null;
                        for (int attempt = 0; attempt < limits.PlacementAttempts; attempt++)
                        {
                            long id = checked(nextSerial + 1); var candidate = new SpawnRequest(id, Entity(id), selected.Archetype, selected.Region.Sample(ref nextRandom), nextWave, index);
                            if (canPlace?.Invoke(new(candidate, Array.AsReadOnly(nextPending.ToArray()))) ?? true) { request = candidate; break; }
                        }
                        if (request is null) { denied[index] = true; blocked |= SpawnBlockReason.Placement; continue; }
                        nextSerial++; nextCounts[index]++; nextCursor = (index + 1) % definition.Entries.Count; nextPending.Add(request); emitted.Add(request);
                        facts.Add(new(GameplayEventCategory.Custom, "spawn.issued", request.Archetype, 1, nextTick, Target: new(request.Entity)));
                    }
                    if (emitted.Count == limits.NewPerStep && definition.Entries.Where((e, i) => nextCounts[i] < e.Count && nextElapsed >= e.Delay.Raw + (long)nextCounts[i]*e.Interval.Raw).Any()) blocked |= SpawnBlockReason.Budget;
                    if (definition.Entries.Where((e, i) => nextCounts[i] != e.Count).Any() == false && nextPending.Count == 0 && (!definition.WaitForClear || nextLive.All(l => l.Request.Wave != nextWave)))
                    {
                        facts.Add(new(GameplayEventCategory.Custom, "wave.completed", definition.Id, nextWave, nextTick)); nextWave++; nextArmed = false; nextAge = nextElapsed = 0; nextCursor = 0;
                        nextCounts = nextWave < Waves.Count ? new int[Waves[nextWave].Entries.Count] : [];
                        if (nextWave == Waves.Count) facts.Add(new(GameplayEventCategory.Custom, "spawn.completed", scope, serial, nextTick));
                    }
                }
            }
            var result = MakeFrame(emitted, facts, nextTick, nextWave, nextArmed, nextAge, nextElapsed, nextSerial, accepted, nextRetired, nextCounts, blocked);
            tick = nextTick; wave = nextWave; armed = nextArmed; age = nextAge; elapsed = nextElapsed; serial = nextSerial; retired = nextRetired; cursor = nextCursor; random = nextRandom; counts = nextCounts; pending = nextPending; live = nextLive; frame = result; return result;
        }
        finally { busy = false; }
    }
    /// <summary>Only receipts for pending tickets are accepted, all-or-nothing. Failed physical creation needs no ack; retry Pending.</summary>
    public void Acknowledge(IEnumerable<SpawnReceipt> receipts, Func<GameplayEventEntity, bool> isCurrent)
    {
        Outside(); ArgumentNullException.ThrowIfNull(receipts); ArgumentNullException.ThrowIfNull(isCurrent); busy = true;
        try
        {
            var owned = receipts.Take(65).ToArray(); if (owned.Length > 64) throw new GameException("SPAWN_ACK_CAPACITY");
            var nextPending = pending.ToDictionary(p => p.Ticket); var nextLive = live.ToList(); var seen = new HashSet<long>(); var entities = live.Select(l => l.Entity.Id).ToHashSet(); var facts = frame.Events.ToList();
            foreach (var r in owned)
            {
                if (r is null || !seen.Add(r.Ticket) || !nextPending.TryGetValue(r.Ticket, out var request) || r.Entity.Id != request.Entity || r.Entity.Lifetime is null || !entities.Add(r.Entity.Id)) throw new GameException("SPAWN_ACK");
                r.Entity.Validate(); if (!isCurrent(r.Entity)) throw new GameException("SPAWN_ACK_STALE");
                nextPending.Remove(r.Ticket); nextLive.Add(new(request, r.Entity)); facts.Add(new(GameplayEventCategory.Custom, "spawn.accepted", request.Archetype, 1, tick, Target: r.Entity));
            }
            if (facts.Count > GameplayEventBatch.MaximumEvents) throw new GameException("SPAWN_EVENT_CAPACITY");
            var result = MakeFrame(frame.Requests, facts, accepted: accepted + owned.Length, blocked: frame.Blocked);
            pending = nextPending.Values.OrderBy(p => p.Ticket).ToList(); live = nextLive.OrderBy(l => l.Request.Ticket).ToList(); accepted += owned.Length; frame = result;
        }
        finally { busy = false; }
    }
    private EntityId Entity(long id)
    { byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(scope + ":" + id.ToString(System.Globalization.CultureInfo.InvariantCulture))); bytes[7] = (byte)((bytes[7] & 15) | 80); bytes[8] = (byte)((bytes[8] & 63) | 128); return EntityId.Parse(new Guid(bytes.AsSpan(0, 16)).ToString("D")); }
    private SpawnFrame MakeFrame(IEnumerable<SpawnRequest> requests, IEnumerable<GameplayEvent> events, long? tick = null, int? wave = null, bool? armed = null, long? age = null,
        long? elapsed = null, long? serial = null, long? accepted = null, long? retired = null, int[]? counts = null, SpawnBlockReason blocked = SpawnBlockReason.None)
    {
        int w = wave ?? this.wave; bool started = armed ?? this.armed; var n = counts ?? this.counts;
        var phase = w == Waves.Count ? SpawnWavePhase.Completed : !started ? SpawnWavePhase.Waiting : Waves[w].Entries.Where((e, i) => n[i] != e.Count).Any() ? SpawnWavePhase.Spawning : SpawnWavePhase.Clearing;
        return new(tick ?? this.tick, w, phase, started ? elapsed ?? this.elapsed : age ?? this.age, serial ?? this.serial, accepted ?? this.accepted, retired ?? this.retired, blocked, requests, events);
    }
    private void Outside() { if (Environment.CurrentManagedThreadId != thread) throw new GameException("SPAWN_THREAD"); if (busy) throw new GameException("SPAWN_REENTRANCY"); }
}
