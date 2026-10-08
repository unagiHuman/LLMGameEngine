using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>
/// Immutable query geometry and pose. Query shapes carry no collider identity,
/// mass, velocity, or physical response. Self-exclusion belongs to the query filter.
/// </summary>
public sealed class RigidQueryShape
{
    private const long S = Fix64.Scale;
    private readonly ContactBody _source;
    public RigidGeometryKind ShapeKind => (RigidGeometryKind)_source.State.Definition.Shape;
    public PhysicsVector3 Center => _source.State.Position;
    public PhysicsQuaternion Orientation => _source.State.Orientation;
    /// <summary>Sphere=(radius,0,0); Box=half extents; Capsule=(radius,half centerline segment,0). Compound=zero.</summary>
    public PhysicsVector3 Dimensions => _source.State.Definition.Dimensions;
    internal ContactBody Source => _source;

    private RigidQueryShape(ContactBody source)
    {
        // Keep the legacy or owned geometry representation intact. In particular,
        // FromBody also preserves flat Compound child identifiers and legacy
        // Sphere/Box dimensions that exceed the owned geometry factory's 4m cap.
        _source = new(new(new(1, source.State.Definition.Shape, S, source.State.Definition.Dimensions),
            source.State.Position, default, source.State.Orientation, default), Geometry: source.Geometry);
        _ = RigidQueryGeometry.Leaves(_source);
    }

    /// <summary>Radius is in metres, within the owned geometry range 1/8..4m.</summary>
    public static RigidQueryShape Sphere(PhysicsVector3 center, Fix64 radius)
    {
        Extent(radius.Raw, "QUERY_SHAPE_RADIUS", "radius");
        return Create(center, RigidGeometry.Sphere(radius.Raw), null);
    }
    /// <summary>Each half extent is in metres, within the owned geometry range 1/8..4m.</summary>
    public static RigidQueryShape Box(PhysicsVector3 center, PhysicsVector3 halfExtents, PhysicsQuaternion? orientation = null)
    {
        Extent(halfExtents.XRaw, "QUERY_SHAPE_HALF_EXTENTS", "halfExtents.X");
        Extent(halfExtents.YRaw, "QUERY_SHAPE_HALF_EXTENTS", "halfExtents.Y");
        Extent(halfExtents.ZRaw, "QUERY_SHAPE_HALF_EXTENTS", "halfExtents.Z");
        return Create(center, RigidGeometry.Box(halfExtents), orientation);
    }
    /// <summary>
    /// The local Y centerline runs from -halfHeight to +halfHeight, with radius
    /// added at both ends. Radius is 1/8..4m; halfHeight is 0..4m. Thus total
    /// height is 2*(halfHeight+radius), and halfHeight=0 is a sphere.
    /// </summary>
    public static RigidQueryShape Capsule(PhysicsVector3 center, Fix64 radius, Fix64 halfHeight, PhysicsQuaternion? orientation = null)
    {
        Extent(radius.Raw, "QUERY_SHAPE_RADIUS", "radius");
        if (halfHeight.Raw < 0 || halfHeight.Raw > 4*S)
            throw new RigidBodyException("QUERY_SHAPE_HALF_HEIGHT", "halfHeight is the centerline half segment, within 0..4m");
        return Create(center, RigidGeometry.Capsule(radius.Raw, halfHeight.Raw), orientation);
    }
    /// <summary>
    /// Copies existing geometry and pose, including flat Compound children.
    /// Body identity, mass, velocity, angular momentum, and static/kinematic
    /// status are ignored. Geometry/definition agreement and pose remain checked.
    /// The body's ID does not imply self-exclusion; use a filter SourceId.
    /// </summary>
    public static RigidQueryShape FromBody(ContactBody body) => new(body);
    /// <summary>A cooked solid posed about its centre of mass.</summary>
    public static RigidQueryShape ConvexHull(PhysicsVector3 center, RigidConvexHull hull, PhysicsQuaternion? orientation = null)
        => Create(center,RigidGeometry.ConvexHull(hull),orientation);

    private static RigidQueryShape Create(PhysicsVector3 center, RigidGeometry geometry, PhysicsQuaternion? orientation)
    {
        if (Int128.Abs(center.XRaw) > 1024*(Int128)S || Int128.Abs(center.YRaw) > 1024*(Int128)S || Int128.Abs(center.ZRaw) > 1024*(Int128)S)
            throw new RigidBodyException("QUERY_BOUNDS", "center components must be within +/-1024m");
        var q = orientation ?? PhysicsQuaternion.Identity;
        if (Int128.Abs(q.XRaw) > S+64 || Int128.Abs(q.YRaw) > S+64 || Int128.Abs(q.ZRaw) > S+64 || Int128.Abs(q.WRaw) > S+64
            || Int128.Abs((Int128)q.SquaredNormRaw()-S) > PhysicsQuaternion.UnitSquaredNormToleranceRaw)
            throw new RigidBodyException("QUERY_ORIENTATION", "orientation squared norm must be within 64raw of one; ShapeCast requires 8raw");
        return new(new(new(new(1, (RigidShape)geometry.ShapeKind, S, geometry.Dimensions), center,
            default, q.Canonicalize(), default), Geometry: geometry));
    }
    private static void Extent(long raw, string code, string name)
    {
        if (raw < S/8 || raw > 4*S) throw new RigidBodyException(code, name+" must be within 1/8..4m");
    }
}
