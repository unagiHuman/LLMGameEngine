using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Rectangle, layers, culling and actual native camera buffer allocations from the completed frame.</summary>
public sealed record ForwardOutputViewInspection(string Id, RenderViewportRect Viewport, RenderViewportRect Scissor,
    int VisibleInstances, int CulledInstances, long NativeBytes, bool Skipped);

public sealed unsafe partial class ForwardRenderer
{
    private sealed record ForwardOutputTarget(RenderViewTarget Target, RenderViewportRect Viewport, RenderViewportRect Scissor,
        bool Overlay = false);

    // Loads every color attachment and clears depth, so an overlay camera draws over the main view.
    private RenderPass _overlayForwardPass;

    private List<ForwardOutputTarget> _outputViews = [];
    private ForwardOutputTarget? _recordingOutputViewport;
    private ForwardOutputViewInspection[] _outputViewInspection = [];

    public ForwardOutputViewInspection[] InspectOutputViews()
    {
        Own();
        return _outputViewInspection.ToArray();
    }

    private void ValidateOutputViewports(RenderViews views, RenderPipelineSettings settings)
    {
        if (views.OutputViews.Count == 0) return;
        if (settings.OutputWidth != settings.RenderWidth || settings.OutputHeight != settings.RenderHeight)
            throw new RenderContractException("TARGET_RENDER_VIEWPORT_OUTPUT_EXTENT",
                "Viewport coordinates apply to matching render and output extents.");
        if (_pipelinePaths?.ColorPipeline is { } plan && (plan.UsesViewHistory ||
            plan.Passes.Any(pass => pass.Shader is { } shader && RenderViewShader.RequiresCoordinates(shader.Program)
                && (!UsesForwardTaa || shader.Program.EntryPoint != ForwardTemporalAntialiasing.ResolveEntry))))
            throw new RenderContractException("TARGET_RENDER_VIEWPORT_POST_CAMERA",
                "Compose a camera-independent color pipeline for simultaneous output viewports.");
        foreach (var view in views.OutputViews)
        {
            view.Viewport.ValidateBounds(settings.OutputWidth, settings.OutputHeight);
            view.Scissor?.ValidateBounds(settings.OutputWidth, settings.OutputHeight);
            if (view.Overlay && (UsesForwardTaa || UsesTransparentLoadPass))
                throw new RenderContractException("TARGET_RENDER_OVERLAY_PIPELINE",
                    $"Overlay view '{view.Id}' draws inline over the main Forward color. Use a profile without TAA or a separate transparent pass.");
        }
    }

    private void PrepareOutputViewports(ForwardFrameInput input, ShadowTarget shadow, uint shadowSize, float[] displacementBounds,
        InstancePackingSnapshot? packed)
    {
        if (input.Scene.Views is not { OutputViews.Count: > 0 } views)
        {
            DestroyOutputViewports();
            return;
        }
        PrepareOutputTargets(input, shadow, shadowSize, displacementBounds, packed, views);
    }

    private void PrepareOutputTargets(ForwardFrameInput input, ShadowTarget shadow, uint shadowSize, float[] displacementBounds,
        InstancePackingSnapshot? packed, RenderViews views)
    {
        var available = _outputViews.ToDictionary(entry => entry.Target.Key, entry => entry.Target);
        var created = new List<RenderViewTarget>();
        var next = new List<ForwardOutputTarget>();
        try
        {
            foreach (var output in views.OutputViews)
            {
                var rect = output.Viewport;
                var scissor = output.EffectiveScissor;
                var key = new RenderViewKey(output.Id, rect.Width, rect.Height, RenderViewColorFormat.Rgba32Float,
                    false, input.Scene.Instances.Length, shadowSize, _needsShadowlessFrame, OutputOnly: true);
                if (!available.Remove(key, out var target))
                {
                    target = CreateRenderViewTarget(key, shadow);
                    created.Add(target);
                }
                ForwardInstance[] picked = scissor.Width <= 0 || scissor.Height <= 0 ? [] : input.Scene.Instances
                    .Where(instance => views.IncludesOutput(output, instance)).ToArray();
                var view = new RenderView2D(output.Id, output.Camera, RenderViewExtent.Fixed(rect.Width, rect.Height));
                // An overlay packs its own rows: its instances are not part of the main view's packed range.
                PrepareRenderView(input, target, views, view, shadowSize, displacementBounds, picked, output.Overlay ? null : packed);
                if (output.Overlay && Msaa == RenderMsaaSamples.Disabled && _overlayForwardPass.Handle == 0) CreateOverlayForwardPass();
                next.Add(new(target, rect, scissor, output.Overlay));
            }
        }
        catch
        {
            foreach (var target in created) DestroyRenderViewTarget(target);
            throw;
        }
        foreach (var target in available.Values) DestroyRenderViewTarget(target);
        _outputViews = next;
    }

