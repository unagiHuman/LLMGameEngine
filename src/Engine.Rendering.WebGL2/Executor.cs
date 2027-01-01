using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.WebGL2;

sealed class GlBuffer {
    public VkBuffer Buf; public DeviceMemory Mem; public ulong Size;
    /// <summary>readPixels into this buffer (PIXEL_PACK_BUFFER) also puts the pixels where the CPU reads them, so that a later
    /// getBufferSubData need not wait.</summary>
    public VkBuffer Host; public DeviceMemory HostMem; public nint HostPtr; public ulong HostSize; public int HostSerial;
    /// <summary>A small buffer only ever used as a uniform buffer keeps its bytes here instead of in a Vulkan buffer: a draw copies
    /// them into the frame's uniform ring when they changed, so that three.js's per-object bufferData does not end the render pass.</summary>
    public byte[] Shadow; public bool ShadowDirty; public long ShadowGen = -1; public ulong ShadowOff;
    public long DrawnPass = -1, Written = -1; public ulong WrittenFrom, WrittenTo; // copied since barrier Written: this range
    // ENGINE_motion: the last motion frame that read it, and a copy of what frame KeptFrame read.
    public int Serial, MotionFrame = -1, KeptFrame = -1; public VkBuffer Kept; public DeviceMemory KeptMem;
}
/// <summary>A std140 uniform block or a std430 storage block: its Vulkan binding and the GL binding point it reads.</summary>
sealed class BlockBinding { public string Name; public uint Binding; public int Size, Point;
    /// <summary>A storage block the shader may write.</summary>
    public bool Written;
    /// <summary>ENGINE_motion: the block of the page's program it stands for, and for one of the last frame where its bytes are.</summary>
    public BlockBinding Source; public bool Previous; public VkBuffer RingBuffer; public ulong RingOffset; }
sealed class Attrib { public bool Enabled; public int Buffer, Size = 4, Type = 0x1406, Stride; public bool Norm, Integer; public long Offset; public int Divisor; }
sealed class Vao { public Attrib[] A = Enumerable.Range(0, 16).Select(_ => new Attrib()).ToArray(); public int Id, Element; public int Version; public int CacheProgram = -1, CacheVersion = -1, CacheLayout; }
// How a texture is read: its own, or a sampler object's (gl.createSampler).
class SamplerState { public int MinF = 0x2702, MagF = 0x2601, WrapS = 0x2901, WrapT = 0x2901, WrapR = 0x2901, CompareMode, CompareFunc = 0x203, Aniso = 1, MinLod = -256000, MaxLod = 256000; } // LODs in 1/256
sealed class GlTexture : SamplerState {
    public long DrawnPass = -1, Written = -1; // the last render pass that read or drew it; the barrier count at its last copy
    /// <summary>The GL internal format: what the page's data for a part of it is converted to.</summary>
    public int IFmt;
    public int Id, Target; public Image Img; public DeviceMemory Mem; public ImageView View; public Format Fmt; public uint W, H, D, Layers, Levels;
    public ImageViewType ViewType; public bool Depth, Stencil;
    /// <summary>texStorage: the number of levels never changes.</summary>
    public bool Immutable;
    /// <summary>gl.TEXTURE_BASE_LEVEL and MAX_LEVEL, and a bit per level the page has given an image. A write to one of them clears Judged.</summary>
    public int BaseLevel, MaxLevel = 1000; public ulong Filled; public bool Judged;
    /// <summary>The levels a shader sees; NoBase, NoMips: it samples as black, as in WebGL, at all or with a mipmapped filter.</summary>
    public int First, Last; bool noBase, noMips;
    public bool Incomplete(int minFilter) { if (!Judged) Judge(); return minFilter >= 0x2700 ? noMips : noBase; }
    void Judge() {
        Judged = true; noBase = noMips = false; First = 0; Last = (int)Levels - 1;
        if (External) return;
        if (Immutable) { First = Math.Clamp(BaseLevel, 0, Last); Last = Math.Clamp(MaxLevel, First, Last); return; }
        noBase = BaseLevel > MaxLevel || BaseLevel >= Levels || (Filled >> BaseLevel & 1) == 0;
        if (noBase) { noMips = true; return; }
        First = BaseLevel;
        int size = (int)Math.Max(1, Math.Max(Math.Max(W, H), ViewType == ImageViewType.Type3D ? D : 1) >> First);
        int last = Math.Min(MaxLevel, First + System.Numerics.BitOperations.Log2((uint)size)); ulong need = (2UL << last) - (1UL << First);
        noMips = (Filled & need) != need; Last = !noMips ? last : First > 0 ? First : (int)Levels - 1; // read without mips then
    }
    /// <summary>Samples per pixel (renderbufferStorageMultisample); 1 otherwise.</summary>
    public int Samples = 1;
    /// <summary>The engine output (not owned): only views are destroyed.</summary>
    public bool External;
    public Dictionary<long, ImageView> AttViews = new();
    /// <summary>3D: a 2D image for each layer that was drawn into (Flat).</summary>
    public Dictionary<long, GlTexture> Flats;
    /// <summary>The page gave its contents up (invalidateFramebuffer): it has no image until it is drawn into again (Revive).</summary>
    public bool Discarded;
    /// <summary>Its image lies in memory shared with other discarded targets; null when it has memory of its own.</summary>
    public SharedTargets.Place Place;
    /// <summary>The open pass started it cleared, and nothing says yet that its contents are needed after the pass: it has an image
    /// without memory (<see cref="TransientTargets"/>). The end of the pass gives it a place, unless the page has given it up by then.</summary>
    public bool Transient;
    /// <summary>ENGINE_motion: the last motion frame that placed vertices with it, and a copy of what frame KeptFrame read.</summary>
    public int MotionFrame = -1, KeptFrame = -1; public GlTexture Kept;
    static long serials; public readonly long Serial = ++serials;
}
sealed class Attachment { public bool Rb; public int Id, Level, Layer; }
sealed class Fbo {
    /// <summary>Colour attachments by index (WebGL2 COLOR_ATTACHMENT0 + i; the default framebuffer has one).</summary>
    public readonly Attachment[] Colors = new Attachment[Executor.MaxColorAttachments]; public Attachment Depth, Stencil;
    /// <summary>gl.drawBuffers: bit i draws output i into Colors[i]. gl.readBuffer: the attachment read, -1 for NONE.</summary>
    public int DrawMask = 1, ReadIndex;
    /// <summary>ENGINE_motion: the texture that takes the motion, and whether the next pass empties it.</summary>
    public Attachment Motion; public bool MotionFresh;
}
sealed class SamplerBinding { public string Name; public uint Binding; public int Count, Dim; public bool Shadow; public int[] Units; public int GlType;
    /// <summary>ENGINE_motion: reads the texture as the last frame did.</summary>
    public bool Previous; }
sealed class UniformInfo { public string Name; public int GlType, Size; public List<(int stage, Leaf leaf)> Targets = new(); public SamplerBinding Sampler; }
sealed class GlProgram {
    public int Id; public bool Ok; public string Log = "";
    public ShaderModule Vs, Fs; public DescriptorSetLayout SetLayout; public PipelineLayout Layout;
    public byte[] VsData, FsData; public bool VsDirty = true, FsDirty = true; public ulong VsOff, FsOff;
    public List<UniformInfo> Uniforms = new(); public List<(string name, int type, int size, int loc)> Attribs = new();
    public List<(UniformInfo u, int element)> Locs = new(); public Dictionary<string, int> LocByName = new();
    public List<IoVar> Inputs = new(); public List<SamplerBinding> Samplers = new();
    public List<BlockBinding> Blocks = new(), Storage = new();
    /// <summary>ENGINE_compute: the compute stage is Vs/VsWords/VsData (default block at binding 0) and there is no Fs.</summary>
    public bool IsCompute; public Pipeline ComputePipe;
    /// <summary>ENGINE_motion: the program that also writes motion; in that one, the page's program and where its uniforms come from.</summary>
    public GlProgram Motion, MotionOf; public bool MotionReady; public List<(int stage, bool before, int to, int from, int size)> MotionUniforms = new();
    public double CompileMs; public string VsFile, FsFile; public uint[] VsWords, FsWords; public long Epoch = -1;
    public bool UsesWindowY;
    /// <summary>The material's type and name, as three.js writes them into its shaders (WebGl2BackendOptions.GpuMarkers).</summary>
    public string Material;
    /// <summary>The names of its stages in the shader package (PipelineList), null without one.</summary>
    public string PackageName;
    /// <summary>Made in the background since it was linked; null when it was linked at once (WebGl2Backend.Link).</summary>
    public ProgramParts Parts; public bool ComputeUsed;
    /// <summary>Colour outputs the fragment stage writes (a bit per location), and those that are not float.</summary>
    public int FsOutputs, FsNotFloat;
    /// <summary>Its own number, also when a program is linked again under the same id: pipelines and vertex layouts are kept by it.</summary>
    static int serials; public readonly int Serial = System.Threading.Interlocked.Increment(ref serials);
    /// <summary>gl.deleteProgram while it was in use: it goes when another program is used.</summary>
    public bool Deleted;
    /// <summary>ENGINE_motion: where viewMatrix and modelViewMatrix are in the vertex stage's uniforms (three.js WebGLRenderer), -1 without them.</summary>
    public int ViewAt = -1, ModelViewAt = -1;
    /// <summary>J25: a later link of the same id replaced this program (uniforms by location then reach the new one).</summary>
    public bool Replaced;
    /// <summary>The fragment stage for the y-flipped engine output: gl_FragCoord.y and dFdy as GL has them (window height by specialization constant 7).</summary>
    public uint[] FsFlipWords; public ShaderModule FsFlip;
}
readonly record struct PipeKey(int Program, int Layout, int Blend, int Stencil, int DepthRaster, ulong ColorFmts, int DepthFmt, int Topology, int Samples, int FlipHeight, uint ViewMask, byte Shading);

unsafe sealed partial class Executor : IDisposable {
    /// <summary>WebGL2 MAX_COLOR_ATTACHMENTS / MAX_DRAW_BUFFERS at most (Chrome's value too); the device's limit may be lower.</summary>
    public const int MaxColorAttachments = 8;
    readonly Gpu g; readonly Vk vk; readonly Func<int, GlProgram> linked;
    public readonly HashSet<string> Unsupported = new();
    public readonly List<object> ProgramLog = new();
    // GL objects
    readonly Dictionary<int, GlBuffer> buffers = new(); readonly Dictionary<int, GlTexture> textures = new();
    readonly Dictionary<int, Fbo> fbos = new(); readonly Dictionary<int, GlTexture> rbs = new();
    readonly Dictionary<int, GlProgram> programs = new(); readonly Dictionary<int, Vao> vaos = new();
    // GL state
    int arrayBuffer, uniformBuffer, copyReadBuffer, copyWriteBuffer, storageBuffer, packBuffer, otherBuffer;
    const int GlUniformBuffer = 0x8A11, GlStorageBuffer = 0x90D2, MaxShadow = 65536;
    readonly (int id, ulong offset, ulong size)[] uniformPoints = new (int, ulong, ulong)[24], storagePoints = new (int, ulong, ulong)[16]; Vao vao; GlProgram program; int drawFb, readFb, boundRb;
    readonly Dictionary<int, SamplerState> samplerObjects = new(); readonly SamplerState[] unitSamplers = new SamplerState[32]; // null: the texture's own
    int activeUnit; readonly int[,] units = new int[32, 4]; // 0=2D 1=cube 2=3D 3=2DArray
    bool blend, depthTest, cull, scissorTest, polyOffset, stencilTest, alphaToCoverage;
    int eqRgb = 0x8006, eqA = 0x8006, srcRgb = 1, dstRgb = 0, srcA = 1, dstA = 0, depthFunc = 0x201, cullMode = 0x405, frontFace = 0x901, colorMask = 15;
    bool depthMask = true; float polyFactor, polyUnits; readonly float[] blendColor = new float[4];
    int vx, vy, vw, vh, sx, sy, sw, sh; readonly float[] clearColor = new float[4]; float clearDepth = 1; int clearStencil;
    bool unpackFlip, unpackPremul; int unpackAlign = 4, unpackRowLength, unpackImageHeight, unpackSkipPixels, unpackSkipRows, unpackSkipImages;
    // Stencil, front [0] and back [1]. The canvas has a stencil buffer for the page only when it asked for one (getContext's stencil).
    readonly StencilFace[] stencil = [new(), new()]; bool canvasStencil;
    sealed class StencilFace { public int Func = 0x207, Ref, Fail = 0x1E00, DepthFail = 0x1E00, Pass = 0x1E00; public uint Read = 0xFF, Write = 0xFF; }
    // Where commands go that name a target nothing is bound to (WebGL: INVALID_OPERATION, and the page goes on).
    GlTexture nothingBound = new(); GlBuffer noBuffer = new();
    readonly float[] generic = new float[64];
    // Vulkan side
    public int Width, Height; public GlTexture DefaultColor, DefaultDepth;
    bool inRendering, needBarrier, renderFlip; int renderFb = -1;
    bool FrontFaceCw => (frontFace == 0x901) != renderFlip; Extent2D renderExtent; Format renderDepthFmt;
    // The colour attachments drawn into (a bit per index) and their formats, a byte per index (0: none; every colour format here is below 256).
    int renderDrawMask; ulong renderColorFmts;
    Pipeline boundPipeline; readonly Dictionary<PipeKey, Pipeline> pipelines = new();
    readonly Dictionary<string, int> layoutIds = new(); readonly List<(VertexInputBindingDescription[] b, VertexInputAttributeDescription[] a, VertexInputBindingDivisorDescription[] d)> layouts = new();
    readonly Dictionary<(int, int, int, int, int, int, int, int, int, int), Sampler> samplers = new();
    readonly GlTexture[] dummies = new GlTexture[13];
    readonly Dictionary<Format, FormatFeatureFlags> formatFeatures = new();
    VkBuffer readback; DeviceMemory readbackMem; byte* readbackPtr; ulong readbackSize;
    public int Draws, PipelinesCreated, Uploads; public long UploadBytes;
    // J21 diagnostics (WebGl2BackendOptions.RecordBreakdown): Stopwatch ticks of the record, by part (BreakdownNames).
    public long[] Breakdown; long bt;
    public static readonly string[] BreakdownNames = ["uniform ops (decode + write into the program's block)", "draw: render pass + vertex layout",
        "draw: pipeline (key, lookup, bind)", "draw: dynamic state (viewport, scissor, depth bias, blend constants)", "draw: vertex buffers",
        "draw: uniform copy + descriptors", "draw: index buffer + vkCmdDraw", "other ops"];
    void Lap(int part) { long t = Stopwatch.GetTimestamp(); Breakdown[part] += t - bt; bt = t; }
    static readonly nint Main = SilkMarshal.StringToPtr("main");

