using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Engine.Physics.SoftStep;

/// <summary>
/// SoftStep S1 world (spec/physics-softstep-world-v1.md): boxes and spheres, static
/// planes and boxes, manifolds of up to four points with feature ids, soft step with
/// four substeps and relax, warm start, one thread. Float32 with the cross-machine rules
/// of spec/physics-softstep-numeric-v1.md. A tick is all or nothing: the step works on a
/// second copy of the state and swaps it in only when the tick finished without an
/// internal contradiction (non-finite value). Author input errors stop at the entry with
/// a SOFT_* code; out-of-range values inside the solver are clamped and counted.
/// </summary>
public sealed partial class SoftWorld
{
    private SoftWorldSettings settings;   // J24: SetGravity replaces it (saved)
    private SoftBodyColumns bodies;
    private SoftBodyColumns working;
    private SoftContactSet contacts = new();
    private SoftContactSet nextContacts = new();
    private SoftPlane[] planes;
    private long tick;

    // Lookup: body ids sorted ascending with their dense index (rebuilt on add/remove).
    private uint[] lookupIds = new uint[16];
    private int[] lookupIndex = new int[16];
    // Broad-phase order: dense indices sorted by (fat min x, id). A function of the state.
    private int[] order = new int[16];
    // J24c: the fat boxes in that order (filled after the sort each tick), so the sweep reads them one after another.
    private SweepBox[] sweepBoxes = new SweepBox[16];

    // Per-tick scratch.
    private readonly SoftBodyScratch scratch = new();
    private ulong[] candidateKeys = new ulong[256];
    private int[] candidateA = new int[256];
    private int[] candidateB = new int[256];
    private int[] candidatePlane = new int[256];
    private int[] candidateSort = new int[256];
    // Manifold k is candidate pair k of the running (or last accepted) tick; its points are 4k..4k+3.
    private SoftSolverManifold[] manifolds = new SoftSolverManifold[256];
    private SoftSolverPoint[] points = new SoftSolverPoint[1024];
    // S6: the manifolds and points of the solved pairs in solve order (colour position i: manifold i, points 4i..),
    // so the solver passes read them in sequence. Filled after colouring; after the tick the islands, the contact
    // queries and the diagnostics read them through slotOf[k]: the position of pair k (-1: not solved this tick).
    private SoftSolverManifold[] solveManifolds = new SoftSolverManifold[256];
    private SoftSolverPoint[] solvePoints = new SoftSolverPoint[1024];
    private int[] slotOf = new int[256];
    private float softBias, softMass, softImpulse, staticBias, staticMass, staticImpulse;

    /// <summary>Statistics of the last accepted tick (not saved; zero after Load).</summary>
    public SoftStepStatistics LastStatistics { get; private set; }

    /// <summary>S6: the contract of the save this world was loaded from (<see cref="SoftSave.ContractId"/> for a new world); an older one only
    /// with <see cref="SoftLoadOptions.ContinueOlderContract"/>. Not saved: a new save carries this build's contract.</summary>
    public string LoadedContract { get; private set; } = SoftSave.ContractId;

    /// <summary>Integration path. Both paths give the same bits; not saved.</summary>
    public SoftSimdMode SimdMode { get; set; } = SoftSimdMode.Vector128;

