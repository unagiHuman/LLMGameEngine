using System.Numerics;
using Engine.Physics;

internal static partial class Program
{
    private static RigidContact[] CapsuleFixture(string name, ContactBody a, ContactBody b, int expected)
    {
        var contacts = RigidShapeCollision.Between(a, b);
        Check(name + "-count", contacts.Length == expected);
        Check(name + "-canonical-authoring", contacts.SequenceEqual(RigidShapeCollision.Between(b, a)));
        Check(name + "-keys", contacts.Select(c => (c.BodyA, c.BodyB, c.ChildA, c.ChildB, c.FeatureId)).Distinct().Count() == contacts.Length
            && contacts.SequenceEqual(contacts.OrderBy(c => c.BodyA).ThenBy(c => c.BodyB).ThenBy(c => c.ChildA).ThenBy(c => c.ChildB).ThenBy(c => c.FeatureId)));
        Check(name + "-unit", contacts.All(c => BigInteger.Abs(DotOracle(c.Normal, c.Normal) - S) <= 8));
        Payload.Add("capsule-geometry\t" + name + "\t" + ShapeContacts(contacts));
        return contacts;
    }

    // Independent Q128 convex minimization. Production uses rational active-set
    // segment/box cuts and a finite-segment determinant; neither is used here.
    private static (HVec Start, HVec Travel) CapsuleOracleSegment(ContactBody body)
    {
        long half = body.State.Definition.Shape == RigidShape.Capsule ? body.State.Definition.Dimensions.YRaw : 0;
        var axis = HFrame(body.State.Orientation)[1]; var offset = axis * ((BigInteger)half * HP / S);
        return (H(body.State.Position) - offset, offset * (2 * HP));
    }
    private static BigInteger CapsuleTernary(Func<BigInteger, BigInteger> squaredDistance)
    {
        BigInteger lo = 0, hi = HP;
        for (int i = 0; i < 240 && hi - lo > 3; i++)
        {
            var third = (hi - lo) / 3; var left = lo + third; var right = hi - third;
            if (squaredDistance(left) <= squaredDistance(right)) hi = right; else lo = left;
        }
        var t = (lo + hi) / 2;
        if (squaredDistance(0) < squaredDistance(t)) t = 0;
        if (squaredDistance(HP) < squaredDistance(t)) t = HP;
        return t;
    }
    private static HVec CapsuleNearestOnSegment(HVec p, (HVec Start, HVec Travel) segment)
    {
        var square = HDot(segment.Travel, segment.Travel);
        var t = square == 0 ? BigInteger.Zero : HPRound(HDot(p - segment.Start, segment.Travel) * HP, square);
        return segment.Start + segment.Travel * BigInteger.Clamp(t, 0, HP);
    }
    private static (BigInteger Gap, HVec Delta) CapsulePairOracle(ContactBody a, ContactBody b)
    {
        var x = CapsuleOracleSegment(a); var y = CapsuleOracleSegment(b);
        HVec Delta(BigInteger t) { var p = x.Start + x.Travel * t; return CapsuleNearestOnSegment(p, y) - p; }
        BigInteger Square(BigInteger t) { var d = Delta(t); return HDot(d, d); }
        var selected = CapsuleTernary(Square); var delta = Delta(selected);
        var gap = HPSqrt(HDot(delta, delta) * HP) - (BigInteger)(a.State.Definition.Dimensions.XRaw + b.State.Definition.Dimensions.XRaw) * HP / S;
        return (gap, delta);
    }
    private static (BigInteger Gap, HVec Delta) CapsuleBoxOracle(ContactBody capsule, ContactBody box)
    {
        var segment = CapsuleOracleSegment(capsule); var center = H(box.State.Position);
        var axes = HFrame(box.State.Orientation).Select(HNormal).ToArray();
        long[] sizes = [box.State.Definition.Dimensions.XRaw, box.State.Definition.Dimensions.YRaw, box.State.Definition.Dimensions.ZRaw];
        HVec Delta(BigInteger t)
        {
            var p = segment.Start + segment.Travel * t; var local = p - center; var closest = center;
            for (int i = 0; i < 3; i++) { var extent = (BigInteger)sizes[i] * HP / S; closest += axes[i] * BigInteger.Clamp(HDot(local, axes[i]), -extent, extent); }
            return closest - p;
        }
        BigInteger Square(BigInteger t) { var d = Delta(t); return HDot(d, d); }
        var selected = CapsuleTernary(Square); var delta = Delta(selected);
        return (HPSqrt(HDot(delta, delta) * HP) - (BigInteger)capsule.State.Definition.Dimensions.XRaw * HP / S, delta);
    }
    private static void CapsuleOracleCheck(string name, RigidContact[] contacts, (BigInteger Gap, HVec Delta) oracle)
    {
        bool margin = BigInteger.Abs(oracle.Gap) * S <= 4096 * HP;
        Check(name + "-independent-classification", margin || (contacts.Length > 0) == (oracle.Gap < 0));
        long depth = oracle.Gap < 0 ? checked((long)HPRound(-oracle.Gap * S, HP)) : 0;
        Check(name + "-independent-depth", contacts.All(c => BigInteger.Abs((BigInteger)c.PenetrationRaw - depth) <= 4096));
        if (oracle.Delta != default)
        {
            var n = HNormal(oracle.Delta); var expected = new PhysicsVector3(checked((long)HPRound(n.X * S, HP)), checked((long)HPRound(n.Y * S, HP)), checked((long)HPRound(n.Z * S, HP)));
            Check(name + "-independent-normal", contacts.All(c => Near(c.Normal, expected, 4096)));
        }
        Payload.Add("capsule-oracle\t" + name + "\t" + (margin ? "margin" : "outside-margin") + "\t" + oracle.Gap + "\t" + ShapeContacts(contacts));
    }
    private static void CapsuleCollisionSuite()
    {
        var capsule = RigidGeometry.Capsule(S / 2, S); var sphere = RigidGeometry.Sphere(S / 2);
        var a = ShapeBody(1, capsule);
        var sideBody = ShapeBody(2, sphere, new(3 * S / 4, S / 2, 0));
        var side = CapsuleFixture("capsule-sphere-side", a, sideBody, 1);
        Check("capsule-sphere-side-analytic", side[0].Point == new PhysicsVector3(3 * S / 8, S / 2, 0) && side[0].Normal == PhysicsVector3.UnitX && side[0].PenetrationRaw == S / 4);
        CapsuleOracleCheck("capsule-sphere-side", side, CapsulePairOracle(a, sideBody));
        var endBody = ShapeBody(2, sphere, new(0, 7 * S / 4, 0));
        var end = CapsuleFixture("capsule-sphere-end", a, endBody, 1);
        Check("capsule-sphere-end-analytic", end[0].Point == new PhysicsVector3(0, 11 * S / 8, 0) && end[0].Normal == PhysicsVector3.UnitY && end[0].PenetrationRaw == S / 4);
        CapsuleOracleCheck("capsule-sphere-end", end, CapsulePairOracle(a, endBody));
        CapsuleFixture("capsule-sphere-end-separated", a, ShapeBody(2, sphere, new(0, 9 * S / 4, 0)), 0);
        foreach (long gap in new[] { 64L, 65L }) CapsuleFixture("capsule-sphere-skin-" + gap, a, ShapeBody(2, sphere, new(S + gap, 0, 0)), gap == 64 ? 1 : 0);
        var parallelBody = ShapeBody(2, capsule, new(3 * S / 4, S / 2, 0));
        var parallel = CapsuleFixture("capsule-parallel", a, parallelBody, 2);
        Check("capsule-parallel-witness", parallel.All(c => c.Normal == PhysicsVector3.UnitX && c.PenetrationRaw == S / 4)
            && parallel.Select(c => c.Point).ToHashSet().SetEquals([new(3 * S / 8, -S / 2, 0), new(3 * S / 8, S, 0)]));
        CapsuleOracleCheck("capsule-parallel", parallel, CapsulePairOracle(a, parallelBody));
        var crossingBody = ShapeBody(2, capsule, new(0, 0, 3 * S / 4), q: FixtureQuaternion(0, 0, .6, .8));
        var crossing = CapsuleFixture("capsule-crossing", a, crossingBody, 1);
        Check("capsule-crossing-analytic", Near(crossing[0].Normal, PhysicsVector3.UnitZ, 8) && crossing[0].PenetrationRaw == S / 4 && Near(crossing[0].Point, new(0, 0, 3 * S / 8), 8));
        CapsuleOracleCheck("capsule-crossing", crossing, CapsulePairOracle(a, crossingBody));
        var coincident = CapsuleFixture("capsule-coincident", a, ShapeBody(2, RigidGeometry.Capsule(S / 2, S / 2)), 2);
        Check("capsule-coincident-fixed-seed", coincident.All(c => c.Normal == PhysicsVector3.UnitX && c.PenetrationRaw == S)
            && coincident.Select(c => c.Point).ToHashSet().SetEquals([new(0, -S / 2, 0), new(0, S / 2, 0)]));
        var antiparallel = CapsuleFixture("capsule-antiparallel", a, ShapeBody(2, capsule, new(3 * S / 4, 0, 0), q: new(S, 0, 0, 0)), 2);
        Check("capsule-antiparallel-witness", antiparallel.All(c => c.Normal == PhysicsVector3.UnitX && c.PenetrationRaw == S / 4)
            && antiparallel.Select(c => c.Point).ToHashSet().SetEquals([new(3 * S / 8, -S, 0), new(3 * S / 8, S, 0)]));
        var capEnd = CapsuleFixture("capsule-capsule-end-touch", a, ShapeBody(2, capsule, new(0, 3 * S, 0)), 1);
        Check("capsule-capsule-end-touch-analytic", capEnd[0].Normal == PhysicsVector3.UnitY && capEnd[0].Point == new PhysicsVector3(0, 3 * S / 2, 0) && capEnd[0].PenetrationRaw == 0);
        var tinyAxes = RigidShapeCollision.Between(a, ShapeBody(2, capsule, new(3 * S / 4, 0, 0), q: new(1, 0, 0, S)));
        Check("capsule-unrounded-nearparallel", tinyAxes.Length > 0 && tinyAxes.All(c => BigInteger.Abs(DotOracle(c.Normal, c.Normal) - S) <= 8));
        Payload.Add("capsule-geometry\tnearparallel\t" + ShapeContacts(tinyAxes));

        var boxGeometry = RigidGeometry.Box(new(S, S, S)); var box = ShapeBody(2, boxGeometry);
        var faceCapsule = ShapeBody(1, RigidGeometry.Capsule(S / 2, S / 2), new(R("1.4"), 0, 0));
        var face = CapsuleFixture("capsule-box-face", faceCapsule, box, 2);
        Check("capsule-box-face-witness", face.All(c => Near(c.Point, new(R("0.95"), c.Point.YRaw, 0), 2) && c.Normal == -PhysicsVector3.UnitX && Math.Abs(c.PenetrationRaw - R("0.1")) <= 2)
            && face.Select(c => c.Point.YRaw).ToHashSet().SetEquals([-S / 2, S / 2]));
        CapsuleOracleCheck("capsule-box-face", face, CapsuleBoxOracle(faceCapsule, box));
        foreach (long gap in new[] { 64L, 65L }) CapsuleFixture("capsule-box-skin-" + gap,
            ShapeBody(1, RigidGeometry.Capsule(S / 2, S / 2), new(3 * S / 2 + gap, 0, 0)), box, gap == 64 ? 2 : 0);
        var edgeCapsule = ShapeBody(1, RigidGeometry.Capsule(S / 2, S / 2), new(R("-1.3"), 0, R("1.3")));
        var edge = CapsuleFixture("capsule-box-edge", edgeCapsule, box, 2); CapsuleOracleCheck("capsule-box-edge", edge, CapsuleBoxOracle(edgeCapsule, box));
        var cornerCapsule = ShapeBody(1, RigidGeometry.Capsule(3 * S / 4, S / 4), new(R("-1.3"), 7 * S / 4, R("1.3")));
        var corner = CapsuleFixture("capsule-box-corner", cornerCapsule, box, 1); CapsuleOracleCheck("capsule-box-corner", corner, CapsuleBoxOracle(cornerCapsule, box));
        var rotate = FixtureQuaternion(0, 0, .6, .8);
        var rotatedBox = ShapeBody(2, RigidGeometry.Box(new(S, 2 * S, S)), q: rotate);
        var rotatedCapsule = ShapeBody(1, capsule, new(R("0.42"), R("1.44"), 0), q: rotate);
        var rotatedFace = CapsuleFixture("capsule-rotated-box-face", rotatedCapsule, rotatedBox, 2);
        CapsuleOracleCheck("capsule-rotated-box-face", rotatedFace, CapsuleBoxOracle(rotatedCapsule, rotatedBox));
        Check("capsule-rotated-box-face-budget", rotatedFace.All(c => c.PenetrationRaw <= 4096 && Near(c.Normal, new(R("-0.28"), R("-0.96"), 0), 4096)));
        var longCapsule = ShapeBody(1, RigidGeometry.Capsule(S / 4, 4 * S));
        var inside = CapsuleFixture("capsule-box-whole-segment-inside", longCapsule, box, 2);
        Check("capsule-box-whole-segment-exit", inside.All(c => c.Normal == PhysicsVector3.UnitX && c.PenetrationRaw == 5 * S / 4)
            && inside.Select(c => c.Point).ToHashSet().SetEquals([new(-3 * S / 8, -S, 0), new(-3 * S / 8, S, 0)]));
        var capBounds = RigidShapeCollision.Bounds(ShapeBody(1, capsule));
        Check("capsule-authoring-bounds", RigidShapeGeometry.BoundsAuthoring(capsule) == new PhysicsAabb(new(-S / 2, -3 * S / 2, -S / 2), new(S / 2, 3 * S / 2, S / 2)));
        Check("capsule-query-bounds-skin", capBounds == new PhysicsAabb(new(-S / 2 - 64, -3 * S / 2 - 64, -S / 2 - 64), new(S / 2 + 64, 3 * S / 2 + 64, S / 2 + 64)));

        var plane = new RigidPlane(10, PhysicsVector3.UnitY, 0);
        var vertical = RigidShapeCollision.AgainstPlane(ShapeBody(1, capsule, new(0, R("1.4"), 0)), plane);
        Check("capsule-plane-vertical-single", vertical.Length == 1 && vertical[0].Normal == -PhysicsVector3.UnitY && Math.Abs(vertical[0].PenetrationRaw - R("0.1")) <= 2);
        var quarter = FixtureQuaternion(0, 0, 1, 1);
        var horizontal = RigidShapeCollision.AgainstPlane(ShapeBody(1, capsule, new(0, S / 2, 0), q: quarter), plane);
        Check("capsule-plane-horizontal-two", horizontal.Length == 2 && horizontal.All(c => c.Normal == -PhysicsVector3.UnitY && c.PenetrationRaw <= 8)
            && horizontal.Select(c => c.Point.XRaw).Distinct().Count() == 2);
        Payload.Add("capsule-geometry\tplane-vertical\t" + ShapeContacts(vertical)); Payload.Add("capsule-geometry\tplane-horizontal\t" + ShapeContacts(horizontal));
        foreach (long gap in new[] { 64L, 65L })
        {
            var contacts = RigidShapeCollision.AgainstPlane(ShapeBody(1, capsule, new(0, 3 * S / 2 + gap, 0)), plane);
            Check("capsule-plane-skin-" + gap, contacts.Length == (gap == 64 ? 1 : 0)); Payload.Add("capsule-geometry\tplane-skin-" + gap + "\t" + ShapeContacts(contacts));
        }
        var authoredPlane = new RigidPlane(10, new(S + 32, 0, 0), S);
        long intercept = QuantizeRational((BigInteger)S * S, S + 32);
        var planeCapsule = RigidShapeCollision.AgainstPlane(ShapeBody(1, RigidGeometry.Capsule(S / 2, S / 2), new(intercept + S / 2, 0, 0)), authoredPlane);
        Check("capsule-plane-normal-offset-equation", planeCapsule.Length == 2 && planeCapsule.All(c => c.Normal == -PhysicsVector3.UnitX && Math.Abs(c.Point.XRaw - intercept) <= 2 && c.PenetrationRaw <= 2));
        var zeroCapsule = ShapeBody(1, RigidGeometry.Capsule(S / 2, 0), new(S / 4, 0, 0));
        var zeroSphere = ShapeBody(1, sphere, new(S / 4, 0, 0));
        foreach (var target in new[] { sideBody, parallelBody, box })
            Check("capsule-zero-segment-sphere-equivalence-" + target.State.Definition.Shape, RigidShapeCollision.Between(zeroCapsule, target).SequenceEqual(RigidShapeCollision.Between(zeroSphere, target)));
        Check("capsule-zero-segment-plane-equivalence", RigidShapeCollision.AgainstPlane(zeroCapsule, plane).SequenceEqual(RigidShapeCollision.AgainstPlane(zeroSphere, plane)));

        // Random orientations/positions use Q128 distance minimization, with the
        // frozen 4096raw classification band explicitly recorded in payload.
        uint seed = 0x59f260c7;
        uint Next() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return seed; }
        PhysicsQuaternion RandomQ() => SignedCanonical(NormalizeOracle(new((long)Next() - int.MaxValue, (long)Next() - int.MaxValue, (long)Next() - int.MaxValue, (long)Next() - int.MaxValue)));
        long Coordinate() => ((long)(Next() % 4096) - 2048) * S / 1024;
        for (int i = 0; i < 32; i++)
        {
            var x = ShapeBody(1, RigidGeometry.Capsule(S / 4 + (long)(Next() % 768) * S / 1024, (long)(Next() % 1536) * S / 1024), q: RandomQ());
            var y = ShapeBody(2, RigidGeometry.Capsule(S / 4 + (long)(Next() % 768) * S / 1024, (long)(Next() % 1536) * S / 1024), new(Coordinate(), Coordinate(), Coordinate()), q: RandomQ());
            var contacts = RigidShapeCollision.Between(x, y); CapsuleOracleCheck("capsule-pair-seed-" + i, contacts, CapsulePairOracle(x, y));
            Check("capsule-pair-seed-unit-order-" + i, contacts.All(c => BigInteger.Abs(DotOracle(c.Normal, c.Normal) - S) <= 8) && contacts.SequenceEqual(RigidShapeCollision.Between(y, x)));
            var z = ShapeBody(2, RigidGeometry.Box(new(S / 2, 3 * S / 4, S)), new(Coordinate(), Coordinate(), Coordinate()), q: RandomQ());
            var oracle = CapsuleBoxOracle(x, z); var boxContacts = RigidShapeCollision.Between(x, z);
            // Intersections use the specified whole-segment face escape rule,
            // rather than the unsigned external-distance oracle.
            if (oracle.Delta != default && HDot(oracle.Delta, oracle.Delta) > HP * 4096 * 4096 / ((BigInteger)S * S)) CapsuleOracleCheck("capsule-box-seed-" + i, boxContacts, oracle);
            else Check("capsule-box-seed-intersection-" + i, boxContacts.Length > 0);
            Check("capsule-box-seed-unit-order-" + i, boxContacts.All(c => BigInteger.Abs(DotOracle(c.Normal, c.Normal) - S) <= 8) && boxContacts.SequenceEqual(RigidShapeCollision.Between(z, x)));
            Payload.Add("capsule-geometry\tbox-seed-" + i + "\t" + ShapeContacts(boxContacts));
        }

