using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace Engine.Js.Game;

/// <summary>J21: the thread that owns the game window, the engine renderer and its window presenter. The renderer is an
/// owner-thread renderer (every call on it, the window's creation and its messages happen on one thread), so this thread
/// is that owner, and the main thread keeps the page (Node and JS). Frame N is recorded and presented here while the page
/// writes frame N+1 (the host then uses two ring parts). One item at a time: <see cref="Begin"/> starts one,
/// <see cref="Wait"/> waits for it (and throws its exception), <see cref="Invoke(Action)"/> runs one and waits. A frame
/// item pumps the window's messages first and calls <see cref="Pumped"/>, which <see cref="WaitPumped"/> waits for, so the
/// page reads the input of this frame before it writes the next. Kernel events, as JsTickThread: the per-frame hand-over
/// allocates nothing.</summary>
internal sealed class JsPresentThread : IDisposable
{
    private readonly Thread thread;
    private readonly AutoResetEvent go = new(false), done = new(false), pumped = new(false);
    private Action item;
    private bool busy;
    private Exception error;
    private volatile bool stopping;
    private bool disposed;

    public JsPresentThread()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "js-game-present" };
        thread.Start();
    }

    /// <summary>Main thread: whether an item was started and not yet waited for.</summary>
    public bool Busy => busy;

    /// <summary>Main thread: start an item (after the previous one).</summary>
    public void Begin(Action a)
    {
        Wait();
        item = a; busy = true;
        go.Set();
    }

    /// <summary>Main thread: wait for the started item; its exception is thrown here.</summary>
    public void Wait()
    {
        if (!busy) return;
        busy = false;
        done.WaitOne();
        if (error is { } e) { error = null; ExceptionDispatchInfo.Capture(e).Throw(); }
    }

    public void Invoke(Action a) { Begin(a); Wait(); }
    public T Invoke<T>(Func<T> f) { T r = default; Invoke(() => { r = f(); }); return r; }

    /// <summary>This thread, in a frame item: the window's messages of this frame are pumped.</summary>
    public void Pumped() => pumped.Set();
    /// <summary>Main thread, after <see cref="Begin"/> of a frame item that calls <see cref="Pumped"/>.</summary>
    public void WaitPumped() => pumped.WaitOne();

    private void Loop()
    {
        while (true)
        {
            go.WaitOne();
            if (stopping) return;
            var a = item; item = null;
            try { a(); }
            catch (Exception e) { error = e; }
            done.Set();
        }
    }

    /// <summary>Waits for a running item, then stops the thread.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Wait(); } catch { }
        stopping = true;
        go.Set();
        thread.Join();
        go.Dispose(); done.Dispose(); pumped.Dispose();
    }
}
