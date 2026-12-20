using System.Runtime.CompilerServices;

namespace Engine.Physics.SoftStep;

/// <summary>J24d: one triangle of a mesh for a pair, in world space.</summary>
internal struct SoftTriangle
{
    internal SoftVector3 V0, V1, V2;      // counter-clockwise about N
    internal SoftVector3 N;               // unit normal of the side the body is pushed to
    internal SoftVector3 Nb0, Nb1, Nb2;   // the neighbours' normals on N's side (edge k from V_k to V_k+1), zero for outer edges
    internal SoftVector3 D0, D1, D2;      // from each vertex to the floor of its solid (the column or the slab)
    internal bool Heightfield;

    internal readonly SoftVector3 Vertex(int k) => k == 0 ? V0 : k == 1 ? V1 : V2;
    internal readonly SoftVector3 Neighbour(int k) => k == 0 ? Nb0 : k == 1 ? Nb1 : Nb2;
}

// J24d: bodies against the triangles of a static mesh. A triangle is the top of a solid below it (a height field's column
// down to its floor, a triangle mesh's thin slab on the side away from the body), so the general hull test (SAT over the
// faces and the Gauss-map edge pairs, clipping) gives the contact of a box, cylinder or convex polyhedron with it. Its
// result is kept only when its normal is one this triangle may push along: its face normal, an outer edge's outward
// directions, or a convex join's directions between the two triangles' normals. Otherwise (a flat or concave join, the
// solid's floor) the triangle's face is the reference face: a body sliding over a join of two triangles does not catch on
// the join's walls.
internal partial struct SoftHull
{
    private static readonly SoftHullEdges prismEdges = PrismEdges();

    private static SoftHullEdges PrismEdges()
    {
        SoftHull h = default;
        BuildPrism(new SoftTriangle { V0 = new(0f, 0f, 0f), V1 = new(1f, 0f, 0f), V2 = new(0f, 1f, 0f), N = new(0f, 0f, 1f), D0 = new(0f, 0f, -1f), D1 = new(0f, 0f, -1f), D2 = new(0f, 0f, -1f) }, ref h);
        Span<int> start = stackalloc int[6];
        for (int f = 0; f <= 5; f++) start[f] = h.Start[f];
        Span<byte> index = stackalloc byte[18];
        for (int t = 0; t < 18; t++) index[t] = h.Index[t];
        return SoftHullEdges.FromFaces(start, index, 5);
    }

    // Six vertices (0..2 the triangle, 3..5 the floor below them), five faces: 0 the triangle, 1 the floor, 2 + k the wall
    // below edge k.
    internal static void BuildPrism(in SoftTriangle t, ref SoftHull h)
    {
        h.V[0] = t.V0; h.V[1] = t.V1; h.V[2] = t.V2;
        h.V[3] = t.V0 + t.D0; h.V[4] = t.V1 + t.D1; h.V[5] = t.V2 + t.D2;
        h.VertexCount = 6;
        h.Center = (h.V[0] + h.V[1] + h.V[2] + h.V[3] + h.V[4] + h.V[5]) * (1f / 6f);
        h.FaceCount = 5;
        h.N[0] = t.N;
        h.D[0] = SoftVector3.Dot(t.N, t.V0);
        SoftVector3 down = t.D0.NormalizeOr(-t.N);
        h.N[1] = down;
        h.D[1] = SoftVector3.Dot(down, h.V[3]);
        h.Start[0] = 0; h.Index[0] = 0; h.Index[1] = 1; h.Index[2] = 2;
        h.Start[1] = 3; h.Index[3] = 3; h.Index[4] = 5; h.Index[5] = 4;
        int o = 6;
        for (int k = 0; k < 3; k++)
        {
            int k1 = k == 2 ? 0 : k + 1;
            SoftVector3 wall = SoftVector3.Cross(h.V[3 + k] - h.V[k], h.V[k1] - h.V[k]).NormalizeOr(SoftVector3.Cross(h.V[k1] - h.V[k], t.N).NormalizeOr(down));
            h.N[2 + k] = wall;
            h.D[2 + k] = SoftVector3.Dot(wall, h.V[k]);
            h.Start[2 + k] = o;
            h.Index[o++] = (byte)k; h.Index[o++] = (byte)(3 + k); h.Index[o++] = (byte)(3 + k1); h.Index[o++] = (byte)k1;
        }
        h.Start[5] = o;
        h.EdgeCount = 0;
    }

