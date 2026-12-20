using System.Globalization;

namespace Engine.Physics.SoftStep;

/// <summary>
/// J24d: static triangle geometry, shared by any number of meshes (<see cref="SoftMesh"/>): a triangle mesh
/// (<see cref="CreateTrimesh"/>, both sides solid) or a height field (<see cref="CreateHeightfield"/>, solid below its
/// surface). Only static: a mesh never moves (bodies collide with it as with a plane). <c>Create*</c> checks the input and
/// stops with a code naming the problem:
/// <list type="bullet">
/// <item>SOFT_MESH_VERTEX_COUNT: 3..<see cref="MaxVertices"/> vertices (a height field: 2..<see cref="MaxSide"/> points per
/// side). The limits keep the build of a mesh (its tree and its edge neighbours) under about a tenth of a second and its
/// memory under about 60 MB.</item>
/// <item>SOFT_MESH_TRIANGLE_COUNT: 1..<see cref="MaxTriangles"/> triangles (indices a multiple of three); a world holds at
/// most <see cref="SoftWorld.MaxMeshTriangles"/> triangles in all (each triangle pair key takes an id of a reserved range).</item>
/// <item>SOFT_MESH_INDEX: an index that is not a vertex.</item>
/// <item>SOFT_MESH_DEGENERATE: no triangle with an area (triangles without one are left out; their indices stay valid).</item>
/// <item>SOFT_SHAPE_RANGE: a coordinate or height outside ±<see cref="MaxCoordinate"/> m, an element size outside
/// 0.005..100 m; SOFT_INPUT_NOT_FINITE.</item>
/// </list>
/// A triangle mesh is solid on both sides: a body is pushed out to the side its centre is on, from a thin slab of
/// <see cref="TrimeshThickness"/> behind the triangle. A height field is a column below each triangle down to
/// <see cref="HeightfieldDepth"/> under its lowest point, pushed out upwards (or out of its outer walls). Contacts on an
/// edge or vertex between two triangles use the triangle's normal unless the edge is convex (the neighbour bends away) and
/// the direction lies between the two triangles' normals, so a body sliding over a flat or concave join does not catch on
/// it. Neighbours are found by vertex position (vertices at the same coordinates are one), so a mesh whose triangles each
/// have their own vertices (three.js non-indexed geometry) is joined as well.
/// </summary>
public sealed class SoftMeshShape
{
    /// <summary>Most vertices of a triangle mesh.</summary>
    public const int MaxVertices = 1 << 18;
    /// <summary>Most triangles of one mesh.</summary>
    public const int MaxTriangles = 1 << 18;
    /// <summary>Most points per side of a height field (its triangles are also at most <see cref="MaxTriangles"/>).</summary>
    public const int MaxSide = 4096;
    /// <summary>Largest coordinate or height (m).</summary>
    public const float MaxCoordinate = 100000f;
    /// <summary>Thickness of the slab behind a triangle of a triangle mesh (m).</summary>
    public const float TrimeshThickness = 0.1f;
    /// <summary>Depth of a height field's columns below its lowest point (m; at least the element size).</summary>
    public const float HeightfieldDepth = 1f;

    private readonly SoftVector3[] inputVertices;
    private readonly int[] inputIndices;
    private readonly float[] heights;

    /// <summary>True for a height field.</summary>
    public bool IsHeightfield { get; }
    /// <summary>Height field: points along x and along y; element size (m).</summary>
    public int SizeX { get; }
    /// <inheritdoc cref="SizeX"/>
    public int SizeY { get; }
    /// <inheritdoc cref="SizeX"/>
    public float ElementSize { get; }
    /// <summary>Vertices as given (a height field: its grid points).</summary>
    public int VertexCount => V.Length;
    /// <summary>Triangles with an area (the engine's triangles).</summary>
    public int TriangleCount => N.Length;
    /// <summary>Triangles as given (indices / 3; a height field: 2 per cell).</summary>
    public int InputTriangleCount { get; }
    /// <summary>Vertex <paramref name="i"/> (local frame).</summary>
    public SoftVector3 Vertex(int i) => V[i];
    /// <summary>Triangle mesh: the indices as given.</summary>
    public ReadOnlySpan<int> Indices => inputIndices;
    /// <summary>Height field: the heights as given, x-major (height of point (x, y) at x · SizeY + y).</summary>
    public ReadOnlySpan<float> Heights => heights;

