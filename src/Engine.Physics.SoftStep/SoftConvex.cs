namespace Engine.Physics.SoftStep;

/// <summary>
/// J24c: a convex polyhedron given by its vertices and faces (each face a list of vertex indices, counter-clockwise seen
/// from outside, as cannon-es' ConvexPolyhedron), shared by any number of bodies (<see cref="SoftBodyDefinition.ConvexHull"/>).
/// <see cref="Create"/> checks the input and stops with a code naming the problem:
/// <list type="bullet">
/// <item>SOFT_CONVEX_VERTEX_COUNT: 4..<see cref="MaxVertices"/> vertices (contact features keep a vertex in a byte and the
/// per-pair hull copies live on the stack; 64 also bounds the work of a pair).</item>
/// <item>SOFT_CONVEX_FACE_COUNT: 4..<see cref="MaxFaces"/> faces (a closed polyhedron with 64 vertices has at most 124).</item>
/// <item>SOFT_CONVEX_FACE: a face with fewer than three indices, an index that is not a vertex, or a repeated index.</item>
/// <item>SOFT_CONVEX_NOT_CLOSED: an edge that is not shared by exactly two faces in opposite directions (a hole, or faces
/// wound both ways).</item>
/// <item>SOFT_CONVEX_DEGENERATE: a face without area, or no volume.</item>
/// <item>SOFT_CONVEX_WINDING: the faces are wound clockwise seen from outside (the volume is negative).</item>
/// <item>SOFT_CONVEX_NOT_PLANAR: a face whose vertices are not on one plane.</item>
/// <item>SOFT_CONVEX_NOT_CONVEX: a vertex outside the plane of a face.</item>
/// <item>SOFT_SHAPE_RANGE: a half size (from the centre of mass, per axis) outside 0.005..100 m; SOFT_INPUT_NOT_FINITE.</item>
/// </list>
/// The plane and convexity tolerance is 2e-4 of the largest size. The engine merges faces that lie on one plane (a
/// cube of 12 triangles has six square faces inside), drops vertices that are on no face, and computes the volume, the
/// centre of mass and the full inertia tensor of the solid of uniform density. A body of this shape is at its centre of
/// mass: its position is the centre of mass, its rotation the rotation of the input frame.
/// </summary>
public sealed class SoftConvexShape
{
    /// <summary>Most vertices of a shape.</summary>
    public const int MaxVertices = SoftHull.MaxVertices;
    /// <summary>Most faces of a shape (2 × 64 − 4: a closed polyhedron of 64 vertices with triangle faces).</summary>
    public const int MaxFaces = SoftHull.MaxFaces;

    private readonly SoftVector3[] vertices;
    private readonly int[][] faces;

    /// <summary>Vertices as given.</summary>
    public int VertexCount => vertices.Length;
    /// <summary>Faces as given.</summary>
    public int FaceCount => faces.Length;
    /// <summary>Vertex <paramref name="i"/> as given (input frame).</summary>
    public SoftVector3 Vertex(int i) => vertices[i];
    /// <summary>Face <paramref name="f"/> as given.</summary>
    public ReadOnlySpan<int> Face(int f) => faces[f];
    /// <summary>Volume (m³).</summary>
    public float Volume { get; }
    /// <summary>Centre of mass in the input frame (uniform density).</summary>
    public SoftVector3 CenterOfMass { get; }
    /// <summary>Inertia tensor about the centre of mass for density 1, in the input axes (multiply by mass / volume).</summary>
    public SoftMatrix3 UnitInertia { get; }
    /// <summary>Largest distance of a vertex from the centre of mass, per axis of the input frame.</summary>
    public SoftVector3 HalfExtents { get; }
    /// <summary>Vertices and faces of the engine's hull (faces on one plane merged, unused vertices dropped).</summary>
    public int HullVertexCount => HV.Length;
    /// <inheritdoc cref="HullVertexCount"/>
    public int HullFaceCount => HN.Length;

