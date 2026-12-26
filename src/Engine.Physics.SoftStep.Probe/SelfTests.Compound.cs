using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

// Spec §20: bodies of several shapes; §19.6: cone-twist joints.
internal static partial class SelfTests
{
    private static readonly SoftMaterial Wood = new(0.5f, 0f);

    private static SoftCompoundPart BoxPart(float hx, float hy, float hz, float x, float y, float z) =>
        new(SoftShapeKind.Box, new(hx, hy, hz), new(x, y, z), NoTurn);

    // A table: a top and four legs, about 1.6 x 0.9 x 0.8 m, its feet 0.45 below the body position.
    private static SoftCompoundShape Table(bool sensor = false)
    {
        var p = new List<SoftCompoundPart> { BoxPart(0.8f, 0.05f, 0.4f, 0f, 0.4f, 0f) };
        foreach (float x in new[] { -0.7f, 0.7f })
            foreach (float z in new[] { -0.3f, 0.3f }) p.Add(BoxPart(0.05f, 0.4f, 0.05f, x, -0.05f, z));
        if (sensor) p.Add(new(SoftShapeKind.Sphere, new(0.3f, 0f, 0f), new(0f, 0f, 0f), NoTurn) { IsSensor = true });
        return SoftCompoundShape.Create(p.ToArray());
    }

    private static SoftWorld Ground() => new(new SoftWorldSettings { Gravity = new(0f, -9.82f, 0f) }, [new SoftPlane(1, SoftVector3.UnitY, 0f, Wood)]);

    private static void Compounds()
    {
        CompoundInputs();
        CompoundRests();
        CompoundCenterOfMass();
        CompoundPairs();
        CompoundSaves();
        ConeTwistLimits();
    }

    private static void CompoundInputs()
    {
        Expect("compound-empty", "SOFT_COMPOUND_COUNT", () => SoftCompoundShape.Create([]));
        Expect("compound-size", "SOFT_SHAPE_RANGE", () => SoftCompoundShape.Create([BoxPart(0f, 1f, 1f, 0f, 0f, 0f)]));
        Expect("compound-nested", "SOFT_SOLVER_UNSUPPORTED_SHAPE", () => SoftCompoundShape.Create([new(SoftShapeKind.Compound, new(1f, 1f, 1f), default, NoTurn)]));
        Expect("compound-rotation", "SOFT_ROTATION_NOT_UNIT", () => SoftCompoundShape.Create([new(SoftShapeKind.Box, new(1f, 1f, 1f), default, default)]));
        var w = Ground();
        Expect("compound-missing", "SOFT_SHAPE_RANGE", () => w.AddBody(new(2, SoftShapeKind.Compound, new(1f, 1f, 1f), 1f, Wood), SoftBodyState.At(default)));
        w.AddBody(SoftBodyDefinition.Sphere(SoftWorld.PartIds + 5, 0.1f, 1f, Wood), SoftBodyState.At(new(5f, 1f, 0f)));
        Expect("compound-high-body", "SOFT_BODY_ID_RANGE", () => w.AddBody(SoftBodyDefinition.Shapes(2, Table(), 10f, Wood), SoftBodyState.At(default)));
        w.RemoveBody(SoftWorld.PartIds + 5);
        w.AddBody(SoftBodyDefinition.Shapes(2, Table(), 10f, Wood), SoftBodyState.At(new(0f, 1f, 0f)));
        Expect("compound-then-high-body", "SOFT_BODY_ID_RANGE", () => w.AddBody(SoftBodyDefinition.Sphere(SoftWorld.PartIds + 5, 0.1f, 1f, Wood), SoftBodyState.At(default)));
        // One centred box: the body of a plain box to the last places.
        var a = Ground(); var b = Ground();
        var tilt = SoftQuaternion.FromAxisAngle(new(0.6f, 0f, 0.8f), 0.4f);
        a.AddBody(SoftBodyDefinition.Box(2, new(0.3f, 0.2f, 0.4f), 3f, Wood), new(new(0f, 1f, 0f), tilt));
        b.AddBody(SoftBodyDefinition.Shapes(2, SoftCompoundShape.Create([BoxPart(0.3f, 0.2f, 0.4f, 0f, 0f, 0f)]), 3f, Wood), new(new(0f, 1f, 0f), tilt));
        float apart = 0f;
        for (int t = 0; t < 200; t++) { a.Step(); b.Step(); apart = Math.Max(apart, Dist(a.GetPose(2).Position, b.GetPose(2).Position)); }
        Check("compound-of-one-box", apart < 0.01f && Math.Abs(b.GetPose(2).Position.Y - 0.2f) < 0.01f, $"largest distance from the plain box {apart:F6} m");
    }

