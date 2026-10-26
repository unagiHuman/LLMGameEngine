namespace Engine.Physics;

// Exact private input/output capacity for one velocity island. The coordinator
// refills every element from this phase's candidate and warm impulses before
// scheduling. Body references are cleared only after every worker has drained.
internal sealed class RigidVelocityIslandArrays(int bodies, int contacts, int joints)
{
    internal readonly ContactBody[] Bodies = new ContactBody[bodies];
    internal readonly int[] WorldIndices = new int[bodies];
    internal readonly RigidContact[] Contacts = new RigidContact[contacts];
    internal readonly long[] Target = new long[contacts];
    internal readonly JointState[] States = new JointState[joints];
    internal readonly long[] Normal = new long[contacts];
    internal readonly PhysicsVector3[] Tangent = new PhysicsVector3[contacts];
    internal void ClearBodyReferences() => Array.Clear(Bodies);
}

// One private Step/island owner; neither the pool nor any phase value reaches
// World, Fork, Load or saved authority. Excess dimensions remain local arrays.
internal sealed class RigidVelocityIslandArrayPool
{
    private readonly Dictionary<(int Bodies, int Contacts, int Joints), RigidVelocityIslandArrays> _arrays = [];
    internal RigidVelocityIslandArrays Get(int bodies, int contacts, int joints)
    {
        var dimensions = (bodies, contacts, joints);
        if (_arrays.TryGetValue(dimensions, out var arrays)) return arrays;
        arrays = new(bodies, contacts, joints);
        if (_arrays.Count < 16) _arrays.Add(dimensions, arrays);
        return arrays;
    }
}
