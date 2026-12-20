using System.Runtime.CompilerServices;

namespace Engine.Physics.SoftStep;

// J24b: convex polyhedra for the narrow phase. A box or a cylinder (a prism of N sides along local Y,
// a frustum when the radii differ) is expanded per pair into world vertices, faces and edge
// directions; pairs with a cylinder are found by a separating-axis test over the face normals and
// the edge cross products, and their contact points by clipping the incident face against the
// side planes of the reference face (the box/box pair keeps its own code in SoftCollide).
// J24c: a general convex polyhedron (SoftConvexShape) is expanded the same way; pairs with one test
// only the edge pairs whose arcs cross on the Gauss map (the edge pairs that bound the Minkowski
// difference), with the edges and their two faces from SoftHullEdges.
[InlineArray(SoftHull.MaxVertices)]
internal struct HullVectors
{
    private SoftVector3 element;
}

[InlineArray(SoftHull.MaxFaces)]
internal struct HullFaceVectors
{
    private SoftVector3 element;
}

[InlineArray(SoftHull.MaxFaces)]
internal struct HullFaceFloats
{
    private float element;
}

[InlineArray(SoftHull.MaxFaces + 1)]
internal struct HullFaceStarts
{
    private int element;
}

[InlineArray(SoftHull.MaxIndices)]
internal struct HullIndices
{
    private byte element;
}

[InlineArray(SoftHull.MaxClip)]
internal struct HullClipPoints
{
    private SoftVector3 element;
}

[InlineArray(SoftHull.MaxClip)]
internal struct HullClipIds
{
    private uint element;
}

[InlineArray(SoftHull.MaxClip)]
internal struct HullClipFloats
{
    private float element;
}

internal partial struct SoftHull
{
    // J24c: faces and indices for a convex polyhedron of MaxVertices vertices with triangle faces (2V - 4 faces, 2E = 6V - 12
    // indices); a cylinder needs MaxSegments + 2 faces and 6 MaxSegments indices.
    internal const int MaxSegments = 32, MaxVertices = 2 * MaxSegments, MaxFaces = 2 * MaxVertices - 4, MaxIndices = 6 * MaxVertices - 12,
        MaxClip = 2 * MaxVertices + 8;
    /// <summary>J24d: the last incident face stays while its normal is this close (cosine) to the most anti-parallel one.</summary>
    internal const float IncidentHold = 0.01f;

    internal SoftVector3 Center;
    internal int VertexCount, FaceCount, EdgeCount;
    internal HullVectors V;          // world vertices
    internal HullFaceVectors N;      // world outward unit normals
    internal HullFaceFloats D;       // dot(N[f], x) = D[f] on face f, < inside
    internal HullFaceStarts Start;   // face f: Index[Start[f] .. Start[f + 1]), a cycle around the face
    internal HullIndices Index;
    internal HullVectors E;          // edge directions (world, unit length)

    // ---------- construction ----------

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void Build(in SoftShapeInfo s, ref SoftHull h)
    {
        h.Center = s.Center;
        if (s.Kind == SoftShapeKind.Cylinder) BuildCylinder(s, ref h);
        else if (s.Kind == SoftShapeKind.Convex) BuildConvex(s, ref h);
        else BuildBox(s, ref h);
    }

    // J24c: the shape's hull (relative to its centre of mass) moved to the body.
    private static void BuildConvex(in SoftShapeInfo s, ref SoftHull h)
    {
        var c = s.Convex!;
        SoftMatrix3 r = s.Rotation;
        var hv = c.HV;
        for (int k = 0; k < hv.Length; k++) h.V[k] = s.Center + r.Transform(hv[k]);
        h.VertexCount = hv.Length;
        var hn = c.HN; var hd = c.HD; var start = c.HStart; var index = c.HIndex;
        for (int f = 0; f < hn.Length; f++)
        {
            SoftVector3 n = r.Transform(hn[f]);
            h.N[f] = n;
            h.D[f] = hd[f] + SoftVector3.Dot(n, s.Center);
            h.Start[f] = start[f];
        }
        h.FaceCount = hn.Length;
        h.Start[hn.Length] = start[hn.Length];
        for (int t = 0; t < index.Length; t++) h.Index[t] = index[t];
        h.EdgeCount = 0;   // the general pair test uses SoftHullEdges
    }

    internal static SoftHullEdges EdgesOf(in SoftShapeInfo s) =>
        s.Kind == SoftShapeKind.Convex ? s.Convex!.Edges : s.Kind == SoftShapeKind.Cylinder ? SoftHullEdges.Cylinder(s.Segments) : SoftHullEdges.Box;

