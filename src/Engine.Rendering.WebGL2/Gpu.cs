using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.WebGL2;

// J3: the engine's device. Memory goes through ForwardRenderer.AllocateRecorderMemory under the backend owner Guid,
// commands go into the engine frame's command buffer, and released objects retire with the engine slot fence.
unsafe sealed class Gpu {
    public readonly Vk vk;
    public readonly ForwardRenderer Renderer;
    public readonly Guid Owner;
    public Instance Instance; public PhysicalDevice Phys; public Device Device;
    public PhysicalDeviceProperties Props; PhysicalDeviceMemoryProperties mem;
    public bool ClipControl = true, Core14; /// <summary>Vertex attribute divisors above 1 and 8-bit indices.</summary>
    public bool Divisors, Uint8Indices;
#if ENGINE_ANDROID_DIAGNOSTICS
    public const DescriptorSetLayoutCreateFlags DescriptorFlags = 0;
    internal bool CommandUploads;
    readonly AndroidDiagnosticDescriptors[] descriptors = [new(), new(), new()];
#else
    public const DescriptorSetLayoutCreateFlags DescriptorFlags = DescriptorSetLayoutCreateFlags.PushDescriptorBitKhr;
    KhrPushDescriptor pushKhr;
#endif
    public string DeviceName, Driver;
    public CommandBuffer Cmd;
    // WebGl2BackendOptions.WholePasses: the draws of a render pass go into a secondary command buffer (Cmd while the pass is
    // open), so that Frame, the engine's own command buffer, can still take copies that run before the pass.
    public bool WholePasses; public CommandBuffer Frame;
    readonly CommandPool[] passPools = new CommandPool[Slots]; readonly List<CommandBuffer>[] passes = { new(), new(), new() }; int passesUsed;
    public void OpenPass(uint colors, Format* color, Format depth, bool stencil, int samples) {
        var list = passes[Slot];
        if (passPools[Slot].Handle == 0) {
            var pci = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = Renderer.RecorderQueueFamily };
            CommandPool pool; Check(vk.CreateCommandPool(Device, &pci, null, &pool)); passPools[Slot] = pool;
        }
        if (passesUsed == list.Count) {
            var ai = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo, CommandPool = passPools[Slot], Level = CommandBufferLevel.Secondary, CommandBufferCount = 1 };
            CommandBuffer made; Check(vk.AllocateCommandBuffers(Device, &ai, &made)); list.Add(made);
        }
        var cmd = list[passesUsed++];
        var ri = new CommandBufferInheritanceRenderingInfo {
            SType = StructureType.CommandBufferInheritanceRenderingInfo, ColorAttachmentCount = colors, PColorAttachmentFormats = color,
            DepthAttachmentFormat = depth, StencilAttachmentFormat = stencil ? depth : Format.Undefined, RasterizationSamples = (SampleCountFlags)samples
        };
        var ii = new CommandBufferInheritanceInfo { SType = StructureType.CommandBufferInheritanceInfo, PNext = &ri };
        var bi = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit | CommandBufferUsageFlags.RenderPassContinueBit, PInheritanceInfo = &ii };
        Check(vk.BeginCommandBuffer(cmd, &bi));
        Cmd = cmd;
    }
    public CommandBuffer ClosePass() { var pass = Cmd; Check(vk.EndCommandBuffer(pass)); Cmd = Frame; return pass; }
    public int Slot = -1;
    // Per engine GPU slot (0, 1) and the synchronous GPU1 frame (2): retired objects and the host rings its commands read.
    public const int Slots = 3, SynchronousSlot = 2;
    readonly List<Action>[] garbage = { new(), new(), new() };
    readonly HostRing[] staging = new HostRing[Slots], uniforms = new HostRing[Slots];
    readonly bool[] recording = new bool[Slots]; // from BeginSlot until the slot's fence has completed
    readonly BufferBlocks blocks;
    readonly QueryPool[] queries = new QueryPool[Slots];
    readonly bool[] queried = new bool[Slots];
    public double[] SlotGpuMs = new double[Slots];
    // Optional per-section GPU timestamps (WebGl2BackendOptions.PassTimestamps; off by default, nothing recorded then).
    // Mark(label) writes a bottom-of-pipe timestamp: the section it opens lasts until the next mark or the end of the frame.
    public bool Timing, DrawTiming;
    /// <summary>WebGl2BackendOptions.GpuMarkers: the same labels as names in a GPU debugger. Null: off, or the system has none.</summary>
    public GpuLabels Labels;
    /// <summary>Somebody reads the labels: only then are they put together.</summary>
    public bool Marking => Timing || Labels != null;
    public const int MaxMarks = 1024;
    readonly List<string>[] marks = { new(), new(), new() };
    public readonly List<KeyValuePair<string, double>>[] SlotSections = { new(), new(), new() };
    uint QueryCount => Timing ? 2u + MaxMarks : 2u;
    public long Generation; // changes whenever a uniform ring buffer is replaced or reset
    public HostRing Staging => staging[Slot];
    public HostRing Uniforms => uniforms[Slot];

    public Gpu(ForwardRenderer renderer, Guid owner) {
        Renderer = renderer; Owner = owner; blocks = new(this);
        vk = renderer.RecorderVk; Device = renderer.RecorderDevice; Phys = renderer.RecorderPhysicalDevice; Instance = renderer.RecorderInstance;
        PhysicalDeviceProperties p; vk.GetPhysicalDeviceProperties(Phys, &p); Props = p;
        PhysicalDeviceMemoryProperties mp; vk.GetPhysicalDeviceMemoryProperties(Phys, &mp); mem = mp;
        DeviceName = Silk.NET.Core.Native.SilkMarshal.PtrToString((nint)p.DeviceName);
        Driver = $"{p.DriverVersion >> 22}.{(p.DriverVersion >> 14) & 0xFF} api {p.ApiVersion >> 22}.{(p.ApiVersion >> 12) & 0x3FF}.{p.ApiVersion & 0xFFF}";
        Core14 = renderer.RecorderPushDescriptorCore; Divisors = renderer.RecorderDivisors; Uint8Indices = renderer.RecorderUint8Indices; PipelineLibraries = renderer.RecorderPipelineLibraries;
#if ENGINE_ANDROID_DIAGNOSTICS
        ClipControl = false;
#else
        if (!Core14 && !vk.TryGetDeviceExtension(Instance, Device, out pushKhr)) throw new Exception("VK_KHR_push_descriptor entry points");
#endif
    }
    public static void Check(Result r) {
#if ENGINE_ANDROID
        if (r == Result.ErrorDeviceLost) throw new AndroidVulkan.DeviceLostException("WebGL2");
#endif
        if (r != Result.Success) throw new Exception("Vulkan " + r);
    }

    // Called at the start of recording into an engine slot (the slot's previous submission has completed).
    public void BeginSlot(int slot, CommandBuffer cmd) {
        Slot = slot; Cmd = Frame = cmd; passesUsed = 0; recording[slot] = true;
        if (passPools[slot].Handle != 0) Check(vk.ResetCommandPool(Device, passPools[slot], 0));
#if ENGINE_ANDROID_DIAGNOSTICS
        descriptors[slot].Reset(this);
#endif
        if (staging[slot] == null) {
#if ENGINE_ANDROID
            // These rings grow on demand. Keep first allocations small on mobile,
            // especially for a page that draws only a few objects.
            const ulong initialStaging = 256 << 10, initialUniforms = 128 << 10;
#else
            const ulong initialStaging = 8 << 20, initialUniforms = 4 << 20;
#endif
            staging[slot] = new HostRing(this, initialStaging, BufferUsageFlags.TransferSrcBit, 16);
            uniforms[slot] = new HostRing(this, initialUniforms, BufferUsageFlags.UniformBufferBit | BufferUsageFlags.VertexBufferBit | BufferUsageFlags.IndexBufferBit, Math.Max(16, Props.Limits.MinUniformBufferOffsetAlignment));
            // Timestamps are optional on mobile queues. The frame fence still
            // retires every resource when the queue cannot measure GPU time.
#if ENGINE_ANDROID
            if (Renderer.RecorderTimestamps)
#endif
            {
                var qpci = new QueryPoolCreateInfo { SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.Timestamp, QueryCount = QueryCount };
                QueryPool qp; Check(vk.CreateQueryPool(Device, &qpci, null, &qp)); queries[slot] = qp;
            }
        }
        Generation++;
#if ENGINE_ANDROID
        if (queries[slot].Handle == 0) return;
#endif
        vk.CmdResetQueryPool(cmd, queries[slot], 0, QueryCount);
        vk.CmdWriteTimestamp(cmd, PipelineStageFlags.TopOfPipeBit, queries[slot], 0);
        marks[slot].Clear();
    }
    public void Mark(string label) {
        if (Labels != null && Slot >= 0) Labels.Section(Cmd, label);
        if (!Timing || Slot < 0) return;
#if ENGINE_ANDROID
        if (queries[Slot].Handle == 0) return;
#endif
        var m = marks[Slot];
        if (m.Count >= MaxMarks) return;
        vk.CmdWriteTimestamp(Cmd, PipelineStageFlags.BottomOfPipeBit, queries[Slot], (uint)(2 + m.Count));
        m.Add(label);
    }
    public void EndSlot() {
        Labels?.EndFrame(Cmd);
#if ENGINE_ANDROID
        if (queries[Slot].Handle != 0)
#endif
        {
            vk.CmdWriteTimestamp(Cmd, PipelineStageFlags.BottomOfPipeBit, queries[Slot], 1);
            queried[Slot] = true;
        }
        Slot = -1; Cmd = Frame = default;
    }
    // The engine fence of this slot's frame completed: read its GPU time, release retired objects, rewind its rings.
    public void CompleteSlot(int slot) {
        if (queried[slot]) {
            ulong* ts = stackalloc ulong[2];
            if (vk.GetQueryPoolResults(Device, queries[slot], 0, 2, (nuint)16, ts, 8, QueryResultFlags.Result64Bit) == Result.Success)
                SlotGpuMs[slot] = (ts[1] - ts[0]) * (double)Props.Limits.TimestampPeriod / 1e6;
            var sections = SlotSections[slot]; sections.Clear();
            var m = marks[slot];
            if (Timing && m.Count > 0) {
                var all = new ulong[2 + m.Count];
                fixed (ulong* pa = all)
                    if (vk.GetQueryPoolResults(Device, queries[slot], 0, (uint)all.Length, (nuint)(8 * all.Length), pa, 8, QueryResultFlags.Result64Bit) == Result.Success) {
                        double period = Props.Limits.TimestampPeriod / 1e6;
                        sections.Add(new("frame start", (all[2] - all[0]) * period));
                        for (int k = 0; k < m.Count; k++) sections.Add(new(m[k], ((k + 1 < m.Count ? all[3 + k] : all[1]) - all[2 + k]) * period));
                    }
            }
            queried[slot] = false;
        }
        Release(garbage[slot]);
        recording[slot] = false;
        staging[slot]?.Reset(); uniforms[slot]?.Reset();
        // The rings of a slot that is no longer used (a load's synchronous frames) shrink too.
        for (int s = 0; s < Slots; s++)
            if (s != slot && !recording[s]) { staging[s]?.Reset(); uniforms[s]?.Reset(); }
        Generation++;
    }

    // Each once: one that throws is not run again by the next call.
    static void Release(List<Action> list) { int done = 0; try { while (done < list.Count) list[done++](); } finally { list.RemoveRange(0, done); } }

    public uint MemoryType(uint bits, MemoryPropertyFlags want) {
        for (int i = 0; i < mem.MemoryTypeCount; i++)
            if ((bits & (1u << i)) != 0 && (mem.MemoryTypes[i].PropertyFlags & want) == want) return (uint)i;
        throw new Exception("memory type " + want);
    }
    /// <summary>Memory of tile-based GPUs that is only taken when an attachment is stored; -1 when there is none.</summary>
    public int LazyMemoryType(uint bits) {
        for (int i = 0; i < mem.MemoryTypeCount; i++)
            if ((bits & (1u << i)) != 0 && (mem.MemoryTypes[i].PropertyFlags & MemoryPropertyFlags.LazilyAllocatedBit) != 0) return i;
        return -1;
    }
    DeviceMemory Allocate(MemoryRequirements req, MemoryPropertyFlags flags) {
        var mai = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = req.Size, MemoryTypeIndex = MemoryType(req.MemoryTypeBits, flags) };
        Check(Renderer.AllocateRecorderMemory(in mai, Owner, out var m));
        return m;
    }
