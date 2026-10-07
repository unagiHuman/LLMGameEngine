using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    public const string AuthoringContractId =
        "rigid-ecs-mutableterrain96-primitivecas-singleedit-fullhandle-fifo64-ownedauthoring-fullsave-v14";
    private const int MaximumTerrainAuthoringBytes = 1024 * 1024;
    public bool AuthoringTopologyEnabled => _authoringTopology;

    /// <summary>Owns the plane value, filter and game components until FIFO application.
    /// Resolve its UUID to a full ECS handle only after a successful Step.</summary>
    public void QueueCreatePlane(EcsEntityDefinition entity, PlaneTopologyAddition addition)
    {
        Outside(); RequireAuthoringTopology(); ArgumentNullException.ThrowIfNull(entity); ProtectDefinition(entity);
        Queue(new(Kind.CreatePlane, new(EcsCommandKind.Create, Entity: entity), EncodePlane(addition)));
    }
    /// <summary>Owns canonical cooked mesh bytes, translation, filter and game components.
    /// This profile supports a static mesh and stores no external file path.</summary>
    public void QueueCreateMesh(EcsEntityDefinition entity, MeshTopologyAddition addition)
    {
        Outside(); RequireAuthoringTopology(); ArgumentNullException.ThrowIfNull(entity); ProtectDefinition(entity);
        Queue(new(Kind.CreateMesh, new(EcsCommandKind.Create, Entity: entity), EncodeMesh(addition)));
    }
    /// <summary>Destroys only a current Plane/Mesh entity lifetime.</summary>
    public void QueueDestroyTerrain(EcsEntityHandle handle)
    {
        Outside(); RequireAuthoringTopology(); Queue(new(Kind.DestroyTerrain, new(EcsCommandKind.Destroy, handle)));
    }
    /// <summary>Compare-and-swap a primitive's authored kind, dimensions and mass.
    /// Both the full handle and expected raw definition must match now and at
    /// application. Pose is deliberately excluded. Only one edit per current
    /// body lifetime can be pending; implicit chains are not accepted.</summary>
    public void QueueEditBody(EcsEntityHandle handle, RigidPrimitiveDefinition expected, RigidPrimitiveDefinition replacement)
    {
        Outside(); RequireAuthoringTopology();
        Queue(new(Kind.EditBody, new(EcsCommandKind.Set, handle), Expected: expected, Replacement: replacement));
    }
    private void RequireAuthoringTopology()
    { if (!_authoringTopology) throw new EcsException("MUTABLE_AUTHORING_PROFILE"); }
    private void ValidateAuthoringPending(Command[] pending)
    {
        if (!_authoringTopology) return;
        var edited = new HashSet<EcsEntityHandle>();
        var materials = new HashSet<EcsEntityHandle>();
        var joints = new HashSet<MutableJointHandle>();
        foreach (var command in pending)
        {
            if (command.Kind == Kind.EditBody && !edited.Add(command.Ecs.Handle))
                throw new EcsException("MUTABLE_BODY_EDIT_PENDING");
            if (command.Kind == Kind.EditJoint && (!JointTypesEnabled || !joints.Add(command.JointHandle)))
                throw new EcsException("MUTABLE_JOINT_EDIT_PENDING");
            if (command.Kind == Kind.EditMaterial && (!MaterialsEnabled || !materials.Add(command.Ecs.Handle)))
                throw new EcsException("MUTABLE_MATERIAL_EDIT_PENDING");
        }
    }
    private static bool IsTerrain(EcsWorld ecs, RigidDynamicsWorld physics, EcsEntityHandle handle)
    {
        var entity = ecs.Get(handle);
        if (!entity.Components.Any(c => c.ComponentId == EcsPhysicsSession.BindingComponentId)) return false;
        uint collider = checked((uint)ecs.GetComponent(entity.Id, EcsPhysicsSession.BindingComponentId)
            .Get(EcsPhysicsSession.ColliderIdField).Raw);
        return physics.Planes.Any(p => p.Id == collider) || physics.Meshes.Any(m => m.Id == collider);
    }
    private static uint RequireTerrain(EcsWorld ecs, RigidDynamicsWorld physics, EcsEntityHandle handle)
    {
        if (!IsTerrain(ecs, physics, handle)) throw new EcsException("MUTABLE_TERRAIN_ENTITY");
        return checked((uint)ecs.GetComponent(ecs.Get(handle).Id, EcsPhysicsSession.BindingComponentId)
            .Get(EcsPhysicsSession.ColliderIdField).Raw);
    }
    private static uint ValidateBodyEdit(EcsWorld ecs, RigidDynamicsWorld physics, Command command)
    {
        var entity = ecs.Get(command.Ecs.Handle);
        if (!entity.Components.Any(c => c.ComponentId == EcsPhysicsSession.BindingComponentId))
            throw new EcsException("MUTABLE_BODY_EDIT_ENTITY");
        uint collider = checked((uint)ecs.GetComponent(entity.Id, EcsPhysicsSession.BindingComponentId)
            .Get(EcsPhysicsSession.ColliderIdField).Raw);
        var body = physics.Bodies.Where(b => b.State.Definition.Id == collider).ToArray();
        if (body.Length != 1) throw new EcsException("MUTABLE_BODY_EDIT_ENTITY");
        if (PrimitiveDefinition(body[0]) != command.Expected) throw new EcsException("MUTABLE_BODY_EDIT_CAS");
        // A valid legacy null-Geometry body can have extents above the owned
        // primitive authoring limit. An exact no-op must retain that original
        // representation and its full warm/Sleep bytes rather than rebuilding it.
        if (command.Replacement != command.Expected) ValidatePrimitive(command.Replacement);
        return collider;
    }
    private static RigidPrimitiveDefinition PrimitiveDefinition(ContactBody body)
    {
        var kind = body.Geometry?.ShapeKind ?? (RigidGeometryKind)body.State.Definition.Shape;
        if (kind is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
            throw new EcsException("MUTABLE_BODY_EDIT_PRIMITIVE");
        return new(kind, body.Geometry?.Dimensions ?? body.State.Definition.Dimensions, body.State.Definition.MassRaw);
    }
    private static void ValidatePrimitive(RigidPrimitiveDefinition definition)
    {
        if (definition.Kind is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
            throw new EcsException("MUTABLE_BODY_EDIT_PRIMITIVE");
        _ = RigidShapeMassProperties.CreateBody(1, definition.MassRaw,
            new RigidGeometry(definition.Kind, definition.Dimensions), default);
    }

    private static void ValidateTerrainFilter(uint collider, ColliderCollisionFilter? filter)
    {
        if (filter is not { } f) return;
        if (f.Id != collider) throw new EcsException("MUTABLE_TERRAIN_FILTER");
        _ = new RigidCollisionConfiguration([f]);
    }
    private static byte[] EncodePlane(PlaneTopologyAddition addition)
    {
        RigidCollision.ValidatePlane(addition.Plane); ValidateTerrainFilter(addition.Plane.Id, addition.Filter);
        byte[] bytes = WritePlaneAuthoring(addition); _ = DecodePlane(bytes); return bytes;
    }
    private static PlaneTopologyAddition DecodePlane(ReadOnlySpan<byte> bytes)
    {
        var r = TerrainReader(bytes, "RIGPLN14"u8);
        var plane = new RigidPlane(r.UInt(), new(r.Raw(), r.Raw(), r.Raw()), r.Raw());
        var addition = new PlaneTopologyAddition(plane, ReadTerrainFilter(ref r));
        if (r.Remaining != 0) throw new EcsException("MUTABLE_TERRAIN_AUTHORING_TRAILING");
        RigidCollision.ValidatePlane(plane); ValidateTerrainFilter(plane.Id, addition.Filter);
        if (!WritePlaneAuthoring(addition).AsSpan().SequenceEqual(bytes)) throw new EcsException("MUTABLE_TERRAIN_CANONICAL");
        return addition;
    }
    private static byte[] WritePlaneAuthoring(PlaneTopologyAddition addition)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Utf8, true);
        w.Write("RIGPLN14"u8); w.Write(14u); w.Write(addition.Plane.Id);
        var n = addition.Plane.Normal; w.Write(n.XRaw); w.Write(n.YRaw); w.Write(n.ZRaw); w.Write(addition.Plane.OffsetRaw);
        WriteTerrainFilter(w, addition.Filter); w.Flush(); return FinishTerrain(stream);
    }
    private static byte[] EncodeMesh(MeshTopologyAddition addition)
    {
        RigidMeshCollision.ValidateCollider(addition.Mesh); ValidateTerrainFilter(addition.Mesh.Id, addition.Filter);
        var owned = addition with { Mesh = addition.Mesh with { Mesh = RigidStaticMesh.Load(addition.Mesh.Mesh.Save()) } };
        byte[] bytes = WriteMeshAuthoring(owned); _ = DecodeMesh(bytes); return bytes;
    }
    private static MeshTopologyAddition DecodeMesh(ReadOnlySpan<byte> bytes)
    {
        var r = TerrainReader(bytes, "RIGMSH14"u8); uint id = r.UInt();
        var position = new PhysicsVector3(r.Raw(), r.Raw(), r.Raw()); var filter = ReadTerrainFilter(ref r);
        var meshBytes = r.Bytes(r.Count(RigidStaticMesh.MaximumSnapshotBytes));
        var mesh = RigidStaticMesh.Load(meshBytes);
        if (r.Remaining != 0) throw new EcsException("MUTABLE_TERRAIN_AUTHORING_TRAILING");
        if (!mesh.Save().AsSpan().SequenceEqual(meshBytes)) throw new EcsException("MUTABLE_TERRAIN_CANONICAL");
        var addition = new MeshTopologyAddition(new(id, mesh, position), filter);
        RigidMeshCollision.ValidateCollider(addition.Mesh); ValidateTerrainFilter(id, filter);
        if (!WriteMeshAuthoring(addition).AsSpan().SequenceEqual(bytes)) throw new EcsException("MUTABLE_TERRAIN_CANONICAL");
        return addition;
    }
    private static byte[] WriteMeshAuthoring(MeshTopologyAddition addition)
    {
        byte[] mesh = addition.Mesh.Mesh.Save();
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Utf8, true);
        w.Write("RIGMSH14"u8); w.Write(14u); w.Write(addition.Mesh.Id);
        var p = addition.Mesh.Position; w.Write(p.XRaw); w.Write(p.YRaw); w.Write(p.ZRaw);
        WriteTerrainFilter(w, addition.Filter); w.Write(mesh.Length); w.Write(mesh); w.Flush(); return FinishTerrain(stream);
    }
    private static SnapshotReader TerrainReader(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> magic)
    {
        if (bytes.Length < 44 || bytes.Length > MaximumTerrainAuthoringBytes) throw new EcsException("MUTABLE_TERRAIN_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new EcsException("MUTABLE_TERRAIN_AUTHORING_HASH");
        var r = new SnapshotReader(bytes[..^32]);
        if (!r.Bytes(8).SequenceEqual(magic) || r.UInt() != 14u) throw new EcsException("MUTABLE_TERRAIN_AUTHORING_FORMAT");
        return r;
    }
    private static byte[] FinishTerrain(MemoryStream stream)
    {
        var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumTerrainAuthoringBytes) throw new EcsException("MUTABLE_TERRAIN_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static void WriteTerrainFilter(BinaryWriter w, ColliderCollisionFilter? filter)
    {
        w.Write(filter is not null);
        if (filter is { } f) { w.Write(f.Id); w.Write(f.Layer); w.Write(f.Mask); w.Write(f.IsTrigger); }
    }
    private static ColliderCollisionFilter? ReadTerrainFilter(ref SnapshotReader r)
        => r.Flag() ? new(r.UInt(), r.UInt(), r.UInt(), r.Flag()) : null;
    private static void WritePrimitive(BinaryWriter w, RigidPrimitiveDefinition definition)
    {
        w.Write((uint)definition.Kind); w.Write(definition.Dimensions.XRaw); w.Write(definition.Dimensions.YRaw);
        w.Write(definition.Dimensions.ZRaw); w.Write(definition.MassRaw);
    }
    private static RigidPrimitiveDefinition ReadPrimitive(ref SnapshotReader r)
        => new((RigidGeometryKind)r.UInt(), new(r.Raw(), r.Raw(), r.Raw()), r.Raw());
}
