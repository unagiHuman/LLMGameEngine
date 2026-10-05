using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

public enum PhysicsMutableProfile { LegacyBodies = 1, Joints = 2, Authoring = 3 }
public enum MutableTerrainKind { Plane = 1, Mesh = 2 }

/// <summary>Derived deletion of a complete terrain lifetime; MeshHash identifies owned canonical Cook bytes.</summary>
public readonly record struct TerrainDeletionObservation(EntityId Entity, EcsEntityHandle Handle, uint ColliderId,
    MutableTerrainKind Kind, RigidPlane? Plane, string? MeshHash, PhysicsVector3 Position);

/// <summary>Derived accepted Body CAS request. Pose is excluded and this is not a revision/ABA token.</summary>
public readonly record struct BodyEditObservation(EntityId Entity, EcsEntityHandle Handle, uint ColliderId,
    RigidPrimitiveDefinition Expected, RigidPrimitiveDefinition Replacement);

public sealed partial class PhysicsMutableGame
{
    public const int MaximumMeshBase64Characters = 103880, MeshChunkCharacters = 65536;
    public static readonly ComponentId AuthoringInspectComponentId = ComponentId.Parse("77000000-0000-4000-8000-000000000004");
    public static readonly FieldId AuthoringDefinitionsFieldId = FieldId.Parse("77100000-0000-4000-8000-000000000006");
    private List<TerrainDeletionObservation> pendingTerrainDeletions = [], committedTerrainDeletions = [];
    private List<BodyEditObservation> pendingBodyEdits = [], committedBodyEdits = [];
    public TerrainDeletionObservation[] PendingTerrainDeletions => pendingTerrainDeletions.ToArray();
    public TerrainDeletionObservation[] CommittedTerrainDeletions => committedTerrainDeletions.ToArray();
    public BodyEditObservation[] PendingBodyEdits => pendingBodyEdits.ToArray();
    public BodyEditObservation[] CommittedBodyEdits => committedBodyEdits.ToArray();

    public RigidPrimitiveDefinition BodyDefinition(EntityId entity)
    {
        RequireAuthoringProfile();
        var body = session.Physics.Bodies.SingleOrDefault(b => b.State.Definition.Id == session.GetColliderId(entity));
        if (body.State.Definition.Id == 0) throw new DevelopmentException("MUTABLE_GAME_BODY_ENTITY");
        return new(body.Geometry?.ShapeKind ?? (RigidGeometryKind)body.State.Definition.Shape,
            body.State.Definition.Dimensions, body.State.Definition.MassRaw);
    }

    public DevelopmentCommand CreatePlaneCommand(EntityId entity, RigidPlane plane)
    {
        RequireAuthoringProfile(); CheckAuthoringSpawn(entity, plane.Id);
        return new("terrain-spawn", [entity.ToString(), CanonicalRaw(plane.Id), "Plane",
            CanonicalRaw(plane.Normal.XRaw), CanonicalRaw(plane.Normal.YRaw), CanonicalRaw(plane.Normal.ZRaw), CanonicalRaw(plane.OffsetRaw)]);
    }

    /// <summary>The wall is infinite in physics; its finite visual extent is a separate presentation recipe.</summary>
    public DevelopmentCommand PlanePresetCommand(EntityId entity, uint id)
        => CreatePlaneCommand(entity, new(id, PhysicsVector3.UnitX, -2 * MutableScene.S));

    /// <summary>Owns Cook bytes in two canonical wire chunks; no external asset path is recorded.</summary>
    public DevelopmentCommand CreateMeshCommand(EntityId entity, RigidStaticMeshCollider collider)
    {
        RequireAuthoringProfile(); CheckAuthoringSpawn(entity, collider.Id);
        ArgumentNullException.ThrowIfNull(collider.Mesh);
        byte[] bytes = collider.Mesh.Save(); var canonical = RigidStaticMesh.Load(bytes);
        if (!canonical.Save().AsSpan().SequenceEqual(bytes)) throw new DevelopmentException("MUTABLE_GAME_MESH_CANONICAL");
        string encoded = Convert.ToBase64String(bytes);
        int split = Math.Min(encoded.Length, MeshChunkCharacters);
        return new("mesh-spawn", [entity.ToString(), CanonicalRaw(collider.Id), CanonicalRaw(collider.Position.XRaw),
            CanonicalRaw(collider.Position.YRaw), CanonicalRaw(collider.Position.ZRaw), encoded[..split], encoded[split..]]);
    }

    /// <summary>Separate visible platform at (-2,1/4,-2). Ramp rises toward +X.</summary>
    public DevelopmentCommand MeshPresetCommand(EntityId entity, uint id, bool ramp = false)
        => CreateMeshCommand(entity, new(id, MutableAuthoringPresets.Mesh(ramp), new(-2 * MutableScene.S, MutableScene.S / 4, -2 * MutableScene.S)));

