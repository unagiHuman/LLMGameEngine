using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record ColorHistoryState(string Id,string Resource,string Source,ShaderSemantic Space,[property:JsonIgnore]Vector4 Initial,
    bool Valid,long Frames,long Generation,string ResetReason,ulong ReadBuffer,ulong WriteBuffer,int Width,int Height)
{ public float[] InitialRgba=>[Initial.X,Initial.Y,Initial.Z,Initial.W]; }

public sealed record ColorHistoryInitializationObservation(string Mode,int TargetBuffers,int NonzeroHistories,int UploadBuffers,
    ulong TargetBytes,ulong UploadBytes,ulong UploadAllocationBytes,long BeforeAllocationBytes,long WithUploadsAllocationBytes,
    long AfterAllocationBytes,int CopyCommands,int FillCommands,long CompletedSubmission)
{
    public void WriteTo(System.Text.Json.Utf8JsonWriter writer)
    {
        writer.WriteStartObject();writer.WriteString("mode",Mode);writer.WriteNumber("targetBuffers",TargetBuffers);
        writer.WriteNumber("nonzeroHistories",NonzeroHistories);writer.WriteNumber("uploadBuffers",UploadBuffers);
        writer.WriteNumber("targetBytes",TargetBytes);writer.WriteNumber("uploadBytes",UploadBytes);writer.WriteNumber("uploadAllocationBytes",UploadAllocationBytes);
        writer.WriteNumber("beforeAllocationBytes",BeforeAllocationBytes);writer.WriteNumber("withUploadsAllocationBytes",WithUploadsAllocationBytes);
        writer.WriteNumber("afterAllocationBytes",AfterAllocationBytes);writer.WriteNumber("copyCommands",CopyCommands);
        writer.WriteNumber("fillCommands",FillCommands);writer.WriteNumber("completedSubmission",CompletedSubmission);writer.WriteEndObject();
    }
}

public sealed unsafe partial class ForwardRenderer
{
    private readonly Dictionary<string,ColorHistoryDefinition> _colorHistories=new(StringComparer.Ordinal);
    private readonly HashSet<string> _historyBufferIds=new(StringComparer.Ordinal);
    private long _historyFrames,_historyGeneration;
    private string _historyResetReason="created";
    private bool _historyValid;
    private sealed class HistoryReceipt
    {
        public bool Valid, SkipStore;
        public long Frames, Generation;
        public string Reason = "created";
        public void Stored() { Valid = true; Frames++; }
    }
    private readonly Dictionary<string,HistoryReceipt> _historyReceipts=new(StringComparer.Ordinal);
    private ColorHistoryInitializationObservation? _historyInitialization;
    private readonly bool _legacyHistoryInitialization=Environment.GetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION")=="1";
    private bool CompactHistoryInitialization=>IsDeferred&&!_legacyHistoryInitialization;
    public ColorHistoryInitializationObservation? LastColorHistoryInitialization(){Own();return _historyInitialization;}
    private void CreateColorHistories(ColorPipelinePlan plan)
    {
        if (plan.Composition?.Profile.HasForwardTaa == true)
            _privateTaaHistories = ForwardTemporalAntialiasing.PrivateHistories(plan);
        if (plan.PreservesTaaOnValueChange && !PreservesTaaAppearance)
            throw new RenderContractException("FORWARD_TAA_APPEARANCE_HISTORY");
        foreach(var h in plan.Histories)
        {
            var extent=h.Extent.Resolve((int)_renderWidth,(int)_renderHeight);
            _colorHistories.Add(h.Id,h);_historyReceipts.Add(h.Id,new());
            foreach(var id in new[]{h.Resource,h.NextResource})
            {
                _historyBufferIds.Add(id);
                ulong bytes = _bounceTokens.Contains(id) ? 16UL :
                    (ulong)extent.Width * (ulong)extent.Height * (uint)NumericTextureStorage.BytesPerTexel(h.Format);
                _pipelineBuffers.Add(id, Buffer(bytes, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit |
                    BufferUsageFlags.TransferDstBit, BufferMemoryRole.GpuStorage));
            }
        }
        if(_colorHistories.Count>0)ResetColorHistory(_resizeCandidate ? "window-resize" : "created");
    }
    /// <summary>Clear the derived per-renderer cache after a camera cut or simulation branch. Does not change simulation state.</summary>
    public void ResetColorHistory(string reason="explicit")=>ResetColorHistories(reason,false);
    private void ResetColorHistories(string reason,bool viewOnly,bool taaOnly=false)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.History);
