using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.Vulkan;

public sealed record UiOverlayObservation(int Quads, int Textures, ulong CachedTextureBytes, long SubmittedSerial,
    CompiledRenderGraph? Graph, string Scope);

public sealed unsafe partial class ForwardRenderer
{
    private readonly UiOverlayShaderPaths? _overlayShaderPaths;
    private readonly record struct OverlayTexture(MaterialTarget Target, TextureSampler Sampler);
    private readonly Dictionary<string, OverlayTexture> _overlayTextures = new(StringComparer.Ordinal);
    private byte[] _overlayBytes = new byte[UiCanvas.MaximumQuads * 6 * 32];
    private NativeBuffer? _overlayVertices;
    private NativeBuffer? _hudUpload;
    private UiLayer? _liveHud;
    private long _hudRevision;

    private bool HudChanged(UiLayer layer) => layer.LiveCoverage is null
        ? _liveHud is not null : !ReferenceEquals(_liveHud, layer) || _hudRevision != layer.CoverageRevision;

    // The caller owns a retired slot (or the synchronous transfer buffer).
    // Size each slot on first use, even if the first label has not changed yet.
    private NativeBuffer HudUpload(GpuFrameSlot? slot, ulong bytes)
    {
        ref NativeBuffer? upload = ref (slot is null ? ref _hudUpload : ref slot.HudUpload);
        if (upload is null || upload.Bytes < bytes)
        {
            if (upload is not null) { Free(upload); upload = null; }
            upload = Buffer(bytes, BufferUsageFlags.TransferSrcBit);
        }
        return upload;
    }

    // A baked label or the picture of a film has a new content key but normally keeps its sampler and image layout: each new
    // texture takes the image of one that is no longer wanted, when all of both pair up.
    // Only the retired slot's staging bytes change here. Keep the old keys until submission
    // so a rejected frame cannot claim that its pixels are already on the device.
    private bool TryStageOverlayReplacement(GpuFrameSlot slot, UiLayer layer)
    {
        if (layer.LiveCoverage is not null || _overlayWanted.Count != _overlayTextures.Count) return false;
        bool live = _liveHud is not null; // its image holds other pixels than its key says
        var free = new List<string>();
        foreach (string key in _overlayTextures.Keys) if (live || !_overlayWanted.Contains(key)) free.Add(key);
        var pairs = new Dictionary<string, (string Old, Texture2DAsset Next, ulong Offset)>(StringComparer.Ordinal);
        ulong bytes = 0;
        foreach (var quad in layer.Quads)
        {
            var next = quad.Texture;
            if (!live && _overlayTextures.ContainsKey(next.ContentSha256) || pairs.ContainsKey(next.ContentSha256)) continue;
            if (next.IsBlockCompressed || next.MipCount != 1) return false;
            int found = free.FindIndex(key =>
            {
                var old = _overlayTextures[key]; var image = old.Target.Image;
                return image.Width == next.Width && image.Height == next.Height && image.MipLevels == 1 &&
                    image.Format == TextureFormat(next, next.ColorSpace == TextureColorSpace.Srgb) && old.Sampler == next.Sampler;
            });
            if (found < 0) return false;
            pairs.Add(next.ContentSha256, (free[found], next, bytes)); free.RemoveAt(found);
            bytes = checked((bytes + (ulong)next.LogicalBytes + 15) & ~15ul);
        }
        if (pairs.Count == 0) return false;
        var upload = HudUpload(slot, bytes);
        foreach (var (_, next, offset) in pairs.Values) Write(upload, next.Mip(0), offset);
        slot.ReplacedOverlays = pairs.ToDictionary(p => p.Key, p => (p.Value.Old, p.Value.Offset), StringComparer.Ordinal);
        return true;
    }

