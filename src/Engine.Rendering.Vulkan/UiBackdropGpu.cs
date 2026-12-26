using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

// CSS backdrop-filter (UiBackdrop): in the middle of the UI pass, the area under the quads is copied, made smaller for a wide blur, blurred across and
// down, and drawn in the shape of the quads. The pictures and pipelines are made with the first one; a layer without any runs as before.
public sealed unsafe partial class ForwardRenderer
{
    private const uint BackdropStep = 128, BackdropLevels = 6;
    private NativeImage? _backdropCopy, _backdropAcross, _backdropDown;
    private Sampler _backdropSampler;
    private DescriptorPool _backdropPool;
    private DescriptorSet _backdropCopySet, _backdropAcrossSet, _backdropDownSet;
    private PipelineLayout _backdropLayout;
    private Pipeline _backdropBlur, _backdropDraw;
    private int _backdropUnused;

    [StructLayout(LayoutKind.Sequential)]
    private struct BackdropPush { public Vector4 Region, Source, Blur, Red, Green, Blue; }

    // The area in whole pixels of the target.
    private static (uint X, uint Y, uint Width, uint Height) BackdropArea(UiBackdrop b, UiLayer layer, uint width, uint height)
    {
        float sx = (float)width / layer.Width, sy = (float)height / layer.Height;
        int x = Math.Clamp((int)MathF.Round(b.Area.X * sx), 0, (int)width - 1), y = Math.Clamp((int)MathF.Round(b.Area.Y * sy), 0, (int)height - 1);
        int right = Math.Clamp((int)MathF.Round((b.Area.X + b.Area.Width) * sx), x + 1, (int)width), bottom = Math.Clamp((int)MathF.Round((b.Area.Y + b.Area.Height) * sy), y + 1, (int)height);
        return ((uint)x, (uint)y, (uint)(right - x), (uint)(bottom - y));
    }

