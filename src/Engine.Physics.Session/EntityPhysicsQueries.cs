using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Simulation;

namespace Engine.Physics.Session;

/// <summary>UUID and complete ECS lifetime, rather than a reusable collider ID alone.</summary>
public readonly record struct PhysicsQueryOwner(EntityId Entity, EcsEntityHandle Handle, uint ColliderId);

/// <summary>Collision filtering plus an optional owned source for self/pair exclusion.
/// A raw Collision.SourceId is refused: supply Source with its complete lifetime.</summary>
public readonly record struct EntityQueryFilter(RigidQueryFilter? Collision = null, PhysicsQueryOwner? Source = null);

/// <summary>A value observation of a committed pose. Tick is an observation clock,
/// not proof that the geometry remains current after Restore or another branch.</summary>
public readonly record struct EntityQueryHit(RigidQueryHit Geometry, PhysicsQueryOwner Owner, long Tick)
{
    public EntityId Entity => Owner.Entity;
    public EcsEntityHandle Handle => Owner.Handle;
    public uint TargetId => Geometry.TargetId;
    public uint ChildId => Geometry.ChildId;
    public uint TriangleId => Geometry.TriangleId;
    public uint SourceChildId => Geometry.SourceChildId;
    public ulong FeatureId => Geometry.FeatureId;
    public Fix64 Distance => Geometry.Distance;
    public Fix64 Fraction => Geometry.Fraction;
    public PhysicsVector3 Point => Geometry.Point;
    public PhysicsVector3 Normal => Geometry.Normal;
    public bool StartedInside => Geometry.StartedInside;
    public bool ProximityBand => Geometry.ProximityBand;
}

/// <summary>Synchronous current-owner queries. Each call resolves the latest committed
/// physics/ECS pair once; pending commands are not a speculative scene. No Save/Load
/// fork is constructed. All/Try/Any and Write still allocate internal query arrays.</summary>
public sealed class EntityPhysicsQueries
{
    public const string ContractId = "physics-query-convenience-ownedentity-fullhandle-currentowner-v1";
    private readonly Func<PhysicsQueryContext>? _read;
    private readonly Func<EntityPhysicsQueries>? _follow;
    internal EntityPhysicsQueries(Func<PhysicsQueryContext> read) => _read = read;
    private EntityPhysicsQueries(Func<EntityPhysicsQueries> follow) => _follow = follow;

    /// <summary>Follow an owner that may be replaced by a successful transaction.
    /// The provider runs once per call; it must return a current synchronous query view.</summary>
    public static EntityPhysicsQueries Follow(Func<EntityPhysicsQueries> current)
    { ArgumentNullException.ThrowIfNull(current); return new(current); }

    private PhysicsQueryContext Read()
    {
        var view = this;
        for (int depth = 0; depth < 64; depth++)
        {
            if (view._read is { } read) return read();
            view = view._follow!() ?? throw new EcsException("ENTITY_QUERY_PROVIDER_NULL");
        }
        throw new EcsException("ENTITY_QUERY_PROVIDER_CYCLE");
    }

    public long Tick => Read().Physics.Tick;
    public PhysicsQueryOwner Owner(EntityId entity) => Read().Owner(entity);
    public EntityQueryFilter Excluding(EntityId entity, RigidQueryFilter? collision = null)
        => new(collision, Owner(entity));
    /// <summary>Checks identity/lifetime only. It does not recheck the old hit geometry.</summary>
    public bool IsSameLifetime(PhysicsQueryOwner owner) => Read().IsSameLifetime(owner);

    public EntityQueryHit[] RaycastAll(PhysicsVector3 origin, PhysicsVector3 direction, Fix64 maximumDistance, EntityQueryFilter filter = default)
    { var c = Read(); return c.Map(c.Physics.Queries.RaycastAll(origin, direction, maximumDistance, c.Filter(filter))); }
    public bool TryRaycast(PhysicsVector3 origin, PhysicsVector3 direction, Fix64 maximumDistance, out EntityQueryHit hit, EntityQueryFilter filter = default)
    {
        var c = Read(); bool found = c.Physics.Queries.TryRaycast(origin, direction, maximumDistance, out var geometry, c.Filter(filter));
        hit = found ? c.Map(geometry) : default; return found;
    }
    public bool AnyRaycast(PhysicsVector3 origin, PhysicsVector3 direction, Fix64 maximumDistance, EntityQueryFilter filter = default)
    { var c = Read(); return c.Physics.Queries.AnyRaycast(origin, direction, maximumDistance, c.Filter(filter)); }
    public EntityQueryHit[] OverlapAll(RigidQueryShape shape, EntityQueryFilter filter = default)
    { var c = Read(); return c.Map(c.Physics.Queries.OverlapAll(shape, c.Filter(filter))); }
    public bool CheckOverlap(RigidQueryShape shape, EntityQueryFilter filter = default)
    { var c = Read(); return c.Physics.Queries.CheckOverlap(shape, c.Filter(filter)); }
    public EntityQueryHit[] ShapeCastAll(RigidQueryShape shape, PhysicsVector3 translation, EntityQueryFilter filter = default)
    { var c = Read(); return c.Map(c.Physics.Queries.ShapeCastAll(shape, translation, c.Filter(filter))); }
    public bool TryShapeCast(RigidQueryShape shape, PhysicsVector3 translation, out EntityQueryHit hit, EntityQueryFilter filter = default)
    {
        var c = Read(); bool found = c.Physics.Queries.TryShapeCast(shape, translation, out var geometry, c.Filter(filter));
        hit = found ? c.Map(geometry) : default; return found;
    }
    public bool AnyShapeCast(RigidQueryShape shape, PhysicsVector3 translation, EntityQueryFilter filter = default)
    { var c = Read(); return c.Physics.Queries.AnyShapeCast(shape, translation, c.Filter(filter)); }
    public RigidQueryWriteResult WriteRaycast(PhysicsVector3 origin, PhysicsVector3 direction, Fix64 maximumDistance,
        Span<EntityQueryHit> destination, EntityQueryFilter filter = default)
        => Copy(RaycastAll(origin, direction, maximumDistance, filter), destination);
    public RigidQueryWriteResult WriteOverlap(RigidQueryShape shape, Span<EntityQueryHit> destination, EntityQueryFilter filter = default)
        => Copy(OverlapAll(shape, filter), destination);
    public RigidQueryWriteResult WriteShapeCast(RigidQueryShape shape, PhysicsVector3 translation,
        Span<EntityQueryHit> destination, EntityQueryFilter filter = default)
        => Copy(ShapeCastAll(shape, translation, filter), destination);
    private static RigidQueryWriteResult Copy(EntityQueryHit[] hits, Span<EntityQueryHit> destination)
    {
        int count = Math.Min(hits.Length, destination.Length);
        hits.AsSpan(0, count).CopyTo(destination); return new(hits.Length, count);
    }
}

