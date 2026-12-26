using System.Globalization;
using System.Runtime.CompilerServices;

namespace Engine.Physics.SoftStep;

/// <summary>J24d: a mesh placed in a world: its triangles in world space, the box tree over their solids and the first
/// pair-key id of its triangles. Shared by forks (never changed after it is made).</summary>
internal sealed class SoftMeshInstance
{
    internal readonly SoftMesh Mesh;
    internal readonly uint First;        // pair-key id of triangle 0 (SoftWorld.MeshTriangleIds + an offset)
    internal readonly SoftVector3[] V;   // world vertices
    internal readonly SoftVector3[] N;   // world unit normals per triangle
    internal readonly SoftVector3[] Nb;  // world neighbour normals per triangle edge (zero for outer edges)
    internal readonly SoftVector3 Up;    // height field: world direction of local +z
    internal readonly float[] Lift;      // height field: per vertex the height above the columns' floor
    // Box tree: per node six floats (min x y z, max x y z); Child[2i] >= 0 the two children, else leaf triangles
    // Leaf[~Child[2i] .. ~Child[2i] + Child[2i + 1]).
    internal readonly float[] Box;
    internal readonly float[] TriangleBox;   // six floats per triangle (its solid)
    internal readonly int[] Child;
    internal readonly int[] Leaf;
    internal readonly SoftVector3 Lo, Hi;

    internal int Triangles => N.Length;
    internal int Offset => (int)(First - SoftWorld.MeshTriangleIds);

    private SoftMeshInstance(SoftMesh mesh, SoftMeshInstance source)
    {
        Mesh = mesh; First = source.First; V = source.V; N = source.N; Nb = source.Nb; Up = source.Up; Lift = source.Lift;
        Box = source.Box; TriangleBox = source.TriangleBox; Child = source.Child; Leaf = source.Leaf; Lo = source.Lo; Hi = source.Hi;
    }

    /// <summary>The same geometry with another filter or material.</summary>
    internal SoftMeshInstance With(SoftMesh mesh) => new(mesh, this);

