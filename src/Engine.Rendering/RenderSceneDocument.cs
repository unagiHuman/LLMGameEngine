using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>
/// An owned, backend-neutral export of the existing Forward Scene contract. It accepts the current
/// default PBR materials and owned custom Surface bindings. Uncooked Material program definitions
/// and field producer declarations belong to the separately owned common plan.
/// </summary>
public sealed partial class RenderSceneDocument
{
    public const int SchemaVersion = 1;
    public const int MaximumInstanceCapacity = 4096;
    public const long MaximumOwnedBytes = 64L * 1024 * 1024;
    public const int MaximumJsonUtf8Bytes = 128 * 1024 * 1024;
    private readonly ForwardScene scene;
    public Vector4 ClearColor { get; }
    public bool ShadowEnabled { get; }
    public string? ShadowSceneId { get; }
    /// <summary>Mesh/index and texture payload bytes. JSON and GPU driver overhead are separate.</summary>
    public long OwnedBytes { get; }
    public string CanonicalJson { get; }
    public string Sha256 { get; }
    public int JsonSchemaVersion => scene.Views is { } views ? (views.MainLayers is not null ? 21 : views.OutputViews.Count != 0 ? 20 : views.CubeCapture is not null ? 19 : views.Views.Any(view => view.Reflection is not null) ? 18 : 17)
        : scene.DeviceBudget is not null ? 10 : HasShadowFields ? 16 : HasLightingFields ? 15 : HasRasterFields ? 14 : HasInstanceFields ? 13 : HasVertexFields ? 12 : HasPbrFields ? 11 : LegacyJsonSchemaVersion;
    internal bool HasLightingFields => scene.Lighting is { Count: > 0 };
    internal bool HasShadowFields => scene.Lighting?.LocalShadows.Count > 0 || scene.Instances.Any(instance => !instance.ReceiveShadow);
    internal bool HasRasterFields => scene.Materials.Any(material => material.RasterState != default) || scene.Instances.Any(instance => instance.RenderOrder != 0);
    internal bool HasInstanceFields => scene.Instances.Any(instance => instance.HasInstanceValues);
    internal bool HasVertexFields => scene.Meshes.Any(mesh => mesh.HasVertexStreams) || scene.Materials.Any(material => material.VertexColors);
    internal bool HasPbrFields => scene.Meshes.Any(mesh => !mesh.TangentData.IsEmpty) || scene.Materials.Any(material => material.PbrMaps is not null);
    internal int LegacyJsonSchemaVersion => scene.GpuGrassPopulation is not null ? 9 : scene.GpuGrassWindTick is not null ? 8 : scene.LodCrossfadeEnabled ? 7 : scene.Materials.Any(m => m.ProgramBinding?.Lighting is not null) ? 6 : scene.Materials.Any(m => m.BaseTexture is {HasLegacySampler:false} || m.ProgramBinding?.Textures.Values.Any(t=>!t.HasLegacySampler)==true) ? 5
        : scene.Meshes.Any(m => m.FixedTopologyMotion) || scene.Materials.Any(m => m.ProgramBinding?.Shadows.Count > 0) ? 4 : ShadowSceneId is not null ? 3 : scene.Materials.Any(m => m.ProgramBinding is not null) ? 2 : SchemaVersion;

