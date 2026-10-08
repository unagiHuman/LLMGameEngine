using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    private static RigidQueryGeometry.Primitive QueryPrimitive(Placed p) => new(p.Leaf.Id, p.Leaf.Kind, p.Leaf.Dimensions, p.Position, p.Orientation,p.Leaf.Hull);
    private static Placed QueryPlace(Motion motion, Leaf leaf, long time)
    {
        var first = motion.Place(leaf, 0); var displacement = first.Velocity * Fix64.FromRaw(time);
        return first with { Position = first.Position + displacement, RootPosition = first.RootPosition + displacement };
    }
    private static ShapeSweepHit QueryInitial(Motion source, uint target, Leaf leaf, uint targetChild, ulong feature)
        => new(source.Body.State.Definition.Id, target, leaf.Id, targetChild, feature, 0, 0, default, default, true, false);
    private static bool QuerySeparatedPath(Distance d, PhysicsVector3 velocity, long duration)
    {
        // With fixed support orientations, only translation projected onto
        // this separating plane can close its gap. Reserve eight raw units
        // for independently rounded positions/projections, in addition to
        // the distance interval's existing DistanceGuardRaw.
        Int128 dot = ExactDot(velocity, d.Normal);
        long floorLength = d.Normal.LengthRaw() - 1;
        if (floorLength <= 0) return false;
        Int128 denominator = (Int128)S * floorLength;
        Int128 closing = dot > 0 ? (dot * duration + denominator - 1) / denominator : 0;
        return !d.Inside && d.Lower > closing + 8;
    }
    private static long QueryClosingSpeed(PhysicsVector3 velocity, PhysicsVector3 normal, long remaining)
    {
        long length = normal.LengthRaw() - 1; if (length <= 1) return velocity.LengthRaw();
        Int128 dot = ExactDot(velocity, normal);
        long closing = dot > 0 ? checked((long)((dot + length - 1) / length)) : 0;
        // Each CA sample may choose a different supporting plane. The current
        // plane certifies this entire remaining interval; reserving eight raw
        // units for endpoint rounding keeps its projected travel conservative.
        return checked(closing + (long)(((Int128)8 * S + remaining - 1) / remaining));
    }
    internal static ShapeSweepHit[] QueryBetween(ContactBody source, ContactBody target, long duration, bool separatedPath = false)
    {
        var a = new Motion(source); var b = new Motion(target); long speed = Speed(a, b, true); var hits = new List<ShapeSweepHit>();
        foreach (var x in a.Leaves) foreach (var y in b.Leaves)
        {
            if (RigidQueryGeometry.Intersects(QueryPrimitive(a.Place(x, 0)), QueryPrimitive(b.Place(y, 0))))
            { hits.Add(QueryInitial(a, target.State.Definition.Id, x, y.Id, Feature(x.Kind, y.Kind, 0, 0))); continue; }
            if (source.State.Velocity == default) continue;
            Distance Sample(long time, long remaining) => ConvexDistance(QueryPlace(a, x, time), b.Place(y, 0), Travel(speed, remaining), separatedPath);
            if (separatedPath && QuerySeparatedPath(Sample(0, duration), source.State.Velocity, duration)) continue;
            // This initial-depth delegate never calls contact manifold code.
            // Exact overlap has already been returned at time zero above.
            var hit = Advance(a, b, x, y, duration, speed, Sample, () => 0, true,
                separatedPath ? (time, remaining, normal) => QueryClosingSpeed(source.State.Velocity, normal, remaining) : null); if (hit is { } value) hits.Add(value);
        }
        return Ordered(hits);
    }
    internal static ShapeSweepHit[] QueryPlane(ContactBody source, RigidPlane plane, long duration, bool separatedPath = false)
    {
        var motion = new Motion(source); var n = Unit(plane.Normal); long offset = (Fix64.FromRaw(plane.OffsetRaw) / plane.Normal.Length()).Raw;
        var hits = new List<ShapeSweepHit>(); long speed = Speed(motion, null, true);
        foreach (var leaf in motion.Leaves)
        {
            if (RigidQueryGeometry.Intersects(QueryPrimitive(motion.Place(leaf, 0)), plane))
            { hits.Add(QueryInitial(motion, plane.Id, leaf, 0, Feature(leaf.Kind, 0, 0, 0))); continue; }
            if (source.State.Velocity == default) continue;
            Distance Sample(long time, long remaining)
            {
                var p = QueryPlace(motion, leaf, time); var point = Support(p, -n); long gap = checked(PhysicsVector3.Dot(n, point.Point).Raw - offset);
                return new(Math.Max(0, gap - DistanceGuardRaw), Math.Max(0, gap + DistanceGuardRaw), point.Point, point.Point - n * Fix64.FromRaw(gap), -n, Feature(leaf.Kind, 0, point.Feature, 0), gap <= 0);
            }
            if (separatedPath && QuerySeparatedPath(Sample(0, duration), source.State.Velocity, duration)) continue;
            var hit = Advance(motion, null, leaf, new(plane.Id, 0, default, default, PhysicsQuaternion.Identity), duration, speed, Sample, () => 0, true,
                separatedPath ? (time, remaining, normal) => QueryClosingSpeed(source.State.Velocity, normal, remaining) : null);
            if (hit is { } value) hits.Add(value);
        }
        return Ordered(hits);
    }
    internal static ShapeSweepHit[] QueryMesh(ContactBody source, RigidStaticMeshCollider mesh, long duration, bool separatedPath = false)
    {
        var motion = new Motion(source); long speed = Speed(motion, null, true); var hits = new List<ShapeSweepHit>();
        foreach (var leaf in motion.Leaves)
        {
            var first = QueryPrimitive(motion.Place(leaf, 0)); var last = QueryPrimitive(QueryPlace(motion, leaf, duration));
            var bounds = RigidShapeGeometry.Union(RigidQueryGeometry.Bounds(first), RigidQueryGeometry.Bounds(last));
            var pad = new PhysicsVector3(ContactBandRaw + DistanceGuardRaw, ContactBandRaw + DistanceGuardRaw, ContactBandRaw + DistanceGuardRaw);
            foreach (uint id in mesh.Mesh.CandidateTriangleIds(new(bounds.Min - pad - mesh.Position, bounds.Max + pad - mesh.Position)))
            {
                var authored = mesh.Mesh.GetTriangle(id); var triangle = authored with { A = authored.A + mesh.Position, B = authored.B + mesh.Position, C = authored.C + mesh.Position };
                var atStart = motion.Place(leaf, 0); bool front = mesh.Mesh.Sidedness != RigidMeshSidedness.FrontOnly || MeshFront(atStart, triangle);
                if (RigidQueryGeometry.Intersects(first, triangle)) { hits.Add(QueryInitial(motion, mesh.Id, leaf, 0, MeshFeature(id, 0))); continue; }
                if (source.State.Velocity == default || !front && MeshBackPath(motion, leaf, triangle, duration)) continue;
                Distance Sample(long time, long remaining) => MeshDistance(QueryPlace(motion, leaf, time), triangle, Travel(speed, remaining));
                if (separatedPath && QuerySeparatedPath(Sample(0, duration), source.State.Velocity, duration)) continue;
                var hit = Advance(motion, null, leaf, new(mesh.Id, 0, default, default, PhysicsQuaternion.Identity), duration, speed, Sample, () => 0, true,
                    separatedPath ? (time, remaining, normal) => QueryClosingSpeed(source.State.Velocity, normal, remaining)
                    : leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule ? (time, remaining, normal) => MeshProjectedSpeed(motion, leaf, time, remaining, normal) : null);
                if (hit is not { } value) continue;
                var placed = QueryPlace(motion, leaf, (Fix64.FromRaw(duration) * Fix64.FromRaw(value.FractionRaw)).Raw);
                if (leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule && RigidMeshCollision.CurveTriangleInternalLateral(mesh.Mesh, leaf.Kind, leaf.Dimensions, placed.Position, placed.Orientation, triangle)) continue;
                if (mesh.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && !MeshFront(placed, triangle))
                {
                    if (MeshBackPath(motion, leaf, triangle, duration)) continue;
                    throw new RigidBodyException("MESH_SWEEP_SIDEDNESS_PATH");
                }
                hits.Add(value);
            }
        }
        return Ordered(hits);
    }
}
