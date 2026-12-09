using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record RenderDescriptorBinding(uint Set,uint Binding,DescriptorType Type,uint Count,ShaderStageFlags Stages);

/// <summary>最終ABIのlayout全setをstage visibility別に検査する。pool内の総set数とは独立。</summary>
public static class RenderDescriptorBudget
{
    public static void Validate(RenderDeviceLimits limits,IReadOnlyList<RenderDescriptorBinding> bindings,uint setCount,
        uint pushConstantEnd=0,uint fragmentColorAttachments=0)
        => Validate(limits, bindings, setCount, pushConstantEnd, fragmentColorAttachments, null);

    internal static void Validate(RenderDeviceLimits limits,IReadOnlyList<RenderDescriptorBinding> bindings,uint setCount,
        uint pushConstantEnd,uint fragmentColorAttachments,Func<string>? threeInputs)
    {
        if(setCount>limits.MaxBoundDescriptorSets||pushConstantEnd>limits.MaxPushConstantsSize)throw new RenderContractException("DEVICE_LAYOUT_LIMIT", $"必要set={setCount}、device上限={limits.MaxBoundDescriptorSets}、必要push={pushConstantEnd} byte、device上限={limits.MaxPushConstantsSize} byte");
        var keys=new HashSet<(uint,uint)>();
        foreach(var b in bindings)
            if(b.Count==0||b.Set>=setCount||!keys.Add((b.Set,b.Binding))||b.Stages==0||!Enum.IsDefined(b.Type))throw new RenderContractException("DEVICE_DESCRIPTOR_DECLARATION");
        ulong Count(IEnumerable<RenderDescriptorBinding> entries,params DescriptorType[] types)=>entries.Where(b=>types.Contains(b.Type)).Aggregate(0UL,(n,b)=>checked(n+b.Count));
        void Within(ulong count, uint max, string type, ShaderStageFlags stage)
        {
            if (count <= max) return;
            if (threeInputs is null)
                throw new RenderContractException("DEVICE_DESCRIPTOR_LIMIT", $"必要descriptor={count}、device上限={max}");
            string scope = stage == 0 ? "pipeline layout (all sets)" : stage.ToString();
            throw new RenderContractException("THREE_DESCRIPTOR_LIMIT",
                $"{threeInputs()} Vulkan {scope}: {type} requires {count}, device limit={max}. " +
                "Vulkan sampled-image and sampler limits are the same kind of GPU limit as Three.js WebGL MAX_TEXTURE_IMAGE_UNITS.");
        }
        void Counts(IEnumerable<RenderDescriptorBinding> values,ShaderStageFlags stage)
        {
            var list=values.ToArray();
            bool perStage = stage != 0;
            Within(Count(list,DescriptorType.Sampler,DescriptorType.CombinedImageSampler),perStage?limits.MaxPerStageDescriptorSamplers:limits.MaxDescriptorSetSamplers,"samplers",stage);
            Within(Count(list,DescriptorType.UniformBuffer,DescriptorType.UniformBufferDynamic),perStage?limits.MaxPerStageDescriptorUniformBuffers:limits.MaxDescriptorSetUniformBuffers,"uniform buffers",stage);
            Within(Count(list,DescriptorType.StorageBuffer,DescriptorType.StorageBufferDynamic),perStage?limits.MaxPerStageDescriptorStorageBuffers:limits.MaxDescriptorSetStorageBuffers,"storage buffers",stage);
            Within(Count(list,DescriptorType.SampledImage,DescriptorType.CombinedImageSampler,DescriptorType.UniformTexelBuffer),perStage?limits.MaxPerStageDescriptorSampledImages:limits.MaxDescriptorSetSampledImages,"sampled images",stage);
            Within(Count(list,DescriptorType.StorageImage,DescriptorType.StorageTexelBuffer),perStage?limits.MaxPerStageDescriptorStorageImages:limits.MaxDescriptorSetStorageImages,"storage images",stage);
            Within(Count(list,DescriptorType.InputAttachment),perStage?limits.MaxPerStageDescriptorInputAttachments:limits.MaxDescriptorSetInputAttachments,"input attachments",stage);
            if(!perStage){Within(Count(list,DescriptorType.UniformBufferDynamic),limits.MaxDescriptorSetUniformBuffersDynamic,"dynamic uniform buffers",stage);Within(Count(list,DescriptorType.StorageBufferDynamic),limits.MaxDescriptorSetStorageBuffersDynamic,"dynamic storage buffers",stage);}
        }
        Counts(bindings,0);
        foreach(var stage in new[]{ShaderStageFlags.VertexBit,ShaderStageFlags.TessellationControlBit,ShaderStageFlags.TessellationEvaluationBit,ShaderStageFlags.GeometryBit,ShaderStageFlags.FragmentBit,ShaderStageFlags.ComputeBit})
        {
            var visible=bindings.Where(b=>(b.Stages&stage)!=0).ToArray();Counts(visible,stage);
            ulong total=visible.Where(b=>b.Type!=DescriptorType.Sampler).Aggregate(0UL,(n,b)=>checked(n+b.Count));
            if(stage==ShaderStageFlags.FragmentBit)total=checked(total+fragmentColorAttachments);
            Within(total,limits.MaxPerStageResources,"total stage resources",stage);
        }
    }
}

