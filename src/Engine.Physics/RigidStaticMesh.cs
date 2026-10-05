using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public readonly record struct RigidMeshTriangle(uint Id, PhysicsVector3 A, PhysicsVector3 B, PhysicsVector3 C);
public enum RigidMeshSidedness : uint { TwoSided = 0, FrontOnly = 1 }
public readonly record struct RigidStaticMeshCollider(uint Id, RigidStaticMesh Mesh, PhysicsVector3 Position);

/// <summary>Owned, canonical, quantized static triangles and a deterministic median BVH.</summary>
public sealed class RigidStaticMesh : IEquatable<RigidStaticMesh>
{
    public const string ContractId = "physics-staticmesh-grid65536-altitudegrid-cyclic-bvhmedian4-seams-patches-v1";
    public const int MaximumTriangles = 1024, MaximumSnapshotBytes = 84 + 76 * MaximumTriangles;
    public const long GridRaw = Fix64.Scale / 65536, CoordinateLimitRaw = 64 * Fix64.Scale;
    private static readonly byte[] Fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|" + PhysicsMath.ContractId));
    private readonly RigidMeshTriangle[] _triangles;
    private readonly PhysicsAabb[] _triangleBounds;
    private readonly Node[] _nodes;
    private readonly int[] _leafOrder;
    private readonly bool[] _internalEdges;
    private readonly int[] _triangleGroups;
    private readonly int[][] _patches;
    private readonly byte[] _bytes;
    private readonly byte[] _assetDigest;
    private readonly record struct Node(PhysicsAabb Bounds, int Left, int Right, int Start, int Count);
    private readonly record struct EdgeKey(PhysicsVector3 First, PhysicsVector3 Second);
    private readonly record struct EdgeReference(int Triangle, int Edge, PhysicsVector3 Start, PhysicsVector3 End);

    public RigidMeshSidedness Sidedness { get; }
    public RigidMeshTriangle[] Triangles => (RigidMeshTriangle[])_triangles.Clone();
    public PhysicsAabb Bounds { get; }
    public int BvhNodeCount => _nodes.Length;
    public string AssetHash => Convert.ToHexStringLower(_assetDigest);
    internal ReadOnlySpan<RigidMeshTriangle> TriangleSpan => _triangles;

    private RigidStaticMesh(RigidMeshTriangle[] triangles, RigidMeshSidedness sidedness)
    {
        _triangles = triangles; Sidedness = sidedness;
        _triangleBounds = triangles.Select(TriangleBounds).ToArray();
        _leafOrder = Enumerable.Range(0, triangles.Length).ToArray();
        var nodes = new List<Node>();
        int Build(int start, int count)
        {
            var bounds = _triangleBounds[_leafOrder[start]];
            for (int i = 1; i < count; i++) bounds = RigidShapeGeometry.Union(bounds, _triangleBounds[_leafOrder[start + i]]);
            int index = nodes.Count; nodes.Add(default);
            if (count <= 4) { nodes[index] = new(bounds, -1, -1, start, count); return index; }
            long[] minimum = [long.MaxValue, long.MaxValue, long.MaxValue], maximum = [long.MinValue, long.MinValue, long.MinValue];
            for (int i = 0; i < count; i++) for (int axis = 0; axis < 3; axis++)
            {
                long value = CentroidSum(_triangles[_leafOrder[start + i]], axis);
                minimum[axis] = Math.Min(minimum[axis], value); maximum[axis] = Math.Max(maximum[axis], value);
            }
            int selected = 0;
            for (int axis = 1; axis < 3; axis++) if (maximum[axis] - minimum[axis] > maximum[selected] - minimum[selected]) selected = axis;
            Array.Sort(_leafOrder, start, count, Comparer<int>.Create((a, b) =>
            {
                int comparison = CentroidSum(_triangles[a], selected).CompareTo(CentroidSum(_triangles[b], selected));
                return comparison != 0 ? comparison : _triangles[a].Id.CompareTo(_triangles[b].Id);
            }));
            int leftCount = count / 2, left = Build(start, leftCount), right = Build(start + leftCount, count - leftCount);
            nodes[index] = new(bounds, left, right, 0, 0); return index;
        }
        Build(0, triangles.Length); _nodes = nodes.ToArray(); Bounds = _nodes[0].Bounds;
        (_internalEdges, _triangleGroups, _patches) = BuildInternalEdges(triangles);
        _bytes = Encode(); _assetDigest = SHA256.HashData(_bytes);
    }

