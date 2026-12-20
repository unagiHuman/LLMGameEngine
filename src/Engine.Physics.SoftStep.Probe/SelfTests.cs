using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

/// <summary>Number rules, entry diagnostics, all-or-nothing ticks and Save/Load checks.</summary>
internal static class SelfTests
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
        var bad = (byte[])save.Clone();
        // First body's position x (after header 8+32+64+9 (S3 sleep settings)+8+4+28 and body id/kind/static 6 + 10 floats).
        int offset = 8 + 32 + 64 + 9 + 8 + 4 + 28 + 4 + 6 + SoftBodyColumnsPx * 4;
        BitConverter.GetBytes(float.NaN).CopyTo(bad, offset);
        Expect("invalid", "SOFT_SAVE_INVALID", () => SoftWorld.Load(bad));
    }

    private const int SoftBodyColumnsPx = 10;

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
