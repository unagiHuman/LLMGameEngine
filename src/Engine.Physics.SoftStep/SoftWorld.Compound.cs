using System.Runtime.CompilerServices;

namespace Engine.Physics.SoftStep;

/// <summary>The pair-key ids of one compound body's shapes: First .. First + Count - 1.</summary>
internal readonly record struct SoftPartRange(uint First, int Count, uint Body);

// Spec §20: bodies of several shapes. A compound body is one body everywhere (islands, colours, joints, integration); only the
// pairs know its shapes: a pair key names the shape by an id of its own (PartIds + an offset, the body's range), so each shape
// has its own manifold and remembered impulses. A world without a compound runs none of this (the same bits as before).
public sealed partial class SoftWorld
{
    /// <summary>First pair-key id of the shapes of compound bodies; the ids of bodies, planes and meshes stay below it in a
    /// world with a compound body.</summary>
    public const uint PartIds = 0x4000_0000u;

    private SoftPartRange[] partRanges = [];   // by First (a new array on every change: forks share it)
    // Of the running tick: where each body's shapes start, and per shape its world shape and swept box.
    private int[] partAt = [];
    private SoftShapeInfo[] partShape = [];
    private SoftVector3[] partLo = [], partHi = [];
    private SoftTouchingPair[] touchWork = [];

    private bool HasCompounds => partRanges.Length != 0;

    private void CheckNotPartId(uint id, string what)
    {
        if (HasCompounds && id >= PartIds) throw new SoftPhysicsException("SOFT_BODY_ID_RANGE", $"{what} id {id}: ids are below {PartIds} in a world with a compound body.");
    }

    // The first free range of 'count' ids for a new compound body (nothing changes yet).
    private uint CheckPartRange(uint id, int count, out int slot)
    {
        if (id >= PartIds) throw new SoftPhysicsException("SOFT_BODY_ID_RANGE", $"body id {id}: ids are below {PartIds} in a world with a compound body.");
        if (!HasCompounds)
        {
            for (int i = 0; i < bodies.Count; i++) if (bodies.Id[i] >= PartIds) throw new SoftPhysicsException("SOFT_BODY_ID_RANGE", $"body id {bodies.Id[i]}: ids are below {PartIds} in a world with a compound body.");
            foreach (var p in planes) if (p.Id >= PartIds) throw new SoftPhysicsException("SOFT_BODY_ID_RANGE", $"plane id {p.Id}: ids are below {PartIds} in a world with a compound body.");
            foreach (var m in meshes) if (m.Mesh.Id >= PartIds) throw new SoftPhysicsException("SOFT_BODY_ID_RANGE", $"mesh id {m.Mesh.Id}: ids are below {PartIds} in a world with a compound body.");
        }
        uint at = PartIds;
        for (slot = 0; slot < partRanges.Length; slot++)
        {
            if (partRanges[slot].First - at >= (uint)count) return at;
            at = partRanges[slot].First + (uint)partRanges[slot].Count;
        }
        if (MeshTriangleIds - at < (uint)count) throw new SoftPhysicsException("SOFT_COMPOUND_COUNT", "the shapes of the compound bodies do not fit.");
        return at;
    }

    private void InsertPartRange(int slot, SoftPartRange range)
    {
        var list = new SoftPartRange[partRanges.Length + 1];
        Array.Copy(partRanges, list, slot);
        list[slot] = range;
        Array.Copy(partRanges, slot, list, slot + 1, partRanges.Length - slot);
        partRanges = list;
    }

    // RemoveBodies: the shape ids of the removed bodies after their ids in removeIds (sorted); returns the new count.
    private int AddRemovedParts(int count)
    {
        if (!HasCompounds) return count;
        int all = count;
        foreach (var r in partRanges)
        {
            if (Array.BinarySearch(removeIds, 0, count, r.Body) < 0) continue;
            if (removeIds.Length < all + r.Count) Array.Resize(ref removeIds, (all + r.Count) * 2);
            for (int k = 0; k < r.Count; k++) removeIds[all++] = r.First + (uint)k;   // above every body id, ranges ascending
        }
        return all;
    }

    private void DropPartRanges(int count)
    {
        if (!HasCompounds) return;
        int kept = 0;
        foreach (var r in partRanges) if (Array.BinarySearch(removeIds, 0, count, r.Body) < 0) kept++;
        if (kept == partRanges.Length) return;
        var list = new SoftPartRange[kept];
        kept = 0;
        foreach (var r in partRanges) if (Array.BinarySearch(removeIds, 0, count, r.Body) < 0) list[kept++] = r;
        partRanges = list;
    }

