using System.Diagnostics;
using Engine.Core.Jobs;
using Engine.Physics.SoftStep;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Physics;

/// <summary>
/// J24: one cannon-es shaped world of a page (js/cannon-es.js) on a SoftWorld. The page and C# share typed arrays that
/// view this object's arrays (no copies across the boundary, no allocation per tick):
/// <list type="bullet">
/// <item><c>state</c> Float32Array, <see cref="Stride"/> floats per slot: position, quaternion, velocity, angular velocity,
/// asleep (C# writes after each tick).</item>
/// <item><c>prev</c> the same before the last tick (interpolation and impact speeds).</item>
/// <item><c>io</c> Float64Array: arguments of add, the commands of a tick, ray hits.</item>
/// <item><c>events</c> Float32Array, <see cref="EventStride"/> floats per contact that began or ended in the last tick.</item>
/// <item><c>meta</c> Int32Array: [0] buffer version (the page fetches the buffers again when it changes), [1] events.</item>
/// </list>
/// A slot is a body or a plane of the page; its SoftStep id is slot + 1.
/// </summary>
internal sealed class JsPhysicsWorld
{
    public const int Stride = 16;
    public const int EventStride = 12;
    public const int CommandStride = 12;

    private readonly SoftWorld world;
    private int capacity;
    private float[] state = [], prev = [];
    private byte[] slotKind = [];            // 0 free, 1 dynamic, 2 static body, 3 plane, 4 kinematic body, 5 mesh (J24d)
    private SoftBodyDefinition[] definitions = [];
    private float[] slotLinear = [], slotAngular = [];
    // J24c: a convex body's centre of mass in its vertex frame (the page's position is that frame's origin, SoftStep's
    // the centre of mass; the velocity is the centre of mass' in both); slotOffset[slot] is 1 when it is not zero.
    private float[] slotCom = [];
    private byte[] slotOffset = [];
    // Vehicles: what a wheel's ray skips without asking the page (filter group and mask, sensors).
    private uint[] slotGroup = [], slotMask = [];
    private bool[] slotSensor = [];
    private readonly Func<int, SoftConvexShape>? hull;
    private readonly Func<int, SoftMeshShape>? meshShape;
    private int[] denseSlot = new int[16];   // slot of each dense index (SoftWorld insertion order, compacted on removal)
    private int denseCount;
    private float[] denseLinear = new float[16], denseAngular = new float[16];
    private byte[] denseAsleep = new byte[16];
    private bool factorsDirty, anyDamping;
    private double[] io = new double[256];
    private float[] events = new float[EventStride * 64];
    private readonly int[] meta = new int[4];
    private SoftTouchingPair[] touching = new SoftTouchingPair[64], before = new SoftTouchingPair[64];
    private int touchingCount, beforeCount;
    // Slot IDs stay stable for SoftStep. Only the notification layer distinguishes
    // an actual departure from rebuilding the same body's native shape.
    private readonly HashSet<uint> departed = [];
    private SoftRayHit[] hits = new SoftRayHit[64];
    private float[] pairFriction = [], pairRestitution = [];
    private readonly Stack<int> free = new();
    private int highSlot;

    public long Ticks, StepTicks, BridgeTicks, StepMaxTicks;
    /// <summary>Managed bytes the page's thread allocated inside <see cref="Tick"/> after the first 60 ticks (growth of the
    /// buffers on the first ticks is left out), and those ticks.</summary>
    public long AllocatedBytes, AllocatedTicks;
    /// <summary>The same for every thread of the process while <see cref="Tick"/> ran (SoftStep's workers and any other).</summary>
    public long ProcessAllocatedBytes;
    /// <summary>Contact begin and end events of all ticks.</summary>
    public long Events;
    private readonly long[] stepTimes = new long[4096];
    /// <summary>Percentile (0..1) of the SoftStep step time over ticks <paramref name="from"/>.. (1-based, the first 4096 ticks).</summary>
    public double StepMsPercentile(double q, int from = 21)
    {
        int n = (int)Math.Min(Ticks, stepTimes.Length);
        if (n < from) return 0;
        var a = stepTimes[(from - 1)..n];
        Array.Sort(a);
        return Math.Round(a[Math.Min(a.Length - 1, (int)(q * a.Length))] * 1000.0 / Stopwatch.Frequency, 3);
    }
    private const int RecentTicks = 128;
    private readonly long[] recentAlloc = new long[RecentTicks];
    /// <summary>Bytes the page's thread allocated in <see cref="Tick"/> over the last 128 ticks (growth of the arrays while
    /// contacts increase shows here only while it happens), and how many of those ticks allocated nothing.</summary>
    public (long Bytes, int ZeroTicks) RecentAllocation()
    {
        long sum = 0; int zero = 0, n = (int)Math.Min(Ticks, RecentTicks);
        for (int i = 0; i < n; i++) { sum += recentAlloc[i]; if (recentAlloc[i] == 0) zero++; }
        return (sum, zero);
    }
    public int Generation { get; init; }
    public int MaxBodies;

