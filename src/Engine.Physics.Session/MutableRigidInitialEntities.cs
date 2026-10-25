using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    /// <summary>
    /// Creates tick-zero gameplay entities and physics bindings together. Initial components may
    /// reference any initial entity, including forward/cyclic references. The supplied World is
    /// never changed. Existing constructor and snapshot contracts remain unchanged.
    /// </summary>
    public static MutableRigidSession CreateWithInitialEntities(RigidDynamicsWorld physics,
        IEnumerable<PhysicsEntityBinding> bindings, IEnumerable<EcsEntityDefinition> entities,
        IEnumerable<EcsComponentSchema>? extraSchemas = null, ulong seed = 1,
        IEnumerable<EcsSystemDefinition>? systems = null, bool jointTopology = false,
        bool authoringTopology = false, bool editableController = false)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var owner = new MutableRigidSession(physics, bindings, extraSchemas, seed, systems,
            jointTopology, authoringTopology, editableController);
        var definitions = entities.Take(owner.EntityCapacity + 1).ToArray();
        if (definitions.Length > owner.EntityCapacity) throw new EcsException("MUTABLE_INITIAL_ENTITY_COUNT");
        foreach (var entity in definitions) ProtectDefinition(entity);
        if (definitions.Select(e => e.Id).Distinct().Count() != definitions.Length)
            throw new EcsException("MUTABLE_INITIAL_ENTITY_DUPLICATE");
        var supplied = definitions.ToDictionary(e => e.Id);
        var roots = owner.PhysicsBindings;
        var rootIds = roots.Select(r => r.EntityId).ToHashSet();
        var mirror = new PhysicsMirror(owner._physics);
        var ecs = new EcsWorld(owner._ecs.Schemas, owner._ecs.Systems, seed, owner._ecs.ScaleProfile);
        ecs.CreateEntityGraph(roots.Select(root => supplied.TryGetValue(root.EntityId, out var definition)
            ? RootEntity(root.EntityId, definition.Name, root.ColliderId, mirror, definition.Components)
            : RootEntity(root.EntityId, "physics/" + root.ColliderId.ToString(System.Globalization.CultureInfo.InvariantCulture), root.ColliderId, mirror, []))
            .Concat(definitions.Where(e => !rootIds.Contains(e.Id))));
        var lineage = System.Security.Cryptography.SHA256.HashData([..ecs.Save(), ..owner._physics.Save()]);
        var result = new MutableRigidSession(ecs, owner._physics, owner._fixedBindings, lineage, [],
            owner._jointTopology, owner._jointLifetimes, owner._nextJointGeneration, owner._authoringTopology, owner._editableController);
        _ = result.ValidateSnapshotSizeCandidate(ecs, result._physics, []);
        return result;
    }
}
