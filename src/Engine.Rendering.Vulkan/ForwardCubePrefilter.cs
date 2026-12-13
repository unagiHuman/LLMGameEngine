using System.Numerics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private DescriptorSetLayout _cubeFilterDescriptors;
    private PipelineLayout _cubeFilterLayout;
    private Pipeline _cubeDownsample;
    private Pipeline _cubePrefilter;

    private readonly record struct CubeFilterPush(uint Size, uint SourceSize, uint IntegrationSize, uint Samples, uint Mode, float Roughness);
    private sealed record CubeFilterJob(DescriptorSet Set, NativeImage Output, uint Mip, CubeFilterPush Push, bool Downsample);

    private void EnsureCubeFilterPipelines()
    {
        if (_cubeFilterLayout.Handle != 0) return;
        try
        {
            const ShaderStageFlags compute = ShaderStageFlags.ComputeBit;
            DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[4]
            {
                new(0, DescriptorType.SampledImage, 1, compute),
                new(1, DescriptorType.Sampler, 1, compute),
                new(2, DescriptorType.SampledImage, 1, compute),
                new(3, DescriptorType.StorageImage, 1, compute)
            };
            var descriptorInfo = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo,
                BindingCount = 4, PBindings = bindings };
            CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in descriptorInfo, null, out _cubeFilterDescriptors), "CreateCubeFilterDescriptors");
            Created();

            var layout = _cubeFilterDescriptors;
            var push = new PushConstantRange(compute, 0, (uint)sizeof(CubeFilterPush));
            var pipelineInfo = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo,
                SetLayoutCount = 1, PSetLayouts = &layout, PushConstantRangeCount = 1, PPushConstantRanges = &push };
            CandidateCheck(CreateBudgetPipelineLayout(_device, in pipelineInfo, null, out _cubeFilterLayout), "CreateCubeFilterLayout");
            Created();
            _cubeDownsample = ComputePipeline(ReadSceneEnvironmentShader("render-cube-downsample.comp.spv", 5), _cubeFilterLayout);
            _cubePrefilter = ComputePipeline(ReadSceneEnvironmentShader("render-cube-prefilter.comp.spv", 5), _cubeFilterLayout);
        }
        catch
        {
            DestroyCubeFilterPipelines();
            throw;
        }
    }

    private void CreateCubeFilterJobs(ForwardCubeTarget target, RenderCubeCapture capture)
    {
        var options = capture.Prefilter!;
        var source = target.Source!;
        uint sourceSize = source.Width, sourceMips = source.MipLevels;
        uint specMips = target.Specular!.MipLevels;
        uint count = sourceMips + specMips;
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[3]
        {
            new(DescriptorType.SampledImage, 2 * count),
            new(DescriptorType.StorageImage, count),
            new(DescriptorType.Sampler, count)
        };
        var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo,
            MaxSets = count, PoolSizeCount = 3, PPoolSizes = sizes };
        CandidateCheck(CreateBudgetDescriptorPool(_device, in pool, null, out target.FilterPool), "CreateCubeFilterPool");
        Created();

        var sourceMipViews = new ImageView[sourceMips];
        for (uint mip = 0; mip < sourceMips; mip++)
            sourceMipViews[mip] = CubeArrayView(target, source, mip);
        uint integrationSize = Math.Min(sourceSize, 16);
        int integration = BitOperations.Log2(sourceSize / integrationSize);
        for (uint mip = 1; mip < sourceMips; mip++)
            AddCubeFilterJob(target, sourceMipViews[mip - 1], sourceMipViews[mip], source, mip,
                new(sourceSize >> (int)mip, sourceSize, integrationSize, (uint)options.Samples, 0, 0), downsample: true);
        AddCubeFilterJob(target, sourceMipViews[integration], CubeArrayView(target, target.Diffuse!, 0), target.Diffuse!, 0,
            new((uint)options.DiffuseSize, sourceSize, integrationSize, (uint)options.Samples, 1, 1), downsample: false);
        for (uint mip = 0; mip < specMips; mip++)
        {
            float roughness = mip == 0 ? 0 : 1 - MathF.Sqrt(1 - (float)mip / (specMips - 1));
            uint mode = mip == 0 ? 0u : (int)mip >= (int)specMips - 3 && roughness >= .35f ? 1u : 2u;
            AddCubeFilterJob(target, sourceMipViews[integration], CubeArrayView(target, target.Specular!, mip), target.Specular!, mip,
                new(sourceSize >> (int)mip, sourceSize, integrationSize, (uint)options.Samples, mode, roughness), downsample: false);
        }
    }

    private ImageView CubeArrayView(ForwardCubeTarget target, NativeImage image, uint mip)
    {
        var info = new ImageViewCreateInfo { SType = StructureType.ImageViewCreateInfo, Image = image.Handle,
            ViewType = ImageViewType.Type2DArray, Format = image.Format, SubresourceRange = new(ImageAspectFlags.ColorBit, mip, 1, 0, 6) };
        CandidateCheck(_vk.CreateImageView(_device, in info, null, out ImageView view), "CreateCubeMipArrayView");
        Created();
        target.FilterViews.Add(view);
        return view;
    }

    private void AddCubeFilterJob(ForwardCubeTarget target, ImageView input, ImageView output, NativeImage image,
        uint mip, CubeFilterPush push, bool downsample)
    {
        var layout = _cubeFilterDescriptors;
        var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo,
            DescriptorPool = target.FilterPool, DescriptorSetCount = 1, PSetLayouts = &layout };
        CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocate, out DescriptorSet set), "AllocateCubeFilterSet");
        Created();
        target.FilterJobs.Add(new(set, image, mip, push, downsample));

        DescriptorImageInfo* images = stackalloc DescriptorImageInfo[4]
        {
            new() { ImageView = target.Source!.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal },
            new() { Sampler = _sceneEnvironmentSampler },
            new() { ImageView = input, ImageLayout = ImageLayout.ShaderReadOnlyOptimal },
            new() { ImageView = output, ImageLayout = ImageLayout.General }
        };
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[4]
        {
            CubeFilterWrite(set, 0, DescriptorType.SampledImage, &images[0]),
            CubeFilterWrite(set, 1, DescriptorType.Sampler, &images[1]),
            CubeFilterWrite(set, 2, DescriptorType.SampledImage, &images[2]),
            CubeFilterWrite(set, 3, DescriptorType.StorageImage, &images[3])
        };
        _vk.UpdateDescriptorSets(_device, downsample ? 2u : 4u, downsample ? writes + 2 : writes, 0, null);
    }

    private static WriteDescriptorSet CubeFilterWrite(DescriptorSet set, uint slot, DescriptorType type, DescriptorImageInfo* image)
        => new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = slot,
            DescriptorCount = 1, DescriptorType = type, PImageInfo = image };

    private void RecordCubeFilter(ForwardCubeTarget target)
    {
        const PipelineStageFlags readers = CubeReaders;
        // The downsample chain reads the previous mip, so each step waits for the last one. The diffuse and
        // specular jobs only read the finished source and write distinct mips, so they run without barriers
        // between them; one barrier before and one after the group give the same results with GPU overlap.
        int prefilter = 0;
        foreach (var job in target.FilterJobs)
        {
            if (job.Downsample)
            {
                // The updated generation discards every destination mip before writing it.
                CubeMipBarrier(job.Output, job.Mip, ImageLayout.Undefined, ImageLayout.General,
                    readers | PipelineStageFlags.TransferBit, PipelineStageFlags.ComputeShaderBit, AccessFlags.TransferWriteBit, AccessFlags.ShaderWriteBit);
                DispatchCubeFilter(job);
                CubeMipBarrier(job.Output, job.Mip, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
                    PipelineStageFlags.ComputeShaderBit, readers, AccessFlags.ShaderWriteBit, AccessFlags.ShaderReadBit);
                continue;
            }
            prefilter++;
        }
        if (prefilter == 0) return;
        var barriers = stackalloc ImageMemoryBarrier[prefilter];
        int count = 0;
        foreach (var job in target.FilterJobs)
            if (!job.Downsample)
                barriers[count++] = CubeMipTransition(job.Output, job.Mip, ImageLayout.Undefined, ImageLayout.General, AccessFlags.TransferWriteBit, AccessFlags.ShaderWriteBit);
        _vk.CmdPipelineBarrier(_command, readers | PipelineStageFlags.TransferBit, PipelineStageFlags.ComputeShaderBit, 0, 0, null, 0, null, (uint)count, barriers);
        count = 0;
        foreach (var job in target.FilterJobs)
            if (!job.Downsample)
            {
                DispatchCubeFilter(job);
                barriers[count++] = CubeMipTransition(job.Output, job.Mip, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
                    AccessFlags.ShaderWriteBit, AccessFlags.ShaderReadBit);
            }
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.ComputeShaderBit, readers, 0, 0, null, 0, null, (uint)count, barriers);
    }

    private void DispatchCubeFilter(CubeFilterJob job)
    {
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, job.Downsample ? _cubeDownsample : _cubePrefilter);
        var set = job.Set;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, _cubeFilterLayout, 0, 1, in set, 0, null);
        var push = job.Push;
        _vk.CmdPushConstants(_command, _cubeFilterLayout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(CubeFilterPush), &push);
        uint groups = (push.Size + 7) / 8;
        _vk.CmdDispatch(_command, groups, groups, 6);
    }

    private static ImageMemoryBarrier CubeMipTransition(NativeImage image, uint mip, ImageLayout before, ImageLayout after,
        AccessFlags read, AccessFlags write)
        => new() { SType = StructureType.ImageMemoryBarrier,
            OldLayout = before, NewLayout = after, SrcAccessMask = read, DstAccessMask = write,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image.Handle, SubresourceRange = new(ImageAspectFlags.ColorBit, mip, 1, 0, 6) };

    private void CubeMipBarrier(NativeImage image, uint mip, ImageLayout before, ImageLayout after,
        PipelineStageFlags source, PipelineStageFlags dest, AccessFlags read, AccessFlags write)
    {
        var barrier = CubeMipTransition(image, mip, before, after, read, write);
        _vk.CmdPipelineBarrier(_command, source, dest, 0, 0, null, 0, null, 1, in barrier);
    }

    private void DestroyCubeFilterPipelines()
    {
        FreePipeline(_cubeDownsample);
        FreePipeline(_cubePrefilter);
        _cubeDownsample = _cubePrefilter = default;
        if (_cubeFilterLayout.Handle != 0)
        {
            _vk.DestroyPipelineLayout(_device, _cubeFilterLayout, null);
            Destroyed();
            _cubeFilterLayout = default;
        }
        if (_cubeFilterDescriptors.Handle != 0)
        {
            _vk.DestroyDescriptorSetLayout(_device, _cubeFilterDescriptors, null);
            Destroyed();
            _cubeFilterDescriptors = default;
        }
    }
}