    private static void CompoundRests()
    {
        var w = Ground();
        var table = Table();
        w.AddBody(SoftBodyDefinition.Shapes(2, table, 20f, Wood), SoftBodyState.At(new(0f, 0.6f, 0f)));
        // Under the table top, between the legs, and on it.
        w.AddBody(SoftBodyDefinition.Sphere(3, 0.2f, 1f, Wood), SoftBodyState.At(new(0f, 0.2f, 0f)));
        w.AddBody(SoftBodyDefinition.Box(4, new(0.15f, 0.15f, 0.15f), 2f, Wood), SoftBodyState.At(new(0.2f, 1.3f, 0f)));
        int asleep = -1;
        for (int t = 1; t <= 400; t++) { w.Step(); if (asleep < 0 && w.AwakeBodyCount == 0) asleep = t; }
        var p = w.GetPose(2).Position; var ball = w.GetPose(3).Position; var box = w.GetPose(4).Position;
        Check("compound-table", Math.Abs(p.Y - 0.45f) < 0.01f && Math.Abs(ball.Y - 0.2f) < 0.01f && Math.Abs(ball.X) < 0.01f && Math.Abs(box.Y - 1.05f) < 0.015f && asleep > 0,
            $"table y {p.Y:F4} (0.45), ball below y {ball.Y:F4} (0.2), box on it y {box.Y:F4} (1.05), asleep at {asleep}");
        var pairs = new SoftTouchingPair[16];
        int n = w.CopyTouchingPairs(pairs);
        bool sorted = true;
        for (int i = 1; i < n; i++) sorted &= pairs[i].Key > pairs[i - 1].Key;
        Check("compound-touching-pairs", n == 3 && sorted && pairs[0].Key == (1UL << 32 | 2) && pairs[0].Points >= 8 && pairs[2].Key == (2UL << 32 | 4) && pairs[2].PartA == 0,
            $"{n} pairs, table on ground {pairs[0].Points} points, box on table {pairs[2].Key >> 32}/{(uint)pairs[2].Key}");
        // Rays: through the gap, onto the top, against a leg.
        var hits = new SoftRayHit[8];
        w.RemoveBody(3);
        int gap = w.Raycast(new(0f, 0.3f, 3f), new(0f, 0.3f, -3f), hits);
        int leg = w.Raycast(new(0.7f, 0.3f, 3f), new(0.7f, 0.3f, -3f), hits);
        Check("compound-ray", gap == 0 && leg == 2 && hits[0].Id == 2 && hits[0].Part is 3 or 4 && hits[0].Part != hits[1].Part && Math.Abs(hits[0].Normal.Z - 1f) < 1e-3f,
            $"gap {gap}, legs {leg} (parts {hits[0].Part}, {hits[1].Part})");
        // Removing the table: the box falls (it was asleep), its shape ids are free again.
        w.RemoveBody(2);
        for (int t = 0; t < 100; t++) w.Step();
        Check("compound-remove-wakes", Math.Abs(w.GetPose(4).Position.Y - 0.15f) < 0.01f, $"box y {w.GetPose(4).Position.Y:F4}");
        w.AddBody(SoftBodyDefinition.Shapes(9, table, 20f, Wood), SoftBodyState.At(new(4f, 0.45f, 0f)));
        w.AddBody(SoftBodyDefinition.Shapes(8, table, 20f, Wood), SoftBodyState.At(new(4f, 1.4f, 0f)));
        for (int t = 0; t < 300; t++) w.Step();
        Check("compound-stack", Math.Abs(w.GetPose(8).Position.Y - 1.35f) < 0.02f, $"table on a table y {w.GetPose(8).Position.Y:F4} (1.35)");
    }