public sealed unsafe partial class ForwardRenderer
{
    private static string DescribeThreeDescriptors(string stage, IEnumerable<ShaderResourceBinding> resources)
    {
        var groups = resources.GroupBy(resource => resource.ThreeSampler is not null ? "combined image samplers" :
            RenderSurfaceSampling.IsStorageSample(resource.Kind) ? "storage buffers" : resource.Kind).ToArray();
        return groups.Length == 0 ? $"{stage} inputs=0." : $"{stage} inputs: " +
            string.Join(", ", groups.Select(group => $"{group.Key} ({group.Count()}) [{string.Join(", ", group.Select(resource => resource.Name))}]")) + ".";
    }

    private readonly Dictionary<ulong,RenderDescriptorBinding[]> _deviceDescriptorLayouts=new();
    private readonly Dictionary<ulong,(RenderDescriptorBinding[] Bindings,uint Sets,uint PushEnd,Func<string>? ThreeInputs)> _devicePipelineLayouts=new();
    /// <summary>offline能力宣言を受け取らず、このownerの実deviceで検査する。</summary>
    public void ValidateDeviceBindings(IReadOnlyList<RenderDescriptorBinding> bindings,uint setCount,uint pushConstantEnd=0,uint fragmentColorAttachments=0)
    {Own();RenderDescriptorBudget.Validate(_deviceLimits,bindings,setCount,pushConstantEnd,fragmentColorAttachments);}
    private Result CreateBudgetDescriptorSetLayout(Device device,in DescriptorSetLayoutCreateInfo info,AllocationCallbacks* callbacks,out DescriptorSetLayout layout,Func<string>? threeInputs=null)
    {
        ActiveDeviceBudget?.ValidateInput(checked((long)info.BindingCount*64));
        var bindings=new RenderDescriptorBinding[checked((int)info.BindingCount)];
        for(int i=0;i<bindings.Length;i++){var b=info.PBindings[i];bindings[i]=new(0,b.Binding,b.DescriptorType,b.DescriptorCount,b.StageFlags);}
        RenderDescriptorBudget.Validate(_deviceLimits,bindings,1,0,0,threeInputs);
        Result result=_vk.CreateDescriptorSetLayout(device,in info,callbacks,out layout);
        if(result==Result.Success)_deviceDescriptorLayouts[layout.Handle]=bindings;
        return result;
    }
    private Result CreateBudgetPipelineLayout(Device device,in PipelineLayoutCreateInfo info,AllocationCallbacks* callbacks,out PipelineLayout layout,Func<string>? threeInputs=null)
    {
        if(info.SetLayoutCount>_deviceLimits.MaxBoundDescriptorSets)throw new RenderContractException("DEVICE_LAYOUT_LIMIT");
        var bindings=new List<RenderDescriptorBinding>();uint end=0;
        for(uint i=0;i<info.SetLayoutCount;i++)
        {
            if(!_deviceDescriptorLayouts.TryGetValue(info.PSetLayouts[i].Handle,out var values))throw new RenderContractException("DEVICE_LAYOUT_UNKNOWN");
            bindings.AddRange(values.Select(b=>b with{Set=i}));
        }
        for(uint i=0;i<info.PushConstantRangeCount;i++){var range=info.PPushConstantRanges[i];end=Math.Max(end,checked(range.Offset+range.Size));}
        RenderDescriptorBudget.Validate(_deviceLimits,bindings,info.SetLayoutCount,end,0,threeInputs);
        Result result=_vk.CreatePipelineLayout(device,in info,callbacks,out layout);
        if(result==Result.Success)_devicePipelineLayouts[layout.Handle]=(bindings.ToArray(),info.SetLayoutCount,end,threeInputs);
        return result;
    }
    private void ValidateGraphicsLayout(PipelineLayout layout,uint colorAttachments)
    {
        if(!_devicePipelineLayouts.TryGetValue(layout.Handle,out var value))throw new RenderContractException("DEVICE_LAYOUT_UNKNOWN");
        RenderDescriptorBudget.Validate(_deviceLimits,value.Bindings,value.Sets,value.PushEnd,colorAttachments,value.ThreeInputs);
    }
    private Result CreateBudgetGraphicsPipelines(Device device,PipelineCache cache,uint count,in GraphicsPipelineCreateInfo info,AllocationCallbacks* callbacks,out Pipeline pipeline)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.GraphicsPipeline);