    /// <summary>A box, cylinder or convex polyhedron (B) against a triangle (A: the mesh); normal from the mesh to the body.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void TriangleHull(in SoftTriangle t, in SoftShapeInfo sb, float margin, ref SoftManifoldOut m, in HeldFeatures held)
    {
        m.Count = 0;
        SoftHull a = default, b = default;
        BuildPrism(t, ref a);
        Build(sb, ref b);
        if (!GeneralAxes(ref a, prismEdges, ref b, EdgesOf(sb), margin, out float bestA, out int faceA, out float bestB, out int faceB,
            out float bestE, out SoftVector3 edgeN)) return;
        ContactOf(ref a, ref b, bestA, faceA, bestB, faceB, bestE, edgeN, margin, ref m, held);
        if (m.Count == 0 || Allows(t, ref a, m.Normal)) return;
        // Not a direction of this triangle: its face is the reference face (the incident face of the body clipped by the
        // triangle's sides). Nothing when the body is beside the triangle, and nothing for a body beside a height field's
        // column with its centre below the surface (the walls under the outer edges, or the neighbour's column, hold it).
        m.Count = 0;
        if (t.Heightfield)
        {
            SoftVector3 up = (-t.D0).NormalizeOr(t.N);
            if (SoftVector3.Dot(sb.Center - t.V0, t.N) < 0f && !Over(t, sb.Center, up)) return;
        }
        float s0 = b.MinDot(a.N[0]) - a.D[0];
        if (s0 > margin) return;
        uint last = held.Count > 0 ? held.First : 0u;
        bool lastResort = held.Count > 0 && (last & ResortMask) == ResortFlag;
        int incident = held.Count > 0 && !lastResort ? (int)(((last >> 16) & 63u) | (((last >> 29) & 1u) << 6)) : -1;
        Face(ref a, ref b, false, 0, margin, ref m, held, incident, last & (SoftCollide.FlagEdge | SoftCollide.FlagReferenceB));
        for (int k = 0; k < m.Count; k++) m.Separation[k] = SoftMath.Max(m.Separation[k], s0);
    }

    // Whether the triangle pushes along the normal: its face, or the edge or vertex the normal leaves the solid through
    // (the top vertices within a tolerance of the most extreme vertex along it) allows it.
    private static bool Allows(in SoftTriangle t, ref SoftHull a, SoftVector3 normal)
    {
        if (SoftVector3.Dot(normal, t.N) >= 1f - FaceCosine) return true;
        float best = -3.4e38f;
        for (int k = 0; k < 6; k++) best = SoftMath.Max(best, SoftVector3.Dot(a.V[k], normal));
        float size = SoftMath.Max((t.V1 - t.V0).LengthSquared(), SoftMath.Max((t.V2 - t.V1).LengthSquared(), (t.V0 - t.V2).LengthSquared()));
        float tol = SupportTolerance * SoftMath.Sqrt(size);
        int top = 0, count = 0;
        for (int k = 0; k < 3; k++)
            if (SoftVector3.Dot(a.V[k], normal) >= best - tol) { top |= 1 << k; count++; }
        return count switch
        {
            0 => false,   // the floor (or its edges): only through the face
            3 => true,
            2 => EdgeAllows(t, top == 3 ? 0 : top == 6 ? 1 : 2, normal),
            _ => VertexAllows(t, top == 1 ? 0 : top == 2 ? 1 : 2, normal),
        };
    }

