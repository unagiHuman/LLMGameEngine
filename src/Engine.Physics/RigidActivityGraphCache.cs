namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Coordinator-only derived preparation. A Fork or decoded world starts
    // without it; no accepted authority or mutable graph array is shared.
    private ActivityGraphCache? _activityGraphCache;
    private long _activityGraphBuildCount, _activityGraphReuseCount;

    private bool CanPrepareActivityGraph(int bodyCount)
        => LargeScaleProfileEnabled && !RigidSolverPreparationPolicy.Legacy
            && _meshes.Length == 0 && bodyCount == _indices.Count;

    private bool SameActivityGraphOwner(ActivityGraphCache entry, int bodyCount)
        => CanPrepareActivityGraph(bodyCount) && entry.BodyCount == bodyCount
            && ReferenceEquals(entry.Indices, _indices)
            && _joints.AsSpan().SequenceEqual(entry.Joints);

    private bool IsPreparedActivityGeometry(ContactBody[] bodies, RigidContact[] contacts,
        bool suppliedContacts)
        => _preparedContactGeometryToken is not null && ReferenceEquals(contacts, _preparedContacts)
            // A caller may supply contacts obtained before it changes bodies.
            // Geometry identity alone does not certify that later input.
            && (!suppliedContacts || SamePreparedPoses(bodies));

    private bool TryReuseActivityGraph(ContactBody[] bodies, RigidContact[] contacts,
        bool suppliedContacts, out uint[][] graph)
    {
        if (_activityGraphCache is { } entry && SameActivityGraphOwner(entry, bodies.Length)
            && IsPreparedActivityGeometry(bodies, contacts, suppliedContacts)
            && (ReferenceEquals(entry.GeometryToken, _preparedContactGeometryToken)
                    && ReferenceEquals(entry.Contacts, contacts)
                || SameActivityGraphTopology(entry, bodies, contacts)))
        {
            // Pose changes may produce the exact same connectivity. Only the
            // successful geometry identity/contact witness is replaced; the
            // graph and its independent topology/Joint witnesses stay frozen.
            entry.RebindGeometry(_preparedContactGeometryToken!, contacts);
            IncrementPreparationCounter(ref _activityGraphReuseCount);
            graph = entry.Graph;
            return true;
        }
        graph = null!;
        return false;
    }

    private static bool SameActivityGraphTopology(ActivityGraphCache entry,
        ContactBody[] bodies, RigidContact[] contacts)
    {
        if (entry.BodyTopology.Length != bodies.Length || entry.Contacts.Length != contacts.Length) return false;
        for (int i = 0; i < bodies.Length; i++)
            if (entry.BodyTopology[i].Id != bodies[i].State.Definition.Id
                || entry.BodyTopology[i].IsStatic != bodies[i].IsStatic) return false;
        // Union/find consumes these two IDs in this exact order. Contact
        // points, normals and penetration remain current in all other callers.
        for (int i = 0; i < contacts.Length; i++)
            if (entry.Contacts[i].BodyA != contacts[i].BodyA
                || entry.Contacts[i].BodyB != contacts[i].BodyB) return false;
        return true;
    }

    private void RememberActivityGraph(ContactBody[] bodies, RigidContact[] contacts,
        bool suppliedContacts, uint[][] graph)
    {
        if (!CanPrepareActivityGraph(bodies.Length)
            || !IsPreparedActivityGeometry(bodies, contacts, suppliedContacts)) return;
        // All union/find, deterministic sorting and allocations have completed.
        // A failed contact or graph build leaves the last completed entry alone.
        var topology = new ActivityBodyTopology[bodies.Length];
        for (int i = 0; i < bodies.Length; i++)
            topology[i] = new(bodies[i].State.Definition.Id, bodies[i].IsStatic);
        var entry = new ActivityGraphCache(_indices, bodies.Length, _preparedContactGeometryToken!,
            contacts, topology, (JointDefinition[])_joints.Clone(), graph);
        _activityGraphCache = entry;
        IncrementPreparationCounter(ref _activityGraphBuildCount);
    }

    private readonly record struct ActivityBodyTopology(uint Id, bool IsStatic);

    private sealed class ActivityGraphCache(Dictionary<uint, int> indices, int bodyCount,
        object geometryToken, RigidContact[] contacts, ActivityBodyTopology[] bodyTopology,
        JointDefinition[] joints, uint[][] graph)
    {
        internal readonly Dictionary<uint, int> Indices = indices;
        internal readonly int BodyCount = bodyCount;
        internal readonly ActivityBodyTopology[] BodyTopology = bodyTopology;
        internal readonly JointDefinition[] Joints = joints;
        internal readonly uint[][] Graph = graph;
        internal object GeometryToken { get; private set; } = geometryToken;
        internal RigidContact[] Contacts { get; private set; } = contacts;

        internal void RebindGeometry(object token, RigidContact[] preparedContacts)
        { GeometryToken = token; Contacts = preparedContacts; }
    }
}
