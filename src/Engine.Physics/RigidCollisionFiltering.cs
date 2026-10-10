namespace Engine.Physics;

public readonly record struct ColliderCollisionFilter(uint Id, uint Layer, uint Mask, bool IsTrigger = false);
public readonly record struct DisabledCollisionPair(uint ColliderA, uint ColliderB);
public readonly record struct RigidQueryFilter(uint Layer, uint Mask, uint SourceId = 0, bool IncludeTriggers = true)
{
    /// <summary>Exclude triggers; the default Layer1/Maskall behavior otherwise matches v7.</summary>
    public static RigidQueryFilter Solid(uint layer = 1, uint mask = uint.MaxValue) => Create(layer, mask, 0, false);
    public static RigidQueryFilter IncludingTriggers(uint layer = 1, uint mask = uint.MaxValue) => Create(layer, mask, 0, true);
    /// <summary>Exclude this existing collider ID and its disabled pairs; triggers are excluded by default. The World checks source identity on every query.</summary>
    public static RigidQueryFilter Excluding(uint sourceId, uint layer = 1, uint mask = uint.MaxValue, bool includeTriggers = false)
    {
        if (sourceId == 0) throw new RigidBodyException("QUERY_FILTER_SOURCE");
        return Create(layer, mask, sourceId, includeTriggers);
    }
    private static RigidQueryFilter Create(uint layer, uint mask, uint sourceId, bool includeTriggers)
    {
        if (layer == 0 || (layer & (layer - 1)) != 0) throw new RigidBodyException("QUERY_FILTER_LAYER");
        return new(layer, mask, sourceId, includeTriggers);
    }
}
public enum TriggerEventKind : uint { Enter = 1, Stay = 2, Exit = 3 }
public readonly record struct TriggerPair(uint ColliderA, uint ColliderB);
public readonly record struct TriggerEvent(long Tick, TriggerPair Pair, TriggerEventKind Kind);

/// <summary>Immutable sparse metadata. Unspecified colliders use layer 1, mask all, solid.</summary>
public sealed class RigidCollisionConfiguration
{
    public const int MaximumColliders = 96, MaximumPairs = 4560;
    public RigidWorldScaleProfile? ScaleProfile { get; }
    public int ColliderCapacity => RigidDynamicsWorld.ScaleBodyCapacity(ScaleProfile) + 32;
    public int PairCapacity => RigidDynamicsWorld.GetScaleLimits(ScaleProfile).DisabledPairs;
    private readonly ColliderCollisionFilter[] _filters;
    private readonly DisabledCollisionPair[] _disabled;
    private readonly Dictionary<uint, ColliderCollisionFilter> _metadata;
    public ColliderCollisionFilter[] Filters => (ColliderCollisionFilter[])_filters.Clone();
    public DisabledCollisionPair[] DisabledPairs => (DisabledCollisionPair[])_disabled.Clone();
    public RigidCollisionConfiguration(IEnumerable<ColliderCollisionFilter>? filters = null, IEnumerable<DisabledCollisionPair>? disabledPairs = null, RigidWorldScaleProfile? scaleProfile = null)
    {
        ScaleProfile = scaleProfile;
        _ = RigidDynamicsWorld.ScaleBodyCapacity(scaleProfile);
        _filters = (filters ?? []).Take(ColliderCapacity + 1).OrderBy(f => f.Id).ToArray();
        _disabled = (disabledPairs ?? []).Take(PairCapacity + 1)
            .Select(p => new DisabledCollisionPair(Math.Min(p.ColliderA, p.ColliderB), Math.Max(p.ColliderA, p.ColliderB)))
            .OrderBy(p => p.ColliderA).ThenBy(p => p.ColliderB).ToArray();
        if (_filters.Length > ColliderCapacity || _disabled.Length > PairCapacity) throw new RigidBodyException("FILTER_COUNT");
        uint previous = 0;
        foreach (var f in _filters)
        {
            if (f.Id <= previous || f.Layer == 0 || (f.Layer & (f.Layer - 1)) != 0) throw new RigidBodyException("FILTER_METADATA");
            previous = f.Id;
        }
        DisabledCollisionPair? prior = null;
        foreach (var p in _disabled)
        {
            if (p.ColliderA == 0 || p.ColliderA == p.ColliderB || p == prior) throw new RigidBodyException("FILTER_PAIR");
            prior = p;
        }
        _metadata = _filters.ToDictionary(filter => filter.Id);
    }
    internal ColliderCollisionFilter For(uint id) => _metadata.TryGetValue(id, out var found) ? found : new(id, 1, uint.MaxValue);
    internal bool Disabled(uint a, uint b) => Array.BinarySearch(_disabled, new DisabledCollisionPair(Math.Min(a,b),Math.Max(a,b)), PairComparer.Instance) >= 0;
    internal bool Same(RigidCollisionConfiguration other) => ScaleProfile == other.ScaleProfile && _filters.SequenceEqual(other._filters) && _disabled.SequenceEqual(other._disabled);
    private sealed class PairComparer : IComparer<DisabledCollisionPair>
    {
        internal static readonly PairComparer Instance = new();
        public int Compare(DisabledCollisionPair x, DisabledCollisionPair y) => x.ColliderA != y.ColliderA ? x.ColliderA.CompareTo(y.ColliderA) : x.ColliderB.CompareTo(y.ColliderB);
    }
}

