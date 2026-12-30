using System.Security.Cryptography;
using System.Buffers.Binary;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record MaterialUniformObservation(string Name,string Type,string Semantic,int Slot,float[] Value);
public sealed record MaterialTextureObservation(string Name,string Semantic,string ContentSha256,int Width,int Height,int MipCount,string Filter,string Address,ulong Image,ulong ImageView);
public sealed record MaterialProgramObservation(string MaterialId,string ProgramId,string CacheKey,string BindingAbi,string BindingSha256,
    string VertexSha256,string FragmentSha256,string ShadowSha256,ulong Pipeline,ulong ShadowPipeline,ulong PipelineLayout,
    ulong UniformBuffer,ulong DescriptorPool,ulong DescriptorSet,long UniformWrites,MaterialUniformObservation[] Uniforms,MaterialTextureObservation[] Textures){[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]public ForwardMaterialBlend Blend{get;init;}public bool DrawnForward{get;init;}public bool DrawnShadow{get;init;}public int LightCount{get;init;}public string? LightingSha256{get;init;}public ulong LightingBuffer{get;init;}[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public string[]? DeviceAbiInspection{get;init;}}

public sealed unsafe partial class ForwardRenderer
{
    private const long FixedMaterialProgramTextureBudgetBytes = 64L * 1024 * 1024;
    private readonly HashSet<string> _materialProgramsDrawnForward=new(StringComparer.Ordinal),_materialProgramsDrawnShadow=new(StringComparer.Ordinal);
#if SHADER_DEVELOPMENT_WORKER
    private MaterialProgramLibrary? _materialProgramLibrary;
#else
    private readonly MaterialProgramLibrary? _materialProgramLibrary;
#endif
    private readonly Dictionary<string,ProgramTarget> _materialProgramPipelines=new(StringComparer.Ordinal);
    private MaterialProgramBinding? _skeletonMaterialBinding;
    private ForwardMaterialBlend _skeletonMaterialBlend;

    internal void SetSkeletonMaterialBinding(MaterialProgramBinding binding, ForwardMaterialBlend blend)
    {
        // CPU selection for the next recorded frame; a submitted frame neither reads nor commits it.
        CheckOwner();
        _skeletonMaterialBinding = binding;
        _skeletonMaterialBlend = blend;
    }

    private MaterialProgramBinding? DeclaredMaterialBinding(ForwardMaterial material)
        => _renderViewProgramBindings?.GetValueOrDefault(material.Id) ?? _materialProgramLibrary?.Resolve(material)
            ?? (material.Blend == _skeletonMaterialBlend ? _skeletonMaterialBinding : null);
    private readonly bool _legacyMaterialValidation=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_MATERIAL_VALIDATION")=="1";
    private sealed record MaterialValidationProof(ShaderProgram Program,MaterialProgramBinding Binding,long TextureBytes);
    private readonly Dictionary<string,MaterialValidationProof> _materialValidationProofs=new(StringComparer.Ordinal);
    private sealed record MaterialBlendHash(string NativeInputHash,ForwardMaterialBlend Blend,bool AttributeOffsets,string Hash);
    private readonly Dictionary<string,MaterialBlendHash> _materialBlendHashes=new(StringComparer.Ordinal);
    private readonly List<string> _materialBlendHashRemovals=[];
    private long _materialBindingValidationRuns,_materialBindingValidationReuses,_materialBackendValidationRuns,_materialBackendValidationReuses;
    private DescriptorSetLayout _programInputLayout;
    private PipelineLayout _programPipelineLayout;
    private DescriptorSetLayout _shadowProgramInputLayout;
    private PipelineLayout _shadowProgramPipelineLayout;
    private DescriptorSetLayout _cascadeProgramInputLayout;
    private PipelineLayout _cascadeProgramPipelineLayout;
    private Sampler _programCubeSampler;
    private sealed class ProgramTarget
    {
        public required string Id;
        public required MaterialShaderPackage Package;
        public int? TextureMetadataSlot;
        public required bool Bound;
        public bool HasShadow,HasCascades;
        public Pipeline Forward,Shadow;
        public PipelineLayout Layout; public DescriptorSetLayout InputLayout;
    }
    private void ValidateMaterialProgramLibrary()
    {
        if (_defaultMaterialPackage is { } defaultPackage && UsesForwardVertexAttributes(defaultPackage))
            throw new RenderContractException("MATERIAL_ATTRIBUTES_NAMED_REQUIRED", "Bind attribute-reading GLSL as a named Forward Material program.");
        if(_materialProgramLibrary is null)return;
        foreach(var package in _materialProgramLibrary.Programs.Values)
        {
            if(MaterialShaderAuthoring.IsStraightAlpha(package.Fragment)&&(!UsesSortedAlphaLayer||!ReferenceEquals(package,_materialProgramLibrary.Package(_pipelinePaths!.ColorPipeline!.SortedAlphaLayer!.ProgramId))))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_DEFAULT_PACKAGE_REQUIRED");
            if(package.Reflection.Length>1024*1024)throw new RenderContractException("REFLECTION_SIZE");
            MaterialShaderAuthoring.ValidateReflection(package.Reflection,package.Fragment,package.Vertex);
        }
        foreach(var binding in _materialProgramLibrary.Defaults.Values)_materialProgramLibrary.ValidateDefault(binding);
    }
    // A proof covers only an immutable program/binding on this Device owner. It is not a receipt
    // for a successful Draw: current Camera/Shadow, mutable Mesh/Material and total budget still
    // pass their usual checks before an upload, native cache update or History swap/reset.
    // A binding that shares AuthorUniformLayout with the proven one differs only in uniform values;
    // the caller that accepts it re-runs the value checks (validateValues) before using the proof.
    private bool TryMaterialValidationProof(string id,MaterialShaderPackage package,MaterialProgramBinding binding,out MaterialValidationProof proof,bool validateValues=false)
    {
        var program=package.Fragment;
        if(!_fullFrameValidation&&!_legacyCpuPreparation&&!_legacyMaterialValidation&&_materialValidationProofs.TryGetValue(id,out var found)
            &&ReferenceEquals(found.Program,program))
        {
            if(!binding.IsPresentationCopy&&ReferenceEquals(found.Binding,binding)){proof=found;return true;}
            if(ReferenceEquals(found.Binding.AuthorUniformLayout,binding.AuthorUniformLayout))
            {
                if(validateValues)MaterialShaderAuthoring.ValidateBindingValues(program,package.Vertex,binding);
                proof=found;return true;
            }
        }
        proof=null!;return false;
    }
    private float[] ForwardDisplacementBounds(ForwardScene scene, bool resolveIncoming = false)
    {
        float[] bounds=[];
        if(_defaultMaterialPackage is null||_materialProgramLibrary is null&&_defaultMaterialPackage.Vertex.DisplacementBound is not >0)return bounds;
        for(int i=0;i<scene.Materials.Length;i++)
        {
            var material=scene.Materials[i];
            var package = _defaultMaterialPackage;
            if (!resolveIncoming) package = _materials[material.Id].Program?.Package ?? package;
            else if (ResolveMaterialProgram(material) is { } binding) package = _materialProgramLibrary!.Package(binding.ProgramId);
            if(package.Vertex.DisplacementBound is not >0)continue;
            if(bounds.Length==0)bounds=new float[scene.Materials.Length];
            bounds[i]=package.Vertex.DisplacementBound.Value;
        }
        return bounds;
    }
    private void ValidateMaterialPrograms(ForwardScene scene, RenderDirectionalShadow? pendingShadow = null)
    {
        if (scene.Views is null || _renderViewProgramBindings is not null)
        {
            ValidateMaterialProgramsCore(scene, pendingShadow);
            return;
        }
        _renderViewProgramBindings = RenderViewProgramBindings(scene);
        try { ValidateMaterialProgramsCore(scene, pendingShadow); }
        finally { _renderViewProgramBindings = null; }
    }

    private void ValidateMaterialProgramsCore(ForwardScene scene,RenderDirectionalShadow? pendingShadow)
    {
        ValidateRasterFrame(scene);
        if (IsDeferred) RejectMaterialShadowRadius(scene);
        if ((IsDeferred || !OperatingSystem.IsWindows()) && scene.Instances.Any(row => row.RetainedLayers is not null))
            throw new RenderContractException("TARGET_RETAINED_LAYERS_FORWARD", "Retained set layers require Windows Vulkan Forward.");
        _ = ValidateForwardAttributeInputs(scene, SceneAttributeLayouts(scene));
        if(scene.GpuGrassWindTick is not null&&(!IsDeferred||_usesMotion||_pipelinePaths!.ColorPipeline!.Deferred!.DefaultGeometry.Layout.ContentSha256!=RenderGBufferLayout.StandardHalf.ContentSha256||_pipelinePaths.ColorPipeline.Deferred.Layers.Count>0||HasGeneratedGeometry))throw new RenderContractException("GRASS_WIND_PIPELINE");
        if(scene.LodCrossfadeEnabled&&(!IsDeferred||_pipelinePaths!.ColorPipeline!.Deferred!.DefaultGeometry.Layout.UsesDeformationMotion||_pipelinePaths.ColorPipeline.Deferred.Layers.Count>0||HasGeneratedGeometry))throw new RenderContractException("LOD_CROSSFADE_PIPELINE");
        ValidateTransmissionScene(scene);
        if (scene.Materials.Any(material => RenderSceneTransparency.IsSorted(material.Blend)) &&
            scene.Instances.Any(instance => instance.BatchInstance && scene.Materials[instance.MaterialIndex].AuthorOrderedPremultiplied) &&
            scene.Instances.Any(instance => RenderSceneTransparency.IsSorted(scene.Materials[instance.MaterialIndex].Blend)))
            throw new RenderContractException("MATERIAL_PREMULTIPLIED_SORTED_ALPHA_UNSUPPORTED",
                "An author-ordered premultiplied instance collection cannot share a scene with depth-sorted straight-alpha draws. Use named premultiplied programs and RenderOrder for the transparent materials, or use the sorted straight-alpha route for all transparent draws.");
        if(_defaultMaterialPackage is not null&&MaterialShaderAuthoring.IsStraightAlpha(_defaultMaterialPackage.Fragment)&&(_pipelineSettings is null||IsDeferred||UsesOpaqueDepthPhase||UsesForwardSurfaceData||_materialProgramLibrary is not null))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_HDR_FORWARD_REQUIRED");
        foreach(var material in scene.Materials)
        {
            if (_usesDepthDerivedForwardAo)
            {
                var raster = material.RasterState;
                if (material.Blend == ForwardMaterialBlend.Opaque && raster.ColorWrite != false &&
                    (raster.DepthTest == false || raster.DepthWrite == false))
                    throw new RenderContractException("FORWARD_AO_OPAQUE_DEPTH_REQUIRED",
                        $"Opaque material '{material.Id}' must enable DepthTest and DepthWrite for Forward SSAO, or omit AmbientOcclusion.");
                if (material.Blend != ForwardMaterialBlend.Opaque && raster.DepthTest != false && raster.DepthWrite == true)
                    throw new RenderContractException("FORWARD_AO_TRANSPARENT_DEPTH_WRITE",
                        $"Transparent material '{material.Id}' writes to the depth used by Forward SSAO. Disable DepthWrite or omit AmbientOcclusion.");
            }
            if (material.RasterState != default && (IsDeferred ||
                UsesTransparentLoadPass && material.Blend != ForwardMaterialBlend.Opaque && material.RasterState.DepthWrite == true))
                throw new RenderContractException("MATERIAL_RASTER_PASS_UNSUPPORTED",
                    $"Material '{material.Id}' uses raster state incompatible with Deferred or writes into the read-only transparent depth attachment.");
            if (material.RasterState.StencilWrite)
            {
                if (!UsesStencil)
                    throw new RenderContractException("MATERIAL_STENCIL_BUFFER_REQUIRED",
                        $"Material '{material.Id}' uses the stencil, but the renderer has no stencil buffer. Create it with RenderPipelineSettings.Stencil = true; in a game skeleton write hdr-forward stencil in skeleton-render-profile.txt (Three.js new WebGLRenderer({{ stencil: true }})).");
                if (scene.Views is not null)
                    throw new RenderContractException("MATERIAL_STENCIL_VIEW_UNSUPPORTED",
                        $"Material '{material.Id}' uses the stencil, which only the main Forward view has. Remove the additional render views or the stencil state.");
                var r = material.RasterState;
                bool writes = (r.StencilWriteMask ?? 255) != 0 &&
                    (r.StencilFail != ForwardStencilOp.Keep || r.StencilZFail != ForwardStencilOp.Keep || r.StencilZPass != ForwardStencilOp.Keep);
                if (writes && material.Blend != ForwardMaterialBlend.Opaque && UsesOpaqueDepthPhase)
                    throw new RenderContractException("MATERIAL_STENCIL_TRANSPARENT_WRITE",
                        $"Material '{material.Id}' is transparent and writes the stencil, but materials that read the scene draw transparent surfaces with read-only depth and stencil. Write the stencil with an opaque material (for example ColorWrite = false, DepthWrite = false and a lower renderOrder) and only test it here.");
            }
            ValidatePbrMaterial(material);
            if (material.AlphaCutoff is not null && material.PbrMaps is null && !StandardVertexColors(material) && (scene.Environment is null || !HasStandardEnvironmentSurface(material)))
                throw new RenderContractException("ENVIRONMENT_ALPHA_CUTOFF_REQUIRES_STANDARD_SURFACE");
            if(!Enum.IsDefined(material.Blend))throw new RenderContractException("MATERIAL_BLEND_UNSUPPORTED");
            if(material.Blend!=ForwardMaterialBlend.Opaque)
            {
                var explicitBinding=material.ProgramBinding??DeclaredMaterialBinding(material);
                var package=explicitBinding is null?_defaultMaterialPackage:_materialProgramLibrary?.FindPackage(explicitBinding.ProgramId);
                bool translucentForward=material.Blend==ForwardMaterialBlend.Premultiplied&&!IsDeferred&&
                    package?.Fragment.HasGlslTranslucentMaterial==true;
                if(package?.Vertex.HasGlslVertex==true&&!translucentForward)
                    throw new RenderContractException(RenderSceneTransparency.IsSorted(material.Blend)
                        ?"MATERIAL_STRAIGHT_ALPHA_IDENTITY_VERTEX_REQUIRED":"MATERIAL_GLSL_VERTEX_OPAQUE_REQUIRED",
                        ShaderGlslVaryings.ForwardSupport+" "+MaterialShaderAuthoring.GlslTranslucentSupport);
                if(package?.Fragment.HasGlslTranslucentMaterial==true&&!translucentForward)
                    throw new RenderContractException("MATERIAL_PREMULTIPLIED_PROGRAM_BLEND_REQUIRED",
                        MaterialSceneSampling.UsesScene(package.Fragment)?MaterialSceneSampling.ForwardSupport:MaterialShaderAuthoring.GlslTranslucentSupport);
            }
            if(RenderSceneTransparency.IsSorted(material.Blend))
            {
                if(UsesMultisampledTransparentPass)
                    throw new RenderContractException("FORWARD_MSAA_OPAQUE_READ_SORTED_ALPHA",
                        $"Material '{material.Id}' uses sorted straight alpha. Use a premultiplied or additive surface with the MSAA opaque snapshot pass.");
                if(material.PbrMaps is null&&!StandardVertexColors(material)&&!UsesSortedAlphaLayer&&!(scene.Environment is not null && HasStandardEnvironmentSurface(material))&&(_pipelineSettings is null||IsDeferred||UsesOpaqueDepthPhase||UsesForwardSurfaceData||(_defaultMaterialPackage is not null&&!MaterialShaderAuthoring.IsStraightAlpha(_defaultMaterialPackage.Fragment))||_materialProgramLibrary is not null))
                    throw new RenderContractException("MATERIAL_ALPHA_DEFAULT_HDR_FORWARD_REQUIRED");
                if(!_independentBlendEnabled||!_hdrBlendSupported||!SupportsForwardBlendFormat)
                    throw new RenderContractException("MATERIAL_ALPHA_FORMAT_UNSUPPORTED");
            }
            var resolved=ResolveMaterialProgram(material,pendingShadow);
            var packageForMaterial=resolved is null?_defaultMaterialPackage:_materialProgramLibrary!.Package(resolved.ProgramId);
            var authored=packageForMaterial?.Fragment;
            if (material.CullWithVertexDisplacement && (IsDeferred || !OperatingSystem.IsWindows() || packageForMaterial?.Vertex.DisplacementBound is null))
                throw new RenderContractException("MATERIAL_VERTEX_CULL_DECLARATION",
                    $"Material '{material.Id}' requires Windows Forward and a GLSL vertex program with a finite, nonnegative displacementBound. Declare it in CompileVertex.");
            if (material.ClippedGeometry && packageForMaterial?.Vertex.HasGlslVertex == true)
                throw new RenderContractException("MATERIAL_CLIPPING_VERTEX_PROGRAM",
                    $"Material '{material.Id}' uses a GLSL vertex program, and clipping planes cut the declared mesh before that program moves it. Remove the clipping planes and discard in the GLSL fragment instead: uniform vec4 plane; ... if (dot(vWorldPosition, plane.xyz) + plane.w < 0.0) discard; The cutout shadow uses the same test.");
            bool coverageProgram = authored is not null && MaterialShaderAuthoring.IsAlphaToCoverage(authored);
            if (material.RasterState.AlphaToCoverage != coverageProgram)
                throw new RenderContractException("MATERIAL_ALPHA_TO_COVERAGE_PROGRAM",
                    $"Material '{material.Id}' requires both RasterState.AlphaToCoverage and BuildAlphaToCoverageSurface.");
            if (coverageProgram && (_pipelineSettings is null || IsDeferred || Msaa == RenderMsaaSamples.Disabled))
                throw new RenderContractException("MATERIAL_ALPHA_TO_COVERAGE_MSAA",
                    $"Material '{material.Id}' requires Windows HDR Forward with 2x, 4x or 8x main-view MSAA.");
            if (UsesForwardSurfaceData && scene.Lighting?.Hemisphere is not null &&
                !(resolved is null && material.Blend == ForwardMaterialBlend.Opaque && IsStandardSurfaceLightMaterial(packageForMaterial)) &&
                !HasNoImplicitHemisphereContribution(authored))
                throw new RenderContractException("MATERIAL_FORWARD_SURFACE_LIGHTING_UNSUPPORTED",
                    $"For '{material.Id}', remove world-normal and roughness reads from PostModule, or use the built-in opaque surface, zero base RGB or explicitly authored lighting radiance with Forward surface guides and hemisphere lighting.");
            if (authored is not null && MaterialShaderAuthoring.IsGlslLit(authored) && material.Blend != ForwardMaterialBlend.Opaque &&
                !(MaterialShaderAuthoring.IsLitForwardPremultipliedEntry(authored.EntryPoint) && material.Blend == ForwardMaterialBlend.Premultiplied))
                throw new RenderContractException("MATERIAL_GLSL_LIT_FORWARD_REQUIRED", "Use an opaque or cutout material with CompileLitMaterial.");
            if (scene.Lighting is { Count: > 0 } && authored is not null && MaterialShaderAuthoring.IsGlslLit(authored) && !packageForMaterial!.HasSceneLights)
                throw new RenderContractException("MATERIAL_FORWARD_SCENE_LIGHT_PRODUCT_REQUIRED",
                    $"Declare lit GLSL material '{material.Id}' in MaterialModule.BuildMaterialPrograms (ISkeletonMaterialPrograms) and rebuild or update with this SDK. For a standalone CookMaterial call use sceneLighting: true.");
            if (scene.Lighting?.LocalShadows.Count > 0 && authored is not null && MaterialShaderAuthoring.IsGlslLit(authored) &&
                !packageForMaterial!.HasLocalShadows)
                throw new RenderContractException("MATERIAL_FORWARD_LOCAL_SHADOW_PRODUCT_REQUIRED",
                    $"Declare lit GLSL material '{material.Id}' in MaterialModule.BuildMaterialPrograms (ISkeletonMaterialPrograms) and rebuild or update with this SDK. For a standalone CookMaterial call use localShadows: true.");
            if (scene.Lighting?.RectAreaLights.Count > 0 && authored is not null && MaterialShaderAuthoring.IsGlslLit(authored))
            {
                if (MaterialShaderAuthoring.ClassicLightingModel(authored) is not null)
                    throw new RenderContractException("MATERIAL_FORWARD_RECT_AREA_PBR_REQUIRED", "Use standard or physical lit GLSL for rectangle lights.");
                if (!packageForMaterial!.HasRectAreaLights)
                    throw new RenderContractException("MATERIAL_FORWARD_RECT_AREA_RECOOK_REQUIRED",
                        $"Cook lit GLSL material '{material.Id}' with this SDK and Forward scene lighting enabled.");
            }
            if (material.RasterState.UsesFacingNormals && authored is not null && MaterialShaderAuthoring.IsGlslLit(authored) &&
                packageForMaterial!.Manifest.FacingSourceSha256 is null)
                throw new RenderContractException("MATERIAL_RASTER_FACING_PRODUCT_REQUIRED",
                    $"Lit GLSL material '{material.Id}' uses ForwardSide.{material.RasterState.Side}. Set CookFacingNormals = true on its SkeletonMaterialProgram in MaterialModule.BuildMaterialPrograms and rebuild or update. For a standalone CookMaterial call pass its Back or Double ForwardRasterState.");
            if(UsesSortedAlphaLayer&&RenderSceneTransparency.IsSorted(material.Blend)&&(!IsDeferred||authored is null||!MaterialShaderAuthoring.IsStraightAlpha(authored)))throw new RenderContractException("SORTED_ALPHA_SURFACE_REQUIRED");
            if(authored is not null&&MaterialShaderAuthoring.IsStraightAlpha(authored)&&UsesSortedAlphaLayer&&!RenderSceneTransparency.IsSorted(material.Blend))throw new RenderContractException("SORTED_ALPHA_PROGRAM_BLEND_REQUIRED");
            if(authored is not null&&MaterialShaderAuthoring.IsMasked(authored)&&material.Blend!=ForwardMaterialBlend.Opaque)throw new RenderContractException("MATERIAL_MASKED_OPAQUE_BLEND_REQUIRED");
            if (material.ThreeAlphaTest && (authored is null || !MaterialShaderAuthoring.IsThreeAlphaTest(authored) ||
                packageForMaterial!.Manifest.MaskedShadowVersion != 1))
                throw new RenderContractException("MATERIAL_MASKED_CAST_SHADOW_UNSUPPORTED", $"Material '{material.Id}' requires matching alphaTest color and shadow programs.");
            bool premultiplied=authored is not null&&MaterialShaderAuthoring.IsPremultiplied(authored);
            if(material.AuthorOrderedPremultiplied&&authored is not null&&MaterialShaderAuthoring.IsTemporal(authored))
                throw new RenderContractException("MATERIAL_PREMULTIPLIED_AUTHOR_ORDERED_TEMPORAL_UNSUPPORTED");
            if(premultiplied!=(material.Blend==ForwardMaterialBlend.Premultiplied))throw new RenderContractException("MATERIAL_PREMULTIPLIED_PROGRAM_BLEND_REQUIRED",
                authored is not null&&MaterialSceneSampling.UsesScene(authored)?MaterialSceneSampling.ForwardSupport:authored?.HasGlslTranslucentMaterial==true?MaterialShaderAuthoring.GlslTranslucentSupport:null);
            if(material.Blend==ForwardMaterialBlend.Premultiplied)
            {
                if(IsDeferred&&!UsesPremultipliedLayer)throw new RenderContractException("MATERIAL_PREMULTIPLIED_DEFERRED_UNSUPPORTED");
                if(IsDeferred&&(MaterialShaderAuthoring.IsTemporal(authored!)||MaterialShaderAuthoring.RequiresOpaqueDepth(authored!)))throw new RenderContractException("PREMULTIPLIED_LAYER_TEMPORAL_OR_OPAQUE_SAMPLE_UNSUPPORTED");
                if(_pipelineSettings is null)throw new RenderContractException("MATERIAL_PREMULTIPLIED_HDR_REQUIRED");
                if(!Capabilities.Supports("forward-premultiplied-hdr-v1")||!SupportsForwardBlendFormat)throw new RenderContractException("MATERIAL_PREMULTIPLIED_FORMAT_UNSUPPORTED");
            }
            if(material.Blend!=ForwardMaterialBlend.Additive)continue;
            if(IsDeferred)throw new RenderContractException("MATERIAL_ADDITIVE_DEFERRED_UNSUPPORTED");
            if(_pipelineSettings is null)throw new RenderContractException("MATERIAL_ADDITIVE_HDR_REQUIRED");
            if(!_independentBlendEnabled||!_hdrBlendSupported||!SupportsForwardBlendFormat)throw new RenderContractException("MATERIAL_ADDITIVE_FORMAT_UNSUPPORTED");
        }
        ValidatePremultipliedLayerScene(scene);
        ValidateDirectionalShadows(scene,pendingShadow);
        // The checks below depend on this frame's immutable mesh, material and flags.
        // Keep the first occurrence in traversal order so the same invalid row wins.
        var layout = !_fullFrameValidation && scene.RetainedVersion is { } retained &&
            ReferenceEquals(scene.Instances, retained.LayoutRows) ? retained.Layout : null;
        var checkedInstanceMaterials = _preparingSharedMaterials is null || layout is not null ? null :
            new HashSet<(int Mesh, int Material, bool Grass, bool Casts, BoundRetainedShadowCaster? Shadow)>();
        var programUsers = layout is null ? scene.Instances.AsEnumerable() :
            layout.ProgramUsers.Select(index => scene.Instances[index]);
        foreach (var instance in programUsers)
        {
            if (checkedInstanceMaterials?.Add((instance.MeshIndex, instance.MaterialIndex,
                    instance.GpuGrassWind, instance.CastShadow, instance.RetainedShadow)) == false) continue;
            if (instance.RetainedShadow is { } caster) ValidateRetainedShadowCaster(scene, instance, caster, pendingShadow);
            var binding=ResolveMaterialProgram(scene.Materials[instance.MaterialIndex],pendingShadow);
            var package=binding is null?_defaultMaterialPackage:_materialProgramLibrary!.Package(binding.ProgramId);
            var program=package?.Fragment;
            if(instance.GpuGrassWind&&package?.Vertex.HasGlslVertex==true)
                throw new RenderContractException("MATERIAL_GLSL_VERTEX_GRASS_WIND_UNSUPPORTED",ShaderGlslVaryings.ForwardSupport);
            if(instance.GpuGrassWind&&(program is null||!RenderGrassWind.IsMaterial(program)))throw new RenderContractException("GRASS_WIND_MATERIAL");
            if(instance.CastShadow&&instance.RetainedShadow is null&&scene.LodCrossfadeEnabled&&program is not null&&MaterialShaderAuthoring.CastsMaskedShadow(program))throw new RenderContractException("MASKED_SHADOW_LOD_CROSSFADE_UNSUPPORTED");
            // Shadow raster is vertex-only; binary cutout must not silently cast an opaque silhouette.
            if(instance.CastShadow&&instance.RetainedShadow is null&&program is not null&&MaterialShaderAuthoring.IsMasked(program)&&(binding is null||_materialProgramLibrary!.Package(binding.ProgramId).Manifest.MaskedShadowVersion!=1))throw new RenderContractException("MATERIAL_MASKED_CAST_SHADOW_UNSUPPORTED");
            if(program?.Parameters.Any(p=>p.Name is "worldTangent" or "worldBitangent")!=true)continue;
            var mesh=scene.Meshes[instance.MeshIndex];
            for(int t=0;t<mesh.Indices.Length;t+=3)
            {
                var a=mesh.Vertices[mesh.Indices[t]].Uv;var b=mesh.Vertices[mesh.Indices[t+1]].Uv;var c=mesh.Vertices[mesh.Indices[t+2]].Uv;
                double det=((double)b.X-a.X)*((double)c.Y-a.Y)-((double)b.Y-a.Y)*((double)c.X-a.X);
                if(!double.IsFinite(det)||det==0)throw new RenderContractException("MATERIAL_TANGENT_UV_DEGENERATE");
            }
        }
        var ids=scene.Materials.Select(m=>m.Id).ToHashSet(StringComparer.Ordinal);
        foreach(string id in _materialValidationProofs.Keys.Where(id=>!ids.Contains(id)).ToArray())_materialValidationProofs.Remove(id);
        var sceneBudget = scene.DeviceBudget;
        var pipelineBudget = ActiveDeviceBudget;
        long pipelineLimitBytes = pipelineBudget?.InputBytes ?? FixedMaterialProgramTextureBudgetBytes;
        long limitBytes = sceneBudget is null ? FixedMaterialProgramTextureBudgetBytes : Math.Min(sceneBudget.InputBytes, pipelineLimitBytes);
        long textureBytes=_materials.Where(p=>!ids.Contains(p.Key)).Sum(p=>(long)p.Value.LogicalBytes+(p.Value.Binding?.Textures.Values.Sum(t=>(long)t.LogicalBytes)??0)+(p.Value.Binding?.Cubes.Values.Sum(t=>(long)t.LogicalBytes)??0));
        foreach(var material in scene.Materials)
        {
            textureBytes+=material.StandardTextureBytes;
            var binding=ResolveMaterialProgram(material,pendingShadow);
            if(binding is not null)
            {
                var package=_materialProgramLibrary!.Package(binding.ProgramId);var program=package.Fragment;ValidateDeviceMaterialBinding(program,package.Vertex,binding);
                ValidateMaterialFieldOwner(package,binding);
                if(TryMaterialValidationProof(material.Id,package,binding,out var proof,validateValues:true)){_materialBindingValidationReuses++;textureBytes+=proof.TextureBytes;}
                else
                {
                    _materialBindingValidationRuns++;package.ValidateBinding(binding,material.Id);
                    textureBytes+=binding.Textures.Values.Sum(t=>(long)t.LogicalBytes)+binding.Cubes.Values.Sum(t=>(long)t.LogicalBytes);
                }
            }
            if (textureBytes > limitBytes)
            {
                string limitSource = sceneBudget is not null && sceneBudget.InputBytes <= pipelineLimitBytes
                    ? "scene budget"
                    : sceneBudget is not null && pipelineBudget is not null ? "pipeline budget" : "fixed 64 MiB limit";
                throw new RenderContractException("MATERIAL_PROGRAM_TEXTURE_BUDGET",
                    $"Material '{material.Id}': total texture bytes={textureBytes}, limit bytes={limitBytes} ({limitSource}). Reduce texture bytes or use a scene RenderBudgetPolicy and a compatible DeviceBudget pipeline with enough input budget. {RenderBudgetPipelineDiagnostics.SkeletonDeclaration}");
            }
        }
        if(_materialProgramLibrary is not null)foreach(var material in scene.Materials)
        {
            ValidateTextureBackend(material);
            var binding=ResolveMaterialProgram(material,pendingShadow);if(binding is null)continue;
            var package=_materialProgramLibrary.Package(binding.ProgramId);
            var program=package.Fragment;
            if(TryMaterialValidationProof(material.Id,package,binding,out _)){_materialBackendValidationReuses++;continue;}
            _materialBackendValidationRuns++;
            var textures=binding.Textures;var cubes=binding.Cubes;
            var samplers = package.ImageSamplers();
            foreach (var texture in textures)
            {
                ValidateTextureAnisotropy(texture.Value, texture.Key);
                if (texture.Value.Sampler.Anisotropy > 1 && !samplers.Any(sampler => sampler.Name == texture.Key))
                    throw new RenderContractException("MATERIAL_ANISOTROPY_IMPLICIT_REQUIRED", $"Texture '{texture.Key}' requires implicit image sampling.");
                if (IsDeferred && texture.Value.GenerateMips && samplers.Any(sampler => sampler.Name == texture.Key))
                    throw new RenderContractException("MATERIAL_IMPLICIT_IMAGE_TARGET", $"Texture '{texture.Key}' uses implicit mip selection, which requires Windows Forward.");
                ValidateMaterialProgramTexture(texture.Value);
            }
            foreach(var cube in cubes.Values)ValidateMaterialProgramCube(cube);
            // Shadow bindings are normalized against the current/pending producer each Draw.
            // Store exact references only after both binding and immutable backend checks pass.
            // The per-material bound and removal above prevent retaining arbitrary old assets.
            if(!_legacyCpuPreparation&&!_legacyMaterialValidation&&binding.Shadows.Count==0
                &&(_materialValidationProofs.ContainsKey(material.Id)||_materialValidationProofs.Count<Math.Max(MaterialProgramLibrary.MaximumMaterials,ids.Count)))
                _materialValidationProofs[material.Id]=new(program,binding,textures.Values.Sum(t=>(long)t.LogicalBytes)+cubes.Values.Sum(t=>(long)t.LogicalBytes));
        }
        _materialHashes.Prune(ids);
        _materialBlendHashRemovals.Clear();
        foreach(string id in _materialBlendHashes.Keys)if(!ids.Contains(id))_materialBlendHashRemovals.Add(id);
        foreach(string id in _materialBlendHashRemovals)_materialBlendHashes.Remove(id);
        _materialBlendHashRemovals.Clear();
    }

    private void ValidateRetainedShadowCaster(ForwardScene scene, ForwardInstance instance,
        BoundRetainedShadowCaster caster, RenderDirectionalShadow? pendingShadow)
    {
        if (IsDeferred || !OperatingSystem.IsWindows())
            throw new RenderContractException("TARGET_RETAINED_SHADOW_FORWARD", "Retained shadow casters require Windows Vulkan Forward.");
        if (scene.Lighting is { } lighting && lighting.DirectLights.Lights.Any(light =>
            light.Type == RenderLightType.Point && lighting.LocalShadows.ContainsKey(light.Id)))
            throw new RenderContractException("RETAINED_SHADOW_CUBE_UNSUPPORTED", "Retained shadow casters do not support point light cube shadows.");
        var material = scene.Materials[caster.MaterialIndex];
        var color = scene.Materials[instance.MaterialIndex];
        if (!instance.CastShadow || instance.GpuGrassWind || scene.LodCrossfadeEnabled || HasGeneratedGeometry ||
            scene.Meshes[instance.MeshIndex].UsesGpuDeformation || scene.Meshes[caster.MeshIndex].UsesGpuDeformation)
            throw new RenderContractException("RETAINED_SHADOW_GEOMETRY",
                $"Instance '{instance.SourceEntityId}' requires CastShadow and static mesh inputs for its retained shadow caster.");
        if (material.Blend != ForwardMaterialBlend.Opaque || material.AlphaCutoff is not null ||
            material.PbrMaps?.UsesTransmission == true || color.PbrMaps?.UsesTransmission == true ||
            material.BaseTexture is not null || material.RasterState.StencilWrite ||
            ResolveMaterialProgram(material, pendingShadow) is not { } binding)
            throw new RenderContractException("RETAINED_SHADOW_MATERIAL",
                $"Shadow material '{material.Id}' must use an opaque named program. Declare cutout and texture samples in the program.");

        var package = _materialProgramLibrary!.Package(binding.ProgramId);
        if (UsesForwardVertexAttributes(package) || package.Vertex.Parameters.Any(parameter => parameter.Name == "factor") ||
            package.Fragment.Parameters.Any(parameter => parameter.Kind == "input" && parameter.Name is "factor" or "sampled"))
            throw new RenderContractException("RETAINED_SHADOW_INPUTS",
                $"Shadow material '{material.Id}' requires basic mesh inputs or its own named resources. Color-material factors and custom attribute streams are unavailable.");
        if (MaterialShaderAuthoring.IsMasked(package.Fragment) && package.Manifest.MaskedShadowVersion != 1)
            throw new RenderContractException("RETAINED_SHADOW_DISCARD_PRODUCT", $"Cook the cutout shadow product for '{material.Id}'.");
    }

    private static void RejectMaterialShadowRadius(ForwardScene scene)
    {
        if (scene.Materials.FirstOrDefault(material => material.ShadowPcfRadius.HasValue) is { } material)
            throw new RenderContractException(ForwardMaterial.ShadowPcfRadiusUnsupportedCode,
                $"Material '{material.Id}' sets ShadowPcfRadius, which requires Windows Forward.");
    }
    private MaterialProgramBinding? ResolveMaterialProgram(ForwardMaterial material,RenderDirectionalShadow? pendingShadow=null)
    {
        var preparation = pendingShadow is null ? _preparingSharedMaterials : null;
        if (preparation is null) return ResolveMaterialProgramCore(material, pendingShadow);
        if (preparation.Resolved.TryGetValue(material, out var binding)) return binding;
        if (preparation.PreviousResolved?.TryGetValue(material, out binding) == true &&
            preparation.SameViewBinding(material.Id) && SharedMaterialPreparation.CanKeep(binding))
            preparation.ResolvedReuses++;
        else
            binding = ResolveMaterialProgramCore(material, pendingShadow);
        preparation.Resolved.Add(material, binding);
        return binding;
    }
    private MaterialProgramBinding? ResolveMaterialProgramCore(ForwardMaterial material,RenderDirectionalShadow? pendingShadow)
    {
        if(UsesSortedAlphaLayer&&RenderSceneTransparency.IsSorted(material.Blend))
        {
            string id=_pipelinePaths!.ColorPipeline!.SortedAlphaLayer!.ProgramId;
            var alphaBinding=_materialProgramLibrary?.Resolve(material);
            if(alphaBinding is not null){if(alphaBinding.ProgramId!=id)throw new RenderContractException("SORTED_ALPHA_PROGRAM_OWNERSHIP");return CurrentMaterialShadowBinding(alphaBinding,pendingShadow);}
            return _sortedAlphaBinding??=new(id);
        }
        if(_materialProgramLibrary is null)
        {
            if(material.ProgramBinding is not null)throw new RenderContractException("MATERIAL_PROGRAM_LIBRARY_REQUIRED");
            return null;
        }
        var binding=DeclaredMaterialBinding(material);
        return binding is null?null:CurrentMaterialShadowBinding(binding,pendingShadow);
    }
    private string MaterialNativeHash(ForwardMaterial material,RenderDirectionalShadow? pendingShadow=null)
    {
        var preparation = pendingShadow is null ? _preparingSharedMaterials : null;
        if (preparation is null) return MaterialNativeHashCore(material, pendingShadow);
        if (preparation.Hashes.TryGetValue(material, out var hash)) return hash;
        if (preparation.PreviousHashes?.TryGetValue(material, out hash) == true &&
            preparation.PreviousResolved?.TryGetValue(material, out var resolved) == true &&
            preparation.SameViewBinding(material.Id) && SharedMaterialPreparation.CanKeep(resolved))
            preparation.HashReuses++;
        else
            hash = MaterialNativeHashCore(material, pendingShadow);
        preparation.Hashes.Add(material, hash);
        return hash;
    }
    private string MaterialNativeHashCore(ForwardMaterial material,RenderDirectionalShadow? pendingShadow)
    {
        // Resolution still validates original/current/pending Shadow authorization on every call.
        // Key the immutable source, since normalization can produce a fresh value-only binding.
        var binding=ResolveMaterialProgram(material,pendingShadow);var source=UsesSortedAlphaLayer&&RenderSceneTransparency.IsSorted(material.Blend)?binding:DeclaredMaterialBinding(material);
        var program=source is null?null:_materialProgramLibrary!.Package(source.ProgramId);
        string hash=_materialHashes.GetOrCompute(material,source,program,binding,pendingShadow,_materialHashContext??=new(this));
        if (material.VertexColors) hash = ForwardReloadPayload.Hash(System.Text.Encoding.UTF8.GetBytes(hash + "\nvertex-colors-v1"));
        if(material.Blend==ForwardMaterialBlend.Opaque)return hash;
        // Preserve the exact legacy Opaque hash. Blend selects a different native pipeline;
        // memoize its derived identity without repeating complete input hashing or allocation.
        bool attributeOffsets=material.UsePremultipliedAttributeOffsets;
        if(_materialBlendHashes.TryGetValue(material.Id,out var old)&&old.NativeInputHash==hash&&old.Blend==material.Blend&&old.AttributeOffsets==attributeOffsets)return old.Hash;
        string blendIdentity=hash+"\nforward-material-blend="+material.Blend+(attributeOffsets?"\nattribute-offsets-v1":"");
        string blendHash=Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(blendIdentity)));
        if(_materialBlendHashes.ContainsKey(material.Id)||_materialBlendHashes.Count<_materialHashes.Capacity)
            _materialBlendHashes[material.Id]=new(hash,material.Blend,attributeOffsets,blendHash);
        return blendHash;
    }
    private string MaterialValueHash(ForwardMaterial material)=>ResolveMaterialProgram(material)?.ContentSha256??"";
    private void CreateMaterialProgramPipelines()
    {
        if(_materialProgramLibrary is null)return;
        if(_materialProgramLibrary.Programs.Values.Any(p=>MaterialShaderAuthoring.IsBound(p.Fragment,p.Vertex)&&!MaterialShaderAuthoring.UsesDeviceAbi(p.Fragment)))
        {
            _vk.GetPhysicalDeviceProperties(_physical,out var properties);
            if(properties.Limits.MaxBoundDescriptorSets<3||properties.Limits.MaxUniformBufferRange<MaterialProgramBinding.UniformBytes||properties.Limits.MaxPerStageDescriptorSampledImages<6||properties.Limits.MaxDescriptorSetSampledImages<6)
                throw new RenderContractException("MATERIAL_PROGRAM_GPU_LIMIT");
            bool lights=_materialProgramLibrary.Programs.Values.Any(p=>MaterialLighting.RequiresLights(p.Fragment));
            if(lights&&properties.Limits.MaxUniformBufferRange<RenderLighting.LightBufferBytes)throw new RenderContractException("MATERIAL_LIGHTING_GPU_LIMIT");
            bool cubes=_materialProgramLibrary.Programs.Values.Any(p=>p.Fragment.Resources.Any(r=>r.Kind=="textureCube"));
            DescriptorSetLayoutBinding* bindings=stackalloc DescriptorSetLayoutBinding[11];
            bindings[0]=new(0,DescriptorType.UniformBuffer,1,ShaderStageFlags.VertexBit|ShaderStageFlags.FragmentBit);
            for(uint i=1;i<=4;i++)bindings[i]=new(i,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);
            uint bindingCount=5;if(cubes)bindings[bindingCount++]=new(5,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit);if(lights)bindings[bindingCount++]=new(6,DescriptorType.UniformBuffer,1,ShaderStageFlags.FragmentBit);
            AddMaterialFieldLayoutBindings(bindings,ref bindingCount);
            var create=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=bindingCount,PBindings=bindings};
            Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out _programInputLayout),"CreateMaterialProgramInputLayout");Created();
            DescriptorSetLayout* layouts=stackalloc DescriptorSetLayout[3]{_frameLayout,_materialLayout,_programInputLayout};
            var layout=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=3,PSetLayouts=layouts};
            var sceneRange=SceneReadPushRange;ConfigureSceneReadPushRange(ref layout,&sceneRange);
            Check(CreateBudgetPipelineLayout(_device,in layout,null,out _programPipelineLayout),"CreateMaterialProgramPipelineLayout");Created();
            if(cubes){var sampler=new SamplerCreateInfo{SType=StructureType.SamplerCreateInfo,MagFilter=Filter.Linear,MinFilter=Filter.Linear,MipmapMode=SamplerMipmapMode.Linear,AddressModeU=SamplerAddressMode.ClampToEdge,AddressModeV=SamplerAddressMode.ClampToEdge,AddressModeW=SamplerAddressMode.ClampToEdge,MaxLod=6};Check(_vk.CreateSampler(_device,in sampler,null,out _programCubeSampler),"CreateMaterialCubeSampler");Created();}
        }
        if(_programCubeSampler.Handle==0&&_materialProgramLibrary.Programs.Values.Any(p=>p.Fragment.Resources.Any(r=>r.Kind=="textureCube"))){var sampler=new SamplerCreateInfo{SType=StructureType.SamplerCreateInfo,MagFilter=Filter.Linear,MinFilter=Filter.Linear,MipmapMode=SamplerMipmapMode.Linear,AddressModeU=SamplerAddressMode.ClampToEdge,AddressModeV=SamplerAddressMode.ClampToEdge,AddressModeW=SamplerAddressMode.ClampToEdge,MaxLod=32};Check(_vk.CreateSampler(_device,in sampler,null,out _programCubeSampler),"CreateDeviceCubeSampler");Created();}
        CreateShadowMaterialProgramLayout();
        CreateCascadeMaterialProgramLayout();
        // Author material IDs own separate bindings. Identical Cook packages can
        // also share their immutable native pipelines and descriptor set layout.
        var nativePrograms = _materialProgramLibrary.IsAuthorComposition
            ? new Dictionary<MaterialShaderPackage, ProgramTarget>(ReferenceEqualityComparer.Instance) : null;
        foreach(var pair in _materialProgramLibrary.Programs.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            var target=new ProgramTarget{Id=pair.Key,Package=pair.Value,Bound=MaterialShaderAuthoring.IsBound(pair.Value.Fragment,pair.Value.Vertex),HasShadow=MaterialShaderAuthoring.ShadowResources(pair.Value.Fragment).Length>0,HasCascades=RenderShadowSampling.RequiresCascades(pair.Value.Fragment)};
            _materialProgramPipelines.Add(pair.Key,target);
            if (nativePrograms is not null && nativePrograms.TryGetValue(pair.Value, out var shared))
            {
                (target.Forward, target.Shadow, target.Layout, target.InputLayout) =
                    (shared.Forward, shared.Shadow, shared.Layout, shared.InputLayout);
                continue;
            }
            bool attributes = UsesForwardVertexAttributes(pair.Value);
            if (attributes || MaterialShaderAuthoring.UsesDeviceAbi(pair.Value.Fragment) || pair.Value.Vertex.UsesGlslVertexFields ||
                MaterialShaderAuthoring.IsGlslLit(pair.Value.Fragment) || pair.Value.Fragment.UsesImplicitImageSampling ||
                // The shared layouts have no place for image samplers. Programs without per-value checks use one for every image.
                pair.Value.ImageSamplers().Length != 0)
                CreateDedicatedMaterialLayout(target);
            else target.Layout=target.HasCascades?_cascadeProgramPipelineLayout:target.HasShadow?_shadowProgramPipelineLayout:target.Bound?_programPipelineLayout:_pipelineLayout;
            // Read and validate the same products even when Deferred has no Forward
            // raster pass. Its G-buffer program owns the actual Color pipeline;
            // these Material targets/layouts remain required by Shadow and bindings.
            var forwardVertex=pair.Value.Asset("vertex");
            string forwardProduct = UsesForwardSurfaceData ? "surface" : _pipelineSettings is null ? "fragment" : "hdr";
            var forwardFragment=pair.Value.Asset(forwardProduct);
            if(IsDeferred)SkippedDeferredForwardPipeline("deferred-skip-named-forward-color-pipeline",forwardVertex,forwardFragment);
            else target.Forward=Pipeline(forwardVertex,forwardFragment,_forwardPass,target.Layout,false,false,attributeOffsets:attributes,
                facingAsset: pair.Value.FacingAsset(forwardProduct), sceneLightShader: pair.Value);
            target.Shadow=Pipeline(pair.Value.Asset("shadow"),!_profileOpaqueNamedShadow && pair.Value.Manifest.MaskedShadowVersion==1?pair.Value.Asset("shadow-fragment"):null,_shadowPass,target.Layout,true,false,attributeOffsets:attributes);
            nativePrograms?.Add(pair.Value, target);
        }
    }
    private readonly bool _profileOpaqueNamedShadow = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_OPAQUE") == "1";
    private MaterialTarget CreateMaterialTarget(ForwardMaterial material)
    {
        var target=CreateTextureMaterial(material);
        try
        {
            var binding=ResolveMaterialProgram(material);target.Hash=MaterialNativeHash(material);target.Blend=material.Blend;
            if(binding is not null)
            {
                target.Program=_materialProgramPipelines[binding.ProgramId];target.Binding=binding;
                if(target.Program.Bound)CreateMaterialProgramInputs(target,binding);
                target.ValueDigest=UniformDigest.From(binding);
            }
            if (material.PbrMaps is { } maps) CreatePbrInputs(target, material, maps);
            else if (StandardVertexColors(material)) CreatePbrInputs(target, material, new ForwardPbrMaps());
            if(material.PbrMaps is null && (material.Blend==ForwardMaterialBlend.Additive||RenderSceneTransparency.IsSorted(material.Blend)))
            {
                var program=target.Program;
                target.AdditivePipeline=Pipeline(program?.Package.Asset("vertex")??_vertex,program?.Package.Asset(UsesForwardSurfaceData?"surface":"hdr")??_fragment,UsesSortedAlphaLayer?_premultipliedLayerPass:MainTransparentPass,program?.Layout??_pipelineLayout,false,false,true,materialBlend:material.Blend,
                    facingFragment: program is null ? StandardFacingShader(RenderSceneTransparency.IsSorted(material.Blend)) : null,
                    threeTransparent: ProfileThreeTransparent(program));
            }
            if(material.Blend==ForwardMaterialBlend.Premultiplied)
            {
                var program=target.Program??throw new RenderContractException("MATERIAL_PREMULTIPLIED_NAMED_PROGRAM_REQUIRED");
                target.PremultipliedPipeline=Pipeline(program.Package.Asset("vertex"),program.Package.Asset(UsesForwardSurfaceData?"surface":"hdr"),UsesPremultipliedLayer?_premultipliedLayerPass:MainTransparentPass,program.Layout,false,false,true,materialBlend:material.Blend,
                    transparentTemporal:MaterialShaderAuthoring.IsTemporal(program.Package.Fragment),
                    attributeOffsets: material.UsePremultipliedAttributeOffsets && UsesForwardVertexAttributes(program.Package),
                    threeTransparent: ProfileThreeTransparent(program),
                    // A lit premultiplied program (transparent Phong/Lambert/Standard) reads the same scene lights as its opaque form.
                    sceneLightShader: MaterialShaderAuthoring.IsGlslLit(program.Package.Fragment) ? program.Package : null);
            }
            return target;
        }
        catch
        {
            if(!_poisoned){FreeMaterialDescriptors(target);if(target.Image is not null)Free(target.Image);_materialCandidates.Remove(target);}
            throw;
        }
    }
    private void CreateMaterialProgramInputs(MaterialTarget target,MaterialProgramBinding binding)
    {
        var program=target.Program??throw new RenderContractException("MATERIAL_PROGRAM_BINDING");
        var data=_materialProgramLibrary!.UniformData(binding);
        int uniformBytes=MaterialShaderAuthoring.UniformByteCount(program.Package.Fragment,program.Package.Vertex);
        bool deviceAbi=MaterialShaderAuthoring.UsesDeviceAbi(program.Package.Fragment);
        if(data.Length!=uniformBytes)throw new RenderContractException("MATERIAL_UNIFORM_LAYOUT");
        var uniformBuffer=Buffer((ulong)uniformBytes,BufferUsageFlags.UniformBufferBit);target.ProgramUniform=uniformBuffer;Write(uniformBuffer,data);target.UniformWrites++;
        if (_resizedTargets is not null) RebindResizedFields(target, binding, program, _resizedTargets.Keys, false);
        var textures=binding.Textures;
        var imageSamplers = program.Package.ImageSamplers();
        foreach(var resource in MaterialShaderAuthoring.TextureResources(program.Package.Fragment))
        {
            var image = resource.Kind == "textureCube" ? UploadMaterialProgramCube(binding.Cubes[resource.Name])
                : ThreeDepthCompareSampling.Uses(program.Package.Fragment, resource.Name)
                    ? CreateThreeDepthFallback(textures[resource.Name], resource.Name)
                    : UploadMaterialProgramTexture(textures[resource.Name]);
            target.ProgramImages.Add(resource.Name,image);
        }
        var materialFields = MaterialShaderAuthoring.FieldResources(program.Package.Fragment, program.Package.Vertex);
        uint combined = (uint)materialFields.Count(field => field.ThreeSampler is not null);
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[5];
        sizes[0] = new(DescriptorType.UniformBuffer,program.HasShadow?3u:2u);
        sizes[1] = new(DescriptorType.SampledImage,deviceAbi?(uint)Math.Max(1,MaterialShaderAuthoring.TextureResources(program.Package.Fragment).Length+(program.HasCascades?4:program.HasShadow?1:0)):program.HasCascades?8u:program.HasShadow?5u:4u);
        sizes[2] = new(DescriptorType.Sampler,checked((uint)(1 + imageSamplers.Length)));
        uint poolSizeCount = 3;
        if (program.InputLayout.Handle != 0 || LegacyLibraryUsesMaterialFields)
            sizes[poolSizeCount++] = new(DescriptorType.StorageBuffer, deviceAbi ? (uint)Math.Max(1, materialFields.Length - combined + (MaterialLighting.RequiresLights(program.Package.Fragment) ? 1 : 0)) : 4u);
        if (combined != 0) sizes[poolSizeCount++] = new(DescriptorType.CombinedImageSampler, combined);
        var create=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=poolSizeCount,PPoolSizes=sizes};
        Check(CreateBudgetDescriptorPool(_device,in create,null,out target.ProgramPool),"CreateMaterialProgramPool");Created();
        DescriptorSetLayout layout=program.InputLayout.Handle!=0?program.InputLayout:program.HasCascades?_cascadeProgramInputLayout:program.HasShadow?_shadowProgramInputLayout:_programInputLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=target.ProgramPool,DescriptorSetCount=1,PSetLayouts=&layout};
        Check(_vk.AllocateDescriptorSets(_device,in allocate,out target.ProgramSet),"AllocateMaterialProgramSet");Created();
        var uniform=new DescriptorBufferInfo(uniformBuffer.Handle,0,(ulong)uniformBytes);
        int textureCount=deviceAbi?MaterialShaderAuthoring.TextureResources(program.Package.Fragment).Length:4;int fieldCount=deviceAbi?MaterialShaderAuthoring.FieldResources(program.Package.Fragment,program.Package.Vertex).Length:4;
        Span<DescriptorImageInfo> imageArray=deviceAbi?new DescriptorImageInfo[Math.Max(1,textureCount)]:stackalloc DescriptorImageInfo[4];Span<WriteDescriptorSet> writeArray=deviceAbi?new WriteDescriptorSet[checked(textureCount+fieldCount+10)]:stackalloc WriteDescriptorSet[16];
        if (imageSamplers.Length != 0)
            writeArray = new WriteDescriptorSet[checked(writeArray.Length + imageSamplers.Length)];
        var samplerInfos = new DescriptorImageInfo[imageSamplers.Length];
        fixed (DescriptorImageInfo* samplerPointers = samplerInfos)
        fixed(DescriptorImageInfo* images=imageArray)fixed(WriteDescriptorSet* writes=writeArray)
        {
        writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.ProgramSet,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.UniformBuffer,PBufferInfo=&uniform};
        var resources=MaterialShaderAuthoring.TextureResources(program.Package.Fragment);
        for(uint i=0;i<textureCount;i++)
        {
            var image=i<resources.Length?target.ProgramImages[resources[i].Name]:target.Image;
            images[i]=new(){ImageView=image.View,ImageLayout=image.Aspect == ImageAspectFlags.DepthBit
                ? ImageLayout.DepthStencilReadOnlyOptimal : ImageLayout.ShaderReadOnlyOptimal};
            writes[i+1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.ProgramSet,DstBinding=(uint)MaterialShaderAuthoring.TextureBinding(program.Package.Fragment,(int)i),DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[i]};
        }
        uint writeCount=checked((uint)textureCount+1);DescriptorBufferInfo lights=default;
        if(MaterialLighting.RequiresLights(program.Package.Fragment))
        {
            int lightBytes=binding.Lighting!.BufferBytes;var buffer=Buffer((ulong)lightBytes,deviceAbi?BufferUsageFlags.StorageBufferBit:BufferUsageFlags.UniformBufferBit);target.ProgramLights=buffer;Write(buffer,binding.Lighting!.ExportBuffer());
            lights=new(buffer.Handle,0,(ulong)lightBytes);writes[writeCount++]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.ProgramSet,DstBinding=6,DescriptorCount=1,DescriptorType=deviceAbi?DescriptorType.StorageBuffer:DescriptorType.UniformBuffer,PBufferInfo=&lights};
        }
        DescriptorImageInfo cubeSampler=new(){Sampler=_programCubeSampler};
        if(resources.Any(r=>r.Kind=="textureCube"))writes[writeCount++]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.ProgramSet,DstBinding=5,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&cubeSampler};
        for (int i = 0; i < imageSamplers.Length; i++)
        {
            var row = imageSamplers[i];
            var sampler = CreateImageSampler(textures[row.Name], ThreeDepthCompareSampling.Uses(program.Package.Fragment, row.Name));
            target.ProgramSamplers.Add(sampler);
            samplerPointers[i] = new() { Sampler = sampler };
            writes[writeCount++] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.ProgramSet,
                DstBinding = (uint)row.Binding, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &samplerPointers[i] };
        }
        DescriptorBufferInfo shadowParameters=default;DescriptorImageInfo* shadowImages=stackalloc DescriptorImageInfo[4];
        if(program.HasShadow)
        {
            var map=binding.Shadows.Values.Single();var producer=_directionalShadows[map.Id];
            var shadowData=MaterialShaderAuthoring.ShadowData(program.Package.Fragment,program.Package.Vertex,binding);target.ProgramShadow=Buffer((ulong)shadowData.Length,BufferUsageFlags.UniformBufferBit);Write(target.ProgramShadow,shadowData);
            shadowParameters=new(target.ProgramShadow.Handle,0,(ulong)shadowData.Length);
            writes[writeCount++]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.ProgramSet,DstBinding=7,DescriptorCount=1,DescriptorType=DescriptorType.UniformBuffer,PBufferInfo=&shadowParameters};
            uint boundMaps=program.HasCascades?4u:1u;
            for(uint index=0;index<boundMaps;index++){shadowImages[index]=new(){ImageView=producer.Maps[Math.Min((int)index,producer.Maps.Length-1)].Depth.Image.View,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal};writes[writeCount++]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.ProgramSet,DstBinding=8+index,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&shadowImages[index]};}
        }
        Span<DescriptorBufferInfo> fieldArray=deviceAbi?new DescriptorBufferInfo[Math.Max(1,fieldCount)]:stackalloc DescriptorBufferInfo[4];
        var fieldImages = combined == 0 ? Array.Empty<DescriptorImageInfo>() : new DescriptorImageInfo[fieldCount];
        fixed(DescriptorBufferInfo* fields=fieldArray)fixed(DescriptorImageInfo* fieldImageInfos=fieldImages){
        writeCount=WriteMaterialFieldDescriptors(target,program,binding,fields,fieldImageInfos,writes,writeCount);
        _vk.UpdateDescriptorSets(_device,writeCount,writes,0,null);}
        }
    }
    private Format ValidateMaterialProgramTexture(Texture2DAsset texture)
    {
        if(!texture.Sampler.HasLegacyFiltering)throw new RenderContractException("MATERIAL_BOUND_TEXTURE_SAMPLER_UNSUPPORTED");
        Format format = TextureFormat(texture, texture.ColorSpace == TextureColorSpace.Srgb);
        _vk.GetPhysicalDeviceFormatProperties(_physical,format,out var properties);
        var features=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferDstBit;
        if ((texture.IsBlockCompressed || texture.Sampler.Anisotropy > 1) && texture.Sampler.UsesLinear)
            features |= FormatFeatureFlags.SampledImageFilterLinearBit;
        if((properties.OptimalTilingFeatures&features)!=features)throw new RenderContractException("MATERIAL_TEXTURE_FORMAT_UNAVAILABLE");
        return format;
    }
    private NativeImage UploadMaterialProgramTexture(Texture2DAsset texture)
        => UploadImageTexture(texture, ValidateMaterialProgramTexture(texture));

    private NativeImage UploadImageTexture(Texture2DAsset texture, Format format)
    {
#if SHADER_DEVELOPMENT_WORKER
        if (BorrowDevelopmentTexture(texture, format) is { } reused) return reused;
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.TextureUpload);
#endif
        var image=Image((uint)texture.Width,(uint)texture.Height,format,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.ColorBit,(uint)texture.MipCount);
        var bytes=new byte[texture.LogicalBytes];var copies=new BufferImageCopy[texture.MipCount];int offset=0;
        for(int level=0;level<texture.MipCount;level++){var mip=texture.Mip(level);mip.CopyTo(bytes.AsSpan(offset));var(w,h)=texture.Extent(level);copies[level]=new(){BufferOffset=(ulong)offset,ImageSubresource=new(ImageAspectFlags.ColorBit,(uint)level,0,1),ImageExtent=new((uint)w,(uint)h,1)};offset+=mip.Length;}
        NativeBuffer? staging=null;
        try
        {
            staging=Buffer((ulong)bytes.Length,BufferUsageFlags.TransferSrcBit);Write(staging,bytes);Begin();
            Transition(image,ImageLayout.Undefined,ImageLayout.TransferDstOptimal,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit,0,AccessFlags.TransferWriteBit);
            fixed(BufferImageCopy* copy=copies)_vk.CmdCopyBufferToImage(_command,staging.Handle,image.Handle,ImageLayout.TransferDstOptimal,(uint)copies.Length,copy);
            Transition(image,ImageLayout.TransferDstOptimal,ImageLayout.ShaderReadOnlyOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.FragmentShaderBit,AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit);
            Submit();
            Free(staging);
#if SHADER_DEVELOPMENT_WORKER
            RegisterDevelopmentTexture(image, texture, format);
#endif
            return image;
        }
        catch{if(!_poisoned){if(staging is not null)Free(staging);Free(image);}throw;}
    }
    internal sealed record PreparedMaterialValues(string TargetHash, MaterialProgramBinding Binding,
        byte[]? Uniforms, byte[]? Lights, byte[]? Shadow);

    private PreparedMaterialValues? PrepareMaterialValues(MaterialTarget target, ForwardMaterial material)
    {
        var binding=ResolveMaterialProgram(material);if(binding is null||target.ValueHash==binding.ContentSha256)return null;
        byte[]? uniforms = null;
        if(target.ProgramUniform is not null)
        {
            uniforms = _materialProgramLibrary!.UniformData(binding);
            if (uniforms.Length != MaterialShaderAuthoring.UniformByteCount(target.Program!.Package.Fragment, target.Program.Package.Vertex))
                throw new RenderContractException("MATERIAL_UNIFORM_LAYOUT");
        }
        return new(target.Hash, binding, uniforms, target.ProgramLights is null ? null : binding.Lighting!.ExportBuffer(),
            target.ProgramShadow is null ? null : MaterialShaderAuthoring.ShadowData(
                target.Program!.Package.Fragment, target.Program.Package.Vertex, binding));
    }

    private void WriteMaterialUniforms(MaterialTarget target, byte[] uniforms)
    {
        // Preserve the immutable binding data across cube and numerical target replacement.
        if (target.SamplerMetadataOverrides is { Count: > 0 } metadata)
        {
            if (_recordingGpuFrame is { } frame)
            {
                var buffer = target.ProgramUniform!;
                frame.Uploads.Append(buffer, 0, buffer.Bytes, uniforms, metadata);
                target.UniformWrites++;
                return;
            }
            uniforms = (byte[])uniforms.Clone();
            foreach (var (offset, mipCount) in metadata)
                BinaryPrimitives.WriteSingleLittleEndian(uniforms.AsSpan(offset, sizeof(float)), mipCount);
        }
        Write(target.ProgramUniform!, uniforms);
        target.UniformWrites++;
    }

    private void UpdateMaterialProgramUniforms(MaterialTarget target, ForwardMaterial material,
        PreparedMaterialValues? prepared = null)
    {
        var values = prepared?.TargetHash == target.Hash ? prepared : PrepareMaterialValues(target, material);
        if (values is null || target.ValueHash == values.Binding.ContentSha256) return;
        if (values.Uniforms is { } uniforms) WriteMaterialUniforms(target, uniforms);
        if (values.Lights is { } lights) Write(target.ProgramLights!, lights);
        if (values.Shadow is { } shadow) Write(target.ProgramShadow!, shadow);
        target.Binding = values.Binding;
        target.ValueDigest = UniformDigest.From(values.Binding);
        _preparedPreview = null;
    }
    private void BindMaterialProgram(MaterialTarget target,DescriptorSet frame,bool shadow,float environmentIntensity=1,
        ForwardRasterState raster=default,bool mirrored=false,ForwardSide? side=null,bool receiveShadow=true,DescriptorSet? baseTexture=null,
        int? shadowPcfRadius=null, ColorDepthPhase depthPhase = ColorDepthPhase.Disabled, ForwardEnvironment? materialEnvironment = null)
    {
        var program=target.Program;var layout=program?.Layout??_pipelineLayout;
        if (program is not null && UsesForwardVertexAttributes(program.Package)) frame = AttributeFrame(frame);
        var pipeline=RasterPipeline(shadow?program?.Shadow??_shadowPipeline:MaterialForwardPipeline(target), raster, shadow, mirrored, side, receiveShadow,
            depthPhase: depthPhase);
        _vk.CmdBindPipeline(_command,PipelineBindPoint.Graphics,pipeline);
        DescriptorSet* sets=stackalloc DescriptorSet[3]{frame,baseTexture??target.Set,target.ProgramSet};
        bool maskedShadow = shadow && (program?.Package.HasMaskedShadow == true ||
            program is null && _defaultMaterialPackage is { } defaultMask && MaterialShaderAuthoring.IsGlslDiscard(defaultMask.Fragment));
        _vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Graphics,layout,0,program?.Bound==true?3u:shadow&&!maskedShadow?1u:2u,sets,0,null);
        if (!shadow && program is not null && MaterialShaderAuthoring.IsGlslLit(program.Package.Fragment))
        {
            var environment = _sceneEnvironment is { } fallback
                ? EffectiveMaterialEnvironmentSet(fallback, materialEnvironment) : throw new RenderContractException("MATERIAL_GLSL_LIT_ENVIRONMENT_BINDING");
            _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, 3, 1, in environment, 0, null);
            float* draw = stackalloc float[4] { environmentIntensity, _recordingVolume ? 1 : 0, 0, -1 };
            _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 0, 16, draw);
        }
        if(!shadow&&_mayUseSceneReadParameters&&program is not null&&MaterialSceneSampling.UsesFrame(program.Package.Fragment))
        {
            fixed(float* parameters=_sceneReadParameters)
                _vk.CmdPushConstants(_command,layout,ShaderStageFlags.FragmentBit,0,MaterialSceneSampling.FrameBytes,parameters);
        }
        if (!shadow && depthPhase != ColorDepthPhase.Prepass) BindForwardSceneLights(layout, receiveShadow, shadowPcfRadius);
    }
    private Pipeline MaterialForwardPipeline(MaterialTarget target)=>target.Blend switch{ForwardMaterialBlend.Additive or ForwardMaterialBlend.AlphaBlend or ForwardMaterialBlend.AlphaAdditive=>target.AdditivePipeline,ForwardMaterialBlend.Premultiplied=>target.PremultipliedPipeline,_=>target.Program?.Forward??_forwardPipeline};
    private void FreeMaterialProgramInputs(MaterialTarget target)
    {
        if(target.ProgramPool.Handle!=0){_vk.DestroyDescriptorPool(_device,target.ProgramPool,null);Destroyed();target.ProgramPool=default;if(target.ProgramSet.Handle!=0){Destroyed();target.ProgramSet=default;}}
        if(target.ProgramUniform is not null){Free(target.ProgramUniform);target.ProgramUniform=null;}
        if(target.ProgramLights is not null){Free(target.ProgramLights);target.ProgramLights=null;}
        if(target.ProgramShadow is not null){Free(target.ProgramShadow);target.ProgramShadow=null;}
        foreach (var sampler in target.ProgramSamplers) { _vk.DestroySampler(_device, sampler, null); Destroyed(); }
        target.ProgramSamplers.Clear();
        foreach(var image in target.ProgramImages.Values)Free(image);target.ProgramImages.Clear();
    }
    private void DestroyMaterialProgramPipelines()
    {
#if SHADER_DEVELOPMENT_WORKER
        FreeDevelopmentSwap();
#endif
        _materialHashes.Clear();_materialHashContext=null;
        _materialBlendHashes.Clear();_materialBlendHashRemovals.Clear();_materialBlendHashRemovals.Capacity=0;
        var pipelines = new HashSet<ulong>();
        var inputLayouts = new HashSet<ulong>();
        foreach (var target in _materialProgramPipelines.Values)
        {
            if (pipelines.Add(target.Forward.Handle)) FreePipeline(target.Forward);
            if (pipelines.Add(target.Shadow.Handle)) FreePipeline(target.Shadow);
            target.Forward = target.Shadow = default;
            if (target.InputLayout.Handle != 0 && inputLayouts.Add(target.InputLayout.Handle))
            {
                if (target.Layout.Handle != 0) { _vk.DestroyPipelineLayout(_device, target.Layout, null); Destroyed(); }
                _vk.DestroyDescriptorSetLayout(_device, target.InputLayout, null); Destroyed();
            }
            target.InputLayout = default;
            target.Layout = default;
        }
        if(_programPipelineLayout.Handle!=0){_vk.DestroyPipelineLayout(_device,_programPipelineLayout,null);Destroyed();_programPipelineLayout=default;}
        if(_programInputLayout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,_programInputLayout,null);Destroyed();_programInputLayout=default;}
        if(_shadowProgramPipelineLayout.Handle!=0){_vk.DestroyPipelineLayout(_device,_shadowProgramPipelineLayout,null);Destroyed();_shadowProgramPipelineLayout=default;}
        if(_shadowProgramInputLayout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,_shadowProgramInputLayout,null);Destroyed();_shadowProgramInputLayout=default;}
        if(_cascadeProgramPipelineLayout.Handle!=0){_vk.DestroyPipelineLayout(_device,_cascadeProgramPipelineLayout,null);Destroyed();_cascadeProgramPipelineLayout=default;}
        if(_cascadeProgramInputLayout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,_cascadeProgramInputLayout,null);Destroyed();_cascadeProgramInputLayout=default;}
        if(_programCubeSampler.Handle!=0){_vk.DestroySampler(_device,_programCubeSampler,null);Destroyed();_programCubeSampler=default;}
    }
    /// <summary>アップロード済みMaterialを検査する。新ABIでは可変容量と全Light走査費用も報告する。</summary>
    public MaterialProgramObservation[] InspectMaterialPrograms()
    {
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        return _materials.OrderBy(p=>p.Key,StringComparer.Ordinal).Where(p=>p.Value.Program is not null&&p.Value.Binding is not null).Select(pair=>
        {
            var target=pair.Value;var program=target.Program!;var binding=target.Binding!;var uniforms=binding.Uniforms;var textures=binding.Textures;
            return new MaterialProgramObservation(pair.Key,program.Id,program.Package.Manifest.CacheKey,program.Package.Manifest.BindingAbi,binding.ContentSha256,
                program.Package.Asset("vertex").Sha256,program.Package.Asset(UsesForwardSurfaceData?"surface":_pipelineSettings is null?"fragment":"hdr").Sha256,program.Package.Asset("shadow").Sha256,MaterialForwardPipeline(target).Handle,target.Blend!=ForwardMaterialBlend.Opaque?0:program.Shadow.Handle,program.Layout.Handle,
                target.ProgramUniform?.Handle.Handle??0,target.ProgramPool.Handle,target.ProgramSet.Handle,target.UniformWrites,
                MaterialShaderAuthoring.UserUniforms(program.Package.Fragment,program.Package.Vertex).Select((p,index)=>new MaterialUniformObservation(p.Name,p.Type.ToString(),p.Semantic.ToString(),index,uniforms[p.Name].ToArray())).ToArray(),
                MaterialShaderAuthoring.TextureResources(program.Package.Fragment).Select(p=>{var image=target.ProgramImages.GetValueOrDefault(p.Name);if(p.Kind=="textureCube"){var cube=binding.Cubes[p.Name];return new MaterialTextureObservation(p.Name,p.Semantic.ToString(),cube.ContentSha256,cube.Size,cube.Size,cube.MipCount,"Linear","CubeClamp",image?.Handle.Handle??0,image?.View.Handle??0);}var t=textures[p.Name];return new MaterialTextureObservation(p.Name,p.Semantic.ToString(),t.ContentSha256,t.Width,t.Height,t.MipCount,t.Sampler.MinFilter.ToString(),t.Sampler.WrapU.ToString(),image?.Handle.Handle??0,image?.View.Handle??0);}).ToArray()){Blend=target.Blend,DrawnForward=_materialProgramsDrawnForward.Contains(pair.Key),DrawnShadow=_materialProgramsDrawnShadow.Contains(pair.Key),LightCount=binding.Lighting?.Count??0,LightingSha256=binding.Lighting?.ContentSha256,LightingBuffer=target.ProgramLights?.Handle.Handle??0,DeviceAbiInspection=MaterialShaderAuthoring.UsesDeviceAbi(program.Package.Fragment)?MaterialShaderAuthoring.InspectDeviceAbi(program.Package.Fragment,binding):null};
        }).ToArray();
    }
    public MaterialProgramLibrary? ExportMaterialPrograms()
    {
        Own();return ExportMaterialProgramsCore();
    }
    private MaterialProgramLibrary? ExportMaterialProgramsCore(RenderDirectionalShadow? pendingShadow=null)
    {
        if(_materialProgramLibrary is null)return null;
        var defaults=_materialProgramLibrary.Defaults.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        foreach(string id in _activeMaterialIds)if(_materials[id].Binding is {} binding)defaults[id]=binding;
        defaults=defaults.ToDictionary(p=>p.Key,p=>CurrentMaterialShadowBinding(p.Value,pendingShadow),StringComparer.Ordinal);
        var shadows=_materialProgramLibrary.DeclaredShadows.ToDictionary(p=>p.Key,p=>CurrentDirectionalShadow(p.Value,pendingShadow),StringComparer.Ordinal);
        return new(_materialProgramLibrary.Programs,defaults,shadows,_materialProgramLibrary.DeviceBudget);
    }
    // This imported resource denotes the bounded set of all material texture descriptors, not an attachment.
    // Actual individual images and upload barriers remain visible through the binding/native observations.
    private CompiledRenderGraph AddMaterialProgramGraphInputs(CompiledRenderGraph graph)
    {
        if(_materialProgramLibrary is null)return graph;
        var maps=_materialProgramLibrary.DeclaredShadows.Values.OrderBy(s=>s.Id,StringComparer.Ordinal).SelectMany(s=>Enumerable.Range(0,ShadowMapCount(s)).Select(index=>(Definition:s,Index:index))).ToArray();
        var resources=graph.Resources.Append(new GraphResource("material-inputs","color","RGBA8_UNORM",true,null){InitialAccess="sampled-read"}).Concat(maps.Where(m=>!graph.Resources.Any(r=>r.Id==ShadowResource(m.Definition,m.Index))).Select(m=>new GraphResource(ShadowResource(m.Definition,m.Index),"depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",false,null))).ToArray();
        var passes=new List<GraphPass>();
        foreach(var pass in graph.Passes)
        {
            if(pass.Id is not("forward-pass" or "transparent-pass" or VolumeBackground)){passes.Add(pass);continue;}
            if(pass.Id=="forward-pass")foreach(var map in maps.Where(m=>!graph.Passes.Any(p=>p.Id==ShadowPass(m.Definition,m.Index))))passes.Add(new(ShadowPass(map.Definition,map.Index),"Public directional shadow: "+map.Definition.Id+" / "+ShadowMapId(map.Definition,map.Index),[new(ShadowResource(map.Definition,map.Index),"depth-write")],["shadow-pass"],"ForwardRenderer.RecordDirectionalShadow",_shadow.Sha256));
            passes.Add(pass with{Accesses=pass.Accesses.Append(new GraphAccess("material-inputs","sampled-read")).Concat(maps.Select(m=>new GraphAccess(ShadowResource(m.Definition,m.Index),"sampled-read"))).ToArray(),After=pass.After.Concat(maps.Select(m=>ShadowPass(m.Definition,m.Index))).ToArray()});
        }
        return RenderGraphCompiler.Compile(new(resources,passes.ToArray()),_pipelinePaths?.ColorPipeline is null?RenderGraphCapacity.Standard:PipelineGraphCapacity);
    }
    private CompiledRenderGraph AddGBufferMaterialShadowGraphInputs(GBufferTarget target,CompiledRenderGraph graph)
    {
        var maps=GBufferMaterialShadowTargets(target).SelectMany(t=>Enumerable.Range(0,t.Maps.Length).Select(index=>(Target:t,Index:index))).ToArray();
        if(maps.Length==0)return graph;
        bool layer=IsDeferredLayerGBuffer(target);
        var resources=graph.Resources.Concat(maps.Select(m=>new GraphResource(ShadowResource(m.Target.Definition,m.Index),"depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",layer,null){InitialAccess=layer?"sampled-read":"undefined"})).ToArray();
        GraphPass[] shadowPasses=layer?[]:maps.Select(m=>new GraphPass(ShadowPass(m.Target.Definition,m.Index),"Same-frame Material directional shadow: "+m.Target.Definition.Id+" / "+ShadowMapId(m.Target.Definition,m.Index),[new(ShadowResource(m.Target.Definition,m.Index),"depth-write")],[],"ForwardRenderer.RecordGBufferMaterialShadows",m.Target.Definition.ContentSha256)).ToArray();
        var passes=shadowPasses.Concat(graph.Passes.Select(p=>p.SourceSymbol!="ForwardRenderer.DrawGBuffer"?p:p with{Accesses=p.Accesses.Concat(maps.Select(m=>new GraphAccess(ShadowResource(m.Target.Definition,m.Index),"sampled-read"))).ToArray()})).ToArray();
        return RenderGraphCompiler.Compile(new(resources,passes),_pipelinePaths?.ColorPipeline is null?RenderGraphCapacity.Standard:PipelineGraphCapacity);
    }
    private void CreateShadowMaterialProgramLayout()
    {
        if(_materialProgramLibrary?.Programs.Values.Any(p=>MaterialShaderAuthoring.ShadowResources(p.Fragment).Length>0&&!RenderShadowSampling.RequiresCascades(p.Fragment))!=true)return;
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);
        if(properties.Limits.MaxPerStageDescriptorSampledImages<7||properties.Limits.MaxDescriptorSetSampledImages<7||properties.Limits.MaxPerStageDescriptorUniformBuffers<4||properties.Limits.MaxDescriptorSetUniformBuffers<4)throw new RenderContractException("RENDER_SHADOW_GPU_LIMIT");
        bool cubes=_materialProgramLibrary.Programs.Values.Any(p=>p.Fragment.Resources.Any(r=>r.Kind=="textureCube"));
        DescriptorSetLayoutBinding* bindings=stackalloc DescriptorSetLayoutBinding[13];uint count=0;bindings[count++]=new(0,DescriptorType.UniformBuffer,1,ShaderStageFlags.VertexBit|ShaderStageFlags.FragmentBit);
        for(uint i=1;i<=4;i++)bindings[count++]=new(i,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);
        if(cubes)bindings[count++]=new(5,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit);bindings[count++]=new(6,DescriptorType.UniformBuffer,1,ShaderStageFlags.FragmentBit);bindings[count++]=new(7,DescriptorType.UniformBuffer,1,ShaderStageFlags.FragmentBit);bindings[count++]=new(8,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);
        AddMaterialFieldLayoutBindings(bindings,ref count);
        var create=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=count,PBindings=bindings};Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out _shadowProgramInputLayout),"CreateShadowMaterialInputLayout");Created();
        DescriptorSetLayout* layouts=stackalloc DescriptorSetLayout[3]{_frameLayout,_materialLayout,_shadowProgramInputLayout};var layout=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=3,PSetLayouts=layouts};var sceneRange=SceneReadPushRange;ConfigureSceneReadPushRange(ref layout,&sceneRange);
        Check(CreateBudgetPipelineLayout(_device,in layout,null,out _shadowProgramPipelineLayout),"CreateShadowMaterialPipelineLayout");Created();
    }
    private void CreateCascadeMaterialProgramLayout()
    {
        if(_materialProgramLibrary?.Programs.Values.Any(p=>RenderShadowSampling.RequiresCascades(p.Fragment))!=true)return;
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);var limits=properties.Limits;
        bool cubes=_materialProgramLibrary.Programs.Values.Any(p=>p.Fragment.Resources.Any(r=>r.Kind=="textureCube"));
        uint samplers=cubes?3u:2u;
        if(limits.MaxUniformBufferRange<RenderDirectionalShadow.CascadeParameterBytes||limits.MaxPerStageDescriptorSampledImages<10||limits.MaxDescriptorSetSampledImages<10||limits.MaxPerStageDescriptorUniformBuffers<4||limits.MaxDescriptorSetUniformBuffers<4||limits.MaxPerStageDescriptorSamplers<samplers||limits.MaxDescriptorSetSamplers<samplers||limits.MaxPerStageResources<14+samplers)throw new RenderContractException("RENDER_SHADOW_CASCADE_GPU_LIMIT");
        DescriptorSetLayoutBinding* bindings=stackalloc DescriptorSetLayoutBinding[16];uint count=0;bindings[count++]=new(0,DescriptorType.UniformBuffer,1,ShaderStageFlags.VertexBit|ShaderStageFlags.FragmentBit);
        for(uint index=1;index<=4;index++)bindings[count++]=new(index,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);
        if(cubes)bindings[count++]=new(5,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit);
        bindings[count++]=new(6,DescriptorType.UniformBuffer,1,ShaderStageFlags.FragmentBit);bindings[count++]=new(7,DescriptorType.UniformBuffer,1,ShaderStageFlags.FragmentBit);
        for(uint index=8;index<=11;index++)bindings[count++]=new(index,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit);
        AddMaterialFieldLayoutBindings(bindings,ref count);
        var create=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=count,PBindings=bindings};Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out _cascadeProgramInputLayout),"CreateCascadeMaterialInputLayout");Created();
        DescriptorSetLayout* layouts=stackalloc DescriptorSetLayout[3]{_frameLayout,_materialLayout,_cascadeProgramInputLayout};var layout=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=3,PSetLayouts=layouts};var sceneRange=SceneReadPushRange;ConfigureSceneReadPushRange(ref layout,&sceneRange);
        Check(CreateBudgetPipelineLayout(_device,in layout,null,out _cascadeProgramPipelineLayout),"CreateCascadeMaterialPipelineLayout");Created();
    }
}
