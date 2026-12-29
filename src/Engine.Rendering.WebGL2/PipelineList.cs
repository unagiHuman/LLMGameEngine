using System.Globalization;
using System.Text;
using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

/// <summary>Everything a pipeline takes from the GL state, in GL's own values.</summary>
readonly record struct PipeState(bool Blend, int SrcRgb, int DstRgb, int SrcA, int DstA, int EqRgb, int EqA, bool DepthTest, bool DepthMask, int DepthFunc,
    bool Cull, int CullMode, bool FrontFaceCw, int ColorMask, bool PolyOffset, bool AlphaToCoverage, ulong ColorFmts, int DrawMask, int DepthFmt, int Mode, int Samples, int Stencil = 0)
{
    // The values GL ignores in this state do not make another pipeline.
    public string Text => string.Create(CultureInfo.InvariantCulture, $"{(Blend ? $"{SrcRgb:X} {DstRgb:X} {SrcA:X} {DstA:X} {EqRgb:X} {EqA:X}" : "0 0 0 0 0 0")} {(DepthTest ? DepthFunc : 0):X} {(DepthTest && DepthMask ? 1 : 0)} {(Cull ? CullMode : 0):X} {(FrontFaceCw ? 1 : 0)} {ColorMask:X} {(PolyOffset ? 1 : 0)} {(AlphaToCoverage && Samples > 1 ? 1 : 0)} {ColorFmts:X} {DrawMask:X} {DepthFmt:X} {Mode:X} {Samples:X}{(Stencil != 0 ? " " + Stencil.ToString("X") : "")}");
    public static PipeState Parse(string text)
    {
        ulong[] v = [.. text.Split(' ').Select(t => ulong.Parse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture))]; int I(int k) => (int)v[k];
        bool blend = v[4] != 0;
        return new(blend, I(0), I(1), I(2), I(3), blend ? I(4) : 0x8006, blend ? I(5) : 0x8006, v[6] != 0, v[7] != 0, v[6] != 0 ? I(6) : 0x201,
            v[8] != 0, I(8), v[9] != 0, I(10), v[11] != 0, v[12] != 0, v[13], I(14), I(15), I(16), I(17), v.Length > 18 ? I(18) : 0);
    }
}

/// <summary>The pipelines a game made while it was played on the developer's machine: a text file beside its shader package. At the start of
/// the app several threads make them again, while the game itself loads: a phone's graphics system takes up to seconds for each of
/// them, once after every update of the app, and one after the other they were most of the first start. The draw that needs one takes it from here. One that is not
/// ready is waited for; one that nobody has begun, or that is not in the file, is made there as without the file.</summary>
unsafe sealed class PipelineList : IDisposable
{
    private const string Magic = "WGL2PIPELINES1";
    private sealed class Entry { public string Name; public volatile int State; public Pipeline Pipe; } // 0 waiting, 1 being made, 2 made, 3 taken
    private sealed class Shared { public GlProgram Program; public int Left, First; }
    private readonly Gpu g; private readonly SpirvPackage package; private readonly int height;
    private readonly List<Entry> entries = []; private readonly Dictionary<string, Entry> byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Shared> programs = new(StringComparer.Ordinal);
    private readonly Thread[] threads; private int next, left, finished; private volatile bool stop; private readonly ManualResetEventSlim run = new(true);
    private readonly long start = System.Diagnostics.Stopwatch.GetTimestamp();
    public int Count => entries.Count; public int Made, Taken, Waited, Failed; public double Seconds, WaitedMilliseconds; public string Problem;

    /// <summary>vertex and fragment stage (their names in the shader package), vertex layout, state. "flip": the fragment stage for the engine output, whose height is not part of the name.</summary>
    public static string Name(string program, string layout, in PipeState state, bool flip) => $"{program}|{layout}|{state.Text}|{(flip ? "flip" : "")}";

    /// <summary>A compute pipeline: its stage in the shader package, and nothing else.</summary>
    public static string ComputeName(string program) => program + "|compute||";