    // The body id of a pair key's id: the compound body of a shape id, else the id itself. part: the shape's index (0).
    private uint OwnerId(uint id, out int part)
    {
        part = 0;
        var list = partRanges;
        if (list.Length == 0 || id < PartIds || id >= MeshTriangleIds) return id;
        int lo = 0, hi = list.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (list[mid].First <= id) lo = mid; else hi = mid - 1;
        }
        ref readonly SoftPartRange r = ref list[lo];
        if (id < r.First || id - r.First >= (uint)r.Count) return id;
        part = (int)(id - r.First);
        return r.Body;
    }

    // The dense index of the body a pair key's id belongs to, or -1.
    private int FindOwner(uint id) => HasCompounds ? Find(OwnerId(id, out _)) : Find(id);

    // ------------------------------------------------------------------ tick

    // Before the workers start: where each compound body's shapes are in the arrays of the tick.
    private void ReserveParts(SoftBodyColumns b)
    {
        if (!HasCompounds) return;
        int n = b.Count, total = 0;
        if (partAt.Length < n) partAt = new int[n * 2];
        for (int i = 0; i < n; i++) { partAt[i] = total; if (b.Compound[i] is { } c) total += c.Count; }
        if (partShape.Length < total) { partShape = new SoftShapeInfo[total * 2]; partLo = new SoftVector3[total * 2]; partHi = new SoftVector3[total * 2]; }
    }

    // The world shapes of body i's parts at its pose (r: its rotation).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PlaceParts(SoftBodyColumns b, int i, in SoftMatrix3 r)
    {
        var c = b.Compound[i]!;
        var f = b.F;
        SoftVector3 at = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]);
        for (int k = 0, o = partAt[i]; k < c.Count; k++, o++) partShape[o] = PartShape(c, k, at, r);
    }

    private static SoftShapeInfo PartShape(SoftCompoundShape c, int k, SoftVector3 at, in SoftMatrix3 r)
    {
        ref readonly SoftCompoundPart p = ref c.Part(k);
        SoftMatrix3 t = c.Turn[k];
        return new SoftShapeInfo
        {
            Kind = p.Shape,
            Center = at + r.Transform(p.Offset),
            Rotation = new(
                r.M00 * t.M00 + r.M01 * t.M10 + r.M02 * t.M20, r.M00 * t.M01 + r.M01 * t.M11 + r.M02 * t.M21, r.M00 * t.M02 + r.M01 * t.M12 + r.M02 * t.M22,
                r.M10 * t.M00 + r.M11 * t.M10 + r.M12 * t.M20, r.M10 * t.M01 + r.M11 * t.M11 + r.M12 * t.M21, r.M10 * t.M02 + r.M11 * t.M12 + r.M12 * t.M22,
                r.M20 * t.M00 + r.M21 * t.M10 + r.M22 * t.M20, r.M20 * t.M01 + r.M21 * t.M11 + r.M22 * t.M21, r.M20 * t.M02 + r.M21 * t.M12 + r.M22 * t.M22),
            Extent = p.HalfExtents,
            Segments = p.Segments,
            Convex = p.Convex,
        };
    }

    // Start of tick, bodies start..end-1: the shapes and the boxes they can reach in the tick (the rule of Refit).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void BeginParts(SoftBodyColumns b, int start, int end, float dt)
    {
        var f = b.F;
        for (int i = start; i < end; i++)
        {
            if (b.Compound[i] is not { } c) continue;
            PlaceParts(b, i, scratch.Shape[i].Rotation);
            float wx = f[SoftBodyColumns.Wx][i], wy = f[SoftBodyColumns.Wy][i], wz = f[SoftBodyColumns.Wz][i];
            float grow = settings.SpeculativeDistance + settings.AabbMargin + SoftMath.Sqrt(wx * wx + wy * wy + wz * wz) * scratch.Radius[i] * dt;
            SoftVector3 g = new(grow, grow, grow), m = new SoftVector3(f[SoftBodyColumns.Vx][i], f[SoftBodyColumns.Vy][i], f[SoftBodyColumns.Vz][i]) * dt;
            for (int k = 0, o = partAt[i]; k < c.Count; k++, o++)
            {
                ref readonly SoftShapeInfo s = ref partShape[o];
                SoftVector3 e = SoftCompoundShape.Extent(s.Kind, s.Extent, s.Rotation);
                partLo[o] = s.Center - e + SoftCompoundShape.Min3(default, m) - g;
                partHi[o] = s.Center + e + SoftCompoundShape.Max3(default, m) + g;
            }
        }
    }

    // The shape a pair's side has: the body's own, or the part its key id names.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref readonly SoftShapeInfo ShapeOf(SoftBodyColumns b, int body, uint id)
    {
        if (partRanges.Length == 0 || b.Compound[body] is null) return ref scratch.Shape[body];
        return ref partShape[partAt[body] + (int)(id - b.PartFirst[body])];
    }

    private byte MaterialClassOf(SoftBodyColumns b, int body, uint id) =>
        partRanges.Length != 0 && b.Compound[body] is { } c ? c.Part((int)(id - b.PartFirst[body])).MaterialClass : b.Material[body];

    // A shape of the pair that only reports overlaps.
    private bool PartSensor(SoftBodyColumns b, int ia, int ib, ulong key)
    {
        if (partRanges.Length == 0) return false;
        return (b.Compound[ia] is { } ca && ca.Part((int)((uint)(key >> 32) - b.PartFirst[ia])).IsSensor)
            || (b.Compound[ib] is { } cb && cb.Part((int)((uint)key - b.PartFirst[ib])).IsSensor);
    }

    // Broad phase: the pairs of the shapes of two bodies whose boxes meet, at least one of them a compound.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void AddPartPairs(SoftBodyColumns b, int i, int j, SoftCandidateList list)
    {
        var ci = b.Compound[i]; var cj = b.Compound[j];
        int ni = ci is null ? 1 : ci.Count, nj = cj is null ? 1 : cj.Count;
        Fat(b, i, out SoftVector3 li, out SoftVector3 hi);
        Fat(b, j, out SoftVector3 lj, out SoftVector3 hj);
        for (int p = 0; p < ni; p++)
        {
            SoftVector3 lo = li, up = hi;
            uint idp = b.Id[i];
            if (ci is not null) { int o = partAt[i] + p; lo = partLo[o]; up = partHi[o]; idp = b.PartFirst[i] + (uint)p; }
            if (Apart(lo, up, lj, hj)) continue;
            for (int q = 0; q < nj; q++)
            {
                uint idq = b.Id[j];
                if (cj is not null)
                {
                    int o = partAt[j] + q;
                    if (Apart(lo, up, partLo[o], partHi[o])) continue;
                    idq = b.PartFirst[j] + (uint)q;
                }
                if (idp < idq) list.Add(((ulong)idp << 32) | idq, i, j, -1); else list.Add(((ulong)idq << 32) | idp, j, i, -1);
            }
        }
    }

    private static void PartsBox(SoftCompoundShape c, SoftVector3 at, in SoftMatrix3 r, out SoftVector3 lo, out SoftVector3 hi)
    {
        lo = new(float.MaxValue, float.MaxValue, float.MaxValue); hi = -lo;
        for (int k = 0; k < c.Count; k++)
        {
            SoftShapeInfo s = PartShape(c, k, at, r);
            SoftVector3 e = SoftCompoundShape.Extent(s.Kind, s.Extent, s.Rotation);
            lo = SoftCompoundShape.Min3(lo, s.Center - e); hi = SoftCompoundShape.Max3(hi, s.Center + e);
        }
    }

    // One shape's box against the triangles of a mesh (the walk of MeshBlock).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void AddPartTriangles(SoftMeshInstance mi, SoftVector3 lo, SoftVector3 hi, uint id, int n, int i, SoftCandidateList list)
    {
        float[] box = mi.Box, tbox = mi.TriangleBox;
        int[] child = mi.Child, leaf = mi.Leaf;
        Span<int> stack = stackalloc int[64];
        int top = 0;
        stack[top++] = 0;
        while (top > 0)
        {
            int node = stack[--top], o = 6 * node;
            if (box[o] > hi.X || box[o + 3] < lo.X || box[o + 1] > hi.Y || box[o + 4] < lo.Y || box[o + 2] > hi.Z || box[o + 5] < lo.Z) continue;
            int c0 = child[2 * node];
            if (c0 >= 0) { stack[top++] = child[2 * node + 1]; stack[top++] = c0; continue; }
            for (int s = ~c0, e = s + child[2 * node + 1]; s < e; s++)
            {
                int k = leaf[s], q = 6 * k;
                if (tbox[q] > hi.X || tbox[q + 3] < lo.X || tbox[q + 1] > hi.Y || tbox[q + 4] < lo.Y || tbox[q + 2] > hi.Z || tbox[q + 5] < lo.Z) continue;
                list.Add(((ulong)(mi.First + (uint)k) << 32) | id, n, i, -2 - (mi.Offset + k));
            }
        }
    }

    // Raycast: each shape of a compound body the segment enters from outside is a hit.
    private static int RaycastParts(SoftCompoundShape c, uint id, SoftVector3 at, in SoftMatrix3 r, SoftVector3 from, SoftVector3 d, Span<SoftRayHit> hits, int count)
    {
        for (int k = 0; k < c.Count; k++)
        {
            SoftShapeInfo s = PartShape(c, k, at, r);
            float t; SoftVector3 normal;
            if (s.Kind == SoftShapeKind.Sphere)
            {
                SoftVector3 m = from - s.Center;
                float aa = d.LengthSquared(), bb = SoftVector3.Dot(m, d), cc = m.LengthSquared() - s.Extent.X * s.Extent.X;
                float disc = bb * bb - aa * cc;
                if (cc < 0f || aa == 0f || disc < 0f || bb > 0f) continue;
                t = (-bb - SoftMath.Sqrt(disc)) / aa;
                if (t < 0f || t > 1f) continue;
                normal = (m + d * t).NormalizeOr(SoftVector3.UnitY);
            }
            else if (!SoftHull.Raycast(s, from, d, out t, out normal)) continue;
            if (count < hits.Length) hits[count] = new(id, t, normal, false) { Part = k };
            count++;
        }
        return count;
    }

    private static bool Apart(SoftVector3 lo, SoftVector3 hi, SoftVector3 lo2, SoftVector3 hi2) =>
        lo.X > hi2.X || hi.X < lo2.X || lo.Y > hi2.Y || hi.Y < lo2.Y || lo.Z > hi2.Z || hi.Z < lo2.Z;

    private static void Fat(SoftBodyColumns b, int i, out SoftVector3 lo, out SoftVector3 hi)
    {
        var f = b.F;
        lo = new(f[SoftBodyColumns.FatMinX][i], f[SoftBodyColumns.FatMinY][i], f[SoftBodyColumns.FatMinZ][i]);
        hi = new(f[SoftBodyColumns.FatMaxX][i], f[SoftBodyColumns.FatMaxY][i], f[SoftBodyColumns.FatMaxZ][i]);
    }

    // The shapes of compound body i against one plane.
    private void AddPartPlanes(SoftBodyColumns b, int n, int i, int plane, SoftCandidateList list)
    {
        SoftPlane pl = planes[plane];
        SoftVector3 a = pl.Normal.Abs();
        for (int k = 0, o = partAt[i], c = b.Compound[i]!.Count; k < c; k++, o++)
        {
            SoftVector3 mid = (partLo[o] + partHi[o]) * 0.5f, e = (partHi[o] - partLo[o]) * 0.5f;
            if (SoftVector3.Dot(pl.Normal, mid) - SoftVector3.Dot(a, e) > pl.Offset) continue;
            list.Add(((ulong)pl.Id << 32) | (b.PartFirst[i] + (uint)k), n, i, plane);
        }
    }

    // ------------------------------------------------------------------ save

    private const int CompoundPartBytes = 1 + 3 * 4 + 3 * 4 + 4 * 4 + 3 + 4;

    // The compound shapes of the bodies in body order (each once) and each body's index in that list (-1 none).
    private List<SoftCompoundShape> CompoundTable(out int[] index)
    {
        var list = new List<SoftCompoundShape>();
        index = [];
        if (!HasCompounds) return list;
        index = new int[bodies.Count];
        for (int i = 0; i < index.Length; i++)
        {
            var s = bodies.Compound[i];
            int k = s is null ? -1 : list.FindIndex(x => ReferenceEquals(x, s));
            if (s is not null && k < 0) { k = list.Count; list.Add(s); }
            index[i] = k;
        }
        return list;
    }

    private static SoftCompoundShape[] ReadCompounds(ref Reader r, SoftConvexShape[] shapes)
    {
        var list = new SoftCompoundShape[r.Count(4 + CompoundPartBytes)];
        for (int s = 0; s < list.Length; s++)
        {
            var parts = new SoftCompoundPart[r.Count(CompoundPartBytes)];
            for (int k = 0; k < parts.Length; k++)
            {
                parts[k] = new((SoftShapeKind)r.B(), new(r.F(), r.F(), r.F()), new(r.F(), r.F(), r.F()), new(r.F(), r.F(), r.F(), r.F()))
                    { Segments = r.B(), MaterialClass = r.B(), IsSensor = SensorFlag(r.B()) };
                int convex = r.I();
                if (convex < -1 || convex >= shapes.Length) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"compound shape {s} has a wrong convex shape index.");
                if (convex >= 0) parts[k] = parts[k] with { Convex = shapes[convex] };
            }
            try { list[s] = SoftCompoundShape.Restore(parts); }
            catch (SoftPhysicsException e) { throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"compound shape {s}: {e.Message}"); }
        }
        return list;
    }

    // Load: the ranges of the bodies' shape ids, apart from each other and from every other id.
    private void RestorePartRanges()
    {
        var b = bodies;
        var list = new List<SoftPartRange>();
        for (int i = 0; i < b.Count; i++) if (b.Compound[i] is { } c) list.Add(new(b.PartFirst[i], c.Count, b.Id[i]));
        list.Sort((x, y) => x.First.CompareTo(y.First));
        ulong end = PartIds;
        foreach (var x in list)
        {
            if (x.First < end || (ulong)x.First + (uint)x.Count > MeshTriangleIds) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"the shape ids of body {x.Body} are damaged.");
            end = (ulong)x.First + (uint)x.Count;
        }
        partRanges = list.ToArray();
        try
        {
            for (int i = 0; i < b.Count; i++) CheckNotPartId(b.Id[i], "body");
            foreach (var p in planes) CheckNotPartId(p.Id, "plane");
            foreach (var m in meshes) CheckNotPartId(m.Mesh.Id, "mesh");
        }
        catch (SoftPhysicsException e) { throw new SoftPhysicsException("SOFT_SAVE_INVALID", e.Message); }
    }

    // Load: an id that can be side B of a pair: a body of one shape, or a shape of a compound body.
    private bool IsPairSide(uint id)
    {
        uint owner = OwnerId(id, out _);
        int i = Find(owner);
        return i >= 0 && (owner != id || bodies.Compound[i] is null);
    }

    // CopyTouchingPairs: pairs of shapes as pairs of their bodies (key, normal from A to B), one for each pair of bodies: the
    // first's normal, point and shapes, all their points. Sorted by key (a merge sort: stable, no allocation once grown).
    private int CollapsePartPairs(Span<SoftTouchingPair> pairs, int count)
    {
        bool sorted = true;
        for (int i = 0; i < count; i++)
        {
            var p = pairs[i];
            uint a = OwnerId(p.IdA, out int pa), c = OwnerId(p.IdB, out int pb);
            if (a != p.IdA || c != p.IdB)
            {
                bool flip = a > c && Find(a) >= 0;   // a plane or mesh stays A
                pairs[i] = flip ? p with { Key = ((ulong)c << 32) | a, Normal = -p.Normal, PartA = pb, PartB = pa } : p with { Key = ((ulong)a << 32) | c, PartA = pa, PartB = pb };
            }
            if (i > 0 && pairs[i].Key <= pairs[i - 1].Key) sorted = false;
        }
        if (sorted) return count;
        if (touchWork.Length < count) touchWork = new SoftTouchingPair[count * 2];
        Span<SoftTouchingPair> from = pairs[..count], to = touchWork.AsSpan(0, count);
        bool swapped = false;
        for (int width = 1; width < count; width *= 2)
        {
            for (int s = 0; s < count; s += 2 * width)
            {
                int mid = Math2.Min(s + width, count), end = Math2.Min(s + 2 * width, count), l = s, r = mid;
                for (int o = s; o < end; o++) to[o] = r >= end || (l < mid && from[l].Key <= from[r].Key) ? from[l++] : from[r++];
            }
            var t = from; from = to; to = t;
            swapped = !swapped;
        }
        if (swapped) from.CopyTo(pairs);
        int w = 0;
        for (int i = 0; i < count; i++)
        {
            if (w > 0 && pairs[w - 1].Key == pairs[i].Key) { pairs[w - 1] = pairs[w - 1] with { Points = pairs[w - 1].Points + pairs[i].Points }; continue; }
            pairs[w++] = pairs[i];
        }
        return w;
    }
}