    internal SoftMeshInstance(SoftMesh mesh, uint first)
    {
        Mesh = mesh; First = first;
        var s = mesh.Shape;
        SoftMatrix3 r = SoftMatrix3.FromRotation(mesh.Rotation);
        V = new SoftVector3[s.V.Length];
        for (int i = 0; i < V.Length; i++) V[i] = mesh.Position + r.Transform(s.V[i]);
        int count = s.N.Length;
        N = new SoftVector3[count];
        for (int k = 0; k < count; k++) N[k] = r.Transform(s.N[k]).NormalizeOr(SoftVector3.UnitY);
        Nb = new SoftVector3[3 * count];
        for (int k = 0; k < 3 * count; k++)
            Nb[k] = s.Neighbour[k].LengthSquared() == 0f ? default : r.Transform(s.Neighbour[k]).NormalizeOr(SoftVector3.UnitY);
        Lift = [];
        if (s.IsHeightfield)
        {
            Up = r.Transform(new SoftVector3(0f, 0f, 1f)).NormalizeOr(SoftVector3.UnitY);
            Lift = new float[V.Length];
            for (int i = 0; i < V.Length; i++) Lift[i] = s.V[i].Z - s.Bottom;
        }
        // Boxes of the triangles' solids; a tree split at the median of the centres along the longest side.
        var tb = new float[6 * count];
        for (int k = 0; k < count; k++)
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
            for (int j = 0; j < 3; j++)
            {
                int vi = s.T[3 * k + j];
                SoftVector3 top = V[vi];
                SoftVector3 low = s.IsHeightfield ? top - Up * Lift[vi] : top - N[k] * SoftMeshShape.TrimeshThickness;
                SoftVector3 high = s.IsHeightfield ? top : top + N[k] * SoftMeshShape.TrimeshThickness;
                x0 = SoftMath.Min(x0, SoftMath.Min(low.X, high.X)); y0 = SoftMath.Min(y0, SoftMath.Min(low.Y, high.Y)); z0 = SoftMath.Min(z0, SoftMath.Min(low.Z, high.Z));
                x1 = SoftMath.Max(x1, SoftMath.Max(low.X, high.X)); y1 = SoftMath.Max(y1, SoftMath.Max(low.Y, high.Y)); z1 = SoftMath.Max(z1, SoftMath.Max(low.Z, high.Z));
            }
            tb[6 * k] = x0; tb[6 * k + 1] = y0; tb[6 * k + 2] = z0; tb[6 * k + 3] = x1; tb[6 * k + 4] = y1; tb[6 * k + 5] = z1;
        }
        Leaf = new int[count];
        for (int k = 0; k < count; k++) Leaf[k] = k;
        var box = new List<float>(12 * count / LeafSize + 12);
        var child = new List<int>(4 * count / LeafSize + 4);
        var centre = new float[count];
        BuildNode(tb, centre, 0, count, box, child);
        Box = [.. box];
        TriangleBox = tb;
        Child = [.. child];
        Lo = new(Box[0], Box[1], Box[2]);
        Hi = new(Box[3], Box[4], Box[5]);
    }

    private const int LeafSize = 4;

    private int BuildNode(float[] tb, float[] centre, int start, int end, List<float> box, List<int> child)
    {
        int node = child.Count / 2;
        float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
        float cx0 = float.MaxValue, cy0 = float.MaxValue, cz0 = float.MaxValue, cx1 = float.MinValue, cy1 = float.MinValue, cz1 = float.MinValue;
        for (int i = start; i < end; i++)
        {
            int k = Leaf[i];
            x0 = SoftMath.Min(x0, tb[6 * k]); y0 = SoftMath.Min(y0, tb[6 * k + 1]); z0 = SoftMath.Min(z0, tb[6 * k + 2]);
            x1 = SoftMath.Max(x1, tb[6 * k + 3]); y1 = SoftMath.Max(y1, tb[6 * k + 4]); z1 = SoftMath.Max(z1, tb[6 * k + 5]);
            float cx = tb[6 * k] + tb[6 * k + 3], cy = tb[6 * k + 1] + tb[6 * k + 4], cz = tb[6 * k + 2] + tb[6 * k + 5];
            cx0 = SoftMath.Min(cx0, cx); cy0 = SoftMath.Min(cy0, cy); cz0 = SoftMath.Min(cz0, cz);
            cx1 = SoftMath.Max(cx1, cx); cy1 = SoftMath.Max(cy1, cy); cz1 = SoftMath.Max(cz1, cz);
        }
        box.Add(x0); box.Add(y0); box.Add(z0); box.Add(x1); box.Add(y1); box.Add(z1);
        child.Add(0); child.Add(0);
        if (end - start <= LeafSize)
        {
            child[2 * node] = ~start; child[2 * node + 1] = end - start;
            return node;
        }
        float ex = cx1 - cx0, ey = cy1 - cy0, ez = cz1 - cz0;
        int axis = ex >= ey && ex >= ez ? 0 : ey >= ez ? 1 : 2;
        for (int i = start; i < end; i++) { int k = Leaf[i]; centre[k] = tb[6 * k + axis] + tb[6 * k + 3 + axis]; }
        // A unique order: by centre, then by triangle.
        Array.Sort(Leaf, start, end - start, Comparer<int>.Create((p, q) => centre[p] < centre[q] ? -1 : centre[p] > centre[q] ? 1 : p.CompareTo(q)));
        int mid = (start + end) >> 1;
        int left = BuildNode(tb, centre, start, mid, box, child);
        int right = BuildNode(tb, centre, mid, end, box, child);
        child[2 * node] = left; child[2 * node + 1] = right;
        return node;
    }

    /// <summary>Triangle <paramref name="k"/> for a pair with a body whose centre is <paramref name="centre"/>.</summary>
    internal void Triangle(int k, SoftVector3 centre, out SoftTriangle t)
    {
        var s = Mesh.Shape;
        int a = s.T[3 * k], b = s.T[3 * k + 1], c = s.T[3 * k + 2];
        t = default;
        SoftVector3 n = N[k];
        bool flip = !s.IsHeightfield && SoftVector3.Dot(centre - V[a], n) < 0f;
        if (!flip)
        {
            t.V0 = V[a]; t.V1 = V[b]; t.V2 = V[c]; t.N = n;
            t.Nb0 = Nb[3 * k]; t.Nb1 = Nb[3 * k + 1]; t.Nb2 = Nb[3 * k + 2];
        }
        else
        {
            // The other side: the same triangle wound the other way (edge k of the turned triangle is edge 1 - k mod 3).
            t.V0 = V[a]; t.V1 = V[c]; t.V2 = V[b]; t.N = -n;
            t.Nb0 = -Nb[3 * k + 2]; t.Nb1 = -Nb[3 * k + 1]; t.Nb2 = -Nb[3 * k];
        }
        if (s.IsHeightfield)
        {
            t.Heightfield = true;
            t.D0 = Up * -Lift[a]; t.D1 = Up * -Lift[b]; t.D2 = Up * -Lift[c];
        }
        else
        {
            SoftVector3 d = t.N * -SoftMeshShape.TrimeshThickness;
            t.D0 = d; t.D1 = d; t.D2 = d;
        }
    }
}

