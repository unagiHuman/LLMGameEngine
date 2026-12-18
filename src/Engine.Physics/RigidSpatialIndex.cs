using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

internal readonly record struct RigidSpatialStatistics(int ChangedLeaves, int RebuiltTrees,
    int BranchTests, int LeafTests, int PairCount);

/// <summary>Derived body bounds, owned separately from authoritative numeric state.
/// Query traversal order never becomes contact or event order.</summary>
internal sealed class RigidSpatialIndex
{
    private const long Padding = Fix64.Scale / 8;
    private readonly Func<ContactBody, PhysicsAabb> _boundsProvider;
    private State _state = State.Empty;
    private bool _shared;
    internal RigidSpatialStatistics Statistics { get; private set; }

    internal RigidSpatialIndex(Func<ContactBody, PhysicsAabb>? boundsProvider = null)
        => _boundsProvider = boundsProvider ?? PhysicalBounds;
    private RigidSpatialIndex(RigidSpatialIndex source)
    {
        _boundsProvider = source._boundsProvider; _state = source._state;
        source._shared = true; _shared = true; Statistics = source.Statistics;
    }
    internal RigidSpatialIndex Fork() => new(this);

    private readonly record struct Witness(RigidBodyDefinition Definition, PhysicsVector3 Position,
        PhysicsQuaternion Orientation, RigidGeometry? Geometry, bool IsStatic, bool IsKinematic)
    {
        internal static Witness Of(ContactBody body) => new(body.State.Definition, body.State.Position,
            body.State.Orientation, body.Geometry, body.IsStatic, body.IsKinematic);
        internal bool Matches(ContactBody body) => Definition == body.State.Definition && Position == body.State.Position
            && Orientation == body.State.Orientation && ReferenceEquals(Geometry, body.Geometry)
            && IsStatic == body.IsStatic && IsKinematic == body.IsKinematic;
        internal bool Fixed => IsStatic && !IsKinematic;
    }
    private struct Node
    {
        internal PhysicsAabb Box;
        internal int Parent, Left, Right, Body;
        internal bool Leaf => Body >= 0;
    }
    private sealed class Tree(Node[] nodes, int[] leaves, int root, int count)
    {
        internal readonly Node[] Nodes = nodes;
        internal readonly int[] Leaves = leaves;
        internal readonly int Root = root, Count = count;
        internal int RefitsSinceBuild;
        internal Tree Copy() => new((Node[])Nodes.Clone(), Leaves, Root, Count) { RefitsSinceBuild = RefitsSinceBuild };
    }
    private sealed class State(Witness[] witnesses, PhysicsAabb[] tight, PhysicsAabb[] fat,
        Dictionary<uint, int> ids, Tree stationary, Tree moving)
    {
        internal static readonly State Empty = new([], [], [], [], new([], [], -1, 0), new([], [], -1, 0));
        internal readonly Witness[] Witnesses = witnesses;
        internal readonly PhysicsAabb[] Tight = tight, Fat = fat;
        internal readonly Dictionary<uint, int> Ids = ids;
        internal Tree Stationary = stationary, Moving = moving;
        internal State Copy() => new((Witness[])Witnesses.Clone(), (PhysicsAabb[])Tight.Clone(),
            (PhysicsAabb[])Fat.Clone(), Ids, Stationary.Copy(), Moving.Copy());
    }