#if ENGINE_ANDROID_DIAGNOSTICS
    // Only report whether this process's upload span fits in its writable mapping.
    internal static string CheckMapping(void* start, ulong bytes)
    {
        try
        {
            ulong address = (ulong)start;
            foreach (var line in File.ReadLines("/proc/self/maps"))
            {
                int end = line.IndexOf(' '), dash = line.IndexOf('-');
                if (dash < 0 || dash >= end) continue;
                ulong low = Convert.ToUInt64(line[..dash], 16), high = Convert.ToUInt64(line[(dash + 1)..end], 16);
                if (address < low || address >= high) continue;
                return line[end + 2] == 'w' && bytes <= high - address ? "yes" : "no";
            }
            return "absent";
        }
        catch (Exception) { return "unavailable"; }
    }
#endif
    public (VkBuffer, DeviceMemory, nint) CreateBuffer(ulong size, BufferUsageFlags usage, bool host) {
        var bci = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = Math.Max(size, 4), Usage = usage, SharingMode = SharingMode.Exclusive };
        VkBuffer b; Check(vk.CreateBuffer(Device, &bci, null, &b));
        DeviceMemory m = default;
        try {
            MemoryRequirements req; vk.GetBufferMemoryRequirements(Device, b, &req);
            if (!host && req.Size <= BufferBlocks.Largest) {
                var (block, offset) = blocks.Take(b.Handle, req);
                Check(vk.BindBufferMemory(Device, b, block, offset));
                return (b, block, 0);
            }
            m = Allocate(req, host ? MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit : MemoryPropertyFlags.DeviceLocalBit);
            Check(vk.BindBufferMemory(Device, b, m, 0));
            void* ptr = null;
#if ENGINE_ANDROID
            // Match the explicit byte ranges used by Forward's Android upload
            // buffers, including for the persistently mapped WebGL rings.
            if (host)
            {
                Check(vk.MapMemory(Device, m, 0, req.Size, 0, &ptr));
                if (ptr == null) throw new InvalidOperationException("ANDROID_VULKAN_MAP_NULL");
#if ENGINE_ANDROID_DIAGNOSTICS
                Console.WriteLine($"ANDROID_MAP size={req.Size} usage={usage} slot={Slot} writable={CheckMapping(ptr, req.Size)}");
#endif
            }
#else
            if (host) Check(vk.MapMemory(Device, m, 0, Vk.WholeSize, 0, &ptr));
#endif
            return (b, m, (nint)ptr);
        } catch { DestroyBuffer(b, m); throw; }
    }
    /// <summary>The buffer lies in a shared block, whose bytes may be an earlier buffer's.</summary>
    public bool InBlock(VkBuffer b) => blocks.Holds(b.Handle);
    internal DeviceMemory AllocateBlock(MemoryRequirements like, ulong size) { like.Size = size; return Allocate(like, MemoryPropertyFlags.DeviceLocalBit); }
    public void DestroyBuffer(VkBuffer b, DeviceMemory m) {
        vk.DestroyBuffer(Device, b, null);
        if (!blocks.Release(b.Handle)) Renderer.FreeRecorderMemory(m);
    }
    public void FreeMemory(DeviceMemory m) => Renderer.FreeRecorderMemory(m);
    Image CreateUnboundImage(ImageType type, Format f, uint w, uint h, uint d, uint layers, uint levels, ImageUsageFlags usage, ImageCreateFlags flags, SampleCountFlags samples) {
        var ici = new ImageCreateInfo {
            SType = StructureType.ImageCreateInfo, ImageType = type, Format = f, Extent = new Extent3D(w, h, d), MipLevels = levels, ArrayLayers = layers,
            Samples = samples, Tiling = ImageTiling.Optimal, Usage = usage, SharingMode = SharingMode.Exclusive, InitialLayout = ImageLayout.Undefined, Flags = flags
        };
        Image img; Check(vk.CreateImage(Device, &ici, null, &img)); return img;
    }
    public Image CreateUnboundImage(Format f, uint w, uint h, ImageUsageFlags usage, SampleCountFlags samples) => CreateUnboundImage(ImageType.Type2D, f, w, h, 1, 1, 1, usage, 0, samples);
    public (Image, DeviceMemory) CreateImage(ImageType type, Format f, uint w, uint h, uint d, uint layers, uint levels, ImageUsageFlags usage, ImageCreateFlags flags, SampleCountFlags samples = SampleCountFlags.Count1Bit) {
        var img = CreateUnboundImage(type, f, w, h, d, layers, levels, usage, flags, samples);
        DeviceMemory m = default;
        try {
            MemoryRequirements req; vk.GetImageMemoryRequirements(Device, img, &req);
            m = Allocate(req, MemoryPropertyFlags.DeviceLocalBit);
            Check(vk.BindImageMemory(Device, img, m, 0));
            return (img, m);
        } catch { vk.DestroyImage(Device, img, null); FreeMemory(m); throw; }
    }
    public ImageView CreateView(Image img, ImageViewType type, Format f, ImageAspectFlags aspect, uint baseLevel, uint levels, uint baseLayer, uint layers) {
        var vci = new ImageViewCreateInfo {
            SType = StructureType.ImageViewCreateInfo, Image = img, ViewType = type, Format = f,
            SubresourceRange = new ImageSubresourceRange(aspect, baseLevel, levels, baseLayer, layers)
        };
        ImageView v; Check(vk.CreateImageView(Device, &vci, null, &v)); return v;
    }
    // Released while recording slot k: freed when slot k's engine fence completes. Outside a frame: immediately (device idle).
    public void Later(Action a) { if (Slot >= 0) garbage[Slot].Add(a); else a(); }
    public void PushDescriptors(PipelineLayout layout, DescriptorSetLayout set, uint count, WriteDescriptorSet* writes, PipelineBindPoint point = PipelineBindPoint.Graphics) {
#if ENGINE_ANDROID_DIAGNOSTICS
        if (point == PipelineBindPoint.Compute) Uniforms.UploadPending();
        descriptors[Slot].Bind(this, layout, set, count, writes, point);
#else
        if (Core14) vk.CmdPushDescriptorSet(Cmd, point, layout, 0, count, writes);
        else pushKhr.CmdPushDescriptorSet(Cmd, point, layout, 0, count, writes);
#endif
    }
    public double PipelineMs; public bool UsesDriverCache;
    /// <summary>Pipelines can be made in parts (ProgramParts).</summary>
    public bool PipelineLibraries; public int PartsMade, PartsLinked, PartsWaited, PartsOptimized; public double PartsWaitedMs;
    // NVIDIA's driver (610.78), for some programs (it goes by the name of the exe): the first shader it really compiles starts nvrtum64.dll,
    // and this is marked as done only at the end. A second compile on another thread before that clears the table the first one is about to
    // read, and the process ends without a message, about 1 start in 70. So one shader is compiled alone before all others. It has to be one
    // that no cache knows: a pipeline that comes from a cache starts nothing. (A compute shader that stores a number, a new one each time.)
    private readonly object starting = new(); private volatile bool started;
    private void StartCompiler() {
        lock (starting) {
            if (started) return;
            if (Props.VendorID == 0x10DE) {
                uint once = (uint)(System.Diagnostics.Stopwatch.GetTimestamp() ^ Environment.ProcessId << 20);
                ReadOnlySpan<uint> words = [0x07230203, 0x10000, 0, 9, 0,
                    2 << 16 | 17, 1, 3 << 16 | 14, 0, 1, 5 << 16 | 15, 5, 1, 0x6E69616D, 0, 6 << 16 | 16, 1, 17, 1, 1, 1,           // Shader; Logical GLSL450; main, 1 x 1 x 1
                    2 << 16 | 19, 2, 3 << 16 | 33, 3, 2, 4 << 16 | 21, 4, 32, 0, 4 << 16 | 32, 5, 4, 4,                             // void, void(), uint, shared uint*
                    4 << 16 | 43, 4, 6, once, 4 << 16 | 59, 5, 7, 4,                                                                // const uint a = once; shared uint b;
                    5 << 16 | 54, 2, 1, 0, 3, 2 << 16 | 248, 8, 3 << 16 | 62, 7, 6, 1 << 16 | 253, 1 << 16 | 56];                   // void main() { b = a; }
                fixed (uint* code = words) fixed (byte* main = "main"u8) {
                    var mi = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)words.Length * 4, PCode = code };
                    var li = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo };
                    ShaderModule module = default; PipelineLayout layout = default; Pipeline pipe = default;
                    try {
                        Check(vk.CreateShaderModule(Device, &mi, null, &module)); Check(vk.CreatePipelineLayout(Device, &li, null, &layout));
                        var ci = new ComputePipelineCreateInfo { SType = StructureType.ComputePipelineCreateInfo, Layout = layout,
                            Stage = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.ComputeBit, Module = module, PName = main } };
                        Check(vk.CreateComputePipelines(Device, default, 1, &ci, null, &pipe));
                    }
                    finally { vk.DestroyPipeline(Device, pipe, null); vk.DestroyPipelineLayout(Device, layout, null); vk.DestroyShaderModule(Device, module, null); }
                }
            }
            started = true;
        }
    }
    /// <summary>counted: the render thread. Others may call it at the same time; their time is not part of a frame.</summary>
    public Pipeline CreatePipeline(GraphicsPipelineCreateInfo* ci, bool counted = true) { if (!started) StartCompiler(); return CreateNow(ci, counted); }
    public Pipeline CreateComputePipeline(ComputePipelineCreateInfo* ci, bool counted = true) { if (!started) StartCompiler(); return CreateNow(ci, counted); }
    private Pipeline CreateNow(GraphicsPipelineCreateInfo* ci, bool counted) {
        Pipeline pipe;
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        var cache = Renderer.RecorderPipelineCache;
        if (counted) UsesDriverCache = cache.Handle != 0;
        if (cache.Handle == 0) Check(vk.CreateGraphicsPipelines(Device, default, 1, ci, null, &pipe));
        // Vulkan synchronizes a pipeline cache itself; the engine's lock is for reading its size and data, which happens after the
        // other threads have ended (Detach). With the lock they would work one after the other, and the render thread would wait.
        else if (!counted) Check(vk.CreateGraphicsPipelines(Device, cache, 1, ci, null, &pipe));
        else lock (Renderer.RecorderPipelineCacheAccess) Check(vk.CreateGraphicsPipelines(Device, cache, 1, ci, null, &pipe));
        if (counted) PipelineMs += System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        return pipe;
    }
    private Pipeline CreateNow(ComputePipelineCreateInfo* ci, bool counted) {
        Pipeline pipe;
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        var cache = Renderer.RecorderPipelineCache;
        if (cache.Handle == 0) Check(vk.CreateComputePipelines(Device, default, 1, ci, null, &pipe));
        else if (!counted) Check(vk.CreateComputePipelines(Device, cache, 1, ci, null, &pipe)); // as in CreatePipeline
        else lock (Renderer.RecorderPipelineCacheAccess) Check(vk.CreateComputePipelines(Device, cache, 1, ci, null, &pipe));
        if (counted) PipelineMs += System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        return pipe;
    }
    // Device idle: everything.
    public void Dispose() {
        for (int s = 0; s < Slots; s++) {
            Release(garbage[s]);
            staging[s]?.Dispose(); uniforms[s]?.Dispose();
            if (passPools[s].Handle != 0) vk.DestroyCommandPool(Device, passPools[s], null);
            if (queries[s].Handle != 0) vk.DestroyQueryPool(Device, queries[s], null);
#if ENGINE_ANDROID_DIAGNOSTICS
            descriptors[s].Destroy(this);
#endif
        }
        blocks.Dispose();
    }
}

