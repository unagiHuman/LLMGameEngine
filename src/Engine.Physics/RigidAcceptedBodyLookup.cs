namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // The numerical candidate is detached before any write. Capturing these
    // accepted references therefore gives the Session a stable read-only view,
    // without cloning every large Body value or building a second value map.
    internal AcceptedBodyLookup BodiesAcceptedForOwner() => new(_bodies, _indices);

    internal sealed class AcceptedBodyLookup(ContactBody[] bodies, Dictionary<uint, int> indices)
    {
        internal int Count => bodies.Length;
        internal IEnumerable<uint> Keys => indices.Keys;
        internal bool ContainsKey(uint id) => indices.ContainsKey(id);
        internal bool TryGetValue(uint id, out ContactBody body)
        {
            if (indices.TryGetValue(id, out int index)) { body = bodies[index]; return true; }
            body = default; return false;
        }
    }
}