    private static void BuildBox(in SoftShapeInfo s, ref SoftHull h)
    {
        SoftVector3 ux = s.Rotation.Column(0), uy = s.Rotation.Column(1), uz = s.Rotation.Column(2);
        SoftVector3 ex = ux * s.Extent.X, ey = uy * s.Extent.Y, ez = uz * s.Extent.Z;
        for (int k = 0; k < 8; k++)
            h.V[k] = s.Center + ((k & 1) != 0 ? ex : -ex) + ((k & 2) != 0 ? ey : -ey) + ((k & 4) != 0 ? ez : -ez);
        h.VertexCount = 8;
        h.FaceCount = 6;
        int o = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            SoftVector3 u = axis == 0 ? ux : axis == 1 ? uy : uz;
            float e = s.Extent[axis];
            for (int side = 0; side < 2; side++)
            {
                int f = axis * 2 + side;
                int bit = side == 0 ? 1 << axis : 0;
                SoftVector3 n = side == 0 ? u : -u;
                h.N[f] = n;
                h.D[f] = SoftVector3.Dot(n, s.Center) + e;
                h.Start[f] = o;
                // The other two bits around the face: 00, 01, 11, 10.
                int b1 = axis == 0 ? 2 : 1, b2 = axis == 2 ? 2 : 4;
                h.Index[o++] = (byte)bit;
                h.Index[o++] = (byte)(bit | b1);
                h.Index[o++] = (byte)(bit | b1 | b2);
                h.Index[o++] = (byte)(bit | b2);
            }
        }
        h.Start[6] = o;
        h.E[0] = ux; h.E[1] = uy; h.E[2] = uz;
        h.EdgeCount = 3;
    }

    private static void BuildCylinder(in SoftShapeInfo s, ref SoftHull h)
    {
        int n = s.Segments;
        float rt = s.Extent.X, hh = s.Extent.Y, rb = s.Extent.Z;
        SoftMatrix3 r = s.Rotation;
        float step = SoftMath.TwoPi / n;
        for (int k = 0; k < n; k++)
        {
            SoftMath.SinCos(step * k, out float sin, out float cos);
            h.V[k] = s.Center + r.Transform(new SoftVector3(rt * sin, hh, rt * cos));
            h.V[n + k] = s.Center + r.Transform(new SoftVector3(rb * sin, -hh, rb * cos));
        }
        h.VertexCount = 2 * n;
        h.FaceCount = n + 2;
        int o = 0;
        SoftVector3 up = r.Column(1);
        h.N[0] = up; h.D[0] = SoftVector3.Dot(up, s.Center) + hh; h.Start[0] = o;
        for (int k = 0; k < n; k++) h.Index[o++] = (byte)k;
        h.N[1] = -up; h.D[1] = -SoftVector3.Dot(up, s.Center) + hh; h.Start[1] = o;
        for (int k = n - 1; k >= 0; k--) h.Index[o++] = (byte)(n + k);
        for (int k = 0; k < n; k++)
        {
            int k1 = k + 1 == n ? 0 : k + 1;
            int f = 2 + k;
            h.Start[f] = o;
            h.Index[o++] = (byte)k; h.Index[o++] = (byte)(n + k); h.Index[o++] = (byte)(n + k1); h.Index[o++] = (byte)k1;
            SoftVector3 a = h.V[k], b = h.V[n + k], c = h.V[k1];
            SoftVector3 normal = SoftVector3.Cross(b - a, c - a).NormalizeOr(up);
            if (SoftVector3.Dot(normal, a - s.Center) < 0f) normal = -normal;
            h.N[f] = normal;
            h.D[f] = SoftVector3.Dot(normal, a);
        }
        h.Start[n + 2] = o;
        // Edge directions: the ring edges (opposite edges are parallel for even n) and the side edges (one
        // direction for a straight cylinder).
        int e = 0;
        int ring = (n & 1) == 0 ? n / 2 : n;
        for (int k = 0; k < ring; k++) h.E[e++] = (h.V[k + 1 == n ? 0 : k + 1] - h.V[k]).NormalizeOr(r.Column(0));
        if (rt == rb) h.E[e++] = up;
        else for (int k = 0; k < n; k++) h.E[e++] = (h.V[n + k] - h.V[k]).NormalizeOr(up);
        h.EdgeCount = e;
    }

    internal float MinDot(SoftVector3 n)
    {
        float best = 3.4e38f;
        for (int k = 0; k < VertexCount; k++) best = SoftMath.Min(best, SoftVector3.Dot(n, V[k]));
        return best;
    }

    internal float MaxDot(SoftVector3 n)
    {
        float best = -3.4e38f;
        for (int k = 0; k < VertexCount; k++) best = SoftMath.Max(best, SoftVector3.Dot(n, V[k]));
        return best;
    }

    private int MinVertex(SoftVector3 n)
    {
        int best = 0; float d = SoftVector3.Dot(n, V[0]);
        for (int k = 1; k < VertexCount; k++)
        {
            float dk = SoftVector3.Dot(n, V[k]);
            if (dk < d) { d = dk; best = k; }
        }
        return best;
    }

    private int MostAligned(SoftVector3 n)
    {
        int best = 0; float d = -3.4e38f;
        for (int f = 0; f < FaceCount; f++)
        {
            float df = SoftVector3.Dot(N[f], n);
            if (df > d) { d = df; best = f; }
        }
        return best;
    }

    // ---------- mass properties ----------

    /// <summary>Volume and principal moments (per unit density) of a cylinder prism about its centre: Ix = Iz (a
    /// regular polygon has an isotropic second moment), Iy about the axis. Closed forms over the linear radius.</summary>
    internal static void CylinderMass(float rt, float hh, float rb, int segments, out float volume, out float ixz, out float iy)
    {
        SoftMath.SinCos(SoftMath.TwoPi / segments, out float sin, out float cos);
        float k = 0.5f * segments * sin;                          // polygon area = k r^2
        float c = segments * sin * (2f + cos) / 12f;               // polar second moment = c r^4
        float a = rb, b = rt - rb, height = 2f * hh;
        float r2 = height * (rb * rb + rb * rt + rt * rt) / 3f;   // integral of r^2 over y
        float r4 = height * (rb * rb * rb * rb + rb * rb * rb * rt + rb * rb * rt * rt + rb * rt * rt * rt + rt * rt * rt * rt) / 5f;
        float r2y2 = height * hh * hh * (a * a / 3f + a * b / 3f + 2f * b * b / 15f);
        volume = k * r2;
        iy = c * r4;
        ixz = 0.5f * c * r4 + k * r2y2;
    }

    // ---------- narrow phase ----------

    /// <summary>Plane (A) against a hull (B): vertices within the margin, reduced to four.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void PlaneHull(SoftVector3 n, float offset, in SoftShapeInfo b, float margin, ref SoftManifoldOut m, in HeldFeatures held = default)
    {
        SoftHull h = default;
        Build(b, ref h);
        ClipBuffer c = default;
        for (int k = 0; k < h.VertexCount; k++)
        {
            SoftVector3 v = h.V[k];
            float dist = SoftVector3.Dot(n, v) - offset;
            if (dist > margin) continue;
            c.Add(v - n * (0.5f * dist), dist, (uint)k);
        }
        m.Count = 0;
        m.Normal = n;
        c.ReduceInto(n, ref m, held);
    }

    /// <summary>Hull against sphere; <paramref name="hullIsA"/> says which side the hull is on (normal from A to B).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void HullSphere(in SoftShapeInfo hull, in SoftShapeInfo sphere, bool hullIsA, float margin, ref SoftManifoldOut m)
    {
        m.Count = 0;
        SoftHull h = default;
        Build(hull, ref h);
        float radius = sphere.Extent.X;
        SoftVector3 c = sphere.Center;
        int inside = 0; float insideS = -3.4e38f;
        float bestD2 = 3.4e38f; SoftVector3 bestP = default; uint bestId = 0;
        for (int f = 0; f < h.FaceCount; f++)
        {
            SoftVector3 n = h.N[f];
            float s = SoftVector3.Dot(n, c) - h.D[f];
            if (s > insideS) { insideS = s; inside = f; }
            if (!(s > 0f)) continue;
            // Closest point of face f: the projection when it lies inside every edge, else the closest edge point.
            SoftVector3 q = c - n * s;
            int start = h.Start[f], end = h.Start[f + 1];
            bool within = true;
            float edgeD2 = 3.4e38f; SoftVector3 edgeP = default; uint edgeId = 0;
            for (int t = start; t < end; t++)
            {
                SoftVector3 p0 = h.V[h.Index[t]], p1 = h.V[h.Index[t + 1 == end ? start : t + 1]];
                SoftVector3 e = p1 - p0;
                SoftVector3 outward = SoftVector3.Cross(e, n);
                if (SoftVector3.Dot(outward, q - p0) > 0f) within = false;
                float ee = e.LengthSquared();
                float u = ee > 0f ? SoftMath.Clamp(SoftVector3.Dot(c - p0, e) / ee, 0f, 1f) : 0f;
                SoftVector3 x = p0 + e * u;
                float d2 = (c - x).LengthSquared();
                if (d2 < edgeD2) { edgeD2 = d2; edgeP = x; edgeId = 0x100u | (uint)(t - start); }
            }
            float bd2; SoftVector3 bp; uint bid;
            if (within) { bd2 = s * s; bp = q; bid = 0; }
            else { bd2 = edgeD2; bp = edgeP; bid = edgeId; }
            if (bd2 < bestD2) { bestD2 = bd2; bestP = bp; bestId = ((uint)f << 12) | bid; }
        }
        SoftVector3 normal; float sep; SoftVector3 surface; uint id;
        if (!(insideS > 0f))
        {
            // Centre inside the hull: out through the nearest face.
            normal = h.N[inside];
            sep = insideS - radius;
            surface = c - normal * insideS;
            id = 0x800000u | (uint)inside;
        }
        else
        {
            float dist = SoftMath.Sqrt(bestD2);
            normal = dist > 1e-6f ? (c - bestP) * (1f / dist) : h.N[(int)(bestId >> 12)];
            sep = dist - radius;
            surface = bestP;
            id = bestId;
        }
        if (sep > margin) return;
        m.Normal = hullIsA ? normal : -normal;
        m.Add(surface + normal * (0.5f * sep), sep, id);
    }

    /// <summary>
    /// Two hulls (at least one a cylinder): separating axes over both face sets and the edge cross products, then the
    /// incident face clipped against the reference face (normal from A to B). <paramref name="held"/>: the last points (see ContactOf).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void HullHull(in SoftShapeInfo sa, in SoftShapeInfo sb, float margin, ref SoftManifoldOut m, in HeldFeatures held)
    {
        m.Count = 0;
        SoftHull a = default, b = default;
        Build(sa, ref a);
        Build(sb, ref b);
        float bestA = -3.4e38f; int faceA = 0;
        for (int f = 0; f < a.FaceCount; f++)
        {
            float s = b.MinDot(a.N[f]) - a.D[f];
            if (s > margin) return;
            if (s > bestA) { bestA = s; faceA = f; }
        }
        float bestB = -3.4e38f; int faceB = 0;
        for (int f = 0; f < b.FaceCount; f++)
        {
            float s = a.MinDot(b.N[f]) - b.D[f];
            if (s > margin) return;
            if (s > bestB) { bestB = s; faceB = f; }
        }
        SoftVector3 d = b.Center - a.Center;
        float bestE = -3.4e38f; SoftVector3 edgeN = default;
        for (int i = 0; i < a.EdgeCount; i++)
        {
            for (int j = 0; j < b.EdgeCount; j++)
            {
                SoftVector3 axis = SoftVector3.Cross(a.E[i], b.E[j]);
                float l2 = axis.LengthSquared();
                if (!(l2 > 1e-6f)) continue;
                SoftVector3 n = axis * (1f / SoftMath.Sqrt(l2));
                if (SoftVector3.Dot(n, d) < 0f) n = -n;
                float s = b.MinDot(n) - a.MaxDot(n);
                if (s > margin) return;
                if (s > bestE) { bestE = s; edgeN = n; }
            }
        }

        ContactOf(ref a, ref b, bestA, faceA, bestB, faceB, bestE, edgeN, margin, ref m, held);
    }

    /// <summary>
    /// J24c: two hulls, at least one a general convex polyhedron. As <see cref="HullHull"/>, but the edge axes are only the
    /// edge pairs whose arcs cross on the Gauss map (a face of the Minkowski difference); the others cannot separate the
    /// hulls more than the face axes.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void HullHullGeneral(in SoftShapeInfo sa, in SoftShapeInfo sb, float margin, ref SoftManifoldOut m, in HeldFeatures held)
    {
        m.Count = 0;
        SoftHull a = default, b = default;
        Build(sa, ref a);
        Build(sb, ref b);
        if (!GeneralAxes(ref a, EdgesOf(sa), ref b, EdgesOf(sb), margin, out float bestA, out int faceA, out float bestB, out int faceB,
            out float bestE, out SoftVector3 edgeN)) return;
        ContactOf(ref a, ref b, bestA, faceA, bestB, faceB, bestE, edgeN, margin, ref m, held);
    }

    // J24d: the axes of the general pair test (false when an axis separates the hulls by more than the margin).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool GeneralAxes(ref SoftHull a, SoftHullEdges ea, ref SoftHull b, SoftHullEdges eb, float margin,
        out float bestA, out int faceA, out float bestB, out int faceB, out float bestE, out SoftVector3 edgeN)
    {
        bestA = -3.4e38f; faceA = 0; bestB = -3.4e38f; faceB = 0; bestE = -3.4e38f; edgeN = default;
        for (int f = 0; f < a.FaceCount; f++)
        {
            float s = b.MinDot(a.N[f]) - a.D[f];
            if (s > margin) return false;
            if (s > bestA) { bestA = s; faceA = f; }
        }
        for (int f = 0; f < b.FaceCount; f++)
        {
            float s = a.MinDot(b.N[f]) - b.D[f];
            if (s > margin) return false;
            if (s > bestB) { bestB = s; faceB = f; }
        }
        for (int i = 0; i < ea.Count; i++)
        {
            SoftVector3 pa = a.V[ea.A[i]], da = a.V[ea.B[i]] - pa;
            SoftVector3 n0 = a.N[ea.F0[i]], n1 = a.N[ea.F1[i]];
            SoftVector3 bxa = SoftVector3.Cross(n1, n0);
            float la = da.LengthSquared();
            for (int j = 0; j < eb.Count; j++)
            {
                // B's normals negated: the arc of edge j on the Gauss map of A - B.
                SoftVector3 c = -b.N[eb.F0[j]], d = -b.N[eb.F1[j]];
                float cba = SoftVector3.Dot(c, bxa), dba = SoftVector3.Dot(d, bxa);
                if (!(cba * dba < 0f)) continue;
                SoftVector3 dxc = SoftVector3.Cross(d, c);
                float adc = SoftVector3.Dot(n0, dxc), bdc = SoftVector3.Dot(n1, dxc);
                if (!(adc * bdc < 0f && cba * bdc > 0f)) continue;
                SoftVector3 pb = b.V[eb.A[j]], db = b.V[eb.B[j]] - pb;
                SoftVector3 axis = SoftVector3.Cross(da, db);
                float l2 = axis.LengthSquared();
                if (!(l2 > 1e-6f * la * db.LengthSquared())) continue;   // parallel edges: the face axes cover them
                SoftVector3 n = axis * (1f / SoftMath.Sqrt(l2));
                if (SoftVector3.Dot(n, pa - a.Center) < 0f) n = -n;
                float s = SoftVector3.Dot(n, pb - pa);
                if (s > margin) return false;
                if (s > bestE) { bestE = s; edgeN = n; }
            }
        }
        return true;
    }

    // The reference face (or the edge axis) and the clipped contact points, from the best separations of the axes.
    // J24d: <paramref name="held"/> are the features of the pair's last points. Its kind (reference face of A or B, or the
    // edge axis), its reference face, its incident face and its points are kept while another is better only by a hold
    // tolerance: nearly equal choices (flush faces, an edge axis close to a face axis) swapped every few ticks, each swap
    // gave other feature ids (no warm start) and a slightly other normal, and a pile of rocks never fell asleep.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ContactOf(ref SoftHull a, ref SoftHull b, float bestA, int faceA, float bestB, int faceB, float bestE, SoftVector3 edgeN,
        float margin, ref SoftManifoldOut m, in HeldFeatures held)
    {
        const float FaceTolerance = 0.0005f, EdgeTolerance = 0.005f;
        uint last = held.Count > 0 ? held.First : 0u;
        bool lastResort = held.Count > 0 && (last & ResortMask) == ResortFlag;
        bool lastEdge = held.Count > 0 && !lastResort && (last & SoftCollide.FlagEdge) != 0;
        int prefer = held.Count == 0 || lastResort || lastEdge ? -1 : (last & SoftCollide.FlagReferenceB) != 0 ? 1 : 0;
        bool referenceB = prefer switch
        {
            1 => !(bestA > bestB + SoftCollide.HoldTolerance),
            0 => bestB > bestA + SoftCollide.HoldTolerance,
            _ => bestB > bestA + FaceTolerance,
        };
        float bestFace = referenceB ? bestB : bestA;
        bool edgeFirst = bestE > bestFace + EdgeTolerance - (lastEdge ? SoftCollide.HoldTolerance : 0f);
        // The last reference face, when it is on the same side and still within the hold tolerance of the best.
        if (!edgeFirst && prefer == (referenceB ? 1 : 0))
        {
            int held0 = (int)((last >> 22) & 0x7Fu);
            if (referenceB ? held0 < b.FaceCount && held0 != faceB && a.MinDot(b.N[held0]) - b.D[held0] >= bestB - SoftCollide.HoldTolerance
                : held0 < a.FaceCount && held0 != faceA && b.MinDot(a.N[held0]) - a.D[held0] >= bestA - SoftCollide.HoldTolerance)
            {
                if (referenceB) faceB = held0; else faceA = held0;
            }
        }
        int incident = held.Count > 0 && !lastResort ? (int)(((last >> 16) & 63u) | (((last >> 29) & 1u) << 6)) : -1;
        uint mode = last & (SoftCollide.FlagEdge | SoftCollide.FlagReferenceB);
        if (edgeFirst) EdgeClip(ref a, ref b, edgeN, margin, ref m, held, incident, mode);
        else Face(ref a, ref b, referenceB, referenceB ? faceB : faceA, margin, ref m, held, incident, mode);
        if (m.Count == 0 && !edgeFirst) Face(ref a, ref b, !referenceB, referenceB ? faceA : faceB, margin, ref m, held, incident, mode);
        if (m.Count == 0 && !edgeFirst && bestE > -3.4e38f) EdgeClip(ref a, ref b, edgeN, margin, ref m, held, incident, mode);
        float bound = SoftMath.Max(SoftMath.Max(bestA, bestB), bestE);
        if (m.Count == 0)
        {
            // Last resort: the deepest vertex of B along the best axis, with that axis' separation (the last one while it is
            // within the hold tolerance).
            SoftVector3 n = edgeFirst ? edgeN : referenceB ? -b.N[faceB] : a.N[faceA];
            int v = b.MinVertex(n);
            int lastV = (int)(last & 0xFFFFu);
            if (lastResort && lastV < b.VertexCount && SoftVector3.Dot(n, b.V[lastV]) <= SoftVector3.Dot(n, b.V[v]) + SoftCollide.HoldTolerance) v = lastV;
            m.Normal = n;
            m.Add(b.V[v] - n * (0.5f * bound), bound, ResortFlag | (uint)v);
        }
        for (int k = 0; k < m.Count; k++) m.Separation[k] = SoftMath.Max(m.Separation[k], bound);
    }

    // A last-resort point: bit 29 with no face and no flag bits (an incident face of 64 or more always has a reference face
    // or flags beside it only when the reference face is 0; the clip then also has vertex bits, which the resort test ignores).
    private const uint ResortMask = 0xFFFF0000u, ResortFlag = 1u << 29;

    private static void Face(ref SoftHull a, ref SoftHull b, bool referenceB, int face, float margin, ref SoftManifoldOut m,
        in HeldFeatures held, int incident, uint mode)
    {
        if (!referenceB) Clip(ref a, ref b, face, margin, 0u, default, false, ref m, held, incident, mode);
        else
        {
            Clip(ref b, ref a, face, margin, SoftCollide.FlagReferenceB, default, false, ref m, held, incident, mode);
            m.Normal = -m.Normal;
        }
    }

    private static void EdgeClip(ref SoftHull a, ref SoftHull b, SoftVector3 n, float margin, ref SoftManifoldOut m,
        in HeldFeatures held, int incident, uint mode)
    {
        int fa = a.MostAligned(n), fb = b.MostAligned(-n);
        if (SoftVector3.Dot(a.N[fa], n) >= -SoftVector3.Dot(b.N[fb], n)) Clip(ref a, ref b, fa, margin, SoftCollide.FlagEdge, n, true, ref m, held, incident, mode);
        else
        {
            Clip(ref b, ref a, fb, margin, SoftCollide.FlagEdge | SoftCollide.FlagReferenceB, -n, true, ref m, held, incident, mode);
            m.Normal = -m.Normal;
        }
    }

    // Reference face f of r, incident face of o (most anti-parallel to the normal); normal from r to o. With useAlong the
    // manifold normal is <paramref name="along"/> and each separation is the distance to the reference face along it.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Clip(ref SoftHull r, ref SoftHull o, int f, float margin, uint flags, SoftVector3 along, bool useAlong, ref SoftManifoldOut m,
        in HeldFeatures held, int incident, uint mode)
    {
        SoftVector3 face = r.N[f];
        SoftVector3 n = useAlong ? along : face;
        float faceAlong = useAlong ? SoftVector3.Dot(face, n) : 1f;
        if (!(faceAlong > 1e-3f)) { m.Count = 0; return; }
        int inc = 0; float bestDot = 3.4e38f;
        for (int g = 0; g < o.FaceCount; g++)
        {
            float dg = SoftVector3.Dot(o.N[g], n);
            if (dg < bestDot) { bestDot = dg; inc = g; }
        }
        // J24d: the last incident face while it faces the normal nearly as well (same reference side and kind only).
        if (incident >= 0 && incident < o.FaceCount && incident != inc && mode == flags && SoftVector3.Dot(o.N[incident], n) <= bestDot + IncidentHold)
            inc = incident;
        ClipBuffer poly = default, next = default;
        for (int t = o.Start[inc]; t < o.Start[inc + 1]; t++) poly.Add(o.V[o.Index[t]], 0f, o.Index[t]);
        // Side planes of the reference face, outward, with the clip skin of the box code.
        int start = r.Start[f], end = r.Start[f + 1];
        SoftVector3 centre = default;
        for (int t = start; t < end; t++) centre = centre + r.V[r.Index[t]];
        centre = centre * (1f / (end - start));
        for (int t = start; t < end && poly.Count > 0; t++)
        {
            SoftVector3 p0 = r.V[r.Index[t]], p1 = r.V[r.Index[t + 1 == end ? start : t + 1]];
            SoftVector3 side = SoftVector3.Cross(p1 - p0, face).NormalizeOr(default);
            if (SoftVector3.Dot(side, centre - p0) > 0f) side = -side;
            next.Count = 0;
            poly.ClipTo(ref next, side, SoftVector3.Dot(side, p0) + SoftCollide.ClipSkin, t - start);
            poly = next;
        }
        // J24c: an incident face of 64 or more (a convex polyhedron) puts its top bit in bit 29 (face ids below 64 as before).
        uint baseId = flags | ((uint)f << 22) | ((uint)(inc & 63) << 16) | ((uint)(inc >> 6) << 29);
        float faceOffset = r.D[f];
        ClipBuffer kept = default;
        for (int k = 0; k < poly.Count; k++)
        {
            SoftVector3 x = poly.P[k];
            float sep = (SoftVector3.Dot(face, x) - faceOffset) / faceAlong;
            if (sep > margin) continue;
            kept.Add(x - n * (0.5f * sep), sep, baseId | (poly.Id[k] & 0xFFFFu));
        }
        m.Count = 0;
        m.Normal = n;
        kept.ReduceInto(n, ref m, held);
    }

    // ---------- ray ----------

    /// <summary>Segment from + t d (t in 0..1) against the hull: entry parameter and face normal; false when it misses or starts inside.</summary>
    internal static bool Raycast(in SoftShapeInfo s, SoftVector3 from, SoftVector3 d, out float t, out SoftVector3 normal)
    {
        SoftHull h = default;
        Build(s, ref h);
        float enter = 0f, exit = 1f; int face = -1;
        t = 0f; normal = default;
        for (int f = 0; f < h.FaceCount; f++)
        {
            float denom = SoftVector3.Dot(h.N[f], d), dist = h.D[f] - SoftVector3.Dot(h.N[f], from);
            if (denom == 0f) { if (dist < 0f) return false; continue; }
            float tf = dist / denom;
            if (denom < 0f) { if (tf > enter) { enter = tf; face = f; } }
            else if (tf < exit) exit = tf;
            if (enter > exit) return false;
        }
        if (face < 0) return false;   // starts inside
        t = enter; normal = h.N[face];
        return true;
    }
}

