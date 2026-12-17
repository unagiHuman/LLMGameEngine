using System.Numerics;

namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    private sealed class SceneOwner { internal long NextGeneration; internal readonly string MotionId=Guid.NewGuid().ToString("N"); }
    private SceneOwner owner = new();
    private Dictionary<(RenderSceneElementKind Kind, string Id), long> generations = [];
    private HashSet<string> editSubjects = new(StringComparer.Ordinal);
    private RenderSceneChange? lastChange;
    private RenderSceneChangeImpact editImpact;
    private bool transactionActive, staged, stagingClosed;
    private string? diagnosticSubject, diagnosticExpected, diagnosticActual;
    private string[] diagnosticPath = [];

    /// <summary>Accepted CPU edit revision, independent of Simulation, GPU submissions and Pipeline Session revisions.</summary>
    public long Revision { get; private set; }
    public RenderSceneChange? LastChange => lastChange is not null ? lastChange with { Subjects = lastChange.Subjects.ToArray() } :
        DescribePresentationChange();


    public RenderGeometryHandle CreateGeometry(ForwardMesh geometry) { AddMesh(geometry); return GetGeometry(geometry.Id); }
    public RenderTextureHandle CreateTexture(string id, Texture2DAsset texture) { AddTexture(id, texture); return GetTexture(id); }
    public RenderMaterialHandle CreateMaterial(ForwardMaterial material, RenderTextureHandle? texture = null)
    { if (texture is not null) ValidateHandle(texture); AddMaterial(material, texture?.Id); return GetMaterial(material.Id); }
    public RenderMaterialHandle CreateOpaqueMaterial(string id, Vector4 colorLinear, float metallic = 0, float roughness = .5f,
        RenderTextureHandle? texture = null, string sourceSymbol = "RenderSceneBuilder.CreateOpaqueMaterial")
    { if (texture is not null) ValidateHandle(texture); AddOpaqueMaterial(id, colorLinear, metallic, roughness, texture?.Id, sourceSymbol); return GetMaterial(id); }
    public RenderCameraHandle CreateCamera(string id, ForwardCamera camera) { AddCamera(id, camera); return GetCamera(id); }
    public RenderDirectionalLightHandle CreateDirectionalLight(string id, RenderDirectionalLight light)
    { AddDirectionalLight(id, light); return GetDirectionalLight(id); }
    public RenderInstanceHandle CreateInstance(string id, RenderGeometryHandle geometry, RenderMaterialHandle material,
        Matrix4x4 world, uint objectId, bool castShadow = true)
    { ValidateHandle(geometry); ValidateHandle(material); AddInstance(id, geometry.Id, material.Id, world, objectId, castShadow); return GetInstance(id); }

    public RenderGeometryHandle GetGeometry(string id) => new(owner, id, Generation(RenderSceneElementKind.Geometry, id));
    public RenderMaterialHandle GetMaterial(string id) => new(owner, id, Generation(RenderSceneElementKind.Material, id));
    public RenderTextureHandle GetTexture(string id) => new(owner, id, Generation(RenderSceneElementKind.Texture, id));
    public RenderCameraHandle GetCamera(string id) => new(owner, id, Generation(RenderSceneElementKind.Camera, id));
    public RenderDirectionalLightHandle GetDirectionalLight(string id) => new(owner, id, Generation(RenderSceneElementKind.DirectionalLight, id));
    public RenderInstanceHandle GetInstance(string id) => new(owner, id, Generation(RenderSceneElementKind.Instance, id));

    public RenderSceneBuilder SetTransform(RenderInstanceHandle instance, Matrix4x4 world)
    { ValidateHandle(instance); return SetTransform(instance.Id, world); }
    public RenderSceneBuilder SetCamera(RenderCameraHandle camera, ForwardCamera value)
    { ValidateHandle(camera); return SetCamera(camera.Id, value); }
    public RenderSceneBuilder SetDirectionalLight(RenderDirectionalLightHandle light, RenderDirectionalLight value)
    { ValidateHandle(light); return SetDirectionalLight(light.Id, value); }
    public RenderSceneBuilder SetDirectionalLight(string id, RenderDirectionalLight value)
    {
        BeginEdit(RenderSceneElementKind.DirectionalLight, id); Id(id); ArgumentNullException.ThrowIfNull(value); value.Validate();
        var previous = Find(lights, id, "directional light");
        if (retainedFrame is not null && previous == value) return this;
        if (ValidatesRetainedCandidate) return ApplyRetainedEdit(candidate => candidate.SetDirectionalLight(id, value));
        lights[id] = value; Changed(RenderSceneChangeImpact.Values); return this;
    }

    /// <summary>Replace the owned geometry at this registration. Existing instances keep their named reference.</summary>
    public RenderSceneBuilder SetGeometry(RenderGeometryHandle geometry, ForwardMesh value)
    { ValidateHandle(geometry); return SetGeometry(geometry.Id, value); }

    /// <summary>Set a pose of the registered GPU binding without replacing the bind-pose streams.</summary>
    public RenderSceneBuilder SetGpuSkinningPose(RenderGeometryHandle geometry, RenderGpuSkinning pose)
    {
        ValidateHandle(geometry);
        ArgumentNullException.ThrowIfNull(pose);
        BeginEdit(RenderSceneElementKind.Geometry, geometry.Id, valueEdit: true);
        var mesh = FindDeformationMesh(geometry.Id);
        if (mesh.GpuSkinning is not { } original || !original.SameBinding(pose))
            throw new RenderContractException("GPU_SKIN_MESH_BINDING");
        var updated = mesh with { GpuSkinning = pose };
        ConservativeMeshProof.Attach(updated, deviceBudget);
        meshes[geometry.Id] = updated;
        meshValidationReceipts.Remove(mesh);
        Changed(RenderSceneChangeImpact.Values);
        return this;
    }
    /// <summary>Set weights of the registered GPU morph binding without replacing its deltas.</summary>
    public RenderSceneBuilder SetGpuMorphWeights(RenderGeometryHandle geometry, RenderGpuMorph morph)
    {
        ValidateHandle(geometry);
        ArgumentNullException.ThrowIfNull(morph);
        BeginEdit(RenderSceneElementKind.Geometry, geometry.Id, valueEdit: true);
        var mesh = FindDeformationMesh(geometry.Id);
        if (mesh.GpuMorph is not { } original || !original.SameBinding(morph))
            throw new RenderContractException("GPU_MORPH_MESH_BINDING");
        var updated = mesh with { GpuMorph = morph };
        ConservativeMeshProof.Attach(updated, deviceBudget);
        meshes[geometry.Id] = updated;
        meshValidationReceipts.Remove(mesh);
        Changed(RenderSceneChangeImpact.Values);
        return this;
    }

    private ForwardMesh FindDeformationMesh(string id) =>
        batchValueSource is { } source && !meshes.ContainsKey(id)
            ? Find(source.meshes, id, "mesh") : Find(meshes, id, "mesh");

    public RenderSceneBuilder SetGeometry(string id, ForwardMesh value)
        => SetGeometryCore(id, value, retained: false);

    private RenderSceneBuilder SetGeometryCore(string id, ForwardMesh value, bool retained)
    {
        if (ValidatesRetainedCandidate && (retainedFrame is not { CanPatch: true } || retainedChanges?.Count != 0))
            return ApplyRetainedEdit(candidate => candidate.SetGeometryCore(id, value, retained));
        BeginEdit(RenderSceneElementKind.Geometry, id); Id(id); ArgumentNullException.ThrowIfNull(value); value.Validate(deviceBudget);
        RequireMatchingId(id, value.Id); var previous=Find(meshes, id, "mesh");
        // The replacement is checked against the same budget as AddMesh, counting only the size change.
        ValidateRegistrationBudget(checked(value.LogicalBytes - previous.LogicalBytes));
        var copy = retained ? value with { } : CopyMesh(value);
        ConservativeMeshProof.Attach(copy, deviceBudget);
        ValidateRetainedGeometry(id, copy);
        meshes[id] = copy; InvalidateVertexReceipts(previous); meshValidationReceipts.Remove(previous); Changed(RenderSceneChangeImpact.Resources); return this;
    }

    public RenderSceneBuilder SetInstanceGeometry(RenderInstanceHandle instance, RenderGeometryHandle geometry)
    { ValidateHandle(instance); ValidateHandle(geometry); return SetInstanceGeometry(instance.Id, geometry.Id); }
    public RenderSceneBuilder SetInstanceGeometry(string instanceId, string geometryId)
    {
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.SetInstanceGeometry(instanceId, geometryId));
        BeginEdit(RenderSceneElementKind.Instance, instanceId); Id(instanceId); Id(geometryId);
        var instance = Find(instances, instanceId, "instance"); _ = Find(meshes, geometryId, "mesh");
        instances[instanceId] = instance with { MeshId = geometryId }; if(instance.MeshId!=geometryId)vertexValidationReceipts.Remove(instanceId); Changed(RenderSceneChangeImpact.Topology); return this;
    }
    public RenderSceneBuilder SetInstanceMaterial(RenderInstanceHandle instance, RenderMaterialHandle material)
    { ValidateHandle(instance); ValidateHandle(material); return SetInstanceMaterial(instance.Id, material.Id); }
    public RenderSceneBuilder SetInstanceMaterial(string instanceId, string materialId)
    {
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.SetInstanceMaterial(instanceId, materialId));
        BeginEdit(RenderSceneElementKind.Instance, instanceId); Id(instanceId); Id(materialId);
        var instance = Find(instances, instanceId, "instance"); _ = Find(materials, materialId, "material");
        instances[instanceId] = instance with { MaterialId = materialId }; Changed(RenderSceneChangeImpact.Topology); return this;
    }
    public RenderSceneBuilder SetCastShadow(RenderInstanceHandle instance, bool castShadow)
    { ValidateHandle(instance); return SetCastShadow(instance.Id, castShadow); }
    public RenderSceneBuilder SetCastShadow(string id, bool castShadow)
    {
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.SetCastShadow(id, castShadow));
        BeginEdit(RenderSceneElementKind.Instance, id); Id(id); var instance = Find(instances, id, "instance");
        if (retainedFrame is not null && instance.CastShadow == castShadow) return this;
        instances[id] = instance with { CastShadow = castShadow }; Changed(RenderSceneChangeImpact.Values); return this;
    }

    /// <summary>Change shared opaque values. All instances using this material observe the new values in the next frame.</summary>
    public RenderSceneBuilder SetMaterialValues(RenderMaterialHandle material, Vector4 colorLinear, float metallic, float roughness)
    { ValidateHandle(material); return SetMaterialValues(material.Id, colorLinear, metallic, roughness); }
    public RenderSceneBuilder SetMaterialValues(string id, Vector4 colorLinear, float metallic, float roughness)
    {
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.SetMaterialValues(id, colorLinear, metallic, roughness));
        BeginEdit(RenderSceneElementKind.Material, id); Id(id); var entry = Find(materials, id, "material");
        var value = entry.Material with { BaseColorLinear = colorLinear, Metallic = metallic, Roughness = roughness }; value.Validate();
        materials[id] = entry with { Material = value, GeneratedIdentity = true }; Changed(RenderSceneChangeImpact.Values); return this;
    }
    public RenderSceneBuilder SetMaterialColor(RenderMaterialHandle material, Vector4 colorLinear)
    { ValidateHandle(material); var value = Find(materials, material.Id, "material").Material; return SetMaterialValues(material.Id, colorLinear, value.Metallic, value.Roughness); }
    public RenderSceneBuilder SetMaterialMetallic(RenderMaterialHandle material, float metallic)
    { ValidateHandle(material); var value = Find(materials, material.Id, "material").Material; return SetMaterialValues(material.Id, value.BaseColorLinear, metallic, value.Roughness); }
    public RenderSceneBuilder SetMaterialRoughness(RenderMaterialHandle material, float roughness)
    { ValidateHandle(material); var value = Find(materials, material.Id, "material").Material; return SetMaterialValues(material.Id, value.BaseColorLinear, value.Metallic, roughness); }
    public RenderSceneBuilder SetMaterial(RenderMaterialHandle material, ForwardMaterial value)
    { ValidateHandle(material); return SetMaterial(material.Id, value); }
    public RenderSceneBuilder SetMaterial(string id, ForwardMaterial value)
    {
        if (ValidatesRetainedCandidate) return ApplyRetainedEdit(candidate => candidate.SetMaterial(id, value));
        BeginEdit(RenderSceneElementKind.Material, id); Id(id); ArgumentNullException.ThrowIfNull(value); value.Validate();
        RequireMatchingId(id, value.Id); var entry = Find(materials, id, "material");
        if (entry.TextureId is not null && value.BaseTexture is not null) throw new RenderContractException("SCENE_BUILDER_TEXTURE_AMBIGUOUS");
        ValidateRegistrationBudget(value.StandardTextureBytes - entry.Material.StandardTextureBytes);
        var copy = CopyMaterial(value); materials[id] = entry with { Material = copy, GeneratedIdentity = false };
        Changed(RenderSceneChangeImpact.Values | RenderSceneChangeImpact.Resources); return this;
    }
    public RenderSceneBuilder BindMaterialProgram(RenderMaterialHandle material, MaterialProgramBinding binding)
    { ValidateHandle(material); return BindMaterialProgram(material.Id, binding); }

    /// <summary>Update all current parameters with exactly the existing names and shapes. Shader signature validation remains a renderer contract.</summary>
    public RenderSceneBuilder SetMaterialUniforms(RenderMaterialHandle material, IReadOnlyDictionary<string, float[]> values)
    { ValidateHandle(material); return SetMaterialUniforms(material.Id, values); }
    public RenderSceneBuilder SetMaterialUniforms(string id, IReadOnlyDictionary<string, float[]> values)
    {
        BeginEdit(RenderSceneElementKind.Material, id); Id(id); ArgumentNullException.ThrowIfNull(values);
        var entry = Find(materials, id, "material"); var binding = entry.Material.ProgramBinding ?? throw new RenderContractException("SCENE_BUILDER_PROGRAM_MISSING");
        var current = binding.Uniforms;
        if (current.Count != values.Count || current.Any(p => !values.TryGetValue(p.Key, out var value) || value is null || value.Length != p.Value.Length))
        { diagnosticExpected = "Existing uniform names and component counts"; diagnosticActual = "Uniform declaration differs"; throw new RenderContractException("SCENE_BUILDER_UNIFORM_SHAPE"); }
        var updated = binding.WithUniforms(values); materials[id] = entry with { Material = entry.Material with { ProgramBinding = updated } };
        Changed(RenderSceneChangeImpact.Values); return this;
    }
    public RenderSceneBuilder SetMaterialUniform(RenderMaterialHandle material, string name, float value) => SetMaterialUniformCore(material, name, [value]);
    public RenderSceneBuilder SetMaterialUniform(RenderMaterialHandle material, string name, Vector2 value) => SetMaterialUniformCore(material, name, [value.X, value.Y]);
    public RenderSceneBuilder SetMaterialUniform(RenderMaterialHandle material, string name, Vector3 value) => SetMaterialUniformCore(material, name, [value.X, value.Y, value.Z]);
    public RenderSceneBuilder SetMaterialUniform(RenderMaterialHandle material, string name, Vector4 value) => SetMaterialUniformCore(material, name, [value.X, value.Y, value.Z, value.W]);
    private RenderSceneBuilder SetMaterialUniformCore(RenderMaterialHandle material, string name, float[] value)
    {
        ValidateHandle(material); BeginEdit(RenderSceneElementKind.Material, material.Id); Id(name);
        diagnosticPath = [diagnosticSubject!, "uniform:" + name];
        var binding = Find(materials, material.Id, "material").Material.ProgramBinding ?? throw new RenderContractException("SCENE_BUILDER_PROGRAM_MISSING");
        var values = binding.Uniforms.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (!values.TryGetValue(name, out var existing))
        { diagnosticPath = [diagnosticSubject!, "uniform:" + name]; throw new RenderContractException("SCENE_BUILDER_UNIFORM_MISSING"); }
        if (existing.Length != value.Length)
        { diagnosticExpected = existing.Length.ToString(System.Globalization.CultureInfo.InvariantCulture); diagnosticActual = value.Length.ToString(System.Globalization.CultureInfo.InvariantCulture); diagnosticPath = [diagnosticSubject!, "uniform:" + name]; throw new RenderContractException("SCENE_BUILDER_UNIFORM_SHAPE"); }
        values[name] = value; var updated = binding.WithUniforms(values); var entry = Find(materials, material.Id, "material");
        materials[material.Id] = entry with { Material = entry.Material with { ProgramBinding = updated } };
        Changed(RenderSceneChangeImpact.Values); return this;
    }

    /// <summary>Bind a registered sRGB base map. Null resets the base map to an owned opaque white texel.</summary>
    public RenderSceneBuilder SetMaterialTexture(RenderMaterialHandle material, RenderTextureHandle? texture)
    { ValidateHandle(material); if (texture is not null) ValidateHandle(texture); return SetMaterialTexture(material.Id, texture?.Id); }
    public RenderSceneBuilder SetMaterialTexture(string id, string? textureId)
    {
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.SetMaterialTexture(id, textureId));
        BeginEdit(RenderSceneElementKind.Material, id); Id(id); var entry = Find(materials, id, "material");
        if (textureId is not null) { Id(textureId); _ = Find(textures, textureId, "texture"); }
        var value = entry.Material with { BaseTexture = null, BaseColorSrgbRgba = [255, 255, 255, 255], ImportTextureSha256 = null };
        materials[id] = entry with { Material = value, TextureId = textureId, GeneratedIdentity = true };
        Changed(RenderSceneChangeImpact.Resources); return this;
    }
    public RenderSceneBuilder SetTexture(RenderTextureHandle texture, Texture2DAsset value)
    { ValidateHandle(texture); return SetTexture(texture.Id, value); }
    public RenderSceneBuilder SetTexture(string id, Texture2DAsset value)
    {
        if (ValidatesRetainedCandidate) return ApplyRetainedEdit(candidate => candidate.SetTexture(id, value));
        BeginEdit(RenderSceneElementKind.Texture, id); Id(id); ArgumentNullException.ThrowIfNull(value);
        if (value.ColorSpace != TextureColorSpace.Srgb) throw new RenderContractException("SCENE_BUILDER_TEXTURE_UNSUPPORTED");
        _ = Find(textures, id, "texture"); textures[id] = value; Changed(RenderSceneChangeImpact.Resources); return this;
    }
    public RenderSceneBuilder SetMaterialProgramTexture(RenderMaterialHandle material, string name, Texture2DAsset texture)
    {
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.SetMaterialProgramTexture(material, name, texture));
        ValidateHandle(material); BeginEdit(RenderSceneElementKind.Material, material.Id); Id(name); ArgumentNullException.ThrowIfNull(texture);
        var entry = Find(materials, material.Id, "material"); var binding = entry.Material.ProgramBinding ?? throw new RenderContractException("SCENE_BUILDER_PROGRAM_MISSING");
        var values = binding.Textures.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (!values.ContainsKey(name)) { diagnosticPath = [diagnosticSubject!, "texture:" + name]; throw new RenderContractException("SCENE_BUILDER_TEXTURE_BINDING_MISSING"); }
        values[name] = texture; var updated = new MaterialProgramBinding(binding.ProgramId, binding.Uniforms, values,binding.Lighting,binding.Cubes,binding.Shadows,binding.Fields,binding.DeviceBudget);
        materials[material.Id] = entry with { Material = entry.Material with { ProgramBinding = updated }, GeneratedIdentity = true };
        Changed(RenderSceneChangeImpact.Resources); return this;
    }

    public RenderSceneBuilder Remove(RenderGeometryHandle geometry) { ValidateHandle(geometry); return RemoveGeometry(geometry.Id); }
    public RenderSceneBuilder Remove(RenderMaterialHandle material) { ValidateHandle(material); return RemoveMaterial(material.Id); }
    public RenderSceneBuilder Remove(RenderTextureHandle texture) { ValidateHandle(texture); return RemoveTexture(texture.Id); }
    public RenderSceneBuilder Remove(RenderCameraHandle camera) { ValidateHandle(camera); return RemoveCamera(camera.Id); }
    public RenderSceneBuilder Remove(RenderDirectionalLightHandle light) { ValidateHandle(light); return RemoveDirectionalLight(light.Id); }
    public RenderSceneBuilder Remove(RenderInstanceHandle instance) { ValidateHandle(instance); return RemoveInstance(instance.Id); }
    public RenderSceneBuilder RemoveGeometry(string id)
    { BeginEdit(RenderSceneElementKind.Geometry, id); Id(id); var previous=Find(meshes, id, "mesh"); Referenced(instances.Where(p => p.Value.MeshId == id).Select(p => "Instance:" + p.Key).Concat(retainedSets.Values.Where(e => e.Set.MeshId == id).Select(e => "RetainedInstances:" + e.Set.Id))); meshes.Remove(id); InvalidateVertexReceipts(previous); meshValidationReceipts.Remove(previous); Unregister(RenderSceneElementKind.Geometry, id); return this; }
    public RenderSceneBuilder RemoveMaterial(string id)
    { BeginEdit(RenderSceneElementKind.Material, id); Id(id); _ = Find(materials, id, "material"); Referenced(instances.Where(p => p.Value.MaterialId == id).Select(p => "Instance:" + p.Key).Concat(retainedSets.Values.Where(e => e.Set.MaterialId == id).Select(e => "RetainedInstances:" + e.Set.Id))); materials.Remove(id); Unregister(RenderSceneElementKind.Material, id); return this; }
    public RenderSceneBuilder RemoveTexture(string id)
    { BeginEdit(RenderSceneElementKind.Texture, id); Id(id); _ = Find(textures, id, "texture"); Referenced(materials.Where(p => p.Value.TextureId == id).Select(p => "Material:" + p.Key)); textures.Remove(id); Unregister(RenderSceneElementKind.Texture, id); return this; }
    public RenderSceneBuilder RemoveCamera(string id)
    { BeginEdit(RenderSceneElementKind.Camera, id); Id(id); _ = Find(cameras, id, "camera"); cameras.Remove(id); Unregister(RenderSceneElementKind.Camera, id); return this; }
    public RenderSceneBuilder RemoveDirectionalLight(string id)
    { BeginEdit(RenderSceneElementKind.DirectionalLight, id); Id(id); _ = Find(lights, id, "directional light"); lights.Remove(id); Unregister(RenderSceneElementKind.DirectionalLight, id); return this; }
    public RenderSceneBuilder RemoveInstance(string id)
    {
        if (ValidatesRetainedCandidate) return ApplyRetainedEdit(candidate => candidate.RemoveInstance(id));
        BeginEdit(RenderSceneElementKind.Instance, id); Id(id); var instance = Find(instances, id, "instance");
        instances.Remove(id); objectIds.Remove(instance.ObjectId); vertexValidationReceipts.Remove(id);
        Unregister(RenderSceneElementKind.Instance, id); return this;
    }

    public RenderSceneFrame BuildFrame(ForwardBinding binding, RenderCameraHandle camera, RenderDirectionalLightHandle? light = null,
        string profile = "Desktop", bool shadowEnabled = true, bool instanced = true)
    { ValidateHandle(camera); if (light is not null) ValidateHandle(light); return BuildFrame(binding, camera.Id, light?.Id, profile, shadowEnabled, instanced); }

    /// <summary>
    /// Apply CPU Scene edits atomically at an expected revision. The callback must edit only its supplied
    /// staging builder; arbitrary external side effects are outside this transaction. Failed registrations
    /// consume generations so a leaked failed-candidate handle can never become valid later. No GPU work,
    /// Shader Cook or full-frame validation is implied; BuildFrame and candidate validation remain explicit.
    /// </summary>
    public RenderSceneEditResult TryEdit(long expectedRevision, Action<RenderSceneBuilder> edit)
        => TryEdit(expectedRevision, edit, batchValuesOnly: false);

    internal RenderSceneEditResult TryEdit(long expectedRevision, Action<RenderSceneBuilder> edit, bool batchValuesOnly)
    {
        ReleasePresentationRows();
        ArgumentNullException.ThrowIfNull(edit);
        if (transactionActive || staged) return EditFailure("SCENE_BUILDER_EDIT_REENTRANT", "Scene transactions cannot be nested.", expectedRevision);
        if (expectedRevision != Revision) return EditFailure("SCENE_BUILDER_REVISION_CONFLICT", "Expected Scene revision does not match.", expectedRevision);
        // Three has established that registration identities and the layout are stable.
        // Read through to the owner, staging only changed rows and deformation bindings.
        bool sparse = batchValuesOnly && !verifyRetainedFrame && retainedSets.Count == 0 &&
            retainedFrame is { CanPatch: true } && retainedChanges is { Count: 0 };
        var scratch = sparse ? batchScratch ??= new() : null;
        // Only the private Three value editor can enter this branch. Never recycle a
        // builder passed to a public callback, which the caller may retain after the edit.
        RenderSceneBuilder candidate;
        if (scratch is null) candidate = CloneForEdit();
        else
        {
            candidate = scratch.Candidate ??= new RenderSceneBuilder(legacyBuilderValidation, deviceBudget)
            {
                owner = owner, staged = true, batchScratch = scratch, retainedChanges = scratch.Changes,
                editSubjects = scratch.Subjects, batchValueSource = this
            };
            candidate.Revision = Revision;
            candidate.retainedFrame = retainedFrame;
            candidate.stagingClosed = false;
            candidate.editImpact = RenderSceneChangeImpact.None;
        }
        transactionActive = true;
        try
        {
            edit(candidate);
            candidate.ValidateRetainedSets();
            if (candidate.editSubjects.Count == 0) return new(true, Revision, null, []);
            long previous = Revision; long nextRevision = checked(previous + 1);
            var subjects = candidate.editSubjects.ToArray();
            Array.Sort(subjects, StringComparer.Ordinal);
            var publishedChange = new RenderSceneChange(previous, nextRevision, candidate.editImpact, subjects, false);
            ValidateRetainedCandidate(candidate, nextRevision);
            var result = new RenderSceneEditResult(true, nextRevision, publishedChange with { Subjects = publishedChange.Subjects.ToArray() }, []);
            if (sparse)
            {
                foreach (var (id, mesh) in candidate.meshes)
                {
                    meshValidationReceipts.Remove(meshes[id]);
                    meshes[id] = mesh;
                }
                foreach (var (id, entry) in scratch!.Entries) instances[id] = entry;
                retainedFrame = candidate.retainedFrame;
                Revision = nextRevision;
                lastChange = publishedChange;
                return result;
            }
            meshes = candidate.meshes; materials = candidate.materials; textures = candidate.textures; cameras = candidate.cameras;
            lights = candidate.lights; instances = candidate.instances; objectIds = candidate.objectIds; ui = candidate.ui; generations = candidate.generations;
            retainedSets = candidate.retainedSets;
            meshValidationReceipts=candidate.meshValidationReceipts;meshScans=candidate.meshScans;meshScanReuses=candidate.meshScanReuses;
            vertexValidationReceipts=candidate.vertexValidationReceipts;vertexScans=candidate.vertexScans;vertexScanReuses=candidate.vertexScanReuses;
            cameraHeadroomReuses=candidate.cameraHeadroomReuses;cameraHeadroomFallbacks=candidate.cameraHeadroomFallbacks;
            declarationOwned=candidate.declarationOwned;declaredMaterials=candidate.declaredMaterials;
            declarationOwnsUi=candidate.declarationOwnsUi;uiOutsideDeclaration=candidate.uiOutsideDeclaration;
            CopyClipping(candidate);
            retainedFrame = candidate.retainedFrame; retainedChanges = candidate.retainedChanges;
            Revision = nextRevision;
            lastChange = publishedChange;
            return result;
        }
        catch (Exception error)
        {
            bool knownContext = error is RenderContractException { Code: not "SCENE_BUILDER_EDIT_SCOPE" } or ArgumentException;
            var diagnostic = RenderingAuthoringDiagnostics.FromException(error, knownContext ? candidate.diagnosticSubject : "Scene",
                revision: Revision, connectionPath: knownContext ? candidate.diagnosticPath : []);
            return new(false, Revision, null, [RenderingAuthoringDiagnostics.Create(diagnostic.Code, diagnostic.Message,
                diagnostic.Subject, (knownContext ? candidate.diagnosticExpected : null) ?? diagnostic.Expected, (knownContext ? candidate.diagnosticActual : null) ?? diagnostic.Actual,
                diagnostic.Hint, Revision, diagnostic.Target, diagnostic.ConnectionPath, diagnostic.Source, diagnostic.NodeId)]);
        }
        finally
        {
            candidate.stagingClosed = true;
            if (scratch is not null)
            {
                candidate.retainedFrame = null;
                candidate.meshes.Clear();
                candidate.diagnosticSubject = candidate.diagnosticExpected = candidate.diagnosticActual = null;
                candidate.diagnosticPath = [];
                scratch.Clear();
            }
            transactionActive = false;
        }
    }

    public RenderSceneAuthoringInspection InspectAuthoring() => new(Revision, lastChange?.Impact ?? (presentationChange is null ? RenderSceneChangeImpact.None : RenderSceneChangeImpact.Values),
        generations.OrderBy(p => p.Key.Kind).ThenBy(p => p.Key.Id, StringComparer.Ordinal).Select(p => new RenderSceneElement(
            p.Key.Kind, p.Key.Id, p.Value, p.Key.Kind switch
            {
                RenderSceneElementKind.Instance => ["Geometry:" + instances[p.Key.Id].MeshId, "Material:" + instances[p.Key.Id].MaterialId],
                RenderSceneElementKind.RetainedInstances => ["Geometry:" + retainedSets[p.Key.Id].Set.MeshId,
                    "Material:" + retainedSets[p.Key.Id].Set.MaterialId],
                RenderSceneElementKind.Material when materials[p.Key.Id].TextureId is { } texture => ["Texture:" + texture],
                _ => []
            })).ToArray());

    /// <summary>Prepare a private development Scene from the current retained declarations.
    /// The fork preserves handle identity and shares immutable geometry and validation receipts.</summary>
    public RenderSceneBuilder ForkForDevelopment()
    {
        if (transactionActive || staged) throw new RenderContractException("SCENE_BUILDER_EDIT_SCOPE");
        ReleasePresentationRows();
        var fork = CloneForEdit();
#if SHADER_DEVELOPMENT_WORKER
        fork.DevelopmentScene = DevelopmentScene;
#endif
        fork.staged = false;
        fork.lastChange = lastChange;
        return fork;
    }

    private RenderSceneBuilder CloneForEdit(bool forDeclaration = false) => new(legacyBuilderValidation, deviceBudget)
    {
        owner = owner, meshes = new(meshes, StringComparer.Ordinal), materials = new(materials, StringComparer.Ordinal),
        textures = new(textures, StringComparer.Ordinal), cameras = new(cameras, StringComparer.Ordinal), lights = new(lights, StringComparer.Ordinal),
        instances = new(instances, StringComparer.Ordinal), objectIds = new(objectIds), ui = new(ui), generations = new(generations), Revision = Revision, staged = true,
        retainedSets = new(retainedSets, StringComparer.Ordinal),
        meshValidationReceipts=new(meshValidationReceipts,ReferenceEqualityComparer.Instance),meshScans=meshScans,meshScanReuses=meshScanReuses,
        vertexValidationReceipts=new(vertexValidationReceipts,StringComparer.Ordinal),vertexScans=vertexScans,vertexScanReuses=vertexScanReuses,
        cameraHeadroomReuses=cameraHeadroomReuses,cameraHeadroomFallbacks=cameraHeadroomFallbacks,
        // A declaration reads the previous set and collects its own set. TryEdit may modify it.
        declarationOwned=forDeclaration ? declarationOwned : new(declarationOwned),
        declaredMaterials=new(declaredMaterials,StringComparer.Ordinal),
        declarationOwnsUi=declarationOwnsUi,uiOutsideDeclaration=uiOutsideDeclaration,
        sceneClippingPlanes=sceneClippingPlanes,sceneClipShadows=sceneClipShadows,
        retainedFrame = retainedFrame, retainedChanges = retainedChanges is null ? null : new(retainedChanges)
    };
    private RenderSceneEditResult EditFailure(string code, string message, long expectedRevision) => new(false, Revision, null,
        [RenderingAuthoringDiagnostics.Create(code, message, subject: "Scene", expected: expectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            actual: Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), revision: Revision)]);
    private void CheckEditScope()
    {
        if (transactionActive || stagingClosed) throw new RenderContractException("SCENE_BUILDER_EDIT_SCOPE");
        if (Revision == long.MaxValue) throw new RenderContractException("SCENE_BUILDER_REVISION_BOUNDS");
    }
    private void BeginEdit(RenderSceneElementKind? kind, string? id, BatchKey? batch = null, bool valueEdit = false)
    {
        CheckEditScope();
        if (batchValueSource is not null && batch is null)
        {
            if (!valueEdit) throw new RenderContractException("SCENE_BUILDER_EDIT_SCOPE");
            batchScratch!.AttributesOnly = false;
            if (kind == RenderSceneElementKind.Instance && id is not null)
                batch = batchScratch.PathFor(retainedFrame!.Rows, id);
        }
        if (retainedChanges is not null) retainedSubject = (kind, id ?? "");
        diagnosticSubject = batch?.Path[0] ?? (kind is null ? id : kind + ":" + id);
        diagnosticExpected = diagnosticActual = null;
        diagnosticPath = batch?.Path ?? (diagnosticSubject is null ? [] : [diagnosticSubject]);
    }
    private void Changed(RenderSceneChangeImpact impact)
    {
        long previous = Revision; Revision++;
        if (retainedChanges is { } changes)
            changes[retainedSubject] = changes.GetValueOrDefault(retainedSubject) | impact;
        editImpact |= impact; if (diagnosticSubject is not null) editSubjects.Add(diagnosticSubject);
        if (batchValueSource is null)
            lastChange = new(previous, Revision, impact, diagnosticSubject is null ? [] : [diagnosticSubject], false);
        if (!staged) { editImpact = RenderSceneChangeImpact.None; editSubjects.Clear(); }
    }
    private void Register(RenderSceneElementKind kind, string id)
    {
        generations.Add((kind, id), Interlocked.Increment(ref owner.NextGeneration));
        // A registration outside a declaration belongs to its editor; a later declaration must not remove it.
        if (!declaring) declarationOwned.Remove((kind, id));
    }
    private void Unregister(RenderSceneElementKind kind, string id)
    { generations.Remove((kind, id)); Changed(RenderSceneChangeImpact.Topology | (kind is RenderSceneElementKind.Geometry or RenderSceneElementKind.Material or RenderSceneElementKind.Texture ? RenderSceneChangeImpact.Resources : RenderSceneChangeImpact.None)); }
    private long Generation(RenderSceneElementKind kind, string id)
    { Id(id); return (batchValueSource ?? this).generations.TryGetValue((kind, id), out var generation) ? generation : throw MissingReference(kind.ToString(), id); }
    private void ValidateHandle(RenderSceneHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle); diagnosticSubject = handle.Kind + ":" + handle.Id; diagnosticPath = [diagnosticSubject];
        diagnosticExpected = "A live handle from this Scene builder"; diagnosticActual = null;
        if (!ReferenceEquals(handle.Owner, owner)) { diagnosticActual = "Another Scene owner"; throw new RenderContractException("SCENE_BUILDER_HANDLE_OWNER"); }
        if (!(batchValueSource ?? this).generations.TryGetValue((handle.Kind, handle.Id), out long generation) || generation != handle.Generation)
        { diagnosticActual = "Removed or superseded registration"; throw new RenderContractException("SCENE_BUILDER_HANDLE_STALE"); }
    }
    private void Referenced(IEnumerable<string> references)
    {
        string[] actual = references.Order(StringComparer.Ordinal).ToArray(); if (actual.Length == 0) return;
        diagnosticExpected = "No remaining Scene references"; diagnosticActual = "Referenced by " + actual[0];
        diagnosticPath = [diagnosticSubject!, actual[0]]; throw new RenderContractException("SCENE_BUILDER_RESOURCE_IN_USE");
    }
    private static void RequireMatchingId(string expected, string actual)
    { if (expected != actual) throw new RenderContractException("SCENE_BUILDER_ASSET_ID"); }
}
