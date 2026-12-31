using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

/// <summary>One frame of WebGL2 commands written on the game thread (JS) and recorded on the render thread.</summary>
public sealed class WebGl2CommandFrame
{
    /// <summary>Ring words of the frame's final segment (a slice of the ring part owned by this frame).</summary>
    public ReadOnlyMemory<int> Words { get; init; }
    /// <summary>Earlier segments copied out when the ring part filled up mid-frame (J25: in buffers the host reuses once
    /// the frame is recorded).</summary>
    public IReadOnlyList<ReadOnlyMemory<int>> Overflow { get; init; } = [];
    /// <summary>Large payloads (over 256 KiB) copied at the gl call, addressed by (offset, length) in the words.</summary>
    public ReadOnlyMemory<byte> Arena { get; init; }
    /// <summary>Large payloads kept outside <see cref="Arena"/>, one each: offset -1 - index in the words.</summary>
    public IReadOnlyList<ReadOnlyMemory<byte>> ArenaApart { get; init; } = [];
    public long Sequence { get; init; }
    /// <summary>A new page replaces the previous one (a reload): before this frame runs, the backend drops every GL object,
    /// all GL state and the programs of the previous page, and draws with the programs linked since
    /// <see cref="WebGl2Backend.BeginContext"/>. false: the normal case.</summary>
    public bool ResetContext { get; init; }
    internal ConcurrentDictionary<int, GlProgram> Programs;
    // Filled on the render thread; read by the game thread after the engine fence of this frame.
    public long RecordStartTicks { get; internal set; }
    public long RecordEndTicks { get; internal set; }
    public int Slot { get; internal set; } = -1;
    public double GpuMilliseconds { get; internal set; }
    /// <summary>GPU time of each section of this frame in record order (label, ms), when <see cref="WebGl2BackendOptions.PassTimestamps"/> is on.</summary>
    public IReadOnlyList<KeyValuePair<string, double>> GpuSections { get; internal set; } = [];
    public bool Completed { get => completed; internal set => completed = value; }
    private volatile bool completed; // the game thread also polls it (TakePacked)
    /// <summary>Render thread: when the engine observed this frame's fence (Stopwatch ticks).</summary>
    public long CompletedTicks { get; internal set; }
    internal unsafe byte* ReadbackPointer;
    internal int ReadbackBytes; internal (int x, int y, int w, int h, int row)? ReadbackPart;
    /// <summary>Copies the readPixels result of this frame (valid after its completion).</summary>
    public unsafe void CopyReadback(Span<byte> destination)
    {
        if (!Completed || ReadbackPointer == null) throw new InvalidOperationException("WEBGL2_READBACK_NOT_READY");
        if (ReadbackPart is not { } part) { new ReadOnlySpan<byte>(ReadbackPointer, ReadbackBytes).CopyTo(destination); return; }
        for (int r = 0; r < part.h; r++) { int at = (part.y + r) * part.row + part.x; new ReadOnlySpan<byte>(ReadbackPointer + at, part.w).CopyTo(destination[at..]); }
    }
}