public sealed partial class SoftWorld
{
    /// <summary>J24d: pair keys of mesh triangles use the ids from here up (the triangle's id in the key's high word), so in a
    /// world with a mesh no body or plane may have an id this high (SOFT_BODY_ID_RESERVED).</summary>
    public const uint MeshTriangleIds = 0xF0000000u;
    /// <summary>J24d: most triangles of all meshes of a world.</summary>
    public const int MaxMeshTriangles = 1 << 20;
    /// <summary>J24d: most meshes of a world.</summary>
    public const int MaxMeshes = 1024;

    private SoftMeshInstance[] meshes = [];   // by First (a new array on every change: forks share it)

    /// <summary>J24d: the static meshes.</summary>
    public IReadOnlyList<SoftMesh> Meshes
    {
        get
        {
            var list = new SoftMesh[meshes.Length];
            for (int i = 0; i < list.Length; i++) list[i] = meshes[i].Mesh;
            return list;
        }
    }

    private int MeshIndex(uint id)
    {
        for (int i = 0; i < meshes.Length; i++) if (meshes[i].Mesh.Id == id) return i;
        return -1;
    }

    // An id of a body or plane that a new mesh, body or plane would clash with (the mesh rules).
    private void CheckNotMeshId(uint id, string what)
    {
        if (MeshIndex(id) >= 0) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"{what} id {id} is a mesh id.");
        if (meshes.Length > 0 && id >= MeshTriangleIds)
            throw new SoftPhysicsException("SOFT_BODY_ID_RESERVED", $"{what} id {id}: ids from {MeshTriangleIds} up name mesh triangles in a world with a mesh.");
    }

    /// <summary>
    /// J24d: adds a static mesh at the tick boundary (ids unique across bodies, planes and meshes; below
    /// <see cref="MeshTriangleIds"/>, and no body or plane may have an id that high while a mesh is in the world). Its
    /// pose is fixed (remove it and add it again to move it). Sleeping islands whose boxes reach its box wake.
    /// </summary>
    public void AddMesh(SoftMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(mesh.Shape);
        uint id = mesh.Id;
        if (id == 0) throw new SoftPhysicsException("SOFT_BODY_ID_ZERO", "body id 0 is reserved.");
        if (Find(id) >= 0 || PlaneIndex(id) >= 0 || MeshIndex(id) >= 0) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"mesh id {id} already exists.");
        CheckNotPartId(id, "mesh");
        if (id >= MeshTriangleIds) throw new SoftPhysicsException("SOFT_BODY_ID_RESERVED", $"mesh id {id}: ids from {MeshTriangleIds} up name mesh triangles.");
        if (meshes.Length == 0)
        {
            for (int i = 0; i < bodies.Count; i++)
                if (bodies.Id[i] >= MeshTriangleIds) throw new SoftPhysicsException("SOFT_BODY_ID_RESERVED", $"body id {bodies.Id[i]}: a world with a mesh has no body or plane id from {MeshTriangleIds} up.");
            foreach (var p in planes)
                if (p.Id >= MeshTriangleIds) throw new SoftPhysicsException("SOFT_BODY_ID_RESERVED", $"plane id {p.Id}: a world with a mesh has no body or plane id from {MeshTriangleIds} up.");
        }
        if (meshes.Length >= MaxMeshes) throw new SoftPhysicsException("SOFT_MESH_COUNT", $"a world has at most {MaxMeshes} meshes.");
        if (!mesh.Position.IsFinite() || !mesh.Rotation.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"mesh {id}: the pose must be finite.");
        float q2 = mesh.Rotation.LengthSquared();
        if (!(q2 > 0.998f && q2 < 1.002f))
            throw new SoftPhysicsException("SOFT_ROTATION_NOT_UNIT", $"mesh {id}: rotation must be a unit quaternion (|q|^2={q2.ToString("R", CultureInfo.InvariantCulture)}).");
        float bound = settings.WorldHalfExtent;
        if (SoftMath.Abs(mesh.Position.X) > bound || SoftMath.Abs(mesh.Position.Y) > bound || SoftMath.Abs(mesh.Position.Z) > bound)
            throw new SoftPhysicsException("SOFT_POSITION_RANGE", $"mesh {id}: position outside the world cube of half size {bound} m.");
        ValidateMaterial(id, mesh.Material);
        if (mesh.MaterialClass >= PairClasses) throw new SoftPhysicsException("SOFT_MATERIAL_RANGE", $"mesh {id}: material class must be 0..{PairClasses - 1}.");
        int total = mesh.Shape.TriangleCount;
        foreach (var x in meshes) total += x.Triangles;
        if (total > MaxMeshTriangles)
            throw new SoftPhysicsException("SOFT_MESH_TRIANGLE_COUNT", $"mesh {id}: a world holds at most {MaxMeshTriangles} mesh triangles (this one would make {total}).");
        // The first gap of the triangle ids that fits (the meshes are in id order).
        int count = mesh.Shape.TriangleCount, at = 0, slot = 0;
        for (; slot < meshes.Length; slot++)
        {
            if (meshes[slot].Offset - at >= count) break;
            at = meshes[slot].Offset + meshes[slot].Triangles;
        }
        var m = mesh with { Rotation = mesh.Rotation.Normalize() };
        var instance = new SoftMeshInstance(m, MeshTriangleIds + (uint)at);
        var list = new SoftMeshInstance[meshes.Length + 1];
        Array.Copy(meshes, list, slot);
        list[slot] = instance;
        Array.Copy(meshes, slot, list, slot + 1, meshes.Length - slot);
        meshes = list;
        if (settings.SleepEnabled) WakeOverlapping(instance.Lo, instance.Hi, -1);
    }

    /// <summary>J24d: removes a mesh at the tick boundary; the islands that touched it wake.</summary>
    public void RemoveMesh(uint id)
    {
        int i = MeshIndex(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"mesh id {id} does not exist.");
        var mi = meshes[i];
        uint lo = mi.First, hi = mi.First + (uint)mi.Triangles;
        List<uint>? islands = null;
        var c = contacts;
        for (int k = 0; k < c.Count; k++)
        {
            uint high = (uint)(c.Keys[k] >> 32);
            if (high < lo || high >= hi) continue;
            int b = FindOwner((uint)c.Keys[k]);
            if (b < 0 || bodies.Asleep[b] == 0) continue;
            islands ??= [];
            if (!islands.Contains(bodies.Island[b])) islands.Add(bodies.Island[b]);
        }
        if (islands is not null) WakeIslands(bodies, islands.ToArray());
        contacts.RemoveHighRange(lo, hi);
        var list = new SoftMeshInstance[meshes.Length - 1];
        Array.Copy(meshes, 0, list, 0, i);
        Array.Copy(meshes, i + 1, list, i, meshes.Length - i - 1);
        meshes = list;
        solvedPairs = 0;   // the manifolds of the last tick name pairs by index
    }

    // J24d: the mesh of a triangle pair key's high word (-1 none) and the triangle in it.
    private int MeshOfKey(uint high, out int triangle)
    {
        triangle = -1;
        if (meshes.Length == 0 || high < MeshTriangleIds) return -1;
        int lo = 0, hi = meshes.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (meshes[mid].First <= high) lo = mid; else hi = mid - 1;
        }
        var mi = meshes[lo];
        if (high < mi.First || high - mi.First >= (uint)mi.Triangles) return -1;
        triangle = (int)(high - mi.First);
        return lo;
    }

    // The plane argument of a pair from its key's high word: a plane's index, -2 - offset for a mesh triangle (its id minus
    // MeshTriangleIds), or -1 for a body.
    private int PairPlane(uint high)
    {
        if (meshes.Length > 0 && high >= MeshTriangleIds) return MeshOfKey(high, out _) >= 0 ? -2 - (int)(high - MeshTriangleIds) : -1;
        return PlaneIndex(high);
    }

    // The mesh and triangle of a pair's plane argument (<= -2).
    private SoftMeshInstance MeshOfPlane(int plane, out int triangle)
    {
        int i = MeshOfKey(MeshTriangleIds + (uint)(-2 - plane), out triangle);
        return meshes[i];
    }

    // Mesh candidates of bodies start..end-1: the triangles whose solids' boxes the body's fat box reaches.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MeshBlock(SoftBodyColumns b, int n, int start, int end, SoftCandidateList list)
    {
        var f = b.F;
        float[] minX = f[SoftBodyColumns.FatMinX], minY = f[SoftBodyColumns.FatMinY], minZ = f[SoftBodyColumns.FatMinZ];
        float[] maxX = f[SoftBodyColumns.FatMaxX], maxY = f[SoftBodyColumns.FatMaxY], maxZ = f[SoftBodyColumns.FatMaxZ];
        byte[] frozen = scratch.Frozen;
        uint[] ids = b.Id, group = b.Group, mask = b.Mask;
        bool parts = HasCompounds;
        Span<int> stack = stackalloc int[64];
        foreach (var mi in meshes)
        {
            var mesh = mi.Mesh;
            float[] box = mi.Box, tbox = mi.TriangleBox;
            int[] child = mi.Child, leaf = mi.Leaf;
            for (int i = start; i < end; i++)
            {
                if (frozen[i] != 0) continue;
                if ((mesh.FilterGroup & mask[i]) == 0 || (group[i] & mesh.FilterMask) == 0) continue;
                if (parts && b.Compound[i] is { } compound)
                {
                    for (int k = 0, o = partAt[i]; k < compound.Count; k++, o++)
                        AddPartTriangles(mi, partLo[o], partHi[o], b.PartFirst[i] + (uint)k, n, i, list);
                    continue;
                }
                float x0 = minX[i], y0 = minY[i], z0 = minZ[i], x1 = maxX[i], y1 = maxY[i], z1 = maxZ[i];
                int top = 0;
                stack[top++] = 0;
                while (top > 0)
                {
                    int node = stack[--top];
                    int o = 6 * node;
                    if (box[o] > x1 || box[o + 3] < x0 || box[o + 1] > y1 || box[o + 4] < y0 || box[o + 2] > z1 || box[o + 5] < z0) continue;
                    int c0 = child[2 * node];
                    if (c0 >= 0)
                    {
                        stack[top++] = child[2 * node + 1];
                        stack[top++] = c0;
                        continue;
                    }
                    for (int s = ~c0, e = s + child[2 * node + 1]; s < e; s++)
                    {
                        // the triangle's own box (a leaf holds up to four)
                        int k = leaf[s], q = 6 * k;
                        if (tbox[q] > x1 || tbox[q + 3] < x0 || tbox[q + 1] > y1 || tbox[q + 4] < y0 || tbox[q + 2] > z1 || tbox[q + 5] < z0) continue;
                        list.Add(((ulong)(mi.First + (uint)k) << 32) | ids[i], n, i, -2 - (mi.Offset + k));
                    }
                }
            }
        }
    }

    // J24d: a shape against a mesh triangle (plane <= -2); normal from the mesh to the body.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void CollideTriangle(int plane, in SoftShapeInfo sb, float margin, ref SoftManifoldOut m, in HeldFeatures held)
    {
        var mi = MeshOfPlane(plane, out int k);
        mi.Triangle(k, sb.Center, out SoftTriangle t);
        if (sb.Kind == SoftShapeKind.Sphere) SoftHull.TriangleSphere(t, sb, margin, ref m);
        else SoftHull.TriangleHull(t, sb, margin, ref m, held);
    }

    // J24d: material of a mesh pair.
    private SoftMesh MeshOfPair(int plane) => MeshOfPlane(plane, out _).Mesh;

    // J24d: the touching pairs of mesh triangles (the end of the pair list: their ids are the highest) as pairs of the
    // mesh: key (mesh id << 32) | body id, the first triangle's normal and point (in key order of the triangles), the
    // points of all its triangles. Sorted into the other pairs from position 'start' of 'pairs'.
    private int CollapseMeshPairs(Span<SoftTouchingPair> pairs, int start, int count)
    {
        int written = Math2.Min(count, pairs.Length);
        if (written <= start) return start;
        var tail = pairs[start..written];
        for (int i = 0; i < tail.Length; i++)
        {
            var p = tail[i];
            int mesh = MeshOfKey(p.IdA, out _);
            if (mesh < 0) continue;
            tail[i] = p with { Key = ((ulong)meshes[mesh].Mesh.Id << 32) | p.IdB };
        }
        // Sort by key keeping the triangles' order (insertion sort: few pairs touch meshes), then merge equal keys.
        for (int i = 1; i < tail.Length; i++)
        {
            var x = tail[i];
            int j = i - 1;
            while (j >= 0 && tail[j].Key > x.Key) { tail[j + 1] = tail[j]; j--; }
            tail[j + 1] = x;
        }
        int w = 0;
        for (int i = 0; i < tail.Length; i++)
        {
            if (w > 0 && tail[w - 1].Key == tail[i].Key) { tail[w - 1] = tail[w - 1] with { Points = tail[w - 1].Points + tail[i].Points }; continue; }
            tail[w++] = tail[i];
        }
        // The non-mesh pairs before start are in key order and below MeshTriangleIds; merge the two runs.
        var all = pairs[..(start + w)];
        for (int i = start; i < all.Length; i++)
        {
            var x = all[i];
            int j = i - 1;
            while (j >= 0 && all[j].Key > x.Key) { all[j + 1] = all[j]; j--; }
            all[j + 1] = x;
        }
        return start + w;
    }

    // J24d: the segment against the meshes' triangles (a height field only from above, a triangle mesh from both sides);
    // the nearest hit per mesh.
    private int RaycastMeshes(SoftVector3 from, SoftVector3 to, Span<SoftRayHit> hits, int count)
    {
        SoftVector3 d = to - from;
        float bx0 = SoftMath.Min(from.X, to.X), by0 = SoftMath.Min(from.Y, to.Y), bz0 = SoftMath.Min(from.Z, to.Z);
        float bx1 = SoftMath.Max(from.X, to.X), by1 = SoftMath.Max(from.Y, to.Y), bz1 = SoftMath.Max(from.Z, to.Z);
        Span<int> stack = stackalloc int[64];
        foreach (var mi in meshes)
        {
            var s = mi.Mesh.Shape;
            float best = 2f; SoftVector3 bestN = default;
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                int node = stack[--top], o = 6 * node;
                float[] box = mi.Box;
                if (box[o] > bx1 || box[o + 3] < bx0 || box[o + 1] > by1 || box[o + 4] < by0 || box[o + 2] > bz1 || box[o + 5] < bz0) continue;
                int c0 = mi.Child[2 * node];
                if (c0 >= 0) { stack[top++] = mi.Child[2 * node + 1]; stack[top++] = c0; continue; }
                for (int q = ~c0, e = q + mi.Child[2 * node + 1]; q < e; q++)
                {
                    int k = mi.Leaf[q];
                    if (!SoftHull.RayTriangle(mi.V[s.T[3 * k]], mi.V[s.T[3 * k + 1]], mi.V[s.T[3 * k + 2]], from, d, s.IsHeightfield, out float t, out SoftVector3 n)) continue;
                    if (t < best) { best = t; bestN = n; }
                }
            }
            if (best > 1f) continue;
            if (count < hits.Length) hits[count] = new(mi.Mesh.Id, best, bestN, false);
            count++;
        }
        return count;
    }
}
