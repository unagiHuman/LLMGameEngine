using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>Outcome of one accepted <see cref="RenderSceneBuilder.Declare"/>. Counts are elements of this declaration;
/// ComparedBytes counts mesh payload bytes proven equal to the builder's validated private copies.</summary>
public sealed record RenderSceneDeclarationResult(long Revision, RenderSceneChange? Change, int Reused, int Added, int Replaced,
    int Removed, long ComparedBytes)
{
    /// <summary>True when the declaration changed nothing: the revision and every validation receipt were kept.</summary>
    public bool Unchanged => Change is null;
}

public sealed partial class RenderSceneBuilder
{
    // Elements created or replaced by the last accepted declaration. Elements created by other edits (TryEdit,
    // handles, PrimitiveRenderBinding) are never removed by a later declaration.
    private HashSet<(RenderSceneElementKind Kind, string Id)> declarationOwned = [];
    // Material values as last declared (before any BindMaterialProgram), so a declaration that no longer binds a
    // program returns the material to its declared value.
    private Dictionary<string, MaterialEntry> declaredMaterials = new(StringComparer.Ordinal);
    private bool declarationOwnsUi, uiOutsideDeclaration;
    private long declarationReuses, declarationReplacements, declarationRemovals, declarationComparedBytes;

    // Candidate-only state while a declaration runs.
    private bool declaring;
    private HashSet<(RenderSceneElementKind Kind, string Id)>? declaredNow;
    private HashSet<string>? boundNow;
    private HashSet<uint>? declaredObjectIds;
    private List<UiQuad>? declaredUi;
    private int passReused, passAdded, passReplaced, passRemoved;
    private long passComparedBytes;

