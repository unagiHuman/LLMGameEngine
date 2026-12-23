using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

/// <summary>What a frame's discarded targets hold: how many there are, the bytes they would take each on its own, and the bytes
/// they take together.</summary>
public readonly record struct SharedTargetMemory(int Targets, long OwnBytes, long Bytes) {
    /// <summary>Images without memory: targets that lived inside one render pass (a tile-based GPU only).</summary>
    public int Transient { get; init; }
}

// Targets that a pass starts cleared and the page gives up right after it (a multisampled buffer that was resolved, a depth
// buffer): on a tile-based GPU their pixels never leave the tile memory, so the image needs no memory at all.
unsafe sealed class TransientTargets(Gpu g) : IDisposable {
    const int Unused = 120;
    internal sealed class Entry { public Image Image; public DeviceMemory Memory; public ImageView View; public Dictionary<long, ImageView> Views = new(); public int Idle; }
    readonly Dictionary<(SharedTargets.Desc, long), Entry> entries = new();
    public int Count => entries.Count;
    /// <summary>Null: this device has no such memory for the image.</summary>
    public Entry Take(SharedTargets.Desc d, long target) {
        if (entries.TryGetValue((d, target), out var e)) { e.Idle = 0; return e; }
        var usage = ImageUsageFlags.TransientAttachmentBit | (d.Depth ? ImageUsageFlags.DepthStencilAttachmentBit : ImageUsageFlags.ColorAttachmentBit);
        var image = g.CreateUnboundImage(d.Fmt, d.W, d.H, usage, (SampleCountFlags)d.Samples);
        MemoryRequirements req; g.vk.GetImageMemoryRequirements(g.Device, image, &req);
        int type = g.LazyMemoryType(req.MemoryTypeBits);
        if (type < 0) { g.vk.DestroyImage(g.Device, image, null); return null; }
        // Not in the ledger: it takes nothing.
        var info = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = (uint)type };
        DeviceMemory memory; Gpu.Check(g.vk.AllocateMemory(g.Device, &info, null, &memory));
        Gpu.Check(g.vk.BindImageMemory(g.Device, image, memory, 0));
        var aspect = d.Depth ? ImageAspectFlags.DepthBit | (d.Stencil ? ImageAspectFlags.StencilBit : 0) : ImageAspectFlags.ColorBit;
        var to = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.General, Image = image,
            SubresourceRange = new ImageSubresourceRange(aspect, 0, 1, 0, 1), SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored, DstAccessMask = AccessFlags.MemoryWriteBit };
        g.vk.CmdPipelineBarrier(g.Frame, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.AllCommandsBit, 0, 0, null, 0, null, 1, &to);
        return entries[(d, target)] = new Entry { Image = image, Memory = memory, View = g.CreateView(image, ImageViewType.Type2D, d.Fmt, d.Depth ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit, 0, 1, 0, 1) };
    }
    public void EndFrame() {
        foreach (var (key, e) in entries) if (++e.Idle > Unused) { entries.Remove(key); g.Later(() => Free(e)); }
    }
    void Free(Entry e) {
        foreach (var v in e.Views.Values) g.vk.DestroyImageView(g.Device, v, null);
        g.vk.DestroyImageView(g.Device, e.View, null); g.vk.DestroyImage(g.Device, e.Image, null); g.vk.FreeMemory(g.Device, e.Memory, null);
    }
    // Device idle: everything.
    public void Dispose() { foreach (var e in entries.Values) Free(e); entries.Clear(); }
}

// Memory for render targets whose contents the page gave up with gl.invalidateFramebuffer. Such a target has no memory until it is
// drawn into again; then it takes a free place in blocks that all of them share (images over the same memory, one after another).
// At first places are found one by one. A page repeats its frame, so when the order of takes and returns has been the same for
// Steady frames, the best places for that order are computed and one block of exactly that size replaces the others. The computed
// places are only a preference: a place is used when nothing else lies there, so a frame that differs is drawn correctly too.
// Render thread only.
unsafe sealed class SharedTargets(Gpu g) : IDisposable {
    const int Steady = 30, Unused = 120;
    public readonly record struct Desc(Format Fmt, uint W, uint H, int Samples, ImageUsageFlags Usage, bool Depth, bool Stencil);
    readonly record struct Use(long Target, int Nth);
    readonly record struct Event(Use Use, bool Take);
    internal sealed class Block { public DeviceMemory Memory; public ulong Size; public uint Types; public int Idle; public bool Replaced; public readonly List<Place> Live = new(); }
    internal sealed class Place {
        public Desc Desc; public Block Block; public ulong Offset, Size; public Image Image; public ImageView View; public Dictionary<long, ImageView> Views = new();
        internal long Target; internal int Nth, Idle;
    }
    readonly List<Block> blocks = new(); readonly List<Place> places = new();
    readonly Dictionary<Desc, MemoryRequirements> needs = new();
    readonly Dictionary<long, (int Count, ulong Size)> taken = new(); // this frame: target -> takes, bytes
    readonly List<Event> events = new(), before = new(); int steady; bool planned;
    readonly Dictionary<Use, (Block Block, ulong Offset, ulong Size)> plan = new();
    readonly Dictionary<Use, Desc> descs = new();
    public SharedTargetMemory Memory { get; private set; }

