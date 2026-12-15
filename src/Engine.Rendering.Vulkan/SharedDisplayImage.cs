using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Set 0 follows frame-local uniforms and samplers. Set 1 follows the
    // publication slot, which need not have the same index or lifetime.
    private DescriptorSetLayout _displayLayout;
    private DescriptorPool _displayPool;
    private readonly DescriptorSet[] _displaySets = new DescriptorSet[4];

    private DescriptorSetLayout DisplayLayout()
    {
        if (_displayLayout.Handle != 0) return _displayLayout;
        var binding = new DescriptorSetLayoutBinding(0, DescriptorType.StorageImage, 1, ShaderStageFlags.ComputeBit | ShaderStageFlags.FragmentBit);
        var layout = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 1, PBindings = &binding
        };
        Check(CreateBudgetDescriptorSetLayout(_device, in layout, null, out _displayLayout), "CreateDisplayLayout");
        Created();
        uint count = (uint)_displaySets.Length;
        var size = new DescriptorPoolSize(DescriptorType.StorageImage, count);
        var pool = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo, MaxSets = count, PoolSizeCount = 1, PPoolSizes = &size
        };
        Check(CreateBudgetDescriptorPool(_device, in pool, null, out _displayPool), "CreateDisplayPool");
        Created();
        var dsl = _displayLayout;
        var allocate = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _displayPool,
            DescriptorSetCount = 1, PSetLayouts = &dsl
        };
        for (int i = 0; i < count; i++)
        {
            Check(_vk.AllocateDescriptorSets(_device, in allocate, out _displaySets[i]), "AllocateDisplaySet");
            Created();
        }
        // A statically used descriptor must also be valid for captures, where
        // the shader writes the buffer and never accesses the storage image.
        var unused = Image(1, 1, Format.R8G8B8A8Unorm, ImageUsageFlags.StorageBit, ImageAspectFlags.ColorBit);
        Wait();
        Begin();
        Transition(unused, ImageLayout.Undefined, ImageLayout.General, PipelineStageFlags.TopOfPipeBit,
            PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit, 0, AccessFlags.ShaderWriteBit);
        Submit();
        WriteDisplaySet(0, unused.View);
        return _displayLayout;
    }

    private void WriteDisplaySet(int index, ImageView view)
    {
        var image = new DescriptorImageInfo { ImageView = view, ImageLayout = ImageLayout.General };
        var write = new WriteDescriptorSet
        {
            SType = StructureType.WriteDescriptorSet, DstSet = _displaySets[index], DescriptorCount = 1,
            DescriptorType = DescriptorType.StorageImage, PImageInfo = &image
        };
        _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
    }

    private void CreateDisplayView(SharedProducerSlot slot, int index)
    {
        var create = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo, Image = slot.Image, ViewType = ImageViewType.Type2D,
            Format = Format.R8G8B8A8Unorm, SubresourceRange = new(ImageAspectFlags.ColorBit, 0, 1, 0, 1)
        };
        Check(_vk.CreateImageView(_device, in create, null, out slot.DisplayView), "CreateDisplayView");
        Created();
        WriteDisplaySet(index + 1, slot.DisplayView);
    }

    private void BindDisplayImage(PipelineLayout layout, SharedGpuPublication? publication, PipelineBindPoint point = PipelineBindPoint.Compute)
    {
        var set = _displaySets[publication is { } target ? target.Index + 1 : 0];
        _vk.CmdBindDescriptorSets(_command, point, layout, 1, 1, in set, 0, null);
    }

    private void DispatchSharedDisplay(SharedGpuPublication target, EffectStep step, uint uiCount)
    {
        ValidateSharedGpuPublication(target);
        var slot = target.Slot;
        var stage = step.Custom!.Shader!.Program.FullscreenFragment
            ? PipelineStageFlags.FragmentShaderBit : PipelineStageFlags.ComputeShaderBit;
        SharedGpuNative.Barrier(_vk, _command, slot.Image,
            slot.Initialized ? ImageLayout.General : ImageLayout.Undefined, ImageLayout.General,
            slot.Initialized ? SharedGpuNative.ExternalFamily : SharedGpuNative.IgnoredFamily,
            slot.Initialized ? DeviceInfo.QueueFamily : SharedGpuNative.IgnoredFamily,
            0, AccessFlags.ShaderWriteBit, PipelineStageFlags.TopOfPipeBit, stage);
        DispatchEffect(step, uiCount, display: target);
        MarkGpuInterval("presentation-copy-start");
        SharedGpuNative.Barrier(_vk, _command, slot.Image, ImageLayout.General, ImageLayout.General,
            DeviceInfo.QueueFamily, SharedGpuNative.ExternalFamily, AccessFlags.ShaderWriteBit, 0,
            stage, PipelineStageFlags.BottomOfPipeBit);
        MarkGpuInterval("presentation-copy-end");
    }

    private void DestroyDisplaySets()
    {
        if (_displayPool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, _displayPool, null);
            Destroyed();
            foreach (var set in _displaySets) if (set.Handle != 0) Destroyed();
        }
        if (_displayLayout.Handle != 0)
        {
            _vk.DestroyDescriptorSetLayout(_device, _displayLayout, null);
            Destroyed();
        }
    }
}
