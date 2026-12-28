using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record RenderGpuInFlightObservation(int Capacity, int Pending, int PeakPending,
    long SubmittedFrames, long CompletedFrames, int SubmissionsBeforeFirstCompletion,
    long UploadAllocationBytes, long UploadBytes, long OwnerFenceWaits);

public sealed unsafe partial class ForwardRenderer
{
    private sealed class GpuFrameSlot(bool legacySnapshots,Action<long> memoryDelta,int maximumUploadBytes)
    {
        internal CommandPool Pool; internal CommandBuffer Command; internal Fence Fence;
        internal NativeBuffer? Upload;
        internal NativeBuffer? SharedFrameUniform;
        internal byte[]? SharedFrameUniformBytes;
        internal CommandBuffer SharedOutputPack;
        internal NativeBuffer? SharedOutputUi;
        internal NativeBuffer? SharedOutputInput;
        internal NativeBuffer? SharedOutputPacked;
        internal NativeBuffer? SharedOutputSecondary;
        internal byte[]? SharedOutputUiBytes;
        internal DescriptorPool SharedOutputPool;
        internal DescriptorSet SharedOutputSet;
        internal bool SharedOutputRecorded;
        internal QueryPool SharedPipelineQueries;
        internal NativeBuffer? OverlayVertices;
        internal NativeBuffer? HudUpload;
        internal Dictionary<string, (string Old, ulong Offset)>? ReplacedOverlays;
        internal OverlayResult? OverlayObservation;
        // Refilled only after the owning slot's previous submission has retired.
        internal readonly Dictionary<string, (NativeBuffer Read, NativeBuffer Write)> Histories = new(StringComparer.Ordinal);
        internal readonly List<NativeBuffer> RetainedUploads = [];
        // Geometry replaced while earlier frames still read it. It is freed when this slot's own frame, submitted after them, completes.
        internal readonly List<MeshTarget> RetiredMeshes = [];
        internal DescriptorPool EffectPool;
        internal readonly Dictionary<string,DescriptorSet> EffectSets=new(StringComparer.Ordinal);
        internal readonly Dictionary<string, NativeBuffer> RenderViewPostBuffers = new(StringComparer.Ordinal);
        internal readonly Dictionary<string,NativeBuffer> GeometryReceipts=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,MeshTarget> PreviousMeshes = new(StringComparer.Ordinal);
        internal readonly RenderGpuUploadStaging<NativeBuffer> Uploads = new(legacySnapshots,memoryDelta,maximumUploadBytes);
        internal RenderThreadDeferredCompletion<RenderFrameCompletion>? Completion;
        internal LocalCompletion? LocalTicket;
        internal bool Busy => Completion is not null || LocalTicket is not null;