    private const float FaceCosine = 1e-4f, SupportTolerance = 1e-3f, JoinTolerance = 1e-3f;

    private static bool VertexAllows(in SoftTriangle t, int k, SoftVector3 normal) =>
        EdgeAllows(t, k, normal) || EdgeAllows(t, k == 0 ? 2 : k - 1, normal);

    // Edge k (V_k to V_k+1): an outer edge allows the directions outward of it; a join only when convex (the neighbour bends
    // away) and the direction lies between the two normals (about the edge).
    private static bool EdgeAllows(in SoftTriangle t, int k, SoftVector3 normal)
    {
        SoftVector3 p = t.Vertex(k), q = t.Vertex(k == 2 ? 0 : k + 1);
        SoftVector3 e = (q - p).NormalizeOr(SoftVector3.UnitY);
        SoftVector3 outward = SoftVector3.Cross(e, t.N);
        if (SoftVector3.Dot(normal, outward) < -JoinTolerance) return false;
        SoftVector3 nb = t.Neighbour(k);
        if (nb.LengthSquared() == 0f) return true;
        float turn = SoftVector3.Dot(SoftVector3.Cross(t.N, nb), e);
        if (!(turn > JoinTolerance)) return false;   // flat or concave
        return SoftVector3.Dot(SoftVector3.Cross(t.N, normal), e) >= -JoinTolerance
            && SoftVector3.Dot(SoftVector3.Cross(normal, nb), e) >= -JoinTolerance;
    }

    /// <summary>A sphere (B) against a triangle (A: the mesh): the closest point of the triangle; normal from the mesh to the
    /// sphere. Features: 0 the face, 1 + k edge k, 4 + k vertex k.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void TriangleSphere(in SoftTriangle t, in SoftShapeInfo s, float margin, ref SoftManifoldOut m)
    {
        m.Count = 0;
        SoftVector3 c = s.Center, n = t.N;
        float r = s.Extent.X;
        float h = SoftVector3.Dot(c - t.V0, n);
        // Inside: over the triangle along its solid's side (a height field's columns stand along up, not along the normal).
        SoftVector3 axis = t.Heightfield ? (-t.D0).NormalizeOr(n) : n;
        bool inside = Over(t, c, axis);
        if (inside)
        {
            float sep = h - r;
            if (sep > margin) return;
            m.Normal = n;
            m.Add(c - n * h + n * (0.5f * sep), sep, 0u);
            return;
        }
        if (t.Heightfield && h < 0f)
        {
            // Below the surface beside this triangle: the walls of the column under its outer edges push sideways; beside a
            // join the neighbour's column holds the sphere.
            SphereWall(t, c, r, axis, margin, ref m);
            return;
        }
        // The closest point on the three edges.
        float bestD2 = 3.4e38f; SoftVector3 bestP = default; uint feature = 0;
        for (int k = 0; k < 3; k++)
        {
            SoftVector3 p = t.Vertex(k), e = t.Vertex(k == 2 ? 0 : k + 1) - p;
            float ee = e.LengthSquared();
            float u = ee > 0f ? SoftMath.Clamp(SoftVector3.Dot(c - p, e) / ee, 0f, 1f) : 0f;
            SoftVector3 x = p + e * u;
            float d2 = (c - x).LengthSquared();
            if (!(d2 < bestD2)) continue;
            bestD2 = d2; bestP = x;
            feature = u <= 0f ? 4u + (uint)k : u >= 1f ? 4u + (uint)(k == 2 ? 0 : k + 1) : 1u + (uint)k;
        }
        float dist = SoftMath.Sqrt(bestD2);
        float gap = dist - r;
        if (gap > margin) return;
        SoftVector3 normal = dist > 1e-6f ? (c - bestP) * (1f / dist) : n;
        bool allowed = SoftVector3.Dot(normal, n) >= 1f - FaceCosine
            || (feature < 4u ? EdgeAllows(t, (int)feature - 1, normal) : VertexAllows(t, (int)feature - 4, normal));
        if (!allowed) return;
        m.Normal = normal;
        m.Add(bestP + normal * (0.5f * gap), gap, feature);
    }

