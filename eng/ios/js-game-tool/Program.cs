using Engine.Rendering.WebGL2;
#nullable disable
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Gameplay;
using Engine.Js.Game;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Microsoft.JavaScript.NodeApi;
using Samples.Scene;
using PointerSample = Engine.Gameplay.PointerSample;

// cook-material <repository> <new folder>       the fixed renderer's default material
// screen <packed game> <new output folder> [WxH] [frames] [query]   the packed game on a layer without a window: images, touches, pause
// bundle <bundle.mjs> <game folder> <new page file>   the page's scripts as one file, made by the engine's own Node (no Node.js installation)
// pace <packed game> <query> [seconds] [pixel ratio] [seconds left out first]   an iPhone's screen as fast as it goes: script, simulation and GPU time
// anything else: the page in a window or --capture, as every JS game (JsGame)
switch (args.FirstOrDefault())
{
    case "cook-material": ShaderDevelopmentCooker.CookMaterialToDirectory(MaterialShaderAuthoring.Fragment(), MaterialShaderAuthoring.Vertex(), Path.GetFullPath(args[1]), Path.GetFullPath(args[2])); return 0;
    case "bundle":
        // The caller sets NODE_OPTIONS=--experimental-import-meta-resolve (Node reads the process's own environment, which .NET cannot change).
        Console.WriteLine(Engine.Js.JsTool.Run(Path.Combine(AppContext.BaseDirectory, "libnode.dylib"), Path.GetFullPath(args[1]),
            System.Text.Json.JsonSerializer.Serialize(new[] { "--root", Path.GetFullPath(args[2]), "--html", "src/index.html", "--out", Path.GetFullPath(args[3]) }, ToolJson.Default.StringArray)));
        return 0;
    case "screen": return Screen.Run(args[1], args[2], args.ElementAtOrDefault(3) ?? "1280x720", int.Parse(args.ElementAtOrDefault(4) ?? "120", CultureInfo.InvariantCulture), args.ElementAtOrDefault(5) ?? "");
    case "reload": return Screen.Reload(args[1], args[2], int.Parse(args.ElementAtOrDefault(3) ?? "3", CultureInfo.InvariantCulture), int.Parse(args.ElementAtOrDefault(4) ?? "300", CultureInfo.InvariantCulture));
    case "pace": return Screen.Pace(args[1], args[2], double.Parse(args.ElementAtOrDefault(3) ?? "10", CultureInfo.InvariantCulture), double.Parse(args.ElementAtOrDefault(4) ?? "2", CultureInfo.InvariantCulture), double.Parse(args.ElementAtOrDefault(5) ?? "1", CultureInfo.InvariantCulture));
    default: return JsGame.Run(args, Tool.Game(Array.IndexOf(args, "--query") is >= 0 and var q ? args[q + 1] : ""));
}

/// <summary>The game's C# hooks for a page query, one set for each page that starts.</summary>
internal static class Tool { public static Func<string, JsGameOptions> Game = _ => new() { Upscale = Upscale, UpscaleSharpness = Sharpness };
    // UPSCALE=fsr1 or fsr1:<sharpness 0..1>: JsGameOptions.Upscale of a game without C# hooks of its own.
    static readonly string[] upscale = Environment.GetEnvironmentVariable("UPSCALE")?.Split(':');
    public static CanvasUpscale Upscale => upscale is null ? CanvasUpscale.Linear : Enum.Parse<CanvasUpscale>(upscale[0], true);
    public static double Sharpness => upscale is { Length: > 1 } ? double.Parse(upscale[1], CultureInfo.InvariantCulture) : 0.8;
    public static Action Dropped = () => { }; }

[System.Text.Json.Serialization.JsonSerializable(typeof(string[]))]
internal sealed partial class ToolJson : System.Text.Json.Serialization.JsonSerializerContext;

