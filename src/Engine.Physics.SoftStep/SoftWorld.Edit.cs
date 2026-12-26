using System.Globalization;

namespace Engine.Physics.SoftStep;

/// <summary>One touching pair of the last accepted tick (<see cref="SoftWorld.CopyTouchingPairs"/>). Key: body/body
/// (lower id &lt;&lt; 32) | higher id, plane/body (plane id &lt;&lt; 32) | body id; A is the high id of the key (the plane
/// for a plane pair). Normal points from A to B; Point is a contact point in world space (zero for pairs that were not
/// solved this tick: both sides asleep or static).</summary>
public readonly record struct SoftTouchingPair(ulong Key, SoftVector3 Normal, SoftVector3 Point, int Points)
{
    public uint IdA => (uint)(Key >> 32);
    public uint IdB => (uint)Key;
    /// <summary>The first touching shape of a compound body A (its index; 0 for a body of one shape).</summary>
    public int PartA { get; init; }
    /// <summary>The first touching shape of a compound body B.</summary>
    public int PartB { get; init; }
}

/// <summary>A ray hit (<see cref="SoftWorld.Raycast"/>): the body or plane id, the fraction of the segment (0..1) and the
/// surface normal at the hit point.</summary>
public readonly record struct SoftRayHit(uint Id, float Fraction, SoftVector3 Normal, bool IsPlane)
{
    /// <summary>The shape of a compound body that was hit (its index; 0 for a body of one shape). Each shape hit is a hit.</summary>
    public int Part { get; init; }
}

/// <summary>J24: changes between ticks that the JS physics entry (cannon-es shaped) needs: teleport, planes after
/// construction, gravity, the touching pairs and rays. Each keeps the rules of the other author entries (checked
/// values, SOFT_* codes, islands woken where a sleeping body is affected).</summary>
public sealed partial class SoftWorld
{
    /// <summary>Material classes of the pair table (0..63).</summary>
    public const int PairClasses = 64;
    private float[]? pairFriction, pairRestitution;

    /// <summary>
    /// J24: friction and restitution per pair of material classes (<see cref="SoftBodyDefinition.MaterialClass"/>,
    /// <see cref="SoftPlane.MaterialClass"/>): row-major <see cref="PairClasses"/> × <see cref="PairClasses"/> values,
    /// symmetric. With a table every pair takes its values from it instead of combining the two materials (the bodies'
    /// own friction and restitution are then unused). Null spans remove the table. A world with a table is not saved
    /// (SOFT_SAVE_PAIR_MATERIALS).
    /// </summary>
    public void SetPairMaterials(ReadOnlySpan<float> friction, ReadOnlySpan<float> restitution)
    {
        if (friction.IsEmpty && restitution.IsEmpty) { pairFriction = null; pairRestitution = null; return; }
        const int n = PairClasses * PairClasses;
        if (friction.Length != n || restitution.Length != n)
            throw new SoftPhysicsException("SOFT_INPUT_RANGE", $"the pair table has {n} friction and {n} restitution values.");
        for (int a = 0; a < PairClasses; a++)
            for (int b = 0; b < PairClasses; b++)
            {
                float fr = friction[a * PairClasses + b], re = restitution[a * PairClasses + b];
                if (!SoftMath.IsFinite(fr) || !SoftMath.IsFinite(re) || fr < 0f || fr > 10f || re < 0f || re > 1f)
                    throw new SoftPhysicsException("SOFT_MATERIAL_RANGE", $"pair table ({a}, {b}): friction must be 0..10 and restitution 0..1.");
                if (fr != friction[b * PairClasses + a] || re != restitution[b * PairClasses + a])
                    throw new SoftPhysicsException("SOFT_INPUT_RANGE", $"pair table ({a}, {b}) differs from ({b}, {a}).");
            }
        pairFriction = friction.ToArray();
        pairRestitution = restitution.ToArray();
    }

    /// <summary>Whether a pair table is set.</summary>
    public bool HasPairMaterials => pairFriction is not null;

