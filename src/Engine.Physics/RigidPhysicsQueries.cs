using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Counts for a successfully completed query written into a caller buffer. Overflow means the ordered result prefix was written.</summary>
public readonly record struct RigidQueryWriteResult(int TotalCount, int WrittenCount)
{
    public bool Overflow => WrittenCount < TotalCount;
}

/// <summary>
/// Convenient read-only queries over one World's current pose. Every method
/// completes the existing v7 whole query before returning a selected hit or
/// writing a buffer. Try/Any/Write currently allocate the full result array;
/// the buffer APIs are not allocation-free queries. No state enters a snapshot.
/// </summary>
public sealed class RigidPhysicsQueries
{
    public const string ContractId = RigidDynamicsWorld.QueryContractId + "|shape-facade-fix64-all-first-any-atomic-buffer-prefix-v1";
    private readonly RigidDynamicsWorld _world;
    internal RigidPhysicsQueries(RigidDynamicsWorld world) => _world = world;

    /// <summary>Ray direction is normalized by the existing query; maximumDistance is 0..64m.</summary>
    public RigidQueryHit[] RaycastAll(PhysicsVector3 origin, PhysicsVector3 direction, Fix64 maximumDistance, RigidQueryFilter? filter = null)
        => _world.Raycast(origin, direction, maximumDistance.Raw, filter);
    /// <summary>First hit in the existing Fraction/ID/child/triangle order. Empty results set hit to default.</summary>
    public bool TryRaycast(PhysicsVector3 origin, PhysicsVector3 direction, Fix64 maximumDistance, out RigidQueryHit hit, RigidQueryFilter? filter = null)
    {
        var hits = RaycastAll(origin, direction, maximumDistance, filter);
        hit = hits.Length == 0 ? default : hits[0]; return hits.Length != 0;
    }
    public bool AnyRaycast(PhysicsVector3 origin, PhysicsVector3 direction, Fix64 maximumDistance, RigidQueryFilter? filter = null)
        => RaycastAll(origin, direction, maximumDistance, filter).Length != 0;
    /// <summary>Exact closed overlap, preserving every leaf/triangle result and the existing ID order.</summary>
    public RigidQueryHit[] OverlapAll(RigidQueryShape shape, RigidQueryFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(shape); return _world.Overlap(shape.Source, filter);
    }
    public bool CheckOverlap(RigidQueryShape shape, RigidQueryFilter? filter = null) => OverlapAll(shape, filter).Length != 0;
    /// <summary>Pure translation; each component is within +/-1/8m. Existing 4096raw proximity-band and orientation checks apply.</summary>
    public RigidQueryHit[] ShapeCastAll(RigidQueryShape shape, PhysicsVector3 translation, RigidQueryFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(shape); return _world.ShapeCast(shape.Source, translation, filter);
    }
    public bool TryShapeCast(RigidQueryShape shape, PhysicsVector3 translation, out RigidQueryHit hit, RigidQueryFilter? filter = null)
    {
        var hits = ShapeCastAll(shape, translation, filter);
        hit = hits.Length == 0 ? default : hits[0]; return hits.Length != 0;
    }
    public bool AnyShapeCast(RigidQueryShape shape, PhysicsVector3 translation, RigidQueryFilter? filter = null)
        => ShapeCastAll(shape, translation, filter).Length != 0;

    /// <summary>Writes only after the full query succeeds. Destination tail is unchanged; overflow reports all hits, not an early-exit result.</summary>
    public RigidQueryWriteResult WriteRaycast(PhysicsVector3 origin, PhysicsVector3 direction, Fix64 maximumDistance, Span<RigidQueryHit> destination, RigidQueryFilter? filter = null)
        => Write(RaycastAll(origin, direction, maximumDistance, filter), destination);
    public RigidQueryWriteResult WriteOverlap(RigidQueryShape shape, Span<RigidQueryHit> destination, RigidQueryFilter? filter = null)
        => Write(OverlapAll(shape, filter), destination);
    public RigidQueryWriteResult WriteShapeCast(RigidQueryShape shape, PhysicsVector3 translation, Span<RigidQueryHit> destination, RigidQueryFilter? filter = null)
        => Write(ShapeCastAll(shape, translation, filter), destination);
    private static RigidQueryWriteResult Write(RigidQueryHit[] hits, Span<RigidQueryHit> destination)
    {
        int count = Math.Min(hits.Length, destination.Length);
        hits.AsSpan(0, count).CopyTo(destination); return new(hits.Length, count);
    }
}

public sealed partial class RigidDynamicsWorld
{
    /// <summary>A read-only facade bound to this World, reading its current pose on each call. Reacquire it if an owner replaces the World.</summary>
    public RigidPhysicsQueries Queries => new(this);
}
