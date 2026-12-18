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
        => PrepareConnectionCore(connection, false);
    // The local window presenter owns both renderers. This does not relax the
    // public cross-process connection contract above.
    internal void PrepareLocalConnection(SharedGpuConnection connection)
        => PrepareConnectionCore(connection, true);
    internal void AssertCanPrepareLocal()
    {Own();if(_borrowedDevice)throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_REPLACE","A renderer replacement needs WindowPresentPath.SeparateDevice: the swapchain belongs to the current renderer's device.");if(_connection.ProducerProcessId!=Environment.ProcessId || _connection.ConsumerProcessId!=Environment.ProcessId)throw new RenderContractException("GPU_SHARED_RECONNECT_PROCESS");}
    private void PrepareConnectionCore(SharedGpuConnection connection, bool local)
    {
        Own(); ArgumentNullException.ThrowIfNull(connection);
        if (_borrowedDevice) throw new RenderContractException("GPU_PRESENT_RENDERER_DEVICE_REPLACE", "A renderer replacement needs WindowPresentPath.SeparateDevice: the swapchain belongs to the current renderer's device.");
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
                || (local ? connection.ProducerProcessId != Environment.ProcessId : connection.ProducerProcessId == Environment.ProcessId)
                || connection.DeviceUuid != previous.DeviceUuid || connection.DriverUuid != previous.DriverUuid
                || (!local && (connection.Width != previous.Width || connection.Height != previous.Height))
                || (local && !ForwardRenderer.IsWindowResizeExtent((int)connection.Width, (int)connection.Height))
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
    internal SharedGpuRelease PresentPreparedLocal(SharedGpuFrame frame, bool resizeSwapchain = false, bool resolutionChange = false)
    {
        Own(true);var pending=_preparedConnection??throw new RenderContractException("GPU_SHARED_RECONNECT_NOT_PREPARED");
        var previous=_connection;var previousSlots=_slots;long lastSequence=_lastSequence,lastCompleted=_lastCompletedSequence;
        int lastSlot=_lastSlot,lastCompletedSlot=_lastCompletedSlot;
        _connection=pending.Connection;_slots=pending.Slots;_preparedConnection=null;_lastSequence=0;_lastSlot=-1;_lastCompletedSequence=0;_lastCompletedSlot=-1;
        bool fit = _fitOutputToSurface;
        try
        {
            if (resolutionChange) _fitOutputToSurface = true;
            if (resizeSwapchain) Resize(frame.Width, frame.Height);
            return PresentCore(frame, false, false, 1, requirePresent: resolutionChange);
        }
        catch { _fitOutputToSurface = fit; throw; }
        finally{_connection=previous;_slots=previousSlots;_preparedConnection=pending;_lastSequence=lastSequence;_lastSlot=lastSlot;_lastCompletedSequence=lastCompleted;_lastCompletedSlot=lastCompletedSlot;}
    }
    /// <summary>No allocation or submission. Call after producer adoption succeeds, then acknowledge
    /// the retired connection to the producer after this method has destroyed its imports.</summary>
    public void CommitPreparedConnection()
    {
        Own(true);
        var pending = _preparedConnection ?? throw new RenderContractException("GPU_SHARED_RECONNECT_NOT_PREPARED");
        var previous = _slots;
        bool extentChanged=pending.Connection.Width!=_connection.Width || pending.Connection.Height!=_connection.Height;
        _connection = pending.Connection; _slots = pending.Slots; _preparedConnection = null;
        DestroyConnectionSlots(previous); _connectionReplacements++;
        // Preparation already drained Present contexts and waited for the
        // device. Retire a size-dependent diagnostic buffer only on commit.
        if(extentChanged && _diagnosticBuffer.Handle!=0)
        {
            _vk.DestroyBuffer(_device,_diagnosticBuffer,null);Destroyed();_diagnosticBuffer=default;
            if(_diagnosticMemory.Handle!=0){_vk.FreeMemory(_device,_diagnosticMemory,null);Destroyed();_diagnosticMemory=default;}
            _allocation-=(long)_diagnosticAllocation;_diagnosticAllocation=0;
        }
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
            if (slot.Borrowed) continue;
            if (slot.Ready.Handle != 0) { _vk.DestroySemaphore(_device, slot.Ready, null); Destroyed(); }
            if (slot.Released.Handle != 0) { _vk.DestroySemaphore(_device, slot.Released, null); Destroyed(); }
            if (slot.Image.Handle != 0) { _vk.DestroyImage(_device, slot.Image, null); Destroyed(); }
            if (slot.Memory.Handle != 0) { _vk.FreeMemory(_device, slot.Memory, null); Destroyed(); _allocation -= (long)slot.Allocation; }
        }
        slots.Clear();
    }
}
