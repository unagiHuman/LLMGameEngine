using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

internal static partial class Program
{
    private static string Q(PhysicsQuaternion q) => string.Join(',', new[] { q.XRaw, q.YRaw, q.ZRaw, q.WRaw }.Select(I));
    private static long[] Elements(PhysicsMatrix3 m) => [m.M11Raw, m.M12Raw, m.M13Raw, m.M21Raw, m.M22Raw, m.M23Raw, m.M31Raw, m.M32Raw, m.M33Raw];
    private static string M(PhysicsMatrix3 m) => string.Join(',', Elements(m).Select(I));
    private static long SumOracle(params BigInteger[] products)
    {
        BigInteger sum = products[0];
        foreach (var product in products.Skip(1)) { sum += product; Bounded128(sum); }
        return Quantize(sum);
    }
    private static PhysicsQuaternion HamiltonOracle(PhysicsQuaternion a, PhysicsQuaternion b) => new(
        SumOracle((BigInteger)a.WRaw * b.XRaw, (BigInteger)a.XRaw * b.WRaw, (BigInteger)a.YRaw * b.ZRaw, -(BigInteger)a.ZRaw * b.YRaw),
        SumOracle((BigInteger)a.WRaw * b.YRaw, -(BigInteger)a.XRaw * b.ZRaw, (BigInteger)a.YRaw * b.WRaw, (BigInteger)a.ZRaw * b.XRaw),
        SumOracle((BigInteger)a.WRaw * b.ZRaw, (BigInteger)a.XRaw * b.YRaw, -(BigInteger)a.YRaw * b.XRaw, (BigInteger)a.ZRaw * b.WRaw),
        SumOracle((BigInteger)a.WRaw * b.WRaw, -(BigInteger)a.XRaw * b.XRaw, -(BigInteger)a.YRaw * b.YRaw, -(BigInteger)a.ZRaw * b.ZRaw));
    private static PhysicsQuaternion NormalizeOracle(PhysicsQuaternion q)
    {
        long[] raw = [q.XRaw, q.YRaw, q.ZRaw, q.WRaw];
        if (raw.Contains(long.MinValue)) throw new OverflowException();
        long maximum = raw.Max(Math.Abs);
        if (maximum == 0) return default;
        long[] rescaled = raw.Select(x => QuantizeRational((BigInteger)x * S, maximum)).ToArray();
        long length = IntegerSqrt(rescaled.Aggregate(BigInteger.Zero, (sum, x) => sum + (BigInteger)x * x));
        long[] normal = rescaled.Select(x => QuantizeRational((BigInteger)x * S, length)).ToArray();
        return new(normal[0], normal[1], normal[2], normal[3]);
    }
    private static PhysicsMatrix3 MatrixOracle(PhysicsQuaternion q)
    {
        BigInteger x = q.XRaw, y = q.YRaw, z = q.ZRaw, w = q.WRaw, one = (BigInteger)S * S;
        return new(Quantize(one - 2 * (y * y + z * z)), Quantize(2 * (x * y - z * w)), Quantize(2 * (x * z + y * w)),
            Quantize(2 * (x * y + z * w)), Quantize(one - 2 * (x * x + z * z)), Quantize(2 * (y * z - x * w)),
            Quantize(2 * (x * z - y * w)), Quantize(2 * (y * z + x * w)), Quantize(one - 2 * (x * x + y * y)));
    }
    private static PhysicsMatrix3 MatrixProductOracle(PhysicsMatrix3 a, PhysicsMatrix3 b)
    {
        var left = Elements(a); var right = Elements(b); var c = new long[9];
        for (int row = 0; row < 3; row++) for (int column = 0; column < 3; column++)
            c[row * 3 + column] = SumOracle((BigInteger)left[row * 3] * right[column], (BigInteger)left[row * 3 + 1] * right[column + 3], (BigInteger)left[row * 3 + 2] * right[column + 6]);
        return new(c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8]);
    }
    private static PhysicsVector3 MatrixVectorOracle(PhysicsMatrix3 a, PhysicsVector3 b)
    {
        var v = Elements(a);
        return new(SumOracle((BigInteger)v[0] * b.XRaw, (BigInteger)v[1] * b.YRaw, (BigInteger)v[2] * b.ZRaw),
            SumOracle((BigInteger)v[3] * b.XRaw, (BigInteger)v[4] * b.YRaw, (BigInteger)v[5] * b.ZRaw),
            SumOracle((BigInteger)v[6] * b.XRaw, (BigInteger)v[7] * b.YRaw, (BigInteger)v[8] * b.ZRaw));
    }
    private static PhysicsVector3 InertiaOracle(RigidBodyDefinition d)
    {
        long x = Quantize((BigInteger)d.Dimensions.XRaw * d.Dimensions.XRaw);
        if (d.Shape == RigidShape.Sphere)
        {
            long mr2 = Quantize((BigInteger)d.MassRaw * x);
            long i = Quantize((BigInteger)mr2 * QuantizeRational((BigInteger)2 * S, 5));
            return new(i, i, i);
        }
        long y = Quantize((BigInteger)d.Dimensions.YRaw * d.Dimensions.YRaw), z = Quantize((BigInteger)d.Dimensions.ZRaw * d.Dimensions.ZRaw);
        return new(QuantizeRational((BigInteger)Quantize((BigInteger)d.MassRaw * (y + z)), 3),
            QuantizeRational((BigInteger)Quantize((BigInteger)d.MassRaw * (x + z)), 3),
            QuantizeRational((BigInteger)Quantize((BigInteger)d.MassRaw * (x + y)), 3));
    }
    private static PhysicsVector3 InverseOracle(RigidBodyDefinition d)
    {
        var v = InertiaOracle(d); return new(QuantizeRational((BigInteger)S * S, v.XRaw), QuantizeRational((BigInteger)S * S, v.YRaw), QuantizeRational((BigInteger)S * S, v.ZRaw));
    }
    private static PhysicsVector3 OmegaOracle(FreeRigidBody b)
    {
        var inverse = InverseOracle(b.Definition);
        if (b.Definition.Shape == RigidShape.Sphere) return new(Quantize((BigInteger)b.AngularMomentum.XRaw * inverse.XRaw), Quantize((BigInteger)b.AngularMomentum.YRaw * inverse.XRaw), Quantize((BigInteger)b.AngularMomentum.ZRaw * inverse.XRaw));
        var r = MatrixOracle(b.Orientation); var e = Elements(r);
        var transpose = new PhysicsMatrix3(e[0], e[3], e[6], e[1], e[4], e[7], e[2], e[5], e[8]);
        var local = MatrixVectorOracle(transpose, b.AngularMomentum);
        var scaled = new PhysicsVector3(Quantize((BigInteger)local.XRaw * inverse.XRaw), Quantize((BigInteger)local.YRaw * inverse.YRaw), Quantize((BigInteger)local.ZRaw * inverse.ZRaw));
        return MatrixVectorOracle(r, scaled);
    }

    private static void RotationMathSuite()
    {
        PhysicsQuaternion[] edges = [default, PhysicsQuaternion.Identity, new(1, 1, 1, 1), new(-1, -1, -1, -1),
            new(long.MinValue, 0, 0, 0), new(long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue),
            new(1, 1, 0, 0), new(S / 2, S / 2, S / 2, S / 2), new(0, S, 0, 0), new(0, 0, -S, 0)];
        for (int i = 0; i < edges.Length; i++)
        {
            var a = edges[i]; var b = edges[(i + 3) % edges.Length];
            Compare("hamilton-edge-" + i, () => Q(a * b), () => Q(HamiltonOracle(a, b)));
            Compare("quaternion-normalize-edge-" + i, () => { a.TryNormalize(out var q); return Q(q); }, () => Q(NormalizeOracle(a)));
        }
        Check("quaternion-zero-normalize", !PhysicsQuaternion.Zero.TryNormalize(out var zero) && zero == PhysicsQuaternion.Zero);
        Check("quaternion-tiny-normalize", edges[2].TryNormalize(out var tiny) && tiny == new PhysicsQuaternion(S / 2, S / 2, S / 2, S / 2));
        Check("quaternion-sign-kept-normalize", edges[3].TryNormalize(out var negative) && negative == -tiny);
        Check("canonical-sign-zero-w", new PhysicsQuaternion(0, -S, 0, 0).Canonicalize() == new PhysicsQuaternion(0, S, 0, 0));
        Compare("canonical-min-reject", () => Q(new PhysicsQuaternion(long.MinValue, 0, 0, 0).Canonicalize()), () => throw new OverflowException());
        Compare("conjugate-min-reject", () => Q(new PhysicsQuaternion(0, 0, long.MinValue, 0).Conjugate()), () => throw new OverflowException());
        foreach (long sign in new[] { -1L, 1L })
            Compare("hamilton-one-round-tie-" + sign, () => Q(new PhysicsQuaternion(1, 0, 0, 1) * new PhysicsQuaternion(sign * S / 2, 0, 0, sign * S / 2)), () => Q(new(sign, 0, 0, 0)));
        foreach (var shape in new[] { RigidShape.Sphere, RigidShape.Box })
            foreach (long mass in new[] { S, 16 * S }) foreach (long extent in new[] { S / 8, 8 * S })
            {
                var definition = new RigidBodyDefinition(1, shape, mass, shape == RigidShape.Sphere ? new(extent, 0, 0) : new(extent, extent, extent));
                string label = shape + "-" + I(mass) + "-" + I(extent);
                Compare("inertia-boundary-" + label, () => V(FreeRigidBodyWorld.BodyInertia(definition)), () => V(InertiaOracle(definition)));
                Compare("inverse-inertia-boundary-" + label, () => V(FreeRigidBodyWorld.BodyInverseInertia(definition)), () => V(InverseOracle(definition)));
            }
        // A +Z quarter-turn followed by +X quarter-turn sends +X to +Z.
        new PhysicsQuaternion(S, 0, 0, S).TryNormalize(out var qx);
        new PhysicsQuaternion(0, 0, S, S).TryNormalize(out var qz);
        var composed = qx * qz;
        Check("rotation-active-hamilton-order", Near(composed.Rotate(PhysicsVector3.UnitX), PhysicsVector3.UnitZ, 8));
        Check("rotation-active-right-hand", Near(qz.Rotate(PhysicsVector3.UnitX), PhysicsVector3.UnitY, 8));
        Check("rotation-inverse", Near(qz.Conjugate().Rotate(qz.Rotate(PhysicsVector3.UnitX)), PhysicsVector3.UnitX, 8));
        foreach (long delta in new[] { -33L, -32, 32, 33 })
        {
            var q = new PhysicsQuaternion(0, 0, 0, S + delta);
            if (Math.Abs(delta) == 32) Check("unit-tolerance-inclusive-" + delta, q.ToMatrix3() == PhysicsMatrix3.Identity);
            else Compare("unit-tolerance-reject-" + delta, () => M(q.ToMatrix3()), () => throw new ArgumentOutOfRangeException());
        }
        Compare("rotation-zero-reject", () => V(PhysicsQuaternion.Zero.Rotate(PhysicsVector3.UnitX)), () => throw new ArgumentOutOfRangeException());
        Check("matrix-transpose", qx.ToMatrix3().Transpose().Transpose() == qx.ToMatrix3());
        var tie = new PhysicsMatrix3(1, 1, 0, 0, 0, 0, 0, 0, 0);
        Compare("matrix-one-round-tie", () => V(tie.Transform(new(S / 2, S / 2, 0))), () => V(new(1, 0, 0)));
        var giant = new PhysicsMatrix3(long.MinValue, long.MinValue, long.MinValue, 0, 0, 0, 0, 0, 0);
        Compare("matrix-intermediate-overflow", () => V(giant.Transform(new(long.MinValue, long.MinValue, long.MaxValue))), () => throw new OverflowException());
        uint seed = 0x683acf51;
        uint Next() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return seed; }
        long Raw() => unchecked((long)(((ulong)Next() << 32) | Next()));
        for (int i = 0; i < 256; i++)
        {
            var a = new PhysicsQuaternion(Raw(), Raw(), Raw(), Raw()); var b = new PhysicsQuaternion(Raw(), Raw(), Raw(), Raw());
            Compare("hamilton-seed-" + i, () => Q(a * b), () => Q(HamiltonOracle(a, b)));
            a = new(a.XRaw % (32 * S), a.YRaw % (32 * S), a.ZRaw % (32 * S), a.WRaw % (32 * S));
            b = new(b.XRaw % (32 * S), b.YRaw % (32 * S), b.ZRaw % (32 * S), b.WRaw % (32 * S));
            Compare("hamilton-bounded-" + i, () => Q(a * b), () => Q(HamiltonOracle(a, b)));
            Compare("quaternion-normalize-seed-" + i, () => { a.TryNormalize(out var n); return Q(n); }, () => Q(NormalizeOracle(a)));
            a.TryNormalize(out var qa); b.TryNormalize(out var qb);
            Check("normalized-unit-" + i, BigInteger.Abs(NormOracle(qa) - S) <= 8);
            var ra = qa.ToMatrix3(); var rb = qb.ToMatrix3(); var v = new PhysicsVector3(Raw() % (32 * S), Raw() % (32 * S), Raw() % (32 * S));
            Compare("rotation-matrix-seed-" + i, () => M(ra), () => M(MatrixOracle(qa)));
            Compare("matrix-product-seed-" + i, () => M(ra * rb), () => M(MatrixProductOracle(ra, rb)));
            Compare("matrix-vector-seed-" + i, () => V(ra.Transform(v)), () => V(MatrixVectorOracle(ra, v)));
            Check("canonical-sign-equivalence-" + i, qa.Canonicalize() == (-qa).Canonicalize());
            foreach (var shape in new[] { RigidShape.Sphere, RigidShape.Box })
            {
                long m = S + (long)(Next() % 15) * S;
                long Dim() => S / 8 + (long)(Next() % (63 * 256)) * S / 2048;
                var d = new RigidBodyDefinition(1, shape, m, shape == RigidShape.Sphere ? new(Dim(), 0, 0) : new(Dim(), Dim(), Dim()));
                Compare("inertia-" + shape + "-" + i, () => V(FreeRigidBodyWorld.BodyInertia(d)), () => V(InertiaOracle(d)));
                Compare("inverse-inertia-" + shape + "-" + i, () => V(FreeRigidBodyWorld.BodyInverseInertia(d)), () => V(InverseOracle(d)));
            }
        }
    }

    private static long NormOracle(PhysicsQuaternion q) => Quantize((BigInteger)q.XRaw * q.XRaw + (BigInteger)q.YRaw * q.YRaw + (BigInteger)q.ZRaw * q.ZRaw + (BigInteger)q.WRaw * q.WRaw);
    private static bool Near(PhysicsVector3 a, PhysicsVector3 b, long budget) => BigInteger.Abs((BigInteger)a.XRaw - b.XRaw) <= budget && BigInteger.Abs((BigInteger)a.YRaw - b.YRaw) <= budget && BigInteger.Abs((BigInteger)a.ZRaw - b.ZRaw) <= budget;
    private static FreeRigidBody Sphere(uint id, PhysicsVector3 l = default, PhysicsVector3 p = default, PhysicsVector3 v = default) =>
        new(new(id, RigidShape.Sphere, 5 * S, new(S, 0, 0)), p, v, PhysicsQuaternion.Identity, l);
    private static FreeRigidBody Box(uint id) => new(new(id, RigidShape.Box, 3 * S, new(S, 2 * S, 3 * S)), default, default, PhysicsQuaternion.Identity, new(13 * S / 4, 5 * S, 15 * S / 4));
    private static void RecordRotation(string scenario, FreeRigidBodyWorld w)
    {
        byte[] bytes = w.Save(); Payload.Add("rotation\t" + scenario + "\t" + I(w.Tick) + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes));
    }
    private static void RejectRotation(string name, FreeRigidBodyWorld world, Action action, string expected)
    {
        byte[] before = world.Save(); string? code = null;
        try { action(); } catch (RigidBodyException e) { code = e.Code; }
        Check(name + "-code", code == expected); Check(name + "-full-state", before.AsSpan().SequenceEqual(world.Save()));
    }
    private static byte[] Rehash(byte[] bytes) { SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32), bytes.AsSpan(bytes.Length - 32)); return bytes; }
    private static void RotationInput(FreeRigidBodyWorld w)
    {
        long sign = w.Tick % 32 < 16 ? 1 : -1;
        w.Step([new(2, new(sign * S / 8, 0, 0), new(0, S / 16, 0)), new(1, new(0, -S / 8, 0), new(0, 0, sign * S / 8))],
            w.Tick % 64 == 0 ? [new(2, new(0, 0, S / 16), new(S / 2, 0, 0))] : []);
    }

    // Independent high precision test math (Q128); never called by production code.
    private static readonly BigInteger HP = BigInteger.One << 128;
    private static BigInteger HPRound(BigInteger n, BigInteger d)
    {
        var q = BigInteger.DivRem(BigInteger.Abs(n), d, out var r); if (2 * r > d || 2 * r == d && !q.IsEven) q++;
        return n.Sign < 0 ? -q : q;
    }
    private static BigInteger HPSqrt(BigInteger n)
    {
        if (n.IsZero) return 0;
        var root = BigInteger.One << (int)((n.GetBitLength() + 1) / 2);
        while (true) { var next = (root + n / root) / 2; if (next >= root) break; root = next; }
        return 4 * (n - root * root) > 4 * root + 1 ? root + 1 : root;
    }
    private static (BigInteger Z, BigInteger W) HPProduct((BigInteger Z, BigInteger W) a, (BigInteger Z, BigInteger W) b) =>
        (HPRound(a.Z * b.W + a.W * b.Z, HP), HPRound(a.W * b.W - a.Z * b.Z, HP));
    private static (BigInteger Z, BigInteger W) HPUnit(BigInteger z, BigInteger w)
    { var length = HPSqrt(z * z + w * w); return (HPRound(z * HP, length), HPRound(w * HP, length)); }
    private static (BigInteger Z, BigInteger W) HPSinCos(BigInteger angle)
    {
        BigInteger sine = angle, cosine = HP, st = angle, ct = HP;
        for (int k = 1; k < 80; k++)
        {
            st = -HPRound(st * angle * angle, HP * HP * (2 * k) * (2 * k + 1));
            ct = -HPRound(ct * angle * angle, HP * HP * (2 * k - 1) * (2 * k));
            sine += st; cosine += ct;
        }
        return (sine, cosine);
    }
    private static BigInteger OrientationDistance(PhysicsQuaternion q, (BigInteger Z, BigInteger W) reference)
    {
        BigInteger z = (BigInteger)q.ZRaw * HP / S, w = (BigInteger)q.WRaw * HP / S;
        return BigInteger.Min(HPSqrt((z - reference.Z) * (z - reference.Z) + (w - reference.W) * (w - reference.W)),
            HPSqrt((z + reference.Z) * (z + reference.Z) + (w + reference.W) * (w + reference.W)));
    }
    private static BigInteger EnergyNumerator(FreeRigidBodyWorld w)
    {
        var b = w.Bodies[0]; var omega = OmegaOracle(b);
        return (BigInteger)b.AngularMomentum.XRaw * omega.XRaw + (BigInteger)b.AngularMomentum.YRaw * omega.YRaw + (BigInteger)b.AngularMomentum.ZRaw * omega.ZRaw;
    }

    private static void RotationSuite(string output)
    {
        RotationMathSuite();
        Check("hp-oracle-sin-zero", HPSinCos(0) == (BigInteger.Zero, HP));
        var unit = HPUnit(HP, HP); Check("hp-oracle-unit", BigInteger.Abs(unit.Z * unit.Z + unit.W * unit.W - HP * HP) <= 4 * HP);
        Check("hp-oracle-quarterturn", OrientationDistance(new(0, 0, S, 0), HPProduct(unit, unit)) <= HP / S);
        var sphere = new FreeRigidBodyWorld([Sphere(1, new(0, 0, 4 * S))]);
        long omegaRaw = OmegaOracle(sphere.Bodies[0]).ZRaw;
        BigInteger omegaHP = (BigInteger)omegaRaw * HP / S;
        var increment = HPUnit(HPRound(omegaHP, 512), HP); (BigInteger Z, BigInteger W) expected = (0, HP);
        BigInteger energyStart = EnergyNumerator(sphere), maximumDistance = 0, maximumContinuousDistance = 0;
        long maximumNormError = 0;
        for (int tick = 1; tick <= 256; tick++)
        {
            sphere.Step(); RecordRotation("sphere-constant-omega", sphere);
            for (int j = 0; j < 4; j++) expected = HPProduct(increment, expected);
            var q = sphere.Bodies[0].Orientation; BigInteger distance = OrientationDistance(q, expected);
            maximumDistance = BigInteger.Max(maximumDistance, distance);
            Check("sphere-independent-euler-" + tick, distance * S <= 8192 * HP && q.XRaw == 0 && q.YRaw == 0);
            long normError = Math.Abs(NormOracle(q) - S); maximumNormError = Math.Max(maximumNormError, normError);
            Check("sphere-unit-norm-" + tick, normError <= 8);
            Check("sphere-energy-" + tick, BigInteger.Abs(EnergyNumerator(sphere) - energyStart) * 1_000_000 <= energyStart);
            var analytic = HPSinCos(HPRound(omegaHP * tick, 128));
            var continuousDistance = OrientationDistance(q, analytic); maximumContinuousDistance = BigInteger.Max(maximumContinuousDistance, continuousDistance);
            BigInteger phaseBudget = HPRound(omegaHP * omegaHP * omegaHP * tick, HP * HP * 64 * 256 * 256 * 12) + HPRound(8 * HP, 1_000_000);
            Check("sphere-continuous-method-budget-" + tick, 2 * continuousDistance <= phaseBudget);
            Check("sphere-derived-omega-" + tick, sphere.AngularVelocity(1) == OmegaOracle(sphere.Bodies[0]));
        }
        var torque = new FreeRigidBodyWorld([Sphere(1)]);
        for (int tick = 1; tick <= 64; tick++) { torque.Step([new(1, default, new(0, 0, S))]); RecordRotation("sphere-torque", torque); Check("torque-L-" + tick, torque.Bodies[0].AngularMomentum == new PhysicsVector3(0, 0, tick * S / 64)); }
        Check("torque-final-omega", torque.AngularVelocity(1) == OmegaOracle(torque.Bodies[0]));
        long inv = InverseOracle(torque.Bodies[0].Definition).ZRaw;
        var torqueAnalytic = HPSinCos((BigInteger)inv * HP / S / 4);
        Check("torque-continuous-budget", OrientationDistance(torque.Bodies[0].Orientation, torqueAnalytic) * 1000 <= HP);
        // World angular velocity must multiply on the left even when initial q is
        // about another axis. Identity-only Sphere fixtures cannot distinguish sides.
        new PhysicsQuaternion(S, 0, 0, S).TryNormalize(out var initialQ);
        var worldFrame = new FreeRigidBodyWorld([Sphere(1, new(0, 0, 4 * S)) with { Orientation = initialQ }]);
        var oppositeSign = new FreeRigidBodyWorld([Sphere(1, new(0, 0, 4 * S)) with { Orientation = -initialQ }]);
        PhysicsQuaternion expectedFrame = initialQ;
        for (int tick = 1; tick <= 32; tick++)
        {
            worldFrame.Step(); oppositeSign.Step();
            for (int sub = 0; sub < 4; sub++)
            {
                var d = HamiltonOracle(new(0, 0, omegaRaw, 0), expectedFrame);
                var next = new PhysicsQuaternion(expectedFrame.XRaw + Quantize((BigInteger)d.XRaw * (S / 512)),
                    expectedFrame.YRaw + Quantize((BigInteger)d.YRaw * (S / 512)), expectedFrame.ZRaw + Quantize((BigInteger)d.ZRaw * (S / 512)), expectedFrame.WRaw + Quantize((BigInteger)d.WRaw * (S / 512)));
                expectedFrame = NormalizeOracle(next);
                long first = expectedFrame.WRaw != 0 ? expectedFrame.WRaw : expectedFrame.XRaw != 0 ? expectedFrame.XRaw : expectedFrame.YRaw != 0 ? expectedFrame.YRaw : expectedFrame.ZRaw;
                if (first < 0) expectedFrame = new(-expectedFrame.XRaw, -expectedFrame.YRaw, -expectedFrame.ZRaw, -expectedFrame.WRaw);
            }
            Check("world-angular-frame-" + tick, worldFrame.Bodies[0].Orientation == expectedFrame);
            Check("world-initial-sign-equivalence-" + tick, worldFrame.Save().AsSpan().SequenceEqual(oppositeSign.Save()));
            RecordRotation("world-angular-frame", worldFrame);
        }
        var box = new FreeRigidBodyWorld([Box(1)]); var initialOmega = box.AngularVelocity(1); var initialL = box.Bodies[0].AngularMomentum;
        var boxEnergy = EnergyNumerator(box); BigInteger maxBoxDrift = 0;
        for (int tick = 1; tick <= 64; tick++)
        {
            box.Step(); RecordRotation("box-torque-free", box);
            Check("box-L-exact-" + tick, box.Bodies[0].AngularMomentum == initialL);
            Check("box-omega-oracle-" + tick, box.AngularVelocity(1) == OmegaOracle(box.Bodies[0]));
            var drift = BigInteger.Abs(EnergyNumerator(box) - boxEnergy); maxBoxDrift = BigInteger.Max(maxBoxDrift, drift);
            Check("box-energy-fixture-" + tick, drift * 100 <= boxEnergy * 2);
        }
        Check("box-omega-varies", box.AngularVelocity(1) != initialOmega);
        var forced = new FreeRigidBodyWorld([Sphere(1, p: new(0, 10 * S, 0), v: new(S, 0, 0))]);
        for (int n = 1; n <= 64; n++)
        {
            forced.Step([new(1, new(0, -10 * S, 0), default)]); RecordRotation("rigid-force", forced);
            Check("force-position-" + n, Near(forced.Bodies[0].Position, new(n * S / 64, 10 * S - n * n * S / 4096, 0), 32));
            Check("force-velocity-" + n, Near(forced.Bodies[0].Velocity, new(S, -n * S / 32, 0), 32));
        }
        var impulse = new FreeRigidBodyWorld([Sphere(1)]); impulse.Step(impulses: [new(1, new(0, 5 * S, 0), new(S, 0, 0))]);
        Check("offset-impulse-momentum", impulse.Bodies[0].AngularMomentum == new PhysicsVector3(0, 0, 5 * S));
        Check("offset-impulse-linear", impulse.Bodies[0].Velocity == PhysicsVector3.UnitY && impulse.Bodies[0].Position == new PhysicsVector3(0, S / 64, 0));
        RecordRotation("offset-impulse", impulse);
        var center = new FreeRigidBodyWorld([Sphere(1)]); center.Step(impulses: [new(1, new(0, 5 * S, 0), default)]);
        Check("center-impulse-no-angular", center.Bodies[0].AngularMomentum == default);
        var reversed = new FreeRigidBodyWorld([Sphere(2, new(0, S, 0)), Box(1) with { Orientation = -PhysicsQuaternion.Identity }]);
        var ordered = new FreeRigidBodyWorld(reversed.Bodies.Reverse());
        for (int n = 0; n < 64; n++) { RotationInput(ordered); RotationInput(reversed); Check("rotation-order-sign-" + n, ordered.Save().AsSpan().SequenceEqual(reversed.Save())); }
        var late = new FreeRigidBodyWorld([Sphere(1, v: PhysicsVector3.UnitX), Sphere(2, p: new(1024 * S, 0, 0), v: PhysicsVector3.UnitX)]);
        RejectRotation("rotation-late-body", late, () => late.Step(), "RIGID_BOUNDS");
        RejectRotation("rotation-late-input", ordered, () => ordered.Step([new(1, default, default), new(999, default, default)]), "RIGID_UNKNOWN_BODY");
        RejectRotation("rotation-duplicate-input", ordered, () => ordered.Step([new(1, default, default), new(1, default, default)]), "RIGID_INPUT_ID");
        RejectRotation("rotation-input-bounds", ordered, () => ordered.Step([new(1, new(129 * S, 0, 0), default)]), "RIGID_BOUNDS");
        RejectRotation("rotation-impulse-bounds", ordered, () => ordered.Step(impulses: [new(1, new(33 * S, 0, 0), default)]), "RIGID_BOUNDS");
        var little = new FreeRigidBodyWorld([Sphere(1) with { Definition = new(1, RigidShape.Sphere, S, new(S / 8, 0, 0)) }]);
        RejectRotation("rotation-torque-speed", little, () => little.Step([new(1, default, new(0, 0, 128 * S))]), "RIGID_ANGULAR_SPEED");
        RejectRotation("rotation-kick-speed", little, () => little.Step(impulses: [new(1, PhysicsVector3.UnitY, PhysicsVector3.UnitX)]), "RIGID_ANGULAR_SPEED");
        byte[] saved = ordered.Save(); var publicBodies = ordered.Bodies; publicBodies[0] = default; saved[56] ^= 1;
        Check("rotation-public-copy", ordered.Bodies[0].Definition.Id == 1 && saved[56] != ordered.Save()[56]);
        var badHash = ordered.Save(); badHash[70] ^= 1; RejectRotation("rotation-save-hash", ordered, () => ordered.Restore(badHash), "RIGID_SNAPSHOT_HASH");
        var badVersion = ordered.Save(); badVersion[8] ^= 1; RejectRotation("rotation-save-version", ordered, () => ordered.Restore(Rehash(badVersion)), "RIGID_SNAPSHOT_FORMAT");
        var badContract = ordered.Save(); badContract[12] ^= 1; RejectRotation("rotation-save-contract", ordered, () => ordered.Restore(Rehash(badContract)), "RIGID_SNAPSHOT_FORMAT");
        var badUnit = ordered.Save(); badUnit.AsSpan(56 + 88, 32).Clear(); RejectRotation("rotation-save-unit", ordered, () => ordered.Restore(Rehash(badUnit)), "RIGID_ORIENTATION");
        var badSign = ordered.Save(); for (int j = 0; j < 4; j++) { int offset = 56 + 88 + j * 8; BinaryPrimitives.WriteInt64LittleEndian(badSign.AsSpan(offset), -BinaryPrimitives.ReadInt64LittleEndian(badSign.AsSpan(offset))); }
        RejectRotation("rotation-save-sign", ordered, () => ordered.Restore(Rehash(badSign)), "RIGID_ORIENTATION");
        var badOrder = ordered.Save(); BinaryPrimitives.WriteUInt32LittleEndian(badOrder.AsSpan(56 + 144), 1); RejectRotation("rotation-save-order", ordered, () => ordered.Restore(Rehash(badOrder)), "RIGID_SNAPSHOT_ORDER");
        var badShape = ordered.Save(); BinaryPrimitives.WriteUInt32LittleEndian(badShape.AsSpan(60), 42); RejectRotation("rotation-save-shape", ordered, () => ordered.Restore(Rehash(badShape)), "RIGID_DEFINITION");
        var badCount = ordered.Save(); BinaryPrimitives.WriteUInt32LittleEndian(badCount.AsSpan(52), uint.MaxValue); RejectRotation("rotation-save-count", ordered, () => ordered.Restore(Rehash(badCount)), "RIGID_SNAPSHOT_FORMAT");
        RejectRotation("rotation-save-truncated", ordered, () => ordered.Restore(ordered.Save()[..^1]), "RIGID_SNAPSHOT_FORMAT");
        RejectRotation("rotation-save-extra", ordered, () => ordered.Restore([.. ordered.Save(), 0]), "RIGID_SNAPSHOT_FORMAT");
        var other = new FreeRigidBodyWorld([Sphere(1), Sphere(2)]); RejectRotation("rotation-save-topology", ordered, () => ordered.Restore(other.Save()), "RIGID_SNAPSHOT_TOPOLOGY");
        var exhausted = ordered.Save(); BinaryPrimitives.WriteInt64LittleEndian(exhausted.AsSpan(44), long.MaxValue);
        var maxTick = FreeRigidBodyWorld.Load(Rehash(exhausted)); RejectRotation("rotation-max-tick", maxTick, () => maxTick.Step(), "RIGID_TICK");
        var empty = new FreeRigidBodyWorld([]); empty.Step(); Check("rotation-empty-save", FreeRigidBodyWorld.Load(empty.Save()).Save().AsSpan().SequenceEqual(empty.Save()));
        // Nontrivial rotating two-shape checkpoint and explicit suffix inputs in another PID.
        byte[] checkpoint = ordered.Save(); File.WriteAllBytes(Path.Combine(output, "rotation-resume-snapshot.bin"), checkpoint);
        var resumed = FreeRigidBodyWorld.Load(checkpoint); int start = Payload.Count;
        for (int n = 0; n < 128; n++)
        {
            RotationInput(ordered); RotationInput(resumed); Check("rotation-snapshot-suffix-" + n, ordered.Save().AsSpan().SequenceEqual(resumed.Save())); RecordRotation("rotation-resume", ordered);
        }
        File.WriteAllText(Path.Combine(output, "rotation-resume-expected.tsv"), string.Join('\n', Payload.Skip(start)) + "\n", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "rotation-resume-final.bin"), ordered.Save());
        using var stream = File.Create(Path.Combine(output, "rotation-metrics.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteNumber("sphereOmegaRaw", omegaRaw); writer.WriteNumber("maximumNormSquaredErrorRaw", maximumNormError);
        writer.WriteString("sphereMaximumEulerDistanceQ128", maximumDistance.ToString(CultureInfo.InvariantCulture)); writer.WriteString("sphereMaximumContinuousDistanceQ128", maximumContinuousDistance.ToString(CultureInfo.InvariantCulture));
        writer.WriteString("boxMaximumRelativeEnergyDriftPpm", HPRound(maxBoxDrift * 1_000_000, boxEnergy).ToString(CultureInfo.InvariantCulture));
        writer.WriteString("scope", "Declared fixtures only; energy is an independent raw rational check, not a general stability guarantee."); writer.WriteEndObject();
    }
}
