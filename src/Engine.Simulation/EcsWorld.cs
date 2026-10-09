using Engine.Contracts;

namespace Engine.Simulation;

/// <summary>Bounded schema-driven sparse sets, with full allocator, FIFO commands and integer RNG.</summary>
public sealed partial class EcsWorld
{
    public const string ContractId = "ecs-schema16-field16-entity256-fifo-minfree-lcg64-hi32-fullsave-v1";
    public const int MaximumEntities = 256, MaximumSchemas = 16, MaximumFields = 16;
    public const int MaximumSystems = 16, MaximumPendingCommands = 1024, MaximumStringLength = 256;
    public const int MaximumComponentBytes = 8192, MaximumSnapshotBytes = 4 * 1024 * 1024;
    private readonly EcsComponentSchema[] _schemas;
    private readonly EcsSystemDefinition[] _systems;
    private readonly Dictionary<ComponentId, EcsComponentSchema> _schemaMap;
    private readonly byte[] _registryBytes, _fingerprint;
    private Storage _state;
    private bool _executing;
    public long Tick { get { Outside(); return _state.Tick; } }
    public int Count { get { Outside(); return _state.Identities.Count; } }
    public int PendingCount { get { Outside(); return _state.Pending.Count; } }
    public ulong Seed { get { Outside(); return _state.Seed; } }
    public ulong RngState { get { Outside(); return _state.RngState; } }
    public ulong RngCursor { get { Outside(); return _state.RngCursor; } }
    public string RegistryFingerprint => Convert.ToHexStringLower(_fingerprint);
    public EcsComponentSchema[] Schemas => (EcsComponentSchema[])_schemas.Clone();
    public EcsSystemDefinition[] Systems => (EcsSystemDefinition[])_systems.Clone();
    public EcsCommand[] PendingCommands { get { Outside(); return _state.Pending.ToArray(); } }
    public EcsEntityState[] Entities { get { Outside(); return CaptureEntities(_state); } }