    // Created inside the first engine frame (g.Cmd is the frame command buffer).
    public Executor(Gpu gpu, Func<int, GlProgram> linked, int w, int h) {
        g = gpu; vk = gpu.vk; this.linked = linked; Width = w; Height = h;
        vaos[0] = vao = new Vao();
        vw = sw = w; vh = sh = h;
        for (int i = 0; i < 16; i++) generic[i * 4 + 3] = 1;
        DefaultColor = NewImage(0x8058, Format.R8G8B8A8Unorm, 0x0DE1, (uint)w, (uint)h, 1, 1);
        DefaultDepth = NewImage(0x88F0, Format.D24UnormS8Uint, 0x0DE1, (uint)w, (uint)h, 1, 1, clearDepthTo: 1);
        fbos[0] = new Fbo { Depth = new Attachment { Rb = true, Id = -2 } };
        fbos[0].Colors[0] = new Attachment { Rb = true, Id = -1 };
        rbs[-1] = DefaultColor; rbs[-2] = DefaultDepth;
        foreach (var (dim, sh) in new[] { (1, false), (3, false), (2, false), (4, false), (1, true) }) Dummy(dim, sh, 0);
    }

    // ---------------- command stream ----------------
    public void Execute(ReadOnlySpan<int> w, ReadOnlySpan<byte> ext, IReadOnlyList<ReadOnlyMemory<byte>> apart) {
        var f = MemoryMarshal.Cast<int, float>(w);
        int i = 0;
        while (i < w.Length) {
            var op = (Op)w[i++];
            if (Breakdown != null) bt = Stopwatch.GetTimestamp();
            switch (op) {
                case Op.CREATE_BUFFER: buffers[w[i++]] = new GlBuffer(); break;
                case Op.DELETE_BUFFER: { if (buffers.Remove(w[i++], out var b)) FreeHost(b); if (b != null && b.Buf.Handle != 0) { ForgetMotion(b); var (bb, bm) = (b.Buf, b.Mem); g.Later(() => g.DestroyBuffer(bb, bm)); } break; }
                case Op.BIND_BUFFER: {
                    int t = w[i++], id = w[i++];
                    if (t == 0x8893) { vao.Element = id; } else BindSlot(t, id);
                    if (t != GlUniformBuffer && buffers.TryGetValue(id, out var bound)) Materialize(bound);
                    break;
                }
                case Op.BUFFER_DATA: {
                    int t = w[i++], size = w[i++];
                    var data = Payload(w, ref i, ext, apart);
                    var b = BufferAt(t);
                    if (t == GlUniformBuffer && size <= MaxShadow && b.Buf.Handle == 0) {
                        if (b.Shadow == null || b.Shadow.Length != size) b.Shadow = new byte[size]; else if (data.Length < size) Array.Clear(b.Shadow);
                        data.CopyTo(b.Shadow); b.Size = (ulong)size; b.ShadowDirty = true;
                        break;
                    }
                    if (b.Buf.Handle == 0 || b.Size != (ulong)size) {
                        ForgetMotion(b);
                        if (b.Buf.Handle != 0) { var (bb, bm) = (b.Buf, b.Mem); (b.Buf, b.Mem, b.Size) = (default, default, 0); g.Later(() => g.DestroyBuffer(bb, bm)); }
                        b.Shadow = null; // a uniform buffer that outgrew the shadow size
                        CreateGpuBuffer(b, (ulong)size);
                        if (data.Length < size && g.InBlock(b.Buf)) Zero(b, (ulong)data.Length);
                    } else if (data.Length < size) { KeepForMotion(b); Zero(b, (ulong)data.Length); } // the same size again without data: zeros, not the old bytes
                    if (data.Length > 0) UploadBuffer(b, 0, data);
                    break;
                }
                case Op.BUFFER_SUB_DATA: {
                    int t = w[i++], dst = w[i++];
                    var data = Payload(w, ref i, ext, apart);
                    var b = BufferAt(t);
                    if ((ulong)(uint)dst + (ulong)data.Length > b.Size) { Refused("bufferSubData past the end of the buffer"); break; }
                    if (b.Shadow != null) {
                        data.CopyTo(b.Shadow.AsSpan(dst)); b.ShadowDirty = true;
                    } else UploadBuffer(b, (ulong)dst, data);
                    break;
                }
                case Op.UNIFORM_BLOCK_BINDING: { int id = w[i++], block = w[i++], point = w[i++]; if (programs.TryGetValue(id, out var p)) p.Blocks[block].Point = point; break; }
                case Op.BIND_BUFFER_RANGE: {
                    int t = w[i++], point = w[i++], id = w[i++], offset = w[i++], size = w[i++]; // size -1: the whole buffer
                    BindSlot(t, id);
                    if (t == GlStorageBuffer && buffers.TryGetValue(id, out var bound)) Materialize(bound);
                    (t == GlUniformBuffer ? uniformPoints : storagePoints)[point] = (id, (ulong)offset, size < 0 ? ulong.MaxValue : (ulong)size);
                    break;
                }
                case Op.CLEAR_BUFFER: { int kind = w[i++], index = w[i++], type = w[i++]; var v = w.Slice(i, 4); i += 4; ClearBuffer(kind, index, type, v); break; }
                case Op.COPY_BUFFER: {
                    int rt = w[i++], wt = w[i++], src = w[i++], dst = w[i++], size = w[i++];
                    var a = BufferAt(rt); var b = BufferAt(wt); Materialize(a); Materialize(b);
                    if (src < 0 || dst < 0 || size < 0 || (ulong)src + (ulong)size > a.Size || (ulong)dst + (ulong)size > b.Size) { Refused("copyBufferSubData past the end of a buffer"); break; }
                    KeepForMotion(b);
                    BeforeTransfer(); var region = new BufferCopy((ulong)src, (ulong)dst, (ulong)size);
                    if (size > 0) vk.CmdCopyBuffer(g.Cmd, a.Buf, b.Buf, 1, &region);
                    needBarrier = true; if (g.WholePasses) FullBarrier(); // BeforeWrite only knows uploads
                    break;
                }
                case Op.READ_BUFFER_DATA: { int t = w[i++], src = w[i++], size = w[i++]; ReadBufferData(BufferAt(t), src, size); break; }
                case Op.DISPATCH: { int x = w[i++], y = w[i++], z = w[i++]; Dispatch((uint)x, (uint)y, (uint)z); break; }
                case Op.CREATE_TEXTURE: textures[w[i]] = new GlTexture { Id = w[i] }; i++; break;
                case Op.DELETE_TEXTURE: {
                    int id = w[i++]; if (upscalers.Remove(id, out var up)) UpDestroy(up);
                    if (id == 0) break;
                    // It is unbound from every unit and leaves the bound framebuffers.
                    for (int u = 0; u < 32; u++) for (int s = 0; s < 4; s++) if (units[u, s] == id) units[u, s] = 0;
                    Detach(false, id);
                    if (textures.Remove(id, out var t)) Destroy(t); break;
                }
                case Op.BIND_TEXTURE: { int t = w[i++], id = w[i++]; units[activeUnit, TargetSlot(t)] = id; break; }
                case Op.BIND_SAMPLER: { int unit = w[i++], id = w[i++]; if (unit is < 0 or >= 32) break; if (id != 0 && !samplerObjects.ContainsKey(id)) samplerObjects[id] = new(); unitSamplers[unit] = id == 0 ? null : samplerObjects[id]; break; }
                case Op.SAMPLER_PARAMETER: { int id = w[i++], pname = w[i++], v = w[i++]; if (!samplerObjects.TryGetValue(id, out var s)) samplerObjects[id] = s = new(); SamplerParameter(s, pname, v); break; }
                case Op.DELETE_SAMPLER: { if (samplerObjects.Remove(w[i++], out var s)) for (int u = 0; u < 32; u++) if (unitSamplers[u] == s) unitSamplers[u] = null; break; }
                case Op.ACTIVE_TEXTURE: activeUnit = w[i++]; break;
                case Op.TEX_PARAMETER: {
                    int t = w[i++], pname = w[i++], v = w[i++];
                    var tex = Bound(t);
                    switch (pname) {
                        case 0x813C: tex.BaseLevel = Math.Max(0, v); tex.Judged = false; break; case 0x813D: tex.MaxLevel = Math.Max(0, v); tex.Judged = false; break;
                        default: SamplerParameter(tex, pname, v); break;
                    }
                    break;
                }
                case Op.PIXEL_STORE: {
                    int pname = w[i++], v = w[i++];
                    switch (pname) {
                        case 0x9240: unpackFlip = v != 0; break; case 0x9241: unpackPremul = v != 0; break;
                        case 0x0CF5: unpackAlign = v; break; case 0x0CF2: unpackRowLength = v; break;
                        case 0x0CF3: unpackSkipRows = v; break; case 0x0CF4: unpackSkipPixels = v; break;
                        case 0x806E: unpackImageHeight = v; break; case 0x806D: unpackSkipImages = v; break;
                        case 0x0D05: case 0x9243: break; // colorspace conversion
                        default: Unsupported.Add("pixelStorei 0x" + pname.ToString("X")); break;
                    }
                    break;
                }
                case Op.TEX_STORAGE: {
                    int t = w[i++], levels = w[i++], ifmt = w[i++], tw = w[i++], th = w[i++], td = w[i++];
                    Define(Bound(t), t, ifmt, 0, 0, (uint)tw, (uint)th, (uint)td, (uint)levels);
                    Bound(t).Immutable = true; Bound(t).Judged = false;
                    break;
                }
                case Op.TEX_IMAGE: {
                    int t = w[i++], level = w[i++], ifmt = w[i++], tw = w[i++], th = w[i++], td = w[i++], fmt = w[i++], type = w[i++];
                    var data = Payload(w, ref i, ext, apart);
                    var tex = Bound(t);
                    int layer = t >= 0x8515 && t <= 0x851A ? t - 0x8515 : 0;
                    if (level == 0) {
                        bool face = t >= 0x8515 && t <= 0x851A;
                        int dt = face ? 0x8513 : t;
                        // Without pixels it is a render target: one level, until something asks for the others (AllLevels).
                        uint lv = dt == 0x806F || dt == 0x8C1A || data.Length == 0 ? 1u : (uint)(BitOperations_Log2(Math.Max(tw, th)) + 1);
                        bool same = tex.Img.Handle != 0 && tex.W == tw && tex.H == th && tex.Fmt == MapFormat(ifmt, fmt, type).vk && tex.Target == dt &&
                                    (dt == 0x0DE1 || dt == 0x8513 || tex.D == td || tex.Layers == td);
                        // The same again without pixels: an empty image, as in WebGL, not the old one. A cube map's other faces follow the first.
                        if (!same || data.Length == 0 && layer == 0) Define(tex, dt, ifmt, fmt, type, (uint)tw, (uint)th, (uint)td, lv);
                        tex.IFmt = ifmt;
                    }
                    else if (level >= tex.Levels) AllLevels(tex);
                    Given(tex, level, tw, th);
                    if (data.Length > 0) Upload(tex, level, 0, 0, layer, tw, th, td, fmt, type, data);
                    break;
                }
                case Op.TEX_SUB_IMAGE: {
                    int t = w[i++], level = w[i++], x = w[i++], y = w[i++], z = w[i++], tw = w[i++], th = w[i++], td = w[i++], fmt = w[i++], type = w[i++];
                    var data = Payload(w, ref i, ext, apart);
                    int layer = t >= 0x8515 && t <= 0x851A ? t - 0x8515 : z;
                    Upload(Bound(t), level, x, y, layer, tw, th, td, fmt, type, data);
                    break;
                }
                // J23: compressed (BC) data, as uploaded: no conversion, no flip (WebGL ignores UNPACK_FLIP_Y for compressed data).
                case Op.COMPRESSED_TEX_IMAGE: {
                    int t = w[i++], level = w[i++], ifmt = w[i++], tw = w[i++], th = w[i++], td = w[i++];
                    var data = Payload(w, ref i, ext, apart);
                    var tex = Bound(t);
                    bool face = t >= 0x8515 && t <= 0x851A;
                    int layer = face ? t - 0x8515 : 0;
                    if (level == 0) {
                        int dt = face ? 0x8513 : t;
                        uint lv = dt == 0x806F || dt == 0x8C1A ? 1u : (uint)(BitOperations_Log2(Math.Max(tw, th)) + 1);
                        bool same = tex.Img.Handle != 0 && tex.W == tw && tex.H == th && tex.Fmt == MapFormat(ifmt, 0, 0).vk && tex.Target == dt &&
                                    (dt == 0x0DE1 || dt == 0x8513 || tex.D == td || tex.Layers == td);
                        if (!same) Define(tex, dt, ifmt, 0, 0, (uint)tw, (uint)th, (uint)td, lv);
                    }
                    Given(tex, level, tw, th); UploadCompressed(tex, level, 0, 0, layer, tw, th, td, data);
                    break;
                }
                case Op.COMPRESSED_TEX_SUB_IMAGE: {
                    int t = w[i++], level = w[i++], x = w[i++], y = w[i++], z = w[i++], tw = w[i++], th = w[i++], td = w[i++]; i++; // format
                    var data = Payload(w, ref i, ext, apart);
                    int layer = t >= 0x8515 && t <= 0x851A ? t - 0x8515 : z;
                    UploadCompressed(Bound(t), level, x, y, layer, tw, th, td, data);
                    break;
                }
                case Op.COPY_TEX_SUB_IMAGE: {
                    int t = w[i++], level = w[i++], dx = w[i++], dy = w[i++], dz = w[i++], x = w[i++], y = w[i++], cw = w[i++], ch = w[i++];
                    CopyFromFramebuffer(Bound(t), level, dx, dy, t >= 0x8515 && t <= 0x851A ? t - 0x8515 : dz, x, y, cw, ch);
                    break;
                }
                case Op.GENERATE_MIPMAP: GenerateMipmap(Bound(w[i++])); break;
                case Op.CREATE_FRAMEBUFFER: fbos[w[i++]] = new Fbo(); break;
                case Op.DELETE_FRAMEBUFFER: { int id = w[i++]; if (drawFb == id) drawFb = 0; if (readFb == id) readFb = 0; if (renderFb == id) EndRendering(); fbos.Remove(id); break; }
                case Op.BIND_FRAMEBUFFER: {
                    int t = w[i++], id = w[i++];
                    if (t == 0x8D40 || t == 0x8CA9) drawFb = id;
                    if (t == 0x8D40 || t == 0x8CA8) readFb = id;
                    break;
                }
                case Op.DRAW_BUFFERS: {
                    int mask = w[i++]; var fb = fbos[drawFb];
                    if (fb.DrawMask != mask) { if (inRendering && renderFb == drawFb) EndRendering(); fb.DrawMask = mask; }
                    break;
                }
                case Op.INVALIDATE_FRAMEBUFFER: { int t = w[i++], colors = w[i++], rest = w[i++]; Invalidate(fbos[t == 0x8CA8 ? readFb : drawFb], colors, rest); break; }
                case Op.READ_BUFFER: fbos[readFb].ReadIndex = w[i++]; break;
                case Op.FB_TEXTURE: {
                    int t = w[i++], att = w[i++], tt = w[i++], tex = w[i++], level = w[i++], layer = w[i++];
                    if (tt >= 0x8515 && tt <= 0x851A) layer = tt - 0x8515;
                    if (level > 0 && textures.TryGetValue(tex, out var image) && level >= image.Levels) AllLevels(image);
                    Attach(t, att, tex == 0 ? null : new Attachment { Id = tex, Level = level, Layer = layer });
                    break;
                }
                case Op.CREATE_RENDERBUFFER: rbs[w[i]] = new GlTexture { Id = w[i] }; i++; break;
                case Op.DELETE_RENDERBUFFER: { int id = w[i++]; Detach(true, id); if (boundRb == id) boundRb = 0; if (rbs.Remove(id, out var t)) Destroy(t); break; }
                case Op.BIND_RENDERBUFFER: i++; boundRb = w[i++]; break;
                case Op.RB_STORAGE: {
                    int samples = w[i++], ifmt = w[i++], rw = w[i++], rh = w[i++];
                    if (!rbs.TryGetValue(boundRb, out var rb)) { Refused("renderbufferStorage without a renderbuffer"); break; }
                    EndRendering();
                    Destroy(rb);
                    var (vf, _, _, _) = MapFormat(ifmt, 0, 0);
                    var nr = NewImage(ifmt, vf, 0x0DE1, (uint)rw, (uint)rh, 1, 1, samples: SampleCount(vf, samples));
                    nr.Id = rb.Id; rbs[boundRb] = nr;
                    break;
                }
                case Op.FB_RENDERBUFFER: { int t = w[i++], att = w[i++], rb = w[i++]; Attach(t, att, rb == 0 ? null : new Attachment { Rb = true, Id = rb }); break; }
                case Op.LINK_PROGRAM: {
                    int id = w[i++];
                    var p = linked(id);
                    if (programs.GetValueOrDefault(id) == p) break; // linked twice since the last frame: the first command took the newest already
                    if (programs.Remove(id, out var old)) { old.Replaced = true; Release(old); }
                    if (p.Ok) { if (p.Parts is { } parts) parts.Objects.Run(); else CreateProgramObjects(p); }
                    programs[id] = p; if (old != null && program == old) program = p;
                    break;
                }
                case Op.DELETE_PROGRAM: { if (!programs.TryGetValue(w[i++], out var p)) break; if (p == program) p.Deleted = true; else Forget(p); break; }
                case Op.MOTION_PROGRAM: { var p = programs[w[i++]]; if (p.Motion is { MotionReady: false } m) { CreateProgramObjects(m); m.MotionReady = true; } break; }
                case Op.UPSCALE: { int c = w[i++], d = w[i++], m = w[i++], o = w[i++]; Upscale(c, d, m, o, MemoryMarshal.Cast<int, UpscaleFrame>(w.Slice(i, UpscaleFrame.Words))[0]); i += UpscaleFrame.Words; break; }
                case Op.MOTION_OBJECT: motionObject = w[i++]; break;
                case Op.MOTION_STILL: motionStill = w[i++] != 0; break;
                case Op.MOTION_FRAME: { int fb = w[i++], tex = w[i++]; MotionFrame(fb, tex); break; }
                case Op.USE_PROGRAM: { int id = w[i++]; var was = program; program = programs.GetValueOrDefault(id); if (was is { Deleted: true } && was != program) Forget(was); break; }
                case Op.CREATE_VAO: vaos[w[i]] = new Vao { Id = w[i] }; i++; break;
                case Op.DELETE_VAO: vaos.Remove(w[i++]); break;
                case Op.BIND_VAO: vao = vaos[w[i++]]; break;
                case Op.ENABLE_VAA: vao.A[w[i++]].Enabled = true; vao.Version++; break;
                case Op.DISABLE_VAA: vao.A[w[i++]].Enabled = false; vao.Version++; break;
                case Op.VAP: {
                    var a = vao.A[w[i++]];
                    a.Size = w[i++]; a.Type = w[i++]; a.Norm = w[i++] != 0; a.Stride = w[i++]; a.Offset = w[i++]; a.Integer = w[i++] != 0; a.Buffer = arrayBuffer;
                    vao.Version++;
                    break;
                }
                case Op.VA_DIVISOR: { var a = vao.A[w[i++]]; a.Divisor = w[i++]; vao.Version++; break; }
                case Op.VERTEX_ATTRIB: { int k = w[i++]; for (int c = 0; c < 4; c++) generic[k * 4 + c] = f[i++]; break; }
                case Op.ENABLE: case Op.DISABLE: {
                    bool on = op == Op.ENABLE; int cap = w[i++];
                    switch (cap) {
                        case 0x0BE2: blend = on; break; case 0x0B71: depthTest = on; break; case 0x0B44: cull = on; break;
                        case 0x0C11: scissorTest = on; break; case 0x8037: polyOffset = on; break;
                        case 0x809E: alphaToCoverage = on; break; // SAMPLE_ALPHA_TO_COVERAGE (J16d: three's Material.alphaToCoverage)
                        case 0x0B90: stencilTest = on; break;
                        case 0x0BD0: break; // dither
                        default: if (on) Unsupported.Add("enable 0x" + cap.ToString("X")); break;
                    }
                    break;
                }
                case Op.BLEND_EQUATION: eqRgb = w[i++]; eqA = w[i++]; break;
                case Op.BLEND_FUNC: srcRgb = w[i++]; dstRgb = w[i++]; srcA = w[i++]; dstA = w[i++]; break;
                case Op.BLEND_COLOR: for (int c = 0; c < 4; c++) blendColor[c] = f[i++]; break;
                case Op.DEPTH_FUNC: depthFunc = w[i++]; break;
                case Op.DEPTH_MASK: depthMask = w[i++] != 0; break;
                case Op.COLOR_MASK: colorMask = w[i++]; break;
                case Op.CULL_FACE: cullMode = w[i++]; break;
                case Op.FRONT_FACE: frontFace = w[i++]; break;
                case Op.POLYGON_OFFSET: polyFactor = f[i++]; polyUnits = f[i++]; break;
                case Op.STENCIL: { // what, which faces (GL), three values
                    int what = w[i++], face = w[i++], a = w[i++], b = w[i++], c = w[i++];
                    if (what == 3) { canvasStencil = a != 0; break; }
                    if (what == 4) { SetCanvasSamples(a); break; }
                    for (int k = 0; k < 2; k++) {
                        if (face == (k == 0 ? 0x405 : 0x404)) continue;
                        var s = stencil[k];
                        if (what == 0) (s.Func, s.Ref, s.Read) = (a, b, (uint)c); else if (what == 1) (s.Fail, s.DepthFail, s.Pass) = (a, b, c); else s.Write = (uint)a;
                    }
                    break;
                }
                case Op.VIEWPORT: vx = w[i++]; vy = w[i++]; vw = w[i++]; vh = w[i++]; break;
                case Op.SCISSOR: sx = w[i++]; sy = w[i++]; sw = w[i++]; sh = w[i++]; break;
                case Op.CLEAR_COLOR: for (int c = 0; c < 4; c++) clearColor[c] = f[i++]; break;
                case Op.CLEAR_DEPTH: clearDepth = f[i++]; break;
                case Op.CLEAR_STENCIL: clearStencil = w[i++]; break;
                case Op.CLEAR: Clear(w[i++]); break;
                case Op.UNIFORM_F: case Op.UNIFORM_I: {
                    int loc = w[i++], comps = w[i++], count = w[i++];
                    SetUniform(loc, op == Op.UNIFORM_F, 1, comps, count, w.Slice(i, comps * count));
                    i += comps * count;
                    break;
                }
                case Op.UNIFORM_MAT: {
                    int loc = w[i++], cols = w[i++], rows = w[i++], count = w[i++];
                    SetUniform(loc, true, cols, rows, count, w.Slice(i, cols * rows * count));
                    i += cols * rows * count;
                    break;
                }
                case Op.DRAW: {
                    int mode = w[i++], first = w[i++], count = w[i++], type = w[i++], indexed = w[i++], inst = w[i++];
                    Draw(mode, first, count, type, indexed == 1, inst);
                    break;
                }
                case Op.READ_PIXELS: {
                    int x = w[i++], y = w[i++], rw = w[i++], rh = w[i++], type = w[i++], pack = w[i++], serial = w[i++], row = w[i++]; // pack: -1 to the page, else the byte offset in the PIXEL_PACK_BUFFER; row: bytes from one row to the next
                    ReadPixels(x, y, rw, rh, type, pack, serial, row);
                    break;
                }
                case Op.BLIT_FRAMEBUFFER: {
                    int s0 = w[i++], s1 = w[i++], s2 = w[i++], s3 = w[i++], d0 = w[i++], d1 = w[i++], d2 = w[i++], d3 = w[i++], mask = w[i++], filter = w[i++];
                    BlitFramebuffer(s0, s1, s2, s3, d0, d1, d2, d3, mask, filter);
                    break;
                }
                case Op.CANVAS_SIZE: { // width then height setters send two; only the last of a run recreates the canvas
                    int cw = w[i++], ch = w[i++];
                    if (i >= w.Length || w[i] != (int)Op.CANVAS_SIZE) ResizeCanvas(cw, ch);
                    break;
                }
                default: throw new Exception($"unknown op {(int)op} at {i - 1}");
            }
            if (Breakdown != null) Lap(op is Op.UNIFORM_F or Op.UNIFORM_I or Op.UNIFORM_MAT ? 0 : op == Op.DRAW ? 6 : 7);
        }
    }
    // The canvas (default framebuffer) follows canvas.width/height. Old images retire with the slot fence.
    void ResizeCanvas(int w, int h) {
        w = Math.Max(1, w); h = Math.Max(1, h);
        if (w == Width && h == Height) return;
        EndRendering();
        Destroy(DefaultColor);
        Width = w; Height = h;
        DefaultColor = output.Handle != 0 && w == outputW && h == outputH ? WrapOutput() : NewImage(0x8058, Format.R8G8B8A8Unorm, 0x0DE1, (uint)w, (uint)h, 1, 1);
        DrawnCanvas();
        CanvasResizes++;
    }
    // getContext's antialias: the page draws into images of several samples, and DefaultColor gets their average before anything
    // reads it (the end of the frame, readPixels, copyTexImage2D, blitFramebuffer), as a browser's drawing buffer does.
    int canvasSamples = 1; GlTexture sampledColor; bool canvasDrawn; readonly Fbo canvasRead = new();
    // A post effect can replace the canvas colour every frame without ever writing its depth or stencil.
    // Until the first possible write, reviving that attachment (depth 1, stencil 0) reproduces it exactly.
    bool canvasDepthPristine;
    public int CanvasSamples => canvasSamples;
    void SetCanvasSamples(int samples) {
        samples = samples <= 1 ? 1 : SampleCount(DeviceDepthFormat(Format.D24UnormS8Uint), SampleCount(Format.R8G8B8A8Unorm, samples));
        if (samples == canvasSamples) return;
        if (outputLayers == 2 && samples != 1) throw new NotSupportedException("XR multiview requires single-sample rendering");
        EndRendering(); canvasSamples = samples; DrawnCanvas();
    }
    // The images the default framebuffer draws into, emptied: its size, samples or direction (rows from the top while Direct) changed.
    void DrawnCanvas() {
        Destroy(DefaultDepth); if (sampledColor != null) Destroy(sampledColor);
        canvasDepthPristine = canvasSamples > 1; // BlitFramebuffer cannot write a multisampled canvas.
        DefaultDepth = NewImage(0x88F0, Format.D24UnormS8Uint, DefaultColor.Layers == 2 ? 0x8C1A : 0x0DE1, (uint)Width, (uint)Height, DefaultColor.Layers, 1, clearDepthTo: 1, samples: canvasSamples);
        sampledColor = canvasSamples > 1 ? NewImage(0x8058, Format.R8G8B8A8Unorm, 0x0DE1, (uint)Width, (uint)Height, 1, 1, samples: canvasSamples) : null;
        rbs[-1] = sampledColor ?? DefaultColor; rbs[-2] = DefaultDepth; rbs[-3] = DefaultColor; canvasDrawn = true;
    }
    void AverageCanvas() {
        if (canvasSamples == 1 || !canvasDrawn) return;
        canvasDrawn = false;
        if (sampledColor.Discarded) { EndRendering(); return; } // given up (invalidateFramebuffer): undefined, the last picture stays
        if (g.WholePasses && inRendering && renderFb == 0 && !passResolved && passGiven == 0 && renderDrawMask == 1) {
            passColorTo = DefaultColor.View; passColorToIndex = 0; EndRendering(); return; // at the end of the pass that drew it
        }
        EndRendering(); if (needBarrier) FullBarrier();
        Mark("canvas average");
        var c = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo, ImageView = sampledColor.View, ImageLayout = ImageLayout.General, LoadOp = AttachmentLoadOp.Load, StoreOp = AttachmentStoreOp.Store,
            ResolveMode = ResolveModeFlags.AverageBit, ResolveImageView = DefaultColor.View, ResolveImageLayout = ImageLayout.General };
        var ri = new RenderingInfo { SType = StructureType.RenderingInfo, RenderArea = new Rect2D(default, new Extent2D((uint)Width, (uint)Height)), LayerCount = 1, ColorAttachmentCount = 1, PColorAttachments = &c };
        vk.CmdBeginRendering(g.Cmd, &ri); vk.CmdEndRendering(g.Cmd);
        FullBarrier();
    }
    // The framebuffer gl.readPixels and the copies read colour from.
    Fbo ColorSource() {
        if (readFb != 0 || canvasSamples == 1) return fbos[readFb];
        AverageCanvas(); canvasRead.Colors[0] ??= new Attachment { Rb = true, Id = -3 }; canvasRead.ReadIndex = fbos[0].ReadIndex;
        return canvasRead;
    }
    // Rows from the top, as the engine output has them.
    bool TopFirst(GlTexture t) => DefaultColor.External && (t.External || t == DefaultDepth || t == sampledColor);
    public int CanvasResizes;

    // ---------------- whole-frame mode: the default framebuffer is the engine output ----------------
    uint outputLayers = 1;
    Image output; Format outputFormat=Format.R8G8B8A8Unorm; uint outputW, outputH;
    /// <summary>For a canvas smaller than the output; null: enlarged evenly.</summary>
    public CanvasUpscaler CanvasScaler { get; init; }
    /// <summary>True while the default framebuffer is the engine output (drawn directly, y flipped).</summary>
    public bool Direct => DefaultColor.External;
    GlTexture WrapOutput() {
        var t = new GlTexture { Id = -1, Target = 0x0DE1, Img = output, Fmt = outputFormat, W = outputW, H = outputH, D = 1, Layers = outputLayers, Levels = 1,
            ViewType = outputLayers == 2 ? ImageViewType.Type2DArray : ImageViewType.Type2D, External = true };
        t.View = g.CreateView(output, t.ViewType, outputFormat, ImageAspectFlags.ColorBit, 0, 1, 0, outputLayers);
        return t;
    }
    // Start of a whole-frame engine frame: the output (Undefined on its first frame, else ColorAttachmentOptimal) becomes
    // General like every backend image. When the canvas has the output's size the default framebuffer is the output itself.
    public void BeginOutput(Image image, uint w, uint h, ImageLayout layout, Format format, uint viewMask, Extent2D capacity) {
        EndRendering();
        if (viewMask != 0 && (viewMask != 3 || g.WholePasses || canvasSamples != 1 || CanvasScaler != null))
            throw new NotSupportedException("XR multiview requires direct, single-sample primary rendering");
        uint layers = viewMask == 3 ? 2u : 1u;
        bool resetDepth = false;
        if (capacity.Width != 0) {
            // The swapchain stays at full size. Keep one matching depth image while the XR
            // camera, canvas and submitted rectangle move together inside that capacity.
            if (w > capacity.Width || h > capacity.Height || canvasSamples != 1 || CanvasScaler != null)
                throw new InvalidOperationException("Invalid adaptive XR canvas");
            bool resized = Width != w || Height != h;
            if (resized) CanvasResizes++;
            Width = (int)w; Height = (int)h;
            if (layers != outputLayers || format != outputFormat || image.Handle != output.Handle || resized || !DefaultColor.External) {
                outputLayers = layers; outputFormat = format; output = image; outputW = w; outputH = h;
                Destroy(DefaultColor);
                rbs[-1] = rbs[-3] = DefaultColor = WrapOutput();
            }
            if (DefaultDepth.Layers != layers || DefaultDepth.W != capacity.Width || DefaultDepth.H != capacity.Height) {
                Destroy(DefaultDepth);
                rbs[-2] = DefaultDepth = NewImage(0x88F0, Format.D24UnormS8Uint, layers == 2 ? 0x8C1A : 0x0DE1,
                    capacity.Width, capacity.Height, layers, 1, clearDepthTo: 1);
            } else resetDepth = resized;
        } else if (layers != outputLayers || format != outputFormat || image.Handle != output.Handle || w != outputW || h != outputH) {
            outputLayers = layers; outputFormat = format; output = image; outputW = w; outputH = h;
            bool direct = DefaultColor.External;
            if (DefaultColor.External) { Destroy(DefaultColor); DefaultColor = Width == w && Height == h ? WrapOutput() : NewImage(0x8058, Format.R8G8B8A8Unorm, 0x0DE1, (uint)Width, (uint)Height, 1, 1); }
            else if (Width == w && Height == h) { Destroy(DefaultColor); DefaultColor = WrapOutput(); }
            if (DefaultDepth.Layers != DefaultColor.Layers) DrawnCanvas();
            else if (canvasSamples == 1) rbs[-1] = DefaultColor; else if (direct != DefaultColor.External) DrawnCanvas();
            rbs[-3] = DefaultColor;
        }
        if (DefaultColor.External) canvasDrawn = true; // what the overlay left on the output goes
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, outputLayers);
        var toGeneral = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = layout, NewLayout = ImageLayout.General, Image = image, SubresourceRange = range,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            SrcAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit, DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.AllCommandsBit, 0, 0, null, 0, null, 1, &toGeneral);
        if (resetDepth) {
            var depth = new ImageSubresourceRange(ImageAspectFlags.DepthBit | (DefaultDepth.Stencil ? ImageAspectFlags.StencilBit : 0), 0, 1, 0, layers);
            var clear = new ClearDepthStencilValue(1, 0);
            vk.CmdClearDepthStencilImage(g.Cmd, DefaultDepth.Img, ImageLayout.General, &clear, 1, &depth);
        }
        if (layout == ImageLayout.Undefined) { var c = new ClearColorValue(0, 0, 0, 0); vk.CmdClearColorImage(g.Cmd, image, ImageLayout.General, &c, 1, &range); }
        FullBarrier();
    }
    // End of a whole-frame engine frame: leave the output in ColorAttachmentOptimal for the overlay and publication.
    public void EndOutput() {
        if (outputLayers == 2 && (!DefaultColor.External || canvasSamples != 1)) throw new InvalidOperationException("XR canvas must match both swapchain layers");
        AverageCanvas();
        if (CanvasScaler != null && Width <= outputW && Height <= outputH && (Width < outputW || Height < outputH)) {
            EndRendering(); FullBarrier(); Mark("canvas upscale");
            CanvasScaler.Record(DefaultColor.View, Width, Height, output, outputW, outputH);
            // What was bound before is gone, and the next frame's writes to the canvas wait for these reads.
            boundPipeline = default; needBarrier = true; return;
        }
        if (!DefaultColor.External) { CopyCanvasTo(output, outputW, outputH, ImageLayout.General); return; }
        EndRendering(); Mark("output end");
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, outputLayers);
        var back = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.General, NewLayout = ImageLayout.ColorAttachmentOptimal, Image = output, SubresourceRange = range,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            SrcAccessMask = AccessFlags.MemoryWriteBit, DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.AllCommandsBit, 0, 0, null, 0, null, 1, &back);
        // The next frame's writes to the output wait for the engine's reads (publication copy) by this frame's barrier chain.
        needBarrier = true;
    }
    // End of the engine frame: copy the canvas into the engine output (row 0 of the canvas is the GL bottom row,
    // row 0 of the output is the top), leaving the output in ColorAttachmentOptimal for the overlay and publication.
    public void CopyCanvasTo(Image output, uint ow, uint oh, ImageLayout outputLayout = ImageLayout.ColorAttachmentOptimal) {
        AverageCanvas();
        EndRendering(); FullBarrier(); Mark("canvas copy");
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        var toDst = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = outputLayout, NewLayout = ImageLayout.TransferDstOptimal, Image = output, SubresourceRange = range,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            SrcAccessMask = AccessFlags.ColorAttachmentWriteBit | AccessFlags.ColorAttachmentReadBit, DstAccessMask = AccessFlags.TransferWriteBit };
        vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &toDst);
        var b = new ImageBlit { SrcSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1), DstSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1) };
        b.SrcOffsets[0] = new Offset3D(0, Height, 0); b.SrcOffsets[1] = new Offset3D(Width, 0, 1);
        b.DstOffsets[0] = new Offset3D(0, 0, 0); b.DstOffsets[1] = new Offset3D((int)ow, (int)oh, 1);
        bool same = ow == (uint)Width && oh == (uint)Height;
        vk.CmdBlitImage(g.Cmd, DefaultColor.Img, ImageLayout.General, output, ImageLayout.TransferDstOptimal, 1, &b, same ? Filter.Nearest : Filter.Linear);
        var back = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.TransferDstOptimal, NewLayout = ImageLayout.ColorAttachmentOptimal, Image = output, SubresourceRange = range,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit, 0, 0, null, 0, null, 1, &back);
        // The canvas is read by the blit; the next frame's writes wait for it.
        needBarrier = true;
    }
    static int BitOperations_Log2(int v) => System.Numerics.BitOperations.Log2((uint)Math.Max(v, 1));
    // -2: none; -1 off len: large data copied into the frame arena at the gl call (off < 0: an array of its own); n >= 0: inline bytes.
    static ReadOnlySpan<byte> Payload(ReadOnlySpan<int> w, ref int i, ReadOnlySpan<byte> ext, IReadOnlyList<ReadOnlyMemory<byte>> apart) {
        int n = w[i++];
        if (n == -2) return default;
        if (n == -1) { int off = w[i++], len = w[i++]; return off < 0 ? apart[-1 - off].Span[..len] : ext.Slice(off, len); }
        var b = MemoryMarshal.AsBytes(w.Slice(i, (n + 3) >> 2))[..n];
        i += (n + 3) >> 2;
        return b;
    }
    int BufferFor(int target) => target switch {
        0x8893 => vao.Element, 0x8892 => arrayBuffer, GlUniformBuffer => uniformBuffer, 0x8F36 => copyReadBuffer, 0x8F37 => copyWriteBuffer, GlStorageBuffer => storageBuffer, GlPackBuffer => packBuffer, _ => otherBuffer
    };
    GlBuffer BufferAt(int target) { if (buffers.TryGetValue(BufferFor(target), out var b)) return b; Refused("a buffer command without a buffer bound to its target"); return noBuffer = new(); }
    /// <summary>What WebGL reports as an error and does not do: named once, and the page goes on.</summary>
    void Refused(string what) { string note = "WEBGL2_COMMAND_REFUSED: " + what + " (WebGL2: an error, the command does nothing)"; if (Unsupported.Add(note)) Console.Error.WriteLine(note); }
    void BindSlot(int target, int id) {
        switch (target) {
            case 0x8892: arrayBuffer = id; break; case GlUniformBuffer: uniformBuffer = id; break;
            case 0x8F36: copyReadBuffer = id; break; case 0x8F37: copyWriteBuffer = id; break;
            case GlStorageBuffer: storageBuffer = id; break; case GlPackBuffer: packBuffer = id; break; default: otherBuffer = id; break;
        }
    }
    void CreateGpuBuffer(GlBuffer b, ulong size) {
        (b.Buf, b.Mem, _) = g.CreateBuffer((size + 3) & ~3ul, BufferUsageFlags.VertexBufferBit | BufferUsageFlags.IndexBufferBit | BufferUsageFlags.UniformBufferBit | BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit | BufferUsageFlags.TransferSrcBit, false);
        b.Size = size; b.DrawnPass = b.Written = -1;
    }
    // bufferData without data (or with less) gives zeros in WebGL; a buffer in a shared block may start with an earlier buffer's bytes.
    void Zero(GlBuffer b, ulong from) {
        var cmd = BeforeWrite(b.DrawnPass, ref b.Written, "upload");
        vk.CmdFillBuffer(cmd, b.Buf, from & ~3ul, Vk.WholeSize, 0);
        (b.WrittenFrom, b.WrittenTo) = (0, b.Size); needBarrier = true;
    }
    // A uniform-only buffer that gets another use (vertex, storage, copy) moves to a Vulkan buffer.
    void Materialize(GlBuffer b) {
        if (b.Shadow == null) return;
        var bytes = b.Shadow; b.Shadow = null;
        CreateGpuBuffer(b, (ulong)bytes.Length); UploadBuffer(b, 0, bytes);
    }
    static int TargetSlot(int t) => t switch { 0x0DE1 => 0, 0x8513 => 1, 0x806F => 2, 0x8C1A => 3, _ => throw new Exception("texture target 0x" + t.ToString("X")) };
    GlTexture Bound(int target) {
        if (target >= 0x8515 && target <= 0x851A) target = 0x8513;
        if (textures.TryGetValue(units[activeUnit, TargetSlot(target)], out var t)) return t;
        // The command still has somewhere to go, and what it makes is dropped by the next such command.
        Refused("a texture command without a texture bound to its target"); Destroy(nothingBound); return nothingBound = new();
    }
    void Detach(bool renderbuffer, int id) {
        foreach (int f in new[] { drawFb, readFb }) {
            if (f == 0 || !fbos.TryGetValue(f, out var fb)) continue;
            bool Is(Attachment a) => a != null && a.Rb == renderbuffer && a.Id == id;
            for (int k = 0; k < MaxColorAttachments; k++) if (Is(fb.Colors[k])) { EndRendering(); fb.Colors[k] = null; }
            if (Is(fb.Depth)) { EndRendering(); fb.Depth = null; } if (Is(fb.Stencil)) { EndRendering(); fb.Stencil = null; }
        }
    }
    void Attach(int target, int att, Attachment a) {
        EndRendering();
        var fb = fbos[target == 0x8CA8 ? readFb : drawFb];
        switch (att) {
            case >= 0x8CE0 and < 0x8CE0 + MaxColorAttachments: fb.Colors[att - 0x8CE0] = a; break;
            case 0x8D00: fb.Depth = a; break;
            case 0x8D20: fb.Stencil = a; break;
            case 0x821A: fb.Depth = a; fb.Stencil = a; break;
            default: Unsupported.Add("framebuffer attachment 0x" + att.ToString("X")); break;
        }
    }

    // ---------------- synchronization helpers ----------------
    void FullBarrier() {
        var mb = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.MemoryWriteBit, DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        vk.CmdPipelineBarrier(g.Frame, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.AllCommandsBit, 0, 1, &mb, 0, null, 0, null);
        needBarrier = false; barriers++;
    }
    // A new command buffer. A frame whose recording stopped with an exception left its rendering open in one that is gone.
    public void NewCommands() {
        if (inRendering && g.WholePasses) {
            for (int k = 0; k < passColorCount; k++) GiveUp(Attached(passAttachments[k]), 3);
            GiveUp(Attached(passDepthAttachment), 3);
        }
        inRendering = false; renderFb = -1; passLayers.Clear();
    }
    public void EndRendering() {
        if (!inRendering) return;
        if (g.WholePasses) ReplayPass(); else vk.CmdEndRendering(g.Cmd);
        inRendering = false; renderFb = -1;
        FullBarrier();
        if (passLayers.Count > 0) { foreach (var l in passLayers) CopyLayer(l, back: true); passLayers.Clear(); FullBarrier(); }
    }
    void BeforeTransfer() { EndRendering(); if (needBarrier) FullBarrier(); }
    // A write to something the open render pass has not used goes before that pass (WholePasses); any other ends the pass.
    // written: the barrier count at the target's last write. Writes to different targets need no barrier between them, so that
    // Metal keeps a frame's many small copies in one encoder.
    CommandBuffer BeforeWrite(long drawnPass, ref long written, string label) {
        if (!g.WholePasses) { BeforeTransfer(); Mark(label); return g.Cmd; }
        if (inRendering && drawnPass == Passes) EndRendering();
        if (written == barriers) FullBarrier();
        written = barriers;
        if (!inRendering) Mark(label);
        return g.Frame;
    }
    long barriers;
    // Diagnostics (PassTimestamps): a timestamp starts a section; consecutive uploads are one section.
    string lastMark, passLabel;
    void Mark(string label) {
        if (!g.Marking || (label == "upload" && lastMark == "upload")) return;
        lastMark = label; g.Mark(label);
    }
    ulong Stage(ReadOnlySpan<byte> data, out byte* dst) => Stage((ulong)data.Length, out dst);
    ulong Stage(ulong n, out byte* dst) {
        ulong off = g.Staging.TryAlloc(n);
        dst = g.Staging.Ptr + off; return off;
    }

    void UploadBuffer(GlBuffer b, ulong dst, ReadOnlySpan<byte> data) {
        if (data.Length == 0) return;
#if ENGINE_ANDROID_DIAGNOSTICS
        if (Uploads < 12)
            Console.WriteLine($"ANDROID_UPLOAD buffer={b.Buf.Handle} at={dst} size={data.Length} start={Convert.ToHexString(data[..Math.Min(data.Length, 24)])}");
#endif
        if (dst + (ulong)data.Length > b.Size) throw new Exception("bufferSubData out of range");
        KeepForMotion(b);
        // Another part of a buffer copied since the last barrier: no barrier either.
        ulong end = dst + (ulong)data.Length; long before = barriers;
        bool apart = b.Written == barriers && (end <= b.WrittenFrom || dst >= b.WrittenTo);
        if (apart) b.Written = -1;
#if ENGINE_ANDROID_DIAGNOSTICS
        if (Uploads < 12) Console.WriteLine("ANDROID_UPLOAD begin transfer");
#endif
        var cmd = BeforeWrite(b.DrawnPass, ref b.Written, "upload");
        (b.WrittenFrom, b.WrittenTo) = apart && before == barriers ? (Math.Min(b.WrittenFrom, dst), Math.Max(b.WrittenTo, end)) : (dst, end);
        ulong off = Stage(data, out var p);
#if ENGINE_ANDROID_DIAGNOSTICS
        if (Uploads < 12) Console.WriteLine($"ANDROID_UPLOAD stage slot={g.Slot} off={off} length={data.Length} capacity={g.Staging.Size} writable={Gpu.CheckMapping(p, (ulong)data.Length)}");
#endif
        data.CopyTo(new Span<byte>(p, data.Length));
#if ENGINE_ANDROID_DIAGNOSTICS
        if (Uploads < 12) Console.WriteLine("ANDROID_UPLOAD staging complete");
#endif
        var region = new BufferCopy(off, dst, (ulong)data.Length);
#if ENGINE_ANDROID_DIAGNOSTICS
        g.Staging.UploadPending();
#endif
        vk.CmdCopyBuffer(cmd, g.Staging.Buffer, b.Buf, 1, &region);
#if ENGINE_ANDROID_DIAGNOSTICS
        if (Uploads < 12) Console.WriteLine("ANDROID_UPLOAD command recorded");
#endif
        needBarrier = true; Uploads++; UploadBytes += data.Length;
    }

    // ---------------- textures ----------------
    // (internalformat, format, type) -> Vulkan format, source bytes/pixel, destination bytes/pixel, flags
    public static (Format vk, int src, int dst, int kind) MapFormat(int ifmt, int fmt, int type) {
        // kind: 0 copy, 1 rgb8->rgba8, 2 rgb32f->rgba32f, 3 rgb16f->rgba16f, 4 float->half, 5 depth, 6 blocks, 7 rgb->rgba of integers, 8 rgb32f->rgba16f,
        // 9 rgb8->rgba8 signed, 10 / 11 three floats / halves -> one packed word, 12 4444, 13 5551, 14 565, 15 luminance, 16 luminance and alpha, 17 alpha -> rgba8
        switch (ifmt) {
            case 0x8058: return (Format.R8G8B8A8Unorm, 4, 4, 0);
            case 0x8C43: return (Format.R8G8B8A8Srgb, 4, 4, 0);
            case 0x8051: return (Format.R8G8B8A8Unorm, 3, 4, 1);
            case 0x8C41: return (Format.R8G8B8A8Srgb, 3, 4, 1);
            case 0x8229: return (Format.R8Unorm, 1, 1, 0);
            case 0x822B: return (Format.R8G8Unorm, 2, 2, 0);
            case 0x881A: return type == 0x1406 ? (Format.R16G16B16A16Sfloat, 16, 8, 4) : (Format.R16G16B16A16Sfloat, 8, 8, 0);
            case 0x881B: return type == 0x1406 ? (Format.R16G16B16A16Sfloat, 12, 8, 8) : (Format.R16G16B16A16Sfloat, 6, 8, 3);
            case 0x8F94: return (Format.R8SNorm, 1, 1, 0); case 0x8F95: return (Format.R8G8SNorm, 2, 2, 0);
            case 0x8F96: return (Format.R8G8B8A8SNorm, 3, 4, 9); case 0x8F97: return (Format.R8G8B8A8SNorm, 4, 4, 0);
            // integer textures (three.js BatchedMesh keeps its draw list in one). Three components are stored as four, the last 1.
            case 0x8231: return (Format.R8Sint, 1, 1, 0); case 0x8232: return (Format.R8Uint, 1, 1, 0);
            case 0x8233: return (Format.R16Sint, 2, 2, 0); case 0x8234: return (Format.R16Uint, 2, 2, 0);
            case 0x8235: return (Format.R32Sint, 4, 4, 0); case 0x8236: return (Format.R32Uint, 4, 4, 0);
            case 0x8237: return (Format.R8G8Sint, 2, 2, 0); case 0x8238: return (Format.R8G8Uint, 2, 2, 0);
            case 0x8239: return (Format.R16G16Sint, 4, 4, 0); case 0x823A: return (Format.R16G16Uint, 4, 4, 0);
            case 0x823B: return (Format.R32G32Sint, 8, 8, 0); case 0x823C: return (Format.R32G32Uint, 8, 8, 0);
            case 0x8D70: return (Format.R32G32B32A32Uint, 16, 16, 0); case 0x8D71: return (Format.R32G32B32A32Uint, 12, 16, 7);
            case 0x8D76: return (Format.R16G16B16A16Uint, 8, 8, 0); case 0x8D77: return (Format.R16G16B16A16Uint, 6, 8, 7);
            case 0x8D7C: return (Format.R8G8B8A8Uint, 4, 4, 0); case 0x8D7D: return (Format.R8G8B8A8Uint, 3, 4, 7);
            case 0x8D82: return (Format.R32G32B32A32Sint, 16, 16, 0); case 0x8D83: return (Format.R32G32B32A32Sint, 12, 16, 7);
            case 0x8D88: return (Format.R16G16B16A16Sint, 8, 8, 0); case 0x8D89: return (Format.R16G16B16A16Sint, 6, 8, 7);
            case 0x8D8E: return (Format.R8G8B8A8Sint, 4, 4, 0); case 0x8D8F: return (Format.R8G8B8A8Sint, 3, 4, 7);
            case 0x8059: return type == 0x1401 ? (Format.R8G8B8A8Unorm, 4, 4, 0) : (Format.A2B10G10R10UnormPack32, 4, 4, 0);
            case 0x906F: return (Format.A2B10G10R10UintPack32, 4, 4, 0);
            case 0x8C3D: return type == 0x1406 ? (Format.E5B9G9R9UfloatPack32, 12, 4, 10) : type == 0x140B ? (Format.E5B9G9R9UfloatPack32, 6, 4, 11) : (Format.E5B9G9R9UfloatPack32, 4, 4, 0);
            // 16-bit colours, kept as eight bits a component
            case 0x8056: return type == 0x8033 ? (Format.R8G8B8A8Unorm, 2, 4, 12) : (Format.R8G8B8A8Unorm, 4, 4, 0);
            case 0x8057: return type == 0x8034 ? (Format.R8G8B8A8Unorm, 2, 4, 13) : (Format.R8G8B8A8Unorm, 4, 4, 0);
            case 0x8D62: return type == 0x8363 ? (Format.R8G8B8A8Unorm, 2, 4, 14) : (Format.R8G8B8A8Unorm, 3, 4, 1);
            // LUMINANCE, LUMINANCE_ALPHA, ALPHA
            case 0x1909 when type == 0x1401: return (Format.R8G8B8A8Unorm, 1, 4, 15);
            case 0x190A when type == 0x1401: return (Format.R8G8B8A8Unorm, 2, 4, 16);
            case 0x1906 when type == 0x1401: return (Format.R8G8B8A8Unorm, 1, 4, 17);
            case 0x8814: return (Format.R32G32B32A32Sfloat, 16, 16, 0);
            case 0x8815: return (Format.R32G32B32A32Sfloat, 12, 16, 2);
            case 0x822D: return type == 0x1406 ? (Format.R16Sfloat, 4, 2, 4) : (Format.R16Sfloat, 2, 2, 0);
            case 0x822E: return (Format.R32Sfloat, 4, 4, 0);
            case 0x822F: return type == 0x1406 ? (Format.R16G16Sfloat, 8, 4, 4) : (Format.R16G16Sfloat, 4, 4, 0);
            case 0x8230: return (Format.R32G32Sfloat, 8, 8, 0);
            case 0x8C3A: return type == 0x1406 ? (Format.B10G11R11UfloatPack32, 12, 4, 10) : type == 0x140B ? (Format.B10G11R11UfloatPack32, 6, 4, 11) : (Format.B10G11R11UfloatPack32, 4, 4, 0);
            case 0x81A5: return (Format.D16Unorm, 2, 2, 5);
            case 0x81A6: return (Format.X8D24UnormPack32, 4, 4, 5);
            case 0x8CAC: return (Format.D32Sfloat, 4, 4, 5);
            case 0x88F0: return (Format.D24UnormS8Uint, 4, 4, 5);
            case 0x84F9: return (Format.D24UnormS8Uint, 4, 4, 5);
            case 0x8CAD: return (Format.D32SfloatS8Uint, 8, 8, 5);
            case 0x1908: if (type == 0x1401) return (Format.R8G8B8A8Unorm, 4, 4, 0); if (type == 0x1406) return (Format.R32G32B32A32Sfloat, 16, 16, 0); if (type == 0x140B) return (Format.R16G16B16A16Sfloat, 8, 8, 0);
                if (type == 0x8033) return MapFormat(0x8056, fmt, type); if (type == 0x8034) return MapFormat(0x8057, fmt, type); break;
            case 0x1907: if (type == 0x1401) return (Format.R8G8B8A8Unorm, 3, 4, 1); if (type == 0x8363) return MapFormat(0x8D62, fmt, type); break;
            // J23: BC (WEBGL_compressed_texture_s3tc / _s3tc_srgb, EXT_texture_compression_bptc / _rgtc): kind 6, block data.
            case 0x83F0: return (Format.BC1RgbUnormBlock, 0, 0, 6);
            case 0x83F1: return (Format.BC1RgbaUnormBlock, 0, 0, 6);
            case 0x83F2: return (Format.BC2UnormBlock, 0, 0, 6);
            case 0x83F3: return (Format.BC3UnormBlock, 0, 0, 6);
            case 0x8C4C: return (Format.BC1RgbSrgbBlock, 0, 0, 6);
            case 0x8C4D: return (Format.BC1RgbaSrgbBlock, 0, 0, 6);
            case 0x8C4E: return (Format.BC2SrgbBlock, 0, 0, 6);
            case 0x8C4F: return (Format.BC3SrgbBlock, 0, 0, 6);
            case 0x8E8C: return (Format.BC7UnormBlock, 0, 0, 6);
            case 0x8E8D: return (Format.BC7SrgbBlock, 0, 0, 6);
            case 0x8E8E: return (Format.BC6HSfloatBlock, 0, 0, 6);
            case 0x8E8F: return (Format.BC6HUfloatBlock, 0, 0, 6);
            case 0x8DBB: return (Format.BC4UnormBlock, 0, 0, 6);
            case 0x8DBC: return (Format.BC4SNormBlock, 0, 0, 6);
            case 0x8DBD: return (Format.BC5UnormBlock, 0, 0, 6);
            case 0x8DBE: return (Format.BC5SNormBlock, 0, 0, 6);
            // ASTC (WEBGL_compressed_texture_astc): GL and Vulkan list the block sizes in the same order.
            case >= 0x93B0 and <= 0x93BD: return (Format.Astc4x4UnormBlock + (ifmt - 0x93B0) * 2, 0, 0, 6);
            case >= 0x93D0 and <= 0x93DD: return (Format.Astc4x4SrgbBlock + (ifmt - 0x93D0) * 2, 0, 0, 6);
            case 0x1902: return type == 0x1406 ? (Format.D32Sfloat, 4, 4, 5) : type == 0x1403 ? (Format.D16Unorm, 2, 2, 5) : (Format.X8D24UnormPack32, 4, 4, 5);
        }
        throw new Exception($"texture format 0x{ifmt:X}/0x{fmt:X}/0x{type:X} not supported in J2");
    }
    // The block sizes of ASTC in the order of its formats; every block is 16 bytes.
    internal static readonly (int W, int H)[] AstcBlocks = [(4, 4), (5, 4), (5, 5), (6, 5), (6, 6), (8, 5), (8, 6), (8, 8), (10, 5), (10, 6), (10, 8), (10, 10), (12, 10), (12, 12)];
    static bool IsAstc(Format f) => f is >= Format.Astc4x4UnormBlock and <= Format.Astc12x12SrgbBlock;
    static (int W, int H) BlockSize(Format f) => IsAstc(f) ? AstcBlocks[(f - Format.Astc4x4UnormBlock) / 2] : (4, 4);
    // J23: bytes per block of a compressed format (0: not block compressed).
    internal static int BlockBytes(Format f) => f switch {
        Format.BC1RgbUnormBlock or Format.BC1RgbaUnormBlock or Format.BC1RgbSrgbBlock or Format.BC1RgbaSrgbBlock or Format.BC4UnormBlock or Format.BC4SNormBlock => 8,
        Format.BC2UnormBlock or Format.BC2SrgbBlock or Format.BC3UnormBlock or Format.BC3SrgbBlock or Format.BC5UnormBlock or Format.BC5SNormBlock
            or Format.BC6HUfloatBlock or Format.BC6HSfloatBlock or Format.BC7UnormBlock or Format.BC7SrgbBlock => 16,
        _ => IsAstc(f) ? 16 : 0,
    };
    static bool IsDepth(Format f) => f is Format.D16Unorm or Format.X8D24UnormPack32 or Format.D32Sfloat or Format.D24UnormS8Uint or Format.D32SfloatS8Uint;
    static bool HasStencil(Format f) => f is Format.D24UnormS8Uint or Format.D32SfloatS8Uint;
    // 0 float or normalized, 1 signed, 2 unsigned integers
    static int IntegerKind(Format f) => f switch {
        Format.R8Sint or Format.R16Sint or Format.R32Sint or Format.R8G8Sint or Format.R16G16Sint or Format.R32G32Sint or Format.R8G8B8A8Sint or Format.R16G16B16A16Sint or Format.R32G32B32A32Sint => 1,
        Format.R8Uint or Format.R16Uint or Format.R32Uint or Format.R8G8Uint or Format.R16G16Uint or Format.R32G32Uint or Format.R8G8B8A8Uint or Format.R16G16B16A16Uint or Format.R32G32B32A32Uint or Format.A2B10G10R10UintPack32 => 2,
        _ => 0 };
    FormatFeatureFlags Features(Format f) {
        if (!formatFeatures.TryGetValue(f, out var ff)) { FormatProperties fp; vk.GetPhysicalDeviceFormatProperties(g.Phys, f, &fp); formatFeatures[f] = ff = fp.OptimalTilingFeatures; }
        return ff;
    }
    // 24-bit depth is optional in Vulkan and absent on Apple GPUs. GL allows more depth bits than requested: use the 32-bit form.
    Format DeviceDepthFormat(Format f) =>
        f is not (Format.D24UnormS8Uint or Format.X8D24UnormPack32) || (Features(f) & FormatFeatureFlags.DepthStencilAttachmentBit) != 0 ? f
        : f == Format.D24UnormS8Uint ? Format.D32SfloatS8Uint : Format.D32Sfloat;
    // The page gave this level an image. (A cube map's level counts with its first face.)
    static void Given(GlTexture t, int level, int w, int h) {
        if (level < 0 || level >= t.Levels || w != Math.Max(1, t.W >> level) || h != Math.Max(1, t.H >> level)) return;
        t.Filled |= 1UL << level; t.Judged = false;
    }
    void SamplerParameter(SamplerState s, int pname, int v) {
        switch (pname) {
            case 0x2800: s.MagF = v; break; case 0x2801: s.MinF = v; break;
            case 0x2802: s.WrapS = v; break; case 0x2803: s.WrapT = v; break; case 0x8072: s.WrapR = v; break;
            case 0x884C: s.CompareMode = v; break; case 0x884D: s.CompareFunc = v; break;
            case 0x84FE: s.Aniso = v; break; case 0x813A: s.MinLod = v; break; case 0x813B: s.MaxLod = v; break;
            default: Unsupported.Add("texParameter 0x" + pname.ToString("X")); break;
        }
    }
    void Define(GlTexture t, int target, int ifmt, int fmt, int type, uint w, uint h, uint d, uint levels) {
        var (vf, _, _, _) = MapFormat(ifmt, fmt, type);
        var n = NewImage(ifmt, vf, target, w, h, d, levels);
        Destroy(t);
        t.Img = n.Img; t.Mem = n.Mem; t.View = n.View; t.Fmt = n.Fmt; t.W = n.W; t.H = n.H; t.D = n.D; t.Layers = n.Layers; t.Levels = n.Levels;
        t.Immutable = false; t.Filled = 0; t.Judged = false; t.DrawnPass = -1; t.Written = n.Written; t.ViewType = n.ViewType; t.Depth = n.Depth; t.Stencil = n.Stencil; t.Target = target; t.IFmt = ifmt; t.AttViews = new();
    }
    // GL samples -> a Vulkan count the device offers for this attachment format (GL: at least the request, up to MAX_SAMPLES).
    int SampleCount(Format vf, int requested) {
        if (requested <= 1) return 1;
        uint offered = (uint)(IsDepth(vf) ? g.Props.Limits.FramebufferDepthSampleCounts : g.Props.Limits.FramebufferColorSampleCounts);
        for (int s = 1; s <= 64; s <<= 1) if (s >= requested && (offered & (uint)s) != 0) return s;
        throw new Exception($"renderbufferStorageMultisample: {requested} samples not offered for {vf}");
    }
    // A new image starts like WebGL's: colour 0, depth 1.0 (the default clearDepth), stencil 0. Chrome clears a new depth renderbuffer
    // or depth texture that way before its first use; three.js PMREMGenerator.fromScene draws into a depth buffer it never clears (J17a).
    ImageUsageFlags UsageOf(Format vf, int samples, bool is3d) {
        var usage = ImageUsageFlags.SampledBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit;
        if (samples > 1) usage = ImageUsageFlags.TransferDstBit; // multisampled renderbuffer: drawn and resolved only
        if (IsDepth(vf)) usage |= ImageUsageFlags.DepthStencilAttachmentBit;
        else if ((Features(vf) & FormatFeatureFlags.ColorAttachmentBit) != 0 && !is3d) usage |= ImageUsageFlags.ColorAttachmentBit;
        return usage;
    }
    GlTexture NewImage(int ifmt, Format vf, int target, uint w, uint h, uint d, uint levels, float clearDepthTo = 1, int samples = 1, float clearAlphaTo = 0) {
        long written = -1; var cmd = BeforeWrite(-1, ref written, "create image");
        vf = DeviceDepthFormat(vf);
        bool depth = IsDepth(vf), cube = target == 0x8513, is3d = target == 0x806F, arr = target == 0x8C1A;
        var usage = UsageOf(vf, samples, is3d);
        uint layers = cube ? 6 : arr ? d : 1;
        var (img, mem) = g.CreateImage(is3d ? ImageType.Type3D : ImageType.Type2D, vf, w, h, is3d ? d : 1, layers, levels, usage, cube ? ImageCreateFlags.CreateCubeCompatibleBit : 0, (SampleCountFlags)samples);
        var aspect = depth ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit;
        var vt = cube ? ImageViewType.TypeCube : is3d ? ImageViewType.Type3D : arr ? ImageViewType.Type2DArray : ImageViewType.Type2D;
        ImageView view;
        try { view = g.CreateView(img, vt, vf, aspect, 0, levels, 0, layers); } catch { vk.DestroyImage(g.Device, img, null); g.FreeMemory(mem); throw; }
        // UNDEFINED -> GENERAL, then initialize like WebGL (colour and stencil 0, depth clearDepthTo)
        var full = depth ? ImageAspectFlags.DepthBit | (HasStencil(vf) ? ImageAspectFlags.StencilBit : 0) : ImageAspectFlags.ColorBit;
        var range = new ImageSubresourceRange(full, 0, levels, 0, layers);
        var ib = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.General, Image = img, SubresourceRange = range,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored, DstAccessMask = AccessFlags.TransferWriteBit };
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &ib);
        if (depth) { var c = new ClearDepthStencilValue(clearDepthTo, 0); vk.CmdClearDepthStencilImage(cmd, img, ImageLayout.General, &c, 1, &range); }
        else if (BlockBytes(vf) != 0) { } // a compressed image cannot be cleared; its levels come from compressedTex*Image
        else { var c = new ClearColorValue(0, 0, 0, clearAlphaTo); vk.CmdClearColorImage(cmd, img, ImageLayout.General, &c, 1, &range); }
        needBarrier = true;
        return new GlTexture { Written = written, Img = img, Mem = mem, View = view, Fmt = vf, W = w, H = h, D = is3d ? d : 1, Layers = layers, Levels = levels, ViewType = vt, Depth = depth, Stencil = HasStencil(vf), Target = target, Samples = samples };
    }
    void Destroy(GlTexture t) {
        if (t.Kept is { } kept) { t.Kept = null; t.MotionFrame = t.KeptFrame = -1; Destroy(kept); }
        if (t.Transient) EndRendering(); // now it has a place
        t.Discarded = false;
        if (t.Flats is { } flats) { if (passLayers.Count > 0) EndRendering(); t.Flats = null; foreach (var f in flats.Values) Destroy(f); }
        if (t.Img.Handle == 0) return;
        if (t.Place != null) {
            if (inRendering) EndRendering(); // the open pass may use it, and the next owner of the memory may be written before that pass
            shared.Return(t.Place); t.Place = null; t.Img = default; return;
        }
        if (t.External) {
            var (v, av) = (t.View, t.AttViews.Values.ToArray());
            g.Later(() => { foreach (var a in av) vk.DestroyImageView(g.Device, a, null); vk.DestroyImageView(g.Device, v, null); });
            t.Img = default; return;
        }
        var (img, mem, view, atts) = (t.Img, t.Mem, t.View, t.AttViews.Values.ToArray());
        g.Later(() => { foreach (var a in atts) vk.DestroyImageView(g.Device, a, null); vk.DestroyImageView(g.Device, view, null); vk.DestroyImage(g.Device, img, null); g.FreeMemory(mem); });
        t.Img = default;
    }
    static ushort Half(float v) => BitConverter.HalfToUInt16Bits((Half)v);
    void Upload(GlTexture t, int level, int x, int y, int layer, int w, int h, int d, int fmt, int type, ReadOnlySpan<byte> data) {
        if (data.Length == 0 || w <= 0 || h <= 0 || d <= 0) return;
        Revive(t, true);
        if (t.Img.Handle == 0) { Refused("tex(Sub)Image into a texture without an image"); return; }
        if (!Inside(t, level, x, y, layer, w, h, d)) { Refused($"tex(Sub)Image of {w}x{h}x{d} at ({x}, {y}, {layer}), level {level}, outside a {t.W}x{t.H} texture"); return; }
        var (_, srcBpp, dstBpp, kind) = MapFormat(FormatOfTexture(t, fmt, type), fmt, type);
        if (kind == 5) { Unsupported.Add("depth texture upload"); return; }
        KeepForMotion(t);
        int rowLen = unpackRowLength > 0 ? unpackRowLength : w;
        long srcRow = ((long)rowLen * srcBpp + unpackAlign - 1) / unpackAlign * unpackAlign, srcImage = srcRow * (unpackImageHeight > 0 ? unpackImageHeight : h);
        long start = unpackSkipImages * srcImage + unpackSkipRows * srcRow + (long)unpackSkipPixels * srcBpp;
        if (start + (d - 1) * srcImage + (h - 1) * srcRow + (long)w * srcBpp > data.Length) { Refused($"tex(Sub)Image: {data.Length} bytes are too few for {w}x{h}x{d}"); return; }
        int dstRow = w * dstBpp;
        ulong n = (ulong)dstRow * (ulong)h * (ulong)d;
        var cmd = BeforeWrite(t.DrawnPass, ref t.Written, "upload");
        ulong off = Stage(n, out var p);
        for (int z = 0; z < d; z++)
            for (int r = 0; r < h; r++) {
                int sr = unpackFlip ? h - 1 - r : r;
                var src = data.Slice((int)(start + z * srcImage + sr * srcRow), w * srcBpp);
                var dst = new Span<byte>(p + ((long)z * h + r) * dstRow, dstRow);
                switch (kind) {
                    case 0: src.CopyTo(dst); break;
                    case 1: for (int k = 0; k < w; k++) { dst[k * 4] = src[k * 3]; dst[k * 4 + 1] = src[k * 3 + 1]; dst[k * 4 + 2] = src[k * 3 + 2]; dst[k * 4 + 3] = 255; } break;
                    case 2: { var s = MemoryMarshal.Cast<byte, float>(src); var o = MemoryMarshal.Cast<byte, float>(dst); for (int k = 0; k < w; k++) { o[k * 4] = s[k * 3]; o[k * 4 + 1] = s[k * 3 + 1]; o[k * 4 + 2] = s[k * 3 + 2]; o[k * 4 + 3] = 1; } break; }
                    case 3: { var s = MemoryMarshal.Cast<byte, ushort>(src); var o = MemoryMarshal.Cast<byte, ushort>(dst); for (int k = 0; k < w; k++) { o[k * 4] = s[k * 3]; o[k * 4 + 1] = s[k * 3 + 1]; o[k * 4 + 2] = s[k * 3 + 2]; o[k * 4 + 3] = 0x3C00; } break; }
                    case 4: { var s = MemoryMarshal.Cast<byte, float>(src); var o = MemoryMarshal.Cast<byte, ushort>(dst); for (int k = 0; k < s.Length; k++) o[k] = Half(s[k]); break; }
                    default: ConvertRow(kind, t.Fmt, src, dst, w); break;
                }
                if (unpackPremul && t.Fmt is Format.R8G8B8A8Unorm or Format.R8G8B8A8Srgb)
                    for (int k = 0; k < w; k++) { int a = dst[k * 4 + 3]; for (int c = 0; c < 3; c++) dst[k * 4 + c] = (byte)((dst[k * 4 + c] * a + 127) / 255); }
            }
        var region = new BufferImageCopy {
            BufferOffset = off, ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)level, (uint)(t.ViewType == ImageViewType.Type3D ? 0 : layer), (uint)(t.ViewType == ImageViewType.Type2DArray ? d : 1)),
            ImageOffset = new Offset3D(x, y, t.ViewType == ImageViewType.Type3D ? layer : 0), ImageExtent = new Extent3D((uint)w, (uint)h, (uint)(t.ViewType == ImageViewType.Type3D ? d : 1))
        };
