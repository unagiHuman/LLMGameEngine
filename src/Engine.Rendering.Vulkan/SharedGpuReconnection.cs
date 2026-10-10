using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class SharedGpuPresenter
{
    private sealed record PreparedConnection(SharedGpuConnection Connection, List<ConsumerSlot> Slots);
    private PreparedConnection? _preparedConnection;
    private long _connectionReplacements;
    public long ConnectionReplacements => _connectionReplacements;

    /// <summary>Import another producer's same-device, same-extent images without replacing the window or swapchain.
    /// After owner/process guards accept the call, received handles are adopted even on import failure.
    /// A failed import preserves the previous connection.</summary>
    public void ReplaceConnection(SharedGpuConnection connection)
    { PrepareConnection(connection); CommitPreparedConnection(); }

    /// <summary>Adopts and imports new handles while retaining the active imports. Presentation is
    /// suspended until Commit/Cancel. A rejected producer transaction can cancel without losing the old connection.</summary>
    public void PrepareConnection(SharedGpuConnection connection)
    {
        Own(); ArgumentNullException.ThrowIfNull(connection);
        if (connection.ConsumerProcessId != Environment.ProcessId || connection.ProducerProcessId != _connection.ProducerProcessId)
            throw new RenderContractException("GPU_SHARED_RECONNECT_PROCESS");
        var descriptors = connection.Slots?.ToArray() ?? [];
        var received = descriptors.Where(s => s is not null).SelectMany(s => new[] { s.MemoryHandle, s.ReadyHandle, s.ReleasedHandle })
            .Where(h => h > 0).ToHashSet();
        var previous = _connection; var previousSlots = _slots; var previousPending = _pendingHandles;
        _slots = []; _pendingHandles = received; _opened += received.Count;
        try
        {
            if (connection.Id == Guid.Empty || connection.Id == previous.Id || connection.ConsumerProcessId != Environment.ProcessId
                || connection.ProducerProcessId == Environment.ProcessId || connection.DeviceUuid != previous.DeviceUuid
                || connection.DriverUuid != previous.DriverUuid || connection.Width != previous.Width || connection.Height != previous.Height
                || descriptors.Length != 3 || received.Count != 9
                || descriptors.Where((s, i) => s is null || s.Index != i || s.AllocationSize == 0 || s.MemoryHandle <= 0 || s.ReadyHandle <= 0 || s.ReleasedHandle <= 0).Any())
                throw new RenderContractException("GPU_SHARED_RECONNECT_METADATA");
            DrainPresentContexts(); SharedGpuNative.Check(_vk.DeviceWaitIdle(_device), "ReconnectIdle");
            _connection = connection with { Slots = descriptors };
            ImportSlots();
        }
        catch
        {
            DestroyConnectionSlots(_slots); ClosePending();
            _connection = previous; _slots = previousSlots; _pendingHandles = previousPending;
            throw;
        }
        _preparedConnection = new(_connection, _slots);
        _connection = previous; _slots = previousSlots; _pendingHandles = previousPending;
    }
    /// <summary>No allocation or submission. Call after producer adoption succeeds, then acknowledge
    /// the retired connection to the producer after this method has destroyed its imports.</summary>
    public void CommitPreparedConnection()
    {
        Own(true);
        var pending = _preparedConnection ?? throw new RenderContractException("GPU_SHARED_RECONNECT_NOT_PREPARED");
        var previous = _slots;
        _connection = pending.Connection; _slots = pending.Slots; _preparedConnection = null;
        DestroyConnectionSlots(previous); _connectionReplacements++;
        _lastSequence = 0; _lastSlot = -1; _lastCompletedSequence=0;_lastCompletedSlot=-1;_diagnosticRgba = null; _diagnosticSequence = 0;
    }
    public void CancelPreparedConnection()
    {
        Own(true); if (_preparedConnection is not { } pending) return;
        _preparedConnection = null; DestroyConnectionSlots(pending.Slots);
    }

    private void DestroyConnectionSlots(List<ConsumerSlot> slots)
    {
        foreach (var slot in slots)
        {
            if (slot.Ready.Handle != 0) { _vk.DestroySemaphore(_device, slot.Ready, null); Destroyed(); }
            if (slot.Released.Handle != 0) { _vk.DestroySemaphore(_device, slot.Released, null); Destroyed(); }
            if (slot.Image.Handle != 0) { _vk.DestroyImage(_device, slot.Image, null); Destroyed(); }
            if (slot.Memory.Handle != 0) { _vk.FreeMemory(_device, slot.Memory, null); Destroyed(); _allocation -= (long)slot.Allocation; }
        }
        slots.Clear();
    }
}
