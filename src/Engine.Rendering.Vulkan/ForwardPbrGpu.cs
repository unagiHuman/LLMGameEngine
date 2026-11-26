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
        public NativeImage? OpaqueColor;
        public readonly List<NativeImage> Images = [];
        public readonly List<Sampler> Samplers = [];
    }

    private DescriptorSetLayout _pbrMapLayout;
    private PipelineLayout _pbrPipelineLayout;
    private PipelineLayout _pbrColorPipelineLayout;
    private DescriptorSetLayout _pbrTransmissionMapLayout;
    private PipelineLayout _pbrTransmissionPipelineLayout;
    private PipelineLayout _pbrTransmissionColorPipelineLayout;
    private Pipeline _pbrMaskShadow;
    private Pipeline _pbrColorMaskShadow;
    private readonly Dictionary<(ForwardMaterialBlend Blend, bool Tangents, bool VertexColors, bool Transmission), Pipeline> _pbrPipelines = [];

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
        Format format = TextureFormat(asset, asset.ColorSpace == TextureColorSpace.Srgb);
        _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var properties);
        var required = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferDstBit;
        if (asset.Sampler.UsesLinear) required |= FormatFeatureFlags.SampledImageFilterLinearBit;
        if ((properties.OptimalTilingFeatures & required) != required)
            throw new RenderContractException("MATERIAL_PBR_TEXTURE_FORMAT", $"Map '{name}' cannot use {format} on this device.");
        return format;
    }

    private PipelineLayout CreatePbrLayout(bool vertexColors = false, bool transmission = false)
    {
        ref var handle = ref (transmission
            ? ref (vertexColors ? ref _pbrTransmissionColorPipelineLayout : ref _pbrTransmissionPipelineLayout)
            : ref (vertexColors ? ref _pbrColorPipelineLayout : ref _pbrPipelineLayout));
        if (handle.Handle != 0) return handle;
        CreateSceneEnvironmentLayout();
        var stage = ShaderStageFlags.FragmentBit;
        ref var mapLayout = ref (transmission ? ref _pbrTransmissionMapLayout : ref _pbrMapLayout);
        if (mapLayout.Handle == 0)
        {
            DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[15];
            bindings[0] = new(0, DescriptorType.UniformBuffer, 1, stage);
            for (uint slot = 1; slot <= 4; slot++)
            {
                bindings[slot] = new(slot, DescriptorType.SampledImage, 1, stage);
                bindings[slot + 4] = new(slot + 4, DescriptorType.Sampler, 1, stage);
            }
            if (transmission)
            {
                for (uint binding = 9; binding <= 11; binding++) bindings[binding] = new(binding, DescriptorType.SampledImage, 1, stage);
                for (uint binding = 12; binding <= 14; binding++) bindings[binding] = new(binding, DescriptorType.Sampler, 1, stage);
            }
            var descriptor = new DescriptorSetLayoutCreateInfo
            {
                SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = transmission ? 15u : 9u, PBindings = bindings
            };
            CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in descriptor, null, out mapLayout), "CreatePbrMapLayout");
            Created();
        }
        DescriptorSetLayout* layouts = stackalloc DescriptorSetLayout[4]
            { _frameLayout, _materialLayout, mapLayout, _sceneEnvironmentDescriptorLayout };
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
            bool transmission = material.PbrMaps?.UsesTransmission == true;
            var key = (material.Blend, tangents, colors, transmission);
            if (_pbrPipelines.ContainsKey(key)) continue;
            if (transmission && _transparentPass.Handle == 0)
            {
                try { CreateTransparentLoadPass(); }
                catch { DestroyTransparentLoadPass(); throw; }
            }
            string stem = (transmission ? "standard-transmission" : "standard-pbr") + (colors ? "-color" : "");
            var vertex = ReadSceneEnvironmentShader(stem + (tangents ? "-tangent.vert.spv" : ".vert.spv"), 0);
            string fragmentStem = transmission ? "standard-transmission-hdr" : _pipelineSettings is null ? "standard-pbr-ldr" : "standard-pbr-hdr";
            var fragment = ReadSceneEnvironmentShader(fragmentStem + ".frag.spv", 4);
            _pbrPipelines.Add(key, Pipeline(vertex, fragment, transmission ? _transparentPass : _forwardPass,
                CreatePbrLayout(colors, transmission), false, false, true,
                materialBlend: transmission ? ForwardMaterialBlend.AlphaBlend : material.Blend,
                tangentInput: tangents, attributeOffsets: colors, facingFragment: fragmentStem + "-facing.frag.spv"));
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
        bool transmission = maps.UsesTransmission;
        CreatePbrLayout(transmission: transmission);
        var target = new PbrTarget();
        materialTarget.Pbr = target;
        Vector4[] parameters = maps.Parameters();
        target.Parameters = Buffer((ulong)parameters.Length * 16, BufferUsageFlags.UniformBufferBit);
        Write(target.Parameters, MemoryMarshal.AsBytes(parameters.AsSpan()));
        uint descriptors = transmission ? 7u : 4u;
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[3]
            { new(DescriptorType.UniformBuffer, 1), new(DescriptorType.SampledImage, descriptors), new(DescriptorType.Sampler, descriptors) };
        var poolInfo = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo, PoolSizeCount = 3, PPoolSizes = sizes, MaxSets = 1
        };
        CandidateCheck(CreateBudgetDescriptorPool(_device, in poolInfo, null, out target.Pool), "CreatePbrMapPool");
        Created();
        DescriptorSetLayout layout = transmission ? _pbrTransmissionMapLayout : _pbrMapLayout;
        var allocation = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = target.Pool, DescriptorSetCount = 1, PSetLayouts = &layout
        };
        CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocation, out target.Set), "AllocatePbrMapSet");
        Created();

        var buffer = new DescriptorBufferInfo(target.Parameters.Handle, 0, target.Parameters.Bytes);
        DescriptorImageInfo* images = stackalloc DescriptorImageInfo[12];
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[13];
        writes[0] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
            DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &buffer };
        var imagesBySlot = transmission ? maps.MapSlots().Concat(maps.TransmissionSlots()).ToArray() : maps.MapSlots();
        uint count = (uint)imagesBySlot.Length;
        for (uint slot = 0; slot < count; slot++)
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
            images[slot + count] = new() { Sampler = sampler };
            uint binding = slot < 4 ? slot + 1 : slot + 5;
            writes[slot + 1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
                DstBinding = binding, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &images[slot] };
            writes[slot + count + 1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
                DstBinding = binding + (slot < 4 ? 4u : 3u), DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &images[slot + count] };
        }
        _vk.UpdateDescriptorSets(_device, 1 + count * 2, writes, 0, null);
        materialTarget.LogicalBytes += (ulong)maps.TextureBytes;
    }

    private void BindPbrMaterial(ForwardMaterial material, MaterialTarget target, DescriptorSet frame, bool tangents, bool mirrored, ForwardSide? side, bool receiveShadow)
    {
        bool colors = StandardVertexColors(material);
        bool transmission = material.PbrMaps?.UsesTransmission == true;
        var layout = CreatePbrLayout(colors, transmission);
        if (colors) frame = AttributeFrame(frame);
        if (transmission) BindTransmissionSnapshot(target.Pbr!);
        var pipeline = RasterPipeline(_pbrPipelines[(material.Blend, tangents, colors, transmission)], material.RasterState, mirrored: mirrored, sideOverride: side, receiveShadow: receiveShadow);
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
        if (_pbrTransmissionPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrTransmissionPipelineLayout, null); Destroyed(); }
        if (_pbrTransmissionColorPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrTransmissionColorPipelineLayout, null); Destroyed(); }
        if (_pbrTransmissionMapLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _pbrTransmissionMapLayout, null); Destroyed(); }
    }
}