    private void PrepareHud(UiLayer layer, GpuFrameSlot? slot)
    {
        var coverage = layer.LiveCoverage!;
        ulong bytes = checked((ulong)coverage.Length * 4);
        var upload = HudUpload(slot, bytes);
        if (!HudChanged(layer)) return;
        void* mapped = null;
        Check(_vk.MapMemory(_device, upload.Memory, 0, bytes, 0, ref mapped), "MapHudUpload");
        try
        {
            var rgba = new Span<uint>(mapped, coverage.Length);
            for (int i = 0; i < rgba.Length; i++) rgba[i] = 0x00FFFFFFu | ((uint)coverage[i] << 24);
        }
        finally { _vk.UnmapMemory(_device, upload.Memory); }
        _directWriteCalls++; _directWriteBytes += coverage.Length * 4;
        if (slot is not null) return;
        Begin();
        RecordHudCopy(layer.Quads[0].Texture.ContentSha256, upload);
        Submit();
        _liveHud = layer;
        _hudRevision = layer.CoverageRevision;
    }

    private void RecordHudCopy(string key, NativeBuffer upload, ulong offset = 0)
    {
        // The fragment read can belong to a previous submission on this queue.
        // Finish it before overwriting the image, then expose the copy to this draw.
        var image = _overlayTextures[key].Target.Image;
        Transition(image, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferDstOptimal,
            PipelineStageFlags.FragmentShaderBit, PipelineStageFlags.TransferBit, AccessFlags.ShaderReadBit, AccessFlags.TransferWriteBit);
        var copy = new BufferImageCopy { BufferOffset = offset, ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1),
            ImageExtent = new(image.Width, image.Height, 1) };
        _vk.CmdCopyBufferToImage(_command, upload.Handle, image.Handle, ImageLayout.TransferDstOptimal, 1, in copy);
        Transition(image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
    }
    private sealed record OverlayView(ImageView View, Framebuffer Framebuffer);
    // For each image: its sRGB view (blends in linear light) and its plain one (blends the stored values, as a browser does).
    private readonly Dictionary<NativeImage, OverlayView?[]> _overlayTargets = new(ReferenceEqualityComparer.Instance);
    private RenderPass _overlayPass, _overlayBrowserPass;
    private PipelineLayout _overlayLayout;
    private Pipeline _overlayPipeline, _overlayBrowserPipeline;
    private readonly record struct OverlayResult(int Quads, int Textures, ulong Bytes, long Serial, CompiledRenderGraph? Graph, string Scope);
    private readonly Dictionary<(string Access, bool Readback), CompiledRenderGraph> _overlayGraphs = new();
    private readonly HashSet<string> _overlayWanted = new(StringComparer.Ordinal);
    private OverlayResult _overlayObservation = new(0, 0, 0, 0, null, "No image UI overlay submitted.");
    public UiOverlayObservation UiObservation()
    {
        Own();
        var o = _overlayObservation;
        // Diagnostics may outlive the renderer and expose mutable arrays. Never leak the execution cache.
        var copy = o.Graph is not { } g ? null : g with
        {
            Resources = [.. g.Resources], Lifetimes = [.. g.Lifetimes], Barriers = [.. g.Barriers],
            Passes = g.Passes.Select(p => p with { Accesses = [.. p.Accesses], After = [.. p.After] }).ToArray()
        };
        return new(o.Quads, o.Textures, o.Bytes, o.Serial, copy, o.Scope);
    }

