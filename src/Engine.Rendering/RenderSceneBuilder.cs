using System.Numerics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;

namespace Engine.Rendering;

/// <summary>Owner-local CPU vertex-validation counts, not GPU or whole-frame timing measurements.</summary>
/// <param name="Mode">Constructor-fixed comparison mode or exact-owned-instance-vertices.</param>
/// <param name="VertexScans">Instance vertex-loop executions, including rejected-frame attempts; not the number of vertices.</param>
/// <param name="VertexScanReuses">Instance vertex loops skipped by an exact private receipt, including rejected-frame attempts.</param>
/// <param name="CachedInstances">Current private receipts, bounded by 4096 and removed immediately with retired instances or geometry.</param>
public readonly record struct RenderSceneValidationObservation(string Mode,long VertexScans,long VertexScanReuses,int CachedInstances)
{
    /// <summary>Instance vertex loops replaced by a conservative proof over a validated private mesh.</summary>
    public long CameraHeadroomReuses{get;init;}
    /// <summary>Unproven instances that used the original complete vertex loop. This is not an error count.</summary>
    public long CameraHeadroomFallbacks{get;init;}
    /// <summary>Private Mesh validations attempted, including rejected frames. Public registration checks are separate.</summary>
    public long MeshScans{get;init;}
    /// <summary>Complete Mesh scans skipped by an exact, previously validated private Mesh reference.</summary>
    public long MeshScanReuses{get;init;}
    /// <summary>Current private Mesh proofs; at most 128, with retired geometry removed immediately.</summary>
    public int CachedMeshes{get;init;}
    /// <summary>Elements kept by <see cref="RenderSceneBuilder.Declare"/> because they equal the previous declaration.</summary>
    public long DeclarationReuses{get;init;}
    /// <summary>Declared elements whose value changed and were validated and copied again.</summary>
    public long DeclarationReplacements{get;init;}
    /// <summary>Previously declared elements removed because a later declaration omitted them.</summary>
    public long DeclarationRemovals{get;init;}
    /// <summary>Mesh payload bytes proven equal to validated private copies by declarations.</summary>
    public long DeclarationComparedBytes{get;init;}
}

/// <summary>A directional light for the current Forward profile. Ambient and exposure remain camera parameters.</summary>
public sealed record RenderDirectionalLight(Matrix4x4 ViewProjection, Vector3 DirectionToLight, Vector3 Color, float Intensity)
{
    public static RenderDirectionalLight FromCamera(ForwardCamera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        return new(camera.LightViewProjection, camera.DirectionToLight, camera.LightColor, camera.LightIntensity);
    }

    public void Validate() => (ForwardCamera.Patch with
    {
        LightViewProjection = ViewProjection,
        DirectionToLight = DirectionToLight,
        LightColor = Color,
        LightIntensity = Intensity
    }).Validate();
}

/// <summary>
/// Build a single-view scene by stable IDs instead of mesh/material array indices. This is a CPU authoring
/// adapter to the current opaque Forward profile, whose capability is one directional light, one sRGB
/// base-color map per material, and rectangular opaque UI. Other renderer profiles can extend those
/// capabilities; this adapter does not imply that all light or material models are supported today.
/// </summary>
public sealed partial class RenderSceneBuilder
{
    private readonly bool legacyBuilderValidation;
    private Dictionary<string,VertexValidationReceipt> vertexValidationReceipts=new(StringComparer.Ordinal);
    private long vertexScans,vertexScanReuses,cameraHeadroomReuses=0,cameraHeadroomFallbacks;
    // These references belong only to this builder and immutable private frames. A proof is
    // published only after the actual copied Mesh and the complete frame passed validation.
    private HashSet<ForwardMesh> meshValidationReceipts=new(ReferenceEqualityComparer.Instance);
    private long meshScans,meshScanReuses;
    private readonly RenderBudgetPolicy? deviceBudget;
    public RenderSceneBuilder(RenderBudgetPolicy deviceBudget):this(){this.deviceBudget=deviceBudget??throw new ArgumentNullException(nameof(deviceBudget));}
    public RenderSceneBuilder():this(Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_BUILDER_VALIDATION")=="1"){}
    private RenderSceneBuilder(bool legacyBuilderValidation)=>this.legacyBuilderValidation=legacyBuilderValidation;
    // Staging copies (TryEdit, Declare) keep the owner's budget so that their registrations are checked like the owner's.
    private RenderSceneBuilder(bool legacyBuilderValidation,RenderBudgetPolicy? deviceBudget):this(legacyBuilderValidation)=>this.deviceBudget=deviceBudget;
    public RenderSceneValidationObservation InspectValidation()=>new(legacyBuilderValidation?"legacy-comparison":"exact-owned-instance-vertices",vertexScans,vertexScanReuses,vertexValidationReceipts.Count)
    {CameraHeadroomReuses=cameraHeadroomReuses,CameraHeadroomFallbacks=cameraHeadroomFallbacks,MeshScans=meshScans,MeshScanReuses=meshScanReuses,CachedMeshes=meshValidationReceipts.Count,
     DeclarationReuses=declarationReuses,DeclarationReplacements=declarationReplacements,DeclarationRemovals=declarationRemovals,DeclarationComparedBytes=declarationComparedBytes};
    // Mesh references in these receipts come only from this builder's private copied arrays. No
    // mutator changes those arrays in place; a replacement always installs a new private copy.
    internal sealed record VertexValidationReceipt(ForwardMesh Mesh,Matrix4x4 World,Matrix4x4 ViewProjection,
        Matrix4x4 LightViewProjection,Vector3 Eye,bool Orthographic)
    {
        internal bool Matches(ForwardMesh mesh,ForwardInstance instance,ForwardCamera camera)=>ReferenceEquals(Mesh,mesh)
            &&Bits(World,instance.World)&&Bits(ViewProjection,camera.ViewProjection)&&Bits(LightViewProjection,camera.LightViewProjection)
            &&Bits(Eye,camera.Eye)&&Orthographic==camera.Orthographic;
        internal bool MatchesWorld(ForwardMesh mesh,ForwardInstance instance)=>ReferenceEquals(Mesh,mesh)&&Bits(World,instance.World);
        private static bool Bits<T>(T a,T b)where T:unmanaged=>MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a,1))
            .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b,1)));
    }
    private void InvalidateVertexReceipts(ForwardMesh mesh)
    {
        if (retainedFrame is { CanPatch: true } frame && retainedChanges?.Count == 0 &&
            frame.Meshes.TryGetValue(mesh.Id, out int index))
        {
            foreach (int row in frame.MeshUsers[index])
                vertexValidationReceipts.Remove(frame.Frame.OwnedScene.Instances[row].SourceEntityId);
            return;
        }
        foreach(string id in vertexValidationReceipts.Where(p=>ReferenceEquals(p.Value.Mesh,mesh)).Select(p=>p.Key).ToArray())
            vertexValidationReceipts.Remove(id);
    }
    private SortedDictionary<string, ForwardMesh> meshes = new(StringComparer.Ordinal);
    private SortedDictionary<string, MaterialEntry> materials = new(StringComparer.Ordinal);
    private Dictionary<string, Texture2DAsset> textures = new(StringComparer.Ordinal);
    private Dictionary<string, ForwardCamera> cameras = new(StringComparer.Ordinal);
    private Dictionary<string, RenderDirectionalLight> lights = new(StringComparer.Ordinal);
    private SortedDictionary<string, InstanceEntry> instances
    {
        get
        {
            // The retained rows are authoritative after a bulk pose edit. Materialize the
            // registration records only when an ordinary edit, fork or build needs them.
            if (pendingWorlds is { } rows)
            {
                foreach (var row in rows)
                {
                    var entry = field[row.SourceEntityId];
                    if (!Bits(entry.World, row.World)) field[row.SourceEntityId] = entry with { World = row.World };
                }
                pendingWorlds = null;
            }
            return field;
        }
        set { field = value; pendingWorlds = null; }
    } = new(StringComparer.Ordinal);
    private HashSet<uint> objectIds = [];
    private List<UiQuad> ui = [];

    private sealed record MaterialEntry(ForwardMaterial Material, string? TextureId, bool GeneratedIdentity);
    private sealed record InstanceEntry(string MeshId, string MaterialId, Matrix4x4 World, uint ObjectId, bool CastShadow,
        Vector3? Color = null, IReadOnlyList<ForwardInstanceAttribute>? Attributes = null, bool Batch = false, float RenderOrder = 0,
        bool ReceiveShadow = true, bool DisableFrustumCulling = false, TransparentInstanceBatch? TransparentBatch = null);

    /// <summary>Registration takes a copy of vertex/index arrays; later caller mutation cannot change this builder.</summary>
    public RenderSceneBuilder AddMesh(ForwardMesh mesh) => declaring ? DeclareMesh(mesh) : AddMeshCore(mesh);

    /// <summary>Register a private mesh snapshot. Declare the same snapshot again to keep its validated
    /// contents without comparing vertex and index bytes.</summary>
    public RenderSceneBuilder AddRetainedMesh(RetainedForwardMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        return declaring ? DeclareMesh(mesh.Mesh, retained: true) : AddMeshCore(mesh.Mesh, retained: true);
    }

    private RenderSceneBuilder AddMeshCore(ForwardMesh mesh, bool retained = false)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var measure = DevelopmentSceneSetupTiming.Measure(DevelopmentSceneSetupTiming.Stage.Mesh);
