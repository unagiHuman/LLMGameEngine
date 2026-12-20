using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

// J24d: joints (point, hinge with motor, distance, lock).
internal static partial class SelfTests
{
    private static readonly SoftMaterial JointMat = new(0.5f, 0f);
    private static readonly SoftQuaternion NoTurn = SoftQuaternion.Identity;

    private static SoftWorld JointWorld() => new(new SoftWorldSettings { Gravity = new(0f, -9.82f, 0f) });

    private static SoftQuaternion Conj(SoftQuaternion q) => new(-q.X, -q.Y, -q.Z, q.W);

    private static float Dist(SoftVector3 a, SoftVector3 b) => (a - b).Length();

    // World point of a body-space anchor.
    private static SoftVector3 At(SoftWorld w, uint id, SoftVector3 local)
    {
        var p = w.GetPose(id);
        return p.Position + p.Rotation.Rotate(local);
    }

    private static void Joints()
    {
        JointInputs();
        JointPendulum();
        JointChain();
        JointHinge();
        JointDistanceAndLock();
        JointForceLimit();
        JointSaveForkWorkers();
        JointLimits();
    }

    private static void JointInputs()
    {
        var w = JointWorld();
        w.AddBody(SoftBodyDefinition.StaticBox(1, new(0.1f, 0.1f, 0.1f), JointMat), new SoftBodyState(new(0f, 5f, 0f), NoTurn));
        w.AddBody(SoftBodyDefinition.Sphere(2, 0.1f, 1f, JointMat), new SoftBodyState(new(0f, 3f, 0f), NoTurn));
        Expect("joint-id-zero", "SOFT_JOINT_ID", () => w.AddJoint(new SoftJoint(0, SoftJointKind.Point, 1, 2)));
        Expect("joint-same-body", "SOFT_JOINT_BODY", () => w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 2, 2)));
        Expect("joint-unknown-body", "SOFT_JOINT_BODY", () => w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 1, 9)));
        Expect("joint-kind", "SOFT_JOINT_KIND", () => w.AddJoint(new SoftJoint(1, (SoftJointKind)9, 1, 2)));
        Expect("joint-not-finite", "SOFT_INPUT_NOT_FINITE", () => w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 1, 2) { AnchorA = new(float.NaN, 0f, 0f) }));
        Expect("joint-axis", "SOFT_JOINT_RANGE", () => w.AddJoint(new SoftJoint(1, SoftJointKind.Hinge, 1, 2) { AxisA = default }));
        Expect("joint-max-force", "SOFT_JOINT_RANGE", () => w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 1, 2) { MaxForce = 0f }));
        Expect("joint-distance-range", "SOFT_JOINT_RANGE", () => w.AddJoint(new SoftJoint(1, SoftJointKind.Distance, 1, 2) { Distance = -1f }));
        w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 1, 2) { AnchorB = new(0f, 2f, 0f) });
        Expect("joint-duplicate", "SOFT_JOINT_DUPLICATE", () => w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 1, 2)));
        Expect("joint-change-kind", "SOFT_JOINT_CHANGE", () => w.SetJoint(new SoftJoint(1, SoftJointKind.Distance, 1, 2)));
        Expect("joint-unknown", "SOFT_JOINT_UNKNOWN", () => w.RemoveJoint(5));
        w.RemoveBody(2);
        Check("joint-removed-with-body", w.Joints.Count == 0 && w.Describe().Contains("\"joints\":0", StringComparison.Ordinal));
    }

    // A ball on a 2 m rod (point joint at the pivot, the ball turns with the rod): the period of a physical pendulum.
    private static void JointPendulum()
    {
        var w = JointWorld();
        float len = 2f, theta = 0.1f, r = 0.1f;
        var pivot = new SoftVector3(0f, 5f, 0f);
        w.AddBody(SoftBodyDefinition.StaticBox(1, new(0.05f, 0.05f, 0.05f), JointMat), new SoftBodyState(pivot, NoTurn));
        var start = pivot + new SoftVector3(len * MathF.Sin(theta), -len * MathF.Cos(theta), 0f);
        w.AddBody(SoftBodyDefinition.Sphere(2, r, 1f, JointMat), new SoftBodyState(start, NoTurn));
        w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 1, 2) { AnchorB = pivot - start, CollideConnected = false });
        // I about the pivot = 2/5 m r² + m L²; T = 2π sqrt(I / (m g L)) (1 + θ²/16).
        double inertia = 0.4 * r * r + len * len;
        double expected = 2 * Math.PI * Math.Sqrt(inertia / (9.82 * len)) * (1 + theta * theta / 16);
        var crossings = new List<double>();
        float prevX = start.X, stretch = 0f, firstAmp = 0f, lastAmp = 0f;
        for (int t = 1; t <= 64 * 12; t++)
        {
            w.Step();
            var p = w.GetPose(2).Position;
            stretch = Math.Max(stretch, Math.Abs(Dist(At(w, 2, pivot - start), pivot)));
            if (prevX > 0f && p.X <= 0f) crossings.Add(t - 1 + prevX / (prevX - p.X));
            if (t <= 64 * 2) firstAmp = Math.Max(firstAmp, Math.Abs(p.X));
            if (t > 64 * 10) lastAmp = Math.Max(lastAmp, Math.Abs(p.X));
            prevX = p.X;
        }
        double period = crossings.Count >= 2 ? (crossings[^1] - crossings[0]) / (crossings.Count - 1) / 64.0 : 0;
        Check("joint-pendulum-period", Math.Abs(period - expected) / expected < 0.01 && stretch < 0.005f && lastAmp > 0.9f * firstAmp,
            $"period {period:F4} s (expected {expected:F4} s, {crossings.Count} crossings), anchor gap at most {stretch:F5} m, swing {firstAmp:F4} → {lastAmp:F4} m");
    }

    // A chain of 20 balls: hanging straight it sleeps; dropped from horizontal its links stay together.
    private static void JointChain()
    {
        foreach (bool hanging in new[] { true, false })
        {
            var w = JointWorld();
            var top = new SoftVector3(0f, 10f, 0f);
            float d = 0.25f;
            var dir = hanging ? new SoftVector3(0f, -1f, 0f) : new SoftVector3(1f, 0f, 0f);
            w.AddBody(SoftBodyDefinition.StaticBox(1, new(0.05f, 0.05f, 0.05f), JointMat), new SoftBodyState(top, NoTurn));
            for (uint k = 0; k < 20; k++)
            {
                w.AddBody(SoftBodyDefinition.Sphere(10 + k, 0.1f, 0.5f, JointMat), new SoftBodyState(top + dir * (d * (k + 1)), NoTurn));
                w.AddJoint(new SoftJoint(100 + k, SoftJointKind.Point, k == 0 ? 1u : 9 + k, 10 + k) { AnchorA = dir * (0.5f * d), AnchorB = dir * (-0.5f * d) });
            }
            float gap = 0f; int asleepAt = -1;
            for (int t = 1; t <= 64 * 5; t++)
            {
                w.Step();
                for (uint k = 0; k < 20; k++)
                {
                    var a = At(w, k == 0 ? 1u : 9 + k, dir * (0.5f * d));
                    gap = Math.Max(gap, Dist(a, At(w, 10 + k, dir * (-0.5f * d))));
                }
                if (asleepAt < 0 && w.AwakeBodyCount == 0) asleepAt = t;
            }
            float bottom = w.GetPose(29).Position.Y;
            if (hanging)
                Check("joint-chain-hangs-sleeps", asleepAt > 0 && gap < 0.005f && w.GetSleepState(10).Island == w.GetSleepState(29).Island,
                    $"asleep at tick {asleepAt}, largest link gap {gap:F5} m, lowest ball y {bottom:F4} (rest 5.0)");
            else
                Check("joint-chain-falls", gap < 0.03f && float.IsFinite(bottom) && bottom < 9.5f,
                    $"largest link gap {gap:F5} m over 5 s, lowest ball y {bottom:F4}");
        }
    }

    // A wheel on a hinge with a motor, and a door on a vertical hinge (gravity must not tilt its axis).
    private static void JointHinge()
    {
        var w = JointWorld();
        w.AddBody(SoftBodyDefinition.StaticBox(1, new(0.05f, 0.05f, 0.05f), JointMat), new SoftBodyState(new(0f, 2f, 0f), NoTurn));
        w.AddBody(SoftBodyDefinition.Cylinder(2, 0.5f, 0.5f, 0.2f, 24, 2f, JointMat), new SoftBodyState(new(0f, 2f, 0f), NoTurn));
        var up = new SoftVector3(0f, 1f, 0f);
        w.AddJoint(new SoftJoint(1, SoftJointKind.Hinge, 1, 2) { AxisA = up, AxisB = up, CollideConnected = false, MotorEnabled = true, MotorSpeed = 3f, MotorMaxForce = 100f });
        for (int t = 0; t < 64; t++) w.Step();
        var av = w.GetVelocity(2).Angular;
        float drift = Dist(w.GetPose(2).Position, new(0f, 2f, 0f));
        Check("joint-hinge-motor", Math.Abs(av.Y + 3f) < 0.03f && Math.Abs(av.X) < 0.01f && Math.Abs(av.Z) < 0.01f && drift < 0.005f,
            $"angular velocity ({av.X:F4}, {av.Y:F4}, {av.Z:F4}) rad/s (target y -3: (ωA − ωB)·axis = 3), centre moved {drift:F5} m");

        var door = JointWorld();
        door.AddBody(SoftBodyDefinition.StaticBox(1, new(0.05f, 1f, 0.05f), JointMat), new SoftBodyState(new(0f, 1f, 0f), NoTurn));
        door.AddBody(SoftBodyDefinition.Box(2, new(0.5f, 1f, 0.05f), 10f, JointMat), new SoftBodyState(new(0.6f, 1f, 0f), NoTurn, new(0f, 0f, -1f), new(0f, 2f, 0f)));   // a turn about the hinge line x = 0.1
        door.AddJoint(new SoftJoint(1, SoftJointKind.Hinge, 1, 2) { AnchorA = new(0.1f, 0f, 0f), AnchorB = new(-0.5f, 0f, 0f), AxisA = up, AxisB = up, CollideConnected = false });
        float tilt = 0f, gap = 0f;
        for (int t = 0; t < 128; t++)
        {
            door.Step();
            var axis = door.GetPose(2).Rotation.Rotate(up);
            tilt = Math.Max(tilt, MathF.Acos(Math.Min(1f, axis.Y)));
            gap = Math.Max(gap, Dist(At(door, 2, new(-0.5f, 0f, 0f)), new(0.1f, 1f, 0f)));
        }
        float spin = door.GetVelocity(2).Angular.Y;
        Check("joint-hinge-door", tilt < 0.005f && gap < 0.005f && Math.Abs(spin - 2f) < 0.1f,
            $"largest axis tilt {tilt:F5} rad, hinge gap {gap:F5} m, spin after 2 s {spin:F4} rad/s (2 at the start)");
    }

    private static void JointDistanceAndLock()
    {
        var w = JointWorld();
        w.AddBody(SoftBodyDefinition.StaticBox(1, new(0.05f, 0.05f, 0.05f), JointMat), new SoftBodyState(new(0f, 5f, 0f), NoTurn));
        w.AddBody(SoftBodyDefinition.Sphere(2, 0.2f, 1f, JointMat), new SoftBodyState(new(2f, 5f, 0f), NoTurn));
        w.AddJoint(new SoftJoint(1, SoftJointKind.Distance, 1, 2) { Distance = 2f });
        float err = 0f;
        for (int t = 0; t < 192; t++) { w.Step(); err = Math.Max(err, Math.Abs(Dist(w.GetPose(2).Position, new(0f, 5f, 0f)) - 2f)); }
        Check("joint-distance", err < 0.01f, $"largest distance error {err:F5} m over 3 s of swinging");

        // Two boxes locked together fall on a floor: the pair keeps its relative pose and sleeps as one island.
        var l = JointWorld();
        l.AddPlane(new SoftPlane(1, SoftVector3.UnitY, 0f, JointMat));
        var qa = NoTurn;
        var qb = SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 0.3f);
        SoftVector3 pa = new(0f, 3f, 0f), pb = new(0.6f, 3.4f, 0f), mid = (pa + pb) * 0.5f;
        l.AddBody(SoftBodyDefinition.Box(2, new(0.25f, 0.25f, 0.25f), 1f, JointMat), new SoftBodyState(pa, qa));
        l.AddBody(SoftBodyDefinition.Box(3, new(0.25f, 0.25f, 0.25f), 1f, JointMat), new SoftBodyState(pb, qb));
        l.AddJoint(new SoftJoint(1, SoftJointKind.Lock, 2, 3)
        {
            AnchorA = Conj(qa).Rotate(mid - pa), AnchorB = Conj(qb).Rotate(mid - pb), Relative = Conj(qa) * qb,
        });
        var rel0 = Conj(qa).Rotate(pb - pa);
        float posErr = 0f, rotErr = 0f, restPos = 0f, restRot = 0f;
        for (int t = 0; t < 64 * 4; t++)
        {
            l.Step();
            var a = l.GetPose(2); var b = l.GetPose(3);
            posErr = Math.Max(posErr, Dist(Conj(a.Rotation).Rotate(b.Position - a.Position), rel0));
            var e = Conj(a.Rotation * Conj(qa) * qb) * b.Rotation;
            float re = 2f * MathF.Asin(Math.Min(1f, MathF.Sqrt(e.X * e.X + e.Y * e.Y + e.Z * e.Z)));
            float pe = Dist(Conj(a.Rotation).Rotate(b.Position - a.Position), rel0);
            rotErr = Math.Max(rotErr, re);
            restPos = pe; restRot = re;
        }
        var s2 = l.GetSleepState(2); var s3 = l.GetSleepState(3);
        Check("joint-lock", posErr < 0.02f && rotErr < 0.02f && restPos < 0.002f && restRot < 0.002f && s2.Asleep && s3.Asleep && s2.Island == s3.Island,
            $"largest relative error {posErr:F5} m {rotErr:F5} rad (falling 3 m and landing on an edge), at rest {restPos:F5} m {restRot:F5} rad, asleep {s2.Asleep}/{s3.Asleep} island {s2.Island}/{s3.Island}");

        // Waking one body of the sleeping pair wakes both; removing one wakes the other.
        l.WakeBody(3);
        Check("joint-wake-island", !l.GetSleepState(2).Asleep && !l.GetSleepState(3).Asleep);
        for (int t = 0; t < 64; t++) l.Step();
        bool slept = l.GetSleepState(2).Asleep;
        l.RemoveBody(3);
        Check("joint-remove-wakes", slept && !l.GetSleepState(2).Asleep && l.Joints.Count == 0);

        // CollideConnected false: two overlapping boxes locked together keep overlapping (no contact pushes them apart).
        var o = JointWorld();
        o.AddPlane(new SoftPlane(1, SoftVector3.UnitY, 0f, JointMat));
        o.AddBody(SoftBodyDefinition.Box(2, new(0.5f, 0.5f, 0.5f), 1f, JointMat), new SoftBodyState(new(0f, 0.5f, 0f), NoTurn));
        o.AddBody(SoftBodyDefinition.Box(3, new(0.5f, 0.5f, 0.5f), 1f, JointMat), new SoftBodyState(new(0.5f, 0.5f, 0f), NoTurn));
        o.AddJoint(new SoftJoint(1, SoftJointKind.Lock, 2, 3) { AnchorA = new(0.25f, 0f, 0f), AnchorB = new(-0.25f, 0f, 0f), CollideConnected = false });
        for (int t = 0; t < 64; t++) o.Step();
        float dx = o.GetPose(3).Position.X - o.GetPose(2).Position.X;
        Check("joint-no-collide", Math.Abs(dx - 0.5f) < 0.002f, $"x apart {dx:F5} (0.5 at the start)");
    }

    // A point joint with MaxForce below the weight lets go; above it holds, and the reported force is the weight.
    private static void JointForceLimit()
    {
        foreach (float max in new[] { 50f, 200f })
        {
            var w = JointWorld();
            w.AddBody(SoftBodyDefinition.StaticBox(1, new(0.1f, 0.1f, 0.1f), JointMat), new SoftBodyState(new(0f, 5f, 0f), NoTurn));
            w.AddBody(SoftBodyDefinition.Box(2, new(0.2f, 0.2f, 0.2f), 10f, JointMat), new SoftBodyState(new(0f, 4f, 0f), NoTurn));
            w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 1, 2) { AnchorA = new(0f, -0.5f, 0f), AnchorB = new(0f, 0.5f, 0f), MaxForce = max });
            for (int t = 0; t < 64; t++) w.Step();
            float y = w.GetPose(2).Position.Y;
            var force = w.GetJointForce(1).Linear;
            if (max < 98.2f) Check("joint-max-force-slips", y < 3.5f, $"MaxForce {max} N < weight 98.2 N: y {y:F3} after 1 s, force y {force.Y:F2} N");
            else Check("joint-max-force-holds", Math.Abs(y - 4f) < 0.01f && Math.Abs(force.Y - 98.2f) < 2f,
                $"MaxForce {max} N: y {y:F4}, force ({force.X:F3}, {force.Y:F3}, {force.Z:F3}) N (weight 98.2)");
        }
    }

    // A scene with every kind: save/load and fork continue with the same bytes; 1 and 6 workers give the same bytes.
    internal static SoftWorld JointScene()
    {
        var w = JointWorld();
        w.AddPlane(new SoftPlane(1, SoftVector3.UnitY, 0f, JointMat));
        w.AddBody(SoftBodyDefinition.StaticBox(2, new(0.05f, 0.05f, 0.05f), JointMat), new SoftBodyState(new(0f, 6f, 0f), NoTurn));
        for (uint k = 0; k < 12; k++)
        {
            w.AddBody(SoftBodyDefinition.Box(10 + k, new(0.1f, 0.05f, 0.05f), 0.5f, JointMat), new SoftBodyState(new(0.25f * (k + 1), 6f, 0f), NoTurn));
            w.AddJoint(new SoftJoint(100 + k, SoftJointKind.Point, k == 0 ? 2u : 9 + k, 10 + k) { AnchorA = new(0.125f, 0f, 0f), AnchorB = new(-0.125f, 0f, 0f) });
        }
        var up = new SoftVector3(0f, 1f, 0f);
        w.AddBody(SoftBodyDefinition.StaticBox(3, new(0.05f, 1f, 0.05f), JointMat), new SoftBodyState(new(-3f, 1f, 0f), NoTurn));
        w.AddBody(SoftBodyDefinition.Box(30, new(0.5f, 0.9f, 0.05f), 10f, JointMat), new SoftBodyState(new(-2.4f, 1f, 0f), NoTurn, default, new(0f, 1.5f, 0f)));
        w.AddJoint(new SoftJoint(130, SoftJointKind.Hinge, 3, 30) { AnchorA = new(0.1f, 0f, 0f), AnchorB = new(-0.5f, 0f, 0f), AxisA = up, AxisB = up, CollideConnected = false });
        w.AddBody(SoftBodyDefinition.Cylinder(31, 0.4f, 0.4f, 0.2f, 16, 2f, JointMat), new SoftBodyState(new(3f, 1f, 0f), SoftQuaternion.FromAxisAngle(new(1f, 0f, 0f), MathF.PI / 2f)));
        w.AddBody(SoftBodyDefinition.StaticBox(4, new(0.05f, 0.05f, 0.05f), JointMat), new SoftBodyState(new(3f, 1f, 0f), NoTurn));
        w.AddJoint(new SoftJoint(131, SoftJointKind.Hinge, 4, 31) { AxisA = new(0f, 0f, 1f), AxisB = up, CollideConnected = false, MotorEnabled = true, MotorSpeed = 2f, MotorMaxForce = 20f });
        w.AddBody(SoftBodyDefinition.Box(40, new(0.25f, 0.25f, 0.25f), 1f, JointMat), new SoftBodyState(new(0f, 2f, 2f), NoTurn));
        w.AddBody(SoftBodyDefinition.Box(41, new(0.25f, 0.25f, 0.25f), 1f, JointMat), new SoftBodyState(new(0.6f, 2.3f, 2f), NoTurn, default, new(1f, 0f, 0f)));
        w.AddJoint(new SoftJoint(140, SoftJointKind.Lock, 40, 41) { AnchorA = new(0.3f, 0.15f, 0f), AnchorB = new(-0.3f, -0.15f, 0f) });
        w.AddBody(SoftBodyDefinition.Sphere(42, 0.2f, 1f, JointMat), new SoftBodyState(new(0f, 3f, -2f), NoTurn, new(2f, 0f, 0f), default));
        w.AddJoint(new SoftJoint(141, SoftJointKind.Distance, 2, 42) { Distance = 3.5f, MaxForce = float.PositiveInfinity });
        for (uint k = 0; k < 6; k++)
            w.AddBody(SoftBodyDefinition.Box(50 + k, new(0.3f, 0.3f, 0.3f), 1f, JointMat), new SoftBodyState(new(1.5f, 0.3f + 0.6f * k, 1.5f), NoTurn));
        return w;
    }

    private static void JointSaveForkWorkers()
    {
        var w = JointScene();
        for (int t = 0; t < 60; t++) w.Step();
        byte[] save = w.Save();
        var loaded = SoftWorld.Load(save);
        var fork = w.Fork();
        var copy = JointWorld();
        copy.CopyStateFrom(w);
        for (int t = 0; t < 120; t++) { w.Step(); loaded.Step(); fork.Step(); copy.Step(); }
        byte[] a = w.Save(), b = loaded.Save(), c = fork.Save(), d = copy.Save();
        Check("joint-save-magic", System.Text.Encoding.ASCII.GetString(save, 0, 8) == "PHYSOFT5" && loaded.Joints.Count == w.Joints.Count);
        Check("joint-save-continue", a.AsSpan().SequenceEqual(b) && a.AsSpan().SequenceEqual(c) && a.AsSpan().SequenceEqual(d), $"bytes {a.Length}");
        var damaged = (byte[])save.Clone();
        damaged[damaged.Length - 128 + 5 + 3] ^= 0x80;   // the high byte of the last joint's body A id (128-byte records)
        try { SoftWorld.Load(damaged); Check("joint-save-damaged", false, "loaded"); }
        catch (SoftPhysicsException e) { Check("joint-save-damaged", e.Code is "SOFT_SAVE_INVALID", e.Code); }
        var one = JointScene();
        var six = JointScene();
        using var jobs = new Engine.Core.Jobs.JobScheduler(6);
        six.Scheduler = jobs;
        for (int t = 0; t < 240; t++) { one.Step(); six.Step(); }
        Check("joint-workers", one.Save().AsSpan().SequenceEqual(six.Save()));
    }

    // The cost of many joints (one worker solves them): 64 chains of 64 links (4,096 point joints).
    private static void JointLimits()
    {
        var w = JointWorld();
        uint id = 1;
        for (int c = 0; c < 64; c++)
        {
            uint anchor = id++;
            var top = new SoftVector3((c % 8) * 3f, 30f, (c / 8) * 3f);
            w.AddBody(SoftBodyDefinition.StaticBox(anchor, new(0.05f, 0.05f, 0.05f), JointMat), new SoftBodyState(top, NoTurn));
            uint prev = anchor;
            for (int k = 0; k < 64; k++)
            {
                uint b = id++;
                w.AddBody(SoftBodyDefinition.Sphere(b, 0.08f, 0.2f, JointMat), new SoftBodyState(top + new SoftVector3(0.2f * (k + 1), 0f, 0f), NoTurn));
                w.AddJoint(new SoftJoint(b, SoftJointKind.Point, prev, b) { AnchorA = new(0.1f, 0f, 0f), AnchorB = new(-0.1f, 0f, 0f) });
                prev = b;
            }
        }
        for (int t = 0; t < 32; t++) w.Step();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int t = 0; t < 64; t++) w.Step();
        double ms = sw.Elapsed.TotalMilliseconds / 64;
        Console.WriteLine($"INFO joint-limits 4096 point joints (64 chains of 64 balls), one worker: {ms:F2} ms per tick; awake {w.AwakeBodyCount}");
    }
}
