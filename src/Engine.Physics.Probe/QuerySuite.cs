using System.Numerics;
using System.Security.Cryptography;
using Engine.Physics;

internal static partial class Program
{
    // Existing geometry oracle allowance, fixed before execution. Cast proximity
    // remains its separate 4096raw contract and is never added to ray tolerance.
    private const long QueryRayOracleRaw = 512, QueryCastProximityRaw = 4096;
    private static void RecordQuery(string name, RigidDynamicsWorld world, RigidQueryHit[] hits)
        => Payload.Add("query\t" + name + "\t" + Convert.ToHexStringLower(SHA256.HashData(world.Save())) + "\t" + string.Join(';', hits.Select(h =>
            $"{h.TargetId},{h.ChildId},{h.TriangleId},{h.SourceChildId},{h.FeatureId},{h.FractionRaw},{h.DistanceRaw},{V(h.Point)},{V(h.Normal)},{h.StartedInside},{h.ProximityBand}")));
    private static void QueryRejected(string name, string expected, RigidDynamicsWorld world, Action action)
    {
        var before = world.Save(); string code = "none";
        try { action(); } catch (RigidBodyException e) { code = e.Code; }
        Payload.Add("query-reject\t" + name + "\t" + expected + "\t" + code);
        Check(name + "-code", code == expected); Check(name + "-state-unchanged", before.AsSpan().SequenceEqual(world.Save()));
    }
    private static void QuerySuite()
    {
        RigidGeometry[] primitives = [RigidGeometry.Sphere(S / 4), RigidGeometry.Box(new(S / 4, S / 4, S / 4)), RigidGeometry.Capsule(S / 4, S / 2), RigidGeometry.Capsule(S / 4, 0)];
        for (int i = 0; i < primitives.Length; i++)
        {
            string name = "query-primitive-" + i; var target = ShapeBody(19, primitives[i], new(2 * S, 0, 0), isStatic: true); var world = new RigidDynamicsWorld([target]); var before = world.Save();
            var ray = world.Raycast(default, PhysicsVector3.UnitX, 4 * S); Check(name + "-ray-one", ray.Length == 1); var hit = ray.Single();
            Check(name + "-analytic-ray", hit.TargetId == 19 && hit.ChildId == 0 && hit.TriangleId == 0 && !hit.StartedInside && !hit.ProximityBand
                && Math.Abs(hit.DistanceRaw - 7 * S / 4) <= QueryRayOracleRaw && Near(hit.Point, new(7 * S / 4, 0, 0), QueryRayOracleRaw) && Near(hit.Normal, new(-S, 0, 0), QueryRayOracleRaw));
            var inside = world.Raycast(new(2 * S, 0, 0), PhysicsVector3.UnitX, 4 * S).Single();
            Check(name + "-ray-inside-zero", inside.StartedInside && inside.FractionRaw == 0 && inside.DistanceRaw == 0 && inside.Normal == default);
            var probe = ShapeBody(1, RigidGeometry.Sphere(S / 8), new(2 * S + 3 * S / 8, 0, 0));
            Check(name + "-overlap-exact-touch", world.Overlap(probe).Length == 1);
            Check(name + "-overlap-gap-one-raw", world.Overlap(probe with { State = probe.State with { Position = probe.State.Position + new PhysicsVector3(1, 0, 0) } }).Length == 0);
            var deep = probe with { State = probe.State with { Position = target.State.Position } };
            var deepHits = world.Overlap(deep); Check(name + "-deep-overlap-no-contact-rejection", deepHits.Length == 1 && deepHits[0].StartedInside && deepHits[0].Normal == default);
            var cast = world.ShapeCast(deep, new(S / 8, 0, 0));
            Check(name + "-deep-cast-initial", cast.Length == 1 && cast[0].FractionRaw == 0 && cast[0].StartedInside && !cast[0].ProximityBand);
            Check(name + "-queries-state-unchanged", before.AsSpan().SequenceEqual(world.Save())); RecordQuery(name, world, ray.Concat(deepHits).Concat(cast).ToArray());
            ray[0] = default; Check(name + "-returned-array-owned", world.Raycast(default, PhysicsVector3.UnitX, 4 * S).Single() == hit);
        }
        foreach (var geometry in new[] { primitives[0], primitives[3] })
        {
            var world = new RigidDynamicsWorld([ShapeBody(19, geometry, new(2 * S, 0, 0), isStatic: true)]);
            var tangent = world.Raycast(new(0, S / 4, 0), PhysicsVector3.UnitX, 4 * S).Single();
            Check("query-curved-tangent-" + geometry.ShapeKind, Math.Abs(tangent.DistanceRaw - 2 * S) <= QueryRayOracleRaw && Near(tangent.Normal, PhysicsVector3.UnitY, QueryRayOracleRaw));
        }
        var capsuleWorld = new RigidDynamicsWorld([ShapeBody(19, primitives[2], new(2 * S, 0, 0), isStatic: true)]);
        var axial = capsuleWorld.Raycast(new(2 * S, -2 * S, 0), PhysicsVector3.UnitY, 4 * S).Single();
        Check("query-capsule-axial-ray", Math.Abs(axial.DistanceRaw - 5 * S / 4) <= QueryRayOracleRaw && Near(axial.Normal, new(0, -S, 0), QueryRayOracleRaw));
        var horizontal = new PhysicsQuaternion(0, 0, 3037000500, 3037000500).Canonicalize();
        var littleBox = new RigidDynamicsWorld([ShapeBody(19, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), isStatic: true)]);
        var crossing = ShapeBody(1, RigidGeometry.Capsule(S / 8, 2 * S), q: horizontal);
        Check("query-capsule-segment-crosses-box-both-endpoints-outside", littleBox.Overlap(crossing).Length == 1);
        var deepBox = ShapeBody(1, RigidGeometry.Box(new(2 * S, 2 * S, 2 * S)));
        Check("query-box-deep-no-solver-budget", littleBox.Overlap(deepBox).Length == 1 && littleBox.ShapeCast(deepBox, default).Single().StartedInside);
        QueryAffineCases(); QueryCompoundCases(); QueryMeshPlaneCases(); QueryFilterCases();
    }
    private static void QueryAffineCases()
    {
        long w = QuantizeRational(HPSqrt(13 * HP * HP) * S, 4 * HP);
        var q = new PhysicsQuaternion(S / 4, S / 4, S / 4, w + 8).Canonicalize();
        var geometry = RigidGeometry.Box(new(S / 4, S / 2, 3 * S / 4)); var body = ShapeBody(19, geometry, q: q, isStatic: true); var world = new RigidDynamicsWorld([body]);
        // Independent scalar matrix polynomial oracle, followed by HP affine
        // planes. The inverse is not approximated by transpose/clamping.
        var m = MatrixOracle(q); HVec[] axes = [H(new(m.M11Raw, m.M21Raw, m.M31Raw)), H(new(m.M12Raw, m.M22Raw, m.M32Raw)), H(new(m.M13Raw, m.M23Raw, m.M33Raw))];
        HVec start = new(-2 * HP, 0, 0), direction = new(HP, 0, 0); BigInteger lower = 0, upper = 4 * HP; HVec chosen = default;
        for (int axis = 0; axis < 3; axis++) foreach (int sign in new[] { -1, 1 })
        {
            var n = HCross(axes[(axis + 1) % 3], axes[(axis + 2) % 3]) * (sign * HP);
            var face = axes[axis] * (axis == 0 ? HP / 4 : axis == 1 ? HP / 2 : 3 * HP / 4); face *= sign * HP;
            BigInteger side = HDot(n, start - face), speed = HDot(n, direction);
            if (speed < 0) { var t = HPRound(side * HP, -speed); if (t > lower) { lower = t; chosen = n; } }
            else if (speed > 0) upper = BigInteger.Min(upper, HPRound(-side * HP, speed));
        }
        var hit = world.Raycast(new(-2 * S, 0, 0), PhysicsVector3.UnitX, 4 * S).Single(); long expected = QuantizeRational(lower * S, HP);
        Check("query-affine-skew-ray-planes", lower >= 0 && lower <= upper && Math.Abs(hit.DistanceRaw - expected) <= QueryRayOracleRaw && Near(hit.Normal, BoundaryRounded(HNormal(chosen)), QueryRayOracleRaw));
        Check("query-affine-skew-deep-and-crossing", world.Overlap(ShapeBody(1, RigidGeometry.Sphere(S / 8))).Length == 1
            && world.Overlap(ShapeBody(1, RigidGeometry.Capsule(S / 8, 2 * S))).Length == 1
            && world.Overlap(ShapeBody(1, RigidGeometry.Sphere(S / 8), new(3 * S, 0, 0))).Length == 0);
        var source = ShapeBody(1, geometry, q: q);
        QueryRejected("query-cast-quaternion-8raw-gate", "QUERY_ORIENTATION", world, () => world.ShapeCast(source, default)); RecordQuery("affine", world, [hit]);
    }
    private static void QueryCompoundCases()
    {
        var geometry = RigidGeometry.Compound([new(5, RigidGeometry.Sphere(S / 4), new(0, -S / 2, 0), PhysicsQuaternion.Identity, S), new(29, RigidGeometry.Sphere(S / 4), new(0, S / 2, 0), PhysicsQuaternion.Identity, S)]);
        var world = new RigidDynamicsWorld([ShapeBody(19, geometry, new(2 * S, 0, 0), isStatic: true)]);
        var ray = world.Raycast(new(0, -S / 2, 0), PhysicsVector3.UnitX, 4 * S).Single(); Check("query-compound-ray-child", ray.ChildId == 5 && Math.Abs(ray.DistanceRaw - 7 * S / 4) <= QueryRayOracleRaw);
        var overlap = world.Overlap(ShapeBody(1, RigidGeometry.Capsule(S / 8, S), new(2 * S, 0, 0)));
        Check("query-compound-overlap-each-child", overlap.Select(h => h.ChildId).SequenceEqual(new uint[] { 5, 29 }));
        var source = ShapeBody(1, geometry, new(2 * S, 0, 0)); var initial = world.ShapeCast(source, default);
        Check("query-compound-source-child-identity", initial.Select(h => (h.ChildId, h.SourceChildId)).SequenceEqual(new (uint, uint)[] { (5, 5), (29, 29) })); RecordQuery("compound", world, overlap.Concat(initial).ToArray());
    }
    private static void QueryMeshPlaneCases()
    {
        var floor = new RigidStaticMeshCollider(100, BoundarySquare(RigidMeshSidedness.FrontOnly), default); var world = new RigidDynamicsWorld([], meshes: [floor]); var before = world.Save();
        var ray = world.Raycast(new(0, S, 0), new(0, -S, 0), 2 * S);
        Check("query-mesh-ray-finite-triangle-tie", ray.Length == 2 && ray.Select(h => h.TriangleId).SequenceEqual(new uint[] { 7, 29 }) && ray.All(h => h.DistanceRaw == S && h.Normal == PhysicsVector3.UnitY));
        Check("query-mesh-front-only-back-ray-miss", world.Raycast(new(0, -S, 0), PhysicsVector3.UnitY, 2 * S).Length == 0);
        foreach (var direction in new[] { PhysicsVector3.UnitY, new PhysicsVector3(0, -S, 0), PhysicsVector3.UnitX })
        {
            var initial = world.Raycast(default, direction, S);
            Check("query-mesh-front-only-initial-boundary-" + V(direction), initial.Length == 2 && initial.All(h => h.StartedInside && h.FractionRaw == 0 && h.Normal == default));
        }
        Check("query-mesh-finite-miss", world.Raycast(new(2 * S, S, 0), new(0, -S, 0), 2 * S).Length == 0);
        var behind = ShapeBody(1, RigidGeometry.Sphere(S / 8), new(0, -S / 16, 0));
        Check("query-mesh-overlap-two-sided-back", world.Overlap(behind).Length == 2);
        Check("query-mesh-cast-initial-back-overlap", world.ShapeCast(behind, new(0, S / 8, 0)).All(h => h.StartedInside && h.FractionRaw == 0 && h.Normal == default && !h.ProximityBand)
            && world.ShapeCast(behind, default).Length == 2);
        Check("query-mesh-deep-capsule-zero-axis-crossing", world.Overlap(ShapeBody(1, RigidGeometry.Capsule(S / 8, 4 * S))).Length == 2);
        var backCast = behind with { State = behind.State with { Position = new(0, -S / 4, 0) } };
        Check("query-mesh-back-outward-cast-miss", world.ShapeCast(backCast, new(0, S / 8, 0)).Length == 0);
        var source = ShapeBody(1, RigidGeometry.Sphere(S / 8), new(0, 3 * S / 16, 0)); var cast = world.ShapeCast(source, new(0, -S / 8, 0));
        Check("query-mesh-translation-cast", cast.Length > 0 && cast.All(h => !h.StartedInside && h.ProximityBand
            && Math.Abs(3 * S / 16 - QuantizeRational((BigInteger)(S / 8) * h.FractionRaw, S) - S / 8) <= QueryCastProximityRaw
            && Near(h.Normal, PhysicsVector3.UnitY, QueryCastProximityRaw)));
        var plane = new RigidDynamicsWorld([], [new(100, PhysicsVector3.UnitY, 0)]); var planeRay = plane.Raycast(new(0, S, 0), new(0, -S, 0), 2 * S).Single();
        Check("query-plane-ray-halfspace", planeRay.DistanceRaw == S && planeRay.Normal == PhysicsVector3.UnitY && plane.Raycast(new(0, -S, 0), PhysicsVector3.UnitX, S).Single().StartedInside);
        Check("query-plane-overlap-deep", plane.Overlap(ShapeBody(1, RigidGeometry.Sphere(S / 8), new(0, -4 * S, 0))).Length == 1);
        Check("query-mesh-state-unchanged", before.AsSpan().SequenceEqual(world.Save())); RecordQuery("mesh", world, ray.Concat(cast).ToArray()); RecordQuery("plane", plane, [planeRay]);
        QueryRejected("query-ray-zero-direction", "QUERY_DIRECTION", world, () => world.Raycast(default, default, S));
        QueryRejected("query-ray-distance-bound", "QUERY_DISTANCE", world, () => world.Raycast(default, PhysicsVector3.UnitX, 64 * S + 1));
        QueryRejected("query-ray-origin-bound", "QUERY_BOUNDS", world, () => world.Raycast(new(1024 * S + 1, 0, 0), PhysicsVector3.UnitX, S));
        QueryRejected("query-cast-translation-bound", "QUERY_TRANSLATION", world, () => world.ShapeCast(source, new(S / 8 + 1, 0, 0)));
    }
    private static void QueryFilterCases()
    {
        ContactBody[] bodies = [ShapeBody(19, RigidGeometry.Sphere(S / 4), new(2 * S, 0, 0), isStatic: true), ShapeBody(7, RigidGeometry.Box(new(S / 4, S / 4, S / 4)), new(2 * S, 0, 0), isStatic: true)];
        var plain = new RigidDynamicsWorld(bodies); var reverse = new RigidDynamicsWorld(bodies.Reverse());
        var all = plain.Raycast(default, PhysicsVector3.UnitX, 4 * S);
        Check("query-ray-raw-time-id-tie", all.Select(h => h.TargetId).SequenceEqual(new uint[] { 7, 19 }) && all.Select(h => h.FractionRaw).Distinct().Count() == 1);
        Check("query-author-order", all.SequenceEqual(reverse.Raycast(default, PhysicsVector3.UnitX, 4 * S)) && plain.Save().AsSpan().SequenceEqual(reverse.Save()));
        var config = new RigidCollisionConfiguration([new(19, 2, 1, true), new(7, 8, 1)], [new(7, 19)]); var world = new RigidDynamicsWorld(bodies, collision: config); var before = world.Save();
        Check("query-layer-mask-trigger-included", world.Raycast(default, PhysicsVector3.UnitX, 4 * S, new(1, 2)).Select(h => h.TargetId).SequenceEqual(new uint[] { 19 }));
        Check("query-trigger-excluded", world.Raycast(default, PhysicsVector3.UnitX, 4 * S, new(1, 2, IncludeTriggers: false)).Length == 0);
        Check("query-symmetric-mask", world.Raycast(default, PhysicsVector3.UnitX, 4 * S, new(2, uint.MaxValue)).Length == 0);
        Check("query-source-and-disabled-pair", world.Raycast(default, PhysicsVector3.UnitX, 4 * S, new(1, uint.MaxValue, 7)).Length == 0);
        var source = ShapeBody(1, RigidGeometry.Sphere(S / 8), new(2 * S, 0, 0));
        Check("query-filter-applies-overlap-cast", world.Overlap(source, new(1, 2)).Select(h => h.TargetId).SequenceEqual(new uint[] { 19 }) && world.ShapeCast(source, default, new(1, 2, IncludeTriggers: false)).Length == 0);
        QueryRejected("query-unknown-source", "QUERY_FILTER_SOURCE", world, () => world.Raycast(default, PhysicsVector3.UnitX, S, new(1, uint.MaxValue, 999)));
        QueryRejected("query-non-onebit-layer", "QUERY_FILTER_LAYER", world, () => world.Overlap(source, new(3, uint.MaxValue)));
        Check("query-filter-state-unchanged", before.AsSpan().SequenceEqual(world.Save())); RecordQuery("filter", world, all);
    }
}
