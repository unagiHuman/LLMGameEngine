using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Gameplay.Scene;

/// <summary>Single-writer kinematic path follower. It does not drive or solve a physics character.</summary>
public sealed class NavigationAgent
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    private int[] route;
    private int cursor;
    private long progress;
    private bool paused;
    private readonly Fix64 speed;
    public NavigationGraph Graph { get; }
    public Fix64 Speed => speed;
    public bool Paused { get { Outside(); return paused; } }
    public bool Arrived { get { Outside(); return cursor == route.Length - 1; } }
    public int CurrentNode { get { Outside(); return route[cursor]; } }
    public int PlanningNode { get { Outside(); return progress == 0 ? route[cursor] : route[cursor + 1]; } }
    public int Destination { get { Outside(); return route[^1]; } }
    public ReadOnlyCollection<int> Route { get { Outside(); return Array.AsReadOnly(route.ToArray()); } }
    public PhysicsVector3 Position
    {
        get
        {
            Outside(); var a = Graph.Nodes[route[cursor]].Position; if (Arrived || progress == 0) return a;
            var delta = Graph.Nodes[route[cursor + 1]].Position - a; long length = delta.LengthRaw();
            return a + new PhysicsVector3(Part(delta.XRaw), Part(delta.YRaw), Part(delta.ZRaw));
            long Part(long v) => checked((long)((Int128)v * progress / length));
        }
    }
    public NavigationAgent(NavigationGraph graph, int start, Fix64 speed)
    {
        ArgumentNullException.ThrowIfNull(graph); if (!graph.Walkable(start)) throw new GameException("NAV_NODE");
        if (speed.Raw < 0 || speed.Raw > 32 * Fix64.Scale) throw new GameException("NAV_SPEED");
        Graph = graph; this.speed = speed; route = [start];
    }
    /// <summary>Failure retains route, progress and pause. A successful command preserves an in-flight edge.</summary>
    public NavigationPath MoveTo(int goal, int maximumExpanded = NavigationGraph.MaximumNodes)
    {
        Outside(); var path = Graph.FindPath(PlanningNode, goal, maximumExpanded);
        if (path.Status != NavigationPathStatus.Complete) return path;
        route = progress == 0 ? path.Nodes.ToArray() : new[] { route[cursor] }.Concat(path.Nodes).ToArray(); cursor = 0; paused = false; return path;
    }
    public void Pause() { Outside(); paused = true; }
    public void Resume() { Outside(); paused = false; }
    public void Advance(Fix64 seconds)
    {
        Outside(); NavigationMath.Step(seconds); if (paused || Arrived) return;
        long remaining = checked((long)((Int128)speed.Raw * seconds.Raw / Fix64.Scale)), nextProgress = progress; int nextCursor = cursor;
        while (remaining > 0 && nextCursor < route.Length - 1)
        {
            long length = (Graph.Nodes[route[nextCursor + 1]].Position - Graph.Nodes[route[nextCursor]].Position).LengthRaw();
            long travel = Math.Min(remaining, length - nextProgress); nextProgress += travel; remaining -= travel;
            if (nextProgress == length) { nextCursor++; nextProgress = 0; }
        }
        cursor = nextCursor; progress = nextProgress;
    }
    public byte[] Save()
    {
        Outside(); return NavigationCodec.Save("NAVAG001", Graph.ContentSha256, w =>
        { w.Write(speed.Raw); w.Write(paused); w.Write(cursor); w.Write(progress); w.Write(route.Length); foreach (int id in route) w.Write(id); });
    }
    public void Restore(ReadOnlySpan<byte> snapshot)
    {
        try { RestoreCore(snapshot); }
        catch (EndOfStreamException) { throw new GameException("NAV_SNAPSHOT_STATE"); }
    }
    private void RestoreCore(ReadOnlySpan<byte> snapshot)
    {
        Outside(); using var reader = NavigationCodec.Open(snapshot, "NAVAG001", Graph.ContentSha256);
        long s = reader.ReadInt64(); bool p = NavigationCodec.Boolean(reader); int at = reader.ReadInt32(); long along = reader.ReadInt64(); int count = reader.ReadInt32();
        if (s != speed.Raw || count is < 1 or > NavigationGraph.MaximumNodes + 1 || at < 0 || at >= count || along < 0) throw new GameException("NAV_SNAPSHOT_STATE");
        var candidate = new int[count]; for (int i = 0; i < count; i++) candidate[i] = reader.ReadInt32();
        NavigationCodec.End(reader);
        if (candidate.Any(i => !Graph.Walkable(i)) || Enumerable.Range(1, count - 1).Any(i => !Graph.Linked(candidate[i - 1], candidate[i]))
            || at == count - 1 && along != 0 || at < count - 1 && along >= (Graph.Nodes[candidate[at + 1]].Position - Graph.Nodes[candidate[at]].Position).LengthRaw()) throw new GameException("NAV_SNAPSHOT_STATE");
        route = candidate; cursor = at; progress = along; paused = p;
    }
    internal NavigationAgent Copy()
    { Outside(); return new(Graph, route[cursor], speed) { route = route.ToArray(), cursor = cursor, progress = progress, paused = paused }; }
    private void Outside() { if (thread != Environment.CurrentManagedThreadId) throw new GameException("NAV_THREAD"); }
}

internal static class NavigationCodec
{
    internal const int MaximumBytes = 262144;
    internal static string Fingerprint(Action<BinaryWriter> write)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); write(w); w.Flush(); return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray())); }
    internal static byte[] Save(string magic, string definition, Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        w.Write(Encoding.ASCII.GetBytes(magic)); w.Write(Convert.FromHexString(definition)); write(w); w.Flush();
        byte[] payload = stream.ToArray(); if (payload.Length + 32 > MaximumBytes) throw new GameException("NAV_SNAPSHOT_CAPACITY");
        return payload.Concat(SHA256.HashData(payload)).ToArray();
    }
    internal static BinaryReader Open(ReadOnlySpan<byte> bytes, string magic, string definition)
    {
        if (bytes.Length < 72 || bytes.Length > MaximumBytes || !bytes[..8].SequenceEqual(Encoding.ASCII.GetBytes(magic)) || !bytes.Slice(8, 32).SequenceEqual(Convert.FromHexString(definition))
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("NAV_SNAPSHOT");
        // Every read below is bounded by the authenticated payload. Truncation is a format error, never a partial commit.
        var reader = new BinaryReader(new MemoryStream(bytes[..^32].ToArray(), false), Encoding.UTF8); reader.BaseStream.Position = 40; return reader;
    }
    internal static void End(BinaryReader r) { if (r.BaseStream.Position != r.BaseStream.Length) throw new GameException("NAV_SNAPSHOT_STATE"); }
    internal static bool Boolean(BinaryReader r) => r.ReadByte() switch { 0 => false, 1 => true, _ => throw new GameException("NAV_SNAPSHOT_STATE") };
    internal static void Point(BinaryWriter w, PhysicsVector3 p) { w.Write(p.XRaw); w.Write(p.YRaw); w.Write(p.ZRaw); }
    internal static PhysicsVector3 Point(BinaryReader r) { var p = new PhysicsVector3(r.ReadInt64(), r.ReadInt64(), r.ReadInt64()); NavigationMath.Point(p); return p; }
}
