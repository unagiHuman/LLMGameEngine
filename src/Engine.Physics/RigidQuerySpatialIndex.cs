namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Physical skin bounds and exact affine Query geometry are separate views.
    // Their derived indices never enter Save or authoritative simulation state.
    private RigidSpatialIndex _queryBodyIndex = new(QueryBodyBounds);

    private static PhysicsAabb QueryBodyBounds(ContactBody body)
        => QueryBounds(RigidQueryGeometry.Leaves(body));
    private static PhysicsAabb QueryBounds(RigidQueryGeometry.Primitive[] leaves)
    {
        var bounds = RigidQueryGeometry.Bounds(leaves[0]);
        for (int i = 1; i < leaves.Length; i++)
            bounds = RigidShapeGeometry.Union(bounds, RigidQueryGeometry.Bounds(leaves[i]));
        return bounds;
    }
    private uint[] QueryBodyCandidates(PhysicsAabb bounds)
    {
        _queryBodyIndex.Sync(_bodies);
        return _queryBodyIndex.Query(bounds);
    }
}