internal readonly record struct PhysicsQueryContext(RigidDynamicsWorld Physics, EcsWorld Ecs)
{
    internal PhysicsQueryOwner Owner(EntityId id)
    {
        var entity = Ecs.Get(id);
        var binding = entity.Components.SingleOrDefault(c => c.ComponentId == EcsPhysicsSession.BindingComponentId)
            ?? throw new EcsException("ENTITY_QUERY_NOT_COLLIDER");
        return new(id, entity.Handle, checked((uint)binding.Get(EcsPhysicsSession.ColliderIdField).Raw));
    }
    internal bool IsSameLifetime(PhysicsQueryOwner owner)
    {
        if (owner.ColliderId == 0 || !Ecs.TryGetHandle(owner.Entity, out var handle) || handle != owner.Handle) return false;
        var binding = Ecs.Get(handle).Components.SingleOrDefault(c => c.ComponentId == EcsPhysicsSession.BindingComponentId);
        return binding is not null && checked((uint)binding.Get(EcsPhysicsSession.ColliderIdField).Raw) == owner.ColliderId;
    }
    internal RigidQueryFilter? Filter(EntityQueryFilter filter)
    {
        if (filter.Collision is { SourceId: not 0 }) throw new EcsException("ENTITY_QUERY_SOURCE_TOKEN_REQUIRED");
        if (filter.Source is not { } source) return filter.Collision;
        if (!IsSameLifetime(source)) throw new EcsException("ENTITY_QUERY_STALE_SOURCE");
        return (filter.Collision ?? new RigidQueryFilter(1, uint.MaxValue)) with { SourceId = source.ColliderId };
    }
    private Dictionary<uint, PhysicsQueryOwner> Owners()
        => Ecs.Query(EcsPhysicsSession.BindingComponentId).ToDictionary(
            e => checked((uint)e.Components.Single(c => c.ComponentId == EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw),
            e => new PhysicsQueryOwner(e.Id, e.Handle, checked((uint)e.Components.Single(c => c.ComponentId == EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw)));
    internal EntityQueryHit Map(RigidQueryHit hit) => new(hit, Owners()[hit.TargetId], Physics.Tick);
    internal EntityQueryHit[] Map(RigidQueryHit[] hits)
    {
        if (hits.Length == 0) return [];
        var owners = Owners(); long tick = Physics.Tick;
        return hits.Select(h => new EntityQueryHit(h, owners[h.TargetId], tick)).ToArray();
    }
}

public sealed partial class MutableRigidSession
{
    public EntityPhysicsQueries PhysicsQueries => new(ReadPhysicsQueryContext);
    internal PhysicsQueryContext ReadPhysicsQueryContext() { Outside(); return new(_physics, _ecs); }
}
public sealed partial class MutableControllerSession
{
    public EntityPhysicsQueries PhysicsQueries => new(ReadPhysicsQueryContext);
    internal PhysicsQueryContext ReadPhysicsQueryContext() { Outside(); return _session.ReadPhysicsQueryContext(); }
}
public sealed partial class EditableControllerSession
{
    public EntityPhysicsQueries PhysicsQueries => new(ReadPhysicsQueryContext);
    internal PhysicsQueryContext ReadPhysicsQueryContext() { Outside(); return _session.ReadPhysicsQueryContext(); }
}
public sealed partial class LocomotionControllerSession
{
    public EntityPhysicsQueries PhysicsQueries => new(ReadPhysicsQueryContext);
    internal PhysicsQueryContext ReadPhysicsQueryContext() { Outside(); return _session.ReadPhysicsQueryContext(); }
}
public sealed partial class IntegratedControllerSession
{
    public EntityPhysicsQueries PhysicsQueries => new(ReadPhysicsQueryContext);
    internal PhysicsQueryContext ReadPhysicsQueryContext() { Outside(); return _session.ReadPhysicsQueryContext(); }
}
public sealed partial class RoutedControllerSession
{
    public EntityPhysicsQueries PhysicsQueries => new(ReadPhysicsQueryContext);
    internal PhysicsQueryContext ReadPhysicsQueryContext() { Outside(); return _inner.ReadPhysicsQueryContext(); }
}
public sealed partial class CoupledControllerSession
{
    public EntityPhysicsQueries PhysicsQueries => new(ReadPhysicsQueryContext);
    internal PhysicsQueryContext ReadPhysicsQueryContext() { Outside(); return _session.ReadPhysicsQueryContext(); }
}