    public JsPhysicsWorld(SoftWorldSettings settings, JobScheduler? scheduler, Func<int, SoftConvexShape>? hull = null, Func<int, SoftMeshShape>? meshShape = null)
    {
        this.hull = hull;
        this.meshShape = meshShape;
        world = new SoftWorld(settings) { Scheduler = scheduler };
        Grow(64);
    }

    public SoftWorld World => world;
    public int Bodies => denseCount;

    private void Grow(int need)
    {
        if (need <= capacity) return;
        int c = Math.Max(need, capacity * 2);
        Array.Resize(ref state, c * Stride);
        Array.Resize(ref prev, c * Stride);
        Array.Resize(ref slotKind, c);
        Array.Resize(ref definitions, c);
        Array.Resize(ref slotLinear, c);
        Array.Resize(ref slotAngular, c);
        Array.Resize(ref slotCom, 3 * c);
        Array.Resize(ref slotOffset, c);
        Array.Resize(ref slotGroup, c);
        Array.Resize(ref slotMask, c);
        Array.Resize(ref slotSensor, c);
        capacity = c;
        meta[0]++;
    }

    /// <summary>The buffers as a JS object (fetched again by the page whenever meta[0] changes).</summary>
    public JSValue Buffers()
    {
        var o = JSValue.CreateObject();
        o["state"] = JSValue.CreateExternalArrayBuffer<float>(state.AsMemory());
        o["prev"] = JSValue.CreateExternalArrayBuffer<float>(prev.AsMemory());
        o["io"] = JSValue.CreateExternalArrayBuffer<double>(io.AsMemory());
        o["events"] = JSValue.CreateExternalArrayBuffer<float>(events.AsMemory());
        o["meta"] = JSValue.CreateExternalArrayBuffer<int>(meta.AsMemory());
        return o;
    }

    /// <summary>The io array holds at least <paramref name="doubles"/> values (a new buffer version when it grew).</summary>
    public void Reserve(int doubles)
    {
        if (doubles <= io.Length) return;
        Array.Resize(ref io, Math.Max(doubles, io.Length * 2));
        meta[0]++;
    }

    private static SoftVector3 V(double[] a, int i) => new((float)a[i], (float)a[i + 1], (float)a[i + 2]);
    private static SoftQuaternion Q(double[] a, int i) => new((float)a[i], (float)a[i + 1], (float)a[i + 2], (float)a[i + 3]);

