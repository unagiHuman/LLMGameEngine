using System.Collections.ObjectModel;
using System.Text;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Simulation;

namespace Engine.Gameplay.Scene;

public enum NpcDisposition { Pursue, Flee, Passive }
public enum NpcState { Idle, Patrol, Chase, Flee, Investigate, Attack, Blocked }
public sealed record NpcSettings(Fix64 Speed, Fix64 AttackRange, Fix64 AttackCooldown, Fix64 MemorySeconds, NpcDisposition Disposition = NpcDisposition.Pursue);
public sealed record NpcFrame(long Tick, NpcState State, PhysicsVector3 Position, NpcTarget? Target, bool Visible, bool Heard,
    NavigationPathStatus PathStatus, ReadOnlyCollection<GameplayEvent> Events);

/// <summary>Deterministic single-writer navigation brain. Attack produces requests; the game owns damage/physics/animation binding.</summary>
public sealed class NpcController
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly NavigationGraph graph;
    private readonly GameplayEventEntity source;
    private readonly NpcSettings settings;
    private readonly int[] patrol;
    private readonly string definition;
    private NavigationAgent agent;
    private int patrolIndex;
    private long tick, cooldown, memory;
    private bool paused;
    private NpcState state;
    private NpcTarget? remembered;
    private NpcFrame frame;
    public NpcFrame Frame { get { Outside(); return frame; } }
    public PhysicsVector3 Position { get { Outside(); return agent.Position; } }
    public ReadOnlyCollection<int> Route { get { Outside(); return agent.Route; } }
    public bool Paused { get { Outside(); return paused; } }
    public NpcController(NavigationGraph graph, int start, GameplayEventEntity source, NpcSettings settings, IEnumerable<int>? patrol = null)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(settings); source.Validate();
        if (settings.AttackRange.Raw < 0 || settings.AttackRange.Raw > 64 * Fix64.Scale || settings.AttackCooldown.Raw < 1 || settings.AttackCooldown.Raw > 3600 * Fix64.Scale
            || settings.MemorySeconds.Raw < 0 || settings.MemorySeconds.Raw > 3600 * Fix64.Scale || !Enum.IsDefined(settings.Disposition)) throw new GameException("NPC_SETTINGS");
        this.patrol = (patrol ?? []).Take(65).ToArray(); if (this.patrol.Length > 64 || this.patrol.Any(i => !graph.Walkable(i))) throw new GameException("NPC_PATROL");
        this.graph = graph; this.source = source; this.settings = settings; agent = new(graph, start, settings.Speed);
        definition = NavigationCodec.Fingerprint(w =>
        {
            w.Write(graph.ContentSha256); Identity(w, source); w.Write(settings.Speed.Raw); w.Write(settings.AttackRange.Raw); w.Write(settings.AttackCooldown.Raw);
            w.Write(settings.MemorySeconds.Raw); w.Write((int)settings.Disposition); w.Write(this.patrol.Length); foreach (int id in this.patrol) w.Write(id);
        });
        frame = new(0, NpcState.Idle, agent.Position, null, false, false, NavigationPathStatus.Complete, Array.AsReadOnly(Array.Empty<GameplayEvent>()));
    }
    public void Pause() { Outside(); paused = true; }
    public void Resume() { Outside(); paused = false; }
    public NpcFrame Update(Fix64 seconds, NpcObservation observation)
    {
        Outside(); ArgumentNullException.ThrowIfNull(observation); NavigationMath.Step(seconds);
        if (observation.Target is { } target) { NpcPerception.Validate(target); if (!target.Active || target.Entity.Id == source.Id) throw new GameException("NPC_OBSERVATION"); }
        if ((observation.Visible || observation.Heard) != (observation.Target is not null)) throw new GameException("NPC_OBSERVATION");
        if (paused || seconds.Raw == 0) return frame = frame with { Events = Array.AsReadOnly(Array.Empty<GameplayEvent>()) };
        long nextTick = checked(tick + 1), nextCooldown = Math.Max(0, cooldown - seconds.Raw), nextMemory = Math.Max(0, memory - seconds.Raw);
        var nextTarget = remembered; var next = agent.Copy(); int nextPatrol = patrolIndex; NpcState desired;
        var events = new List<GameplayEvent>(); NavigationPathStatus pathStatus = NavigationPathStatus.Complete;
        if (observation.Target is { } sensed) { nextTarget = sensed; nextMemory = settings.MemorySeconds.Raw; }
        else if (nextMemory == 0) nextTarget = null;
        bool activeTarget = observation.Target is not null && settings.Disposition != NpcDisposition.Passive;
        if (activeTarget && observation.Visible && settings.Disposition == NpcDisposition.Pursue
            && NavigationMath.DistanceSquared(next.Position, observation.Target!.Position) <= (Int128)settings.AttackRange.Raw * settings.AttackRange.Raw)
        {
            desired = NpcState.Attack; next.Pause();
            if (nextCooldown == 0) { events.Add(new(GameplayEventCategory.Custom, "npc.attack", "request", 1, nextTick, source, observation.Target.Entity)); nextCooldown = settings.AttackCooldown.Raw; }
        }
        else if (activeTarget || nextTarget is not null && settings.Disposition != NpcDisposition.Passive)
        {
            var targetPosition = (observation.Target ?? nextTarget)!.Position;
            bool flee = settings.Disposition == NpcDisposition.Flee;
            desired = flee ? NpcState.Flee : observation.Visible ? NpcState.Chase : NpcState.Investigate;
            int goal = flee ? graph.FarthestReachableNode(next.PlanningNode, targetPosition) : graph.NearestNode(targetPosition);
            Move(goal);
        }
        else if (patrol.Length != 0)
        {
            desired = NpcState.Patrol;
            if (next.Arrived && next.CurrentNode == patrol[nextPatrol]) nextPatrol = (nextPatrol + 1) % patrol.Length;
            Move(patrol[nextPatrol]);
        }
        else { desired = NpcState.Idle; next.Pause(); }
        next.Advance(seconds);
        var result = new NpcFrame(nextTick, desired, next.Position, nextTarget, observation.Visible, observation.Heard, pathStatus, events.AsReadOnly());
        agent = next; tick = nextTick; cooldown = nextCooldown; memory = nextMemory; remembered = nextTarget; patrolIndex = nextPatrol; state = desired; frame = result; return result;
        void Move(int goal)
        {
            if (next.Destination != goal) pathStatus = next.MoveTo(goal).Status;
            if (pathStatus == NavigationPathStatus.Complete) next.Resume(); else { next.Pause(); desired = NpcState.Blocked; }
        }
    }
    public byte[] Save()
    {
        Outside(); return NavigationCodec.Save("NPCBR001", definition, w =>
        {
            w.Write(tick); w.Write(cooldown); w.Write(memory); w.Write(paused); w.Write((int)state); w.Write(patrolIndex); w.Write((int)frame.PathStatus);
            w.Write(remembered is not null); if (remembered is { } t) { Identity(w, t.Entity); NavigationCodec.Point(w, t.Position); }
            byte[] nav = agent.Save(); w.Write(nav.Length); w.Write(nav);
        });
    }
    public void Restore(ReadOnlySpan<byte> snapshot)
    {
        try { RestoreCore(snapshot); }
        catch (EndOfStreamException) { throw new GameException("NPC_SNAPSHOT_STATE"); }
    }
    private void RestoreCore(ReadOnlySpan<byte> snapshot)
    {
        Outside(); using var r = NavigationCodec.Open(snapshot, "NPCBR001", definition);
        long t = r.ReadInt64(), c = r.ReadInt64(), m = r.ReadInt64(); bool p = NavigationCodec.Boolean(r); var s = (NpcState)r.ReadInt32(); int index = r.ReadInt32(); var status = (NavigationPathStatus)r.ReadInt32();
        NpcTarget? target = NavigationCodec.Boolean(r) ? new(Identity(r), NavigationCodec.Point(r)) : null; int length = r.ReadInt32();
        if (t < 0 || c < 0 || c > settings.AttackCooldown.Raw || m < 0 || m > settings.MemorySeconds.Raw || !Enum.IsDefined(s) || !Enum.IsDefined(status)
            || index < 0 || index >= Math.Max(1, patrol.Length) || length < 72 || length > NavigationCodec.MaximumBytes || target?.Entity.Id == source.Id
            || target is null && m != 0) throw new GameException("NPC_SNAPSHOT_STATE");
        byte[] bytes = r.ReadBytes(length); if (bytes.Length != length) throw new GameException("NPC_SNAPSHOT_STATE"); NavigationCodec.End(r);
        var candidate = agent.Copy(); candidate.Restore(bytes);
        var result = new NpcFrame(t, s, candidate.Position, target, false, false, status, Array.AsReadOnly(Array.Empty<GameplayEvent>()));
        agent = candidate; tick = t; cooldown = c; memory = m; paused = p; state = s; patrolIndex = index; remembered = target; frame = result;
    }
    private static void Identity(BinaryWriter w, GameplayEventEntity e)
    { w.Write(Encoding.ASCII.GetBytes(e.Id.ToString())); w.Write(e.Lifetime.HasValue); if (e.Lifetime is { } h) { w.Write(h.Index); w.Write(h.Generation); } }
    private static GameplayEventEntity Identity(BinaryReader r)
    {
        string text = Encoding.ASCII.GetString(r.ReadBytes(36)); if (!EntityId.TryParse(text, out var id)) throw new GameException("NPC_SNAPSHOT_STATE");
        EcsEntityHandle? h = NavigationCodec.Boolean(r) ? new(r.ReadInt32(), r.ReadUInt32()) : null; var e = new GameplayEventEntity(id, h); e.Validate(); return e;
    }
    private void Outside() { if (thread != Environment.CurrentManagedThreadId) throw new GameException("NPC_THREAD"); }
}
