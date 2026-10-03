using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record RenderPipelineShaderPaths(string EffectsCompute,string? NeuralCompute=null);

public sealed unsafe partial class ForwardRenderer
{
    private readonly RenderPipelineSettings? _pipelineSettings;
    private readonly RenderPipelineShaderPaths? _pipelinePaths;
    private DescriptorSetLayout _effectDescriptorLayout;
    private DescriptorPool _effectPool;
    private PipelineLayout _effectLayout;
    private Pipeline _effectPipeline;
    private Pipeline _neuralPipeline;
    private string _effectShaderHash="",_neuralShaderHash="";
    private readonly FsrcnnModel? _neuralModel;
    private NativeBuffer? _neuralWeights;
    private string _neuralRgbSource="tone";
    private NativeImage? _pipelineOutput;
    private NativeBuffer? _pipelineUi,_pipelineReadback;
    private QueryPool _pipelineQueries;
    private readonly Dictionary<string,NativeBuffer> _pipelineBuffers=new(StringComparer.Ordinal);
    private readonly Dictionary<string,DescriptorSet> _effectSets=new(StringComparer.Ordinal);
    private readonly List<EffectStep> _effectSteps=[];
    private CompiledRenderGraph? _pipelineGraph;
    private bool _pipelineFrameAvailable;
    private readonly byte[] _pipelineUiBytes=new byte[512*32];
    private sealed record EffectStep(string Id,string Input,string Output,uint Mode,FsrcnnLayer? Layer=null);
    [StructLayout(LayoutKind.Sequential)]
    private struct EffectParameters
    {
        public uint Width,Height,OutWidth,OutHeight,Mode,UiCount,Pad0,Pad1;
        public float Threshold,Intensity,Exposure,Contrast,Saturation,Pad2,Pad3,Pad4;
    }
    private void CreateRenderPipeline()
    {
        var s=_pipelineSettings!;
        _pipelineOutput=Image((uint)s.OutputWidth,(uint)s.OutputHeight,Format.R8G8B8A8Unorm,ImageUsageFlags.TransferDstBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.ColorBit);
        _pipelineUi=Buffer((ulong)_pipelineUiBytes.Length,BufferUsageFlags.StorageBufferBit);
        _pipelineReadback=Buffer((ulong)s.OutputWidth*(uint)s.OutputHeight*4,BufferUsageFlags.TransferDstBit);
        string last="extracted";AddEffect("extract-pass","dummy",last,0);
        if(s.Bloom){AddEffect("bloom-pass",last,"bloom",1);last="bloom";}
        AddEffect("tone-color-pass",last,"tone",2);last="tone";
        if(s.Fxaa){AddEffect("fxaa-pass",last,"fxaa",3);last="fxaa";}
        if(_neuralModel is null)AddEffect("scale-pass",last,"scaled",4);
        else
        {
            _neuralRgbSource=last;float[] weights=_neuralModel.WeightData();_neuralWeights=Buffer((ulong)weights.Length*4,BufferUsageFlags.StorageBufferBit);Write(_neuralWeights,MemoryMarshal.AsBytes(weights.AsSpan()));
            AddEffect("neural-luma-pass",last,"neural-y",10,1);last="neural-y";
            foreach(var layer in _neuralModel.Layers){string next="neural-conv"+(layer.Index+1);AddEffect(next+"-pass",last,next,11,layer.OutputChannels,layer);last=next;}
            AddEffect("neural-merge-pass",last,"scaled",12);
        }
        AddEffect("ui-pack-pass","scaled","packed",5);
        var bindings=stackalloc DescriptorSetLayoutBinding[5];bindings[0]=new(0,DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);for(uint i=1;i<5;i++)bindings[i]=new(i,DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);
        var layout=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=5,PBindings=bindings};Check(_vk.CreateDescriptorSetLayout(_device,in layout,null,out _effectDescriptorLayout),"CreateEffectDescriptorLayout");Created();
        var range=new PushConstantRange(ShaderStageFlags.ComputeBit,0,(uint)sizeof(EffectParameters));DescriptorSetLayout dsl=_effectDescriptorLayout;var pl=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&dsl,PushConstantRangeCount=1,PPushConstantRanges=&range};Check(_vk.CreatePipelineLayout(_device,in pl,null,out _effectLayout),"CreateEffectLayout");Created();
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[2];sizes[0]=new(DescriptorType.SampledImage,(uint)_effectSteps.Count);sizes[1]=new(DescriptorType.StorageBuffer,(uint)_effectSteps.Count*4);var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=(uint)_effectSteps.Count,PoolSizeCount=2,PPoolSizes=sizes};Check(_vk.CreateDescriptorPool(_device,in pool,null,out _effectPool),"CreateEffectPool");Created();
        DescriptorBufferInfo* buffers=stackalloc DescriptorBufferInfo[4];WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[5];
        foreach(var step in _effectSteps)
        {
            var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=_effectPool,DescriptorSetCount=1,PSetLayouts=&dsl};Check(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateEffectSet");Created();_effectSets.Add(step.Id,set);
            var aux=step.Mode>=10?_neuralWeights!:_pipelineUi;var rgb=_pipelineBuffers[_neuralRgbSource];var image=new DescriptorImageInfo{ImageView=_color.View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};buffers[0]=new(_pipelineBuffers[step.Input].Handle,0,_pipelineBuffers[step.Input].Bytes);buffers[1]=new(_pipelineBuffers[step.Output].Handle,0,_pipelineBuffers[step.Output].Bytes);buffers[2]=new(aux.Handle,0,aux.Bytes);buffers[3]=new(rgb.Handle,0,rgb.Bytes);
            writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&image};for(uint i=1;i<5;i++)writes[i]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=i,DescriptorCount=1,DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&buffers[i-1]};_vk.UpdateDescriptorSets(_device,5,writes,0,null);
        }
        var effectShader=SpirvAsset.Read(_pipelinePaths!.EffectsCompute,5);_effectShaderHash=effectShader.Sha256;_effectPipeline=ComputePipeline(effectShader,_effectLayout);
        if(_neuralModel is not null){var neuralShader=SpirvAsset.Read(_pipelinePaths.NeuralCompute!,5);_neuralShaderHash=neuralShader.Sha256;_neuralPipeline=ComputePipeline(neuralShader,_effectLayout);}
        _pipelineGraph=BuildPipelineGraph();
        if(_timestampBits>0){var qp=new QueryPoolCreateInfo{SType=StructureType.QueryPoolCreateInfo,QueryType=QueryType.Timestamp,QueryCount=(uint)_pipelineGraph.Passes.Length*2};Check(_vk.CreateQueryPool(_device,in qp,null,out _pipelineQueries),"CreatePipelineQueries");Created();}
    }
    private void AddEffect(string id,string input,string output,uint mode,int channels=4,FsrcnnLayer? layer=null)
    {
        var s=_pipelineSettings!;if(!_pipelineBuffers.ContainsKey(input))_pipelineBuffers.Add(input,Buffer(16,BufferUsageFlags.StorageBufferBit));
        bool outputExtent=mode is 4 or 5 or 12;ulong bytes=outputExtent?(ulong)s.OutputWidth*(uint)s.OutputHeight*(uint)channels*4:(ulong)s.RenderWidth*(uint)s.RenderHeight*(uint)channels*4;
        _pipelineBuffers.Add(output,Buffer(bytes,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit));_effectSteps.Add(new(id,input,output,mode,layer));
    }
    private Pipeline ComputePipeline(SpirvAsset asset,PipelineLayout layout)
    {
        ShaderModule module=Module(asset);try{byte* entry=stackalloc byte[]{109,97,105,110,0};var ci=new ComputePipelineCreateInfo{SType=StructureType.ComputePipelineCreateInfo,Layout=layout,BasePipelineIndex=-1,Stage=new(){SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.ComputeBit,Module=module,PName=entry}};Check(_vk.CreateComputePipelines(_device,default,1,in ci,null,out Pipeline pipeline),"CreateEffectPipeline");Created();return pipeline;}finally{_vk.DestroyShaderModule(_device,module,null);Destroyed();}
    }
    private CompiledRenderGraph BuildPipelineGraph()
    {
        var resources=new List<GraphResource>{new("shadow","depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",false,null),new("color","color","RGBA32_SFLOAT",false,null),new("depth","depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",false,null),new("objectId","color","R32_UINT",false,null),new("output","color","RGBA8_UNORM",false,null),new("pipeline-readback","buffer","packed",false,null)};
        resources.Add(new("ui","buffer","float32",true,null){InitialAccess="host-write"});
        if(_neuralModel is not null)resources.Add(new("model-weights","buffer","float32",true,null){InitialAccess="host-write"});
        foreach(var item in _pipelineBuffers.Where(pair=>pair.Key!="dummy"))resources.Add(new(item.Key,"buffer",item.Key=="packed"?"uint32":"float32",false,null));
        var passes=new List<GraphPass>{new("shadow-pass","Directional shadow",[new("shadow","depth-write")],[],"ForwardRenderer.RecordShadow",_shadow.Sha256),new("forward-pass","Linear HDR opaque GGX",[new("shadow","sampled-read"),new("color","color-write"),new("depth","depth-write"),new("objectId","color-write")],["shadow-pass"],"ForwardRenderer.RecordForward",_fragment.Sha256)};
        foreach(var step in _effectSteps){GraphAccess[] accesses=step.Mode==0?[new("color","compute-sampled-read"),new(step.Output,"compute-write")]:step.Mode==5?[new(step.Input,"compute-read"),new("ui","compute-read"),new(step.Output,"compute-write")]:step.Mode==12?[new(step.Input,"compute-read"),new(_neuralRgbSource,"compute-read"),new("model-weights","compute-read"),new(step.Output,"compute-write")]:step.Mode>=10?[new(step.Input,"compute-read"),new("model-weights","compute-read"),new(step.Output,"compute-write")]:[new(step.Input,"compute-read"),new(step.Output,"compute-write")];passes.Add(new(step.Id,step.Id,accesses,[],step.Mode>=10?"ForwardRenderer.DispatchNeural":"ForwardRenderer.DispatchEffect",step.Mode>=10?_neuralShaderHash:_effectShaderHash));}
        passes.Add(new("output-copy-pass","Packed GPU buffer to final texture",[new("packed","transfer-read"),new("output","transfer-write")],[],"ForwardRenderer.CopyPipelineOutput",""));passes.Add(new("readback-pass","Final RGBA8 only",[new("output","transfer-read"),new("pipeline-readback","transfer-write")],[],"ForwardRenderer.CopyPipelineReadback",""));passes.Add(new("host-pass","Completed fence / host",[new("pipeline-readback","host-read")],[],"ForwardRenderer.CapturePipeline",""));return RenderGraphCompiler.Compile(new(resources.ToArray(),passes.ToArray()));
    }
    public PipelineFrameCapture CapturePipeline(ForwardFrameInput input)
    {
        Own();if(_pipelineSettings is null)throw new RenderContractException("PIPELINE_NOT_CONFIGURED");ForwardFrameValidation.Validate(input);Wait();
        if(_meshes.Keys.Concat(input.Scene.Meshes.Select(m=>m.Id)).Distinct(StringComparer.Ordinal).Count()>128||_materials.Keys.Concat(input.Scene.Materials.Select(m=>m.Id)).Distinct(StringComparer.Ordinal).Count()>128)throw new RenderContractException("GPU_CACHE_CAPACITY");
        foreach(var mesh in input.Scene.Meshes)EnsureMesh(mesh);foreach(var material in input.Scene.Materials)EnsureMaterial(material);
        uint shadowSize=input.Profile=="Desktop"?512u:128u;var shadow=_shadows[shadowSize];_prepared.Extract(input.Scene);var instances=new List<ForwardInstance>();var used=new HashSet<uint>();for(int i=0;i<_prepared.VisibleCount;i++){var instance=_prepared.At(i);instances.Add(instance);used.Add(instance.ObjectId);}foreach(var instance in input.Scene.Instances)if(!used.Contains(instance.ObjectId))instances.Add(instance);
        WriteUniform(input,shadowSize);WriteInstances(input.Scene,instances);WritePipelineUi(input.Ui);
        var graph=_pipelineGraph!;int draws=0,instanceDraws=0;var cpu=new double[graph.Passes.Length];_executedBarriers.Clear();Begin();if(_pipelineQueries.Handle!=0)_vk.CmdResetQueryPool(_command,_pipelineQueries,0,(uint)graph.Passes.Length*2);
        for(int i=0;i<graph.Passes.Length;i++)
        {
            var pass=graph.Passes[i];var watch=Stopwatch.StartNew();if(_pipelineQueries.Handle!=0)_vk.CmdWriteTimestamp(_command,PipelineStageFlags.TopOfPipeBit,_pipelineQueries,(uint)i*2);foreach(var barrier in graph.Barriers.Where(b=>b.BeforePass==pass.Id))ApplyPipelineBarrier(barrier,shadow);
            if(pass.Id=="shadow-pass")RecordShadow(input,shadow,instances);else if(pass.Id=="forward-pass")RecordForward(input,shadow,instances,0,ref draws,ref instanceDraws);else if(_effectSets.ContainsKey(pass.Id)){var step=_effectSteps.Single(step=>step.Id==pass.Id);if(step.Mode>=10)DispatchNeural(step);else DispatchEffect(step,(uint)input.Ui.Length);}else if(pass.Id=="output-copy-pass")CopyPipelineOutput();else if(pass.Id=="readback-pass")CopyPipelineReadback();
            if(_pipelineQueries.Handle!=0)_vk.CmdWriteTimestamp(_command,PipelineStageFlags.BottomOfPipeBit,_pipelineQueries,(uint)i*2+1);cpu[i]=watch.Elapsed.TotalMilliseconds;
        }
        Submit();_pipelineFrameAvailable=true;byte[] bytes=ReadPipelineBuffer(_pipelineReadback!,checked(_pipelineSettings.OutputWidth*_pipelineSettings.OutputHeight*4));var timings=PipelineTimings(graph,cpu,out var records);var s=_pipelineSettings;
        var publicGraph=graph with{Resources=graph.Resources.ToArray(),Passes=graph.Passes.Select(pass=>pass with{Accesses=pass.Accesses.ToArray(),After=pass.After.ToArray()}).ToArray(),Barriers=graph.Barriers.ToArray(),Lifetimes=graph.Lifetimes.ToArray()};
        return new(s.RenderWidth,s.RenderHeight,s.OutputWidth,s.OutputHeight,bytes,input.Binding,s,publicGraph,timings,Resources(),"vulkan-gpu-pipeline-readback","Opt-in single-queue HDR/effect pipeline; final Color only. Neural, when selected, uses trained FSRCNN Y with bilinear color-difference reconstruction, not upstream bicubic chroma. Legacy full diagnostic/Console capture contract is separate. No temporal effects, other Targets or physical Present certification."){ExecutedBarriers=_executedBarriers.ToArray(),GpuTimestamps=records,ModelHash=_neuralModel?.WeightSha256};
    }
    private void WritePipelineUi(UiQuad[] ui)
    {
        Span<float> values=MemoryMarshal.Cast<byte,float>(_pipelineUiBytes.AsSpan());for(int i=0;i<ui.Length;i++){int o=i*8;values[o]=ui[i].X;values[o+1]=ui[i].Y;values[o+2]=ui[i].Width;values[o+3]=ui[i].Height;values[o+4]=ui[i].ColorLinear.X;values[o+5]=ui[i].ColorLinear.Y;values[o+6]=ui[i].ColorLinear.Z;values[o+7]=ui[i].ColorLinear.W;}if(ui.Length>0)Write(_pipelineUi!,_pipelineUiBytes.AsSpan(0,ui.Length*32));
    }
    private void DispatchEffect(EffectStep step,uint uiCount)
    {
        var s=_pipelineSettings!;bool output=step.Mode>=4;var p=new EffectParameters{Width=(uint)(step.Mode==5?s.OutputWidth:s.RenderWidth),Height=(uint)(step.Mode==5?s.OutputHeight:s.RenderHeight),OutWidth=(uint)(output?s.OutputWidth:s.RenderWidth),OutHeight=(uint)(output?s.OutputHeight:s.RenderHeight),Mode=step.Mode,UiCount=uiCount,Threshold=s.BloomThreshold,Intensity=s.BloomIntensity,Exposure=s.Exposure,Contrast=s.Contrast,Saturation=s.Saturation};DescriptorSet set=_effectSets[step.Id];_vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,_effectPipeline);_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,_effectLayout,0,1,in set,0,null);_vk.CmdPushConstants(_command,_effectLayout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(EffectParameters),&p);_vk.CmdDispatch(_command,(p.OutWidth+7)/8,(p.OutHeight+7)/8,1);
    }
    private void CopyPipelineOutput(){var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_pipelineOutput!.Width,_pipelineOutput.Height,1)};_vk.CmdCopyBufferToImage(_command,_pipelineBuffers["packed"].Handle,_pipelineOutput.Handle,ImageLayout.TransferDstOptimal,1,in copy);}
    private void CopyPipelineReadback(){var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_pipelineOutput!.Width,_pipelineOutput.Height,1)};_vk.CmdCopyImageToBuffer(_command,_pipelineOutput.Handle,ImageLayout.TransferSrcOptimal,_pipelineReadback!.Handle,1,in copy);}
    private byte[] ReadPipelineBuffer(NativeBuffer buffer,int length){void* mapped=null;Check(_vk.MapMemory(_device,buffer.Memory,0,(ulong)length,0,ref mapped),"MapPipelineReadback");try{return new ReadOnlySpan<byte>(mapped,length).ToArray();}finally{_vk.UnmapMemory(_device,buffer.Memory);}}
    /// <summary>Explicit, allocating diagnostic export after a capture. Never used by the normal GPU pass chain.</summary>
    public float[] ReadPipelineTensor(string id)
    {
        Own();if(_pipelineGraph is null||id is "dummy" or "packed"||!_pipelineBuffers.TryGetValue(id,out var buffer))throw new RenderContractException("PIPELINE_TENSOR_ID");Wait();if(!_pipelineFrameAvailable)throw new RenderContractException("PIPELINE_NO_FRAME");Begin();var barrier=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.ShaderWriteBit,DstAccessMask=AccessFlags.HostReadBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=buffer.Handle,Size=buffer.Bytes};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.HostBit,0,0,null,1,in barrier,0,null);Submit();return MemoryMarshal.Cast<byte,float>(ReadPipelineBuffer(buffer,checked((int)buffer.Bytes))).ToArray();
    }
    private void ApplyPipelineBarrier(GraphBarrier b,ShadowTarget shadow)
    {
        if(b.ResourceId is "shadow" or "depth" or "objectId"){Apply(b,shadow);return;}
        PipelineStageFlags src=b.SourceStage=="compute"?PipelineStageFlags.ComputeShaderBit:Stage(b.SourceStage),dst=b.DestinationStage=="compute"?PipelineStageFlags.ComputeShaderBit:Stage(b.DestinationStage);AccessFlags sa=b.SourceMask=="shader-write"?AccessFlags.ShaderWriteBit:b.SourceMask=="host-write"?AccessFlags.HostWriteBit:Mask(b.SourceMask),da=b.DestinationMask=="shader-write"?AccessFlags.ShaderWriteBit:Mask(b.DestinationMask);
        if(b.ResourceId is "color" or "output"){var image=b.ResourceId=="color"?_color:_pipelineOutput!;Transition(image,Layout(b.OldLayout),Layout(b.NewLayout),src,dst,sa,da);_executedBarriers.Add(new(b,image.Handle.Handle,0,(uint)src,(uint)dst,(uint)sa,(uint)da,"vkCmdPipelineBarrier-image"));return;}
        NativeBuffer buffer=b.ResourceId=="pipeline-readback"?_pipelineReadback!:b.ResourceId=="ui"?_pipelineUi!:b.ResourceId=="model-weights"?_neuralWeights!:_pipelineBuffers[b.ResourceId];var barrier=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=sa,DstAccessMask=da,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=buffer.Handle,Offset=0,Size=buffer.Bytes};_vk.CmdPipelineBarrier(_command,src,dst,0,0,null,1,in barrier,0,null);_executedBarriers.Add(new(b,0,buffer.Handle.Handle,(uint)src,(uint)dst,(uint)sa,(uint)da,"vkCmdPipelineBarrier-buffer"));
    }
    private ForwardPassTiming[] PipelineTimings(CompiledRenderGraph graph,double[] cpu,out ForwardGpuTimestamp[] records)
    {
        int count=graph.Passes.Length;records=new ForwardGpuTimestamp[count];var result=new ForwardPassTiming[count];ulong* ticks=stackalloc ulong[count*2];int? status=null;if(_pipelineQueries.Handle!=0){var query=_vk.GetQueryPoolResults(_device,_pipelineQueries,0,(uint)count*2,(nuint)(count*16),ticks,8,QueryResultFlags.Result64Bit);if(query==Result.ErrorDeviceLost)Check(query,"PipelineTimestampQuery");status=(int)query;}
        ulong mask=_timestampBits==64?ulong.MaxValue:_timestampBits==0?0:(1UL<<(int)_timestampBits)-1;for(int i=0;i<count;i++){double? ms=status==(int)Result.Success?((ticks[i*2+1]-ticks[i*2])&mask)*_timestampPeriod/1_000_000.0:null;records[i]=new(graph.Passes[i].Id,_pipelineQueries.Handle,(uint)i*2,(uint)i*2+1,status==(int)Result.Success?ticks[i*2]:null,status==(int)Result.Success?ticks[i*2+1]:null,_timestampPeriod,_timestampBits,status);result[i]=new(graph.Passes[i].Id,cpu[i],ms,ms is null?"GPU timestamp unavailable; CPU recording time is separate.":null);}return result;
    }
    private void DestroyRenderPipeline()
    {
        if(_effectPool.Handle!=0){_vk.DestroyDescriptorPool(_device,_effectPool,null);Destroyed();foreach(var set in _effectSets.Values)if(set.Handle!=0)Destroyed();}
        if(_effectPipeline.Handle!=0){_vk.DestroyPipeline(_device,_effectPipeline,null);Destroyed();}if(_effectLayout.Handle!=0){_vk.DestroyPipelineLayout(_device,_effectLayout,null);Destroyed();}if(_effectDescriptorLayout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,_effectDescriptorLayout,null);Destroyed();}if(_pipelineQueries.Handle!=0){_vk.DestroyQueryPool(_device,_pipelineQueries,null);Destroyed();}
        if(_neuralPipeline.Handle!=0){_vk.DestroyPipeline(_device,_neuralPipeline,null);Destroyed();}
    }
}
