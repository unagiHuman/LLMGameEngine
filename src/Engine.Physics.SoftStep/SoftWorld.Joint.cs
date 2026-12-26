using System.Runtime.CompilerServices;

namespace Engine.Physics.SoftStep;

/// <summary>J24d: a joint placed in a world: the definition and what is derived from it once (shared by forks).</summary>
internal sealed class SoftJointInstance
{
    internal readonly SoftJoint J;
    internal readonly SoftVector3 AxisA, AxisB;   // unit
    internal readonly SoftVector3 P, Q;           // hinge: two unit axes perpendicular to AxisA, in A's space
    internal readonly SoftMatrix3 Rel;            // lock: rotation of B in A's space
    internal readonly SoftVector3 TwistB;         // cone-twist: P in B's space at zero swing and twist, perpendicular to AxisB
    internal readonly float SwingSin, SwingCos, TwistSin, TwistCos;

    internal SoftJointInstance(SoftJoint j)
    {
        J = j;
        AxisA = j.AxisA.NormalizeOr(new(1f, 0f, 0f));
        AxisB = j.AxisB.NormalizeOr(new(1f, 0f, 0f));
        // P: the cross product with the world axis least aligned with AxisA; Q completes the frame.
        SoftVector3 a = AxisA, abs = a.Abs();
        SoftVector3 other = abs.X <= abs.Y && abs.X <= abs.Z ? new(1f, 0f, 0f) : abs.Y <= abs.Z ? new(0f, 1f, 0f) : new(0f, 0f, 1f);
        P = SoftVector3.Cross(a, other).NormalizeOr(new(0f, 1f, 0f));
        Q = SoftVector3.Cross(a, P).NormalizeOr(new(0f, 0f, 1f));
        Rel = SoftMatrix3.FromRotation(j.Relative.Normalize());
        if (j.Kind != SoftJointKind.ConeTwist) return;
        SoftVector3 t = Rel.TransposeTransform(P);
        t = t - AxisB * SoftVector3.Dot(t, AxisB);
        SoftVector3 e = AxisB.Abs();
        other = e.X <= e.Y && e.X <= e.Z ? new(1f, 0f, 0f) : e.Y <= e.Z ? new(0f, 1f, 0f) : new(0f, 0f, 1f);
        TwistB = t.LengthSquared() > 1e-6f ? t.NormalizeOr(P) : SoftVector3.Cross(AxisB, other).NormalizeOr(P);
        SoftMath.SinCos(j.SwingLimit, out SwingSin, out SwingCos);
        SoftMath.SinCos(j.TwistLimit, out TwistSin, out TwistCos);
    }
}

// J24d (spec §19): joints. They are solved on one worker, in id order, at the start of every warm-start, bias and relax pass
// (before the contacts of the pass) and again after the contacts of the bias and relax passes, so the result does not
// depend on the worker count. A world without joints runs none of
// this (its numbers are the same bits as before).
public sealed partial class SoftWorld
{
    /// <summary>J24d: most joints of a world.</summary>
    public const int MaxJoints = 1 << 16;
    private const int JointSlots = 8;   // impulses per joint: 0-2 linear, 3-5 angular (cone-twist: 3-4 swing, 5 twist), 6 motor
    // Joint stiffness: the contact rule's quarter of the substep rate (the cap), damping ratio 5 (spec §19.2).
    private const float JointDampingRatio = 5f;

    private SoftJointInstance[] joints = [];   // by id, jointCount used (Fork copies)
    private int jointCount;
    private float[] jointImpulse = [];         // JointSlots per joint, the accepted state (saved)
    private float[] jointWork = [];            // the same within a tick (accepted with the tick)
    private ulong[] noCollide = [];            // sorted pair keys of enabled joints with CollideConnected false
    private bool noCollideDirty;
    private JointPrep[] jointPrep = new JointPrep[16];
    private bool jointTick;
    private float jointBias, jointMass, jointImpulseScale;

    private struct JointPrep
    {
        internal int A, B;
        internal int Active;
        internal float Dcx, Dcy, Dcz;   // position of B - position of A at the start of the tick
        internal float MaxImpulse, MotorMaxImpulse;
    }

    /// <summary>J24d: the joints, by id.</summary>
    public IReadOnlyList<SoftJoint> Joints
    {
        get
        {
            var list = new SoftJoint[jointCount];
            for (int i = 0; i < list.Length; i++) list[i] = joints[i].J;
            return list;
        }
    }

