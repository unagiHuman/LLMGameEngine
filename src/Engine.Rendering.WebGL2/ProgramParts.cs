using System.Diagnostics;
using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

/// <summary>Work that any thread may do, but only one does: whoever needs the result first does it, or waits for the thread that is at it.</summary>
sealed class Once(Action work) {
    private Action work = work; private int state; private System.Runtime.ExceptionServices.ExceptionDispatchInfo error; // 0 not begun, 1 being done, 2 done
    public bool Done => Volatile.Read(ref state) == 2;
    /// <summary>Returns when it is done; throws what the work threw.</summary>
    public void Run() {
        if (!Done) {
            Action mine = null;
            lock (this) { while (state == 1) Monitor.Wait(this); if (state == 0) { state = 1; mine = work; } }
            if (mine != null) {
                try { mine(); } catch (Exception e) { error = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); }
                lock (this) { work = null; Volatile.Write(ref state, 2); Monitor.PulseAll(this); }
            }
        }
        error?.Throw();
    }
    /// <summary>Nobody begins it any more. Waits for a thread that is at it.</summary>
    public void Close() { lock (this) { while (state == 1) Monitor.Wait(this); state = 2; work = null; } }
}

/// <summary>The threads that prepare programs while the page goes on. Lower numbers first.</summary>
sealed class BackgroundWork(int count) : IDisposable {
    private readonly Queue<Action>[] waiting = [new(), new(), new()]; private Thread[] threads; private bool stop;
    public void Add(int priority, Action work) {
        lock (waiting) {
            if (stop) return;
            threads ??= [.. Enumerable.Range(0, count).Select(i => { var t = new Thread(Loop) { IsBackground = true, Name = "programs " + i }; t.Start(); return t; })];
            waiting[priority].Enqueue(work); Monitor.Pulse(waiting);
        }
    }
    private void Loop() {
        while (true) {
            Action work = null;
            lock (waiting) {
                while (!stop && work == null) { foreach (var q in waiting) if (q.TryDequeue(out work)) break; if (work == null) Monitor.Wait(waiting); }
                if (stop) return;
            }
            try { work(); } catch (Exception) { } // kept in its Once: whoever needs the result gets it
        }
    }
    /// <summary>What is being done is finished, the rest is not begun.</summary>
    public void Dispose() { Thread[] mine; lock (waiting) { stop = true; mine = threads; Monitor.PulseAll(waiting); } foreach (var t in mine ?? []) t.Join(); }
}

/// <summary>The costly parts of a program's pipelines, which do not depend on the GL state it is drawn with: made in the background after
/// it is linked (VK_EXT_graphics_pipeline_library). A draw then only puts them together (hundredths of a millisecond), and a version the
/// graphics system has optimized as a whole takes its place when it is ready.</summary>
unsafe sealed class ProgramParts {
    private readonly Gpu g; private readonly GlProgram p; private readonly BackgroundWork threads; private readonly int height;
    private readonly bool libraries; // false: only the Vulkan objects, or a compute pipeline
    /// <summary>Modules and layouts; without a list or libraries nothing more is made here.</summary>
    public readonly Once Objects, Compute; private readonly Once vertex, fragment, flip;
    private Pipeline vertexPart, fragmentPart, flipPart;
    private readonly Dictionary<int, Pipeline> otherHeights = []; private readonly List<Pipeline> small = []; // render thread
    private readonly object optimizing = new(); private readonly List<Pipeline> optimized = []; private bool closed; private int making;
    public bool Libraries => libraries;

    public ProgramParts(Gpu gpu, GlProgram program, BackgroundWork threads, int height, bool parts) {
        g = gpu; p = program; this.threads = threads; this.height = height;
        Objects = new(() => Executor.CreateProgramObjects(g, p));
        if (!parts) return;
        if (p.IsCompute) { Compute = new(() => { Objects.Run(); p.ComputePipe = Executor.MakeComputePipeline(g, p, false); }); return; }
        if (!g.PipelineLibraries) return;
        libraries = true;
        vertex = new(() => vertexPart = Part(true, 0)); fragment = new(() => fragmentPart = Part(false, 0));
        if (p.FsFlipWords != null) flip = new(() => flipPart = Part(false, height));
    }
    private IEnumerable<Once> All() { yield return Objects; foreach (var o in new[] { Compute, vertex, fragment, flip }) if (o != null) yield return o; }
    public bool Ready => All().All(o => o.Done);
    /// <summary>Begins all of them on the other threads.</summary>
    public void Begin() { foreach (var o in All()) threads.Add(1, o.Run); }
    private Pipeline Part(bool vertexStage, int flipHeight) { Objects.Run(); return Executor.MakePart(g, p, vertexStage, flipHeight); }

    /// <summary>Render thread: the two parts for a draw; those not begun are made now, one being made is waited for.</summary>
    public (Pipeline Vertex, Pipeline Fragment) Take(int flipHeight) {
        long t = Stopwatch.GetTimestamp(); bool ready = vertex.Done && (flipHeight == 0 ? fragment.Done : flipHeight == height && flip.Done || otherHeights.ContainsKey(flipHeight));
        vertex.Run(); Pipeline f;
        if (flipHeight == 0) { fragment.Run(); f = fragmentPart; }
        else if (flipHeight == height) { flip.Run(); f = flipPart; }
        else if (!otherHeights.TryGetValue(flipHeight, out f)) otherHeights[flipHeight] = f = Part(false, flipHeight);
        if (!ready) { g.PartsWaited++; g.PartsWaitedMs += Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        return (vertexPart, f);
    }
    /// <summary>Render thread: made for one draw's state, kept as long as the program.</summary>
    public void Keep(Pipeline part) => small.Add(part);
    /// <summary>Has the whole pipeline optimized in the background; done gets it on that thread. It is this object's until <see cref="GiveUp"/>.</summary>
    public void Optimize(Func<Pipeline> make, Action<Pipeline> done) => threads.Add(2, () => {
        // Not under the lock while it is made: the render thread takes the lock.
        lock (optimizing) { if (closed) return; making++; }
        Pipeline pipe = default; try { pipe = make(); } finally { lock (optimizing) { making--; if (pipe.Handle != 0) optimized.Add(pipe); Monitor.PulseAll(optimizing); } }
        done(pipe);
    });
    public void GiveUp(Pipeline pipe) { lock (optimizing) optimized.Remove(pipe); }

    /// <summary>When no frame uses the program any more.</summary>
    public void Dispose() {
        foreach (var o in All()) o.Close();
        lock (optimizing) { closed = true; while (making > 0) Monitor.Wait(optimizing); foreach (var x in optimized) g.vk.DestroyPipeline(g.Device, x, null); optimized.Clear(); }
        foreach (var x in small.Concat(otherHeights.Values).Append(vertexPart).Append(fragmentPart).Append(flipPart)) if (x.Handle != 0) g.vk.DestroyPipeline(g.Device, x, null);
        small.Clear(); otherHeights.Clear(); vertexPart = fragmentPart = flipPart = default;
    }
}