        var children = new[] { new RigidShapeChild(9, RigidGeometry.Sphere(S / 4), new(-S, 0, 0), PhysicsQuaternion.Identity, S),
            new RigidShapeChild(2, RigidGeometry.Capsule(S / 4, S / 2), new(S, 0, 0), PhysicsQuaternion.Identity, S) };
        var compound = RigidGeometry.Compound(children);
        var compoundContacts = CapsuleFixture("compound-child-key", ShapeBody(1, compound), ShapeBody(2, sphere, new(3 * S / 2, 0, 0)), 1);
        Check("compound-only-touching-child", compoundContacts[0].ChildA == 2 && compoundContacts[0].ChildB == 0);
        Check("compound-authoring-sort", compound.Children.Select(c => c.Id).SequenceEqual(new uint[] { 2, 9 }));
        var equivalent = RigidGeometry.Compound(children.Reverse().Select(c => c with { LocalOrientation = -c.LocalOrientation }));
        Check("compound-structural-canonical-equality", compound.Equals(equivalent) && compound.GetHashCode() == equivalent.GetHashCode());
        var originalInertia = compound.UnitInertia; children[0] = children[0] with { LocalPosition = default }; var copy = compound.Children; copy[0] = copy[0] with { Id = 99 };
        Check("compound-owned-input-and-output", compound.Equals(equivalent) && compound.UnitInertia == originalInertia);
        var compoundBounds = RigidShapeGeometry.BoundsAuthoring(compound);
        Check("compound-union-bounds", compoundBounds == new PhysicsAabb(new(-5 * S / 4, -3 * S / 4, -S / 4), new(5 * S / 4, 3 * S / 4, S / 4)));
        var repeatedBoxes = RigidGeometry.Compound(Enumerable.Range(0, 8).Select(i => new RigidShapeChild(uint.MaxValue - (uint)i,
            RigidGeometry.Box(new(S / 2, S / 2, S / 2)), default, PhysicsQuaternion.Identity, S)));
        var maximum = CapsuleFixture("compound-eight-by-eight-four-manifold", ShapeBody(1, repeatedBoxes), ShapeBody(2, repeatedBoxes, new(7 * S / 8, 0, 0)), 256);
        Check("compound-pair-cap-inclusive", maximum.GroupBy(c => (c.ChildA, c.ChildB)).Count() == 64 && maximum.GroupBy(c => (c.ChildA, c.ChildB)).All(g => g.Count() == 4));

