using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>How a window renderer's output (the size it draws at) relates to its window (J7).</summary>
public enum WindowOutputSize
{
    /// <summary>The output keeps the size the renderer was created with (default); the presenter scales it into the window.</summary>
    Fixed = 0,
    /// <summary>The output is the window's client area in device pixels times <c>outputScale</c> (1 by default). For a
    /// per-monitor DPI aware process Windows reports the client in device pixels, which is the CSS client times
    /// devicePixelRatio; a DPI unaware process sees 96 DPI pixels (DWM stretches them). The output is resized in place
    /// (the same renderer object) when the presenter's <see cref="ForwardWindowPresenter.Resize"/> reports a new client.
    /// Needs a renderer whose frame recorder draws the whole frame (CreateWindowRenderer with a whole-frame recorder) and
    /// WindowPresentPath.RendererDevice or DxgiFlip. The size is limited by the device (maxImageDimension2D,
    /// maxFramebufferWidth/Height) and the renderer's DeviceBudget; a rejected size keeps the previous one.</summary>
    FollowClient = 1,
}

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>The output size the renderer draws at.</summary>
    public (int Width, int Height) OutputExtent => ((int)_renderWidth, (int)_renderHeight);

    /// <summary>Why this renderer cannot resize its output in place (null when it can).</summary>
    internal string? OutputResizeUnsupported()
    {
        if (_frameRecorder is null)
            return "The engine Forward output changes size by renderer replacement (ForwardWindowPresenter.ReplaceWindowResolution, WindowPresentPath.SeparateDevice) within its existing checks.";
        if (!RecorderOwnsWholeFrame) return $"{_frameRecorder.DeviceRequest.Name}: only a recorder that draws the whole frame resizes the output in place.";
        if (_pipelineSettings is not null || Msaa != RenderMsaaSamples.Disabled || UsesForwardSurfaceData || _rasterOutputs.Length != 0 ||
            _defaultFxaaShaderPath is not null || IsDeferred)
            return "The renderer has size-dependent pipeline targets (settings, MSAA, surface data, raster outputs, FXAA or Deferred).";
        if (_windowPresentPath == WindowPresentPath.SeparateDevice)
            return "The output slots are exported to the presenter's own device; use WindowPresentPath.RendererDevice or DxgiFlip.";
        return null;
    }

    internal void ValidateOutputResize(int width, int height)
    {
        Own();
        if (OutputResizeUnsupported() is { } reason) throw new RenderContractException("GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED", reason);
        if (!IsWindowResizeExtent(width, height)) throw new RenderContractException("GPU_PRESENT_WINDOW_EXTENT", $"requested {width}x{height}; minimum 16x16.");
        ValidatePresentationDeviceExtent(width, height, "output");
    }

    /// <summary>Replace the size-dependent targets of a whole-frame recorder renderer (color, ids, depth, the forward
    /// framebuffer and the overlay's cached framebuffer of the old color). The new targets are allocated before the old
    /// ones are released, so a rejected size (device limits, DeviceBudget, allocation) keeps the old targets. The caller
    /// has drained the frames and released the output slots.</summary>
    internal void ResizeRecorderOutput(int width, int height)
    {
        ValidateOutputResize(width, height);
        if ((uint)width == _renderWidth && (uint)height == _renderHeight) return;
        if (_sharedSlots.Count != 0) throw new RenderContractException("GPU_PRESENT_OUTPUT_RESIZE_CONNECTED");
        Check(_vk.DeviceWaitIdle(_device), "OutputResizeIdle");
        NativeImage? color = null, ids = null, depth = null; Framebuffer framebuffer = default;
        try
        {
            color = Image((uint)width, (uint)height, _color.Format, HdrAttachmentUsage | ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit,
                ImageAspectFlags.ColorBit, mutableSrgb: _overlayShaderPaths is not null, recoverable: true);
            ids = Image((uint)width, (uint)height, Format.R32Uint, ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit | (_usesMotion ? ImageUsageFlags.SampledBit : 0),
                ImageAspectFlags.ColorBit, recoverable: true);
            depth = Image((uint)width, (uint)height, _mainDepthFormat, ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.TransferSrcBit,
                ImageAspectFlags.DepthBit, recoverable: true);
            ImageView* views = stackalloc ImageView[3] { color.View, ids.View, depth.AttachmentView };
            var create = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = _forwardPass, AttachmentCount = 3, PAttachments = views,
                Width = (uint)width, Height = (uint)height, Layers = 1 };
            CandidateCheck(_vk.CreateFramebuffer(_device, in create, null, out framebuffer), "OutputResizeFramebuffer"); Created();
        }
        catch
        {
            if (framebuffer.Handle != 0) { _vk.DestroyFramebuffer(_device, framebuffer, null); Destroyed(); }
            if (depth is not null) Free(depth);
            if (ids is not null) Free(ids);
            if (color is not null) Free(color);
            throw;
        }
        if (_overlayTargets.Remove(_color, out var overlay))
        {
            _vk.DestroyFramebuffer(_device, overlay.Framebuffer, null); Destroyed();
            _vk.DestroyImageView(_device, overlay.View, null); Destroyed();
        }
        if (_forwardFramebuffer.Handle != 0) { _vk.DestroyFramebuffer(_device, _forwardFramebuffer, null); Destroyed(); }
        Free(_depth); Free(_ids); Free(_color);
        _color = color; _ids = ids; _depth = depth; _forwardFramebuffer = framebuffer;
        _renderWidth = (uint)width; _renderHeight = (uint)height;
        _recorderOutputDefined = false;
        _outputResizes++;
    }
    private long _outputResizes;
    /// <summary>In-place output resizes accepted by this renderer.</summary>
    public long OutputResizes => _outputResizes;
}