    public static RigidStaticMesh Cook(IEnumerable<RigidMeshTriangle> triangles, RigidMeshSidedness sidedness = RigidMeshSidedness.TwoSided)
    {
        ArgumentNullException.ThrowIfNull(triangles);
        if (sidedness is not RigidMeshSidedness.TwoSided and not RigidMeshSidedness.FrontOnly) throw new RigidBodyException("MESH_SIDEDNESS");
        var input = triangles.Take(MaximumTriangles + 1).OrderBy(t => t.Id).ToArray();
        if (input.Length is 0 or > MaximumTriangles) throw new RigidBodyException("MESH_TRIANGLE_COUNT");
        uint previous = 0;
        for (int i = 0; i < input.Length; i++)
        {
            var t = input[i];
            if (t.Id <= previous) throw new RigidBodyException("MESH_TRIANGLE_ID"); previous = t.Id;
            t = new(t.Id, Quantize(t.A), Quantize(t.B), Quantize(t.C));
            // Cyclic shifts preserve winding, while authored vertex starting order
            // does not affect an otherwise identical cooked asset.
            if (Compare(t.B, t.A) < 0 && Compare(t.B, t.C) <= 0) t = new(t.Id, t.B, t.C, t.A);
            else if (Compare(t.C, t.A) < 0 && Compare(t.C, t.B) < 0) t = new(t.Id, t.C, t.A, t.B);
            var ab = t.B - t.A; var ac = t.C - t.A; var bc = t.C - t.B;
            var cross = Cross(ab, ac); BigInteger square = cross.X * cross.X + cross.Y * cross.Y + cross.Z * cross.Z;
            BigInteger largest = BigInteger.Max(ExactDot(ab, ab), BigInteger.Max(ExactDot(ac, ac), ExactDot(bc, bc)));
            if (largest.IsZero || square.IsZero || square < largest * GridRaw * GridRaw) throw new RigidBodyException("MESH_TRIANGLE_DEGENERATE");
            input[i] = t;
        }
        return new(input, sidedness);
    }

    public RigidMeshTriangle GetTriangle(uint id)
    {
        int index = IndexOf(id); if (index < 0) throw new RigidBodyException("MESH_TRIANGLE_ID"); return _triangles[index];
    }
    private int IndexOf(uint id)
    {
        int lo = 0, hi = _triangles.Length - 1;
        while (lo <= hi) { int middle = (lo + hi) / 2; uint found = _triangles[middle].Id; if (found == id) return middle; if (found < id) lo = middle + 1; else hi = middle - 1; }
        return -1;
    }
    internal bool InternalEdge(uint id, int edge) => _internalEdges[checked(3 * IndexOf(id) + edge)];
    internal int CoplanarPatchId(uint id) => _triangleGroups[IndexOf(id)];
    internal RigidMeshTriangle[] CoplanarPatch(uint id) => _patches[CoplanarPatchId(id)].Select(i => _triangles[i]).ToArray();
    public uint[] CandidateTriangleIds(PhysicsAabb localBounds)
    {
        if (localBounds.Min.XRaw > localBounds.Max.XRaw || localBounds.Min.YRaw > localBounds.Max.YRaw || localBounds.Min.ZRaw > localBounds.Max.ZRaw)
            throw new RigidBodyException("MESH_QUERY_BOUNDS");
        var result = new List<uint>(); var stack = new Stack<int>(); stack.Push(0);
        while (stack.Count != 0)
        {
            var node = _nodes[stack.Pop()]; if (!Overlap(node.Bounds, localBounds)) continue;
            if (node.Count != 0)
            {
                for (int i = 0; i < node.Count; i++) { int triangle = _leafOrder[node.Start + i]; if (Overlap(_triangleBounds[triangle], localBounds)) result.Add(_triangles[triangle].Id); }
            }
            else { stack.Push(node.Right); stack.Push(node.Left); }
        }
        result.Sort(); return result.ToArray();
    }