    /// <summary>
    /// Adds a body or plane from io: [0] shape (0 box, 1 sphere, 2 plane, 3 cylinder, 4 convex polyhedron), [1] 0 dynamic, 1 static, 2 kinematic, [2] fixed rotation, [3..5] half
    /// extents (sphere: radius in [3]; cylinder: top radius, half height, bottom radius), [6] mass, [7] material class, [8..10] position, [11..14] quaternion,
    /// [15..17] velocity, [18..20] angular velocity, [21] linear and [22] angular velocity factor per tick (damping),
    /// [23] collision filter group and [24] mask (int32 values), [25] 1 for a sensor (no response), [26] a cylinder's
    /// segments, [27] a convex polyhedron's id (native.convex) or (J24d, shape 5) a static mesh's id (native.mesh). Returns the slot.
    /// Shape 6 is a compound: [27] parts from io[<see cref="PartsAt"/>], <see cref="PartStride"/> values each: [0] shape (0, 1, 3 or 4 as above),
    /// [1..3] extents, [4] segments, [5] a convex polyhedron's id, [6..8] offset and [9..12] orientation in the body, [13] material
    /// class, [14] 1 for a sensor. A plane or a mesh may sit at an offset [28..30] and orientation [31..34] of its body.
    /// A convex body's position in io and in the state is its vertex frame's origin (its velocity the centre of mass').
    /// </summary>
    public const int PartsAt = 40, PartStride = 16;
    public int Add()
    {
        int shape = (int)io[0];
        bool isStatic = io[1] == 1, kinematic = io[1] == 2;
        int slot = free.Count > 0 ? PopLowestFree() : highSlot++;
        Grow(slot + 1);
        uint id = (uint)slot + 1;
        SoftVector3 p = V(io, 8);
        SoftQuaternion q = Q(io, 11);
        byte material = (byte)io[7];
        uint group = (uint)(int)io[23], mask = (uint)(int)io[24];
        bool sensor = io[25] != 0;
        // a plane's or mesh's own place in its body: the solver gets the shape's pose, the page keeps the body's
        SoftVector3 sp = p; SoftQuaternion sq = q;
        if (shape is 2 or 5 && (io[28] != 0 || io[29] != 0 || io[30] != 0 || io[31] != 0 || io[32] != 0 || io[33] != 0))
        {
            sp = p + q.Normalize().Rotate(V(io, 28));
            sq = (q.Normalize() * Q(io, 31).Normalize()).Normalize();
        }
        try
        {
            if (shape == 2)
            {
                SoftVector3 n = sq.Normalize().Rotate(new(0f, 0f, 1f)).NormalizeOr(SoftVector3.UnitY);
                world.AddPlane(new SoftPlane(id, n, SoftVector3.Dot(n, sp), SoftMaterial.Default)
                { MaterialClass = material, FilterGroup = group, FilterMask = mask, IsSensor = sensor });
                slotKind[slot] = 3;
            }
            else if (shape == 5)
            {
                // J24d: a static triangle mesh or height field (the page stops dynamic ones and triggers first)
                var ms = (meshShape ?? throw new InvalidOperationException("JS_PHYSICS_MESH_UNKNOWN: no meshes"))((int)io[27]);
                if (!isStatic) throw new InvalidOperationException("JS_PHYSICS_UNSUPPORTED_DYNAMIC_MESH: SoftStep meshes are static");
                if (sensor) throw new InvalidOperationException("JS_PHYSICS_UNSUPPORTED_MESH_TRIGGER: SoftStep meshes always push");
                world.AddMesh(new SoftMesh(id, ms, sp, sq, SoftMaterial.Default) { MaterialClass = material, FilterGroup = group, FilterMask = mask });
                slotKind[slot] = 5;
            }
            else
            {
                SoftConvexShape? convex = shape == 4 ? (hull ?? throw new InvalidOperationException("JS_PHYSICS_CONVEX_UNKNOWN: no shapes"))((int)io[27]) : null;
                var d = shape == 6 ? SoftBodyDefinition.Shapes(id, Compound(), isStatic || kinematic ? 0f : (float)io[6], SoftMaterial.Default) with
                {
                    IsStatic = isStatic, FixedRotation = io[2] != 0, MaterialClass = material, IsKinematic = kinematic, FilterGroup = group, FilterMask = mask, IsSensor = sensor,
                }
                : new SoftBodyDefinition(id, shape == 1 ? SoftShapeKind.Sphere : shape == 3 ? SoftShapeKind.Cylinder : shape == 4 ? SoftShapeKind.Convex : SoftShapeKind.Box,
                    shape == 1 ? new((float)io[3], 0f, 0f) : convex is not null ? convex.HalfExtents : V(io, 3), isStatic || kinematic ? 0f : (float)io[6], SoftMaterial.Default, isStatic)
                {
                    FixedRotation = io[2] != 0, MaterialClass = material, IsKinematic = kinematic, FilterGroup = group, FilterMask = mask, IsSensor = sensor,
                    Segments = shape == 3 ? (byte)io[26] : (byte)0, Convex = convex,
                };
                SetOffset(slot, convex);
                if (slotOffset[slot] != 0) p = p + Offset(slot, q.Normalize());
                world.AddBody(d, new SoftBodyState(p, q, isStatic ? default : V(io, 15), isStatic ? default : V(io, 18)));
                definitions[slot] = d;
                slotKind[slot] = isStatic ? (byte)2 : kinematic ? (byte)4 : (byte)1;
                if (denseCount == denseSlot.Length) GrowDense(denseCount * 2);
                denseSlot[denseCount++] = slot;
                slotLinear[slot] = (float)io[21]; slotAngular[slot] = (float)io[22];
                factorsDirty = true;
            }
        }
        catch
        {
            free.Push(slot);
            slotOffset[slot] = 0;
            throw;
        }
        if (slotOffset[slot] != 0) { var pose = world.GetPose(id); var vel = world.GetVelocity(id); WriteSlot(slot, pose.Position, pose.Rotation, vel.Linear, vel.Angular, false); }
        else WriteSlot(slot, p, q.Normalize(), shape == 2 || isStatic ? default : V(io, 15), shape == 2 || isStatic ? default : V(io, 18), false);
        slotGroup[slot] = group; slotMask[slot] = mask; slotSensor[slot] = sensor;
        MaxBodies = Math.Max(MaxBodies, denseCount);
        return slot;
    }

