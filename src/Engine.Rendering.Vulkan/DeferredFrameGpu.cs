using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record PreparedDeferredFrame(GBufferTarget GeometryTarget,PreparedGBufferDraw Geometry,
        GBufferLightingTarget LightingTarget,PreparedGBufferLighting Lighting,
        GBufferLightingTarget? GuidesTarget,PreparedGBufferLighting? Guides,
        (GBufferLightingTarget Target,PreparedGBufferLighting Prepared)[] Outputs, PreparedDeferredLayer[] Layers)
    {public int DrawCalls{get;set;}}

    private void CreateDeferredSourceFrame()
    {
        // Source and Post have different frame options (including shadow extent). They may
        // share instance order, but never a host-overwritten Uniform within one Submit.
        _deferredSourceUniform=Buffer(208,BufferUsageFlags.UniformBufferBit);
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[3];
        sizes[0]=new(DescriptorType.UniformBuffer,1);sizes[1]=new(DescriptorType.SampledImage,1);sizes[2]=new(DescriptorType.Sampler,1);
        var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=3,PPoolSizes=sizes};
        Check(CreateBudgetDescriptorPool(_device,in pool,null,out _deferredSourceFramePool),"CreateDeferredSourceFramePool");Created();
        DescriptorSetLayout layout=_frameLayout;
        var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=_deferredSourceFramePool,DescriptorSetCount=1,PSetLayouts=&layout};
        Check(_vk.AllocateDescriptorSets(_device,in allocate,out _deferredSourceFrameSet),"AllocateDeferredSourceFrameSet");Created();
        var uniform=new DescriptorBufferInfo(_deferredSourceUniform.Handle,0,208);
        DescriptorImageInfo* images=stackalloc DescriptorImageInfo[2];
        images[0]=new(){ImageView=_shadows[128].Image.View,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal};images[1]=new(){Sampler=_sampler};
        WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[3];
        writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=_deferredSourceFrameSet,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.UniformBuffer,PBufferInfo=&uniform};
        writes[1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=_deferredSourceFrameSet,DstBinding=1,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[0]};
        writes[2]=new(){SType=StructureType.WriteDescriptorSet,DstSet=_deferredSourceFrameSet,DstBinding=2,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&images[1]};
        _vk.UpdateDescriptorSets(_device,3,writes,0,null);
    }
    private void DestroyDeferredSourceFrame()
    {
        if(_deferredSourceFramePool.Handle!=0)
        {
            _vk.DestroyDescriptorPool(_device,_deferredSourceFramePool,null);Destroyed();_deferredSourceFramePool=default;
            if(_deferredSourceFrameSet.Handle!=0){Destroyed();_deferredSourceFrameSet=default;}
        }
        // The constructor-owned Buffer is reclaimed by the common terminal buffer ledger.
        _deferredSourceUniform=null;
    }
    private PreparedDeferredFrame PrepareDeferredFrame(ForwardFrameInput input,PreparedFrameAssets? assets)
    {
        _deferredGpuStageTimings=[];
        var owned=assets is null?CopyInput(input):input;if(assets is null)_cpuFrameIsolations++;
        ProfileMark("deferred-geometry-isolation");
        var geometryTarget=GBuffer(_deferredGeometry!);var geometry=PrepareGBufferDraw(geometryTarget,owned,assets);
        Write(_deferredSourceUniform!,geometry.Uniform);
        geometry=geometry with{FrameSet=_deferredSourceFrameSet};
        var lightingTarget=GBufferLighting(_deferredLighting!);
        var lighting=PrepareGBufferLighting(lightingTarget,geometry.Input,geometry.Uniform,preparedGeometry:assets is null?null:geometry);
        var guidesTarget=_deferredGuides is null?null:GBufferLighting(_deferredGuides);
        var guides=guidesTarget is null?null:PrepareGBufferLighting(guidesTarget,geometry.Input,geometry.Uniform,preparedGeometry:assets is null?null:geometry);
        var outputs=new (GBufferLightingTarget Target,PreparedGBufferLighting Prepared)[_deferredOutputs.Count];int index=0;
        foreach(var producer in _deferredOutputs.Values)
        {
            var target=GBufferLighting(producer);
            outputs[index++]=(target,PrepareGBufferLighting(target,geometry.Input,geometry.Uniform,preparedGeometry:assets is null?null:geometry));
        }
        return new(geometryTarget,geometry,lightingTarget,lighting,guidesTarget,guides,outputs,PrepareDeferredLayers(geometry));
    }
    private void RecordDeferredFrameSource(PreparedDeferredFrame prepared)
    {
        var uploaded=new MemoryBarrier{SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.HostWriteBit,DstAccessMask=AccessFlags.UniformReadBit|AccessFlags.VertexAttributeReadBit|(_grassPopulationActive?AccessFlags.ShaderReadBit:0)};
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.HostBit,PipelineStageFlags.VertexInputBit|PipelineStageFlags.VertexShaderBit|PipelineStageFlags.FragmentShaderBit|(_grassPopulationActive?PipelineStageFlags.ComputeShaderBit:0),0,1,in uploaded,0,null,0,null);
        prepared.DrawCalls=RecordGBufferDraw(prepared.GeometryTarget,prepared.Geometry);
        RecordGBufferLighting(prepared.LightingTarget,prepared.Lighting);
        if(prepared.Guides is not null)RecordGBufferLighting(prepared.GuidesTarget!,prepared.Guides);
        foreach(var output in prepared.Outputs)RecordGBufferLighting(output.Target,output.Prepared);
        RecordDeferredLayers(prepared.Layers);
        ProfileMark("deferred-frame-source-record");
    }
    private void CompleteDeferredFrameSource(PreparedDeferredFrame prepared)
    {
        // Called only after the common Source/Post/copy owner Fence. Source metadata,
        // every output and QueryPool now refer to the same completed GPU generation.
        CompleteGBufferDraw(prepared.GeometryTarget,prepared.Geometry,prepared.DrawCalls);
        CompleteGBufferLighting(prepared.LightingTarget,prepared.Lighting);
        if(prepared.GuidesTarget is not null)CompleteGBufferLighting(prepared.GuidesTarget,prepared.Guides!);
        foreach(var output in prepared.Outputs)CompleteGBufferLighting(output.Target,output.Prepared);
        CompleteDeferredLayers(prepared.Layers);
        if(_gpuProfileActive)
        {
            var timings=new List<DeferredGpuStageTiming>(prepared.GeometryTarget.GpuTimings);
            timings.AddRange(prepared.LightingTarget.GpuTimings);
            if(prepared.GuidesTarget is not null)timings.AddRange(prepared.GuidesTarget.GpuTimings);
            foreach(var output in prepared.Outputs)timings.AddRange(output.Target.GpuTimings);
            foreach(var layer in prepared.Layers){timings.AddRange(layer.GeometryTarget.GpuTimings);timings.AddRange(layer.LightingTarget.GpuTimings);}
            ulong? previousEnd=null;
            for(int i=0;i<timings.Count;i++)
            {
                var stamp=timings[i].Timestamp;
                if(stamp.QueryResult==0&&stamp.StartTicks is {} start&&stamp.EndTicks is {} end&&stamp.ValidBits>0)
                {
                    ulong mask=stamp.ValidBits==64?ulong.MaxValue:(1UL<<(int)stamp.ValidBits)-1;
                    timings[i]=timings[i] with{Milliseconds=((end-(previousEnd??start))&mask)*stamp.PeriodNanoseconds/1_000_000.0};previousEnd=end;
                }
                else previousEnd=null;
            }
            _deferredGpuStageTimings=timings.ToArray();
        }
        var geometry=prepared.Geometry.Graph;var lighting=prepared.Lighting.Graph;var guides=prepared.Guides?.Graph;
        var outputs=prepared.Outputs.Select(o=>o.Prepared.Graph).ToArray();
        var layers=prepared.Layers.SelectMany(layer=>new[]{layer.Geometry.Graph,layer.Lighting.Graph}).ToArray();
        bool outputsChanged=outputs.Length!=_deferredOutputGraphs.Length;
        if(!outputsChanged)for(int i=0;i<outputs.Length;i++)if(!ReferenceEquals(outputs[i],_deferredOutputGraphs[i])){outputsChanged=true;break;}
        bool layersChanged=layers.Length!=_deferredLayerGraphs.Length;
        if(!layersChanged)for(int i=0;i<layers.Length;i++)if(!ReferenceEquals(layers[i],_deferredLayerGraphs[i])){layersChanged=true;break;}
        if(!ReferenceEquals(_deferredGeometryGraph,geometry)||!ReferenceEquals(_deferredLightingGraph,lighting)||!ReferenceEquals(_deferredGuidesGraph,guides)||outputsChanged||layersChanged)
        {
            var graphs=new List<CompiledRenderGraph>{geometry,lighting};if(guides is not null)graphs.Add(guides);graphs.AddRange(outputs);graphs.AddRange(layers);
            _deferredCompletedGraph=MergeDeferredGraph(graphs.Select(g=>AddMaterialSourceGraphInputs(AddGeometrySourceGraphInputs(g))).ToArray());
            _deferredGeometryGraph=geometry;_deferredLightingGraph=lighting;_deferredGuidesGraph=guides;_deferredOutputGraphs=outputs;_deferredLayerGraphs=layers;
        }
    }
    private void PartitionFusedPostGpuTimings()
    {
        if(!FusedDeferredFrame||_deferredGpuStageTimings.Length==0||_gpuProfilePasses.Length==0||_gpuProfileTimestamps.Length==0)return;
        // Top-of-pipe for Post may run ahead of Source completion within one command.
        // Use successive bottom-of-pipe ends to partition one interval without double counting.
        int firstPost=Array.FindIndex(_gpuProfileTimestamps,t=>!IsSourcePrepass(t.PassId));
        if(firstPost<0)return;
        // Pre-source Compute is profiled in the Post pool. Its final completion anchors
        // Source, and Source completion anchors the first actual Post pass. Keep the raw
        // timestamps unchanged; otherwise Source would be counted in both pools.
        if(firstPost>0)
        {
            var before=_gpuProfileTimestamps[firstPost-1];var first=_deferredGpuStageTimings[0];
            var sourceMs=Delta(before,first.Timestamp);
            _deferredGpuStageTimings[0]=first with{Milliseconds=sourceMs,UnavailableReason=sourceMs is null?"GPU pre-source boundary timestamp unavailable":null};
        }
        var source=_deferredGpuStageTimings[^1].Timestamp;var post=_gpuProfileTimestamps[firstPost];
        var postMs=Delta(source,post);
        _gpuProfilePasses[firstPost]=_gpuProfilePasses[firstPost] with{GpuMilliseconds=postMs,GpuUnavailableReason=postMs is null?"GPU source boundary timestamp unavailable":null};
        static double? Delta(ForwardGpuTimestamp source,ForwardGpuTimestamp post)
        {
        if(source.QueryResult==0&&post.QueryResult==0&&source.EndTicks is {} start&&post.EndTicks is {} end
            &&source.ValidBits>0&&source.ValidBits==post.ValidBits&&source.PeriodNanoseconds==post.PeriodNanoseconds)
        {
            ulong mask=source.ValidBits==64?ulong.MaxValue:(1UL<<(int)source.ValidBits)-1;
            return ((end-start)&mask)*source.PeriodNanoseconds/1_000_000.0;
        }
        return null;
        }
    }
}
