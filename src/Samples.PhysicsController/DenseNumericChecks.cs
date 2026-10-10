using System.Numerics;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsController;

// Independent exact-integer oracles for quantization, division and nearest integer roots.
internal static class DenseNumericChecks
{
    internal static int Run(string output)
    {
        if (Path.Exists(output)) throw new ArgumentException("new output required");
        Directory.CreateDirectory(output);
        int products = 0, divisions = 0, vectors = 0, matrices = 0, roots = 0, projections = 0, expectedOverflows = 0;
        string? failure = null;
        try
        {
            long s = Fix64.Scale;
            long[] edges = [long.MinValue, long.MinValue + 1, long.MaxValue, long.MaxValue - 1,
                -s - 1, -s, -s + 1, -s / 2, -3, -2, -1, 0, 1, 2, 3, s / 2, s - 1, s, s + 1];
            foreach (long a in edges) foreach (long b in edges)
            {
                Verify(() => Fix64.FromRaw(a) * Fix64.FromRaw(b), () => Round((BigInteger)a * b), ref expectedOverflows); products++;
                if (b != 0)
                { Verify(() => Fix64.FromRaw(a) / Fix64.FromRaw(b), () => b < 0 ? Ratio(-(BigInteger)a * s, -(BigInteger)b) : Ratio((BigInteger)a * s, b), ref expectedOverflows); divisions++; }
            }
            try { _ = Fix64.Zero / Fix64.Zero; throw new InvalidOperationException("Zero denominator accepted"); } catch (DivideByZeroException) { }
            // UInt64 numerator eligibility, signed-result bounds, and exact
            // halfway ratios on each side of even/odd quotient rounding.
            long[] smallDivisionNumerators = [-(long)uint.MaxValue - 1, -(long)uint.MaxValue,
                -(long)uint.MaxValue + 1, -s / 2 - 1, -s / 2, -s / 2 + 1, -5, -3, -1,
                1, 3, 5, s / 2 - 1, s / 2, s / 2 + 1,
                (long)uint.MaxValue - 1, uint.MaxValue, (long)uint.MaxValue + 1];
            long[] smallDivisionDenominators = [long.MinValue, long.MinValue + 1, long.MaxValue,
                -2 * s - 1, -2 * s, -2 * s + 1, -s - 1, -s + 1, -3, -2, -1,
                1, 2, 3, s - 1, s + 1, 2 * s - 1, 2 * s, 2 * s + 1];
            foreach (long a in smallDivisionNumerators) foreach (long b in smallDivisionDenominators)
            {
                Verify(() => Fix64.FromRaw(a) / Fix64.FromRaw(b), () => b < 0
                    ? Ratio(-(BigInteger)a * s, -(BigInteger)b) : Ratio((BigInteger)a * s, b), ref expectedOverflows); divisions++;
            }
            // Positive/negative halfway values with both even and odd quotients.
            foreach (long a in new long[] { 1, 3, 5, -1, -3, -5 })
                foreach (long b in new long[] { s / 2 - 1, s / 2, s / 2 + 1 })
                { Verify(() => Fix64.FromRaw(a) * Fix64.FromRaw(b), () => Round((BigInteger)a * b), ref expectedOverflows); products++; }
            ulong seed = 0x41367cb829adf05b;
            long Next() { seed = unchecked(seed * 6364136223846793005 + 1442695040888963407); return unchecked((long)seed); }
            for (int i = 0; i < 512; i++)
            {
                long a = Next(), b = Next();
                Verify(() => Fix64.FromRaw(a) * Fix64.FromRaw(b), () => Round((BigInteger)a * b), ref expectedOverflows); products++;
                long denominator = b == 0 ? 1 : b;
                Verify(() => Fix64.FromRaw(a) / Fix64.FromRaw(denominator), () => denominator < 0
                    ? Ratio(-(BigInteger)a * s, -(BigInteger)denominator) : Ratio((BigInteger)a * s, denominator), ref expectedOverflows); divisions++;
                var x = new PhysicsVector3(Next(), Next(), Next()); var y = new PhysicsVector3(Next(), Next(), Next());
                Verify(() => PhysicsVector3.Dot(x, y), () => Dot(x, y), ref expectedOverflows); vectors++;
            }
            ulong smallSeed = 0x069c05a71d4382eb;
            long SmallNext() { smallSeed = unchecked(smallSeed * 6364136223846793005 + 1442695040888963407); return unchecked((long)smallSeed); }
            for (int i = 0; i < 512; i++)
            {
                long a = unchecked((uint)SmallNext()); if ((SmallNext() & 1) != 0) a = -a;
                long b = SmallNext(); if ((i & 1) != 0) b %= 4 * s; if (b == 0) b = 1;
                Verify(() => Fix64.FromRaw(a) / Fix64.FromRaw(b), () => b < 0
                    ? Ratio(-(BigInteger)a * s, -(BigInteger)b) : Ratio((BigInteger)a * s, b), ref expectedOverflows); divisions++;
            }
            foreach (long a in edges)
            {
                // Cancellation must not hide overflow of an earlier Int128 sum.
                var x = new PhysicsVector3(a, a, a); var y = new PhysicsVector3(a, a, -(a / 2));
                Verify(() => PhysicsVector3.Dot(x, y), () => Dot(x, y), ref expectedOverflows); vectors++;
                var small = new PhysicsVector3(1, 3, 5); var half = new PhysicsVector3(s / 2, -s / 2, a);
                Verify(() => PhysicsVector3.Dot(small, half), () => Dot(small, half), ref expectedOverflows); vectors++;
                foreach (long b in edges) foreach (var axis in new[] { new PhysicsVector3(a, 0, 0), new PhysicsVector3(0, a, 0), new PhysicsVector3(0, 0, a) })
                {
                    var v = new PhysicsVector3(b, b, b);
                    Verify(() => PhysicsVector3.Dot(axis, v), () => Dot(axis, v), ref expectedOverflows); vectors++;
                    Verify(() => PhysicsVector3.Dot(v, axis), () => Dot(v, axis), ref expectedOverflows); vectors++;
                    if (PhysicsVector3.Cross(default, v) != default || PhysicsVector3.Cross(v, default) != default)
                        throw new InvalidOperationException("Zero cross product differs");
                }
            }
            // Inclusive negative Int64 result and positive overflow after nearest-even rounding.
            Verify(() => Fix64.FromRaw(long.MinValue) * Fix64.One, () => long.MinValue, ref expectedOverflows);
            Verify(() => Fix64.FromRaw(long.MaxValue) * Fix64.FromRaw(s + 1), () => Round((BigInteger)long.MaxValue * (s + 1)), ref expectedOverflows);
            UInt128[] radicands = [0, 1, 2, 3, 4, 8, 9, (UInt128)1 << 64,
                (UInt128)long.MaxValue * (UInt128)long.MaxValue, UInt128.MaxValue];
            foreach (var v in radicands)
            { Verify(() => Fix64.FromRaw(PhysicsMath.SqrtNearest(v)), () => Root((BigInteger)v), ref expectedOverflows); roots++; }
            foreach (ulong r in new ulong[] { 1, 2, (1UL << 16) - 1, 1UL << 16, 1UL << 31, uint.MaxValue, 1UL << 32, (ulong)long.MaxValue })
            {
                UInt128 square = (UInt128)r * r;
                foreach (int delta in new[] { -1, 0, 1 })
                {
                    UInt128 v = delta < 0 ? square - 1 : square + (uint)delta;
                    Verify(() => Fix64.FromRaw(PhysicsMath.SqrtNearest(v)), () => Root((BigInteger)v), ref expectedOverflows); roots++;
                    // The exact integer rounding boundary is r^2+r: +1 rounds up.
                    UInt128 threshold = square + r;
                    v = delta < 0 ? threshold - 1 : threshold + (uint)delta;
                    Verify(() => Fix64.FromRaw(PhysicsMath.SqrtNearest(v)), () => Root((BigInteger)v), ref expectedOverflows); roots++;
                    threshold = square - r + 1;
                    v = delta < 0 ? threshold - 1 : threshold + (uint)delta;
                    Verify(() => Fix64.FromRaw(PhysicsMath.SqrtNearest(v)), () => Root((BigInteger)v), ref expectedOverflows); roots++;
                }
            }
            for (int bit = 0; bit < 128; bit++)
            {
                UInt128 power = (UInt128)1 << bit;
                foreach (var v in new UInt128[] { power - 1, power, power + 1 })
                { Verify(() => Fix64.FromRaw(PhysicsMath.SqrtNearest(v)), () => Root((BigInteger)v), ref expectedOverflows); roots++; }
            }
            for (int i = 0; i < 128; i++)
            {
                UInt128 v = ((UInt128)(ulong)Next() << 64) | (ulong)Next();
                Verify(() => Fix64.FromRaw(PhysicsMath.SqrtNearest(v)), () => Root((BigInteger)v), ref expectedOverflows); roots++;
            }
            ulong rootSeed = 0x935c4a163b0d28ef;
            for (int i = 0; i < 128; i++)
            {
                rootSeed = unchecked(rootSeed * 6364136223846793005 + 1442695040888963407);
                UInt128 v = rootSeed;
                Verify(() => Fix64.FromRaw(PhysicsMath.SqrtNearest(v)), () => Root((BigInteger)v), ref expectedOverflows); roots++;
            }
            PhysicsVector3[] normals = [PhysicsVector3.UnitX, PhysicsVector3.UnitY, PhysicsVector3.UnitZ,
                new(s, 64, 0), new(s - 1, 64, 0), new(3037000499, 3037000499, 0)];
            foreach (var n in normals) for (int i = 0; i < 32; i++)
            {
                var t = new PhysicsVector3(Next() % (32 * s), Next() % (32 * s), Next() % (32 * s));
                long normalImpulse = (i + 1) * s / 8, friction = i % 2 == 0 ? 0 : s / 2;
                if (RigidFrictionSolver.ProjectImpulse(t, n, normalImpulse, friction) != Projection(t, n, normalImpulse, friction))
                    throw new InvalidOperationException("Friction projection differs from exact integer oracle");
                projections++;
            }
            PhysicsMatrix3[] transforms = [PhysicsMatrix3.Identity, PhysicsMatrix3.Zero,
                PhysicsMatrix3.Diagonal(s / 2, -s, 3 * s), PhysicsMatrix3.Diagonal(long.MinValue, long.MaxValue, 1),
                new(long.MinValue, long.MinValue, long.MaxValue, 1, 2, 3, 4, 5, 6)];
            foreach (var m in transforms) foreach (long a in edges)
            {
                var v = new PhysicsVector3(a, a / 2, -(a / 3));
                VerifyVector(() => m.Transform(v), () => new(Dot(new(m.M11Raw, m.M12Raw, m.M13Raw), v),
                    Dot(new(m.M21Raw, m.M22Raw, m.M23Raw), v), Dot(new(m.M31Raw, m.M32Raw, m.M33Raw), v)), ref expectedOverflows); matrices++;
                VerifyVector(() => m.Transform(default), () => default, ref expectedOverflows); matrices++;
            }
            if (PhysicsQuaternion.Identity.ToMatrix3() != PhysicsMatrix3.Identity || new PhysicsQuaternion(0, 0, 0, -s).ToMatrix3() != PhysicsMatrix3.Identity)
                throw new InvalidOperationException("Identity quaternion matrix differs");
        }
        catch (Exception e) { failure = e.ToString(); }
        using var writer = new Utf8JsonWriter(File.Create(Path.Combine(output, "report.json")), new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
        writer.WriteNumber("processId", Environment.ProcessId); writer.WriteNumber("productCases", products);
        writer.WriteNumber("divisionCases", divisions); writer.WriteNumber("matrixCases", matrices);
        writer.WriteNumber("vectorCases", vectors); writer.WriteNumber("rootCases", roots);
        writer.WriteNumber("projectionCases", projections); writer.WriteNumber("expectedOverflowCases", expectedOverflows);
        writer.WriteString("oracle", "BigInteger exact products/division, sequential Int128 prefix bounds, signed nearest-even then Int64 bounds; independent square-comparison binary-search floor root plus nearest rounding and exact friction projection");
        writer.WriteString("failure", failure); writer.WriteEndObject();
        return failure is null ? 0 : 1;
    }
    private static long Dot(PhysicsVector3 a, PhysicsVector3 b)
    {
        BigInteger sum = (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw;
        Check128(sum); sum += (BigInteger)a.ZRaw * b.ZRaw; Check128(sum); return Round(sum);
    }
    private static void Check128(BigInteger value)
    { if (value < -(BigInteger.One << 127) || value >= BigInteger.One << 127) throw new OverflowException(); }
    private static long Round(BigInteger value)
        => Ratio(value, Fix64.Scale);
    private static long Ratio(BigInteger value, BigInteger denominator)
    {
        var q = BigInteger.DivRem(BigInteger.Abs(value), denominator, out var r);
        if (2 * r > denominator || 2 * r == denominator && !q.IsEven) q++;
        return checked((long)(value.Sign < 0 ? -q : q));
    }
    private static long Root(BigInteger value)
    {
        if (value.IsZero) return 0;
        BigInteger root = BigInteger.Zero, upper = BigInteger.One << checked((int)((value.GetBitLength() + 1) / 2));
        // Search by exact square comparisons, independently of the runtime's Newton division.
        while (upper - root > 1)
        {
            var middle = (root + upper) >> 1;
            if (middle * middle <= value) root = middle; else upper = middle;
        }
        if (value - root * root > root) root++;
        return checked((long)root);
    }
    private static PhysicsVector3 Projection(PhysicsVector3 t, PhysicsVector3 n, long normal, long friction)
    {
        BigInteger dot = (BigInteger)t.XRaw * n.XRaw + (BigInteger)t.YRaw * n.YRaw + (BigInteger)t.ZRaw * n.ZRaw;
        BigInteger square = (BigInteger)n.XRaw * n.XRaw + (BigInteger)n.YRaw * n.YRaw + (BigInteger)n.ZRaw * n.ZRaw;
        t = new(checked(t.XRaw - Ratio(n.XRaw * dot, square)), checked(t.YRaw - Ratio(n.YRaw * dot, square)), checked(t.ZRaw - Ratio(n.ZRaw * dot, square)));
        long radius = Round((BigInteger)normal * friction);
        long length = Root((BigInteger)t.XRaw * t.XRaw + (BigInteger)t.YRaw * t.YRaw + (BigInteger)t.ZRaw * t.ZRaw);
        return length > radius ? new(Ratio((BigInteger)t.XRaw * radius, length), Ratio((BigInteger)t.YRaw * radius, length), Ratio((BigInteger)t.ZRaw * radius, length)) : t;
    }
    private static void Verify(Func<Fix64> candidate, Func<long> oracle, ref int expectedOverflows)
    {
        long expected;
        try { expected = oracle(); }
        catch (OverflowException)
        {
            try { _ = candidate(); } catch (OverflowException) { expectedOverflows++; return; }
            throw new InvalidOperationException("Required overflow was accepted");
        }
        if (candidate().Raw != expected) throw new InvalidOperationException("Exact quantization differs from integer oracle");
    }
    private static void VerifyVector(Func<PhysicsVector3> candidate, Func<PhysicsVector3> oracle, ref int expectedOverflows)
    {
        PhysicsVector3 expected;
        try { expected = oracle(); }
        catch (OverflowException)
        {
            try { _ = candidate(); } catch (OverflowException) { expectedOverflows++; return; }
            throw new InvalidOperationException("Required transform overflow was accepted");
        }
        if (candidate() != expected) throw new InvalidOperationException("Matrix differs from independent integer oracle");
    }
}