    // A box carried 0.3 above the body position rights itself; the same box without the offset stays on its side.
    private static void CompoundCenterOfMass()
    {
        var up = new float[2];
        for (int k = 0; k < 2; k++)
        {
            var w = Ground();
            var part = new SoftCompoundPart(SoftShapeKind.Sphere, new(0.5f, 0f, 0f), new(0f, k == 0 ? 0.3f : 0f, 0f), NoTurn);
            w.AddBody(SoftBodyDefinition.Shapes(2, SoftCompoundShape.Create([part]), 5f, Wood), new(new(0f, 0.5f, 0f), SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 1.2f)));
            for (int t = 0; t < 1200; t++)
            {
                w.Step();
                var v = w.GetVelocity(2);
                if (w.GetSleepState(2).Asleep) continue;
                w.SetVelocity(2, new(v.Linear * 0.99f, v.Angular * 0.99f));
            }
            up[k] = w.GetPose(2).Rotation.Rotate(new(0f, 1f, 0f)).Y;
        }
        Check("compound-center-of-mass", up[0] > 0.98f && Math.Abs(up[1] - MathF.Cos(1.2f)) < 0.05f, $"up after 19 s: lowered {up[0]:F3}, centred {up[1]:F3} (starts at {MathF.Cos(1.2f):F3})");
    }

    private static SoftWorld CompoundScene()
    {
        var w = Ground();
        // A height field beside the plane, tables, wheels on a hinge, a cone-twist chain, a sensor shape.
        var h = new float[17 * 17];
        for (int i = 0; i < h.Length; i++) h[i] = 0.2f + 0.1f * ((i * 7) % 5);
        w.AddMesh(new SoftMesh(500, SoftMeshShape.CreateHeightfield(h, 17, 17, 0.5f), new(6f, 0f, 4f), SoftQuaternion.FromAxisAngle(new(1f, 0f, 0f), -MathF.PI / 2f), Wood));
        var table = Table(); var watching = Table(true);
        var mixed = SoftCompoundShape.Create([
            new(SoftShapeKind.Cylinder, new(0.2f, 0.3f, 0.2f), new(0f, 0f, 0f), SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 1f)) { Segments = 12 },
            new(SoftShapeKind.Sphere, new(0.25f, 0f, 0f), new(0.4f, 0.1f, 0f), NoTurn),
            new(SoftShapeKind.Convex, default, new(-0.4f, 0f, 0.1f), NoTurn) { Convex = Tetra() }]);
        for (uint i = 0; i < 12; i++)
            w.AddBody(SoftBodyDefinition.Shapes(10 + i, i % 3 == 0 ? table : i % 3 == 1 ? mixed : watching, 5f + i, Wood),
                new(new(i % 4 * 0.9f + (i >= 8 ? 7f : 0f), 0.8f + 0.7f * i, i % 2 * 0.4f), SoftQuaternion.FromAxisAngle(new(0f, 1f, 0f), 0.4f * i)));
        for (uint i = 0; i < 12; i++) w.AddBody(SoftBodyDefinition.Box(40 + i, new(0.15f, 0.15f, 0.15f), 1f, Wood), SoftBodyState.At(new(i % 4 * 0.8f, 1f + 0.5f * i, 0.2f)));
        uint prev = 10;
        for (uint i = 0; i < 4; i++)
        {
            w.AddBody(SoftBodyDefinition.Cylinder(60 + i, 0.08f, 0.08f, 0.4f, 8, 1f, Wood), SoftBodyState.At(new(0f, 2f + 0.45f * i, 0f)));
            w.AddJoint(new SoftJoint(60 + i, SoftJointKind.ConeTwist, prev, 60 + i)
            {
                AnchorA = new(0f, i == 0 ? 0.75f : 0.225f, 0f), AnchorB = new(0f, -0.225f, 0f), AxisA = new(0f, 1f, 0f), AxisB = new(0f, 1f, 0f),
                SwingLimit = 0.4f, TwistLimit = 0.3f, CollideConnected = false,
            });
            prev = 60 + i;
        }
        return w;
    }

    private static SoftConvexShape Tetra() => SoftConvexShape.Create(
        [new(-0.2f, -0.2f, -0.2f), new(0.3f, -0.2f, -0.2f), new(0f, 0.3f, 0f), new(0f, -0.2f, 0.3f)], [[0, 2, 1], [1, 2, 3], [2, 0, 3], [3, 0, 1]]);

    private static void CompoundPairs()
    {
        // A sensor shape of a body reports without a push; the others push.
        var w = new SoftWorld(new SoftWorldSettings { Gravity = default });
        w.AddBody(SoftBodyDefinition.Shapes(2, Table(true), 20f, Wood) with { IsStatic = true }, SoftBodyState.At(new(0f, 0.45f, 0f)));
        w.AddBody(SoftBodyDefinition.Sphere(3, 0.1f, 1f, Wood), new(new(0f, 0.4f, 2f), NoTurn, new(0f, 0f, -8f)));
        bool seen = false; float vz = 0f;
        var pairs = new SoftTouchingPair[8];
        for (int t = 0; t < 25; t++)
        {
            w.Step();
            int n = w.CopyTouchingPairs(pairs);
            for (int i = 0; i < n; i++) if (pairs[i].Key == (2UL << 32 | 3)) { seen = true; vz = w.GetVelocity(3).Linear.Z; if (pairs[i].PartA != 5) vz = 0f; }
        }
        Check("compound-sensor-part", seen && vz < -7.9f && w.GetPose(3).Position.Z < 0f, $"seen {seen}, speed in it {vz:F3} m/s");
        // Material classes of the shapes: the same body slides on its smooth shape.
        var slide = new float[2];
        for (int k = 0; k < 2; k++)
        {
            var s = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.82f, 0f) }, [new SoftPlane(1, SoftVector3.UnitY, 0f, Wood)]);
            var f = new float[SoftWorld.PairClasses * SoftWorld.PairClasses]; Array.Fill(f, 0.8f);
            for (int c = 0; c < SoftWorld.PairClasses; c++) f[3 * SoftWorld.PairClasses + c] = f[c * SoftWorld.PairClasses + 3] = 0f;
            s.SetPairMaterials(f, new float[f.Length]);
            var low = BoxPart(0.3f, 0.05f, 0.3f, 0f, -0.1f, 0f) with { MaterialClass = (byte)(k == 0 ? 3 : 0) };
            var high = BoxPart(0.3f, 0.05f, 0.3f, 0f, 0.1f, 0f) with { MaterialClass = (byte)(k == 0 ? 0 : 3) };
            s.AddBody(SoftBodyDefinition.Shapes(2, SoftCompoundShape.Create([low, high]), 2f, Wood), new(new(0f, 0.15f, 0f), NoTurn, new(2f, 0f, 0f)));
            for (int t = 0; t < 64; t++) s.Step();
            slide[k] = s.GetPose(2).Position.X;
        }
        Check("compound-part-material", slide[0] > 1.9f && slide[1] < 0.5f, $"slid {slide[0]:F3} m on the smooth side, {slide[1]:F3} m on the rough one");
    }

    private static void CompoundSaves()
    {
        var w = CompoundScene();
        for (int t = 0; t < 60; t++) w.Step();
        byte[] save = w.Save();
        var loaded = SoftWorld.Load(save);
        var fork = w.Fork();
        var copy = JointWorld();
        copy.CopyStateFrom(w);
        bool first = loaded.Save().AsSpan().SequenceEqual(save);
        for (int t = 0; t < 240; t++)
        {
            if (t == 60) foreach (var x in new[] { w, loaded, fork, copy })
            {
                x.RemoveBodies([13, 44]);
                x.AddBody(SoftBodyDefinition.Shapes(5, Table(), 8f, Wood), SoftBodyState.At(new(1f, 9f, 0f)));
            }
            w.Step(); loaded.Step(); fork.Step(); copy.Step();
        }
        byte[] a = w.Save();
        Check("compound-save", first && System.Text.Encoding.ASCII.GetString(save, 0, 8) == "PHYSOFT6" && a.AsSpan().SequenceEqual(loaded.Save()) && a.AsSpan().SequenceEqual(fork.Save()) && a.AsSpan().SequenceEqual(copy.Save()), $"{save.Length} bytes");
        var one = CompoundScene(); var six = CompoundScene();
        using var jobs = new Engine.Core.Jobs.JobScheduler(6);
        six.Scheduler = jobs;
        bool same = true; float fallen = 0f; int asleep = 0;
        for (int t = 1; t <= 900; t++) { one.Step(); six.Step(); if (t % 60 == 0) same &= one.Save().AsSpan().SequenceEqual(six.Save()); if (one.AwakeBodyCount == 0 && asleep == 0) asleep = t; }
        foreach (uint id in one.BodyIds()) fallen = Math.Min(fallen, one.GetPose(id).Position.Y);
        Check("compound-workers", same && fallen > -0.01f, $"lowest body y {fallen:F4}, asleep at tick {asleep}");
        // Damaged saves stop with a code, or load; nothing else is thrown.
        var random = new Random(7);
        int stopped = 0, other = 0;
        for (int k = 0; k < 1500; k++)
        {
            var bad = (byte[])save.Clone();
            bad[40 + random.Next(bad.Length - 40)] ^= (byte)(1 << random.Next(8));
            try { SoftWorld.Load(bad); }
            catch (SoftPhysicsException) { stopped++; }
            catch (Exception e) { other++; Console.WriteLine(e); }
        }
        Check("compound-save-damaged", other == 0 && stopped > 100, $"{stopped} of 1500 stopped with a code");
    }

    private static void ConeTwistLimits()
    {
        // A rod held at its end, axis along the rod: it falls until the cone stops it.
        foreach (float limit in new[] { 0.5f, 1.2f, 0f })
        {
            var w = JointWorld();
            w.AddBody(SoftBodyDefinition.StaticBox(1, new(0.05f, 0.05f, 0.05f), Wood), SoftBodyState.At(new(0f, 3f, 0f)));
            w.AddBody(SoftBodyDefinition.Box(2, new(0.5f, 0.05f, 0.08f), 2f, Wood), SoftBodyState.At(new(0.5f, 3f, 0f)));
            w.AddJoint(new SoftJoint(1, SoftJointKind.ConeTwist, 1, 2) { AnchorB = new(-0.5f, 0f, 0f), SwingLimit = limit, TwistLimit = 0.3f, CollideConnected = false });
            float over = 0f;
            for (int t = 0; t < 300; t++)
            {
                w.Step();
                var ax = w.GetPose(2).Rotation.Rotate(new(1f, 0f, 0f));
                over = Math.Max(over, MathF.Acos(Math.Clamp(ax.X, -1f, 1f)));
            }
            var end = w.GetPose(2).Rotation.Rotate(new(1f, 0f, 0f));
            float angle = MathF.Acos(Math.Clamp(end.X, -1f, 1f));
            Check($"cone-swing-{limit}", Math.Abs(angle - limit) < 0.02f && over < limit + 0.05f && w.AwakeBodyCount == 0, $"rests at {angle:F4} rad, most {over:F4}, torque {w.GetJointForce(1).Angular.X:F2} N m");
        }
        // A torque about the axis: the twist stops at its limit, both ways; free without one.
        foreach (float sign in new[] { 1f, -1f })
        {
            var w = new SoftWorld(new SoftWorldSettings { Gravity = default });
            w.AddBody(SoftBodyDefinition.StaticBox(1, new(0.05f, 0.05f, 0.05f), Wood), SoftBodyState.At(default));
            w.AddBody(SoftBodyDefinition.Box(2, new(0.5f, 0.1f, 0.1f), 2f, Wood), SoftBodyState.At(new(0.5f, 0f, 0f)));
            w.AddBody(SoftBodyDefinition.Box(3, new(0.5f, 0.1f, 0.1f), 2f, Wood), SoftBodyState.At(new(0.5f, 2f, 0f)));
            w.AddBody(SoftBodyDefinition.StaticBox(4, new(0.05f, 0.05f, 0.05f), Wood), SoftBodyState.At(new(0f, 2f, 0f)));
            w.AddJoint(new SoftJoint(1, SoftJointKind.ConeTwist, 1, 2) { AnchorB = new(-0.5f, 0f, 0f), SwingLimit = 0.5f, TwistLimit = 0.8f, CollideConnected = false });
            w.AddJoint(new SoftJoint(2, SoftJointKind.ConeTwist, 4, 3) { AnchorB = new(-0.5f, 0f, 0f), SwingLimit = 0.5f, TwistLimit = MathF.PI, CollideConnected = false });
            for (int t = 0; t < 120; t++) { w.ApplyForce(2, default, new(0.2f * sign, 0f, 0f)); w.ApplyForce(3, default, new(0.02f * sign, 0f, 0f)); w.Step(); }
            var q = w.GetPose(2).Rotation; float twist = 2f * MathF.Atan2(q.X, q.W);
            float spin = w.GetVelocity(3).Angular.X;
            Check($"cone-twist-{(sign > 0 ? "plus" : "minus")}", Math.Abs(twist - 0.8f * sign) < 0.02f && Math.Abs(w.GetVelocity(2).Angular.X) < 0.05f && spin * sign > 1f, $"turned {twist:F4} rad (limit 0.8), the free one spins at {spin:F2} rad/s");
        }
        var bad = JointWorld();
        bad.AddBody(SoftBodyDefinition.StaticBox(1, new(0.05f, 0.05f, 0.05f), Wood), SoftBodyState.At(default));
        bad.AddBody(SoftBodyDefinition.Sphere(2, 0.1f, 1f, Wood), SoftBodyState.At(new(1f, 0f, 0f)));
        Expect("cone-limit-range", "SOFT_JOINT_RANGE", () => bad.AddJoint(new SoftJoint(1, SoftJointKind.ConeTwist, 1, 2) { SwingLimit = float.NaN }));
    }
}