    public EcsWorld(IEnumerable<EcsComponentSchema> schemas, IEnumerable<EcsSystemDefinition>? systems = null, ulong seed = 1,
        EcsScaleProfile? scaleProfile = null)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        _scaleLimits = GetScaleLimits(scaleProfile); _scaleProfile = scaleProfile;
        _schemas = schemas.Take(MaximumSchemas + 1).OrderBy(s => s?.Id).ToArray()!;
        _systems = (systems ?? []).Take(MaximumSystems + 1).ToArray();
        if (_schemas.Length is < 1 or > MaximumSchemas || _schemas.Any(s => s is null)
            || _schemas.Select(s => s.Id).Distinct().Count() != _schemas.Length) throw new EcsException("ECS_SCHEMA_COUNT");
        if (_schemas.SelectMany(s => s.Fields).Select(f => f.Id).Distinct().Count() != _schemas.Sum(s => s.Fields.Length)) throw new EcsException("ECS_FIELD_ID_DUPLICATE");
        _schemaMap = _schemas.ToDictionary(s => s.Id);
        if (_systems.Length > MaximumSystems || _systems.Any(s => s is null)
            || _systems.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count() != _systems.Length) throw new EcsException("ECS_SYSTEM_COUNT");
        foreach (var system in _systems) foreach (var id in system.Reads.Concat(system.Writes)) Schema(id);
        _state = new Storage(seed);
        _registryBytes = SerializeRegistry(_schemas, _systems);
        _fingerprint = System.Security.Cryptography.SHA256.HashData(_registryBytes);
        _scaleFingerprint = scaleProfile is { } profile ? ComputeScaleFingerprint(profile, _scaleLimits, _fingerprint) : null;
    }
    public bool TryGetHandle(EntityId id, out EcsEntityHandle handle)
    {
        Outside();
        if (_state.ById.TryGetValue(id, out int index)) { handle = new(index, _state.Generations[index]); return true; }
        handle = default; return false;
    }
    public EcsEntityState Get(EcsEntityHandle handle) { Outside(); ValidateHandle(_state, handle); return CaptureEntity(_state, handle.Index); }
    public EcsEntityState Get(EntityId id) { Outside(); return Get(Handle(_state, id)); }
    public EcsComponent GetComponent(EntityId id, ComponentId componentId) { Outside(); return GetComponent(_state, Handle(_state, id).Index, componentId); }
    public bool HasComponent(EntityId id, ComponentId componentId)
    { Outside(); Schema(componentId); int index = Handle(_state, id).Index; return _state.Components.TryGetValue(componentId, out var set) && set.ContainsKey(index); }
    public EcsEntityState[] Query(params ComponentId[] componentIds)
    { Outside(); ArgumentNullException.ThrowIfNull(componentIds); ValidateQuery(componentIds); return QueryIds(_state, componentIds).Select(id => CaptureEntity(_state, _state.ById[id])).ToArray(); }

    public EcsEntityHandle Create(EcsEntityDefinition entity)
    {
        Outside(); ArgumentNullException.ThrowIfNull(entity); var candidate = _state.Copy(); var handle = Create(candidate, entity);
        Publish(candidate); return handle;
    }
    public void Destroy(EcsEntityHandle handle) { Outside(); var candidate = _state.Copy(); Destroy(candidate, handle); Publish(candidate); }
    public void Add(EcsEntityHandle handle, EcsComponent component) { Outside(); var candidate = _state.Copy(); Change(candidate, handle, component, EcsCommandKind.Add); Publish(candidate); }
    public void Set(EcsEntityHandle handle, EcsComponent component) { Outside(); var candidate = _state.Copy(); Change(candidate, handle, component, EcsCommandKind.Set); Publish(candidate); }
    public void Remove(EcsEntityHandle handle, ComponentId componentId) { Outside(); var candidate = _state.Copy(); Remove(candidate, handle, componentId); Publish(candidate); }
    public void QueueCreate(EcsEntityDefinition entity) => Queue(new(EcsCommandKind.Create, Entity: entity));
    public void QueueDestroy(EcsEntityHandle handle) => Queue(new(EcsCommandKind.Destroy, handle));
    public void QueueAdd(EcsEntityHandle handle, EcsComponent component) => Queue(new(EcsCommandKind.Add, handle, Component: component));
    public void QueueSet(EcsEntityHandle handle, EcsComponent component) => Queue(new(EcsCommandKind.Set, handle, Component: component));
    public void QueueRemove(EcsEntityHandle handle, ComponentId componentId) => Queue(new(EcsCommandKind.Remove, handle, ComponentId: componentId));
    public void ClearPending() { Outside(); var candidate = _state.Copy(); candidate.Pending.Clear(); Publish(candidate); }
    private void Queue(EcsCommand command)
    {
        Outside(); var candidate = _state.Copy(); ValidateCommandSyntax(command);
        if (command.Kind != EcsCommandKind.Create) ValidateHandle(candidate, command.Handle);
        Enqueue(candidate, command); Publish(candidate);
    }
    public uint NextRandomUInt32()
    { Outside(); var candidate = _state.Copy(); uint result = Random(candidate); Publish(candidate); return result; }

    /// <summary>Declared systems execute in constructor order; structural commands then flush FIFO.</summary>
    public EcsStepResult Step(IEnumerable<EcsSystemInvocation>? invocations = null)
    {
        Outside(); _executing = true;
        try { return StepGuarded(invocations, ownsCandidate: false); }
        finally { _executing = false; }
    }
    private EcsStepResult StepGuarded(IEnumerable<EcsSystemInvocation>? invocations, bool ownsCandidate)
        => StepGuarded(invocations, ownsCandidate, candidate => new EcsStepResult(candidate.Tick, CaptureEntities(candidate)));
    private TResult StepGuarded<TResult>(IEnumerable<EcsSystemInvocation>? invocations, bool ownsCandidate,
        Func<Storage, TResult> captureResult)
    {
        // Enumeration happens under the reentrancy guard, before the candidate runs.
        var calls = (invocations ?? []).Take(MaximumSystems + 1).ToArray();
        if (calls.Length != _systems.Length || calls.Any(c => c is null || c.Execute is null)
            || calls.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != calls.Length) throw new EcsException("ECS_SYSTEM_INVOCATIONS");
        var byName = calls.ToDictionary(c => c.Name, StringComparer.Ordinal);
        var candidate = ownsCandidate ? _state : _state.Copy();
        if (candidate.Tick == long.MaxValue) throw new EcsException("ECS_TICK");
        foreach (var system in _systems)
        {
            if (!byName.TryGetValue(system.Name, out var call)) throw new EcsException("ECS_SYSTEM_INVOCATIONS");
            var context = new EcsSystemContext(this, candidate, system);
            try { call.Execute(context); } finally { context.Close(); }
        }
        // Copy the list so no structural callback or iterator can change the flush order.
        foreach (var command in candidate.Pending.ToArray()) Apply(candidate, command);
        candidate.Pending.Clear(); candidate.Tick++;
        ValidateStorage(candidate); int snapshotLength = ValidateSnapshotSize(candidate);
        var result = captureResult(candidate);
        AcceptStorage(candidate, snapshotLength); return result;
    }
    private void Publish(Storage candidate) { ValidateStorage(candidate); int snapshotLength = ValidateSnapshotSize(candidate); AcceptStorage(candidate, snapshotLength); }
    private void Outside() { if (_executing) throw new EcsException("ECS_REENTRANT_MUTATION"); }
    private EcsComponentSchema Schema(ComponentId id) => _schemaMap.TryGetValue(id, out var schema) ? schema : throw new EcsException("ECS_COMPONENT_UNKNOWN");
    private void ValidateComponent(EcsComponent component)
    {
        ArgumentNullException.ThrowIfNull(component); var fields = Schema(component.ComponentId).FieldSpan; var values = component.FieldSpan;
        if (fields.Length != values.Length) throw new EcsException("ECS_COMPONENT_FIELDS");
        for (int i = 0; i < fields.Length; i++)
        { if (fields[i].Id != values[i].FieldId) throw new EcsException("ECS_COMPONENT_FIELDS"); EcsValidation.Value(fields[i], values[i].Value); }
        if (EncodedComponentSize(component) > MaximumComponentBytes) throw new EcsException("ECS_COMPONENT_SIZE");
    }
    private void ValidateDefinition(EcsEntityDefinition entity)
    { ArgumentNullException.ThrowIfNull(entity); foreach (var component in entity.ComponentSpan) ValidateComponent(component); }
    private EcsEntityHandle Create(Storage storage, EcsEntityDefinition entity)
    {
        ValidateDefinition(entity);
        if (storage.ById.ContainsKey(entity.Id)) throw new EcsException("ECS_ENTITY_DUPLICATE");
        if (storage.Identities.Count >= EntityCapacity) throw new EcsException("ECS_ENTITY_COUNT");
        int index;
        storage.OwnAllocator();
        if (storage.Free.Count != 0) { index = storage.Free.Min; storage.Free.Remove(index); }
        else { index = storage.Generations.Count; storage.Generations.Add(1); }
        storage.Identities.Add(index, new(entity.Id, entity.Name)); storage.ById.Add(entity.Id, index);
        foreach (var component in entity.ComponentSpan) SetValue(storage, index, component);
        return new(index, storage.Generations[index]);
    }
    private static void Destroy(Storage storage, EcsEntityHandle handle)
    {
        ValidateHandle(storage, handle);
        if (storage.Generations[handle.Index] == uint.MaxValue) throw new EcsException("ECS_GENERATION_OVERFLOW");
        storage.OwnAllocator();
        storage.ById.Remove(storage.Identities[handle.Index].Id); storage.Identities.Remove(handle.Index);
        foreach (var set in storage.Components.Values) set.Remove(handle.Index);
        storage.Generations[handle.Index]++; storage.Free.Add(handle.Index);
    }
    private void Change(Storage storage, EcsEntityHandle handle, EcsComponent component, EcsCommandKind kind)
    {
        ValidateHandle(storage, handle); ValidateComponent(component);
        bool present = storage.Components.TryGetValue(component.ComponentId, out var set) && set.ContainsKey(handle.Index);
        if (kind == EcsCommandKind.Add && present || kind == EcsCommandKind.Set && !present) throw new EcsException("ECS_COMPONENT_PRESENCE");
        if (present && set!.Matches(handle.Index, component)) return;
        SetValue(storage, handle.Index, component);
    }
    private void Remove(Storage storage, EcsEntityHandle handle, ComponentId componentId)
    {
        ValidateHandle(storage, handle); Schema(componentId);
        if (!storage.Components.TryGetValue(componentId, out var set) || !set.Remove(handle.Index)) throw new EcsException("ECS_COMPONENT_PRESENCE");
    }
    private void SetValue(Storage storage, int index, EcsComponent component)
    {
        if (!storage.Components.TryGetValue(component.ComponentId, out var set)) storage.Components.Add(component.ComponentId, set = new(Schema(component.ComponentId)));
        set[index] = component;
    }
    private static EcsEntityHandle Handle(Storage storage, EntityId id) => storage.ById.TryGetValue(id, out int index)
        ? new(index, storage.Generations[index]) : throw new EcsException("ECS_ENTITY_UNKNOWN");
    private static void ValidateHandle(Storage storage, EcsEntityHandle handle)
    {
        if (handle.Index < 0 || handle.Index >= storage.Generations.Count || handle.Generation == 0
            || storage.Generations[handle.Index] != handle.Generation || !storage.Identities.ContainsKey(handle.Index)) throw new EcsException("ECS_HANDLE_STALE");
    }
    private EcsComponent GetComponent(Storage storage, int index, ComponentId componentId)
    {
        Schema(componentId);
        return storage.Components.TryGetValue(componentId, out var set) && set.TryGetValue(index, out var value)
            ? value : throw new EcsException("ECS_COMPONENT_PRESENCE");
    }
    private static EcsEntityState CaptureEntity(Storage storage, int index)
    {
        var identity = storage.Identities[index];
        return new(identity.Id, identity.Name, new(index, storage.Generations[index]), storage.Components.OrderBy(p => p.Key)
            .Where(p => p.Value.ContainsKey(index)).Select(p => p.Value[index]).ToArray());
    }
    private static EcsEntityState[] CaptureEntities(Storage storage) => storage.Identities.OrderBy(p => p.Value.Id).Select(p => CaptureEntity(storage, p.Key)).ToArray();
    private void ValidateQuery(ComponentId[] ids)
    { if (ids.Length > MaximumSchemas || ids.Distinct().Count() != ids.Length) throw new EcsException("ECS_QUERY"); foreach (var id in ids) Schema(id); }
    private static EntityId[] QueryIds(Storage storage, ComponentId[] ids) => storage.Identities.OrderBy(p => p.Value.Id)
        .Where(p => ids.All(id => storage.Components.TryGetValue(id, out var set) && set.ContainsKey(p.Key))).Select(p => p.Value.Id).ToArray();
    private void ValidateCommandSyntax(EcsCommand command)
    {
        switch (command.Kind)
        {
            case EcsCommandKind.Create:
                if (command.Entity is null || command.Handle != default || command.Component is not null || command.ComponentId.IsValid) throw new EcsException("ECS_COMMAND");
                ValidateDefinition(command.Entity); break;
            case EcsCommandKind.Destroy:
                if (command.Entity is not null || command.Component is not null || command.ComponentId.IsValid) throw new EcsException("ECS_COMMAND");
                break;
            case EcsCommandKind.Add or EcsCommandKind.Set:
                if (command.Entity is not null || command.Component is null || command.ComponentId.IsValid) throw new EcsException("ECS_COMMAND");
                ValidateComponent(command.Component); break;
            case EcsCommandKind.Remove:
                if (command.Entity is not null || command.Component is not null) throw new EcsException("ECS_COMMAND");
                Schema(command.ComponentId); break;
            default: throw new EcsException("ECS_COMMAND");
        }
        if (command.Kind != EcsCommandKind.Create && (command.Handle.Index < 0 || command.Handle.Index >= EntityCapacity || command.Handle.Generation == 0)) throw new EcsException("ECS_COMMAND_HANDLE");
    }
    private void Enqueue(Storage storage, EcsCommand command)
    { if (storage.Pending.Count >= PendingCapacity) throw new EcsException("ECS_COMMAND_COUNT"); storage.Pending.Add(command); }
    private void Apply(Storage storage, EcsCommand command)
    {
        switch (command.Kind)
        {
            case EcsCommandKind.Create: Create(storage, command.Entity!); break;
            case EcsCommandKind.Destroy: Destroy(storage, command.Handle); break;
            case EcsCommandKind.Add or EcsCommandKind.Set: Change(storage, command.Handle, command.Component!, command.Kind); break;
            case EcsCommandKind.Remove: Remove(storage, command.Handle, command.ComponentId); break;
            default: throw new EcsException("ECS_COMMAND");
        }
    }
    private void ValidateStorage(Storage storage)
    {
        if (storage.Tick < 0 || storage.Generations.Count > EntityCapacity || storage.Identities.Count > EntityCapacity
            || storage.Pending.Count > PendingCapacity || storage.ById.Count != storage.Identities.Count
            || storage.RngState != RandomStateAt(storage.Seed, storage.RngCursor)) throw new EcsException("ECS_STATE");
        for (int i = 0; i < storage.Generations.Count; i++)
        {
            if (storage.Generations[i] == 0 || storage.Free.Contains(i) == storage.Identities.ContainsKey(i)) throw new EcsException("ECS_ALLOCATOR");
            if (storage.Identities.TryGetValue(i, out var identity))
            { if (!identity.Id.IsValid || !storage.ById.TryGetValue(identity.Id, out int index) || index != i) throw new EcsException("ECS_ALLOCATOR"); EcsValidation.Name(identity.Name); }
        }
        if (storage.Free.Any(i => i < 0 || i >= storage.Generations.Count)
            || storage.Identities.Keys.Any(i => i < 0 || i >= storage.Generations.Count)) throw new EcsException("ECS_ALLOCATOR");
        foreach (var set in storage.Components)
        {
            Schema(set.Key);
            foreach (int index in set.Value.Indices())
            {
                if (!storage.Identities.ContainsKey(index)) throw new EcsException("ECS_COMPONENT_OWNER");
                if (set.Value.IsNumeric) { set.Value.ValidateNumericValues(index); continue; }
                var component = set.Value[index];
                if (component.ComponentId != set.Key) throw new EcsException("ECS_COMPONENT_OWNER");
                ValidateComponent(component);
                foreach (var field in component.FieldSpan) if (field.Value.Reference is { } target && !storage.ById.ContainsKey(target)) throw new EcsException("ECS_REFERENCE_UNRESOLVED");
            }
        }
        foreach (var command in storage.Pending) ValidateCommandSyntax(command);
    }
    private const ulong RandomMultiplier = 6364136223846793005UL, RandomIncrement = 1442695040888963407UL;
    private static uint Random(Storage storage)
    {
        if (storage.RngCursor == ulong.MaxValue) throw new EcsException("ECS_RNG_CURSOR");
        storage.RngState = unchecked(storage.RngState * RandomMultiplier + RandomIncrement); storage.RngCursor++;
        return (uint)(storage.RngState >> 32);
    }
    // Exact modulo-2^64 affine jump, at most 64 rounds; Load checks state/cursor coherency.
    private static ulong RandomStateAt(ulong seed, ulong cursor)
    {
        ulong multiplier = RandomMultiplier, increment = RandomIncrement, accumulatedMultiplier = 1, accumulatedIncrement = 0;
        while (cursor != 0)
        {
            if ((cursor & 1) != 0)
            { accumulatedIncrement = unchecked(accumulatedIncrement * multiplier + increment); accumulatedMultiplier = unchecked(accumulatedMultiplier * multiplier); }
            increment = unchecked((multiplier + 1) * increment); multiplier = unchecked(multiplier * multiplier); cursor >>= 1;
        }
        return unchecked(accumulatedMultiplier * seed + accumulatedIncrement);
    }
    internal sealed record Identity(EntityId Id, string Name);
    internal sealed class Storage(ulong seed)
    {
        internal long Tick;
        internal ulong Seed = seed, RngState = seed, RngCursor;
        internal List<uint> Generations = [];
        internal Dictionary<int, Identity> Identities = [];
        internal Dictionary<EntityId, int> ById = [];
        internal SortedSet<int> Free = [];
        internal Dictionary<ComponentId, EcsPagedComponentSet> Components = [];
        internal List<EcsCommand> Pending = [];
        private bool allocatorShared;
        internal void OwnAllocator()
        {
            if (!allocatorShared) return;
            Generations = new(Generations); Identities = new(Identities);
            ById = new(ById); Free = new(Free); allocatorShared = false;
        }
        internal Storage Copy()
        {
            // Component/RNG/Tick changes leave identities and generations intact.
            // Both sides must detach before their first structural mutation.
            allocatorShared = true;
            return new(Seed) { Tick = Tick, RngState = RngState, RngCursor = RngCursor,
                Generations = Generations, Identities = Identities, ById = ById, Free = Free,
                allocatorShared = true, Components = Components.ToDictionary(p => p.Key, p => p.Value.Copy()), Pending = new(Pending) };
        }
    }

    internal EcsComponent ContextGet(Storage storage, EntityId entity, ComponentId component) => GetComponent(storage, Handle(storage, entity).Index, component);
    internal EntityId ContextEntity(Storage storage, EcsEntityHandle handle) { ValidateHandle(storage, handle); return storage.Identities[handle.Index].Id; }
    internal EntityId[] ContextQuery(Storage storage, ComponentId[] ids) { ValidateQuery(ids); return QueryIds(storage, ids); }
    internal void ContextSet(Storage storage, EntityId entity, EcsComponent component) => Change(storage, Handle(storage, entity), component, EcsCommandKind.Set);
    internal void ContextQueue(Storage storage, EcsCommand command) { ValidateCommandSyntax(command); if (command.Kind != EcsCommandKind.Create) ValidateHandle(storage, command.Handle); Enqueue(storage, command); }
    internal static uint ContextRandom(Storage storage) => Random(storage);
}