    /// <summary>Creates an empty world with static planes.</summary>
    public SoftWorld(SoftWorldSettings? settings = null, IReadOnlyList<SoftPlane>? planes = null)
    {
        this.settings = settings ?? new SoftWorldSettings();
        ValidateSettings(this.settings);
        bodies = new SoftBodyColumns(16);
        working = new SoftBodyColumns(16);
        bodies.ClearWorldSlot();
        this.planes = [];
        if (planes is not null)
        {
            var list = new SoftPlane[planes.Count];
            for (int i = 0; i < list.Length; i++)
            {
                SoftPlane p = planes[i];
                if (!p.Normal.IsFinite() || !SoftMath.IsFinite(p.Offset))
                    throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"plane {p.Id} has a non-finite normal or offset.");
                float l2 = p.Normal.LengthSquared();
                if (!(l2 > 0.998f && l2 < 1.002f))
                    throw new SoftPhysicsException("SOFT_PLANE_NORMAL_NOT_UNIT", $"plane {p.Id} normal must be unit length (|n|^2={l2.ToString("R", CultureInfo.InvariantCulture)}).");
                ValidateMaterial(p.Id, p.Material);
                if (p.MaterialClass >= PairClasses) throw new SoftPhysicsException("SOFT_MATERIAL_RANGE", $"plane {p.Id}: material class must be 0..{PairClasses - 1}.");
                for (int k = 0; k < i; k++)
                    if (list[k].Id == p.Id) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"plane id {p.Id} is used twice.");
                list[i] = p with { Normal = p.Normal.NormalizeOr(SoftVector3.UnitY) };
            }
            this.planes = list;
        }
    }

    /// <summary>The settings (saved with the world).</summary>
    public SoftWorldSettings Settings => settings;
    /// <summary>Accepted ticks so far.</summary>
    public long Tick => tick;
    /// <summary>Number of bodies (static and dynamic, planes excluded).</summary>
    public int BodyCount => bodies.Count;
    /// <summary>Static planes.</summary>
    public IReadOnlyList<SoftPlane> Planes => planes;

    // ------------------------------------------------------------------ author input

    private static void ValidateSettings(SoftWorldSettings s)
    {
        bool ok = s.Gravity.IsFinite() && s.TickRate is >= 1 and <= 1024 && s.Substeps is >= 1 and <= 16
            && Positive(s.ContactHertz) && Positive(s.ContactDampingRatio) && Positive(s.MaxPushOutSpeed)
            && NonNegative(s.LinearSlop) && NonNegative(s.SpeculativeDistance) && NonNegative(s.AabbMargin)
            && NonNegative(s.RestitutionThreshold) && Positive(s.MaxLinearSpeed) && Positive(s.MaxAngularSpeed)
            && Positive(s.WorldHalfExtent) && s.WorldHalfExtent <= 1e6f && NonNegative(s.ContactRefreshDistance)
            && NonNegative(s.SleepSpeed) && Positive(s.SleepTime) && s.SleepTime <= 3600f;
        if (!ok) throw new SoftPhysicsException("SOFT_SETTINGS_RANGE", "world settings must be finite, rates 1..1024 Hz, substeps 1..16, the limits positive and the sleep time 0..3600 s.");
        static bool Positive(float x) => SoftMath.IsFinite(x) && x > 0f;
        static bool NonNegative(float x) => SoftMath.IsFinite(x) && x >= 0f;
    }

    private static void ValidateMaterial(uint id, SoftMaterial m)
    {
        if (!SoftMath.IsFinite(m.Friction) || !SoftMath.IsFinite(m.Restitution) || !SoftMath.IsFinite(m.RollingResistance)
            || m.Friction < 0f || m.Friction > 10f || m.Restitution < 0f || m.Restitution > 1f || m.RollingResistance < 0f || m.RollingResistance > 1f)
            throw new SoftPhysicsException("SOFT_MATERIAL_RANGE", $"body {id}: friction must be 0..10, restitution 0..1 and rolling resistance 0..1.");
    }

    /// <summary>
    /// Checks a body as <see cref="AddBody"/> would (every code and message the same) without
    /// adding it. The id must be new among the bodies and planes now.
    /// </summary>
    public void CheckBody(SoftBodyDefinition definition, SoftBodyState state)
    {
        uint id = definition.Id;
        if (id == 0) throw new SoftPhysicsException("SOFT_BODY_ID_ZERO", "body id 0 is reserved.");
        if (Find(id) >= 0) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"body id {id} already exists.");
        foreach (var p in planes) if (p.Id == id) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"body id {id} is a plane id.");
        CheckNotMeshId(id, "body");   // J24d
        ValidateBodyValues(definition, state);
        if (definition.Compound is { } c) CheckPartRange(id, c.Count, out _); else CheckNotPartId(id, "body");
    }

    /// <summary>Adds a body at the tick boundary. Ids are unique across bodies and planes.</summary>
    public void AddBody(SoftBodyDefinition definition, SoftBodyState state)
    {
        CheckBody(definition, state);
        uint id = definition.Id;
        SoftVector3 h = definition.HalfExtents;
        bool sphere = definition.Shape == SoftShapeKind.Sphere;
        AddChecked(definition, state, id, h, sphere);
    }

    private void ValidateBodyValues(SoftBodyDefinition definition, SoftBodyState state)
    {
        uint id = definition.Id;
        if (definition.Shape is not (SoftShapeKind.Box or SoftShapeKind.Sphere or SoftShapeKind.Cylinder or SoftShapeKind.Convex or SoftShapeKind.Compound))
            throw new SoftPhysicsException("SOFT_SOLVER_UNSUPPORTED_SHAPE", $"body {id}: shape {(int)definition.Shape} is not supported by SoftStep (box, sphere, cylinder, convex, compound).");
        if ((definition.Shape == SoftShapeKind.Compound) != (definition.Compound is not null))
            throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"body {id}: a compound body has a SoftCompoundShape (Compound), other shapes none.");
        if ((definition.Shape == SoftShapeKind.Convex) != (definition.Convex is not null))
            throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"body {id}: a convex body has a SoftConvexShape (Convex), other shapes none.");
        SoftVector3 h = definition.HalfExtents;
        if (!h.IsFinite() || !SoftMath.IsFinite(definition.Mass) || !state.Position.IsFinite() || !state.Rotation.IsFinite()
            || !state.LinearVelocity.IsFinite() || !state.AngularVelocity.IsFinite())
            throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"body {id}: every value must be finite.");
        bool sphere = definition.Shape == SoftShapeKind.Sphere;
        if (definition.Shape is SoftShapeKind.Convex or SoftShapeKind.Compound)
        {
            if (definition.Segments != 0) throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"body {id}: Segments is only for cylinders.");
        }
        else if (definition.Shape == SoftShapeKind.Cylinder)
        {
            if (!(h.X >= 0.005f && h.Y >= 0.005f && h.Z >= 0.005f && h.X <= 100f && h.Y <= 100f && h.Z <= 100f))
                throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"body {id}: cylinder radii and half height must be 0.005..100 m (HalfExtents = top radius, half height, bottom radius).");
            if (definition.Segments < 3 || definition.Segments > SoftHull.MaxSegments)
                throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"body {id}: a cylinder has 3..{SoftHull.MaxSegments} segments (got {definition.Segments}).");
        }
        else if (definition.Segments != 0)
            throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"body {id}: Segments is only for cylinders.");
        else if (sphere ? !(h.X >= 0.01f && h.X <= 100f && h.Y == 0f && h.Z == 0f)
                   : !(h.X >= 0.005f && h.Y >= 0.005f && h.Z >= 0.005f && h.X <= 100f && h.Y <= 100f && h.Z <= 100f))
            throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"body {id}: box half extents must be 0.005..100 m, sphere radius 0.01..100 m (HalfExtents.Y and Z zero).");
        if (definition.IsStatic && definition.IsKinematic)
            throw new SoftPhysicsException("SOFT_INPUT_RANGE", $"body {id}: a body is static or kinematic, not both.");
        if (!definition.IsStatic && !definition.IsKinematic && !(definition.Mass >= 0.001f && definition.Mass <= 1e6f))
            throw new SoftPhysicsException("SOFT_MASS_RANGE", $"body {id}: mass must be 0.001..1e6 kg.");
        ValidateMaterial(id, definition.Material);
        if (definition.MaterialClass >= PairClasses) throw new SoftPhysicsException("SOFT_MATERIAL_RANGE", $"body {id}: material class must be 0..{PairClasses - 1}.");
        float q2 = state.Rotation.LengthSquared();
        if (!(q2 > 0.998f && q2 < 1.002f))
            throw new SoftPhysicsException("SOFT_ROTATION_NOT_UNIT", $"body {id}: rotation must be a unit quaternion (|q|^2={q2.ToString("R", CultureInfo.InvariantCulture)}).");
        float bound = settings.WorldHalfExtent;
        if (SoftMath.Abs(state.Position.X) > bound || SoftMath.Abs(state.Position.Y) > bound || SoftMath.Abs(state.Position.Z) > bound)
            throw new SoftPhysicsException("SOFT_POSITION_RANGE", $"body {id}: position outside the world cube of half size {bound} m.");
        if (state.LinearVelocity.LengthSquared() > settings.MaxLinearSpeed * settings.MaxLinearSpeed
            || state.AngularVelocity.LengthSquared() > settings.MaxAngularSpeed * settings.MaxAngularSpeed)
            throw new SoftPhysicsException("SOFT_VELOCITY_RANGE", $"body {id}: speed above the world limits ({settings.MaxLinearSpeed} m/s, {settings.MaxAngularSpeed} rad/s).");
        if (definition.IsStatic && (state.LinearVelocity.LengthSquared() != 0f || state.AngularVelocity.LengthSquared() != 0f))
            throw new SoftPhysicsException("SOFT_STATIC_VELOCITY", $"body {id}: static bodies have zero velocity.");
    }

    private void AddChecked(SoftBodyDefinition definition, SoftBodyState state, uint id, SoftVector3 h, bool sphere)
    {
        var b = bodies;
        b.Reserve(b.Count + 1);
        int i = b.Count;
        b.Count++;
        b.Id[i] = id;
        b.Kind[i] = (byte)definition.Shape;
        b.Static[i] = definition.IsStatic ? (byte)1 : definition.IsKinematic ? (byte)2 : (byte)0;   // 2: kinematic
        b.Asleep[i] = 0; b.Quiet[i] = 0; b.Island[i] = 0;
        b.Material[i] = definition.MaterialClass;
        b.Group[i] = definition.FilterGroup; b.Mask[i] = definition.FilterMask; b.Sensor[i] = definition.IsSensor ? (byte)1 : (byte)0;
        b.Segments[i] = definition.Segments;
        b.Convex[i] = definition.Convex;
        if (definition.Convex is not null) h = definition.Convex.HalfExtents;
        b.Compound[i] = definition.Compound;
        b.PartFirst[i] = 0;
        if (definition.Compound is { } parts)
        {
            h = parts.HalfExtents;
            b.PartFirst[i] = CheckPartRange(id, parts.Count, out int slot);
            InsertPartRange(slot, new(b.PartFirst[i], parts.Count, id));
        }
        var f = b.F;
        f[SoftBodyColumns.HalfX][i] = h.X; f[SoftBodyColumns.HalfY][i] = h.Y; f[SoftBodyColumns.HalfZ][i] = h.Z;
        bool solid = definition.IsStatic || definition.IsKinematic;
        float mass = solid ? 0f : definition.Mass;
        f[SoftBodyColumns.Mass][i] = mass;
        f[SoftBodyColumns.InvMass][i] = solid ? 0f : 1f / mass;
        SoftVector3 inertia;
        if (solid || definition.FixedRotation) inertia = default;
        else if (sphere)
        {
            float k = 0.4f * mass * h.X * h.X;
            inertia = new(1f / k, 1f / k, 1f / k);
        }
        else if (definition.Compound is not null)
        {
            SoftVector3 u = definition.Compound.UnitInertia;
            inertia = new(1f / (mass * u.X), 1f / (mass * u.Y), 1f / (mass * u.Z));
        }
        else if (definition.Convex is not null)
        {
            // J24c: the full tensor of the shape (WorldInverseInertia); the columns hold volume / mass, the inverse density.
            float s = definition.Convex.Volume / mass;
            inertia = new(s, s, s);
        }
        else if (definition.Shape == SoftShapeKind.Cylinder)
        {
            // J24b: the prism's own moments about its centre (the body position), from its volume and the mass.
            SoftHull.CylinderMass(h.X, h.Y, h.Z, definition.Segments, out float volume, out float ixz, out float iy);
            float density = mass / volume;
            inertia = new(1f / (density * ixz), 1f / (density * iy), 1f / (density * ixz));
        }
        else
        {
            float x2 = 4f * h.X * h.X, y2 = 4f * h.Y * h.Y, z2 = 4f * h.Z * h.Z;
            float twelfth = mass / 12f;
            inertia = new(1f / (twelfth * (y2 + z2)), 1f / (twelfth * (x2 + z2)), 1f / (twelfth * (x2 + y2)));
        }
        f[SoftBodyColumns.InvIx][i] = inertia.X; f[SoftBodyColumns.InvIy][i] = inertia.Y; f[SoftBodyColumns.InvIz][i] = inertia.Z;
        f[SoftBodyColumns.Friction][i] = definition.Material.Friction;
        f[SoftBodyColumns.Restitution][i] = definition.Material.Restitution;
        f[SoftBodyColumns.RollingResistance][i] = definition.Material.RollingResistance;
        SoftQuaternion q = state.Rotation.Normalize();
        f[SoftBodyColumns.Px][i] = state.Position.X; f[SoftBodyColumns.Py][i] = state.Position.Y; f[SoftBodyColumns.Pz][i] = state.Position.Z;
        f[SoftBodyColumns.Qx][i] = q.X; f[SoftBodyColumns.Qy][i] = q.Y; f[SoftBodyColumns.Qz][i] = q.Z; f[SoftBodyColumns.Qw][i] = q.W;
        f[SoftBodyColumns.Vx][i] = state.LinearVelocity.X; f[SoftBodyColumns.Vy][i] = state.LinearVelocity.Y; f[SoftBodyColumns.Vz][i] = state.LinearVelocity.Z;
        f[SoftBodyColumns.Wx][i] = state.AngularVelocity.X; f[SoftBodyColumns.Wy][i] = state.AngularVelocity.Y; f[SoftBodyColumns.Wz][i] = state.AngularVelocity.Z;
        for (int c = SoftBodyColumns.Fx; c <= SoftBodyColumns.Tz; c++) f[c][i] = 0f;
        // Initial fat box: tight box plus the margin (a function of the added state).
        TightBox(b, i, SoftMatrix3.FromRotation(q), out SoftVector3 lo, out SoftVector3 hi);
        float m = settings.AabbMargin;
        f[SoftBodyColumns.FatMinX][i] = lo.X - m; f[SoftBodyColumns.FatMinY][i] = lo.Y - m; f[SoftBodyColumns.FatMinZ][i] = lo.Z - m;
        f[SoftBodyColumns.FatMaxX][i] = hi.X + m; f[SoftBodyColumns.FatMaxY][i] = hi.Y + m; f[SoftBodyColumns.FatMaxZ][i] = hi.Z + m;
        b.ClearWorldSlot();
        InsertLookup(id, i);
        EnsureOrderCapacity(b.Count);
        order[b.Count - 1] = i;
        // A new static body wakes the sleeping islands its box reaches (spec §10.1).
        if (solid && settings.SleepEnabled)
            WakeOverlapping(new(f[SoftBodyColumns.FatMinX][i], f[SoftBodyColumns.FatMinY][i], f[SoftBodyColumns.FatMinZ][i]),
                new(f[SoftBodyColumns.FatMaxX][i], f[SoftBodyColumns.FatMaxY][i], f[SoftBodyColumns.FatMaxZ][i]), i);
    }

    /// <summary>Adds an impulse at the centre of mass now (changes the velocity before the next tick).</summary>
    public void ApplyLinearImpulse(uint id, SoftVector3 impulse)
    {
        int i = Dynamic(id);
        if (!impulse.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"body {id}: impulse must be finite.");
        var f = bodies.F;
        float im = f[SoftBodyColumns.InvMass][i];
        SoftVector3 v = new SoftVector3(f[SoftBodyColumns.Vx][i], f[SoftBodyColumns.Vy][i], f[SoftBodyColumns.Vz][i]) + impulse * im;
        CheckSpeed(id, v, Angular(i));
        WakeIndex(i);
        f[SoftBodyColumns.Vx][i] = v.X; f[SoftBodyColumns.Vy][i] = v.Y; f[SoftBodyColumns.Vz][i] = v.Z;
    }

    /// <summary>Adds an impulse at a world point now (linear and angular velocity change).</summary>
    public void ApplyImpulseAtPoint(uint id, SoftVector3 impulse, SoftVector3 worldPoint)
    {
        int i = Dynamic(id);
        if (!impulse.IsFinite() || !worldPoint.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"body {id}: impulse and point must be finite.");
        var f = bodies.F;
        float im = f[SoftBodyColumns.InvMass][i];
        SoftVector3 p = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]);
        SoftMatrix3 inv = WorldInverseInertia(bodies, i, SoftMatrix3.FromRotation(Rotation(bodies, i)));
        SoftVector3 v = new SoftVector3(f[SoftBodyColumns.Vx][i], f[SoftBodyColumns.Vy][i], f[SoftBodyColumns.Vz][i]) + impulse * im;
        SoftVector3 w = Angular(i) + inv.Transform(SoftVector3.Cross(worldPoint - p, impulse));
        CheckSpeed(id, v, w);
        WakeIndex(i);
        f[SoftBodyColumns.Vx][i] = v.X; f[SoftBodyColumns.Vy][i] = v.Y; f[SoftBodyColumns.Vz][i] = v.Z;
        f[SoftBodyColumns.Wx][i] = w.X; f[SoftBodyColumns.Wy][i] = w.Y; f[SoftBodyColumns.Wz][i] = w.Z;
    }

    /// <summary>Adds a force and torque applied during the next tick only (saved until then).</summary>
    public void ApplyForce(uint id, SoftVector3 force, SoftVector3 torque = default)
    {
        int i = Dynamic(id);
        if (!force.IsFinite() || !torque.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"body {id}: force and torque must be finite.");
        var f = bodies.F;
        float fx = f[SoftBodyColumns.Fx][i] + force.X, fy = f[SoftBodyColumns.Fy][i] + force.Y, fz = f[SoftBodyColumns.Fz][i] + force.Z;
        float tx = f[SoftBodyColumns.Tx][i] + torque.X, ty = f[SoftBodyColumns.Ty][i] + torque.Y, tz = f[SoftBodyColumns.Tz][i] + torque.Z;
        if (!SoftMath.IsFinite(fx) || !SoftMath.IsFinite(fy) || !SoftMath.IsFinite(fz) || !SoftMath.IsFinite(tx) || !SoftMath.IsFinite(ty) || !SoftMath.IsFinite(tz))
            throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"body {id}: accumulated force overflowed.");
        WakeIndex(i);
        f[SoftBodyColumns.Fx][i] = fx; f[SoftBodyColumns.Fy][i] = fy; f[SoftBodyColumns.Fz][i] = fz;
        f[SoftBodyColumns.Tx][i] = tx; f[SoftBodyColumns.Ty][i] = ty; f[SoftBodyColumns.Tz][i] = tz;
    }

    private void CheckSpeed(uint id, SoftVector3 v, SoftVector3 w)
    {
        if (!v.IsFinite() || !w.IsFinite() || v.LengthSquared() > settings.MaxLinearSpeed * settings.MaxLinearSpeed
            || w.LengthSquared() > settings.MaxAngularSpeed * settings.MaxAngularSpeed)
            throw new SoftPhysicsException("SOFT_VELOCITY_RANGE", $"body {id}: the impulse would exceed the world speed limits.");
    }

    private int Dynamic(uint id)
    {
        int i = Find(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
        if (bodies.Static[i] != 0) throw new SoftPhysicsException("SOFT_BODY_STATIC", $"body {id} is static.");
        return i;
    }

    // A dynamic or kinematic body (J24: pose and velocity changes).
    private int Movable(uint id)
    {
        int i = Find(id);
        if (i < 0 && MeshIndex(id) >= 0) throw new SoftPhysicsException("SOFT_BODY_STATIC", $"mesh {id} is static (remove it and add it again to move it).");   // J24d
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
        if (bodies.Static[i] == 1) throw new SoftPhysicsException("SOFT_BODY_STATIC", $"body {id} is static.");
        return i;
    }

    /// <summary>J24: true for a kinematic body (dense index).</summary>
    public bool IsKinematicAt(int index)
    {
        if ((uint)index >= (uint)bodies.Count) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"index {index} is out of range.");
        return bodies.Static[index] == 2;
    }

    private SoftVector3 Angular(int i) => new(bodies.F[SoftBodyColumns.Wx][i], bodies.F[SoftBodyColumns.Wy][i], bodies.F[SoftBodyColumns.Wz][i]);

    // ------------------------------------------------------------------ queries

    /// <summary>True when a body with this id exists.</summary>
    public bool Contains(uint id) => Find(id) >= 0;

    /// <summary>Pose after the last accepted tick.</summary>
    public SoftPose GetPose(uint id)
    {
        int i = Find(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
        var f = bodies.F;
        return new(new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]), Rotation(bodies, i));
    }

    /// <summary>Velocity after the last accepted tick.</summary>
    public SoftVelocity GetVelocity(uint id)
    {
        int i = Find(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
        var f = bodies.F;
        return new(new(f[SoftBodyColumns.Vx][i], f[SoftBodyColumns.Vy][i], f[SoftBodyColumns.Vz][i]), Angular(i));
    }

    /// <summary>S5: the dense index of a body (the order of <see cref="CopyBodyIds"/>), or -1. Valid until the next
    /// AddBody, RemoveBodies or Step.</summary>
    public int IndexOf(uint id) => Find(id);

    /// <summary>S5: pose and velocity of the body at a dense index (no allocation; any thread while nothing changes the world).</summary>
    public void ReadBody(int index, out SoftPose pose, out SoftVelocity velocity)
    {
        if ((uint)index >= (uint)bodies.Count) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"dense index {index} (bodies {bodies.Count}).");
        var f = bodies.F;
        pose = new(new(f[SoftBodyColumns.Px][index], f[SoftBodyColumns.Py][index], f[SoftBodyColumns.Pz][index]), Rotation(bodies, index));
        velocity = new(new(f[SoftBodyColumns.Vx][index], f[SoftBodyColumns.Vy][index], f[SoftBodyColumns.Vz][index]), Angular(index));
    }

    /// <summary>S5: whether the body at a dense index is static.</summary>
    public bool IsStaticAt(int index)
    {
        if ((uint)index >= (uint)bodies.Count) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"dense index {index} (bodies {bodies.Count}).");
        return bodies.Static[index] != 0;
    }

    /// <summary>Body ids in dense (insertion) order.</summary>
    public uint[] BodyIds()
    {
        var ids = new uint[bodies.Count];
        Array.Copy(bodies.Id, ids, ids.Length);
        return ids;
    }

    /// <summary>Copies every body's id (dense order) into the span; returns the count (S4: no allocation).</summary>
    public int CopyBodyIds(Span<uint> ids)
    {
        int n = bodies.Count;
        bodies.Id.AsSpan(0, n).CopyTo(ids);
        return n;
    }

    /// <summary>Copies every body's pose (dense order) into the spans; returns the count.</summary>
    public int CopyPoses(Span<SoftVector3> positions, Span<SoftQuaternion> rotations)
    {
        int n = Math2.Min(bodies.Count, Math2.Min(positions.Length, rotations.Length));
        var f = bodies.F;
        for (int i = 0; i < n; i++)
        {
            positions[i] = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]);
            rotations[i] = Rotation(bodies, i);
        }
        return n;
    }

    /// <summary>Copies every body's velocity (dense order); returns the count.</summary>
    public int CopyVelocities(Span<SoftVector3> linear, Span<SoftVector3> angular)
    {
        int n = Math2.Min(bodies.Count, Math2.Min(linear.Length, angular.Length));
        var f = bodies.F;
        for (int i = 0; i < n; i++)
        {
            linear[i] = new(f[SoftBodyColumns.Vx][i], f[SoftBodyColumns.Vy][i], f[SoftBodyColumns.Vz][i]);
            angular[i] = new(f[SoftBodyColumns.Wx][i], f[SoftBodyColumns.Wy][i], f[SoftBodyColumns.Wz][i]);
        }
        return n;
    }

    /// <summary>Static flags and half extents (dense order) for diagnostics and drawing.</summary>
    public (bool IsStatic, SoftShapeKind Shape, SoftVector3 HalfExtents) GetShape(int denseIndex)
    {
        if ((uint)denseIndex >= (uint)bodies.Count) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"dense index {denseIndex} is out of range.");
        var f = bodies.F;
        return (bodies.Static[denseIndex] != 0, (SoftShapeKind)bodies.Kind[denseIndex],
            new(f[SoftBodyColumns.HalfX][denseIndex], f[SoftBodyColumns.HalfY][denseIndex], f[SoftBodyColumns.HalfZ][denseIndex]));
    }

    /// <summary>Contact points remembered from the last tick (their impulses warm-start the next tick).</summary>
    public int RememberedContactPoints => contacts.TotalPoints();

    /// <summary>A short machine-readable description: contract, settings, counts, supported features and codes.</summary>
    public string Describe()
    {
        var s = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        s.Append("{\"solver\":\"SoftStep\",\"stage\":\"S6\",\"contract\":\"").Append(SoftSave.ContractId).Append("\",");
        s.Append("\"number\":\"float32 (no FMA, no library transcendentals, Vector128 only, fixed order)\",");
        s.Append("\"tick\":").Append(tick.ToString(c)).Append(",\"bodies\":").Append(bodies.Count.ToString(c));
        s.Append(",\"planes\":").Append(planes.Length.ToString(c)).Append(",\"pairs\":").Append(contacts.Count.ToString(c));
        s.Append(",\"rememberedPoints\":").Append(contacts.TotalPoints().ToString(c)).Append(",\"joints\":").Append(jointCount.ToString(c));
        s.Append(",\"tickRate\":").Append(settings.TickRate.ToString(c)).Append(",\"substeps\":").Append(settings.Substeps.ToString(c));
        s.Append(",\"contactHertz\":").Append(settings.ContactHertz.ToString("R", c)).Append(",\"dampingRatio\":").Append(settings.ContactDampingRatio.ToString("R", c));
        s.Append(",\"simd\":\"").Append(SimdMode.ToString()).Append('"');
        s.Append(",\"workers\":").Append((Scheduler?.WorkerCount ?? 1).ToString(c)).Append(",\"maxColors\":").Append(MaxColors.ToString(c));
        s.Append(",\"sleep\":{\"enabled\":").Append(settings.SleepEnabled ? "true" : "false").Append(",\"speed\":").Append(settings.SleepSpeed.ToString("R", c))
            .Append(",\"time\":").Append(settings.SleepTime.ToString("R", c)).Append(",\"awake\":").Append(CountAwakeDynamic(bodies).ToString(c)).Append('}');
        s.Append(",\"shapes\":[\"box\",\"sphere\",\"cylinder\",\"convex polyhedron\",\"compound\",\"static plane\",\"static box\"]");
        s.Append(",\"unsupported\":[\"capsule\",\"dynamic mesh\",\"hinge limits\",\"CCD\",\"controller\",\"ragdoll\"]");
        s.Append(",\"codes\":[\"SOFT_INPUT_NOT_FINITE\",\"SOFT_BODY_ID_ZERO\",\"SOFT_BODY_DUPLICATE\",\"SOFT_BODY_UNKNOWN\",\"SOFT_BODY_STATIC\",\"SOFT_SOLVER_UNSUPPORTED_SHAPE\",\"SOFT_SHAPE_RANGE\",\"SOFT_MASS_RANGE\",\"SOFT_MATERIAL_RANGE\",\"SOFT_ROTATION_NOT_UNIT\",\"SOFT_POSITION_RANGE\",\"SOFT_VELOCITY_RANGE\",\"SOFT_STATIC_VELOCITY\",\"SOFT_PLANE_NORMAL_NOT_UNIT\",\"SOFT_SETTINGS_RANGE\",\"SOFT_INTERNAL_NONFINITE\",\"SOFT_SAVE_MAGIC\",\"SOFT_SAVE_OLD_SOLVER\",\"SOFT_SAVE_CONTRACT\",\"SOFT_SAVE_TRUNCATED\",\"SOFT_SAVE_INVALID\",\"SOFT_CONVEX_VERTEX_COUNT\",\"SOFT_CONVEX_FACE_COUNT\",\"SOFT_CONVEX_FACE\",\"SOFT_CONVEX_NOT_CLOSED\",\"SOFT_CONVEX_DEGENERATE\",\"SOFT_CONVEX_WINDING\",\"SOFT_CONVEX_NOT_PLANAR\",\"SOFT_CONVEX_NOT_CONVEX\",\"SOFT_COMPOUND_COUNT\",\"SOFT_BODY_ID_RANGE\"]}");
        return s.ToString();
    }

    // ------------------------------------------------------------------ helpers

    private int Find(uint id)
    {
        int lo = 0, hi = bodies.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            uint m = lookupIds[mid];
            if (m == id) return lookupIndex[mid];
            if (m < id) lo = mid + 1; else hi = mid - 1;
        }
        return -1;
    }

    private void RebuildLookup()
    {
        int n = bodies.Count;
        if (lookupIds.Length < n) { lookupIds = new uint[n * 2]; lookupIndex = new int[n * 2]; }
        for (int i = 0; i < n; i++) { lookupIds[i] = bodies.Id[i]; lookupIndex[i] = i; }
        Array.Sort(lookupIds, lookupIndex, 0, n);   // ids are unique: one possible result
    }

    private void EnsureOrderCapacity(int count)
    {
        if (order.Length < count + 1) Array.Resize(ref order, Math2.Max(count + 1, order.Length * 2));
    }

    private static SoftQuaternion Rotation(SoftBodyColumns b, int i) =>
        new(b.F[SoftBodyColumns.Qx][i], b.F[SoftBodyColumns.Qy][i], b.F[SoftBodyColumns.Qz][i], b.F[SoftBodyColumns.Qw][i]);

    private static SoftMatrix3 WorldInverseInertia(SoftBodyColumns b, int i, SoftMatrix3 r) =>
        b.Convex[i] is { } c ? SoftConvexShape.Rotate(r, c.InvUnitInertia, b.F[SoftBodyColumns.InvIx][i])
        : SoftMatrix3.RotateDiagonal(r, new(b.F[SoftBodyColumns.InvIx][i], b.F[SoftBodyColumns.InvIy][i], b.F[SoftBodyColumns.InvIz][i]));

    private static void TightBox(SoftBodyColumns b, int i, SoftMatrix3 r, out SoftVector3 lo, out SoftVector3 hi)
    {
        var f = b.F;
        SoftVector3 c = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]);
        if (b.Compound[i] is { } parts) { PartsBox(parts, c, r, out lo, out hi); return; }
        float hx = f[SoftBodyColumns.HalfX][i], hy = f[SoftBodyColumns.HalfY][i], hz = f[SoftBodyColumns.HalfZ][i];
        SoftVector3 e;
        if (b.Kind[i] == (byte)SoftShapeKind.Sphere) e = new(hx, hx, hx);
        else
        {
            if (b.Kind[i] == (byte)SoftShapeKind.Cylinder) { hx = SoftMath.Max(hx, hz); hz = hx; }   // the box around the rings
            e = new(
            SoftMath.Abs(r.M00) * hx + SoftMath.Abs(r.M01) * hy + SoftMath.Abs(r.M02) * hz,
            SoftMath.Abs(r.M10) * hx + SoftMath.Abs(r.M11) * hy + SoftMath.Abs(r.M12) * hz,
            SoftMath.Abs(r.M20) * hx + SoftMath.Abs(r.M21) * hy + SoftMath.Abs(r.M22) * hz);
        }
        lo = c - e;
        hi = c + e;
    }
}

