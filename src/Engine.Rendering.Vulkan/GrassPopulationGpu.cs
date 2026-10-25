using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;
using VkBuffer=Silk.NET.Vulkan.Buffer;
namespace Engine.Rendering.Vulkan;

public sealed record GpuGrassComputeCapture(uint[] Roots,uint[] Arguments,float[] Instances);
public sealed unsafe partial class ForwardRenderer
{
    private sealed class GrassPopulationGpu
    {
        public required RenderGrassPopulation Definition;
        public NativeBuffer Parameters=null!,Ground=null!,Roots=null!,Instances=null!,Arguments=null!;
        public DescriptorSetLayout Descriptor;public PipelineLayout Layout;public DescriptorPool Pool;public DescriptorSet Set;
        public Pipeline Placement,Compaction;public NativeBuffer? Readback;
        public bool Ready;
    }
    private GrassPopulationGpu? _grassPopulation;
    private bool _grassPopulationActive;
    public bool GpuGrassFrustumCulling {get;set;}=true;
    private void PrepareGrassPopulation(GBufferTarget target,ForwardScene scene)
    {
        _grassPopulationActive=scene.GpuGrassPopulation is not null;if(!_grassPopulationActive)return;
        var definition=scene.GpuGrassPopulation!;var shadows=_deferredLighting is null?[]:GBufferLighting(_deferredLighting).Binding.Shadows.Values.ToArray();
        if(!ReferenceEquals(target.Handle,_deferredGeometry))throw new RenderContractException("GRASS_POPULATION_PIPELINE");
        var plan=_pipelinePaths!.ColorPipeline!;long declared=0;foreach(var b in plan.Buffers){var e=b.Extent.Resolve((int)_renderWidth,(int)_renderHeight);declared+=checked((long)e.Width*e.Height*(int)b.Format*4);}if(declared+definition.GpuBytes>plan.StorageBufferBudget)throw new RenderContractException("GRASS_POPULATION_MEMORY_BUDGET");
        if(shadows.Length!=1||shadows[0].CascadeCount!=1)throw new RenderContractException("GRASS_POPULATION_SINGLE_SHADOW");
        var groups=definition.Batches;var packages=new RenderGBufferPackage[4];
        for(int i=0;i<4;i++){var material=scene.Materials.Single(m=>m.Id==groups[i].MaterialId);var binding=ResolveMaterialProgram(material);
            if(binding is null||!target.Programs.TryGetValue(binding.ProgramId,out var package)||package.Manifest.SchemaVersion!=2||!RenderGrassPopulation.IsMaterial(package.Fragment))throw new RenderContractException("GRASS_POPULATION_PROGRAM");packages[i]=package;}
        if(packages.Any(p=>RenderGrassPopulationShader.IsWindow(p.Fragment)!=(definition.Version>=3)||RenderGrassPopulationShader.IsMeadow(p.Fragment)!=(definition.Version==4)||RenderGrassPopulationShader.IsRegional(p.Fragment)!=(definition.Version==5)||RenderGrassPopulationShader.IsPerformance(p.Fragment)!=(definition.Version==6)))throw new RenderContractException("GRASS_POPULATION_VERSION_PROGRAM");
        if(_grassPopulation is{} existing&&(existing.Definition.Sha256!=definition.Sha256||!existing.Ready))throw new RenderContractException("GRASS_POPULATION_REPLACE_OWNER");
        if(_grassPopulation is null){
            _vk.GetPhysicalDeviceProperties(_physical,out var properties);var l=properties.Limits;
            if(l.MaxComputeWorkGroupInvocations<64||l.MaxComputeWorkGroupSize[0]<64||l.MaxPerStageDescriptorStorageBuffers<4||l.MaxUniformBufferRange<RenderGrassPopulation.ParameterBytes||definition.GpuBytes>64L*1024*1024)throw new RenderContractException("GRASS_POPULATION_GPU_LIMIT");
            var p=new GrassPopulationGpu{Definition=definition};_grassPopulation=p;
            p.Parameters=Buffer(RenderGrassPopulation.ParameterBytes,BufferUsageFlags.UniformBufferBit);
            var ground=definition.GroundData();p.Ground=Buffer((ulong)ground.Length*4,BufferUsageFlags.StorageBufferBit);Write(p.Ground,MemoryMarshal.AsBytes(ground.AsSpan()));
            p.Roots=Buffer((ulong)definition.Capacity*32,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit,BufferMemoryRole.GpuStorage);
            p.Instances=Buffer((ulong)definition.Capacity*8*160,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.VertexBufferBit|BufferUsageFlags.TransferSrcBit,BufferMemoryRole.GpuStorage);
            p.Arguments=Buffer(8*20,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.IndirectBufferBit|BufferUsageFlags.TransferSrcBit,BufferMemoryRole.GpuStorage);
            var entries=stackalloc DescriptorSetLayoutBinding[5];for(uint b=0;b<5;b++)entries[b]=new(b,b==0?DescriptorType.UniformBuffer:DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);
            var dl=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=5,PBindings=entries};Check(CreateBudgetDescriptorSetLayout(_device,in dl,null,out p.Descriptor),"GrassDescriptor");Created();
            DescriptorSetLayout descriptor=p.Descriptor;var pl=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&descriptor};Check(CreateBudgetPipelineLayout(_device,in pl,null,out p.Layout),"GrassPipelineLayout");Created();
            var sizes=stackalloc DescriptorPoolSize[2]{new(DescriptorType.UniformBuffer,1),new(DescriptorType.StorageBuffer,4)};var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=sizes};Check(CreateBudgetDescriptorPool(_device,in pool,null,out p.Pool),"GrassPool");Created();
            var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=p.Pool,DescriptorSetCount=1,PSetLayouts=&descriptor};Check(_vk.AllocateDescriptorSets(_device,in allocate,out p.Set),"GrassSet");Created();
            NativeBuffer[] buffers=[p.Parameters,p.Ground,p.Roots,p.Instances,p.Arguments];var infos=stackalloc DescriptorBufferInfo[5];var writes=stackalloc WriteDescriptorSet[5];
            for(uint b=0;b<5;b++){infos[b]=new(buffers[b].Handle,0,buffers[b].Bytes);writes[b]=new(){SType=StructureType.WriteDescriptorSet,DstSet=p.Set,DstBinding=b,DescriptorCount=1,DescriptorType=b==0?DescriptorType.UniformBuffer:DescriptorType.StorageBuffer,PBufferInfo=&infos[b]};}_vk.UpdateDescriptorSets(_device,5,writes,0,null);
            p.Placement=ComputePipeline(packages[0].Asset("grass-place"),p.Layout);p.Compaction=ComputePipeline(packages[0].Asset("grass-compact"),p.Layout);
            p.Ready=true;
        }
        Write(_grassPopulation.Parameters,definition.Parameters(scene,shadows[0].ViewProjection,groups.Select(b=>_meshes[b.MeshId].IndexCount).ToArray(),GpuGrassFrustumCulling));
    }
    private void GrassBarrier(PipelineStageFlags source,PipelineStageFlags destination,AccessFlags read,AccessFlags write)
    {var memory=new MemoryBarrier{SType=StructureType.MemoryBarrier,SrcAccessMask=read,DstAccessMask=write};_vk.CmdPipelineBarrier(_command,source,destination,0,1,in memory,0,null,0,null);}
    private void RecordGrassPopulation()
    {
        if(!_grassPopulationActive)return;var p=_grassPopulation!;
        GrassBarrier(PipelineStageFlags.ComputeShaderBit|PipelineStageFlags.VertexInputBit|PipelineStageFlags.DrawIndirectBit,PipelineStageFlags.TransferBit|PipelineStageFlags.ComputeShaderBit,AccessFlags.ShaderWriteBit|AccessFlags.ShaderReadBit|AccessFlags.VertexAttributeReadBit|AccessFlags.IndirectCommandReadBit,AccessFlags.TransferWriteBit|AccessFlags.ShaderWriteBit|AccessFlags.ShaderReadBit);
        _vk.CmdFillBuffer(_command,p.Instances.Handle,0,p.Instances.Bytes,0);GrassBarrier(PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.TransferWriteBit,AccessFlags.ShaderWriteBit);
        _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,p.Placement);DescriptorSet set=p.Set;_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,p.Layout,0,1,in set,0,null);BudgetDispatch(_command,(uint)((p.Definition.Capacity+63)/64),1,1);
        GrassBarrier(PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.ShaderWriteBit,AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit);
        _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,p.Compaction);BudgetDispatch(_command,8,1,1);
        GrassBarrier(PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.VertexInputBit|PipelineStageFlags.DrawIndirectBit,AccessFlags.ShaderWriteBit,AccessFlags.VertexAttributeReadBit|AccessFlags.IndirectCommandReadBit);
    }
    private void DrawGrassIndirect(int batch,int view)
    {
        var p=_grassPopulation!;var mesh=_meshes[p.Definition.Batches[batch].MeshId];var buffers=stackalloc VkBuffer[2]{mesh.Vertices.Handle,p.Instances.Handle};var offsets=stackalloc ulong[2]{0,(ulong)((view*4+batch)*p.Definition.Capacity*160)};
        _vk.CmdBindVertexBuffers(_command,0,2,buffers,offsets);_vk.CmdBindIndexBuffer(_command,mesh.Indices.Handle,0,IndexType.Uint32);_vk.CmdDrawIndexedIndirect(_command,p.Arguments.Handle,(ulong)((view*4+batch)*20),1,20);
    }
    public GpuGrassComputeCapture CaptureGpuGrassCompute()
        =>CaptureGpuGrassCompute(0,_grassPopulation?.Definition.Capacity??0);
    /// <summary>Explicit bounded diagnostic: root range and the same slot range in each of eight lists.</summary>
    public GpuGrassComputeCapture CaptureGpuGrassCompute(int first,int count)
    {
        Own();Wait();var p=_grassPopulation??throw new RenderContractException("GRASS_POPULATION_NOT_READY");
        if(first<0||count<1||first>p.Definition.Capacity-count)throw new RenderContractException("GRASS_POPULATION_CAPTURE_RANGE");
        ulong rootBytes=(ulong)count*32,slotBytes=(ulong)count*160,bytes=rootBytes+160+slotBytes*8;if(bytes>4194304)throw new RenderContractException("GRASS_POPULATION_CAPTURE_BUDGET");
        if(p.Readback is null||p.Readback.Bytes<bytes){if(p.Readback is not null)throw new RenderContractException("GRASS_POPULATION_CAPTURE_SIZE");p.Readback=Buffer(4194304,BufferUsageFlags.TransferDstBit);}
        Begin();GrassBarrier(PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.TransferBit,AccessFlags.ShaderWriteBit,AccessFlags.TransferReadBit);
        var copy=new BufferCopy((ulong)first*32,0,rootBytes);_vk.CmdCopyBuffer(_command,p.Roots.Handle,p.Readback.Handle,1,in copy);
        copy=new(0,rootBytes,160);_vk.CmdCopyBuffer(_command,p.Arguments.Handle,p.Readback.Handle,1,in copy);
        for(int group=0;group<8;group++){copy=new((ulong)(group*p.Definition.Capacity+first)*160,rootBytes+160+(ulong)group*slotBytes,slotBytes);_vk.CmdCopyBuffer(_command,p.Instances.Handle,p.Readback.Handle,1,in copy);}
        GrassBarrier(PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,AccessFlags.TransferWriteBit,AccessFlags.HostReadBit);Submit();Wait();
        void* pointer=null;Check(_vk.MapMemory(_device,p.Readback.Memory,0,bytes,0,ref pointer),"GrassDiagnosticRead");try{var data=new ReadOnlySpan<byte>(pointer,checked((int)bytes));return new(MemoryMarshal.Cast<byte,uint>(data[..(int)rootBytes]).ToArray(),MemoryMarshal.Cast<byte,uint>(data.Slice((int)rootBytes,160)).ToArray(),MemoryMarshal.Cast<byte,float>(data[(int)(rootBytes+160)..]).ToArray());}finally{_vk.UnmapMemory(_device,p.Readback.Memory);}
    }
    private void DestroyGrassPopulation()
    {
        if(_grassPopulation is not{} p)return;FreePipeline(p.Placement);FreePipeline(p.Compaction);
        if(p.Pool.Handle!=0){_vk.DestroyDescriptorPool(_device,p.Pool,null);Destroyed();if(p.Set.Handle!=0)Destroyed();}
        if(p.Layout.Handle!=0){_vk.DestroyPipelineLayout(_device,p.Layout,null);Destroyed();}if(p.Descriptor.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,p.Descriptor,null);Destroyed();}
        _grassPopulation=null;
    }
}
