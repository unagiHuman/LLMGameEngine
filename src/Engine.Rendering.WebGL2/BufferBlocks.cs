using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

// Small device-local buffers share blocks of memory. A memory allocation of its own takes at least 64 KiB on Windows, whatever
// the buffer's size, and a device offers a limited number of them (often 4096): a page with thousands of small geometries
// spent more on that than on their data. Render thread only.
sealed class BufferBlocks(Gpu gpu) : IDisposable {
    public const ulong Largest = 1 << 20;
    const ulong BlockSize = 8 << 20, Step = 256;
    sealed class Block {
        public DeviceMemory Memory; public uint Types; public ulong Room;
        public readonly List<(ulong Offset, ulong Size)> Free = new(); // by offset, no two of them adjacent
    }
    readonly List<Block> blocks = new();
    readonly Dictionary<ulong, (Block Block, ulong Offset, ulong Size)> used = new();

    public bool Holds(ulong buffer) => used.ContainsKey(buffer);

    public (DeviceMemory, ulong) Take(ulong buffer, MemoryRequirements req) {
        ulong align = Math.Max(req.Alignment, Step), size = (req.Size + Step - 1) / Step * Step;
        foreach (var b in blocks)
            if (b.Types == req.MemoryTypeBits && b.Room >= size && TryTake(b, buffer, size, align, out ulong at)) return (b.Memory, at);
        var made = new Block { Memory = gpu.AllocateBlock(req, BlockSize), Types = req.MemoryTypeBits, Room = BlockSize };
        made.Free.Add((0, BlockSize)); blocks.Add(made);
        TryTake(made, buffer, size, align, out ulong first);
        return (made.Memory, first);
    }
    bool TryTake(Block b, ulong buffer, ulong size, ulong align, out ulong at) {
        for (int i = 0; i < b.Free.Count; i++) {
            var (offset, room) = b.Free[i];
            at = (offset + align - 1) / align * align;
            ulong before = at - offset;
            if (before + size > room) continue;
            ulong after = room - before - size;
            if (before > 0 && after > 0) { b.Free[i] = (offset, before); b.Free.Insert(i + 1, (at + size, after)); }
            else if (before > 0) b.Free[i] = (offset, before);
            else if (after > 0) b.Free[i] = (at + size, after);
            else b.Free.RemoveAt(i);
            b.Room -= size; used.Add(buffer, (b, at, size));
            return true;
        }
        at = 0; return false;
    }
    // False: the buffer has memory of its own.
    public bool Release(ulong buffer) {
        if (!used.Remove(buffer, out var e)) return false;
        var free = e.Block.Free; ulong offset = e.Offset, size = e.Size;
        int lo = 0, hi = free.Count;
        while (lo < hi) { int mid = (lo + hi) / 2; if (free[mid].Offset < offset) lo = mid + 1; else hi = mid; }
        if (lo < free.Count && offset + size == free[lo].Offset) { size += free[lo].Size; free.RemoveAt(lo); }
        if (lo > 0 && free[lo - 1].Offset + free[lo - 1].Size == offset) free[lo - 1] = (free[lo - 1].Offset, free[lo - 1].Size + size);
        else free.Insert(lo, (offset, size));
        e.Block.Room += e.Size;
        // One empty block stays, for a page that makes and drops a buffer every frame.
        if (e.Block.Room == BlockSize) {
            Block other = null;
            foreach (var b in blocks) if (b != e.Block && b.Room == BlockSize) other = b;
            if (other != null) { gpu.FreeMemory(other.Memory); blocks.Remove(other); }
        }
        return true;
    }
    public void Dispose() { foreach (var b in blocks) gpu.FreeMemory(b.Memory); blocks.Clear(); used.Clear(); }
}