    // The engine's hull, relative to the centre of mass: vertices, outward unit normals, plane offsets (dot(n, x) = d on
    // the face), each face a counter-clockwise cycle Index[Start[f] .. Start[f + 1]).
    internal readonly SoftVector3[] HV;
    internal readonly SoftVector3[] HN;
    internal readonly float[] HD;
    internal readonly int[] HStart;
    internal readonly byte[] HIndex;
    internal readonly SoftHullEdges Edges;
    internal readonly SoftMatrix3 InvUnitInertia;

    private SoftConvexShape(SoftVector3[] vertices, int[][] faces, SoftVector3[] hv, SoftVector3[] hn, float[] hd, int[] start, byte[] index,
        float volume, SoftVector3 com, SoftMatrix3 inertia, SoftMatrix3 inverse, SoftVector3 half)
    {
        this.vertices = vertices; this.faces = faces;
        HV = hv; HN = hn; HD = hd; HStart = start; HIndex = index;
        Edges = SoftHullEdges.FromFaces(start, index, hn.Length);
        Volume = volume; CenterOfMass = com; UnitInertia = inertia; InvUnitInertia = inverse; HalfExtents = half;
    }

    /// <summary>Checks the input (see the class) and builds the shape. The arrays are copied.</summary>
    public static SoftConvexShape Create(ReadOnlySpan<SoftVector3> vertices, IReadOnlyList<int[]> faces)
    {
        int nv = vertices.Length, nf = faces.Count;
        if (nv < 4 || nv > MaxVertices)
            throw new SoftPhysicsException("SOFT_CONVEX_VERTEX_COUNT", $"a convex polyhedron has 4..{MaxVertices} vertices (got {nv}).");
        if (nf < 4 || nf > MaxFaces)
            throw new SoftPhysicsException("SOFT_CONVEX_FACE_COUNT", $"a convex polyhedron has 4..{MaxFaces} faces (got {nf}).");
        var v = vertices.ToArray();
        for (int i = 0; i < nv; i++)
            if (!v[i].IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"convex polyhedron vertex {i} is not finite.");
        var fs = new int[nf][];
        var used = new bool[nv];
        for (int f = 0; f < nf; f++)
        {
            var face = faces[f] ?? throw new SoftPhysicsException("SOFT_CONVEX_FACE", $"face {f} is missing.");
            if (face.Length < 3) throw new SoftPhysicsException("SOFT_CONVEX_FACE", $"face {f} has {face.Length} vertices (at least 3).");
            for (int k = 0; k < face.Length; k++)
            {
                if ((uint)face[k] >= (uint)nv) throw new SoftPhysicsException("SOFT_CONVEX_FACE", $"face {f}: index {face[k]} is not a vertex (0..{nv - 1}).");
                for (int j = 0; j < k; j++)
                    if (face[j] == face[k]) throw new SoftPhysicsException("SOFT_CONVEX_FACE", $"face {f}: vertex {face[k]} appears twice.");
                used[face[k]] = true;
            }
            fs[f] = (int[])face.Clone();
        }

        // Closed: every directed edge once, and its reverse once (in another face).
        var edgeFace = new int[MaxVertices * MaxVertices];   // directed edge a->b: its face, or -1
        Array.Fill(edgeFace, -1);
        for (int f = 0; f < nf; f++)
        {
            var face = fs[f];
            for (int k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[k + 1 == face.Length ? 0 : k + 1];
                if (edgeFace[a * MaxVertices + b] >= 0)
                    throw new SoftPhysicsException("SOFT_CONVEX_NOT_CLOSED", $"edge {a}->{b} is in faces {edgeFace[a * MaxVertices + b]} and {f} in the same direction (every face lists its vertices counter-clockwise seen from outside).");
                edgeFace[a * MaxVertices + b] = f;
            }
        }
        for (int f = 0; f < nf; f++)
        {
            var face = fs[f];
            for (int k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[k + 1 == face.Length ? 0 : k + 1];
                if (edgeFace[b * MaxVertices + a] < 0)
                    throw new SoftPhysicsException("SOFT_CONVEX_NOT_CLOSED", $"edge {a}-{b} belongs only to face {f}: the faces do not close the shape.");
            }
        }

        // Size and tolerance from the used vertices.
        SoftVector3 lo = new(3.4e38f, 3.4e38f, 3.4e38f), hi = -lo, mean = default;
        int usedCount = 0;
        for (int i = 0; i < nv; i++)
        {
            if (!used[i]) continue;
            lo = new(SoftMath.Min(lo.X, v[i].X), SoftMath.Min(lo.Y, v[i].Y), SoftMath.Min(lo.Z, v[i].Z));
            hi = new(SoftMath.Max(hi.X, v[i].X), SoftMath.Max(hi.Y, v[i].Y), SoftMath.Max(hi.Z, v[i].Z));
            mean = mean + v[i];
            usedCount++;
        }
        mean = mean * (1f / usedCount);
        SoftVector3 size = hi - lo;
        float scale = SoftMath.Max(size.X, SoftMath.Max(size.Y, size.Z));
        float tol = 2e-4f * scale;

        // Face planes (Newell normals), areas and flatness.
        var fn = new SoftVector3[nf];
        var fc = new SoftVector3[nf];
        for (int f = 0; f < nf; f++)
        {
            var face = fs[f];
            SoftVector3 n = default, c = default;
            for (int k = 0; k < face.Length; k++)
            {
                SoftVector3 p = v[face[k]] - mean, q = v[face[k + 1 == face.Length ? 0 : k + 1]] - mean;
                n = n + new SoftVector3((p.Y - q.Y) * (p.Z + q.Z), (p.Z - q.Z) * (p.X + q.X), (p.X - q.X) * (p.Y + q.Y));
                c = c + p;
            }
            c = c * (1f / face.Length);
            float len = n.Length();
            if (!(0.5f * len > 1e-6f * scale * scale))
                throw new SoftPhysicsException("SOFT_CONVEX_DEGENERATE", $"face {f} has no area.");
            n = n * (1f / len);
            for (int k = 0; k < face.Length; k++)
            {
                float d = SoftVector3.Dot(n, v[face[k]] - mean - c);
                if (SoftMath.Abs(d) > tol)
                    throw new SoftPhysicsException("SOFT_CONVEX_NOT_PLANAR", $"face {f}: vertex {face[k]} is {Format(d)} m off the plane of the face (tolerance {Format(tol)} m).");
            }
            fn[f] = n; fc[f] = c;
        }

        // Orientation: the signed volume of the input faces (positive when they wind counter-clockwise from outside).
        float volume0 = 0f;
        for (int f = 0; f < nf; f++)
        {
            var face = fs[f];
            SoftVector3 p0 = v[face[0]] - mean;
            for (int k = 1; k + 1 < face.Length; k++)
                volume0 += SoftVector3.Dot(p0, SoftVector3.Cross(v[face[k]] - mean, v[face[k + 1]] - mean)) / 6f;
        }
        if (SoftMath.Abs(volume0) <= 1e-6f * scale * scale * scale)
            throw new SoftPhysicsException("SOFT_CONVEX_DEGENERATE", "the polyhedron has no volume.");
        if (volume0 < 0f)
            throw new SoftPhysicsException("SOFT_CONVEX_WINDING", "the faces wind clockwise seen from outside (the normals point inward); list each face's vertices counter-clockwise seen from outside, as cannon-es does.");

        // Convex: no used vertex outside the plane of any face.
        for (int f = 0; f < nf; f++)
            for (int i = 0; i < nv; i++)
            {
                if (!used[i]) continue;
                float d = SoftVector3.Dot(fn[f], v[i] - mean - fc[f]);
                if (d > tol)
                    throw new SoftPhysicsException("SOFT_CONVEX_NOT_CONVEX", $"vertex {i} is {Format(d)} m outside the plane of face {f} (tolerance {Format(tol)} m): the shape is not convex.");
            }

        // Faces on one plane are merged: their outer boundary (the directed edges whose reverse is not in the group) is
        // one counter-clockwise cycle. A group whose boundary is not one simple cycle stays as separate faces.
        var group = new int[nf];
        Array.Fill(group, -1);
        var cycles = new List<List<int>>();
        var cycleNormal = new List<SoftVector3>();
        for (int f = 0; f < nf; f++)
        {
            if (group[f] >= 0) continue;
            var members = new List<int> { f };
            for (int g = f + 1; g < nf; g++)
                if (group[g] < 0 && SoftVector3.Dot(fn[f], fn[g]) >= 1f - 1e-6f) members.Add(g);
            var cycle = members.Count == 1 ? null : Boundary(fs, members);
            if (cycle is null)
            {
                group[f] = cycles.Count;
                cycles.Add([.. fs[f]]);
                cycleNormal.Add(fn[f]);
                continue;
            }
            SoftVector3 sum = default;
            foreach (int g in members) { group[g] = cycles.Count; sum = sum + fn[g]; }
            cycles.Add(cycle);
            cycleNormal.Add(sum.NormalizeOr(fn[f]));
        }

        // Hull vertices: those on a merged face, in input order.
        var remap = new int[nv];
        Array.Fill(remap, -1);
        var onFace = new bool[nv];
        foreach (var c in cycles) foreach (int i in c) onFace[i] = true;
        int hvCount = 0;
        for (int i = 0; i < nv; i++) if (onFace[i]) remap[i] = hvCount++;

        // Mass properties over the merged faces (tetrahedra from the vertex mean; covariance of a tetrahedron with a
        // vertex at the origin: det/120 (sum of v vᵀ + (sum v)(sum v)ᵀ)).
        float vol = 0f;
        SoftVector3 first = default;
        float c00 = 0f, c01 = 0f, c02 = 0f, c11 = 0f, c12 = 0f, c22 = 0f;
        foreach (var c in cycles)
        {
            SoftVector3 a = v[c[0]] - mean;
            for (int k = 1; k + 1 < c.Count; k++)
            {
                SoftVector3 b = v[c[k]] - mean, d = v[c[k + 1]] - mean;
                float det = SoftVector3.Dot(a, SoftVector3.Cross(b, d));
                vol += det / 6f;
                SoftVector3 s = a + b + d;
                first = first + s * (det / 24f);
                float w = det / 120f;
                c00 += w * (a.X * a.X + b.X * b.X + d.X * d.X + s.X * s.X);
                c01 += w * (a.X * a.Y + b.X * b.Y + d.X * d.Y + s.X * s.Y);
                c02 += w * (a.X * a.Z + b.X * b.Z + d.X * d.Z + s.X * s.Z);
                c11 += w * (a.Y * a.Y + b.Y * b.Y + d.Y * d.Y + s.Y * s.Y);
                c12 += w * (a.Y * a.Z + b.Y * b.Z + d.Y * d.Z + s.Y * s.Z);
                c22 += w * (a.Z * a.Z + b.Z * b.Z + d.Z * d.Z + s.Z * s.Z);
            }
        }
        if (!(vol > 1e-6f * scale * scale * scale))
            throw new SoftPhysicsException("SOFT_CONVEX_DEGENERATE", "the polyhedron has no volume.");
        SoftVector3 cm = first * (1f / vol);
        c00 -= vol * cm.X * cm.X; c01 -= vol * cm.X * cm.Y; c02 -= vol * cm.X * cm.Z;
        c11 -= vol * cm.Y * cm.Y; c12 -= vol * cm.Y * cm.Z; c22 -= vol * cm.Z * cm.Z;
        float trace = c00 + c11 + c22;
        var inertia = new SoftMatrix3(trace - c00, -c01, -c02, -c01, trace - c11, -c12, -c02, -c12, trace - c22);
        SoftVector3 com = mean + cm;
        var inverse = InverseSymmetric(inertia);

        var hv = new SoftVector3[hvCount];
        SoftVector3 half = default;
        for (int i = 0; i < nv; i++)
        {
            if (remap[i] < 0) continue;
            SoftVector3 p = v[i] - com;
            hv[remap[i]] = p;
            half = new(SoftMath.Max(half.X, SoftMath.Abs(p.X)), SoftMath.Max(half.Y, SoftMath.Abs(p.Y)), SoftMath.Max(half.Z, SoftMath.Abs(p.Z)));
        }
        if (!(half.X >= 0.005f && half.Y >= 0.005f && half.Z >= 0.005f && half.X <= 100f && half.Y <= 100f && half.Z <= 100f))
            throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"a convex polyhedron's half size from its centre of mass must be 0.005..100 m per axis (got {Format(half.X)}, {Format(half.Y)}, {Format(half.Z)}).");
        int hf = cycles.Count;
        var hn = new SoftVector3[hf];
        var hd = new float[hf];
        var start = new int[hf + 1];
        int total = 0;
        foreach (var c in cycles) total += c.Count;
        var index = new byte[total];
        int o = 0;
        for (int f = 0; f < hf; f++)
        {
            var c = cycles[f];
            SoftVector3 n = cycleNormal[f];
            float d = -3.4e38f;
            start[f] = o;
            foreach (int i in c)
            {
                index[o++] = (byte)remap[i];
                d = SoftMath.Max(d, SoftVector3.Dot(n, hv[remap[i]]));
            }
            hn[f] = n; hd[f] = d;   // the supporting plane of the face's vertices
        }
        start[hf] = o;
        return new SoftConvexShape(v, fs, hv, hn, hd, start, index, vol, com, inertia, inverse, half);
    }

    // The boundary of a group of faces on one plane as one cycle (null when it is not one simple cycle).
    private static List<int>? Boundary(int[][] fs, List<int> members)
    {
        var directed = new bool[MaxVertices * MaxVertices];
        foreach (int f in members)
        {
            var face = fs[f];
            for (int k = 0; k < face.Length; k++) directed[face[k] * MaxVertices + face[k + 1 == face.Length ? 0 : k + 1]] = true;
        }
        var next = new int[MaxVertices];
        Array.Fill(next, -1);
        int first = int.MaxValue, count = 0;
        foreach (int f in members)
        {
            var face = fs[f];
            for (int k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[k + 1 == face.Length ? 0 : k + 1];
                if (directed[b * MaxVertices + a]) continue;   // inside the group
                if (next[a] >= 0) return null;
                next[a] = b; count++;
                first = Math2.Min(first, a);
            }
        }
        if (count < 3) return null;
        var cycle = new List<int>();
        int at = first;
        do
        {
            cycle.Add(at);
            at = next[at];
            if (at < 0 || cycle.Count > count) return null;
        } while (at != first);
        return cycle.Count == count ? cycle : null;
    }

    private static SoftMatrix3 InverseSymmetric(SoftMatrix3 m)
    {
        float a00 = m.M11 * m.M22 - m.M12 * m.M12, a01 = m.M02 * m.M12 - m.M01 * m.M22, a02 = m.M01 * m.M12 - m.M02 * m.M11;
        float a11 = m.M00 * m.M22 - m.M02 * m.M02, a12 = m.M01 * m.M02 - m.M00 * m.M12, a22 = m.M00 * m.M11 - m.M01 * m.M01;
        float det = m.M00 * a00 + m.M01 * a01 + m.M02 * a02;
        if (!(det > 0f)) throw new SoftPhysicsException("SOFT_CONVEX_DEGENERATE", "the polyhedron's inertia cannot be inverted.");
        float s = 1f / det;
        return new(a00 * s, a01 * s, a02 * s, a01 * s, a11 * s, a12 * s, a02 * s, a12 * s, a22 * s);
    }

    /// <summary>R M Rᵀ for a symmetric M, written out in a fixed order.</summary>
    internal static SoftMatrix3 Rotate(SoftMatrix3 r, SoftMatrix3 m, float scale)
    {
        // A = R M, then A Rᵀ (symmetric: the upper triangle).
        float a00 = r.M00 * m.M00 + r.M01 * m.M10 + r.M02 * m.M20, a01 = r.M00 * m.M01 + r.M01 * m.M11 + r.M02 * m.M21, a02 = r.M00 * m.M02 + r.M01 * m.M12 + r.M02 * m.M22;
        float a10 = r.M10 * m.M00 + r.M11 * m.M10 + r.M12 * m.M20, a11 = r.M10 * m.M01 + r.M11 * m.M11 + r.M12 * m.M21, a12 = r.M10 * m.M02 + r.M11 * m.M12 + r.M12 * m.M22;
        float a20 = r.M20 * m.M00 + r.M21 * m.M10 + r.M22 * m.M20, a21 = r.M20 * m.M01 + r.M21 * m.M11 + r.M22 * m.M21, a22 = r.M20 * m.M02 + r.M21 * m.M12 + r.M22 * m.M22;
        float m00 = (a00 * r.M00 + a01 * r.M01 + a02 * r.M02) * scale;
        float m01 = (a00 * r.M10 + a01 * r.M11 + a02 * r.M12) * scale;
        float m02 = (a00 * r.M20 + a01 * r.M21 + a02 * r.M22) * scale;
        float m11 = (a10 * r.M10 + a11 * r.M11 + a12 * r.M12) * scale;
        float m12 = (a10 * r.M20 + a11 * r.M21 + a12 * r.M22) * scale;
        float m22 = (a20 * r.M20 + a21 * r.M21 + a22 * r.M22) * scale;
        return new(m00, m01, m02, m01, m11, m12, m02, m12, m22);
    }

    private static string Format(float x) => x.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>J24c: the edges of a hull with the two faces of each (in either order: the arc test does not
/// depend on it), for the separating-axis test of edge pairs.</summary>
internal sealed class SoftHullEdges
{
    internal readonly int Count;
    internal readonly byte[] A, B, F0, F1;

    private SoftHullEdges(int count, byte[] a, byte[] b, byte[] f0, byte[] f1) { Count = count; A = a; B = b; F0 = f0; F1 = f1; }

    internal static SoftHullEdges FromFaces(ReadOnlySpan<int> start, ReadOnlySpan<byte> index, int faceCount)
    {
        // The two faces of each edge whichever way they go round: BuildBox lists opposite faces in the same turn.
        const int V = SoftHull.MaxVertices;
        var first = new int[V * V];   // face + 1 that had the edge (low vertex, high vertex) first
        var la = new List<byte>(); var lb = new List<byte>(); var l0 = new List<byte>(); var l1 = new List<byte>();
        for (int f = 0; f < faceCount; f++)
            for (int t = start[f]; t < start[f + 1]; t++)
            {
                int a = index[t], b = index[t + 1 == start[f + 1] ? start[f] : t + 1];
                if (a > b) (a, b) = (b, a);
                ref int other = ref first[a * V + b];
                if (other == 0) { other = f + 1; continue; }
                la.Add((byte)a); lb.Add((byte)b); l0.Add((byte)(other - 1)); l1.Add((byte)f);
            }
        return new SoftHullEdges(la.Count, [.. la], [.. lb], [.. l0], [.. l1]);
    }

    // Box and cylinder topologies (the vertex and face numbering of SoftHull.Build does not depend on the sizes).
    internal static readonly SoftHullEdges Box = Of(new SoftShapeInfo { Kind = SoftShapeKind.Box, Rotation = SoftMatrix3.FromRotation(SoftQuaternion.Identity), Extent = new(1f, 1f, 1f) });
    private static readonly SoftHullEdges[] cylinders = Cylinders();

    internal static SoftHullEdges Cylinder(int segments) => cylinders[segments];

    private static SoftHullEdges[] Cylinders()
    {
        var all = new SoftHullEdges[SoftHull.MaxSegments + 1];
        for (int n = 3; n <= SoftHull.MaxSegments; n++)
            all[n] = Of(new SoftShapeInfo { Kind = SoftShapeKind.Cylinder, Rotation = SoftMatrix3.FromRotation(SoftQuaternion.Identity), Extent = new(1f, 1f, 1f), Segments = n });
        return all;
    }

    private static SoftHullEdges Of(in SoftShapeInfo s)
    {
        SoftHull h = default;
        SoftHull.Build(s, ref h);
        Span<int> start = stackalloc int[h.FaceCount + 1];
        for (int f = 0; f <= h.FaceCount; f++) start[f] = h.Start[f];
        Span<byte> index = stackalloc byte[h.Start[h.FaceCount]];
        for (int t = 0; t < index.Length; t++) index[t] = h.Index[t];
        return FromFaces(start, index, h.FaceCount);
    }
}