    // MSAA attachments may be transient. Keep every sample alive until
    // the last screen draw and let the enclosing pass perform its only resolve.
    private void RecordMsaaOutputs(ref int draws, ref int instanceDraws)
    {
        if (_outputViews.Count == 0 || Msaa == RenderMsaaSamples.Disabled ||
            _recordingRenderView is not null || _recordingCubeFace || _recordingVolume) return;
        ClearAttachment* clear = stackalloc ClearAttachment[3];
        clear[0] = new(ImageAspectFlags.DepthBit, 0, new ClearValue { DepthStencil = new(1, 0) });
        foreach (var output in _outputViews)
        {
            if (output.Scissor.Width <= 0 || output.Scissor.Height <= 0) continue;
            uint count = 1;
            if (!output.Overlay)
            {
                var c = output.Target.Input!.Scene.Camera.ClearColor ?? new System.Numerics.Vector4(.02f, .025f, .04f, 1);
                clear[count++] = new(ImageAspectFlags.ColorBit, 0, new ClearValue { Color = new(c.X, c.Y, c.Z, c.W) });
                if (!_mainResolve.Enabled)
                    clear[count++] = new(ImageAspectFlags.ColorBit, 1, new ClearValue { Color = new(0u, 0u, 0u, 0u) });
            }
            var rect = new ClearRect(VkRect(output.Scissor), 0, 1);
            _vk.CmdClearAttachments(_command, count, clear, 1, &rect);
            RecordOutputView(output, ref draws, ref instanceDraws);
        }
    }