/// <summary>
/// Statistics of one tick (not saved). Clamp counts are the solver's carried-over
/// out-of-range values; times are Stopwatch ticks of the phases.
/// </summary>
public readonly record struct SoftStepStatistics(
    long Tick,
    int BodyCount,
    int PairCount,
    int NewPairCount,
    int RemovedPairCount,
    int RefitCount,
    int ManifoldCount,
    int PointCount,
    int SpeculativePointCount,
    int WarmStartedPointCount,
    int LinearClampCount,
    int AngularClampCount,
    int PositionClampCount,
    int PenetrationCarryCount,
    float MaxPenetration,
    float MaxPreClampLinearSpeed,
    float MaxPreClampAngularSpeed,
    long BroadTicks,
    long NarrowTicks,
    long PrepareTicks,
    long SolveTicks,
    long IntegrateTicks,
    long TotalTicks,
    int RefreshedPairCount,
    long RefreshTicks,
    int AwakeBodyCount = 0,
    int WokenIslandCount = 0,
    int SleptIslandCount = 0)
{
    /// <summary>Workers that ran the tick (1 without a scheduler).</summary>
    public int Workers { get; init; } = 1;
    /// <summary>Colours used by the solved pairs (spec §11.1).</summary>
    public int ColorCount { get; init; }
    /// <summary>Pairs with points that fit no colour or are in a small colour (solved after the colours on one worker).
    /// Pairs without points at colouring are not counted (see <see cref="EmptyPairCount"/>).</summary>
    public int OverflowPairCount { get; init; }
    /// <summary>Pairs without points at colouring (in the overflow; solved there only if a refresh gives them points).</summary>
    public int EmptyPairCount { get; init; }
    /// <summary>Stopwatch ticks of the colouring (one worker; inside PrepareTicks).</summary>
    public long ColorTicks { get; init; }
    /// <summary>Broad phase parts (inside BroadTicks): order sort (one worker), sweep and plane tests with the per-worker
    /// sort (all workers), merge of the lists, carried and previous pairs (one worker).</summary>
    public long BroadOrderTicks { get; init; }
    /// <inheritdoc cref="BroadOrderTicks"/>
    public long BroadSweepTicks { get; init; }
    /// <inheritdoc cref="BroadOrderTicks"/>
    public long BroadFinishTicks { get; init; }
    /// <summary>J24b: parts of PrepareTicks and SolveTicks: the start of the tick (state copy, rotations, inertia, refit),
    /// the restitution pass with the end of tick (impulses kept, forces cleared, finite check), and the islands and sleep.</summary>
    public long BeginTicks { get; init; }
    /// <inheritdoc cref="BeginTicks"/>
    public long EndTicks { get; init; }
    /// <inheritdoc cref="BeginTicks"/>
    public long SleepTicks { get; init; }

    /// <summary>Stopwatch ticks per second (for converting the phase times).</summary>
    public static long Frequency => Stopwatch.Frequency;
}
