using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Engine.Gameplay.Scene;

public static class SpawnPhysics
{
    /// <summary>Queue the complete current pending set into the caller's empty structural FIFO. The factory must be pure.</summary>
    public static void QueuePending(MutableRigidSession session, SpawnDirector director, Func<SpawnRequest, MutableRigidBodyCreation> factory)
    {
        ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(director); ArgumentNullException.ThrowIfNull(factory);
        if (session.Tick + 1 != director.Frame.Tick || session.PendingCount != 0) throw new GameException("SPAWN_PHYSICS_BOUNDARY");
        var requests = director.Pending; var ids = session.PhysicsBindings.Select(b => b.ColliderId).ToHashSet(); var entities = session.Entities.Select(e => e.Id).ToHashSet(); var batch = new List<MutableRigidBodyCreation>();
        foreach (var request in requests)
        {
            var creation = factory(request);
            if (creation.Entity is null || creation.Entity.Id != request.Entity || creation.Addition.Body.State.Position != request.Position
                || !ids.Add(creation.Addition.Body.State.Definition.Id) || !entities.Add(creation.Entity.Id)) throw new GameException("SPAWN_PHYSICS_CREATION");
            batch.Add(creation);
        }
        session.QueueCreateBodies(batch);
    }
    /// <summary>Resolve full handles only after a successful physical Step. No partial acknowledgement if any UUID is missing.</summary>
    public static void Acknowledge(MutableRigidSession session, SpawnDirector director)
    {
        ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(director);
        if (session.Tick != director.Frame.Tick) throw new GameException("SPAWN_PHYSICS_BOUNDARY"); var receipts = new List<SpawnReceipt>();
        foreach (var request in director.Pending)
        {
            if (!session.TryGetHandle(request.Entity, out var handle)) throw new GameException("SPAWN_ACK_ENTITY");
            var owner = session.PhysicsQueries.Owner(request.Entity); if (owner.Handle != handle) throw new GameException("SPAWN_ACK_STALE"); receipts.Add(new(request.Ticket, new(request.Entity, handle)));
        }
        director.Acknowledge(receipts, e => e.IsCurrent(session));
    }
    /// <summary>Read-only sphere clearance, including requests reserved earlier in this batch. Radius lookup is pure and uses each archetype's clearance.</summary>
    public static bool IsSphereFree(EntityPhysicsQueries queries, SpawnPlacementProbe probe, Fix64 radius, Func<SpawnRequest, Fix64> reservedRadius, RigidQueryFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(queries); ArgumentNullException.ThrowIfNull(probe); ArgumentNullException.ThrowIfNull(reservedRadius); Radius(radius);
        if (queries.CheckOverlap(RigidQueryShape.Sphere(probe.Candidate.Position, radius), new(filter ?? RigidQueryFilter.Solid()))) return false;
        foreach (var r in probe.Reserved)
        {
            var other = reservedRadius(r); Radius(other); var d = r.Position - probe.Candidate.Position; long sum = radius.Raw + other.Raw;
            if ((Int128)d.XRaw*d.XRaw + (Int128)d.YRaw*d.YRaw + (Int128)d.ZRaw*d.ZRaw <= (Int128)sum*sum) return false;
        }
        return true;
    }
    private static void Radius(Fix64 value) { if (value.Raw < Fix64.Scale/8 || value.Raw > 4*Fix64.Scale) throw new GameException("SPAWN_CLEARANCE_RADIUS"); }
}