// Points before the reduction to four (more than the eight of SoftManifoldOut).
internal struct ClipBuffer
{
    internal int Count;
    internal HullClipPoints P;
    internal HullClipFloats S;
    internal HullClipIds Id;

    internal void Add(SoftVector3 p, float separation, uint id)
    {
        if (Count >= SoftHull.MaxClip) return;
        P[Count] = p; S[Count] = separation; Id[Count] = id; Count++;
    }

    // Sutherland-Hodgman against dot(n, x) <= offset; intersection ids mix the end ids and the plane (as in SoftCollide.Clip).
    internal void ClipTo(ref ClipBuffer output, SoftVector3 n, float offset, int plane)
    {
        int count = Count;
        for (int k = 0; k < count; k++)
        {
            int k2 = k + 1 == count ? 0 : k + 1;
            SoftVector3 p = P[k], q = P[k2];
            float dp = SoftVector3.Dot(n, p) - offset, dq = SoftVector3.Dot(n, q) - offset;
            if (dp <= 0f) output.Add(p, 0f, Id[k]);
            if ((dp <= 0f) != (dq <= 0f))
            {
                float t = dp / (dp - dq);
                uint id = ((Id[k] * 0x9E3779B1u) ^ (Id[k2] * 0x85EBCA77u) ^ ((uint)(plane + 1) * 0xC2B2AE3Du)) >> 16;
                output.Add(p + (q - p) * t, 0f, id);
            }
        }
    }

