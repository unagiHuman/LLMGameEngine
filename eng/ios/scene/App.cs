using System.Diagnostics;
using System.Runtime.InteropServices;
using CoreAnimation;
using Engine.Rendering.Vulkan;
using Foundation;
using ObjCRuntime;
using Samples.Scene;
using UIKit;

namespace IosScene;

internal static class App
{
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(SceneApp));
}

[Register("SceneApp")]
internal sealed class SceneApp : UIApplicationDelegate
{
}

/// <summary>A view whose own layer is the CAMetalLayer the Vulkan presenter draws to.</summary>
[Register("MetalView")]
internal sealed class MetalView : UIView
{
    [Export("layerClass")]
    public static Class LayerClass() => new(typeof(CAMetalLayer));
}

[Register("SceneDelegate")]
internal sealed class SceneDelegate : UIWindowSceneDelegate
{
    private const int Warm = 60, Measured = 480;
    private static bool started;
    private MetalView? view;
    private CADisplayLink? link;
    private SceneRun.Scene? scene;
    private ForwardRenderer? renderer;
    private ForwardWindowPresenter? presenter;
    private readonly List<double> build = [], present = [], interval = [], mainCpu = [], processCpu = [];
    private static readonly int[] Loads = [0, 240, 960];
    private int frame, load;
    private double lastTime;
    private float aspect;
    private double attachMs, firstMs;
    private long peakFootprint;
    public override UIWindow? Window { get; set; }
    private static string Output => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public override void WillConnect(UIScene uiScene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        view = new MetalView { BackgroundColor = UIColor.Black, ContentScaleFactor = ((UIWindowScene)uiScene).Screen.NativeScale };
        Window = new UIWindow((UIWindowScene)uiScene) { RootViewController = new UIViewController { View = view } };
        Window.MakeKeyAndVisible();
        if (started) return;
        started = true;
        UIApplication.SharedApplication.IdleTimerDisabled = true;
        // Leave the launch first; a renderer built inside it would count against the launch time limit.
        NSTimer.CreateScheduledTimer(0.5, _ => Guard(Start));
    }