    public DevelopmentCommand TerrainDestroyCommand(EntityId entity)
    {
        RequireAuthoringProfile(); var handle = Handle(entity);
        return new("terrain-destroy", [entity.ToString(), CanonicalRaw(handle.Index), CanonicalRaw(handle.Generation)]);
    }

    public DevelopmentCommand BodyEditCommand(EntityId entity, RigidPrimitiveDefinition replacement)
    {
        RequireAuthoringProfile();
        return BodyEditCommand(new(entity, Handle(entity), session.GetColliderId(entity), BodyDefinition(entity), replacement));
    }

    /// <summary>Preserves the supplied old lifetime/CAS for explicit stale trials; Execute validates authority.</summary>
    public DevelopmentCommand BodyEditCommand(BodyEditObservation request)
    {
        RequireAuthoringProfile();
        string[] Primitive(RigidPrimitiveDefinition p) => [p.Kind.ToString(), CanonicalRaw(p.Dimensions.XRaw),
            CanonicalRaw(p.Dimensions.YRaw), CanonicalRaw(p.Dimensions.ZRaw), CanonicalRaw(p.MassRaw)];
        return new("body-edit", [request.Entity.ToString(), CanonicalRaw(request.Handle.Index), CanonicalRaw(request.Handle.Generation),
            .. Primitive(request.Expected), .. Primitive(request.Replacement)]);
    }

    /// <summary>Small current-lifetime primitive preset. It rejects present solid overlap; arbitrary raw edits use BodyEditCommand.</summary>
    public DevelopmentCommand BodyEditPresetCommand(EntityId entity, RigidGeometryKind kind, long? massRaw = null)
    {
        RequireAuthoringProfile(); CheckEditable(entity);
        var current = BodyDefinition(entity);
        var replacement = MutableAuthoringPresets.Primitive(kind, massRaw ?? current.MassRaw);
        var body = session.Physics.Bodies.Single(b => b.State.Definition.Id == session.GetColliderId(entity));
        if (!MutableAuthoringPresets.Fits(session.Physics, body, replacement))
            throw new DevelopmentException("MUTABLE_GAME_EDIT_PRESET_FIT");
        return BodyEditCommand(entity, replacement);
    }

    // The outer Development journal keeps the convenient input. The Game tape
    // owns the expanded primary command, including the complete Cook bytes.
    private DevelopmentCommand ExpandAuthoringCommand(DevelopmentCommand command)
    {
        if (command.Action != "terrain-preset") return command;
        RequireAuthoringProfile(); Count(command.Arguments, 3); var a = command.Arguments;
        var entity = Entity(a[0]); uint id = UInt(a[1]);
        return a[2] switch
        {
            "Wall" => PlanePresetCommand(entity, id), "Flat" => MeshPresetCommand(entity, id), "Ramp" => MeshPresetCommand(entity, id, true),
            _ => throw new DevelopmentException("MUTABLE_GAME_TERRAIN_PRESET")
        };
    }

    private bool ApplyAuthoringCommand(DevelopmentCommand command)
    {
        var a = command.Arguments;
        switch (command.Action)
        {
            case "terrain-spawn":
                RequireAuthoringProfile(); Count(a, 7);
                if (a[2] != "Plane") throw new DevelopmentException("MUTABLE_GAME_TERRAIN_KIND");
                var planeEntity = Entity(a[0]); uint planeId = UInt(a[1]); CheckAuthoringSpawn(planeEntity, planeId);
                session.QueueCreatePlane(new(planeEntity, "Plane/" + a[1], [MakeLabel("Plane")]),
                    new(new(planeId, RawVector(a, 3), Raw(a[6]))));
                break;
            case "mesh-spawn":
                RequireAuthoringProfile(); Count(a, 7);
                var meshEntity = Entity(a[0]); uint meshId = UInt(a[1]); CheckAuthoringSpawn(meshEntity, meshId);
                var mesh = DecodeMeshChunks(a[5], a[6]);
                session.QueueCreateMesh(new(meshEntity, "Mesh/" + a[1], [MakeLabel("Mesh")]), new(new(meshId, mesh, RawVector(a, 2))));
                break;
            case "terrain-destroy":
                RequireAuthoringProfile(); Count(a, 3);
                var terrainEntity = Entity(a[0]); CheckEditable(terrainEntity);
                var terrainHandle = CheckedHandle(terrainEntity, Index(a[1]), UInt(a[2]));
                var observation = TerrainObservation(terrainEntity, terrainHandle);
                session.QueueDestroyTerrain(terrainHandle); pendingTerrainDeletions.Add(observation);
                break;
            case "body-edit":
                RequireAuthoringProfile(); Count(a, 13);
                var entity = Entity(a[0]); CheckEditable(entity);
                var handle = CheckedHandle(entity, Index(a[1]), UInt(a[2]));
                var expected = ReadPrimitive(a, 3); var replacement = ReadPrimitive(a, 8);
                session.QueueEditBody(handle, expected, replacement);
                pendingBodyEdits.Add(new(entity, handle, session.GetColliderId(entity), expected, replacement));
                break;
            default: return false;
        }
        last = null; return true;
    }