#if ENGINE_ANDROID_DIAGNOSTICS
        g.Staging.UploadPending();
#endif
        vk.CmdCopyBufferToImage(cmd, g.Staging.Buffer, t.Img, ImageLayout.General, 1, &region);
        needBarrier = true; Uploads++; UploadBytes += (long)n;
    }
    // The rarer conversions of a row of w pixels (MapFormat's kinds).
    static void ConvertRow(int kind, Format to, ReadOnlySpan<byte> src, Span<byte> dst, int w) {
        var s16 = MemoryMarshal.Cast<byte, ushort>(src); var s32 = MemoryMarshal.Cast<byte, float>(src); var d16 = MemoryMarshal.Cast<byte, ushort>(dst); var d32 = MemoryMarshal.Cast<byte, uint>(dst);
        static byte To8(int v, int max) => (byte)((v * 255 + max / 2) / max);
        int bytes = src.Length / Math.Max(1, w * 3);
        for (int k = 0; k < w; k++)
            switch (kind) {
                case 7: { var o = dst.Slice(k * 4 * bytes, 4 * bytes); src.Slice(k * 3 * bytes, 3 * bytes).CopyTo(o); o[(3 * bytes)..].Clear(); o[3 * bytes] = 1; break; }
                case 8: for (int c = 0; c < 3; c++) d16[k * 4 + c] = Half(s32[k * 3 + c]); d16[k * 4 + 3] = 0x3C00; break;
                case 9: src.Slice(k * 3, 3).CopyTo(dst[(k * 4)..]); dst[k * 4 + 3] = 127; break;
                case 10: d32[k] = Pack(to, s32[k * 3], s32[k * 3 + 1], s32[k * 3 + 2]); break;
                case 11: d32[k] = Pack(to, (float)BitConverter.UInt16BitsToHalf(s16[k * 3]), (float)BitConverter.UInt16BitsToHalf(s16[k * 3 + 1]), (float)BitConverter.UInt16BitsToHalf(s16[k * 3 + 2])); break;
                case 12: { int v = s16[k]; for (int c = 0; c < 4; c++) dst[k * 4 + c] = To8(v >> 12 - 4 * c & 15, 15); break; }
                case 13: { int v = s16[k]; for (int c = 0; c < 3; c++) dst[k * 4 + c] = To8(v >> 11 - 5 * c & 31, 31); dst[k * 4 + 3] = (byte)((v & 1) * 255); break; }
                case 14: { int v = s16[k]; dst[k * 4] = To8(v >> 11, 31); dst[k * 4 + 1] = To8(v >> 5 & 63, 63); dst[k * 4 + 2] = To8(v & 31, 31); dst[k * 4 + 3] = 255; break; }
                case 15: dst.Slice(k * 4, 3).Fill(src[k]); dst[k * 4 + 3] = 255; break;
                case 16: dst.Slice(k * 4, 3).Fill(src[k * 2]); dst[k * 4 + 3] = src[k * 2 + 1]; break;
                case 17: dst.Slice(k * 4, 3).Clear(); dst[k * 4 + 3] = src[k]; break;
            }
    }
    static uint Pack(Format to, float r, float g, float b) {
        if (to == Format.B10G11R11UfloatPack32) {
            // The exponent is a half's; the mantissa keeps 6 or 5 of its 10 bits.
            static uint Small(float v, int bits) => v > 0 ? (uint)BitConverter.HalfToUInt16Bits((Half)Math.Min(v, bits == 6 ? 65024f : 64512f)) >> 10 - bits : 0;
            return Small(r, 6) | Small(g, 6) << 11 | Small(b, 5) << 22;
        }
        const float most = 65408; r = r > 0 ? Math.Min(r, most) : 0; g = g > 0 ? Math.Min(g, most) : 0; b = b > 0 ? Math.Min(b, most) : 0;
        float max = Math.Max(r, Math.Max(g, b)); if (max <= 0) return 0;
        int e = Math.Max(-16, (int)Math.Floor(Math.Log2(max))) + 16; double unit = Math.Pow(2, e - 24);
        if ((int)Math.Floor(max / unit + 0.5) == 512) { e++; unit *= 2; }
        return (uint)Math.Floor(r / unit + 0.5) | (uint)Math.Floor(g / unit + 0.5) << 9 | (uint)Math.Floor(b / unit + 0.5) << 18 | (uint)e << 27;
    }
    // The region lies in that level of the texture.
    static bool Inside(GlTexture t, int level, int x, int y, int layer, int w, int h, int d) {
        if (level < 0 || level >= t.Levels || x < 0 || y < 0 || layer < 0) return false;
        long depth = t.ViewType == ImageViewType.Type3D ? Math.Max(1, t.D >> level) : t.Layers;
        return (long)x + w <= Math.Max(1, t.W >> level) && (long)y + h <= Math.Max(1, t.H >> level) && (long)layer + d <= depth;
    }
    // gl.copyTexSubImage2D/3D: what the read framebuffer shows, into a level of the texture (three.js copyFramebufferToTexture, copyTextureToTexture).
    void CopyFromFramebuffer(GlTexture t, int level, int dx, int dy, int layer, int x, int y, int w, int h) {
        var fb = ColorSource(); var a = fb.ReadIndex < 0 ? null : fb.Colors[fb.ReadIndex]; var from = Attached(a);
        if (t.Discarded) Revive(t, true);
        if (from is { Discarded: true }) { NoteDiscarded(from, "copyTexSubImage reads"); Revive(from, true); }
        if (from == null || from.Img.Handle == 0 || from.Samples > 1 || t.Img.Handle == 0 || t.Depth || BlockBytes(t.Fmt) != 0) { Refused("copyTexSubImage without a colour image of one sample to read, or into a texture that takes none"); return; }
        if (w < 0 || h < 0 || !Inside(t, level, dx, dy, layer, w, h, 1)) { Refused($"copyTexSubImage of {w}x{h} to ({dx}, {dy}), level {level}, outside a {t.W}x{t.H} texture"); return; }
        // What lies outside the framebuffer is not written.
        int fw = (int)Math.Max(1, from.W >> a.Level), fh = (int)Math.Max(1, from.H >> a.Level);
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = (int)Math.Min(fw, (long)x + w), y1 = (int)Math.Min(fh, (long)y + h);
        if (x1 <= x0 || y1 <= y0) return;
        dx += x0 - x; dy += y0 - y; KeepForMotion(t);
        BeforeTransfer(); Mark("copyTexSubImage");
        bool is3d = t.ViewType == ImageViewType.Type3D; int z = is3d ? layer : 0;
        // A 3D image's attachment is one of its slices.
        bool from3d = from.ViewType == ImageViewType.Type3D; int fz = from3d ? a.Layer : 0;
        var src = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)a.Level, from3d ? 0 : (uint)a.Layer, 1); var dst = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)level, is3d ? 0 : (uint)layer, 1);
        if (from.Fmt == t.Fmt && !from.External) {
            var region = new ImageCopy { SrcSubresource = src, DstSubresource = dst, SrcOffset = new Offset3D(x0, y0, fz), DstOffset = new Offset3D(dx, dy, z), Extent = new Extent3D((uint)(x1 - x0), (uint)(y1 - y0), 1) };
            vk.CmdCopyImage(g.Cmd, from.Img, ImageLayout.General, t.Img, ImageLayout.General, 1, &region);
        } else {
            var b = new ImageBlit { SrcSubresource = src, DstSubresource = dst };
            // The engine output has its top row first.
            b.SrcOffsets[0] = new Offset3D(x0, from.External ? fh - y0 : y0, fz); b.SrcOffsets[1] = new Offset3D(x1, from.External ? fh - y1 : y1, fz + 1);
            b.DstOffsets[0] = new Offset3D(dx, dy, z); b.DstOffsets[1] = new Offset3D(dx + x1 - x0, dy + y1 - y0, z + 1);
            vk.CmdBlitImage(g.Cmd, from.Img, ImageLayout.General, t.Img, ImageLayout.General, 1, &b, Filter.Nearest);
        }
        needBarrier = true; if (g.WholePasses) FullBarrier(); // BeforeWrite only knows uploads
    }
    // J23: block data of a compressed texture level (or a region of whole blocks; a region may end at the level's edge).
    void UploadCompressed(GlTexture t, int level, int x, int y, int layer, int w, int h, int d, ReadOnlySpan<byte> data) {
        if (w == 0 || h == 0) return;
        if (t.Img.Handle == 0) { Refused("compressedTex(Sub)Image into a texture without an image"); return; }
        if (!Inside(t, level, x, y, layer, w, h, d)) { Refused($"compressedTex(Sub)Image of {w}x{h}x{d} at ({x}, {y}, {layer}), level {level}, outside a {t.W}x{t.H} texture"); return; }
        int bb = BlockBytes(t.Fmt);
        if (bb == 0) { Unsupported.Add("compressedTex*Image into a " + t.Fmt + " texture"); return; }
        var (bw, bh) = BlockSize(t.Fmt);
        long need = (long)((w + bw - 1) / bw) * ((h + bh - 1) / bh) * bb * d;
        if (data.Length < need) { Unsupported.Add($"compressedTex*Image: {data.Length} bytes for {w}x{h}x{d} {t.Fmt} ({need} needed)"); return; }
        var cmd = BeforeWrite(t.DrawnPass, ref t.Written, "upload compressed");
        ulong off = Stage((ulong)need, out var p);
        data[..(int)need].CopyTo(new Span<byte>(p, (int)need));
        var region = new BufferImageCopy {
            BufferOffset = off, ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)level, (uint)(t.ViewType == ImageViewType.Type3D ? 0 : layer), (uint)(t.ViewType == ImageViewType.Type2DArray ? d : 1)),
            ImageOffset = new Offset3D(x, y, t.ViewType == ImageViewType.Type3D ? layer : 0), ImageExtent = new Extent3D((uint)w, (uint)h, (uint)(t.ViewType == ImageViewType.Type3D ? d : 1))
        };