    internal void Sync(ReadOnlySpan<ContactBody> bodies)
    {
        bool sameTopology = _state.Witnesses.Length == bodies.Length;
        for (int i = 0; sameTopology && i < bodies.Length; i++)
            sameTopology = _state.Witnesses[i].Definition.Id == bodies[i].State.Definition.Id
                && _state.Witnesses[i].Fixed == (bodies[i].IsStatic && !bodies[i].IsKinematic);
        if (!sameTopology)
        {
            _state = Build(bodies); _shared = false;
            Statistics = new(bodies.Length, 2, 0, 0, 0); return;
        }
        int changed = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (_state.Witnesses[i].Matches(bodies[i])) continue;
            // Evaluate the complete bounds before touching even this derived
            // candidate. The witness is independent of the caller's array.
            var tight = _boundsProvider(bodies[i]);
            if (_shared) { _state = _state.Copy(); _shared = false; }
            _state.Witnesses[i] = Witness.Of(bodies[i]); _state.Tight[i] = tight; changed++;
            if (Contains(_state.Fat[i], tight)) continue;
            _state.Fat[i] = Expand(tight);
            var tree = _state.Witnesses[i].Fixed ? _state.Stationary : _state.Moving;
            Refit(tree, tree.Leaves[i], _state.Fat[i]); tree.RefitsSinceBuild++;
        }
        int rebuilt = 0;
        // At most one deterministic rebuild of each tree per Sync. Small tight
        // movements inside a fat leaf never trigger ancestor work or rebuilding.
        if (NeedsRebuild(_state.Stationary)) { _state.Stationary = BuildTree(_state, fixedBodies: true); rebuilt++; }
        if (NeedsRebuild(_state.Moving)) { _state.Moving = BuildTree(_state, fixedBodies: false); rebuilt++; }
        Statistics = new(changed, rebuilt, 0, 0, 0);
    }
    private static bool NeedsRebuild(Tree tree) => tree.Count > 1
        && tree.RefitsSinceBuild >= Math.Max(64, tree.Count / 4);

    internal PhysicsAabb BoundsFor(uint id) => _state.Tight[_state.Ids[id]];
    internal CollisionPair[] Pairs(Func<uint, uint, bool>? allowed = null, bool includeStaticPairs = false)
        => PairsBounded(allowed, includeStaticPairs, int.MaxValue);
    internal CollisionPair[] PairsBounded(Func<uint, uint, bool>? allowed, bool includeStaticPairs, int capacity)
    {
        var pairs = new List<CollisionPair>(); var counts = new TraversalCounts();
        for (int source = 0; source < _state.Witnesses.Length; source++)
        {
            if (!includeStaticPairs && _state.Witnesses[source].IsStatic) continue;
            AddPairs(_state.Stationary, _state.Stationary.Root, source, includeStaticPairs, allowed, capacity, pairs, ref counts);
            AddPairs(_state.Moving, _state.Moving.Root, source, includeStaticPairs, allowed, capacity, pairs, ref counts);
        }
        var result = pairs.OrderBy(p => p.BodyA).ThenBy(p => p.BodyB).ToArray();
        Statistics = Statistics with { BranchTests = counts.Branches, LeafTests = counts.Leaves, PairCount = result.Length };
        return result;
    }
    internal uint[] Query(PhysicsAabb bounds)
    {
        var ids = new List<uint>(); var counts = new TraversalCounts();
        QueryTree(_state.Stationary, _state.Stationary.Root, bounds, ids, ref counts);
        QueryTree(_state.Moving, _state.Moving.Root, bounds, ids, ref counts);
        var result = ids.Order().ToArray();
        Statistics = Statistics with { BranchTests = counts.Branches, LeafTests = counts.Leaves, PairCount = result.Length };
        return result;
    }
    private struct TraversalCounts { internal int Branches, Leaves; }
    private void AddPairs(Tree tree, int nodeIndex, int source, bool includeStatic,
        Func<uint, uint, bool>? allowed, int capacity, List<CollisionPair> pairs, ref TraversalCounts counts)
    {
        if (nodeIndex < 0) return;
        var node = tree.Nodes[nodeIndex]; counts.Branches++;
        if (!Overlap(_state.Tight[source], node.Box)) return;
        if (!node.Leaf)
        {
            AddPairs(tree, node.Left, source, includeStatic, allowed, capacity, pairs, ref counts);
            AddPairs(tree, node.Right, source, includeStatic, allowed, capacity, pairs, ref counts); return;
        }
        int target = node.Body; if (target == source) return;
        var a = _state.Witnesses[source]; var b = _state.Witnesses[target];
        if (includeStatic ? a.Definition.Id >= b.Definition.Id : b.IsStatic ? false : a.Definition.Id >= b.Definition.Id) return;
        if (!includeStatic && a.IsStatic && b.IsStatic) return;
        counts.Leaves++;
        if (!Overlap(_state.Tight[source], _state.Tight[target])) return;
        uint x = Math.Min(a.Definition.Id, b.Definition.Id), y = Math.Max(a.Definition.Id, b.Definition.Id);
        if (allowed is null || allowed(x, y))
        {
            if (pairs.Count >= capacity) throw new RigidBodyException("WORLD_SCALE_CANDIDATE_COUNT");
            pairs.Add(new(x, y));
        }
    }
    private void QueryTree(Tree tree, int nodeIndex, PhysicsAabb bounds, List<uint> ids, ref TraversalCounts counts)
    {
        if (nodeIndex < 0) return;
        var node = tree.Nodes[nodeIndex]; counts.Branches++;
        if (!Overlap(bounds, node.Box)) return;
        if (!node.Leaf)
        { QueryTree(tree, node.Left, bounds, ids, ref counts); QueryTree(tree, node.Right, bounds, ids, ref counts); return; }
        counts.Leaves++;
        if (Overlap(bounds, _state.Tight[node.Body])) ids.Add(_state.Witnesses[node.Body].Definition.Id);
    }

    private State Build(ReadOnlySpan<ContactBody> bodies)
    {
        var witnesses = new Witness[bodies.Length]; var tight = new PhysicsAabb[bodies.Length];
        var fat = new PhysicsAabb[bodies.Length]; var ids = new Dictionary<uint, int>();
        for (int i = 0; i < bodies.Length; i++)
        {
            witnesses[i] = Witness.Of(bodies[i]); tight[i] = _boundsProvider(bodies[i]); fat[i] = Expand(tight[i]);
            ids.Add(bodies[i].State.Definition.Id, i);
        }
        var state = new State(witnesses, tight, fat, ids, new([], [], -1, 0), new([], [], -1, 0));
        state.Stationary = BuildTree(state, fixedBodies: true); state.Moving = BuildTree(state, fixedBodies: false);
        return state;
    }
    private static Tree BuildTree(State state, bool fixedBodies)
    {
        var ids = Enumerable.Range(0, state.Witnesses.Length).Where(i => state.Witnesses[i].Fixed == fixedBodies).ToArray();
        var nodes = new Node[Math.Max(0, ids.Length * 2 - 1)]; var leaves = new int[state.Witnesses.Length];
        Array.Fill(leaves, -1); int next = 0;
        int root = ids.Length == 0 ? -1 : BuildNode(state, ids, 0, ids.Length, -1, nodes, leaves, ref next);
        return new(nodes, leaves, root, ids.Length);
    }
    private static int BuildNode(State state, int[] ids, int start, int length, int parent,
        Node[] nodes, int[] leaves, ref int next)
    {
        int slot = next++;
        if (length == 1)
        {
            int body = ids[start]; nodes[slot] = new() { Box = state.Fat[body], Parent = parent, Left = -1, Right = -1, Body = body };
            leaves[body] = slot; return slot;
        }
        var box = state.Fat[ids[start]];
        for (int i = 1; i < length; i++) box = Union(box, state.Fat[ids[start + i]]);
        int axis = LongestAxis(box);
        int half = length / 2;
        Partition(state, ids.AsSpan(start, length), axis, half);
        int left = BuildNode(state, ids, start, half, slot, nodes, leaves, ref next);
        int right = BuildNode(state, ids, start + half, length - half, slot, nodes, leaves, ref next);
        nodes[slot] = new() { Box = Union(nodes[left].Box, nodes[right].Box), Parent = parent, Left = left, Right = right, Body = -1 };
        return slot;
    }
    // The two child sets (not their internal order) determine this node.
    // Center plus unique ID is a total order, so selecting the same median
    // gives exactly the old recursive tree, including coincident centers.
    private static void Partition(State state, Span<int> ids, int axis, int middle)
    {
        int budget = 2 * System.Numerics.BitOperations.Log2((uint)ids.Length);
        while (ids.Length > 1)
        {
            if (budget-- == 0)
            {
                ids.Sort(new CenterComparer(state, axis));
                return;
            }
            int pivot = ids[ids.Length / 2];
            int first = 0, last = ids.Length - 1;
            var order = new CenterComparer(state, axis);
            while (first <= last)
            {
                while (order.Compare(ids[first], pivot) < 0) first++;
                while (order.Compare(ids[last], pivot) > 0) last--;
                if (first > last) break;
                (ids[first], ids[last]) = (ids[last], ids[first]);
                first++; last--;
            }
            if (middle >= last + 1 && middle <= first) return;
            if (middle < last + 1) ids = ids[..(last + 1)];
            else { ids = ids[first..]; middle -= first; }
        }
    }

    private readonly struct CenterComparer(State state, int axis) : IComparer<int>
    {
        public int Compare(int a, int b)
        {
            int order = Center(state.Fat[a], axis).CompareTo(Center(state.Fat[b], axis));
            return order != 0 ? order : state.Witnesses[a].Definition.Id.CompareTo(state.Witnesses[b].Definition.Id);
        }
    }

    private static void Refit(Tree tree, int leaf, PhysicsAabb bounds)
    {
        tree.Nodes[leaf].Box = bounds; int parent = tree.Nodes[leaf].Parent;
        while (parent >= 0)
        {
            var node = tree.Nodes[parent]; var box = Union(tree.Nodes[node.Left].Box, tree.Nodes[node.Right].Box);
            if (box == node.Box) break;
            tree.Nodes[parent].Box = box; parent = node.Parent;
        }
    }
    private static PhysicsAabb PhysicalBounds(ContactBody body) => body.Geometry is null
        ? RigidCollision.Bounds(body.State) : RigidShapeCollision.Bounds(body);
    internal static bool Overlap(PhysicsAabb a, PhysicsAabb b) => a.Min.XRaw <= b.Max.XRaw && b.Min.XRaw <= a.Max.XRaw
        && a.Min.YRaw <= b.Max.YRaw && b.Min.YRaw <= a.Max.YRaw && a.Min.ZRaw <= b.Max.ZRaw && b.Min.ZRaw <= a.Max.ZRaw;
    private static bool Contains(PhysicsAabb outer, PhysicsAabb inner) => outer.Min.XRaw <= inner.Min.XRaw && outer.Max.XRaw >= inner.Max.XRaw
        && outer.Min.YRaw <= inner.Min.YRaw && outer.Max.YRaw >= inner.Max.YRaw && outer.Min.ZRaw <= inner.Min.ZRaw && outer.Max.ZRaw >= inner.Max.ZRaw;
    private static PhysicsAabb Union(PhysicsAabb a, PhysicsAabb b) => new(
        new(Math.Min(a.Min.XRaw, b.Min.XRaw), Math.Min(a.Min.YRaw, b.Min.YRaw), Math.Min(a.Min.ZRaw, b.Min.ZRaw)),
        new(Math.Max(a.Max.XRaw, b.Max.XRaw), Math.Max(a.Max.YRaw, b.Max.YRaw), Math.Max(a.Max.ZRaw, b.Max.ZRaw)));
    private static PhysicsAabb Expand(PhysicsAabb box) => new(
        new(Padded(box.Min.XRaw, -Padding), Padded(box.Min.YRaw, -Padding), Padded(box.Min.ZRaw, -Padding)),
        new(Padded(box.Max.XRaw, Padding), Padded(box.Max.YRaw, Padding), Padded(box.Max.ZRaw, Padding)));
    private static long Padded(long value, long amount) => (long)Int128.Clamp((Int128)value + amount, long.MinValue, long.MaxValue);
    private static int LongestAxis(PhysicsAabb box)
    {
        Int128 x = (Int128)box.Max.XRaw - box.Min.XRaw, y = (Int128)box.Max.YRaw - box.Min.YRaw, z = (Int128)box.Max.ZRaw - box.Min.ZRaw;
        return y > x && y >= z ? 1 : z > x && z > y ? 2 : 0;
    }
    private static Int128 Center(PhysicsAabb box, int axis) => axis == 0 ? (Int128)box.Min.XRaw + box.Max.XRaw
        : axis == 1 ? (Int128)box.Min.YRaw + box.Max.YRaw : (Int128)box.Min.ZRaw + box.Max.ZRaw;
}

public sealed partial class RigidDynamicsWorld
{
    // Only ContactsForAcceptedTopology uses this index. Its input has
    // already passed current canonical body validation before every Sync.
    private RigidSpatialIndex _physicalBodyIndex = new(static body => body.Geometry is null
        ? RigidCollision.BoundsValidated(body.State) : RigidShapeCollision.Bounds(body));
}
