namespace Engine.Physics;

/// <summary>Derived counters excluded from snapshots; a new or loaded world counts its own preparations.</summary>
public readonly record struct ContactPreparationStatistics(long Requests, long Reuses, long Builds);

public sealed partial class RigidDynamicsWorld
{
    // One fully owned entry, bounded by the world's body/contact limits. No authority is cached.
    private ContactBody[]? _preparedContactBodies;
    private RigidContact[]? _preparedContacts;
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
        IncrementPreparationCounter(ref _contactPreparationBuilds);
        var contacts = ComputeContactsFor(bodies);
        if (_meshes.Length == 0)
        {
            _preparedContactBodies = (ContactBody[])bodies.Clone();
            _preparedContacts = contacts;
        }
        return contacts;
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

    private static void IncrementPreparationCounter(ref long value)
    {
        if (value != long.MaxValue) value++;
    }
}
