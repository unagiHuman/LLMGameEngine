#if SHADER_DEVELOPMENT_WORKER
using System.Numerics;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

internal sealed record DevelopmentColorShapeStageObservation(bool Applied,string[] Resources,string[] RecreatedResources,string[] Histories,int DescriptorSets,int CheckedHistoryBuffers,string[] ValidatedResources,string[] ReplayedPasses,
    ulong LogicalBytes,long HostMappedBytes,double PreparationMilliseconds,double ValidationMilliseconds,double CommitMilliseconds,ForwardNativeResources Before,ForwardNativeResources After);

public sealed unsafe partial class ForwardRenderer
{
    // The public replacement entry is still separate; commit is exercised here on
    // the GPU owner after the complete private replay and finite validation.
    internal DevelopmentColorShapeStageObservation InspectPrivateColorShapeStaging(ColorPipelinePlan candidate,bool failAfterFirstAllocation=false,string? finiteShader=null,bool commit=false,Pipeline preparedPipeline=default)
    {
        Own();long began=Stopwatch.GetTimestamp();var current=_pipelinePaths?.ColorPipeline??throw new RenderContractException("COLOR_SHADER_REPLACEMENT_PLAN_REQUIRED");
        var inventory=DevelopmentColorShapeAnalysis.Inspect(current,candidate,(int)_renderWidth,(int)_renderHeight);
        if(!_pipelineFrameAvailable)throw new RenderContractException("COLOR_SHADER_REPLACEMENT_FRAME_REQUIRED");
        if(_gpuFrames.Count!=0||_recordingGpuFrame is not null||IsDeferred||_usesMotion||UsesTransparentTemporal
            ||candidate.UsesComputeReuse||candidate.UsesComputeGeometry||candidate.UsesMaterialFields||candidate.UsesGenericShadows||candidate.UsesForwardShadows||candidate.UsesCubes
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
        var upload=new Dictionary<string,NativeBuffer>(StringComparer.Ordinal);DescriptorPool pool=default,finitePool=default;Pipeline newPipeline=default;
        int sets=0,finiteSetCount=0,checkedHistories=0;ulong bytesStaged=0;string[] validated=[],recreated=[],replayed=[];bool applied=false;
        long mappedBytes=0;double preparationMs=0,validationMs=0,commitMs=0;
        var permanentSets=new Dictionary<string,DescriptorSet>(StringComparer.Ordinal);DescriptorSet[] nextFiniteSets=[];
        var installedBuffers=new HashSet<NativeBuffer>();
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
                    var seed=ShapeCandidateBuffer(16,BufferUsageFlags.TransferSrcBit);initialValue[0]=h.Initial;ShapeCandidateWrite(seed,MemoryMarshal.AsBytes(initialValue));mappedBytes+=16;upload.Add(h.Id,seed);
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
                var data=MemoryMarshal.AsBytes(entry.Value.AsSpan());var buffer=ShapeCandidateBuffer((ulong)data.Length,BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit);
                ShapeCandidateWrite(buffer,data);mappedBytes+=data.Length;buffers.Add(entry.Key,buffer);bytesStaged=checked(bytesStaged+(ulong)data.Length);
            }
            recreated=buffers.Keys.Order(StringComparer.Ordinal).ToArray();replayed=OutputPackProofSteps(steps).Where(s=>s.Mode!=0).Select(s=>s.Id).ToArray();
            uint dispatchCount=checked((uint)steps.Count(s=>s.Mode is not(7 or 9 or 15)));
            uint images=0,extraBuffers=0;
            foreach(var sample in steps.Where(s=>s.Custom?.Shader is not null).SelectMany(s=>s.Custom!.Samples.Values))
                if(RenderSurfaceSampling.IsStorageSample(sample.Kind))extraBuffers++;else images++;
            uint samplers = checked((uint)steps.Where(s => s.Mode is not (7 or 9 or 15))
                .Sum(s => s.Custom?.Shader is { } shader ? ColorSamplerCount(shader.Program) : 0));
            uint combined = ColorCombinedSamplerCount(steps.Where(p => p.Mode is not (7 or 9 or 15)));
            var sizes=stackalloc DescriptorPoolSize[4];
            uint poolSizeCount = PopulateColorPoolSizes(sizes, checked(dispatchCount + images),
                checked(dispatchCount * 4 + extraBuffers - combined), samplers, combined);
            var poolInfo=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=dispatchCount,
                PoolSizeCount=poolSizeCount,PPoolSizes=sizes};
            var poolResult=CreateBudgetDescriptorPool(_device,in poolInfo,null,out var createdPool);
            CandidateCheck(poolResult,"CreateShapeStagingPool");pool=createdPool;Created();
            NativeBuffer Source(string id)=>buffers.GetValueOrDefault(id)??_pipelineBuffers[id];
            foreach(var step in steps.Where(s=>s.Mode is not(7 or 9 or 15)))
            {
                var layout=_colorDescriptorLayouts.GetValueOrDefault(step.Id,_effectDescriptorLayout);
                var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=pool,DescriptorSetCount=1,PSetLayouts=&layout};
                CandidateCheck(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateShapeStagingSet");Created();sets++;permanentSets.Add(step.Id,set);
                bool custom=step.Custom?.Shader is not null;
                var aux=custom?Source(ColorUniformId(step.Id)):_pipelineUi!;
                var secondary=Source(step.Id==FusedOutputPackPass?"scaled":
                    custom?step.Custom!.AuxiliaryInput??step.Input:_neuralRgbSource);
                WriteReplacementColorDescriptors(set,Source(step.Input),Source(step.Output),aux,secondary,custom && !UsesSceneImage(step));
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
                    byte[] data=ShapeCandidateRead(readback,checked((int)source.Bytes));mappedBytes=checked(mappedBytes+(long)source.Bytes);
                    for(int offset=0;offset<data.Length;offset+=16)
                        if(!data.AsSpan(offset,16).SequenceEqual(expected))throw new RenderContractException("COLOR_SHADER_SHAPE_HISTORY_INITIALIZATION");
                    checkedHistories++;
                }
            }
            preparationMs=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            if(finiteShader is not null)
            {
                long validateStarted=Stopwatch.GetTimestamp();
                validated=ValidatePrivateShapeReplay(candidate,inventory,steps,buffers,finiteShader,preparedPipeline);
                validationMs=Stopwatch.GetElapsedTime(validateStarted).TotalMilliseconds;mappedBytes+=checked((long)FiniteValidationFlagBytes);
            }
            if(commit)
            {
                long commitStarted=Stopwatch.GetTimestamp();
                if(finiteShader is null)throw new RenderContractException("COLOR_SHADER_REPLACEMENT_FINITE_VALIDATOR_REQUIRED");
                string[] ids=FiniteOutputIds();
                if(!_finiteValidationOutputs.SequenceEqual(ids,StringComparer.Ordinal))throw new RenderContractException("PIPELINE_FINITE_VALIDATION_CONFIGURATION_CHANGED");
                var size=new DescriptorPoolSize(DescriptorType.StorageBuffer,checked((uint)ids.Length*2));
                var finiteInfo=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=(uint)ids.Length,PoolSizeCount=1,PPoolSizes=&size};
                var finiteStatus=CreateBudgetDescriptorPool(_device,in finiteInfo,null,out var madeFinite);CandidateCheck(finiteStatus,"CreateShapeCommittedFinitePool");finitePool=madeFinite;Created();
                nextFiniteSets=new DescriptorSet[ids.Length];
                for(int i=0;i<ids.Length;i++)
                {
                    var layout=_finiteValidationDescriptorLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=finitePool,DescriptorSetCount=1,PSetLayouts=&layout};
                    CandidateCheck(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateShapeCommittedFiniteSet");Created();finiteSetCount++;nextFiniteSets[i]=set;
                    WriteReplacementFiniteDescriptors(set,buffers.GetValueOrDefault(ids[i])??_pipelineBuffers[ids[i]],_finiteValidationFlag!);
                }
                var changed=candidate.Passes.Single(p=>p.Id==inventory.PassId);var asset=changed.Shader!.Asset();ValidateModuleWorkgroup(asset);
                if(preparedPipeline.Handle!=0)newPipeline=preparedPipeline;
                else {var created=CreateBackgroundColorPipeline(asset,_colorLayouts.GetValueOrDefault(inventory.PassId,_effectLayout));
                    newPipeline=created.Pipeline;CandidateCheck(created.Status,created.Operation);}
                CompiledRenderGraph? Graph(CompiledRenderGraph? graph)=>graph is null?null:graph with{Passes=graph.Passes.Select(p=>p.Id==inventory.PassId?p with{ShaderSha256=changed.Shader.Manifest.BinarySha256}:p).ToArray()};
                var normalGraph=Graph(_pipelineGraph);var diagnosticGraph=Graph(_pipelineDiagnosticGraph);var gpuGraph=Graph(_pipelineGpuGraph);
                var nextPaths=_pipelinePaths! with{ColorPipeline=candidate};
                if(permanentSets.Count!=_effectSets.Count||permanentSets.Keys.Any(id=>!_effectSets.ContainsKey(id))
                    ||buffers.Keys.Any(id=>!_pipelineBuffers.ContainsKey(id)))throw new RenderContractException("COLOR_SHADER_SHAPE_COMMIT_STRUCTURE");
                var oldBindings=buffers.ToDictionary(p=>p.Key,p=>_pipelineBuffers[p.Key],StringComparer.Ordinal);
                var oldBuffers=oldBindings.Values.Distinct().ToArray();
                foreach(var buffer in buffers.Values)installedBuffers.Add(buffer);
                var previousPool=_effectPool;int previousSets=_effectSets.Count;
                var previousEffectSets=_effectSets.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
                var previousFinitePool=_finiteValidationPool;var previousFiniteSetArray=_finiteValidationSets;int previousFiniteSets=previousFiniteSetArray.Length;
                var previousPipeline=_colorPipelines[inventory.PassId];
                var previousSteps=_effectSteps.ToArray();var previousPaths=_pipelinePaths;var previousGraph=_pipelineGraph;
                var previousDiagnosticGraph=_pipelineDiagnosticGraph;var previousGpuGraph=_pipelineGpuGraph;
                var previousHistories=candidate.Histories.Select(h=>(h.Id,Definition:_colorHistories[h.Id],Receipt:_historyReceipts[h.Id],
                    Valid:_historyReceipts[h.Id].Valid,Frames:_historyReceipts[h.Id].Frames,Generation:_historyReceipts[h.Id].Generation,
                    Reason:_historyReceipts[h.Id].Reason,Completed:_completedHistoryBuffers[h.Id])).ToArray();
                bool previousHistoryValid=_historyValid;long previousHistoryFrames=_historyFrames,previousHistoryGeneration=_historyGeneration;
                string previousHistoryReason=_historyResetReason;
                Wait(); // No accepted handle is changed before the completed frame fence.
                try
                {
                    foreach(var item in buffers)_pipelineBuffers[item.Key]=item.Value;
                    foreach(var item in permanentSets)_effectSets[item.Key]=item.Value;
                    _effectPool=pool;_finiteValidationPool=finitePool;_finiteValidationSets=nextFiniteSets;
                    for(int i=0;i<steps.Length;i++)_effectSteps[i]=steps[i];
                    _colorPipelines[inventory.PassId]=newPipeline;
                    _pipelinePaths=nextPaths;_pipelineGraph=normalGraph;_pipelineDiagnosticGraph=diagnosticGraph;_pipelineGpuGraph=gpuGraph;
                    foreach(var h in candidate.Histories)
                    {
                        _colorHistories[h.Id]=h;var receipt=_historyReceipts[h.Id];receipt.Valid=false;receipt.Frames=0;receipt.Generation++;receipt.Reason="shape-change";
                        _completedHistoryBuffers[h.Id]=(_pipelineBuffers[h.Resource],_pipelineBuffers[h.NextResource]);
                    }
                    if(candidate.Histories.Count>0){_historyValid=false;_historyFrames=0;_historyGeneration++;_historyResetReason="shape-change";}
                }
                catch
                {
                    foreach(var item in oldBindings)_pipelineBuffers[item.Key]=item.Value;
                    foreach(var item in previousEffectSets)_effectSets[item.Key]=item.Value;
                    _effectPool=previousPool;_finiteValidationPool=previousFinitePool;_finiteValidationSets=previousFiniteSetArray;
                    for(int i=0;i<previousSteps.Length;i++)_effectSteps[i]=previousSteps[i];
                    _colorPipelines[inventory.PassId]=previousPipeline;_pipelinePaths=previousPaths;
                    _pipelineGraph=previousGraph;_pipelineDiagnosticGraph=previousDiagnosticGraph;_pipelineGpuGraph=previousGpuGraph;
                    foreach(var h in previousHistories){_colorHistories[h.Id]=h.Definition;h.Receipt.Valid=h.Valid;h.Receipt.Frames=h.Frames;h.Receipt.Generation=h.Generation;h.Receipt.Reason=h.Reason;_completedHistoryBuffers[h.Id]=h.Completed;}
                    _historyValid=previousHistoryValid;_historyFrames=previousHistoryFrames;_historyGeneration=previousHistoryGeneration;_historyResetReason=previousHistoryReason;
                    throw;
                }
                applied=true;pool=default;finitePool=default;newPipeline=default;
                ClearScheduledTemporal();ResetTransparentCamera();_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;
                _lastFiniteValidation=null;_pipelineTensorReadbackObservation=null;_directionalShadowComposition=null;
                if(previousPool.Handle!=0){_vk.DestroyDescriptorPool(_device,previousPool,null);Destroyed();for(int i=0;i<previousSets;i++)Destroyed();}
                if(previousFinitePool.Handle!=0){_vk.DestroyDescriptorPool(_device,previousFinitePool,null);Destroyed();for(int i=0;i<previousFiniteSets;i++)Destroyed();}
                FreePipeline(previousPipeline);foreach(var old in oldBuffers)Free(old);commitMs=Stopwatch.GetElapsedTime(commitStarted).TotalMilliseconds;
            }
        }
        finally
        {
            if(!_poisoned)
            {
                if(pool.Handle!=0){_vk.DestroyDescriptorPool(_device,pool,null);Destroyed();for(int i=0;i<sets;i++)Destroyed();}
                if(finitePool.Handle!=0){_vk.DestroyDescriptorPool(_device,finitePool,null);Destroyed();for(int i=0;i<finiteSetCount;i++)Destroyed();}
                if(newPipeline.Handle!=0&&newPipeline.Handle!=preparedPipeline.Handle)FreePipeline(newPipeline);
                foreach(var buffer in _buffers.Where(b=>!original.Contains(b)&&(!applied||!installedBuffers.Contains(b))).ToArray())Free(buffer);
            }
        }
        return new(applied,inventory.RecreatedBuffers,recreated,inventory.ResetHistories,sets,checkedHistories,validated,replayed,bytesStaged,mappedBytes,preparationMs,validationMs,commitMs,before,Resources());
    }

    private string[] ValidatePrivateShapeReplay(ColorPipelinePlan candidate,DevelopmentColorShapeInventory inventory,
        EffectStep[] steps,Dictionary<string,NativeBuffer> staged,string validator,Pipeline preparedPipeline)
    {
        if(_finiteValidationPipeline.Handle==0||_finiteValidationDescriptorLayout.Handle==0)
            throw new RenderContractException("COLOR_SHADER_REPLACEMENT_FINITE_VALIDATOR_REQUIRED");
        var finiteAsset=SpirvAsset.Read(validator,5);ValidateFiniteValidationMetadata(finiteAsset);
        if(finiteAsset.Sha256!=_finiteValidationShaderHash)throw new RenderContractException("COLOR_SHADER_REPLACEMENT_FINITE_VALIDATOR_CHANGED");
        if(steps.Any(s=>s.Mode is not(0 or 1 or 2 or 3 or 4 or 5 or 6 or 7)))throw new RenderContractException("COLOR_SHADER_SHAPE_REPLAY_UNSUPPORTED");
        var replay=OutputPackProofSteps(steps).Where(s=>s.Mode!=0).ToArray();
        if(replay.Length>8)throw new RenderContractException("COLOR_SHADER_REPLACEMENT_DOWNSTREAM_UNSUPPORTED");
        var scratch=new Dictionary<string,NativeBuffer>(staged,StringComparer.Ordinal);
        ulong scratchBytes=FiniteValidationFlagBytes*2;
        var replayOutputs=replay.Select(s=>s.Output).ToHashSet(StringComparer.Ordinal);
        foreach(var item in staged.Where(p=>!replayOutputs.Contains(p.Key)))scratchBytes=checked(scratchBytes+item.Value.Bytes);
        foreach(var step in replay)
        {
            var definition=candidate.Buffers.FirstOrDefault(b=>b.Resource==step.Output);
            ulong bytes;
            if(definition is null)bytes=_pipelineBuffers[step.Output].Bytes;
            else{var extent=definition.Extent.Resolve((int)_renderWidth,(int)_renderHeight);bytes=checked((ulong)extent.Width*(uint)extent.Height*(uint)definition.Format*4);}
            scratchBytes=checked(scratchBytes+bytes);
            if(scratchBytes>256UL*1024*1024)throw new RenderContractException("COLOR_SHADER_REPLACEMENT_SCRATCH_BUDGET");
            // A changed persistent output already has private storage. Other outputs
            // are scratch, so no accepted output is written during proof.
            if(!scratch.ContainsKey(step.Output))scratch.Add(step.Output,ShapeCandidateBuffer(bytes,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit|BufferUsageFlags.TransferDstBit,BufferMemoryRole.GpuStorage));
        }
        NativeBuffer Source(string id)=>scratch.GetValueOrDefault(id)??_pipelineBuffers[id];
        string[] ids=FiniteOutputIds().Concat(replay.Where(s=>s.Mode!=5).Select(s=>s.Output)).Distinct(StringComparer.Ordinal).ToArray();
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);
        foreach(string id in ids)if(!_pipelineBuffers.ContainsKey(id)||Source(id).Bytes==0||Source(id).Bytes%4!=0||Source(id).Bytes/4>uint.MaxValue)
            throw new RenderContractException("COLOR_SHADER_REPLACEMENT_FINITE_LAYOUT_UNSUPPORTED");
        foreach(string id in ids)if(Source(id).Bytes>properties.Limits.MaxStorageBufferRange||
            (Source(id).Bytes/4+FiniteValidationStride-1)/FiniteValidationStride>properties.Limits.MaxComputeWorkGroupCount[0])
            throw new RenderContractException("PIPELINE_FINITE_VALIDATION_DEVICE_LIMIT: resource="+id);
        uint dispatch=checked((uint)replay.Count(s=>s.Mode!=7)),extraImages=0,extraBuffers=0;
        foreach(var sample in replay.Where(s=>s.Custom?.Shader is not null).SelectMany(s=>s.Custom!.Samples.Values))
            if(RenderSurfaceSampling.IsStorageSample(sample.Kind))extraBuffers++;else extraImages++;
        var sizes=stackalloc DescriptorPoolSize[2]{new(DescriptorType.SampledImage,checked(dispatch+extraImages)),
            new(DescriptorType.StorageBuffer,checked(dispatch*4+extraBuffers+(uint)ids.Length*2))};
        var poolInfo=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=checked(dispatch+(uint)ids.Length),PoolSizeCount=2,PPoolSizes=sizes};
        DescriptorPool pool=default;Pipeline pipeline=default;int allocated=0;bool ownsPipeline=false;
        try
        {
            var status=CreateBudgetDescriptorPool(_device,in poolInfo,null,out var made);CandidateCheck(status,"CreateShapeProofPool");pool=made;Created();
            var flag=ShapeCandidateBuffer(FiniteValidationFlagBytes,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit|BufferUsageFlags.TransferDstBit,BufferMemoryRole.GpuStorage);
            var readback=ShapeCandidateBuffer(FiniteValidationFlagBytes,BufferUsageFlags.TransferDstBit);
            var effectSets=new Dictionary<string,DescriptorSet>(StringComparer.Ordinal);
            foreach(var step in replay.Where(s=>s.Mode!=7))
            {
                var layout=_colorDescriptorLayouts.GetValueOrDefault(step.Id,_effectDescriptorLayout);
                var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=pool,DescriptorSetCount=1,PSetLayouts=&layout};
                CandidateCheck(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateShapeProofSet");Created();allocated++;effectSets.Add(step.Id,set);
                bool custom=step.Custom?.Shader is not null;
                WriteReplacementColorDescriptors(set,Source(step.Input),Source(step.Output),custom?Source(ColorUniformId(step.Id)):_pipelineUi!,
                    Source(custom?step.Custom!.AuxiliaryInput??step.Input:_neuralRgbSource),custom);
                if(custom)WriteColorSampleDescriptors(step,set,scratch);
            }
            var finiteSets=new DescriptorSet[ids.Length];
            for(int i=0;i<ids.Length;i++)
            {
                var layout=_finiteValidationDescriptorLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=pool,DescriptorSetCount=1,PSetLayouts=&layout};
                CandidateCheck(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateShapeFiniteSet");Created();allocated++;finiteSets[i]=set;
                WriteReplacementFiniteDescriptors(set,Source(ids[i]),flag);
            }
            var changed=candidate.Passes.Single(p=>p.Id==inventory.PassId);var asset=changed.Shader!.Asset();ValidateModuleWorkgroup(asset);
            if(preparedPipeline.Handle!=0)pipeline=preparedPipeline;
            else{var compiled=CreateBackgroundColorPipeline(asset,_colorLayouts.GetValueOrDefault(inventory.PassId,_effectLayout));
                pipeline=compiled.Pipeline;ownsPipeline=true;CandidateCheck(compiled.Status,compiled.Operation);}
            Wait();Begin();
            foreach(var metadata in staged.Where(p=>_colorUniformIds.Contains(p.Key)))
                FiniteValidationBarrier(metadata.Value,PipelineStageFlags.HostBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.HostWriteBit,AccessFlags.ShaderReadBit);
            foreach(var step in replay)
            {
                var target=Source(step.Output);_vk.CmdFillBuffer(_command,target.Handle,0,target.Bytes,step.Mode==5?0u:0x7fc00000u);
                FiniteValidationBarrier(target,PipelineStageFlags.TransferBit,PipelineStageFlags.AllCommandsBit,AccessFlags.TransferWriteBit,AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit);
            }
            foreach(var step in replay)
            {
                var input=Source(step.Input);var output=Source(step.Output);
                if(step.Mode==7)
                {
                    if(input.Bytes!=output.Bytes)throw new RenderContractException("RENDER_BUFFER_COPY_EXTENT");
                    FiniteValidationBarrier(input,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,AccessFlags.TransferReadBit);
                    var copy=new BufferCopy(0,0,input.Bytes);_vk.CmdCopyBuffer(_command,input.Handle,output.Handle,1,in copy);continue;
                }
                bool custom=step.Custom?.Shader is not null;
                var aux=custom?Source(ColorUniformId(step.Id)):_pipelineUi!;
                var secondary=Source(custom?step.Custom!.AuxiliaryInput??step.Input:_neuralRgbSource);
                foreach(var source in new[]{input,aux,secondary}.Distinct())FiniteValidationBarrier(source,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ComputeShaderBit,
                    AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,AccessFlags.ShaderReadBit);
                if(custom&&step.Custom!.Samples.Count>0)
                {
                    var barrier=new MemoryBarrier{SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.MemoryWriteBit,DstAccessMask=AccessFlags.ShaderReadBit};
                    _vk.CmdPipelineBarrier(_command,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ComputeShaderBit,0,1,in barrier,0,null,0,null);
                }
                var settings=_pipelineSettings!;var definition=candidate.Buffers.FirstOrDefault(b=>b.Resource==step.Output);
                var extent=definition?.Extent.Resolve(settings.RenderWidth,settings.RenderHeight)??(step.Mode is 4 or 5?(settings.OutputWidth,settings.OutputHeight):(settings.RenderWidth,settings.RenderHeight));
                var parameters=new EffectParameters{Width=(uint)(step.Mode==5?settings.OutputWidth:settings.RenderWidth),Height=(uint)(step.Mode==5?settings.OutputHeight:settings.RenderHeight),
                    OutWidth=(uint)extent.Item1,OutHeight=(uint)extent.Item2,Mode=step.Mode,UiCount=_pipelineUiCount,
                    Pad0=step.Custom?.Kind=="compute"&&ComputeShaderAuthoring.UsesPackedBuffers(step.Custom.Shader!.Manifest.BindingAbi)?(uint)definition!.Format:0,
                    Threshold=settings.BloomThreshold,Intensity=settings.BloomIntensity,Exposure=settings.Exposure,Contrast=settings.Contrast,Saturation=settings.Saturation};
                var layout=custom?_colorLayouts.GetValueOrDefault(step.Id,_effectLayout):_effectLayout;var set=effectSets[step.Id];
                _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,step.Id==inventory.PassId?pipeline:custom?_colorPipelines[step.Id]:step.Mode==2&&_authoredPostPipeline.Handle!=0?_authoredPostPipeline:_effectPipeline);
                _vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,layout,0,1,in set,0,null);
                if (step.Custom?.Shader?.HasDisplayImage == true) BindDisplayImage(layout, null);
                _vk.CmdPushConstants(_command,layout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(EffectParameters),&parameters);
                BudgetDispatch(_command,(parameters.OutWidth+7)/8,(parameters.OutHeight+7)/8,1);
            }
            _vk.CmdFillBuffer(_command,flag.Handle,4,12,uint.MaxValue);_vk.CmdFillBuffer(_command,flag.Handle,0,4,0);
            FiniteValidationBarrier(flag,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit);
            _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,_finiteValidationPipeline);
            for(int i=0;i<ids.Length;i++)
            {
                var source=Source(ids[i]);FiniteValidationBarrier(source,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,AccessFlags.ShaderReadBit);
                if(i>0)FiniteValidationBarrier(flag,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.ShaderWriteBit,AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit);
                var set=finiteSets[i];_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,_finiteValidationLayout,0,1,in set,0,null);
                var p=new FiniteValidationParameters{Count=checked((uint)(source.Bytes/4)),CountStride=FiniteValidationStride,ResourceIndex=(uint)i};
                _vk.CmdPushConstants(_command,_finiteValidationLayout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(FiniteValidationParameters),&p);
                BudgetDispatch(_command,(uint)(((ulong)p.Count+FiniteValidationStride-1)/FiniteValidationStride),1,1);
            }
            FiniteValidationBarrier(flag,PipelineStageFlags.TransferBit|PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.TransferBit,AccessFlags.TransferWriteBit|AccessFlags.ShaderWriteBit,AccessFlags.TransferReadBit);
            var resultCopy=new BufferCopy(0,0,FiniteValidationFlagBytes);_vk.CmdCopyBuffer(_command,flag.Handle,readback.Handle,1,in resultCopy);
            FiniteValidationBarrier(readback,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,AccessFlags.TransferWriteBit,AccessFlags.HostReadBit);Submit();
            byte[] flags=ShapeCandidateRead(readback,(int)FiniteValidationFlagBytes);uint failed=BitConverter.ToUInt32(flags,0),index=BitConverter.ToUInt32(flags,4);
            if(BitConverter.ToUInt32(flags,8)!=uint.MaxValue||BitConverter.ToUInt32(flags,12)!=uint.MaxValue||failed>1||(failed==0?index!=uint.MaxValue:index>=ids.Length))
                throw new RenderContractException("COLOR_SHADER_REPLACEMENT_FINITE_RESULT");
            if(failed!=0)throw new RenderContractException("COLOR_SHADER_REPLACEMENT_NONFINITE: resource="+ids[index]);
            return ids;
        }
        finally
        {
            if(!_poisoned)
            {
                if(ownsPipeline&&pipeline.Handle!=0)FreePipeline(pipeline);
                if(pool.Handle!=0){_vk.DestroyDescriptorPool(_device,pool,null);Destroyed();for(int i=0;i<allocated;i++)Destroyed();}
            }
        }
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