#endif
        BeginEdit(RenderSceneElementKind.Geometry, mesh?.Id);
        ArgumentNullException.ThrowIfNull(mesh);
        Id(mesh.Id); mesh.Validate(deviceBudget); Capacity(meshes.Count, 128);
        ValidateRegistrationBudget(checked(mesh.LogicalBytes));
        // Each registration has its own bounds and validation receipts. The retained snapshot's
        // arrays are privately owned and can back multiple registrations without another copy.
        var owned = retained ? mesh with { } : CopyMesh(mesh);
        if(!meshes.ContainsKey(mesh.Id))ConservativeMeshProof.Attach(owned,deviceBudget);
        Add(meshes, mesh.Id, owned);
        Register(RenderSceneElementKind.Geometry, mesh.Id); Changed(RenderSceneChangeImpact.Resources | RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>Own an sRGB RGBA8 base map. The bound material decides whether alpha is supported.</summary>
    public RenderSceneBuilder AddTexture(string id, Texture2DAsset texture) => declaring ? DeclareTexture(id, texture) : AddTextureCore(id, texture);
    private RenderSceneBuilder AddTextureCore(string id, Texture2DAsset texture)
    {
        BeginEdit(RenderSceneElementKind.Texture, id);
        Id(id); ArgumentNullException.ThrowIfNull(texture); Capacity(textures.Count, 128);
        ValidateRegistrationBudget(texture.LogicalBytes);
        if (texture.ColorSpace != TextureColorSpace.Srgb)
            throw new RenderContractException("SCENE_BUILDER_TEXTURE_UNSUPPORTED");
        Add(textures, id, texture);
        Register(RenderSceneElementKind.Texture, id); Changed(RenderSceneChangeImpact.Resources | RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>Bind a registered base-color texture by ID, or preserve the existing material's owned base texture.</summary>
    public RenderSceneBuilder AddMaterial(ForwardMaterial material, string? textureId = null)
        => AddMaterialCore(material, textureId, false);

    /// <summary>Create an opaque PBR material with an owned white texel and a content-derived asset identity.</summary>
    public RenderSceneBuilder AddOpaqueMaterial(string id, Vector4 colorLinear, float metallic = 0, float roughness = .5f,
        string? textureId = null, string sourceSymbol = "RenderSceneBuilder.AddOpaqueMaterial")
    {
        Id(id);
        var material = new ForwardMaterial(id, colorLinear, metallic, roughness, [255, 255, 255, 255],
            new string('0', 64), sourceSymbol);
        return AddMaterialCore(material, textureId, true);
    }

    /// <summary>Create a sorted straight-alpha or alpha-weighted additive default HDR material.</summary>
    public RenderSceneBuilder AddTransparentMaterial(string id, Vector4 colorLinear, bool additive = false,
        float metallic = 0, float roughness = .5f, string? textureId = null,
        string sourceSymbol = "RenderSceneBuilder.AddTransparentMaterial")
    {
        Id(id);
        return AddMaterialCore(new ForwardMaterial(id,colorLinear,metallic,roughness,[255,255,255,255],new string('0',64),sourceSymbol)
        {Blend=additive?ForwardMaterialBlend.AlphaAdditive:ForwardMaterialBlend.AlphaBlend},textureId,true);
    }

    /// <summary>Bind a named Material Program and its owned per-material inputs. The renderer resolves the program registry.</summary>
    public RenderSceneBuilder BindMaterialProgram(string materialId,MaterialProgramBinding binding) => declaring ? DeclareProgram(materialId, binding) : BindMaterialProgramCore(materialId, binding);
    private RenderSceneBuilder BindMaterialProgramCore(string materialId,MaterialProgramBinding binding)
    {
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.BindMaterialProgramCore(materialId, binding));
        BeginEdit(RenderSceneElementKind.Material, materialId);
        ArgumentNullException.ThrowIfNull(binding);Id(materialId);
        if(!materials.TryGetValue(materialId,out var entry))throw new RenderContractException("SCENE_BUILDER_MATERIAL_MISSING");
        materials[materialId]=entry with{Material=entry.Material with{ProgramBinding=binding}};
        Changed(RenderSceneChangeImpact.Resources); return this;
    }

    private RenderSceneBuilder AddMaterialCore(ForwardMaterial material, string? textureId, bool generatedIdentity)
        => declaring ? DeclareMaterial(material, textureId, generatedIdentity) : RegisterMaterialCore(material, textureId, generatedIdentity);
    private RenderSceneBuilder RegisterMaterialCore(ForwardMaterial material, string? textureId, bool generatedIdentity)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var measure = DevelopmentSceneSetupTiming.Measure(DevelopmentSceneSetupTiming.Stage.Material);
#endif
        BeginEdit(RenderSceneElementKind.Material, material?.Id);
        ArgumentNullException.ThrowIfNull(material);
        Id(material.Id); if (textureId is not null) Id(textureId);
        if (textureId is not null && material.BaseTexture is not null)
            throw new RenderContractException("SCENE_BUILDER_TEXTURE_AMBIGUOUS");
        material.Validate(); Capacity(materials.Count, 128);
        ValidateRegistrationBudget(checked(material.StandardTextureBytes+(material.ProgramBinding?.Textures.Values.Sum(t=>(long)t.LogicalBytes)??0)+(material.ProgramBinding?.Cubes.Values.Sum(t=>(long)t.LogicalBytes)??0)));
        Add(materials, material.Id, new(CopyMaterial(material), textureId, generatedIdentity));
        Register(RenderSceneElementKind.Material, material.Id); Changed(RenderSceneChangeImpact.Resources | RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>Register selectable cameras. BuildFrame chooses one; registering cameras does not create multiple views.</summary>
    public RenderSceneBuilder AddCamera(string id, ForwardCamera camera) => declaring ? DeclareCamera(id, camera) : AddCameraCore(id, camera);
    private RenderSceneBuilder AddCameraCore(string id, ForwardCamera camera)
    {
        BeginEdit(RenderSceneElementKind.Camera, id);
        Id(id); ArgumentNullException.ThrowIfNull(camera); camera.Validate(); Capacity(cameras.Count, 128);
        Add(cameras, id, camera);
        Register(RenderSceneElementKind.Camera, id); Changed(RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>The current Forward profile supports one registered directional light. Additional lights are rejected.</summary>
    public RenderSceneBuilder AddDirectionalLight(string id, RenderDirectionalLight light) => declaring ? DeclareLight(id, light) : AddDirectionalLightCore(id, light);
    private RenderSceneBuilder AddDirectionalLightCore(string id, RenderDirectionalLight light)
    {
        BeginEdit(RenderSceneElementKind.DirectionalLight, id);
        Id(id); ArgumentNullException.ThrowIfNull(light); light.Validate();
        if (lights.ContainsKey(id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        if (lights.Count != 0) throw new RenderContractException("SCENE_BUILDER_LIGHT_CAPABILITY");
        lights.Add(id, light);
        Register(RenderSceneElementKind.DirectionalLight, id); Changed(RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>References resolve at BuildFrame, so declarations can precede their mesh/material registrations.</summary>
    public RenderSceneBuilder AddInstance(string id, string meshId, string materialId, Matrix4x4 world, uint objectId,
        bool castShadow = true)
        => AddInstance(id, meshId, materialId, world, objectId, castShadow, 0);

    public RenderSceneBuilder AddInstance(string id, string meshId, string materialId, Matrix4x4 world, uint objectId,
        bool castShadow, float renderOrder)
        => AddInstance(id, meshId, materialId, world, objectId, castShadow, renderOrder, true);

    public RenderSceneBuilder AddInstance(string id, string meshId, string materialId, Matrix4x4 world, uint objectId,
        bool castShadow, float renderOrder, bool receiveShadow)
        => AddInstance(id, meshId, materialId, world, objectId, castShadow, renderOrder, receiveShadow, true);

    /// <summary>Set frustumCulled to false to keep this instance in camera and shadow submissions.</summary>
    public RenderSceneBuilder AddInstance(string id, string meshId, string materialId, Matrix4x4 world, uint objectId,
        bool castShadow, float renderOrder, bool receiveShadow, bool frustumCulled)
        => declaring ? DeclareInstance(id, meshId, materialId, world, objectId, castShadow, renderOrder: renderOrder, receiveShadow: receiveShadow, disableFrustumCulling: !frustumCulled)
            : AddInstanceCore(id, meshId, materialId, world, objectId, castShadow, renderOrder: renderOrder, receiveShadow: receiveShadow, disableFrustumCulling: !frustumCulled);

    private RenderSceneBuilder AddInstanceCore(string id, string meshId, string materialId, Matrix4x4 world, uint objectId, bool castShadow,
        Vector3? color = null, ForwardInstanceAttribute[]? attributes = null, bool batch = false, float renderOrder = 0,
        bool receiveShadow = true, bool disableFrustumCulling = false, TransparentInstanceBatch? transparentBatch = null)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var measure = DevelopmentSceneSetupTiming.Measure(DevelopmentSceneSetupTiming.Stage.Instance);
#endif
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.AddInstanceCore(id, meshId, materialId, world, objectId,
                castShadow, color, attributes, batch, renderOrder, receiveShadow, disableFrustumCulling, transparentBatch));
        BeginEdit(RenderSceneElementKind.Instance, id);
        Id(id); Id(meshId); Id(materialId); Transform(world, id, objectId); Capacity(instances.Count, 4096);
        ValidateRenderOrder(id, renderOrder);
        if (instances.ContainsKey(id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        if (objectId == 0) throw new RenderContractException("SCENE_BUILDER_OBJECT_ID", $"instance={id}; objectId=0; reason=zero; allowed=nonzero unique uint. Use typed PrimitiveScene.Bind for assigned ids.");
        if (!objectIds.Add(objectId)) throw new RenderContractException("SCENE_BUILDER_OBJECT_ID", $"instance={id}; objectId={objectId}; reason=duplicate; existingInstance={instances.First(p => p.Value.ObjectId == objectId).Key}. Use distinct ids or a nonoverlapping PrimitiveScene.Bind range.");
        instances.Add(id, new(meshId, materialId, world, objectId, castShadow, color, attributes is null ? null : Array.AsReadOnly(attributes),
            batch, renderOrder, receiveShadow, disableFrustumCulling, transparentBatch));
        Register(RenderSceneElementKind.Instance, id); Changed(RenderSceneChangeImpact.Topology);
        return this;
    }

    /// <summary>Change presentation transforms without changing previously built frames or authoritative simulation state.</summary>
    public RenderSceneBuilder SetTransform(string id, Matrix4x4 world)
    {
        if (ValidatesRetainedCandidate && (retainedFrame is not { CanPatch: true } || retainedChanges?.Count != 0))
            return ApplyRetainedTransform(id, world);
        BeginEdit(RenderSceneElementKind.Instance, id, valueEdit: true);
        Id(id);
        var instance = ValueRow(id);
        Transform(world, id, instance?.ObjectId);
        if (instance is null) throw MissingReference("instance", id);
        if (retainedFrame is not null && Bits(instance.World, world)) return this;
        ValidateRetainedTransform(id, world);
        ValueRows[id] = instance with { World = world };
        Changed(RenderSceneChangeImpact.Values);
        return this;
    }

    private RenderSceneBuilder ApplyRetainedTransform(string id, Matrix4x4 world) =>
        ApplyRetainedEdit(candidate => candidate.SetTransform(id, world));

    public RenderSceneBuilder SetCamera(string id, ForwardCamera camera)
    {
        BeginEdit(RenderSceneElementKind.Camera, id);
        Id(id); ArgumentNullException.ThrowIfNull(camera); camera.Validate();
        var previous = Find(cameras, id, "camera");
        if (retainedFrame is not null && previous == camera) return this;
        if (ValidatesRetainedCandidate) return ApplyRetainedEdit(candidate => candidate.SetCamera(id, camera));
        cameras[id] = camera;
        Changed(RenderSceneChangeImpact.Values);
        return this;
    }

    public RenderSceneBuilder AddUi(UiQuad quad)
    {
        BeginEdit(null, "ui");
        if (declaring) return DeclareUi(quad);
        ArgumentNullException.ThrowIfNull(quad); Capacity(ui.Count, 512);
        ValidateUiQuad(quad);
        ui.Add(quad); uiOutsideDeclaration = true;
        Changed(RenderSceneChangeImpact.Topology);
        return this;
    }
    private static void ValidateUiQuad(UiQuad quad)
    {
        if (!float.IsFinite(quad.X) || !float.IsFinite(quad.Y) || !float.IsFinite(quad.Width) || !float.IsFinite(quad.Height) ||
            quad.X < 0 || quad.Y < 0 || quad.Width <= 0 || quad.Height <= 0 || quad.X + quad.Width > 1 || quad.Y + quad.Height > 1 ||
            !RenderMath.Finite(quad.ColorLinear) || quad.ColorLinear.X is < 0 or > 1 || quad.ColorLinear.Y is < 0 or > 1 ||
            quad.ColorLinear.Z is < 0 or > 1 || quad.ColorLinear.W != 1)
            throw new RenderContractException("UI_QUAD_INVALID");
    }

    /// <summary>
    /// Freeze an owned, validated frame. Asset indices are ordered by ordinal IDs, independent of registration
    /// order. A null lightId preserves the camera's existing light fields. Caller-supplied simulation/build
    /// identity is validated unchanged; it is not inferred from presentation data.
    /// </summary>
    public RenderSceneFrame BuildFrame(ForwardBinding binding, string cameraId, string? lightId = null,
        string profile = "Desktop", bool shadowEnabled = true, bool instanced = true,
        ForwardCamera? directionalShadowSelectionCamera=null)
        => BuildFrameCore(binding, cameraId, lightId, profile, shadowEnabled, instanced, directionalShadowSelectionCamera, false);

    /// <summary>Freeze a frame with instances in registration order for author-ordered blending.</summary>
    public RenderSceneFrame BuildFrameInAuthorOrder(ForwardBinding binding, string cameraId, string? lightId = null,
        string profile = "Desktop", bool shadowEnabled = true, bool instanced = true,
        ForwardCamera? directionalShadowSelectionCamera = null)
        => BuildFrameCore(binding, cameraId, lightId, profile, shadowEnabled, instanced, directionalShadowSelectionCamera, true);

    private RenderSceneFrame BuildFrameCore(ForwardBinding binding, string cameraId, string? lightId,
        string profile, bool shadowEnabled, bool instanced, ForwardCamera? directionalShadowSelectionCamera, bool authorInstanceOrder)
    {
        using var diagnostic=RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.BuilderFrame);
        ArgumentNullException.ThrowIfNull(binding); Id(cameraId);
        var camera = ResolveFrameCamera(cameraId, lightId);
        var meshRevision=Revision;
        var privateMeshes=meshes.Values.ToArray();
        // Registration/replacement owns these arrays and never mutates them in place. The private
        // frame may retain them; public export and the renderer bridge still copy their storage.
        var meshArray = privateMeshes;
        var materialArray = materials.Values.Select(ResolveFrameMaterial).ToArray();
        var meshIndices = meshArray.Select((mesh, index) => (mesh.Id, index)).ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
        var materialIndices = materialArray.Select((material, index) => (material.Id, index)).ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
        IEnumerable<KeyValuePair<string, InstanceEntry>> instanceEntries = authorInstanceOrder
            ? instances.OrderBy(pair => Generation(RenderSceneElementKind.Instance, pair.Key))
            : instances;
        var instanceArray = instanceEntries.Select(pair => ResolveFrameInstance(pair.Key, pair.Value,
            Find(meshIndices, pair.Value.MeshId, "mesh"), Find(materialIndices, pair.Value.MaterialId, "material"))).ToArray();
        instanceArray = BindRetainedSets(instanceArray, meshArray, meshIndices, materialIndices, authorInstanceOrder);
        (meshArray, materialArray, instanceArray) = ApplyClipping(meshArray, materialArray, instanceArray);
        privateMeshes = meshArray;
        var input = new ForwardFrameInput(binding, new(meshArray, materialArray, instanceArray, camera)
            {DeviceBudget=deviceBudget,DirectionalShadowSelectionCamera=directionalShadowSelectionCamera,
             HasRetainedInstances=retainedSets.Count != 0}, profile,
            shadowEnabled, instanced, ui.ToArray());
        var nextReceipts=new Dictionary<string,VertexValidationReceipt>(StringComparer.Ordinal);
        bool ReuseVertices(ForwardInstance instance)
        {
            var mesh=privateMeshes[instance.MeshIndex];
            if(!legacyBuilderValidation&&vertexValidationReceipts.TryGetValue(instance.SourceEntityId,out var previous)
                &&previous.MatchesWorld(mesh,instance))
            {
                if(previous.Matches(mesh,instance,camera))
                {nextReceipts.Add(instance.SourceEntityId,previous);vertexScanReuses++;return true;}
            }
            return false;
        }
        bool ProveBounds(ForwardInstance instance,Matrix4x4 clip,Matrix4x4 lightClip,Matrix4x4 normal)
        {
            var mesh=privateMeshes[instance.MeshIndex];
            if(!legacyBuilderValidation&&instance.LodCrossfade is null
                &&vertexValidationReceipts.TryGetValue(instance.SourceEntityId,out var prior)&&ReferenceEquals(prior.Mesh,mesh)
                &&ConservativeMeshProof.Proves(mesh,instance.World,camera,clip,lightClip,normal))
            {
                nextReceipts.Add(instance.SourceEntityId,new(mesh,instance.World,camera.ViewProjection,
                    camera.LightViewProjection,camera.Eye,camera.Orthographic));
                vertexScanReuses++;cameraHeadroomReuses++;return true;
            }
            vertexScans++;
            if(!legacyBuilderValidation){cameraHeadroomFallbacks++;nextReceipts.Add(instance.SourceEntityId,new(mesh,instance.World,camera.ViewProjection,
                camera.LightViewProjection,camera.Eye,camera.Orthographic));}
            return false;
        }
        bool ReuseMesh(ForwardMesh mesh)
        {
            if(!legacyBuilderValidation&&meshValidationReceipts.Contains(mesh)){meshScanReuses++;return true;}
            meshScans++;return false;
        }
        var validated=ForwardFrameValidation.ValidateOwnedWithBounds(input,ReuseVertices,ReuseMesh,ProveBounds);
        // A diagnostic callback can invoke an edit on this thread. Do not add proofs from
        // an older snapshot over the current owner after any reentrant revision change.
        var nextMeshReceipts=meshRevision!=Revision?meshValidationReceipts:
            legacyBuilderValidation?new HashSet<ForwardMesh>(ReferenceEqualityComparer.Instance)
            :new HashSet<ForwardMesh>(privateMeshes,ReferenceEqualityComparer.Instance);
        // Publish receipts only after the complete private frame, including Binding and UI, passed.
        // One entry per current instance retains at most 4096 proofs, with no accumulating pose history.
        vertexValidationReceipts=nextReceipts;
        meshValidationReceipts=nextMeshReceipts;
        // Snapshot the proofs; subsequent edits to this builder must not mutate a prior frame's proof.
        var cameraProof=legacyBuilderValidation?null:new RenderSceneFrame.CameraValidationProof(input,privateMeshes,nextReceipts);
        return new(input, cameraId, lightId, Revision, LastChange?.Impact ?? RenderSceneChangeImpact.None,validated,cameraProof);
    }

    private ForwardCamera ResolveFrameCamera(string cameraId, string? lightId)
    {
        var camera = Find(cameras, cameraId, "camera");
        if (lightId is null) return camera;
        Id(lightId);
        var light = Find(lights, lightId, "directional light");
        return camera with { LightViewProjection = light.ViewProjection, DirectionToLight = light.DirectionToLight,
            LightColor = light.Color, LightIntensity = light.Intensity };
    }

    private static void Id(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 4096) throw new RenderContractException("SCENE_BUILDER_ID");
    }
    private void Capacity(int count, int maximum)
    {
        if (deviceBudget is null && count >= maximum) throw new RenderContractException("SCENE_BUILDER_CAPACITY", $"Current registrations={count}; compatibility limit={maximum}; the new registration was not added. Candidate: reuse one registered mesh and material with AddInstance for each object, or remove unused registrations. For distinct resources, explicitly construct RenderSceneBuilder(new RenderBudgetPolicy(...)) and a compatible DeviceBudget pipeline; verify actual device and input budgets. See docs/api-authoring.md. " + RenderBudgetPipelineDiagnostics.SkeletonDeclaration);
        ValidateRegistrationBudget(256);
    }
    private void ValidateRegistrationBudget(long extra, long? retainedBytes = null)
    {
        if(deviceBudget is null)return;
        long bytes=checked(extra+(long)instances.Count*256+(retainedBytes ?? retainedSets.Values.Sum(entry => entry.Set.LogicalBytes))+(long)ui.Count*144+(long)(meshes.Count+materials.Count+textures.Count+cameras.Count)*256
            +meshes.Values.Sum(m=>m.LogicalBytes)+textures.Values.Sum(t=>(long)t.LogicalBytes)
            +materials.Values.Sum(m=>checked(m.Material.StandardTextureBytes+(m.Material.ProgramBinding?.Textures.Values.Sum(t=>(long)t.LogicalBytes)??0)+(m.Material.ProgramBinding?.Cubes.Values.Sum(t=>(long)t.LogicalBytes)??0))));
        if (bytes < 0 || bytes > deviceBudget.InputBytes)
            throw new RenderContractException("DEVICE_BUDGET_INPUT",
                $"Scene registrations need {bytes} bytes including {extra} new bytes, input limit {deviceBudget.InputBytes}, native budget {deviceBudget.NativeBytes} bytes.");
    }
    private static void Transform(Matrix4x4 world, string id, uint? objectId)
    {
        string? reason = RenderInstanceDiagnostics.TransformReason(world);
        if (reason is not null) throw new RenderContractException("INSTANCE_INVALID", $"instance={id}; objectId={objectId?.ToString() ?? "unknown"}; reason={reason}; world={world}");
    }
    private static void Add<T>(IDictionary<string, T> items, string id, T value)
    {
        if (items.ContainsKey(id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        items.Add(id, value);
    }
    private static T Find<T>(IDictionary<string, T> items, string id, string kind)
        => items.TryGetValue(id, out var value) ? value : throw MissingReference(kind, id);

    private static RenderContractException MissingReference(string kind, string id)
        => new("SCENE_BUILDER_REFERENCE",
            $"The {kind} '{id}' is not registered in this Scene builder. Use the ID from its registration or register it before use." +
            (kind == "mesh" ? " To combine distinct static meshes, call ForwardGeometry.MergeMeshes and register the result with AddMesh. To reuse one mesh, register it once and add instances." : ""));

    internal static ForwardMesh CopyMesh(ForwardMesh mesh)
    {using var diagnostic=RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.MeshCopy);return mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() };}
    internal static ForwardMaterial CopyMaterial(ForwardMaterial material) => material with { BaseColorSrgbRgba = material.BaseColorSrgbRgba.ToArray() };
    private static string MaterialHash(ForwardMaterial material)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write("render-scene-opaque-material-v1"); writer.Write(material.Id);
            writer.Write(material.BaseColorLinear.X); writer.Write(material.BaseColorLinear.Y);
            writer.Write(material.BaseColorLinear.Z); writer.Write(material.BaseColorLinear.W);
            writer.Write(material.Metallic); writer.Write(material.Roughness); writer.Write(material.BaseColorSrgbRgba);
            writer.Write(material.BaseTexture?.ContentSha256 ?? "");
            if (material.PbrMaps is { } maps) writer.Write(maps.NativeHash(material.BaseTexture?.ContentSha256 ?? ""));
            if (material.VertexColors) writer.Write("vertex-colors-v1");
            if(material.ProgramBinding is {} binding)writer.Write(binding.StaticContentSha256);
            if(material.Blend!=ForwardMaterialBlend.Opaque){writer.Write("forward-material-blend-v1");writer.Write((int)material.Blend);}
            if(material.AuthorOrderedPremultiplied)writer.Write("author-ordered-premultiplied-v1");
            if (material.AlphaCutoff is { } cutoff)
            {
                writer.Write("forward-alpha-cutoff-v1");
                writer.Write(cutoff);
            }
            if (material.EnvironmentIntensity is { } intensity)
            {
                writer.Write("forward-environment-intensity-v1");
                writer.Write(intensity);
            }
            if (material.ShadowPcfRadius is int radius)
            {
                writer.Write("forward-shadow-pcf-radius-v1");
                writer.Write(radius);
            }
            if (material.CullWithVertexDisplacement) writer.Write("forward-cull-vertex-displacement-v1");
        }
        return Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
    }
}

/// <summary>
/// Immutable owned CPU frame. Exports are fresh copies for the existing Renderer API, which uses mutable
/// arrays. Texture2DAsset safely remains shared because it exposes only copied mip pixels. This is an
/// authoring snapshot, not a GPU resource owner, Simulation checkpoint, or per-Tick allocation optimization.
/// </summary>
public sealed class RenderSceneFrame
{
    // Attachments are small value edits. Keep one immutable input template and materialize
    // a complete record only when this particular snapshot is actually consumed.
    private readonly record struct Attachments(ForwardBinding Binding, ForwardScene Scene,
        UiLayer? Overlay, bool DepthPrepass, bool ThreeDepthPrepass)
    {
        internal Attachments(ForwardFrameInput frame)
            : this(frame.Binding, frame.Scene, frame.Overlay, frame.DepthPrepass, frame.ThreeDepthPrepass) { }
    }
    private readonly ForwardFrameInput template;
    private readonly Attachments attachments;
    private ForwardFrameInput? resolved;
    private ForwardFrameInput input => Volatile.Read(ref resolved) ?? ResolveInput();

    private ForwardFrameInput ResolveInput()
    {
        var value = template with { Binding = attachments.Binding, Scene = attachments.Scene,
            Overlay = attachments.Overlay, DepthPrepass = attachments.DepthPrepass,
            ThreeDepthPrepass = attachments.ThreeDepthPrepass };
        return Interlocked.CompareExchange(ref resolved, value, null) ?? value;
    }
    private readonly CameraValidationProof? cameraProof;
    internal ForwardScene OwnedScene => attachments.Scene;
    internal long OwnedUiBytes => (long)template.Ui.Length * 144;

    internal bool IsPresentation { get; private init; }
    internal RenderSceneFrame WithPresentationPose(ForwardCamera camera, ForwardBinding binding)
        => new(this, attachments with { Binding = binding, Scene = OwnedScene with { Camera = camera } }) { IsPresentation = true };

    internal RenderSceneFrame WithRetainedBinding(ForwardBinding binding)
    {
        if (ReferenceEquals(attachments.Binding, binding)) return this;
        ForwardFrameValidation.ValidateBinding(binding);
        return new(this, attachments with { Binding = binding });
    }

    internal RenderSceneFrame WithRetainedRevision(ForwardScene scene, ForwardBinding binding, long revision,
        RenderSceneChangeImpact impact, RetainedSceneVersion changes)
    {
        if (!ReferenceEquals(attachments.Binding, binding)) ForwardFrameValidation.ValidateBinding(binding);
        var next = input with { Binding = binding, Scene = scene with { RetainedVersion = changes } };
        return new(this, next, revision, impact);
    }
    // Private counters give the repository's independent probe direct evidence of both paths,
    // without extending the public API or changing validation policy.
    private readonly int cameraVertexReuses, cameraVertexScans, cameraMeshReuses;
    internal sealed class CameraValidationProof
    {
        private readonly ForwardMesh[] meshes;
        private readonly ForwardInstance[] instances;
        private readonly Dictionary<string,RenderSceneBuilder.VertexValidationReceipt> vertices;
        internal CameraValidationProof(ForwardFrameInput input,ForwardMesh[] meshes,Dictionary<string,RenderSceneBuilder.VertexValidationReceipt> vertices)
        {
            this.meshes=meshes;instances=input.Scene.Instances;
            this.vertices=new(vertices,StringComparer.Ordinal);
        }
        internal bool Matches(ForwardFrameInput input) => Matches(input.Scene);
        internal bool Matches(ForwardScene scene) => ReferenceEquals(meshes, scene.Meshes) && ReferenceEquals(instances, scene.Instances);
        internal bool ReuseMesh(ForwardMesh mesh)=>Array.Exists(meshes,m=>ReferenceEquals(m,mesh));
        internal bool ReuseVertices(ForwardInstance instance,ForwardScene scene)
        {
            // Previous-LOD vertices are included by the full validator. Builder receipts cover
            // the primary Mesh only, so any LOD crossfade always takes the exact fallback.
            if(instance.LodCrossfade is not null||!vertices.TryGetValue(instance.SourceEntityId,out var receipt))return false;
            var mesh=scene.Meshes[instance.MeshIndex];
            return receipt.Matches(mesh,instance,scene.Camera);
        }
        internal bool ProveVertices(ForwardInstance instance,ForwardScene scene,Matrix4x4 clip,Matrix4x4 lightClip,Matrix4x4 normal)
        {
            if(instance.LodCrossfade is not null||!vertices.TryGetValue(instance.SourceEntityId,out var receipt))return false;
            var mesh=scene.Meshes[instance.MeshIndex];
            return receipt.MatchesWorld(mesh,instance)&&ReuseMesh(mesh)
                &&ConservativeMeshProof.Proves(mesh,instance.World,scene.Camera,clip,lightClip,normal);
        }
    }
    public string CameraId { get; }
    public string? LightId { get; }
    public ForwardBinding Binding => attachments.Binding;
    /// <summary>The immutable value-only raster camera of this validated frame.</summary>
    public ForwardCamera Camera => input.Scene.Camera;
    internal bool HasAdditionalLighting => input.Scene.Lighting is { Count: > 0 };
    internal bool HasLocalShadows => input.Scene.Lighting?.LocalShadows.Count > 0;
    public string Profile => input.Profile;
    public int MeshCount => input.Scene.Meshes.Length;
    public int MaterialCount => input.Scene.Materials.Length;
    public int InstanceCount => input.Scene.Instances.Length;
    public long AuthoringRevision { get; private set; }
    internal void AdvancePresentation(long revision) => AuthoringRevision = revision;
    public RenderSceneChangeImpact ChangeImpact { get; }

    internal RenderSceneFrame(ForwardFrameInput ownedInput, string cameraId, string? lightId, long authoringRevision,
        RenderSceneChangeImpact changeImpact,ForwardFrameValidation.ValidatedFrame? validated=null,CameraValidationProof? proof=null,
        int vertexReuses=0,int vertexScans=0,int meshReuses=0)
    {
        // Every constructor path validates the exact private frame before it can issue a render copy.
        if(validated is null)ForwardFrameValidation.Validate(ownedInput);else validated.Require(ownedInput);
        template = resolved = ownedInput;
        attachments = new(ownedInput);
        cameraProof=validated is not null&&proof?.Matches(ownedInput)==true?proof:null;
        cameraVertexReuses=vertexReuses;cameraVertexScans=vertexScans;cameraMeshReuses=meshReuses;
        CameraId = cameraId; LightId = lightId; AuthoringRevision = authoringRevision; ChangeImpact = changeImpact;
    }

    // Each attachment validates its changed fields and dependencies before reusing the
    // previous snapshot's immutable scene and binding checks.
    private RenderSceneFrame(RenderSceneFrame previous, ForwardFrameInput next,
        long? revision = null, RenderSceneChangeImpact? impact = null)
        : this(previous, new Attachments(next), revision, impact)
    {
        template = resolved = next;
    }

    private RenderSceneFrame(RenderSceneFrame previous, Attachments next,
        long? revision = null, RenderSceneChangeImpact? impact = null)
    {
        IsPresentation = previous.IsPresentation;
        template = previous.template;
        attachments = next;
        cameraProof = previous.cameraProof?.Matches(next.Scene) == true ? previous.cameraProof : null;
        cameraVertexReuses = previous.cameraVertexReuses;
        cameraVertexScans = previous.cameraVertexScans;
        cameraMeshReuses = previous.cameraMeshReuses;
        CameraId = previous.CameraId;
        LightId = previous.LightId;
        AuthoringRevision = revision ?? previous.AuthoringRevision;
        ChangeImpact = impact ?? previous.ChangeImpact;
    }

    public ForwardFrameInput ToForwardFrameInput()
    {
        var copy = CopyInput();
        if (!copy.Scene.HasRetainedInstances) return copy;
        // Public callers may replace the mesh or use a record with-expression to edit a world matrix.
        var rows = copy.Scene.Instances;
        for (int i = 0; i < rows.Length; i++)
            if (rows[i].RetainedGeometry is not null)
                rows[i] = rows[i] with { RetainedGeometry = null };
        return copy with { Scene = copy.Scene with { HasRetainedInstances = false } };
    }

    /// <summary>Choose whether Windows Vulkan Forward compacts eligible instance batches in each shadow map.</summary>
    public RenderSceneFrame WithShadowInstanceMerging(bool enabled = true) => input.MergeShadowInstances == enabled
        ? this : new(this, input with { MergeShadowInstances = enabled });

    /// <summary>Allow an optional device-local copy for eligible Windows Vulkan Forward shadow draws whose static mesh buffers remain host-side.</summary>
    public RenderSceneFrame WithDeviceLocalShadowGeometry(bool enabled = true) => input.PreferDeviceLocalShadowGeometry == enabled
        ? this : new(this, input with { PreferDeviceLocalShadowGeometry = enabled });

    /// <summary>Limit the PCF radius for cascaded scene shadows in Windows Vulkan Forward color views. Null restores authored sampling.</summary>
    public RenderSceneFrame WithColorShadowPcfRadiusLimit(int? radius) => input.ColorShadowPcfRadiusLimit == radius
        ? this : new(this, input with { ColorShadowPcfRadiusLimit = radius });

    /// <summary>Use a depth prepass on eligible Windows Vulkan Forward main-view geometry.</summary>
    public RenderSceneFrame WithDepthPrepass(bool enabled = true) => WithDepthPrepass(enabled, threeScene: false);

    /// <summary>Use the ordered LessOrEqual prepass for opaque Three scene draws.</summary>
    public RenderSceneFrame WithDepthPrepass(bool enabled, bool threeScene) =>
        attachments.DepthPrepass == enabled && attachments.ThreeDepthPrepass == (enabled && threeScene) ? this
            : new(this, attachments with { DepthPrepass = enabled, ThreeDepthPrepass = enabled && threeScene });

    /// <summary>Replace the lighting and background on this validated scene snapshot.</summary>
    public RenderSceneFrame WithEnvironment(ForwardEnvironment? lighting, ForwardEnvironmentBackground? background = null)
    {
        var scene = input.Scene with { Environment = lighting, EnvironmentBackground = background };
        var next = input with { Scene = scene };
        if (cameraProof is null && input.Scene.RetainedVersion is null) return Revalidated(next);
        ValidateAttachmentBudget(scene);
        scene.ValidateEnvironmentView();
        return new(this, next);
    }

    /// <summary>Replace additional Forward lights on this owned scene snapshot.</summary>
    public RenderSceneFrame WithLighting(ForwardSceneLighting? lighting)
    {
        lighting = lighting is { Count: > 0 } ? lighting : null;
        if (ReferenceEquals(lighting, input.Scene.Lighting)) return this;
        var next = input with { Scene = input.Scene with { Lighting = lighting } };
        if (cameraProof is null && input.Scene.RetainedVersion is null) return Revalidated(next);
        lighting?.ValidateBudget(input.Scene.DeviceBudget);
        return new(this, next);
    }
    // One validated attachment per retained base. Do not chain caches through
    // derived view snapshots, or reuse a receipt across a binding or scene edit.
    private RenderSceneFrame? attachedViews;

    /// <summary>Attach immutable additional render views to this owned scene snapshot.</summary>
    public RenderSceneFrame WithViews(RenderViews? views)
    {
        if (ReferenceEquals(views, OwnedScene.Views)) return this;
        bool retain = OwnedScene is { Views: null, RetainedVersion: not null };
        if (retain && Volatile.Read(ref attachedViews) is { } prior && ReferenceEquals(prior.OwnedScene.Views, views))
            return prior;
        var scene = OwnedScene with { Views = views };
        if (cameraProof is null && OwnedScene.RetainedVersion is null) return Revalidated(input with { Scene = scene });
        var next = attachments with { Scene = scene };
        ValidateAttachmentBudget(scene);
        scene.ValidateViewReferences();
        var result = new RenderSceneFrame(this, next);
        if (retain) Volatile.Write(ref attachedViews, result);
        return result;
    }

    /// <summary>Attach one owned GPU placement population with the frame's 64 Hz simulation tick.</summary>
    public RenderSceneFrame WithGpuGrassPopulation(RenderGrassPopulation population, long tick)
    {
        ArgumentNullException.ThrowIfNull(population);
        var scene = input.Scene with { GpuGrassPopulation = population, GpuGrassWindTick = tick };
        RenderGrassWind.Validate(scene);
        return new(this, input with { Scene = scene });
    }

    /// <summary>CPU-mesh picking of this owned frame. GPU deformation, shader coverage and UI are separate domains.</summary>
    public RenderScenePicker CreatePicker() => new(input.Scene, AuthoringRevision);
    /// <summary>Replace this owned snapshot's raster view, preserving assets and authoring identity.
    /// An explicit preview may retain the original Cascade selection view; its shadow maps are not refitted.
    /// Camera-dependent Pass parameters remain the caller's responsibility.</summary>
    public RenderSceneFrame WithCamera(ForwardCamera camera, bool preserveDirectionalShadowSelection = false)
    {
        ArgumentNullException.ThrowIfNull(camera);
        var scene = input.Scene with { Camera = camera,
            DirectionalShadowSelectionCamera = preserveDirectionalShadowSelection
                ? input.Scene.DirectionalShadowSelectionCamera ?? input.Scene.Camera : input.Scene.DirectionalShadowSelectionCamera };
        var next=input with { Scene = scene };
        if(cameraProof is null||!cameraProof.Matches(input))return new(next,CameraId,LightId,AuthoringRevision,ChangeImpact);
        int reused=0,scanned=0,meshes=0;
        bool ReuseVertices(ForwardInstance instance)
        {
            if(cameraProof.ReuseVertices(instance,scene)){reused++;return true;}
            return false;
        }
        bool ProveBounds(ForwardInstance instance,Matrix4x4 clip,Matrix4x4 lightClip,Matrix4x4 normal)
        {if(cameraProof.ProveVertices(instance,scene,clip,lightClip,normal)){reused++;return true;}scanned++;return false;}
        bool ReuseMesh(ForwardMesh mesh){if(!cameraProof.ReuseMesh(mesh))return false;meshes++;return true;}
        // The full validation path, ordering and current Camera/selection checks are unchanged.
        // Only exact private Mesh and bounded vertices can reuse completed prior checks.
        var validated=ForwardFrameValidation.ValidateOwnedWithBounds(next,ReuseVertices,ReuseMesh,ProveBounds);
        return new(next,CameraId,LightId,AuthoringRevision,ChangeImpact,validated,cameraProof,reused,scanned,meshes);
    }
    /// <summary>Replace only the screen-space UI overlay, for example a HUD drawn with UiDocument. Meshes, instances,
    /// camera and their completed validation receipts are kept; the renderer checks the overlay exactly as it checks
    /// <see cref="ForwardFrameInput.Overlay"/>.</summary>
    public RenderSceneFrame WithOverlay(UiLayer? overlay)
    {
        if (ReferenceEquals(overlay, attachments.Overlay)) return this;
        return cameraProof is null && OwnedScene.RetainedVersion is null
            ? Revalidated(input with { Overlay = overlay }) : new(this, attachments with { Overlay = overlay });
    }
    // The renderer's author composition binds named Material Programs. Callers must not mutate this array.
    internal ForwardMaterial[] PrivateMaterials=>OwnedScene.Materials;
    internal ForwardEnvironment? PrivateEnvironment => OwnedScene.Environment;
    internal RenderViews? PrivateViews => OwnedScene.Views;
    internal RenderSceneFrame WithMaterials(ForwardMaterial[] materials)
    {
        var scene = OwnedScene with { Materials = materials };
        var next = attachments with { Scene = scene };
        var previous = OwnedScene.Materials;
        if (materials.Length != previous.Length) return Revalidated(input with { Scene = scene.WithoutRetainedVersion() });
        if (cameraProof is null && OwnedScene.RetainedVersion is null) return Revalidated(input with { Scene = scene });
        bool instanceRulesChanged = false;
        for (int i = 0; i < materials.Length; i++)
        {
            if (materials[i]?.Id != previous[i].Id) return Revalidated(input with { Scene = scene.WithoutRetainedVersion() });
            instanceRulesChanged |= materials[i].Blend != previous[i].Blend ||
                materials[i].AuthorOrderedPremultiplied != previous[i].AuthorOrderedPremultiplied;
        }
        ValidateAttachmentBudget(scene);
        scene.ValidateMaterials();
        if (instanceRulesChanged) scene.ValidateInstanceMaterials();
        scene.ValidateViewReferences();
        return new(this, next);
    }

    private void ValidateAttachmentBudget(ForwardScene scene)
        => RenderSceneBudget.Validate(scene, checked((long)template.Ui.Length * 144));
    // Same meshes and instances as this frame: the full frame validation runs again, reusing only the exact
    // private mesh and vertex receipts (as WithCamera does). Without a proof the complete validator runs.
    private RenderSceneFrame Revalidated(ForwardFrameInput next)
    {
        if(cameraProof is null||!cameraProof.Matches(next))return new(next,CameraId,LightId,AuthoringRevision,ChangeImpact);
        var scene=next.Scene;int reused=0,scanned=0,meshes=0;
        bool ReuseVertices(ForwardInstance instance){if(cameraProof.ReuseVertices(instance,scene)){reused++;return true;}return false;}
        bool ProveBounds(ForwardInstance instance,Matrix4x4 clip,Matrix4x4 lightClip,Matrix4x4 normal)
        {if(cameraProof.ProveVertices(instance,scene,clip,lightClip,normal)){reused++;return true;}scanned++;return false;}
        bool ReuseMesh(ForwardMesh mesh){if(!cameraProof.ReuseMesh(mesh))return false;meshes++;return true;}
        var validated=ForwardFrameValidation.ValidateOwnedWithBounds(next,ReuseVertices,ReuseMesh,ProveBounds);
        return new(next,CameraId,LightId,AuthoringRevision,ChangeImpact,validated,cameraProof,reused,scanned,meshes);
    }
    private ForwardFrameInput CopyInput(Func<ForwardMesh[],ForwardMesh[]>? copyMeshes=null,Func<ForwardMaterial[],ForwardMaterial[]>? copyMaterials=null) => input with
    {
        Binding = IsPresentation ? input.Binding with { } : input.Binding,
        Scene = input.Scene with
        {
            RetainedVersion = null,
            Meshes = copyMeshes is null?input.Scene.Meshes.Select(RenderSceneBuilder.CopyMesh).ToArray():copyMeshes(input.Scene.Meshes),
            Materials = copyMaterials is null?input.Scene.Materials.Select(RenderSceneBuilder.CopyMaterial).ToArray():copyMaterials(input.Scene.Materials),
            Camera = IsPresentation ? input.Scene.Camera with { } : input.Scene.Camera,
            Views = IsPresentation ? input.Scene.Views?.CopyPresentationCameras() : input.Scene.Views,
            Instances = IsPresentation ? input.Scene.CopyRows().Select(row => row with { }).ToArray() : input.Scene.CopyRows()
        },
        Ui = input.Ui.ToArray()
    };
    // Only this immutable frame can issue the token. Neither a private copy nor the borrowed
    // snapshot can travel through a public ForwardFrameInput export.
    internal sealed class RenderInput
    {
        internal ForwardFrameInput Input { get; }
        internal bool IsPresentation => source.IsPresentation;
        internal bool BorrowsSnapshot => ReferenceEquals(Input, source.input);
        private readonly RenderSceneFrame source;
        private RenderInput(RenderSceneFrame source,ForwardFrameInput input) { this.source=source;Input=input; }
        internal static RenderInput Copy(RenderSceneFrame frame,Func<ForwardMesh[],ForwardMesh[]>? copyMeshes=null,Func<ForwardMaterial[],ForwardMaterial[]>? copyMaterials=null) => new(frame,frame.CopyInput(copyMeshes,copyMaterials));
        internal static RenderInput Borrow(RenderSceneFrame frame) => new(frame, frame.input);
        internal void Require(ForwardFrameInput candidate)
        {
            if (!ReferenceEquals(Input, candidate)) throw new RenderContractException("CPU_PREPARATION_INPUT");
        }
        // The copied arrays are private to this joined renderer owner. Reuse only a complete
        // prior validation receipt, after proving the copied mesh metadata and every payload
        // byte equal to the receipt's private source. Everything else takes the full validator.
        internal void Validate(ForwardFrameInput candidate)
        {
            Require(candidate);
            var proof=source.cameraProof;var original=source.input.Scene;var scene=candidate.Scene;
            if(proof is null||!proof.Matches(source.input)||scene.Meshes is null||scene.Instances is null
                ||scene.Meshes.Length!=original.Meshes.Length||!ReferenceEquals(scene.Camera,original.Camera)
                ||!ReferenceEquals(scene.DeviceBudget,original.DeviceBudget))
            {ForwardFrameValidation.Validate(candidate);return;}
            var matching=new Dictionary<ForwardMesh,bool>(ReferenceEqualityComparer.Instance);
            for(int i=0;i<scene.Meshes.Length;i++)
            {
                var copy=scene.Meshes[i];var prior=original.Meshes[i];if(copy is null||prior is null){ForwardFrameValidation.Validate(candidate);return;}
                bool same=proof.ReuseMesh(prior)&&copy.Id==prior.Id&&copy.AssetSha256==prior.AssetSha256
                    &&copy.SourceSymbol==prior.SourceSymbol&&copy.FixedTopologyMotion==prior.FixedTopologyMotion&&ReferenceEquals(copy.GpuSkinning,prior.GpuSkinning)&&ReferenceEquals(copy.GpuMorph,prior.GpuMorph)
                    &&copy.Vertices is not null&&copy.Indices is not null&&prior.Vertices is not null&&prior.Indices is not null
                    &&MemoryMarshal.AsBytes(copy.Vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(prior.Vertices.AsSpan()))
                    &&copy.Indices.AsSpan().SequenceEqual(prior.Indices.AsSpan());
                if(matching.TryGetValue(copy,out bool earlier))matching[copy]=earlier&&same;else matching.Add(copy,same);
            }
            var instances=new HashSet<ForwardInstance>(original.Instances,ReferenceEqualityComparer.Instance);
            bool ReuseMesh(ForwardMesh mesh)=>matching.TryGetValue(mesh,out bool same)&&same;
            bool ReuseVertices(ForwardInstance instance)=>instances.Contains(instance)
                &&instance.MeshIndex>=0&&instance.MeshIndex<scene.Meshes.Length
                &&ReuseMesh(scene.Meshes[instance.MeshIndex])&&proof.ReuseVertices(instance,original);
            bool ProveBounds(ForwardInstance instance,Matrix4x4 clip,Matrix4x4 lightClip,Matrix4x4 normal)
                =>instances.Contains(instance)&&instance.MeshIndex>=0&&instance.MeshIndex<scene.Meshes.Length
                    &&ReuseMesh(scene.Meshes[instance.MeshIndex])&&proof.ProveVertices(instance,original,clip,lightClip,normal);
            _=ForwardFrameValidation.ValidateOwnedWithBounds(candidate,ReuseVertices,ReuseMesh,ProveBounds);
        }
    }
    internal RenderInput CopyForRendering(Func<ForwardMesh[],ForwardMesh[]>? copyMeshes=null,Func<ForwardMaterial[],ForwardMaterial[]>? copyMaterials=null) => RenderInput.Copy(this,copyMeshes,copyMaterials);
    // An immutable frame always issues the same read-only receipt to the renderer.
    private RenderInput? borrowed;
    internal RenderInput BorrowForRendering()
    {
        if (Volatile.Read(ref borrowed) is { } prior) return prior;
        var value = RenderInput.Borrow(this);
        return Interlocked.CompareExchange(ref borrowed, value, null) ?? value;
    }
    public RenderSceneFrame WithTemporalReset(string reason)
    {var next=input with{TemporalResetReason=reason};return new(next,CameraId,LightId,AuthoringRevision,ChangeImpact);}
    /// <summary>Keep a declared Cascade selection view separate from this snapshot's raster camera. Null restores the raster-camera contract.</summary>
    public RenderSceneFrame WithDirectionalShadowSelectionCamera(ForwardCamera? camera)
    {var next=input with{Scene=input.Scene with{DirectionalShadowSelectionCamera=camera}};return new(next,CameraId,LightId,AuthoringRevision,ChangeImpact);}

    /// <summary>Replace the known explicit Material Shadow bindings with validated values of the same producer layout.
    /// A frame using only library-default bindings is unchanged. Camera and Simulation identity remain caller-owned.
    /// This CPU snapshot helper does not update a live renderer or silently accept a different producer.</summary>
    public RenderSceneFrame WithDirectionalShadowValues(RenderDirectionalShadow values)
    {
        ArgumentNullException.ThrowIfNull(values);RenderDirectionalShadow.RejectForwardDrawOptions(values,"material shadow values");
        var known=input.Scene.Materials.SelectMany(m=>m.ProgramBinding?.Shadows.Values??Enumerable.Empty<RenderDirectionalShadow>()).ToArray();
        if(known.Length==0)return this;
        if(known.Any(s=>!s.HasSameLayout(values)))throw new RenderContractException("RENDER_SHADOW_VALUES_LAYOUT");
        if(known.Select(s=>s.ContentSha256).Distinct(StringComparer.Ordinal).Count()!=1)throw new RenderContractException("RENDER_SHADOW_VALUES_BINDINGS");
        if(known[0].ContentSha256==values.ContentSha256)return this;
        var materials=input.Scene.Materials.Select(m=>m.ProgramBinding is not{} binding||binding.Shadows.Count==0?m:m with
        {ProgramBinding=binding.WithShadows(binding.Shadows.ToDictionary(p=>p.Key,_=>values,StringComparer.Ordinal))}).ToArray();
        var next=input with{Scene=input.Scene with{Materials=materials}};
        return new(next,CameraId,LightId,checked(AuthoringRevision+1),RenderSceneChangeImpact.Values);
    }
}
