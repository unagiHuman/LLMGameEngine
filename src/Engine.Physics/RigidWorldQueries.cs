using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Owned query result. Normal points outward from the target; an initial
/// inside/overlap has no unique surface normal and returns zero. Overlap returns
/// zero point/distance/fraction, rather than claiming a penetration witness.</summary>
public readonly record struct RigidQueryHit(uint TargetId, uint ChildId, uint TriangleId, uint SourceChildId, ulong FeatureId,
    long FractionRaw, long DistanceRaw, PhysicsVector3 Point, PhysicsVector3 Normal, bool StartedInside, bool ProximityBand)
{
    /// <summary>Fraction of the finite ray segment or shape translation, as Q32.32.</summary>
    public Fix64 Fraction => Fix64.FromRaw(FractionRaw);
    /// <summary>Travel distance in metres, as Q32.32. Overlap results are zero.</summary>
    public Fix64 Distance => Fix64.FromRaw(DistanceRaw);
}

public sealed partial class RigidDynamicsWorld
{
    public const string QueryContractId = "physics-world-query-affine-exact-ray128-overlap-translationband4096-idchildtri-v7";
    public const int MaximumQueryHits = 8192;
    private static void QueryBound(PhysicsVector3 value)
    {
        if (Int128.Abs(value.XRaw) > 1024 * (Int128)S || Int128.Abs(value.YRaw) > 1024 * (Int128)S || Int128.Abs(value.ZRaw) > 1024 * (Int128)S)
            throw new RigidBodyException("QUERY_BOUNDS");
    }
    private static void AddQuery(List<RigidQueryHit> hits, RigidQueryHit hit)
    {
        if (hits.Count == MaximumQueryHits) throw new RigidBodyException("QUERY_RESULT_COUNT"); hits.Add(hit);
    }
    private static RigidQueryHit[] OrderedQueries(List<RigidQueryHit> hits, bool distanceOrder)
    {
        var ordered = distanceOrder ? hits.OrderBy(h => h.FractionRaw).ThenBy(h => h.TargetId) : hits.OrderBy(h => h.TargetId);
        return ordered.ThenBy(h => h.ChildId).ThenBy(h => h.TriangleId).ThenBy(h => h.SourceChildId).ThenBy(h => h.FeatureId).ToArray();
    }
    private static RigidMeshTriangle QueryTriangle(RigidStaticMeshCollider mesh, uint id)
    { var t = mesh.Mesh.GetTriangle(id); return t with { A = t.A + mesh.Position, B = t.B + mesh.Position, C = t.C + mesh.Position }; }
    private static uint[] QueryTriangles(RigidQueryGeometry.Primitive leaf, RigidStaticMeshCollider mesh)
    {
        var bounds = RigidQueryGeometry.Bounds(leaf);
        return mesh.Mesh.CandidateTriangleIds(new(bounds.Min - mesh.Position, bounds.Max - mesh.Position));
    }
    internal static bool QueryOverlaps(ContactBody a, ContactBody b)
    {
        var first = RigidQueryGeometry.Leaves(a); var second = RigidQueryGeometry.Leaves(b);
        return first.Any(x => second.Any(y => RigidQueryGeometry.Intersects(x, y)));
    }
    internal static bool QueryOverlaps(ContactBody a, RigidPlane plane)
        => RigidQueryGeometry.Leaves(a).Any(x => RigidQueryGeometry.Intersects(x, plane));
    internal static bool QueryOverlaps(ContactBody a, RigidStaticMeshCollider mesh)
        => RigidQueryGeometry.Leaves(a).Any(x => QueryTriangles(x, mesh).Any(id => RigidQueryGeometry.Intersects(x, QueryTriangle(mesh, id))));

