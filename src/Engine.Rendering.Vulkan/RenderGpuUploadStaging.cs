using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owner-thread CPU upload storage. StorageBytes excludes native staging allocations.
/// Appends/CopiedBytes count accepted CPU snapshots, including later failed recordings.
/// DirectWriteCalls/DirectWriteBytes describe writes outside a GPU frame slot.</summary>
public sealed record RenderGpuUploadObservation(int OwnerThreadId, string Mode, int SlotCount,
    int WriteCount, int WriteCapacity, int PendingSlots, int TerminalSlots, long Appends, long Reuses,
    long Growths, long StorageBytes, long CopiedBytes, long DirectWriteCalls, long DirectWriteBytes);

internal readonly record struct RenderGpuUploadStorageObservation(int Count, int Capacity, bool Pending,
    bool Terminal, long Appends, long Reuses, long Growths, long StorageBytes, long CopiedBytes);

// A slot owns both its CPU snapshot storage and ordered metadata until successful Fence
// completion. It never lends a mutable array or accepts a replacement while pending/terminal.
// The native upload buffer has a separate lifetime, handled by the renderer's slot.
internal sealed class RenderGpuUploadStaging<TTarget>(bool legacySnapshots,Action<long>? memoryDelta=null,int maximumFrameBytes=64*1024*1024) where TTarget : class
{
    internal const int MaximumFrameBytes = 64 * 1024 * 1024;
    internal readonly record struct Write(TTarget Target, ulong TargetOffset, int SourceOffset, int Length,
        byte[]? Snapshot);
    private enum State { Idle, Recording, Pending, Terminal, Retired }
    private readonly int ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly List<Write> writes = [];
    private byte[] storage = [];
    private int bytes, recorded;
    private State state;
    private long appends, reuses, growths, copiedBytes;

    internal int Count { get { Own(); return writes.Count; } }
    internal int RecordedCount { get { Own(); return recorded; } }
    internal int ByteCount { get { Own(); return bytes; } }

    internal void BeginFrame()
    {
        Own(); Require(State.Idle); state = State.Recording;
    }

    internal void Append(TTarget target, ulong targetOffset, ulong targetBytes, ReadOnlySpan<byte> source,
        Dictionary<int, uint>? cubeMipCounts = null)
    {
        Own(); Require(State.Recording); ArgumentNullException.ThrowIfNull(target);
        if (targetOffset > targetBytes || (ulong)source.Length > targetBytes - targetOffset)
            throw new RenderContractException("GPU_BUFFER_BOUNDS");
        if ((targetOffset & 3) != 0 || (source.Length & 3) != 0)
            throw new RenderContractException("GPU_FRAMES_UPLOAD_ALIGNMENT");
        if (source.Length > maximumFrameBytes - bytes)
            throw new RenderContractException("GPU_FRAMES_UPLOAD_BUDGET");
        if (source.Length == 0) return;
        int next = bytes + source.Length;
        writes.EnsureCapacity(writes.Count + 1);
        byte[]? snapshot = null;
        if (legacySnapshots) { memoryDelta?.Invoke(source.Length);try{snapshot = source.ToArray();}catch{memoryDelta?.Invoke(-source.Length);throw;}growths++; }
        else
        {
            if (next > storage.Length)
            {
                int capacity = storage.Length == 0 ? Math.Min(4096,maximumFrameBytes) : storage.Length;
                while (capacity < next) capacity = (int)Math.Min(maximumFrameBytes,(long)capacity*2);
                memoryDelta?.Invoke(capacity);byte[] grown;try{grown = new byte[capacity];}catch{memoryDelta?.Invoke(-capacity);throw;}storage.AsSpan(0, bytes).CopyTo(grown);int oldCapacity=storage.Length;storage = grown;memoryDelta?.Invoke(-oldCapacity);growths++;
            }
            else reuses++;
            source.CopyTo(storage.AsSpan(bytes, source.Length));
        }
        // Patch the slot-owned snapshot before recording. Never mutate a
        // binding's template or a previous slot still waiting for its fence.
        if (cubeMipCounts is not null)
        {
            Span<byte> destination = snapshot is null ? storage.AsSpan(bytes, source.Length) : snapshot;
            foreach (var (offset, count) in cubeMipCounts)
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(destination.Slice(offset, sizeof(float)), count);
        }
        writes.Add(new(target, targetOffset, bytes, source.Length, snapshot));
        bytes = next; appends++; copiedBytes += source.Length;
    }

    internal Write At(int index) { Own(); return writes[index]; }
    internal ReadOnlySpan<byte> Read(int index)
    {
        Own(); var write = writes[index];
        return legacySnapshots ? write.Snapshot! : storage.AsSpan(write.SourceOffset, write.Length);
    }
    // A second Begin/Record sees only new appends, retaining the first snapshots for the
    // same slot's Fence. The renderer retains any native buffer referenced by an earlier record.
    internal void Recorded() { Own(); Require(State.Recording); recorded = writes.Count; }

    internal void MarkSubmitted()
    {
        Own(); Require(State.Recording);
        if(recorded!=writes.Count)throw new RenderContractException("GPU_FRAMES_UPLOAD_UNRECORDED");
        state = State.Pending;
    }

    internal void CompleteFence()
    {
        Own(); Require(State.Pending); Reset(); state = State.Idle;
    }

    internal void AbortBeforeSubmit()
    {
        Own(); Require(State.Recording); Reset(); state = State.Idle;
    }

    // Native Submit is authoritative: an exception before MarkSubmitted can still occur
    // after QueueSubmit accepted the command. Terminal sealing preserves those snapshots.
    internal void FailSubmitted()
    {
        Own();
        if (state == State.Retired) throw new RenderContractException("GPU_FRAMES_UPLOAD_STATE");
        state = State.Terminal;
    }

    // Called only by the renderer's private teardown after native idle/device-loss retirement
    // has made retained command buffers safe to destroy. This helper creates no native proof;
    // unlike successful CompleteFence, Clear never authorizes another frame on this slot.
    internal void Clear()
    {
        Own(); Reset(); memoryDelta?.Invoke(-storage.Length);storage = []; writes.Capacity = 0; state = State.Retired;
    }

    internal RenderGpuUploadStorageObservation Inspect()
    {
        Own(); return new(writes.Count, writes.Capacity, state == State.Pending, state == State.Terminal,
            appends, reuses, growths, legacySnapshots ? bytes : storage.Length, copiedBytes);
    }

    private void Reset() { if(legacySnapshots)memoryDelta?.Invoke(-bytes);writes.Clear(); bytes = recorded = 0; }
    private void Require(State expected)
    { if (state != expected) throw new RenderContractException("GPU_FRAMES_UPLOAD_STATE"); }
    private void Own()
    {
        if (Environment.CurrentManagedThreadId != ownerThreadId)
            throw new RenderContractException("RENDER_THREAD");
    }
}