/// <summary>Options of <see cref="WebGl2Backend"/>.</summary>
public sealed record WebGl2BackendOptions
{
    /// <summary>Initial canvas (drawing buffer) size; three.js setSize and canvas.width/height change it later.</summary>
    public int CanvasWidth { get; init; } = 800;
    public int CanvasHeight { get; init; } = 600;
    /// <summary>The backend draws the whole engine frame: the engine records no scene pass (shadow, forward, FXAA) and the
    /// WebGL default framebuffer is the engine output itself while the canvas has the output's size (else the canvas is
    /// scaled into it). Off (the default): the canvas is copied over the output after the engine's own passes.</summary>
    public bool DrawsWholeFrame { get; init; }
    /// <summary>With <see cref="DrawsWholeFrame"/>: how a canvas smaller than the output is enlarged into it. A canvas of the
    /// output's size, or larger, is never changed by it.</summary>
    public CanvasUpscale Upscale { get; init; }
    /// <summary>0..1: how sharp <see cref="CanvasUpscale.Fsr1"/> makes the picture.</summary>
    public double UpscaleSharpness { get; init; } = 0.8;
    /// <summary>Optional folder for the translated GLSL of every program (diagnostics).</summary>
    public string GlslDirectory { get; init; }
    /// <summary>Optional SPIR-V disk cache folder (off by default). Keyed by the translated GLSL; see <see cref="SpirvDiskCache"/>.</summary>
    public string SpirvCacheDirectory { get; init; }
    /// <summary>Byte limit of the SPIR-V disk cache (oldest files go first). Default 64 MiB.</summary>
    public long SpirvCacheMaxBytes { get; init; } = SpirvDiskCache.DefaultMaxBytes;
    /// <summary>A shader package (<see cref="WebGl2Backend.WriteShaderPackage"/>) to read instead of translating GLSL. Required on iOS.
    /// A shader that is not in it fails to link with WEBGL2_SHADER_NOT_PACKAGED. The SPIR-V disk cache is not used with it.</summary>
    public string ShaderPackage { get; init; }
    /// <summary>Windows and macOS: <see cref="ShaderPackage"/> only saves time. A shader that is not in it is translated as without
    /// one, and a package that cannot be read or is of another engine version is not used (<see cref="WebGl2Backend.ShaderPackageSummary"/>).</summary>
    public bool ShaderPackageOptional { get; init; }
    /// <summary>With <see cref="ShaderPackage"/>: a list of the game's pipelines (<see cref="WebGl2Backend.WritePipelineList"/>). They are made on
    /// several threads from the start on, while the page loads. Not there: each is made when it is first drawn with.</summary>
    public string PipelineList { get; init; }
    /// <summary>With <see cref="PipelineList"/>: the engine output's height, which is part of the pipelines that draw straight into it. With another one they are made on demand. 0: the renderer's.</summary>
    public int OutputHeight { get; init; }
    /// <summary>Remember the pipelines in use for <see cref="WebGl2Backend.WritePipelineList"/>.</summary>
    public bool RecordPipelines { get; init; }
    /// <summary>Diagnostics: a GPU timestamp at every section of the frame (render pass, clear, resolve, mipmap, upload,
    /// output), read into <see cref="WebGl2CommandFrame.GpuSections"/>. Off by default. Timestamps serialize the sections.</summary>
    public bool PassTimestamps { get; init; }
    /// <summary>Diagnostics, with <see cref="PassTimestamps"/>: also a timestamp before every draw (label "draw n{count}x{instances} m{mode}").</summary>
    public bool DrawTimestamps { get; init; }
    /// <summary>Diagnostics: names the passes, uploads and resolves of a frame, and each draw by its material, for Nsight Graphics or RenderDoc
    /// (VK_EXT_debug_utils; nothing happens where the system does not have it: <see cref="WebGl2Backend.GpuMarkersActive"/>). No timestamps. Off by default.</summary>
    public bool GpuMarkers { get; init; }
    /// <summary>J21 diagnostics: time the record by part (<see cref="WebGl2Backend.RecordBreakdown"/>). Off by default; two
    /// clock reads per command and a few per draw.</summary>
    public bool RecordBreakdown { get; init; }
    /// <summary>Whether shader float arithmetic is kept as written, never fused or regrouped (what GLSL's <c>precise</c> does), so
    /// that a float hash gives the same value everywhere and value noise has no seams. Null (the default) follows the game's
    /// runtime option <c>Engine.WebGL2.AllowContraction</c> (true: may be fused) when it is set, else the graphics system:
    /// kept on Vulkan drivers, not kept on Metal (macOS, iOS), where it makes long shaders many times slower.</summary>
    public bool? UnfusedArithmetic { get; init; }
    /// <summary>Whether a render pass is kept in one piece: uploads of data the pass has not used yet run before it, a clear at
    /// its start replaces the load, and the multisample resolve right after it happens at its end. The picture is the same;
    /// a tile-based GPU no longer stores and reloads the image each time. Null (the default) follows the game's
    /// runtime option <c>Engine.WebGL2.WholePasses</c> when it is set, else: on Metal (macOS, iOS) only.</summary>
    public bool? WholePasses { get; init; }
    /// <summary>With <see cref="WholePasses"/>: whether a depth or multisampled target that is cleared at the start of a pass and
    /// given up right after it (<c>gl.invalidateFramebuffer</c>) has an image without memory. The picture is the same. Null (the
    /// default) follows the game's runtime option <c>Engine.WebGL2.TransientTargets</c> when it is set, else: on Metal
    /// (macOS, iOS) only.</summary>
    public bool? TransientTargets { get; init; }
    /// <summary>Further Vulkan device extensions to require (enabled with the backend's own features; none by default).</summary>
    public IReadOnlyList<string> AdditionalDeviceExtensions { get; init; }
}