        var boundaryGeometry = RigidGeometry.Compound([new(1, sphere, new(-8 * S, 0, 0), PhysicsQuaternion.Identity, S), new(2, sphere, new(8 * S, 0, 0), PhysicsQuaternion.Identity, S)]);
        var boundary = ShapeBody(1, boundaryGeometry, new(1024 * S, 0, 0));
        var boundaryContacts = RigidShapeCollision.AgainstPlane(boundary, new(10, -PhysicsVector3.UnitX, -1024 * S));
        Check("compound-child-beyond-root-bound", boundaryContacts.Length == 1 && boundaryContacts[0].ChildA == 2 && boundaryContacts[0].Point.XRaw == 4113 * S / 4);
        Check("compound-shared-point-1040-bound", boundaryContacts.All(c => Math.Abs(c.Point.XRaw) <= 1040 * S && Math.Abs(c.Point.YRaw) <= 1040 * S && Math.Abs(c.Point.ZRaw) <= 1040 * S));
        var legacyLarge = new ContactBody(GBody(2, RigidShape.Sphere, new(8 * S, 0, 0), new(1024 * S, 0, 0)));
        var mixed = CapsuleFixture("compound-legacy-eight-meters", boundary, legacyLarge, 2);
        Check("compound-legacy-child-keys", mixed.Select(c => c.ChildA).SequenceEqual(new uint[] { 1, 2 }) && mixed.All(c => c.PenetrationRaw == S / 2));
        Payload.Add("capsule-geometry\tcompound-boundary-plane\t" + ShapeContacts(boundaryContacts));

        Check("compound-centroid-64-inclusive", RigidGeometry.Compound([new(1, sphere, new(64, 0, 0), PhysicsQuaternion.Identity, S)]).Children[0].LocalPosition.XRaw == 64);
        ShapeRejected("compound-centroid-65-reject", () => RigidGeometry.Compound([new(1, sphere, new(65, 0, 0), PhysicsQuaternion.Identity, S)]));
        ShapeRejected("compound-radial-bound-rotatable", () => RigidGeometry.Compound([new(1, RigidGeometry.Sphere(4 * S), new(8 * S, 8 * S, 8 * S), PhysicsQuaternion.Identity, S),
            new(2, RigidGeometry.Sphere(4 * S), new(-8 * S, -8 * S, -8 * S), PhysicsQuaternion.Identity, S)]));
    }
}