#endif
        if(count!=1)throw new RenderContractException("DEVICE_PIPELINE_BATCH_UNSUPPORTED");
        uint colors=info.PColorBlendState is null?0:info.PColorBlendState->AttachmentCount;
        if(colors>_deviceLimits.MaxColorAttachments||colors>_deviceLimits.MaxFragmentOutputAttachments)throw new RenderContractException("DEVICE_COLOR_ATTACHMENTS");
        ValidateGraphicsLayout(info.Layout,colors);
        if(cache.Handle!=0)
        {
            lock(_driverPipelineCacheAccess)
                return _vk.CreateGraphicsPipelines(device,cache,count,in info,callbacks,out pipeline);
        }
        return _vk.CreateGraphicsPipelines(device,cache,count,in info,callbacks,out pipeline);
    }
    private Result CreateBudgetDescriptorPool(Device device,in DescriptorPoolCreateInfo info,AllocationCallbacks* callbacks,out DescriptorPool pool)
    {
        ulong descriptors=0;
        for(uint i=0;i<info.PoolSizeCount;i++)descriptors=checked(descriptors+info.PPoolSizes[i].DescriptorCount);
        if(descriptors>uint.MaxValue)throw new RenderContractException("DEVICE_DESCRIPTOR_POOL_OVERFLOW");
        ActiveDeviceBudget?.ValidateInput(checked((long)descriptors*64+(long)info.MaxSets*64));
        return _vk.CreateDescriptorPool(device,in info,callbacks,out pool);
    }
    private void ValidateModuleWorkgroup(SpirvAsset asset)
    {
        for(int i=5;i<asset.Words.Length;)
        {
            uint instruction=asset.Words[i];int count=checked((int)(instruction>>16));uint op=instruction&65535;
            if(count<1||count>asset.Words.Length-i)throw new RenderContractException("DEVICE_SPIRV_INSTRUCTION");
            if(op==16&&count==6&&asset.Words[i+2]==17)
            {
                uint x=asset.Words[i+3],y=asset.Words[i+4],z=asset.Words[i+5];var max=_deviceLimits.MaxComputeWorkGroupSize;
                if(x==0||y==0||z==0||x>max.X||y>max.Y||z>max.Z||checked((ulong)x*y*z)>_deviceLimits.MaxComputeWorkGroupInvocations)throw new RenderContractException("DEVICE_WORKGROUP_SIZE");
            }
            i+=count;
        }
    }
    private void BudgetDispatch(CommandBuffer command,uint x,uint y,uint z)
    {
        var max=_deviceLimits.MaxComputeWorkGroupCount;
        if(x>max.X||y>max.Y||z>max.Z)throw new RenderContractException("DEVICE_DISPATCH_LIMIT");
        _vk.CmdDispatch(command,x,y,z);
    }
}