    // Engine data (local frame): vertices; three vertex indices per triangle, counter-clockwise about its normal; the unit
    // normal; per triangle edge k (from vertex k to k + 1) the neighbour's normal turned to this triangle's side, or zero
    // for an outer (or shared by more than two triangles) edge.
    internal readonly SoftVector3[] V;
    internal readonly int[] T;
    internal readonly SoftVector3[] N;
    internal readonly SoftVector3[] Neighbour;
    internal readonly float Bottom;   // height field: local z of the columns' floor

    private SoftMeshShape(bool heightfield, SoftVector3[] v, int[] t, SoftVector3[] n, SoftVector3[] neighbour, float bottom,
        SoftVector3[] inputVertices, int[] inputIndices, float[] heights, int sizeX, int sizeY, float elementSize, int inputTriangles)
    {
        IsHeightfield = heightfield; V = v; T = t; N = n; Neighbour = neighbour; Bottom = bottom;
        this.inputVertices = inputVertices; this.inputIndices = inputIndices; this.heights = heights;
        SizeX = sizeX; SizeY = sizeY; ElementSize = elementSize; InputTriangleCount = inputTriangles;
    }

    /// <summary>A triangle mesh (cannon-es <c>Trimesh(vertices, indices)</c>): vertices and three indices per triangle. The
    /// arrays are copied.</summary>
    public static SoftMeshShape CreateTrimesh(ReadOnlySpan<SoftVector3> vertices, ReadOnlySpan<int> indices)
    {
        int nv = vertices.Length;
        if (nv < 3 || nv > MaxVertices)
            throw new SoftPhysicsException("SOFT_MESH_VERTEX_COUNT", $"a triangle mesh has 3..{MaxVertices} vertices (got {nv}).");
        if (indices.Length % 3 != 0 || indices.Length == 0 || indices.Length / 3 > MaxTriangles)
            throw new SoftPhysicsException("SOFT_MESH_TRIANGLE_COUNT", $"a triangle mesh has 1..{MaxTriangles} triangles, three indices each (got {indices.Length} indices).");
        for (int i = 0; i < nv; i++) CheckPoint(vertices[i], $"vertex {i}");
        for (int k = 0; k < indices.Length; k++)
            if ((uint)indices[k] >= (uint)nv)
                throw new SoftPhysicsException("SOFT_MESH_INDEX", $"index {k} is {indices[k]}, not a vertex (0..{nv - 1}).");
        var v = vertices.ToArray();
        return Build(false, v, indices.ToArray(), 0f, v, indices.ToArray(), [], 0, 0, 0f);
    }

