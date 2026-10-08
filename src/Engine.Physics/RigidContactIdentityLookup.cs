namespace Engine.Physics;

// One phase-local identity index. Each chain retains every duplicate and the
// original array order; dictionary enumeration never determines solver order.
internal sealed class RigidContactIdentityLookup
{
    private readonly record struct Key(uint BodyA, uint BodyB, uint ChildA, uint ChildB, ulong FeatureId);
    private readonly record struct Chain(int First, int Count);
    private readonly Dictionary<Key, Chain> _chains;
    private readonly int[] _next;

    private RigidContactIdentityLookup(int count)
    {
        _chains = new(count);
        _next = new int[count];
    }
    internal RigidContactIdentityLookup(PersistentContact[] contacts) : this(contacts.Length)
    {
        for (int i = contacts.Length - 1; i >= 0; i--) Add(Of(contacts[i]), i);
    }
    internal RigidContactIdentityLookup(RigidContact[] contacts) : this(contacts.Length)
    {
        for (int i = contacts.Length - 1; i >= 0; i--) Add(Of(contacts[i]), i);
    }
    private static Key Of(PersistentContact p) => new(p.BodyA, p.BodyB, p.ChildA, p.ChildB, p.FeatureId);
    private static Key Of(RigidContact c) => new(c.BodyA, c.BodyB, c.ChildA, c.ChildB, c.FeatureId);
    private void Add(Key key, int index)
    {
        bool found = _chains.TryGetValue(key, out var prior);
        _next[index] = found ? prior.First : -1;
        _chains[key] = new(index, found ? prior.Count + 1 : 1);
    }
    internal int First(RigidContact contact) => _chains.TryGetValue(Of(contact), out var chain) ? chain.First : -1;
    internal int Next(int index) => _next[index];
    internal (int Count, int First) Matching(PersistentContact contact)
        => _chains.TryGetValue(Of(contact), out var chain) ? (chain.Count, chain.First) : (0, -1);
}
