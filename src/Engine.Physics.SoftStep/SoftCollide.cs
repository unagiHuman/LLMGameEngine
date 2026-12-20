using System.Runtime.CompilerServices;

namespace Engine.Physics.SoftStep;

/// <summary>Shape of one body at the start of the tick, as the narrow phase sees it.</summary>
internal struct SoftShapeInfo
{
    internal SoftShapeKind Kind;
    internal SoftVector3 Center;
    internal SoftMatrix3 Rotation;
    internal SoftVector3 Extent;   // box half extents, or (radius, 0, 0), or a cylinder's (top radius, half height, bottom radius)
    internal int Segments;         // J24b: a cylinder's sides
    internal SoftConvexShape? Convex;   // J24c: a convex polyhedron's hull (relative to its centre of mass)
}

/// <summary>Up to eight candidate points before reduction to four (all in world space).</summary>
internal struct SoftManifoldOut
{
    internal SoftVector3 Normal;   // from body A to body B
    internal int Count;
    internal Points8<SoftVector3> Point;   // midpoint between the two surfaces
    internal Points8<float> Separation;    // negative when penetrating
    internal Points8<uint> Feature;

    internal void Add(SoftVector3 point, float separation, uint feature)
    {
        if (Count >= 8) return;
        Point[Count] = point;
        Separation[Count] = separation;
        Feature[Count] = feature;
        Count++;
    }
}

[InlineArray(8)]
internal struct Points8<T>
{
    private T element;
}

/// <summary>
/// Narrow phase, run once per tick for every broad-phase pair. Results keep points
/// that are penetrating or closer than the pair's speculative margin. Feature ids
/// identify the same geometric point from tick to tick (warm start).
/// </summary>
internal static class SoftCollide
{
    internal const uint FlagReferenceB = 1u << 31;
    internal const uint FlagEdge = 1u << 30;
    /// <summary>A reference face kept from the last manifold yields only to one better by this much, m.</summary>
    internal const float HoldTolerance = 0.002f;
    /// <summary>
    /// Incident vertices up to this far outside the reference face are kept as they are
    /// (not cut): faces with coinciding edges (stacked boxes) keep the same points and ids
    /// while the edges move across each other by rounding, m.
    /// </summary>
    internal const float ClipSkin = 0.005f;

    // ---------- box / box ----------

