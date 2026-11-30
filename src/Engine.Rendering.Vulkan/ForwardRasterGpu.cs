using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const int MaximumRasterVariants = 256;

    private readonly record struct RasterPipelineState(ForwardSide Side, bool Mirrored, bool? Test = null,
        bool? Write = null, ForwardDepthCompare Compare = ForwardDepthCompare.Less, ForwardPolygonOffset? Offset = null, bool SceneLights = false, bool LocalShadows = false, bool Wireframe = false,
        bool SingleSampleView = false, bool AlphaToCoverage = false, RasterStencil Stencil = default, bool NoColor = false, bool FullColorCube = false);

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
        bool TangentInput, bool AttributeOffsets, string? FacingFragment, SpirvAsset? FacingAsset, MaterialShaderPackage? SceneLightShader);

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

    private Pipeline RasterPipeline(Pipeline basePipeline, ForwardRasterState material, bool shadow = false,
        bool mirrored = false, ForwardSide? sideOverride = null, bool receiveShadow = true, bool singleSampleView = false)
    {
        singleSampleView = !shadow && (singleSampleView || RecordingSingleSampleView);
        bool requestedLights = !shadow && _activeForwardLights is not null;
        if (material == default && !mirrored && !requestedLights && !singleSampleView) return basePipeline;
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
                singleSampleView, material.AlphaToCoverage && !singleSampleView, RasterStencil.From(material), material.ColorWrite == false, _recordingCubeFace && CubeUsesFullColorPass);
        if (state == default) return basePipeline;
        var key = (basePipeline.Handle, state);
        if (_rasterVariants.TryGetValue(key, out var pipeline)) return pipeline;
        if (!_rasterRecipes.TryGetValue(basePipeline.Handle, out var recipe))
            throw new RenderContractException("MATERIAL_RASTER_PASS_UNSUPPORTED", "Explicit raster state requires a supported Forward triangle pass.");
        if (_rasterVariants.Count >= MaximumRasterVariants)
            throw new RenderContractException("MATERIAL_RASTER_PIPELINE_CAPACITY", $"Forward supports {MaximumRasterVariants} live raster variants per renderer.");

        var fragment = recipe.Fragment;
        var layout = recipe.Layout;
        if (state.SceneLights)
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
        var pass = state.SingleSampleView ? OffscreenViewPass(retainDepth: false, fullColorCube: state.FullColorCube) : recipe.Pass;
        pipeline = Pipeline(recipe.Vertex, fragment, pass, layout, recipe.Shadow, false, true,
            recipe.SurfaceAttachments, recipe.Blend, recipe.TransparentTemporal, recipe.DeformationMotion,
            tangentInput: recipe.TangentInput, attributeOffsets: recipe.AttributeOffsets, rasterState: state);
        _rasterVariants.Add(key, pipeline);
        return pipeline;
    }

    private void FreeRasterVariants(Pipeline basePipeline)
    {
        if (!_rasterRecipes.Remove(basePipeline.Handle) || _rasterVariants.Count == 0) return;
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

    private void PrepareForwardRasterPipelines(ForwardFrameInput input)
    {
        var scene = input.Scene;
        var views = scene.Views;
        var cube = views?.CubeCapture;
        bool capturesCube = cube is not null && WillCaptureCube(cube);
        bool reverse = capturesCube || views?.Views.Any(view => view.Reflection is not null) == true;
        bool separateSamples = Msaa != RenderMsaaSamples.Disabled && (capturesCube || views?.Views.Count > 0);
        if (!separateSamples && !reverse && _activeForwardLights is null && !scene.Materials.Any(m => m.RasterState != default)) return;
        // Build candidates before recording commands. A rejected pipeline does not clear the previous frame.
        var previous = _rasterVariants.Keys.ToHashSet();
        try
        {
            foreach (var instance in scene.Instances)
            {
                var material = scene.Materials[instance.MaterialIndex];
                bool inSingleSampleView = separateSamples && material.Blend == ForwardMaterialBlend.Opaque &&
                    (capturesCube && views!.IncludesCube(cube!, material.Id, instance.ObjectId) ||
                    views!.Views.Any(view => views.Includes(view, material.Id, instance.ObjectId)));
                if (!inSingleSampleView && !reverse && material.RasterState == default && _activeForwardLights is null) continue;
                var target = _materials[material.Id];
                bool mirrored = UsesMirroredFaces(material, instance);
                bool tangents = !scene.Meshes[instance.MeshIndex].TangentData.IsEmpty;
                var color = SceneRasterBase(scene, material, target, tangents);
                if (HasTwoFaceDraws(material))
                {
                    _ = RasterPipeline(color, material.RasterState, mirrored: mirrored, sideOverride: ForwardSide.Back, receiveShadow: instance.ReceiveShadow);
                    _ = RasterPipeline(color, material.RasterState, mirrored: mirrored, sideOverride: ForwardSide.Front, receiveShadow: instance.ReceiveShadow);
                    if (reverse && !separateSamples)
                    {
                        _ = RasterPipeline(color, material.RasterState, mirrored: !mirrored, sideOverride: ForwardSide.Back, receiveShadow: instance.ReceiveShadow);
                        _ = RasterPipeline(color, material.RasterState, mirrored: !mirrored, sideOverride: ForwardSide.Front, receiveShadow: instance.ReceiveShadow);
                    }
                }
                else
                {
                    _ = RasterPipeline(color, material.RasterState, mirrored: mirrored, receiveShadow: instance.ReceiveShadow);
                    if (reverse && !separateSamples) _ = RasterPipeline(color, material.RasterState, mirrored: !mirrored, receiveShadow: instance.ReceiveShadow);
                    if (inSingleSampleView)
                    {
                        _ = RasterPipeline(color, material.RasterState, mirrored: mirrored,
                            receiveShadow: instance.ReceiveShadow, singleSampleView: true);
                        if (reverse)
                            _ = RasterPipeline(color, material.RasterState, mirrored: !mirrored,
                                receiveShadow: instance.ReceiveShadow, singleSampleView: true);
                    }
                }
                if ((input.ShadowEnabled || _activeLocalShadows is not null) && instance.CastShadow && material.PbrMaps?.UsesTransmission != true)
                    _ = RasterPipeline(ShadowRasterBase(material, target), material.RasterState, shadow: true, mirrored: mirrored);
            }
        }
        catch
        {
            foreach (var key in _rasterVariants.Keys.Where(key => !previous.Contains(key)).ToArray())
            {
                FreePipeline(_rasterVariants[key]);
                _rasterVariants.Remove(key);
            }
            throw;
        }
    }
}
