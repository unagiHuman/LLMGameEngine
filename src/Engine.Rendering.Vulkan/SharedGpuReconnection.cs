using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class SharedGpuPresenter
{
    /// <summary>Import another producer's same-device, same-extent images without replacing the window or swapchain.
    /// All received handles are adopted, including on failure. A failed import preserves the previous connection.</summary>
    public void ReplaceConnection(SharedGpuConnection connection)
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
            WaitPresent(); SharedGpuNative.Check(_vk.DeviceWaitIdle(_device), "ReconnectIdle");
            _connection = connection with { Slots = descriptors };
            ImportSlots();
        }
        catch
        {
            DestroyConnectionSlots(_slots); ClosePending();
            _connection = previous; _slots = previousSlots; _pendingHandles = previousPending;
            throw;
        }
        DestroyConnectionSlots(previousSlots);
        _lastSequence = 0; _lastSlot = -1; _diagnosticRgba = null; _diagnosticSequence = 0;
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