    /// <summary>
    /// <paramref name="prefer"/>: the reference face of the pair in the last manifold (0 A, 1 B,
    /// -1 none). The other face takes over only when it is better by <see cref="HoldTolerance"/>,
    /// so nearly parallel faces do not swap every tick (that would change every feature id).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void BoxBox(in SoftShapeInfo a, in SoftShapeInfo b, float margin, ref SoftManifoldOut m, int prefer = -1)
    {
        m.Count = 0;
        SoftVector3 d = b.Center - a.Center;
        SoftVector3 a0 = a.Rotation.Column(0), a1 = a.Rotation.Column(1), a2 = a.Rotation.Column(2);
        SoftVector3 b0 = b.Rotation.Column(0), b1 = b.Rotation.Column(1), b2 = b.Rotation.Column(2);
        Span3x3 c = default, ac = default;
        c[0] = SoftVector3.Dot(a0, b0); c[1] = SoftVector3.Dot(a0, b1); c[2] = SoftVector3.Dot(a0, b2);
        c[3] = SoftVector3.Dot(a1, b0); c[4] = SoftVector3.Dot(a1, b1); c[5] = SoftVector3.Dot(a1, b2);
        c[6] = SoftVector3.Dot(a2, b0); c[7] = SoftVector3.Dot(a2, b1); c[8] = SoftVector3.Dot(a2, b2);
        for (int k = 0; k < 9; k++) ac[k] = SoftMath.Abs(c[k]) + 1e-6f;
        float da0 = SoftVector3.Dot(d, a0), da1 = SoftVector3.Dot(d, a1), da2 = SoftVector3.Dot(d, a2);
        float db0 = SoftVector3.Dot(d, b0), db1 = SoftVector3.Dot(d, b1), db2 = SoftVector3.Dot(d, b2);
        SoftVector3 ea = a.Extent, eb = b.Extent;

        float bestA = -3.4e38f; int axisA = 0;
        for (int i = 0; i < 3; i++)
        {
            float di = i == 0 ? da0 : i == 1 ? da1 : da2;
            float rb = eb.X * ac[i * 3] + eb.Y * ac[i * 3 + 1] + eb.Z * ac[i * 3 + 2];
            float s = SoftMath.Abs(di) - (ea[i] + rb);
            if (s > margin) return;
            if (s > bestA) { bestA = s; axisA = i; }
        }
        float bestB = -3.4e38f; int axisB = 0;
        for (int j = 0; j < 3; j++)
        {
            float dj = j == 0 ? db0 : j == 1 ? db1 : db2;
            float ra = ea.X * ac[j] + ea.Y * ac[3 + j] + ea.Z * ac[6 + j];
            float s = SoftMath.Abs(dj) - (ra + eb[j]);
            if (s > margin) return;
            if (s > bestB) { bestB = s; axisB = j; }
        }
        float bestE = -3.4e38f; int edgeA = 0, edgeB = 0; SoftVector3 edgeN = default;
        for (int i = 0; i < 3; i++)
        {
            SoftVector3 ai = i == 0 ? a0 : i == 1 ? a1 : a2;
            for (int j = 0; j < 3; j++)
            {
                SoftVector3 bj = j == 0 ? b0 : j == 1 ? b1 : b2;
                SoftVector3 axis = SoftVector3.Cross(ai, bj);
                float l2 = axis.LengthSquared();
                if (!(l2 > 1e-6f)) continue;
                SoftVector3 n = axis * (1f / SoftMath.Sqrt(l2));
                float ra = ea.X * SoftMath.Abs(SoftVector3.Dot(a0, n)) + ea.Y * SoftMath.Abs(SoftVector3.Dot(a1, n)) + ea.Z * SoftMath.Abs(SoftVector3.Dot(a2, n));
                float rb = eb.X * SoftMath.Abs(SoftVector3.Dot(b0, n)) + eb.Y * SoftMath.Abs(SoftVector3.Dot(b1, n)) + eb.Z * SoftMath.Abs(SoftVector3.Dot(b2, n));
                float s = SoftMath.Abs(SoftVector3.Dot(d, n)) - (ra + rb);
                if (s > margin) return;
                if (s > bestE) { bestE = s; edgeA = i; edgeB = j; edgeN = n; }
            }
        }

        const float FaceTolerance = 0.0005f, EdgeTolerance = 0.005f;
        bool referenceB = prefer switch
        {
            1 => !(bestA > bestB + HoldTolerance),
            0 => bestB > bestA + HoldTolerance,
            _ => bestB > bestA + FaceTolerance,
        };
        float bestFace = referenceB ? bestB : bestA;
        bool edgeFirst = bestE > bestFace + EdgeTolerance;
        bool hasEdge = bestE > -3.4e38f;
        // Preferred manifold first; when it has no point within the margin (the closest
        // features lie outside the clipped faces), fall back: other face, edge-axis clip,
        // closest edge points. A close pair always gets at least one point.
        if (edgeFirst) EdgeClip(a, b, edgeN, d, margin, ref m);
        else Face(a, b, referenceB, referenceB ? axisB : axisA, margin, ref m);
        if (m.Count == 0 && !edgeFirst) Face(a, b, !referenceB, referenceB ? axisA : axisB, margin, ref m);
        if (m.Count == 0 && !edgeFirst && hasEdge) EdgeClip(a, b, edgeN, d, margin, ref m);
        if (m.Count == 0 && hasEdge) BoxEdgeEdge(a, b, edgeA, edgeB, edgeN, d, ref m);
        if (m.Count == 0) SupportPoint(a, b, referenceB, referenceB ? axisB : axisA, bestFace, ref m);
        // The largest axis separation bounds the true distance from below: no point may
        // claim a deeper penetration (fallback manifolds measure along other axes).
        float bound = SoftMath.Max(SoftMath.Max(bestA, bestB), bestE);
        for (int k = 0; k < m.Count; k++) m.Separation[k] = SoftMath.Max(m.Separation[k], bound);
        if (m.Count > 4) Reduce(ref m);
    }