    /// <summary>J24d: adds a joint at the tick boundary and wakes both bodies (spec §19).</summary>
    public void AddJoint(SoftJoint joint)
    {
        Validate(joint);
        if (JointIndex(joint.Id) >= 0) throw new SoftPhysicsException("SOFT_JOINT_DUPLICATE", $"joint id {joint.Id} already exists.");
        if (jointCount >= MaxJoints) throw new SoftPhysicsException("SOFT_JOINT_COUNT", $"a world holds at most {MaxJoints} joints (they are solved on one worker; spec §19.4).");
        InsertJoint(joint, default);
        WakeJointBodies(joint);
    }

    /// <summary>J24d: replaces a joint's definition (same id, kind and bodies; anchors, axes, limits, motor, collision and
    /// enabled may change) and wakes both bodies. The remembered impulses stay unless the joint is disabled.</summary>
    public void SetJoint(SoftJoint joint)
    {
        int i = JointIndex(joint.Id);
        if (i < 0) throw new SoftPhysicsException("SOFT_JOINT_UNKNOWN", $"joint id {joint.Id} does not exist.");
        var old = joints[i].J;
        if (old.Kind != joint.Kind || old.BodyA != joint.BodyA || old.BodyB != joint.BodyB)
            throw new SoftPhysicsException("SOFT_JOINT_CHANGE", $"joint {joint.Id}: the kind and the bodies do not change (remove it and add a new one).");
        Validate(joint);
        joints[i] = new SoftJointInstance(joint);
        if (!joint.Enabled) Array.Clear(jointImpulse, i * JointSlots, JointSlots);
        noCollideDirty = true;
        WakeJointBodies(old);
    }

    /// <summary>J24d: removes a joint at the tick boundary and wakes both bodies.</summary>
    public void RemoveJoint(uint id)
    {
        int i = JointIndex(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_JOINT_UNKNOWN", $"joint id {id} does not exist.");
        var j = joints[i].J;
        RemoveJointAt(i);
        WakeJointBodies(j);
    }

    /// <summary>J24d: true when the world has a joint with this id.</summary>
    public bool ContainsJoint(uint id) => JointIndex(id) >= 0;

    /// <summary>J24d: the rows' forces of a joint in the last accepted tick (zero before its first tick).</summary>
    public SoftJointForce GetJointForce(uint id)
    {
        int i = JointIndex(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_JOINT_UNKNOWN", $"joint id {id} does not exist.");
        float s = settings.TickRate * settings.Substeps;   // 1 / h
        int o = i * JointSlots;
        float[] p = jointImpulse;
        return new(new(p[o] * s, p[o + 1] * s, p[o + 2] * s), new(p[o + 3] * s, p[o + 4] * s, p[o + 5] * s), p[o + 6] * s);
    }

    private int JointIndex(uint id)
    {
        int lo = 0, hi = jointCount;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            uint m = joints[mid].J.Id;
            if (m == id) return mid;
            if (m < id) lo = mid + 1; else hi = mid;
        }
        return -1;
    }

    private void Validate(SoftJoint j)
    {
        ArgumentNullException.ThrowIfNull(j);
        if (j.Id == 0) throw new SoftPhysicsException("SOFT_JOINT_ID", "joint id 0 is reserved.");
        if (j.Kind < SoftJointKind.Point || j.Kind > SoftJointKind.ConeTwist) throw new SoftPhysicsException("SOFT_JOINT_KIND", $"joint {j.Id}: unknown kind {(int)j.Kind}.");
        if (j.BodyA == j.BodyB) throw new SoftPhysicsException("SOFT_JOINT_BODY", $"joint {j.Id}: body A and body B are the same body {j.BodyA}.");
        if (Find(j.BodyA) < 0) throw new SoftPhysicsException("SOFT_JOINT_BODY", $"joint {j.Id}: body {j.BodyA} does not exist.");
        if (Find(j.BodyB) < 0) throw new SoftPhysicsException("SOFT_JOINT_BODY", $"joint {j.Id}: body {j.BodyB} does not exist.");
        if (!j.AnchorA.IsFinite() || !j.AnchorB.IsFinite() || !j.AxisA.IsFinite() || !j.AxisB.IsFinite() || !j.Relative.IsFinite()
            || !SoftMath.IsFinite(j.Distance) || !SoftMath.IsFinite(j.MotorSpeed) || j.MaxForce != j.MaxForce || j.MotorMaxForce != j.MotorMaxForce)
            throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"joint {j.Id}: anchors, axes, rotation, distance and motor speed must be finite.");
        float reach = 2f * settings.WorldHalfExtent;
        if (j.AnchorA.Abs() is var ea && (ea.X > reach || ea.Y > reach || ea.Z > reach) || j.AnchorB.Abs() is var eb && (eb.X > reach || eb.Y > reach || eb.Z > reach)
            || j.Distance < 0f || j.Distance > reach)
            throw new SoftPhysicsException("SOFT_JOINT_RANGE", $"joint {j.Id}: anchors and distance must be within {reach} m (twice the world half extent).");
        if (!(j.MaxForce > 0f) || !(j.MotorMaxForce > 0f)) throw new SoftPhysicsException("SOFT_JOINT_RANGE", $"joint {j.Id}: MaxForce and MotorMaxForce must be above 0.");
        if (SoftMath.Abs(j.MotorSpeed) > settings.MaxAngularSpeed) throw new SoftPhysicsException("SOFT_JOINT_RANGE", $"joint {j.Id}: |MotorSpeed| is above the angular speed limit {settings.MaxAngularSpeed} rad/s.");
        if (j.Kind is SoftJointKind.Hinge or SoftJointKind.ConeTwist && (j.AxisA.LengthSquared() < 1e-12f || j.AxisB.LengthSquared() < 1e-12f))
            throw new SoftPhysicsException("SOFT_JOINT_RANGE", $"joint {j.Id}: an axis has no direction.");
        if (j.Kind == SoftJointKind.ConeTwist && !(j.SwingLimit >= 0f && j.SwingLimit <= SoftMath.TwoPi && j.TwistLimit >= 0f && j.TwistLimit <= SoftMath.TwoPi))
            throw new SoftPhysicsException("SOFT_JOINT_RANGE", $"joint {j.Id}: SwingLimit and TwistLimit must be 0..2π rad (π and above: free).");
        if (j.Kind is SoftJointKind.Lock or SoftJointKind.ConeTwist && j.Relative.LengthSquared() < 1e-12f)
            throw new SoftPhysicsException("SOFT_JOINT_RANGE", $"joint {j.Id}: the relative rotation has no direction.");
    }