// Host-visible linear allocator for one engine slot, rewound when the slot's fence completes.
// When full mid-frame it switches to a larger buffer; the old one retires with the slot. A load's large uploads would leave
// it at hundreds of MiB: after QuietFrames frames that needed a quarter of it at most, it shrinks to twice what they needed.
unsafe sealed class HostRing : IDisposable {
    readonly Gpu gpu; public VkBuffer Buffer; DeviceMemory mem; public byte* Ptr; public ulong Size, Used; readonly ulong align;
    readonly BufferUsageFlags usage; readonly ulong first; ulong recent; int quiet; const int QuietFrames = 120;
    public HostRing(Gpu g, ulong size, BufferUsageFlags usage, ulong align) { gpu = g; this.usage = usage; this.align = align; first = size; Alloc(size); }
    void Alloc(ulong size) {
#if ENGINE_ANDROID_DIAGNOSTICS
        if (gpu.CommandUploads) {
            ulong bytes = checked((size + 3) & ~3UL);
            byte[] scratch = GC.AllocateArray<byte>(checked((int)bytes), pinned: true);
            (Buffer, mem, _) = gpu.CreateBuffer(bytes, usage | BufferUsageFlags.TransferDstBit, false);
            shadow = scratch;
            fixed (byte* cpu = shadow) Ptr = cpu;
            Size = bytes; Used = uploaded = 0;
            return;
        }
#endif
        (Buffer, mem, var p) = gpu.CreateBuffer(size, usage, true); Ptr = (byte*)p; Size = size; Used = 0;
    }
#if ENGINE_ANDROID_DIAGNOSTICS
    // Emulator only. vkCmdUpdateBuffer copies the bytes at record time, so the
    // shadow can be released on growth. The GPU buffer lives until the slot fence.
    byte[] shadow;
    ulong uploaded;
    internal void UploadPending() {
        if (shadow == null || uploaded >= Used) return;
        ulong end = (Used + 3) & ~3UL;
        while (uploaded < end) {
            ulong part = Math.Min(end - uploaded, 65536UL);
            gpu.vk.CmdUpdateBuffer(gpu.Frame, Buffer, uploaded, part, Ptr + uploaded);
            uploaded += part;
        }
        GC.KeepAlive(shadow);
        var barrier = new MemoryBarrier {
            SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.TransferWriteBit,
            DstAccessMask = AccessFlags.MemoryReadBit
        };
        gpu.vk.CmdPipelineBarrier(gpu.Frame, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit,
            0, 1, &barrier, 0, null, 0, null);
    }
#endif
    // The buffer has another owner now. Until Alloc succeeds the ring has none, so that a failed one frees nothing twice.
    (VkBuffer, DeviceMemory) Leave() { var old = (Buffer, mem); Buffer = default; mem = default; Ptr = null; Size = Used = 0; return old; }
    // Makes room for n bytes in one buffer (switching buffers if needed). Returns true if the buffer changed.
    public bool Reserve(ulong n) {
        ulong off = (Used + align - 1) / align * align;
        if (off + n <= Size) return false;
        Grow(n);
        return true;
    }
    // J21: apart from Reserve, which runs at every draw: a lambda's captured locals are allocated at the start of the
    // method that declares them (about 40 bytes per call, even when the buffer is not replaced).
    void Grow(ulong n) {
#if ENGINE_ANDROID_DIAGNOSTICS
        UploadPending(); // draws recorded earlier in this pass still refer to this buffer
#endif
        var (ob, om) = (Buffer, mem);
        Alloc(Math.Max(Size * 2, (n + align) * 2)); // first: without memory for it the old one stays
        gpu.Later(() => gpu.DestroyBuffer(ob, om));
        gpu.Generation++;
    }
    public ulong TryAlloc(ulong n) {
        Reserve(n);
        ulong off = (Used + align - 1) / align * align;
        Used = off + n; return off;
    }
    // The slot's fence has completed: nothing on the GPU reads this buffer.
    public void Reset() {
#if ENGINE_ANDROID_DIAGNOSTICS
        uploaded = 0;
#endif
        if (Size > first) {
            if (Used > Size / 4) { quiet = 0; recent = 0; }
            else {
                recent = Math.Max(recent, Used);
                if (++quiet >= QuietFrames) {
                    ulong size = first; while (size < recent * 2) size *= 2;
                    quiet = 0; recent = 0;
                    if (size < Size) { var (ob, om) = Leave(); gpu.DestroyBuffer(ob, om); Alloc(size); }
                }
            }
        }
        Used = 0;
    }
    public void Dispose() { var (ob, om) = Leave(); if (ob.Handle != 0) gpu.DestroyBuffer(ob, om); }
}