    // The shapes of a compound body from io (see Add). The body's position is its centre of mass, as in cannon-es: a part is
    // placed by its own centre of mass, so a convex polyhedron's part moves from its vertices' origin to there.
    private SoftCompoundShape Compound()
    {
        var parts = new SoftCompoundPart[(int)io[27]];
        for (int i = 0; i < parts.Length; i++)
        {
            int o = PartsAt + i * PartStride, kind = (int)io[o];
            SoftVector3 offset = V(io, o + 6);
            SoftQuaternion turn = Q(io, o + 9).Normalize();
            SoftConvexShape? convex = kind == 4 ? (hull ?? throw new InvalidOperationException("JS_PHYSICS_CONVEX_UNKNOWN: no shapes"))((int)io[o + 5]) : null;
            if (convex is not null) offset = offset + turn.Rotate(convex.CenterOfMass);
            parts[i] = new SoftCompoundPart(kind == 1 ? SoftShapeKind.Sphere : kind == 3 ? SoftShapeKind.Cylinder : kind == 4 ? SoftShapeKind.Convex : SoftShapeKind.Box,
                kind == 1 ? new((float)io[o + 1], 0f, 0f) : convex is not null ? convex.HalfExtents : V(io, o + 1), offset, turn)
            { Segments = kind == 3 ? (byte)io[o + 4] : (byte)0, Convex = convex, MaterialClass = (byte)io[o + 13], IsSensor = io[o + 14] != 0 };
        }
        return SoftCompoundShape.Create(parts);
    }

    private void SetOffset(int slot, SoftConvexShape? convex)
    {
        SoftVector3 c = convex?.CenterOfMass ?? default;
        slotCom[3 * slot] = c.X; slotCom[3 * slot + 1] = c.Y; slotCom[3 * slot + 2] = c.Z;
        slotOffset[slot] = c.X != 0f || c.Y != 0f || c.Z != 0f ? (byte)1 : (byte)0;
    }

    // The centre of mass relative to the vertex frame's origin, in world axes.
    private SoftVector3 Offset(int slot, SoftQuaternion q) =>
        SoftMatrix3.FromRotation(q).Transform(new SoftVector3(slotCom[3 * slot], slotCom[3 * slot + 1], slotCom[3 * slot + 2]));

    private int PopLowestFree()
    {
        // Deterministic reuse: the lowest free slot (free is small; rebuild it sorted).
        var all = free.ToArray();
        Array.Sort(all);
        free.Clear();
        for (int i = all.Length - 1; i >= 1; i--) free.Push(all[i]);
        return all[0];
    }

    private void GrowDense(int c)
    {
        Array.Resize(ref denseSlot, c);
        Array.Resize(ref denseLinear, c);
        Array.Resize(ref denseAngular, c);
        Array.Resize(ref denseAsleep, c);
    }

    public void Remove(int slot, bool leaving)
    {
        if ((uint)slot >= (uint)capacity || slotKind[slot] == 0) throw new InvalidOperationException("JS_PHYSICS_BODY_UNKNOWN: slot " + slot);
        uint id = (uint)slot + 1;
        if (slotKind[slot] == 3) world.RemovePlane(id);
        else if (slotKind[slot] == 5) world.RemoveMesh(id);
        else
        {
            world.RemoveBody(id);
            int d = Array.IndexOf(denseSlot, slot, 0, denseCount);
            Array.Copy(denseSlot, d + 1, denseSlot, d, denseCount - d - 1);
            denseCount--;
            factorsDirty = true;
        }
        if (leaving && touchingCount != 0) departed.Add(id);
        slotKind[slot] = 0;
        slotOffset[slot] = 0;
        free.Push(slot);
    }

