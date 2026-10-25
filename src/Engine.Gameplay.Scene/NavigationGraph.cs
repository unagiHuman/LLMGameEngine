using System.Collections.ObjectModel;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Gameplay.Scene;

public readonly record struct NavigationNode(PhysicsVector3 Position, bool Walkable = true);
public readonly record struct NavigationEdge(int From, int To, long CostRaw);
public enum NavigationPathStatus { Complete, Unreachable, BudgetExceeded, InvalidEndpoint }
public sealed record NavigationPath(NavigationPathStatus Status, ReadOnlyCollection<int> Nodes, long CostRaw, int Expanded);

/// <summary>Immutable bounded XZ grid or directed waypoint graph. CostRaw is a positive authoring cost, independent of travel speed.</summary>
public sealed class NavigationGraph
{
    public const int MaximumNodes = 4096, MaximumEdges = 32768;
    private readonly NavigationNode[] nodes;
    private readonly NavigationEdge[][] adjacency;
    private readonly int gridWidth;
    private readonly long minimumCost;
    public ReadOnlyCollection<NavigationNode> Nodes { get; }
    public ReadOnlyCollection<NavigationEdge> Edges { get; }
    public string ContentSha256 { get; }
    public NavigationGraph(IEnumerable<NavigationNode> nodes, IEnumerable<NavigationEdge> edges) : this(nodes, edges, 0) { }
    private NavigationGraph(IEnumerable<NavigationNode> input, IEnumerable<NavigationEdge> edges, int width)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(edges);
        nodes = input.Take(MaximumNodes + 1).ToArray();
        var links = edges.Take(MaximumEdges + 1).OrderBy(e => e.From).ThenBy(e => e.To).ToArray();
        if (nodes.Length is 0 or > MaximumNodes || links.Length > MaximumEdges) throw new GameException("NAV_GRAPH_CAPACITY");
        foreach (var n in nodes) NavigationMath.Point(n.Position);
        var seen = new HashSet<(int, int)>();
        foreach (var e in links)
        {
            if (e.From < 0 || e.From >= nodes.Length || e.To < 0 || e.To >= nodes.Length || e.From == e.To || e.CostRaw is < 1 or > 4_398_046_511_104L
                || !nodes[e.From].Walkable || !nodes[e.To].Walkable || nodes[e.From].Position == nodes[e.To].Position || !seen.Add((e.From, e.To))) throw new GameException("NAV_EDGE");
        }
        Nodes = Array.AsReadOnly(nodes); Edges = Array.AsReadOnly(links); gridWidth = width;
        minimumCost = links.Length == 0 ? 0 : links.Min(e => e.CostRaw);
        var grouped = links.GroupBy(e => e.From).ToDictionary(g => g.Key, g => g.ToArray());
        adjacency = Enumerable.Range(0, nodes.Length).Select(i => grouped.GetValueOrDefault(i) ?? []).ToArray();
        ContentSha256 = NavigationCodec.Fingerprint(w =>
        {
            w.Write(width); w.Write(nodes.Length); foreach (var n in nodes) { NavigationCodec.Point(w, n.Position); w.Write(n.Walkable); }
            w.Write(links.Length); foreach (var e in links) { w.Write(e.From); w.Write(e.To); w.Write(e.CostRaw); }
        });
    }
    /// <summary>Cell IDs are z*width+x. Explicit costs are positive entry costs, including blocked cells. No diagonal corner cutting.</summary>
    public static NavigationGraph Grid(int width, int height, Fix64 cellSize, PhysicsVector3 origin = default,
        IEnumerable<int>? blocked = null, IReadOnlyList<long>? entryCostsRaw = null)
    {
        if (width < 1 || height < 1 || width > MaximumNodes || height > MaximumNodes || (long)width * height > MaximumNodes || cellSize.Raw < Fix64.Scale / 16 || cellSize.Raw > 16 * Fix64.Scale) throw new GameException("NAV_GRID");
        NavigationMath.Point(origin); int count = width * height;
        var blockedIds = (blocked ?? []).Take(MaximumNodes + 1).ToArray();
        if (blockedIds.Length > MaximumNodes || blockedIds.Any(i => i < 0 || i >= count) || blockedIds.Distinct().Count() != blockedIds.Length) throw new GameException("NAV_GRID_BLOCKED");
        var costs = entryCostsRaw?.ToArray() ?? Enumerable.Repeat(cellSize.Raw, count).ToArray();
        if (costs.Length != count || costs.Any(c => c is < 1 or > 4_398_046_511_104L)) throw new GameException("NAV_GRID_COST");
        var denied = blockedIds.ToHashSet(); var points = new NavigationNode[count]; var links = new List<NavigationEdge>();
        for (int z = 0; z < height; z++) for (int x = 0; x < width; x++)
            points[z * width + x] = new(new(checked(origin.XRaw + x * cellSize.Raw), origin.YRaw, checked(origin.ZRaw + z * cellSize.Raw)), !denied.Contains(z * width + x));
        for (int i = 0; i < count; i++) if (points[i].Walkable)
        {
            int x = i % width, z = i / width;
            Add(x - 1, z); Add(x + 1, z); Add(x, z - 1); Add(x, z + 1);
            void Add(int a, int b) { if (a >= 0 && a < width && b >= 0 && b < height && points[b * width + a].Walkable) links.Add(new(i, b * width + a, costs[b * width + a])); }
        }
        return new(points, links, width);
    }
    public NavigationPath FindPath(int start, int goal, int maximumExpanded = MaximumNodes)
    {
        if (maximumExpanded is < 1 or > MaximumNodes) throw new GameException("NAV_SEARCH_BUDGET");
        NavigationPath Result(NavigationPathStatus s, int expanded = 0) => new(s, Array.AsReadOnly(Array.Empty<int>()), 0, expanded);
        if (!Walkable(start) || !Walkable(goal)) return Result(NavigationPathStatus.InvalidEndpoint);
        var cost = Enumerable.Repeat(long.MaxValue, nodes.Length).ToArray(); var parent = Enumerable.Repeat(-1, nodes.Length).ToArray(); var closed = new bool[nodes.Length];
        var queue = new PriorityQueue<(int Id, long Cost), (long F, long H, int Id)>(); cost[start] = 0; Put(start, 0); int expanded = 0;
        while (queue.TryDequeue(out var item, out _))
        {
            int id = item.Id; if (closed[id] || cost[id] != item.Cost) continue;
            if (id == goal)
            {
                var path = new List<int>(); for (int at = goal; at != -1; at = parent[at]) path.Add(at); path.Reverse();
                return new(NavigationPathStatus.Complete, path.AsReadOnly(), cost[goal], expanded);
            }
            if (expanded == maximumExpanded) return Result(NavigationPathStatus.BudgetExceeded, expanded);
            closed[id] = true; expanded++;
            foreach (var e in adjacency[id]) if (!closed[e.To])
            {
                long next = checked(cost[id] + e.CostRaw); if (next >= cost[e.To]) continue;
                cost[e.To] = next; parent[e.To] = id; Put(e.To, next);
            }
        }
        return Result(NavigationPathStatus.Unreachable, expanded);
        void Put(int id, long value)
        {
            long h = gridWidth == 0 ? 0 : checked((Math.Abs(id % gridWidth - goal % gridWidth) + Math.Abs(id / gridWidth - goal / gridWidth)) * minimumCost);
            queue.Enqueue((id, value), (checked(value + h), h, id));
        }
    }
    public int NearestNode(PhysicsVector3 point)
    {
        NavigationMath.Point(point); int result = -1; Int128 distance = Int128.MaxValue;
        for (int i = 0; i < nodes.Length; i++) if (nodes[i].Walkable) { var d = NavigationMath.DistanceSquared(nodes[i].Position, point); if (d < distance) { distance = d; result = i; } }
        return result;
    }
    public int FarthestReachableNode(int start, PhysicsVector3 threat)
    {
        NavigationMath.Point(threat); if (!Walkable(start)) throw new GameException("NAV_NODE");
        var queue = new Queue<int>(); var seen = new bool[nodes.Length]; queue.Enqueue(start); seen[start] = true; int best = start;
        while (queue.TryDequeue(out int id))
        {
            var a = NavigationMath.DistanceSquared(nodes[id].Position, threat); var b = NavigationMath.DistanceSquared(nodes[best].Position, threat);
            if (a > b || a == b && id < best) best = id;
            foreach (var e in adjacency[id]) if (!seen[e.To]) { seen[e.To] = true; queue.Enqueue(e.To); }
        }
        return best;
    }
    internal bool Walkable(int id) => id >= 0 && id < nodes.Length && nodes[id].Walkable;
    internal bool Linked(int a, int b) => Walkable(a) && adjacency[a].Any(e => e.To == b);
}

internal static class NavigationMath
{
    internal static void Point(PhysicsVector3 p)
    { const long bound = 1024L * Fix64.Scale; if (p.XRaw < -bound || p.XRaw > bound || p.YRaw < -bound || p.YRaw > bound || p.ZRaw < -bound || p.ZRaw > bound) throw new GameException("NAV_POSITION"); }
    internal static Int128 DistanceSquared(PhysicsVector3 a, PhysicsVector3 b)
    { var d = a - b; return (Int128)d.XRaw * d.XRaw + (Int128)d.YRaw * d.YRaw + (Int128)d.ZRaw * d.ZRaw; }
    internal static void Step(Fix64 dt) { if (dt.Raw < 0 || dt.Raw > Fix64.Scale / 4) throw new GameException("NAV_STEP"); }
}