#if ENGINE_ANDROID_DIAGNOSTICS
        g.Staging.UploadPending();
#endif
        vk.CmdCopyBufferToImage(cmd, g.Staging.Buffer, t.Img, ImageLayout.General, 1, &region);
        needBarrier = true; Uploads++; UploadBytes += need;
    }
    static int FormatOfTexture(GlTexture t, int fmt, int type) => t.IFmt != 0 ? t.IFmt : t.Fmt switch {
        Format.R8G8B8A8Unorm => fmt == 0x1907 ? 0x8051 : 0x8058,
        Format.R8G8B8A8Srgb => fmt == 0x1907 ? 0x8C41 : 0x8C43,
        Format.R8Unorm => 0x8229, Format.R8G8Unorm => 0x822B,
        Format.R16G16B16A16Sfloat => fmt == 0x1907 ? 0x881B : 0x881A,
        Format.R32G32B32A32Sfloat => fmt == 0x1907 ? 0x8815 : 0x8814,
        Format.R16Sfloat => 0x822D, Format.R32Sfloat => 0x822E, Format.R16G16Sfloat => 0x822F, Format.R32G32Sfloat => 0x8230,
        Format.B10G11R11UfloatPack32 => 0x8C3A,
        _ => 0x81A6,
    };
    // A texture defined without pixels has one level (most render targets never use another): give it the whole chain, level 0 kept.
    void AllLevels(GlTexture t) {
        Revive(t, true);
        bool is3d = t.ViewType == ImageViewType.Type3D; uint d = is3d ? t.D : t.ViewType == ImageViewType.Type2DArray ? t.Layers : 1;
        uint levels = (uint)(BitOperations_Log2((int)Math.Max(Math.Max(t.W, t.H), is3d ? t.D : 1)) + 1);
        if (t.Img.Handle == 0 || t.External || t.Immutable || t.Levels != 1 || levels == 1 || t.Samples > 1) return;
        EndRendering();
        var n = NewImage(0, t.Fmt, t.Target, (uint)t.W, (uint)t.H, d, levels);
        BeforeTransfer();
        var aspect = t.Depth ? ImageAspectFlags.DepthBit | (t.Stencil ? ImageAspectFlags.StencilBit : 0) : ImageAspectFlags.ColorBit;
        var region = new ImageCopy { SrcSubresource = new(aspect, 0, 0, t.Layers), DstSubresource = new(aspect, 0, 0, t.Layers), Extent = new Extent3D((uint)t.W, (uint)t.H, is3d ? t.D : 1) };
        vk.CmdCopyImage(g.Cmd, t.Img, ImageLayout.General, n.Img, ImageLayout.General, 1, &region);
        needBarrier = true;
        Destroy(t);
        t.Img = n.Img; t.Mem = n.Mem; t.View = n.View; t.Levels = n.Levels; t.Judged = false; t.DrawnPass = -1; t.Written = barriers; t.AttViews = new();
    }
    void GenerateMipmap(GlTexture t) {
        if (t.Levels <= 1) AllLevels(t);
        if (t.Levels <= 1) return;
        if (BlockBytes(t.Fmt) != 0) { Unsupported.Add("generateMipmap of a compressed texture (INVALID_OPERATION in WebGL)"); return; }
        BeforeTransfer();
        if (g.Marking) Mark($"mipmap {t.W}x{t.H} {t.Fmt} {t.Levels} levels");
        int from = Math.Min(t.BaseLevel, (int)t.Levels - 1), to = Math.Min(t.MaxLevel, (int)t.Levels - 1);
        for (int k = from + 1; k <= to; k++) t.Filled |= 1UL << k;
        t.Judged = false;
        for (uint l = (uint)from + 1; l <= to; l++) {
            var b = new ImageBlit {
                SrcSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, l - 1, 0, t.Layers),
                DstSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, l, 0, t.Layers)
            };
            b.SrcOffsets[1] = new Offset3D((int)Math.Max(1, t.W >> (int)(l - 1)), (int)Math.Max(1, t.H >> (int)(l - 1)), (int)Math.Max(1, t.D >> (int)(l - 1)));
            b.DstOffsets[1] = new Offset3D((int)Math.Max(1, t.W >> (int)l), (int)Math.Max(1, t.H >> (int)l), (int)Math.Max(1, t.D >> (int)l));
            vk.CmdBlitImage(g.Cmd, t.Img, ImageLayout.General, t.Img, ImageLayout.General, 1, &b, Filter.Linear);
            if (l == to) { FullBarrier(); break; }
            // The next blit reads only the level just written: a transfer-to-transfer barrier on that level
            // (J6: 11 levels of 1920x1080 RGBA16F 0.135 -> 0.112 ms against a full barrier per level).
            var lb = new ImageMemoryBarrier {
                SType = StructureType.ImageMemoryBarrier, SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.TransferReadBit,
                OldLayout = ImageLayout.General, NewLayout = ImageLayout.General, SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                Image = t.Img, SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, l, 1, 0, t.Layers)
            };
            vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &lb);
        }
    }
    // The levels of it that the shader sees, as a view of its own when they are not all.
    ImageView SampledView(GlTexture t) {
        if (t.First == 0 && t.Last >= t.Levels - 1) return t.View;
        long key = -2 - (t.First * 64 + t.Last);
        if (!t.AttViews.TryGetValue(key, out var v)) t.AttViews[key] = v = g.CreateView(t.Img, t.ViewType, t.Fmt, t.Depth ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit, (uint)t.First, (uint)Math.Min(t.Last, t.Levels - 1) - (uint)t.First + 1, 0, t.Layers);
        return v;
    }
    Sampler SamplerFor(GlTexture image, SamplerState t) {
        // Integers are never filtered (a linear filter would be an incomplete texture in WebGL and an error in Vulkan).
        bool whole = IntegerKind(image.Fmt) != 0; int minF = whole ? t.MinF < 0x2700 ? 0x2600 : 0x2700 : t.MinF, magF = whole ? 0x2600 : t.MagF;
        var key = (minF, magF, t.WrapS, t.WrapT, t.WrapR, t.CompareMode, t.CompareFunc, t.Aniso, t.MinLod, t.MaxLod);
        if (samplers.TryGetValue(key, out var s)) return s;
        static SamplerAddressMode Wrap(int w) => w switch { 0x812F => SamplerAddressMode.ClampToEdge, 0x8370 => SamplerAddressMode.MirroredRepeat, _ => SamplerAddressMode.Repeat };
        float lod0 = Math.Max(0, t.MinLod / 256f);
        bool mip = minF is 0x2700 or 0x2701 or 0x2702 or 0x2703;
        var ci = new SamplerCreateInfo {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = magF == 0x2600 ? Filter.Nearest : Filter.Linear,
            MinFilter = minF is 0x2600 or 0x2700 or 0x2702 ? Filter.Nearest : Filter.Linear,
            MipmapMode = minF is 0x2702 or 0x2703 ? SamplerMipmapMode.Linear : SamplerMipmapMode.Nearest,
            AddressModeU = Wrap(t.WrapS), AddressModeV = Wrap(t.WrapT), AddressModeW = Wrap(t.WrapR),
            AnisotropyEnable = t.Aniso > 1, MaxAnisotropy = Math.Min(t.Aniso, 16),
            CompareEnable = t.CompareMode == 0x884E, CompareOp = (CompareOp)(t.CompareFunc - 0x200),
            MinLod = mip ? lod0 : 0, MaxLod = mip ? Math.Max(lod0, t.MaxLod / 256f) : 0.25f, BorderColor = BorderColor.FloatOpaqueBlack
        };
        Gpu.Check(vk.CreateSampler(g.Device, &ci, null, &s));
        samplers[key] = s; return s;
    }
    // integers: what the sampler reads (IntegerKind)
    GlTexture Dummy(int dim, bool shadow, int integers) {
        int k = shadow ? 4 : dim switch { 1 => 0, 3 => 1, 2 => 2, _ => 3 } + (integers == 0 ? 0 : 1 + 4 * integers);
        if (dummies[k] != null) return dummies[k];
        int target = dim switch { 3 => 0x8513, 2 => 0x806F, 4 => 0x8C1A, _ => 0x0DE1 };
        var t = NewImage(0, shadow ? Format.X8D24UnormPack32 : integers switch { 0 => Format.R8G8B8A8Unorm, 1 => Format.R8G8B8A8Sint, _ => Format.R8G8B8A8Uint }, target, 1, 1, 1, 1, clearDepthTo: 0, clearAlphaTo: 1); // unbound shadow sampler: as before; colour: opaque black (WebGL)
        if (shadow) t.CompareMode = 0x884E;
        return dummies[k] = t;
    }

    public void Dispose() {
        if (rateImage != null) Destroy(rateImage);
        CanvasScaler?.Dispose();
        foreach (var p in pipelines.Values) vk.DestroyPipeline(g.Device, p, null);
        foreach (var s in samplers.Values) vk.DestroySampler(g.Device, s, null);
        foreach (var p in programs.Values) DestroyProgram(p);
        foreach (var t in textures.Values) Destroy(t);
        foreach (var t in rbs.Values) Destroy(t);
        Destroy(nothingBound); if (partColor != null) Destroy(partColor); if (partDepth != null) Destroy(partDepth); if (noBuffer.Buf.Handle != 0) g.DestroyBuffer(noBuffer.Buf, noBuffer.Mem);
        foreach (var t in dummies) if (t != null) Destroy(t);
        foreach (var b in buffers.Values) { ForgetMotion(b, idle: true); if (b.Buf.Handle != 0) g.DestroyBuffer(b.Buf, b.Mem); if (b.Host.Handle != 0) { Packed?.TryRemove(b.HostSerial, out _); g.DestroyBuffer(b.Host, b.HostMem); } }
        if (Environment.GetEnvironmentVariable("ENGINE_JS_CHECK_MOTION") == "1")
        {
            int kept = buffers.Values.Count(b => b.Kept.Handle != 0);
            Console.Error.WriteLine($"JS_MOTION_DISPOSE copies={MotionCopies} kept={kept}");
        }
        if (readback.Handle != 0) g.DestroyBuffer(readback, readbackMem);
        DisposeMaskedClear(); DisposeUpscale(); shared?.Dispose(); transient?.Dispose();
    }
}