        internal void FailTicket(Exception error)
        {
            Completion?.TrySetException(error);
            Completion = null;
            if (LocalTicket is { } local) local.Error = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);
            LocalTicket = null;
        }
        internal RenderOwnedMeshCopyCache.Batch? MeshCopies;
        internal RenderOwnedMaterialCopyCache.Batch? MaterialCopies;
        internal SharedGpuPublication Publication;
        internal Action? Finish;
        internal PendingPipeline? Pipeline;
        internal Dictionary<string, AppearanceDetail>? AppearanceReader;
        internal long Serial, RendererId, Enqueued, Started;
        internal long PreparationStarted,AssetsReady,Prepared,SubmittedAt;
        internal long SubmitStarted;
        internal double FenceWaitMilliseconds;
        internal string? FenceWaitReason;
        internal long FenceRequestedBySequence;
        internal int PendingBeforeSubmit;
        internal QueryPool TimingQueries;
        internal GpuIntervalCommand? IntervalCommands;
        internal int Parameters;
        internal bool Submitted;
        internal bool Local;
    }
    private readonly List<GpuFrameSlot> _gpuFrames = [];
    private readonly Queue<GpuFrameSlot> _pendingGpuFrames = new(2);
    private GpuFrameSlot? _recordingGpuFrame;
    private CommandBuffer _baseCommandForFrames;
    private Fence _baseFenceForFrames;
    private int _gpuFramesPeak, _gpuFramesBeforeFirstCompletion;
    private long _gpuFramesSubmitted, _gpuFramesCompleted, _gpuFrameUploadBytes, _gpuFrameWaits;
    private readonly bool _legacyGpuUploadSnapshots=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_GPU_UPLOAD_SNAPSHOTS")=="1";
    private long _retiredGpuUploadAppends,_retiredGpuUploadReuses,_retiredGpuUploadGrowths,_retiredGpuUploadCopiedBytes;
    private long _directWriteCalls,_directWriteBytes;
    internal bool HasPendingGpuFrames => _pendingGpuFrames.Count != 0;
    internal void ConfigureGpuFramesInFlight(int capacity, bool local = false)
    {
        Own(); if (capacity == 1) return;
        if (capacity != 2) throw new RenderContractException("GPU_FRAMES_CAPACITY");
        if (!local && !IsDeferred && HasMaterialFields) throw new RenderContractException("MATERIAL_FIELD_FORWARD_GPU1_REQUIRED",
            "Forward material fields require one GPU frame in flight. Use GPU1 for materials that sample a DataTexture or GlslTarget field.");
        if(!local && UsesTransparentTemporal)throw new RenderContractException("SCOPED_HISTORY_FORWARD_GPU1_REQUIRED");
        if (!_gpuPresentation || (!local && _pipelineSettings is not null && !FusedDeferredFrame)) throw new RenderContractException("GPU_FRAMES_FUSED_DEFERRED_REQUIRED");
        if (_gpuProfileEnabled && (!local || _gpuFrameTimingDirectory is null))
            throw new RenderContractException("GPU_FRAMES_PROFILE_UNSUPPORTED");
        if (_legacySharedCopy || _legacyCpuPreparation) throw new RenderContractException("GPU_FRAMES_LEGACY_UNSUPPORTED");
        _baseCommandForFrames=_command;_baseFenceForFrames=_fence;
        for (int i = 0; i < capacity; i++)
        {
            var slot = new GpuFrameSlot(_legacyGpuUploadSnapshots,BudgetHostStagingDelta,(int)Math.Min(Array.MaxLength,ActiveDeviceBudget?.InputBytes??RenderGpuUploadStaging<NativeBuffer>.MaximumFrameBytes))
                { Local = local };
            _gpuFrames.Add(slot);
            var create = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo,
                QueueFamilyIndex = DeviceInfo.QueueFamily, Flags = CommandPoolCreateFlags.ResetCommandBufferBit };
            Check(_vk.CreateCommandPool(_device, in create, null, out slot.Pool), "FramePool"); Created();
            var allocate = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = slot.Pool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1 };
            Check(_vk.AllocateCommandBuffers(_device, in allocate, out slot.Command), "FrameCommand");
            var fence = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
            Check(_vk.CreateFence(_device, in fence, null, out slot.Fence), "FrameFence"); Created();
            CreateGpuFrameTiming(slot);
            if(_pipelineSettings is not null)CreateGpuFrameDescriptors(slot);
            if(_overlayVertices is not null)slot.OverlayVertices=Buffer(_overlayVertices.Bytes,BufferUsageFlags.VertexBufferBit);
            foreach(var stream in _geometryStreams.Values)slot.GeometryReceipts.Add(stream.Input.MeshId,Buffer(16,BufferUsageFlags.TransferDstBit));
        }
    }
    private void CreateGpuFrameDescriptors(GpuFrameSlot slot)
    {
        uint sampled=(uint)_effectSteps.Sum(p=>(p.Custom?.Samples.Values.Count(s=>!RenderSurfaceSampling.IsStorageSample(s.Kind))??0)+(p.Custom?.Shader is {} shader&&RenderShadowSampling.RequiresCascades(shader.Program)?3:0)+(p.Custom?.Shader is {} identityShader?RenderIdentitySampling.DescriptorCount(identityShader.Program):0));
        uint storage=(uint)_effectSteps.Sum(p=>(p.Custom?.Samples.Values.Count(s=>RenderSurfaceSampling.IsStorageSample(s.Kind))??0)+(p.Custom?.ReadsMotion==true?1:0));
        uint samplers=(uint)_effectSteps.Sum(p=>p.Custom?.Shader is{} shader ? ColorSamplerCount(shader.Program) : 0);
        uint combined = ColorCombinedSamplerCount(_effectSteps);
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[4];
        uint poolSizeCount = PopulateColorPoolSizes(sizes, checked((uint)_effectSteps.Count + sampled),
            checked((uint)_effectSteps.Count * 4 + storage - combined), samplers, combined);
        var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=(uint)_effectSteps.Count,PoolSizeCount=poolSizeCount,PPoolSizes=sizes};
        Check(CreateBudgetDescriptorPool(_device,in pool,null,out slot.EffectPool),"CreateFrameEffectPool");Created();
        foreach(var step in _effectSteps.Where(s=>s.Mode is not(7 or 9 or 15)))
        {
            var layout=_colorDescriptorLayouts.GetValueOrDefault(step.Id,_effectDescriptorLayout);
            var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=slot.EffectPool,DescriptorSetCount=1,PSetLayouts=&layout};
            Check(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateFrameEffectSet");Created();slot.EffectSets.Add(step.Id,set);
            WriteEffectDescriptors(step,set);
        }
    }
    internal RenderGpuInFlightObservation InspectGpuInFlight()
    {
        Own(); return new(_gpuFrames.Count == 0 ? 1 : _gpuFrames.Count, _pendingGpuFrames.Count,
            _gpuFramesPeak, _gpuFramesSubmitted, _gpuFramesCompleted, _gpuFramesBeforeFirstCompletion,
            _gpuFrames.Sum(s => (long)(s.Upload?.Allocation ?? 0)+s.RetainedUploads.Sum(b=>(long)b.Allocation)), _gpuFrameUploadBytes, _gpuFrameWaits);
    }
    /// <summary>Managed slot snapshots and separate non-slot Write counters, including after Dispose.
    /// This does not measure native staging capacity, GPU time or completed GPU work.</summary>
    public RenderGpuUploadObservation InspectGpuUploads()
    {
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        int count=0,capacity=0,pending=0,terminal=0;long storage=0;
        long appends=_retiredGpuUploadAppends,reuses=_retiredGpuUploadReuses,growths=_retiredGpuUploadGrowths,copied=_retiredGpuUploadCopiedBytes;
        foreach(var slot in _gpuFrames)
        {
            var value=slot.Uploads.Inspect();count+=value.Count;capacity+=value.Capacity;
            if(value.Pending)pending++;if(value.Terminal)terminal++;storage+=value.StorageBytes;
            appends+=value.Appends;reuses+=value.Reuses;growths+=value.Growths;copied+=value.CopiedBytes;
        }
        return new(_ownerThread,_legacyGpuUploadSnapshots?"legacy-snapshots":"slot-arena",_gpuFrames.Count,
            count,capacity,pending,terminal,appends,reuses,growths,storage,copied,_directWriteCalls,_directWriteBytes);
    }
    internal Task<RenderFrameCompletion> SubmitGpuFrame(RenderFramePacket packet, long id, long enqueued,
        RenderThreadDeferredCompletion<RenderFrameCompletion>? target=null)
    {
        long preparationStarted=FrameTimingClock();
        if(_pipelineSettings is not null)ValidateCompositionFrame(_pipelinePaths!.ColorPipeline!, packet.Scene, packet.SceneId);
        RenderOwnedMeshCopyCache.Batch? batch=null;RenderOwnedMaterialCopyCache.Batch? materialBatch=null;
        var prepared = _ownedMeshCopies is null
            ?packet.Scene.CopyForRendering(_cpuJobs is null?null:_cpuJobs.CopyFrames)
            :packet.Scene.CopyForRendering(sources=>(batch=_ownedMeshCopies.Prepare(sources,_cpuJobs!.CopyFrames)).Copies,
                materials=>(materialBatch=_ownedMaterialCopies!.Prepare(materials)).Copies);
        return SubmitGpuFrame(prepared.Input, packet.Sequence, packet.OwnedParameterUpdates, [], id, enqueued,
            prepared,preparationStarted,target,batch,materialBatch)!;
    }
    internal Task<RenderFrameCompletion> SubmitGpuFrame(RenderForwardFramePacket packet, long id, long enqueued,
        RenderThreadDeferredCompletion<RenderFrameCompletion>? target=null)
        => SubmitGpuFrame(packet.OwnedInput, packet.Sequence, [], packet.OwnedUniformUpdates, id, enqueued, null,FrameTimingClock(),target,null)!;
    private Task<RenderFrameCompletion>? SubmitGpuFrame(ForwardFrameInput input, long sequence,
        IReadOnlyList<RenderShaderParameterUpdate> parameters,IReadOnlyList<RenderShaderUniformUpdate> uniforms, long id, long enqueued,
        RenderSceneFrame.RenderInput? prepared,long preparationStarted,RenderThreadDeferredCompletion<RenderFrameCompletion>? target,
        RenderOwnedMeshCopyCache.Batch? meshCopies,RenderOwnedMaterialCopyCache.Batch? materialCopies=null,
        PreparedSharedViewFrame? sharedPreparation=null, LocalCompletion? localTicket=null)
    {
        Own();
        if(_pipelineSettings is null && (parameters.Count!=0 || uniforms.Count!=0))throw new RenderContractException("PIPELINE_NOT_CONFIGURED");
        // The threaded route accepts GPU geometry/validation guards and must
        // preserve the accepted View history until the earlier guard succeeds.
        // The local window route excludes those guards before admitting a frame.
        if (!HasLocalSlots && _pipelinePaths?.ColorPipeline?.UsesViewHistory == true && HasPendingGpuFrames)
            DrainGpuFrames("view-history-validation");
        // A caller may configure three CPU admission slots with two native slots.
        // Backpressure the owner instead of rejecting an already accepted frame.
        if (_gpuFrames.All(s => s.Busy)) WaitForOldestGpuFrame("native-slot-reuse", sequence);
        var slot = _gpuFrames.First(s => !s.Busy);
        // Resource/layout replacement and new asset uploads run only with no pending native users.
        // Values-only updates below are captured into private bytes for this frame's GPU upload.
        PrepareGpuFrameAssets(input, prepared, slot, sharedPreparation);
        PrepareGpuFrameOverlay(slot,input.Overlay);
        slot.Uploads.BeginFrame();
        var command = _command; var fence = _fence;var overlayVertices=_overlayVertices;
        slot.LocalTicket = localTicket;
        slot.Completion = localTicket is null ? target ?? new(static () => { }) : null;
        slot.MeshCopies=meshCopies;slot.MaterialCopies=materialCopies;
        slot.RendererId = id; slot.Enqueued = enqueued; slot.Started = Stopwatch.GetTimestamp();
        slot.PreparationStarted=preparationStarted;slot.AssetsReady=FrameTimingClock();slot.Prepared=0;slot.SubmittedAt=0;
        slot.SubmitStarted=0;slot.FenceWaitMilliseconds=0;slot.PendingBeforeSubmit=_pendingGpuFrames.Count;
        slot.FenceWaitReason = null; slot.FenceRequestedBySequence = 0;
        slot.Parameters = parameters.Count+uniforms.Count; slot.Submitted = false; slot.Finish = null; slot.Pipeline = null;slot.OverlayObservation=null;
        _command = slot.Command; _fence = slot.Fence; _recordingGpuFrame = slot;_overlayVertices=slot.OverlayVertices;
        try
        {
            slot.Publication = ReserveSharedGpuPublication(sequence, localTicket is not null);
            foreach (var update in parameters) SetShaderParameters(update.PassId, update.Values);
            foreach (var update in uniforms) SetColorUniforms(update.PassId,update.Values);
            // Parameter operations are individually accepted, not an all-pass transaction.
            // Resend accepted values so a previous unsubmitted recording cannot leave
            // CPU inspection ahead of the native buffer contents.
            if(_pipelineSettings is not null)
            {
                // The built-in finish has no authored passes. Its values travel in push constants.
                var replayPasses=_pipelinePaths?.ColorPipeline?.Passes;
                for(int passIndex=0;passIndex<(replayPasses?.Count??0);passIndex++)
                    if(replayPasses![passIndex].Shader is not null)ReplayAcceptedUniforms(replayPasses[passIndex]);
                ExecutePipelineCore(input, false, true, false, slot.Publication, prepared, sharedPreparation);
            }
            else
            {
                if (slot.Local)
                    foreach (var mesh in input.Scene.Meshes) EnsureMesh(mesh, prepared?.BorrowsSnapshot == true);
                RecordFrame(input, true, true, true,
                    slot.Local && CanPresentImageCandidate(input) ? slot.Publication : null);
            }
            if (!slot.Submitted || slot.Finish is null && slot.Pipeline is null) throw new RenderContractException("GPU_FRAMES_NOT_SUBMITTED");
            if (localTicket is not null) localTicket.Submitted = slot.Publication.Info;
            slot.Uploads.MarkSubmitted();
            // The new receipts are accepted. Their next deformation writes into the arrays of the old ones.
            foreach (var (meshId, previous) in slot.PreviousMeshes)
                if (previous.OwnsVertexBytes && _meshes.TryGetValue(meshId, out var accepted) && !ReferenceEquals(accepted, previous) &&
                    !ReferenceEquals(accepted.VertexBytes, previous.VertexBytes))
                    accepted.SpareVertexBytes = previous.VertexBytes;
            slot.PreviousMeshes.Clear();
            var ticket = slot.Completion?.Task;
            _pendingGpuFrames.Enqueue(slot); _gpuFramesSubmitted++;
            _gpuFramesPeak = Math.Max(_gpuFramesPeak, _pendingGpuFrames.Count);
            if (_gpuFramesCompleted == 0) _gpuFramesBeforeFirstCompletion++;
            return ticket;
        }
        catch (Exception error)
        {
            _frameUniformUploaded = false; _uploadedInstancePayload = null;
            _transformScratch = null;
            _uploadedRigidMotion = null;
            _uploadedAttributeStorage = [];
            _uploadedAttributeCount = 0;
            foreach(var material in _materials.Values)material.ValueDigest=null;
            slot.Finish = null; slot.Pipeline = null; slot.FailTicket(error);slot.MeshCopies=null;slot.MaterialCopies=null;
            if (slot.Submitted) { slot.Uploads.FailSubmitted();Poison("GPU frame failed after Submit: " + error.Message); FailGpuFrameTickets(error); }
            else
            {
                foreach (var previous in slot.PreviousMeshes) _meshes[previous.Key] = previous.Value;
                slot.Uploads.AbortBeforeSubmit();
                ReleaseRetainedGpuUploads(slot);
                if (slot.Local) _localRecordingRejected = true;
            }
            slot.PreviousMeshes.Clear();
            throw;
        }
        finally { _recordingIntervalCommand = null; _recordingGpuFrame = null; _command = command; _fence = fence;_overlayVertices=overlayVertices; }
    }
    private void PrepareGpuFrameOverlay(GpuFrameSlot slot,UiLayer? layer)
    {
        slot.ReplacedOverlays = null;
        ValidateUiOverlay(layer);
        if(layer is null || layer.Quads.Count==0)return;
        // Only replacing images or descriptors requires retiring their users.
        // Live coverage changes are ordered on the draw queue instead.
        bool changed = (_liveHud is not null && layer.LiveCoverage is null) ||
            _overlayWanted.Count != _overlayTextures.Count;
        foreach (string key in _overlayTextures.Keys)
            if (!_overlayWanted.Contains(key)) { changed = true; break; }
        if (changed && !TryStageOverlayReplacement(slot, layer)) DrainGpuFrames("overlay-textures");
        var previous=_overlayVertices;_overlayVertices=slot.OverlayVertices;
        try{PrepareUiOverlay(layer, slot);}
        finally{slot.OverlayVertices=_overlayVertices;_overlayVertices=previous;}
    }
    private void PrepareGpuFrameAssets(ForwardFrameInput input, RenderSceneFrame.RenderInput? prepared,
        GpuFrameSlot slot, PreparedSharedViewFrame? sharedPreparation)
    {
        bool local = slot.Local;
        if (prepared is null) ForwardFrameValidation.Validate(input);
        else if (prepared.BorrowsSnapshot) prepared.Require(input);
        else prepared.Validate(input);
        if (sharedPreparation is null)
        {
            ValidateUiOverlay(input.Overlay);
            // A local frame with the accepted configuration has the same meshes, materials, views and rows
            // (count) that were validated on acceptance. ExecutePipelineCore still checks changed author values
            // and a changed capacity before recording; no asset is replaced below for such a frame.
            if (!(local && _localPipelineConfiguration is not null))
            {
                ValidateMaterialPrograms(input.Scene);
                ValidateSceneCapacity(input.Scene);
            }
        }
        PrepareSceneEnvironment(input.Scene);
        var prior = sharedPreparation?.PriorConfiguration ?? (local ? _localPipelineConfiguration : null);
        var layouts = TryGetEnsuredPipelineMaterials(input.Scene, prior, out _)
            ? _ensuredPipelineMaterials!.Layouts : SceneAttributeLayouts(input.Scene);
        EnsureAttributeStorage(ValidateForwardAttributeInputs(input.Scene, layouts));
        if(input.Scene.DeviceBudget is not null)
        {
            int crossfades = _frameRows.Prepare(input.Scene, _fullFrameValidation)
                ? _frameRows.Crossfades : input.Scene.Instances.Count(i => i.LodCrossfade is not null);
            int count = checked(input.Scene.Instances.Length + crossfades);
            int motionBytes=checked((RenderMotionTable.HeaderFloatCount+input.Scene.Instances.Length*RenderMotionTable.ObjectFloatCount+RenderMotionTable.PreviousViewRayTailFloatCount)*4);
            bool growMotion=_usesMotion&&(ulong)motionBytes>_pipelineBuffers[RenderMotionSampling.TableResourceId].Bytes;
            bool growUi=checked((long)input.Ui.Length*32)>_pipelineUiBytes.Length;
            if(checked((long)count*160)>(long)_instances.Bytes||growMotion||growUi)
            {
                DrainGpuFrames("scene-buffer-growth");EnsureSceneBufferCapacity(input.Scene,count);if(growMotion)GrowMotionTable(motionBytes);if(growUi)WritePipelineUi(input.Ui);
            }
        }
        bool replace = false;
        foreach (var m in input.Scene.Meshes)
        {
            if (!_meshes.TryGetValue(m.Id, out var old)
            || MeshStorageMustChange(m, old)
            || !(prepared?.BorrowsSnapshot == true && ReferenceEquals(old.OwnedSource, m))
            && !(local && CanStageMeshVertices(m, old))
            && (!System.Runtime.InteropServices.MemoryMarshal.AsBytes(m.Vertices.AsSpan()).SequenceEqual(old.VertexBytes)
            || !System.Runtime.InteropServices.MemoryMarshal.AsBytes(m.Indices.AsSpan()).SequenceEqual(old.IndexBytes)
            || !System.Runtime.InteropServices.MemoryMarshal.AsBytes(m.TangentData).SequenceEqual(old.TangentBytes)
            || !SameVertexStreams(m, old)))
            {
                if (old is not null && CanReplaceMeshBesidePending(slot, old)) { ReplaceMeshBesidePending(slot, m, old); continue; }
                replace = true;
                break;
            }
        }
        for (int index = 0; !replace && index < input.Scene.Materials.Length; index++)
        {
            var material = input.Scene.Materials[index];
            replace = !_materials.TryGetValue(material.Id, out var old)
                || old.Hash != (sharedPreparation?.MaterialHashes[index] ?? MaterialNativeHash(material));
        }
        if (replace)
        {
            DrainGpuFrames("scene-asset-replacement");
            RestoreRenderViewProgramImages();
            foreach (var mesh in input.Scene.Meshes) EnsureMesh(mesh, prepared?.BorrowsSnapshot == true);
            foreach (var material in input.Scene.Materials) EnsureMaterial(material);
        }
    }
    private void RecordGpuFrameUploads()
    {
        var slot = _recordingGpuFrame; if (slot is null) return;
        MarkGpuInterval("boundary-start");
        bool localImages = slot.Local && _presentation is not null;
        // Two local submissions share the Forward raster attachments, sampled
        // views and mutable scene storage. The other slot's private output is
        // acquired separately. Only a previous write needs publishing. Keep
        // previous readers in the execution scope before discarding attachments.
        const PipelineStageFlags geometry = PipelineStageFlags.VertexInputBit | PipelineStageFlags.VertexShaderBit |
            PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.TransferBit;
        const PipelineStageFlags raster = PipelineStageFlags.ColorAttachmentOutputBit |
            PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        var consumers = geometry | (_pipelineSettings is null ? 0 : PipelineStageFlags.ComputeShaderBit);
        var stages = localImages ? consumers | raster : PipelineStageFlags.AllCommandsBit;
        const AccessFlags writes = AccessFlags.TransferWriteBit | AccessFlags.ShaderWriteBit |
            AccessFlags.DepthStencilAttachmentWriteBit | AccessFlags.ColorAttachmentWriteBit;
        const AccessFlags inputs = AccessFlags.IndexReadBit | AccessFlags.VertexAttributeReadBit |
            AccessFlags.UniformReadBit | AccessFlags.ShaderReadBit | AccessFlags.TransferReadBit;
        const AccessFlags all = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit;
        var boundary = new MemoryBarrier { SType = StructureType.MemoryBarrier,
            SrcAccessMask = localImages ? writes : all,
            DstAccessMask = localImages ? inputs | writes | AccessFlags.DepthStencilAttachmentReadBit |
                AccessFlags.ColorAttachmentReadBit : all };
        _vk.CmdPipelineBarrier(_command, stages, stages, 0, 1, in boundary, 0, null, 0, null);
        MarkGpuInterval("boundary-end");
        int first=slot.Uploads.RecordedCount;
        if(first==slot.Uploads.Count)return;
        int count=slot.Uploads.ByteCount;
        if (slot.Upload is null || slot.Upload.Bytes < (ulong)count)
        {
            var grown=Buffer((ulong)((count + 4095) / 4096 * 4096), BufferUsageFlags.TransferSrcBit);
            if (slot.Upload is not null)
            {
                // Recorded CmdCopyBuffer entries keep their source Handle until this slot's
                // successful Fence, even if another Begin/Record grows the native staging.
                if(first>0)slot.RetainedUploads.Add(slot.Upload);else Free(slot.Upload);
            }
            slot.Upload = grown;
        }
        // One mapping covers the slot's newly appended range. The slot cannot be
        // written again until its fence completes, even if the destination is shared.
        void* mapped = null;
        Check(_vk.MapMemory(_device, slot.Upload.Memory, 0, slot.Upload.Bytes, 0, ref mapped), "MapFrameUploads");
        try
        {
            for (int i = first; i < slot.Uploads.Count; i++)
            {
                var write = slot.Uploads.At(i);
                slot.Uploads.Read(i).CopyTo(new Span<byte>((byte*)mapped + write.SourceOffset, write.Length));
            }
        }
        finally { _vk.UnmapMemory(_device, slot.Upload.Memory); }
        long uploadBytes=0;
        MarkGpuInterval("slot-upload-start");
        for(int i=first;i<slot.Uploads.Count;i++)
        {
            var write=slot.Uploads.At(i);ulong offset=(ulong)write.SourceOffset;
            var copy = new BufferCopy(offset, write.TargetOffset, (ulong)write.Length);
            _vk.CmdCopyBuffer(_command, slot.Upload.Handle, write.Target.Handle, 1, in copy);
            // Source and Post can write the same uniform/instance range during preparation.
            // Preserve the last host write even when staged GPU copies overlap.
            var ordered=new MemoryBarrier{SType=StructureType.MemoryBarrier,
                SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.TransferWriteBit};
            _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.TransferBit,
                0,1,in ordered,0,null,0,null);
            uploadBytes+=write.Length;
        }
        _gpuFrameUploadBytes += uploadBytes;slot.Uploads.Recorded();
        var ready = new MemoryBarrier { SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.TransferWriteBit,
            DstAccessMask = localImages ? inputs | AccessFlags.ShaderWriteBit | AccessFlags.TransferWriteBit : all };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, localImages ? consumers : PipelineStageFlags.AllCommandsBit,
            0, 1, in ready, 0, null, 0, null);
        MarkGpuInterval("slot-upload-end");
    }
    internal void PollGpuFrames()
    {
        if (_poisoned) return;
        while (_pendingGpuFrames.TryPeek(out var slot))
        {
            var status = _vk.GetFenceStatus(_device, slot.Fence);
            if (status == Result.NotReady) return;
            try { Check(status, "GpuFramePoll"); CompleteGpuFrame(slot); }
            catch (Exception error) { Poison("GPU frame completion: " + error.Message); FailGpuFrameTickets(error); throw; }
        }
    }
    internal void DrainGpuFrames(string reason = "renderer-owner-operation")
    {
        if (_recordingGpuFrame is not null) return;
        while (_pendingGpuFrames.Count != 0) WaitForOldestGpuFrame(reason);
    }
    private void WaitForOldestGpuFrame(string reason, long requestingSequence = 0)
    {
        var slot = _pendingGpuFrames.Peek();
        try
        {
            Fence fence = slot.Fence;
            var result = _vk.GetFenceStatus(_device, fence);
            if (result == Result.NotReady)
            {
                _gpuFrameWaits++;
                long latencyFence = LatencyFenceStart();
                long waitStarted = Stopwatch.GetTimestamp();
                result = _vk.WaitForFences(_device, 1, in fence, true, 10_000_000_000);
                long waitTicks = Stopwatch.GetTimestamp() - waitStarted;
                slot.FenceWaitMilliseconds = waitTicks * 1000d / Stopwatch.Frequency;
                LatencyFenceEnd(latencyFence);
                if (slot.Local)
                {
                    slot.FenceWaitReason = reason;
                    slot.FenceRequestedBySequence = requestingSequence == 0 ? _localFrameRequest : requestingSequence;
                    RecordLocalFenceWait(reason, waitTicks, slot.FenceRequestedBySequence, slot.Publication.Info.Sequence);
                }
            }
            Check(result, "GpuFrameDrain");
            CompleteGpuFrame(slot);
        }
        catch (Exception error) { Poison("GPU frame drain: " + error.Message); FailGpuFrameTickets(error); throw; }
    }
    private void CompleteGpuFrame(GpuFrameSlot slot)
    {
        long fenceObserved=FrameTimingClock();
        _completed = slot.Serial;
        _submissions.Add(slot.Serial, slot.Fence.Handle, 0, true);
        if (_submissions.Count > 512) _submissions.RemoveAt(0);
        if (slot.Pipeline is { } pipeline) CompletePendingPipeline(slot, pipeline);
        else slot.Finish!();
        slot.Finish = null; slot.Pipeline = null;
        if(slot.OverlayObservation is{} overlayObservation)_overlayObservation=overlayObservation;
        slot.OverlayObservation=null;
        CollectGpuFrameTiming(slot, fenceObserved);
        CollectLocalGpuInterval(slot);
        if(slot.MeshCopies is{} meshCopies)_ownedMeshCopies!.Commit(meshCopies);
        if(slot.MaterialCopies is{} materialCopies)_ownedMaterialCopies!.Commit(materialCopies);
        slot.MeshCopies=null;slot.MaterialCopies=null;
        slot.Uploads.CompleteFence();ReleaseRetainedGpuUploads(slot);ReleaseRetiredMeshes(slot);
        CompleteFrameRecorder(slot);
        slot.AppearanceReader = null;
        if (slot.Local)
        {
            _readbackResult = null;
            _localReadbackSerial = slot.Serial;
        }
        else _lastReadbackObservation = new([], 0, slot.Serial, slot.Serial);
        long completedAt = Stopwatch.GetTimestamp();
        _pendingGpuFrames.Dequeue(); _gpuFramesCompleted++;
        if (slot.LocalTicket is { } local)
        {
            local.Frame = slot.Publication.Info;
            slot.LocalTicket = null;
            return;
        }
        var completed = new RenderFrameCompletion(slot.RendererId, slot.Publication.Frame,
            _lastReadbackObservation, slot.Enqueued, slot.Started, completedAt, slot.Parameters)
        {
            Temporal = CaptureGpuTemporalState(),
            Execution = _frameTimingEnabled
                ? new(slot.PreparationStarted,slot.AssetsReady,slot.Prepared,slot.SubmittedAt,fenceObserved,completedAt,Stopwatch.Frequency)
                : null
        };
        var ticket = slot.Completion!; slot.Completion = null; ticket.TrySetResult(completed);
    }
    private void FailGpuFrameTickets(Exception error)
    {
        while (_pendingGpuFrames.TryDequeue(out var slot))
        { slot.FailTicket(error); slot.Finish = null; slot.Pipeline = null; slot.MeshCopies=null;slot.MaterialCopies=null;slot.Uploads.FailSubmitted(); }
    }
    private bool CanReplaceMeshBesidePending(GpuFrameSlot slot, MeshTarget old) =>
        slot.Local && !_legacyCpuPreparation && _developmentDonor is null && _gpuSkins.Count == 0 &&
        !_developmentBorrowedBuffers.Contains(old.Vertices);

    /// <summary>
    /// Gives a mesh whose size or topology changed new buffers while a previous frame still draws the old ones.
    /// The new geometry is host-mapped, so it needs no command of its own. A frame rejected afterwards keeps it:
    /// it is an accepted copy of a validated input, and the old buffers stay alive until this slot completes a frame.
    /// </summary>
    private void ReplaceMeshBesidePending(GpuFrameSlot slot, ForwardMesh mesh, MeshTarget old)
    {
        var target = CreateMeshTarget(mesh, "", MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).ToArray(),
            MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).ToArray(), mutable: true);
        target.DeferHash();
        _meshes[mesh.Id] = target;
        slot.RetiredMeshes.Add(old);
        _preparedPreview = null;
    }

    private void ReleaseRetiredMeshes(GpuFrameSlot slot)
    {
        foreach (var mesh in slot.RetiredMeshes) FreeMeshTarget(mesh);
        slot.RetiredMeshes.Clear();
    }

    private void ReleaseRetainedGpuUploads(GpuFrameSlot slot)
    {foreach(var buffer in slot.RetainedUploads)Free(buffer);slot.RetainedUploads.Clear();}
    private void DestroyGpuFrameCommands()
    {
        FailGpuFrameTickets(new RenderContractException("GPU_FRAMES_CLOSED"));
        foreach (var slot in _gpuFrames)
        {
            var uploads=slot.Uploads.Inspect();
            _retiredGpuUploadAppends+=uploads.Appends;_retiredGpuUploadReuses+=uploads.Reuses;
            _retiredGpuUploadGrowths+=uploads.Growths;_retiredGpuUploadCopiedBytes+=uploads.CopiedBytes;
            slot.Uploads.Clear();ReleaseRetainedGpuUploads(slot);ReleaseRetiredMeshes(slot);
            if (slot.Upload is { } upload) Free(upload);
            if (slot.OverlayVertices is { } overlay) Free(overlay);
            if (slot.HudUpload is { } hud) Free(hud);
            foreach (var receipt in slot.GeometryReceipts.Values) Free(receipt);
            foreach (var buffer in slot.RenderViewPostBuffers.Values) Free(buffer);
            if (_forwardLightTargets.Remove(slot, out var lights)) FreeForwardLightTarget(lights);
            if(slot.EffectPool.Handle!=0){_vk.DestroyDescriptorPool(_device,slot.EffectPool,null);Destroyed();foreach(var set in slot.EffectSets.Values)if(set.Handle!=0)Destroyed();}
            if(slot.TimingQueries.Handle!=0){_vk.DestroyQueryPool(_device,slot.TimingQueries,null);Destroyed();}
            DestroyGpuInterval(slot.IntervalCommands);
            if (slot.Fence.Handle != 0) { _vk.DestroyFence(_device, slot.Fence, null); Destroyed(); }
            if (slot.Pool.Handle != 0) { _vk.DestroyCommandPool(_device, slot.Pool, null); Destroyed(); }
        }
        _gpuFrames.Clear();
    }
}
