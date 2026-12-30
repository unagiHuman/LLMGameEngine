using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Engine.Gameplay;
using Engine.Js.Game;
using Engine.Rendering.Vulkan;

namespace Engine.Js.Android;

// GameActivity serializes every call on one thread. No JNI local reference survives a call.
// Detach and Stop are synchronous: Android needs the surface back before surfaceDestroyed returns.
internal static unsafe partial class GameHost
{
    private enum Event { Start = 1, Resize, Touch, Frame, Suspend, Resume, Sound, Stop, Check, Detach, Attach }
    private static bool logging;
    private static JsScreenGame? page;
    private static nint window;
    private static long sequence, lastFrame;
    private static readonly List<PointerSample> pointers = [];

    // NativeAOT initializes its stack guard during the first transition. Keep stack buffers
    // and exception handling in the non-inlined managed method, never in this first entry.
    [UnmanagedCallersOnly(EntryPoint = "Java_org_llmgameengine_android_GameActivity_dispatch")]
    public static int Dispatch(nint env, nint clazz, int op, nint surface, nint root, nint save,
        int a, int b, float x, float y, float z, long timeNs)
        => Handle(env, clazz, (Event)op, surface, root, save, a, b, x, y, z, timeNs);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Handle(nint env, nint clazz, Event op, nint surface, nint root, nint save,
        int a, int b, float x, float y, float z, long timeNs)
    {
        try
        {
            if (op == Event.Stop) { Stop(); return 0; }
            if (op is Event.Start or Event.Check)
            {
                if (android_init(env, clazz) != 0) throw new InvalidOperationException("ANDROID_JNI_INIT");
                if (!logging)
                {
                    Console.SetOut(new LogWriter());
                    Console.SetError(Console.Out);
                    AppDomain.CurrentDomain.UnhandledException += (_, failure) =>
                    {
                        try { Log("ANDROID_UNHANDLED " + failure.ExceptionObject); } catch { }
                    };
                    logging = true;
                }
                if (page != null || window != 0) throw new InvalidOperationException("ANDROID_ALREADY_STARTED");
                string folder = ReadPath(env, root), storage = ReadPath(env, save);
                AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", folder + Path.DirectorySeparatorChar);
                if (op == Event.Check)
                {
#if ENGINE_ANDROID_DIAGNOSTICS
                    if (z != 1) throw new InvalidOperationException("ANDROID_DIAGNOSTICS_DISABLED");
                    RunChecks(folder, storage, y != 0);
                    return 0;
#else
                    throw new InvalidOperationException("ANDROID_DIAGNOSTICS_DISABLED");
#endif
                }
                AcquireWindow(env, surface);
                var options = new JsScreenGameOptions { Folder = folder, StorageFolder = storage, StartAudioAllowed = y != 0 };
#if ENGINE_ANDROID_DIAGNOSTICS
                diagnostics = z == 1;
                AppContext.SetSwitch("Engine.WebGL2.AndroidCommandUploads",
                    diagnostics && File.Exists(Path.Combine(folder, "diagnostics", "command-uploads")));
                try { AndroidVulkan.Initialize(window, Log); }
                catch (NotSupportedException e) when (diagnostics)
                {
                    Error(e.Message + " (graphics disabled)");
                    options = options with { TestWithoutGraphics = true };
                }
#else
                AndroidVulkan.Initialize(window, Log);
#endif
                page = new JsScreenGame(window, a, b, x, options);
                Log($"ANDROID_START {a}x{b} density={x} output={page.RenderSize} audio={y != 0}");
#if ENGINE_ANDROID_DIAGNOSTICS
                if (diagnostics) Watch(page);
                if (options.TestWithoutGraphics) return 1;
#endif
                return 0;
            }
            var game = page ?? throw new InvalidOperationException("ANDROID_NO_PAGE");
            switch (op)
            {
                case Event.Detach:
                    // Keep the window ref until the renderer has finished using it. On failure
                    // Java calls Stop, which tears down the renderer before releasing the ref.
                    game.DetachAndroidSurface();
                    ReleaseWindow();
                    Log($"ANDROID_DETACH frames={game.Frames} audio={game.SoundFrames}");
                    break;
                case Event.Attach:
                    AcquireWindow(env, surface);
#if ENGINE_ANDROID_DIAGNOSTICS
                    if (diagnostics && File.Exists(Path.Combine(AppContext.BaseDirectory, "diagnostics", "device-lost-on-attach")))
                        AndroidVulkan.SimulateDeviceLost();
#endif
                    game.AttachAndroidSurface(window, a, b, x);
                    Log($"ANDROID_ATTACH {a}x{b} frames={game.Frames} audio={game.SoundFrames}");
                    break;
                case Event.Resize:
                    game.Resize(a, b, x);
                    Log($"ANDROID_RESIZE {a}x{b} density={x}");
                    break;
                case Event.Touch:
                    var kind = b switch
                    {
                        0 => PointerEventKind.Down, 1 => PointerEventKind.Move, 2 => PointerEventKind.Up,
                        3 => PointerEventKind.CancelAll, _ => throw new ArgumentOutOfRangeException(nameof(b))
                    };
                    pointers.Add(new(++sequence, new(InputSource.Touch, "touch0", a), kind, new(x, y)));
                    break;
                case Event.Frame:
#if ENGINE_ANDROID_DIAGNOSTICS
                    if (diagnostics && game.Frames == 30 && File.Exists(Path.Combine(AppContext.BaseDirectory, "diagnostics", "capture")))
                    {
                        var (width, height) = game.RenderSize;
                        byte[] pixels = game.Capture();
                        string Sample(int px, int py) => Convert.ToHexString(pixels.AsSpan((py * width + px) * 4, 4));
                        Log($"ANDROID_CAPTURE {width}x{height} center={Sample(width / 2, height / 2)} bottom={Sample(width / 2, 3 * height / 4)}");
                    }
                    else
#endif
                    game.Frame(pointers, lastFrame == 0 ? 0 : (timeNs - lastFrame) * 1e-9);
                    lastFrame = timeNs;
                    pointers.Clear();
#if ENGINE_ANDROID_DIAGNOSTICS
                    if (diagnostics && (game.Frames is 1 or 60 || game.Frames % 600 == 0))
                        Log($"ANDROID_FRAME frames={game.Frames} draws={game.Draws} audio={game.SoundFrames} errors={game.Errors} heap={GC.GetTotalMemory(false)}");
#endif
                    break;
                case Event.Suspend:
                    pointers.Clear();
                    game.Suspend(); // CancelAll, blur, flush storage and drain GPU.
                    lastFrame = 0;
                    Log("ANDROID_SUSPEND");
                    break;
                case Event.Resume:
                    game.Resume();
                    Log("ANDROID_RESUME");
                    break;
                case Event.Sound:
                    game.SoundAllowed(a != 0);
                    Log($"ANDROID_AUDIO allowed={a != 0}");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(op));
            }
            return 0;
        }
        catch (Exception e)
        {
            try { Error($"ANDROID_{op}: {e}"); } catch { }
            return AndroidVulkan.IsDeviceLost(e) ? 2 : -1;
        }
    }

    private static void AcquireWindow(nint env, nint surface)
    {
        if (window != 0) throw new InvalidOperationException("ANDROID_WINDOW_ATTACHED");
        window = android_window(env, surface);
        if (window == 0) throw new InvalidOperationException("ANDROID_WINDOW");
    }

    private static void ReleaseWindow()
    {
        if (window != 0) android_release(window);
        window = 0;
    }

    private static void Stop()
    {
        try { page?.Dispose(); }
        finally
        {
            page = null;
            pointers.Clear();
            lastFrame = sequence = 0;
            ReleaseWindow();
        }
        Log("ANDROID_STOP released");
    }

    private static string ReadPath(nint env, nint path)
    {
        byte* bytes = stackalloc byte[4096];
        if (android_path(env, path, bytes, 4096) != 0) throw new InvalidOperationException("ANDROID_PATH");
        string result = Marshal.PtrToStringUTF8((nint)bytes)!;
        if (!Path.IsPathFullyQualified(result)) throw new InvalidOperationException("ANDROID_PATH_ROOT");
        return result;
    }

    private sealed class LogWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
        public override void WriteLine(string? value) { if (value != null) Log(value); }
        public override void Write(string? value) { if (value != null) Log(value); }
    }

    private static void Log(string message)
    {
        fixed (byte* bytes = Encoding.UTF8.GetBytes(message + "\0")) android_log(bytes);
    }

    private static void Error(string message)
    {
        fixed (byte* bytes = Encoding.UTF8.GetBytes(message + "\0")) android_error(bytes);
    }

    [DllImport("__Internal")] private static extern int android_init(nint env, nint clazz);
    [DllImport("__Internal")] private static extern nint android_window(nint env, nint surface);
    [DllImport("__Internal")] private static extern void android_release(nint window);
    [DllImport("__Internal")] private static extern int android_path(nint env, nint path, byte* utf8, int capacity);
    [DllImport("__Internal")] private static extern void android_log(byte* message);
    [DllImport("__Internal")] private static extern void android_error(byte* message);
}