    /// <param name="height">The engine output's height: part of the pipelines that draw straight into it.</param>
    public PipelineList(Gpu gpu, SpirvPackage package, string path, int height, int threadCount)
    {
        g = gpu; this.package = package; this.height = height; threads = []; string[] lines;
        // The list only saves time: one that cannot be read costs that time, not the game.
        try { lines = File.ReadAllLines(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = e.Message; return; }
        if (lines.Length == 0 || lines[0] != Magic) { Problem = "not a pipeline list"; return; }
        foreach (string line in lines.Skip(1))
            if (line.Split('|').Length != 4) Problem ??= "a line is not a pipeline";
            else if (byName.TryAdd(line, null)) { var e = new Entry { Name = line }; byName[line] = e; entries.Add(e); string p = line[..line.IndexOf('|')]; if (!programs.TryGetValue(p, out var s)) programs[p] = s = new() { First = entries.Count - 1 }; s.Left++; }
        left = entries.Count; if (left == 0) return;
        threads = [.. Enumerable.Range(0, Math.Min(threadCount, left)).Select(i => new Thread(Work) { IsBackground = true, Name = "pipelines " + i })];
        foreach (var t in threads) t.Start();
    }

    private void Work()
    {
        while (!stop)
        {
            run.Wait(); if (stop) return;
            int k = Interlocked.Increment(ref next) - 1; if (k >= entries.Count) return;
            var e = entries[k]; lock (e) { if (e.State != 0) { Done(e, false); continue; } e.State = 1; }
            Pipeline pipe = default; try { pipe = Make(e.Name); } catch (Exception x) { Problem ??= x.Message; Interlocked.Increment(ref Failed); }
            lock (e) { e.Pipe = pipe; e.State = pipe.Handle != 0 ? 2 : 3; Monitor.PulseAll(e); }
            Done(e, pipe.Handle != 0);
        }
    }
    /// <summary>The list has pipelines of this program (its stages' names in the package).</summary>
    public bool Has(string program) => program != null && programs.ContainsKey(program);
    /// <summary>Game thread. All of them are made, or were needed before that, and so are those the list has before them: the shadows of the same
    /// picture, whose programs nobody can ask about before they are drawn. The list is made in its order, so that waiting for these takes no longer.</summary>
    public bool Ready(string program)
    {
        if (!programs.TryGetValue(program, out var s)) return true;
        while (finished < entries.Count && entries[finished].State >= 2) finished++;
        return finished >= s.First && Volatile.Read(ref s.Left) == 0;
    }
    /// <summary>true: no thread begins another one until false. The draw that needs one makes it itself.</summary>
    public void Hold(bool hold) { if (hold && !stop) run.Reset(); else run.Set(); }
    private void Done(Entry e, bool made)
    {
        if (made) Interlocked.Increment(ref Made);
        var s = programs[e.Name[..e.Name.IndexOf('|')]];
        lock (s) if (--s.Left == 0 && s.Program is { } p) { s.Program = null; Executor.DestroyProgramObjects(g, p); }
        if (Interlocked.Decrement(ref left) == 0) Seconds = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds;
    }
    private Pipeline Make(string name)
    {
        string[] part = name.Split('|'); var s = programs[part[0]]; GlProgram p;
        lock (s)
        {
            // One set of modules for all pipelines of a program: MoltenVK translates and compiles each module once.
            if (s.Program == null)
            {
                string[] keys = part[0].Split(' '); uint[] Words(string key) => package.FindName(key) ?? throw new InvalidOperationException("a shader is not in the shader package");
                p = new GlProgram(); var none = new HashSet<string>(); uint[] vs = Words(keys[0]);
                if (part[1] == "compute")
                {
                    p.IsCompute = true; Executor.BuildCompute(p, vs); p.VsWords = vs;
                    Executor.CreateProgramObjects(g, p); p.VsWords = null; s.Program = p; return Executor.MakeComputePipeline(g, p, false);
                }
                uint[] fs = Words(keys[1]);
                Executor.BuildProgram(p, vs, fs, none); p.VsWords = vs; p.FsWords = fs;
                if (keys.Length > 2) { var flip = Words(keys[2]); Executor.BuildProgram(new GlProgram(), Words(keys[0]), flip, none); p.FsFlipWords = flip; }
                Executor.CreateProgramObjects(g, p); p.VsWords = p.FsWords = p.FsFlipWords = null; s.Program = p;
            }
            p = s.Program;
        }
        if (p.IsCompute) return Executor.MakeComputePipeline(g, p, false);
        var inputs = Executor.ParseLayout(part[1], g.Divisors);
        return Executor.MakePipeline(g, p, inputs, PipeState.Parse(part[2]), part[3] == "flip" ? height : 0, default, out _);
    }

    /// <summary>Render thread. The caller owns the pipeline; default: it has to make it itself.</summary>
    public Pipeline Take(string name, int flipHeight)
    {
        if (!byName.TryGetValue(name, out var e) || flipHeight != 0 && flipHeight != height) return default;
        lock (e)
        {
            if (e.State == 0) { e.State = 3; return default; }
            if (e.State == 1) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); while (e.State == 1) Monitor.Wait(e); Waited++; WaitedMilliseconds += System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
            if (e.State != 2) return default;
            e.State = 3; Taken++; var pipe = e.Pipe; e.Pipe = default; return pipe;
        }
    }
    /// <summary>Before the device goes. A pipeline that is being made is finished first.</summary>
    public void Dispose()
    {
        stop = true; run.Set(); foreach (var t in threads) t.Join();
        foreach (var e in entries) if (e.Pipe.Handle != 0) { g.vk.DestroyPipeline(g.Device, e.Pipe, null); e.Pipe = default; }
        foreach (var s in programs.Values) if (s.Program is { } p) { s.Program = null; Executor.DestroyProgramObjects(g, p); }
    }

    /// <summary>Writes the names in the order they were first needed, after those of an existing list at that path.</summary>
    public static int Write(string path, IEnumerable<string> names)
    {
        var all = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        if (File.Exists(path)) foreach (string n in File.ReadLines(path).Skip(1)) if (seen.Add(n)) all.Add(n);
        foreach (string n in names) if (seen.Add(n)) all.Add(n);
        File.WriteAllText(path, string.Join('\n', all.Prepend(Magic)), new UTF8Encoding(false)); return all.Count;
    }
}
