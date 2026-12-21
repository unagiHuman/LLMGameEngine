using System.Diagnostics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const int MaximumRasterVariants = 256;
    // With an explicit DeviceBudget the material programs are budgeted instead of counted (as for G-buffer programs),
    // so the variant bound follows them: each program may hold this many raster states (sides, views, depth and blend settings).
    private const int MaximumRasterStatesPerProgram = 64;

    private enum ColorDepthPhase { Disabled, Prepass, Equal }

    private readonly record struct RasterPipelineState(ForwardSide Side, bool Mirrored, bool? Test = null,
        bool? Write = null, ForwardDepthCompare Compare = ForwardDepthCompare.Less, ForwardPolygonOffset? Offset = null, bool SceneLights = false, bool LocalShadows = false, bool Wireframe = false,
        bool SingleSampleView = false, bool AlphaToCoverage = false, RasterStencil Stencil = default, bool NoColor = false, Format ViewColorFormat = Format.Undefined,
        ColorDepthPhase DepthPhase = ColorDepthPhase.Disabled, ForwardColorBlend? ColorBlend = null, bool DepthOnlyView = false,
        ViewResolve Resolve = default, bool SkipObjectId = false);

    // Only a shared presentation submission can omit identity. A diagnostic
    // recording on the same renderer must still bind the regular raster variant.
    private bool _skipMainObjectId;
    private bool ColorOnlyPresentation(CompiledRenderGraph graph, out bool depth)
    {
        depth = false;
        if (!_independentBlendEnabled || UsesForwardSurfaceData || UsesForwardTaa || _usesMotion ||
            _rasterOutputs.Length != 0 || IsDeferred ||
            (_outputViews.Count != 0 && Msaa == RenderMsaaSamples.Disabled)) return false;
        foreach (var pass in graph.Passes)
            foreach (var access in pass.Accesses)
            {
                if (access.ResourceId == "depth" && pass.Id != "forward-pass") depth = true;
                if (access.ResourceId == "objectId" && (pass.Id != "forward-pass" || access.Access != "color-write"))
                    return false;
            }
        return true;
    }

    private readonly record struct RasterStencil(bool Enabled, ForwardStencilFunc Func, byte Reference, byte CompareMask, byte WriteMask,
        ForwardStencilOp Fail, ForwardStencilOp DepthFail, ForwardStencilOp Pass)
    {
        internal static RasterStencil From(ForwardRasterState state) => state.StencilWrite
            ? new(true, state.StencilFunc, state.StencilRef, state.StencilFuncMask ?? 255, state.StencilWriteMask ?? 255,
                state.StencilFail, state.StencilZFail, state.StencilZPass)
            : default;

        internal StencilOpState Vulkan() => new(Op(Fail), Op(Pass), Op(DepthFail), Func switch
        {
            ForwardStencilFunc.Always => CompareOp.Always, ForwardStencilFunc.Never => CompareOp.Never, ForwardStencilFunc.Less => CompareOp.Less,
            ForwardStencilFunc.Equal => CompareOp.Equal, ForwardStencilFunc.LessOrEqual => CompareOp.LessOrEqual, ForwardStencilFunc.Greater => CompareOp.Greater,
            ForwardStencilFunc.NotEqual => CompareOp.NotEqual, ForwardStencilFunc.GreaterOrEqual => CompareOp.GreaterOrEqual,
            _ => throw new RenderContractException("MATERIAL_STENCIL_STATE")
        }, CompareMask, WriteMask, Reference);

        private static StencilOp Op(ForwardStencilOp op) => op switch
        {
            ForwardStencilOp.Keep => StencilOp.Keep, ForwardStencilOp.Zero => StencilOp.Zero, ForwardStencilOp.Replace => StencilOp.Replace,
            ForwardStencilOp.Increment => StencilOp.IncrementAndClamp, ForwardStencilOp.Decrement => StencilOp.DecrementAndClamp,
            ForwardStencilOp.IncrementWrap => StencilOp.IncrementAndWrap, ForwardStencilOp.DecrementWrap => StencilOp.DecrementAndWrap,
            ForwardStencilOp.Invert => StencilOp.Invert, _ => throw new RenderContractException("MATERIAL_STENCIL_STATE")
        };
    }

    private sealed record RasterPipelineRecipe(SpirvAsset Vertex, SpirvAsset? Fragment, RenderPass Pass, PipelineLayout Layout,
        bool Shadow, uint SurfaceAttachments, ForwardMaterialBlend Blend, bool TransparentTemporal, bool DeformationMotion,
        bool TangentInput, bool AttributeOffsets, string? FacingFragment, SpirvAsset? FacingAsset, MaterialShaderPackage? SceneLightShader,
        bool ThreeTransparent);

    private readonly Dictionary<ulong, RasterPipelineRecipe> _rasterRecipes = [];
    private readonly Dictionary<(ulong BasePipeline, RasterPipelineState State), Pipeline> _rasterVariants = [];

    private static bool IsStandardSurfaceLightMaterial(MaterialShaderPackage? package) =>
        package is not null && package.Vertex.IrSha256 == StandardLegacyPackage.Value.Vertex &&
        (package.Fragment.IrSha256 == StandardSurfaceHash.Value || package.Fragment.IrSha256 == StandardLegacyPackage.Value.Fragment);

    private string? StandardFacingShader(bool transparent = false)
    {
        if (UsesForwardSurfaceData || _defaultMaterialPackage is not null &&
            (_defaultMaterialPackage.Fragment.IrSha256, _defaultMaterialPackage.Vertex.IrSha256) != StandardLegacyPackage.Value)
            return null;
        if (_pipelineSettings is null) return "forward-facing.frag.spv";
        return transparent ? "hdr-alpha-facing.frag.spv" : "hdr-facing.frag.spv";
    }

    private static bool MirrorFaces(ForwardInstance instance) => instance.World.GetDeterminant() < 0;

    private static bool UsesMirroredFaces(ForwardMaterial material, ForwardInstance instance) =>
        (material.RasterState.Side != ForwardSide.Legacy || material.RasterState.ShadowSide is not null) && MirrorFaces(instance);

    private static bool HasTwoFaceDraws(ForwardMaterial material) => material.RasterState.Side == ForwardSide.Double &&
        material.Blend != ForwardMaterialBlend.Opaque && !material.RasterState.ForceSinglePass;

    private static CullModeFlags RasterCull(ForwardSide side) => side switch
    {
        ForwardSide.Front => CullModeFlags.BackBit,
        ForwardSide.Back => CullModeFlags.FrontBit,
        _ => CullModeFlags.None
    };

    private static BlendFactor AttachmentBlendFactor(ForwardBlendFactor value) => value switch
    {
        ForwardBlendFactor.Zero => BlendFactor.Zero,
        ForwardBlendFactor.One => BlendFactor.One,
        ForwardBlendFactor.SourceColor => BlendFactor.SrcColor,
        ForwardBlendFactor.OneMinusSourceColor => BlendFactor.OneMinusSrcColor,
        ForwardBlendFactor.SourceAlpha => BlendFactor.SrcAlpha,
        ForwardBlendFactor.OneMinusSourceAlpha => BlendFactor.OneMinusSrcAlpha,
        ForwardBlendFactor.DestinationAlpha => BlendFactor.DstAlpha,
        ForwardBlendFactor.OneMinusDestinationAlpha => BlendFactor.OneMinusDstAlpha,
        ForwardBlendFactor.DestinationColor => BlendFactor.DstColor,
        ForwardBlendFactor.OneMinusDestinationColor => BlendFactor.OneMinusDstColor,
        ForwardBlendFactor.SourceAlphaSaturate => BlendFactor.SrcAlphaSaturate,
        _ => throw new RenderContractException("MATERIAL_COLOR_BLEND_STATE")
    };

    private static CompareOp RasterCompare(ForwardDepthCompare compare) => compare switch
    {
        ForwardDepthCompare.Less => CompareOp.Less,
        ForwardDepthCompare.Never => CompareOp.Never,
        ForwardDepthCompare.Equal => CompareOp.Equal,
        ForwardDepthCompare.LessOrEqual => CompareOp.LessOrEqual,
        ForwardDepthCompare.Greater => CompareOp.Greater,
        ForwardDepthCompare.NotEqual => CompareOp.NotEqual,
        ForwardDepthCompare.GreaterOrEqual => CompareOp.GreaterOrEqual,
        ForwardDepthCompare.Always => CompareOp.Always,
        _ => throw new RenderContractException("MATERIAL_DEPTH_COMPARE")
    };

    private int CountRasterVariants(ulong handle)
    {
        int count = 0;
        foreach (var key in _rasterVariants.Keys)
            if (key.BasePipeline == handle) count++;
        return count;
    }

    private Pipeline RasterPipeline(Pipeline basePipeline, ForwardRasterState material, bool shadow = false,
        bool mirrored = false, ForwardSide? sideOverride = null, bool receiveShadow = true, bool singleSampleView = false,
        ColorDepthPhase depthPhase = ColorDepthPhase.Disabled)
    {
#if SHADER_DEVELOPMENT_WORKER
        if (developmentSwap?.TryGetValue(basePipeline.Handle, out var preview) == true) basePipeline = preview;
#endif
        var resolve = shadow ? default : RecordingViewResolve;
        singleSampleView = !shadow && !resolve.Enabled && (singleSampleView || RecordingSeparateView);
        bool requestedLights = !shadow && depthPhase != ColorDepthPhase.Prepass && _activeForwardLights is not null;
        if (!_skipMainObjectId && material == default && !mirrored && !requestedLights && !singleSampleView && !resolve.Enabled && depthPhase == ColorDepthPhase.Disabled) return basePipeline;
        if (material.Wireframe && !_wireframeSupported)
            throw new RenderContractException("FORWARD_WIREFRAME_DEVICE_UNSUPPORTED", "Wireframe requires Vulkan fillModeNonSolid.");
        string? lightFragment = null;
        bool packageLights = false;
        if (requestedLights && _rasterRecipes.TryGetValue(basePipeline.Handle, out var lightRecipe))
        {
            lightFragment = lightRecipe.FacingFragment;
            packageLights = !UsesForwardSurfaceData && lightRecipe.SceneLightShader is { HasSceneLights: true };
            if (UsesForwardSurfaceData && basePipeline.Handle == _forwardPipeline.Handle &&
                IsStandardSurfaceLightMaterial(_defaultMaterialPackage))
                lightFragment = "hdr-surface-facing.frag.spv";
            // The authoring session's built-in HDR surface uses the same vertex and base texture
            // ABI, but its regular raster recipe has no legacy facing variant.
            if (lightFragment is null && basePipeline.Handle == _forwardPipeline.Handle &&
                _activeForwardLights!.Lighting.RectAreaLights.Count != 0 &&
                _defaultMaterialPackage is { } standard &&
                standard.Fragment.IrSha256 == StandardSurfaceHash.Value &&
                standard.Vertex.IrSha256 == StandardLegacyPackage.Value.Vertex)
                lightFragment = "hdr-facing.frag.spv";
        }
        bool sceneLights = packageLights || lightFragment is not null;
        var side = shadow ? material.EffectiveShadowSide : sideOverride ?? material.Side;
        var state = shadow ? new RasterPipelineState(side, mirrored && side != ForwardSide.Legacy, Wireframe: material.Wireframe)
            : new RasterPipelineState(side, mirrored, material.DepthTest, material.DepthWrite, material.DepthCompare, material.PolygonOffset, sceneLights,
                sceneLights && receiveShadow && _activeLocalShadows is not null, material.Wireframe,
                singleSampleView, material.ThreeAlphaToCoverage
                    ? (resolve.Enabled ? resolve.Samples != SampleCountFlags.Count1Bit : !singleSampleView && !RecordingDepthOnlyView && Msaa != RenderMsaaSamples.Disabled)
                    : material.AlphaToCoverage && !singleSampleView, RasterStencil.From(material), material.ColorWrite == false,
                RecordingViewColorFormat, depthPhase, material.ColorBlend, RecordingDepthOnlyView, resolve);
        if (_skipMainObjectId && !shadow && !singleSampleView && !resolve.Enabled && !state.NoColor)
            state = state with { SkipObjectId = true };
        if (state == default) return basePipeline;
        var key = (basePipeline.Handle, state);
        if (_rasterVariants.TryGetValue(key, out var pipeline)) return pipeline;
        if (!_rasterRecipes.TryGetValue(basePipeline.Handle, out var recipe))
            throw new RenderContractException("MATERIAL_RASTER_PASS_UNSUPPORTED", "Explicit raster state requires a supported Forward triangle pass.");
        if (ActiveDeviceBudget is null ? _rasterVariants.Count >= MaximumRasterVariants
            : CountRasterVariants(basePipeline.Handle) >= MaximumRasterStatesPerProgram)
            throw new RenderContractException("MATERIAL_RASTER_PIPELINE_CAPACITY",
                (ActiveDeviceBudget is null
                    ? $"Forward supports {MaximumRasterVariants} live raster variants per renderer without a DeviceBudget pipeline. "
                    : $"With a DeviceBudget pipeline each material program supports {MaximumRasterStatesPerProgram} live raster states. ") +
                "A variant is one (material program, raster state) pair; " +
                $"{_rasterVariants.Keys.Select(key => key.BasePipeline).Distinct().Count()} programs already hold {_rasterVariants.Count}. " +
                $"Next state: side {state.Side}, mirrored {state.Mirrored}, depth-only view {state.DepthOnlyView}, offscreen view {state.SingleSampleView}, depth phase {state.DepthPhase}. " +
                "Each extra view kind (depth-only target, offscreen color target, mirrored reflection) or side/depth/blend setting of a program adds a variant.");

        var fragment = recipe.Fragment;
        var layout = recipe.Layout;
        if (depthPhase == ColorDepthPhase.Prepass)
            fragment = recipe.SceneLightShader?.ColorDepthAsset;
        else if (state.SceneLights)
        {
            bool facing = state.Side is ForwardSide.Back or ForwardSide.Double;
            if (packageLights) fragment = recipe.SceneLightShader!.SceneLightAsset(facing, state.LocalShadows);
            else
            {
                string name = lightFragment!;
                if (!facing) name = name.Replace("-facing", "", StringComparison.Ordinal);
                string suffix = state.LocalShadows ? "-local-shadows.frag.spv" : "-lights.frag.spv";
                fragment = ReadSceneEnvironmentShader(name.Replace(".frag.spv", suffix, StringComparison.Ordinal), 4);
            }
            layout = ForwardLightPipelineLayout(layout, state.LocalShadows);
        }
        else if (!shadow && state.Side is ForwardSide.Back or ForwardSide.Double)
            fragment = recipe.FacingAsset ?? (recipe.FacingFragment is { } name ? ReadSceneEnvironmentShader(name, 4) : fragment);
        else if (!shadow && recipe.FacingFragment == "hdr-alpha-facing.frag.spv")
            fragment = ReadSceneEnvironmentShader("hdr-alpha.frag.spv", 4);
        var pass = resolve.Enabled ? MultisampleViewPass(resolve) : state.DepthOnlyView ? _shadowPass :
            state.SingleSampleView ? OffscreenViewPass(retainDepth: false, state.ViewColorFormat) : recipe.Pass;
        pipeline = Pipeline(recipe.Vertex, fragment, pass, layout, recipe.Shadow, false, true,
            recipe.SurfaceAttachments, recipe.Blend, recipe.TransparentTemporal, recipe.DeformationMotion,
            tangentInput: recipe.TangentInput, attributeOffsets: recipe.AttributeOffsets, rasterState: state,
            threeTransparent: recipe.ThreeTransparent);
        _rasterVariants.Add(key, pipeline);
        return pipeline;
    }

    private void FreeRasterVariants(Pipeline basePipeline)
    {
        if (!_rasterRecipes.Remove(basePipeline.Handle)) return;
        _rasterRecipeRevision++;
        if (_rasterVariants.Count == 0) return;
        foreach (var key in _rasterVariants.Keys.Where(key => key.BasePipeline == basePipeline.Handle).ToArray())
        {
            FreePipeline(_rasterVariants[key]);
            _rasterVariants.Remove(key);
        }
    }

    private Pipeline SceneRasterBase(ForwardScene scene, ForwardMaterial material, MaterialTarget target, bool tangents)
    {
        if (target.Pbr is not null)
            return _pbrPipelines[(material.Blend, tangents, StandardVertexColors(material), material.PbrMaps?.UsesTransmission == true, material.PbrMaps?.UsesSheen == true, material.PbrMaps?.UsesExtras == true, material.PbrMaps?.ShadowOnly == true)];
        if (scene.Environment is not null && HasStandardEnvironmentSurface(material))
            return _sceneEnvironmentPipelines[material.Blend];
        return MaterialForwardPipeline(target);
    }

    private Pipeline ShadowRasterBase(ForwardMaterial material, MaterialTarget target)
    {
        if (material.AlphaCutoff is not null)
            return target.Pbr is null ? _sceneEnvironmentMaskShadowPipeline : PbrShadowPipeline(StandardVertexColors(material), material.PbrMaps?.UsesSheen == true, material.PbrMaps?.UsesExtras == true);
        return target.Program?.Shadow ?? _shadowPipeline;
    }

    internal readonly record struct ForwardRasterRequest(int MaterialIndex, bool SingleSampleView, bool Mirrored,
        bool Tangents, bool ReceiveShadow, bool CastShadow);

    private static ForwardRasterRequest RasterRequest(ForwardScene scene, ForwardInstance instance,
        bool separateSamples, bool capturesCube)
    {
        var material = scene.Materials[instance.MaterialIndex];
        var views = scene.Views;
        bool singleSampleView = separateSamples && material.Blend == ForwardMaterialBlend.Opaque &&
            (capturesCube && views!.IncludesCube(views.CubeCapture!, material.Id, instance) ||
            views!.Views.Any(view => views.Includes(view, material.Id, instance)));
        return new(instance.MaterialIndex, singleSampleView, UsesMirroredFaces(material, instance),
            !scene.Meshes[instance.MeshIndex].TangentData.IsEmpty, instance.ReceiveShadow, instance.CastShadow);
    }

    private ForwardRasterRequest[] PrepareSharedRasterRequests(ForwardScene scene)
    {
        // Preparation excludes a frame that captures its cube. The remaining
        // draw variants depend on declarations, not on the retiring frame.
        bool separateSamples = Msaa != RenderMsaaSamples.Disabled && scene.Views?.Views.Count > 0;
        bool reverse = scene.Views?.Views.Any(view => view.Reflection is not null) == true;
        if (!separateSamples && !reverse && scene.Lighting is not { Count: > 0 } &&
            !scene.Materials.Any(material => material.RasterState != default)) return [];
        var seen = new HashSet<ForwardRasterRequest>();
        var requests = new List<ForwardRasterRequest>();
        foreach (var instance in scene.Instances)
        {
            var request = RasterRequest(scene, instance, separateSamples, capturesCube: false);
            if (seen.Add(request)) requests.Add(request);
        }
        return requests.ToArray();
    }

    // The unique requests of the last prepared scene. A request reads only the row,
    // the material id/blend/raster state, the mesh tangents and the additional
    // view membership, so equal inputs give the same ordered requests. Variants are still prepared.
    // Only an owned (borrowed, immutable) snapshot is remembered; caller arrays may change in place.
    private sealed record RasterRequestMemo(ForwardScene Scene, bool CapturesCube, bool SeparateSamples,
        ForwardRasterRequest[] Requests);
    private RasterRequestMemo? _rasterRequestMemo;

    private ForwardRasterRequest[]? ReusableRasterRequests(ForwardScene scene, bool capturesCube, bool separateSamples)
    {
        if (_fullFrameValidation || _legacyCpuPreparation || _rasterRequestMemo is not { } memo ||
            memo.CapturesCube != capturesCube || memo.SeparateSamples != separateSamples ||
            memo.Scene.Materials.Length != scene.Materials.Length ||
            !ReferenceEquals(memo.Scene.Meshes, scene.Meshes) && !SameTangentInputs(memo.Scene, scene))
            return null;
        if (!ReferenceEquals(memo.Scene.Materials, scene.Materials))
            for (int index = 0; index < scene.Materials.Length; index++)
            {
                var before = memo.Scene.Materials[index];
                var after = scene.Materials[index];
                if (!ReferenceEquals(before, after) && (before.Id != after.Id || before.Blend != after.Blend ||
                    before.RasterState != after.RasterState)) return null;
            }
        if ((memo.Scene.Views is null) != (scene.Views is null) ||
            memo.Scene.Views is { } oldViews && !SameAdditionalViewMembership(oldViews, scene.Views!)) return null;
        if (!ReferenceEquals(memo.Scene.Instances, scene.Instances))
        {
            if (ConsecutiveRetainedDelta(memo.Scene, scene) is not { } delta ||
                !ReferenceEquals(memo.Scene.RetainedVersion!.Layout, delta.Layout)) return null;
            // A new bone palette or transparent sort priority need not change
            // the ordered requests. Compare the actual keys, including winding.
            foreach (int i in delta.RowChanges)
                if (RasterRequest(memo.Scene, memo.Scene.Instances[i], separateSamples, capturesCube) !=
                    RasterRequest(scene, scene.Instances[i], separateSamples, capturesCube)) return null;
        }
        return memo.Requests;
    }

    private readonly record struct PreparedPipelineRaster(ForwardScene Scene, SharedPreparationDependencies Dependencies,
        long MaterialRevision, long RecipeRevision, bool Shadows, bool LocalShadows);
    private PreparedPipelineRaster? _preparedPipelineRaster;
    private long _rasterRecipeRevision;

    private void PrepareForwardRasterPipelines(ForwardFrameInput input, ForwardRasterRequest[]? prepared = null, bool owned = false)
    {
        long setupStarted = BeginPipelineDetailProfile();
        var scene = input.Scene;
        var dependencies = owned && CanReusePipelineConfiguration(scene) ? PipelineConfigurationDependencies(input) : null;
        bool localShadows = _activeLocalShadows is not null;
        if (dependencies is not null && _preparedPipelineRaster is { } cached &&
            cached.MaterialRevision == _materialCacheRevision && cached.RecipeRevision == _rasterRecipeRevision &&
            cached.Shadows == input.ShadowEnabled && cached.LocalShadows == localShadows &&
            dependencies.Matches(cached.Dependencies) && SamePipelineDeclarations(cached.Scene, scene) &&
            SamePipelineRows(cached.Scene, scene, raster: true))
        {
            if (!ReferenceEquals(cached.Scene, scene)) _preparedPipelineRaster = cached with { Scene = scene };
            return;
        }
        var views = scene.Views;
        var cube = views?.CubeCapture;
        bool capturesCube = cube is not null && WillCaptureCube(cube);
        bool reverse = capturesCube;
        if (views is not null)
            for (int i = 0; !reverse && i < views.Views.Count; i++)
                reverse = views.Views[i].Reflection is not null;
        bool separateSamples = Msaa != RenderMsaaSamples.Disabled && (capturesCube || views?.Views.Count > 0);
        if (!separateSamples && !reverse && _activeForwardLights is null && !scene.Materials.Any(m => m.RasterState != default)) return;
        // Build candidates before recording commands. A rejected pipeline does not clear the previous frame.
        var previous = _rasterVariants.Keys.ToHashSet();
        long setupEnd = setupStarted == 0 ? 0 : Stopwatch.GetTimestamp();
        ProfilePipelineDetail("raster-prepare-setup", setupEnd - setupStarted);
        long requestTicks = 0, variantTicks = 0;
        try
        {
            if (prepared is not null)
            {
                foreach (var request in prepared)
                    PrepareForwardRasterPipeline(input, request, reverse, separateSamples);
                if (setupEnd != 0) variantTicks = Stopwatch.GetTimestamp() - setupEnd;
            }
            else if (owned && ReusableRasterRequests(scene, capturesCube, separateSamples) is { } reused)
            {
                foreach (var request in reused)
                    PrepareForwardRasterPipeline(input, request, reverse, separateSamples);
                if (setupEnd != 0) variantTicks = Stopwatch.GetTimestamp() - setupEnd;
                _rasterRequestMemo = _rasterRequestMemo! with { Scene = scene };
            }
            else
            {
                // A request is a pure value of this frame's material and row; preparing an equal request
                // again finds the same variants. Keep the first occurrence so the same row fails first.
                _rasterRequestMemo = null;
                var unique = new HashSet<ForwardRasterRequest>();
                var ordered = new List<ForwardRasterRequest>();
                foreach (var instance in scene.Instances)
                {
                    long start = setupStarted == 0 ? 0 : Stopwatch.GetTimestamp();
                    var request = RasterRequest(scene, instance, separateSamples, capturesCube);
                    long variant = start == 0 ? 0 : Stopwatch.GetTimestamp();
                    if (unique.Add(request))
                    {
                        PrepareForwardRasterPipeline(input, request, reverse, separateSamples);
                        ordered.Add(request);
                    }
                    if (start != 0)
                    {
                        requestTicks += variant - start;
                        variantTicks += Stopwatch.GetTimestamp() - variant;
                    }
                }
                if (owned) _rasterRequestMemo = new(scene, capturesCube, separateSamples, ordered.ToArray());
            }
            ProfilePipelineDetail("raster-prepare-requests", requestTicks);
            ProfilePipelineDetail("raster-prepare-variants", variantTicks);
            if (dependencies is not null)
                _preparedPipelineRaster = new(scene, dependencies, _materialCacheRevision, _rasterRecipeRevision,
                    input.ShadowEnabled, localShadows);
        }
        catch
        {
            foreach (var key in _rasterVariants.Keys.ToArray())
            {
                if (previous.Contains(key)) continue;
                FreePipeline(_rasterVariants[key]);
                _rasterVariants.Remove(key);
            }
            throw;
        }
    }

    private void PrepareForwardRasterPipeline(ForwardFrameInput input, ForwardRasterRequest request, bool reverse, bool separateSamples)
    {
        var scene = input.Scene;
        var material = scene.Materials[request.MaterialIndex];
        if (!request.SingleSampleView && !reverse && material.RasterState == default && _activeForwardLights is null) return;
        var target = _materials[material.Id];
        var color = SceneRasterBase(scene, material, target, request.Tangents);
        bool mirrored = request.Mirrored, receiveShadow = request.ReceiveShadow;
        if (HasTwoFaceDraws(material))
        {
            _ = RasterPipeline(color, material.RasterState, mirrored: mirrored, sideOverride: ForwardSide.Back, receiveShadow: receiveShadow);
            _ = RasterPipeline(color, material.RasterState, mirrored: mirrored, sideOverride: ForwardSide.Front, receiveShadow: receiveShadow);
            if (reverse && !separateSamples)
            {
                _ = RasterPipeline(color, material.RasterState, mirrored: !mirrored, sideOverride: ForwardSide.Back, receiveShadow: receiveShadow);
                _ = RasterPipeline(color, material.RasterState, mirrored: !mirrored, sideOverride: ForwardSide.Front, receiveShadow: receiveShadow);
            }
        }
        else
        {
            _ = RasterPipeline(color, material.RasterState, mirrored: mirrored, receiveShadow: receiveShadow);
            if (reverse && !separateSamples) _ = RasterPipeline(color, material.RasterState, mirrored: !mirrored, receiveShadow: receiveShadow);
            if (request.SingleSampleView)
            {
                _ = RasterPipeline(color, material.RasterState, mirrored: mirrored, receiveShadow: receiveShadow, singleSampleView: true);
                if (reverse)
                    _ = RasterPipeline(color, material.RasterState, mirrored: !mirrored, receiveShadow: receiveShadow, singleSampleView: true);
            }
        }
        if ((input.ShadowEnabled || _activeLocalShadows is not null) && request.CastShadow && material.PbrMaps?.UsesTransmission != true)
            _ = RasterPipeline(ShadowRasterBase(material, target), material.RasterState, shadow: true, mirrored: mirrored);
    }
}