/// <summary>A lease over one candidate system invocation. A retained lease expires on return.</summary>
public sealed partial class EcsSystemContext
{
    private readonly EcsWorld _world;
    private readonly EcsWorld.Storage _storage;
    private readonly EcsSystemDefinition _definition;
    private volatile bool _active = true;
    private readonly int _ownerThread;
    internal EcsSystemContext(EcsWorld world, EcsWorld.Storage storage, EcsSystemDefinition definition, bool threadBound = false)
    { _world = world; _storage = storage; _definition = definition; _ownerThread = threadBound ? Environment.CurrentManagedThreadId : 0; }
    public long Tick { get { Active(); return checked(_storage.Tick + 1); } }
    public EcsComponent Get(EntityId entity, ComponentId component) { Read(component); return _world.ContextGet(_storage, entity, component); }
    public EntityId[] Query(params ComponentId[] components)
    { Active(); ArgumentNullException.ThrowIfNull(components); foreach (var component in components) Read(component); return _world.ContextQuery(_storage, components); }
    public void Set(EntityId entity, EcsComponent component) { Write(component.ComponentId); _world.ContextSet(_storage, entity, component); }
    public void Queue(EcsCommand command)
    {
        Active(); ArgumentNullException.ThrowIfNull(command);
        if (!_definition.AllowsStructure) throw new EcsException("ECS_SYSTEM_STRUCTURE");
        if (command.Entity is { } entity) foreach (var component in entity.Components) Write(component.ComponentId);
        if (command.Component is { } data) Write(data.ComponentId);
        if (command.Kind == EcsCommandKind.Remove) Write(command.ComponentId);
        if (command.Kind == EcsCommandKind.Destroy)
        {
            // An earlier FIFO command may add a component before this destroy.
            // Require writes to every registered set, including currently absent sets.
            _world.ContextEntity(_storage, command.Handle);
            foreach (var schema in _world.Schemas) Write(schema.Id);
        }
        _world.ContextQueue(_storage, command);
    }
    public uint NextRandomUInt32() { Active(); if (!_definition.UsesRandom) throw new EcsException("ECS_SYSTEM_RNG"); return EcsWorld.ContextRandom(_storage); }
    private void Read(ComponentId id) { Active(); if (!_definition.CanRead(id)) throw new EcsException("ECS_SYSTEM_READ"); }
    private void Write(ComponentId id) { Active(); if (!_definition.CanWrite(id)) throw new EcsException("ECS_SYSTEM_WRITE"); }
    private void Active()
    {
        if (!_active) throw new EcsException("ECS_SYSTEM_CONTEXT_EXPIRED");
        if (_ownerThread != 0 && _ownerThread != Environment.CurrentManagedThreadId) throw new EcsException("ECS_SYSTEM_CONTEXT_THREAD");
    }
    internal void Close() => _active = false;
}
