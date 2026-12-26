using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

/// <summary>Number rules, entry diagnostics, all-or-nothing ticks and Save/Load checks.</summary>
internal static partial class SelfTests
{
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;
    private static readonly List<string> Results = [];
    private static int failures;

    private static void Check(string name, bool ok, string detail = "")
    {
        Results.Add($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? " " + detail : "")}");
        if (!ok) failures++;
    }

    private static void Expect(string name, string code, Action action)
    {
        try { action(); Check(name, false, "no exception"); }
        catch (SoftPhysicsException e) { Check(name, e.Code == code, e.Code); }
    }

    internal static int Run(string output)
    {
        Directory.CreateDirectory(output);
        Numbers();
        Entry();
        AllOrNothing();
        SaveLoad();
        SimdScalar();
        FiltersSensors();
        Cylinders();
        Convexes();
        ConvexPairs();
        ConvexPileSleeps();
        Meshes();
        Joints();   // J24d
        Compounds();
        Spins();
        Check("example", Example.Run() == 0);
        string fingerprint = NumericFingerprint();
        Results.Add("numericFingerprint " + fingerprint);
        Results.Add("runtime " + Program.Runtime());
        File.WriteAllLines(Path.Combine(output, "selftest.txt"), Results);
        foreach (var r in Results) Console.WriteLine(r);
        Console.WriteLine(failures == 0 ? "selftest: all passed" : $"selftest: {failures} failed");
        return failures == 0 ? 0 : 5;
    }

    private static void Numbers()
    {
        // Sqrt: binary32 sqrt equals the binary64 sqrt rounded once (exact for float).
        int bad = 0;
        uint bits = 0x3F800000;
        for (int i = 0; i < 200000; i++)
        {
            bits = bits * 1664525u + 1013904223u;
            float x = BitConverter.UInt32BitsToSingle(bits & 0x7F7FFFFF);
            if (BitConverter.SingleToInt32Bits(SoftMath.Sqrt(x)) != BitConverter.SingleToInt32Bits((float)Math.Sqrt(x))) bad++;
        }
        Check("sqrt-correctly-rounded", bad == 0, $"mismatch={bad}/200000");
        // Sin/Cos accuracy against binary64.
        double maxErr = 0;
        for (int i = -40000; i <= 40000; i++)
        {
            float x = i * 0.00025f * 40f;   // -400..400
            SoftMath.SinCos(x, out float s, out float c);
            maxErr = Math.Max(maxErr, Math.Max(Math.Abs(s - Math.Sin(x)), Math.Abs(c - Math.Cos(x))));
        }
        Check("sincos-accuracy", maxErr < 4e-7, $"maxAbsError={maxErr.ToString("E3", C)} over |x|<=400");
        Check("sincos-clamp", SoftMath.Sin(1e9f) == SoftMath.Sin(4096f) && SoftMath.Sin(float.NaN) != SoftMath.Sin(float.NaN));
        Check("canonical-zero", BitConverter.SingleToInt32Bits(SoftMath.CanonicalZero(-0f)) == 0 && SoftMath.CanonicalZero(-1f) == -1f);
        Check("min-max-order", BitConverter.SingleToInt32Bits(SoftMath.Min(-0f, 0f)) == 0 && BitConverter.SingleToInt32Bits(SoftMath.Max(0f, -0f)) == unchecked((int)0x80000000)
            && float.IsNaN(SoftMath.Min(1f, float.NaN)) && SoftMath.Min(float.NaN, 1f) == 1f);
        Check("float-to-int", SoftMath.ToInt32Saturating(float.NaN) == 0 && SoftMath.ToInt32Saturating(float.PositiveInfinity) == int.MaxValue
            && SoftMath.ToInt32Saturating(-3e9f) == int.MinValue && SoftMath.ToInt32Saturating(3e9f) == int.MaxValue
            && SoftMath.ToInt32Saturating(-2.7f) == -2 && SoftMath.ToInt32Saturating(2.7f) == 2 && SoftMath.RoundToInt32(-2.5f) == -3);
        Check("is-finite", SoftMath.IsFinite(3.4e38f) && !SoftMath.IsFinite(float.NaN) && !SoftMath.IsFinite(float.NegativeInfinity));
    }

    // SHA-256 over the bits of SoftMath and value-type results for fixed inputs:
    // compared between runtimes / machines.
    private static string NumericFingerprint()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        uint bits = 12345;
        for (int i = 0; i < 20000; i++)
        {
            bits = bits * 1664525u + 1013904223u;
            float x = (bits >> 8) * (1f / 16777216f) * 200f - 100f;
            SoftMath.SinCos(x, out float s, out float c);
            w.Write(s); w.Write(c); w.Write(SoftMath.Sqrt(SoftMath.Abs(x))); w.Write(SoftMath.InverseSqrt(SoftMath.Abs(x) + 1f));
            var q = new SoftQuaternion(x, s, c, 1f).Normalize();
            var r = SoftMatrix3.FromRotation(q);
            var v = r.Transform(new SoftVector3(s, c, x));
            w.Write(v.X); w.Write(v.Y); w.Write(v.Z);
            var inv = SoftMatrix3.RotateDiagonal(r, new SoftVector3(1f, 2f, 3f));
            w.Write(inv.M01); w.Write(inv.M12);
            w.Write(SoftMath.ToInt32Saturating(x * 1e8f));
        }
        w.Flush();
        return Convert.ToHexStringLower(SHA256.HashData(ms.ToArray()));
    }

    private static SoftWorld Small() => new(new SoftWorldSettings { Gravity = new(0f, -5f, 0f) }, [new SoftPlane(1, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);

    private static void Entry()
    {
        var box = SoftBodyDefinition.Box(5, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default);
        var at = SoftBodyState.At(new(0f, 1f, 0f));
        var w = Small();
        w.AddBody(box, at);
        Expect("duplicate-id", "SOFT_BODY_DUPLICATE", () => w.AddBody(box, at));
        Expect("plane-id", "SOFT_BODY_DUPLICATE", () => w.AddBody(box with { Id = 1 }, at));
        Expect("id-zero", "SOFT_BODY_ID_ZERO", () => w.AddBody(box with { Id = 0 }, at));
        Expect("shape", "SOFT_SOLVER_UNSUPPORTED_SHAPE", () => w.AddBody(box with { Id = 6, Shape = (SoftShapeKind)7 }, at));
        Expect("extent", "SOFT_SHAPE_RANGE", () => w.AddBody(box with { Id = 6, HalfExtents = new(0.001f, 1f, 1f) }, at));
        Expect("sphere-yz", "SOFT_SHAPE_RANGE", () => w.AddBody(SoftBodyDefinition.Sphere(6, 0.5f, 1f, SoftMaterial.Default) with { HalfExtents = new(0.5f, 0.5f, 0f) }, at));
        Expect("mass", "SOFT_MASS_RANGE", () => w.AddBody(box with { Id = 6, Mass = 0f }, at));
        Expect("material", "SOFT_MATERIAL_RANGE", () => w.AddBody(box with { Id = 6, Material = new(-1f, 0f) }, at));
        Expect("nan", "SOFT_INPUT_NOT_FINITE", () => w.AddBody(box with { Id = 6 }, at with { Position = new(float.NaN, 0f, 0f) }));
        Expect("rotation", "SOFT_ROTATION_NOT_UNIT", () => w.AddBody(box with { Id = 6 }, at with { Rotation = new(0f, 0f, 0f, 2f) }));
        Expect("position", "SOFT_POSITION_RANGE", () => w.AddBody(box with { Id = 6 }, SoftBodyState.At(new(1e5f, 0f, 0f))));
        Expect("velocity", "SOFT_VELOCITY_RANGE", () => w.AddBody(box with { Id = 6 }, at with { LinearVelocity = new(1000f, 0f, 0f) }));
        Expect("static-velocity", "SOFT_STATIC_VELOCITY", () => w.AddBody(SoftBodyDefinition.StaticBox(6, new(1f, 1f, 1f), SoftMaterial.Default), at with { LinearVelocity = new(1f, 0f, 0f) }));
        Expect("unknown", "SOFT_BODY_UNKNOWN", () => w.RemoveBody(99));
        Expect("impulse-nan", "SOFT_INPUT_NOT_FINITE", () => w.ApplyLinearImpulse(5, new(float.NaN, 0f, 0f)));
        Expect("impulse-speed", "SOFT_VELOCITY_RANGE", () => w.ApplyLinearImpulse(5, new(1e4f, 0f, 0f)));
        w.AddBody(SoftBodyDefinition.StaticBox(7, new(1f, 1f, 1f), SoftMaterial.Default), SoftBodyState.At(new(5f, 1f, 0f)));
        Expect("static-impulse", "SOFT_BODY_STATIC", () => w.ApplyLinearImpulse(7, new(1f, 0f, 0f)));
        Expect("settings", "SOFT_SETTINGS_RANGE", () => new SoftWorld(new SoftWorldSettings { Substeps = 0 }));
        Expect("plane-normal", "SOFT_PLANE_NORMAL_NOT_UNIT", () => new SoftWorld(null, [new SoftPlane(1, new(0f, 2f, 0f), 0f, SoftMaterial.Default)]));
        Check("describe", w.Describe().Contains("\"bodies\":2", StringComparison.Ordinal) && w.Describe().Contains("SOFT_SAVE_OLD_SOLVER", StringComparison.Ordinal));
        // Removal keeps the others and the order.
        w.AddBody(box with { Id = 8 }, SoftBodyState.At(new(1f, 1f, 0f)));
        w.RemoveBody(5);
        Check("remove", !w.Contains(5) && w.Contains(7) && w.Contains(8) && w.BodyIds().SequenceEqual(new uint[] { 7, 8 }));
    }

    private static void AllOrNothing()
    {
        var w = Small();
        w.AddBody(SoftBodyDefinition.Box(5, new(0.2f, 0.2f, 0.2f), 0.001f, SoftMaterial.Default), SoftBodyState.At(new(0f, 1f, 0f)));
        w.AddBody(SoftBodyDefinition.Box(6, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0f, 0.2f, 0f)));
        for (int i = 0; i < 10; i++) w.Step();
        // A force whose acceleration overflows float makes the velocity non-finite: an
        // internal contradiction. The tick must be rejected and nothing may change.
        w.ApplyForce(5, new(3.4e38f, 0f, 0f));
        byte[] before = w.Save();
        long tick = w.Tick;
        var stats = w.LastStatistics;
        string code = "";
        try { w.Step(); } catch (SoftPhysicsException e) { code = e.Code; }
        Check("nonfinite-rejected", code == "SOFT_INTERNAL_NONFINITE", code);
        Check("nonfinite-state-kept", before.AsSpan().SequenceEqual(w.Save()) && w.Tick == tick && w.LastStatistics == stats);
        try { w.Step(); code = ""; } catch (SoftPhysicsException e) { code = e.Code; }
        Check("nonfinite-retry-same", code == "SOFT_INTERNAL_NONFINITE" && before.AsSpan().SequenceEqual(w.Save()));
        VelocityFactors();
    }

    // Damping factors: a refused factor or a rejected tick leaves every velocity; accepted ones give the bits of a scaling before the tick.
    private static void VelocityFactors()
    {
        SoftWorld Two()
        {
            var w = Small();
            for (uint id = 5; id < 7; id++)
                w.AddBody(SoftBodyDefinition.Box(id, new(0.2f, 0.2f, 0.2f), 0.001f, SoftMaterial.Default), new SoftBodyState(new(id, 1f, 0f), SoftQuaternion.Identity, new(1f, 0f, 0f), new(0f, 1f, 0f)));
            return w;
        }
        var w = Two();
        byte[] before = w.Save();
        foreach (float bad in new[] { 1.5f, -0.1f, float.NaN })
        {
            Expect("factors-range", "SOFT_INPUT_RANGE", () => w.ScaleVelocities([0.5f, bad], [0.5f, 1f]));
            Expect("factors-range-step", "SOFT_INPUT_RANGE", () => w.StepScaled([0.5f, 1f], [0.5f, bad]));
        }
        Check("factors-range-state-kept", before.AsSpan().SequenceEqual(w.Save()));
        var a = Two();
        var b = Two();
        for (int i = 0; i < 60; i++) { a.ScaleVelocities([0.99f, 0.7f], [0.98f, 0.6f]); a.Step(); b.StepScaled([0.99f, 0.7f], [0.98f, 0.6f]); }
        Check("factors-step-same-bits", a.Save().AsSpan().SequenceEqual(b.Save()));
        w.ApplyForce(5, new(3.4e38f, 0f, 0f));
        before = w.Save();
        Expect("factors-rejected-tick", "SOFT_INTERNAL_NONFINITE", () => w.StepScaled([0.5f, 0.5f], [0.5f, 0.5f]));
        Check("factors-rejected-tick-state-kept", before.AsSpan().SequenceEqual(w.Save()));
    }

    private static void SaveLoad()
    {
        var scene = Scene.Create("P2");
        var a = scene.CreateWorld();
        for (int t = 1; t <= 40; t++) { scene.Births(a, t); a.Step(); }
        byte[] save = a.Save();
        var b = SoftWorld.Load(save);
        Check("save-load-bytes", b.Save().AsSpan().SequenceEqual(save));
        var sceneB = Scene.Create("P2");
        sceneB.Spawned = scene.Spawned;
        bool same = true;
        for (int t = 41; t <= 80; t++)
        {
            scene.Births(a, t); sceneB.Births(b, t);
            a.Step(); b.Step();
            same &= a.Save().AsSpan().SequenceEqual(b.Save());
        }
        Check("save-load-continue", same);
        Expect("old-solver-save", "SOFT_SAVE_OLD_SOLVER", () => SoftWorld.Load("PHYDYN01\0\0\0\0"u8.ToArray()));
        Expect("magic", "SOFT_SAVE_MAGIC", () => SoftWorld.Load("NOTASAVE"u8.ToArray()));
        Expect("truncated", "SOFT_SAVE_TRUNCATED", () => SoftWorld.Load(save.AsSpan(0, save.Length - 3)));
        var other = (byte[])save.Clone();
        other[8] ^= 1;
        Expect("contract", "SOFT_SAVE_CONTRACT", () => SoftWorld.Load(other));
        Expect("contract-unknown-with-option", "SOFT_SAVE_CONTRACT", () => SoftWorld.Load(other, SoftLoadOptions.ContinueOlderContract));
        // S6 (spec §14.3): a save of the s4 contract (the same bytes) stops by default and continues with the option.
        var older = (byte[])save.Clone();
        string s4 = SoftSave.OlderContractIds[0];
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s4)).CopyTo(older, 8);
        Expect("contract-older-default", "SOFT_SAVE_CONTRACT", () => SoftWorld.Load(older));
        var continued = SoftWorld.Load(older, SoftLoadOptions.ContinueOlderContract);
        Check("contract-older-continue", continued.LoadedContract == s4 && b.LoadedContract == SoftSave.ContractId
            && continued.Save().AsSpan().SequenceEqual(save) && continued.Fork().LoadedContract == s4);
        var bad = (byte[])save.Clone();
        // First body's position x (after header 8+32+64+9 (S3 sleep settings)+8+4+28 and body id/kind/static 6 + 10 floats).
        int offset = 8 + 32 + 64 + 9 + 8 + 4 + 28 + 4 + 6 + SoftBodyColumnsPx * 4;
        BitConverter.GetBytes(float.NaN).CopyTo(bad, offset);
        Expect("invalid", "SOFT_SAVE_INVALID", () => SoftWorld.Load(bad));
        SaveContacts();
        SaveHighIds();
    }

    // A box resting on a plane: its save ends with one pair (8-byte key, count, colour) of four 45-byte points.
    private static void SaveContacts()
    {
        var w = Small();
        w.AddBody(SoftBodyDefinition.Box(6, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0f, 0.2f, 0f)));
        for (int i = 0; i < 10; i++) w.Step();
        byte[] save = w.Save();
        int point = save.Length - 45, pair = save.Length - 4 * 45 - 10;
        Check("save-contact-layout", save[pair + 8] == 4 && BitConverter.ToUInt64(save, pair) == (1UL << 32 | 6) && SoftWorld.Load(save).Save().AsSpan().SequenceEqual(save));
        void Damaged(string name, int at, byte[] value)
        {
            var bad = (byte[])save.Clone();
            value.CopyTo(bad, at);
            Expect(name, "SOFT_SAVE_INVALID", () => SoftWorld.Load(bad));
        }
        for (int at = 4; at < 45; at += at == 16 ? 5 : 4)   // normal impulse, friction impulse, then the anchors after the flag
        {
            Damaged("save-contact-nan-" + at, point + at, BitConverter.GetBytes(float.NaN));
            Damaged("save-contact-infinite-" + at, point + at, BitConverter.GetBytes(float.PositiveInfinity));
        }
        Damaged("save-contact-negative-impulse", point + 4, BitConverter.GetBytes(-1f));
        Damaged("save-contact-unknown-body", pair, BitConverter.GetBytes(7u));
        Damaged("save-contact-unknown-plane", pair + 4, BitConverter.GetBytes(2u));
        Damaged("save-tick-negative", 8 + 32 + 64 + 9, BitConverter.GetBytes(-1L));
    }

    // Ids of the mesh triangle range are free in a world without a mesh: bodies, a plane, their pairs and a joint.
    private static void SaveHighIds()
    {
        const uint high = SoftWorld.MeshTriangleIds;
        var w = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -5f, 0f) }, [new SoftPlane(high + 9, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);
        w.AddBody(SoftBodyDefinition.Box(1, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0f, 0.2f, 0f)));
        w.AddBody(SoftBodyDefinition.Box(high, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0.6f, 0.2f, 0f)));
        w.AddBody(SoftBodyDefinition.Box(high + 1, new(0.2f, 0.2f, 0.2f), 1f, SoftMaterial.Default), SoftBodyState.At(new(0.6f, 0.6f, 0f)));
        w.AddJoint(new SoftJoint(1, SoftJointKind.Point, 1, high) { AnchorA = new(0.3f, 0f, 0f), AnchorB = new(-0.3f, 0f, 0f) });
        for (int i = 0; i < 30; i++) w.Step();
        byte[] save = w.Save();
        var loaded = SoftWorld.Load(save);
        bool same = loaded.Save().AsSpan().SequenceEqual(save);
        for (int i = 0; i < 60; i++) { w.Step(); loaded.Step(); same &= w.Save().AsSpan().SequenceEqual(loaded.Save()); }
        Check("save-high-ids-with-joint", System.Text.Encoding.ASCII.GetString(save, 0, 8) == "PHYSOFT5" && w.RememberedContactPoints > 0 && same);
    }

    private const int SoftBodyColumnsPx = 10;

    // J24b: cylinders (prisms along Y) on a plane, stacked, under a sphere and a box, on a box, rolling; saves; mass; rays.
    private static void Cylinders()
    {
        var m = new SoftMaterial(0.5f, 0f);
        SoftWorld World() => new(new SoftWorldSettings { Gravity = new(0f, -9.82f, 0f) }, [new SoftPlane(1, SoftVector3.UnitY, 0f, m)]);
        string F(float v) => v.ToString("R", C);
        float Tilt(SoftWorld w, uint id)
        {
            var q = w.GetPose(id).Rotation;
            var up = q.Rotate(SoftVector3.UnitY);
            return SoftMath.Abs(up.Y);
        }
        // resting upright, then asleep
        var w1 = World();
        w1.AddBody(SoftBodyDefinition.Cylinder(10, 0.5f, 0.5f, 1f, 8, 1f, m), SoftBodyState.At(new(0f, 0.6f, 0f)));
        int asleep = -1;
        for (int t = 1; t <= 300 && asleep < 0; t++) { w1.Step(); if (w1.AwakeBodyCount == 0) asleep = t; }
        Check("cylinder-rest", SoftMath.Abs(w1.GetPose(10).Position.Y - 0.5f) < 0.02f && Tilt(w1, 10) > 0.999f && asleep > 0,
            $"y={F(w1.GetPose(10).Position.Y)} asleep@{asleep}");
        // a stack of three, a sphere and a box on top
        var w2 = World();
        for (uint k = 0; k < 3; k++) w2.AddBody(SoftBodyDefinition.Cylinder(10 + k, 0.4f, 0.4f, 0.5f, 12, 1f, m), SoftBodyState.At(new(0f, 0.26f + 0.51f * k, 0f)));
        w2.AddBody(SoftBodyDefinition.Sphere(20, 0.2f, 0.5f, m), SoftBodyState.At(new(0f, 1.8f, 0f)));
        w2.AddBody(SoftBodyDefinition.Cylinder(21, 0.3f, 0.3f, 0.4f, 16, 1f, m), SoftBodyState.At(new(3f, 0.25f, 0f)));
        w2.AddBody(SoftBodyDefinition.Box(22, new(0.25f, 0.1f, 0.25f), 1f, m), SoftBodyState.At(new(3f, 0.6f, 0f)));
        for (int t = 1; t <= 300; t++) w2.Step();
        float top = w2.GetPose(12).Position.Y;
        Check("cylinder-stack", SoftMath.Abs(top - 1.25f) < 0.03f && Tilt(w2, 12) > 0.999f && SoftMath.Abs(w2.GetPose(12).Position.X) < 0.02f, $"top={F(top)}");
        Check("cylinder-sphere-on-top", SoftMath.Abs(w2.GetPose(20).Position.Y - 1.7f) < 0.03f, $"y={F(w2.GetPose(20).Position.Y)}");
        Check("cylinder-box-on-top", SoftMath.Abs(w2.GetPose(22).Position.Y - 0.5f) < 0.02f, $"y={F(w2.GetPose(22).Position.Y)}");
        // on a static box
        var w3 = World();
        w3.AddBody(SoftBodyDefinition.StaticBox(10, new(1f, 0.5f, 1f), m), SoftBodyState.At(new(0f, 0.5f, 0f)));
        w3.AddBody(SoftBodyDefinition.Cylinder(11, 0.3f, 0.5f, 0.6f, 10, 1f, m), SoftBodyState.At(new(0.2f, 1.4f, 0f)));   // a frustum
        for (int t = 1; t <= 240; t++) w3.Step();
        Check("frustum-on-box", SoftMath.Abs(w3.GetPose(11).Position.Y - 1.3f) < 0.02f && Tilt(w3, 11) > 0.999f, $"y={F(w3.GetPose(11).Position.Y)}");
        // rolling on its side: it moves, then stops
        var w4 = World();
        var side = SoftQuaternion.FromAxisAngle(new SoftVector3(1f, 0f, 0f), SoftMath.HalfPi);   // axis along Z
        w4.AddBody(SoftBodyDefinition.Cylinder(10, 0.4f, 0.4f, 0.6f, 24, 1f, new SoftMaterial(0.8f, 0f)), new SoftBodyState(new(0f, 0.41f, 0f), side, new(3f, 0f, 0f), new(0f, 0f, -7.5f)));
        float maxX = 0f; int stop = -1;
        for (int t = 1; t <= 1500 && stop < 0; t++) { w4.Step(); maxX = SoftMath.Max(maxX, w4.GetPose(10).Position.X); if (w4.AwakeBodyCount == 0) stop = t; }
        var pose = w4.GetPose(10);
        Check("cylinder-roll-stop", maxX > 1f && stop > 0 && SoftMath.Abs(pose.Position.Y - 0.4f) < 0.03f, $"x={F(pose.Position.X)} y={F(pose.Position.Y)} stop@{stop}");
        // cylinder on cylinder crossed (edge contact), side by side
        var w5 = World();
        w5.AddBody(SoftBodyDefinition.Cylinder(10, 0.3f, 0.3f, 2f, 16, 1f, m), new SoftBodyState(new(0f, 0.3f, 0f), side));
        var across = SoftQuaternion.FromAxisAngle(new SoftVector3(0f, 0f, 1f), SoftMath.HalfPi);   // axis along X
        w5.AddBody(SoftBodyDefinition.Cylinder(11, 0.3f, 0.3f, 2f, 16, 1f, m), new SoftBodyState(new(0f, 0.95f, 0f), across));
        for (int t = 1; t <= 300; t++) w5.Step();
        Check("cylinder-crossed", w5.GetPose(11).Position.Y > 0.8f && w5.GetPose(11).Position.Y < 0.95f, $"y={F(w5.GetPose(11).Position.Y)}");
        // save mid-fall: PHYSOFT2, continues bit for bit
        var w6 = World();
        w6.AddBody(SoftBodyDefinition.Cylinder(10, 0.5f, 0.5f, 1f, 8, 1f, m), new SoftBodyState(new(0f, 2f, 0f), SoftQuaternion.FromAxisAngle(new SoftVector3(0f, 0f, 1f), 0.4f)));
        for (int t = 1; t <= 20; t++) w6.Step();
        byte[] save = w6.Save();
        var w7 = SoftWorld.Load(save);
        bool same = w7.Save().AsSpan().SequenceEqual(save);
        for (int t = 0; t < 120; t++) { w6.Step(); w7.Step(); same &= w6.Save().AsSpan().SequenceEqual(w7.Save()); }
        Check("cylinder-save", save.AsSpan(0, 8).SequenceEqual(SoftSave.MagicFilters) && same);
        // the prism's moments approach the round cylinder's as the sides grow (1/2 m r^2 about the axis)
        SoftHull.CylinderMass(1f, 0.5f, 1f, 32, out float volume, out float ixz, out float iy);
        float ratio = iy / volume;   // per unit mass
        Check("cylinder-mass", SoftMath.Abs(ratio - 0.5f) < 0.01f && SoftMath.Abs(ixz / volume - (0.25f + 1f / 12f)) < 0.01f, $"Iy/m={F(ratio)} Ix/m={F(ixz / volume)}");
        // a ray hits the side at the face distance
        Span<SoftRayHit> hits = stackalloc SoftRayHit[4];
        int count = w1.Raycast(new(3f, 0.5f, 0f), new(-3f, 0.5f, 0f), hits);
        float expect = (3f - 0.5f) / 6f;   // ring vertex 2 is at (r, y, 0)
        Check("cylinder-ray", count >= 1 && hits[0].Id == 10 && SoftMath.Abs(hits[0].Fraction - expect) < 0.002f, $"f={F(count > 0 ? hits[0].Fraction : -1f)} expect {F(expect)}");
        Expect("cylinder-segments", "SOFT_SHAPE_RANGE", () => World().AddBody(SoftBodyDefinition.Cylinder(10, 0.5f, 0.5f, 1f, 2, 1f, m), SoftBodyState.At(new(0f, 1f, 0f))));
    }

    // J24c: convex polyhedra. Faces of a point set in general position by brute force (every outward triangle).
    internal static int[][] HullFaces(SoftVector3[] p)
    {
        var faces = new List<int[]>();
        for (int i = 0; i < p.Length; i++)
            for (int j = i + 1; j < p.Length; j++)
                for (int k = j + 1; k < p.Length; k++)
                {
                    var n = SoftVector3.Cross(p[j] - p[i], p[k] - p[i]);
                    if (n.LengthSquared() < 1e-12f) continue;
                    bool below = true, above = true;
                    for (int l = 0; l < p.Length; l++)
                    {
                        if (l == i || l == j || l == k) continue;
                        float d = SoftVector3.Dot(n, p[l] - p[i]);
                        below &= d < 1e-7f; above &= d > -1e-7f;
                    }
                    if (below) faces.Add([i, j, k]); else if (above) faces.Add([i, k, j]);
                }
        return [.. faces];
    }

    internal static SoftVector3[] RockPoints(int n, uint seed, SoftVector3 radii)
    {
        var p = new SoftVector3[n];
        for (int i = 0; i < n; i++)
        {
            double R() { seed = seed * 1664525u + 1013904223u; return seed / 4294967296.0; }
            double z = 2 * R() - 1, a = 2 * Math.PI * R(), r = Math.Sqrt(1 - z * z), s = 0.8 + 0.2 * R();
            p[i] = new((float)(radii.X * s * r * Math.Cos(a)), (float)(radii.Y * s * z), (float)(radii.Z * s * r * Math.Sin(a)));
        }
        return p;
    }

    internal static readonly SoftVector3[] CubeV =
    [
        new(-0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, 0.5f, -0.5f), new(-0.5f, 0.5f, -0.5f),
        new(-0.5f, -0.5f, 0.5f), new(0.5f, -0.5f, 0.5f), new(0.5f, 0.5f, 0.5f), new(-0.5f, 0.5f, 0.5f),
    ];
    internal static readonly int[][] CubeF = [[0, 3, 2, 1], [4, 5, 6, 7], [0, 1, 5, 4], [2, 3, 7, 6], [1, 2, 6, 5], [0, 4, 7, 3]];

    private static SoftQuaternion Turn(SoftVector3 from, SoftVector3 to)
    {
        var axis = SoftVector3.Cross(from, to);
        float angle = (float)Math.Acos(Math.Clamp(SoftVector3.Dot(from, to) / (from.Length() * to.Length()), -1f, 1f));
        return axis.LengthSquared() < 1e-12f ? SoftQuaternion.Identity : SoftQuaternion.FromAxisAngle(axis.NormalizeOr(SoftVector3.UnitY), angle);
    }

    // J24c: rolling resistance also stops a ball spinning in place about the normal (before, it spun on and never slept);
    // without resistance it spins on, as before. Spin torque limit 0.05 x 0.2 m x 9.81 N, I = 0.4 m r^2: stops in 0.82 s.
    private static void Spins()
    {
        string F(float v) => v.ToString("R", C);
        foreach (float roll in new[] { 0f, 0.05f })
        {
            var w = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.81f, 0f) }, [new SoftPlane(1, SoftVector3.UnitY, 0f, new SoftMaterial(0.6f, 0f))]);
            w.AddBody(SoftBodyDefinition.Sphere(10, 0.2f, 1f, new SoftMaterial(0.6f, 0f, roll)), new SoftBodyState(new(0f, 0.2f, 0f), SoftQuaternion.Identity, default, new(0f, 5f, 0f)));
            int stop = -1, still = -1;
            for (int t = 1; t <= 320 && stop < 0; t++)
            {
                w.Step();
                if (still < 0 && SoftMath.Abs(w.GetVelocity(10).Angular.Y) < 0.01f) still = t;
                if (w.AwakeBodyCount == 0) stop = t;
            }
            float wy = w.GetVelocity(10).Angular.Y;
            if (roll == 0f) Check("spin-no-resistance-spins-on", stop < 0 && wy > 4.9f, $"wy={F(wy)}");
            else Check("spin-rolling-resistance-stops-sleeps", stop > 0 && still > 0 && SoftMath.Abs(still / 64f - 0.82f) < 0.1f, $"still@{still} ({F(still / 64f)} s) sleep@{stop}");
        }
    }

    private static void Convexes()
    {
        var m = new SoftMaterial(0.5f, 0f);
        SoftWorld World() => new(new SoftWorldSettings { Gravity = new(0f, -9.82f, 0f) }, [new SoftPlane(1, SoftVector3.UnitY, 0f, m)]);
        string F(float v) => v.ToString("R", C);
        bool Near(float a, float b, float tol) => SoftMath.Abs(a - b) < tol;
        // mass properties: a unit cube as quads and as 12 triangles (merged to six faces); an off-centre cube
        var cube = SoftConvexShape.Create(CubeV, CubeF);
        var tri = new List<int[]>();
        foreach (var f in CubeF) { tri.Add([f[0], f[1], f[2]]); tri.Add([f[0], f[2], f[3]]); }
        var cube12 = SoftConvexShape.Create(CubeV, tri);
        var I = cube.UnitInertia;
        Check("convex-cube-mass", Near(cube.Volume, 1f, 1e-5f) && cube.CenterOfMass.Length() < 1e-5f && Near(I.M00, 1f / 6f, 1e-5f) && Near(I.M11, 1f / 6f, 1e-5f)
            && Near(I.M22, 1f / 6f, 1e-5f) && SoftMath.Abs(I.M01) < 1e-6f && cube12.HullFaceCount == 6 && Near(cube12.UnitInertia.M11, 1f / 6f, 1e-5f),
            $"V={F(cube.Volume)} I={F(I.M00)},{F(I.M11)},{F(I.M22)} faces12->{cube12.HullFaceCount}");
        var shifted = CubeV.Select(v => v + new SoftVector3(0.5f, 0.5f, 0.5f)).ToArray();
        var off = SoftConvexShape.Create(shifted, CubeF);
        Check("convex-centre-of-mass", (off.CenterOfMass - new SoftVector3(0.5f, 0.5f, 0.5f)).Length() < 1e-5f && Near(off.UnitInertia.M00, 1f / 6f, 1e-5f), $"com={off.CenterOfMass}");
        // a convex cube falls and rests as a box does
        var wa = World(); var wb = World();
        var q0 = SoftQuaternion.FromAxisAngle(new SoftVector3(0.3f, 1f, 0.2f).NormalizeOr(SoftVector3.UnitY), 0.7f);
        wa.AddBody(SoftBodyDefinition.ConvexHull(10, cube, 1f, m), new SoftBodyState(new(0f, 2f, 0f), q0));
        wb.AddBody(SoftBodyDefinition.Box(10, new(0.5f, 0.5f, 0.5f), 1f, m), new SoftBodyState(new(0f, 2f, 0f), q0));
        for (int t = 1; t <= 300; t++) { wa.Step(); wb.Step(); }
        Check("convex-cube-like-box", Near(wa.GetPose(10).Position.Y, 0.5f, 0.02f) && Near(wb.GetPose(10).Position.Y, 0.5f, 0.02f) && wa.AwakeBodyCount == 0,
            $"convex y={F(wa.GetPose(10).Position.Y)} box y={F(wb.GetPose(10).Position.Y)} awake={wa.AwakeBodyCount}");
        // a tetrahedron and an octahedron rest on a face; three octahedra stack; a box, a sphere and a cylinder on top
        float a = 0.4f;
        SoftVector3[] tv = [new(a, a, a), new(-a, -a, a), new(-a, a, -a), new(a, -a, -a)];
        var tet = SoftConvexShape.Create(tv, HullFaces(tv));
        float r = 0.4f;
        SoftVector3[] ov = [new(r, 0f, 0f), new(-r, 0f, 0f), new(0f, r, 0f), new(0f, -r, 0f), new(0f, 0f, r), new(0f, 0f, -r)];
        var oct = SoftConvexShape.Create(ov, HullFaces(ov));
        var w1 = World();
        var tetDown = Turn(new SoftVector3(1f, 1f, 1f), new SoftVector3(0f, 1f, 0f));   // the vertex (a,a,a) up: face (-,-,-) down
        w1.AddBody(SoftBodyDefinition.ConvexHull(10, tet, 1f, m), new SoftBodyState(new(-3f, 0.5f, 0f), tetDown));
        var octUp = Turn(new SoftVector3(1f, 1f, 1f), new SoftVector3(0f, 1f, 0f));       // face (+,+,+) up, (-,-,-) down
        float h = r / (float)Math.Sqrt(3);   // centre to face
        for (uint k = 0; k < 3; k++) w1.AddBody(SoftBodyDefinition.ConvexHull(20 + k, oct, 1f, m), new SoftBodyState(new(0f, h + 0.01f + k * (2 * h + 0.01f), 0f), octUp));
        w1.AddBody(SoftBodyDefinition.ConvexHull(30, oct, 1f, m), new SoftBodyState(new(3f, h + 0.01f, 0f), octUp));
        w1.AddBody(SoftBodyDefinition.Box(31, new(0.15f, 0.1f, 0.15f), 0.5f, m), SoftBodyState.At(new(3f, 2 * h + 0.15f, 0f)));
        w1.AddBody(SoftBodyDefinition.ConvexHull(32, oct, 1f, m), new SoftBodyState(new(6f, h + 0.01f, 0f), octUp));
        w1.AddBody(SoftBodyDefinition.Sphere(33, 0.15f, 0.5f, m), SoftBodyState.At(new(6f, 2 * h + 0.3f, 0f)));
        w1.AddBody(SoftBodyDefinition.ConvexHull(34, oct, 1f, m), new SoftBodyState(new(9f, h + 0.01f, 0f), octUp));
        w1.AddBody(SoftBodyDefinition.Cylinder(35, 0.12f, 0.12f, 0.3f, 12, 0.5f, m), SoftBodyState.At(new(9f, 2 * h + 0.2f, 0f)));
        int asleep = -1;
        for (int t = 1; t <= 600 && asleep < 0; t++) { w1.Step(); if (w1.AwakeBodyCount == 0) asleep = t; }
        float tetIn = a / (float)Math.Sqrt(3);
        Check("convex-tetra-rest", Near(w1.GetPose(10).Position.Y, tetIn, 0.02f), $"y={F(w1.GetPose(10).Position.Y)} expect {F(tetIn)}");
        float top = w1.GetPose(22).Position.Y;
        Check("convex-octa-stack", Near(top, 5 * h, 0.03f) && SoftMath.Abs(w1.GetPose(22).Position.X) < 0.02f && asleep > 0, $"top={F(top)} expect {F(5 * h)} asleep@{asleep}");
        Check("convex-box-on-top", Near(w1.GetPose(31).Position.Y, 2 * h + 0.1f, 0.02f), $"y={F(w1.GetPose(31).Position.Y)}");
        Check("convex-sphere-on-top", Near(w1.GetPose(33).Position.Y, 2 * h + 0.15f, 0.02f) || SoftMath.Abs(w1.GetPose(33).Position.X - 6f) > 0.2f,
            $"y={F(w1.GetPose(33).Position.Y)} x={F(w1.GetPose(33).Position.X)}");
        Check("convex-cylinder-on-top", Near(w1.GetPose(35).Position.Y, 2 * h + 0.15f, 0.02f), $"y={F(w1.GetPose(35).Position.Y)}");
        // a rock (ConvexGeometry-like hull of 24 points) thrown spinning: it rolls, stops, and lies on the plane
        var rp = RockPoints(24, 7u, new(0.5f, 0.35f, 0.4f));
        var rock = SoftConvexShape.Create(rp, HullFaces(rp));
        var w2 = World();
        w2.AddBody(SoftBodyDefinition.ConvexHull(10, rock, 2f, new SoftMaterial(0.7f, 0f)), new SoftBodyState(new(0f, 1f, 0f), q0, new(4f, 0f, 0f), new(0f, 1f, -8f)));
        float maxX = 0f; int stop = -1;
        for (int t = 1; t <= 1800 && stop < 0; t++) { w2.Step(); maxX = SoftMath.Max(maxX, w2.GetPose(10).Position.X); if (w2.AwakeBodyCount == 0) stop = t; }
        var pose = w2.GetPose(10);
        var rot = SoftMatrix3.FromRotation(pose.Rotation);
        float low = 3.4e38f;
        for (int i = 0; i < rp.Length; i++) low = SoftMath.Min(low, (pose.Position + rot.Transform(rp[i] - rock.CenterOfMass)).Y);
        Check("convex-rock-roll-stop", maxX > 1f && stop > 0 && SoftMath.Abs(low) < 0.02f, $"faces={rock.FaceCount}->{rock.HullFaceCount} x={F(pose.Position.X)} low={F(low)} stop@{stop}");
        // rocks on rocks
        var w3 = World();
        for (uint k = 0; k < 6; k++)
            w3.AddBody(SoftBodyDefinition.ConvexHull(10 + k, rock, 1f, m), new SoftBodyState(new(0.1f * (k % 2), 0.5f + 0.8f * k, 0.05f * k), SoftQuaternion.FromAxisAngle(SoftVector3.UnitY, 0.9f * k)));
        int asleep3 = -1;
        for (int t = 1; t <= 1200 && asleep3 < 0; t++) { w3.Step(); if (w3.AwakeBodyCount == 0) asleep3 = t; }
        float minY = 3.4e38f;
        for (uint k = 0; k < 6; k++) minY = SoftMath.Min(minY, w3.GetPose(10 + k).Position.Y);
        Check("convex-rock-pile", asleep3 > 0 && minY > 0.1f, $"asleep@{asleep3} minY={F(minY)}");
        // save mid-fall: PHYSOFT3, continues bit for bit
        var w6 = World();
        w6.AddBody(SoftBodyDefinition.ConvexHull(10, rock, 1f, m), new SoftBodyState(new(0f, 1f, 0f), q0));
        w6.AddBody(SoftBodyDefinition.ConvexHull(11, oct, 1f, m), new SoftBodyState(new(0.2f, 2f, 0f), q0));
        for (int t = 1; t <= 25; t++) w6.Step();
        byte[] save = w6.Save();
        var w7 = SoftWorld.Load(save);
        bool same = w7.Save().AsSpan().SequenceEqual(save);
        for (int t = 0; t < 150; t++) { w6.Step(); w7.Step(); same &= w6.Save().AsSpan().SequenceEqual(w7.Save()); }
        Check("convex-save", save.AsSpan(0, 8).SequenceEqual(SoftSave.MagicConvex) && same);
        // PHYSOFT3 has a contract of its own; a convex save of the s6 contract stops by default and continues with the option
        var olderConvex = (byte[])save.Clone();
        SoftSave.ContractFingerprint().CopyTo(olderConvex, 8);
        Expect("convex-contract-older-default", "SOFT_SAVE_CONTRACT", () => SoftWorld.Load(olderConvex));
        Check("convex-contract-older-continue", SoftWorld.Load(olderConvex, SoftLoadOptions.ContinueOlderContract) is var oc
            && oc.LoadedContract == SoftSave.ContractId && oc.Save().AsSpan().SequenceEqual(save) && SoftWorld.Load(save).LoadedContract == SoftSave.ConvexContractId);
        // J24d: the J24c-fix contract (convex2) too; a cylinder world (PHYSOFT2) takes the hull contract, a box world keeps s6
        var convex2 = (byte[])save.Clone();
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(SoftSave.OlderConvexContractIds[0])).CopyTo(convex2, 8);
        Expect("convex-contract-convex2-default", "SOFT_SAVE_CONTRACT", () => SoftWorld.Load(convex2));
        Check("convex-contract-convex2-continue", SoftWorld.Load(convex2, SoftLoadOptions.ContinueOlderContract).LoadedContract == SoftSave.OlderConvexContractIds[0]);
        var wc = World();
        wc.AddBody(SoftBodyDefinition.Cylinder(10, 0.3f, 0.3f, 0.5f, 12, 1f, m), SoftBodyState.At(new(0f, 1f, 0f)));
        byte[] cylSave = wc.Save();
        var cylOlder = (byte[])cylSave.Clone();
        SoftSave.ContractFingerprint().CopyTo(cylOlder, 8);
        var wbox = World();
        wbox.AddBody(SoftBodyDefinition.Box(10, new(0.3f, 0.3f, 0.3f), 1f, m), SoftBodyState.At(new(0f, 1f, 0f)));
        Check("cylinder-contract-hull", cylSave.AsSpan(0, 8).SequenceEqual(SoftSave.MagicFilters) && SoftWorld.Load(cylSave).LoadedContract == SoftSave.ConvexContractId
            && SoftWorld.Load(wbox.Save()).LoadedContract == SoftSave.ContractId);
        Expect("cylinder-contract-older-default", "SOFT_SAVE_CONTRACT", () => SoftWorld.Load(cylOlder));
        Check("cylinder-contract-older-continue", SoftWorld.Load(cylOlder, SoftLoadOptions.ContinueOlderContract).LoadedContract == SoftSave.ContractId);
        // a ray hits the cube's face
        var w8 = World();
        w8.AddBody(SoftBodyDefinition.ConvexHull(10, cube, 1f, m) with { IsStatic = true }, SoftBodyState.At(new(0f, 0.5f, 0f)));
        Span<SoftRayHit> hits = stackalloc SoftRayHit[4];
        int count = w8.Raycast(new(3f, 0.5f, 0f), new(-3f, 0.5f, 0f), hits);
        Check("convex-ray", count >= 1 && hits[0].Id == 10 && Near(hits[0].Fraction, 2.5f / 6f, 0.001f) && Near(hits[0].Normal.X, 1f, 1e-4f), $"f={F(count > 0 ? hits[0].Fraction : -1f)}");
        // the input checks
        Expect("convex-vertex-count", "SOFT_CONVEX_VERTEX_COUNT", () => SoftConvexShape.Create(tv.AsSpan(0, 3), [[0, 1, 2], [0, 2, 1]]));
        Expect("convex-face-index", "SOFT_CONVEX_FACE", () => SoftConvexShape.Create(CubeV, [.. CubeF[..5], [0, 4, 7, 9]]));
        Expect("convex-not-closed", "SOFT_CONVEX_NOT_CLOSED", () => SoftConvexShape.Create(CubeV, CubeF[..5]));
        Expect("convex-winding", "SOFT_CONVEX_WINDING", () => SoftConvexShape.Create(CubeV, CubeF.Select(f => f.Reverse().ToArray()).ToArray()));
        var bent = (SoftVector3[])CubeV.Clone(); bent[6] = new(0.5f, 0.7f, 0.5f);
        Expect("convex-not-planar", "SOFT_CONVEX_NOT_PLANAR", () => SoftConvexShape.Create(bent, CubeF));
        SoftVector3[] dent = [.. CubeV, new(0f, 0.3f, 0f)];   // the top face as four triangles around a vertex pushed in
        int[][] dentF = [CubeF[0], CubeF[1], CubeF[2], CubeF[4], CubeF[5], [3, 7, 8], [7, 6, 8], [6, 2, 8], [2, 3, 8]];
        Expect("convex-not-convex", "SOFT_CONVEX_NOT_CONVEX", () => SoftConvexShape.Create(dent, dentF));
        Expect("convex-too-many", "SOFT_CONVEX_VERTEX_COUNT", () => SoftConvexShape.Create(RockPoints(65, 3u, new(1f, 1f, 1f)), CubeF));
        Expect("convex-kind-without-shape", "SOFT_SHAPE_RANGE", () => World().AddBody(new SoftBodyDefinition(10, SoftShapeKind.Convex, new(0.5f, 0.5f, 0.5f), 1f, m), SoftBodyState.At(new(0f, 1f, 0f))));
    }

    // J24c fix: hulls against boxes and each other. The table of the box edges named wrong faces, left two edges out and had
    // two twice: pairs were dropped as separated while deep in contact, and (rarely) touched while apart.
    private static void ConvexPairs()
    {
        var m = new SoftMaterial(0.5f, 0f);
        // a frustum (dressed stone), a wedge, a rock, and the cube
        SoftVector3[] fv = [new(-.5f, -.4f, -.5f), new(.5f, -.4f, -.5f), new(.35f, .4f, -.3f), new(-.35f, .4f, -.3f), new(-.5f, -.4f, .5f), new(.5f, -.4f, .5f), new(.35f, .4f, .3f), new(-.35f, .4f, .3f)];
        SoftVector3[] wv = [new(-.5f, -.4f, -.5f), new(.5f, -.4f, -.5f), new(.5f, -.4f, .5f), new(-.5f, -.4f, .5f), new(-.5f, .4f, -.5f), new(.5f, .4f, -.5f)];
        int[][] wf = [[0, 1, 2, 3], [0, 4, 5, 1], [3, 2, 5, 4], [0, 3, 4], [1, 5, 2]];
        var rp = RockPoints(24, 7u, new(0.5f, 0.35f, 0.4f));
        (string Name, SoftVector3[] V, int[][] F)[] shapes = [("frustum", fv, CubeF), ("wedge", wv, wf), ("rock", rp, HullFaces(rp)), ("cube", CubeV, CubeF)];
        var made = shapes.Select(s => SoftConvexShape.Create(s.V, s.F)).ToArray();

        // Drops: every shape at 32 yaws on a wide and a narrow static box, a static cylinder and a static frustum, and a box on
        // each static shape; the falling body has the lower or the higher id. Nothing may fall through.
        int drops = 0, fell = 0; string first = "";
        void Drop(string name, SoftBodyDefinition ground, SoftVector3 at, SoftBodyDefinition body, int q, bool low)
        {
            var w = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.82f, 0f) });
            w.AddBody(ground with { Id = low ? 20u : 10u }, SoftBodyState.At(at));
            uint id = low ? 10u : 20u;
            w.AddBody(body with { Id = id }, new SoftBodyState(new(0f, 1f, 0f), SoftQuaternion.FromAxisAngle(SoftVector3.UnitY, q * 0.1f)));
            // Until it has landed (1 m takes 29 ticks): below the ground's top means it went through.
            for (int t = 1; t <= 60; t++) w.Step();
            drops++;
            if (w.GetPose(id).Position.Y < 0.05f) { fell++; if (first == "") first = $" first: {name} yaw {q} low {low}"; }
        }
        for (int q = 0; q < 32; q++)
            foreach (bool low in new[] { false, true })
            {
                for (int k = 0; k < made.Length; k++)
                {
                    var body = SoftBodyDefinition.ConvexHull(1, made[k], 2f, m);
                    Drop(shapes[k].Name + " on wide box", SoftBodyDefinition.StaticBox(1, new(20f, 0.5f, 20f), m), new(0f, -0.5f, 0f), body, q, low);
                    Drop(shapes[k].Name + " on box", SoftBodyDefinition.StaticBox(1, new(1f, 0.5f, 1f), m), new(0f, -0.5f, 0f), body, q, low);
                    Drop(shapes[k].Name + " on cylinder", SoftBodyDefinition.Cylinder(1, 1f, 1f, 1f, 16, 0f, m) with { IsStatic = true }, new(0f, -0.5f, 0f), body, q, low);
                    Drop(shapes[k].Name + " on frustum", SoftBodyDefinition.ConvexHull(1, made[0], 0f, m) with { IsStatic = true }, new(0f, -0.4f + made[0].CenterOfMass.Y, 0f), body, q, low);
                }
                Drop("box on frustum", SoftBodyDefinition.ConvexHull(1, made[0], 0f, m) with { IsStatic = true }, new(0f, -0.4f + made[0].CenterOfMass.Y, 0f), SoftBodyDefinition.Box(1, new(0.5f, 0.4f, 0.5f), 2f, m), q, low);
                Drop("box on cube", SoftBodyDefinition.ConvexHull(1, made[3], 0f, m) with { IsStatic = true }, new(0f, -0.5f, 0f), SoftBodyDefinition.Box(1, new(0.5f, 0.4f, 0.5f), 2f, m), q, low);
            }
        Check("convex-no-fall-through", fell == 0, $"fell {fell}/{drops}{first}");

        // Sensor pairs against all separating axes (every face normal and every edge cross product): the same answer wherever
        // the shapes are more than 2 mm apart or inside each other. Yaw only (parallel faces), slightly tilted, and any rotation.
        uint seed = 11u;
        float R() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / 16777216f; }
        int poses = 0, wrong = 0, touching = 0; string firstWrong = "";
        var pairs = new SoftTouchingPair[4];
        for (int t = 0; t < 6000; t++)
        {
            int ka = t % (made.Length + 1), kb = (t / 5) % made.Length;   // A: a box of any size, or a hull
            SoftVector3 half = t % 2 == 0 ? new(20f, 0.5f, 20f) : new(0.2f + R(), 0.2f + R(), 0.2f + R());
            var va = ka == made.Length ? CubeV.Select(v => new SoftVector3(2f * v.X * half.X, 2f * v.Y * half.Y, 2f * v.Z * half.Z)).ToArray()
                : shapes[ka].V.Select(v => v - made[ka].CenterOfMass).ToArray();
            var fa = ka == made.Length ? CubeF : shapes[ka].F;
            var vb = shapes[kb].V.Select(v => v - made[kb].CenterOfMass).ToArray();
            var axis = (t % 3) switch
            {
                0 => SoftVector3.UnitY,
                1 => new SoftVector3(2e-4f * (R() - 0.5f), 1f, 2e-4f * (R() - 0.5f)).NormalizeOr(SoftVector3.UnitY),
                _ => new SoftVector3(R() - 0.5f, R() - 0.5f, R() - 0.5f).NormalizeOr(SoftVector3.UnitY),
            };
            var rot = SoftQuaternion.FromAxisAngle(axis, 6f * R());
            var at = new SoftVector3(2f * R() - 1f, 2.4f * R() - 1.2f, 2f * R() - 1f);
            var mr = SoftMatrix3.FromRotation(rot);
            float sep = Separation(va, fa, vb.Select(v => at + mr.Transform(v)).ToArray(), shapes[kb].F);
            if (SoftMath.Abs(sep) < 0.002f) continue;
            var w = new SoftWorld(new SoftWorldSettings { Gravity = default });
            var da = ka == made.Length ? SoftBodyDefinition.StaticBox(10, half, m) : SoftBodyDefinition.ConvexHull(10, made[ka], 0f, m) with { IsStatic = true };
            w.AddBody(da with { IsSensor = true }, SoftBodyState.At(default));
            w.AddBody(SoftBodyDefinition.ConvexHull(t % 4 < 2 ? 5u : 20u, made[kb], 1f, m), new SoftBodyState(at, rot));
            w.Step();
            bool touch = w.CopyTouchingPairs(pairs) > 0;
            poses++; if (sep < 0f) touching++;
            if (touch != sep < 0f) { wrong++; if (firstWrong == "") firstWrong = $" first: pose {t} A {(ka == made.Length ? "box" : shapes[ka].Name)} B {shapes[kb].Name} separation {sep.ToString("R", C)}"; }
        }
        Check("convex-sensor-all-axes", wrong == 0 && touching > 1000 && poses - touching > 1000, $"wrong {wrong}/{poses} (overlapping {touching}){firstWrong}");
    }

    // J24d: heaps of 40 rocks (hulls of 24 points) and of 40 dressed stones fall asleep. Before J24d the contact reduction
    // dropped loaded points and the hull pairs swapped near-tied faces and axes every few ticks: 11 of the rocks never slept.
    private static void ConvexPileSleeps()
    {
        foreach (string kind in new[] { "rock", "frustum" })
        {
            var w = Pile.Build(kind, 40, out _);
            int asleep = 0;
            for (int t = 1; t <= 900 && asleep == 0; t++) { w.Step(); if (w.AwakeBodyCount == 0) asleep = t; }
            Check($"convex-pile-sleeps-{kind}", asleep > 0, $"all 40 asleep at tick {(asleep > 0 ? asleep.ToString(C) : "never (awake " + w.AwakeBodyCount.ToString(C) + " at 900)")}");
        }
    }

    // The largest separation over every face normal and edge cross product of two convex solids (below zero: they overlap).
    private static float Separation(SoftVector3[] a, int[][] fa, SoftVector3[] b, int[][] fb)
    {
        float best = -3.4e38f;
        void Axis(SoftVector3 n)
        {
            float l2 = n.LengthSquared();
            if (!(l2 > 1e-10f)) return;
            n = n * (1f / SoftMath.Sqrt(l2));
            float minA = 3.4e38f, maxA = -3.4e38f, minB = 3.4e38f, maxB = -3.4e38f;
            foreach (var v in a) { float d = SoftVector3.Dot(n, v); minA = SoftMath.Min(minA, d); maxA = SoftMath.Max(maxA, d); }
            foreach (var v in b) { float d = SoftVector3.Dot(n, v); minB = SoftMath.Min(minB, d); maxB = SoftMath.Max(maxB, d); }
            best = SoftMath.Max(best, SoftMath.Max(minB - maxA, minA - maxB));
        }
        static List<SoftVector3> Edges(SoftVector3[] v, int[][] f)
        {
            var e = new List<SoftVector3>();
            foreach (var face in f)
                for (int k = 0; k < face.Length; k++)
                {
                    int i = face[k], j = face[(k + 1) % face.Length];
                    if (i < j) e.Add((v[j] - v[i]).NormalizeOr(default));
                }
            return e;
        }
        foreach (var f in fa) Axis(SoftVector3.Cross(a[f[1]] - a[f[0]], a[f[2]] - a[f[0]]));
        foreach (var f in fb) Axis(SoftVector3.Cross(b[f[1]] - b[f[0]], b[f[2]] - b[f[0]]));
        var eb = Edges(b, fb);
        foreach (var x in Edges(a, fa)) foreach (var y in eb) Axis(SoftVector3.Cross(x, y));
        return best;
    }

    // J24b: collision filters, sensors, PHYSOFT2 saves.
    private static void FiltersSensors()
    {
        var m = SoftMaterial.Default;
        SoftWorld Make()
        {
            var w = Small();
            w.AddBody(SoftBodyDefinition.Box(10, new(0.5f, 0.5f, 0.5f), 1f, m) with { FilterGroup = 2, FilterMask = 1 }, SoftBodyState.At(new(0f, 0.5f, 0f)));
            w.AddBody(SoftBodyDefinition.Box(11, new(0.5f, 0.5f, 0.5f), 1f, m) with { FilterGroup = 2, FilterMask = 1 }, SoftBodyState.At(new(0f, 2.5f, 0f)));
            w.AddBody(SoftBodyDefinition.StaticBox(12, new(1f, 1f, 1f), m) with { IsSensor = true }, SoftBodyState.At(new(4f, 2f, 0f)));
            w.AddBody(SoftBodyDefinition.Sphere(13, 0.5f, 1f, m), SoftBodyState.At(new(4f, 5f, 0f)));
            w.AddBody(SoftBodyDefinition.Sphere(14, 0.5f, 1f, m), SoftBodyState.At(new(8f, 5f, 0f)));
            return w;
        }
        var a = Make();
        Span<SoftTouchingPair> pairs = stackalloc SoftTouchingPair[16];
        int sensorTicks = 0;
        bool sameFall = true;
        for (int t = 1; t <= 120; t++)
        {
            a.Step();
            int n = a.CopyTouchingPairs(pairs);
            for (int i = 0; i < n; i++)
                if (pairs[i].IdA == 12 || pairs[i].IdB == 12) sensorTicks++;
            sameFall &= a.GetPose(13).Position.Y == a.GetPose(14).Position.Y;   // through the sensor as without it
        }
        Check("filter-pass-through", SoftMath.Abs(a.GetPose(11).Position.Y - 0.5f) < 0.02f && SoftMath.Abs(a.GetPose(10).Position.Y - 0.5f) < 0.02f,
            $"y10={a.GetPose(10).Position.Y.ToString("R", C)} y11={a.GetPose(11).Position.Y.ToString("R", C)}");
        Check("sensor-no-push", sameFall && SoftMath.Abs(a.GetPose(13).Position.Y - 0.5f) < 0.02f, $"y13={a.GetPose(13).Position.Y.ToString("R", C)}");
        Check("sensor-touching", sensorTicks > 5, $"ticks={sensorTicks}");
        // PHYSOFT2: a save mid-fall continues with the same bytes; a world without filters still writes PHYSOFT1
        var b = Make();
        for (int t = 1; t <= 30; t++) b.Step();
        byte[] save = b.Save();
        var c = SoftWorld.Load(save);
        bool same = c.Save().AsSpan().SequenceEqual(save);
        for (int t = 31; t <= 90; t++) { b.Step(); c.Step(); same &= b.Save().AsSpan().SequenceEqual(c.Save()); }
        Check("save-v2", save.AsSpan(0, 8).SequenceEqual(SoftSave.MagicFilters) && same);
        var plain = Small();
        plain.AddBody(SoftBodyDefinition.Box(10, new(0.5f, 0.5f, 0.5f), 1f, m), SoftBodyState.At(new(0f, 0.5f, 0f)));
        Check("save-v1-without-filters", plain.Save().AsSpan(0, 8).SequenceEqual(SoftSave.Magic));
        // a filter change takes effect from the next tick and wakes the body
        var d = Make();
        d.SetCollision(1, 1u, 1u, false);   // the plane: group 1, mask 1 (no longer meets group 2)
        for (int t = 1; t <= 30; t++) d.Step();
        Check("plane-filter-change", d.GetPose(10).Position.Y < 0f && d.GetCollision(1) == (1u, 1u, false), $"y10={d.GetPose(10).Position.Y.ToString("R", C)}");
    }

    private static void SimdScalar()
    {
        var s1 = Scene.Create("P2"); var s2 = Scene.Create("P2");
        var a = s1.CreateWorld(); var b = s2.CreateWorld();
        a.SimdMode = SoftSimdMode.Vector128; b.SimdMode = SoftSimdMode.Scalar;
        bool same = true;
        for (int t = 1; t <= 120; t++)
        {
            s1.Births(a, t); s2.Births(b, t);
            a.Step(); b.Step();
            same &= a.Save().AsSpan().SequenceEqual(b.Save());
        }
        Check("simd-scalar-120", same);
    }
}