    /// <summary>Keeps up to four points as SoftCollide.Reduce does (deepest, farthest, two largest areas), in their order. A
    /// cylinder's ring gives many points of nearly the same depth and spacing: near ties (within the tolerances) keep the
    /// lower index, so rounding does not pick another set every tick (that would change the feature ids and lose the warm
    /// start).</summary>
    internal void ReduceInto(SoftVector3 normal, ref SoftManifoldOut m, in HeldFeatures held = default)
    {
        int n = Count;
        if (n <= 4)
        {
            for (int k = 0; k < n; k++) m.Add(P[k], S[k], Id[k]);
            return;
        }
        // J24d: a point of the last manifold (held) wins ties by HeldGain: it gives way only to one deeper by DepthHold, or
        // farther / of a larger area by that factor (points on flush faces otherwise swapped every few ticks).
        Span<bool> wasHeld = stackalloc bool[n];
        for (int k = 0; k < n; k++) wasHeld[k] = held.Contains(Id[k]);
        int p0 = 0;
        for (int k = 1; k < n; k++)
            if (S[k] - (wasHeld[k] ? DepthHold : 0f) < S[p0] - (wasHeld[p0] ? DepthHold : 0f) - DepthTie) p0 = k;
        // J24d: the points within SupportBand of the deepest come first (the support); the others (speculative points above the
        // surface) only fill the places the support leaves. Chosen by area alone, a rock whose hull has five or more vertices near
        // the ground kept a speculative point and dropped a loaded one inside the triangle of the rest; the dropped point sank,
        // came back as the deepest, and the set swapped every few ticks (the pile never slept).
        float band = S[p0] + SupportBand;
        int p1 = -1, p2 = -1, p3 = -1;
        for (int pass = 0; pass < 2 && p3 < 0; pass++)
        {
            bool support = pass == 0;
            float best = -1f;
            if (p1 < 0)
            {
                for (int k = 0; k < n; k++)
                {
                    if (k == p0 || (S[k] <= band) != support) continue;
                    float dd = (P[k] - P[p0]).LengthSquared() * (wasHeld[k] ? HeldGain : 1f);
                    if (dd > best * (1f + RelativeTie)) { best = dd; p1 = k; }
                }
                if (p1 < 0) continue;
            }
            if (p2 < 0)
            {
                best = -3.4e38f;
                for (int k = 0; k < n; k++)
                {
                    if (k == p0 || k == p1 || (S[k] <= band) != support) continue;
                    float area = Gain(Area(normal, P[p0], P[p1], P[k]), wasHeld[k]);
                    if (area > best + RelativeTie * SoftMath.Abs(best)) { best = area; p2 = k; }
                }
                if (p2 < 0) continue;
            }
            best = -3.4e38f;
            for (int k = 0; k < n; k++)
            {
                if (k == p0 || k == p1 || k == p2 || (S[k] <= band) != support) continue;
                float o1 = -Area(normal, P[p0], P[p1], P[k]);
                float o2 = -Area(normal, P[p1], P[p2], P[k]);
                float o3 = -Area(normal, P[p2], P[p0], P[k]);
                float o = Gain(SoftMath.Max(o1, SoftMath.Max(o2, o3)), wasHeld[k]);
                if (o > best + RelativeTie * SoftMath.Abs(best)) { best = o; p3 = k; }
            }
        }
        for (int k = 0; k < n; k++)
            if (k == p0 || k == p1 || k == p2 || k == p3) m.Add(P[k], S[k], Id[k]);
    }

