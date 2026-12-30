#if ENGINE_ANDROID
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class ForwardWindowPresenter
{
    /// <summary>Finish submitted work without acquiring a display image. The host may
    /// release its ANativeWindow when this returns. The renderer and its slots stay alive.</summary>
    public void DetachAndroidSurface()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (window == 0) return;
        DiscardPendingFrames();
        presenter.DetachAndroidSurface();
#if ENGINE_ANDROID_DIAGNOSTICS
        presenter.LogAndroidSurface("detached", renderer.Resources());
#endif
    }

    /// <summary>Attach the host's new ANativeWindow on the same renderer thread.</summary>
    public void AttachAndroidSurface(nint window, uint width, uint height, double outputScale)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (this.window != 0 || window == 0) throw new InvalidOperationException("ANDROID_SURFACE_ATTACH_STATE");
        SetAndroidOutput(width, height, outputScale);
        presenter.SetAndroidSurface(window, width, height);
#if ENGINE_ANDROID_DIAGNOSTICS
        presenter.LogAndroidSurface("attached", renderer.Resources());
#endif
    }

    /// <summary>Apply a size or density change to the current SurfaceView.</summary>
    public void ResizeAndroidSurface(uint width, uint height, double outputScale)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (window == 0) throw new InvalidOperationException("ANDROID_SURFACE_REQUIRED");
        DiscardPendingFrames();
        SetAndroidOutput(width, height, outputScale);
        presenter.SetAndroidSurface(window, width, height);
    }

    private void SetAndroidOutput(uint width, uint height, double scale)
    {
        if (width == 0 || height == 0) throw new ArgumentException("WINDOW_EXTENT");
        if (!double.IsFinite(scale) || scale <= 0) throw new RenderContractException("GPU_PRESENT_OUTPUT_SCALE");
        if (outputSize == WindowOutputSize.FollowClient)
        {
            // ResizeOutput leaves the WebGL recorder, textures and pipelines on
            // this device. Even the output slots stay if the output size matches.
            ResizeOutput(Scaled((int)width, scale), Scaled((int)height, scale));
            outputScale = scale;
        }
    }
}

public sealed unsafe partial class SharedGpuPresenter
{
    // Borrowed only until detach. A transient WSI error may invalidate the
    // Vulkan surface while the host still owns this generation of ANativeWindow.
    internal nint AndroidWindow { get; private set; }

    internal void DetachAndroidSurface()
    {
        Own();
        RetireAndroidSurface();
        AndroidWindow = 0;
    }

    private void RetireAndroidSurface()
    {
        DrainPresentContexts();
        SharedGpuNative.Check(_vk.DeviceWaitIdle(_device), "AndroidSurfaceIdle");
        DestroySwapchain();
        DestroySurface();
        _extent = default;
    }

    internal void SetAndroidSurface(nint window, uint width, uint height)
    {
        Own();
        bool creating = _surface.Handle == 0;
        try
        {
            if (creating)
            {
                SharedGpuNative.Check(_vk.DeviceWaitIdle(_device), "AndroidResumeIdle");
                CreateAndroidSwapchain(window, width, height);
            }
            else Resize(width, height);
        }
        catch (Exception change) when (AndroidSurfaceUnavailable(change))
        {
            // A later frame or the next surfaceChanged will retry when drawable.
            RetireAndroidSurface();
        }
        catch when (creating)
        {
            // Also release a partially constructed swapchain (image enumeration).
            DestroySwapchain();
            DestroySurface();
            AndroidWindow = 0;
            throw;
        }
    }

    private static bool AndroidSurfaceUnavailable(Exception error) =>
        error is AndroidVulkan.SurfaceUnavailableException or RenderContractException { Code: "GPU_SHARED_MINIMIZED" };

    private void RecreateAndroidSurface()
    {
        if (AndroidWindow == 0) throw new InvalidOperationException("ANDROID_SURFACE_REQUIRED");
        var (width, height) = LocalWindowNative.ClientSize(AndroidWindow);
        if (width <= 0 || height <= 0) throw new RenderContractException("GPU_SHARED_MINIMIZED");
        CreateAndroidSwapchain(AndroidWindow, (uint)width, (uint)height);
    }

    private void CreateAndroidSwapchain(nint window, uint width, uint height)
    {
        CreateSurface(window);
        RequireRendererSurfaceSupport();
        CreateSwapchain(width, height, validateExtent: true);
    }

#if ENGINE_ANDROID_DIAGNOSTICS
    internal void LogAndroidSurface(string state, ForwardNativeResources renderer)
    {
        var live = Resources();
        Console.WriteLine($"ANDROID_VULKAN_SURFACE {state} device={HashCode.Combine(_device.Handle):x8} " +
            $"rendererLive={renderer.Live} bytes={renderer.AllocationBytes} presenterLive={live.Live} " +
            $"surface={(_surface.Handle == 0 ? 0 : 1)} swapchain={(_swapchain.Handle == 0 ? 0 : 1)} " +
            $"swapImages={_swapImages.Length} pending={Observation().PendingPresentCount}");
    }
#endif
}
#endif