    /// <summary>Moves a dynamic or kinematic body to a pose now (a teleport: the velocity stays) and wakes its island
    /// (for a kinematic body: the sleeping islands its box reaches before and after).</summary>
    public void SetPose(uint id, SoftPose pose)
    {
        int i = Movable(id);
        if (!pose.Position.IsFinite() || !pose.Rotation.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"body {id}: pose must be finite.");
        float q2 = pose.Rotation.LengthSquared();
        if (!(q2 > 0.998f && q2 < 1.002f))
            throw new SoftPhysicsException("SOFT_ROTATION_NOT_UNIT", $"body {id}: rotation must be a unit quaternion (|q|^2={q2.ToString("R", CultureInfo.InvariantCulture)}).");
        float bound = settings.WorldHalfExtent;
        if (SoftMath.Abs(pose.Position.X) > bound || SoftMath.Abs(pose.Position.Y) > bound || SoftMath.Abs(pose.Position.Z) > bound)
            throw new SoftPhysicsException("SOFT_POSITION_RANGE", $"body {id}: position outside the world cube of half size {bound} m.");
        WakeIndex(i);
        var b = bodies;
        var f = b.F;
        bool kinematic = b.Static[i] == 2 && settings.SleepEnabled;
        if (kinematic)
            WakeOverlapping(new(f[SoftBodyColumns.FatMinX][i], f[SoftBodyColumns.FatMinY][i], f[SoftBodyColumns.FatMinZ][i]),
                new(f[SoftBodyColumns.FatMaxX][i], f[SoftBodyColumns.FatMaxY][i], f[SoftBodyColumns.FatMaxZ][i]), i);
        SoftQuaternion q = pose.Rotation.Normalize();
        f[SoftBodyColumns.Px][i] = pose.Position.X; f[SoftBodyColumns.Py][i] = pose.Position.Y; f[SoftBodyColumns.Pz][i] = pose.Position.Z;
        f[SoftBodyColumns.Qx][i] = q.X; f[SoftBodyColumns.Qy][i] = q.Y; f[SoftBodyColumns.Qz][i] = q.Z; f[SoftBodyColumns.Qw][i] = q.W;
        TightBox(b, i, SoftMatrix3.FromRotation(q), out SoftVector3 lo, out SoftVector3 hi);
        float m = settings.AabbMargin;
        f[SoftBodyColumns.FatMinX][i] = lo.X - m; f[SoftBodyColumns.FatMinY][i] = lo.Y - m; f[SoftBodyColumns.FatMinZ][i] = lo.Z - m;
        f[SoftBodyColumns.FatMaxX][i] = hi.X + m; f[SoftBodyColumns.FatMaxY][i] = hi.Y + m; f[SoftBodyColumns.FatMaxZ][i] = hi.Z + m;
        if (kinematic) WakeOverlapping(lo - new SoftVector3(m, m, m), hi + new SoftVector3(m, m, m), i);
        // The broad-phase order (fat min x, id) is restored by the insertion sort of the next Step.
    }

