using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed class PbrTarget
    {
        public DescriptorPool Pool;
        public DescriptorSet Set;
        public NativeBuffer? Parameters;
        public readonly List<NativeImage> Images = [];
        public readonly List<Sampler> Samplers = [];
    }

    private DescriptorSetLayout _pbrMapLayout;
    private PipelineLayout _pbrPipelineLayout;
    private PipelineLayout _pbrColorPipelineLayout;
    private Pipeline _pbrMaskShadow;
    private Pipeline _pbrColorMaskShadow;
    private readonly Dictionary<(ForwardMaterialBlend Blend, bool Tangents, bool VertexColors), Pipeline> _pbrPipelines = [];

    private void ValidatePbrMaterial(ForwardMaterial material)
    {
        if (material.PbrMaps is null && !StandardVertexColors(material)) return;
        if (!OperatingSystem.IsWindows() || IsDeferred || UsesForwardSurfaceData || UsesOpaqueDepthPhase || !HasStandardEnvironmentSurface(material))
            throw new RenderContractException("MATERIAL_PBR_MAP_TARGET",
                $"Material '{material.Id}' requires the Windows standard Forward color and shadow passes.");
        if (material.PbrMaps is { } maps)
            foreach (var (name, image) in maps.Images())
                _ = PbrImageFormat(image.Texture, $"{material.Id}/{name}");
    }

    private Format PbrImageFormat(Texture2DAsset asset, string name)
    {
        ValidateTextureAnisotropy(asset, name);
        ValidateSceneTexture(asset.Width, asset.Height, false);
        Format format = asset.ColorSpace == TextureColorSpace.Srgb ? Format.R8G8B8A8Srgb : Format.R8G8B8A8Unorm;
        _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var properties);
        var required = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferDstBit;
        if (asset.Sampler.UsesLinear) required |= FormatFeatureFlags.SampledImageFilterLinearBit;
        if ((properties.OptimalTilingFeatures & required) != required)
            throw new RenderContractException("MATERIAL_PBR_TEXTURE_FORMAT", $"Map '{name}' cannot use {format} on this device.");
        return format;
    }

    private PipelineLayout CreatePbrLayout(bool vertexColors = false)
    {
        ref var handle = ref (vertexColors ? ref _pbrColorPipelineLayout : ref _pbrPipelineLayout);
        if (handle.Handle != 0) return handle;
        CreateSceneEnvironmentLayout();
        var stage = ShaderStageFlags.FragmentBit;
        if (_pbrMapLayout.Handle == 0)
        {
            DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[9];
            bindings[0] = new(0, DescriptorType.UniformBuffer, 1, stage);
            for (uint slot = 1; slot <= 4; slot++)
            {
                bindings[slot] = new(slot, DescriptorType.SampledImage, 1, stage);
                bindings[slot + 4] = new(slot + 4, DescriptorType.Sampler, 1, stage);
            }
            var descriptor = new DescriptorSetLayoutCreateInfo
            {
                SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 9, PBindings = bindings
            };
            CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in descriptor, null, out _pbrMapLayout), "CreatePbrMapLayout");
            Created();
        }
        DescriptorSetLayout* layouts = stackalloc DescriptorSetLayout[4]
            { _frameLayout, _materialLayout, _pbrMapLayout, _sceneEnvironmentDescriptorLayout };
        if (vertexColors)
        {
            CreateAttributeFrameLayout();
            layouts[0] = _attributeFrameLayout;
        }
        var draw = new PushConstantRange(stage, 0, 80);
        var pipeline = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 4, PSetLayouts = layouts,
            PushConstantRangeCount = 1, PPushConstantRanges = &draw
        };
        CandidateCheck(CreateBudgetPipelineLayout(_device, in pipeline, null, out handle), "CreatePbrPipelineLayout");
        Created();
        RememberForwardLightLayout(handle, in pipeline);
        return handle;
    }

    private void EnsurePbrPipelines(ForwardScene scene)
    {
        CreatePbrLayout();
        foreach (var instance in scene.Instances)
        {
            var material = scene.Materials[instance.MaterialIndex];
            bool colors = StandardVertexColors(material);
            if (material.PbrMaps is null && !colors) continue;
            bool tangents = !scene.Meshes[instance.MeshIndex].TangentData.IsEmpty;
            var key = (material.Blend, tangents, colors);
            if (_pbrPipelines.ContainsKey(key)) continue;
            string stem = colors ? "standard-pbr-color" : "standard-pbr";
            var vertex = ReadSceneEnvironmentShader(stem + (tangents ? "-tangent.vert.spv" : ".vert.spv"), 0);
            var fragment = ReadSceneEnvironmentShader(_pipelineSettings is null ? "standard-pbr-ldr.frag.spv" : "standard-pbr-hdr.frag.spv", 4);
            _pbrPipelines.Add(key, Pipeline(vertex, fragment, _forwardPass, CreatePbrLayout(colors), false, false,
                true, materialBlend: material.Blend, tangentInput: tangents, attributeOffsets: colors,
                facingFragment: _pipelineSettings is null ? "standard-pbr-ldr-facing.frag.spv" : "standard-pbr-hdr-facing.frag.spv"));
        }
        if (_pbrMaskShadow.Handle == 0 && scene.Materials.Any(m => m.PbrMaps is not null && m.AlphaCutoff is not null))
            _pbrMaskShadow = Pipeline(ReadSceneEnvironmentShader("scene-environment-mask-shadow.vert.spv", 0),
                ReadSceneEnvironmentShader("standard-pbr-mask.frag.spv", 4), _shadowPass, _pbrPipelineLayout, true, false, true);
        if (_pbrColorMaskShadow.Handle == 0 && scene.Materials.Any(m => StandardVertexColors(m) && m.AlphaCutoff is not null))
            _pbrColorMaskShadow = Pipeline(ReadSceneEnvironmentShader("standard-pbr-color-mask.vert.spv", 0),
                ReadSceneEnvironmentShader("standard-pbr-color-mask.frag.spv", 4), _shadowPass, CreatePbrLayout(true), true, false, true, attributeOffsets: true);
    }

    private void CreatePbrInputs(MaterialTarget materialTarget, ForwardMaterial material, ForwardPbrMaps maps)
    {
        CreatePbrLayout();
        var target = new PbrTarget();
        materialTarget.Pbr = target;
        Vector4[] parameters = maps.Parameters();
        target.Parameters = Buffer((ulong)parameters.Length * 16, BufferUsageFlags.UniformBufferBit);
        Write(target.Parameters, MemoryMarshal.AsBytes(parameters.AsSpan()));
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[3]
            { new(DescriptorType.UniformBuffer, 1), new(DescriptorType.SampledImage, 4), new(DescriptorType.Sampler, 4) };
        var poolInfo = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo, PoolSizeCount = 3, PPoolSizes = sizes, MaxSets = 1
        };
        CandidateCheck(CreateBudgetDescriptorPool(_device, in poolInfo, null, out target.Pool), "CreatePbrMapPool");
        Created();
        DescriptorSetLayout layout = _pbrMapLayout;
        var allocation = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = target.Pool, DescriptorSetCount = 1, PSetLayouts = &layout
        };
        CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocation, out target.Set), "AllocatePbrMapSet");
        Created();

        var buffer = new DescriptorBufferInfo(target.Parameters.Handle, 0, target.Parameters.Bytes);
        DescriptorImageInfo* images = stackalloc DescriptorImageInfo[8];
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[9];
        writes[0] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
            DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &buffer };
        var imagesBySlot = maps.MapSlots();
        for (uint slot = 0; slot < 4; slot++)
        {
            NativeImage image = materialTarget.Image;
            Sampler sampler = materialTarget.Sampler;
            if (imagesBySlot[slot] is { } input)
            {
                image = UploadImageTexture(input.Texture, PbrImageFormat(input.Texture, material.Id));
                target.Images.Add(image);
                sampler = CreateImageSampler(input.Texture);
                target.Samplers.Add(sampler);
            }
            images[slot] = new() { ImageView = image.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
            images[slot + 4] = new() { Sampler = sampler };
            writes[slot + 1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
                DstBinding = slot + 1, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &images[slot] };
            writes[slot + 5] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
                DstBinding = slot + 5, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &images[slot + 4] };
        }
        _vk.UpdateDescriptorSets(_device, 9, writes, 0, null);
        materialTarget.LogicalBytes += (ulong)maps.TextureBytes;
    }

    private void BindPbrMaterial(ForwardMaterial material, MaterialTarget target, DescriptorSet frame, bool tangents, bool mirrored, ForwardSide? side, bool receiveShadow)
    {
        bool colors = StandardVertexColors(material);
        var layout = colors ? _pbrColorPipelineLayout : _pbrPipelineLayout;
        if (colors) frame = AttributeFrame(frame);
        var pipeline = RasterPipeline(_pbrPipelines[(material.Blend, tangents, colors)], material.RasterState, mirrored: mirrored, sideOverride: side, receiveShadow: receiveShadow);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
        DescriptorSet* sets = stackalloc DescriptorSet[4] { frame, target.Set, target.Pbr!.Set, EffectiveSceneEnvironmentSet(_sceneEnvironment!) };
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, 0, 4, sets, 0, null);
        float* draw = stackalloc float[4] { material.EnvironmentIntensity ?? 1, _hardwareSrgbTextures ? 1 : 0,
            (material.Blend == ForwardMaterialBlend.AlphaBlend || colors && material.Blend == ForwardMaterialBlend.AlphaAdditive) ? 1 : 0, material.AlphaCutoff ?? -1 };
        _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 0, 16, draw);
        BindForwardSceneLights(layout, receiveShadow);
    }

    private void BindPbrMaskShadow(MaterialTarget target, DescriptorSet frame, float cutoff, bool colors, ForwardRasterState raster, bool mirrored)
    {
        var layout = colors ? _pbrColorPipelineLayout : _pbrPipelineLayout;
        if (colors) frame = AttributeFrame(frame);
        var pipeline = RasterPipeline(colors ? _pbrColorMaskShadow : _pbrMaskShadow, raster, shadow: true, mirrored: mirrored);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
        DescriptorSet* sets = stackalloc DescriptorSet[3] { frame, target.Set, target.Pbr!.Set };
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, 0, 3, sets, 0, null);
        _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 12, 4, &cutoff);
    }

    private void FreePbrInputs(MaterialTarget target)
    {
        if (target.Pbr is not { } pbr) return;
        if (pbr.Pool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, pbr.Pool, null);
            Destroyed();
            if (pbr.Set.Handle != 0) Destroyed();
        }
        foreach (var sampler in pbr.Samplers) { _vk.DestroySampler(_device, sampler, null); Destroyed(); }
        foreach (var image in pbr.Images) Free(image);
        if (pbr.Parameters is not null) Free(pbr.Parameters);
        target.Pbr = null;
    }

    private void DestroyPbrPipelines()
    {
        foreach (var pipeline in _pbrPipelines.Values) FreePipeline(pipeline);
        FreePipeline(_pbrMaskShadow);
        FreePipeline(_pbrColorMaskShadow);
        if (_pbrColorPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrColorPipelineLayout, null); Destroyed(); }
        if (_pbrPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrPipelineLayout, null); Destroyed(); }
        if (_pbrMapLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _pbrMapLayout, null); Destroyed(); }
    }
}