    // Before a frame is recorded: pictures as large as its largest area. drain: ends the frames that may still use the old ones.
    private void PrepareBackdrops(UiLayer layer, Action drain)
    {
        uint width = 0, height = 0; UiBackdrop? last = null;
        for (int i = 0; i < layer.Quads.Count; i++)
        {
            if (layer.Quads[i].Backdrop is not { } b || ReferenceEquals(b, last)) continue;
            last = b; width = Math.Max(width, (uint)Math.Ceiling(b.Area.Width) + 2); height = Math.Max(height, (uint)Math.Ceiling(b.Area.Height) + 2);
        }
        if (last is null)
        {
            // Not shown for a while: the memory goes back, the pipelines stay.
            if (_backdropCopy is not null && ++_backdropUnused > 600) { drain(); FreeBackdropImages(); }
            return;
        }
        _backdropUnused = 0;
        // A layer has the size of the target, or is stretched to it.
        width = Math.Max(width, (uint)Math.Ceiling(width * (double)_renderWidth / layer.Width)); height = Math.Max(height, (uint)Math.Ceiling(height * (double)_renderHeight / layer.Height));
        width = (width + BackdropStep - 1) / BackdropStep * BackdropStep; height = (height + BackdropStep - 1) / BackdropStep * BackdropStep;
        if (_backdropCopy is { } has)
        {
            if (has.Width >= width && has.Height >= height) return;
            width = Math.Max(width, has.Width); height = Math.Max(height, has.Height); drain(); FreeBackdropImages();
        }
        if (_backdropLayout.Handle == 0) CreateBackdropPipelines();
        try
        {
            _backdropCopy = Image(width, height, Format.R8G8B8A8Unorm, ImageUsageFlags.SampledBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit, ImageAspectFlags.ColorBit, BackdropLevels);
            _backdropAcross = Image(width, height, Format.R8G8B8A8Unorm, ImageUsageFlags.SampledBit | ImageUsageFlags.ColorAttachmentBit, ImageAspectFlags.ColorBit);
            _backdropDown = Image(width, height, Format.R8G8B8A8Unorm, ImageUsageFlags.SampledBit | ImageUsageFlags.ColorAttachmentBit, ImageAspectFlags.ColorBit);
            var sizes = stackalloc DescriptorPoolSize[2]; sizes[0] = new(DescriptorType.SampledImage, 3); sizes[1] = new(DescriptorType.Sampler, 3);
            var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 3, PoolSizeCount = 2, PPoolSizes = sizes };
            Check(CreateBudgetDescriptorPool(_device, in pool, null, out _backdropPool), "UiBackdropPool"); Created();
            _backdropCopySet = BackdropSet(_backdropCopy); _backdropAcrossSet = BackdropSet(_backdropAcross); _backdropDownSet = BackdropSet(_backdropDown);
        }
        catch { if (!_poisoned) FreeBackdropImages(); throw; }
    }

    private DescriptorSet BackdropSet(NativeImage image)
    {
        var layout = _materialLayout; var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _backdropPool, DescriptorSetCount = 1, PSetLayouts = &layout };
        Check(_vk.AllocateDescriptorSets(_device, in allocate, out var set), "UiBackdropSet"); Created();
        var infos = stackalloc DescriptorImageInfo[2]; infos[0] = new() { ImageView = image.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal }; infos[1] = new() { Sampler = _backdropSampler };
        var writes = stackalloc WriteDescriptorSet[2];
        writes[0] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &infos[0] };
        writes[1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &infos[1] };
        _vk.UpdateDescriptorSets(_device, 2, writes, 0, null); return set;
    }

    private void CreateBackdropPipelines()
    {
        if (_overlayShaderPaths is not { Blur: { } blur, Backdrop: { } backdrop }) throw new RenderContractException("UI_BACKDROP_SHADERS_REQUIRED", "UiOverlayShaderPaths.Blur and Backdrop: ui-overlay.blur.frag.spv and ui-overlay.backdrop.frag.spv");
        if (_backdropSampler.Handle == 0) _backdropSampler = CreateImageSampler(TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false), (int)BackdropLevels, true);
        var sets = stackalloc DescriptorSetLayout[2]; sets[0] = sets[1] = _materialLayout;
        var push = new PushConstantRange(ShaderStageFlags.FragmentBit, 0, (uint)sizeof(BackdropPush));
        var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 2, PSetLayouts = sets, PushConstantRangeCount = 1, PPushConstantRanges = &push };
        Check(CreateBudgetPipelineLayout(_device, in layout, null, out var made), "UiBackdropLayout"); Created();
        try
        {
            var vertex = SpirvAsset.Read(_overlayShaderPaths.Vertex, 0);
            _backdropBlur = Pipeline(vertex, SpirvAsset.Read(blur, 4), _overlayBrowserPass, made, false, true, imageUi: true);
            _backdropDraw = Pipeline(vertex, SpirvAsset.Read(backdrop, 4), _overlayBrowserPass, made, false, true, imageUi: true);
            _backdropLayout = made;
        }
        catch
        {
            if (_backdropBlur.Handle != 0) { _vk.DestroyPipeline(_device, _backdropBlur, null); Destroyed(); _backdropBlur = default; }
            _vk.DestroyPipelineLayout(_device, made, null); Destroyed(); throw;
        }
    }

    private void FreeBackdropImages()
    {
        if (_backdropPool.Handle != 0)
        {
            foreach (var set in (DescriptorSet[])[_backdropCopySet, _backdropAcrossSet, _backdropDownSet]) if (set.Handle != 0) Destroyed(); // with the pool
            _vk.DestroyDescriptorPool(_device, _backdropPool, null); Destroyed(); _backdropPool = default; _backdropCopySet = _backdropAcrossSet = _backdropDownSet = default;
        }
        foreach (var image in (NativeImage?[])[_backdropCopy, _backdropAcross, _backdropDown])
        {
            if (image is null) continue;
            if (_overlayTargets.Remove(image, out var views)) DestroyOverlayViews(views);
            Free(image); _images.Remove(image);
        }
        _backdropCopy = _backdropAcross = _backdropDown = null; _backdropUnused = 0;
    }

    private void DestroyBackdrops()
    {
        FreeBackdropImages();
        foreach (var pipeline in (Pipeline[])[_backdropBlur, _backdropDraw]) if (pipeline.Handle != 0) { _vk.DestroyPipeline(_device, pipeline, null); Destroyed(); }
        if (_backdropLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _backdropLayout, null); Destroyed(); }
        if (_backdropSampler.Handle != 0) { _vk.DestroySampler(_device, _backdropSampler, null); Destroyed(); }
        _backdropBlur = _backdropDraw = default; _backdropLayout = default; _backdropSampler = default;
    }

    private readonly record struct BackdropDraw(DescriptorSet Source, BackdropPush Push);

    // Outside a render pass, with the target as a colour attachment (and so left): the blurred picture of the area, for DrawBackdrop. square: the
    // first of six vertices that cover everything.
    private BackdropDraw RecordBackdrop(UiBackdrop b, UiLayer layer, NativeImage target, uint square)
    {
        var (x, y, w, h) = BackdropArea(b, layer, target.Width, target.Height); var copy = _backdropCopy!;
        w = Math.Min(w, copy.Width); h = Math.Min(h, copy.Height);
        double sigma = b.Deviation * ((double)target.Width / layer.Width); uint level = 0; uint lw = w, lh = h;
        while (sigma / (1 << (int)level) > 6 && level < BackdropLevels - 1 && lw > 8 && lh > 8) { level++; lw = (lw + 1) / 2; lh = (lh + 1) / 2; }
        Transition(target, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferSrcOptimal, PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit, AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit);
        Transition(copy, ImageLayout.Undefined, ImageLayout.General, PipelineStageFlags.FragmentShaderBit, PipelineStageFlags.TransferBit, 0, AccessFlags.TransferWriteBit);
        var whole = new ImageCopy { SrcSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), DstSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), SrcOffset = new((int)x, (int)y, 0), Extent = new(w, h, 1) };
        _vk.CmdCopyImage(_command, target.Handle, ImageLayout.TransferSrcOptimal, copy.Handle, ImageLayout.General, 1, in whole);
        uint fw = w, fh = h;
        for (uint k = 1; k <= level; k++)
        {
            Transition(copy, ImageLayout.General, ImageLayout.General, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, AccessFlags.TransferWriteBit, AccessFlags.TransferReadBit | AccessFlags.TransferWriteBit);
            uint tw = (fw + 1) / 2, th = (fh + 1) / 2;
            var half = new ImageBlit { SrcSubresource = new(ImageAspectFlags.ColorBit, k - 1, 0, 1), DstSubresource = new(ImageAspectFlags.ColorBit, k, 0, 1) };
            half.SrcOffsets[1] = new((int)fw, (int)fh, 1); half.DstOffsets[1] = new((int)tw, (int)th, 1);
            _vk.CmdBlitImage(_command, copy.Handle, ImageLayout.General, copy.Handle, ImageLayout.General, 1, in half, Filter.Linear); fw = tw; fh = th;
        }
        Transition(copy, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
        Transition(target, ImageLayout.TransferSrcOptimal, ImageLayout.ColorAttachmentOptimal, PipelineStageFlags.TransferBit, PipelineStageFlags.ColorAttachmentOutputBit, AccessFlags.TransferReadBit, AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit);

        var push = new BackdropPush { Region = new(x, y, w, h), Source = new(fw, fh, Math.Max(1, copy.Width >> (int)level), Math.Max(1, copy.Height >> (int)level)), Blur = new(0, 0, 0, level), Red = b.Red, Green = b.Green, Blue = b.Blue };
        // Making it smaller has blurred it by this much already.
        double left = sigma * sigma - ((1 << (2 * (int)level)) - 1) / 12.0; float deviation = (float)(Math.Sqrt(Math.Max(0, left)) / (1 << (int)level));
        if (deviation < .1f) return new(_backdropCopySet, push);
        Pass(_backdropAcross!, _backdropCopySet, push with { Blur = new(1, 0, deviation, level) });
        push = push with { Source = new(fw, fh, copy.Width, copy.Height), Blur = default };
        Pass(_backdropDown!, _backdropAcrossSet, push with { Blur = new(0, 1, deviation, 0) });
        return new(_backdropDownSet, push);

        void Pass(NativeImage into, DescriptorSet from, BackdropPush values)
        {
            Transition(into, ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal, PipelineStageFlags.FragmentShaderBit, PipelineStageFlags.ColorAttachmentOutputBit, 0, AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit);
            var begin = new RenderPassBeginInfo { SType = StructureType.RenderPassBeginInfo, RenderPass = _overlayBrowserPass, Framebuffer = OverlayFramebuffer(into, true), RenderArea = new(new(0, 0), new(fw, fh)) };
            _vk.CmdBeginRenderPass(_command, in begin, SubpassContents.Inline); Viewport(fw, fh);
            _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, _backdropBlur); BindBackdrop(from, from, values);
            var vertices = _overlayVertices!.Handle; ulong offset = 0; _vk.CmdBindVertexBuffers(_command, 0, 1, in vertices, in offset);
            _vk.CmdDraw(_command, 6, 1, square, 0); CountGpuWorkDraw(); _vk.CmdEndRenderPass(_command);
            Transition(into, ImageLayout.ColorAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal, PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.FragmentShaderBit, AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);
        }
    }

    private void BindBackdrop(DescriptorSet source, DescriptorSet shape, BackdropPush push)
    {
        var sets = stackalloc DescriptorSet[2]; sets[0] = source; sets[1] = shape;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _backdropLayout, 0, 2, sets, 0, null);
        _vk.CmdPushConstants(_command, _backdropLayout, ShaderStageFlags.FragmentBit, 0, (uint)sizeof(BackdropPush), &push);
    }
}