    // p: SoftStep's (the centre of mass); the state gets the vertex frame's origin.
    private void WriteSlot(int slot, SoftVector3 p, SoftQuaternion q, SoftVector3 v, SoftVector3 w, bool asleep)
    {
        if (slotOffset[slot] != 0) p = p - Offset(slot, q);
        var s = state;
        int o = slot * Stride;
        s[o] = p.X; s[o + 1] = p.Y; s[o + 2] = p.Z;
        s[o + 3] = q.X; s[o + 4] = q.Y; s[o + 5] = q.Z; s[o + 6] = q.W;
        s[o + 7] = v.X; s[o + 8] = v.Y; s[o + 9] = v.Z;
        s[o + 10] = w.X; s[o + 11] = w.Y; s[o + 12] = w.Z;
        s[o + 13] = asleep ? 1f : 0f;
    }

    /// <summary>The pair table: <paramref name="classes"/>² friction then restitution values in io.</summary>
    public void SetPairs(int classes)
    {
        if (classes is < 1 or > SoftWorld.PairClasses) throw new InvalidOperationException("JS_PHYSICS_UNSUPPORTED_MATERIAL_COUNT: at most " + (SoftWorld.PairClasses - 1) + " materials in one world");
        const int n = SoftWorld.PairClasses * SoftWorld.PairClasses;
        if (pairFriction.Length == 0) { pairFriction = new float[n]; pairRestitution = new float[n]; }
        Array.Clear(pairFriction); Array.Clear(pairRestitution);
        for (int a = 0; a < classes; a++)
            for (int b = 0; b < classes; b++)
            {
                pairFriction[a * SoftWorld.PairClasses + b] = (float)io[a * classes + b];
                pairRestitution[a * SoftWorld.PairClasses + b] = (float)io[classes * classes + a * classes + b];
            }
        world.SetPairMaterials(pairFriction, pairRestitution);
    }

    /// <summary>
    /// One tick: applies <paramref name="commands"/> commands from io (<see cref="CommandStride"/> values each: op, slot,
    /// arguments), the damping factors, steps the SoftWorld and writes the state, then the contacts that began or ended.
    /// Returns the number of events.
    /// </summary>
    public int Tick(int commands)
    {
        long t0 = Stopwatch.GetTimestamp(), a0 = GC.GetAllocatedBytesForCurrentThread(), p0 = GC.GetTotalAllocatedBytes(false);
        Apply(commands);
        long t1 = Stopwatch.GetTimestamp();
        Step();
        long t2 = Stopwatch.GetTimestamp();
        WriteState();
        int count = Contacts();
        meta[1] = count;
        long t3 = Stopwatch.GetTimestamp();
        Ticks++; StepTicks += t2 - t1; BridgeTicks += (t1 - t0) + (t3 - t2); StepMaxTicks = Math.Max(StepMaxTicks, t2 - t1);
        if (Ticks <= stepTimes.Length) stepTimes[Ticks - 1] = t2 - t1;
        long da = GC.GetAllocatedBytesForCurrentThread() - a0;
        if (Ticks > 60) { AllocatedBytes += da; ProcessAllocatedBytes += GC.GetTotalAllocatedBytes(false) - p0; AllocatedTicks++; }
        recentAlloc[(int)(Ticks % RecentTicks)] = da;
        Events += count;
        return count;
    }

