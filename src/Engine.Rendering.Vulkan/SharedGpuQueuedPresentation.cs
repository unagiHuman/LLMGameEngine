using Silk.NET.Vulkan;
using VkSemaphore = Silk.NET.Vulkan.Semaphore;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class SharedGpuPresenter
{
    private const int QueuedPresentContexts = 3;

    /// <summary>Whether a window copy can be queued right behind its draw. The slot's Ready semaphore orders the two
    /// on the renderer's own queue, so the owner need not see the draw fence first. Windows and iOS keep their present
    /// order until this route is measured there.</summary>
    internal bool QueuesLocalFrames => _borrowedDevice && _dxgi is null && OperatingSystem.IsMacOS();

    /// <summary>Queue the window copy and the present of a draw that was just submitted, and return without waiting.
    /// Otherwise the copy would queue behind the next draw and appear one frame late.</summary>
    internal void QueueLocalFrame(LocalGpuFrame frame)
    {
        PreparePipelinedPresentation(QueuedPresentContexts);
        PresentCore(frame, false, true, QueuedPresentContexts, null, queued: true);
    }

    /// <summary>Wait until the queued copy has read its shared slot and return the release receipt.</summary>
    internal LocalGpuRelease CompleteQueuedFrame(LocalGpuFrame frame)
    {
        Own();
        foreach (var context in _presentContexts)
        {
            if (!context.CopyPending || context.ConnectionId != frame.ConnectionId || context.Sequence != frame.Sequence) continue;
            CompleteQueuedCopy(context);
            return new LocalGpuRelease(_connection.Id, frame.Slot, frame.Sequence, Environment.ProcessId);
        }
        throw new RenderContractException("GPU_SHARED_RELEASE_SEQUENCE");
    }

    /// <summary>Read back the newest queued frame. Its slot keeps the image until the release is acknowledged.</summary>
    internal void CaptureQueuedFrame(LocalGpuFrame frame)
    {
        Own();
        if (frame.Sequence != _lastSequence) throw new RenderContractException("GPU_SHARED_DIAGNOSTIC_NOT_REQUESTED");
        EnsureDiagnosticBuffer();
        var image = _slots[frame.Slot].Image;
        SharedGpuNative.Check(_vk.ResetCommandBuffer(_command, 0), "PresenterResetCommand");
        var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
        SharedGpuNative.Check(_vk.BeginCommandBuffer(_command, in begin), "PresenterBegin");
        SharedGpuNative.Barrier(_vk, _command, image, ImageLayout.General, ImageLayout.TransferSrcOptimal, SharedGpuNative.IgnoredFamily,
            SharedGpuNative.IgnoredFamily, 0, AccessFlags.TransferReadBit, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit);
        RecordDiagnosticCopy(image);
        SharedGpuNative.Barrier(_vk, _command, image, ImageLayout.TransferSrcOptimal, ImageLayout.General, SharedGpuNative.IgnoredFamily,
            SharedGpuNative.IgnoredFamily, AccessFlags.TransferReadBit, 0, PipelineStageFlags.TransferBit, PipelineStageFlags.BottomOfPipeBit);
        SharedGpuNative.Check(_vk.EndCommandBuffer(_command), "PresenterEnd");
        Fence fence = _fence;
        CommandBuffer command = _command;
        var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &command };
        SharedGpuNative.Check(_vk.ResetFences(_device, 1, in fence), "PresenterResetFence");
        SharedGpuNative.Check(_vk.QueueSubmit(_queue, 1, in submit, fence), "PresenterSubmit");
        _submitted++;
        CompletePresentCopy(fence);
        ReadDiagnostic(frame.Sequence);
    }

    // Each queued copy owns its command, copy fence and acquire semaphore until the copy completes.
    private void PrepareQueuedCopy(PresentContext context)
    {
        if (context.CopyPending) CompleteQueuedCopy(context);
        if (context.Acquired.Handle != 0) return;
        if (context.Command.Handle == 0)
        {
            var allocate = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo, CommandPool = _pool,
                Level = CommandBufferLevel.Primary, CommandBufferCount = 1 };
            SharedGpuNative.Check(_vk.AllocateCommandBuffers(_device, in allocate, out context.Command), "PresenterCommand");
        }
        if (context.CopyFence.Handle == 0)
        {
            var fence = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
            SharedGpuNative.Check(_vk.CreateFence(_device, in fence, null, out context.CopyFence), "PresenterFence");
            Created();
        }
        var semaphore = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        SharedGpuNative.Check(_vk.CreateSemaphore(_device, in semaphore, null, out context.Acquired), "PresenterAcquire");
        Created();
    }

    private void CompleteQueuedCopy(PresentContext context)
    {
        Fence fence = context.CopyFence;
        SharedGpuNative.Check(_vk.WaitForFences(_device, 1, in fence, true, 10_000_000_000), "PresenterFenceWait");
        context.CopyPending = false;
        _completed = Math.Max(_completed, context.CopySubmit);
    }

    private void DestroyQueuedCopy(PresentContext context)
    {
        if (context.Acquired.Handle != 0) { _vk.DestroySemaphore(_device, context.Acquired, null); Destroyed(); context.Acquired = default; }
        if (context.CopyFence.Handle != 0) { _vk.DestroyFence(_device, context.CopyFence, null); Destroyed(); context.CopyFence = default; }
        context.CopyPending = false;
    }
}
