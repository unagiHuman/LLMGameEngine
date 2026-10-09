using System.Numerics;
using Engine.Core.Numerics.Prototypes;
using P = Engine.Physics.RigidQueryGeometry.Point;
using F = Engine.Physics.RigidQueryGeometry.Fraction;
using Primitive = Engine.Physics.RigidQueryGeometry.Primitive;
using Pair = Engine.Physics.RigidConvexGeometry.Pair;
using Poly = Engine.Physics.RigidConvexGeometry.Poly;

namespace Engine.Physics.Batched;

/// <summary>
/// Tick-initial contact model. Overlap keeps the old shared solver point and depth;
/// separation supplies two independently rounded closest surface witnesses.
/// </summary>
internal readonly record struct BatchedManifoldSeed(RigidContact Geometry,
    PhysicsVector3 WitnessA, PhysicsVector3 WitnessB, long SignedSeparationRaw);

/// <summary>
/// Cold, deterministic speculative geometry for the bounded primitive backend.
/// Rational feature comparisons use the existing exact query geometry. A later
/// manifold refresh transports these witnesses; it does not discover new features.
/// The owner must retain its motion proofs, fallback and fresh final quality guard.
/// </summary>
internal static class BatchedSpeculativeGeometry
{
    private const long S = Fix64.Scale;
    private const ulong PairFeature = 0xFAUL << 56;
    private const ulong PlaneFeature = 0xFBUL << 56;

