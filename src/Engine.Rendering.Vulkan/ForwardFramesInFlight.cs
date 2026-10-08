using System.Diagnostics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record RenderGpuInFlightObservation(int Capacity, int Pending, int PeakPending,
    long SubmittedFrames, long CompletedFrames, int SubmissionsBeforeFirstCompletion,
    long UploadAllocationBytes, long UploadBytes, long OwnerFenceWaits);

public sealed unsafe partial class ForwardRenderer
{
    private sealed class GpuFrameSlot
    {
        internal CommandPool Pool; internal CommandBuffer Command; internal Fence Fence;
        internal NativeBuffer? Upload;
        internal readonly List<(NativeBuffer Target, ulong Offset, byte[] Bytes)> Writes = [];
        internal TaskCompletionSource<RenderFrameCompletion>? Completion;
        internal SharedGpuPublication Publication;
        internal Action? Finish;
        internal long Serial, RendererId, Enqueued, Started;
        internal int Parameters;
        internal bool Submitted;
    }
    private readonly List<GpuFrameSlot> _gpuFrames = [];
    private readonly Queue<GpuFrameSlot> _pendingGpuFrames = new(2);
    private GpuFrameSlot? _recordingGpuFrame;
    private int _gpuFramesPeak, _gpuFramesBeforeFirstCompletion;
    private long _gpuFramesSubmitted, _gpuFramesCompleted, _gpuFrameUploadBytes, _gpuFrameWaits;
    internal bool HasPendingGpuFrames => _pendingGpuFrames.Count != 0;
    internal void ConfigureGpuFramesInFlight(int capacity)
    {
        Own(); if (capacity == 1) return;
        if (capacity != 2) throw new RenderContractException("GPU_FRAMES_CAPACITY");
        if (!_gpuPresentation || !FusedDeferredFrame) throw new RenderContractException("GPU_FRAMES_FUSED_DEFERRED_REQUIRED");
        if (_colorHistories.Count != 0 || _usesMotion) throw new RenderContractException("GPU_FRAMES_TEMPORAL_UNSUPPORTED");
        if (HasGeneratedGeometry) throw new RenderContractException("GPU_FRAMES_GEOMETRY_GUARD_UNSUPPORTED");
        if (_computeReuse.Count != 0) throw new RenderContractException("GPU_FRAMES_RETAINED_CACHE_UNSUPPORTED");
        if (_gpuProfileEnabled) throw new RenderContractException("GPU_FRAMES_PROFILE_UNSUPPORTED");
        if (_legacySharedCopy || _legacyCpuPreparation) throw new RenderContractException("GPU_FRAMES_LEGACY_UNSUPPORTED");
        for (int i = 0; i < capacity; i++)
        {
            var slot = new GpuFrameSlot(); _gpuFrames.Add(slot);
            var create = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo,
                QueueFamilyIndex = DeviceInfo.QueueFamily, Flags = CommandPoolCreateFlags.ResetCommandBufferBit };
            Check(_vk.CreateCommandPool(_device, in create, null, out slot.Pool), "FramePool"); Created();
            var allocate = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo,
                CommandPool = slot.Pool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1 };
            Check(_vk.AllocateCommandBuffers(_device, in allocate, out slot.Command), "FrameCommand");
            var fence = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
            Check(_vk.CreateFence(_device, in fence, null, out slot.Fence), "FrameFence"); Created();
        }
    }
    internal RenderGpuInFlightObservation InspectGpuInFlight()
    {
        Own(); return new(_gpuFrames.Count == 0 ? 1 : _gpuFrames.Count, _pendingGpuFrames.Count,
            _gpuFramesPeak, _gpuFramesSubmitted, _gpuFramesCompleted, _gpuFramesBeforeFirstCompletion,
            _gpuFrames.Sum(s => (long)(s.Upload?.Allocation ?? 0)), _gpuFrameUploadBytes, _gpuFrameWaits);
    }
    internal Task<RenderFrameCompletion> SubmitGpuFrame(RenderFramePacket packet, long id, long enqueued)
    {
        ValidateCompositionFrame(_pipelinePaths!.ColorPipeline!, packet.Scene, packet.SceneId);
        var prepared = packet.Scene.CopyForRendering();
        return SubmitGpuFrame(prepared.Input, packet.Sequence, packet.OwnedParameterUpdates, id, enqueued, prepared);
    }
    internal Task<RenderFrameCompletion> SubmitGpuFrame(RenderForwardFramePacket packet, long id, long enqueued)
        => SubmitGpuFrame(packet.OwnedInput, packet.Sequence, [], id, enqueued, null);
    private Task<RenderFrameCompletion> SubmitGpuFrame(ForwardFrameInput input, long sequence,
        IReadOnlyList<RenderShaderParameterUpdate> parameters, long id, long enqueued, RenderSceneFrame.RenderInput? prepared)
    {
        Own();
        // A caller may configure three CPU admission slots with two native slots.
        // Backpressure the owner instead of rejecting an already accepted frame.
        if (_gpuFrames.All(s => s.Completion is not null)) DrainGpuFrames();
        var slot = _gpuFrames.First(s => s.Completion is null);
        // Resource/layout replacement and new asset uploads run only with no pending native users.
        // Values-only updates below are captured into private bytes for this frame's GPU upload.
        PrepareGpuFrameAssets(input);
        var command = _command; var fence = _fence;
        slot.Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        slot.RendererId = id; slot.Enqueued = enqueued; slot.Started = Stopwatch.GetTimestamp();
        slot.Parameters = parameters.Count; slot.Submitted = false; slot.Writes.Clear(); slot.Finish = null;
        _command = slot.Command; _fence = slot.Fence; _recordingGpuFrame = slot;
        try
        {
            slot.Publication = ReserveSharedGpuPublication(sequence);
            foreach (var update in parameters) SetShaderParameters(update.PassId, update.Values);
            // Parameter operations are individually accepted, not an all-pass transaction.
            // Resend accepted values so a previous unsubmitted recording cannot leave
            // CPU inspection ahead of the native buffer contents.
            foreach(var pass in _pipelinePaths!.ColorPipeline!.Passes.Where(p=>p.Shader is not null))
                SetColorUniforms(pass.Id,_colorUniformValues[pass.Id]);
            ExecutePipelineCore(input, false, true, false, slot.Publication, prepared);
            if (!slot.Submitted || slot.Finish is null) throw new RenderContractException("GPU_FRAMES_NOT_SUBMITTED");
            var ticket = slot.Completion.Task;
            _pendingGpuFrames.Enqueue(slot); _gpuFramesSubmitted++;
            _gpuFramesPeak = Math.Max(_gpuFramesPeak, _pendingGpuFrames.Count);
            if (_gpuFramesCompleted == 0) _gpuFramesBeforeFirstCompletion++;
            return ticket;
        }
        catch (Exception error)
        {
            _frameUniformUploaded = false; _uploadedInstancePayload = null;
            foreach(var material in _materials.Values)material.ValueHash="";
            slot.Writes.Clear(); slot.Finish = null; slot.Completion.TrySetException(error); slot.Completion = null;
            if (slot.Submitted) { Poison("GPU frame failed after Submit: " + error.Message); FailGpuFrameTickets(error); }
            throw;
        }
        finally { _recordingGpuFrame = null; _command = command; _fence = fence; }
    }
    private void PrepareGpuFrameAssets(ForwardFrameInput input)
    {
        ForwardFrameValidation.Validate(input); ValidateMaterialPrograms(input.Scene);
        if (_meshes.Keys.Concat(input.Scene.Meshes.Select(m => m.Id)).Distinct(StringComparer.Ordinal).Count() > 128
            || _materials.Keys.Concat(input.Scene.Materials.Select(m => m.Id)).Distinct(StringComparer.Ordinal).Count() > 128)
            throw new RenderContractException("GPU_CACHE_CAPACITY");
        bool replace = input.Scene.Meshes.Any(m => !_meshes.TryGetValue(m.Id, out var old)
            || !System.Runtime.InteropServices.MemoryMarshal.AsBytes(m.Vertices.AsSpan()).SequenceEqual(old.VertexBytes)
            || !System.Runtime.InteropServices.MemoryMarshal.AsBytes(m.Indices.AsSpan()).SequenceEqual(old.IndexBytes))
            || input.Scene.Materials.Any(m => !_materials.TryGetValue(m.Id, out var old) || old.Hash != MaterialNativeHash(m));
        if (replace)
        {
            DrainGpuFrames(); foreach (var mesh in input.Scene.Meshes) EnsureMesh(mesh);
            foreach (var material in input.Scene.Materials) EnsureMaterial(material);
        }
    }
    private void RecordGpuFrameUploads()
    {
        var slot = _recordingGpuFrame; if (slot is null) return;
        var boundary = new MemoryBarrier { SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit,
            DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.AllCommandsBit,
            0, 1, in boundary, 0, null, 0, null);
        int count = slot.Writes.Sum(w => w.Bytes.Length);
        if (count == 0) return;
        if (count > 64 * 1024 * 1024) throw new RenderContractException("GPU_FRAMES_UPLOAD_BUDGET");
        if (slot.Upload is null || slot.Upload.Bytes < (ulong)count)
        {
            if (slot.Upload is not null) Free(slot.Upload);
            slot.Upload = Buffer((ulong)((count + 4095) / 4096 * 4096), BufferUsageFlags.TransferSrcBit);
        }
        ulong offset = 0;
        foreach (var write in slot.Writes)
        {
            WriteImmediate(slot.Upload, write.Bytes, offset);
            var copy = new BufferCopy(offset, write.Offset, (ulong)write.Bytes.Length);
            _vk.CmdCopyBuffer(_command, slot.Upload.Handle, write.Target.Handle, 1, in copy);
            // Source and Post can write the same uniform/instance range during preparation.
            // Preserve the last host write even when staged GPU copies overlap.
            var ordered=new MemoryBarrier{SType=StructureType.MemoryBarrier,
                SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.TransferWriteBit};
            _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.TransferBit,
                0,1,in ordered,0,null,0,null);
            offset += (ulong)write.Bytes.Length;
        }
        _gpuFrameUploadBytes += count; slot.Writes.Clear();
        var ready = new MemoryBarrier { SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit,
            0, 1, in ready, 0, null, 0, null);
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
    internal void DrainGpuFrames()
    {
        if (_recordingGpuFrame is not null) return;
        while (_pendingGpuFrames.TryPeek(out var slot))
        {
            try
            {
                Fence fence = slot.Fence; _gpuFrameWaits++;
                Check(_vk.WaitForFences(_device, 1, in fence, true, 10_000_000_000), "GpuFrameDrain");
                CompleteGpuFrame(slot);
            }
            catch (Exception error) { Poison("GPU frame drain: " + error.Message); FailGpuFrameTickets(error); throw; }
        }
    }
    private void CompleteGpuFrame(GpuFrameSlot slot)
    {
        _completed = slot.Serial;
        _submissions.Add(new(slot.Serial, slot.Fence.Handle, 0, true));
        if (_submissions.Count > 512) _submissions.RemoveAt(0);
        slot.Finish!(); slot.Finish = null;
        _lastReadbackObservation = new([], 0, slot.Serial, slot.Serial);
        var completed = new RenderFrameCompletion(slot.RendererId, slot.Publication.Frame,
            _lastReadbackObservation, slot.Enqueued, slot.Started, Stopwatch.GetTimestamp(), slot.Parameters);
        _pendingGpuFrames.Dequeue(); _gpuFramesCompleted++;
        var ticket = slot.Completion!; slot.Completion = null; ticket.TrySetResult(completed);
    }
    private void FailGpuFrameTickets(Exception error)
    {
        while (_pendingGpuFrames.TryDequeue(out var slot))
        { slot.Completion?.TrySetException(error); slot.Completion = null; slot.Finish = null; slot.Writes.Clear(); }
    }
    private void DestroyGpuFrameCommands()
    {
        FailGpuFrameTickets(new RenderContractException("GPU_FRAMES_CLOSED"));
        foreach (var slot in _gpuFrames)
        {
            if (slot.Fence.Handle != 0) { _vk.DestroyFence(_device, slot.Fence, null); Destroyed(); }
            if (slot.Pool.Handle != 0) { _vk.DestroyCommandPool(_device, slot.Pool, null); Destroyed(); }
        }
        _gpuFrames.Clear();
    }
}