    public MemoryRequirements Needs(Desc d) {
        if (needs.TryGetValue(d, out var req)) return req;
        var image = g.CreateUnboundImage(d.Fmt, d.W, d.H, d.Usage, (SampleCountFlags)d.Samples);
        g.vk.GetImageMemoryRequirements(g.Device, image, &req);
        g.vk.DestroyImage(g.Device, image, null);
        return needs[d] = req;
    }

    /// <summary>A place for this target until <see cref="Return"/>. Its image's contents and layout are undefined.</summary>
    public Place Take(Desc d, long target) {
        var req = Needs(d);
        int nth = taken.TryGetValue(target, out var t) ? t.Count : 0;
        taken[target] = (nth + 1, req.Size);
        var use = new Use(target, nth);
        events.Add(new(use, true)); descs[use] = d;
        Block block = null; ulong offset = 0;
        if (plan.TryGetValue(use, out var p) && p.Size == req.Size && p.Block.Types == req.MemoryTypeBits && Free(p.Block, p.Offset, req.Size)) (block, offset) = (p.Block, p.Offset);
        else {
            // The smallest block with room; else a block of this image's size.
            foreach (var b in blocks)
                if (!b.Replaced && b.Types == req.MemoryTypeBits && (block == null || b.Size < block.Size) && Room(b, req, out ulong at)) (block, offset) = (b, at);
            if (block == null) block = AddBlock(req, req.Size);
        }
        Place place = null;
        foreach (var x in places) if (x.Block == block && x.Offset == offset && x.Desc == d) { place = x; break; }
        place ??= AddPlace(d, req.Size, block, offset);
        place.Target = target; place.Nth = nth; place.Idle = 0; block.Idle = 0; block.Live.Add(place);
        return place;
    }
    public void Return(Place p) { p.Block.Live.Remove(p); events.Add(new(new(p.Target, p.Nth), false)); }

    static bool Free(Block b, ulong offset, ulong size) {
        foreach (var l in b.Live) if (offset < l.Offset + l.Size && l.Offset < offset + size) return false;
        return true;
    }
    static ulong Up(ulong v, ulong align) => (v + align - 1) / align * align;
    static bool Room(Block b, in MemoryRequirements req, out ulong at) {
        // Free places start at 0 or where something ends.
        at = ulong.MaxValue;
        if (req.Size <= b.Size && Free(b, 0, req.Size)) at = 0;
        else foreach (var l in b.Live) {
            ulong o = Up(l.Offset + l.Size, req.Alignment);
            if (o < at && o + req.Size <= b.Size && Free(b, o, req.Size)) at = o;
        }
        return at != ulong.MaxValue;
    }
    Block AddBlock(MemoryRequirements like, ulong size) {
        var b = new Block { Memory = g.AllocateBlock(like, size), Size = size, Types = like.MemoryTypeBits };
        blocks.Add(b); return b;
    }
    Place AddPlace(Desc d, ulong size, Block block, ulong offset) {
        var image = g.CreateUnboundImage(d.Fmt, d.W, d.H, d.Usage, (SampleCountFlags)d.Samples);
        Gpu.Check(g.vk.BindImageMemory(g.Device, image, block.Memory, offset));
        var p = new Place { Desc = d, Block = block, Offset = offset, Size = size, Image = image,
            View = g.CreateView(image, ImageViewType.Type2D, d.Fmt, d.Depth ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit, 0, 1, 0, 1) };
        places.Add(p); return p;
    }

