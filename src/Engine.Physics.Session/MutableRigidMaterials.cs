using Engine.Simulation;

namespace Engine.Physics.Session;

public readonly record struct MutableRigidMaterialEdit(EcsEntityHandle Handle,
    PhysicsMaterial? Expected, PhysicsMaterial? Replacement);

public sealed partial class MutableRigidSession
{
    public const string MaterialContractId = "rigid-ecs-material-cas-fullhandle-fifo64-nullinherit-singleedit-fullsave-v27";
    public bool MaterialsEnabled => _physics.MaterialProfileEnabled;
    public MutableRigidMaterialEdit[] PendingMaterialEdits
    { get { Outside(); return _pending.Where(c => c.Kind == Kind.EditMaterial)
        .Select(c => new MutableRigidMaterialEdit(c.Ecs.Handle, c.ExpectedMaterial, c.ReplacementMaterial)).ToArray(); } }

    /// <summary>Nullable authored Material CAS. Null inherits World settings. Resolve
    /// the complete collider owner now and again after preceding FIFO commands.</summary>
    public void QueueEditMaterial(EcsEntityHandle handle, PhysicsMaterial? expected, PhysicsMaterial? replacement)
    {
        Outside(); RequireMaterials();
        Queue(new(Kind.EditMaterial, new(EcsCommandKind.Set, handle), ExpectedMaterial: expected, ReplacementMaterial: replacement));
    }
    private void RequireMaterials()
    { if (!MaterialsEnabled) throw new EcsException("MUTABLE_MATERIAL_PROFILE"); }
    private static uint ValidateMaterialEdit(EcsWorld ecs, RigidDynamicsWorld physics, Command command)
    {
        if (!physics.MaterialProfileEnabled) throw new EcsException("MUTABLE_MATERIAL_PROFILE");
        var entity = ecs.Get(command.Ecs.Handle);
        if (!entity.Components.Any(c => c.ComponentId == EcsPhysicsSession.BindingComponentId))
            throw new EcsException("MUTABLE_MATERIAL_ENTITY");
        uint collider = checked((uint)ecs.GetComponent(entity.Id, EcsPhysicsSession.BindingComponentId)
            .Get(EcsPhysicsSession.ColliderIdField).Raw);
        command.ExpectedMaterial?.Validate(); command.ReplacementMaterial?.Validate();
        if (physics.MaterialFor(collider) != command.ExpectedMaterial) throw new EcsException("MUTABLE_MATERIAL_CAS");
        // Validate the complete candidate, including stabilization constraints, before queueing.
        _ = physics.WithMaterialChanges([new(collider, command.ExpectedMaterial, command.ReplacementMaterial)]);
        return collider;
    }
    private static void WriteMaterial(BinaryWriter writer, PhysicsMaterial? material)
    {
        writer.Write(material.HasValue);
        if (material is not { } m) return;
        m.Validate(); writer.Write(m.StaticFrictionRaw); writer.Write(m.DynamicFrictionRaw); writer.Write(m.RestitutionRaw);
        writer.Write((uint)m.FrictionCombine); writer.Write((uint)m.RestitutionCombine);
    }
    private static PhysicsMaterial? ReadMaterial(ref SnapshotReader reader)
    {
        if (!reader.Flag()) return null;
        var m = new PhysicsMaterial(reader.Raw(), reader.Raw(), reader.Raw(),
            (PhysicsMaterialCombine)reader.UInt(), (PhysicsMaterialCombine)reader.UInt());
        m.Validate(); return m;
    }
}
