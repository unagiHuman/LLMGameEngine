using System.Collections.ObjectModel;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Gameplay.Scene;

public enum SpawnRegionKind { Box, Points }
public enum SpawnWavePhase { Waiting, Spawning, Clearing, Completed }
[Flags] public enum SpawnBlockReason { None = 0, Delay = 1, Condition = 2, Capacity = 4, Placement = 8, Budget = 16 }

/// <summary>Immutable fixed authoring range. Box samples are min-inclusive/max-exclusive unless an axis has zero extent.</summary>
public sealed class SpawnRegion
{
    public SpawnRegionKind Kind { get; }
    public PhysicsVector3 Minimum { get; }
    public PhysicsVector3 Maximum { get; }
    public ReadOnlyCollection<PhysicsVector3> Positions { get; }
    private SpawnRegion(SpawnRegionKind kind, PhysicsVector3 minimum, PhysicsVector3 maximum, PhysicsVector3[] points)
    { Kind = kind; Minimum = minimum; Maximum = maximum; Positions = Array.AsReadOnly(points); }
    public static SpawnRegion Box(PhysicsVector3 minimum, PhysicsVector3 maximum)
    {
        SpawnMath.Point(minimum); SpawnMath.Point(maximum);
        if (minimum.XRaw > maximum.XRaw || minimum.YRaw > maximum.YRaw || minimum.ZRaw > maximum.ZRaw) throw new GameException("SPAWN_REGION");
        return new(SpawnRegionKind.Box, minimum, maximum, []);
    }
    public static SpawnRegion Points(IEnumerable<PhysicsVector3> positions)
    {
        ArgumentNullException.ThrowIfNull(positions); var points = positions.Take(65).ToArray();
        if (points.Length is 0 or > 64) throw new GameException("SPAWN_REGION"); foreach (var p in points) SpawnMath.Point(p);
        return new(SpawnRegionKind.Points, default, default, points);
    }
    internal PhysicsVector3 Sample(ref uint random)
    {
        if (Kind == SpawnRegionKind.Points) return Positions[(int)(((ulong)SpawnMath.Next(ref random) * (uint)Positions.Count) >> 32)];
        long x = Axis(Minimum.XRaw, Maximum.XRaw, ref random), y = Axis(Minimum.YRaw, Maximum.YRaw, ref random), z = Axis(Minimum.ZRaw, Maximum.ZRaw, ref random); return new(x, y, z);
        static long Axis(long a, long b, ref uint r) => a + checked((long)(((Int128)(b - a) * SpawnMath.Next(ref r)) >> 32));
    }
    internal bool Contains(PhysicsVector3 p) => Kind == SpawnRegionKind.Points ? Positions.Contains(p) : Axis(p.XRaw, Minimum.XRaw, Maximum.XRaw) && Axis(p.YRaw, Minimum.YRaw, Maximum.YRaw) && Axis(p.ZRaw, Minimum.ZRaw, Maximum.ZRaw);
    private static bool Axis(long p, long a, long b) => p >= a && (a == b ? p == a : p < b);
}
public sealed record SpawnEntryDefinition(string Archetype, int Count, Fix64 Interval, SpawnRegion Region, Fix64 Delay = default, GameplayEventCondition? Condition = null);
public sealed class SpawnWaveDefinition
{
    public string Id { get; }
    public Fix64 Delay { get; }
    public bool WaitForClear { get; }
    public GameplayEventCondition? Condition { get; }
    public ReadOnlyCollection<SpawnEntryDefinition> Entries { get; }
    public SpawnWaveDefinition(string id, IEnumerable<SpawnEntryDefinition> entries, Fix64 delay = default, bool waitForClear = true, GameplayEventCondition? condition = null)
    {
        SpawnMath.Name(id); SpawnMath.Time(delay); ArgumentNullException.ThrowIfNull(entries); var owned = entries.Take(17).ToArray();
        if (owned.Length is 0 or > 16 || owned.Any(e => e is null)) throw new GameException("SPAWN_ENTRIES");
        foreach (var e in owned) { SpawnMath.Name(e.Archetype); SpawnMath.Time(e.Delay); SpawnMath.Time(e.Interval); if (e.Count is < 1 or > 1024 || e.Region is null) throw new GameException("SPAWN_ENTRY"); }
        Id = id; Delay = delay; WaitForClear = waitForClear; Condition = condition; Entries = Array.AsReadOnly(owned);
    }
}
public sealed record SpawnLimits(int Alive = 32, int Pending = 32, int NewPerStep = 8, int PlacementAttempts = 8);
public sealed record SpawnRequest(long Ticket, EntityId Entity, string Archetype, PhysicsVector3 Position, int Wave, int Entry);
public sealed record SpawnReceipt(long Ticket, GameplayEventEntity Entity);
public sealed record SpawnLease(SpawnRequest Request, GameplayEventEntity Entity);
public sealed record SpawnPlacementProbe(SpawnRequest Candidate, ReadOnlyCollection<SpawnRequest> Reserved);
public sealed class SpawnFrame
{
    public long Tick { get; }
    public int Wave { get; }
    public SpawnWavePhase Phase { get; }
    public long WaveTimeRaw { get; }
    public long Issued { get; }
    public long Accepted { get; }
    public long Retired { get; }
    public SpawnBlockReason Blocked { get; }
    public ReadOnlyCollection<SpawnRequest> Requests { get; }
    public ReadOnlyCollection<GameplayEvent> Events { get; }
    internal SpawnFrame(long tick, int wave, SpawnWavePhase phase, long time, long issued, long accepted, long retired, SpawnBlockReason blocked,
        IEnumerable<SpawnRequest> requests, IEnumerable<GameplayEvent> events)
    { Tick = tick; Wave = wave; Phase = phase; WaveTimeRaw = time; Issued = issued; Accepted = accepted; Retired = retired; Blocked = blocked; Requests = Array.AsReadOnly(requests.ToArray()); Events = Array.AsReadOnly(events.ToArray()); }
    public GameplayEventBatch ToEvents(string scope) => new(Tick, scope, Events);
}
internal static class SpawnMath
{
    internal const long S = Fix64.Scale;
    internal static void Point(PhysicsVector3 p)
    { if (p.XRaw < -1024*S || p.XRaw > 1024*S || p.YRaw < -1024*S || p.YRaw > 1024*S || p.ZRaw < -1024*S || p.ZRaw > 1024*S) throw new GameException("SPAWN_POSITION"); }
    internal static void Time(Fix64 t) { if (t.Raw < 0 || t.Raw > 3600*S) throw new GameException("SPAWN_TIME"); }
    internal static void Name(string s)
    { if (string.IsNullOrEmpty(s) || s.Length > 64 || s.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_'))) throw new GameException("SPAWN_NAME"); }
    internal static uint Next(ref uint r) { r ^= r << 13; r ^= r >> 17; r ^= r << 5; return r; }
}
