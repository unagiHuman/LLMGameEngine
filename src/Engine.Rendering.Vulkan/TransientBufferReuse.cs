using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record TransientBufferAllocation(string Resource,int Slot,int FirstPass,int LastPass,ulong Bytes,ulong BufferHandle);
public sealed record TransientBufferReuseObservation(string Policy,int LogicalBuffers,int PhysicalBuffers,ulong SavedAllocationBytes,
    string FiniteValidationShaderHash,TransientBufferAllocation[] Buffers)
{public int InlineFiniteScans{get;init;}}

public sealed unsafe partial class ForwardRenderer
{
    private readonly HashSet<string> _transientBufferIds=new(StringComparer.Ordinal);
    private readonly HashSet<string> _inlineTransientValidationIds=new(StringComparer.Ordinal);
    private readonly bool _legacyTransientScan=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_TRANSIENT_SCAN")=="1";
    private readonly Dictionary<string,List<(string Resource,int Index)>> _transientProducers=new(StringComparer.Ordinal);
    private readonly List<TransientBufferAllocation> _transientAllocations=[];
    private ulong _transientSavedAllocationBytes;
    private int _transientPhysicalBuffers;
    private bool _transientValidationRead;
    private string? _transientValidationFailure;
    private SpirvAsset? _transientValidationAsset;

    /// <summary>Actual native sharing, distinct from the authored logical buffer budget. Retained resources never participate.</summary>
    public TransientBufferReuseObservation InspectTransientBufferReuse()
    {
        Own();return new(_transientBufferIds.Count==0?"retained-or-legacy-product":"equal-size-nonoverlapping-single-queue",
            _transientBufferIds.Count,_transientPhysicalBuffers,_transientSavedAllocationBytes,
            _transientBufferIds.Count==0?"":_finiteValidationShaderHash,_transientAllocations.ToArray()){InlineFiniteScans=_inlineTransientValidationIds.Count};
    }
    private string[] FiniteOutputIds()
    {
        var ids=_pipelinePaths!.ColorPipeline is {} plan
            ?plan.Passes.SelectMany(p=>p.Kind=="image"?[ImagePackingResource(plan.Images.Single(i=>i.Resource==p.Output).Id)]:p.OutputResources).Prepend("extracted").Concat(plan.Deferred?.Outputs.Values.Select(o=>o.ResourceId)??[]).Concat(plan.Deferred?.Layers.Values.Select(layer=>layer.ColorResourceId)??[])
            :new[]{"extracted","tone"};
        if(UpscaleBeforeDisplay)ids=ids.Append(DisplayHdrBuffer);
        else if(!UsesCompactUpscale&&_pipelinePaths.PresentationUpscale is not null&&_pipelineSettings is {} s&&(s.RenderWidth!=s.OutputWidth||s.RenderHeight!=s.OutputHeight))ids=ids.Append("scaled");
        if(!UsesCompactUpscale&&_pipelineBuffers.ContainsKey("fsr-easu"))ids=ids.Append("fsr-easu");
        return ids.Distinct(StringComparer.Ordinal).ToArray();
    }

    private void PrepareTransientReuseProduct()
    {
        if(_pipelinePaths?.ColorPipeline?.Buffers.Any(CanAliasTransientBuffer)!=true)return;
        var asset=_pipelinePaths!.OwnedTransientValidation;
        // Old owned products did not contain the validator. They retain physical buffers, preserving their load/finite contract.
        if(asset is null&&(_pipelinePaths.TransientValidationCompute is not null||!string.IsNullOrEmpty(_pipelinePaths.EffectsCompute)))
            asset=SpirvAsset.Read(_pipelinePaths.TransientValidationCompute??Path.Combine(Path.GetDirectoryName(_pipelinePaths.EffectsCompute)!,DevelopmentPipelinePackage.TransientValidationName),5);
        if(asset is null)return;
        ValidateFiniteValidationMetadata(asset);
        _transientValidationAsset=asset;
    }

