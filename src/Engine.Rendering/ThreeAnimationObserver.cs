using System.Runtime.CompilerServices;

namespace Engine.Rendering;

/// <summary>Opt-in, thread-local CoreCLR development observations. Install and dispose
/// on the window thread. No delegate or author assembly is retained between callbacks.</summary>
public abstract class ThreeAnimationObserver : IDisposable
{
    [ThreadStatic] private static ThreeAnimationObserver? current;
    private bool measuring;
    private long start, overhead;
    private int untilSample;
    private uint random = 1;

    protected ThreeAnimationObserver() => current = this;

    public void Dispose()
    {
        if (current == this) current = null;
    }

    protected abstract void OnFrame(long bytes);
    protected abstract void OnSample(string type);
    protected bool Sampling { get; set; }

    internal static void Invoke(Action<double> animation, double milliseconds)
    {
        var observer = current;
        if (observer is null || observer.measuring)
        {
            animation(milliseconds);
            return;
        }
        observer.overhead = 0;
        observer.measuring = true;
        observer.start = GC.GetAllocatedBytesForCurrentThread();
        try { animation(milliseconds); }
        finally { observer.measuring = false; }
        try { observer.OnFrame(GC.GetAllocatedBytesForCurrentThread() - observer.start - observer.overhead); }
        catch { /* Development diagnostics must never reject a frame. */ }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Constructed(string type)
    {
        // NativeAOT folds this branch away. Vary the stride so periodic loops
        // don't always sample the same constructor in an iteration.
        if (RuntimeFeature.IsDynamicCodeSupported && current is { measuring: true, Sampling: true } observer
            && --observer.untilSample <= 0) observer.Sample(type);
    }

    private void Sample(string type)
    {
        random = unchecked(random * 1664525 + 1013904223);
        untilSample = 64 + (int)(random >> 25);
        long before = GC.GetAllocatedBytesForCurrentThread();
        try { OnSample(type); }
        catch { Sampling = false; }
        overhead += GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
