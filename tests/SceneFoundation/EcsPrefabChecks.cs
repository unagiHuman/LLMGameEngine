using Engine.Contracts;
using Engine.Simulation;

internal static class EcsPrefabChecks
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool result, string name) { if (!result) throw new Exception("FAIL: " + name); count++; Console.WriteLine("PASS: " + name); }
        void Reject(Action action, string code, EcsWorld? world = null)
        {
            byte[]? before = world?.Save();
            try { action(); throw new Exception("Expected " + code); }
            catch (EcsException error) when (error.Code == code) { Check(true, code); }
            if (world is not null) Check(before!.AsSpan().SequenceEqual(world.Save()), code + " preserves full ECS save");
        }
        var component = ComponentId.Parse("30000000-0000-4000-8000-000000000010");
        var hp = FieldId.Parse("40000000-0000-4000-8000-000000000010");
        var peer = FieldId.Parse("40000000-0000-4000-8000-000000000011");
        EcsComponentSchema schema = new(component, "health-link", 1, [
            new(hp, "hp", EcsValueKind.Int64, EcsValue.FromInt64(100), MinimumRaw: 0, MaximumRaw: 100),
            new(peer, "peer", EcsValueKind.EntityReference, EcsValue.FromEntity(null))]);
        var world = new EcsWorld([schema], seed: 42);
        EntityId Id(int value) => EntityId.Parse($"10000000-0000-4000-8000-{value:D12}");
        EcsEntityDefinition Entity(int id, int target) => new(Id(id), "part-" + id, [new(component,
            [new(hp, EcsValue.FromInt64(75)), new(peer, EcsValue.FromEntity(Id(target)))])]);
        // Arbitrary schema-defined components; mutual forward references are template-local.
        var prefab = world.DefinePrefab([Entity(1, 2), Entity(2, 1)]);
        Check(world.Count == 0, "define prefab does not spawn or advance world");
        byte[] bytes = prefab.Save(); var loaded = EcsPrefab.Load(bytes);
        Check(bytes.AsSpan().SequenceEqual(loaded.Save()), "ECS prefab exact-byte roundtrip");
        var a = world.InstantiatePrefab(loaded, new Dictionary<EntityId, EntityId> { [Id(1)] = Id(11), [Id(2)] = Id(12) });
        var b = world.InstantiatePrefab(loaded, new Dictionary<EntityId, EntityId> { [Id(1)] = Id(21), [Id(2)] = Id(22) });
        Check(world.GetComponent(Id(11), component).Get(peer).Reference == Id(12)
            && world.GetComponent(Id(12), component).Get(peer).Reference == Id(11), "mutual ECS references remap atomically");
        world.Set(a[Id(1)], new(component, [new(hp, EcsValue.FromInt64(12)), new(peer, EcsValue.FromEntity(Id(12)))]));
        Check(world.GetComponent(Id(21), component).Get(hp).Raw == 75, "ECS instance component values independent");
        Check(prefab.Save().AsSpan().SequenceEqual(bytes), "ECS template unaffected by live changes");
        byte[] save = world.Save(); var resumed = EcsWorld.Load(save);
        Check(resumed.Save().AsSpan().SequenceEqual(save) && resumed.GetComponent(Id(11), component).Get(hp).Raw == 12,
            "existing ECS full save/load resumes instantiated components");
        var recaptured = world.CapturePrefab([Id(11), Id(12)]);
        var c = resumed.InstantiatePrefab(recaptured, new Dictionary<EntityId, EntityId> { [Id(11)] = Id(31), [Id(12)] = Id(32) });
        Check(resumed.Get(c[Id(11)]).Id == Id(31) && resumed.GetComponent(Id(31), component).Get(hp).Raw == 12,
            "capture live components and instantiate after world resume");
        Reject(() => world.InstantiatePrefab(prefab, new Dictionary<EntityId, EntityId> { [Id(1)] = Id(41), [Id(2)] = Id(21) }), "ECS_ENTITY_DUPLICATE", world);
        Reject(() => world.InstantiatePrefab(prefab, new Dictionary<EntityId, EntityId> { [Id(1)] = Id(41), [Id(2)] = Id(41) }), "ECS_PREFAB_IDENTITY_MAP", world);
        Reject(() => world.CapturePrefab([Id(11)]), "ECS_PREFAB_EXTERNAL_REFERENCE", world);
        Reject(() => world.CreateEntities([Entity(51, 52), Entity(52, 51)]), "ECS_REFERENCE_UNRESOLVED", world);
        var different = new EcsWorld([new(component, "other-name", 1, schema.Fields)]);
        Reject(() => different.InstantiatePrefab(prefab, new Dictionary<EntityId, EntityId> { [Id(1)] = Id(41), [Id(2)] = Id(42) }), "ECS_PREFAB_REGISTRY", different);
        bytes[^1] ^= 1; Reject(() => EcsPrefab.Load(bytes), "ECS_PREFAB_HASH");
        return count;
    }
}