    // Last resort (parallel boxes touching at a corner region): the deepest vertex of the
    // incident box along the best face normal, with the face separation.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void SupportPoint(in SoftShapeInfo a, in SoftShapeInfo b, bool referenceB, int axis, float separation, ref SoftManifoldOut m)
    {
        SoftVector3 d = b.Center - a.Center;
        SoftVector3 face = referenceB ? b.Rotation.Column(axis) : a.Rotation.Column(axis);
        SoftVector3 n = face * SoftMath.SignNonZero(SoftVector3.Dot(d, face));
        // Incident vertex: of B furthest along -n, or of A furthest along +n.
        SoftShapeInfo inc = referenceB ? a : b;
        float toward = referenceB ? 1f : -1f;
        SoftVector3 v = inc.Center;
        uint id = 0;
        for (int k = 0; k < 3; k++)
        {
            SoftVector3 bk = inc.Rotation.Column(k);
            float s = toward * SoftMath.SignNonZero(SoftVector3.Dot(n, bk));
            v = v + bk * (s * inc.Extent[k]);
            if (s > 0f) id |= 1u << k;
        }
        m.Count = 0;
        m.Normal = n;
        m.Add(v + n * (toward * 0.5f * separation), separation, (referenceB ? FlagReferenceB : 0u) | (1u << 29) | id);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Face(in SoftShapeInfo a, in SoftShapeInfo b, bool referenceB, int axis, float margin, ref SoftManifoldOut m)
    {
        if (!referenceB) BoxFace(a, b, axis, margin, 0u, default, false, ref m);
        else
        {
            // Build with B as the reference, then express the normal from A to B.
            BoxFace(b, a, axis, margin, FlagReferenceB, default, false, ref m);
            m.Normal = -m.Normal;
        }
    }

    // Edge axis: clip the two supporting faces along the edge normal (up to four
    // points), so a corner that rotates in during the tick is represented.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void EdgeClip(in SoftShapeInfo a, in SoftShapeInfo b, SoftVector3 edgeN, SoftVector3 d, float margin, ref SoftManifoldOut m)
    {
        SoftVector3 n = SoftVector3.Dot(edgeN, d) < 0f ? -edgeN : edgeN;
        int fa = MostAligned(a.Rotation, n, out float alignA), fb = MostAligned(b.Rotation, n, out float alignB);
        if (alignA >= alignB) BoxFace(a, b, fa, margin, FlagEdge, n, true, ref m);
        else
        {
            BoxFace(b, a, fb, margin, FlagEdge | FlagReferenceB, -n, true, ref m);
            m.Normal = -m.Normal;
        }
    }

    [InlineArray(9)]
    private struct Span3x3
    {
        private float element;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int MostAligned(in SoftMatrix3 rotation, SoftVector3 n, out float alignment)
    {
        int best = 0; alignment = -1f;
        for (int k = 0; k < 3; k++)
        {
            float a = SoftMath.Abs(SoftVector3.Dot(rotation.Column(k), n));
            if (a > alignment) { alignment = a; best = k; }
        }
        return best;
    }

    // Reference face of r on axis i, incident face on o; normal from r to o. With
    // useAlong the manifold normal is <paramref name="along"/> (an edge axis) and each
    // point's separation is its distance to the reference face measured along it.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void BoxFace(in SoftShapeInfo r, in SoftShapeInfo o, int i, float margin, uint flags, SoftVector3 along, bool useAlong, ref SoftManifoldOut m)
    {
        SoftVector3 d = o.Center - r.Center;
        SoftVector3 ri = r.Rotation.Column(i);
        float sign = SoftMath.SignNonZero(SoftVector3.Dot(useAlong ? along : d, ri));
        SoftVector3 face = ri * sign;
        SoftVector3 n = useAlong ? along : face;
        float faceAlong = useAlong ? SoftVector3.Dot(face, n) : 1f;
        // Incident face: the face of o whose normal is most anti-parallel to n.
        int j = 0; float bestDot = -1f, dj = 0f;
        for (int k = 0; k < 3; k++)
        {
            float dk = SoftVector3.Dot(n, o.Rotation.Column(k));
            float ak = SoftMath.Abs(dk);
            if (ak > bestDot) { bestDot = ak; j = k; dj = dk; }
        }
        float incSign = dj > 0f ? -1f : 1f;
        int j1 = j == 2 ? 0 : j + 1, j2 = j == 0 ? 2 : j - 1;
        SoftVector3 oj = o.Rotation.Column(j), u = o.Rotation.Column(j1), v = o.Rotation.Column(j2);
        SoftVector3 incCenter = o.Center + oj * (incSign * o.Extent[j]);
        SoftVector3 ue = u * o.Extent[j1], ve = v * o.Extent[j2];

        Poly8 poly = default, next = default;
        poly.Add(incCenter + ue + ve, 0);
        poly.Add(incCenter - ue + ve, 1);
        poly.Add(incCenter - ue - ve, 2);
        poly.Add(incCenter + ue - ve, 3);

        int i1 = i == 2 ? 0 : i + 1, i2 = i == 0 ? 2 : i - 1;
        SoftVector3 s1 = r.Rotation.Column(i1), s2 = r.Rotation.Column(i2);
        float e1 = r.Extent[i1], e2 = r.Extent[i2];
        float c1 = SoftVector3.Dot(s1, r.Center), c2 = SoftVector3.Dot(s2, r.Center);
        // Side planes: dot(s, x) <= c + e and -dot(s, x) <= -c + e.
        e1 += ClipSkin; e2 += ClipSkin;
        Clip(ref poly, ref next, s1, c1 + e1, 0); poly = next;
        Clip(ref poly, ref next, -s1, -c1 + e1, 1); poly = next;
        Clip(ref poly, ref next, s2, c2 + e2, 2); poly = next;
        Clip(ref poly, ref next, -s2, -c2 + e2, 3); poly = next;

        float faceOffset = SoftVector3.Dot(face, r.Center) + r.Extent[i];
        uint refFace = (uint)(i * 2 + (sign > 0f ? 0 : 1));
        uint incFace = (uint)(j * 2 + (incSign > 0f ? 0 : 1));
        uint baseId = flags | (refFace << 20) | (incFace << 16);
        m.Normal = n;
        m.Count = 0;
        for (int k = 0; k < poly.Count; k++)
        {
            SoftVector3 x = poly.P[k];
            float sep = (SoftVector3.Dot(face, x) - faceOffset) / faceAlong;
            if (sep > margin) continue;
            m.Add(x - n * (0.5f * sep), sep, baseId | (poly.Id[k] & 0xFFFFu));
        }
    }

    private struct Poly8
    {
        internal int Count;
        internal Points8<SoftVector3> P;
        internal Points8<uint> Id;
        internal void Add(SoftVector3 p, uint id)
        {
            if (Count >= 8) return;
            P[Count] = p; Id[Count] = id; Count++;
        }
    }

    // Sutherland-Hodgman against dot(n, x) <= offset. Intersection ids mix the two
    // end ids and the plane, so the same geometric point keeps its id between ticks.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Clip(ref Poly8 input, ref Poly8 output, SoftVector3 n, float offset, int plane)
    {
        output.Count = 0;
        int count = input.Count;
        if (count == 0) return;
        for (int k = 0; k < count; k++)
        {
            int k2 = k + 1 == count ? 0 : k + 1;
            SoftVector3 p = input.P[k], q = input.P[k2];
            float dp = SoftVector3.Dot(n, p) - offset, dq = SoftVector3.Dot(n, q) - offset;
            if (dp <= 0f) output.Add(p, input.Id[k]);
            if ((dp <= 0f) != (dq <= 0f))
            {
                float t = dp / (dp - dq);
                uint id = ((input.Id[k] * 0x9E3779B1u) ^ (input.Id[k2] * 0x85EBCA77u) ^ ((uint)(plane + 1) * 0xC2B2AE3Du)) >> 16;
                output.Add(p + (q - p) * t, id | 0x100u);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void BoxEdgeEdge(in SoftShapeInfo a, in SoftShapeInfo b, int i, int j, SoftVector3 n, SoftVector3 d, ref SoftManifoldOut m)
    {
        if (SoftVector3.Dot(n, d) < 0f) n = -n;
        uint signsA = 0, signsB = 0;
        SoftVector3 pa = a.Center, pb = b.Center;
        for (int k = 0; k < 3; k++)
        {
            if (k == i) continue;
            SoftVector3 ak = a.Rotation.Column(k);
            float s = SoftMath.SignNonZero(SoftVector3.Dot(n, ak));
            pa = pa + ak * (s * a.Extent[k]);
            if (s > 0f) signsA |= 1u << k;
        }
        for (int k = 0; k < 3; k++)
        {
            if (k == j) continue;
            SoftVector3 bk = b.Rotation.Column(k);
            float s = -SoftMath.SignNonZero(SoftVector3.Dot(n, bk));
            pb = pb + bk * (s * b.Extent[k]);
            if (s > 0f) signsB |= 1u << k;
        }
        SoftVector3 ua = a.Rotation.Column(i), ub = b.Rotation.Column(j);
        SoftVector3 r = pb - pa;
        float e = SoftVector3.Dot(ua, ub), f1 = SoftVector3.Dot(ua, r), f2 = SoftVector3.Dot(ub, r);
        float denom = 1f - e * e;
        float ha = a.Extent[i], hb = b.Extent[j];
        float s1 = denom > 1e-6f ? (f1 - e * f2) / denom : 0f;
        s1 = SoftMath.Clamp(s1, -ha, ha);
        float t1 = SoftMath.Clamp(e * s1 - f2, -hb, hb);
        s1 = SoftMath.Clamp(e * t1 + f1, -ha, ha);
        SoftVector3 xa = pa + ua * s1, xb = pb + ub * t1;
        float sep = SoftVector3.Dot(n, xb - xa);
        m.Normal = n;
        m.Count = 0;
        uint id = FlagEdge | ((uint)i << 12) | ((uint)j << 8) | (signsA << 4) | signsB;
        m.Add((xa + xb) * 0.5f, sep, id);
    }

    // ---------- reduction to four points ----------

    /// <summary>Keeps the deepest point, the farthest from it, then the two that enlarge the area most.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void Reduce(ref SoftManifoldOut m)
    {
        int n = m.Count;
        int p0 = 0;
        for (int k = 1; k < n; k++) if (m.Separation[k] < m.Separation[p0]) p0 = k;
        int p1 = -1; float best = -1f;
        for (int k = 0; k < n; k++)
        {
            if (k == p0) continue;
            float dd = (m.Point[k] - m.Point[p0]).LengthSquared();
            if (dd > best) { best = dd; p1 = k; }
        }
        int p2 = -1; best = -3.4e38f;
        for (int k = 0; k < n; k++)
        {
            if (k == p0 || k == p1) continue;
            float area = Area(m.Normal, m.Point[p0], m.Point[p1], m.Point[k]);
            if (area > best) { best = area; p2 = k; }
        }
        int p3 = -1; best = -3.4e38f;
        for (int k = 0; k < n; k++)
        {
            if (k == p0 || k == p1 || k == p2) continue;
            float out1 = -Area(m.Normal, m.Point[p0], m.Point[p1], m.Point[k]);
            float out2 = -Area(m.Normal, m.Point[p1], m.Point[p2], m.Point[k]);
            float out3 = -Area(m.Normal, m.Point[p2], m.Point[p0], m.Point[k]);
            float o = SoftMath.Max(out1, SoftMath.Max(out2, out3));
            if (o > best) { best = o; p3 = k; }
        }
        SoftManifoldOut r = default;
        r.Normal = m.Normal;
        // Keep the original order of the chosen points (stable ids, fixed solve order).
        for (int k = 0; k < n; k++)
            if (k == p0 || k == p1 || k == p2 || k == p3) r.Add(m.Point[k], m.Separation[k], m.Feature[k]);
        m = r;
    }

    private static float Area(SoftVector3 normal, SoftVector3 a, SoftVector3 b, SoftVector3 c) =>
        SoftVector3.Dot(SoftVector3.Cross(b - a, c - a), normal);

    // ---------- planes, spheres ----------

    /// <summary>Plane (A) against a box (B): box vertices within the margin.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void PlaneBox(SoftVector3 n, float offset, in SoftShapeInfo b, float margin, ref SoftManifoldOut m)
    {
        m.Count = 0;
        m.Normal = n;
        SoftVector3 ux = b.Rotation.Column(0) * b.Extent.X, uy = b.Rotation.Column(1) * b.Extent.Y, uz = b.Rotation.Column(2) * b.Extent.Z;
        for (uint k = 0; k < 8; k++)
        {
            SoftVector3 v = b.Center + ((k & 1) != 0 ? ux : -ux) + ((k & 2) != 0 ? uy : -uy) + ((k & 4) != 0 ? uz : -uz);
            float dist = SoftVector3.Dot(n, v) - offset;
            if (dist > margin) continue;
            m.Add(v - n * (0.5f * dist), dist, k);
        }
        if (m.Count > 4) Reduce(ref m);
    }

    /// <summary>Plane (A) against a sphere (B).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void PlaneSphere(SoftVector3 n, float offset, in SoftShapeInfo b, float margin, ref SoftManifoldOut m)
    {
        m.Count = 0;
        m.Normal = n;
        float radius = b.Extent.X;
        float dist = SoftVector3.Dot(n, b.Center) - offset - radius;
        if (dist > margin) return;
        m.Add(b.Center - n * (radius + 0.5f * dist), dist, 0);
    }

    /// <summary>Sphere (A) against sphere (B).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void SphereSphere(in SoftShapeInfo a, in SoftShapeInfo b, float margin, ref SoftManifoldOut m)
    {
        m.Count = 0;
        SoftVector3 d = b.Center - a.Center;
        float dist = d.Length();
        float sep = dist - (a.Extent.X + b.Extent.X);
        if (sep > margin) return;
        SoftVector3 n = dist > 1e-6f ? d * (1f / dist) : SoftVector3.UnitY;
        m.Normal = n;
        m.Add(a.Center + n * (a.Extent.X + 0.5f * sep), sep, 0);
    }

    /// <summary>Box against sphere; <paramref name="boxIsA"/> says which side the box is on (normal from A to B).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void BoxSphere(in SoftShapeInfo box, in SoftShapeInfo sphere, bool boxIsA, float margin, ref SoftManifoldOut m)
    {
        m.Count = 0;
        float radius = sphere.Extent.X;
        SoftVector3 local = box.Rotation.TransposeTransform(sphere.Center - box.Center);
        SoftVector3 e = box.Extent;
        SoftVector3 q = new(SoftMath.Clamp(local.X, -e.X, e.X), SoftMath.Clamp(local.Y, -e.Y, e.Y), SoftMath.Clamp(local.Z, -e.Z, e.Z));
        SoftVector3 nLocal; float sep; SoftVector3 surface; uint id;
        SoftVector3 diff = local - q;
        float d2 = diff.LengthSquared();
        if (d2 > 1e-12f)
        {
            float dist = SoftMath.Sqrt(d2);
            nLocal = diff * (1f / dist);
            sep = dist - radius;
            surface = q;
            id = 1;
        }
        else
        {
            // Centre inside the box: push out through the nearest face.
            float gx = e.X - SoftMath.Abs(local.X), gy = e.Y - SoftMath.Abs(local.Y), gz = e.Z - SoftMath.Abs(local.Z);
            int axis = gx <= gy && gx <= gz ? 0 : gy <= gz ? 1 : 2;
            float s = SoftMath.SignNonZero(local[axis]);
            nLocal = axis == 0 ? new(s, 0f, 0f) : axis == 1 ? new(0f, s, 0f) : new(0f, 0f, s);
            float gap = axis == 0 ? gx : axis == 1 ? gy : gz;
            sep = -gap - radius;
            surface = axis == 0 ? new(s * e.X, local.Y, local.Z) : axis == 1 ? new(local.X, s * e.Y, local.Z) : new(local.X, local.Y, s * e.Z);
            id = 2 + (uint)axis;
        }
        if (sep > margin) return;
        SoftVector3 n = box.Rotation.Transform(nLocal);   // from box to sphere
        SoftVector3 surfaceWorld = box.Center + box.Rotation.Transform(surface);
        SoftVector3 point = surfaceWorld + n * (0.5f * sep);
        m.Normal = boxIsA ? n : -n;
        m.Add(point, sep, id);
    }
}