    private RenderSceneDocument(ForwardScene source, Vector4 clearColor, bool shadowEnabled, string? shadowSceneId)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (shadowSceneId is not null) RenderLight.ValidateId(shadowSceneId);
        if (!RenderMath.Finite(clearColor)) throw new RenderContractException("SCENE_DOCUMENT_CLEAR");
        if (source.Meshes is null || source.Materials is null || source.Instances is null || source.Camera is null
            || source.Meshes.Any(m => m is null) || source.Materials.Any(m => m is null) || source.Instances.Any(i => i is null))
            throw new RenderContractException("SCENE_NULL");
        if (source.Meshes.Any(m => m.GpuMorph is not null))
            throw new RenderContractException("GPU_MORPH_SCENE_DOCUMENT_UNSUPPORTED", "Import glTF and recreate the GPU morph binding at runtime.");
        if (source.Meshes.Any(m => m.GpuSkinning is not null))
            throw new RenderContractException("GPU_SKIN_SCENE_DOCUMENT_UNSUPPORTED", "Export glTF and the animation state, then recreate the GPU binding at runtime.");
        if (source.Instances.Any(instance => instance.RetainedLayers is not null || instance.RetainedShadow is not null))
            throw new RenderContractException("RETAINED_SCENE_DOCUMENT_UNSUPPORTED",
                "Recreate retained set layers and shadow caster declarations in the runtime scene.");
        if (source.Meshes.Length<1||source.Materials.Length<1||source.Instances.Length<1||source.DeviceBudget is null&&(source.Meshes.Length>128||source.Materials.Length>128||source.Instances.Length>4096))
            throw ForwardScene.SceneBoundsError(source.Meshes, source.Materials, source.Instances, source.DeviceBudget);
        foreach (var mesh in source.Meshes)
            RenderSceneBudget.Mesh(mesh.Vertices?.Length ?? 0, mesh.Indices?.Length ?? 0, source.DeviceBudget, mesh.Id);
        foreach (var material in source.Materials)
            if (material.BaseColorSrgbRgba is not { Length: 4 }) throw new RenderContractException("MATERIAL_UNSUPPORTED");
        RenderSceneBudget.Validate(source);
        if (PayloadBytes(source) > (source.DeviceBudget?.InputBytes??MaximumOwnedBytes)) throw new RenderContractException("SCENE_DOCUMENT_OWNED_BUDGET");
        // Validate the exact private arrays that will be exported. Concurrent caller mutation cannot
        // change an accepted document after this point, or race a prior external-array validation.
        var owned = Copy(source);
        OwnedBytes = PayloadBytes(owned);
        if (OwnedBytes > (source.DeviceBudget?.InputBytes??MaximumOwnedBytes)) throw new RenderContractException("SCENE_DOCUMENT_OWNED_BUDGET");
        owned.Validate();
        foreach (var mesh in owned.Meshes) Id(mesh.Id);
        foreach (var material in owned.Materials)
        {
            Id(material.Id);
            if (material.ProgramBinding is { } binding) ValidateExportBinding(binding);
            if (material.ImportSourceSha256?.Length > 4096 || material.ImportTextureSha256?.Length > 4096 || material.ImportAdapter?.Length > 4096)
                throw new RenderContractException("SCENE_DOCUMENT_TEXT");
        }
        foreach (var instance in owned.Instances)
        {
            Id(instance.SourceEntityId);
            if (instance.MotionIdentity is not null) Id(instance.MotionIdentity);
        }
        scene = owned; ClearColor = clearColor; ShadowEnabled = shadowEnabled; ShadowSceneId = shadowSceneId;
        CanonicalJson = RenderSceneDocumentJson.Write(this);
        if (Encoding.UTF8.GetByteCount(CanonicalJson) > (source.DeviceBudget?.InputBytes ?? MaximumJsonUtf8Bytes)) throw new RenderContractException("SCENE_DOCUMENT_JSON_BUDGET");
        Sha256 = ShaderTypes.Hash(CanonicalJson);
    }

    public static RenderSceneDocument FromScene(ForwardScene scene, Vector4? clearColor = null, bool shadowEnabled = false, string? shadowSceneId = null)
        => new(scene, clearColor ?? new Vector4(.02f, .025f, .04f, 1), shadowEnabled, shadowSceneId);

    /// <summary>Returns new mutable mesh/index/material arrays for the existing Windows renderer.</summary>
    public ForwardScene ToForwardScene() => Copy(scene);

    public RenderTargetCheckResult Check(string target, string? executionProfile = null)
        => Check(scene, target, executionProfile, ShadowEnabled);

    /// <summary>Checks the Scene and the complete plan together, including generated vertex count and rigid World.</summary>
    public RenderTargetCheckResult Check(RenderAuthoringPlan plan, string target, string? executionProfile = null)
        => CheckCore(scene, target, executionProfile, ShadowEnabled, plan, ShadowSceneId);

    /// <summary>Checks an existing Scene before export; custom programs receive a target diagnostic rather than being discarded.</summary>
    public static RenderTargetCheckResult Check(ForwardScene scene, string target, string? executionProfile = null, bool shadowEnabled = false)
        => CheckCore(scene, target, executionProfile, shadowEnabled, null);

    /// <summary>Check caller Scene values against an owned common declaration before any Shader cook.</summary>
    public static RenderTargetCheckResult Check(ForwardScene scene, RenderAuthoringPlan plan, string target, string? executionProfile = null, bool shadowEnabled = false, string? shadowSceneId = null)
        => CheckCore(scene, target, executionProfile, shadowEnabled, plan, shadowSceneId);

    private static RenderTargetCheckResult CheckCore(ForwardScene scene, string target, string? profile, bool shadows, RenderAuthoringPlan? plan, string? shadowSceneId = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        // Scene-only checks use a minimal complete default plan. They do not certify a separately authored plan.
        if (plan is null) { var builder = new RenderAuthoringBuilder(); plan = builder.Build(builder.ToneMap("scene-check-tone", builder.SceneColor)); }
        var coverage = RenderTargetSupport.Check(plan, target, profile);
        var diagnostics = coverage.Diagnostics.ToList();
        void Reject(string code, string message, string subject, string expected, string actual)
        {
            if (diagnostics.Count < RenderTargetSupport.MaximumDiagnostics)
                diagnostics.Add(RenderingAuthoringDiagnostics.Create(code, message, subject, expected, actual,
                    "Retain the Windows Scene or use declarations supported by the selected target profile.", target: target, connectionPath: [subject]));
        }
        try { scene.Validate(); }
        catch (RenderContractException error) { Reject(error.Code, "The source Scene violates the existing Forward contract.", "scene", "valid ForwardScene", error.Code); }
        if (diagnostics.Any(d => d.Subject == "scene")) return Result();
        if (coverage.CanonicalTarget != "windows" || plan.InspectGBuffer() is not null)
            foreach (var material in scene.Materials)
            {
                if (material.BaseTexture?.IsBlockCompressed == true ||
                    material.PbrMaps?.Images().Any(row => row.Map.Texture.IsBlockCompressed) == true ||
                    material.ProgramBinding?.Textures.Values.Any(texture => texture.IsBlockCompressed) == true)
                    Reject(coverage.CanonicalTarget == "webgpu" ? "TARGET_WEBGPU_BLOCK_TEXTURE_UNSUPPORTED" : "TARGET_BLOCK_TEXTURE_FORWARD",
                        "Block-compressed textures require Windows Forward.", "material:" + material.Id, "Windows Forward", target);
            }
        if (scene.Views is not null && (coverage.CanonicalTarget != "windows" || plan.InspectGBuffer() is not null))
            Reject("TARGET_RENDER_VIEWS_FORWARD", "Additional render views require Windows Forward.", "scene:views", "Windows Forward", target);
        if (scene.Lighting is { Count: > 0 } && (coverage.CanonicalTarget != "windows" || plan.InspectGBuffer() is not null))
            Reject("TARGET_FORWARD_SCENE_LIGHTING", "Additional Forward scene lights require Windows Forward.", "scene:lighting", "Windows Forward", target);
        if (coverage.CanonicalTarget != "windows" || plan.InspectGBuffer() is not null)
        {
            if (scene.Instances.Any(instance => instance.RetainedShadow is not null))
                Reject(coverage.CanonicalTarget == "webgpu" ? "TARGET_WEBGPU_RETAINED_SHADOW_UNSUPPORTED" : "TARGET_RETAINED_SHADOW_FORWARD",
                    "Retained shadow casters require Windows Vulkan Forward.", "scene:retainedShadow", "Windows Forward", target);
            if (scene.Instances.Any(instance => instance.RetainedLayers is not null))
                Reject("TARGET_RETAINED_LAYERS_FORWARD", "Retained set layers require Windows Vulkan Forward.",
                    "scene:retainedLayers", "Windows Forward", target);
            foreach (var material in scene.Materials.Where(material => material.CullWithVertexDisplacement))
                Reject("MATERIAL_VERTEX_CULL_DECLARATION", $"Material '{material.Id}' requires Windows Forward to cull displaced vertices.",
                    "material:" + material.Id, "Windows Forward", target);
            foreach (var material in scene.Materials.Where(material => material.ShadowPcfRadius.HasValue))
                Reject(ForwardMaterial.ShadowPcfRadiusUnsupportedCode,
                    $"Material '{material.Id}' sets ShadowPcfRadius, which requires Windows Forward.", "material:" + material.Id, "Windows Forward", target);
            if (scene.Lighting?.RectAreaLights.Count > 0)
                Reject("TARGET_FORWARD_RECT_AREA_UNSUPPORTED", "LTC rectangle lights require Windows Forward.", "scene:rectArea", "Windows Forward", target);
            if (scene.Lighting?.SpotCookies.Count > 0)
                Reject(coverage.CanonicalTarget == "webgpu" ? "TARGET_WEBGPU_SPOT_COOKIE_UNSUPPORTED" : "TARGET_FORWARD_SPOT_COOKIE",
                    "Projected spot cookies require Windows Forward.", "scene:spotCookies", "Windows Forward", target);
            if (scene.Lighting?.LocalShadows.Count > 0)
                Reject(coverage.CanonicalTarget == "webgpu" && scene.Lighting.LocalShadows.Values.Any(shadow => shadow.Filter != ForwardLocalShadowFilter.Legacy)
                    ? "TARGET_WEBGPU_LOCAL_SHADOW_FILTER_UNSUPPORTED" : "TARGET_FORWARD_LOCAL_SHADOWS",
                    "Forward light shadow arrays require Windows Forward.", "scene:localShadows", "Windows Forward", target);
            foreach (var instance in scene.Instances.Where(instance => !instance.ReceiveShadow))
                Reject("TARGET_FORWARD_RECEIVE_SHADOW", $"Instance '{instance.SourceEntityId}' opts out of shadow receiving.", "instance:" + instance.SourceEntityId, "Windows Forward", target);
            foreach (var material in scene.Materials.Where(material => material.RasterState != default))
                Reject(material.RasterState.Wireframe && coverage.CanonicalTarget == "webgpu"
                    ? "TARGET_WEBGPU_WIREFRAME_UNSUPPORTED" : "TARGET_MATERIAL_RASTER_STATE_FORWARD",
                    $"Material '{material.Id}' uses explicit raster settings.", "material:" + material.Id, "Windows Forward", target);
            foreach (var instance in scene.Instances.Where(instance => instance.RenderOrder != 0))
                Reject("TARGET_INSTANCE_RENDER_ORDER_FORWARD", $"Instance '{instance.SourceEntityId}' uses an explicit render order.", "instance:" + instance.SourceEntityId, "Windows Forward", target);
        }
        if (coverage.CanonicalTarget != "windows" || plan.InspectGBuffer() is not null)
        {
            var instanced = scene.Instances.FirstOrDefault(instance => instance.HasInstanceValues);
            if (instanced is not null)
                Reject("TARGET_INSTANCE_STREAMS_FORWARD", $"Instance '{instanced.SourceEntityId}' uses an instance collection, tint or named attributes.", "instance:" + instanced.SourceEntityId, "Windows Forward", target);
            foreach (var mesh in scene.Meshes.Where(mesh => mesh.HasVertexStreams))
                Reject("TARGET_VERTEX_STREAMS_FORWARD", $"Mesh '{mesh.Id}' uses vertex colors or named vertex attributes.", "mesh:" + mesh.Id, "Windows Forward", target);
            foreach (var material in scene.Materials.Where(material => material.VertexColors))
                Reject("TARGET_VERTEX_COLORS_FORWARD", $"Material '{material.Id}' enables vertex colors.", "material:" + material.Id, "Windows Forward", target);
        }
        if (coverage.CanonicalTarget != "windows" || plan.InspectGBuffer() is not null)
            foreach (var material in scene.Materials.Where(material => material.PbrMaps is not null))
                Reject(coverage.CanonicalTarget == "webgpu" && material.PbrMaps!.ShadowOnly ? "TARGET_WEBGPU_SHADOW_MATERIAL_UNSUPPORTED" : (coverage.CanonicalTarget == "webgpu", material.PbrMaps!.Unlit,
                    material.PbrMaps.DielectricSpecular is not null || material.PbrMaps.Clearcoat is not null || material.PbrMaps.Transmission is not null || material.PbrMaps.Sheen is not null || material.PbrMaps.Anisotropy is not null || material.PbrMaps.Iridescence is not null) switch
                    {
                        (true, true, _) => "TARGET_WEBGPU_STANDARD_UNLIT_UNSUPPORTED",
                        (true, _, true) => "TARGET_WEBGPU_PHYSICAL_MATERIAL_UNSUPPORTED",
                        _ => "TARGET_STANDARD_PBR_MAPS_FORWARD"
                    },
                    "Standard PBR maps require Windows Forward.", "material:" + material.Id, "Windows Forward", target);
        if(scene.GpuGrassWindTick is not null){
            if(plan.InspectGBuffer()?.Layout.ContentSha256!=RenderGBufferLayout.StandardHalf.ContentSha256||plan.UsesMotion||plan.InspectLayers().Length>0||plan.InspectGeometryInputs().Length>0)Reject("GRASS_WIND_PIPELINE","GPU grass requires the opaque StandardHalf GBuffer without Motion or generated geometry.","scene:grass","StandardHalf","unsupported pipeline");
            foreach(var i in scene.Instances.Where(i=>i.GpuGrassWind))if(scene.Materials[i.MaterialIndex].ProgramBinding is not{} binding||!plan.InspectMaterialPrograms().Any(p=>p.Id==binding.ProgramId&&RenderGrassWind.IsMaterial(p.Fragment)))Reject("GRASS_WIND_MATERIAL","GPU grass must bind its explicit shared color/caster vertex profile.","instance:"+i.SourceEntityId,"GPU grass material","other material");
        }
        if(scene.GpuGrassPopulation is{} grassPopulation){if(plan.InspectShadows().Length!=1||plan.InspectShadows()[0].Definition.IsCascaded)Reject("GRASS_POPULATION_SINGLE_SHADOW","GPU grass population requires one explicit directional map.","scene:grass","single map","other");foreach(var b in grassPopulation.Batches){var binding=scene.Materials.Single(m=>m.Id==b.MaterialId).ProgramBinding!;if(!plan.InspectMaterialPrograms().Any(p=>p.Id==binding.ProgramId&&RenderGrassPopulation.IsMaterial(p.Fragment)))Reject("GRASS_POPULATION_PROGRAM","GPU population requires its cooked placement/compaction profile.","scene:grass","indirect grass program",binding.ProgramId);}}
        if(scene.LodCrossfadeEnabled&&plan.InspectMaterialPrograms().Any(p=>MaterialShaderAuthoring.CastsMaskedShadow(p.Fragment)))
            Reject("MASKED_SHADOW_LOD_CROSSFADE_UNSUPPORTED","Masked caster coverage currently requires discrete LOD selection.","scene:lod","discrete Mesh selection","coverage crossfade");
        if(scene.LodCrossfadeEnabled&&(plan.InspectGBuffer() is null||plan.InspectGBuffer()!.Layout.UsesDeformationMotion||plan.InspectLayers().Length>0||plan.InspectGeometryInputs().Length>0))Reject("LOD_CROSSFADE_PIPELINE","LOD coverage transitions require the opaque immutable-topology GBuffer path.","scene:lod","opaque GBuffer with rigid Motion rejecting transitioning objects, without generated geometry / layers","unsupported combination");
        foreach(var alpha in plan.InspectPasses().Where(p=>p.TransparentSelection is not null))
        {
            if(scene.Materials.Any(m=>!RenderSceneTransparency.IsSorted(m.Blend)&&m.ProgramBinding?.ProgramId==alpha.Id))Reject("SORTED_ALPHA_OPAQUE_PROGRAM","An opaque material cannot use the transparent phase program.","scene:alpha", "opaque programs on opaque materials",alpha.Id);
            foreach(var material in scene.Materials.Where(m=>RenderSceneTransparency.IsSorted(m.Blend)))
            {
                if(material.ProgramBinding is {} binding?binding.ProgramId!=alpha.Id:MaterialShaderAuthoring.IsBound(alpha.Program!)||plan.InspectMaterialPrograms().Any(p=>p.Id==alpha.Id))
                    Reject("SORTED_ALPHA_MATERIAL_BINDING","Transparent bindings must resolve the exact phase program.","material:"+material.Id,alpha.Id,material.ProgramBinding?.ProgramId??"missing");
            }
            var selected=alpha.TransparentSelection!.ObjectIds.ToHashSet();var actual=scene.Instances.Select(i=>i.ObjectId).ToHashSet();
            if(selected.Any(id=>!actual.Contains(id))||scene.Instances.Any(i=>selected.Contains(i.ObjectId)!=RenderSceneTransparency.IsSorted(scene.Materials[i.MaterialIndex].Blend)||selected.Contains(i.ObjectId)&&i.CastShadow))
                Reject("SORTED_ALPHA_SCENE_SELECTION","The explicit alpha selection must contain every transparent object and no opaque object; transparent shadow casting is unsupported.","scene:alpha","exact transparent ObjectIds without transparent casters","mismatch");
        }
        foreach (var material in scene.Materials)
        {
            if (material.ProgramBinding is not { } binding || !binding.Textures.Values.Any(texture => !texture.HasLegacySampler)) continue;
            var definition = plan.InspectMaterialPrograms().FirstOrDefault(program => program.Id == binding.ProgramId);
            foreach (var (name, texture) in binding.Textures.Where(pair => !pair.Value.HasLegacySampler))
            {
                if (coverage.CanonicalTarget == "windows" && plan.InspectGBuffer() is null && texture.Sampler.HasLegacyFiltering
                    && definition is not null && MaterialShaderAuthoring.SamplesImageImplicitly(definition.Fragment, name)) continue;
                Reject("TARGET_BOUND_TEXTURE_SAMPLER_UNSUPPORTED", $"Named image '{name}' requires a legacy sampler or an anisotropic Windows Forward image sample.",
                    "material:" + material.Id, "supported named texture sampler", "independent named texture sampler");
            }
        }
        if (plan.InspectGBuffer() is not null || plan.UsesMotion || plan.InspectPasses().Any(p => p.Program is { } program && RenderViewInputs.RequiresView(program)))
        {
            try { _ = RenderViewInputs.Create(scene.Camera); }
            catch (RenderContractException error) { Reject(error.Code, "The authored View requires a finite invertible source Camera.", "scene:camera", "finite invertible ViewProjection", error.Code); }
        }
        if (plan.UsesMotion)
        {
            foreach (var instance in scene.Instances)
            {
                string subject = "instance:" + instance.SourceEntityId;
                if (string.IsNullOrWhiteSpace(instance.MotionIdentity))
                    Reject("MOTION_IDENTITY_REQUIRED", "Motion requires an explicit stable instance incarnation.", subject, "nonempty MotionIdentity <= 256 characters", instance.MotionIdentity ?? "null");
                else if (instance.MotionIdentity.Length > 256)
                    Reject("MOTION_IDENTITY", "Motion requires a bounded instance incarnation.", subject, "MotionIdentity <= 256 characters", instance.MotionIdentity.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var world = instance.World;
                if (world.M14 != 0 || world.M24 != 0 || world.M34 != 0 || world.M44 != 1)
                    Reject("MOTION_WORLD_AFFINE", "Rigid Motion requires the existing affine World contract.", subject, "affine invertible World", "non-affine World");
            }
        }
        if (coverage.CanonicalTarget == "webgpu")
        {
            if(scene.DeviceBudget is not null)Reject("WEBGPU_DEVICE_BUDGET_UNSUPPORTED","Sceneの明示予算はVulkan専用です。","scene:budget","旧preset","DeviceBudget");
            foreach(var material in scene.Materials)
                if(material.BaseTexture is {HasLegacySampler:false}||material.ProgramBinding?.Textures.Values.Any(t=>!t.HasLegacySampler)==true)
                    Reject("TARGET_TEXTURE_SAMPLER_UNSUPPORTED","The current WebGPU packet does not yet encode independent samplers.","material:"+material.Id,"legacy sampler","independent sampler");
            if (scene.Instances.Length > MaximumInstanceCapacity) Reject("TARGET_SCENE_INSTANCE_CAPACITY", "The common WebGPU Scene exceeds its declared bounded instance capacity.", "scene:instances", "1..4096", scene.Instances.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var mesh in scene.Meshes.Where(m => m.FixedTopologyMotion))
            {
                if (plan.InspectGBuffer()?.Layout.UsesDeformationMotion != true || !plan.UsesMotion) Reject("CPU_DEFORMATION_PIPELINE_MOTION_REQUIRED", "CPU deformation requires the declared primary prior-world plane and Motion consumer.", "mesh:" + mesh.Id, "primary Deformation layout and Motion", "missing");
                if (scene.Instances.Count(i => i.MeshIndex == System.Array.IndexOf(scene.Meshes, mesh)) != 1) Reject("CPU_DEFORMATION_SINGLE_INSTANCE_REQUIRED", "A fixed topology mesh requires one stable current incarnation.", "mesh:" + mesh.Id, "one instance", "multiple or absent");
                if (plan.InspectGeometryInputs().Any(g => g.MeshId == mesh.Id)) Reject("CPU_DEFORMATION_GPU_STREAM_UNSUPPORTED", "CPU deformation cannot substitute a generated GPU stream.", "mesh:" + mesh.Id, "CPU indexed vertices", "generated stream");
            }
            if (shadows && plan.InspectShadows().Length == 0) Reject("TARGET_SCENE_SHADOW_UNSUPPORTED", "The common WebGPU Scene does not execute directional Shadow maps.", "scene:shadow", "ShadowEnabled=false", "true");
            if (scene.DirectionalShadowSelectionCamera is not null && !plan.InspectShadows().Any(s => s.Definition.IsCascaded)) Reject("TARGET_SCENE_SHADOW_SELECTION_UNSUPPORTED", "The common WebGPU Scene has no directional Cascade selection input.", "scene:shadow-selection-camera", "null", "declared");
            if (!plan.UsesMotion && scene.Camera.JitterPixels != Vector2.Zero) Reject("TARGET_SCENE_CAMERA_JITTER_UNSUPPORTED", "The common WebGPU Scene does not apply extent-dependent Camera jitter.", "scene:camera", "JitterPixels=(0,0)", scene.Camera.JitterPixels.ToString());
            foreach (var material in scene.Materials)
            {
                if (material.Blend != ForwardMaterialBlend.Opaque && !RenderSceneTransparency.IsSorted(material.Blend)) Reject("TARGET_SCENE_BLEND_UNSUPPORTED", "The common WebGPU Scene accepts opaque or sorted default alpha materials.", "material:" + material.Id, "Opaque/AlphaBlend/AlphaAdditive", material.Blend.ToString());
                if(RenderSceneTransparency.IsSorted(material.Blend)&&(scene.Instances.Length>32||scene.Meshes.Any(m=>m.FixedTopologyMotion)||(plan.InspectGBuffer() is not null&&!plan.InspectPasses().Any(p=>p.TransparentSelection is not null))||plan.UsesMotion||plan.InspectLayers().Length!=0||material.ProgramBinding is not null&&material.ProgramBinding.ProgramId!=plan.InspectPasses().SingleOrDefault(p=>p.TransparentSelection is not null)?.Id))
                    Reject("TARGET_SCENE_ALPHA_FORWARD_REQUIRED","Sorted alpha currently requires default Forward HDR composition.","material:"+material.Id,"default Forward HDR","GBuffer/Motion/Layer/custom program");
            }
        }
        foreach (var shadow in plan.InspectShadows())
        {
            if (!shadows || shadowSceneId != shadow.Definition.SceneId)
                Reject("AUTHORING_SHADOW_SCENE_ID", "An owned Shadow producer must name the explicitly enabled Scene document.", "shadow:" + shadow.Id, shadow.Definition.SceneId, shadowSceneId ?? "missing ShadowSceneId");
            if (shadow.Definition.IsCascaded && !shadow.Definition.MatchesSelectionView(scene.DirectionalShadowSelectionCamera ?? scene.Camera))
                Reject("RENDER_SHADOW_CASCADE_VIEW_MISMATCH", "Cascade selection must match its captured Camera.", "shadow:" + shadow.Id, "captured selection View", "changed Camera");
        }
        if (plan.InspectShadows().Length != 0)
        {
            try { RenderAuthoringShadowGeometry.Validate(scene, plan); }
            catch (RenderContractException error) { Reject(error.Code, "Shadow casters require affine finite conservative clip bounds.", "scene:shadow-casters", "w=1; absolute envelope <= float.MaxValue/64", error.Code); }
        }
        ValidateMaterialBindings(scene, plan, coverage.CanonicalTarget, Reject);
        foreach (var layer in plan.InspectLayers())
            foreach (uint id in layer.Selection.ObjectIds)
                if (!scene.Instances.Any(i => i.ObjectId == id))
                    Reject("AUTHORING_LAYER_OBJECT_ID", "Every selected or excluded ObjectId must exist in the current Scene.", "layer:" + layer.Id, "current Scene ObjectId", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var geometry in plan.InspectGeometryInputs())
        {
            var mesh = scene.Meshes.FirstOrDefault(m => m.Id == geometry.MeshId);
            if (mesh is null) { Reject("TARGET_SCENE_GEOMETRY_MESH_MISSING", "A generated Geometry input must name an exported Scene mesh.", "mesh:" + geometry.MeshId, "Scene mesh", "missing"); continue; }
            var buffer = plan.InspectBuffers().FirstOrDefault(b => b.ResourceId == geometry.ResourceId);
            if (buffer is null || buffer.Extent.Width == 0 || (long)buffer.Extent.Width * buffer.Extent.Height != (long)mesh.Vertices.Length * 2)
                Reject("TARGET_SCENE_GEOMETRY_VERTEX_COUNT", "The fixed generated stream must match the exported mesh vertex count.", "mesh:" + mesh.Id, (mesh.Vertices.Length * 2L).ToString(System.Globalization.CultureInfo.InvariantCulture) + " RGBA32 elements", buffer is null ? "missing" : buffer.Extent.ToString());
            if (coverage.CanonicalTarget == "webgpu")
                foreach (var instance in scene.Instances.Where(i => scene.Meshes[i.MeshIndex].Id == mesh.Id))
                    if (!Rigid(instance.World)) Reject("TARGET_SCENE_GEOMETRY_RIGID_WORLD_REQUIRED", "Generated Geometry in the common WebGPU profile uses a rigid affine World transform.", "instance:" + instance.SourceEntityId, "rigid affine World", "non-rigid World");
            if (geometry.WorldGrid is { } grid)
            {
                try { RenderAuthoringGeometryMotion.ValidateWorldGridScene(scene, mesh, grid); }
                catch (RenderContractException error) { Reject(error.Code, "Fixed-grid deformation requires the exact indexed topology, normalized UV and one identity-World incarnation.", "mesh:" + mesh.Id,
                    "fixed indexed grid; normalized UV; single matching ObjectId with identity World", error.Code); }
            }
        }
        return Result();
        RenderTargetCheckResult Result() => new(coverage.Target, coverage.CanonicalTarget, coverage.Backend, coverage.ShaderTarget,
            coverage.CompilerImplemented, coverage.RuntimeImplemented, coverage.ShaderCompileCompatible,
            coverage.CanExecute && diagnostics.Count == coverage.Diagnostics.Length, profile, diagnostics, coverage.StorageBufferBudgets);
    }

    /// <summary>
    /// Produces the checked Browser packet. The exact packet body and its SHA256 are retained in the envelope;
    /// the 52/40-float renderer ABI is generated here rather than authored by the caller.
    /// </summary>
    public string ToWebGpuPacketJson() => ToWebGpuPacketJson(null);

    /// <summary>Resolve custom Material program definitions and same-owner field metadata before producing the Browser packet.</summary>
    public string ToWebGpuPacketJson(RenderAuthoringPlan? plan) => ToWebGpuPacketJsonCore(plan, null, null);

    /// <summary>Export a Motion frame with the existing validated Binding. Only small render identity fields are sent;
    /// simulation CanonicalState is never part of the Browser packet. Previous successful frames remain renderer-owned.</summary>
    public string ToWebGpuPacketJson(RenderAuthoringPlan plan, ForwardBinding binding, string? resetReason = null)
    {
        ArgumentNullException.ThrowIfNull(plan); ArgumentNullException.ThrowIfNull(binding);
        ForwardFrameValidation.Validate(new(binding, scene, "Desktop", ShadowEnabled, false, []) { TemporalResetReason = resetReason });
        if (binding.RunId.Length > 4096) throw new RenderContractException("SCENE_DOCUMENT_MOTION_BINDING");
        return ToWebGpuPacketJsonCore(plan, binding, resetReason);
    }

    private string ToWebGpuPacketJsonCore(RenderAuthoringPlan? plan, ForwardBinding? binding, string? resetReason)
    {
        bool alpha=scene.Materials.Any(m=>RenderSceneTransparency.IsSorted(m.Blend));
        bool motion = plan?.UsesMotion == true; bool shadow = plan?.InspectShadows().Length > 0;
        bool lod=scene.LodCrossfadeEnabled,grass=scene.GpuGrassWindTick is not null;
        bool extended = grass || lod || alpha&&scene.Materials.Any(m=>RenderSceneTransparency.IsSorted(m.Blend)&&m.ProgramBinding is not null) || scene.Instances.Length > 32 || scene.Meshes.Any(m => m.FixedTopologyMotion) || scene.Materials.Any(m => m.ProgramBinding?.Shadows.Count > 0);
        int capacity = 32; while (capacity < scene.Instances.Length*(lod?2:1)) capacity *= 2;
        if (motion && binding is null) throw new RenderContractException("SCENE_DOCUMENT_MOTION_BINDING_REQUIRED");
        var check = plan is null ? Check("webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile) : Check(plan, "webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile);
        if (!check.CanExecute) throw new RenderContractException(check.Diagnostics.First().Code);
        string body = RenderSceneDocumentJson.Json(writer =>
        {
            writer.WriteStartObject(); if (extended) writer.WriteNumber("instanceCapacity", capacity); if(lod)writer.WriteBoolean("lodCrossfadeEnabled",true);if(grass)writer.WriteBoolean("gpuGrassWindEnabled",true);if(scene.GpuGrassPopulation is{} population){writer.WritePropertyName("gpuGrassPopulation");writer.WriteRawValue(population.CanonicalJson);writer.WriteStartArray("gpuGrassPalette");foreach(var b in population.Batches){var m=scene.Materials.Single(m=>m.Id==b.MaterialId);var c=m.BaseColorLinear;writer.WriteStartArray();foreach(float value in new[]{c.X,c.Y,c.Z,c.W,m.Metallic,m.Roughness,m.BaseTexture?.Sampler.FilterCode??0,m.BaseTexture?.Sampler.AddressCode??0})writer.WriteNumberValue(value);writer.WriteEndArray();}writer.WriteEndArray();}writer.WriteStartArray("meshes");
            foreach (var mesh in scene.Meshes)
            {
                writer.WriteStartObject(); writer.WriteString("name", mesh.Id);
                if (extended) writer.WriteBoolean("fixedTopologyMotion", mesh.FixedTopologyMotion);
                RenderSceneDocumentJson.Numbers(writer, "vertices", mesh.Vertices.SelectMany(v => new[] { v.Position.X, v.Position.Y, v.Position.Z, v.Normal.X, v.Normal.Y, v.Normal.Z, v.Uv.X, v.Uv.Y }));
                writer.WriteStartArray("indices"); foreach (uint index in mesh.Indices) writer.WriteNumberValue(index); writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("materials");
            foreach (var material in scene.Materials)
            {
                writer.WriteStartObject(); writer.WriteString("id", material.Id);
                if(alpha||lod||grass)writer.WriteString("blend",material.Blend.ToString());
                RenderSceneDocumentJson.Texture(writer, "texture", material.BaseTexture ?? new Texture2DAsset(1, 1, material.BaseColorSrgbRgba));
                if (material.ProgramBinding is { } materialBinding)
                {
                    var program = plan!.InspectMaterialPrograms().Single(p => p.Id == materialBinding.ProgramId);
                    WritePacketBinding(writer, materialBinding, program.Fragment,program.Vertex);
                }
                else if (alpha || JsonSchemaVersion >= 2 || motion || shadow || extended) writer.WriteNull("program");
                writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartObject("frame");
            var camera = scene.Camera; var direction = Vector3.Normalize(camera.DirectionToLight);
            RenderSceneDocumentJson.Numbers(writer, "uniform", [..RenderSceneDocumentJson.Matrix(camera.ViewProjection), ..RenderSceneDocumentJson.Matrix(camera.LightViewProjection),
                camera.Eye.X, camera.Eye.Y, camera.Eye.Z, camera.Exposure, camera.ViewDirection.X, camera.ViewDirection.Y, camera.ViewDirection.Z, camera.Orthographic ? 1 : 0,
                direction.X, direction.Y, direction.Z, camera.LightIntensity, camera.LightColor.X, camera.LightColor.Y, camera.LightColor.Z, camera.Ambient, 0, 1, grass?RenderGrassWind.Seconds(scene.GpuGrassWindTick!.Value):0, .001f]);
            RenderSceneDocumentJson.Numbers(writer, "clear", [ClearColor.X, ClearColor.Y, ClearColor.Z, ClearColor.W]);
            if (shadow)
            {
                writer.WriteStartObject("shadow"); writer.WriteString("sceneId", ShadowSceneId);
                if (plan!.InspectShadows().Single().Definition.IsCascaded)
                    RenderSceneDocumentJson.Numbers(writer, "selectionView", RenderSceneDocumentJson.Matrix(RenderDirectionalShadow.SelectionViewFor(scene.DirectionalShadowSelectionCamera ?? camera)));
                else writer.WriteNull("selectionView");
                writer.WriteEndObject();
            }
            if (motion)
            {
                writer.WriteStartObject("motion"); writer.WriteStartObject("binding");
                writer.WriteString("runId", binding!.RunId); writer.WriteString("buildHash", binding.BuildHash); writer.WriteString("assetHash", binding.AssetHash);
                writer.WriteNumber("tick", binding.Tick); writer.WriteNumber("simEpoch", binding.SimEpoch); writer.WriteNumber("renderEpoch", binding.RenderEpoch);
                writer.WriteEndObject(); writer.WriteString("resetReason", resetReason);
                RenderSceneDocumentJson.Numbers(writer, "jitterPixels", [camera.JitterPixels.X, camera.JitterPixels.Y]); writer.WriteEndObject();
            }
            writer.WriteStartArray("instances");
            foreach (var instance in alpha?scene.Instances.Where(i=>!RenderSceneTransparency.IsSorted(scene.Materials[i.MaterialIndex].Blend)).Concat(RenderSceneTransparency.SortValidated(scene,scene.Instances)):scene.Instances)
            {
                var material = scene.Materials[instance.MaterialIndex]; Matrix4x4.Invert(instance.World, out var inverse); var normal = Matrix4x4.Transpose(inverse);
                writer.WriteStartObject(); writer.WriteString("meshId", scene.Meshes[instance.MeshIndex].Id); writer.WriteString("materialId", material.Id); writer.WriteNumber("objectId", instance.ObjectId);
                if(lod)RenderSceneDocumentJson.Crossfade(writer,instance,scene,"crossfade");
                if (shadow) writer.WriteBoolean("castShadow", instance.CastShadow);
                if (motion) { writer.WriteString("sourceEntityId", instance.SourceEntityId); writer.WriteString("motionIdentity", instance.MotionIdentity); }
                RenderSceneDocumentJson.Numbers(writer, "values", [..RenderSceneDocumentJson.Matrix(instance.World), normal.M11, normal.M12, normal.M13, 0, normal.M21, normal.M22, normal.M23, 0,
                    normal.M31, normal.M32, normal.M33, instance.GpuGrassWind?1:0, material.BaseColorLinear.X, material.BaseColorLinear.Y, material.BaseColorLinear.Z, material.BaseColorLinear.W,
                    material.Metallic, material.Roughness, material.BaseTexture?.Filter == TextureFilter.Linear ? 1 : 0, material.BaseTexture?.Address == TextureAddress.Repeat ? 1 : 0, 0, 0, 0, 0]);
                writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject(); writer.WriteEndObject();
        });
        return RenderSceneDocumentJson.Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", scene.GpuGrassPopulation is not null ? 13 : grass ? 12 : lod ? (motion ? 11 : 10) : scene.Materials.Any(m=>m.ProgramBinding?.Lighting is not null) ? 9 : alpha ? (shadow||scene.Materials.Any(m=>RenderSceneTransparency.IsSorted(m.Blend)&&m.ProgramBinding is not null)?8:7) : extended ? 6 : shadow ? 5 : motion ? 4 : JsonSchemaVersion == 2 ? 3 : 2); writer.WriteString("sceneCanonicalJson", body); writer.WriteString("sceneSha256", ShaderTypes.Hash(body));
            writer.WritePropertyName("scene"); writer.WriteRawValue(body); writer.WriteEndObject();
        });
    }

    internal ForwardScene OwnedScene => scene;
    private static ForwardScene Copy(ForwardScene source) => source with
    {
        Meshes = source.Meshes.Select(m => m with { Vertices = m.Vertices.ToArray(), Indices = m.Indices.ToArray() }).ToArray(),
        Materials = source.Materials.Select(m => m with { BaseColorSrgbRgba = m.BaseColorSrgbRgba.ToArray() }).ToArray(),
        Instances = source.Instances.ToArray()
    };
    private static long PayloadBytes(ForwardScene source)
    {
        int lightBytes = source.Lighting is { Count: > 0 } lights ? lights.BufferData.Length : 0;
        try { return checked(lightBytes + (source.GpuGrassPopulation?.GpuBytes ?? 0) + source.Instances.Sum(i => (long)i.InstanceAttributeBytes) + source.Meshes.Sum(m => checked((long)(m.Vertices?.Length ?? 0) * 32 + (long)(m.Indices?.Length ?? 0) * 4 + (long)m.TangentData.Length * 16 + m.VertexStreamBytes)) + source.Materials.Sum(m => m.StandardTextureBytes + (m.ProgramBinding?.Textures.Values.Sum(t => (long)t.LogicalBytes) ?? 0) + (m.ProgramBinding?.Lighting is null ? 0 : RenderLighting.LightBufferBytes))); }
        catch (OverflowException) { throw new RenderContractException("SCENE_DOCUMENT_OWNED_BUDGET"); }
    }
    private static void Id(string id) { if (string.IsNullOrWhiteSpace(id) || id.Length > 4096) throw new RenderContractException("SCENE_DOCUMENT_ID"); }
    private static bool Rigid(Matrix4x4 m)
    {
        var a = new Vector3(m.M11, m.M12, m.M13); var b = new Vector3(m.M21, m.M22, m.M23); var c = new Vector3(m.M31, m.M32, m.M33);
        return m.M14 == 0 && m.M24 == 0 && m.M34 == 0 && m.M44 == 1 && MathF.Abs(a.LengthSquared() - 1) <= 1e-4f
            && MathF.Abs(b.LengthSquared() - 1) <= 1e-4f && MathF.Abs(c.LengthSquared() - 1) <= 1e-4f && MathF.Abs(Vector3.Dot(a, b)) <= 1e-4f
            && MathF.Abs(Vector3.Dot(a, c)) <= 1e-4f && MathF.Abs(Vector3.Dot(b, c)) <= 1e-4f;
    }
}