    // Inserts in id order with the given impulses (Load passes the saved ones). The arrays grow by doubling; ids added in
    // ascending order append without moving others.
    private void InsertJoint(SoftJoint joint, ReadOnlySpan<float> impulses)
    {
        int n = jointCount, at = n;
        while (at > 0 && joints[at - 1].J.Id > joint.Id) at--;
        if (joints.Length < n + 1) Array.Resize(ref joints, Math2.Max(16, 2 * (n + 1)));
        if (jointImpulse.Length < (n + 1) * JointSlots) Array.Resize(ref jointImpulse, Math2.Max(16, 2 * (n + 1)) * JointSlots);
        Array.Copy(joints, at, joints, at + 1, n - at);
        Array.Copy(jointImpulse, at * JointSlots, jointImpulse, (at + 1) * JointSlots, (n - at) * JointSlots);
        joints[at] = new SoftJointInstance(joint);
        Span<float> slot = jointImpulse.AsSpan(at * JointSlots, JointSlots);
        if (impulses.Length == JointSlots) impulses.CopyTo(slot); else slot.Clear();
        jointCount = n + 1;
        noCollideDirty = true;
    }

    private void RemoveJointAt(int i)
    {
        int n = jointCount;
        Array.Copy(joints, i + 1, joints, i, n - 1 - i);
        Array.Copy(jointImpulse, (i + 1) * JointSlots, jointImpulse, i * JointSlots, (n - 1 - i) * JointSlots);
        joints[n - 1] = null!;
        Array.Clear(jointImpulse, (n - 1) * JointSlots, JointSlots);
        jointCount = n - 1;
        noCollideDirty = true;
    }

    // At the start of a tick after a change: the sorted keys of the pairs that do not collide (a new array: forks share it).
    private void RebuildNoCollide()
    {
        noCollideDirty = false;
        int count = 0;
        for (int i = 0; i < jointCount; i++) if (joints[i].J.Enabled && !joints[i].J.CollideConnected) count++;
        var keys = new ulong[count];
        count = 0;
        for (int i = 0; i < jointCount; i++)
        {
            var j = joints[i].J;
            if (!j.Enabled || j.CollideConnected) continue;
            uint lo = j.BodyA < j.BodyB ? j.BodyA : j.BodyB, hi = j.BodyA < j.BodyB ? j.BodyB : j.BodyA;
            keys[count++] = ((ulong)lo << 32) | hi;
        }
        Array.Sort(keys);
        noCollide = keys;
    }

    private void WakeJointBodies(SoftJoint j)
    {
        int a = Find(j.BodyA), c = Find(j.BodyB);
        if (a >= 0) WakeIndex(a);
        if (c >= 0) WakeIndex(c);
    }

