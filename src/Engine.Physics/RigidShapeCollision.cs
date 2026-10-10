using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Root-validated capsule/flat-compound geometry with explicit child identities.</summary>
public static class RigidShapeCollision
{
    public const string ContractId = "physics-capsule-compound-childmanifold-q32.32-v2";
    public const string ConvexHullContractId = RigidConvexCollision.ContractId;
    public const int MaximumPairContacts = 256;
    private const long S = Fix64.Scale, Skin = RigidCollision.ContactMarginRaw;
    private readonly record struct Leaf(uint Body, uint Child, RigidGeometryKind Kind, PhysicsVector3 Dimensions, PhysicsVector3 Position, PhysicsQuaternion Orientation,
        RigidConvexHull? Hull = null, RigidGeometry? RootGeometry = null)
    {
        public FreeRigidBody Legacy => new(new(Body, Kind == RigidGeometryKind.Sphere ? RigidShape.Sphere : RigidShape.Box, S, Dimensions),
            Position, default, Orientation, default);
    }
    private readonly record struct Fraction(BigInteger N, BigInteger D) : IComparable<Fraction>
    {
        public static Fraction Make(BigInteger n, BigInteger d)
        { if (d.Sign <= 0) throw new DivideByZeroException(); var gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(n), d); return new(n / gcd, d / gcd); }
        public int CompareTo(Fraction other) => (N * other.D).CompareTo(other.N * D);
        public static Fraction Zero => new(0, 1);
        public static Fraction One => new(1, 1);
        public Fraction Clamped() => N < 0 ? Zero : N > D ? One : this;
        public uint Location => N <= 0 ? 0u : N >= D ? 1u : 2u;
    }
    private readonly record struct DistancePoint(Fraction Fraction, BigInteger SquareN, BigInteger SquareD);

    public static PhysicsAabb Bounds(ContactBody body)
    {
        var timing = RigidNarrowTimingScope.Current;
        if (timing is null) return BoundsCore(body);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return BoundsCore(body); }
        finally { timing.RecordBounds(started); }
    }

    private static PhysicsAabb BoundsCore(ContactBody body)
    {
        RigidContactSolver.Validate(body);
        if (body.Geometry is null) return RigidCollision.Bounds(body.State);
        var bounds = RigidShapeGeometry.TransformedBounds(body.Geometry, body.State.Position, body.State.Orientation);
        var margin = new PhysicsVector3(Skin, Skin, Skin); return new(bounds.Min - margin, bounds.Max + margin);
    }
    public static RigidContact[] Between(ContactBody first, ContactBody second)
        => BetweenCore(first, second, false);

    // Only the contact world's current-pose Pairs collection may use this entry.
    // For two owned single primitives its successful root bounds are exactly the
    // leaf bounds, including Skin. Public queries and other geometry keep their
    // own leaf test; this receipt never replaces validation of either Body.
    internal static RigidContact[] BetweenOverlappingRoots(ContactBody first, ContactBody second)
        => BetweenCore(first, second, !RigidSolverPreparationPolicy.Legacy
            && SinglePrimitive(first.Geometry) && SinglePrimitive(second.Geometry));

    private static bool SinglePrimitive(RigidGeometry? geometry)
        => geometry?.ShapeKind is RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule;

    private static RigidContact[] BetweenCore(ContactBody first, ContactBody second, bool acceptedSingleRoots)
    {
        RigidContactSolver.Validate(first); RigidContactSolver.Validate(second);
        if (first.State.Definition.Id == second.State.Definition.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
        if (first.Geometry is null && second.Geometry is null) return RigidCollision.Between(first.State, second.State);
        var a = first.State.Definition.Id < second.State.Definition.Id ? first : second;
        var b = first.State.Definition.Id < second.State.Definition.Id ? second : first;
        var result = new List<RigidContact>();
        if (acceptedSingleRoots)
        {
            var childA = SingleRootLeaf(a); var childB = SingleRootLeaf(b);
            foreach (var contact in Primitive(childA, childB)) result.Add(contact with { ChildA = childA.Child, ChildB = childB.Child });
        }
        else
        {
            foreach (var childA in Leaves(a)) foreach (var childB in Leaves(b))
            {
                if (!Overlap(LeafBounds(childA), LeafBounds(childB))) continue;
                foreach (var contact in Primitive(childA, childB)) result.Add(contact with { ChildA = childA.Child, ChildB = childB.Child });
            }
        }
        if (result.Count > MaximumPairContacts) throw new RigidBodyException("SHAPE_CONTACT_COUNT");
        return Sort(result);
    }
    public static RigidContact[] AgainstPlane(ContactBody body, RigidPlane plane)
        => AgainstPlaneCore(body,plane,Skin);
    private static RigidContact[] AgainstPlaneCore(ContactBody body,RigidPlane plane,long margin)
    {
        var timing = RigidNarrowTimingScope.Current;
        if (timing is null) return AgainstPlaneUntimed(body, plane, margin);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return AgainstPlaneUntimed(body, plane, margin); }
        finally { timing.RecordPlane(started); }
    }

    private static RigidContact[] AgainstPlaneUntimed(ContactBody body,RigidPlane plane,long margin)
    {
        RigidContactSolver.Validate(body); RigidCollision.ValidatePlane(plane);
        if (body.State.Definition.Id == plane.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
        if (body.Geometry is null) return RigidCollision.AgainstPlane(body.State, plane);
        var result = new List<RigidContact>();
        foreach (var child in Leaves(body))
        {
            if(child.Hull is not null)
                result.AddRange(RigidConvexCollision.Plane(child.Body,new(child.Child,child.Kind,child.Dimensions,child.Position,child.Orientation,child.Hull),plane,margin).Select(c=>c with{ChildA=child.Child}));
            else if (child.Kind != RigidGeometryKind.Capsule)
                result.AddRange(RigidCollision.AgainstPlaneUnchecked(child.Legacy, plane,margin).Select(c => c with { ChildA = child.Child }));
            else
            {
                var (n, offset) = CapsulePlaneTerms(plane);
                var ends = Segment(child);
                PhysicsVector3[] points = [ends.Start, ends.End];
                for (int i = 0; i < 2; i++)
                {
                    long gap = checked(Dot(n, points[i]) - offset - child.Dimensions.XRaw);
                    if (gap > margin) continue;
                    var witness = points[i] - n * Fix64.FromRaw(child.Dimensions.XRaw);
                    result.Add(Contact(child, plane.Id, (9UL << 56) | (uint)i, witness, witness - n * Fix64.FromRaw(gap), -n, gap));
                }
            }
        }
        return Sort(result);
    }

    private sealed record CapsulePlaneMemo(RigidPlane Plane, PhysicsVector3 Normal, long OffsetRaw);
    private static CapsulePlaneMemo? _capsulePlaneMemo;
    private static (PhysicsVector3 Normal, long OffsetRaw) CapsulePlaneTerms(RigidPlane plane)
    {
        // Called lazily only from a capsule leaf after Body/Plane validation and
        // complete Leaves generation. This receipt covers the same successful math,
        // never validation of either owner. The full immutable plane value is the key.
        if (!RigidSolverPreparationPolicy.Legacy)
        {
            var memo = System.Threading.Volatile.Read(ref _capsulePlaneMemo);
            if (memo is not null && memo.Plane == plane) return (memo.Normal, memo.OffsetRaw);
        }
        var normal = Unit(plane.Normal);
        long offset = (Fix64.FromRaw(plane.OffsetRaw) / plane.Normal.Length()).Raw;
        if (!RigidSolverPreparationPolicy.Legacy)
            System.Threading.Volatile.Write(ref _capsulePlaneMemo, new CapsulePlaneMemo(plane, normal, offset));
        return (normal, offset);
    }

    private static Leaf[] Leaves(ContactBody body)
    {
        var state = body.State;
        if (body.Geometry is not { } geometry) return [new(state.Definition.Id, 0, (RigidGeometryKind)state.Definition.Shape, state.Definition.Dimensions, state.Position, state.Orientation)];
        if (geometry.ShapeKind != RigidGeometryKind.Compound) return [SingleRootLeaf(body)];
        var result = new Leaf[geometry.ChildSpan.Length]; int index = 0;
        foreach (var child in geometry.ChildSpan)
        {
            var q = state.Orientation * child.LocalOrientation;
            if (!q.TryNormalize(out q)) throw new RigidBodyException("SHAPE_CHILD_ORIENTATION");
            result[index++] = MakeLeaf(state.Definition.Id, child.Id, child.Geometry, state.Position + state.Orientation.Rotate(child.LocalPosition), q.Canonicalize());
        }
        return result;
    }
    private static Leaf SingleRootLeaf(ContactBody body)
        => MakeLeaf(body.State.Definition.Id, 0, body.Geometry!, body.State.Position, body.State.Orientation);
    private static Leaf MakeLeaf(uint body, uint child, RigidGeometry geometry, PhysicsVector3 position, PhysicsQuaternion orientation)
        => new(body, child,
            geometry.ShapeKind == RigidGeometryKind.Capsule && geometry.Dimensions.YRaw == 0 ? RigidGeometryKind.Sphere : geometry.ShapeKind,
            geometry.ShapeKind == RigidGeometryKind.Capsule && geometry.Dimensions.YRaw == 0 ? new(geometry.Dimensions.XRaw, 0, 0) : geometry.Dimensions,
            position, orientation, geometry.Hull, child == 0 && SinglePrimitive(geometry) ? geometry : null);
    // Only the opt-in CCD profile calls this at an already certified TOI pose.
    // The wider collection margin does not alter discrete collision or queries.
    internal static RigidContact[] CertifiedCcdFaceContacts(ContactBody a, ContactBody? b, RigidPlane? plane, ShapeSweepHit hit)
    {
        var contacts=PrimitiveCcdContacts(a,b,plane,hit);
        // A shallow subset cannot certify a face that also has deeper points.
        if(contacts.Any(c=>c.PenetrationRaw>RigidShapeSweep.ContactBandRaw))return [];
        return contacts.Select(c=>c with {PenetrationRaw=0}).ToArray();
    }
    internal static RigidContact[] ControllerCcdContacts(ContactBody a,ContactBody? b,RigidPlane? plane,ShapeSweepHit hit)
    {
        // Wider collection belongs to the Dynamic16 and Joint18 controller execution policies.
        // Default discrete queries and legacy manifold CCD keep their margins.
        var contacts=new List<RigidContact>();
        if(plane is {} p)contacts.AddRange(AgainstPlaneCore(a,p,RigidShapeSweep.ContactBandRaw)
            .Where(c=>c.ChildA==hit.ChildA));
        else if(b is {} other)
            foreach(var first in Leaves(a).Where(c=>c.Child==hit.ChildA))
                foreach(var second in Leaves(other).Where(c=>c.Child==hit.ChildB))
                    contacts.AddRange(Primitive(first,second,RigidShapeSweep.ContactBandRaw)
                        .Select(c=>c with {ChildA=first.Child,ChildB=second.Child}));
        if(contacts.Any(c=>c.PenetrationRaw>RigidShapeSweep.ContactBandRaw))return [];
        return Sort(contacts.Select(c=>c with {PenetrationRaw=0}).ToList());
    }
    internal static RigidContact[] PrimitiveCcdContacts(ContactBody a, ContactBody? b, RigidPlane? plane, ShapeSweepHit hit)
    {
        const long band = RigidShapeSweep.ContactBandRaw;
        var contacts = new List<RigidContact>();
        foreach (var childA in Leaves(a).Where(c => c.Child == hit.ChildA))
        {
            if(plane is {} hullPlane && childA.Hull is not null)
                contacts.AddRange(RigidConvexCollision.Plane(childA.Body,new(childA.Child,childA.Kind,childA.Dimensions,childA.Position,childA.Orientation,childA.Hull),hullPlane,band).Select(c=>c with{ChildA=childA.Child}));
            else if (plane is { } p && childA.Kind == RigidGeometryKind.Box)
                contacts.AddRange(RigidCollision.AgainstPlaneUnchecked(childA.Legacy, p, band).Select(c => c with { ChildA = childA.Child }));
            else if (b is { } other)
                foreach (var childB in Leaves(other).Where(c => c.Child == hit.ChildB))
                    if(childA.Hull is not null||childB.Hull is not null)
                        contacts.AddRange(Primitive(childA,childB,band).Select(c=>c with{ChildA=childA.Child,ChildB=childB.Child}));
                    else if (childA.Kind != RigidGeometryKind.Capsule && childB.Kind != RigidGeometryKind.Capsule
                        && (childA.Kind == RigidGeometryKind.Box || childB.Kind == RigidGeometryKind.Box))
                        contacts.AddRange(RigidCollision.BetweenUnchecked(childA.Legacy, childB.Legacy, band)
                            .Select(c => c with { ChildA = c.BodyA == a.State.Definition.Id ? childA.Child : childB.Child,
                                ChildB = c.BodyB == a.State.Definition.Id ? childA.Child : childB.Child }));
        }
        // The sweep's rounded overlap witness can carry an oblique GJK normal
        // even for parallel box faces. SAT/plane collection independently checks
        // this exact leaf pair at this pose; its geometry normal is authoritative.
        // Collection already bounds positive gaps by band. Bound penetration too,
        // so a deep or remote face is never admitted as a proximity contact.
        return Sort(contacts);
    }
    private static PhysicsAabb LeafBounds(Leaf leaf)
    {
        var b = leaf.Hull is {} hull ? RigidQueryGeometry.Bounds(new(leaf.Child,leaf.Kind,leaf.Dimensions,leaf.Position,leaf.Orientation,hull))
            : RigidShapeGeometry.PrimitiveBounds(leaf.Kind, leaf.Dimensions, leaf.Position, leaf.Orientation);
        var margin = new PhysicsVector3(Skin, Skin, Skin); return new(b.Min - margin, b.Max + margin);
    }
    private static bool Overlap(PhysicsAabb a, PhysicsAabb b) => a.Min.XRaw <= b.Max.XRaw && b.Min.XRaw <= a.Max.XRaw
        && a.Min.YRaw <= b.Max.YRaw && b.Min.YRaw <= a.Max.YRaw && a.Min.ZRaw <= b.Max.ZRaw && b.Min.ZRaw <= a.Max.ZRaw;
    private static RigidContact[] Primitive(Leaf a, Leaf b,long margin=Skin)
    {
        if(a.Hull is not null||b.Hull is not null)return RigidConvexCollision.Between(a.Body,new(a.Child,a.Kind,a.Dimensions,a.Position,a.Orientation,a.Hull),b.Body,new(b.Child,b.Kind,b.Dimensions,b.Position,b.Orientation,b.Hull),margin);
        if (a.Kind != RigidGeometryKind.Capsule && b.Kind != RigidGeometryKind.Capsule)
            return RigidCollision.BetweenUnchecked(a.Legacy, b.Legacy,margin);
        if (a.Kind == RigidGeometryKind.Capsule)
            return b.Kind == RigidGeometryKind.Capsule ? CapsuleCapsule(a, b,margin) : b.Kind == RigidGeometryKind.Sphere ? CapsuleSphere(a, b,margin) : CapsuleBox(a, b,margin);
        return (a.Kind == RigidGeometryKind.Sphere ? CapsuleSphere(b, a,margin) : CapsuleBox(b, a,margin))
            .Select(c => c with { BodyA = a.Body, BodyB = b.Body, Normal = -c.Normal }).ToArray();
    }
    private static (PhysicsVector3 Start, PhysicsVector3 End) Segment(Leaf leaf)
    {
        // Only an owned single root can reuse its complete successful matrix.
        // Keep this at the original Rotate evaluation point; child/null paths
        // retain their original calculation and no preparation moves ahead.
        var local = new PhysicsVector3(0, leaf.Dimensions.YRaw, 0);
        var offset = !RigidSolverPreparationPolicy.Legacy && leaf.RootGeometry is { } geometry
            ? geometry.MatrixForOrientation(leaf.Orientation).Transform(local) : leaf.Orientation.Rotate(local);
        return (leaf.Position - offset, leaf.Position + offset);
    }
    private static RigidContact[] CapsuleSphere(Leaf capsule, Leaf sphere,long margin=Skin)
    {
        var timing = RigidNarrowTimingScope.Current;
        if (timing is null) return CapsuleSphereCore(capsule, sphere, margin);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return CapsuleSphereCore(capsule, sphere, margin); }
        finally { timing.RecordSphere(started); }
    }

    private static RigidContact[] CapsuleSphereCore(Leaf capsule, Leaf sphere,long margin)
    {
        var segment = Segment(capsule); var t = PointParameter(sphere.Position, segment.Start, segment.End);
        var closest = At(segment.Start, segment.End, t); var delta = sphere.Position - closest;
        long gap = checked(delta.LengthRaw() - capsule.Dimensions.XRaw - sphere.Dimensions.XRaw);
        if (gap > margin) return [];
        var normal = delta == default ? Perpendicular(segment.End - segment.Start) : Unit(delta);
        return [Contact(capsule, sphere.Body, (6UL << 56) | t.Location, closest + normal * Fix64.FromRaw(capsule.Dimensions.XRaw),
            sphere.Position - normal * Fix64.FromRaw(sphere.Dimensions.XRaw), normal, gap)];
    }
    private static RigidContact[] CapsuleCapsule(Leaf a, Leaf b,long margin=Skin)
    {
        var timing = RigidNarrowTimingScope.Current;
        if (timing is null) return CapsuleCapsuleCore(a, b, margin);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return CapsuleCapsuleCore(a, b, margin); }
        finally { timing.RecordCapsule(started); }
    }

    private static RigidContact[] CapsuleCapsuleCore(Leaf a, Leaf b,long margin)
    {
        var sa = Segment(a); var sb = Segment(b); var da = sa.End - sa.Start; var db = sb.End - sb.Start;
        var pairs = new List<(Fraction A, Fraction B)>();
        bool legacy = RigidSolverPreparationPolicy.Legacy;
        BigInteger squareA = 0, squareB = 0;
        bool parallel;
        if (legacy) parallel = ZeroCross(da, db) && ExactDot(da, da) > 0 && ExactDot(db, db) > 0;
        else
        {
            // Preserve the original short-circuit order, retaining only complete
            // successful exact dots for these immutable segment endpoints.
            parallel = ZeroCross(da, db);
            if (parallel)
            {
                squareA = ExactDot(da, da);
                if (squareA > 0) { squareB = ExactDot(db, db); parallel = squareB > 0; }
                else parallel = false;
            }
        }
        if (parallel)
        {
            var t0 = Fraction.Make(ExactDot(sb.Start - sa.Start, da), legacy ? ExactDot(da, da) : squareA);
            var t1 = Fraction.Make(ExactDot(sb.End - sa.Start, da), legacy ? ExactDot(da, da) : squareA);
            var lo = t0.CompareTo(t1) < 0 ? t0 : t1; var hi = t0.CompareTo(t1) < 0 ? t1 : t0;
            if (lo.CompareTo(Fraction.Zero) < 0) lo = Fraction.Zero;
            if (hi.CompareTo(Fraction.One) > 0) hi = Fraction.One;
            if (lo.CompareTo(hi) <= 0)
            {
                var first = At(sa.Start, sa.End, lo);
                pairs.Add((lo, legacy ? PointParameter(first, sb.Start, sb.End) : PointParameterKnownSquare(first, sb.Start, sb.End, squareB)));
                if (lo.CompareTo(hi) < 0)
                {
                    var last = At(sa.Start, sa.End, hi);
                    pairs.Add((hi, legacy ? PointParameter(last, sb.Start, sb.End) : PointParameterKnownSquare(last, sb.Start, sb.End, squareB)));
                }
            }
        }
        if (pairs.Count == 0) pairs.Add(ClosestParameters(sa.Start, sa.End, sb.Start, sb.End));
        var result = new List<RigidContact>(2);
        for (int i = 0; i < pairs.Count; i++)
        {
            var pair = pairs[i]; var pa = At(sa.Start, sa.End, pair.A); var pb = At(sb.Start, sb.End, pair.B);
            var delta = pb - pa; long gap = checked(delta.LengthRaw() - a.Dimensions.XRaw - b.Dimensions.XRaw);
            if (gap > margin) continue;
            var normal = delta == default ? CoincidentNormal(da, db, b.Position - a.Position) : Unit(delta);
            ulong feature = (7UL << 56) | (ulong)pair.A.Location << 8 | (ulong)pair.B.Location << 12 | (uint)i;
            result.Add(Contact(a, b.Body, feature, pa + normal * Fix64.FromRaw(a.Dimensions.XRaw), pb - normal * Fix64.FromRaw(b.Dimensions.XRaw), normal, gap));
        }
        return Unique(result);
    }
    private static RigidContact[] CapsuleBox(Leaf capsule, Leaf box,long margin=Skin)
    {
        var timing = RigidNarrowTimingScope.Current;
        if (timing is null) return CapsuleBoxCore(capsule, box, margin);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { return CapsuleBoxCore(capsule, box, margin); }
        finally { timing.RecordBox(started); }
    }

    private static RigidContact[] CapsuleBoxCore(Leaf capsule, Leaf box,long margin)
    {
        var segment = Segment(capsule);
        var rotation = !RigidSolverPreparationPolicy.Legacy && box.RootGeometry is { } geometry
            ? geometry.MatrixForOrientation(box.Orientation) : box.Orientation.ToMatrix3();
        var start = rotation.Transpose().Transform(segment.Start - box.Position);
        var end = rotation.Transpose().Transform(segment.End - box.Position);
        var minima = SegmentBoxMinima(start, end, box.Dimensions);
        bool interior = minima[0].SquareN.IsZero;
        var result = new List<RigidContact>(2);
        if (interior)
        {
            // Exit the whole segment: each face distance uses its most deeply
            // supported endpoint, rather than the arbitrary zero-distance sample.
            int face = 0; long distance = checked(box.Dimensions.XRaw + Math.Max(start.XRaw, end.XRaw));
            for (int candidate = 1; candidate < 6; candidate++)
            {
                int axis = candidate / 2; int sign = (candidate & 1) != 0 ? 1 : -1;
                long projection = sign > 0 ? Math.Min(Component(start, axis), Component(end, axis)) : -Math.Max(Component(start, axis), Component(end, axis));
                long d = checked(Component(box.Dimensions, axis) - projection);
                if (d < distance) { distance = d; face = candidate; }
            }
            int selected = face / 2, outwardSign = (face & 1) != 0 ? 1 : -1;
            var outward = Unit(Column(rotation, selected)) * Fix64.FromInt64(outwardSign); var normal = -outward;
            Fraction[] parameters;
            if (Component(start, selected) == Component(end, selected)) parameters = minima.Select(m => m.Fraction).ToArray();
            else parameters = [outwardSign * Component(start, selected) <= outwardSign * Component(end, selected) ? Fraction.Zero : Fraction.One];
            for (int i = 0; i < parameters.Length; i++)
            {
                var t = parameters[i]; var center = At(segment.Start, segment.End, t); var local = At(start, end, t);
                var facePoint = WithComponent(ClampBox(local, box.Dimensions), selected, outwardSign * Component(box.Dimensions, selected));
                result.Add(Contact(capsule, box.Body, (8UL << 56) | (1UL << 48) | (ulong)face << 8 | (uint)i,
                    center + normal * Fix64.FromRaw(capsule.Dimensions.XRaw), box.Position + rotation.Transform(facePoint), normal,
                    checked(-distance - capsule.Dimensions.XRaw)));
            }
        }
        else
        {
            for (int i = 0; i < minima.Count; i++)
            {
                var t = minima[i].Fraction; var center = At(segment.Start, segment.End, t); var local = At(start, end, t);
                var closest = ClampBox(local, box.Dimensions); var witness = box.Position + rotation.Transform(closest); var delta = witness - center;
                long gap = checked(delta.LengthRaw() - capsule.Dimensions.XRaw); if (gap > margin) continue;
                var normal = delta == default ? Perpendicular(segment.End - segment.Start) : Unit(delta);
                uint code = 0;
                for (int axis = 0; axis < 3; axis++) code |= (Component(local, axis) < -Component(box.Dimensions, axis) ? 1u
                    : Component(local, axis) > Component(box.Dimensions, axis) ? 2u : 0u) << (2 * axis);
                ulong feature = (8UL << 56) | (ulong)code << 16 | (ulong)t.Location << 8 | (uint)i;
                result.Add(Contact(capsule, box.Body, feature, center + normal * Fix64.FromRaw(capsule.Dimensions.XRaw), witness, normal, gap));
            }
        }
        return Unique(result);
    }

    private static List<DistancePoint> SegmentBoxMinima(PhysicsVector3 start, PhysicsVector3 end, PhysicsVector3 dimensions)
    {
        var travel = end - start; var cuts = new List<Fraction> { Fraction.Zero, Fraction.One };
        for (int axis = 0; axis < 3; axis++)
        {
            long velocity = Component(travel, axis); if (velocity == 0) continue;
            foreach (long edge in new[] { -Component(dimensions, axis), Component(dimensions, axis) })
            {
                BigInteger n = (BigInteger)edge - Component(start, axis), d = velocity;
                if (d.Sign < 0) { n = -n; d = -d; }
                var t = Fraction.Make(n, d); if (t.N > 0 && t.N < t.D) cuts.Add(t);
            }
        }
        cuts.Sort(); var unique = new List<Fraction>(); foreach (var t in cuts) if (unique.Count == 0 || unique[^1].CompareTo(t) != 0) unique.Add(t);
        var candidates = new List<DistancePoint>();
        for (int i = 0; i + 1 < unique.Count; i++)
        {
            var left = unique[i]; var right = unique[i + 1];
            var middle = Fraction.Make(left.N * right.D + right.N * left.D, 2 * left.D * right.D);
            BigInteger a = 0, b = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                long p = Component(start, axis), v = Component(travel, axis), h = Component(dimensions, axis);
                BigInteger coord = (BigInteger)p * middle.D + (BigInteger)v * middle.N;
                long sign = coord < -(BigInteger)h * middle.D ? -1 : coord > (BigInteger)h * middle.D ? 1 : 0;
                if (sign != 0) { a += (BigInteger)v * v; b += ((BigInteger)p - sign * h) * v; }
            }
            if (a.IsZero) { candidates.Add(DistanceAt(left, start, travel, dimensions)); candidates.Add(DistanceAt(right, start, travel, dimensions)); }
            else
            {
                var t = Fraction.Make(-b, a); if (t.CompareTo(left) < 0) t = left; if (t.CompareTo(right) > 0) t = right;
                candidates.Add(DistanceAt(t, start, travel, dimensions));
            }
        }
        var best = candidates[0]; var selected = new List<DistancePoint>();
        foreach (var c in candidates)
        {
            int comparison = (c.SquareN * best.SquareD).CompareTo(best.SquareN * c.SquareD);
            if (comparison < 0) { best = c; selected.Clear(); selected.Add(c); }
            else if (comparison == 0 && !selected.Any(s => s.Fraction.CompareTo(c.Fraction) == 0)) selected.Add(c);
        }
        selected.Sort(static (a, b) => a.Fraction.CompareTo(b.Fraction));
        return selected.Count <= 2 ? selected : [selected[0], selected[^1]];
    }
    private static DistancePoint DistanceAt(Fraction t, PhysicsVector3 start, PhysicsVector3 travel, PhysicsVector3 dimensions)
    {
        BigInteger square = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            BigInteger coordinate = (BigInteger)Component(start, axis) * t.D + (BigInteger)Component(travel, axis) * t.N;
            BigInteger distance = BigInteger.Max(0, BigInteger.Abs(coordinate) - (BigInteger)Component(dimensions, axis) * t.D);
            square += distance * distance;
        }
        return new(t, square, t.D * t.D);
    }
    private static Fraction PointParameter(PhysicsVector3 point, PhysicsVector3 start, PhysicsVector3 end)
    {
        if (RigidSolverPreparationPolicy.Legacy) return PointParameterLegacy(point, start, end);
        var d = end - start; var square = ExactDot(d, d);
        return square.IsZero ? Fraction.Zero : ClampedParameter(ExactDot(point - start, d), square);
    }
    private static Fraction PointParameterLegacy(PhysicsVector3 point, PhysicsVector3 start, PhysicsVector3 end)
    { var d = end - start; var square = ExactDot(d, d); return square.IsZero ? Fraction.Zero : Fraction.Make(ExactDot(point - start, d), square).Clamped(); }
    private static Fraction PointParameterKnownSquare(PhysicsVector3 point, PhysicsVector3 start, PhysicsVector3 end, BigInteger square)
    {
        var d = end - start;
        return square.IsZero ? Fraction.Zero : ClampedParameter(ExactDot(point - start, d), square);
    }
    private static (Fraction A, Fraction B) ClosestParameters(PhysicsVector3 p, PhysicsVector3 endP, PhysicsVector3 q, PhysicsVector3 endQ)
    {
        if (RigidSolverPreparationPolicy.Legacy) return ClosestParametersLegacy(p, endP, q, endQ);
        // Retain checked vector differences and the five exact dots in their
        // original order. Only the later positive-denominator ratio work changes.
        var d = endP - p; var e = endQ - q; var r = p - q;
        BigInteger dd = ExactDot(d, d), ee = ExactDot(e, e), de = ExactDot(d, e), dr = ExactDot(d, r), er = ExactDot(e, r);
        if (dd.IsZero) return (Fraction.Zero, PointParameter(p, q, endQ));
        if (ee.IsZero) return (PointParameter(q, p, endP), Fraction.Zero);
        BigInteger determinant = dd * ee - de * de;
        var s = determinant > 0 ? ClampedParameter(de * er - dr * ee, determinant) : Fraction.Zero;
        BigInteger numerator = de * s.N + er * s.D, denominator = ee * s.D;
        Fraction t;
        // A positive GCD cannot change sign or interval membership. Endpoint
        // ratios need no GCD/division; interior fractions retain exact reduction.
        if (numerator.Sign < 0) { t = Fraction.Zero; s = ClampedParameter(-dr, dd); }
        else if (numerator > denominator) { t = Fraction.One; s = ClampedParameter(de - dr, dd); }
        else t = ClampedParameter(numerator, denominator);
        return (s, t);
    }
    private static (Fraction A, Fraction B) ClosestParametersLegacy(PhysicsVector3 p, PhysicsVector3 endP, PhysicsVector3 q, PhysicsVector3 endQ)
    {
        var d = endP - p; var e = endQ - q; var r = p - q;
        BigInteger dd = ExactDot(d, d), ee = ExactDot(e, e), de = ExactDot(d, e), dr = ExactDot(d, r), er = ExactDot(e, r);
        if (dd.IsZero) return (Fraction.Zero, PointParameter(p, q, endQ));
        if (ee.IsZero) return (PointParameter(q, p, endP), Fraction.Zero);
        BigInteger determinant = dd * ee - de * de;
        var s = determinant > 0 ? Fraction.Make(de * er - dr * ee, determinant).Clamped() : Fraction.Zero;
        var t = Fraction.Make(de * s.N + er * s.D, ee * s.D);
        if (t.N < 0) { t = Fraction.Zero; s = Fraction.Make(-dr, dd).Clamped(); }
        else if (t.N > t.D) { t = Fraction.One; s = Fraction.Make(de - dr, dd).Clamped(); }
        return (s, t);
    }
    private static Fraction ClampedParameter(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign <= 0) throw new DivideByZeroException();
        if (numerator.Sign <= 0) return Fraction.Zero;
        if (numerator >= denominator) return Fraction.One;
        return Fraction.Make(numerator, denominator);
    }
    private static PhysicsVector3 At(PhysicsVector3 a, PhysicsVector3 b, Fraction t)
    {
        if (RigidSolverPreparationPolicy.Legacy) return AtLegacy(a, b, t);
        // Every internal Fraction has a positive denominator. The exact rational
        // interpolation reduces to its endpoint with no intermediate rounding.
        if (t.N.IsZero) return a;
        if (t.N == t.D) return b;
        return AtLegacy(a, b, t);
    }
    private static PhysicsVector3 AtLegacy(PhysicsVector3 a, PhysicsVector3 b, Fraction t) => new(
        RigidShapeGeometry.Round((BigInteger)a.XRaw * t.D + ((BigInteger)b.XRaw - a.XRaw) * t.N, t.D),
        RigidShapeGeometry.Round((BigInteger)a.YRaw * t.D + ((BigInteger)b.YRaw - a.YRaw) * t.N, t.D),
        RigidShapeGeometry.Round((BigInteger)a.ZRaw * t.D + ((BigInteger)b.ZRaw - a.ZRaw) * t.N, t.D));
    private static PhysicsVector3 Unit(PhysicsVector3 v)
    {
        long maximum = Math.Max(Abs(v.XRaw), Math.Max(Abs(v.YRaw), Abs(v.ZRaw)));
        if (maximum == 0) throw new RigidBodyException("SHAPE_NORMAL");
        var scaled = v / Fix64.FromRaw(maximum); var unit = scaled / scaled.Length();
        if (Int128.Abs((Int128)Dot(unit, unit) - S) > 8) throw new RigidBodyException("SHAPE_NORMAL");
        return unit;
    }
    private static PhysicsVector3 Perpendicular(PhysicsVector3 axis)
    {
        if (axis == default) return PhysicsVector3.UnitX;
        var unit = Unit(axis); long x = Abs(unit.XRaw), y = Abs(unit.YRaw), z = Abs(unit.ZRaw);
        var seed = x <= y && x <= z ? PhysicsVector3.UnitX : y <= z ? PhysicsVector3.UnitY : PhysicsVector3.UnitZ;
        // Project the least-aligned positive world axis: a coincident Y segment
        // therefore chooses +X. Equal seed components use X, then Y, then Z.
        var normal = Unit(seed - unit * Fix64.FromRaw(Dot(unit, seed))); return Canonical(normal);
    }
    private static PhysicsVector3 CoincidentNormal(PhysicsVector3 a, PhysicsVector3 b, PhysicsVector3 delta)
    {
        var cross = PhysicsVector3.Cross(Unit(a), Unit(b));
        var normal = cross == default ? Perpendicular(a) : Canonical(Unit(cross));
        return Dot(normal, delta) < 0 ? -normal : normal;
    }
    private static PhysicsVector3 Canonical(PhysicsVector3 v) => (v.XRaw != 0 ? v.XRaw : v.YRaw != 0 ? v.YRaw : v.ZRaw) < 0 ? -v : v;
    private static bool ZeroCross(PhysicsVector3 a, PhysicsVector3 b) => checked((Int128)a.YRaw * b.ZRaw - (Int128)a.ZRaw * b.YRaw) == 0
        && checked((Int128)a.ZRaw * b.XRaw - (Int128)a.XRaw * b.ZRaw) == 0 && checked((Int128)a.XRaw * b.YRaw - (Int128)a.YRaw * b.XRaw) == 0;
    private static RigidContact Contact(Leaf a, uint b, ulong feature, PhysicsVector3 first, PhysicsVector3 second, PhysicsVector3 normal, long gap)
    {
        if (RigidSolverPreparationPolicy.Legacy) return ContactLegacy(a, b, feature, first, second, normal, gap);
        // Two signed long inputs sum within Int128; their RNE average remains
        // within long. Preserve the same signed nearest-even midpoint as before.
        return new(a.Body, b, feature, new(DynamicsMath.Divide((Int128)first.XRaw + second.XRaw, 2),
            DynamicsMath.Divide((Int128)first.YRaw + second.YRaw, 2), DynamicsMath.Divide((Int128)first.ZRaw + second.ZRaw, 2)),
            normal, gap < 0 ? checked(-gap) : 0, a.Child, 0);
    }
    private static RigidContact ContactLegacy(Leaf a, uint b, ulong feature, PhysicsVector3 first, PhysicsVector3 second, PhysicsVector3 normal, long gap) =>
        new(a.Body, b, feature, new(RigidShapeGeometry.Round((BigInteger)first.XRaw + second.XRaw, 2),
            RigidShapeGeometry.Round((BigInteger)first.YRaw + second.YRaw, 2), RigidShapeGeometry.Round((BigInteger)first.ZRaw + second.ZRaw, 2)),
            normal, gap < 0 ? checked(-gap) : 0, a.Child, 0);
    private static RigidContact[] Unique(List<RigidContact> contacts)
    {
        if (!RigidSolverPreparationPolicy.Legacy)
        {
            if (contacts.Count == 0) return [];
            if (contacts.Count == 1) return [contacts[0]];
            if (contacts.Count == 2)
            {
                var first = contacts[0]; var second = contacts[1];
                // GroupBy keeps first appearance; each stable Feature ordering
                // also keeps the first contact on a tie, including equal points.
                if (first.Point == second.Point) return [second.FeatureId < first.FeatureId ? second : first];
                return second.FeatureId < first.FeatureId ? [second, first] : [first, second];
            }
        }
        return contacts.GroupBy(c => c.Point).Select(g => g.OrderBy(c => c.FeatureId).First()).OrderBy(c => c.FeatureId).ToArray();
    }
    private static RigidContact[] Sort(List<RigidContact> contacts)
    {
        if (!RigidSolverPreparationPolicy.Legacy)
        {
            if (contacts.Count == 0) return [];
            if (contacts.Count == 1) return [contacts[0]];
            if (contacts.Count == 2)
            {
                var first = contacts[0]; var second = contacts[1];
                return CompareIdentity(second, first) < 0 ? [second, first] : [first, second];
            }
        }
        return contacts.OrderBy(c => c.BodyA).ThenBy(c => c.BodyB).ThenBy(c => c.ChildA).ThenBy(c => c.ChildB).ThenBy(c => c.FeatureId).ToArray();
    }
    private static int CompareIdentity(RigidContact a, RigidContact b)
    {
        int comparison = a.BodyA.CompareTo(b.BodyA); if (comparison != 0) return comparison;
        comparison = a.BodyB.CompareTo(b.BodyB); if (comparison != 0) return comparison;
        comparison = a.ChildA.CompareTo(b.ChildA); if (comparison != 0) return comparison;
        comparison = a.ChildB.CompareTo(b.ChildB); return comparison != 0 ? comparison : a.FeatureId.CompareTo(b.FeatureId);
    }
    private static PhysicsVector3 ClampBox(PhysicsVector3 p, PhysicsVector3 d) => new(Math.Clamp(p.XRaw, -d.XRaw, d.XRaw), Math.Clamp(p.YRaw, -d.YRaw, d.YRaw), Math.Clamp(p.ZRaw, -d.ZRaw, d.ZRaw));
    private static PhysicsVector3 Column(PhysicsMatrix3 m, int axis) => axis switch { 0 => new(m.M11Raw, m.M21Raw, m.M31Raw), 1 => new(m.M12Raw, m.M22Raw, m.M32Raw), _ => new(m.M13Raw, m.M23Raw, m.M33Raw) };
    private static PhysicsVector3 WithComponent(PhysicsVector3 p, int axis, long raw) => axis switch { 0 => p with { XRaw = raw }, 1 => p with { YRaw = raw }, _ => p with { ZRaw = raw } };
    private static long Component(PhysicsVector3 p, int axis) => axis switch { 0 => p.XRaw, 1 => p.YRaw, _ => p.ZRaw };
    private static BigInteger ExactDot(PhysicsVector3 a, PhysicsVector3 b)
    {
        if (RigidSolverPreparationPolicy.Legacy) return ExactDotLegacy(a, b);
        try
        {
            Int128 sum = checked((Int128)a.XRaw * b.XRaw + (Int128)a.YRaw * b.YRaw);
            sum = checked(sum + (Int128)a.ZRaw * b.ZRaw);
            return (BigInteger)sum;
        }
        catch (OverflowException)
        {
            // The original dot is unbounded, including intermediate cancellation.
            // A wide prefix therefore falls back rather than becoming a new guard.
            return ExactDotLegacy(a, b);
        }
    }
    private static BigInteger ExactDotLegacy(PhysicsVector3 a, PhysicsVector3 b) => (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw + (BigInteger)a.ZRaw * b.ZRaw;
    private static long Dot(PhysicsVector3 a, PhysicsVector3 b) => PhysicsVector3.Dot(a, b).Raw;
    private static long Abs(long x) => x < 0 ? checked(-x) : x;
}
