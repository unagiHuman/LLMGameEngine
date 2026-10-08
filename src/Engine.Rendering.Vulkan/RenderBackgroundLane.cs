using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// Bound simultaneous Capture/candidate/retirement workers before spawning a thread or allocating a private GPU device.
internal sealed class RenderBackgroundLane : IDisposable
{
    private static int busy;
    private bool released;
    internal static RenderBackgroundLane Acquire()
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) throw new RenderContractException("RENDER_BACKGROUND_BUSY");
        return new();
    }
    public void Dispose() { if (released) return; released = true; Volatile.Write(ref busy, 0); }
}

public sealed unsafe partial class ForwardRenderer
{
    internal sealed record IdleTransfer(ForwardRenderer Renderer, object Token);
    private object? _idleTransferToken;
    internal void RequireIdleTransfer()
    {
        Own();
        if (_initializing || _gpuPresentation || _sharedConnection is not null || _sharedSlots.Count != 0
            || _submitted != _completed || _gpuProfileActive || _latencyActive)
            throw new RenderContractException("RENDER_OWNER_TRANSFER_NOT_IDLE");
    }
    internal IdleTransfer DetachIdle()
    {
        RequireIdleTransfer(); var token = new object(); _idleTransferToken = token;
        Volatile.Write(ref _ownerThread, 0); return new(this, token);
    }
    internal IdleTransfer DetachUnsharedIdle()
    {
        Own();
        if (_initializing || _sharedConnection is not null || _sharedSlots.Count != 0 || _submitted != _completed || _gpuProfileActive || _latencyActive)
            throw new RenderContractException("RENDER_OWNER_TRANSFER_NOT_IDLE");
        return DetachTicket();
    }
    // A shared producer may retire only after its consumer has destroyed imports and acknowledged all released slots.
    // Unimported candidate duplicates remain producer-owned and are revoked by Dispose.
    internal IdleTransfer DetachForRetirement(Guid? retiredConsumerConnection)
    {
        RequireRetirement(retiredConsumerConnection); return DetachTicket();
    }
    internal void RequireRetirement(Guid? retiredConsumerConnection)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_ownerThread != Environment.CurrentManagedThreadId) throw new RenderContractException("RENDER_THREAD");
        if (_initializing || _gpuProfileActive || _latencyActive || _submitted != _completed && !_poisoned)
            throw new RenderContractException("RENDER_OWNER_TRANSFER_NOT_IDLE");
        if (_sharedImported && (_sharedConnection?.Id != retiredConsumerConnection || _sharedSlots.Any(s => s.Outstanding)))
            throw new RenderContractException("GPU_SHARED_RETIRE_ACK_REQUIRED");
    }
    private IdleTransfer DetachTicket()
    {
        var token = new object(); _idleTransferToken = token;
        Volatile.Write(ref _ownerThread, 0); return new(this, token);
    }
    internal void AdoptIdle(IdleTransfer transfer)
    {
        if (!ReferenceEquals(transfer.Renderer, this) || !ReferenceEquals(_idleTransferToken, transfer.Token)
            || Interlocked.CompareExchange(ref _ownerThread, Environment.CurrentManagedThreadId, 0) != 0)
            throw new RenderContractException("RENDER_OWNER_TRANSFER_TICKET");
        _idleTransferToken = null;
    }
}