    /// <summary>All finite-segment ray hits. Direction is normalized, maximum
    /// distance is 0..64m, and endpoints must be within ±1024m. Closed touching
    /// and inside starts return fraction zero. Mesh rays respect FrontOnly.</summary>
    public RigidQueryHit[] Raycast(PhysicsVector3 origin, PhysicsVector3 direction, long maximumDistanceRaw, RigidQueryFilter? filter = null)
    {
        ValidateQueryFilter(filter); QueryBound(origin);
        if (maximumDistanceRaw < 0 || maximumDistanceRaw > 64 * S) throw new RigidBodyException("QUERY_DISTANCE");
        var unit = RigidQueryGeometry.Unit(RigidQueryGeometry.Point.Of(direction)); if (unit == default) throw new RigidBodyException("QUERY_DIRECTION");
        var travel = unit * Fix64.FromRaw(maximumDistanceRaw); QueryBound(origin + travel); var hits = new List<RigidQueryHit>();
        void Add(uint id, uint child, uint triangle, RigidQueryGeometry.RayResult? value)
        {
            if (value is not { } ray) return;
            long fraction = RigidShapeGeometry.Round(ray.Fraction.N * S, ray.Fraction.D);
            long distance = RigidShapeGeometry.Round(ray.Fraction.N * maximumDistanceRaw, ray.Fraction.D);
            var point = (RigidQueryGeometry.Point.Of(origin) + RigidQueryGeometry.Point.Of(travel) * ray.Fraction).Rounded;
            AddQuery(hits, new(id, child, triangle, 0, triangle, fraction, distance, point, ray.Normal, ray.Inside, false));
        }
        var bounds = new PhysicsAabb(new(Math.Min(origin.XRaw, origin.XRaw + travel.XRaw), Math.Min(origin.YRaw, origin.YRaw + travel.YRaw), Math.Min(origin.ZRaw, origin.ZRaw + travel.ZRaw)),
            new(Math.Max(origin.XRaw, origin.XRaw + travel.XRaw), Math.Max(origin.YRaw, origin.YRaw + travel.YRaw), Math.Max(origin.ZRaw, origin.ZRaw + travel.ZRaw)));
        foreach (uint bodyId in QueryBodyCandidates(bounds))
        {
            var body = _bodies[_indices[bodyId]];
            if (!QueryAllows(bodyId, filter)) continue;
            foreach (var leaf in RigidQueryGeometry.Leaves(body)) Add(body.State.Definition.Id, leaf.ChildId, 0, RigidQueryGeometry.Ray(leaf, origin, travel));
        }
        foreach (var plane in _planes) if (QueryAllows(plane.Id, filter)) Add(plane.Id, 0, 0, RigidQueryGeometry.Ray(plane, origin, travel));
        foreach (var mesh in _meshes) if (QueryAllows(mesh.Id, filter))
            foreach (uint id in mesh.Mesh.CandidateTriangleIds(new(bounds.Min - mesh.Position, bounds.Max - mesh.Position)))
                Add(mesh.Id, 0, id, RigidQueryGeometry.Ray(QueryTriangle(mesh, id), mesh.Mesh.Sidedness, origin, travel));
        return OrderedQueries(hits, true);
    }

    /// <summary>Exact closed geometric overlap per leaf/triangle. Plane means
    /// its negative half-space. Mesh is a finite two-sided surface, independently
    /// of its one-way physical response policy. No solver skin/depth limits.</summary>
    public RigidQueryHit[] Overlap(ContactBody shape, RigidQueryFilter? filter = null)
    {
        ValidateQueryFilter(filter); var source = RigidQueryGeometry.Leaves(shape); var hits = new List<RigidQueryHit>();
        void Add(uint target, uint child, uint triangle, uint sourceChild) => AddQuery(hits, new(target, child, triangle, sourceChild, triangle, 0, 0, default, default, true, false));
        foreach (uint bodyId in QueryBodyCandidates(QueryBounds(source)))
        {
            var body = _bodies[_indices[bodyId]];
            if (!QueryAllows(bodyId, filter)) continue;
            foreach (var x in source) foreach (var y in RigidQueryGeometry.Leaves(body))
                if (RigidQueryGeometry.Intersects(x, y)) Add(body.State.Definition.Id, y.ChildId, 0, x.ChildId);
        }
        foreach (var plane in _planes) if (QueryAllows(plane.Id, filter)) foreach (var leaf in source)
            if (RigidQueryGeometry.Intersects(leaf, plane)) Add(plane.Id, 0, 0, leaf.ChildId);
        foreach (var mesh in _meshes) if (QueryAllows(mesh.Id, filter)) foreach (var leaf in source) foreach (uint id in QueryTriangles(leaf, mesh))
            if (RigidQueryGeometry.Intersects(leaf, QueryTriangle(mesh, id))) Add(mesh.Id, 0, id, leaf.ChildId);
        return OrderedQueries(hits, false);
    }

