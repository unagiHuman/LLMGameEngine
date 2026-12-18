using System.Diagnostics;
using System.Text;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

// Diagnostic only: ENGINE_PRESENT_TRACE=<file> records each present, each present wait and the first time each
// present id is seen complete (VK_KHR_present_wait), in Stopwatch ticks, and writes them when the presenter is disposed.
public sealed unsafe partial class SharedGpuPresenter
{
    private readonly string? _presentTracePath = Environment.GetEnvironmentVariable("ENGINE_PRESENT_TRACE");
    private StringBuilder? _presentTrace;
    private ulong _presentTraceDoneId;
    private StringBuilder? PresentTrace => _presentTracePath is null ? null : _presentTrace ??= new StringBuilder("kind,a,b,c,d,e,f,g,h,i\n");

    private void TracePresentDone(ulong upTo, long ticks)
    {
        var trace = PresentTrace; if (trace is null) return;
        for (ulong id = _presentTraceDoneId + 1; id <= upTo; id++) trace.Append("done,").Append(id).Append(',').Append(ticks).Append('\n');
        if (upTo > _presentTraceDoneId) _presentTraceDoneId = upTo;
    }

    // Polls the present ids after the last one seen complete (timeout 0); ids complete in order.
    private void TracePollPresents()
    {
        if (PresentTrace is null || !_presentWaitAvailable || _swapchain.Handle == 0) return;
        var fn = (delegate* unmanaged<Device, SwapchainKHR, ulong, ulong, Result>)SharedGpuNative.DeviceProc(_vk, _device, "vkWaitForPresentKHR");
        while (_presentTraceDoneId < _lastPresentId)
        {
            if (fn(_device, _swapchain, _presentTraceDoneId + 1, 0) != Result.Success) break;
            TracePresentDone(_presentTraceDoneId + 1, Stopwatch.GetTimestamp());
        }
    }

    private void TracePresentWait(long start, long end, ulong waited, Result result)
    {
        var trace = PresentTrace; if (trace is null) return;
        trace.Append("wait,").Append(start).Append(',').Append(end).Append(',').Append(waited).Append(',').Append(result).Append('\n');
        if (result is Result.Success or Result.SuboptimalKhr) TracePresentDone(waited, end);
    }

    private void TracePresentFrame(long sequence, ulong presentId, Result acquired, Result presented)
    {
        var trace = PresentTrace; if (trace is null || _lastFrameTiming is not { } t) return;
        trace.Append("present,").Append(sequence).Append(',').Append(presentId).Append(',').Append(t.StartedTicks).Append(',')
            .Append(t.AcquiredTicks).Append(',').Append(t.SubmittedTicks).Append(',').Append(t.QueuePresentReturnedTicks).Append(',')
            .Append(t.CompletedTicks).Append(',').Append(acquired).Append(',').Append(presented).Append('\n');
    }

    private void TraceMark(string kind, long a, long b = 0)
    {
        var trace = PresentTrace; if (trace is null) return;
        trace.Append(kind).Append(',').Append(a).Append(',').Append(b).Append('\n');
    }

    private void FlushPresentTrace()
    {
        if (_presentTracePath is null || _presentTrace is null) return;
        try { File.WriteAllText(_presentTracePath, $"frequency,{Stopwatch.Frequency}\n" + _presentTrace); } catch (IOException) { }
        _presentTrace = null;
    }
}
