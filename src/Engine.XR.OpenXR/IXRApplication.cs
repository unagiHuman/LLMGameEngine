using Engine.Rendering.Vulkan;
namespace Engine.XR.OpenXR;

/// <summary>Opt-in single-pass stereo. RenderEye remains required for devices without array swapchains.</summary>
public interface IXRMultiviewApplication : IXRApplication
{
    bool SupportsMultiview { get; }
    void RenderStereo(XRCamera left, XRCamera right);
}

public interface IXRApplication : IXRGame
{
    ForwardFrameRecorder CreateRecorder(string[] deviceExtensions);
    void Initialize(ForwardRenderer renderer);
    void Shutdown();
    string Status();
    void Capture(int eye, int width, int height, byte[] rgba);
}