    /// <summary>Pure translation per owned leaf. Each translation component is
    /// within ±1/8m; query quaternion squared norm must be within 8raw of one.
    /// Targets stay at their current pose. Noninitial hits retain the existing
    /// 4096raw proximity-band semantics, not exact first-TOI certification.</summary>
    public RigidQueryHit[] ShapeCast(ContactBody shape, PhysicsVector3 translation, RigidQueryFilter? filter = null)
        => ShapeCastCore(shape, translation, filter, false);
    // Controller casts may certify a complete fixed-orientation translation
    // with a separating support plane. Keep the public v7 query behavior.
    internal RigidQueryHit[] ControllerShapeCast(ContactBody shape, PhysicsVector3 translation, RigidQueryFilter? filter = null)
        => ShapeCastCore(shape, translation, filter, true);
    private RigidQueryHit[] ShapeCastCore(ContactBody shape, PhysicsVector3 translation, RigidQueryFilter? filter, bool separatedPath)
    {
        ValidateQueryFilter(filter); _ = RigidQueryGeometry.Leaves(shape);
        if (Int128.Abs(translation.XRaw) > S / 8 || Int128.Abs(translation.YRaw) > S / 8 || Int128.Abs(translation.ZRaw) > S / 8)
            throw new RigidBodyException("QUERY_TRANSLATION");
        if (Int128.Abs((Int128)shape.State.Orientation.SquaredNormRaw() - S) > 8) throw new RigidBodyException("QUERY_ORIENTATION");
        QueryBound(shape.State.Position + translation); uint synthetic = 1;
        while (KnownCollider(synthetic)) synthetic++;
        var source = shape with { IsStatic = false, IsKinematic=false, State = shape.State with { Definition = shape.State.Definition with { Id = synthetic }, Velocity = new(translation.XRaw * 256, translation.YRaw * 256, translation.ZRaw * 256), AngularMomentum = default } };
        var hits = new List<RigidQueryHit>(); long length = translation.LengthRaw();
        void Add(ShapeSweepHit hit, bool mesh)
        {
            bool exactInitial = hit.StartedOverlap && !hit.ProximityBand;
            AddQuery(hits, new(hit.BodyB, hit.ChildB, mesh ? (uint)hit.FeatureId : 0, hit.ChildA, hit.FeatureId, hit.FractionRaw,
                RigidShapeGeometry.Round((BigInteger)length * hit.FractionRaw, S), hit.Point, exactInitial ? default : -hit.Normal, exactInitial, hit.ProximityBand));
        }
        foreach (var target in _bodies) if (QueryAllows(target.State.Definition.Id, filter))
        {
            var stationary = target with { IsStatic = true, IsKinematic=false, State = target.State with { Velocity = default, AngularMomentum = default } };
            foreach (var hit in RigidShapeSweep.QueryBetween(source, stationary, HRaw, separatedPath)) Add(hit, false);
        }
        foreach (var plane in _planes) if (QueryAllows(plane.Id, filter)) foreach (var hit in RigidShapeSweep.QueryPlane(source, plane, HRaw, separatedPath)) Add(hit, false);
        foreach (var mesh in _meshes) if (QueryAllows(mesh.Id, filter)) foreach (var hit in RigidShapeSweep.QueryMesh(source, mesh, HRaw, separatedPath)) Add(hit, true);
        return OrderedQueries(hits, true);
    }
}
