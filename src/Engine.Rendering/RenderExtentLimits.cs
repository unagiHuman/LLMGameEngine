namespace Engine.Rendering;

/// <summary>Effective Vulkan renderer/profile extents in pixels, intersected with the actual device limits.
/// Capture dimensions equal Output dimensions for PipelineFrameCapture; default capture uses Render dimensions.
/// Window client size is independent and may scale presentation. Neural x2 additionally requires output=2*render, render&lt;=256.</summary>
public sealed record RenderExtentLimits(string Device, string Profile, int DeviceMaxImageDimension2D,
    int MinimumRenderWidth, int MaximumRenderWidth, int MinimumRenderHeight, int MaximumRenderHeight,
    int MinimumOutputWidth, int MaximumOutputWidth, int MinimumOutputHeight, int MaximumOutputHeight,
    int MaximumRenderPixels, int MaximumOutputPixels, int RenderWidth, int RenderHeight,
    int OutputWidth, int OutputHeight, string CaptureMethod, string Relationship);