internal static partial class Screen
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private readonly record struct Rect(double X, double Y, double Width, double Height);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void Send(nint target, nint selector, Rect value);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void Send(nint target, nint selector, double value);

    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static partial int CFRunLoopRunInMode(nint mode, double seconds, byte returnAfterSource);
    // As in an app: JavaScriptCore does its own work (what is left after its garbage collection) from the thread's run loop, between frames.
    private static readonly nint DefaultMode = Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation"), "kCFRunLoopDefaultMode"));
    private static void Between(double seconds) => CFRunLoopRunInMode(DefaultMode, seconds, 0);

    private static nint Layer(int width, int height, double scale, nint layer = 0)
    {
        if (layer == 0) { NativeLibrary.Load("/System/Library/Frameworks/QuartzCore.framework/QuartzCore"); layer = Send(Send(objc_getClass("CAMetalLayer"), sel_registerName("alloc")), sel_registerName("init")); }
        Send(layer, sel_registerName("setContentsScale:"), scale); Send(layer, sel_registerName("setBounds:"), new Rect(0, 0, width / scale, height / scale));
        return layer;
    }

    /// <summary>Starts and drops the page several times: what one page leaves behind shows as growth from line to line.</summary>
    internal static int Reload(string folder, string query, int times, int frames)
    {
        for (int k = 0; k < times; k++)
        {
            Once(folder, query, frames);
            // RELOAD_AT_ONCE=1: the next page starts at once, as in a game that changes its page (with DOTNET_GCHeapHardLimit: a phone's small heap).
            if (Environment.GetEnvironmentVariable("RELOAD_AT_ONCE") == "1") { Console.WriteLine($"RELOAD {k + 1} dropped, not collected: C# objects {GC.GetTotalMemory(false) >> 20} MiB"); continue; }
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); Between(0.1); }
            var info = GC.GetGCMemoryInfo();
            Console.WriteLine($"RELOAD {k + 1} dropped: C# objects {GC.GetTotalMemory(true) >> 20} MiB, heap {info.TotalCommittedBytes >> 20} MiB, process {Footprint() >> 20} MiB");
        }
        return 0;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Once(string folder, string query, int frames)
    {
        var hooks = Tool.Game(query); var (width, height) = (2868, 1320); nint layer = Layer(width, height, 3);
        using (var game = new JsScreenGame(layer, width, height, 3, new() { Folder = folder, Query = query, Game = hooks, CatchUp = false }))
        {
            long peak = 0; for (int i = 0; i < frames; i++) { game.Frame([], 1 / 60.0); Between(0); peak = Math.Max(peak, Footprint()); }
            Console.WriteLine($"RELOAD running: C# objects {GC.GetTotalMemory(false) >> 20} MiB, heap {GC.GetGCMemoryInfo().TotalCommittedBytes >> 20} MiB, process {Footprint() >> 20} MiB, highest {peak >> 20} MiB, errors {game.Errors}");
        }
        Tool.Dropped(); Send(layer, sel_registerName("release"));
    }
    [LibraryImport("/usr/lib/libSystem.B.dylib")] private static partial int proc_pid_rusage(int pid, int flavor, ref Usage usage);
    [StructLayout(LayoutKind.Explicit, Size = 512)] private struct Usage { [FieldOffset(72)] public long Footprint; }
    private static long Footprint() { Usage u = default; return proc_pid_rusage(Environment.ProcessId, 4, ref u) == 0 ? u.Footprint : 0; }

    internal static int Pace(string folder, string query, double seconds, double ratio, double before)
    {
        // PACE_LEAST=1: fewer pixels when the GPU is late, down to 1 per point.
        double least = double.TryParse(Environment.GetEnvironmentVariable("PACE_LEAST"), CultureInfo.InvariantCulture, out var l) ? l : 0;
        var (width, height) = (2868, 1320); long t = System.Diagnostics.Stopwatch.GetTimestamp(); var hooks = Tool.Game(query);
        using var game = new JsScreenGame(Layer(width, height, 3), width, height, 3, new() { Folder = folder, Query = query, PixelRatio = ratio, LeastPixelRatio = least, Game = hooks, CatchUp = false, PassTimes = Environment.GetEnvironmentVariable("PACE_PASSES") == "1" });
        Console.WriteLine($"PACE {query} {game.RenderSize} loaded in {System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalSeconds:F1} s");
        List<double> frame = [], script = [], gpu = [], hook = []; double last = 1 / 60.0;
        for (t = System.Diagnostics.Stopwatch.GetTimestamp(); System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalSeconds < before;) { game.Frame([], 1 / 60.0); Between(0); }
        for (t = System.Diagnostics.Stopwatch.GetTimestamp(); System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalSeconds < seconds;)
        {
            game.InPage(() => { var global = JSValue.Global; global["gpuMs"] = game.GpuMilliseconds; return 0; }); // for pages that measure themselves
            long f = System.Diagnostics.Stopwatch.GetTimestamp(); game.Frame([], last); Between(0);
            last = System.Diagnostics.Stopwatch.GetElapsedTime(f).TotalSeconds; frame.Add(last * 1000); script.Add(game.ScriptMilliseconds); gpu.Add(game.GpuMilliseconds); hook.Add(game.HookMilliseconds);
        }
        foreach (var (pass, ms) in game.PassTimes.Where(p => p.Value > .15)) Console.WriteLine($"PASS {ms:F2} ms {pass}");
        string Line(List<double> v) { v.Sort(); return $"{v[v.Count / 2]:F1}/{v[v.Count * 95 / 100]:F1}/{v[^1]:F1}"; }
        Console.WriteLine($"PACE median/p95/max ms: frame {Line(frame)}, script {Line(script)}, C# hooks {Line(hook)}, GPU {Line(gpu)}, {frame.Count} frames, errors {game.Errors}{(least > 0 ? $", pixel ratio {game.PagePixelRatio:F2}" : "")}"); return game.Errors;
    }

    internal static int Run(string folder, string output, string size, int frames, string query)
    {
        output = Path.GetFullPath(output); Directory.CreateDirectory(output);
        int[] wh = [.. size.Split('x').Select(int.Parse)]; var (width, height) = (wh[0], wh[1]); int bad = 0;
        void Check(string what, bool ok) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) bad++; }
        long order = 0; List<PointerSample> none = [];
        PointerSample Finger(int id, PointerEventKind kind, float x, float y, float scale) => new(++order, new(InputSource.Touch, "touch" + id, id), kind, new(x * scale, y * scale), PointerButton.Primary, width, height);

        // 1. The same frames as --capture, one pixel per CSS pixel.
        nint layer = Layer(width, height, 1);
        using (var game = new JsScreenGame(layer, width, height, 1, new() { Folder = folder, PixelRatio = 1, FixedSteps = true, Query = query, Game = Tool.Game(query) }))
        {
            string thrown = game.InPage(() =>
            {
                var global = JSValue.Global; global["__throws"] = JSValue.CreateFunction("throws", _ => throw new InvalidOperationException("from C#"));
                return (string)JSValue.RunScript("(() => { try { __throws(); return 'nothing'; } catch (e) { return String(e.message); } finally { delete globalThis.__throws; } })()");
            });
            Check($"a C# exception reaches the script ({thrown})", thrown == "from C#");
            for (int i = 0; i < frames; i++) game.Frame(none, 1 / 60.0);
            Png.Write(Path.Combine(output, "frame.png"), game.Capture(), game.RenderSize.Width, game.RenderSize.Height);
            Check($"no page errors ({game.Errors}), {game.Draws} draws", game.Errors == 0 && game.Draws > 0);
        }
        // The iPhone app's self-test draws the same steps (phone-fixed.png of FoxCheck).
        (width, height) = (2868, 1320); layer = Layer(width, height, 3);
        using (var game = new JsScreenGame(layer, width, height, 3, new() { Folder = folder, FixedSteps = true, Query = query, Game = Tool.Game(query) }))
        {
            for (int i = 0; i < 120; i++) game.Frame(none, 1 / 60.0);
            Png.Write(Path.Combine(output, "phone-fixed.png"), game.Capture(), game.RenderSize.Width, game.RenderSize.Height);
        }
        // 2. An iPhone's screen: three pixels per point, drawn at two; fingers, pause, a new size, real sound.
        (width, height) = (2868, 1320); layer = Layer(width, height, 3);
        // With an upscaler (JsGameOptions.Upscale) the picture has the screen's size.
        var hooks = Tool.Game(query); bool whole = hooks.Upscale != CanvasUpscale.Linear;
        using (var game = new JsScreenGame(layer, width, height, 3, new() { Folder = folder, Query = query, Game = hooks, RecordPipelines = true }))
        {
            Check($"draws {game.RenderSize}", game.RenderSize == (whole ? (2868, 1320) : (1912, 880)));
            var script = new List<double>(); byte[] before = null;
            void Play(int count, Func<int, List<PointerSample>> fingers = null)
            { for (int i = 0; i < count; i++) { game.Frame(fingers?.Invoke(i) ?? none, 1 / 60.0); script.Add(game.ScriptMilliseconds); Between(.004); } }
            byte[] Shot(string name) { var rgba = game.Capture(); Png.Write(Path.Combine(output, name + ".png"), rgba, game.RenderSize.Width, game.RenderSize.Height); return rgba; }
            Play(60); before = Shot("phone-start");
            // Points: the stick's middle is at (135, 347); the second finger drags the view, the third taps the jump button.
            Play(60, i => i == 0 ? [Finger(0, PointerEventKind.Down, 135, 347, 3), Finger(1, PointerEventKind.Down, 500, 200, 3)] : [Finger(0, PointerEventKind.Move, 135, 347 - Math.Min(i * 4, 45), 3), Finger(1, PointerEventKind.Move, 500 + i, 200, 3)]);
            Play(2, i => [Finger(2, i == 0 ? PointerEventKind.Down : PointerEventKind.Up, 828, 352, 3)]); Play(12);
            var moved = Shot("phone-touch"); Console.WriteLine(moved.AsSpan().SequenceEqual(before) ? "note the picture is the same after the fingers" : "ok   the picture changed with the fingers");
            Play(1, _ => [Finger(0, PointerEventKind.Up, 135, 300, 3), Finger(1, PointerEventKind.Up, 560, 200, 3)]);
            bool hasSound = game.SoundFrames > 0; long sound = game.SoundFrames; Thread.Sleep(300);
            if (hasSound) Check($"sound runs ({game.SoundFrames - sound} frames in 0.3 s)", game.SoundFrames > sound); else Console.WriteLine("ok   the page plays no sound: not checked");
            Play(2, i => [Finger(0, i == 0 ? PointerEventKind.Down : PointerEventKind.Up, 500, 200, 3)]); // a tap
            Play(1, _ => [Finger(0, PointerEventKind.Down, 500, 200, 3)]); // still down when the app loses the screen: cancelled
            game.SoundAllowed(false); game.Suspend(); Thread.Sleep(200); sound = game.SoundFrames; Thread.Sleep(300);
            if (hasSound) Check($"a pause stops the sound ({game.SoundFrames - sound})", game.SoundFrames == sound);
            game.Resume(); game.SoundAllowed(true); Thread.Sleep(300); if (hasSound) Check($"the sound comes back ({game.SoundFrames - sound})", game.SoundFrames > sound);
            game.SoundLost(); Thread.Sleep(300); if (hasSound) Check($"a new sound device ({game.SoundFrames})", game.SoundFrames > 0);
            (width, height) = (2400, 1200); Layer(width, height, 3, layer); game.Resize(width, height, 3); Play(30); Shot("phone-resized");
            Check($"a new size draws {game.RenderSize}", game.RenderSize == (whole ? (2400, 1200) : (1600, 800)));
            for (int i = 0; i < 8; i++) { Play(30); Between(.3); } // garbage collections happen here
            script.Sort(); Console.WriteLine($"script {script[script.Count / 2]:F2} ms median, {script[(int)(script.Count * .95)]:F2} ms 95 %, GPU {game.GpuMilliseconds:F2} ms");
            Check($"no page errors ({game.Errors})", game.Errors == 0);
            // What the app makes ready while it loads (build-js-game-package.sh puts it into the packed game).
            string list = Path.Combine(output, "pipelines.txt"); File.Delete(list); Console.WriteLine($"JS_PIPELINES {game.WritePipelineList(list)}{(game.PipelineListSummary is { } made ? ", " + made : "")}");
        }
        Console.WriteLine(bad == 0 ? "JS_SCREEN PASS" : $"JS_SCREEN FAIL {bad}"); return bad == 0 ? 0 : 1;
    }
}
