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
    private static string C(RigidContact c) => string.Join(',', c.BodyA, c.BodyB, c.FeatureId) + ":" + V(c.Point) + ":" + V(c.Normal) + ":" + I(c.PenetrationRaw);
    private static string Cs(IEnumerable<RigidContact> contacts) => string.Join(';', contacts.Select(C));
    private static FreeRigidBody GBody(uint id, RigidShape shape, PhysicsVector3 dimensions, PhysicsVector3 position = default,
        PhysicsQuaternion? q = null, long mass = 3 * S, PhysicsVector3 velocity = default) =>
        new(new(id, shape, mass, dimensions), position, velocity, q ?? PhysicsQuaternion.Identity, default);
    private static PhysicsQuaternion SignedCanonical(PhysicsQuaternion q)
    { long first = q.WRaw != 0 ? q.WRaw : q.XRaw != 0 ? q.XRaw : q.YRaw != 0 ? q.YRaw : q.ZRaw; return first < 0 ? new(-q.XRaw, -q.YRaw, -q.ZRaw, -q.WRaw) : q; }
    private static PhysicsQuaternion FixtureQuaternion(double x, double y, double z, double w) => SignedCanonical(NormalizeOracle(new(
        checked((long)Math.Round(x * S, MidpointRounding.ToEven)), checked((long)Math.Round(y * S, MidpointRounding.ToEven)), checked((long)Math.Round(z * S, MidpointRounding.ToEven)), checked((long)Math.Round(w * S, MidpointRounding.ToEven)))));
    private static PhysicsAabb AabbOracle(FreeRigidBody b)
    {
        long[] extents;
        if (b.Definition.Shape == RigidShape.Sphere) extents = [b.Definition.Dimensions.XRaw, b.Definition.Dimensions.XRaw, b.Definition.Dimensions.XRaw];
        else
        {
            var matrix = Elements(MatrixOracle(b.Orientation)); long[] d = [b.Definition.Dimensions.XRaw, b.Definition.Dimensions.YRaw, b.Definition.Dimensions.ZRaw]; extents = new long[3];
            for (int row = 0; row < 3; row++)
            {
                BigInteger projected = 0; for (int column = 0; column < 3; column++) projected += BigInteger.Abs(matrix[row * 3 + column]) * d[column];
                extents[row] = checked((long)((projected + S - 1) / S));
            }
        }
        var radius = new PhysicsVector3(extents[0] + 64, extents[1] + 64, extents[2] + 64);
        return new(new(b.Position.XRaw - radius.XRaw, b.Position.YRaw - radius.YRaw, b.Position.ZRaw - radius.ZRaw), new(b.Position.XRaw + radius.XRaw, b.Position.YRaw + radius.YRaw, b.Position.ZRaw + radius.ZRaw));
    }
    private static CollisionPair[] PairsOracle(ContactBody[] bodies)
    {
        var pairs = new List<CollisionPair>();
        for (int i = 0; i < bodies.Length; i++) for (int j = i + 1; j < bodies.Length; j++)
        {
            if (bodies[i].IsStatic && bodies[j].IsStatic) continue; var a = AabbOracle(bodies[i].State); var b = AabbOracle(bodies[j].State);
            if (a.Min.XRaw <= b.Max.XRaw && b.Min.XRaw <= a.Max.XRaw && a.Min.YRaw <= b.Max.YRaw && b.Min.YRaw <= a.Max.YRaw && a.Min.ZRaw <= b.Max.ZRaw && b.Min.ZRaw <= a.Max.ZRaw)
                pairs.Add(new(Math.Min(bodies[i].State.Definition.Id, bodies[j].State.Definition.Id), Math.Max(bodies[i].State.Definition.Id, bodies[j].State.Definition.Id)));
        }
        return pairs.OrderBy(x => x.BodyA).ThenBy(x => x.BodyB).ToArray();
    }
    private readonly record struct HVec(BigInteger X, BigInteger Y, BigInteger Z)
    {
        public static HVec operator +(HVec a, HVec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static HVec operator -(HVec a, HVec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static HVec operator -(HVec a) => new(-a.X, -a.Y, -a.Z);
        public static HVec operator *(HVec a, BigInteger b) => new(HPRound(a.X * b, HP), HPRound(a.Y * b, HP), HPRound(a.Z * b, HP));
    }
    private static HVec H(PhysicsVector3 v) => new((BigInteger)v.XRaw * HP / S, (BigInteger)v.YRaw * HP / S, (BigInteger)v.ZRaw * HP / S);
    private static BigInteger HDot(HVec a, HVec b) => HPRound(a.X * b.X + a.Y * b.Y + a.Z * b.Z, HP);
    private static HVec HCross(HVec a, HVec b) => new(HPRound(a.Y * b.Z - a.Z * b.Y, HP), HPRound(a.Z * b.X - a.X * b.Z, HP), HPRound(a.X * b.Y - a.Y * b.X, HP));
    private static HVec HNormal(HVec a)
    { var length = HPSqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z); return new(HPRound(a.X * HP, length), HPRound(a.Y * HP, length), HPRound(a.Z * HP, length)); }
    private static HVec[] HFrame(PhysicsQuaternion q)
    {
        // Q128 polynomials from input raw values, never production Matrix/Rotate.
        BigInteger x = q.XRaw, y = q.YRaw, z = q.ZRaw, w = q.WRaw, ss = (BigInteger)S * S;
        BigInteger P(BigInteger value) => HPRound(value * HP, ss);
        return [new(P(ss - 2 * (y * y + z * z)), P(2 * (x * y + z * w)), P(2 * (x * z - y * w))),
            new(P(2 * (x * y - z * w)), P(ss - 2 * (x * x + z * z)), P(2 * (y * z + x * w))),
            new(P(2 * (x * z + y * w)), P(2 * (y * z - x * w)), P(ss - 2 * (x * x + y * y)))];
    }
    private static BigInteger HRadius(FreeRigidBody b, HVec[] frame, HVec n)
    {
        long[] d = [b.Definition.Dimensions.XRaw, b.Definition.Dimensions.YRaw, b.Definition.Dimensions.ZRaw]; BigInteger radius = 0;
        for (int i = 0; i < 3; i++) radius += HPRound(BigInteger.Abs(HDot(frame[i], n)) * d[i], S);
        return radius;
    }
    private static (BigInteger Gap, HVec Axis) SatOracle(FreeRigidBody a, FreeRigidBody b)
    {
        var af = HFrame(a.Orientation); var bf = HFrame(b.Orientation); var axes = new List<HVec>(); axes.AddRange(af); axes.AddRange(bf);
        foreach (var x in af) foreach (var y in bf) { var cross = HCross(x, y); if (cross != default) axes.Add(cross); }
        var delta = H(b.Position) - H(a.Position); BigInteger best = -1024 * HP; HVec selected = default;
        foreach (var source in axes)
        {
            var axis = HNormal(source); var projected = HDot(delta, axis);
            var gap = BigInteger.Abs(projected) - HRadius(a, af, axis) - HRadius(b, bf, axis);
            if (gap > best) { best = gap; selected = projected < 0 ? -axis : axis; }
        }
        return (best, selected);
    }
    private static bool BoxWitness(FreeRigidBody body, HVec point)
    {
        var frame = HFrame(body.Orientation); var delta = point - H(body.Position);
        long[] d = [body.Definition.Dimensions.XRaw, body.Definition.Dimensions.YRaw, body.Definition.Dimensions.ZRaw];
        bool boundary = false;
        for (int i = 0; i < 3; i++)
        {
            BigInteger coordinate = BigInteger.Abs(HDot(delta, HNormal(frame[i]))), extent = (BigInteger)d[i] * HP / S;
            if ((coordinate - extent) * S > 4096 * HP) return false;
            boundary |= BigInteger.Abs(coordinate - extent) * S <= 4096 * HP;
        }
        return boundary;
    }
    private static long PlaneDepthOracle(FreeRigidBody box)
    {
        // All eight vertices in Q128 against the independent y=0 halfspace.
        var frame = HFrame(box.Orientation); var center = H(box.Position); BigInteger minimum = 1024 * HP;
        long[] extent = [box.Definition.Dimensions.XRaw, box.Definition.Dimensions.YRaw, box.Definition.Dimensions.ZRaw];
        for (int bits = 0; bits < 8; bits++)
        {
            var p = center; for (int axis = 0; axis < 3; axis++) p += frame[axis] * ((BigInteger)extent[axis] * HP / S * ((bits & (1 << axis)) != 0 ? 1 : -1));
            minimum = BigInteger.Min(minimum, p.Y);
        }
        return minimum >= 0 ? 0 : checked((long)HPRound(-minimum * S, HP));
    }
    private static void GeometrySuite()
    {
        var quarter = FixtureQuaternion(0, 0, 1, 1);
        var a = GBody(1, RigidShape.Box, new(2 * S, S, S / 2), q: quarter);
        var b = GBody(2, RigidShape.Box, new(S, S, S / 2), new(7 * S / 4, 0, 0));
        var face = RigidCollision.Between(a, b);
        Check("rotated-face-four", face.Length == 4);
        var expectedPoints = new HashSet<PhysicsVector3>([new(7 * S / 8, -S, -S / 2), new(7 * S / 8, -S, S / 2), new(7 * S / 8, S, -S / 2), new(7 * S / 8, S, S / 2)]);
        Check("rotated-face-point-oracle", face.All(c => expectedPoints.Any(p => Near(c.Point, p, 32))) && face.Select(c => c.Point).Distinct().Count() == 4);
        Check("rotated-face-normal-depth", face.All(c => Near(c.Normal, PhysicsVector3.UnitX, 32) && Math.Abs(c.PenetrationRaw - S / 4) <= 32));
        Check("rotated-face-authoring-order", face.SequenceEqual(RigidCollision.Between(b, a)));
        Check("rotated-face-q-sign", face.SequenceEqual(RigidCollision.Between(a with { Orientation = -quarter }, b)));
        Payload.Add("geometry\trotated-face\t" + Cs(face));
        var sphereFace = RigidCollision.Between(a, GBody(2, RigidShape.Sphere, new(S / 2, 0, 0), new(5 * S / 4, S, 0)));
        Check("sphere-rotated-box-face-oracle", sphereFace.Length == 1 && Near(sphereFace[0].Point, new(7 * S / 8, S, 0), 32) && Near(sphereFace[0].Normal, PhysicsVector3.UnitX, 32) && Math.Abs(sphereFace[0].PenetrationRaw - S / 4) <= 32);
        var square = GBody(1, RigidShape.Box, new(S, S, S)); var octagon = GBody(2, RigidShape.Box, new(S, S, S), new(0, 0, 7 * S / 4), FixtureQuaternion(0, 0, Math.Sin(Math.PI / 8), Math.Cos(Math.PI / 8)));
        var clipped = RigidCollision.Between(square, octagon);
        Check("octagon-reduction-four", clipped.Length == 4 && clipped.Select(c => c.FeatureId).Distinct().Count() == 4);
        Check("octagon-reduction-order", clipped.SequenceEqual(RigidCollision.Between(octagon, square)) && clipped.SequenceEqual(clipped.OrderBy(x => x.FeatureId)));
        Check("octagon-reduction-spread", clipped.Any(c => c.Point.XRaw < 0) && clipped.Any(c => c.Point.XRaw > 0) && clipped.Any(c => c.Point.YRaw < 0) && clipped.Any(c => c.Point.YRaw > 0));
        Payload.Add("geometry\toctagon\t" + Cs(clipped));
        // Convert the independent right-handed basis to a fixture quaternion.
        double ix = 1 / Math.Sqrt(3), iy = 1 / Math.Sqrt(2), iz = 1 / Math.Sqrt(6);
        double qw = Math.Sqrt(1 + ix - iy - 2 * iz) / 2;
        // Matrix entries: columns bx=(ix,ix,ix), by=(iy,-iy,0), bz=(iz,iz,-2iz).
        var edgeQ = FixtureQuaternion((0 - iz) / (4 * qw), (iz - ix) / (4 * qw), (ix - iy) / (4 * qw), qw);
        var thinA = GBody(1, RigidShape.Box, new(2 * S, S / 8, S / 8));
        double radius = Math.Sqrt(2) / 8 + (0.5 + Math.Sqrt(3) / 2) / 8;
        long delta = checked((long)Math.Round((radius - .01) / Math.Sqrt(2) * S, MidpointRounding.ToEven));
        var thinB = GBody(2, RigidShape.Box, new(2 * S, S / 8, S / 8), new(0, -delta, delta), edgeQ);
        var edge = RigidCollision.Between(thinA, thinB);
        Check("edge-cross-axis-branch", edge.Length == 1 && edge[0].FeatureId >> 56 == 4);
        var ep = new PhysicsVector3(checked((long)Math.Round(-3.0 / 16 * (iy - iz) * S)), checked((long)Math.Round((-1.0 / 8 + .01 * iy / 2) * S)), checked((long)Math.Round((1.0 / 8 - .01 * iy / 2) * S)));
        var en = new PhysicsVector3(0, checked((long)Math.Round(-iy * S)), checked((long)Math.Round(iy * S)));
        Check("edge-point-depth-normal-oracle", Near(edge[0].Point, ep, 4096) && Near(edge[0].Normal, en, 4096) && Math.Abs(edge[0].PenetrationRaw - R("0.01")) <= 4096);
        long separate = checked((long)Math.Round((radius + .01) / Math.Sqrt(2) * S));
        Check("edge-separated-oracle", RigidCollision.Between(thinA, thinB with { Position = new(0, -separate, separate) }).Length == 0);
        Payload.Add("geometry\tedge\t" + Cs(edge));
        var inside = RigidCollision.Between(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0)), GBody(2, RigidShape.Box, new(S, S, S)));
        Check("inside-sphere-exit-sign", inside.Length == 1 && inside[0].Normal == PhysicsVector3.UnitX && inside[0].PenetrationRaw == 9 * S / 8);
        var center = RigidCollision.Between(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0)), GBody(2, RigidShape.Sphere, new(S / 8, 0, 0)));
        Check("centered-sphere-tie", center.Single().Normal == PhysicsVector3.UnitX && center[0].PenetrationRaw == S / 4);
        var tiny = RigidCollision.Between(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0)), GBody(2, RigidShape.Sphere, new(S / 8, 0, 0), new(1, 1, 0)));
        Check("tiny-sphere-unit", BigInteger.Abs(DotOracle(tiny[0].Normal, tiny[0].Normal) - S) <= 8);
        var tinyAxes = RigidCollision.Between(square, GBody(2, RigidShape.Box, new(S, S, S), new(7 * S / 4, 0, 0), new(1, 0, 0, S)));
        Check("nearparallel-unrounded-axis", tinyAxes.Length > 0 && tinyAxes.All(c => BigInteger.Abs(DotOracle(c.Normal, c.Normal) - S) <= 8));
        var normalizedPlane = RigidCollision.AgainstPlane(GBody(3, RigidShape.Sphere, new(S, 0, 0), new(S, 0, 0)), new(1, new(S + 32, 0, 0), 0));
        Check("authored-plane-normal-normalized", normalizedPlane.Single().Normal == -PhysicsVector3.UnitX);
        long planeIntercept = QuantizeRational((BigInteger)S * S, S + 32);
        var offsetPlane = RigidCollision.AgainstPlane(GBody(3, RigidShape.Sphere, new(S / 2, 0, 0), new(planeIntercept + S / 2, 0, 0)), new(1, new(S + 32, 0, 0), S));
        Check("authored-plane-offset-equation", offsetPlane.Length == 1 && Near(offsetPlane[0].Point, new(planeIntercept, 0, 0), 2) && offsetPlane[0].PenetrationRaw <= 2);
        var contained = RigidCollision.Between(GBody(1, RigidShape.Box, new(2 * S, 2 * S, 2 * S)), GBody(2, RigidShape.Box, new(S / 2, S / 2, S / 2)));
        Check("contained-box-escape-depth", contained.Length > 0 && contained.All(c => Math.Abs(c.PenetrationRaw - 5 * S / 2) <= 32));
        uint seed = 0xc138a659;
        uint Next() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return seed; }
        PhysicsQuaternion RandomQ() => SignedCanonical(NormalizeOracle(new((long)Next() - int.MaxValue, (long)Next() - int.MaxValue, (long)Next() - int.MaxValue, (long)Next() - int.MaxValue)));
        long Position() => (long)(Next() % 6144) * S / 1024 - 3 * S;
        for (int i = 0; i < 256; i++)
        {
            long Extent() => S / 8 + (long)(Next() % 2048) * S / 1024;
            var x = GBody(1, RigidShape.Box, new(Extent(), Extent(), Extent()), q: RandomQ());
            var y = GBody(2, RigidShape.Box, new(Extent(), Extent(), Extent()), new(Position(), Position(), Position()), RandomQ());
            Check("aabb-independent-" + i, RigidCollision.Bounds(x) == AabbOracle(x) && RigidCollision.Bounds(y) == AabbOracle(y));
            var oracle = SatOracle(x, y); var actual = RigidCollision.Between(x, y);
            // Classification near geometric quantization is recorded as a margin band,
            // never silently treated as proof of exact continuous geometry.
            bool marginBand = BigInteger.Abs(oracle.Gap) * S <= 4096 * HP;
            Check("sat-classification-" + i, marginBand || (actual.Length != 0) == (oracle.Gap < 0));
            Check("manifold-feature-order-" + i, actual.Length <= 4 && actual.Select(c => c.FeatureId).Distinct().Count() == actual.Length && actual.SequenceEqual(actual.OrderBy(c => c.FeatureId)));
            Check("sat-normal-unit-" + i, actual.All(c => BigInteger.Abs(DotOracle(c.Normal, c.Normal) - S) <= 8));
            Check("sat-witness-hull-oracle-" + i, actual.All(c =>
                BoxWitness(x, H(c.Point) + H(c.Normal) * ((BigInteger)c.PenetrationRaw * HP / (2 * S)))
                && BoxWitness(y, H(c.Point) - H(c.Normal) * ((BigInteger)c.PenetrationRaw * HP / (2 * S)))));
            Check("sat-canonical-order-" + i, actual.SequenceEqual(RigidCollision.Between(y, x)));
            Payload.Add("geometry\tsat-seed-" + i + "\t" + (marginBand ? "margin" : "outside-margin") + "\t" + Cs(actual));
        }
        for (int scenario = 0; scenario < 16; scenario++)
        {
            var bodies = Enumerable.Range(1, 32).Select(id => new ContactBody(GBody((uint)id, (id & 1) == 0 ? RigidShape.Box : RigidShape.Sphere,
                (id & 1) == 0 ? new(S / 2, S / 2, S / 2) : new(S / 2, 0, 0), new(Position(), Position(), Position()), RandomQ()), id % 4 == 0)).ToArray();
            var world = new RigidContactWorld(bodies.Reverse());
            Check("sap-all-pairs-" + scenario, world.CandidatePairs.SequenceEqual(PairsOracle(bodies)));
            Payload.Add("geometry\tsap-" + scenario + "\t" + string.Join(';', world.CandidatePairs.Select(x => x.BodyA + "," + x.BodyB)));
        }
    }

    private static BigInteger[] Momentum(ContactBody[] bodies)
    {
        BigInteger[] sum = [0, 0, 0]; foreach (var body in bodies)
        { var b = body.State; sum[0] += (BigInteger)b.Definition.MassRaw * b.Velocity.XRaw; sum[1] += (BigInteger)b.Definition.MassRaw * b.Velocity.YRaw; sum[2] += (BigInteger)b.Definition.MassRaw * b.Velocity.ZRaw; } return sum;
    }
    private static BigInteger[] TotalAngular(ContactBody[] bodies)
    {
        BigInteger[] sum = [0, 0, 0]; foreach (var body in bodies)
        {
            var b = body.State; BigInteger px = (BigInteger)b.Definition.MassRaw * b.Velocity.XRaw, py = (BigInteger)b.Definition.MassRaw * b.Velocity.YRaw, pz = (BigInteger)b.Definition.MassRaw * b.Velocity.ZRaw;
            sum[0] += (BigInteger)b.AngularMomentum.XRaw * S * S + (BigInteger)b.Position.YRaw * pz - (BigInteger)b.Position.ZRaw * py;
            sum[1] += (BigInteger)b.AngularMomentum.YRaw * S * S + (BigInteger)b.Position.ZRaw * px - (BigInteger)b.Position.XRaw * pz;
            sum[2] += (BigInteger)b.AngularMomentum.ZRaw * S * S + (BigInteger)b.Position.XRaw * py - (BigInteger)b.Position.YRaw * px;
        } return sum;
    }
    private static BigInteger ContactEnergy(ContactBody[] bodies)
    {
        BigInteger sum = 0; foreach (var body in bodies)
        {
            if (body.IsStatic) continue; var b = body.State; var omega = OmegaOracle(b);
            sum += (BigInteger)b.Definition.MassRaw * ((BigInteger)b.Velocity.XRaw * b.Velocity.XRaw + (BigInteger)b.Velocity.YRaw * b.Velocity.YRaw + (BigInteger)b.Velocity.ZRaw * b.Velocity.ZRaw)
                + S * ((BigInteger)b.AngularMomentum.XRaw * omega.XRaw + (BigInteger)b.AngularMomentum.YRaw * omega.YRaw + (BigInteger)b.AngularMomentum.ZRaw * omega.ZRaw);
        } return sum;
    }
    private static void Conservation(string name, ContactBody[] before, ContactBody[] after, bool elastic)
    {
        var a = Momentum(before); var b = Momentum(after);
        Check(name + "-linear-momentum", a.Zip(b).All(v => BigInteger.Abs(v.First - v.Second) * 1_000_000 <= (BigInteger)S * S));
        a = TotalAngular(before); b = TotalAngular(after);
        Check(name + "-total-angular-momentum", a.Zip(b).All(v => BigInteger.Abs(v.First - v.Second) * 100_000 <= (BigInteger)S * S * S));
        var initial = ContactEnergy(before); var final = ContactEnergy(after);
        Check(name + "-energy", elastic ? BigInteger.Abs(final - initial) * 100_000 <= initial : final <= initial);
    }
    private static void RecordContact(string scenario, RigidContactWorld world, ContactImpulseEvent[] events)
    {
        byte[] bytes = world.Save(); string eventText = string.Join(';', events.Select(x => x.Substep.ToString(CultureInfo.InvariantCulture) + ":" + C(x.Contact) + ":" + I(x.NormalImpulseRaw)));
        Payload.Add("contacts\t" + scenario + "\t" + I(world.Tick) + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes) + "\t" + eventText);
    }
    private static void RejectContact(string name, RigidContactWorld world, Action action, string expected)
    {
        byte[] before = world.Save(); string? code = null; try { action(); } catch (RigidBodyException e) { code = e.Code; }
        Check(name + "-code", code == expected); Check(name + "-full-state", before.AsSpan().SequenceEqual(world.Save()));
    }
    private static void ContactResumeInput(RigidContactWorld world)
    {
        long sign = world.Tick % 32 < 16 ? 1 : -1;
        var events = world.Step([new(1, new(sign * S / 8, 0, 0), new(0, 0, sign * S / 32))]); RecordContact("contact-resume", world, events);
    }
    private static void ContactSuite(string output)
    {
        GeometrySuite();
        var ab = new ContactBody(GBody(1, RigidShape.Box, new(S, S, S)));
        var bb = new ContactBody(GBody(2, RigidShape.Sphere, new(S, 0, 0), new(2 * S, S / 2, 0), mass: 5 * S, velocity: new(-S, 0, 0)));
        var contact = RigidCollision.Between(ab.State, bb.State).Single();
        foreach (long e in new[] { 0L, S })
        {
            var result = RigidContactSolver.ResolveImpact(ab, bb, contact, e); long multiplier = e == 0 ? 1 : 2;
            long expectedImpulse = QuantizeRational((BigInteger)120 * multiplier * S, 79);
            Check("impact-effective-mass-" + e, Math.Abs(result.EffectiveMassRaw - QuantizeRational((BigInteger)79 * S, 120)) <= 128);
            Check("impact-impulse-oracle-" + e, Math.Abs(result.ImpulseRaw - expectedImpulse) <= 128);
            Check("impact-linear-oracle-" + e, Near(result.BodyA.State.Velocity, new(QuantizeRational(-(BigInteger)40 * multiplier * S, 79), 0, 0), 128)
                && Near(result.BodyB.State.Velocity, new(QuantizeRational(-(BigInteger)(e == 0 ? 55 : 31) * S, 79), 0, 0), 128));
            Check("impact-spin-oracle-" + e, Near(result.BodyA.State.AngularMomentum, new(0, 0, QuantizeRational((BigInteger)60 * multiplier * S, 79)), 128) && result.BodyB.State.AngularMomentum == default);
            Conservation("impact-" + e, [ab, bb], [result.BodyA, result.BodyB], e == S);
            if (e == 0) Check("impact-inelastic-energy-analytic", BigInteger.Abs(ContactEnergy([result.BodyA, result.BodyB]) * 158 - (BigInteger)275 * 2 * S * S * S) * 100_000 <= (BigInteger)158 * 2 * S * S * S);
            Payload.Add("contacts-math\timpact-" + e + "\t" + I(result.ImpulseRaw) + "\t" + V(result.BodyA.State.Velocity) + "\t" + V(result.BodyB.State.Velocity) + "\t" + V(result.BodyA.State.AngularMomentum));
            var world = new RigidContactWorld([bb, ab], settings: new(default, e)); var before = world.Bodies; var events = world.Step();
            Check("world-offcenter-angular-" + e, world.Bodies[0].State.AngularMomentum.ZRaw > S / 2 && world.Bodies[0].State.Orientation != PhysicsQuaternion.Identity && events.Length > 0);
            Conservation("world-impact-" + e, before, world.Bodies, e == S); RecordContact("offcenter-" + e, world, events);
        }
        var separating = RigidContactSolver.ResolveImpact(ab with { State = ab.State with { Velocity = new(-S, 0, 0) } }, bb with { State = bb.State with { Velocity = PhysicsVector3.UnitX } }, contact, S);
        Check("separating-no-attraction", separating.ImpulseRaw == 0);
        var plane = new RigidPlane(10, PhysicsVector3.UnitY, 0);
        var tippingQ = FixtureQuaternion(0, 0, .5, Math.Sqrt(3) / 2);
        long floorHeight = checked((long)Math.Round((1 + Math.Sqrt(3)) / 2 * S)) - R("0.001");
        var tipping = new RigidContactWorld([new(GBody(1, RigidShape.Box, new(S, S, S), new(0, floorHeight, 0), tippingQ, velocity: new(0, -S, 0)))], [plane]);
        var tippingEvents = tipping.Step(); var tipped = tipping.Bodies[0].State;
        Check("box-floor-positive-angular-impulse", tipped.AngularMomentum.ZRaw > S / 2 && Math.Abs(tipped.AngularMomentum.XRaw) <= R("0.001"));
        Check("box-floor-tangent-frictionless", Math.Abs(tipped.Velocity.XRaw) <= 64 && Math.Abs(tipped.Velocity.ZRaw) <= 64);
        Check("box-floor-final-depth", tipping.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw)); RecordContact("tipping-box", tipping, tippingEvents);
        Check("box-floor-independent-vertex-depth", PlaneDepthOracle(tipped) <= RigidContactWorld.MaximumResidualRaw);
        var resting = new RigidContactWorld([new(GBody(1, RigidShape.Box, new(S, S, S), new(0, S, 0)))], [plane], new(new(0, -8 * S, 0)));
        long maximumDepth = 0, maximumOmega = 0, maximumVy = 0;
        for (int n = 0; n < 512; n++)
        {
            var events = resting.Step(); RecordContact("resting-box", resting, events); var state = resting.Bodies[0].State;
            maximumDepth = Math.Max(maximumDepth, resting.Contacts.Select(c => c.PenetrationRaw).DefaultIfEmpty().Max());
            maximumOmega = Math.Max(maximumOmega, LengthOracle(OmegaOracle(state))); maximumVy = Math.Max(maximumVy, Math.Abs(state.Velocity.YRaw));
            Check("resting-depth-" + n, maximumDepth <= RigidContactWorld.MaximumResidualRaw);
            Check("resting-independent-vertex-depth-" + n, PlaneDepthOracle(state) <= RigidContactWorld.MaximumResidualRaw);
            Check("resting-angular-" + n, maximumOmega <= R("0.001")); Check("resting-vertical-" + n, maximumVy <= R("0.001"));
            Check("resting-frictionless-tangent-" + n, state.Velocity.XRaw == 0 && state.Velocity.ZRaw == 0);
        }
        var staticBox = new ContactBody(GBody(3, RigidShape.Box, new(S, S / 2, S), new(4 * S, S / 2, 0), FixtureQuaternion(0, Math.Sin(Math.PI / 8), 0, Math.Cos(Math.PI / 8))), true);
        var hittingStatic = new RigidContactWorld([new(GBody(1, RigidShape.Box, new(S / 2, S / 2, S / 2), new(2 * S, S / 2, 0), velocity: new(4 * S, 0, 0))), staticBox]);
        bool hit = false; var staticBefore = staticBox.State;
        for (int n = 0; n < 32; n++) { var events = hittingStatic.Step(); hit |= events.Length > 0; RecordContact("rotated-static-box", hittingStatic, events); }
        Check("rotated-static-hit", hit && hittingStatic.Bodies.Single(x => x.IsStatic).State == staticBefore);
        var lateBounds = new RigidContactWorld([new(GBody(1, RigidShape.Sphere, new(S / 2, 0, 0), velocity: PhysicsVector3.UnitX)), new(GBody(2, RigidShape.Sphere, new(S / 2, 0, 0), new(1024 * S, 0, 0), velocity: PhysicsVector3.UnitX))]);
        RejectContact("contact-late-integration-bounds", lateBounds, () => lateBounds.Step(), "RIGID_BOUNDS");
        var lateContact = new RigidContactWorld([
            new(GBody(1,RigidShape.Sphere,new(S/2,0,0),new(10*S,0,0),mass:S,velocity:PhysicsVector3.UnitX)),
            new(GBody(2,RigidShape.Sphere,new(S/2,0,0),new(11*S,0,0),mass:S,velocity:-PhysicsVector3.UnitX)),
            new(GBody(3,RigidShape.Box,new(S/8,S/8,S/8),mass:16*S)),
            new(GBody(4,RigidShape.Sphere,new(S/8,0,0),new(S/4,S/16,0),mass:S,velocity:new(-32*S,0,0)))
        ],settings:new(default,S));
        // J11b: a contact-generated overspeed is limited at the end of the sweep.
        var lateBefore = lateContact.Save();
        var lateReplay = RigidContactWorld.Load(lateBefore);
        lateContact.Step(); lateReplay.Step();
        var limits = lateContact.LastStatistics;
        Check("contact-late-angular-after-impulse-clamped", lateContact.Tick == 1 && limits.AngularClampCount > 0 &&
            limits.AngularClampedBodyCount > 0 && limits.MaximumPreClampAngularSpeedRaw > 16 * S &&
            lateContact.Bodies.All(b => RigidContactSolver.AngularVelocity(b).LengthRaw() <= 16 * S));
        Check("contact-late-angular-after-impulse-replayed", limits == lateReplay.LastStatistics &&
            lateContact.Save().AsSpan().SequenceEqual(lateReplay.Save()) && RigidContactWorld.Load(lateContact.Save()).LastStatistics == default);
        var deep = new RigidContactWorld([new(GBody(1, RigidShape.Box, new(S, S, S))), new(GBody(2, RigidShape.Box, new(S, S, S)))]);
        RejectContact("contact-deep-overlap", deep, () => deep.Step(), "CONTACT_DEEP_OVERLAP");
        var resumedWorld = new RigidContactWorld([new(GBody(1, RigidShape.Box, new(S, S, S), new(0, S, 0))), new(GBody(2, RigidShape.Sphere, new(S / 2, 0, 0), new(4 * S, 3 * S / 2, 0), mass: 5 * S)), staticBox], [plane], new(new(0, -8 * S, 0)));
        var reverseWorld = new RigidContactWorld(resumedWorld.Bodies.Reverse(), resumedWorld.Planes.Reverse(), resumedWorld.Settings);
        for (int n = 0; n < 64; n++)
        {
            ContactResumeInput(resumedWorld); var events = reverseWorld.Step([new(1, new((reverseWorld.Tick % 32 < 16 ? 1 : -1) * S / 8, 0, 0), new(0, 0, (reverseWorld.Tick % 32 < 16 ? 1 : -1) * S / 32))]);
            Check("contact-authoring-order-" + n, resumedWorld.Save().AsSpan().SequenceEqual(reverseWorld.Save()));
        }
        RejectContact("contact-static-input", resumedWorld, () => resumedWorld.Step(impulses: [new(1, PhysicsVector3.UnitX, default), new(3, PhysicsVector3.UnitX, default)]), "CONTACT_STATIC_INPUT");
        RejectContact("contact-unknown-input", resumedWorld, () => resumedWorld.Step([new(999, default, default)]), "CONTACT_UNKNOWN_BODY");
        RejectContact("contact-duplicate-input", resumedWorld, () => resumedWorld.Step([new(1, default, default), new(1, default, default)]), "CONTACT_INPUT_ID");
        var publicBodies = resumedWorld.Bodies; publicBodies[0] = default; var publicPlanes = resumedWorld.Planes; publicPlanes[0] = default; var publicContacts = resumedWorld.Contacts; if(publicContacts.Length>0) publicContacts[0]=default;
        Check("contact-public-copy-isolation", resumedWorld.Bodies[0].State.Definition.Id == 1 && resumedWorld.Planes[0] == plane);
        var badHash = resumedWorld.Save(); badHash[70] ^= 1; RejectContact("contact-save-hash", resumedWorld, () => resumedWorld.Restore(badHash), "CONTACT_SNAPSHOT_HASH");
        var badVersion = resumedWorld.Save(); badVersion[8] ^= 1; RejectContact("contact-save-version", resumedWorld, () => resumedWorld.Restore(Rehash(badVersion)), "CONTACT_SNAPSHOT_FORMAT");
        var badContract = resumedWorld.Save(); badContract[12] ^= 1; RejectContact("contact-save-contract", resumedWorld, () => resumedWorld.Restore(Rehash(badContract)), "CONTACT_SNAPSHOT_FORMAT");
        var badFlag = resumedWorld.Save(); badFlag[96] = 2; RejectContact("contact-save-flag", resumedWorld, () => resumedWorld.Restore(Rehash(badFlag)), "CONTACT_SNAPSHOT_FORMAT");
        var badStatic = resumedWorld.Save(); badStatic[96] = 1; RejectContact("contact-save-static-moving", resumedWorld, () => resumedWorld.Restore(Rehash(badStatic)), "CONTACT_STATIC_STATE");
        var badCount = resumedWorld.Save(); BinaryPrimitives.WriteUInt32LittleEndian(badCount.AsSpan(84), uint.MaxValue); RejectContact("contact-save-count", resumedWorld, () => resumedWorld.Restore(Rehash(badCount)), "CONTACT_SNAPSHOT_FORMAT");
        int freeOffset = 96 + resumedWorld.Bodies.Length; int freeLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(resumedWorld.Save().AsSpan(92)));
        void RehashNested(byte[] bytes) { SHA256.HashData(bytes.AsSpan(freeOffset, freeLength - 32), bytes.AsSpan(freeOffset + freeLength - 32, 32)); Rehash(bytes); }
        var badUnit = resumedWorld.Save(); badUnit.AsSpan(freeOffset + 56 + 88, 32).Clear(); RehashNested(badUnit);
        RejectContact("contact-save-nested-unit", resumedWorld, () => resumedWorld.Restore(badUnit), "RIGID_ORIENTATION");
        var badShape = resumedWorld.Save(); BinaryPrimitives.WriteUInt32LittleEndian(badShape.AsSpan(freeOffset + 60), 42); RehashNested(badShape);
        RejectContact("contact-save-nested-shape", resumedWorld, () => resumedWorld.Restore(badShape), "RIGID_DEFINITION");
        var badFreeTick = resumedWorld.Save(); BinaryPrimitives.WriteInt64LittleEndian(badFreeTick.AsSpan(freeOffset + 44), 1); RehashNested(badFreeTick);
        RejectContact("contact-save-nested-tick", resumedWorld, () => resumedWorld.Restore(badFreeTick), "CONTACT_SNAPSHOT_FORMAT");
        RejectContact("contact-save-extra", resumedWorld, () => resumedWorld.Restore([.. resumedWorld.Save(), 0]), "CONTACT_SNAPSHOT_FORMAT");
        var changedPose = new RigidContactWorld(resumedWorld.Bodies.Select(x => x.IsStatic ? x with { State = x.State with { Position = x.State.Position + PhysicsVector3.UnitX } } : x), [plane], resumedWorld.Settings);
        RejectContact("contact-save-static-pose", resumedWorld, () => resumedWorld.Restore(changedPose.Save()), "CONTACT_SNAPSHOT_TOPOLOGY");
        var changedSettings = new RigidContactWorld(resumedWorld.Bodies, [plane], new(default)); RejectContact("contact-save-settings", resumedWorld, () => resumedWorld.Restore(changedSettings.Save()), "CONTACT_SNAPSHOT_TOPOLOGY");
        var empty = new RigidContactWorld([]); empty.Step(); Check("contact-empty-save", RigidContactWorld.Load(empty.Save()).Save().AsSpan().SequenceEqual(empty.Save()));
        byte[] checkpoint = resumedWorld.Save(); File.WriteAllBytes(Path.Combine(output, "contact-resume-snapshot.bin"), checkpoint); int start = Payload.Count;
        var inProcessResume = RigidContactWorld.Load(checkpoint); Check("checkpoint-has-active-contact", resumedWorld.Contacts.Length > 0);
        for (int n = 0; n < 128; n++)
        {
            ContactResumeInput(resumedWorld); int row = Payload.Count - 1; ContactResumeInput(inProcessResume);
            Check("contact-suffix-inprocess-" + n, Payload[row] == Payload[^1]); Payload.RemoveAt(Payload.Count - 1);
        }
        File.WriteAllText(Path.Combine(output, "contact-resume-expected.tsv"), string.Join('\n', Payload.Skip(start)) + "\n", new UTF8Encoding(false)); File.WriteAllBytes(Path.Combine(output, "contact-resume-final.bin"), resumedWorld.Save());
        using var stream = File.Create(Path.Combine(output, "contact-metrics.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteNumber("restingTicks", 512); writer.WriteNumber("maximumRestingDepthRaw", maximumDepth); writer.WriteNumber("maximumRestingAngularSpeedRaw", maximumOmega); writer.WriteNumber("maximumRestingVerticalSpeedRaw", maximumVy); writer.WriteString("scope", "Declared frictionless fixtures only; not general stacks or performance certification."); writer.WriteEndObject();
    }
}