    /// <summary>
    /// A height field (cannon-es <c>Heightfield(data, { elementSize })</c>): point (x, y) at (x · elementSize, y · elementSize,
    /// height) in the local frame, heights x-major (<paramref name="heights"/>[x · sizeY + y], cannon-es' data[x][y]). Its
    /// surface faces local +z. Each cell is two triangles split from (x + 1, y) to (x, y + 1). The array is copied.
    /// </summary>
    public static SoftMeshShape CreateHeightfield(ReadOnlySpan<float> heights, int sizeX, int sizeY, float elementSize)
    {
        if (sizeX < 2 || sizeY < 2 || sizeX > MaxSide || sizeY > MaxSide)
            throw new SoftPhysicsException("SOFT_MESH_VERTEX_COUNT", $"a height field has 2..{MaxSide} points per side (got {sizeX} × {sizeY}).");
        long tris = 2L * (sizeX - 1) * (sizeY - 1);
        if (tris > MaxTriangles)
            throw new SoftPhysicsException("SOFT_MESH_TRIANGLE_COUNT", $"a height field has at most {MaxTriangles} triangles, 2 per cell (got {tris}).");
        if (heights.Length != sizeX * sizeY)
            throw new SoftPhysicsException("SOFT_MESH_VERTEX_COUNT", $"a height field of {sizeX} × {sizeY} points has {sizeX * sizeY} heights (got {heights.Length}).");
        if (!SoftMath.IsFinite(elementSize)) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", "the element size must be finite.");
        if (!(elementSize >= 0.005f && elementSize <= 100f))
            throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"the element size must be 0.005..100 m (got {elementSize.ToString("R", CultureInfo.InvariantCulture)}).");
        if ((sizeX - 1) * elementSize > MaxCoordinate || (sizeY - 1) * elementSize > MaxCoordinate)
            throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"a height field is at most {MaxCoordinate} m per side.");
        var v = new SoftVector3[sizeX * sizeY];
        float low = float.MaxValue;
        for (int x = 0; x < sizeX; x++)
            for (int y = 0; y < sizeY; y++)
            {
                float h = heights[x * sizeY + y];
                var p = new SoftVector3(x * elementSize, y * elementSize, h);
                CheckPoint(p, $"height ({x}, {y})");
                v[x * sizeY + y] = p;
                low = SoftMath.Min(low, h);
            }
        var t = new int[3 * (int)tris];
        int o = 0;
        for (int x = 0; x + 1 < sizeX; x++)
            for (int y = 0; y + 1 < sizeY; y++)
            {
                int a = x * sizeY + y, b = (x + 1) * sizeY + y, c = x * sizeY + y + 1, d = (x + 1) * sizeY + y + 1;
                t[o++] = a; t[o++] = b; t[o++] = c;   // counter-clockwise seen from +z
                t[o++] = d; t[o++] = c; t[o++] = b;
            }
        float bottom = low - SoftMath.Max(HeightfieldDepth, elementSize);
        return Build(true, v, t, bottom, [], [], heights.ToArray(), sizeX, sizeY, elementSize);
    }

    private static void CheckPoint(SoftVector3 p, string what)
    {
        if (!p.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"{what} must be finite.");
        if (SoftMath.Abs(p.X) > MaxCoordinate || SoftMath.Abs(p.Y) > MaxCoordinate || SoftMath.Abs(p.Z) > MaxCoordinate)
            throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"{what} is outside ±{MaxCoordinate} m.");
    }

    private static SoftMeshShape Build(bool heightfield, SoftVector3[] v, int[] input, float bottom,
        SoftVector3[] inputVertices, int[] inputIndices, float[] heights, int sizeX, int sizeY, float elementSize)
    {
        int inputTriangles = input.Length / 3;
        // Triangles with an area (twice the area above 1e-12 of the squared longest edge, and not below 1e-12 m²).
        var keep = new List<int>(input.Length);
        var normals = new List<SoftVector3>(inputTriangles);
        for (int k = 0; k < inputTriangles; k++)
        {
            int a = input[3 * k], b = input[3 * k + 1], c = input[3 * k + 2];
            if (a == b || b == c || a == c) continue;
            SoftVector3 e0 = v[b] - v[a], e1 = v[c] - v[a];
            SoftVector3 n = SoftVector3.Cross(e0, e1);
            float l2 = n.LengthSquared();
            float edge2 = SoftMath.Max(e0.LengthSquared(), SoftMath.Max(e1.LengthSquared(), (v[c] - v[b]).LengthSquared()));
            if (!(l2 > 1e-24f) || !(l2 > 1e-12f * edge2 * edge2)) continue;
            keep.Add(a); keep.Add(b); keep.Add(c);
            normals.Add(n * (1f / SoftMath.Sqrt(l2)));
        }
        if (normals.Count == 0) throw new SoftPhysicsException("SOFT_MESH_DEGENERATE", "no triangle of the mesh has an area.");
        int[] t = [.. keep];
        SoftVector3[] nn = [.. normals];
        // Neighbours by vertex position: the welded vertices (equal coordinates, by a sort of the coordinate bits), then the
        // edges (low point, high point) sorted; two triangle edges with one edge are neighbours, three or more are outer.
        var byPoint = new int[v.Length];
        for (int i = 0; i < v.Length; i++) byPoint[i] = i;
        Array.Sort(byPoint, (p, q) =>
        {
            int c = BitConverter.SingleToUInt32Bits(v[p].X).CompareTo(BitConverter.SingleToUInt32Bits(v[q].X));
            if (c == 0) c = BitConverter.SingleToUInt32Bits(v[p].Y).CompareTo(BitConverter.SingleToUInt32Bits(v[q].Y));
            if (c == 0) c = BitConverter.SingleToUInt32Bits(v[p].Z).CompareTo(BitConverter.SingleToUInt32Bits(v[q].Z));
            return c != 0 ? c : p.CompareTo(q);
        });
        var id = new int[v.Length];
        for (int r = 0, w = -1; r < byPoint.Length; r++)
        {
            int i = byPoint[r];
            if (r == 0 || BitConverter.SingleToUInt32Bits(v[i].X) != BitConverter.SingleToUInt32Bits(v[byPoint[r - 1]].X)
                || BitConverter.SingleToUInt32Bits(v[i].Y) != BitConverter.SingleToUInt32Bits(v[byPoint[r - 1]].Y)
                || BitConverter.SingleToUInt32Bits(v[i].Z) != BitConverter.SingleToUInt32Bits(v[byPoint[r - 1]].Z)) w++;
            id[i] = w;
        }
        int count = nn.Length;
        var edgeKey = new long[3 * count];
        var edgeAt = new int[3 * count];
        for (int k = 0; k < count; k++)
            for (int e = 0; e < 3; e++)
            {
                int p = id[t[3 * k + e]], q = id[t[3 * k + (e + 1) % 3]];
                edgeKey[3 * k + e] = p < q ? ((long)p << 32) | (uint)q : ((long)q << 32) | (uint)p;
                edgeAt[3 * k + e] = 3 * k + e;
            }
        Array.Sort(edgeKey, edgeAt);   // keys are equal only for one edge; equal keys keep no order, so runs are read as sets
        var neighbour = new SoftVector3[3 * count];
        var other = new int[3 * count];
        Array.Fill(other, -1);
        for (int r = 0; r < edgeKey.Length;)
        {
            int end = r + 1;
            while (end < edgeKey.Length && edgeKey[end] == edgeKey[r]) end++;
            if (end - r == 2) { other[edgeAt[r]] = edgeAt[r + 1]; other[edgeAt[r + 1]] = edgeAt[r]; }
            r = end;
        }
        for (int s = 0; s < 3 * count; s++)
        {
            int o = other[s];
            if (o < 0) continue;
            int k = s / 3, j = o / 3;
            // The neighbour's normal on this triangle's side: the same when the two go round the edge in opposite directions.
            int p0 = id[t[s]], q0 = id[t[3 * j + o % 3]];
            neighbour[s] = p0 == q0 ? -nn[j] : nn[j];
        }
        return new SoftMeshShape(heightfield, v, t, nn, neighbour, bottom, inputVertices, inputIndices, heights, sizeX, sizeY, elementSize, inputTriangles);
    }
}

/// <summary>
/// J24d: a static mesh in the world (<see cref="SoftWorld.AddMesh"/>): its shape at a pose. The id is unique across bodies,
/// planes and meshes. Bodies collide with each triangle of it; a touching pair, a ray hit and a filter name the mesh.
/// Meshes are never sensors.
/// </summary>
public sealed record SoftMesh(uint Id, SoftMeshShape Shape, SoftVector3 Position, SoftQuaternion Rotation, SoftMaterial Material)
{
    /// <summary>The material class for the pair table (see <see cref="SoftBodyDefinition.MaterialClass"/>).</summary>
    public byte MaterialClass { get; init; }
    /// <summary>Collision filter (see <see cref="SoftBodyDefinition.FilterGroup"/>).</summary>
    public uint FilterGroup { get; init; } = 1u;
    /// <inheritdoc cref="FilterGroup"/>
    public uint FilterMask { get; init; } = uint.MaxValue;
}