    internal static BatchedManifoldSeed[] Generate(ContactBody first, ContactBody second, long marginRaw)
    {
        CheckMargin(marginRaw);
        var a = PoseOnly(first); var b = PoseOnly(second);
        if (a.State.Definition.Id == b.State.Definition.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
        if (a.State.Definition.Id > b.State.Definition.Id) (a, b) = (b, a);
        var pa = MakePrimitive(a); var pb = MakePrimitive(b);

        // Skin-expanded root AABBs are supersets of the affine/curved primitives.
        // Their separation is only a lower bound, never a substitute for witnesses.
        if (BoundsTooFar(a, b, marginRaw)) return [];
        var overlap = a.Geometry is null && b.Geometry is null
            ? RigidCollision.BetweenUnchecked(a.State, b.State)
            : RigidShapeCollision.Between(a, b);
        if (overlap.Any(c => c.PenetrationRaw > 0)
            || overlap.Length != 0 && RigidQueryGeometry.Intersects(pa, pb))
            return overlap.Select(c => new BatchedManifoldSeed(c, c.Point, c.Point, checked(-c.PenetrationRaw))).ToArray();

        Pair closest; int featureOrdinal = 0;
        if (pa.Kind == RigidGeometryKind.Box && pb.Kind == RigidGeometryKind.Box)
            (closest, featureOrdinal) = ClosestBoxes(RigidConvexGeometry.Of(pa), RigidConvexGeometry.Of(pb));
        else if (pa.Kind == RigidGeometryKind.Box)
        {
            var segment = RigidQueryGeometry.Segment(pb);
            var reversed = RigidConvexGeometry.SegmentBoundary(RigidConvexGeometry.Of(pa), segment.A, segment.B);
            closest = new(reversed.B, reversed.A, reversed.Square);
        }
        else if (pb.Kind == RigidGeometryKind.Box)
        {
            var segment = RigidQueryGeometry.Segment(pa);
            closest = RigidConvexGeometry.SegmentBoundary(RigidConvexGeometry.Of(pb), segment.A, segment.B);
        }
        else
        {
            var sa = RigidQueryGeometry.Segment(pa); var sb = RigidQueryGeometry.Segment(pb);
            closest = RigidConvexGeometry.SegmentSegment(sa.A, sa.B, sb.A, sb.B);
        }

        long radiusA = pa.Kind == RigidGeometryKind.Box ? 0 : pa.Dimensions.XRaw;
        long radiusB = pb.Kind == RigidGeometryKind.Box ? 0 : pb.Dimensions.XRaw;
        long radii = checked(radiusA + radiusB), reach = checked(radii + marginRaw);
        if (closest.Square.CompareTo(Square(reach)) > 0) return [];
        // Existing overlap manifolds own penetration and its lever arms. A query
        // overlap that had no such manifold is an explicit owner fallback request.
        if (closest.Square.CompareTo(Square(radii)) <= 0)
            throw new RigidBodyException("BATCHED_SPECULATIVE_GEOMETRY_FALLBACK");
        var normal = RigidQueryGeometry.Unit(closest.B - closest.A);
        if (normal == default) throw new RigidBodyException("BATCHED_SPECULATIVE_GEOMETRY_FALLBACK");
        var radial = P.Of(normal);
        var witnessA = (closest.A + radial * F.Make(radiusA, S)).Rounded;
        var witnessB = (closest.B - radial * F.Make(radiusB, S)).Rounded;
        // Radial normalization and witness rounding can move the projected gap by
        // a few raw units. Clamp only this separated model to its proven margin;
        // it must never create positive recovery from a quantization-only overlap.
        long gap = Math.Clamp(PhysicsVector3.Dot(witnessB - witnessA, normal).Raw, 0, marginRaw);
        ulong feature = PairFeature | ((ulong)pa.Kind << 48) | ((ulong)pb.Kind << 40) | (uint)featureOrdinal;
        var geometry = new RigidContact(a.State.Definition.Id, b.State.Definition.Id, feature,
            Midpoint(witnessA, witnessB), normal, 0);
        return [new(geometry, witnessA, witnessB, gap)];
    }

    internal static BatchedManifoldSeed[] AgainstPlane(ContactBody input, RigidPlane plane, long marginRaw)
    {
        CheckMargin(marginRaw); var body = PoseOnly(input); var primitive = MakePrimitive(body);
        RigidCollision.ValidatePlane(plane);
        if (body.State.Definition.Id == plane.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
        long length = plane.Normal.LengthRaw();
        var n = DynamicsMath.Unit(plane.Normal);
        long offset = (Fix64.FromRaw(plane.OffsetRaw) / Fix64.FromRaw(length)).Raw;
        var result = new List<BatchedManifoldSeed>(8);
        if (primitive.Kind == RigidGeometryKind.Box)
        {
            var vertices = RigidQueryGeometry.Vertices(primitive);
            for (int i = 0; i < vertices.Length; i++)
            {
                var witness = vertices[i].Rounded;
                AddPlane(result, body.State.Definition.Id, plane.Id, primitive.Kind, i, witness,
                    checked(PhysicsVector3.Dot(n, witness).Raw - offset), n, marginRaw);
            }
        }
        else
        {
            var axis = RigidQueryGeometry.Segment(primitive);
            long radius = primitive.Dimensions.XRaw;
            var first = axis.A.Rounded;
            AddPlane(result, body.State.Definition.Id, plane.Id, primitive.Kind, 0,
                first - n * Fix64.FromRaw(radius),
                checked(PhysicsVector3.Dot(n, first).Raw - offset - radius), n, marginRaw);
            if (primitive.Kind == RigidGeometryKind.Capsule && primitive.Dimensions.YRaw != 0)
            {
                var last = axis.B.Rounded;
                AddPlane(result, body.State.Definition.Id, plane.Id, primitive.Kind, 1,
                    last - n * Fix64.FromRaw(radius),
                    checked(PhysicsVector3.Dot(n, last).Raw - offset - radius), n, marginRaw);
            }
        }
        return result.ToArray();
    }

    private static void AddPlane(List<BatchedManifoldSeed> result, uint body, uint plane,
        RigidGeometryKind kind, int ordinal, PhysicsVector3 witness, long gap, PhysicsVector3 n, long margin)
    {
        if (gap > margin) return;
        var planeWitness = witness - n * Fix64.FromRaw(gap);
        var point = Midpoint(witness, planeWitness);
        long penetration = gap < 0 ? checked(-gap) : 0;
        var geometry = new RigidContact(body, plane, PlaneFeature | ((ulong)kind << 48) | (uint)ordinal,
            point, -n, penetration);
        result.Add(gap <= 0 ? new(geometry, point, point, gap) : new(geometry, witness, planeWitness, gap));
    }

    private static (Pair Pair, int Ordinal) ClosestBoxes(Poly a, Poly b)
    {
        Pair best = default; int bestOrdinal = 0, ordinal = 0; bool found = false;
        // Vertex-face and edge-edge cover every Euclidean closest feature pair of
        // two disjoint convex boxes, including face-interior and edge-interior hits.
        // Strict comparison retains the first canonical candidate on an exact tie.
        for (int i = 0; i < a.Vertices.Length; i++)
            foreach (var face in b.Faces)
                for (int j = 1; j < face.Length - 1; j++)
                    Consider(RigidConvexGeometry.PointTriangle(a.Vertices[i], b.Vertices[face[0]],
                        b.Vertices[face[j]], b.Vertices[face[j + 1]]), ordinal++, ref best, ref bestOrdinal, ref found);
        for (int i = 0; i < b.Vertices.Length; i++)
            foreach (var face in a.Faces)
                for (int j = 1; j < face.Length - 1; j++)
                {
                    var reverse = RigidConvexGeometry.PointTriangle(b.Vertices[i], a.Vertices[face[0]],
                        a.Vertices[face[j]], a.Vertices[face[j + 1]]);
                    Consider(new(reverse.B, reverse.A, reverse.Square), ordinal++, ref best, ref bestOrdinal, ref found);
                }
        foreach (var ea in a.Edges)
            foreach (var eb in b.Edges)
                Consider(RigidConvexGeometry.SegmentSegment(a.Vertices[ea.A], a.Vertices[ea.B],
                    b.Vertices[eb.A], b.Vertices[eb.B]), ordinal++, ref best, ref bestOrdinal, ref found);
        if (!found) throw new RigidBodyException("BATCHED_SPECULATIVE_GEOMETRY_FALLBACK");
        return (best, bestOrdinal);
    }

    private static void Consider(Pair candidate, int ordinal, ref Pair best, ref int bestOrdinal, ref bool found)
    {
        if (!found || candidate.Square.CompareTo(best.Square) < 0)
        { best = candidate; bestOrdinal = ordinal; found = true; }
    }

    private static F Square(long value) => F.Make((BigInteger)value * value, BigInteger.One);
    private static void CheckMargin(long margin)
    {
        if (margin < 0 || margin > 8 * S) throw new RigidBodyException("BATCHED_SPECULATIVE_MARGIN");
    }
    private static ContactBody PoseOnly(ContactBody body)
    {
        body = body with { State = body.State with
        { Orientation = body.State.Orientation.Canonicalize(), Velocity = default, AngularMomentum = default } };
        RigidContactSolver.Validate(body); return body;
    }
    private static Primitive MakePrimitive(ContactBody body)
    {
        var state = body.State;
        var kind = body.Geometry?.ShapeKind ?? (RigidGeometryKind)state.Definition.Shape;
        if (kind is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
            throw new RigidBodyException("BATCHED_SHAPE_UNSUPPORTED");
        return new(0, kind, body.Geometry?.Dimensions ?? state.Definition.Dimensions, state.Position, state.Orientation);
    }
    private static bool BoundsTooFar(ContactBody a, ContactBody b, long margin)
    {
        var x = RigidShapeCollision.Bounds(a); var y = RigidShapeCollision.Bounds(b);
        long dx = Math.Max(0, Math.Max(checked(y.Min.XRaw - x.Max.XRaw), checked(x.Min.XRaw - y.Max.XRaw)));
        long dy = Math.Max(0, Math.Max(checked(y.Min.YRaw - x.Max.YRaw), checked(x.Min.YRaw - y.Max.YRaw)));
        long dz = Math.Max(0, Math.Max(checked(y.Min.ZRaw - x.Max.ZRaw), checked(x.Min.ZRaw - y.Max.ZRaw)));
        return checked(checked((Int128)dx * dx + (Int128)dy * dy) + (Int128)dz * dz) > (Int128)margin * margin;
    }
    private static PhysicsVector3 Midpoint(PhysicsVector3 a, PhysicsVector3 b) => new(
        DynamicsMath.Divide(checked((Int128)a.XRaw + b.XRaw), 2),
        DynamicsMath.Divide(checked((Int128)a.YRaw + b.YRaw), 2),
        DynamicsMath.Divide(checked((Int128)a.ZRaw + b.ZRaw), 2));
}
