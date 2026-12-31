using Silk.NET.Vulkan;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Engine.Quest.Simulator")]

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    internal Queue RecorderQueue => _queue;
    // The caller borrows the color image until the next draw and restores its attachment layout.
    internal Image DrawExternalFrame()
    {
        Own();
        if (!RecorderOwnsWholeFrame || HasPendingGpuFrames)
            throw new InvalidOperationException("External output requires a synchronous whole-frame recorder.");
        Begin();
        RecordFrameRecorder(_color, true);
        Submit();
        CompleteSynchronousFrameRecorder();
        return _color.Handle;
    }
}
