using Engine.Rendering.Vulkan;
namespace Engine.XR.OpenXR;

public interface IXRApplication : IXRGame
{
    ForwardFrameRecorder CreateRecorder(string[] deviceExtensions);
    void Initialize(ForwardRenderer renderer);
    void Shutdown();
    string Status();
    void Capture(int eye, int width, int height, byte[] rgba);
}