    /// <summary>
    /// J24b: the collision filter and sensor flag of a body or plane from the next tick (see
    /// <see cref="SoftBodyDefinition.FilterGroup"/> and <see cref="SoftBodyDefinition.IsSensor"/>). When a value changes,
    /// the sleeping islands it can reach wake (the body's own island; for a static or kinematic body or a plane, the
    /// islands whose boxes reach it), so the next tick's broad phase applies it to every pair.
    /// </summary>
    public void SetCollision(uint id, uint group, uint mask, bool sensor)
    {
        int mi = MeshIndex(id);
        if (mi >= 0)
        {
            // J24d: a mesh (never a sensor)
            SoftMesh old = meshes[mi].Mesh;
            if (sensor) throw new SoftPhysicsException("SOFT_MESH_SENSOR", $"mesh {id}: a mesh is not a sensor.");
            if (old.FilterGroup == group && old.FilterMask == mask) return;
            var all = (SoftMeshInstance[])meshes.Clone();   // a new array: Fork shares the old one
            all[mi] = meshes[mi].With(old with { FilterGroup = group, FilterMask = mask });
            meshes = all;
            if (settings.SleepEnabled) WakeOverlapping(all[mi].Lo, all[mi].Hi, -1);
            return;
        }
        int p = PlaneIndex(id);
        if (p >= 0)
        {
            SoftPlane old = planes[p];
            if (old.FilterGroup == group && old.FilterMask == mask && old.IsSensor == sensor) return;
            var list = (SoftPlane[])planes.Clone();   // a new array: Fork shares the old one
            list[p] = old with { FilterGroup = group, FilterMask = mask, IsSensor = sensor };
            planes = list;
            WakeBehindPlane(list[p]);
            return;
        }
        int i = Find(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
        var b = bodies;
        byte s = sensor ? (byte)1 : (byte)0;
        if (b.Group[i] == group && b.Mask[i] == mask && b.Sensor[i] == s) return;
        b.Group[i] = group; b.Mask[i] = mask; b.Sensor[i] = s;
        WakeIndex(i);
        if (b.Static[i] != 0 && settings.SleepEnabled)
        {
            var f = b.F;
            WakeOverlapping(new(f[SoftBodyColumns.FatMinX][i], f[SoftBodyColumns.FatMinY][i], f[SoftBodyColumns.FatMinZ][i]),
                new(f[SoftBodyColumns.FatMaxX][i], f[SoftBodyColumns.FatMaxY][i], f[SoftBodyColumns.FatMaxZ][i]), i);
        }
    }

    /// <summary>J24b: the collision filter and sensor flag of a body or plane.</summary>
    public (uint Group, uint Mask, bool Sensor) GetCollision(uint id)
    {
        int mi = MeshIndex(id);
        if (mi >= 0) return (meshes[mi].Mesh.FilterGroup, meshes[mi].Mesh.FilterMask, false);
        int p = PlaneIndex(id);
        if (p >= 0) return (planes[p].FilterGroup, planes[p].FilterMask, planes[p].IsSensor);
        int i = Find(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
        return (bodies.Group[i], bodies.Mask[i], bodies.Sensor[i] != 0);
    }

    /// <summary>Scales the velocity of every awake dynamic body by its factors (dense order; 1 leaves it) without waking
    /// anything: per-body damping applied by the caller between ticks. Returns the bodies changed.</summary>
    public int ScaleVelocities(ReadOnlySpan<float> linear, ReadOnlySpan<float> angular)
    {
        CheckVelocityFactors(bodies, linear, angular);
        return ScaleVelocities(bodies, linear, angular);
    }

    // Every factor is checked before any velocity changes.
    private static void CheckVelocityFactors(SoftBodyColumns b, ReadOnlySpan<float> linear, ReadOnlySpan<float> angular)
    {
        int n = Math2.Min(b.Count, Math2.Min(linear.Length, angular.Length));
        for (int i = 0; i < n; i++)
        {
            if ((b.Static[i] | b.Asleep[i]) != 0) continue;
            float l = linear[i], a = angular[i];
            if (!(l >= 0f && l <= 1f && a >= 0f && a <= 1f))
                throw new SoftPhysicsException("SOFT_INPUT_RANGE", $"body {b.Id[i]}: velocity factors must be 0..1.");
        }
    }

    private static int ScaleVelocities(SoftBodyColumns b, ReadOnlySpan<float> linear, ReadOnlySpan<float> angular)
    {
        int n = Math2.Min(b.Count, Math2.Min(linear.Length, angular.Length));
        var f = b.F;
        float[] vx = f[SoftBodyColumns.Vx], vy = f[SoftBodyColumns.Vy], vz = f[SoftBodyColumns.Vz];
        float[] wx = f[SoftBodyColumns.Wx], wy = f[SoftBodyColumns.Wy], wz = f[SoftBodyColumns.Wz];
        int changed = 0;
        for (int i = 0; i < n; i++)
        {
            if ((b.Static[i] | b.Asleep[i]) != 0) continue;
            float l = linear[i], a = angular[i];
            if (l == 1f && a == 1f) continue;
            vx[i] *= l; vy[i] *= l; vz[i] *= l;
            wx[i] *= a; wy[i] *= a; wz[i] *= a;
            changed++;
        }
        return changed;
    }

    /// <summary>Changes the gravity from the next tick (saved with the settings). Sleeping islands stay asleep.</summary>
    public void SetGravity(SoftVector3 gravity)
    {
        if (!gravity.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", "gravity must be finite.");
        settings = settings with { Gravity = gravity };
    }

    /// <summary>Adds a static plane at the tick boundary (ids unique across bodies and planes). Sleeping islands whose
    /// boxes reach behind the plane wake.</summary>
    public void AddPlane(SoftPlane plane)
    {
        if (plane.Id == 0) throw new SoftPhysicsException("SOFT_BODY_ID_ZERO", "body id 0 is reserved.");
        if (Find(plane.Id) >= 0 || PlaneIndex(plane.Id) >= 0) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"plane id {plane.Id} already exists.");
        CheckNotMeshId(plane.Id, "plane");   // J24d
        CheckNotPartId(plane.Id, "plane");
        if (!plane.Normal.IsFinite() || !SoftMath.IsFinite(plane.Offset))
            throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"plane {plane.Id} has a non-finite normal or offset.");
        float l2 = plane.Normal.LengthSquared();
        if (!(l2 > 0.998f && l2 < 1.002f))
            throw new SoftPhysicsException("SOFT_PLANE_NORMAL_NOT_UNIT", $"plane {plane.Id} normal must be unit length (|n|^2={l2.ToString("R", CultureInfo.InvariantCulture)}).");
        ValidateMaterial(plane.Id, plane.Material);
        if (plane.MaterialClass >= PairClasses) throw new SoftPhysicsException("SOFT_MATERIAL_RANGE", $"plane {plane.Id}: material class must be 0..{PairClasses - 1}.");
        SoftPlane p = plane with { Normal = plane.Normal.NormalizeOr(SoftVector3.UnitY) };
        var list = new SoftPlane[planes.Length + 1];   // a new array: Fork shares the old one
        Array.Copy(planes, list, planes.Length);
        list[planes.Length] = p;
        planes = list;
        WakeBehindPlane(p);
    }

    // Wakes the sleeping islands whose boxes reach behind the plane.
    private void WakeBehindPlane(SoftPlane p)
    {
        if (!settings.SleepEnabled) return;
        var b = bodies;
        var f = b.F;
        List<uint>? islands = null;
        for (int i = 0; i < b.Count; i++)
        {
            if (b.Asleep[i] == 0) continue;
            // the fat box corner deepest along the normal
            float x = p.Normal.X >= 0f ? f[SoftBodyColumns.FatMinX][i] : f[SoftBodyColumns.FatMaxX][i];
            float y = p.Normal.Y >= 0f ? f[SoftBodyColumns.FatMinY][i] : f[SoftBodyColumns.FatMaxY][i];
            float z = p.Normal.Z >= 0f ? f[SoftBodyColumns.FatMinZ][i] : f[SoftBodyColumns.FatMaxZ][i];
            if (p.Normal.X * x + p.Normal.Y * y + p.Normal.Z * z - p.Offset > 0f) continue;
            islands ??= [];
            if (!islands.Contains(b.Island[i])) islands.Add(b.Island[i]);
        }
        if (islands is not null) WakeIslands(b, islands.ToArray());
    }

    /// <summary>Removes a static plane at the tick boundary; the islands that touched it wake.</summary>
    public void RemovePlane(uint id)
    {
        int p = PlaneIndex(id);
        if (p < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"plane id {id} does not exist.");
        List<uint>? islands = null;
        var c = contacts;
        for (int k = 0; k < c.Count; k++)
        {
            if ((uint)(c.Keys[k] >> 32) != id) continue;
            int i = FindOwner((uint)c.Keys[k]);
            if (i < 0 || bodies.Asleep[i] == 0) continue;
            islands ??= [];
            if (!islands.Contains(bodies.Island[i])) islands.Add(bodies.Island[i]);
        }
        if (islands is not null) WakeIslands(bodies, islands.ToArray());
        contacts.RemoveId(id);
        var list = new SoftPlane[planes.Length - 1];
        Array.Copy(planes, 0, list, 0, p);
        Array.Copy(planes, p + 1, list, p, planes.Length - p - 1);
        planes = list;
        solvedPairs = 0;   // the manifolds of the last tick name pairs by index
    }

    /// <summary>
    /// The pairs that touch after the last accepted tick, in key order: remembered pairs with points of which at least one
    /// pushed (normal impulse above zero) — speculative points that never touched are left out — and (J24b) sensor pairs
    /// whose shapes overlapped at the start of the tick (their normal and point are those of that overlap). Writes at most
    /// <paramref name="pairs"/>.Length and returns the number of touching pairs (call again with a larger span when it is
    /// larger). No allocation.
    /// </summary>
    public int CopyTouchingPairs(Span<SoftTouchingPair> pairs)
    {
        var c = contacts;
        int count = 0, meshStart = -1;
        // Solved manifolds name their pair; mark them in the pass over the pairs through a cursor (both are in key order).
        var f = bodies.F;
        for (int k = 0; k < c.Count; k++)
        {
            int pc = c.PointCount[k];
            if (pc == 0) continue;
            ref readonly SoftStoredPoint first = ref c.Points[k * 4];
            bool sensor = first.HasAnchor == 2;
            bool pushed = sensor;
            for (int q = 0; q < pc && !pushed; q++) if (c.Points[k * 4 + q].NormalImpulse > 0f) pushed = true;
            if (!pushed) continue;
            int at = k < solvedPairs ? slotOf[k] : -1;
            SoftVector3 n = default, point = default;
            if (sensor) { n = first.AnchorB; point = first.AnchorA; }
            else if (at >= 0 && solveManifolds[at].Count > 0)
            {
                ref readonly SoftSolverManifold m = ref solveManifolds[at];
                ref readonly SoftSolverPoint sp = ref solvePoints[m.First];
                n = new(m.Nx, m.Ny, m.Nz);
                SoftVector3 ca = m.A < bodies.Count ? new(f[SoftBodyColumns.Px][m.A], f[SoftBodyColumns.Py][m.A], f[SoftBodyColumns.Pz][m.A]) : default;
                point = ca + new SoftVector3(sp.RAx, sp.RAy, sp.RAz);
            }
            if (meshStart < 0 && (uint)(c.Keys[k] >> 32) >= MeshTriangleIds && meshes.Length > 0) meshStart = count;
            if (count < pairs.Length) pairs[count] = new(c.Keys[k], n, point, pc);
            count++;
        }
        if (HasCompounds && count <= pairs.Length)
        {
            // Pairs of shapes become pairs of their bodies; the mesh pairs stay last (the highest ids).
            count = CollapsePartPairs(pairs, count);
            if (meshStart >= 0) for (meshStart = 0; meshStart < count && pairs[meshStart].IdA < MeshTriangleIds;) meshStart++;
        }
        // J24d: the pairs of mesh triangles become pairs of their mesh (when the span holds them all; else the raw count asks for more).
        if (meshStart >= 0 && count <= pairs.Length) count = CollapseMeshPairs(pairs, meshStart, count);
        return count;
    }

    /// <summary>
    /// The bodies and planes the segment from → to crosses from outside (a ray that starts inside a shape does not hit
    /// it; planes are hit from their front side). Writes at most <paramref name="hits"/>.Length hits in dense order
    /// (planes first) and returns the number of hits. No allocation.
    /// </summary>
    public int Raycast(SoftVector3 from, SoftVector3 to, Span<SoftRayHit> hits)
    {
        if (!from.IsFinite() || !to.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", "ray ends must be finite.");
        SoftVector3 d = to - from;
        int count = 0;
        foreach (var p in planes)
        {
            float denom = SoftVector3.Dot(p.Normal, d);
            float s0 = SoftVector3.Dot(p.Normal, from) - p.Offset;
            if (!(denom < 0f) || s0 < 0f) continue;
            float t = -s0 / denom;
            if (t > 1f) continue;
            if (count < hits.Length) hits[count] = new(p.Id, t, p.Normal, true);
            count++;
        }
        if (meshes.Length > 0) count = RaycastMeshes(from, to, hits, count);   // J24d
        var b = bodies;
        var f = b.F;
        for (int i = 0; i < b.Count; i++)
        {
            // segment against the fat box first
            float tmin = 0f, tmax = 1f;
            if (!Slab(from.X, d.X, f[SoftBodyColumns.FatMinX][i], f[SoftBodyColumns.FatMaxX][i], ref tmin, ref tmax)
                || !Slab(from.Y, d.Y, f[SoftBodyColumns.FatMinY][i], f[SoftBodyColumns.FatMaxY][i], ref tmin, ref tmax)
                || !Slab(from.Z, d.Z, f[SoftBodyColumns.FatMinZ][i], f[SoftBodyColumns.FatMaxZ][i], ref tmin, ref tmax)) continue;
            SoftVector3 c = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]);
            if (b.Compound[i] is { } parts) { count = RaycastParts(parts, b.Id[i], c, SoftMatrix3.FromRotation(Rotation(b, i)), from, d, hits, count); continue; }
            float t; SoftVector3 normal;
            if (b.Kind[i] == (byte)SoftShapeKind.Sphere)
            {
                float r = f[SoftBodyColumns.HalfX][i];
                SoftVector3 m = from - c;
                float aa = d.LengthSquared(), bb = SoftVector3.Dot(m, d), cc = m.LengthSquared() - r * r;
                if (cc < 0f || aa == 0f) continue;   // starts inside, or no segment
                float disc = bb * bb - aa * cc;
                if (disc < 0f || bb > 0f) continue;
                t = (-bb - SoftMath.Sqrt(disc)) / aa;
                if (t < 0f || t > 1f) continue;
                normal = (m + d * t).NormalizeOr(SoftVector3.UnitY);
            }
            else if (b.Kind[i] is (byte)SoftShapeKind.Cylinder or (byte)SoftShapeKind.Convex)
            {
                if (!SoftHull.Raycast(ShapeAt(b, i), from, d, out t, out normal)) continue;
            }
            else
            {
                SoftMatrix3 r = SoftMatrix3.FromRotation(Rotation(b, i));
                SoftVector3 lf = r.TransposeTransform(from - c), ld = r.TransposeTransform(d);
                float hx = f[SoftBodyColumns.HalfX][i], hy = f[SoftBodyColumns.HalfY][i], hz = f[SoftBodyColumns.HalfZ][i];
                if (SoftMath.Abs(lf.X) <= hx && SoftMath.Abs(lf.Y) <= hy && SoftMath.Abs(lf.Z) <= hz) continue;   // starts inside
                float t0 = 0f, t1 = 1f; int axis = -1; float sign = 0f;
                if (!Face(lf.X, ld.X, hx, 0, ref t0, ref t1, ref axis, ref sign)
                    || !Face(lf.Y, ld.Y, hy, 1, ref t0, ref t1, ref axis, ref sign)
                    || !Face(lf.Z, ld.Z, hz, 2, ref t0, ref t1, ref axis, ref sign) || axis < 0) continue;
                t = t0;
                normal = r.Column(axis) * sign;
            }
            if (count < hits.Length) hits[count] = new(b.Id[i], t, normal, false);
            count++;
        }
        return count;

        static bool Slab(float o, float dir, float lo, float hi, ref float tmin, ref float tmax)
        {
            if (dir == 0f) return o >= lo && o <= hi;
            float inv = 1f / dir;
            float a = (lo - o) * inv, c = (hi - o) * inv;
            if (a > c) (a, c) = (c, a);
            if (a > tmin) tmin = a;
            if (c < tmax) tmax = c;
            return tmin <= tmax;
        }

        // Local slab with the entering face: axis and the sign of its outward normal.
        static bool Face(float o, float dir, float h, int ax, ref float t0, ref float t1, ref int axis, ref float sign)
        {
            if (dir == 0f) return o >= -h && o <= h;
            float inv = 1f / dir;
            float a = (-h - o) * inv, c = (h - o) * inv;
            float s = -1f;
            if (a > c) { (a, c) = (c, a); s = 1f; }
            if (a > t0) { t0 = a; axis = ax; sign = s; }
            if (c < t1) t1 = c;
            return t0 <= t1;
        }
    }
}