    public byte[] Save() => (byte[])_bytes.Clone();
    private byte[] Encode()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("PHYMESH1"u8); writer.Write(1u); writer.Write(Fingerprint); writer.Write((uint)Sidedness); writer.Write(_triangles.Length);
        foreach (var t in _triangles) { writer.Write(t.Id); Write(writer, t.A); Write(writer, t.B); Write(writer, t.C); }
        writer.Flush(); var payload = stream.ToArray(); return [.. payload, .. SHA256.HashData(payload)];
    }
    public static RigidStaticMesh Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 160 || bytes.Length > MaximumSnapshotBytes) throw new RigidBodyException("MESH_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("MESH_SNAPSHOT_HASH");
        if (!bytes[..8].SequenceEqual("PHYMESH1"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != 1 || !bytes.Slice(12, 32).SequenceEqual(Fingerprint))
            throw new RigidBodyException("MESH_SNAPSHOT_FORMAT");
        uint sidedness = BinaryPrimitives.ReadUInt32LittleEndian(bytes[44..]), count = BinaryPrimitives.ReadUInt32LittleEndian(bytes[48..]);
        if (sidedness > 1 || count is 0 or > MaximumTriangles || bytes.Length != 84 + 76 * count) throw new RigidBodyException("MESH_SNAPSHOT_FORMAT");
        var triangles = new RigidMeshTriangle[(int)count]; int position = 52;
        for (int i = 0; i < triangles.Length; i++)
        {
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(bytes[position..]); position += 4;
            var a = Read(bytes, ref position); var b = Read(bytes, ref position); var c = Read(bytes, ref position); triangles[i] = new(id, a, b, c);
        }
        var mesh = Cook(triangles, (RigidMeshSidedness)sidedness);
        // Rebuild, not trust, all derived BVH/seam data. This comparison rejects
        // rehashed non-grid coordinates, cyclic order changes and unsorted IDs.
        if (!mesh._bytes.AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("MESH_SNAPSHOT_CANONICAL"); return mesh;
    }
    public bool Equals(RigidStaticMesh? other) => other is not null && Sidedness == other.Sidedness && _triangles.AsSpan().SequenceEqual(other._triangles);
    public override bool Equals(object? obj) => obj is RigidStaticMesh other && Equals(other);
    public override int GetHashCode() => BinaryPrimitives.ReadInt32LittleEndian(_assetDigest);

    private static PhysicsVector3 Quantize(PhysicsVector3 v)
    {
        long Q(long x) { if (x < -CoordinateLimitRaw || x > CoordinateLimitRaw) throw new RigidBodyException("MESH_COORDINATE"); return checked(RigidShapeGeometry.Round(x, GridRaw) * GridRaw); }
        return new(Q(v.XRaw), Q(v.YRaw), Q(v.ZRaw));
    }
    internal static PhysicsAabb TriangleBounds(RigidMeshTriangle t) => new(
        new(Math.Min(t.A.XRaw, Math.Min(t.B.XRaw, t.C.XRaw)), Math.Min(t.A.YRaw, Math.Min(t.B.YRaw, t.C.YRaw)), Math.Min(t.A.ZRaw, Math.Min(t.B.ZRaw, t.C.ZRaw))),
        new(Math.Max(t.A.XRaw, Math.Max(t.B.XRaw, t.C.XRaw)), Math.Max(t.A.YRaw, Math.Max(t.B.YRaw, t.C.YRaw)), Math.Max(t.A.ZRaw, Math.Max(t.B.ZRaw, t.C.ZRaw))));
    private static long CentroidSum(RigidMeshTriangle t, int axis) => Component(t.A, axis) + Component(t.B, axis) + Component(t.C, axis);
    internal static bool Overlap(PhysicsAabb a, PhysicsAabb b) => a.Min.XRaw <= b.Max.XRaw && b.Min.XRaw <= a.Max.XRaw
        && a.Min.YRaw <= b.Max.YRaw && b.Min.YRaw <= a.Max.YRaw && a.Min.ZRaw <= b.Max.ZRaw && b.Min.ZRaw <= a.Max.ZRaw;
    internal static int Compare(PhysicsVector3 a, PhysicsVector3 b) { int x = a.XRaw.CompareTo(b.XRaw); if (x != 0) return x; int y = a.YRaw.CompareTo(b.YRaw); return y != 0 ? y : a.ZRaw.CompareTo(b.ZRaw); }
    internal static long Component(PhysicsVector3 v, int axis) => axis switch { 0 => v.XRaw, 1 => v.YRaw, _ => v.ZRaw };
    internal static BigInteger ExactDot(PhysicsVector3 a, PhysicsVector3 b) => (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw + (BigInteger)a.ZRaw * b.ZRaw;
    internal static (BigInteger X, BigInteger Y, BigInteger Z) Cross(PhysicsVector3 a, PhysicsVector3 b) =>
        ((BigInteger)a.YRaw * b.ZRaw - (BigInteger)a.ZRaw * b.YRaw, (BigInteger)a.ZRaw * b.XRaw - (BigInteger)a.XRaw * b.ZRaw, (BigInteger)a.XRaw * b.YRaw - (BigInteger)a.YRaw * b.XRaw);
    private static (bool[] Edges, int[] Groups, int[][] Patches) BuildInternalEdges(RigidMeshTriangle[] triangles)
    {
        var edges = new Dictionary<EdgeKey, List<EdgeReference>>();
        for (int i = 0; i < triangles.Length; i++)
        {
            var t = triangles[i]; PhysicsVector3[] points = [t.A, t.B, t.C];
            for (int edge = 0; edge < 3; edge++)
            {
                var a = points[edge]; var b = points[(edge + 1) % 3]; var key = Compare(a, b) < 0 ? new EdgeKey(a, b) : new EdgeKey(b, a);
                if (!edges.TryGetValue(key, out var list)) edges.Add(key, list = []); list.Add(new(i, edge, a, b));
            }
        }
        var result = new bool[3 * triangles.Length]; var parents = Enumerable.Range(0, triangles.Length).ToArray();
        int Find(int i) { while (parents[i] != i) { parents[i] = parents[parents[i]]; i = parents[i]; } return i; }
        foreach (var pair in edges.Values)
        {
            if (pair.Count != 2 || pair[0].Start != pair[1].End || pair[0].End != pair[1].Start) continue;
            var a = triangles[pair[0].Triangle]; var b = triangles[pair[1].Triangle]; var n = Cross(a.B - a.A, a.C - a.A); var m = Cross(b.B - b.A, b.C - b.A);
            if (n.Y * m.Z != n.Z * m.Y || n.Z * m.X != n.X * m.Z || n.X * m.Y != n.Y * m.X || n.X * m.X + n.Y * m.Y + n.Z * m.Z <= 0) continue;
            result[3 * pair[0].Triangle + pair[0].Edge] = result[3 * pair[1].Triangle + pair[1].Edge] = true;
            int first = Find(pair[0].Triangle), second = Find(pair[1].Triangle); parents[Math.Max(first, second)] = Math.Min(first, second);
        }
        var groups = new int[triangles.Length]; var roots = new SortedDictionary<int, List<int>>();
        for (int i = 0; i < triangles.Length; i++) { int root = Find(i); if (!roots.TryGetValue(root, out var list)) roots.Add(root, list = []); list.Add(i); }
        var patches = roots.Values.Select(v => v.ToArray()).ToArray();
        for (int patch = 0; patch < patches.Length; patch++) foreach (int triangle in patches[patch]) groups[triangle] = patch;
        return (result, groups, patches);
    }
    private static void Write(BinaryWriter writer, PhysicsVector3 v) { writer.Write(v.XRaw); writer.Write(v.YRaw); writer.Write(v.ZRaw); }
    private static PhysicsVector3 Read(ReadOnlySpan<byte> bytes, ref int position)
    {
        long x = BinaryPrimitives.ReadInt64LittleEndian(bytes[position..]), y = BinaryPrimitives.ReadInt64LittleEndian(bytes[(position + 8)..]), z = BinaryPrimitives.ReadInt64LittleEndian(bytes[(position + 16)..]); position += 24; return new(x, y, z);
    }
}
