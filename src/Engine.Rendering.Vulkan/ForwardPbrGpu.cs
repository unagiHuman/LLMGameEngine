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
    private DescriptorSetLayout _pbrPhysicalMapLayout;
    private PipelineLayout _pbrPhysicalPipelineLayout;
    private PipelineLayout _pbrPhysicalColorPipelineLayout;
    private DescriptorSetLayout _pbrExtraMapLayout;
    private PipelineLayout _pbrExtraPipelineLayout;
    private PipelineLayout _pbrExtraColorPipelineLayout;
    private Pipeline _pbrExtraMaskShadow;
    private Pipeline _pbrExtraColorMaskShadow;
    private Pipeline _pbrMaskShadow;
    private Pipeline _pbrColorMaskShadow;
    private Pipeline _pbrPhysicalMaskShadow;
    private Pipeline _pbrPhysicalColorMaskShadow;
    private readonly Dictionary<(ForwardMaterialBlend Blend, bool Tangents, bool VertexColors, bool Transmission, bool Sheen, bool Extras, bool ShadowOnly), Pipeline> _pbrPipelines = [];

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

    private PipelineLayout CreatePbrLayout(bool vertexColors = false, bool physicalMaps = false, bool extras = false)
    {
        ref var legacyHandle = ref (physicalMaps
            ? ref (vertexColors ? ref _pbrPhysicalColorPipelineLayout : ref _pbrPhysicalPipelineLayout)
            : ref (vertexColors ? ref _pbrColorPipelineLayout : ref _pbrPipelineLayout));
        ref var handle = ref (extras ? ref (vertexColors ? ref _pbrExtraColorPipelineLayout : ref _pbrExtraPipelineLayout) : ref legacyHandle);
        if (handle.Handle != 0) return handle;
        if (extras)
        {
            _vk.GetPhysicalDeviceProperties(_physical, out var properties);
            // The map set shares the fragment stage with frame, base texture and environment bindings.
            uint mapDescriptors = 9 + ForwardPbrMaps.ExtraMapCount;
            uint samplers = mapDescriptors + 3 + (_threeVolumeMips ? 1u : 0u);
            uint images = mapDescriptors + 6 + (_mayReadOpaqueViewDepth ? 1u : 0u) + (_mayReadOpaqueColor ? 1u : 0u);
            if (_mayResolveVolume) images++;
            var limits = properties.Limits;
            if (samplers > limits.MaxPerStageDescriptorSamplers || samplers > limits.MaxDescriptorSetSamplers ||
                images > limits.MaxPerStageDescriptorSampledImages || images > limits.MaxDescriptorSetSampledImages)
                throw new RenderContractException("MATERIAL_PHYSICAL_DESCRIPTOR_LIMIT",
                    $"Physical material pipeline requires {samplers} samplers and {images} sampled images before local shadows.");
        }
        CreateSceneEnvironmentLayout();
        var stage = ShaderStageFlags.FragmentBit;
        ref var legacyMapLayout = ref (physicalMaps ? ref _pbrPhysicalMapLayout : ref _pbrMapLayout);
        ref var mapLayout = ref (extras ? ref _pbrExtraMapLayout : ref legacyMapLayout);
        if (mapLayout.Handle == 0)
        {
            int extraCount = extras ? ForwardPbrMaps.ExtraMapCount : 0;
            var bindingCount = (physicalMaps ? 19 : 9) + 2 * extraCount;
            DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[bindingCount];
            bindings[0] = new(0, DescriptorType.UniformBuffer, 1, stage);
            for (uint slot = 1; slot <= 4; slot++)
            {
                bindings[slot] = new(slot, DescriptorType.SampledImage, 1, stage);
                bindings[slot + 4] = new(slot + 4, DescriptorType.Sampler, 1, stage);
            }
            if (physicalMaps)
            {
                for (uint binding = 9; binding <= 11; binding++) bindings[binding] = new(binding, DescriptorType.SampledImage, 1, stage);
                for (uint binding = 12; binding <= 14; binding++) bindings[binding] = new(binding, DescriptorType.Sampler, 1, stage);
                bindings[15] = new(15, DescriptorType.SampledImage, 1, stage);
                bindings[16] = new(16, DescriptorType.SampledImage, 1, stage);
                bindings[17] = new(17, DescriptorType.Sampler, 1, stage);
                bindings[18] = new(18, DescriptorType.Sampler, 1, stage);
            }
            for (uint slot = 0; slot < extraCount; slot++)
            {
                uint binding = 19 + 2 * slot;
                bindings[binding] = new(binding, DescriptorType.SampledImage, 1, stage);
                bindings[binding + 1] = new(binding + 1, DescriptorType.Sampler, 1, stage);
            }
            var descriptor = new DescriptorSetLayoutCreateInfo
            {
                SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = (uint)bindingCount, PBindings = bindings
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
            bool sheen = material.PbrMaps?.UsesSheen == true;
            bool extras = material.PbrMaps?.UsesExtras == true;
            bool shadowOnly = material.PbrMaps?.ShadowOnly == true;
            var key = (material.Blend, tangents, colors, transmission, sheen, extras, shadowOnly);
            if (_pbrPipelines.ContainsKey(key)) continue;
            if (transmission && _transparentPass.Handle == 0) PrepareTransmissionDepthPhase();
            string stem = (transmission ? "standard-transmission" : "standard-pbr") + (colors ? "-color" : "");
            var vertex = ReadSceneEnvironmentShader(stem + (tangents ? "-tangent.vert.spv" : ".vert.spv"), 0);
            string fragmentStem = (transmission ? "standard-transmission" : shadowOnly ? "standard-pbr-shadow" : "standard-pbr") +
                (extras ? "-extras" : sheen ? "-sheen" : "") + (_pipelineSettings is null ? "-ldr" : "-hdr");
            var fragment = ReadSceneEnvironmentShader(fragmentStem + ".frag.spv", 4);
            var renderPass = transmission || UsesMultisampledTransparentPass && material.Blend != ForwardMaterialBlend.Opaque
                ? _transparentPass : _forwardPass;
            _pbrPipelines.Add(key, Pipeline(vertex, fragment, renderPass,
                CreatePbrLayout(colors, transmission || sheen || extras, extras), false, false, true,
                materialBlend: material.Blend,
                tangentInput: tangents, attributeOffsets: colors, facingFragment: fragmentStem + "-facing.frag.spv"));
        }
        foreach (var material in scene.Materials)
        {
            if (material.AlphaCutoff is null || material.PbrMaps?.UsesTransmission == true) continue;
            bool colors = StandardVertexColors(material);
            if (material.PbrMaps is null && !colors) continue;
            bool extras = material.PbrMaps?.UsesExtras == true;
            bool physicalMaps = extras || material.PbrMaps?.UsesSheen == true;
            ref var masked = ref PbrShadowPipeline(colors, physicalMaps, extras);
            if (masked.Handle != 0) continue;
            string vertex = colors ? "standard-pbr-color-mask.vert.spv" : "scene-environment-mask-shadow.vert.spv";
            string fragment = colors ? "standard-pbr-color-mask.frag.spv" : "standard-pbr-mask.frag.spv";
            masked = Pipeline(ReadSceneEnvironmentShader(vertex, 0), ReadSceneEnvironmentShader(fragment, 4),
                _shadowPass, CreatePbrLayout(colors, physicalMaps, extras), true, false, true, attributeOffsets: colors);
        }
    }

    private void CreatePbrInputs(MaterialTarget materialTarget, ForwardMaterial material, ForwardPbrMaps maps)
    {
        bool transmission = maps.UsesTransmission;
        bool extras = maps.UsesExtras;
        bool physicalMaps = transmission || maps.UsesSheen || extras;
        CreatePbrLayout(physicalMaps: physicalMaps, extras: extras);
        var target = new PbrTarget();
        materialTarget.Pbr = target;
        Vector4[] parameters = maps.Parameters();
        target.Parameters = Buffer((ulong)parameters.Length * 16, BufferUsageFlags.UniformBufferBit);
        Write(target.Parameters, MemoryMarshal.AsBytes(parameters.AsSpan()));
        uint descriptors = physicalMaps ? 9u : 4u;
        if (extras) descriptors += ForwardPbrMaps.ExtraMapCount;
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[3]
            { new(DescriptorType.UniformBuffer, 1), new(DescriptorType.SampledImage, descriptors), new(DescriptorType.Sampler, descriptors) };
        var poolInfo = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo, PoolSizeCount = 3, PPoolSizes = sizes, MaxSets = 1
        };
        CandidateCheck(CreateBudgetDescriptorPool(_device, in poolInfo, null, out target.Pool), "CreatePbrMapPool");
        Created();
        DescriptorSetLayout layout = extras ? _pbrExtraMapLayout : physicalMaps ? _pbrPhysicalMapLayout : _pbrMapLayout;
        var allocation = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = target.Pool, DescriptorSetCount = 1, PSetLayouts = &layout
        };
        CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocation, out target.Set), "AllocatePbrMapSet");
        Created();

        var buffer = new DescriptorBufferInfo(target.Parameters.Handle, 0, target.Parameters.Bytes);
        DescriptorImageInfo* images = stackalloc DescriptorImageInfo[2 * (int)descriptors];
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[1 + 2 * (int)descriptors];
        writes[0] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
            DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &buffer };
        var imagesBySlot = new List<(ForwardMaterialMap? Input, uint Image, uint Sampler)>((int)descriptors);
        AddSlots(maps.MapSlots(), 1, 5);
        if (transmission) AddSlots(maps.TransmissionSlots(), 9, 12);
        if (maps.UsesSheen || extras) AddSlots(maps.SheenSlots(), 15, 17);
        if (extras) AddSlots(maps.ExtraSlots(), 19, 20, 2);

        void AddSlots(ForwardMaterialMap?[] inputs, uint imageBinding, uint samplerBinding, uint stride = 1)
        {
            for (uint slot = 0; slot < inputs.Length; slot++)
                imagesBySlot.Add((inputs[slot], imageBinding + slot * stride, samplerBinding + slot * stride));
        }
        uint count = (uint)imagesBySlot.Count;
        for (uint slot = 0; slot < count; slot++)
        {
            NativeImage image = materialTarget.Image;
            Sampler sampler = materialTarget.Sampler;
            var slotBindings = imagesBySlot[(int)slot];
            if (slotBindings.Input is { } input)
            {
                image = UploadImageTexture(input.Texture, PbrImageFormat(input.Texture, material.Id));
                target.Images.Add(image);
                sampler = CreateImageSampler(input.Texture);
                target.Samplers.Add(sampler);
            }
            images[slot] = new() { ImageView = image.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
            images[slot + count] = new() { Sampler = sampler };
            writes[slot + 1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
                DstBinding = slotBindings.Image, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &images[slot] };
            writes[slot + count + 1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set,
                DstBinding = slotBindings.Sampler, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &images[slot + count] };
        }
        _vk.UpdateDescriptorSets(_device, 1 + count * 2, writes, 0, null);
        materialTarget.LogicalBytes += (ulong)maps.TextureBytes;
    }

    private void BindPbrMaterial(ForwardMaterial material, MaterialTarget target, DescriptorSet frame, bool tangents, bool mirrored,
        ForwardSide? side, bool receiveShadow, ColorDepthPhase depthPhase = ColorDepthPhase.Disabled)
    {
        bool colors = StandardVertexColors(material);
        bool transmission = material.PbrMaps?.UsesTransmission == true;
        bool sheen = material.PbrMaps?.UsesSheen == true;
        bool extras = material.PbrMaps?.UsesExtras == true;
        var layout = CreatePbrLayout(colors, transmission || sheen || extras, extras);
        if (colors) frame = AttributeFrame(frame);
        if (transmission) BindTransmissionSnapshot(target.Pbr!);
        var pipeline = RasterPipeline(_pbrPipelines[(material.Blend, tangents, colors, transmission, sheen, extras, material.PbrMaps?.ShadowOnly == true)],
            material.RasterState, mirrored: mirrored, sideOverride: side, receiveShadow: receiveShadow, depthPhase: depthPhase);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
        DescriptorSet* sets = stackalloc DescriptorSet[4] { frame, target.Set, target.Pbr!.Set, EffectiveMaterialEnvironmentSet(_sceneEnvironment!, material.MaterialEnvironment) };
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, 0, 4, sets, 0, null);
        float* draw = stackalloc float[4] { material.EnvironmentIntensity ?? 1, _hardwareSrgbTextures ? 1 : 0,
            (material.Blend == ForwardMaterialBlend.AlphaBlend || colors && material.Blend == ForwardMaterialBlend.AlphaAdditive) ? 1 : 0, material.AlphaCutoff ?? -1 };
        _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 0, 16, draw);
        if (depthPhase != ColorDepthPhase.Prepass) BindForwardSceneLights(layout, receiveShadow, material.ShadowPcfRadius);
    }

    private void BindPbrMaskShadow(MaterialTarget target, DescriptorSet frame, float cutoff, bool colors, bool physicalMaps, bool extras, ForwardRasterState raster, bool mirrored)
    {
        var layout = CreatePbrLayout(colors, physicalMaps || extras, extras);
        if (colors) frame = AttributeFrame(frame);
        var pipeline = RasterPipeline(PbrShadowPipeline(colors, physicalMaps, extras), raster, shadow: true, mirrored: mirrored);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
        DescriptorSet* sets = stackalloc DescriptorSet[3] { frame, target.Set, target.Pbr!.Set };
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, 0, 3, sets, 0, null);
        _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 12, 4, &cutoff);
    }

    private ref Pipeline PbrShadowPipeline(bool colors, bool physicalMaps, bool extras)
    {
        if (extras) return ref (colors ? ref _pbrExtraColorMaskShadow : ref _pbrExtraMaskShadow);
        if (physicalMaps) return ref (colors ? ref _pbrPhysicalColorMaskShadow : ref _pbrPhysicalMaskShadow);
        return ref (colors ? ref _pbrColorMaskShadow : ref _pbrMaskShadow);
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
        FreePipeline(_pbrPhysicalMaskShadow);
        FreePipeline(_pbrPhysicalColorMaskShadow);
        FreePipeline(_pbrExtraMaskShadow);
        FreePipeline(_pbrExtraColorMaskShadow);
        if (_pbrExtraColorPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrExtraColorPipelineLayout, null); Destroyed(); }
        if (_pbrExtraPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrExtraPipelineLayout, null); Destroyed(); }
        if (_pbrExtraMapLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _pbrExtraMapLayout, null); Destroyed(); }
        if (_pbrColorPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrColorPipelineLayout, null); Destroyed(); }
        if (_pbrPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrPipelineLayout, null); Destroyed(); }
        if (_pbrMapLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _pbrMapLayout, null); Destroyed(); }
        if (_pbrPhysicalPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrPhysicalPipelineLayout, null); Destroyed(); }
        if (_pbrPhysicalColorPipelineLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _pbrPhysicalColorPipelineLayout, null); Destroyed(); }
        if (_pbrPhysicalMapLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _pbrPhysicalMapLayout, null); Destroyed(); }
    }
}
