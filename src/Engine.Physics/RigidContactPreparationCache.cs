namespace Engine.Physics;

/// <summary>Derived counters excluded from snapshots; a new or loaded world counts its own preparations.</summary>
public readonly record struct ContactPreparationStatistics(long Requests, long Reuses, long Builds);

public sealed partial class RigidDynamicsWorld
{
    // One fully owned entry, bounded by the world's body/contact limits. No authority is cached.
    private ContactBody[]? _preparedContactBodies;
    private RigidContact[]? _preparedContacts;
    // A successful geometry entry has its own identity even when the contact
    // result is Array.Empty and is therefore shared by unrelated preparations.
    private object? _preparedContactGeometryToken;
    private long _contactPreparationRequests, _contactPreparationReuses, _contactPreparationBuilds;
    public ContactPreparationStatistics ContactPreparationStatistics
        => new(_contactPreparationRequests, _contactPreparationReuses, _contactPreparationBuilds);

    private RigidContact[] ContactsFor(ContactBody[] bodies)
    {
        IncrementPreparationCounter(ref _contactPreparationRequests);
        // Mesh exit eligibility depends on transient CCD closure/rates. Keep its complete path.
        if (_meshes.Length == 0 && SamePreparedBodies(bodies))
        {
            IncrementPreparationCounter(ref _contactPreparationReuses);
            return _preparedContacts!;
        }
        if (_meshes.Length == 0 && SamePreparedPoses(bodies))
        {
            // Accepted topology and every geometry input are identical to the
            // previous complete success. Only v/L may differ. Replay the first
            // complete current-state validation in the original Body order;
            // later repeated checks see these same immutable numeric values.
            // Keep Canonicalize before Validate, as in accepted construction.
            foreach (var current in bodies)
            {
                var canonical = current with { State = current.State with {
                    Orientation = current.State.Orientation.Canonicalize() } };
                RigidContactSolver.Validate(canonical);
            }
            // A failed candidate never becomes a full-state validation receipt.
            RememberPreparedBodies(bodies);
            IncrementPreparationCounter(ref _contactPreparationReuses);
            return _preparedContacts!;
        }
        IncrementPreparationCounter(ref _contactPreparationBuilds);
        var contacts = ComputeContactsFor(bodies);
        if (_meshes.Length == 0)
        {
            var geometryToken = CanPrepareActivityGraph(bodies.Length) ? new object() : null;
            RememberPreparedBodies(bodies);
            _preparedContacts = contacts;
            _preparedContactGeometryToken = geometryToken;
        }
        return contacts;
    }

    private void RememberPreparedBodies(ContactBody[] bodies)
    {
        // This array is a private receipt, never a returned contact/public Body
        // array. Replace its values only after the complete current query succeeds.
        if (_preparedContactBodies is null || _preparedContactBodies.Length != bodies.Length)
            _preparedContactBodies = new ContactBody[bodies.Length];
        Array.Copy(bodies, _preparedContactBodies, bodies.Length);
    }

    private bool SamePreparedBodies(ContactBody[] bodies)
    {
        if (_preparedContactBodies is not { } previous || _preparedContacts is null || previous.Length != bodies.Length)
            return false;
        for (int i = 0; i < bodies.Length; i++)
        {
            var a = bodies[i]; var b = previous[i];
            // Compare every raw field that normal validation sees, including candidate-only rates.
            // Geometry is immutable and privately owned; reference equality permits only stricter misses.
            if (a.State != b.State || a.IsStatic != b.IsStatic || !ReferenceEquals(a.Geometry, b.Geometry)
                || a.IsKinematic != b.IsKinematic || a.KinematicYawRateRaw != b.KinematicYawRateRaw
                || a.KinematicAngularVelocity != b.KinematicAngularVelocity || a.CoupledControllerContext != b.CoupledControllerContext)
                return false;
        }
        return true;
    }

    private bool SamePreparedPoses(ContactBody[] bodies)
    {
        if (_preparedContactBodies is not { } previous || _preparedContacts is null || previous.Length != bodies.Length
            || bodies.Length > BodyCapacity || _planes.Length > RigidContactWorld.MaximumPlanes || _indices.Count != bodies.Length)
            return false;
        uint previousId = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            var a = bodies[i]; var b = previous[i]; uint id = a.State.Definition.Id;
            // Reordered/subset input must retain accepted construction's fallback
            // and its validation order. All owner exclusions/planes are immutable.
            if (id <= previousId || !_indices.TryGetValue(id, out int index) || index != i
                || a.State.Definition != b.State.Definition || a.State.Position != b.State.Position
                || a.State.Orientation != b.State.Orientation || a.IsStatic != b.IsStatic
                || !ReferenceEquals(a.Geometry, b.Geometry) || a.IsKinematic != b.IsKinematic
                || a.KinematicYawRateRaw != b.KinematicYawRateRaw
                || a.KinematicAngularVelocity != b.KinematicAngularVelocity || a.CoupledControllerContext != b.CoupledControllerContext)
                return false;
            previousId = id;
        }
        return true;
    }

    private static void IncrementPreparationCounter(ref long value)
    {
        if (value != long.MaxValue) value++;
    }
}