/// <summary>
/// The WebGL2 backend: runs WebGL2 command streams (from three.js through Engine.Js) on the engine's Vulkan device,
/// inside the engine's GPU frame slots, and copies its canvas into the engine output before overlay and publication.
/// Pass it as <see cref="RenderWindowPresentationOptions.FrameRecorder"/>. Device features (Vulkan 1.3/1.4,
/// dynamic rendering, push descriptors, depth clip control) are enabled only for that renderer.
/// </summary>
public sealed class WebGl2Backend : ForwardFrameRecorder
{
    private readonly ForwardRecorderDeviceRequest request;
    private readonly ConcurrentQueue<WebGl2CommandFrame> frames = new();
    // The drawing page's programs (render thread), and where the game thread links: the same map, or the map of a page
    // that loads beside the drawing one (BeginContext) until its first frame replaces the context.
    private ConcurrentDictionary<int, GlProgram> programs = new();
    private ConcurrentDictionary<int, GlProgram> linking;
    private readonly ShaderCompiler compiler;
    private readonly string glslDirectory;
    private readonly int initialWidth, initialHeight;
    private readonly ManualResetEventSlim attached = new();
    private readonly WebGl2CommandFrame[] slotFrames = new WebGl2CommandFrame[Gpu.Slots];
    private readonly bool wholeFrame, timing, drawTiming, breakdown;
    private Gpu gpu;
    private Executor executor;
    private string info;
    private string deviceKey;
    private Exception attachFailure;
    /// <summary>Ledger owner of every native allocation made by this backend.</summary>
    public Guid Owner { get; } = Guid.NewGuid();
    /// <summary>Notes from linking (game thread).</summary>
    public HashSet<string> LinkNotes { get { CollectLinks(); return linkNotes; } }
    private readonly HashSet<string> linkNotes = [];
    /// <summary>Per-program compile log (game thread).</summary>
    public List<object> ProgramLog { get { CollectLinks(); return programLog; } }
    private readonly List<object> programLog = [];
    /// <summary>The rule in use: <see cref="WebGl2BackendOptions.UnfusedArithmetic"/>, resolved for this system.</summary>
    public bool UnfusedArithmetic { get; }
    public int ShadersCompiled => compiler.Compiled;
    public double ShaderCompileMilliseconds => compiler.TotalMs;
    public int Draws => executor?.Draws ?? 0;
    public int PipelinesCreated => executor?.PipelinesCreated ?? 0;
    /// <summary>Render-thread time in vkCreateGraphicsPipelines (through the engine's driver pipeline cache when it has one).</summary>
    public double PipelineCreateMilliseconds => gpu?.PipelineMs ?? 0;
    /// <summary>Whether the engine renderer offered a driver pipeline cache to the backend's pipelines.</summary>
    public bool UsesDriverPipelineCache => gpu?.UsesDriverCache ?? false;
    /// <summary>Game thread: adds the SPIR-V of every shader linked so far to a package file for <see cref="WebGl2BackendOptions.ShaderPackage"/>
    /// (an existing package at that path is kept and extended). Returns the number of shaders in the file.</summary>
    public int WriteShaderPackage(string path) => compiler.WritePackage(path);
    /// <summary>With <see cref="WebGl2BackendOptions.RecordPipelines"/>, between two frames: adds the pipelines used so far to a list for
    /// <see cref="WebGl2BackendOptions.PipelineList"/> (an existing one at that path is kept and extended). Returns how many are in it.</summary>
    public int WritePipelineList(string path) { lock (frames) return Engine.Rendering.WebGL2.PipelineList.Write(path, used ?? throw new InvalidOperationException("WEBGL2_PIPELINES_NOT_RECORDED: set WebGl2BackendOptions.RecordPipelines")); }
    private readonly List<string> used; private readonly string listPath; private readonly int outputHeight; private PipelineList prepared;
    /// <summary>Any thread: no new pipeline of <see cref="WebGl2BackendOptions.PipelineList"/> is begun while the app is away; those being made are finished.</summary>
    public void HoldPipelineList(bool hold) => prepared?.Hold(hold);
    /// <summary>The work of <see cref="WebGl2BackendOptions.PipelineList"/> so far, or null without one.</summary>
    public string PipelineListSummary => prepared is not { } l ? null : string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"{l.Made}/{l.Count} made{(l.Seconds > 0 ? $" in {l.Seconds:F1} s" : "")}, {l.Taken} taken, {l.Waited} waited for ({l.WaitedMilliseconds:F0} ms), {l.Failed} failed{(l.Problem != null ? ": " + l.Problem : "")}; on demand {PipelineCreateMilliseconds:F0} ms");
    /// <summary>Shaders in the shader package, those read from it and those that were not in it, or null without one.</summary>
    public Dictionary<string, object> ShaderPackageSummary() => compiler.PackageNote is { } note ? new() { ["notUsed"] = note }
        : compiler.PackageCount == 0 ? null : new() { ["shaders"] = compiler.PackageCount, ["read"] = compiler.PackageHits, ["notInPackage"] = compiler.PackageMisses };
    /// <summary>SPIR-V disk cache counters, or null when it is off.</summary>
    public Dictionary<string, object> SpirvCacheSummary() => compiler.Disk is not { } d ? null : new()
    {
        ["directory"] = d.Directory, ["maxBytes"] = d.MaxBytes, ["hits"] = d.Hits, ["misses"] = d.Misses, ["rejected"] = d.Rejected, ["evicted"] = d.Evicted,
        ["readMs"] = d.ReadMs, ["writeMs"] = d.WriteMs, ["notes"] = d.Notes.ToArray(),
    };
    public int CanvasResizes => executor?.CanvasResizes ?? 0;
    /// <summary>With <see cref="WebGl2BackendOptions.RecordBreakdown"/>: the record time so far by part (name, Stopwatch
    /// ticks), else null. Read after the frames it covers are recorded.</summary>
    public KeyValuePair<string, long>[] RecordBreakdown() { lock (frames) return executor?.Breakdown is { } b ? Executor.BreakdownNames.Select((n, i) => KeyValuePair.Create(n, b[i])).ToArray() : null; }
    /// <summary>Multisample resolves (blitFramebuffer) recorded so far.</summary>
    public int MultisampleResolves => executor?.Resolves ?? 0;
    /// <summary>Pipelines made with the y-flipped fragment stage (gl_FragCoord / dFdy drawn straight into the engine output).</summary>
    public int FlippedPipelines => executor?.FlippedPipelines ?? 0;
    public string[] Unsupported() { lock (frames) return executor?.Unsupported.Order().ToArray() ?? []; }
    public bool Detached { get; private set; }

    public WebGl2Backend(int canvasWidth, int canvasHeight, string glslDirectory = null)
        : this(new WebGl2BackendOptions { CanvasWidth = canvasWidth, CanvasHeight = canvasHeight, GlslDirectory = glslDirectory }) { }

    public WebGl2Backend(WebGl2BackendOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Upscale) || !(options.UpscaleSharpness is >= 0 and <= 1)) throw new ArgumentOutOfRangeException(nameof(options), $"WEBGL2_UPSCALE: {options.Upscale}, sharpness {options.UpscaleSharpness} (0..1)");
        if (options.Upscale != CanvasUpscale.Linear && !options.DrawsWholeFrame) throw new ArgumentException("WEBGL2_UPSCALE_WHOLE_FRAME: Upscale needs DrawsWholeFrame", nameof(options));
        canvasUpscale = options.Upscale; sharpness = (float)options.UpscaleSharpness;
        breakdown = options.RecordBreakdown;
        timing = options.PassTimestamps; drawTiming = options.PassTimestamps && options.DrawTimestamps;
        wholePasses = options.WholePasses ?? (AppContext.TryGetSwitch("Engine.WebGL2.WholePasses", out bool whole) ? whole : AppleHost.IsCurrent);
        transientTargets = options.TransientTargets ?? (AppContext.TryGetSwitch("Engine.WebGL2.TransientTargets", out bool without) ? without : AppleHost.IsCurrent);
        initialWidth = options.CanvasWidth; initialHeight = options.CanvasHeight; glslDirectory = options.GlslDirectory; wholeFrame = options.DrawsWholeFrame;
        UnfusedArithmetic = options.UnfusedArithmetic
            ?? (AppContext.TryGetSwitch("Engine.WebGL2.AllowContraction", out bool fused) ? !fused : !AppleHost.IsCurrent);
        compiler = new ShaderCompiler(options.SpirvCacheDirectory, options.SpirvCacheMaxBytes, UnfusedArithmetic, options.ShaderPackage, options.ShaderPackageOptional);
        listPath = options.PipelineList; outputHeight = options.OutputHeight; used = options.RecordPipelines ? [] : null;