#endif
        Own();if(reason is not{Length:>0 and <=128})throw new RenderContractException("COLOR_HISTORY_RESET_REASON");
        if(_colorHistories.Count==0)throw new RenderContractException("COLOR_HISTORY_NOT_CONFIGURED");
        var selected=taaOnly?_privateTaaHistories:_colorHistories.Values.Where(h=>
            !viewOnly||h.PreserveTaaOnValueChange||h.ResetScope==RenderHistoryResetScope.View).ToArray();
        if(selected.Length==0)throw new RenderContractException("VIEW_HISTORY_NOT_CONFIGURED");
        Wait();var uploads=new List<NativeBuffer>();bool compact=CompactHistoryInitialization;
        long beforeAllocation=_allocation,withUploads=beforeAllocation;ulong targetBytes=0,uploadBytes=0,uploadAllocation=0;
        int copyCommands=0,fillCommands=0,nonzeroHistories=0;
        try
        {
            var data=new Dictionary<string,NativeBuffer>(StringComparer.Ordinal);
            var seeds=new Dictionary<(int,int,int,int),NativeBuffer>();
            Span<Vector4> initial=stackalloc Vector4[1];
            foreach(var h in selected.Where(h=>h.Initial!=Vector4.Zero))
            {
                nonzeroHistories++;
                if (h.Format == RenderBufferFormat.Rgba16Float)
                {
                    var extent = h.Extent.Resolve((int)_renderWidth,(int)_renderHeight);
                    var values = new Vector4[compact ? 1 : checked(extent.Width*extent.Height)];
                    Array.Fill(values,h.Initial);
                    int width = compact ? 1 : extent.Width, height = compact ? 1 : extent.Height;
                    var encoded = NumericTextureStorage.Encode(width,height,h.Format,TextureMipFilter.None,
                        MemoryMarshal.Cast<Vector4,float>(values.AsSpan()));
                    var upload = Buffer((ulong)encoded.Length,BufferUsageFlags.TransferSrcBit);
                    uploads.Add(upload);Write(upload,encoded);data.Add(h.Id,upload);
                    continue;
                }
                if(compact)
                {
                    var key=(BitConverter.SingleToInt32Bits(h.Initial.X),BitConverter.SingleToInt32Bits(h.Initial.Y),BitConverter.SingleToInt32Bits(h.Initial.Z),BitConverter.SingleToInt32Bits(h.Initial.W));
                    if(!seeds.TryGetValue(key,out var seed))
                    {
                        seed=Buffer(16,BufferUsageFlags.TransferSrcBit);uploads.Add(seed);seeds.Add(key,seed);
                        initial[0]=h.Initial;Write(seed,MemoryMarshal.AsBytes(initial));
                    }
                    data.Add(h.Id,seed);
                }
                else
                {
                    var extent=h.Extent.Resolve((int)_renderWidth,(int)_renderHeight);
                    var values=new Vector4[checked(extent.Width*extent.Height)];Array.Fill(values,h.Initial);
                    var staging=Buffer((ulong)values.Length*16,BufferUsageFlags.TransferSrcBit);uploads.Add(staging);
                    Write(staging,MemoryMarshal.AsBytes(values.AsSpan()));data.Add(h.Id,staging);
                }
            }
            withUploads=_allocation;uploadBytes=uploads.Aggregate(0UL,(sum,b)=>sum+b.Bytes);uploadAllocation=uploads.Aggregate(0UL,(sum,b)=>sum+b.Allocation);
            Begin();
            foreach(var h in selected)foreach(var id in new[]{h.Resource,h.NextResource})
            {
                var target=_pipelineBuffers[id];
                targetBytes+=target.Bytes;
                var barrier=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,DstAccessMask=AccessFlags.TransferWriteBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=target.Handle,Size=target.Bytes};
                _vk.CmdPipelineBarrier(_command,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,0,0,null,1,in barrier,0,null);
                if(data.TryGetValue(h.Id,out var upload))
                {
                    var host=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.HostWriteBit,DstAccessMask=AccessFlags.TransferReadBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=upload.Handle,Size=upload.Bytes};
                    _vk.CmdPipelineBarrier(_command,PipelineStageFlags.HostBit,PipelineStageFlags.TransferBit,0,0,null,1,in host,0,null);
                    var copy=new BufferCopy(0,0,compact?upload.Bytes:target.Bytes);_vk.CmdCopyBuffer(_command,upload.Handle,target.Handle,1,in copy);copyCommands++;
                    if(compact)for(ulong written=upload.Bytes;written<target.Bytes;)
                    {
                        var readable=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.TransferReadBit|AccessFlags.TransferWriteBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=target.Handle,Size=target.Bytes};
                        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.TransferBit,0,0,null,1,in readable,0,null);
                        ulong count=Math.Min(written,target.Bytes-written);var repeat=new BufferCopy(0,written,count);
                        _vk.CmdCopyBuffer(_command,target.Handle,target.Handle,1,in repeat);copyCommands++;written+=count;
                    }
                }
                else{_vk.CmdFillBuffer(_command,target.Handle,0,target.Bytes,0);fillCommands++;}
                var ready=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.ShaderReadBit|AccessFlags.TransferReadBit|AccessFlags.TransferWriteBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=target.Handle,Size=target.Bytes};
                _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit|PipelineStageFlags.TransferBit,0,0,null,1,in ready,0,null);
            }
            Submit();
            InvalidateColorHistoryReceipts(selected,reason,taaOnly);
        }
        // An unsuccessful fence wait leaves resources owned by _buffers until terminal device teardown.
        finally{if(!_poisoned&&_submitted==_completed)foreach(var upload in uploads)Free(upload);}
        _historyInitialization=new(compact?"seed-copy":"full-upload-reference",selected.Length*2,nonzeroHistories,uploads.Count,
            targetBytes,uploadBytes,uploadAllocation,beforeAllocation,withUploads,_allocation,copyCommands,fillCommands,_completed);
    }

    private void InvalidateColorHistoryReceipts(IEnumerable<ColorHistoryDefinition> selected,string reason,
        bool taaOnly=false)
    {
        foreach(var h in selected)
        {
            var receipt=_historyReceipts[h.Id];
            if (_bounceSources.ContainsKey(h.Resource)) _bounceClears.Add(h.Source);
            receipt.Valid=false;receipt.Frames=0;receipt.Generation++;receipt.Reason=reason;
        }
        // Legacy TAA drives jitter from the aggregate frame counter. In mixed
        // plans each authored history reports its own uninterrupted receipt.
        if(!taaOnly||!PreservesTaaAppearance){_historyValid=false;_historyFrames=0;_historyGeneration++;_historyResetReason=reason;}
        _pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;
        if(_usesMotion)ResetMotionState(reason);
        if(!taaOnly)ResetTransparentCamera();
        ClearScheduledTemporal();
        foreach(var h in _colorHistories.Values)
            _completedHistoryBuffers[h.Id]=(_pipelineBuffers[h.Resource],_pipelineBuffers[h.NextResource]);
    }

    // This path runs after the previous fence on GPU1. With motion invalid the
    // private resolve cannot use previous depth. Clear the color donor in the
    // main command too, so its eager sample and zero-weight lerp stay identical.
    private void RecordTaaAppearanceReset()
    {
        var target=_pipelineBuffers[_privateTaaHistories[0].Resource];
        var barrier=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,
            SrcAccessMask=AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,DstAccessMask=AccessFlags.TransferWriteBit,
            SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=target.Handle,Size=target.Bytes};
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,0,0,null,1,in barrier,0,null);
        _vk.CmdFillBuffer(_command,target.Handle,0,target.Bytes,0);
        barrier.SrcAccessMask=AccessFlags.TransferWriteBit;
        barrier.DstAccessMask=AccessFlags.ShaderReadBit;
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit,0,0,null,1,in barrier,0,null);
    }
    private void BindColorHistories()
    {
        if(_recordingGpuFrame is {} frame)
        {
            // Only a free slot is rebound. Never mutate a descriptor used by a pending command.
            foreach (var step in _effectSteps)
                if (frame.EffectSets.TryGetValue(step.Id, out var set)) WriteEffectDescriptors(step, set);
            return;
        }
        foreach(var step in _effectSteps)
        {
            if(step.Custom is not {} custom)continue;
            bool history=false;
            foreach(var binding in custom.Samples.Values)if(binding.HistoryHandle is not null){history=true;break;}
            if(history)WriteColorSampleDescriptors(step,_effectSets[step.Id]);
        }
    }
    private bool RecordColorHistory(string passId)
    {
        const string store="history-store-";
        if(!passId.StartsWith(store,StringComparison.Ordinal))return false;
        foreach(var h in _colorHistories.Values)if(passId.AsSpan(store.Length).SequenceEqual(h.Id))
        {
            if (_bounceSources.ContainsKey(h.Resource)) return true;
            var source=_pipelineBuffers[h.Source];var target=_pipelineBuffers[h.NextResource];
            if(source.Bytes<target.Bytes)throw new RenderContractException("COLOR_HISTORY_EXTENT");
            var copy=new BufferCopy(0,0,target.Bytes);_vk.CmdCopyBuffer(_command,source.Handle,target.Handle,1,in copy);return true;
        }
        return false;
    }
    private void CommitColorHistories()
    {
        if(_colorHistories.Count==0)return;
        bool stored = false;
        foreach(var h in _colorHistories.Values)
        {
            var receipt = _historyReceipts[h.Id];
            if (receipt.SkipStore) continue;
            receipt.Stored();
            stored = true;
            (_pipelineBuffers[h.Resource],_pipelineBuffers[h.NextResource])=(_pipelineBuffers[h.NextResource],_pipelineBuffers[h.Resource]);
            _completedHistoryBuffers[h.Id]=(_pipelineBuffers[h.Resource],_pipelineBuffers[h.NextResource]);
        }
        if (stored) { _historyValid = true; _historyFrames++; }
        ClearScheduledTemporal();
    }
    public bool HasColorHistory{get{Own();return _colorHistories.Count!=0;}}
    public ColorHistoryState[] InspectColorHistory()
    {
        Own();
        bool scoped=_privateTaaHistories.Length!=0||_pipelinePaths?.ColorPipeline is {} plan&&(plan.UsesViewHistory||plan.UsesAppearancePreservedHistory);
        return _colorHistories.Values.Select(h=>
        {
            var receipt=_historyReceipts[h.Id];
            bool individual=scoped||h.PreserveTaaOnValueChange;
            var extent=h.Extent.Resolve((int)_renderWidth,(int)_renderHeight);
            return new ColorHistoryState(h.Id,h.Resource,h.Source,h.Space,h.Initial,
                individual?receipt.Valid:_historyValid,individual?receipt.Frames:_historyFrames,
                individual?receipt.Generation:_historyGeneration,individual?receipt.Reason:_historyResetReason,
                _completedHistoryBuffers[h.Id].Read.Handle.Handle,_completedHistoryBuffers[h.Id].Write.Handle.Handle,extent.Width,extent.Height);
        }).ToArray();
    }
    /// <summary>Explicit allocating readback of history for the next frame. Never called by normal rendering.</summary>
    public float[] ReadColorHistory(string id)
    {
        Own();if(!_colorHistories.TryGetValue(id,out var h))throw new RenderContractException("COLOR_HISTORY_ID");
        if (_bounceSources.TryGetValue(h.Resource, out var source))
        {
            Wait();
            if (!_historyReceipts[id].Valid) return new float[checked((int)(_renderWidth * _renderHeight * 4))];
            EnsureFullscreenTensors();
            return ReadColorTensor(_pipelineBuffers[source], source);
        }
        return ReadColorTensor(_pipelineBuffers[h.Resource],h.Resource);
    }
    /// <summary>Owned declaration with current uniform values. GPU history contents are deliberately excluded.</summary>
    public ColorPipelinePlan ExportColorPipeline()
    {
        Own();return ExportColorPipelineCore();
    }
    private ColorPipelinePlan ExportColorPipelineCore(RenderDirectionalShadow? pendingShadow=null,
        IReadOnlyDictionary<string,Dictionary<string,float[]>>? pendingUniforms=null,
        IReadOnlyDictionary<string,RenderGBufferLightingBinding>? pendingLighting=null)
    {
        var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("COLOR_PLAN_NOT_CONFIGURED");
        var passes=plan.Passes.Select(p=>p.Shader is null?p:p with{
            Uniforms=(pendingUniforms?.GetValueOrDefault(p.Id)??_colorUniformValues[p.Id]).ToDictionary(v=>v.Key,v=>v.Value.ToArray(),StringComparer.Ordinal),UniformValues=ColorPipelineBuilder.ValidateUniforms(p.Shader.Program,pendingUniforms?.GetValueOrDefault(p.Id)??_colorUniformValues[p.Id]).Values,
            Samples=p.Samples.ToDictionary(s=>s.Key,s=>s.Value.ShadowProducer is{} shadow?ColorSampleBinding.Shadow(CurrentDirectionalShadow(shadow,pendingShadow,"COLOR_SHADOW_PRODUCER_REQUIRED")):s.Value,StringComparer.Ordinal)}).ToArray();
        RenderGBufferLightingBinding BindingFor(GBufferLightingTarget target)=>pendingLighting?.GetValueOrDefault(target.Handle.Id)??CurrentLightingShadowBinding(target,target.Binding,pendingShadow);
        var deferred=plan.Deferred is{} definition?definition.WithLightingOutputs(binding:BindingFor(GBufferLighting(_deferredLighting!)),
            outputs:_deferredOutputs.ToDictionary(p=>p.Key,p=>new RenderDeferredLightingOutput(p.Key,GBufferLighting(p.Value).Package,
                BindingFor(GBufferLighting(p.Value))),StringComparer.Ordinal),
            layers:_deferredLayers.ToDictionary(p=>p.Key,p=>new RenderDeferredLayerDefinition(p.Key,p.Value.Definition.Selection,GBufferLighting(p.Value.Lighting).Package,
                BindingFor(GBufferLighting(p.Value.Lighting)),
                p.Value.Definition.DefaultGeometry,p.Value.Definition.GeometryPrograms),StringComparer.Ordinal)):null;
        var valuePlan=new ColorPipelinePlan(passes,plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy){Deferred=deferred};
        var composition=plan.Composition;
        if(composition is not null)composition=new(composition.ForwardId,composition.SceneId,composition.ViewId,composition.Profile,composition.CompiledAgainst,composition.Requirements,valuePlan);
        return new(passes,plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy){Composition=composition,Deferred=deferred};
    }
}
