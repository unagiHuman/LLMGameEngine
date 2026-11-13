#if SHADER_DEVELOPMENT_WORKER
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

internal sealed record DevelopmentColorShapeStageObservation(string[] Resources,string[] Histories,int DescriptorSets,int CheckedHistoryBuffers,
    ulong LogicalBytes,ForwardNativeResources Before,ForwardNativeResources After);

public sealed unsafe partial class ForwardRenderer
{
    // A preliminary staging probe. It never installs these objects and is not a
    // candidate proof: no changed shader has been dispatched or accepted here.
    internal DevelopmentColorShapeStageObservation InspectPrivateColorShapeStaging(ColorPipelinePlan candidate,bool failAfterFirstAllocation=false)
    {
        Own();var current=_pipelinePaths?.ColorPipeline??throw new RenderContractException("COLOR_SHADER_REPLACEMENT_PLAN_REQUIRED");
        var inventory=DevelopmentColorShapeAnalysis.Inspect(current,candidate,(int)_renderWidth,(int)_renderHeight);
        if(_gpuFrames.Count!=0||_recordingGpuFrame is not null||IsDeferred||_usesMotion||UsesTransparentTemporal
            ||candidate.UsesComputeReuse||candidate.UsesComputeGeometry||candidate.UsesMaterialFields||candidate.UsesGenericShadows||candidate.UsesCubes
            ||_transientBufferIds.Count!=0||_neuralModel is not null||UsesFsr1Upscale||UsesNisUpscale)
            throw new RenderContractException("COLOR_SHADER_SHAPE_STAGING_UNSUPPORTED");
        candidate.Composition?.ValidateDevice(Capabilities,candidate);
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);
        foreach(var definition in candidate.Buffers)
        {
            var extent=definition.Extent.Resolve((int)_renderWidth,(int)_renderHeight);
            ulong bytes=checked((ulong)extent.Width*(uint)extent.Height*(uint)definition.Format*4);
            if(bytes>properties.Limits.MaxStorageBufferRange||(extent.Width+7)/8>properties.Limits.MaxComputeWorkGroupCount[0]
                ||(extent.Height+7)/8>properties.Limits.MaxComputeWorkGroupCount[1])throw new RenderContractException("RENDER_BUFFER_DEVICE_LIMIT");
        }
        var before=Resources();var original=_buffers.ToHashSet();var buffers=new Dictionary<string,NativeBuffer>(StringComparer.Ordinal);
        var upload=new Dictionary<string,NativeBuffer>(StringComparer.Ordinal);DescriptorPool pool=default;int sets=0,checkedHistories=0;ulong bytesStaged=0;
        try
        {
            foreach(string resource in inventory.RecreatedBuffers)
            {
                var definition=candidate.Buffers.Single(b=>b.Resource==resource);var extent=definition.Extent.Resolve((int)_renderWidth,(int)_renderHeight);
                ulong bytes=checked((ulong)extent.Width*(uint)extent.Height*(uint)definition.Format*4);
                var usage=BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit|BufferUsageFlags.TransferDstBit;
                if((definition.Usage&RenderBufferUsage.VertexRead)!=0)usage|=BufferUsageFlags.VertexBufferBit;
                buffers.Add(resource,ShapeCandidateBuffer(bytes,usage,BufferMemoryRole.GpuStorage));bytesStaged=checked(bytesStaged+bytes);
                if(failAfterFirstAllocation)CandidateCheck(Result.ErrorOutOfDeviceMemory,"InjectedShapeAllocationFailure");
            }
            Span<Vector4> initialValue=stackalloc Vector4[1];
            foreach(var h in candidate.Histories)
            {
                var extent=h.Extent.Resolve((int)_renderWidth,(int)_renderHeight);ulong bytes=checked((ulong)extent.Width*(uint)extent.Height*16);
                foreach(string id in new[]{h.Resource,h.NextResource}){buffers.Add(id,ShapeCandidateBuffer(bytes,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit|BufferUsageFlags.TransferDstBit,BufferMemoryRole.GpuStorage));bytesStaged=checked(bytesStaged+bytes);}
                if(h.Initial!=Vector4.Zero)
                {
                    var seed=ShapeCandidateBuffer(16,BufferUsageFlags.TransferSrcBit);initialValue[0]=h.Initial;ShapeCandidateWrite(seed,MemoryMarshal.AsBytes(initialValue));upload.Add(h.Id,seed);
                }
            }
            var candidatePasses=candidate.Passes.ToDictionary(p=>p.Id,StringComparer.Ordinal);
            var steps=_effectSteps.Select(s=>s.Custom is null?s:s with{Custom=candidatePasses[s.Id]}).ToArray();
            var metadata=new Dictionary<string,float[]>(StringComparer.Ordinal);
            foreach(var step in steps.Where(s=>s.Custom?.Shader is not null))
            {
                string id=ColorUniformId(step.Id);var next=ColorUniformData(step.Custom!);
                if(metadata.TryGetValue(id,out var existing)&&!existing.AsSpan().SequenceEqual(next))throw new RenderContractException("COLOR_SHADER_SHAPE_SHARED_UNIFORM_UNSUPPORTED");
                metadata[id]=next;
            }
            foreach(var entry in metadata)
            {
                var oldStep=_effectSteps.First(s=>s.Custom?.Shader is not null&&ColorUniformId(s.Id)==entry.Key);
                if(ColorUniformData(oldStep.Custom!).AsSpan().SequenceEqual(entry.Value))continue;
                var data=MemoryMarshal.AsBytes(entry.Value.AsSpan());var buffer=ShapeCandidateBuffer((ulong)data.Length,BufferUsageFlags.StorageBufferBit);
                ShapeCandidateWrite(buffer,data);buffers.Add(entry.Key,buffer);bytesStaged=checked(bytesStaged+(ulong)data.Length);
            }
            uint dispatchCount=checked((uint)steps.Count(s=>s.Mode is not(7 or 9 or 15)));
            uint images=0,extraBuffers=0;
            foreach(var sample in steps.Where(s=>s.Custom?.Shader is not null).SelectMany(s=>s.Custom!.Samples.Values))
                if(RenderSurfaceSampling.IsStorageSample(sample.Kind))extraBuffers++;else images++;
            var sizes=stackalloc DescriptorPoolSize[2]{new(DescriptorType.SampledImage,checked(dispatchCount+images)),new(DescriptorType.StorageBuffer,checked(dispatchCount*4+extraBuffers))};
            var poolInfo=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=dispatchCount,PoolSizeCount=2,PPoolSizes=sizes};
            var poolResult=CreateBudgetDescriptorPool(_device,in poolInfo,null,out var createdPool);
            CandidateCheck(poolResult,"CreateShapeStagingPool");pool=createdPool;Created();
            NativeBuffer Source(string id)=>buffers.GetValueOrDefault(id)??_pipelineBuffers[id];
            foreach(var step in steps.Where(s=>s.Mode is not(7 or 9 or 15)))
            {
                var layout=_colorDescriptorLayouts.GetValueOrDefault(step.Id,_effectDescriptorLayout);
                var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=pool,DescriptorSetCount=1,PSetLayouts=&layout};
                CandidateCheck(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateShapeStagingSet");Created();sets++;
                bool custom=step.Custom?.Shader is not null;
                var aux=custom?Source(ColorUniformId(step.Id)):_pipelineUi!;
                var secondary=Source(custom?step.Custom!.AuxiliaryInput??step.Input:_neuralRgbSource);
                WriteReplacementColorDescriptors(set,Source(step.Input),Source(step.Output),aux,secondary,custom);
                if(custom)WriteColorSampleDescriptors(step,set,buffers);
            }
            Wait();Begin();
            foreach(var h in candidate.Histories)foreach(string id in new[]{h.Resource,h.NextResource})
            {
                var target=buffers[id];
                if(upload.TryGetValue(h.Id,out var seed))
                {
                    FiniteValidationBarrier(seed,PipelineStageFlags.HostBit,PipelineStageFlags.TransferBit,AccessFlags.HostWriteBit,AccessFlags.TransferReadBit);
                    var copy=new BufferCopy(0,0,16);_vk.CmdCopyBuffer(_command,seed.Handle,target.Handle,1,in copy);
                    for(ulong written=16;written<target.Bytes;)
                    {
                        FiniteValidationBarrier(target,PipelineStageFlags.TransferBit,PipelineStageFlags.TransferBit,AccessFlags.TransferWriteBit,AccessFlags.TransferReadBit|AccessFlags.TransferWriteBit);
                        ulong count=Math.Min(written,target.Bytes-written);copy=new(0,written,count);_vk.CmdCopyBuffer(_command,target.Handle,target.Handle,1,in copy);written+=count;
                    }
                }
                else _vk.CmdFillBuffer(_command,target.Handle,0,target.Bytes,0);
                FiniteValidationBarrier(target,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit|PipelineStageFlags.TransferBit,
                    AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit|AccessFlags.TransferReadBit|AccessFlags.TransferWriteBit);
            }
            Submit();
            // The probe reads every staged History element. This verifies both copies
            // without ever writing an accepted History or advancing its generation.
            foreach(var h in candidate.Histories)
            {
                var readback=ShapeCandidateBuffer(buffers[h.Resource].Bytes,BufferUsageFlags.TransferDstBit);
                initialValue[0]=h.Initial;byte[] expected=MemoryMarshal.AsBytes(initialValue).ToArray();
                foreach(string id in new[]{h.Resource,h.NextResource})
                {
                    var source=buffers[id];Begin();
                    FiniteValidationBarrier(source,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,AccessFlags.TransferReadBit);
                    var copy=new BufferCopy(0,0,source.Bytes);_vk.CmdCopyBuffer(_command,source.Handle,readback.Handle,1,in copy);
                    FiniteValidationBarrier(readback,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,AccessFlags.TransferWriteBit,AccessFlags.HostReadBit);Submit();
                    byte[] data=ShapeCandidateRead(readback,checked((int)source.Bytes));
                    for(int offset=0;offset<data.Length;offset+=16)
                        if(!data.AsSpan(offset,16).SequenceEqual(expected))throw new RenderContractException("COLOR_SHADER_SHAPE_HISTORY_INITIALIZATION");
                    checkedHistories++;
                }
            }
        }
        finally
        {
            if(!_poisoned)
            {
                if(pool.Handle!=0){_vk.DestroyDescriptorPool(_device,pool,null);Destroyed();for(int i=0;i<sets;i++)Destroyed();}
                foreach(var buffer in _buffers.Where(b=>!original.Contains(b)).ToArray())Free(buffer);
            }
        }
        return new(inventory.RecreatedBuffers,inventory.ResetHistories,sets,checkedHistories,bytesStaged,before,Resources());
    }

    // A candidate allocation failure is recoverable unless Vulkan reports device
    // loss. Ordinary Buffer() poisons the renderer on any Vulkan allocation error.
    private NativeBuffer ShapeCandidateBuffer(ulong bytes,BufferUsageFlags usage,BufferMemoryRole role=BufferMemoryRole.CpuMapped)
    {
        if(_deviceLimits is not null&&((usage&BufferUsageFlags.StorageBufferBit)!=0&&bytes>_deviceLimits.MaxStorageBufferRange
            ||(usage&BufferUsageFlags.UniformBufferBit)!=0&&bytes>_deviceLimits.MaxUniformBufferRange))throw new RenderContractException("DEVICE_BUFFER_RANGE");
        var buffer=new NativeBuffer{Bytes=bytes};_buffers.Add(buffer);
        var create=new BufferCreateInfo{SType=StructureType.BufferCreateInfo,Size=bytes,Usage=usage|BufferUsageFlags.TransferDstBit,SharingMode=SharingMode.Exclusive};
        var createResult=_vk.CreateBuffer(_device,in create,null,out var handle);
        CandidateCheck(createResult,"CreateShapeBuffer");buffer.Handle=handle;Created();
        _vk.GetBufferMemoryRequirements(_device,buffer.Handle,out var requirements);
        var required=role==BufferMemoryRole.GpuStorage?MemoryPropertyFlags.DeviceLocalBit:MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit;
        if(role==BufferMemoryRole.GpuStorage&&_gpuProfileLegacyBuffers)required=MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit;
        else if(role==BufferMemoryRole.GpuStorage&&_gpuPresentation&&_gpuProfileLocalBuffers)required|=MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit;
        var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=MemoryType(requirements.MemoryTypeBits,required)};
        var allocationResult=AllocateBudgetMemory(_device,in allocate,null,out var memory);
        CandidateCheck(allocationResult,"AllocateShapeBuffer");buffer.Memory=memory;Created();
        buffer.MemoryTypeIndex=allocate.MemoryTypeIndex;buffer.Allocation=requirements.Size;AddAllocation(requirements.Size);
        CandidateCheck(_vk.BindBufferMemory(_device,buffer.Handle,buffer.Memory,0),"BindShapeBuffer");return buffer;
    }

    private void ShapeCandidateWrite(NativeBuffer buffer,ReadOnlySpan<byte> bytes)
    {
        if((ulong)bytes.Length>buffer.Bytes)throw new RenderContractException("GPU_BUFFER_BOUNDS");
        void* mapped=null;CandidateCheck(_vk.MapMemory(_device,buffer.Memory,0,buffer.Bytes,0,ref mapped),"MapShapeBuffer");
        try{bytes.CopyTo(new Span<byte>(mapped,bytes.Length));}finally{_vk.UnmapMemory(_device,buffer.Memory);}
    }

    private byte[] ShapeCandidateRead(NativeBuffer buffer,int length)
    {
        void* mapped=null;CandidateCheck(_vk.MapMemory(_device,buffer.Memory,0,(ulong)length,0,ref mapped),"MapShapeReadback");
        try{return new ReadOnlySpan<byte>(mapped,length).ToArray();}finally{_vk.UnmapMemory(_device,buffer.Memory);}
    }
}
#endif