#if ENGINE_ANDROID_DIAGNOSTICS
        request = new("Android emulator diagnostic", true, false, false, options.AdditionalDeviceExtensions?.ToArray(), options.GpuMarkers);
#else
        request = new("WebGL2 backend", true, true, true, options.AdditionalDeviceExtensions?.ToArray(), options.GpuMarkers);
#endif
        compiler.NamesAll = options.RecordPipelines;
        if (glslDirectory != null) Directory.CreateDirectory(glslDirectory);
    }

    private readonly bool wholePasses, transientTargets;
    private readonly CanvasUpscale canvasUpscale; private readonly float sharpness;
    /// <summary>Render passes recorded so far (every frame).</summary>
    public int RenderPasses => executor?.Passes ?? 0;
    internal override ForwardRecorderDeviceRequest DeviceRequest => request;
    internal override bool OwnsWholeFrame => wholeFrame;
    /// <summary>True while the WebGL default framebuffer is the engine output (whole-frame mode, canvas size == output size).</summary>
    public bool DrawsDirectly => executor?.Direct ?? false;
    /// <summary><see cref="WebGl2BackendOptions.GpuMarkers"/> is on and the system takes the names.</summary>
    public bool GpuMarkersActive => gpu?.Labels != null;

    internal override void Attach(ForwardRenderer renderer)
    {
        try
        {
            gpu = new Gpu(renderer, Owner) { Timing = timing, DrawTiming = drawTiming, WholePasses = wholePasses };
#if ENGINE_ANDROID_DIAGNOSTICS
            if (AppContext.TryGetSwitch("Engine.WebGL2.AndroidCommandUploads", out bool uploads) && uploads)
            {
                // Keep the primary buffer outside rendering until the pass's
                // uniforms have been transferred. Draws use a secondary buffer.
                gpu.WholePasses = true;
                gpu.CommandUploads = true;
                Console.WriteLine("ANDROID_VULKAN_DIAGNOSTICS command uploads enabled");
            }
#endif
            if (request.DebugLabels) gpu.Labels = GpuLabels.For(gpu);
            deviceKey = renderer.RecorderDeviceKey; listHeight = renderer.RecorderOutputHeight;
            // Half of the processors, and one for the page. The graphics system's own compiler does most of it, in its own process.
            if (compiler.Package != null && File.Exists(listPath)) prepared = new(gpu, compiler.Package, listPath, outputHeight > 0 ? outputHeight : renderer.RecorderOutputHeight, Math.Clamp(Environment.ProcessorCount - 2, 1, 4));
            var lim = gpu.Props.Limits;
            info = Json(new()
            {
                ["device"] = gpu.DeviceName, ["motion"] = SupportsMotion(gpu), ["parallelLink"] = LinksInBackground,
                ["driver"] = gpu.Driver,
                // J23: the compressed texture families the device samples (WEBGL_compressed_texture_s3tc, ..._s3tc_srgb,
                // EXT_texture_compression_bptc, ..._rgtc, WEBGL_compressed_texture_astc), comma separated.
                ["compressed"] = CompressedFamilies(gpu, renderer.RecorderBlockCompression, renderer.RecorderAstc),
                ["params"] = new Dictionary<string, object>
                {
                    // From the Vulkan limits, never below the WebGL2 minimums.
                    ["MAX_TEXTURE_IMAGE_UNITS"] = 16, ["MAX_VERTEX_TEXTURE_IMAGE_UNITS"] = 16, ["MAX_COMBINED_TEXTURE_IMAGE_UNITS"] = 32,
                    ["MAX_TEXTURE_SIZE"] = Math.Max(2048, (int)lim.MaxImageDimension2D), ["MAX_CUBE_MAP_TEXTURE_SIZE"] = Math.Max(2048, (int)lim.MaxImageDimensionCube),
                    ["MAX_3D_TEXTURE_SIZE"] = Math.Max(256, (int)lim.MaxImageDimension3D), ["MAX_ARRAY_TEXTURE_LAYERS"] = Math.Max(256, (int)lim.MaxImageArrayLayers),
                    ["MAX_RENDERBUFFER_SIZE"] = Math.Max(2048, (int)lim.MaxImageDimension2D),
                    ["MAX_VERTEX_ATTRIBS"] = 16, ["MAX_VERTEX_UNIFORM_VECTORS"] = Math.Max(256, (int)lim.MaxUniformBufferRange / 16),
                    ["MAX_FRAGMENT_UNIFORM_VECTORS"] = Math.Max(224, (int)lim.MaxUniformBufferRange / 16),
                    ["MAX_VARYING_VECTORS"] = Math.Max(15, (int)Math.Min(lim.MaxVertexOutputComponents, lim.MaxFragmentInputComponents) / 4),
                    ["MAX_COLOR_ATTACHMENTS"] = MaxColorTargets(lim), ["MAX_DRAW_BUFFERS"] = MaxColorTargets(lim),
                    ["MAX_SAMPLES"] = 4, ["MAX_UNIFORM_BLOCK_SIZE"] = (int)Math.Min(lim.MaxUniformBufferRange, 65536), ["UNIFORM_BUFFER_OFFSET_ALIGNMENT"] = (int)Math.Max(16, lim.MinUniformBufferOffsetAlignment), ["MAX_TEXTURE_MAX_ANISOTROPY_EXT"] = (int)lim.MaxSamplerAnisotropy,
                }
            });
        }
        catch (Exception e) { attachFailure = e; throw; }
        finally { attached.Set(); }
    }

    /// <summary>Device and limits as JSON for the JS gl (valid once the presenter exists).</summary>
    public string Info
    {
        get
        {
            if (!attached.Wait(TimeSpan.FromSeconds(30))) throw new InvalidOperationException("WEBGL2_BACKEND_NOT_ATTACHED");
            if (attachFailure != null) throw new InvalidOperationException("WEBGL2_BACKEND_ATTACH_FAILED", attachFailure);
            return info;
        }
    }

    /// <summary>Game thread, at linkProgram: compile and reflect (no GPU). Returns the program description for the JS gl.</summary>
    public string Link(int id, string vertexSource, string fragmentSource)
    {
        var p = Executor.Link(compiler, id, vertexSource, fragmentSource, glslDirectory, linkNotes, programLog);
        if (request.DebugLabels && SpirvPackage.Material(vertexSource) is { Length: > 0 } material) p.Material = material;
        (linking ?? programs)[id] = p;
        return Executor.ProgramInfo(p);
    }

    /// <summary>Game thread, at linkProgram of a compute program (ENGINE_compute).</summary>
    public string LinkCompute(int id, string source)
    {
        var p = Executor.LinkCompute(compiler, id, source, linkNotes, programLog);
        (linking ?? programs)[id] = p;
        return Executor.ProgramInfo(p);
    }

    /// <summary>KHR_parallel_shader_compile: programs are translated and their pipelines prepared on other threads
    /// (<see cref="BeginLink"/>). With a required shader package there is nothing to
    /// translate, but with the list of the app's pipelines a page is told when those of a program are made: a phone needs seconds for them at the first start.</summary>
    public bool LinksInBackground => compiler.Translates || prepared is { Count: > 0 };
    private sealed class LinkJob { public GlProgram Program; public Once Work; public string Info; public readonly HashSet<string> Notes = []; public readonly List<object> Log = []; }
    private readonly Dictionary<int, LinkJob> jobs = []; private int tickets; // game thread
    private readonly BackgroundWork threads = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 8));
    private readonly ConcurrentDictionary<GlProgram, bool> unused = new(); // prepared, and not yet the render thread's
    /// <summary>Game thread, at linkProgram: begins it on another thread and returns its ticket. fragmentSource null: a compute program.</summary>
    public int BeginLink(int id, string vertexSource, string fragmentSource)
    {
        var job = new LinkJob(); var map = linking ?? programs; int ticket = ++tickets;
        job.Work = new(() =>
        {
            var p = fragmentSource == null ? Executor.LinkCompute(compiler, id, vertexSource, job.Notes, job.Log)
                : Executor.Link(compiler, id, vertexSource, fragmentSource, glslDirectory, job.Notes, job.Log);
            if (fragmentSource != null && request.DebugLabels && SpirvPackage.Material(vertexSource) is { Length: > 0 } material) p.Material = material;
            if (p.Ok && compiler.Translates)
            {
                // The pipelines of the app's own list are being made already.
                p.Parts = new(gpu, p, threads, outputHeight > 0 ? outputHeight : listHeight, !(prepared?.Has(p.PackageName) ?? false));
                unused[p] = true; p.Parts.Begin();
            }
            job.Info = Executor.ProgramInfo(p); job.Program = p; map[id] = p;
        });
        jobs[ticket] = job; threads.Add(0, job.Work.Run); return ticket;
    }
    /// <summary>Game thread: whether the program is linked and can be drawn with without waiting (COMPLETION_STATUS_KHR). True too when it failed.</summary>
    public bool LinkReady(int ticket)
    {
        var job = jobs[ticket]; if (!job.Work.Done) return false;
        return job.Program is not { Ok: true } p || (p.Parts?.Ready ?? true) && (prepared?.Ready(p.PackageName ?? "") ?? true);
    }
    /// <summary>Game thread: the program's description for the JS gl; waits for the link (not for its pipelines). Once per ticket.</summary>
    public string EndLink(int ticket)
    {
        jobs.Remove(ticket, out var job);
        try { job.Work.Run(); return job.Info; }
        finally { linkNotes.UnionWith(job.Notes); programLog.AddRange(job.Log); }
    }
    // Notes of the links nobody asked about yet.
    private void CollectLinks()
    {
        foreach (var job in jobs.Values) if (job.Work.Done) { linkNotes.UnionWith(job.Notes); programLog.AddRange(job.Log); job.Notes.Clear(); job.Log.Clear(); }
    }
    private void DropUnused(IEnumerable<GlProgram> gone) { foreach (var p in gone.ToArray()) if (unused.TryRemove(p, out _)) { p.Parts.Dispose(); if (p.ComputePipe.Handle != 0) DestroyCompute(p); Executor.DestroyProgramObjects(gpu, p); } }
    private unsafe void DestroyCompute(GlProgram p) => gpu.vk.DestroyPipeline(gpu.Device, p.ComputePipe, null);
    private int listHeight;
    /// <summary>The pipelines made in parts so far, or null where the graphics system cannot.</summary>
    public string PipelinePartsSummary => gpu is not { PipelineLibraries: true } x ? null : string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"{x.PartsMade} parts, {x.PartsLinked} pipelines from them, {x.PartsOptimized} optimized, {x.PartsWaited} waited for ({x.PartsWaitedMs:F0} ms)");

    /// <summary>Game thread, before a program's first draw into a target with motion (ENGINE_motion): "" or why it cannot write motion.</summary>
    public string LinkMotion(int id, string vertexSource, string fragmentSource)
    {
        var p = (linking ?? programs)[id];
        p.Motion = Executor.LinkMotion(compiler, p, vertexSource, fragmentSource, linkNotes, programLog, glslDirectory, out var why);
        return p.Motion != null ? "" : why;
    }

    /// <summary>Game thread, before the first upscale (ENGINE_upscale): its shaders. Throws when they cannot be compiled.</summary>
    public void LinkUpscale() => upscale ??= new UpscaleCode(compiler);
    private volatile UpscaleCode upscale;

    /// <summary>Game thread: the pixels of a readPixels into a PIXEL_PACK_BUFFER (its serial), from byte <paramref name="from"/> of
    /// them. False while the GPU has not finished that frame: getBufferSubData then waits, as in WebGL2.</summary>
    public unsafe bool TakePacked(int serial, int from, Span<byte> destination)
    {
        if (!packed.TryGetValue(serial, out var p) || !p.Frame.Completed || (ulong)from + (ulong)destination.Length > p.Size) return false;
        new ReadOnlySpan<byte>((byte*)p.Pointer + from, destination.Length).CopyTo(destination);
        return true;
    }
    internal readonly record struct PackedRead(WebGl2CommandFrame Frame, nint Pointer, ulong Size);
    private readonly ConcurrentDictionary<int, PackedRead> packed = new();

    /// <summary>Game thread: queue one frame's commands. Submit one engine frame per queued command frame.</summary>
    public void Enqueue(WebGl2CommandFrame frame)
    {
        if (frame.ResetContext) { frame.Programs = linking ?? new(); linking = null; }
        frames.Enqueue(frame);
    }

    /// <summary>Game thread: a new page loads beside the drawing one. Its programs link into a separate map, which its
    /// first frame (<see cref="WebGl2CommandFrame.ResetContext"/>) makes current. <see cref="AbandonContext"/> if it fails.</summary>
    public void BeginContext() { linking = new(); trial = true; }
    /// <summary>Game thread, no frame in flight: the loading page failed; the drawing page goes on with its programs and state, also when
    /// the other one drew while it loaded (a readPixels in its module).</summary>
    public void AbandonContext()
    {
        var never = linking; linking = null; trial = false; if (never != null) DropUnused(never.Values);
        if (previous is not { } kept) return;
        if (executor != null) retired.Enqueue(executor);
        (executor, programs) = kept; previous = null;
    }
    /// <summary>Game thread, no frame in flight: the loaded page takes over; nothing goes back to the one before.</summary>
    public void CommitContext()
    {
        trial = false;
        if (previous is { } old && old.Executor != null) retired.Enqueue(old.Executor);
        previous = null;
    }
    // While a page loads (trial): the state it replaced, if it drew already.
    private bool trial; private (Executor Executor, ConcurrentDictionary<int, GlProgram> Programs)? previous;
    private readonly ConcurrentQueue<Executor> retired = new();

    /// <summary>Native bytes currently recorded under <see cref="Owner"/> in the engine device ledger.</summary>
    public long LedgerBytes => deviceKey is null ? 0 : ForwardRenderer.RecorderLedgerBytes(deviceKey, Owner);

    /// <summary>The render targets that share memory because the page gives their contents up (gl.invalidateFramebuffer).</summary>
    public SharedTargetMemory SharedTargetMemory => executor?.SharedTargetMemory ?? default;

    internal override bool SupportsXrShading => wholeFrame && !wholePasses && canvasUpscale == CanvasUpscale.Linear;
    internal override double XrGpuMs => gpu.SlotGpuMs[Gpu.SynchronousSlot];

    internal override unsafe void Record(ForwardRenderer renderer, in ForwardRecorderFrame frame)
    {
        long start = Stopwatch.GetTimestamp();
        int slot = Slot(frame.Slot);
        gpu.BeginSlot(slot, frame.Command);
        frames.TryDequeue(out var work);
        while (retired.TryDequeue(out var done)) gpu.Later(done.Dispose);
        if (work != null && work.ResetContext) ResetContext(work.Programs);
        if (executor == null) { var own = programs; executor = new Executor(gpu, id => { var p = own[id]; unused.TryRemove(p, out _); return p; }, initialWidth, initialHeight) { Forgotten = p => ((ICollection<KeyValuePair<int, GlProgram>>)own).Remove(new(p.Id, p)), UsesTransientTargets = transientTargets, CanvasScaler = canvasUpscale == CanvasUpscale.Fsr1 ? new CanvasUpscaler(gpu, sharpness) : null, Breakdown = breakdown ? new long[Executor.BreakdownNames.Length] : null }; }
        executor.TakeOptimized(); executor.NewCommands(); executor.UpscaleCode = upscale; executor.Prepared = prepared; executor.PipelineNames = used;
        if (wholeFrame) executor.BeginOutput(frame.Output, frame.Width, frame.Height, frame.OutputLayout, frame.Format, frame.ViewMask, frame.Shading.Capacity);
        if (wholeFrame) executor.SetXrShading(frame.Shading, frame.Width, frame.Height, frame.ViewMask);
        if (work != null)
        {
            work.Slot = slot; work.RecordStartTicks = start;
            executor.ReadbackPtr = null; executor.ReadbackBytes = 0; executor.Work = work; executor.Packed = packed;
            lock (frames)
            {
                foreach (var segment in work.Overflow) executor.Execute(segment.Span, work.Arena.Span, work.ArenaApart);
                executor.Execute(work.Words.Span, work.Arena.Span, work.ArenaApart);
            }
            work.ReadbackPointer = executor.ReadbackPtr; work.ReadbackBytes = executor.ReadbackBytes; work.ReadbackPart = executor.ReadbackPart;
        }
        if (wholeFrame) executor.EndOutput(); else executor.CopyCanvasTo(frame.Output, frame.Width, frame.Height);
        executor.EndFrame(partOfFrame: work is null or { ReadbackBytes: > 0 });
        gpu.EndSlot();
        slotFrames[slot] = work;
        if (work != null) work.RecordEndTicks = Stopwatch.GetTimestamp();
    }

    // A reload: a fresh executor (default GL state, no objects); the previous one is destroyed when this slot completes.
    private void ResetContext(ConcurrentDictionary<int, GlProgram> next)
    {
        var old = executor;
        executor = null;
        if (trial) previous = (old, programs); else if (old != null) gpu.Later(old.Dispose);
        programs = next;
        ContextResets++;
    }
    /// <summary>Reloads applied (<see cref="WebGl2CommandFrame.ResetContext"/>).</summary>
    public int ContextResets { get; private set; }


    // Engine slots 0/1 (threaded or local GPU frames); -1 is a synchronous GPU1 frame, completed before its draw returns.
    private static int Slot(int engineSlot) => engineSlot < 0 ? Gpu.SynchronousSlot : engineSlot;

    internal override void Complete(ForwardRenderer renderer, int engineSlot)
    {
        int slot = Slot(engineSlot);
        gpu.CompleteSlot(slot);
        if (slotFrames[slot] is { } work) { work.GpuMilliseconds = gpu.SlotGpuMs[slot]; if (timing) work.GpuSections = gpu.SlotSections[slot].ToArray(); work.CompletedTicks = Stopwatch.GetTimestamp(); work.Completed = true; slotFrames[slot] = null; }
    }

    internal override void Detach(ForwardRenderer renderer)
    {
        if (Detached) return;
        prepared?.Dispose(); threads.Dispose();
        while (retired.TryDequeue(out var done)) done.Dispose();
        previous?.Executor?.Dispose(); previous = null;
        executor?.Dispose();
        if (gpu != null) DropUnused(unused.Keys);
        gpu?.Dispose();
        executor = null;
        Detached = true;
    }

    /// <summary>Releases the shader compiler (after the presenter is disposed).</summary>
    public void DisposeCompiler() => compiler.Dispose();

    // ENGINE_motion and ENGINE_upscale: checked on Windows only so far. 16 more vertex attributes; FSR 2 writes r8, rg8, r16f and rg16f images.
    private static unsafe bool SupportsMotion(Gpu gpu)
    {
        if (!OperatingSystem.IsWindows() || gpu.Props.Limits.MaxVertexInputAttributes < 32 || gpu.Props.Limits.MaxVertexInputBindings < 32) return false;
        PhysicalDeviceFeatures f; gpu.vk.GetPhysicalDeviceFeatures(gpu.Phys, &f);
        return f.ShaderStorageImageExtendedFormats;
    }
    private static int MaxColorTargets(in PhysicalDeviceLimits lim) =>
        (int)Math.Min(Executor.MaxColorAttachments, Math.Min(lim.MaxColorAttachments, lim.MaxFragmentOutputAttachments));

    private static unsafe string CompressedFamilies(Gpu gpu, bool blockCompression, bool astc)
    {
        bool Sampled(params Format[] formats)
        {
            foreach (var f in formats)
            {
                FormatProperties p; gpu.vk.GetPhysicalDeviceFormatProperties(gpu.Phys, f, &p);
                if ((p.OptimalTilingFeatures & (FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit | FormatFeatureFlags.TransferDstBit))
                    != (FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit | FormatFeatureFlags.TransferDstBit)) return false;
            }
            return true;
        }
        var list = new List<string>();
        if (astc && Sampled([.. Enumerable.Range(0, Executor.AstcBlocks.Length * 2).Select(i => Format.Astc4x4UnormBlock + i)])) list.Add("astc");
        if (!blockCompression) return string.Join(',', list);
        if (Sampled(Format.BC1RgbUnormBlock, Format.BC1RgbaUnormBlock, Format.BC2UnormBlock, Format.BC3UnormBlock)) list.Add("s3tc");
        if (Sampled(Format.BC1RgbSrgbBlock, Format.BC1RgbaSrgbBlock, Format.BC2SrgbBlock, Format.BC3SrgbBlock)) list.Add("s3tc_srgb");
        if (Sampled(Format.BC7UnormBlock, Format.BC7SrgbBlock, Format.BC6HSfloatBlock, Format.BC6HUfloatBlock)) list.Add("bptc");
        if (Sampled(Format.BC4UnormBlock, Format.BC4SNormBlock, Format.BC5UnormBlock, Format.BC5SNormBlock)) list.Add("rgtc");
        return string.Join(',', list);
    }

    private static string Json(Dictionary<string, object> d)
    {
        using var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms)) Write(j, d);
        return Encoding.UTF8.GetString(ms.ToArray());
        static void Write(Utf8JsonWriter j, object v)
        {
            switch (v)
            {
                case Dictionary<string, object> o: j.WriteStartObject(); foreach (var (k, x) in o) { j.WritePropertyName(k); Write(j, x); } j.WriteEndObject(); break;
                case string s: j.WriteStringValue(s); break;
                case bool b: j.WriteBooleanValue(b); break;
                default: j.WriteNumberValue(Convert.ToDouble(v)); break;
            }
        }
    }
}
