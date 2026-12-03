using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Rectangle, layers, culling and actual native camera buffer allocations from the completed frame.</summary>
public sealed record ForwardOutputViewInspection(string Id, RenderViewportRect Viewport, RenderViewportRect Scissor,
    int VisibleInstances, int CulledInstances, long NativeBytes, bool Skipped);

public sealed unsafe partial class ForwardRenderer
{
    private sealed record ForwardOutputTarget(RenderViewTarget Target, RenderViewportRect Viewport, RenderViewportRect Scissor);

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
                    .Where(instance => views.IncludesOutput(output, instance.ObjectId)).ToArray();
                var view = new RenderView2D(output.Id, output.Camera, RenderViewExtent.Fixed(rect.Width, rect.Height));
                PrepareRenderView(input, target, views, view, shadowSize, displacementBounds, picked, packed);
                next.Add(new(target, rect, scissor));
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

    private void RecordOutputViewports(ref int draws, ref int instanceDraws)
    {
        foreach (var output in _outputViews)
        {
            if (output.Scissor.Width <= 0 || output.Scissor.Height <= 0) continue;
            const PipelineStageFlags raster = PipelineStageFlags.ColorAttachmentOutputBit |
                PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
            const AccessFlags writes = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit;
            var barrier = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = writes,
                DstAccessMask = writes | AccessFlags.ColorAttachmentReadBit | AccessFlags.DepthStencilAttachmentReadBit };
            _vk.CmdPipelineBarrier(_command, raster, raster, DependencyFlags.ByRegionBit, 1, in barrier, 0, null, 0, null);
            _recordingRenderView = output.Target;
            _recordingOutputViewport = output;
            try { RecordForward(output.Target.Input!, output.Target.Frame, output.Target.Visible, 0, ref draws, ref instanceDraws); }
            finally
            {
                _recordingOutputViewport = null;
                _recordingRenderView = null;
            }
        }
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