public sealed partial class RigidDynamicsWorld
{
    public const string CollisionContractId = "physics-layer1bit-mask32-disabled4560-trigger-tickend-pairs-enterstayexit-atomic-fullsave-v7";
    private readonly RigidCollisionConfiguration? _collision;
    private readonly HashSet<(uint,uint)> _physicalExcluded;
    private TriggerPair[] _triggerPairs = [];
    public RigidCollisionConfiguration? CollisionConfiguration => _collision;
    public TriggerPair[] TriggerPairs => (TriggerPair[])_triggerPairs.Clone();
    private bool KnownCollider(uint id)
    {
        if (_indices.ContainsKey(id)) return true;
        foreach (var plane in _planes) if (plane.Id == id) return true;
        foreach (var mesh in _meshes) if (mesh.Id == id) return true;
        return false;
    }
    private ColliderCollisionFilter Metadata(uint id) => _collision?.For(id) ?? new(id,1,uint.MaxValue);
    private bool FilterPair(uint a, uint b)
    {
        var x = Metadata(a); var y = Metadata(b);
        return (x.Layer & y.Mask) != 0 && (y.Layer & x.Mask) != 0 && _collision?.Disabled(a,b) != true;
    }
    private bool PhysicalPairAllowed(uint a, uint b)
    {
        if (_physicalExcluded.Contains((Math.Min(a,b),Math.Max(a,b)))) return false;
        if (_collision is null) return true;
        var x = Metadata(a); var y = Metadata(b);
        return !x.IsTrigger && !y.IsTrigger && (x.Layer & y.Mask) != 0 && (y.Layer & x.Mask) != 0;
    }
    private HashSet<(uint,uint)> BuildPhysicalExclusions()
    {
        if (_collision is null) return _connected;
        var excluded = new HashSet<(uint,uint)>(_connected);
        foreach (var f in _collision.Filters) if (!KnownCollider(f.Id)) throw new RigidBodyException("FILTER_UNKNOWN_ID");
        foreach (var p in _collision.DisabledPairs) if (!KnownCollider(p.ColliderA) || !KnownCollider(p.ColliderB)) throw new RigidBodyException("FILTER_UNKNOWN_ID");
        // Mask/trigger eligibility is tested only at nearby candidates. The
        // explicit disabled and connected sets stay sparse at large capacities.
        foreach (var p in _collision.DisabledPairs) excluded.Add((p.ColliderA,p.ColliderB));
        return excluded;
    }
    internal void ValidateQueryFilter(RigidQueryFilter? filter)
    {
        if (filter is not { } f) return;
        if (f.Layer == 0 || (f.Layer & (f.Layer - 1)) != 0) throw new RigidBodyException("QUERY_FILTER_LAYER");
        if (f.SourceId != 0 && !KnownCollider(f.SourceId)) throw new RigidBodyException("QUERY_FILTER_SOURCE");
    }
    internal bool QueryAllows(uint targetId, RigidQueryFilter? filter)
    {
        var f = filter ?? new RigidQueryFilter(1,uint.MaxValue);
        var target = Metadata(targetId);
        return targetId != f.SourceId && (f.IncludeTriggers || !target.IsTrigger) &&
            (f.Layer & target.Mask) != 0 && (target.Layer & f.Mask) != 0 &&
            (f.SourceId == 0 || _collision?.Disabled(f.SourceId,targetId) != true);
    }
    private TriggerPair[] FindTriggerPairs(ContactBody[] bodies)
    {
        if (_collision is null || !_collision.Filters.Any(f => f.IsTrigger)) return [];
        var pairs = new List<TriggerPair>();
        bool Eligible(uint a,uint b) => (Metadata(a).IsTrigger || Metadata(b).IsTrigger) && FilterPair(a,b);
        void Add(uint a,uint b)
        {
            if (LargeScaleProfileEnabled && pairs.Count >= TriggerCapacity) throw new RigidBodyException("WORLD_SCALE_TRIGGER_COUNT");
            pairs.Add(new(Math.Min(a,b),Math.Max(a,b)));
        }
        _queryBodyIndex.Sync(bodies);
        foreach (var pair in _queryBodyIndex.PairsBounded(Eligible, includeStaticPairs: true,
            capacity: LargeScaleProfileEnabled ? CandidateCapacity : int.MaxValue))
        {
            var a = bodies[_indices[pair.BodyA]]; var b = bodies[_indices[pair.BodyB]];
            if (QueryOverlaps(a,b)) Add(pair.BodyA,pair.BodyB);
        }
        for (int i=0;i<bodies.Length;i++)
        {
            var a = bodies[i]; uint id = a.State.Definition.Id;
            foreach (var p in _planes) if (Eligible(id,p.Id) && QueryOverlaps(a,p)) Add(id,p.Id);
            foreach (var m in _meshes) if (Eligible(id,m.Id) && QueryOverlaps(a,m)) Add(id,m.Id);
        }
        if (ScaleProfileEnabled && pairs.Count > CollisionPairCapacity) throw new RigidBodyException("WORLD_SCALE_TRIGGER_COUNT");
        return pairs.OrderBy(p => p.ColliderA).ThenBy(p => p.ColliderB).ToArray();
    }
    private TriggerEvent[] TriggerChanges(TriggerPair[] current)
    {
        var prior = _triggerPairs.ToHashSet(); var now = current.ToHashSet();
        return current.Select(p => new TriggerEvent(checked(Tick+1),p,prior.Contains(p)?TriggerEventKind.Stay:TriggerEventKind.Enter))
            .Concat(_triggerPairs.Where(p => !now.Contains(p)).Select(p => new TriggerEvent(checked(Tick+1),p,TriggerEventKind.Exit)))
            .OrderBy(e => e.Pair.ColliderA).ThenBy(e => e.Pair.ColliderB).ThenBy(e => e.Kind).ToArray();
    }
}
