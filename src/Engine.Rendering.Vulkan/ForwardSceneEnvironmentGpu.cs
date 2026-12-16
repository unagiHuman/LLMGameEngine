using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly string _forwardShaderDirectory;
    private SceneEnvironmentTarget? _sceneEnvironment;
    private DescriptorSetLayout _sceneEnvironmentDescriptorLayout;
    private PipelineLayout _sceneEnvironmentLayout;
    private Sampler _sceneEnvironmentSampler;
    private readonly Dictionary<ForwardMaterialBlend, Pipeline> _sceneEnvironmentPipelines = [];
    private Pipeline _sceneBackgroundPipeline, _fullColorCubeBackgroundPipeline;
    private Pipeline _singleSampleViewBackgroundPipeline;
    private Pipeline _sceneEnvironmentMaskShadowPipeline;
    private static readonly Lazy<string> StandardSurfaceHash = new(() => MaterialShaderAuthoring.SurfaceFragment().IrSha256);
    private static readonly Lazy<(string Fragment, string Vertex)> StandardLegacyPackage = new(() =>
        (MaterialShaderAuthoring.Fragment().IrSha256, MaterialShaderAuthoring.Vertex().IrSha256));
    private static readonly Lazy<TextureCubeAsset> EmptyEnvironmentCube = new(() =>
        TextureCubeAsset.FromMips(1, [Enumerable.Range(0, 6).Select(_ => new float[] { 0, 0, 0, 1 })]));

    private sealed class SceneEnvironmentTarget(ForwardEnvironment? lighting, ForwardEnvironmentBackground? background,
        bool needsLitFallback)
    {
        public ForwardEnvironment? Lighting { get; } = lighting;
        public ForwardEnvironmentBackground? Background { get; } = background;
        public bool NeedsLitFallback { get; } = needsLitFallback;
        public Dictionary<string, NativeImage> Cubes { get; } = new(StringComparer.Ordinal);
        public Dictionary<ForwardEnvironment, SceneEnvironmentTarget>? MaterialSets;
        public ForwardEnvironment? MaterialCube { get; init; }
        public DescriptorPool Pool;
        public DescriptorSet Set;
        public NativeBuffer? Parameters;
        public NativeImage? Dfg;
        public bool BorrowImages;
    }

    /// <summary>Actual Vulkan allocation size of the current shared environment and background cubes.</summary>
    public ulong EnvironmentCubeAllocationBytes
    {
        get
        {
            Own();
            ulong bytes = 0;
            if (_sceneEnvironment is { } target)
                foreach (var image in target.Cubes.Values) bytes += image.Allocation;
            return bytes;
        }
    }

    private bool HasStandardEnvironmentSurface(ForwardMaterial material)
    {
        if (DeclaredMaterialBinding(material) is not null) return false;
        return _defaultMaterialPackage is null || _defaultMaterialPackage.Fragment.IrSha256 == StandardSurfaceHash.Value
            || (_defaultMaterialPackage.Fragment.IrSha256, _defaultMaterialPackage.Vertex.IrSha256) == StandardLegacyPackage.Value;
    }

    private void PrepareSceneEnvironment(ForwardScene scene)
    {
        var lighting = scene.Environment;
        var background = scene.EnvironmentBackground;
        var previous = _sceneEnvironment;
        HashSet<ForwardEnvironment>? materialEnvironments = null;
        ForwardEnvironment? materialCube = null;
        foreach (var material in scene.Materials)
        {
            if (material.MaterialEnvironment is not { } environment) continue;
            if (environment.ViewCaptureId is { } id)
            {
                if (scene.Views?.CubeCapture is not { Prefilter: not null } materialCapture || materialCapture.Id != id)
                    throw new RenderContractException("THREE_CUBE_ENV_NOT_COOKED", $"Material '{material.Id}' needs prefiltered cube '{id}'.");
                materialCube = environment;
            }
            else if (environment != lighting) (materialEnvironments ??= []).Add(environment);
        }
        bool pbr = false;
        foreach (var material in scene.Materials)
            if (material.PbrMaps is not null || StandardVertexColors(material)) { pbr = true; break; }
        bool needsNamedFallback = false;
        if (lighting is null)
            foreach (var material in scene.Materials)
                if (DeclaredMaterialBinding(material) is { } binding &&
                    _materialProgramLibrary?.FindPackage(binding.ProgramId) is { } package &&
                    MaterialShaderAuthoring.IsGlslLit(package.Fragment))
                {
                    needsNamedFallback = true;
                    break;
                }
        bool needsLitFallback = lighting is null && (pbr || needsNamedFallback);
        bool materialLighting = materialEnvironments is not null || materialCube is not null;
        if (lighting is null && background is null && !needsLitFallback && !materialLighting)
        {
            if (previous is null) return;
            DrainGpuFrames();
            DestroySceneEnvironmentTarget(previous);
            _sceneEnvironment = null;
            return;
        }

        if (IsDeferred || _pipelineSettings is null && (lighting is not null || background is not null || needsNamedFallback || materialLighting))
            throw new RenderContractException("ENVIRONMENT_FORWARD_HDR_REQUIRED", "Select HDR Forward for scene environments and backgrounds.");
        if (UsesForwardSurfaceData && (lighting is not null || needsLitFallback || materialLighting))
            throw new RenderContractException("ENVIRONMENT_FORWARD_SURFACE_LIGHTING_UNSUPPORTED",
                "An environment background can use Forward surface guides. Image-based lighting and its PBR material bindings require Forward without surface guides.");
        if (background is not null && _pipelinePaths?.ColorPipeline?.Passes.Any(pass =>
                pass.Shader?.Program.EntryPoint is "atmosphereSkyColor" or "atmosphereLowComposite" or "atmosphereGpuTransport") == true)
            throw new RenderContractException("ENVIRONMENT_BACKGROUND_ATMOSPHERE_CONFLICT", "Select one background producer.");
        if (background is not null && !Matrix4x4.Invert(scene.Camera.ViewProjection, out _))
            throw new RenderContractException("ENVIRONMENT_BACKGROUND_VIEW");
        if (background is not null && Msaa != RenderMsaaSamples.Disabled && scene.Views is { } views &&
            (views.Views.Count > 0 || views.CubeCapture is { } capture && WillCaptureCube(capture)) &&
            _singleSampleViewBackgroundPipeline.Handle == 0)
        {
            CreateSceneEnvironmentLayout();
            _singleSampleViewBackgroundPipeline = Pipeline(ReadSceneEnvironmentShader("scene-environment-background.vert.spv", 0),
                ReadSceneEnvironmentShader("scene-environment-background.frag.spv", 4), OffscreenViewPass(retainDepth: false),
                _sceneEnvironmentLayout, false, false, true, sceneBackground: true);
        }
        bool unchanged = previous is not null && previous.Lighting == lighting && previous.Background == background &&
            previous.NeedsLitFallback == needsLitFallback && previous.MaterialCube == materialCube &&
            (materialEnvironments is null ? previous.MaterialSets is null : previous.MaterialSets is { } sets && materialEnvironments.SetEquals(sets.Keys));
        if (unchanged)
        {
            if (lighting is not null) EnsureSceneEnvironmentPipelines(scene);
            if (pbr) EnsurePbrPipelines(scene);
            return;
        }

        DrainGpuFrames();
        var cubes = new Dictionary<string, TextureCubeAsset>(StringComparer.Ordinal);
        void Declare(TextureCubeAsset cube) => cubes.TryAdd(cube.ContentSha256, cube);
        if (lighting is not null)
        {
            Declare(lighting.Lighting.DiffuseCube);
            Declare(lighting.Lighting.SpecularCube);
        }
        if (background is not null) Declare(background.Cube);
        if (cubes.Count == 0) Declare(EmptyEnvironmentCube.Value);
        if (materialEnvironments is not null)
            foreach (var environment in materialEnvironments)
            {
                Declare(environment.Lighting.DiffuseCube);
                Declare(environment.Lighting.SpecularCube);
            }
        foreach (var cube in cubes.Values) ValidateMaterialProgramCube(cube);
        var dfg = lighting is not null || needsLitFallback || materialLighting ? EnvironmentDfg.Lookup : null;
        long logicalBytes = cubes.Values.Sum(cube => (long)cube.LogicalBytes) + (dfg?.LogicalBytes ?? 0);
        (scene.DeviceBudget ?? RenderBudgetPolicy.Compatibility).ValidateInput(logicalBytes);
        ActiveDeviceBudget?.ValidateInput(logicalBytes);

        CreateSceneEnvironmentLayout();
        if (lighting is not null) EnsureSceneEnvironmentPipelines(scene);
        if (pbr) EnsurePbrPipelines(scene);
        if (background is not null && _sceneBackgroundPipeline.Handle == 0)
            _sceneBackgroundPipeline = Pipeline(ReadSceneEnvironmentShader("scene-environment-background.vert.spv", 0),
                ReadSceneEnvironmentShader("scene-environment-background.frag.spv", 4), _forwardPass,
                _sceneEnvironmentLayout, false, false, true, sceneBackground: true);

        var next = new SceneEnvironmentTarget(lighting, background, needsLitFallback) { MaterialCube = materialCube };
        try
        {
            foreach (var (hash, cube) in cubes)
                next.Cubes.Add(hash, UploadMaterialProgramCube(cube));
            if (dfg is not null) next.Dfg = UploadMaterialProgramTexture(dfg);
            CreateSceneEnvironmentSet(next);
            if (materialEnvironments is not null)
            {
                next.MaterialSets = new();
                foreach (var environment in materialEnvironments)
                {
                    var ownedSet = new SceneEnvironmentTarget(environment, null, false) { Dfg = next.Dfg, BorrowImages = true };
                    next.MaterialSets.Add(environment, ownedSet);
                    var diffuse = environment.Lighting.DiffuseCube.ContentSha256;
                    var specular = environment.Lighting.SpecularCube.ContentSha256;
                    ownedSet.Cubes.Add(diffuse, next.Cubes[diffuse]);
                    ownedSet.Cubes.TryAdd(specular, next.Cubes[specular]);
                    CreateSceneEnvironmentSet(ownedSet);
                }
            }
        }
        catch
        {
            if (!_poisoned) DestroySceneEnvironmentTarget(next);
            throw;
        }
        _sceneEnvironment = next;
        if (previous is not null) DestroySceneEnvironmentTarget(previous);
    }

    private SpirvAsset ReadSceneEnvironmentShader(string name, uint stage)
    {
        string path = Path.Combine(_forwardShaderDirectory, name);
        if (!File.Exists(path))
            throw new RenderContractException("ENVIRONMENT_SHADER_MISSING", $"Install the SDK Forward environment shaders. Missing {path}");
        return SpirvAsset.Read(path, stage);
    }

    private void CreateSceneEnvironmentLayout()
    {
        if (_sceneEnvironmentLayout.Handle != 0) return;
        var stage = ShaderStageFlags.FragmentBit;
        DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[6]
        {
            new(0, DescriptorType.SampledImage, 1, stage), new(1, DescriptorType.SampledImage, 1, stage),
            new(2, DescriptorType.SampledImage, 1, stage), new(3, DescriptorType.Sampler, 1, stage),
            new(4, DescriptorType.UniformBuffer, 1, stage), new(5, DescriptorType.SampledImage, 1, stage)
        };
        var descriptorInfo = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 6, PBindings = bindings
        };
        CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in descriptorInfo, null, out _sceneEnvironmentDescriptorLayout),
            "CreateSceneEnvironmentDescriptorLayout");
        Created();
        DescriptorSetLayout* layouts = stackalloc DescriptorSetLayout[3] { _frameLayout, _materialLayout, _sceneEnvironmentDescriptorLayout };
        var push = new PushConstantRange(stage, 0, 80);
        var layoutInfo = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 3, PSetLayouts = layouts,
            PushConstantRangeCount = 1, PPushConstantRanges = &push
        };
        CandidateCheck(CreateBudgetPipelineLayout(_device, in layoutInfo, null, out _sceneEnvironmentLayout), "CreateSceneEnvironmentLayout");
        Created();
        RememberForwardLightLayout(_sceneEnvironmentLayout, in layoutInfo);
        var sampler = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo, MinFilter = Filter.Linear, MagFilter = Filter.Linear,
            MipmapMode = SamplerMipmapMode.Linear, AddressModeU = SamplerAddressMode.ClampToEdge,
            AddressModeV = SamplerAddressMode.ClampToEdge, AddressModeW = SamplerAddressMode.ClampToEdge, MaxLod = 16
        };
        CandidateCheck(_vk.CreateSampler(_device, in sampler, null, out _sceneEnvironmentSampler), "CreateSceneEnvironmentSampler");
        Created();
    }

    private void EnsureSceneEnvironmentPipelines(ForwardScene scene)
    {
        foreach (var blend in scene.Materials.Where(material => material.PbrMaps is null && HasStandardEnvironmentSurface(material)).Select(material => material.Blend).Distinct())
            EnsureSceneEnvironmentPipeline(blend);
        if (_sceneEnvironmentMaskShadowPipeline.Handle == 0 && scene.Materials.Any(material => material.PbrMaps is null && material.AlphaCutoff is not null))
            _sceneEnvironmentMaskShadowPipeline = Pipeline(ReadSceneEnvironmentShader("scene-environment-mask-shadow.vert.spv", 0),
                ReadSceneEnvironmentShader("scene-environment-mask-shadow.frag.spv", 4), _shadowPass,
                _sceneEnvironmentLayout, true, false, true);
    }

    private void EnsureSceneEnvironmentPipeline(ForwardMaterialBlend blend)
    {
        if (_sceneEnvironmentPipelines.ContainsKey(blend)) return;
        if (blend == ForwardMaterialBlend.Premultiplied)
            throw new RenderContractException("ENVIRONMENT_PREMULTIPLIED_BINDING_REQUIRED");
        var renderPass = blend == ForwardMaterialBlend.Opaque ? _forwardPass : MainTransparentPass;
        var pipeline = Pipeline(_vertex, ReadSceneEnvironmentShader("scene-environment.frag.spv", 4), renderPass,
            _sceneEnvironmentLayout, false, false, true, materialBlend: blend, facingFragment: "scene-environment-facing.frag.spv");
        _sceneEnvironmentPipelines.Add(blend, pipeline);
    }

    private void CreateSceneEnvironmentSet(SceneEnvironmentTarget target, NativeImage? diffuse = null, NativeImage? specular = null)
    {
        var lighting = target.Lighting;
        var background = target.Background;
        target.Parameters = Buffer(32, BufferUsageFlags.UniformBufferBit);
        ReadOnlySpan<float> values =
        [
            lighting?.Intensity ?? 0, lighting?.WorldToEnvironmentYaw ?? 0, (specular is null ? lighting?.Lighting.SpecularCube.MipCount ?? 1 : specular.MipLevels) - 1,
            specular is not null || lighting?.Lighting.UsesPerceptualSpecularLod == true ? 1 : 0,
            background?.Intensity ?? 0, background?.WorldToEnvironmentYaw ?? 0, (background?.Blurriness ?? 0) * ((background?.Cube.MipCount ?? 1) - 1), 0
        ];
        Write(target.Parameters, MemoryMarshal.AsBytes(values));
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[3]
        {
            new(DescriptorType.SampledImage, 4), new(DescriptorType.Sampler, 1), new(DescriptorType.UniformBuffer, 1)
        };
        var pool = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 3, PPoolSizes = sizes
        };
        CandidateCheck(CreateBudgetDescriptorPool(_device, in pool, null, out target.Pool), "CreateSceneEnvironmentPool");
        Created();
        var layout = _sceneEnvironmentDescriptorLayout;
        var allocation = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = target.Pool, DescriptorSetCount = 1, PSetLayouts = &layout
        };
        CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocation, out target.Set), "AllocateSceneEnvironmentSet");
        Created();
        NativeImage ImageFor(TextureCubeAsset? cube) => cube is null ? target.Cubes.Values.First() : target.Cubes[cube.ContentSha256];
        DescriptorImageInfo* images = stackalloc DescriptorImageInfo[4]
        {
            new() { ImageView = (diffuse ?? ImageFor(lighting?.Lighting.DiffuseCube)).View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal },
            new() { ImageView = (specular ?? ImageFor(lighting?.Lighting.SpecularCube)).View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal },
            new() { ImageView = ImageFor(background?.Cube).View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal },
            new() { Sampler = _sceneEnvironmentSampler }
        };
        var uniform = new DescriptorBufferInfo(target.Parameters.Handle, 0, 32);
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[6];
        for (uint i = 0; i < 4; i++)
            writes[i] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = i,
                DescriptorCount = 1, DescriptorType = i == 3 ? DescriptorType.Sampler : DescriptorType.SampledImage, PImageInfo = &images[i] };
        writes[4] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = 4,
            DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &uniform };
        var lookup = new DescriptorImageInfo();
        uint writeCount = 5;
        if (target.Dfg is { } dfg)
        {
            lookup = new() { ImageView = dfg.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
            writes[5] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = 5,
                DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &lookup };
            writeCount++;
        }
        _vk.UpdateDescriptorSets(_device, writeCount, writes, 0, null);
    }

    private bool BindSceneEnvironmentMaterial(ForwardScene scene, ForwardMaterial material, MaterialTarget target, DescriptorSet frame, bool tangents,
        bool mirrored = false, ForwardSide? side = null, bool receiveShadow = true, ColorDepthPhase depthPhase = ColorDepthPhase.Disabled)
    {
        if (target.Pbr is not null)
        {
            BindPbrMaterial(material, target, frame, tangents, mirrored, side, receiveShadow, depthPhase);
            return true;
        }
        if (scene.Environment is null || _sceneEnvironment is null || !HasStandardEnvironmentSurface(material)) return false;
        var pipeline = RasterPipeline(_sceneEnvironmentPipelines[material.Blend], material.RasterState, mirrored: mirrored, sideOverride: side,
            receiveShadow: receiveShadow, depthPhase: depthPhase);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
        DescriptorSet* sets = stackalloc DescriptorSet[3] { frame, target.Set, EffectiveMaterialEnvironmentSet(_sceneEnvironment, material.MaterialEnvironment) };
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _sceneEnvironmentLayout, 0, 3, sets, 0, null);
        float* draw = stackalloc float[4]
        {
            material.EnvironmentIntensity ?? 1, _hardwareSrgbTextures ? 1 : 0,
            RenderSceneTransparency.IsSorted(material.Blend) ? 1 : 0, material.AlphaCutoff ?? -1
        };
        _vk.CmdPushConstants(_command, _sceneEnvironmentLayout, ShaderStageFlags.FragmentBit, 0, 16, draw);
        if (depthPhase != ColorDepthPhase.Prepass) BindForwardSceneLights(_sceneEnvironmentLayout, receiveShadow, material.ShadowPcfRadius);
        return true;
    }

    private bool BindSceneEnvironmentMaskShadow(ForwardMaterial material, DescriptorSet frame, bool mirrored)
    {
        if (material.AlphaCutoff is not { } cutoff) return false;
        var target = _materials[material.Id];
        if (target.Pbr is not null)
        {
            BindPbrMaskShadow(target, frame, cutoff, StandardVertexColors(material), material.PbrMaps?.UsesSheen == true, material.PbrMaps?.UsesExtras == true, material.RasterState, mirrored);
            return true;
        }
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, RasterPipeline(_sceneEnvironmentMaskShadowPipeline, material.RasterState, shadow: true, mirrored: mirrored));
        DescriptorSet* sets = stackalloc DescriptorSet[2] { frame, target.Set };
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _sceneEnvironmentLayout, 0, 2, sets, 0, null);
        _vk.CmdPushConstants(_command, _sceneEnvironmentLayout, ShaderStageFlags.FragmentBit, 12, 4, &cutoff);
        return true;
    }

    private void PrepareMultisampleViewBackground(RenderViewTarget target)
        => PrepareMultisampleViewBackground(target.Resolve, target.Pass);

    private void PrepareMultisampleViewBackground(ViewResolve resolve, RenderPass pass)
    {
        if (_multisampleViewBackgrounds.ContainsKey(resolve)) return;
        CreateSceneEnvironmentLayout();
        _multisampleViewBackgrounds.Add(resolve, Pipeline(ReadSceneEnvironmentShader("scene-environment-background.vert.spv", 0),
            ReadSceneEnvironmentShader("scene-environment-background.frag.spv", 4), pass,
            _sceneEnvironmentLayout, false, false, true, sceneBackground: true, rasterState: new(default, false, Resolve: resolve)));
    }

    private void RecordSceneEnvironmentBackground(ForwardScene scene, DescriptorSet frame, ref int draws)
    {
        if (scene.EnvironmentBackground is null || _sceneEnvironment is null) return;
        Matrix4x4.Invert(scene.Camera.ViewProjection, out var inverse);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics,
            _recordingCubeFace && CubeUsesFullColorPass ? _fullColorCubeBackgroundPipeline :
            RecordingViewResolve.Enabled ? _multisampleViewBackgrounds[RecordingViewResolve] :
            RecordingSeparateView ? _singleSampleViewBackgroundPipeline : _sceneBackgroundPipeline);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _sceneEnvironmentLayout, 0, 1, in frame, 0, null);
        var set = _sceneEnvironment.Set;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _sceneEnvironmentLayout, 2, 1, in set, 0, null);
        _vk.CmdPushConstants(_command, _sceneEnvironmentLayout, ShaderStageFlags.FragmentBit, 16, 64, &inverse);
        _vk.CmdDraw(_command, 3, 1, 0, 0);
        CountGpuWorkDraw();
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _pipelineLayout, 0, 1, in frame, 0, null);
        draws++;
    }

    private void DestroySceneEnvironmentTarget(SceneEnvironmentTarget target)
    {
        if (target.MaterialSets is not null)
            foreach (var material in target.MaterialSets.Values) DestroySceneEnvironmentTarget(material);
        if (target.Pool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, target.Pool, null);
            Destroyed();
            if (target.Set.Handle != 0) Destroyed();
        }
        if (target.Parameters is not null) Free(target.Parameters);
        if (!target.BorrowImages)
        {
            foreach (var image in target.Cubes.Values) Free(image);
            if (target.Dfg is not null) Free(target.Dfg);
        }
    }

    private void DestroySceneEnvironment()
    {
        if (_sceneEnvironment is { } target) DestroySceneEnvironmentTarget(target);
        _sceneEnvironment = null;
        foreach (var pipeline in _sceneEnvironmentPipelines.Values) FreePipeline(pipeline);
        FreePipeline(_sceneBackgroundPipeline);
        FreePipeline(_fullColorCubeBackgroundPipeline);
        FreePipeline(_singleSampleViewBackgroundPipeline);
        foreach (var pipeline in _multisampleViewBackgrounds.Values) FreePipeline(pipeline);
        _multisampleViewBackgrounds.Clear();
        FreePipeline(_sceneEnvironmentMaskShadowPipeline);
        if (_sceneEnvironmentLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _sceneEnvironmentLayout, null); Destroyed(); }
        if (_sceneEnvironmentDescriptorLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _sceneEnvironmentDescriptorLayout, null); Destroyed(); }
        if (_sceneEnvironmentSampler.Handle != 0) { _vk.DestroySampler(_device, _sceneEnvironmentSampler, null); Destroyed(); }
    }
}
