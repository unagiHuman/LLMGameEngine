using System;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// The application owns the Win32 window and calls this method on its window thread.
// A caller may replace BuildFrame with its own update loop and event pumping.
public static class FrameLoop
{
    public static void RunDefault(ForwardShaderPaths paths, nint window,
        Func<int, ForwardFrameInput> buildFrame, Action pumpWindow, int frames,
        RenderPresentMode mode = RenderPresentMode.Fifo, bool capToDisplay = false)
    {
        using var pacer = capToDisplay ? new WindowFramePacer(window) : null;
        using var presenter = RenderThreadWindowPresenter.CreateDefault(window, paths,
            new RenderWindowPresentationOptions { PresentMode = mode });
        for (int i = 0; i < frames; i++)
        {
            pacer?.Wait();
            presenter.WaitForFrameSlot();
            pumpWindow();
            var frame = buildFrame(i);
            if (!presenter.TrySubmit(frame))
                throw new InvalidOperationException("Render owner is closed or cannot accept the frame.");
        }
        presenter.Drain();
    }

    public static void Run(DevelopmentPipelinePackage package, nint window,
        Func<int, ForwardFrameInput> buildFrame, Action pumpWindow, int frames, string? timingDirectory = null,
        string? pipelineCacheDirectory = null)
    {
        using var presenter = package.CreateThreadedWindowPresenter(window,
            new RenderWindowPresentationOptions(GpuFramesInFlight: 2, GpuFrameTimingDirectory: timingDirectory)
            { PipelineCacheDirectory = pipelineCacheDirectory });
        for (int i = 0; i < frames; i++)
        {
            presenter.WaitForFrameSlot();
            pumpWindow();
            var frame = buildFrame(i);
            if (!presenter.TrySubmit(frame))
                throw new InvalidOperationException("Render owner is closed or cannot accept the frame.");
        }
        presenter.Drain();
        if (presenter.InspectGpuFrameTimingFailure() is { } error)
            throw new InvalidOperationException("GPU2 timing output failed: " + error);
    }
}
