using System.Numerics;
using Engine.Physics;

internal static partial class Program
{
    // Existing Mesh oracle allowance, frozen before this suite's first execution.
    private const long MeshBoundaryGeometryBudgetRaw = 512;
    private static RigidStaticMesh BoundarySquare(RigidMeshSidedness sidedness, bool diagonal = false, bool swapIds = false, bool reverse = false)
    {
        PhysicsVector3 a = new(-S, 0, -S), b = new(-S, 0, S), c = new(S, 0, S), d = new(S, 0, -S);
        uint first = swapIds ? 29u : 7u, second = swapIds ? 7u : 29u;
        RigidMeshTriangle[] triangles = diagonal ? [new(first, a, b, d), new(second, b, c, d)] : [new(first, a, b, c), new(second, a, c, d)];
        return RigidStaticMesh.Cook(reverse ? triangles.Reverse() : triangles, sidedness);
    }
    private static (PhysicsVector3 Start, PhysicsVector3 End) BoundaryRawSegment(ContactBody body)
    {
        // Literal matrix Y-column polynomial followed by a separate raw vector
        // product RNE, matching the public two-stage rotation contract without
        // calling production Rotate/Matrix/segment witnesses.
        var q = body.State.Orientation; BigInteger ss = (BigInteger)S * S; long h = body.State.Definition.Dimensions.YRaw;
        long x = QuantizeRational(2 * ((BigInteger)q.XRaw * q.YRaw - (BigInteger)q.WRaw * q.ZRaw), S);
        long y = QuantizeRational(ss - 2 * ((BigInteger)q.XRaw * q.XRaw + (BigInteger)q.ZRaw * q.ZRaw), S);
        long z = QuantizeRational(2 * ((BigInteger)q.YRaw * q.ZRaw + (BigInteger)q.WRaw * q.XRaw), S);
        var offset = new PhysicsVector3(
            QuantizeRational((BigInteger)x * h, S), QuantizeRational((BigInteger)y * h, S), QuantizeRational((BigInteger)z * h, S));
        return (body.State.Position - offset, body.State.Position + offset);
    }
    private static PhysicsVector3 BoundaryScale(PhysicsVector3 v, long raw)
        => new(QuantizeRational((BigInteger)v.XRaw * raw, S), QuantizeRational((BigInteger)v.YRaw * raw, S), QuantizeRational((BigInteger)v.ZRaw * raw, S));
    private static PhysicsVector3 BoundaryRounded(HVec v)
        => new(checked((long)HPRound(v.X * S, HP)), checked((long)HPRound(v.Y * S, HP)), checked((long)HPRound(v.Z * S, HP)));
    private static ContactBody BoundaryOverhang()
    {
        BigInteger length = HPSqrt(466 * HP * HP / 10), cosine = HPRound(6 * HP * HP, 10 * length);
        BigInteger z = HPSqrt((HP - cosine) * HP / 2), w = HPSqrt((HP + cosine) * HP / 2);
        var q = SignedCanonical(NormalizeOracle(new(0, 0, checked((long)HPRound(z * S, HP)), checked((long)HPRound(w * S, HP)))));
        long half = checked((long)HPRound(length * S, 2 * HP));
        return ShapeBody(1, RigidGeometry.Capsule(S / 8, half), new(R("-2.35"), R("0.2"), 0), q: q);
    }
    private static ContactBody BoundaryFromEndpoints(PhysicsVector3 start, PhysicsVector3 end)
    {
        var travel = H(end - start); var axis = HNormal(travel);
        var q = SignedCanonical(NormalizeOracle(new(checked((long)HPRound(axis.Z * S, HP)), 0,
            checked((long)HPRound(-axis.X * S, HP)), checked((long)HPRound((HP + axis.Y) * S, HP)))));
        long half = checked((long)HPRound(HPSqrt(HDot(travel, travel) * HP) * S, 2 * HP));
        var center = new PhysicsVector3(QuantizeRational((BigInteger)start.XRaw + end.XRaw, 2), QuantizeRational((BigInteger)start.YRaw + end.YRaw, 2), QuantizeRational((BigInteger)start.ZRaw + end.ZRaw, 2));
        return ShapeBody(1, RigidGeometry.Capsule(S / 8, half), center, q: q);
    }
    private static BigInteger BoundaryTriangleSquare(HVec point, RigidMeshTriangle triangle)
    {
        // Independent Q128 projection enumeration, rather than Voronoi branches.
        var a = H(triangle.A); var b = H(triangle.B); var c = H(triangle.C); var candidates = new List<HVec>();
        foreach (var edge in new[] { (a, b), (b, c), (c, a) })
        {
            var e = edge.Item2 - edge.Item1; var parameter = BigInteger.Clamp(HPRound(HDot(point - edge.Item1, e) * HP, HDot(e, e)), 0, HP);
            candidates.Add(edge.Item1 + e * parameter);
        }
        var ab = b - a; var ac = c - a; var ap = point - a;
        var aa = HDot(ab, ab); var bb = HDot(ab, ac); var cc = HDot(ac, ac); var pa = HDot(ap, ab); var pc = HDot(ap, ac);
        var denominator = aa * cc - bb * bb; var u = pa * cc - pc * bb; var v = pc * aa - pa * bb;
        if (u >= 0 && v >= 0 && u + v <= denominator) candidates.Add(a + ab * HPRound(u * HP, denominator) + ac * HPRound(v * HP, denominator));
        return candidates.Min(q => HDot(point - q, point - q));
    }
    private static long BoundaryClearanceRaw(ContactBody body, IEnumerable<RigidMeshTriangle> triangles)
    {
        var segment = BoundaryRawSegment(body); var start = H(segment.Start); var travel = H(segment.End - segment.Start);
        BigInteger minimum = -1;
        foreach (var triangle in triangles)
        {
            BigInteger Square(BigInteger parameter) => BoundaryTriangleSquare(start + travel * parameter, triangle);
            var parameter = CapsuleTernary(Square); var distance = HPSqrt(Square(parameter) * HP);
            if (minimum < 0 || distance < minimum) minimum = distance;
        }
        return checked((long)HPRound(minimum * S, HP)) - body.State.Definition.Dimensions.XRaw;
    }
    private static RigidStaticMesh BoundaryConcave(bool ring)
    {
        var triangles = new List<RigidMeshTriangle>(); uint id = 1;
        void Cell(long x0, long x1, long z0, long z1)
        {
            PhysicsVector3 a = new(x0 * S, 0, z0 * S), b = new(x0 * S, 0, z1 * S), c = new(x1 * S, 0, z1 * S), d = new(x1 * S, 0, z0 * S);
            triangles.Add(new(id++, a, b, c)); triangles.Add(new(id++, a, c, d));
        }
        if (ring)
        {
            long[] edges = [-2, -1, 1, 2];
            for (int x = 0; x < 3; x++) for (int z = 0; z < 3; z++) if (x != 1 || z != 1) Cell(edges[x], edges[x + 1], edges[z], edges[z + 1]);
        }
        else { Cell(-2, -1, -2, -1); Cell(-1, 2, -2, -1); Cell(-2, -1, -1, 2); }
        return RigidStaticMesh.Cook(triangles, RigidMeshSidedness.FrontOnly);
    }
    private static void BoundarySafeConcave(string name, ContactBody body, RigidStaticMesh asset)
    {
        RigidContact[] contacts = []; bool named = false;
        try { contacts = RigidMeshCollision.AgainstMesh(body, new(100, asset, default)); }
        catch (RigidBodyException e) { if (e.Code != "MESH_CAPSULE_PATCH_SUPPORT") throw; named = true; }
        Check(name + "-certified-exit-or-named-refusal", named || contacts.Length > 0);
        foreach (var contact in contacts)
        {
            var displacement = BoundaryScale(contact.Normal, contact.PenetrationRaw);
            var moved = body with { State = body.State with { Position = body.State.Position - displacement } };
            Check(name + "-all-finite-triangles-clear", BoundaryClearanceRaw(moved, asset.Triangles) >= -2);
        }
        Payload.Add("mesh-boundary-concave\t" + name + "\t" + (named ? "named-refusal" : "certified") + "\t" + ShapeContacts(contacts));
    }
    private static void MeshBoundarySuite()
    {
        var body = BoundaryOverhang(); var segment = BoundaryRawSegment(body); var travel = segment.End - segment.Start;
        BigInteger dx = travel.XRaw, dy = travel.YRaw, square = dx * dx + dy * dy;
        BigInteger length = HPSqrt(square * HP * HP); // Q128 length of the raw travel.
        BigInteger height = -dy * (segment.Start.XRaw - S) + dx * segment.Start.YRaw;
        BigInteger distanceHP = HPRound(height * HP * HP, length * S), radiusHP = (BigInteger)S / 8 * HP / S;
        long expectedDepth = checked((long)HPRound((distanceHP + radiusHP) * S, HP));
        var nominalDepth = HP / 8 + HPRound(65 * HP * HP, 100 * HPSqrt(466 * HP * HP / 10));
        Check("mesh-boundary-square-literal-geometry", expectedDepth > 0 && height > 0 && Math.Abs(expectedDepth - checked((long)HPRound(nominalDepth * S, HP))) <= MeshBoundaryGeometryBudgetRaw);
        Check("mesh-boundary-square-raw-endpoints", Near(segment.Start, new(R("1.05"), R("-0.1"), 0), 16) && Near(segment.End, new(R("-5.75"), R("0.5"), 0), 16));
        var baselines = new Dictionary<RigidMeshSidedness, (PhysicsVector3 Point, PhysicsVector3 Normal, long Depth)>();
        foreach (var sidedness in new[] { RigidMeshSidedness.TwoSided, RigidMeshSidedness.FrontOnly })
        foreach (bool diagonal in new[] { false, true }) foreach (bool ids in new[] { false, true }) foreach (bool reverse in new[] { false, true })
        {
            string name = "mesh-boundary-square-" + sidedness + "-" + diagonal + "-" + ids + "-" + reverse;
            // TwoSided can leave through the nearer left facet; FrontOnly
            // excludes that back-directed exit and uses the right facet.
            long witnessX = sidedness == RigidMeshSidedness.TwoSided ? -S : S;
            BigInteger mx = sidedness == RigidMeshSidedness.TwoSided ? dy : -dy;
            BigInteger my = sidedness == RigidMeshSidedness.TwoSided ? -dx : dx;
            var sideNormalHP = new HVec(HPRound(mx * HP * HP, length), HPRound(my * HP * HP, length), 0);
            BigInteger sideHeight = mx * (segment.Start.XRaw - witnessX) + my * segment.Start.YRaw;
            BigInteger sideDistanceHP = HPRound(sideHeight * HP * HP, length * S);
            long sideExpectedDepth = checked((long)HPRound((sideDistanceHP + radiusHP) * S, HP));
            var sideExpectedNormal = BoundaryRounded(sideNormalHP);
            var sideExpectedPoint = BoundaryRounded(new HVec((BigInteger)witnessX * HP / S, 0, 0) + sideNormalHP * ((sideDistanceHP + radiusHP) / 2));
            var asset = BoundarySquare(sidedness, diagonal, ids, reverse); var contacts = RigidMeshCollision.AgainstMesh(body, new(100, asset, default));
            Check(name + "-single-finite-edge", contacts.Length == 1); var contact = contacts.Single();
            Payload.Add("mesh-boundary-square-diagnostic\t" + name + "\tactual=" + ShapeContacts(contacts) + "\texpected-normal=" + V(sideExpectedNormal) + "\texpected-depth=" + sideExpectedDepth + "\texpected-point=" + V(sideExpectedPoint) + "\tstart=" + V(segment.Start) + "\tend=" + V(segment.End) + "\tposition=" + V(body.State.Position) + "\tq=" + Q(body.State.Orientation) + "\tdx=" + dx + "\tdy=" + dy + "\tmx=" + mx + "\tmy=" + my + "\theight=" + sideHeight + "\tsquare=" + square);
            Check(name + "-analytic-normal-depth", Near(contact.Normal, sideExpectedNormal, MeshBoundaryGeometryBudgetRaw) && Math.Abs(contact.PenetrationRaw - sideExpectedDepth) <= MeshBoundaryGeometryBudgetRaw);
            Check(name + "-analytic-point", Near(contact.Point, sideExpectedPoint, MeshBoundaryGeometryBudgetRaw));
            var recovered = contact.Point - BoundaryScale(contact.Normal, contact.PenetrationRaw / 2);
            Check(name + "-finite-witness", Near(recovered, new(witnessX, 0, 0), MeshBoundaryGeometryBudgetRaw));
            var owner = asset.Triangles.Single(t => new[] { t.A, t.B, t.C }.Count(v => v.XRaw == witnessX) == 2);
            Check(name + "-stable-owner", (uint)contact.FeatureId == owner.Id && contact.BodyA == 1 && contact.BodyB == 100 && contact.ChildA == 0 && contact.ChildB == 0 && contact.FeatureId >> 56 == 0xD5);
            var actual = (contact.Point, contact.Normal, contact.PenetrationRaw);
            if (!baselines.ContainsKey(sidedness)) baselines.Add(sidedness, actual);
            Check(name + "-triangulation-independent-geometry", actual == baselines[sidedness]);
            var displacement = BoundaryScale(contact.Normal, contact.PenetrationRaw); BigInteger? maximum = null;
            foreach (var t in asset.Triangles) foreach (var vertex in new[] { t.A, t.B, t.C }) foreach (var axis in new[] { segment.Start, segment.End })
            {
                var v = axis - displacement - vertex; var projection = mx * v.XRaw + my * v.YRaw;
                if (maximum is null || projection > maximum.Value) maximum = projection;
            }
            Check(name + "-raw-exit-proof", maximum is { } proof && proof <= 0 && proof * proof >= (BigInteger)(S / 8) * (S / 8) * square);
            var moved = body with { State = body.State with { Position = body.State.Position - displacement } };
            Check(name + "-independent-finite-exit", BoundaryClearanceRaw(moved, asset.Triangles) >= -2);
            Payload.Add("mesh-boundary-square\t" + name + "\t" + V(segment.Start) + "\t" + V(segment.End) + "\t" + ShapeContacts(contacts));
        }
        foreach (var sidedness in new[] { RigidMeshSidedness.TwoSided, RigidMeshSidedness.FrontOnly })
        {
            var asset = BoundarySquare(sidedness); var overhang = ShapeBody(1, RigidGeometry.Capsule(S / 8, R("3.4")), new(R("-2.35"), R("0.4"), 0), q: new PhysicsQuaternion(0, 0, 3037000500, 3037000500).Canonicalize());
            overhang = overhang with { State = overhang.State with { AngularMomentum = RigidShapeMassProperties.BodyInertia(overhang).Transform(new(0, 0, R("-15.5"))) } };
            var world = new RigidDynamicsWorld([overhang], meshes: [new(100, asset, default)]); var step = world.Step();
            Check("mesh-boundary-world-step-" + sidedness, world.Tick == 1 && step.Events.Length > 0 && world.Contacts.All(c => c.PenetrationRaw <= S / 2048));
            Check("mesh-boundary-world-self-save-" + sidedness, world.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(world.Save()).Save()));
            RecordMesh("boundary-rotating-" + sidedness, world, step);
        }
        var concaveBody = BoundaryFromEndpoints(new(R("-0.5"), R("-0.1"), R("-0.5")), new(R("-1.6"), R("0.1"), R("-1.6")));
        var unsafeNormal = BoundaryRounded(HNormal(new(-HP, -11 * HP, -HP)));
        long unsafeDepth = checked((long)HPRound((HP / 8 + HPRound(HPSqrt(123 * HP * HP), 1230)) * S, HP));
        var unsafeMoved = concaveBody with { State = concaveBody.State with { Position = concaveBody.State.Position - BoundaryScale(unsafeNormal, unsafeDepth) } };
        foreach (bool ring in new[] { false, true })
        {
            var asset = BoundaryConcave(ring); string name = "mesh-boundary-" + (ring ? "ring" : "L");
            Check(name + "-unsafe-nearest-plus-radius-overlaps", BoundaryClearanceRaw(unsafeMoved, asset.Triangles) < -S / 4096);
            BoundarySafeConcave(name, concaveBody, asset);
        }
        foreach (var sidedness in new[] { RigidMeshSidedness.TwoSided, RigidMeshSidedness.FrontOnly })
        {
            var single = RigidStaticMesh.Cook([new(317, default, new(0, 0, 2 * S), new(2 * S, 0, 0))], sidedness);
            var zero = RigidMeshCollision.AgainstMesh(ShapeBody(1, RigidGeometry.Capsule(S / 8, 4 * S), new(0, 0, S)), new(100, single, default));
            Check("mesh-boundary-zero-facet-" + sidedness, zero.Length == 1 && zero[0].Normal == PhysicsVector3.UnitX && zero[0].PenetrationRaw == S / 8 && (uint)zero[0].FeatureId == 317);
            foreach (bool diagonal in new[] { false, true })
            {
                var vertexBody = ShapeBody(1, RigidGeometry.Capsule(S / 8, S / 4), new(R("1.05"), S / 20, R("1.05")));
                var vertex = RigidMeshCollision.AgainstMesh(vertexBody, new(100, BoundarySquare(sidedness, diagonal), default));
                var vertexNormal = BoundaryRounded(HNormal(new(-HP, 0, -HP))); long vertexDepth = S / 8 - checked((long)HPRound(HPSqrt(2 * (BigInteger)R("0.05") * R("0.05") * HP * HP), HP));
                Check("mesh-boundary-outer-vertex-" + sidedness + "-" + diagonal, vertex.Length > 0 && vertex.All(c => Near(c.Normal, vertexNormal, MeshBoundaryGeometryBudgetRaw) && Math.Abs(c.PenetrationRaw - vertexDepth) <= MeshBoundaryGeometryBudgetRaw));
            }
        }
        foreach (var p in new[] { new PhysicsVector3(0, -S / 4, 0), new PhysicsVector3(R("1.05"), -S / 4, 0), new PhysicsVector3(R("1.05"), -S / 4, R("1.05")) })
        {
            var back = ShapeBody(1, RigidGeometry.Capsule(S / 4, S / 8), p);
            Check("mesh-boundary-backface-control-" + V(p), RigidMeshCollision.AgainstMesh(back, new(100, BoundarySquare(RigidMeshSidedness.TwoSided), default)).Length > 0);
            Check("mesh-boundary-backface-reject-" + V(p), RigidMeshCollision.AgainstMesh(back, new(100, BoundarySquare(RigidMeshSidedness.FrontOnly), default)).Length == 0);
        }
    }
}