    /// <summary>Applies <paramref name="commands"/> commands from io now (between ticks); the state of a slot whose pose or
    /// velocity was set is written at once.</summary>
    public void Apply(int commands)
    {
        var a = io;
        for (int c = 0; c < commands; c++)
        {
            int o = c * CommandStride;
            int op = (int)a[o], slot = (int)a[o + 1];
            uint id = (uint)slot + 1;
            switch (op)
            {
                case 1:
                    {
                        SoftVector3 p = V(a, o + 2); SoftQuaternion q = Q(a, o + 5);
                        if (slotOffset[slot] != 0) p = p + Offset(slot, q.Normalize());
                        world.SetPose(id, new SoftPose(p, q)); Refresh(slot); break;
                    }
                case 2: world.SetVelocity(id, new SoftVelocity(V(a, o + 2), V(a, o + 5))); Refresh(slot); break;
                case 3: world.ApplyForce(id, V(a, o + 2), V(a, o + 5)); break;
                case 4: world.ApplyImpulseAtPoint(id, V(a, o + 2), V(a, o + 5)); break;
                case 5: world.WakeBody(id); break;
                case 6:
                    slotLinear[slot] = (float)a[o + 2]; slotAngular[slot] = (float)a[o + 3];
                    factorsDirty = true; break;
                case 7:
                    {
                        // a static body moved: SoftStep's static bodies never move, so it is added again at the new pose
                        // (sleeping islands it reaches wake, as for any static change).
                        var d = definitions[slot];
                        var kept = JointsOf(id);   // J24d: SoftStep drops a removed body's joints; they come back with it
                        world.RemoveBody(id);
                        SoftVector3 p = V(a, o + 2); SoftQuaternion q = Q(a, o + 5);
                        if (slotOffset[slot] != 0) p = p + Offset(slot, q.Normalize());
                        world.AddBody(d, new SoftBodyState(p, q));
                        foreach (var j in kept) world.AddJoint(j);
                        int di = Array.IndexOf(denseSlot, slot, 0, denseCount);
                        Array.Copy(denseSlot, di + 1, denseSlot, di, denseCount - di - 1);
                        denseSlot[denseCount - 1] = slot;
                        factorsDirty = true;
                        var pose = world.GetPose(id);
                        WriteSlot(slot, pose.Position, pose.Rotation, default, default, false);
                        break;
                    }
                case 8:
                    // collision filter group, mask (int32 values) and sensor flag
                    world.SetCollision(id, (uint)(int)a[o + 2], (uint)(int)a[o + 3], a[o + 4] != 0);
                    slotGroup[slot] = (uint)(int)a[o + 2]; slotMask[slot] = (uint)(int)a[o + 3]; slotSensor[slot] = a[o + 4] != 0;
                    if (slotKind[slot] != 3 && slotKind[slot] != 5) definitions[slot] = definitions[slot] with { FilterGroup = (uint)(int)a[o + 2], FilterMask = (uint)(int)a[o + 3], IsSensor = a[o + 4] != 0 };
                    break;
                default: throw new InvalidOperationException("JS_PHYSICS_COMMAND: op " + op);
            }
        }
    }

    private List<SoftJoint> JointsOf(uint id)
    {
        var list = new List<SoftJoint>();
        foreach (var j in world.Joints) if (j.BodyA == id || j.BodyB == id) list.Add(j);
        return list;
    }

    /// <summary>
    /// J24d: adds a joint, or changes the joint with that id, from io at <paramref name="o"/>: [0] id, [1] kind (1 point, 2 hinge,
    /// 3 distance, 4 lock, 5 cone and twist), [2] slot A, [3] slot B, [4..6] pivot A and [7..9] pivot B in the bodies' page frames, [10..12] axis A,
    /// [13..15] axis B, [16..19] the lock's rotation of B in A's frame, [20] distance, [21] max force, [22] collide connected,
    /// [23] enabled, [24] motor enabled, [25] motor speed, [26] motor max force,
    /// [27] the largest swing and [28] twist of a cone and twist joint (its rotation [16..19] is B's in A's frame at no swing and twist).
    /// </summary>
    public void Joint(int o)
    {
        var a = io;
        int sa = (int)a[o + 2], sb = (int)a[o + 3];
        foreach (int s in new[] { sa, sb })
            if ((uint)s >= (uint)capacity || slotKind[s] is not (1 or 2 or 4))
                throw new InvalidOperationException("JS_PHYSICS_JOINT_BODY: a joint's bodies must be bodies of the world with a box, sphere, cylinder or convex shape (a plane or mesh body cannot have one)");
        var j = new SoftJoint((uint)a[o], (SoftJointKind)(int)a[o + 1], (uint)sa + 1, (uint)sb + 1)
        {
            AnchorA = V(a, o + 4) - Com(sa), AnchorB = V(a, o + 7) - Com(sb),
            AxisA = V(a, o + 10), AxisB = V(a, o + 13), Relative = Q(a, o + 16),
            Distance = (float)a[o + 20], MaxForce = (float)a[o + 21],
            CollideConnected = a[o + 22] != 0, Enabled = a[o + 23] != 0,
            MotorEnabled = a[o + 24] != 0, MotorSpeed = (float)a[o + 25], MotorMaxForce = (float)a[o + 26],
            SwingLimit = (float)a[o + 27], TwistLimit = (float)a[o + 28],
        };
        if (world.ContainsJoint(j.Id)) world.SetJoint(j); else world.AddJoint(j);
    }

    // A convex body's centre of mass in its page frame (SoftStep's body frame starts there).
    private SoftVector3 Com(int slot) => slotOffset[slot] != 0 ? new(slotCom[3 * slot], slotCom[3 * slot + 1], slotCom[3 * slot + 2]) : default;