    // RemoveBodies (before the compaction): the joints of the removed bodies go; a sleeping partner's island wakes.
    private void RemoveJointsOf(uint[] removed, int count)
    {
        for (int i = jointCount - 1; i >= 0; i--)
        {
            var j = joints[i].J;
            bool goneA = Array.BinarySearch(removed, 0, count, j.BodyA) >= 0, goneB = Array.BinarySearch(removed, 0, count, j.BodyB) >= 0;
            if (!goneA && !goneB) continue;
            int other = goneA && goneB ? -1 : Find(goneA ? j.BodyB : j.BodyA);
            if (other >= 0 && bodies.Asleep[other] != 0) MarkWake(bodies.Island[other]);
            RemoveJointAt(i);
        }
    }

    // ------------------------------------------------------------------ tick

    // Before the tick (one thread, on the working copy): a joint between a moving body and a sleeping one wakes the sleeping
    // island (islands that slept with their joints wake together; this covers a partner that never slept with it).
    private void WakeJointed(SoftBodyColumns b)
    {
        if (noCollideDirty) RebuildNoCollide();
        jointTick = jointCount > 0;
        if (!jointTick) return;
        var f = b.F;
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int k = 0; k < jointCount; k++)
            {
                var ji = joints[k];
                if (!ji.J.Enabled) continue;
                int a = Find(ji.J.BodyA), c = Find(ji.J.BodyB);
                int sa = Motion(a), sc = Motion(c);
                int sleeper = sa == 1 && sc == 2 ? c : sc == 1 && sa == 2 ? a : -1;
                if (sleeper < 0) continue;
                uint island = b.Island[sleeper];
                for (int i = 0; i < b.Count; i++)
                {
                    if (b.Asleep[i] == 0 || b.Island[i] != island) continue;
                    b.Asleep[i] = 0; b.Quiet[i] = 0; b.Island[i] = 0;
                }
                statWokenIslands++;
                changed = true;
            }
        }

        // 0: static or a kinematic body at rest; 1: awake dynamic or moving kinematic; 2: asleep.
        int Motion(int i)
        {
            if (b.Asleep[i] != 0) return 2;
            if (b.Static[i] == 0) return 1;
            if (b.Static[i] == 1) return 0;
            return f[SoftBodyColumns.Vx][i] != 0f || f[SoftBodyColumns.Vy][i] != 0f || f[SoftBodyColumns.Vz][i] != 0f
                || f[SoftBodyColumns.Wx][i] != 0f || f[SoftBodyColumns.Wy][i] != 0f || f[SoftBodyColumns.Wz][i] != 0f ? 1 : 0;
        }
    }

    private void SetJointSoftness()
    {
        float h = 1f / (settings.TickRate * settings.Substeps);
        float omega = SoftMath.TwoPi * (0.25f / h);
        float a1 = 2f * JointDampingRatio + h * omega;
        float a2 = h * omega * a1;
        float a3 = 1f / (1f + a2);
        jointBias = omega / a1;
        jointMass = a2 * a3;
        jointImpulseScale = a3;
    }

    // After the manifolds are prepared (one worker): dense indices, the offsets at the start of the tick, the limits.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PrepareJoints(SoftBodyColumns b)
    {
        int count = jointCount;
        if (jointPrep.Length < count) jointPrep = new JointPrep[count * 2];
        if (jointWork.Length < jointImpulse.Length) jointWork = new float[jointImpulse.Length];
        Array.Copy(jointImpulse, jointWork, count * JointSlots);
        SetJointSoftness();
        float h = 1f / (settings.TickRate * settings.Substeps);
        var f = b.F;
        byte[] frozen = scratch.Frozen;
        for (int i = 0; i < count; i++)
        {
            var j = joints[i].J;
            ref JointPrep p = ref jointPrep[i];
            p.A = Find(j.BodyA); p.B = Find(j.BodyB);
            p.Active = j.Enabled && (frozen[p.A] == 0 || frozen[p.B] == 0) ? 1 : 0;
            p.Dcx = f[SoftBodyColumns.Px][p.B] - f[SoftBodyColumns.Px][p.A];
            p.Dcy = f[SoftBodyColumns.Py][p.B] - f[SoftBodyColumns.Py][p.A];
            p.Dcz = f[SoftBodyColumns.Pz][p.B] - f[SoftBodyColumns.Pz][p.A];
            p.MaxImpulse = j.MaxForce * h;
            p.MotorMaxImpulse = j.MotorMaxForce * h;
        }
    }

    // One pass over the joints in id order (one worker).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveJoints(SolvePass pass, float h)
    {
        for (int i = 0; i < jointCount; i++)
        {
            if (jointPrep[i].Active == 0) continue;
            if (pass == SolvePass.WarmStart) WarmStartJoint(i);
            else SolveJoint(i, h, pass == SolvePass.Bias);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void WarmStartJoint(int i)
    {
        var ji = joints[i];
        ref JointPrep p = ref jointPrep[i];
        ref SoftSolverBody A = ref solverBodies[p.A], B = ref solverBodies[p.B];
        ref readonly SoftSolverPose PA = ref solverPoses[p.A], PB = ref solverPoses[p.B];
        float[] acc = jointWork;
        int o = i * JointSlots;
        if (ji.J.Kind == SoftJointKind.Distance)
        {
            Direction(p, PA, PB, out float nx, out float ny, out float nz, out _);
            float l = acc[o];
            ApplyPair(ref A, ref B, 0f, 0f, 0f, 0f, 0f, 0f, nx * l, ny * l, nz * l);
            return;
        }
        SoftVector3 ra = Rotate(PA, ji.J.AnchorA), rb = Rotate(PB, ji.J.AnchorB);
        ApplyPair(ref A, ref B, ra.X, ra.Y, ra.Z, rb.X, rb.Y, rb.Z, acc[o], acc[o + 1], acc[o + 2]);
        if (ji.J.Kind == SoftJointKind.Lock) AddAngular(ref A, ref B, acc[o + 3], acc[o + 4], acc[o + 5]);
        else if (ji.J.Kind == SoftJointKind.ConeTwist) WarmStartCone(ji, o, ref A, ref B, PA, PB);
        else if (ji.J.Kind == SoftJointKind.Hinge)
        {
            HingeAxes(ji, PA, PB, out _, out SoftVector3 u1, out SoftVector3 u2, out _, out _);
            SoftVector3 l = u1 * acc[o + 3] + u2 * acc[o + 4];
            AddAngular(ref A, ref B, l.X, l.Y, l.Z);
            if (ji.J.MotorEnabled)
            {
                SoftVector3 a = Rotate(PA, ji.AxisA) * acc[o + 6];
                AddAngular(ref A, ref B, a.X, a.Y, a.Z);
            }
        }
    }

    // The rows of one joint: the motor, the angular rows, then the point (or distance) rows. useBias: soft rows that also
    // close the position error; otherwise (relax) rigid velocity rows.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveJoint(int i, float h, bool useBias)
    {
        var ji = joints[i];
        var j = ji.J;
        ref JointPrep p = ref jointPrep[i];
        ref SoftSolverBody A = ref solverBodies[p.A], B = ref solverBodies[p.B];
        ref readonly SoftSolverPose PA = ref solverPoses[p.A], PB = ref solverPoses[p.B];
        float[] acc = jointWork;
        int o = i * JointSlots;
        float bias = useBias ? jointBias : 0f, ms = useBias ? jointMass : 1f, isc = useBias ? jointImpulseScale : 0f;
        float lim = p.MaxImpulse;

        if (j.Kind == SoftJointKind.Distance)
        {
            Direction(p, PA, PB, out float nx, out float ny, out float nz, out float len);
            float k = A.InvMass + B.InvMass;
            if (!(k > 0f)) return;
            float cdot = (B.Vx - A.Vx) * nx + (B.Vy - A.Vy) * ny + (B.Vz - A.Vz) * nz;
            float c = len - j.Distance;
            float l = -ms * (cdot + bias * c) / k - isc * acc[o];
            float total = SoftMath.Clamp(acc[o] + l, -lim, lim);
            l = total - acc[o];
            acc[o] = total;
            ApplyPair(ref A, ref B, 0f, 0f, 0f, 0f, 0f, 0f, nx * l, ny * l, nz * l);
            return;
        }

        if (j.Kind == SoftJointKind.Hinge)
        {
            HingeAxes(ji, PA, PB, out SoftVector3 axis, out SoftVector3 u1, out SoftVector3 u2, out float c1, out float c2);
            if (j.MotorEnabled)
            {
                // Drives (ωA − ωB)·axis to the motor speed (rigid in every pass; no position error).
                float km = AngularK(A, B, axis, axis);
                if (km > 0f)
                {
                    float cm = (B.Wx - A.Wx) * axis.X + (B.Wy - A.Wy) * axis.Y + (B.Wz - A.Wz) * axis.Z;
                    float lm = -(cm + j.MotorSpeed) / km;
                    float tm = SoftMath.Clamp(acc[o + 6] + lm, -p.MotorMaxImpulse, p.MotorMaxImpulse);
                    lm = tm - acc[o + 6];
                    acc[o + 6] = tm;
                    AddAngular(ref A, ref B, axis.X * lm, axis.Y * lm, axis.Z * lm);
                }
            }
            float k11 = AngularK(A, B, u1, u1), k12 = AngularK(A, B, u1, u2), k22 = AngularK(A, B, u2, u2);
            float det = k11 * k22 - k12 * k12;
            if (det > 1e-20f * (k11 * k22) && det > 0f)
            {
                float dwx = B.Wx - A.Wx, dwy = B.Wy - A.Wy, dwz = B.Wz - A.Wz;
                float r1 = dwx * u1.X + dwy * u1.Y + dwz * u1.Z + bias * c1;
                float r2 = dwx * u2.X + dwy * u2.Y + dwz * u2.Z + bias * c2;
                float inv = 1f / det;
                float l1 = -ms * (k22 * r1 - k12 * r2) * inv - isc * acc[o + 3];
                float l2 = -ms * (k11 * r2 - k12 * r1) * inv - isc * acc[o + 4];
                float t1 = SoftMath.Clamp(acc[o + 3] + l1, -lim, lim), t2 = SoftMath.Clamp(acc[o + 4] + l2, -lim, lim);
                l1 = t1 - acc[o + 3]; l2 = t2 - acc[o + 4];
                acc[o + 3] = t1; acc[o + 4] = t2;
                SoftVector3 l = u1 * l1 + u2 * l2;
                AddAngular(ref A, ref B, l.X, l.Y, l.Z);
            }
        }
        else if (j.Kind == SoftJointKind.ConeTwist) SolveCone(ji, o, h, useBias, lim, ref A, ref B, PA, PB);
        else if (j.Kind == SoftJointKind.Lock)
        {
            // The rotation error: E = RB (RA Rel)ᵀ ≈ I + [e]×, e the small rotation from the kept rotation to B's.
            SoftMatrix3 t = Mul(PA, ji.Rel);
            float e00 = PB.R00 * t.M00 + PB.R01 * t.M01 + PB.R02 * t.M02;
            float e01 = PB.R00 * t.M10 + PB.R01 * t.M11 + PB.R02 * t.M12;
            float e02 = PB.R00 * t.M20 + PB.R01 * t.M21 + PB.R02 * t.M22;
            float e10 = PB.R10 * t.M00 + PB.R11 * t.M01 + PB.R12 * t.M02;
            float e12 = PB.R10 * t.M20 + PB.R11 * t.M21 + PB.R12 * t.M22;
            float e20 = PB.R20 * t.M00 + PB.R21 * t.M01 + PB.R22 * t.M02;
            float e21 = PB.R20 * t.M10 + PB.R21 * t.M11 + PB.R22 * t.M12;
            _ = e00;
            float ex = 0.5f * (e21 - e12), ey = 0.5f * (e02 - e20), ez = 0.5f * (e10 - e01);
            // K = IA + IB (symmetric).
            float k00 = A.I00 + B.I00, k01 = A.I01 + B.I01, k02 = A.I02 + B.I02, k11 = A.I11 + B.I11, k12 = A.I12 + B.I12, k22 = A.I22 + B.I22;
            float rx = (B.Wx - A.Wx) + bias * ex, ry = (B.Wy - A.Wy) + bias * ey, rz = (B.Wz - A.Wz) + bias * ez;
            if (Solve3(k00, k01, k02, k11, k12, k22, rx, ry, rz, out float sx, out float sy, out float sz))
            {
                float lx = -ms * sx - isc * acc[o + 3], ly = -ms * sy - isc * acc[o + 4], lz = -ms * sz - isc * acc[o + 5];
                float tx = SoftMath.Clamp(acc[o + 3] + lx, -lim, lim), ty = SoftMath.Clamp(acc[o + 4] + ly, -lim, lim), tz = SoftMath.Clamp(acc[o + 5] + lz, -lim, lim);
                lx = tx - acc[o + 3]; ly = ty - acc[o + 4]; lz = tz - acc[o + 5];
                acc[o + 3] = tx; acc[o + 4] = ty; acc[o + 5] = tz;
                AddAngular(ref A, ref B, lx, ly, lz);
            }
        }

        // The point rows (Point, Hinge, Lock, ConeTwist): the anchors' velocity difference and position difference to zero.
        {
            SoftVector3 ra = Rotate(PA, j.AnchorA), rb = Rotate(PB, j.AnchorB);
            float dvx = (B.Vx + (B.Wy * rb.Z - B.Wz * rb.Y)) - (A.Vx + (A.Wy * ra.Z - A.Wz * ra.Y));
            float dvy = (B.Vy + (B.Wz * rb.X - B.Wx * rb.Z)) - (A.Vy + (A.Wz * ra.X - A.Wx * ra.Z));
            float dvz = (B.Vz + (B.Wx * rb.Y - B.Wy * rb.X)) - (A.Vz + (A.Wx * ra.Y - A.Wy * ra.X));
            float cx = p.Dcx + (PB.Dx - PA.Dx) + (rb.X - ra.X);
            float cy = p.Dcy + (PB.Dy - PA.Dy) + (rb.Y - ra.Y);
            float cz = p.Dcz + (PB.Dz - PA.Dz) + (rb.Z - ra.Z);
            PointK(A, ra, out float k00, out float k01, out float k02, out float k11, out float k12, out float k22);
            PointK(B, rb, out float m00, out float m01, out float m02, out float m11, out float m12, out float m22);
            float im = A.InvMass + B.InvMass;
            if (Solve3(im + k00 + m00, k01 + m01, k02 + m02, im + k11 + m11, k12 + m12, im + k22 + m22,
                dvx + bias * cx, dvy + bias * cy, dvz + bias * cz, out float sx, out float sy, out float sz))
            {
                float lx = -ms * sx - isc * acc[o], ly = -ms * sy - isc * acc[o + 1], lz = -ms * sz - isc * acc[o + 2];
                float tx = SoftMath.Clamp(acc[o] + lx, -lim, lim), ty = SoftMath.Clamp(acc[o + 1] + ly, -lim, lim), tz = SoftMath.Clamp(acc[o + 2] + lz, -lim, lim);
                lx = tx - acc[o]; ly = ty - acc[o + 1]; lz = tz - acc[o + 2];
                acc[o] = tx; acc[o + 1] = ty; acc[o + 2] = tz;
                ApplyPair(ref A, ref B, ra.X, ra.Y, ra.Z, rb.X, rb.Y, rb.Z, lx, ly, lz);
            }
        }
    }

    // Distance joint: the unit direction from A to B now and the length (the start-of-tick direction, or +y, at zero length).
    private static void Direction(in JointPrep p, in SoftSolverPose PA, in SoftSolverPose PB, out float nx, out float ny, out float nz, out float len)
    {
        float dx = p.Dcx + (PB.Dx - PA.Dx), dy = p.Dcy + (PB.Dy - PA.Dy), dz = p.Dcz + (PB.Dz - PA.Dz);
        len = SoftMath.Sqrt(dx * dx + dy * dy + dz * dz);
        if (len > 1e-6f) { float inv = 1f / len; nx = dx * inv; ny = dy * inv; nz = dz * inv; return; }
        float l0 = SoftMath.Sqrt(p.Dcx * p.Dcx + p.Dcy * p.Dcy + p.Dcz * p.Dcz);
        if (l0 > 1e-6f) { float inv = 1f / l0; nx = p.Dcx * inv; ny = p.Dcy * inv; nz = p.Dcz * inv; return; }
        nx = 0f; ny = 1f; nz = 0f;
    }

    // Hinge: the world axis of A, the two angular rows u = b × p, b × q and their errors b·p, b·q (b: B's world axis).
    private static void HingeAxes(SoftJointInstance ji, in SoftSolverPose PA, in SoftSolverPose PB, out SoftVector3 axis,
        out SoftVector3 u1, out SoftVector3 u2, out float c1, out float c2)
    {
        axis = Rotate(PA, ji.AxisA);
        SoftVector3 b = Rotate(PB, ji.AxisB), p = Rotate(PA, ji.P), q = Rotate(PA, ji.Q);
        u1 = SoftVector3.Cross(b, p);
        u2 = SoftVector3.Cross(b, q);
        c1 = SoftVector3.Dot(b, p);
        c2 = SoftVector3.Dot(b, q);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static SoftVector3 Rotate(in SoftSolverPose r, SoftVector3 v) => new(
        r.R00 * v.X + r.R01 * v.Y + r.R02 * v.Z,
        r.R10 * v.X + r.R11 * v.Y + r.R12 * v.Z,
        r.R20 * v.X + r.R21 * v.Y + r.R22 * v.Z);

    private static SoftMatrix3 Mul(in SoftSolverPose r, in SoftMatrix3 m) => new(
        r.R00 * m.M00 + r.R01 * m.M10 + r.R02 * m.M20, r.R00 * m.M01 + r.R01 * m.M11 + r.R02 * m.M21, r.R00 * m.M02 + r.R01 * m.M12 + r.R02 * m.M22,
        r.R10 * m.M00 + r.R11 * m.M10 + r.R12 * m.M20, r.R10 * m.M01 + r.R11 * m.M11 + r.R12 * m.M21, r.R10 * m.M02 + r.R11 * m.M12 + r.R12 * m.M22,
        r.R20 * m.M00 + r.R21 * m.M10 + r.R22 * m.M20, r.R20 * m.M01 + r.R21 * m.M11 + r.R22 * m.M21, r.R20 * m.M02 + r.R21 * m.M12 + r.R22 * m.M22);

    // uᵀ (IA + IB) v.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float AngularK(in SoftSolverBody a, in SoftSolverBody b, SoftVector3 u, SoftVector3 v)
    {
        float i00 = a.I00 + b.I00, i01 = a.I01 + b.I01, i02 = a.I02 + b.I02, i11 = a.I11 + b.I11, i12 = a.I12 + b.I12, i22 = a.I22 + b.I22;
        return u.X * (i00 * v.X + i01 * v.Y + i02 * v.Z) + u.Y * (i01 * v.X + i11 * v.Y + i12 * v.Z) + u.Z * (i02 * v.X + i12 * v.Y + i22 * v.Z);
    }

    // The angular part of the point rows' mass matrix for one body: [r]×ᵀ I [r]× (symmetric).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void PointK(in SoftSolverBody s, SoftVector3 r, out float k00, out float k01, out float k02, out float k11, out float k12, out float k22)
    {
        // Column k of [r]×: r × e_k; the entry (i, k) is (r × e_i)ᵀ I (r × e_k).
        float ax = 0f, ay = r.Z, az = -r.Y;    // r × e_x
        float bx = -r.Z, by = 0f, bz = r.X;    // r × e_y
        float cx = r.Y, cy = -r.X, cz = 0f;    // r × e_z
        float iax = s.I00 * ax + s.I01 * ay + s.I02 * az, iay = s.I01 * ax + s.I11 * ay + s.I12 * az, iaz = s.I02 * ax + s.I12 * ay + s.I22 * az;
        float ibx = s.I00 * bx + s.I01 * by + s.I02 * bz, iby = s.I01 * bx + s.I11 * by + s.I12 * bz, ibz = s.I02 * bx + s.I12 * by + s.I22 * bz;
        float icx = s.I00 * cx + s.I01 * cy + s.I02 * cz, icy = s.I01 * cx + s.I11 * cy + s.I12 * cz, icz = s.I02 * cx + s.I12 * cy + s.I22 * cz;
        k00 = ax * iax + ay * iay + az * iaz;
        k01 = ax * ibx + ay * iby + az * ibz;
        k02 = ax * icx + ay * icy + az * icz;
        k11 = bx * ibx + by * iby + bz * ibz;
        k12 = bx * icx + by * icy + bz * icz;
        k22 = cx * icx + cy * icy + cz * icz;
    }

    // Solves the symmetric 3×3 system K s = r (Cramer); false when K is singular.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Solve3(float k00, float k01, float k02, float k11, float k12, float k22, float rx, float ry, float rz,
        out float sx, out float sy, out float sz)
    {
        float c00 = k11 * k22 - k12 * k12, c01 = k02 * k12 - k01 * k22, c02 = k01 * k12 - k02 * k11;
        float det = k00 * c00 + k01 * c01 + k02 * c02;
        if (!(det > 0f) || !SoftMath.IsFinite(det)) { sx = sy = sz = 0f; return false; }
        float c11 = k00 * k22 - k02 * k02, c12 = k01 * k02 - k00 * k12, c22 = k00 * k11 - k01 * k01;
        float inv = 1f / det;
        sx = (c00 * rx + c01 * ry + c02 * rz) * inv;
        sy = (c01 * rx + c11 * ry + c12 * rz) * inv;
        sz = (c02 * rx + c12 * ry + c22 * rz) * inv;
        return true;
    }

    // The islands (UpdateSleep): an active joint between two moving bodies joins them like a contact with points.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void JointSleepEdges()
    {
        byte[] frozen = scratch.Frozen;
        for (int i = 0; i < jointCount; i++)
        {
            ref JointPrep p = ref jointPrep[i];
            if (p.Active == 0 || frozen[p.A] != 0 || frozen[p.B] != 0) continue;
            byte ra = sleepReady[p.A], rc = sleepReady[p.B];
            if ((ra & rc) != 0)
            {
                int x = IslandRoot(p.A), y = IslandRoot(p.B);
                if (x == y) continue;
                if (x < y) islandParent[y] = x; else islandParent[x] = y;
            }
            else
            {
                if (ra != 0) sleepTaint[p.A] = 1;
                if (rc != 0) sleepTaint[p.B] = 1;
            }
        }
    }

    private int IslandRoot(int x)
    {
        while (islandParent[x] != x)
        {
            islandParent[x] = islandParent[islandParent[x]];
            x = islandParent[x];
        }
        return x;
    }

    // NarrowPair: true when the pair key belongs to two bodies of a joint with CollideConnected false.
    private bool NoCollide(SoftBodyColumns b, int ia, int ib, ulong key)
    {
        if (partRanges.Length != 0)
        {
            uint x = b.Id[ia], y = b.Id[ib];   // the key may name shapes of a compound body
            key = x < y ? ((ulong)x << 32) | y : ((ulong)y << 32) | x;
        }
        return Array.BinarySearch(noCollide, key) >= 0;
    }
}