    /// <summary>
    /// Re-declare the whole declared scene for this frame. The callback registers meshes, textures, materials,
    /// cameras, lights, instances and UI on the supplied staging builder exactly as on a new builder. Compared with
    /// the previous declaration, an element whose value is identical is kept with its validation receipts. A mesh
    /// is compared by metadata and bytes unless it uses the same private <see cref="RetainedForwardMesh"/> buffers.
    /// A changed element is validated in full and replaces the old one; a previously
    /// declared element that is not declared again is removed. Elements created by other edits are not removed.
    /// Any exception leaves the builder, its revision and its receipts unchanged and is rethrown.
    /// </summary>
    public RenderSceneDeclarationResult Declare(Action<RenderSceneBuilder> declare)
    {
        using var diagnostic = RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.SceneDeclaration);
        ArgumentNullException.ThrowIfNull(declare);
        if (transactionActive || staged || declaring) throw new RenderContractException("SCENE_BUILDER_EDIT_REENTRANT",
            "A Scene declaration or transaction is already running on this builder. Declare once per frame on the retained builder, and edit only the builder passed to the callback.");
        var candidate = CloneForEdit(forDeclaration: true);
        candidate.declaring = true; candidate.declaredNow = new(declarationOwned.Count); candidate.boundNow = new(StringComparer.Ordinal);
        candidate.declaredObjectIds = new(instances.Count);
        foreach (var (id, instance) in instances)
            if (!declarationOwned.Contains((RenderSceneElementKind.Instance, id)))
                candidate.declaredObjectIds.Add(instance.ObjectId);
        candidate.declaredUi = [];
        transactionActive = true;
        try
        {
            declare(candidate);
            candidate.FinishDeclaration();
            meshes = candidate.meshes; materials = candidate.materials; textures = candidate.textures; cameras = candidate.cameras;
            lights = candidate.lights; instances = candidate.instances; objectIds = candidate.objectIds; ui = candidate.ui; generations = candidate.generations;
            retainedSets = candidate.retainedSets;
            meshValidationReceipts = candidate.meshValidationReceipts; meshScans = candidate.meshScans; meshScanReuses = candidate.meshScanReuses;
            vertexValidationReceipts = candidate.vertexValidationReceipts; vertexScans = candidate.vertexScans; vertexScanReuses = candidate.vertexScanReuses;
            cameraHeadroomReuses = candidate.cameraHeadroomReuses; cameraHeadroomFallbacks = candidate.cameraHeadroomFallbacks;
            declarationOwned = candidate.declaredNow!; declaredMaterials = candidate.declaredMaterials;
            declarationOwnsUi = candidate.declarationOwnsUi; uiOutsideDeclaration = candidate.uiOutsideDeclaration;
            CopyClipping(candidate);
            retainedChanges = candidate.retainedChanges;
            declarationReuses += candidate.passReused; declarationReplacements += candidate.passReplaced;
            declarationRemovals += candidate.passRemoved; declarationComparedBytes += candidate.passComparedBytes;
            RenderSceneChange? change = null;
            if (candidate.editSubjects.Count != 0)
            {
                long previous = Revision; long next = checked(previous + 1);
                change = new RenderSceneChange(previous, next, candidate.editImpact, candidate.editSubjects.Order(StringComparer.Ordinal).ToArray(), false);
                Revision = next; lastChange = change;
            }
            return new(Revision, change is null ? null : change with { Subjects = change.Subjects.ToArray() }, candidate.passReused,
                candidate.passAdded, candidate.passReplaced, candidate.passRemoved, candidate.passComparedBytes);
        }
        finally { candidate.stagingClosed = true; transactionActive = false; }
    }

    private void DeclareOnce(RenderSceneElementKind kind, string id)
    {
        if (!declaredNow!.Add((kind, id))) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID",
            $"{kind} id='{id}' was declared twice in one Scene declaration. Each id is declared at most once per frame.");
    }
    private bool PreviouslyDeclared(RenderSceneElementKind kind, string id) => declarationOwned.Contains((kind, id));

    private RenderSceneBuilder DeclareMesh(ForwardMesh mesh, bool retained = false)
    {
        BeginEdit(RenderSceneElementKind.Geometry, mesh?.Id); ArgumentNullException.ThrowIfNull(mesh); Id(mesh.Id);
        if (!meshes.TryGetValue(mesh.Id, out var owned)) { AddMeshCore(mesh, retained); DeclareOnce(RenderSceneElementKind.Geometry, mesh.Id); passAdded++; return this; }
        if (!PreviouslyDeclared(RenderSceneElementKind.Geometry, mesh.Id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        DeclareOnce(RenderSceneElementKind.Geometry, mesh.Id);
        if ((retained && owned == mesh) || SameMesh(owned, mesh)) { passReused++; return this; }
        SetGeometryCore(mesh.Id, mesh, retained); passReplaced++; return this;
    }

    // Exact payload equality against the validated private copy.
    private bool SameMesh(ForwardMesh owned, ForwardMesh mesh)
    {
        if (mesh.Vertices is null || mesh.Indices is null || owned.Vertices.Length != mesh.Vertices.Length || owned.Indices.Length != mesh.Indices.Length) return false;
        if (owned.Id != mesh.Id || owned.AssetSha256 != mesh.AssetSha256 || owned.SourceSymbol != mesh.SourceSymbol
            || owned.FixedTopologyMotion != mesh.FixedTopologyMotion || !ReferenceEquals(owned.GpuSkinning, mesh.GpuSkinning) || !ReferenceEquals(owned.GpuMorph, mesh.GpuMorph)) return false;
        var vertices = MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()); var indices = MemoryMarshal.AsBytes(mesh.Indices.AsSpan());
        bool same = vertices.SequenceEqual(MemoryMarshal.AsBytes(owned.Vertices.AsSpan())) && indices.SequenceEqual(MemoryMarshal.AsBytes(owned.Indices.AsSpan()))
            && MemoryMarshal.AsBytes(owned.TangentData).SequenceEqual(MemoryMarshal.AsBytes(mesh.TangentData))
            && owned.SameVertexStreams(mesh);
        if (same) passComparedBytes += vertices.Length + (long)indices.Length + mesh.VertexStreamBytes;
        return same;
    }

    private RenderSceneBuilder DeclareTexture(string id, Texture2DAsset texture)
    {
        BeginEdit(RenderSceneElementKind.Texture, id); Id(id); ArgumentNullException.ThrowIfNull(texture);
        if (!textures.TryGetValue(id, out var owned)) { AddTextureCore(id, texture); DeclareOnce(RenderSceneElementKind.Texture, id); passAdded++; return this; }
        if (!PreviouslyDeclared(RenderSceneElementKind.Texture, id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        DeclareOnce(RenderSceneElementKind.Texture, id);
        if (ReferenceEquals(owned, texture) || owned.ContentSha256 == texture.ContentSha256) { passReused++; return this; }
        SetTexture(id, texture); passReplaced++; return this;
    }

    private RenderSceneBuilder DeclareMaterial(ForwardMaterial material, string? textureId, bool generatedIdentity)
    {
        BeginEdit(RenderSceneElementKind.Material, material?.Id); ArgumentNullException.ThrowIfNull(material); Id(material.Id);
        if (!materials.ContainsKey(material.Id))
        {
            RegisterMaterialCore(material, textureId, generatedIdentity);
            DeclareOnce(RenderSceneElementKind.Material, material.Id); declaredMaterials[material.Id] = materials[material.Id]; passAdded++; return this;
        }
        if (!PreviouslyDeclared(RenderSceneElementKind.Material, material.Id) || !declaredMaterials.TryGetValue(material.Id, out var declared))
            throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        DeclareOnce(RenderSceneElementKind.Material, material.Id);
        if (declared.TextureId == textureId && declared.GeneratedIdentity == generatedIdentity && SameMaterial(declared.Material, material)) { passReused++; return this; }
        if (textureId is not null) Id(textureId);
        if (textureId is not null && material.BaseTexture is not null) throw new RenderContractException("SCENE_BUILDER_TEXTURE_AMBIGUOUS");
        material.Validate();
        ValidateRegistrationBudget(checked(material.StandardTextureBytes+(material.ProgramBinding?.Textures.Values.Sum(t=>(long)t.LogicalBytes)??0)+(material.ProgramBinding?.Cubes.Values.Sum(t=>(long)t.LogicalBytes)??0)));
        var entry = new MaterialEntry(CopyMaterial(material), textureId, generatedIdentity);
        materials[material.Id] = entry; declaredMaterials[material.Id] = entry;
        Changed(RenderSceneChangeImpact.Values | RenderSceneChangeImpact.Resources); passReplaced++; return this;
    }

    private static bool SameMaterial(ForwardMaterial owned, ForwardMaterial material)
    {
        if (!owned.BaseColorSrgbRgba.AsSpan().SequenceEqual(material.BaseColorSrgbRgba)) return false;
        if (!SameTexture(owned.BaseTexture, material.BaseTexture) || !SameBinding(owned.ProgramBinding, material.ProgramBinding)) return false;
        return owned with { BaseColorSrgbRgba = material.BaseColorSrgbRgba, BaseTexture = material.BaseTexture, ProgramBinding = material.ProgramBinding } == material
            && Bits(owned.BaseColorLinear, material.BaseColorLinear) && Bits(owned.Metallic, material.Metallic) && Bits(owned.Roughness, material.Roughness);
    }
    private static bool SameTexture(Texture2DAsset? a, Texture2DAsset? b) => ReferenceEquals(a, b) || a is not null && b is not null && a.ContentSha256 == b.ContentSha256;
    private static bool SameBinding(MaterialProgramBinding? a, MaterialProgramBinding? b)
        => ReferenceEquals(a, b) || a is not null && b is not null && a.ProgramId == b.ProgramId && a.ContentSha256 == b.ContentSha256 && Equals(a.DeviceBudget, b.DeviceBudget);
    private static bool Bits<T>(T a, T b) where T : unmanaged
        => MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a, 1)).SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b, 1)));

    private RenderSceneBuilder DeclareProgram(string materialId, MaterialProgramBinding binding)
    {
        BeginEdit(RenderSceneElementKind.Material, materialId); ArgumentNullException.ThrowIfNull(binding); Id(materialId);
        if (!materials.TryGetValue(materialId, out var entry)) throw new RenderContractException("SCENE_BUILDER_MATERIAL_MISSING");
        if (!boundNow!.Add(materialId)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID",
            $"Material '{materialId}' was bound to a Material Program twice in one Scene declaration.");
        if (SameBinding(entry.Material.ProgramBinding, binding)) return this;
        materials[materialId] = entry with { Material = entry.Material with { ProgramBinding = binding } };
        Changed(RenderSceneChangeImpact.Resources); return this;
    }

    private RenderSceneBuilder DeclareCamera(string id, ForwardCamera camera)
    {
        BeginEdit(RenderSceneElementKind.Camera, id); Id(id); ArgumentNullException.ThrowIfNull(camera);
        if (!cameras.TryGetValue(id, out var owned)) { AddCameraCore(id, camera); DeclareOnce(RenderSceneElementKind.Camera, id); passAdded++; return this; }
        if (!PreviouslyDeclared(RenderSceneElementKind.Camera, id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        DeclareOnce(RenderSceneElementKind.Camera, id);
        if (owned == camera) { passReused++; return this; }
        SetCamera(id, camera); passReplaced++; return this;
    }

    private RenderSceneBuilder DeclareLight(string id, RenderDirectionalLight light)
    {
        BeginEdit(RenderSceneElementKind.DirectionalLight, id); Id(id); ArgumentNullException.ThrowIfNull(light);
        if (!lights.TryGetValue(id, out var owned)) { AddDirectionalLightCore(id, light); DeclareOnce(RenderSceneElementKind.DirectionalLight, id); passAdded++; return this; }
        if (!PreviouslyDeclared(RenderSceneElementKind.DirectionalLight, id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        DeclareOnce(RenderSceneElementKind.DirectionalLight, id);
        if (owned == light) { passReused++; return this; }
        SetDirectionalLight(id, light); passReplaced++; return this;
    }

    private RenderSceneBuilder DeclareInstance(string id, string meshId, string materialId, Matrix4x4 world, uint objectId, bool castShadow,
        Vector3? color = null, ForwardInstanceAttribute[]? attributes = null, bool batch = false, float renderOrder = 0,
        bool receiveShadow = true, bool disableFrustumCulling = false, TransparentInstanceBatch? transparentBatch = null)
    {
        CheckEditScope();
        Id(id); Id(meshId); Id(materialId);
        bool existed = instances.TryGetValue(id, out var owned);
        // The builder owns this value. Its exact bits carry the registration's transform check.
        bool sameWorld = existed && Bits(owned!.World, world);
        if (!sameWorld) Transform(world, id, objectId);
        ValidateRenderOrder(id, renderOrder);
        if (objectId == 0) throw new RenderContractException("SCENE_BUILDER_OBJECT_ID", $"instance={id}; objectId=0; reason=zero; allowed=nonzero unique uint. Use typed PrimitiveScene.Bind for assigned ids.");
        if (existed && !PreviouslyDeclared(RenderSceneElementKind.Instance, id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        DeclareOnce(RenderSceneElementKind.Instance, id);
        if (!declaredObjectIds!.Add(objectId)) throw new RenderContractException("SCENE_BUILDER_OBJECT_ID",
            $"instance={id}; objectId={objectId}; reason=duplicate; existingInstance={instances.FirstOrDefault(p => p.Key != id && p.Value.ObjectId == objectId && (declaredNow!.Contains((RenderSceneElementKind.Instance, p.Key)) || !PreviouslyDeclared(RenderSceneElementKind.Instance, p.Key))).Key ?? "declared earlier in this declaration"}. Use distinct ids or a nonoverlapping PrimitiveScene.Bind range.");
        InstanceEntry Entry() => new(meshId, materialId, world, objectId, castShadow, color,
            attributes is null ? null : Array.AsReadOnly(attributes), batch, renderOrder, receiveShadow, disableFrustumCulling, transparentBatch);
        if (!existed)
        {
            BeginEdit(RenderSceneElementKind.Instance, id);
            Capacity(instances.Count, 4096); instances.Add(id, Entry()); Register(RenderSceneElementKind.Instance, id);
            Changed(RenderSceneChangeImpact.Topology); passAdded++; return this;
        }
        if (owned!.MeshId == meshId && owned.MaterialId == materialId && owned.ObjectId == objectId && owned.CastShadow == castShadow &&
            owned.RenderOrder == renderOrder && owned.ReceiveShadow == receiveShadow && owned.DisableFrustumCulling == disableFrustumCulling
            && owned.TransparentBatch == transparentBatch && sameWorld && SameInstanceValues(owned, color, attributes, batch))
        { passReused++; return this; }
        BeginEdit(RenderSceneElementKind.Instance, id);
        instances[id] = Entry(); if (owned.MeshId != meshId) vertexValidationReceipts.Remove(id);
        Changed(owned.MeshId != meshId || owned.MaterialId != materialId || owned.ObjectId != objectId ? RenderSceneChangeImpact.Topology : RenderSceneChangeImpact.Values);
        passReplaced++; return this;
    }

    private RenderSceneBuilder DeclareUi(UiQuad quad)
    {
        if (uiOutsideDeclaration) throw new RenderContractException("SCENE_BUILDER_DECLARATION_UI_MIXED",
            "This builder has UI quads added outside a Scene declaration. Declare all UI quads in Declare, or add them outside it, not both.");
        ArgumentNullException.ThrowIfNull(quad); Capacity(declaredUi!.Count, 512); ValidateUiQuad(quad);
        declaredUi.Add(quad); return this;
    }

    private void FinishDeclaration()
    {
        // Instances first so that removed resources are no longer referenced.
        foreach (var id in Undeclared(RenderSceneElementKind.RetainedInstances)) { RemoveRetainedInstances(id); passRemoved++; }
        foreach (var id in Undeclared(RenderSceneElementKind.Instance)) { RemoveInstance(id); passRemoved++; }
        if ((editImpact & RenderSceneChangeImpact.Topology) != 0)
            objectIds = new(instances.Values.Select(i => i.ObjectId));
        foreach (var id in Undeclared(RenderSceneElementKind.Material)) { RemoveMaterial(id); declaredMaterials.Remove(id); passRemoved++; }
        foreach (var id in declaredMaterials.Keys.Where(id => declaredNow!.Contains((RenderSceneElementKind.Material, id)) && !boundNow!.Contains(id)).ToArray())
        {
            var declared = declaredMaterials[id];
            if (!SameBinding(materials[id].Material.ProgramBinding, declared.Material.ProgramBinding))
            { BeginEdit(RenderSceneElementKind.Material, id); materials[id] = declared; Changed(RenderSceneChangeImpact.Resources); }
        }
        foreach (var id in Undeclared(RenderSceneElementKind.Texture)) { RemoveTexture(id); passRemoved++; }
        foreach (var id in Undeclared(RenderSceneElementKind.Geometry)) { RemoveGeometry(id); passRemoved++; }
        foreach (var id in Undeclared(RenderSceneElementKind.Camera)) { RemoveCamera(id); passRemoved++; }
        foreach (var id in Undeclared(RenderSceneElementKind.DirectionalLight)) { RemoveDirectionalLight(id); passRemoved++; }
        if (!uiOutsideDeclaration && (declaredUi!.Count != 0 || declarationOwnsUi) && !ui.SequenceEqual(declaredUi))
        { BeginEdit(null, "ui"); ui = declaredUi; Changed(RenderSceneChangeImpact.Topology); }
        if (!uiOutsideDeclaration) declarationOwnsUi = ui.Count != 0;
        ValidateRetainedSets();
        declaring = false;
    }

    private string[] Undeclared(RenderSceneElementKind kind)
    {
        // Every accepted key already belonged to the previous declaration when no keys were added.
        if (passAdded == 0 && declaredNow!.Count == declarationOwned.Count) return [];
        return declarationOwned.Where(e => e.Kind == kind && !declaredNow!.Contains(e) && generations.ContainsKey(e))
            .Select(e => e.Id).Order(StringComparer.Ordinal).ToArray();
    }
}