    private void RecordOutputViewports(ref int draws, ref int instanceDraws)
    {
        if (Msaa != RenderMsaaSamples.Disabled) return;
        int boundary = _renderViewTargets.Count + 1;
        foreach (var output in _outputViews)
        {
            RecordCubeAt(boundary++, ref draws, ref instanceDraws);
            if (output.Scissor.Width <= 0 || output.Scissor.Height <= 0) continue;
            const PipelineStageFlags raster = PipelineStageFlags.ColorAttachmentOutputBit |
                PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
            const AccessFlags writes = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit;
            var barrier = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = writes,
                DstAccessMask = writes | AccessFlags.ColorAttachmentReadBit | AccessFlags.DepthStencilAttachmentReadBit };
            _vk.CmdPipelineBarrier(_command, raster, raster, DependencyFlags.ByRegionBit, 1, in barrier, 0, null, 0, null);
            RecordOutputView(output, ref draws, ref instanceDraws);
        }
    }

    private void RecordOutputView(ForwardOutputTarget output, ref int draws, ref int instanceDraws)
    {
        _recordingRenderView = output.Target;
        _recordingOutputViewport = output;
        try { RecordForward(output.Target.Input!, output.Target.Frame, output.Target.Visible, 0, ref draws, ref instanceDraws); }
        finally
        {
            _recordingOutputViewport = null;
            _recordingRenderView = null;
        }
    }

    private void CreateOverlayForwardPass()
    {
        uint count = UsesForwardSurfaceData ? 4u : 3u, depthIndex = count - 1;
        AttachmentDescription* attachments = stackalloc AttachmentDescription[7];
        attachments[0] = Attachment(_color.Format, ImageLayout.ColorAttachmentOptimal);
        attachments[1] = Attachment(Format.R32Uint, ImageLayout.ColorAttachmentOptimal);
        attachments[depthIndex] = Attachment(_mainDepthFormat, ImageLayout.DepthStencilAttachmentOptimal);
        if (UsesStencil) { attachments[depthIndex].StencilLoadOp = AttachmentLoadOp.Clear; attachments[depthIndex].StencilStoreOp = AttachmentStoreOp.Store; }
        if (UsesForwardSurfaceData) attachments[2] = Attachment(_surfaceData!.Format, ImageLayout.ColorAttachmentOptimal);
        AttachmentReference* colors = stackalloc AttachmentReference[6];
        colors[0] = new(0, ImageLayout.ColorAttachmentOptimal);
        colors[1] = new(1, ImageLayout.ColorAttachmentOptimal);
        colors[2] = new(2, ImageLayout.ColorAttachmentOptimal);
        var depth = new AttachmentReference(depthIndex, ImageLayout.DepthStencilAttachmentOptimal);
        uint colorCount = count - 1;
        if (_rasterOutputs.Length != 0)
        {
            if (!UsesForwardSurfaceData) colors[2].Attachment = uint.MaxValue;
            for (uint index = 0; index < _rasterOutputs.Length; index++)
            {
                attachments[count + index] = Attachment(_authoredImages[_rasterOutputs[index].Resource].Format, ImageLayout.ColorAttachmentOptimal);
                colors[RasterOutputBase + index] = new(count + index, ImageLayout.ColorAttachmentOptimal);
            }
            colorCount = RasterOutputBase + (uint)_rasterOutputs.Length;
            count += (uint)_rasterOutputs.Length;
        }
        for (uint i = 0; i < count; i++)
            if (i != depthIndex) attachments[i].LoadOp = AttachmentLoadOp.Load;
        var subpass = new SubpassDescription { PipelineBindPoint = PipelineBindPoint.Graphics, ColorAttachmentCount = colorCount,
            PColorAttachments = colors, PDepthStencilAttachment = &depth };
        var create = new RenderPassCreateInfo { SType = StructureType.RenderPassCreateInfo, AttachmentCount = count,
            PAttachments = attachments, SubpassCount = 1, PSubpasses = &subpass };
        Check(_vk.CreateRenderPass(_device, in create, null, out _overlayForwardPass), "CreateOverlayForwardPass"); Created();
    }

    private void DestroyOverlayForwardPass()
    {
        if (_overlayForwardPass.Handle == 0) return;
        _vk.DestroyRenderPass(_device, _overlayForwardPass, null); Destroyed();
        _overlayForwardPass = default;
    }

    private static Rect2D VkRect(RenderViewportRect rectangle)
        => new(new(rectangle.X, rectangle.Y), new((uint)rectangle.Width, (uint)rectangle.Height));

    private void ExcludeOutputViewportFromTaa(ForwardOutputTarget output)
    {
        // Invalid motion at the output pixel and invalid depth at any history donor inside the viewport.
        // Preserve the output camera's color for the ordinary shared color pipeline.
        ClearAttachment* guides = stackalloc ClearAttachment[2];
        guides[0] = new() { AspectMask = ImageAspectFlags.ColorBit, ColorAttachment = 1,
            ClearValue = new() { Color = new ClearColorValue(0u, 0u, 0u, 0u) } };
        guides[1] = new() { AspectMask = ImageAspectFlags.DepthBit,
            ClearValue = new() { DepthStencil = new(1f, 0) } };
        var rectangle = new ClearRect { Rect = VkRect(output.Scissor), LayerCount = 1 };
        _vk.CmdClearAttachments(_command, 2, guides, 1, &rectangle);
    }

    private void ApplyOutputViewport(ForwardOutputTarget output)
    {
        var rectangle = output.Viewport;
        var viewport = new Viewport(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, 0, 1);
        var scissor = VkRect(output.Scissor);
        _vk.CmdSetViewport(_command, 0, 1, in viewport);
        _vk.CmdSetScissor(_command, 0, 1, in scissor);
    }

    private void CommitOutputViewports()
    {
        if (_outputViews.Count == 0) { _outputViewInspection = []; return; }
        _outputViewInspection = _outputViews.Select(output => new ForwardOutputViewInspection(output.Target.Key.Id,
            output.Viewport, output.Scissor, output.Target.VisibleCount, output.Target.CulledCount, output.Target.NativeBytes,
            output.Scissor.Width == 0 || output.Scissor.Height == 0)).ToArray();
    }

    private void DestroyOutputViewports()
    {
        foreach (var output in _outputViews) DestroyRenderViewTarget(output.Target);
        _outputViews.Clear();
        _outputViewInspection = [];
    }
}