    // The inline validator reads float32 words. Keep packed half outputs available
    // through the explicit binary16 scan after the frame.
    private static bool CanAliasTransientBuffer(RenderStorageBufferDefinition buffer)
        // Ordered Three post targets may be read again when their producer is skipped.
        => buffer.Lifetime == RenderResourceLifetime.FrameTransient && !buffer.PostRasterGlsl && buffer.Format != RenderBufferFormat.Rgba16Float;
    private void ConfigureTransientBufferReuse()
    {
        if(_transientValidationAsset is not {} asset)return;
        var definitions=_pipelinePaths!.ColorPipeline!.Buffers.Where(CanAliasTransientBuffer).ToArray();
        var graphs=new[]{BuildPipelineGraph(),BuildPipelineGraph(!IsDeferred),BuildPipelineGraph(gpuOnly:true)};
        var ids=FiniteOutputIds().Where(id => !IsHalfTensor(id)).ToArray();
        var slots=new List<(ulong Bytes,List<string> Resources)>();
        foreach(var definition in definitions.OrderBy(d=>graphs[0].Lifetimes.Single(l=>l.ResourceId==d.Resource).FirstPass))
        {
            string id=definition.Resource;var life=graphs[0].Lifetimes.Single(l=>l.ResourceId==id);
            if(life.FirstPass<0||life.LastPass<life.FirstPass||life.LastWriter is null)throw new RenderContractException("PIPELINE_TRANSIENT_LIFETIME: "+id);
            ulong bytes=_pipelineBuffers[id].Bytes;int slot=slots.FindIndex(s=>s.Bytes==bytes&&s.Resources.All(old=>graphs.All(g=>
                g.Lifetimes.Single(l=>l.ResourceId==old).LastPass<g.Lifetimes.Single(l=>l.ResourceId==id).FirstPass)));
            if(slot<0){slot=slots.Count;slots.Add((bytes,[id]));}
            else slots[slot].Resources.Add(id);
            _transientBufferIds.Add(id);
            if(!_transientProducers.TryGetValue(life.LastWriter,out var produced))_transientProducers.Add(life.LastWriter,produced=[]);
            produced.Add((id,Array.IndexOf(ids,id)));
            _transientAllocations.Add(new(id,slot,life.FirstPass,life.LastPass,bytes,0));
        }
        var physical = new NativeBuffer[slots.Count];
        for (int index = 0; index < slots.Count; index++)
        {
            var slot = slots[index];
            NativeBuffer? buffer = null;
#if SHADER_DEVELOPMENT_WORKER
            buffer = BorrowDevelopmentPostScratch(slot.Resources, slot.Bytes);
#endif
            buffer ??= Buffer(slot.Bytes, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit |
                BufferUsageFlags.TransferDstBit, BufferMemoryRole.GpuStorage, memoryKind: RenderMemoryKind.AuthorTargets);
            physical[index] = buffer;
            _transientSavedAllocationBytes += (ulong)(slot.Resources.Count - 1) * buffer.Allocation;
            foreach (var id in slot.Resources) _pipelineBuffers[id] = buffer;
        }
        for (int index = 0; index < _transientAllocations.Count; index++)
        {
            var slot = _transientAllocations[index];
            _transientAllocations[index] = slot with { BufferHandle = physical[slot.Slot].Handle.Handle };
        }
        _transientPhysicalBuffers=slots.Count;
        foreach(var pass in _pipelinePaths!.ColorPipeline!.Passes.Where(p=>p.ComputePair is not null))
            if(pass.OutputResources.Select(resource=>_pipelineBuffers[resource].Handle.Handle).Distinct().Count()!=pass.OutputResources.Length)throw new RenderContractException("RENDER_COMPUTE_PAIR_NATIVE_ALIAS");
        // Only outputs that will be overwritten need an inline scan. The final occupant
        // remains available to the explicit complete candidate validator after the frame.
        foreach(var slot in slots)
            foreach(string id in _legacyTransientScan?slot.Resources:slot.Resources.Take(slot.Resources.Count-1))
                _inlineTransientValidationIds.Add(id);
        // Bind every logical output, including the aliases. Transient dispatches execute immediately after their producer.
        EnsureFiniteValidationResources(asset,ids);
    }
    private void BeginTransientValidation()
    {
        if(_transientBufferIds.Count==0)return;
        _transientValidationRead=false;_transientValidationFailure=null;
        FiniteValidationBarrier(_finiteValidationFlag!,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,
            AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,AccessFlags.TransferWriteBit);
        _vk.CmdFillBuffer(_command,_finiteValidationFlag!.Handle,4,12,uint.MaxValue);
        _vk.CmdFillBuffer(_command,_finiteValidationFlag.Handle,0,4,0);
        FiniteValidationBarrier(_finiteValidationFlag,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit,
            AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit);
    }
    private void RecordTransientReuseBarrier(string passId)
    {
        if(!_transientProducers.TryGetValue(passId,out var producers))return;
        foreach(var producer in producers)
        {
        var buffer=_pipelineBuffers[producer.Resource];
        // Logical graph edges cannot see a different resource sharing this VkBuffer. Cover prior consumers and the finite scan,
        // including the previous completed frame, before any compute/transfer producer overwrites it.
        var source=PipelineStageFlags.AllCommandsBit;var access=AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit;
        FiniteValidationBarrier(buffer,source,source,access,access);
        var barrier=new GraphBarrier(passId,producer.Resource,"transient-slot-prior-use","transient-slot-overwrite","buffer","buffer","all-commands","all-commands","memory-read-write","memory-read-write");
        _executedBarriers.Add(new(barrier,0,buffer.Handle.Handle,(uint)source,(uint)source,(uint)access,(uint)access,"vkCmdPipelineBarrier-transient-reuse"));
        }
    }
    private void RecordTransientValidation(string passId)
    {
        if(!_transientProducers.TryGetValue(passId,out var producers))return;
        foreach(var producer in producers)
        {
        if(!_inlineTransientValidationIds.Contains(producer.Resource))continue;
        var buffer=_pipelineBuffers[producer.Resource];
        FiniteValidationBarrier(buffer,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ComputeShaderBit,
            AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,AccessFlags.ShaderReadBit);
        FiniteValidationBarrier(_finiteValidationFlag!,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.ComputeShaderBit,
            AccessFlags.ShaderWriteBit,AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit);
        _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,_finiteValidationPipeline);
        var set=_finiteValidationSets[producer.Index];
        _vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,_finiteValidationLayout,0,1,in set,0,null);
        var p=new FiniteValidationParameters{Count=checked((uint)(buffer.Bytes/4)),CountStride=FiniteValidationStride,ResourceIndex=(uint)producer.Index};
        _vk.CmdPushConstants(_command,_finiteValidationLayout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(FiniteValidationParameters),&p);
        BudgetDispatch(_command,(p.Count+FiniteValidationStride-1)/FiniteValidationStride,1,1);
        }
    }
    private void ValidateTransientFiniteOutputs()
    {
        if(_transientBufferIds.Count==0)return;
        if(!_transientValidationRead)
        {
            Wait();Begin();
            FiniteValidationBarrier(_finiteValidationFlag!,PipelineStageFlags.TransferBit|PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.TransferBit,
                AccessFlags.TransferWriteBit|AccessFlags.ShaderWriteBit,AccessFlags.TransferReadBit);
            var copy=new BufferCopy(0,0,FiniteValidationFlagBytes);
            _vk.CmdCopyBuffer(_command,_finiteValidationFlag!.Handle,_finiteValidationReadback!.Handle,1,in copy);
            FiniteValidationBarrier(_finiteValidationReadback,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,AccessFlags.TransferWriteBit,AccessFlags.HostReadBit);
            Submit();var bytes=ReadPipelineBuffer(_finiteValidationReadback,(int)FiniteValidationFlagBytes);
            var flags=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,uint>(bytes);
            if(flags[2]!=uint.MaxValue||flags[3]!=uint.MaxValue||flags[0]>1||(flags[0]==0?flags[1]!=uint.MaxValue:flags[1]>=_finiteValidationOutputs.Length))
                throw new RenderContractException("PIPELINE_FINITE_VALIDATION_RESULT");
            if(flags[0]!=0)_transientValidationFailure=_finiteValidationOutputs[flags[1]];
            _transientValidationRead=true;
            _pipelineTensorReadbackObservation=new([new("pipeline-transient-finite-validation",0,FiniteValidationFlagBytes)],FiniteValidationFlagBytes,_submitted,_completed);
        }
        if(_transientValidationFailure is {} resource)throw new RenderContractException("PIPELINE_NONFINITE_RESULT: resource="+resource);
    }
}