    private ulong OverlayTextureBytes()
    {
        ulong bytes = 0;
        foreach (var texture in _overlayTextures.Values) bytes = checked(bytes + texture.Target.LogicalBytes);
        return bytes;
    }
    private void CreateUiOverlay()
    {
        if (_overlayShaderPaths is null) return;
        _vk.GetPhysicalDeviceFormatProperties(_physical, Format.R8G8B8A8Srgb, out var properties);
        if ((properties.OptimalTilingFeatures & FormatFeatureFlags.ColorAttachmentBlendBit) == 0) throw new RenderContractException("UI_SRGB_BLEND_UNAVAILABLE");
        _overlayPass = CreateOverlayPass(Format.R8G8B8A8Srgb); _overlayBrowserPass = CreateOverlayPass(Format.R8G8B8A8Unorm);
        var descriptor = _materialLayout;
        var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &descriptor };
        Check(CreateBudgetPipelineLayout(_device, in layout, null, out _overlayLayout), "UiCreateLayout"); Created();
        _overlayPipeline = Pipeline(SpirvAsset.Read(_overlayShaderPaths.Vertex, 0), SpirvAsset.Read(_overlayShaderPaths.Fragment, 4),
            _overlayPass, _overlayLayout, false, true, imageUi: true);
        _overlayBrowserPipeline = Pipeline(SpirvAsset.Read(_overlayShaderPaths.Vertex, 0), SpirvAsset.Read(_overlayShaderPaths.Fragment, 4),
            _overlayBrowserPass, _overlayLayout, false, true, imageUi: true);
        _overlayVertices = Buffer((ulong)_overlayBytes.Length, BufferUsageFlags.VertexBufferBit);
    }

    private RenderPass CreateOverlayPass(Format format)
    {
        var attachment = Attachment(format, ImageLayout.ColorAttachmentOptimal); attachment.LoadOp = AttachmentLoadOp.Load;
        var color = new AttachmentReference(0, ImageLayout.ColorAttachmentOptimal);
        var subpass = new SubpassDescription { PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = 1, PColorAttachments = &color };
        var pass = new RenderPassCreateInfo { SType = StructureType.RenderPassCreateInfo, AttachmentCount = 1, PAttachments = &attachment, SubpassCount = 1, PSubpasses = &subpass };
        Check(_vk.CreateRenderPass(_device, in pass, null, out var created), "UiCreatePass"); Created();
        return created;
    }

    // The shared pipeline allocates its output lazily. Bind the image actually
    // being published, retaining both targets across direct/fallback switches.
    private Framebuffer OverlayFramebuffer(NativeImage target, bool browser)
    {
        if (!_overlayTargets.TryGetValue(target, out var views)) _overlayTargets.Add(target, views = new OverlayView?[2]);
        if (views[browser ? 1 : 0] is { } cached) return cached.Framebuffer;
        var view = new ImageViewCreateInfo { SType = StructureType.ImageViewCreateInfo, Image = target.Handle, ViewType = ImageViewType.Type2D,
            Format = browser ? Format.R8G8B8A8Unorm : Format.R8G8B8A8Srgb, SubresourceRange = new(ImageAspectFlags.ColorBit, 0, 1, 0, 1) };
        // A shared UNORM slot can also be a storage image. Its sRGB view is attachment-only.
        var usage = new ImageViewUsageCreateInfo { SType = StructureType.ImageViewUsageCreateInfo, Usage = ImageUsageFlags.ColorAttachmentBit };
        if (_presentation is { Tiled: true }) view.PNext = &usage;
        Check(_vk.CreateImageView(_device, in view, null, out ImageView imageView), "UiCreateSrgbView"); Created();
        Framebuffer framebuffer = default;
        try
        {
            var create = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = browser ? _overlayBrowserPass : _overlayPass, AttachmentCount = 1,
                PAttachments = &imageView, Width = target.Width, Height = target.Height, Layers = 1 };
            Check(_vk.CreateFramebuffer(_device, in create, null, out framebuffer), "UiCreateFramebuffer"); Created();
            views[browser ? 1 : 0] = new(imageView, framebuffer);
            return framebuffer;
        }
        catch
        {
            if (framebuffer.Handle != 0) { _vk.DestroyFramebuffer(_device, framebuffer, null); Destroyed(); }
            _vk.DestroyImageView(_device, imageView, null); Destroyed();
            throw;
        }
    }
    private void DestroyOverlayViews(OverlayView?[] views)
    {
        foreach (var view in views)
        {
            if (view is null) continue;
            _vk.DestroyFramebuffer(_device, view.Framebuffer, null); Destroyed();
            _vk.DestroyImageView(_device, view.View, null); Destroyed();
        }
    }
    private void ValidateUiOverlay(UiLayer? layer)
    {
        if (layer is null || layer.Quads.Count == 0) return;
        if (_overlayShaderPaths is null) throw new RenderContractException("UI_OVERLAY_SHADERS_REQUIRED");
        if (_recordingGpuFrame is not null && _recordingGpuFrame.OverlayVertices is null) throw new RenderContractException("UI_OVERLAY_SYNCHRONOUS_FRAME_REQUIRED");
        _overlayWanted.Clear();
        long bytes = (long)layer.Quads.Count * 192;
        for (int i = 0; i < layer.Quads.Count; i++)
        {
            var texture = layer.Quads[i].Texture;
            if (!_overlayWanted.Add(texture.ContentSha256)) continue;
            ValidateSceneTexture(texture.Width, texture.Height, false);
            bytes = checked(bytes + texture.LogicalBytes);
        }
        // Each draw binds just one image. The live textures occupy separate device allocations,
        // not slots in a shared descriptor array. Allocation also checks the current heap budget.
        if (_overlayWanted.Count > _deviceLimits.MaxMemoryAllocationCount)
            throw new RenderContractException("UI_TEXTURE_CACHE_CAPACITY",
                $"UI textures={_overlayWanted.Count}, device allocation limit={_deviceLimits.MaxMemoryAllocationCount}. {UiCanvas.BudgetAdvice}");
        var policy = ActiveDeviceBudget;
        if (layer.DeviceBudget is { } declared)
        {
            if (policy is null) throw RenderBudgetPipelineDiagnostics.PipelineRequired("UI_DEVICE_BUDGET_PIPELINE_REQUIRED",$"UI overlay layer (quads={layer.Quads.Count})");
            UiCanvas.ValidateBytes(declared, bytes);
        }
        if (policy is not null) UiCanvas.ValidateBytes(policy, bytes);
    }
    private void PrepareUiOverlay(UiLayer? layer, GpuFrameSlot? slot = null)
    {
        ValidateUiOverlay(layer);
        if (layer is null || layer.Quads.Count == 0) return;
        int required=checked(layer.Quads.Count*192+192); // and a square over everything (RecordBackdrop)
        if(required>_overlayBytes.Length || required>(long)_overlayVertices!.Bytes)
        {
            var candidate=Buffer((ulong)required,BufferUsageFlags.VertexBufferBit);
            try{var staging=new byte[Math.Max(required,_overlayBytes.Length)];BudgetManagedFrameScratchDelta(staging.Length-_overlayBytes.Length);var old=_overlayVertices;_overlayVertices=candidate;_overlayBytes=staging;if(old is not null)Free(old);}
            catch{Free(candidate);throw;}
        }
        PrepareBackdrops(layer, () => { if (slot is not null) DrainGpuFrames("overlay-backdrop"); });
        if (slot?.ReplacedOverlays is null) PrepareOverlayTextures(layer, slot);
        WriteOverlayVertices(layer);
    }

    private void PrepareOverlayTextures(UiLayer layer, GpuFrameSlot? slot)
    {
        // The caller retired prior users before a texture set change. Drop textures no longer referenced
        // by this frame, so a changing score/string does not consume a permanent cache slot.
        foreach (string key in _overlayTextures.Keys)
        {
            // A static texture can have the same initial hash as the blank HUD.
            if (_overlayWanted.Contains(key) && (_liveHud is null || layer.LiveCoverage is not null)) continue;
            var old = _overlayTextures[key].Target;
            _liveHud = null;
            FreeMaterialDescriptors(old); Free(old.Image); _overlayTextures.Remove(key);
        }
        if (layer.LiveCoverage is null) _liveHud = null;
        for (int i = 0; i < layer.Quads.Count; i++)
        {
            var quad = layer.Quads[i];
            var texture = quad.Texture;
            if (_overlayTextures.ContainsKey(texture.ContentSha256)) continue;
            var material = new ForwardMaterial("ui-texture", Vector4.One, 0, 1, [255, 255, 255, 255], new string('0', 64), "UiCanvas") { BaseTexture = texture };
            var target = CreateTextureMaterial(material, overlay: true);
            _materialCandidates.Remove(target); _overlayTextures.Add(texture.ContentSha256, new(target, texture.Sampler));
        }
        if (layer.LiveCoverage is not null) PrepareHud(layer, slot);
    }

    private void WriteOverlayVertices(UiLayer layer)
    {
        int vertex = 0;
        for (int i = 0; i < layer.Quads.Count; i++)
        {
            var quad = layer.Quads[i];
            var b = quad.Bounds; var uv = quad.Uv;
            if (quad.UvCorners is { } t && quad.Corners is { } q)
            {
                WriteVertex(q.P0.X,q.P0.Y,t.P0.X,t.P0.Y); WriteVertex(q.P1.X,q.P1.Y,t.P1.X,t.P1.Y); WriteVertex(q.P2.X,q.P2.Y,t.P2.X,t.P2.Y);
                WriteVertex(q.P0.X,q.P0.Y,t.P0.X,t.P0.Y); WriteVertex(q.P2.X,q.P2.Y,t.P2.X,t.P2.Y); WriteVertex(q.P3.X,q.P3.Y,t.P3.X,t.P3.Y);
            }
            else if (quad.Corners is { } c)
            {
                WriteVertex(c.P0.X,c.P0.Y,uv.X,uv.Y); WriteVertex(c.P1.X,c.P1.Y,uv.Z,uv.Y); WriteVertex(c.P2.X,c.P2.Y,uv.Z,uv.W);
                WriteVertex(c.P0.X,c.P0.Y,uv.X,uv.Y); WriteVertex(c.P2.X,c.P2.Y,uv.Z,uv.W); WriteVertex(c.P3.X,c.P3.Y,uv.X,uv.W);
            }
            else
            {
                WriteVertex(b.X, b.Y, uv.X, uv.Y); WriteVertex(b.X + b.Width, b.Y, uv.Z, uv.Y); WriteVertex(b.X + b.Width, b.Y + b.Height, uv.Z, uv.W);
                WriteVertex(b.X, b.Y, uv.X, uv.Y); WriteVertex(b.X + b.Width, b.Y + b.Height, uv.Z, uv.W); WriteVertex(b.X, b.Y + b.Height, uv.X, uv.W);
            }
            void WriteVertex(float x, float y, float u, float v)
            {
                var values = MemoryMarshal.Cast<byte, float>(_overlayBytes.AsSpan(vertex++ * 32, 32));
                values[0] = 2 * x / layer.Width - 1; values[1] = 2 * y / layer.Height - 1;
                Vector(values, 2, quad.ColorLinear); values[6] = u; values[7] = v;
            }
        }
        if (_backdropCopy is not null)
            foreach (var (x, y) in ((float, float)[])[(-1, -1), (1, -1), (1, 1), (-1, -1), (1, 1), (-1, 1)])
            {
                var values = MemoryMarshal.Cast<byte, float>(_overlayBytes.AsSpan(vertex++ * 32, 32)); values.Clear(); values[0] = x; values[1] = y;
            }
        Write(_overlayVertices!, _overlayBytes.AsSpan(0, vertex * 32));
    }
    private static CompiledRenderGraph CompileOverlay(string initial, bool readback)
    {
        var resources = new List<GraphResource> { new("ui-output", "color", "RGBA8_SRGB", true, null) { InitialAccess = initial } };
        var passes = new List<GraphPass> { new("image-ui-pass", "Load final sRGB color / linear-alpha image UI", [new("ui-output", "color-read-write")], [], "ForwardRenderer.ExecuteUiOverlay", "") };
        if (readback)
        {
            resources.Add(new("ui-readback", "buffer", "packed", false, null));
            passes.Add(new("image-ui-readback", "Overwrite final RGBA color plane", [new("ui-output", "transfer-read"), new("ui-readback", "transfer-write")], ["image-ui-pass"], "ForwardRenderer.ExecuteUiOverlay", ""));
            passes.Add(new("image-ui-host", "Completed UI color host visibility", [new("ui-readback", "host-read")], ["image-ui-readback"], "ForwardRenderer.ExecuteUiOverlay", ""));
        }
        return RenderGraphCompiler.Compile(new(resources.ToArray(), passes.ToArray()));
    }

    // A separate explicit imported-image graph follows the scene/post graph. The completed source Fence
    // owns its pixels; this graph loads and blends through an sRGB view, then restores the source layout.
    // Ordinary presentation never maps pixels to CPU. Capture only overwrites the existing color readback plane.
    private int ExecuteUiOverlay(UiLayer? layer, NativeImage target, ImageLayout prior, NativeBuffer? readback = null, SharedGpuPublication? publication = null)
    {
        if (layer is null || layer.Quads.Count == 0) { _overlayObservation = new(0, _overlayTextures.Count, OverlayTextureBytes(), _submitted, null, "No image UI overlay submitted."); return 0; }
        ValidateUiOverlay(layer);
        string initial = prior == ImageLayout.TransferDstOptimal ? "transfer-write" : prior == ImageLayout.TransferSrcOptimal ? "transfer-read" : "color-write";
        var key = (initial, readback is not null);
        if (!_overlayGraphs.TryGetValue(key, out var graph))
            _overlayGraphs.Add(key, graph = CompileOverlay(initial, key.Item2));
        bool attached = publication is { } sharedImage && ReferenceEquals(target, sharedImage.Slot.Attachment);
        bool standalone = !attached && _recordingGpuFrame is null && !_splitSharedRecording;
        if (standalone) { Begin(gpuInterval: true); BeginGpuIntervalPasses(); }
        MarkGpuInterval("overlay-start");
        int overlayWork = BeginGpuWork("image-ui-overlay");
        int timing = BeginGpuProfileDetail("image-ui-pass", afterExistingCommands: !standalone);
        bool copyHud = _recordingGpuFrame is not null && layer.LiveCoverage is not null && HudChanged(layer);
        var replaced = _recordingGpuFrame?.ReplacedOverlays;
        if (copyHud) RecordHudCopy(layer.Quads[0].Texture.ContentSha256, _recordingGpuFrame!.HudUpload!);
        else if (replaced is not null)
            foreach (var (old, offset) in replaced.Values) RecordHudCopy(old, _recordingGpuFrame!.HudUpload!, offset);
        foreach (var pass in graph.Passes)
        {
            foreach (var barrier in graph.Barriers)
            {
                if (barrier.BeforePass != pass.Id) continue;
                if (barrier.ResourceId == "ui-output")
                    Transition(target, Layout(barrier.OldLayout), Layout(barrier.NewLayout), Stage(barrier.SourceStage), Stage(barrier.DestinationStage), Mask(barrier.SourceMask), Mask(barrier.DestinationMask));
                else if (barrier.NextAccess == "host-read")
                {
                    var memory = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.HostReadBit };
                    _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit, 0, 1, in memory, 0, null, 0, null);
                }
            }
            if (pass.Id == "image-ui-pass")
            {
                void BeginOverlay(bool browser)
                {
                    var begin = new RenderPassBeginInfo { SType = StructureType.RenderPassBeginInfo, RenderPass = browser ? _overlayBrowserPass : _overlayPass,
                        Framebuffer = OverlayFramebuffer(target, browser), RenderArea = new(new(0, 0), new(target.Width, target.Height)) };
                    _vk.CmdBeginRenderPass(_command, in begin, SubpassContents.Inline); Viewport(target.Width, target.Height);
                    _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, browser ? _overlayBrowserPipeline : _overlayPipeline);
                }
                UiBackdrop? behind = null; BackdropDraw backdrop = default;
                bool asBrowser = layer.Quads[0].Browser; BeginOverlay(asBrowser);
                VkBuffer buffer = _overlayVertices!.Handle; ulong offset = 0; _vk.CmdBindVertexBuffers(_command, 0, 1, in buffer, in offset);
                for (int q = 0; q < layer.Quads.Count; q++)
                {
                    if (layer.Quads[q].Browser != asBrowser)
                    {
                        // The other way of blending: through the other view of the same image, after what is drawn so far.
                        _vk.CmdEndRenderPass(_command);
                        Transition(target, ImageLayout.ColorAttachmentOptimal, ImageLayout.ColorAttachmentOptimal,
                            PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.ColorAttachmentOutputBit,
                            AccessFlags.ColorAttachmentWriteBit, AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit);
                        BeginOverlay(asBrowser = !asBrowser);
                    }
                    if (layer.Quads[q].Backdrop is { } under && !ReferenceEquals(under, behind))
                    {
                        _vk.CmdEndRenderPass(_command); backdrop = RecordBackdrop(under, layer, target, (uint)layer.Quads.Count * 6); behind = under;
                        BeginOverlay(asBrowser); _vk.CmdBindVertexBuffers(_command, 0, 1, in buffer, in offset);
                    }
                    string shown = layer.Quads[q].Texture.ContentSha256;
                    var set = _overlayTextures[replaced is not null && replaced.TryGetValue(shown, out var taken) ? taken.Old : shown].Target.Set;
                    if (layer.Quads[q].Backdrop is not null)
                    {
                        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, _backdropDraw); BindBackdrop(backdrop.Source, set, backdrop.Push);
                        _vk.CmdDraw(_command, 6, 1, (uint)q * 6, 0); CountGpuWorkDraw();
                        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, asBrowser ? _overlayBrowserPipeline : _overlayPipeline); continue;
                    }
                    _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _overlayLayout, 0, 1, in set, 0, null);
                    _vk.CmdDraw(_command, 6, 1, (uint)q * 6, 0);
                    CountGpuWorkDraw();
                }
                _vk.CmdEndRenderPass(_command);
            }
            else if (pass.Id == "image-ui-readback")
            {
                var copy = new BufferImageCopy { ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new(target.Width, target.Height, 1) };
                _vk.CmdCopyImageToBuffer(_command, target.Handle, ImageLayout.TransferSrcOptimal, readback!.Handle, 1, in copy);
                _frameCopies.Add(new("image-ui-output", 0, (ulong)target.Width * target.Height * 4));
            }
        }
        var last = readback is null ? ImageLayout.ColorAttachmentOptimal : ImageLayout.TransferSrcOptimal;
        if (last != prior) Transition(target, last, prior, last == ImageLayout.TransferSrcOptimal ? PipelineStageFlags.TransferBit : PipelineStageFlags.ColorAttachmentOutputBit,
            prior == ImageLayout.ColorAttachmentOptimal ? PipelineStageFlags.ColorAttachmentOutputBit : PipelineStageFlags.TransferBit,
            last == ImageLayout.TransferSrcOptimal ? AccessFlags.TransferReadBit : AccessFlags.ColorAttachmentWriteBit,
            prior == ImageLayout.TransferDstOptimal ? AccessFlags.TransferWriteBit : prior == ImageLayout.TransferSrcOptimal ? AccessFlags.TransferReadBit : AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit);
        EndGpuProfileDetail(timing);
        EndGpuWork("image-ui-overlay", overlayWork);
        MarkGpuInterval("overlay-end");
        if (publication is { } shared)
        {
            if (attached) ReleasePresentation(shared, overlay: true);
            else RecordSharedGpuPublication(shared, target.Handle, target.Width, target.Height, prior);
            SubmitSharedGpuPublication(shared);
        }
        else Submit();
        // A rejected recording must retry the upload on the next frame.
        if (copyHud) { _liveHud = layer; _hudRevision = layer.CoverageRevision; }
        if (replaced is not null)
        {
            var moved = replaced.Select(r => (r.Key, _overlayTextures[r.Value.Old])).ToArray();
            foreach (var (old, _) in replaced.Values) _overlayTextures.Remove(old);
            foreach (var (key2, texture) in moved) _overlayTextures.Add(key2, texture);
            _liveHud = null;
        }
        var observation = new OverlayResult(layer.Quads.Count, _overlayTextures.Count, OverlayTextureBytes(), _submitted, graph,
            _recordingGpuFrame is null
                ? "Completed source/post Fence then explicit imported-image UI graph. Straight-alpha textures / linear blend through sRGB view; world Depth/IDs unchanged. UI GPU timing is separate from scene queries; synchronous frame path."
                : "Frame-owned overlay recorded before shared publication; straight-alpha textures / linear blend through sRGB view. Published after the frame Fence.");
        if(_recordingGpuFrame is{} frame)frame.OverlayObservation=observation;else _overlayObservation=observation;
        return layer.Quads.Count;
    }
    private void DestroyUiOverlay()
    {
        DestroyBackdrops();
        if (_hudUpload is not null) { Free(_hudUpload); _hudUpload = null; }
        _liveHud = null;
        foreach (var texture in _overlayTextures.Values) FreeMaterialDescriptors(texture.Target); _overlayTextures.Clear();
        foreach (var pipeline in (Pipeline[])[_overlayPipeline, _overlayBrowserPipeline])
            if (pipeline.Handle != 0) { _vk.DestroyPipeline(_device, pipeline, null); Destroyed(); }
        foreach (var views in _overlayTargets.Values) DestroyOverlayViews(views);
        _overlayTargets.Clear();
        foreach (var pass in (RenderPass[])[_overlayPass, _overlayBrowserPass])
            if (pass.Handle != 0) { _vk.DestroyRenderPass(_device, pass, null); Destroyed(); }
        if (_overlayLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _overlayLayout, null); Destroyed(); }
    }
}