    /// <summary>The end of a frame's commands: gives back what nothing used for a while, and computes places for a frame that repeats.</summary>
    public void EndFrame(bool partOfFrame) {
        if (blocks.Count == 0 && events.Count == 0 || partOfFrame && events.Count < 1000) return;
        if (events.Count > 0) {
            if (System.Runtime.InteropServices.CollectionsMarshal.AsSpan(events).SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(before))) steady++;
            else { steady = 0; planned = false; before.Clear(); before.AddRange(events); }
            if (steady >= Steady && !planned) { planned = true; Plan(); }
        }
        for (int k = places.Count - 1; k >= 0; k--) {
            var p = places[k];
            if (p.Block.Live.Contains(p)) p.Idle = 0;
            else if (++p.Idle > Unused || p.Block.Replaced) { places.RemoveAt(k); Drop(p); }
        }
        for (int k = blocks.Count - 1; k >= 0; k--) {
            var b = blocks[k];
            if (b.Live.Count > 0) b.Idle = 0;
            else if ((++b.Idle > Unused || b.Replaced) && !HasPlaces(b)) { blocks.RemoveAt(k); Drop(b); }
        }
        if (events.Count > 0) {
            ulong own = 0, all = 0; foreach (var t in taken.Values) own += t.Size; foreach (var b in blocks) all += b.Size;
            Memory = new(taken.Count, (long)own, (long)all);
        } else if (blocks.Count == 0) Memory = default;
        events.Clear(); taken.Clear(); descs.Clear();
    }
    bool HasPlaces(Block b) { foreach (var p in places) if (p.Block == b) return true; return false; }
    void Drop(Block b) {
        foreach (var use in plan.Where(x => x.Value.Block == b).Select(x => x.Key).ToArray()) plan.Remove(use);
        g.Later(() => g.FreeMemory(b.Memory));
    }
    void Drop(Place p) => g.Later(() => {
        foreach (var v in p.Views.Values) g.vk.DestroyImageView(g.Device, v, null);
        g.vk.DestroyImageView(g.Device, p.View, null); g.vk.DestroyImage(g.Device, p.Image, null);
    });

    // Largest first, each at the lowest offset where nothing alive at the same time lies.
    void Plan() {
        var spans = new Dictionary<Use, (int From, int To)>();
        for (int k = 0; k < events.Count; k++) {
            var (use, take) = events[k];
            var s = spans.GetValueOrDefault(use, (From: -1, To: -1));
            spans[use] = take ? (k, s.To) : (s.From, k);
        }
        var found = new List<(Use Use, uint Types, ulong Offset, ulong Size)>(); var sizes = new Dictionary<uint, (ulong Size, MemoryRequirements Like)>();
        foreach (var group in spans.Where(s => s.Value.From >= 0).Select(s => (Use: s.Key, Span: s.Value, Req: Needs(descs[s.Key]))).GroupBy(x => x.Req.MemoryTypeBits)) {
            var laid = new List<((int From, int To) Span, ulong Offset, ulong Size)>(); ulong end = 0;
            foreach (var x in group.OrderByDescending(x => x.Req.Size).ThenBy(x => x.Span.From)) {
                ulong at = 0;
                foreach (var o in laid.Where(o => Together(o.Span, x.Span)).OrderBy(o => o.Offset)) {
                    if (at + x.Req.Size <= o.Offset) break;
                    at = Math.Max(at, Up(o.Offset + o.Size, x.Req.Alignment));
                }
                laid.Add((x.Span, at, x.Req.Size)); found.Add((x.Use, group.Key, at, x.Req.Size)); end = Math.Max(end, at + x.Req.Size);
            }
            sizes[group.Key] = (end, group.First().Req);
        }
        ulong now = 0, then = 0; foreach (var b in blocks) now += b.Size; foreach (var s in sizes.Values) then += s.Size;
        // Worth moving for: less memory, by more than a twentieth.
        if (then + then / 20 >= now) return;
        plan.Clear();
        foreach (var b in blocks) b.Replaced = true; // each goes when nothing lies there any more
        var made = sizes.ToDictionary(s => s.Key, s => AddBlock(s.Value.Like, s.Value.Size));
        foreach (var f in found) plan[f.Use] = (made[f.Types], f.Offset, f.Size);
    }
    // Taken at From, returned at To, in a frame that repeats: To before From is a target kept into the next frame, and without a
    // return (-1) it is alive all the time.
    static bool Together((int From, int To) a, (int From, int To) b) {
        if (a.To < 0 || b.To < 0) return true;
        bool wa = a.To < a.From, wb = b.To < b.From;
        if (wa && wb) return true;
        if (wa) return b.From < a.To || b.To > a.From;
        if (wb) return a.From < b.To || a.To > b.From;
        return a.From < b.To && b.From < a.To;
    }

    // Device idle: everything.
    public void Dispose() {
        foreach (var p in places) {
            foreach (var v in p.Views.Values) g.vk.DestroyImageView(g.Device, v, null);
            g.vk.DestroyImageView(g.Device, p.View, null); g.vk.DestroyImage(g.Device, p.Image, null);
        }
        foreach (var b in blocks) g.FreeMemory(b.Memory);
        places.Clear(); blocks.Clear(); plan.Clear();
    }
}