    /// <summary>J24d: removes a joint (nothing when SoftStep already dropped it with one of its bodies).</summary>
    public void Unjoint(uint id)
    {
        if (world.ContainsJoint(id)) world.RemoveJoint(id);
    }

    /// <summary>J24d: a joint's row forces of the last tick into io at <paramref name="o"/> (linear x y z, angular x y z,
    /// motor; zeros when SoftStep has no such joint).</summary>
    public void JointForce(uint id, int o)
    {
        var f = world.ContainsJoint(id) ? world.GetJointForce(id) : default;
        io[o] = f.Linear.X; io[o + 1] = f.Linear.Y; io[o + 2] = f.Linear.Z;
        io[o + 3] = f.Angular.X; io[o + 4] = f.Angular.Y; io[o + 5] = f.Angular.Z; io[o + 6] = f.Motor;
    }

    private void Refresh(int slot)
    {
        int d = world.IndexOf((uint)slot + 1);
        world.ReadBody(d, out var pose, out var vel);
        WriteSlot(slot, pose.Position, pose.Rotation, vel.Linear, vel.Angular, false);
    }

    private void Step()
    {
        if (factorsDirty)
        {
            anyDamping = false;
            for (int i = 0; i < denseCount; i++)
            {
                int s = denseSlot[i];
                bool dyn = slotKind[s] == 1;
                denseLinear[i] = dyn ? slotLinear[s] : 1f; denseAngular[i] = dyn ? slotAngular[s] : 1f;
                anyDamping |= denseLinear[i] != 1f || denseAngular[i] != 1f;
            }
            factorsDirty = false;
        }
        Array.Copy(state, prev, highSlot * Stride);
        if (anyDamping) world.StepScaled(denseLinear.AsSpan(0, denseCount), denseAngular.AsSpan(0, denseCount));
        else world.Step();
    }

    private void WriteState()
    {
        world.CopySleepFlags(denseAsleep);
        var st = state;
        for (int i = 0; i < denseCount; i++)
        {
            int s = denseSlot[i];
            if (slotKind[s] != 1 && slotKind[s] != 4) continue;
            bool asleep = denseAsleep[i] != 0;
            int o = s * Stride;
            if (asleep && st[o + 13] != 0f) continue;   // asleep before and after: unchanged
            world.ReadBody(i, out var pose, out var vel);
            WriteSlot(s, pose.Position, pose.Rotation, vel.Linear, vel.Angular, asleep);
        }
    }

    // Begin and end of touching pairs: the sorted pair lists of this tick and the last one, merged.
    private int Contacts()
    {
        (before, touching) = (touching, before);
        beforeCount = touchingCount;
        int n = world.CopyTouchingPairs(touching);
        if (n > touching.Length)
        {
            touching = new SoftTouchingPair[n * 2];
            n = world.CopyTouchingPairs(touching);
        }
        touchingCount = n;
        int e = 0, i = 0, j = 0;
        while (i < touchingCount || j < beforeCount)
        {
            ulong ki = i < touchingCount ? touching[i].Key : ulong.MaxValue, kj = j < beforeCount ? before[j].Key : ulong.MaxValue;
            if (ki == kj)
            {
                if (departed.Contains(before[j].IdA) || departed.Contains(before[j].IdB))
                {
                    Event(ref e, 1, touching[i]);
                    Event(ref e, 2, before[j]);
                }
                i++; j++; continue;
            }
            if (ki < kj) { Event(ref e, 1, touching[i]); i++; }
            else { Event(ref e, 2, before[j]); j++; }
        }
        departed.Clear();
        return e;
    }

    private void Event(ref int e, int type, in SoftTouchingPair p)
    {
        if ((e + 1) * EventStride > events.Length) { Array.Resize(ref events, events.Length * 2); meta[0]++; }
        var ev = events;
        int o = e * EventStride;
        int sa = (int)p.IdA - 1, sb = (int)p.IdB - 1;
        if (type == 2)
        {
            if (departed.Contains(p.IdA)) sa = -1;
            if (departed.Contains(p.IdB)) sb = -1;
        }
        ev[o] = type; ev[o + 1] = sa; ev[o + 2] = sb;
        ev[o + 3] = p.Normal.X; ev[o + 4] = p.Normal.Y; ev[o + 5] = p.Normal.Z;
        ev[o + 6] = p.Point.X; ev[o + 7] = p.Point.Y; ev[o + 8] = p.Point.Z;
        float impact = 0f;
        if (type == 1)
        {
            // cannon's getImpactVelocityAlongNormal: n · (vA(point) - vB(point)) with the velocities before the tick
            SoftVector3 va = PointVelocity(sa, p.Point), vb = PointVelocity(sb, p.Point);
            impact = SoftVector3.Dot(p.Normal, va - vb);
        }
        ev[o + 9] = impact;
        ev[o + 10] = p.PartA; ev[o + 11] = p.PartB;
        e++;
    }