    // A held point's score grows by HeldGain (a negative area moves toward zero by the same factor).
    private static float Gain(float score, bool held) => !held ? score : score > 0f ? score * HeldGain : score * (1f / HeldGain);

    private const float DepthTie = 0.001f, RelativeTie = 0.001f, DepthHold = 0.001f, HeldGain = 1.1f;
    /// <summary>J24d: points this far above the deepest belong to the support, m (twice the default linear slop: resting points sit
    /// between the slop below the surface and the surface).</summary>
    internal const float SupportBand = 0.01f;

    private static float Area(SoftVector3 normal, SoftVector3 a, SoftVector3 b, SoftVector3 c) =>
        SoftVector3.Dot(SoftVector3.Cross(b - a, c - a), normal);
}

/// <summary>J24d: the features of a pair's last points (up to four), for the hull pairs to keep near-tied choices.</summary>
internal struct HeldFeatures
{
    internal int Count;
    internal uint First, Second, Third, Fourth;

    internal void Add(uint feature)
    {
        switch (Count)
        {
            case 0: First = feature; break;
            case 1: Second = feature; break;
            case 2: Third = feature; break;
            case 3: Fourth = feature; break;
            default: return;
        }
        Count++;
    }

    internal readonly bool Contains(uint feature) =>
        (Count > 0 && First == feature) || (Count > 1 && Second == feature) || (Count > 2 && Third == feature) || (Count > 3 && Fourth == feature);
}