    // Metal work is refused in the background, so the loop stops before the app gets there.
    public override void WillResignActive(UIScene uiScene) { if (link is not null) link.Paused = true; }
    public override void DidBecomeActive(UIScene uiScene) { if (link is not null) { lastTime = 0; link.Paused = false; } }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) { link?.Invalidate(); link = null; Console.WriteLine("PROBE " + error); Console.WriteLine("PROBE FAIL"); }
    }

    private void Start()
    {
        Directory.CreateDirectory(Output);
        foreach (string old in Directory.GetFiles(Output)) File.Delete(old);
        string shaders = Path.Combine(NSBundle.MainBundle.BundlePath, "shaders");
        Console.WriteLine($"PROBE scene checks {SceneGame.SelfCheck()}");
        SceneRun.Facts(Path.Combine(NSBundle.MainBundle.BundlePath, "Frameworks/MoltenVK.framework/MoltenVK"), Path.Combine(Output, "vulkan.json"));
        Console.WriteLine("PROBE vulkan facts written");
        Console.WriteLine("PROBE " + SceneRun.Offscreen(shaders, Output));
        foreach (int boxes in Loads[1..]) Console.WriteLine("PROBE " + SceneRun.Many(shaders, Output, boxes));

        int width = (int)Math.Round(view!.Bounds.Width * view.ContentScaleFactor), height = (int)Math.Round(view.Bounds.Height * view.ContentScaleFactor);
        aspect = (float)width / height; scene = new(aspect);
        var clock = Stopwatch.StartNew();
        renderer = ForwardRenderer.CreateDefaultPresentation(SceneRun.Shaders(shaders), width, height);
        presenter = renderer.CreateWindowPresenter((nint)view.Layer.Handle);
        attachMs = clock.Elapsed.TotalMilliseconds;
        Console.WriteLine($"PROBE screen {width}x{height} path {renderer.WindowPresentPath} renderer and presenter {attachMs:F0} ms");
        link = CADisplayLink.Create(() => Guard(Draw));
        link.PreferredFrameRateRange = CAFrameRateRange.Create(60, 60, 60);
        link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
    }

    private void Draw()
    {
        frame++;
        long start = Stopwatch.GetTimestamp(); ulong thread = Native.Clock(Native.ThreadCpu), process = Native.Clock(Native.ProcessCpu);
        var input = scene!.Next();
        double built = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        bool last = frame == Warm + Measured + 1;
        presenter!.Present(input, last);
        double total = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (frame == 1) firstMs = total;
        if (frame > Warm && frame <= Warm + Measured)
        {
            build.Add(built); present.Add(total - built);
            mainCpu.Add((Native.Clock(Native.ThreadCpu) - thread) / 1e6);
            if (lastTime > 0) { interval.Add((link!.Timestamp - lastTime) * 1000); processCpu.Add((process - lastProcess) / 1e6); }
            if (frame % 60 == 0) peakFootprint = Math.Max(peakFootprint, Native.Footprint());
        }
        lastTime = link!.Timestamp; lastProcess = process;
        if (last) Finish();
    }

    private ulong lastProcess;

    private void Finish()
    {
        byte[] rgba = presenter!.CaptureDiagnosticRgba();
        var shown = presenter.Observation();
        Png.Write(Path.Combine(Output, $"present-{Loads[load]}.png"), rgba, (int)shown.Width, (int)shown.Height);
        // What UIKit composes for the screen, not only what the renderer produced.
        var image = new UIGraphicsImageRenderer(view!.Bounds.Size).CreateImage(_ => view.DrawViewHierarchy(view.Bounds, false));
        image.AsPNG()!.Save(NSUrl.FromFilename(Path.Combine(Output, $"screen-{Loads[load]}.png")), true);
        SceneRun.WriteJson(Path.Combine(Output, $"present-{Loads[load]}.json"), json =>
        {
            json.WriteString("device", UIDevice.CurrentDevice.SystemName + " " + UIDevice.CurrentDevice.SystemVersion);
            json.WriteNumber("width", shown.Width); json.WriteNumber("height", shown.Height); json.WriteNumber("presents", shown.PresentCount); json.WriteString("presentMode", shown.PresentMode);
            json.WriteNumber("createMs", attachMs); json.WriteNumber("firstFrameMs", firstMs); json.WriteNumber("footprintMiB", peakFootprint / 1048576.0);
            json.WriteString("thermalState", NSProcessInfo.ProcessInfo.ThermalState.ToString());
            json.WriteNumber("rendererAllocationMiB", renderer!.Resources().AllocationBytes / 1048576.0);
            foreach (var (name, values) in new[] { ("buildMs", build), ("presentMs", present), ("intervalMs", interval), ("mainThreadCpuMs", mainCpu), ("processCpuMs", processCpu) })
            {
                values.Sort(); json.WriteStartObject(name);
                json.WriteNumber("median", values[values.Count / 2]); json.WriteNumber("p95", values[(int)(values.Count * .95)]); json.WriteNumber("max", values[^1]); json.WriteEndObject();
            }
        });
        Console.WriteLine($"PROBE boxes {Loads[load]} presented {shown.PresentCount} frames, interval median {interval[interval.Count / 2]:F2} p95 {interval[(int)(interval.Count * .95)]:F2} ms, build {build[build.Count / 2]:F2} ms, present {present[present.Count / 2]:F2} ms, main thread CPU {mainCpu[mainCpu.Count / 2]:F2} ms, process CPU {processCpu[processCpu.Count / 2]:F2} ms, footprint {peakFootprint / 1048576} MiB, first frame {firstMs:F0} ms");
        if (load + 1 == Loads.Length) { Console.WriteLine("PROBE PASS"); return; } // the last scene keeps turning until the app is closed
        scene!.Dispose(); scene = new(aspect, Loads[++load]); frame = 0; lastTime = 0; peakFootprint = 0;
        foreach (var values in new[] { build, present, interval, mainCpu, processCpu }) values.Clear();
    }
}

internal static unsafe partial class Native
{
    internal const int ProcessCpu = 12, ThreadCpu = 16;
    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "clock_gettime_nsec_np")] internal static partial ulong Clock(int id);
    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "task_info")] private static partial int TaskInfo(uint task, int flavor, void* info, uint* count);
    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "task_self_trap")] private static partial uint Self();

    /// <summary>phys_footprint of TASK_VM_INFO: the memory iOS counts against the app.</summary>
    internal static long Footprint()
    {
        byte* info = stackalloc byte[512]; uint count = 93;
        return TaskInfo(Self(), 22, info, &count) == 0 ? *(long*)(info + 144) : 0;
    }
}