    private SoftVector3 PointVelocity(int slot, SoftVector3 point)
    {
        if (slotKind[slot] != 1 && slotKind[slot] != 4) return default;
        var s = prev;
        int o = slot * Stride;
        SoftVector3 c = new(s[o], s[o + 1], s[o + 2]), v = new(s[o + 7], s[o + 8], s[o + 9]), w = new(s[o + 10], s[o + 11], s[o + 12]);
        if (slotOffset[slot] != 0) c = c + Offset(slot, new SoftQuaternion(s[o + 3], s[o + 4], s[o + 5], s[o + 6]));   // the centre of mass
        return v + SoftVector3.Cross(w, point - c);
    }

    /// <summary>Ray hits written to io: [slot, fraction, nx, ny, nz, shape of the body] each, nearest first. Returns the count.</summary>
    public int Raycast(double fx, double fy, double fz, double tx, double ty, double tz)
    {
        int n = Hits(new((float)fx, (float)fy, (float)fz), new((float)tx, (float)ty, (float)tz));
        Reserve(n * HitStride);
        for (int i = 0; i < n; i++) WriteHit(i * HitStride, hits[i]);
        return n;
    }

    public const int HitStride = 6, WheelRayStride = 7;

    /// <summary>A vehicle's wheels: <paramref name="rays"/> rays from io ([0..2] from, [3..5] to, [6] the chassis' slot, which is
    /// skipped), answered in place: the nearest body that pushes, as <see cref="Raycast"/> writes a hit, or slot -1. Sensors and
    /// bodies whose filter group or mask is 0 are skipped, as the page's own rays do.</summary>
    public int WheelRays(int rays)
    {
        for (int r = 0; r < rays; r++)
        {
            int o = r * WheelRayStride, own = (int)io[o + 6];
            int n = Hits(V(io, o), V(io, o + 3));
            io[o] = -1;
            for (int i = 0; i < n; i++)
            {
                int s = (int)hits[i].Id - 1;
                if (s == own || slotSensor[s] || slotGroup[s] == 0 || slotMask[s] == 0) continue;
                if (slotKind[s] is 1 or 2 or 4 && definitions[s].Compound is { } c && c.Part(hits[i].Part).IsSensor) continue;
                WriteHit(o, hits[i]);
                break;
            }
        }
        return rays;
    }

    // Every body a ray meets, nearest first (insertion sort: few hits; ties by slot).
    private int Hits(SoftVector3 from, SoftVector3 to)
    {
        int n = world.Raycast(from, to, hits);
        if (n > hits.Length) { hits = new SoftRayHit[n * 2]; n = world.Raycast(from, to, hits); }
        for (int i = 1; i < n; i++)
        {
            var h = hits[i]; int k = i - 1;
            while (k >= 0 && (hits[k].Fraction > h.Fraction || (hits[k].Fraction == h.Fraction && hits[k].Id > h.Id))) { hits[k + 1] = hits[k]; k--; }
            hits[k + 1] = h;
        }
        return n;
    }

    private void WriteHit(int o, in SoftRayHit h)
    {
        io[o] = h.Id - 1; io[o + 1] = h.Fraction;
        io[o + 2] = h.Normal.X; io[o + 3] = h.Normal.Y; io[o + 4] = h.Normal.Z; io[o + 5] = h.Part;
    }

    /// <summary>FNV-1a of the state of every slot in use (the page's determinism check).</summary>
    public string Hash()
    {
        uint h = 2166136261;
        for (int s = 0; s < highSlot; s++)
        {
            if (slotKind[s] == 0) continue;
            for (int k = 0; k < 14; k++)
            {
                uint bits = BitConverter.SingleToUInt32Bits(state[s * Stride + k]);
                for (int b = 0; b < 4; b++) { h ^= (bits >> (8 * b)) & 0xFF; h *= 16777619; }
            }
        }
        return h.ToString("x8");
    }
}
