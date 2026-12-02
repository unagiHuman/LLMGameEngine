using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const uint ForwardLightSetIndex = 4;
    private readonly record struct ForwardLightLayoutRecipe(DescriptorSetLayout[] Sets, PushConstantRange[] PushConstants);
    private sealed class ForwardLightTarget
    {
        public required ForwardSceneLighting Lighting;
        public NativeBuffer? Buffer;
        public DescriptorPool Pool;
        public DescriptorSet Set;
    }

    private readonly Dictionary<ulong, ForwardLightLayoutRecipe> _forwardLightRecipes = [];
    private readonly Dictionary<ulong, PipelineLayout> _forwardLightLayouts = [];
    private readonly Dictionary<object, ForwardLightTarget> _forwardLightTargets = [];
    private readonly object _synchronousLightTarget = new();
    private DescriptorSetLayout _forwardLightSetLayout, _forwardLightEmptyLayout;
    private NativeBuffer? _forwardLightDfg;
    private ForwardLightTarget? _activeForwardLights;

    private static bool HasNoImplicitHemisphereContribution(ShaderProgram? program)
    {
        if (program?.SurfaceOutputs is not { } surface || MaterialShaderAuthoring.IsGlslLit(program))
            return false;
        if (surface.LightingRadiance is not null) return true;

        // A black base cannot receive diffuse hemisphere light. GlslOutputs.Material
        // emits its RGB separately and uses this form with independently authored alpha.
        var nodes = program.NodeData;
        var color = nodes[surface.BaseColor];
        if (color.Operation == ShaderOperation.Add && IsZeroConstant(nodes[color.Arguments[1]], 4))
            color = nodes[color.Arguments[0]];
        return color.Operation switch
        {
            ShaderOperation.Compose => IsZeroConstant(nodes[color.Arguments[0]], 3),
            ShaderOperation.NumericConstruct => IsZeroConstant(nodes[color.Arguments[0]], 1) &&
                IsZeroConstant(nodes[color.Arguments[1]], 1) && IsZeroConstant(nodes[color.Arguments[2]], 1),
            _ => IsZeroConstant(color, 3)
        };

        static bool IsZeroConstant(ShaderNode node, int channels)
        {
            if (node.Operation != ShaderOperation.Constant || node.Values.Length < channels) return false;
            for (int i = 0; i < channels; i++)
                if (node.Values[i] != 0) return false;
            return true;
        }
    }

    private void RememberForwardLightLayout(PipelineLayout layout, in PipelineLayoutCreateInfo recipe)
    {
        _forwardLightRecipes.Add(layout.Handle, new(
            new ReadOnlySpan<DescriptorSetLayout>(recipe.PSetLayouts, checked((int)recipe.SetLayoutCount)).ToArray(),
            new ReadOnlySpan<PushConstantRange>(recipe.PPushConstantRanges, checked((int)recipe.PushConstantRangeCount)).ToArray()));
    }

    private void EnsureForwardLightSetLayout()
    {
        if (_forwardLightSetLayout.Handle != 0) return;
        DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[2]
        {
            new(0, DescriptorType.StorageBuffer, 1, ShaderStageFlags.FragmentBit),
            new(1, DescriptorType.StorageBuffer, 1, ShaderStageFlags.FragmentBit)
        };
        var create = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 2, PBindings = bindings
        };
        CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in create, null, out _forwardLightSetLayout), "CreateForwardLightSetLayout");
        Created();
    }

    private NativeBuffer EnsureForwardLightDfg()
    {
        if (_forwardLightDfg is not null) return _forwardLightDfg;
        var lookup = EnvironmentDfg.Lookup;
        var pixels = lookup.Mip(0);
        var values = new byte[8 + pixels.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(values, lookup.Width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(values.AsSpan(4), lookup.Height);
        pixels.CopyTo(values.AsSpan(8));
        var buffer = Buffer((ulong)values.Length, BufferUsageFlags.StorageBufferBit);
        try { Write(buffer, values); }
        catch { Free(buffer); throw; }
        return _forwardLightDfg = buffer;
    }

    private PipelineLayout ForwardLightPipelineLayout(PipelineLayout baseLayout, bool localShadows = false)
    {
        var existing = localShadows ? _localShadowLayouts : _forwardLightLayouts;
        if (existing.TryGetValue(baseLayout.Handle, out var lit)) return lit;
        if (!_forwardLightRecipes.TryGetValue(baseLayout.Handle, out var recipe))
            throw new RenderContractException("FORWARD_LIGHT_PIPELINE_LAYOUT", "The selected Forward material pipeline cannot bind scene lights.");
        if (_deviceLimits.MaxBoundDescriptorSets <= ForwardLightSetIndex)
            throw new RenderContractException("FORWARD_LIGHT_DEVICE_DESCRIPTOR_SETS", $"Scene lighting requires {ForwardLightSetIndex + 1} descriptor sets. This device supports {_deviceLimits.MaxBoundDescriptorSets}.");
        EnsureForwardLightSetLayout();
        if (recipe.Sets.Length < ForwardLightSetIndex && _forwardLightEmptyLayout.Handle == 0)
        {
            var empty = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo };
            CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in empty, null, out _forwardLightEmptyLayout), "CreateForwardLightEmptyLayout");
            Created();
        }
        uint setCount = localShadows ? ForwardLocalShadowSetIndex + 1 : ForwardLightSetIndex + 1;
        DescriptorSetLayout* sets = stackalloc DescriptorSetLayout[(int)setCount];
        for (int i = 0; i < ForwardLightSetIndex; i++)
            sets[i] = i < recipe.Sets.Length ? recipe.Sets[i] : _forwardLightEmptyLayout;
        sets[ForwardLightSetIndex] = _forwardLightSetLayout;
        if (localShadows) sets[ForwardLocalShadowSetIndex] = _localShadowLayout;
        fixed (PushConstantRange* ranges = recipe.PushConstants)
        {
            var create = new PipelineLayoutCreateInfo
            {
                SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = setCount, PSetLayouts = sets,
                PushConstantRangeCount = (uint)recipe.PushConstants.Length, PPushConstantRanges = ranges
            };
            CandidateCheck(CreateBudgetPipelineLayout(_device, in create, null, out lit), "CreateForwardLightPipelineLayout");
            Created();
        }
        existing.Add(baseLayout.Handle, lit);
        return lit;
    }

    private void PrepareForwardSceneLighting(ForwardScene scene)
    {
        PrepareForwardLocalShadows(scene);
        _activeForwardLights = null;
        if (scene.Lighting is not { Count: > 0 } lighting) return;
        if (lighting.RectAreaLights.Count > 0 && (IsDeferred || UsesForwardSurfaceData))
            throw new RenderContractException("FORWARD_RECT_AREA_PIPELINE", "LTC rectangle lights require Forward color and object ID attachments.");
        if (IsDeferred) throw new RenderContractException("FORWARD_SCENE_LIGHTING_PIPELINE", "Additional scene lighting requires Windows Forward.");
        if (UsesForwardSurfaceData && lighting.DirectLights.Count > 0)
            throw new RenderContractException("FORWARD_SCENE_LIGHTING_ATTACHMENT_LAYOUT",
                "Forward surface guides support hemisphere lighting. Additional punctual lights, their shadows and cookies require Forward without surface guides.");
        ulong bytes = (ulong)lighting.BufferData.Length;
        if (bytes > _deviceLimits.MaxStorageBufferRange)
            throw new RenderContractException("FORWARD_LIGHT_DEVICE_RANGE", $"Scene light buffer needs {bytes} bytes. This device supports {_deviceLimits.MaxStorageBufferRange}.");
        EnsureForwardLightSetLayout();
        var dfg = EnsureForwardLightDfg();
        object slot = (object?)_recordingGpuFrame ?? _synchronousLightTarget;
        _forwardLightTargets.TryGetValue(slot, out var old);
        if (old is not null && old.Lighting.BufferData.SequenceEqual(lighting.BufferData))
        {
            _activeForwardLights = old;
            return;
        }
        if (old?.Buffer?.Bytes == bytes)
        {
            Write(old.Buffer, lighting.BufferData);
            old.Lighting = lighting;
            _activeForwardLights = old;
            return;
        }
        var next = new ForwardLightTarget { Lighting = lighting };
        try
        {
            next.Buffer = Buffer(bytes, BufferUsageFlags.StorageBufferBit);
            Write(next.Buffer, lighting.BufferData);
            var size = new DescriptorPoolSize(DescriptorType.StorageBuffer, 2);
            var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 1, PPoolSizes = &size };
            CandidateCheck(CreateBudgetDescriptorPool(_device, in pool, null, out next.Pool), "CreateForwardLightPool");
            Created();
            var layout = _forwardLightSetLayout;
            var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = next.Pool, DescriptorSetCount = 1, PSetLayouts = &layout };
            CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocate, out next.Set), "AllocateForwardLightSet");
            Created();
            DescriptorBufferInfo* buffers = stackalloc DescriptorBufferInfo[2]
            {
                new(next.Buffer.Handle, 0, bytes), new(dfg.Handle, 0, dfg.Bytes)
            };
            WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[2];
            for (uint index = 0; index < 2; index++)
                writes[index] = new() { SType = StructureType.WriteDescriptorSet, DstSet = next.Set, DstBinding = index,
                    DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &buffers[index] };
            _vk.UpdateDescriptorSets(_device, 2, writes, 0, null);
        }
        catch
        {
            FreeForwardLightTarget(next);
            throw;
        }
        _forwardLightTargets[slot] = next;
        _activeForwardLights = next;
        if (old is not null) FreeForwardLightTarget(old);
    }

    private (ulong Layout, ulong Lights, ulong Shadows) _boundForwardShadowSets;

    private void BindForwardSceneLights(PipelineLayout baseLayout, bool receiveShadow = true, int? materialRadius = null)
    {
        if (_activeForwardLights is not { } lights) return;
        if (receiveShadow && _activeLocalShadows is { } shadows && _localShadowLayouts.TryGetValue(baseLayout.Handle, out var shadowLayout))
        {
            var shadowSet = shadows.Set;
            if (shadows.ActiveRadii != 0 || shadows.ColorRadiusLimit is not null)
            {
                int? viewRadius = _recordingRenderView?.Input?.Scene.Camera.ViewShadowPcfRadius;
                int? radius = materialRadius is int m && viewRadius is int v ? Math.Min(m, v) : materialRadius ?? viewRadius;
                if (shadows.ColorRadiusLimit is int limit)
                {
                    if (radius is int selected) radius = Math.Min(selected, limit);
                    else shadowSet = shadows.LimitedRadiusSet!.Value.Set;
                }
                if (radius is int r && (shadows.ActiveRadii & (1u << r)) != 0)
                    shadowSet = shadows.RadiusSets![r].Set;
            }
            // The lower sets bound by consecutive draws with the same layout are compatible.
            // Pass boundaries, a background draw and shadowless layouts invalidate this record.
            var binding = (shadowLayout.Handle, lights.Set.Handle, shadowSet.Handle);
            if (_boundForwardShadowSets == binding) return;
            DescriptorSet* sets = stackalloc DescriptorSet[2] { lights.Set, shadowSet };
            _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, shadowLayout, ForwardLightSetIndex, 2, sets, 0, null);
            _boundForwardShadowSets = binding;
            return;
        }
        _boundForwardShadowSets = default;
        if (!_forwardLightLayouts.TryGetValue(baseLayout.Handle, out var layout)) return;
        var set = lights.Set;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, ForwardLightSetIndex, 1, in set, 0, null);
    }

    private void FreeForwardLightTarget(ForwardLightTarget target)
    {
        if (target.Pool.Handle != 0) { _vk.DestroyDescriptorPool(_device, target.Pool, null); Destroyed(); }
        if (target.Set.Handle != 0) Destroyed();
        if (target.Buffer is not null) Free(target.Buffer);
    }

    private void DestroyForwardSceneLighting()
    {
        foreach (var target in _forwardLightTargets.Values) FreeForwardLightTarget(target);
        if (_forwardLightDfg is not null) Free(_forwardLightDfg);
        foreach (var layout in _forwardLightLayouts.Values) { _vk.DestroyPipelineLayout(_device, layout, null); Destroyed(); }
        foreach (var layout in new[] { _forwardLightEmptyLayout, _forwardLightSetLayout })
            if (layout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, layout, null); Destroyed(); }
    }
}