    // Whether a point is over the triangle along the axis (within its three sides).
    private static bool Over(in SoftTriangle t, SoftVector3 c, SoftVector3 axis)
    {
        for (int k = 0; k < 3; k++)
        {
            SoftVector3 p = t.Vertex(k), q = t.Vertex(k == 2 ? 0 : k + 1);
            if (SoftVector3.Dot(SoftVector3.Cross(q - p, axis), c - p) > 0f) return false;
        }
        return true;
    }

    // A sphere beside a height field's column, its centre below the surface: the nearest wall under an outer edge it is
    // outside of (features 7 + k).
    private static void SphereWall(in SoftTriangle t, SoftVector3 c, float r, SoftVector3 up, float margin, ref SoftManifoldOut m)
    {
        float bestGap = margin; int bestK = -1; SoftVector3 bestN = default, bestX = default;
        for (int k = 0; k < 3; k++)
        {
            if (t.Neighbour(k).LengthSquared() != 0f) continue;
            SoftVector3 p = t.Vertex(k), e = t.Vertex(k == 2 ? 0 : k + 1) - p;
            SoftVector3 d = k == 0 ? t.D0 : k == 1 ? t.D1 : t.D2;
            SoftVector3 wall = SoftVector3.Cross(d, e).NormalizeOr(SoftVector3.Cross(e, t.N).NormalizeOr(up));
            if (!(SoftVector3.Dot(c - p, wall) > 0f)) continue;   // not outside this wall
            float ee = e.LengthSquared();
            float u = ee > 0f ? SoftMath.Clamp(SoftVector3.Dot(c - p, e) / ee, 0f, 1f) : 0f;
            SoftVector3 x = p + e * u;
            // the closest point of the wall: on the vertical line under x, between the floor and the edge
            float above = SoftVector3.Dot(c - x, up), depth = -SoftVector3.Dot(d, up);
            SoftVector3 w = x + up * SoftMath.Clamp(above, -depth, 0f);
            SoftVector3 v = c - w;
            float dist = v.Length();
            float gap = dist - r;
            if (!(gap < bestGap)) continue;
            bestGap = gap; bestK = k; bestX = w; bestN = dist > 1e-6f ? v * (1f / dist) : wall;
        }
        if (bestK < 0) return;
        m.Normal = bestN;
        m.Add(bestX + bestN * (0.5f * bestGap), bestGap, 7u + (uint)bestK);
    }

    /// <summary>The segment from + d·[0, 1] against a triangle (both sides; with <paramref name="front"/> only from the
    /// side its normal faces): the fraction and the face normal toward the segment's start.</summary>
    internal static bool RayTriangle(SoftVector3 v0, SoftVector3 v1, SoftVector3 v2, SoftVector3 from, SoftVector3 d, bool front,
        out float t, out SoftVector3 normal)
    {
        t = 0f; normal = default;
        SoftVector3 e1 = v1 - v0, e2 = v2 - v0;
        SoftVector3 face = SoftVector3.Cross(e1, e2);
        float denom = SoftVector3.Dot(face, d);
        if (denom == 0f || (front && denom > 0f)) return false;
        float along = SoftVector3.Dot(face, v0 - from) / denom;
        if (!(along >= 0f && along <= 1f)) return false;
        SoftVector3 x = from + d * along;
        // inside: on the inner side of each edge (about the face normal)
        if (SoftVector3.Dot(SoftVector3.Cross(e1, x - v0), face) < 0f) return false;
        if (SoftVector3.Dot(SoftVector3.Cross(v2 - v1, x - v1), face) < 0f) return false;
        if (SoftVector3.Dot(SoftVector3.Cross(v0 - v2, x - v2), face) < 0f) return false;
        t = along;
        normal = (denom < 0f ? face : -face).NormalizeOr(SoftVector3.UnitY);
        return true;
    }
}