    private static RigidStaticMesh DecodeMeshChunks(string chunk0, string chunk1)
    {
        if (chunk0.Length is 0 or >MeshChunkCharacters || chunk1.Length > MaximumMeshBase64Characters - MeshChunkCharacters
            || chunk0.Length % 4 != 0 || chunk1.Length % 4 != 0 || chunk1.Length != 0 && chunk0.Length != MeshChunkCharacters)
            throw new DevelopmentException("MUTABLE_GAME_MESH_CHUNKS");
        string text = chunk0 + chunk1;
        int padding = text.EndsWith("==", StringComparison.Ordinal) ? 2 : text.EndsWith('=') ? 1 : 0;
        int decodedLength = text.Length / 4 * 3 - padding;
        if (text.Length > MaximumMeshBase64Characters || decodedLength is <84 or >RigidStaticMesh.MaximumSnapshotBytes)
            throw new DevelopmentException("MUTABLE_GAME_MESH_SIZE");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(text); }
        catch (FormatException) { throw new DevelopmentException("MUTABLE_GAME_MESH_BASE64"); }
        if (bytes.Length != decodedLength || Convert.ToBase64String(bytes) != text)
            throw new DevelopmentException("MUTABLE_GAME_MESH_BASE64");
        var mesh = RigidStaticMesh.Load(bytes);
        if (!mesh.Save().AsSpan().SequenceEqual(bytes)) throw new DevelopmentException("MUTABLE_GAME_MESH_CANONICAL");
        return mesh;
    }

    private static RigidPrimitiveDefinition ReadPrimitive(string[] a, int start) => new(PrimitiveKind(a[start]), RawVector(a, start + 1), Raw(a[start + 4]));
    private static RigidGeometryKind PrimitiveKind(string text) => text switch
    {
        "Sphere" => RigidGeometryKind.Sphere, "Box" => RigidGeometryKind.Box, "Capsule" => RigidGeometryKind.Capsule,
        _ => throw new DevelopmentException("MUTABLE_GAME_SHAPE")
    };
    private void RequireAuthoringProfile()
    { if (!AuthoringEditingEnabled) throw new DevelopmentException("MUTABLE_GAME_AUTHORING_PROFILE"); }
    private static void CheckEditable(EntityId entity)
    { if (MutableScene.IsPinned(entity)) throw new DevelopmentException("MUTABLE_GAME_PINNED_ENTITY"); }
    private static void CheckAuthoringSpawn(EntityId entity, uint collider)
    {
        CheckEditable(entity);
        if (collider == 0 || collider is MutableScene.FloorId or MutableScene.TriggerId)
            throw new DevelopmentException("MUTABLE_GAME_COLLIDER_ID");
    }
    private TerrainDeletionObservation TerrainObservation(EntityId entity, EcsEntityHandle handle)
    {
        uint id = session.GetColliderId(entity); var physics = session.Physics;
        var planes = physics.Planes.Where(p => p.Id == id).ToArray();
        if (planes.Length == 1) return new(entity, handle, id, MutableTerrainKind.Plane, planes[0], null, default);
        var meshes = physics.Meshes.Where(m => m.Id == id).ToArray();
        if (meshes.Length == 1) return new(entity, handle, id, MutableTerrainKind.Mesh, null, meshes[0].Mesh.AssetHash, meshes[0].Position);
        throw new DevelopmentException("MUTABLE_GAME_TERRAIN_ENTITY");
    }
    private void CopyAuthoringObservationsFrom(PhysicsMutableGame source)
    {
        pendingTerrainDeletions = source.pendingTerrainDeletions.ToList(); committedTerrainDeletions = source.committedTerrainDeletions.ToList();
        pendingBodyEdits = source.pendingBodyEdits.ToList(); committedBodyEdits = source.committedBodyEdits.ToList();
    }
    private void CommitAuthoringObservations()
    {
        committedTerrainDeletions.AddRange(pendingTerrainDeletions); pendingTerrainDeletions.Clear();
        committedBodyEdits.AddRange(pendingBodyEdits); pendingBodyEdits.Clear();
    }
    private void ClearAuthoringObservations()
    { pendingTerrainDeletions.Clear(); committedTerrainDeletions.Clear(); pendingBodyEdits.Clear(); committedBodyEdits.Clear(); }
    private void ValidateAuthoringObservations()
    {
        if (session.AuthoringTopologyEnabled != AuthoringEditingEnabled) throw new DevelopmentException("MUTABLE_GAME_AUTHORING_PROFILE");
        if (pendingTerrainDeletions.Count > MaxUserPending || pendingBodyEdits.Count > MaxUserPending
            || committedTerrainDeletions.Count > MaximumCommands || committedBodyEdits.Count > MaximumCommands)
            throw new DevelopmentException("MUTABLE_GAME_AUTHORING_OBSERVATION_LIMIT");
    }
}
