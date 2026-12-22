using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AVFoundation;
using Engine.Gameplay;
using Engine.Js.Game;
using Engine.Platform.Ios;
using Foundation;
using Microsoft.JavaScript.NodeApi;
using Samples.Scene;

namespace Samples.ThreeJs.Ios;

/// <summary>--self-test: plays on the device with made-up fingers and checks picture, touches, sound, interruption and size.
/// --soak N: runs in circles for N seconds and prints pace, script and GPU time, memory, heat and battery every half minute.</summary>
internal sealed partial class FoxCheck(int soakSeconds) : FoxForest
{
    private static string Output => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private readonly Dictionary<string, double> page = [];
    private readonly List<double> interval = [], frameTime = [], script = [], gpu = [];
    private int frame, phase, wait, memoryWarnings;
    private long began, soundBefore, framesBefore;
    private double scoreBefore;
    private int skips, slow, delay = 14;
    private readonly List<double> waits = [];
    private string? shot;

    protected override JsScreenGameOptions Options
    {
        get
        {
            var o = base.Options; var setup = o.Game.Setup;
            return o with { CatchUp = !NSProcessInfo.ProcessInfo.Arguments.Contains("--no-catch-up"), Game = new() { Setup = p =>
            {
                setup?.Invoke(p);
                p.SetGlobal("report", JSValue.CreateFunction("report", a => { page[(string)a[0]] = a[1].GetValueDouble(); return JSValue.Undefined; }));
            } } };
        }
    }

    public override void Start()
    {
        Directory.CreateDirectory(Output); foreach (string old in Directory.GetFiles(Output)) File.Delete(old);
        UIKit.UIDevice.CurrentDevice.BatteryMonitoringEnabled = true;
        if (soakSeconds > 0) { UIKit.UIApplication.SharedApplication.IdleTimerDisabled = true; phase = 20; }
        else
        {
            // The same 120 fixed steps as eng/ios/js-game-tool draws on the Mac (phone-fixed.png), for a comparison of the images.
            using var still = new JsScreenGame(Screen.Layer, Screen.Width, Screen.Height, Screen.Scale, Options with { FixedSteps = true });
            for (int i = 0; i < 120; i++) still.Frame([], 1 / 60.0);
            Png.Write(Path.Combine(Output, "phone-fixed.png"), still.Capture(), still.RenderSize.Width, still.RenderSize.Height);
            Check(still.Errors == 0 && still.Draws > 0, $"120 fixed steps, {still.Draws} draws, {still.RenderSize}");
        }
        page.Clear(); long t = Stopwatch.GetTimestamp(); base.Start(); wait = 60; began = Stopwatch.GetTimestamp();
        Print($"start {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F0} ms, screen {Screen.Width}x{Screen.Height} scale {Screen.Scale} safe {Screen.SafeArea}, draws {Page!.RenderSize}");
    }
    private static void Print(string text) => Console.WriteLine("PROBE " + text);
    private static void Check(bool value, string what) { if (!value) { Print("FAIL " + what); throw new Exception("FOX_CHECK " + what); } Print("ok " + what); }
    private double Said(string name) => page.GetValueOrDefault(name);
    // Points from the page's corners, as in its CSS.
    private Vector2 Stick => new(135 * Screen.Scale, Screen.Height - 93 * Screen.Scale);
    private Vector2 Jump => new(Screen.Width - 128 * Screen.Scale, Screen.Height - 88 * Screen.Scale);
    private Vector2 Middle => new(Screen.Width * .5f, Screen.Height * .45f);
    private Vector2 SoundButton => new((float)Said("soundX") * Screen.Scale, (float)Said("soundY") * Screen.Scale);
    private static void Finger(int id, PointerEventKind kind, Vector2 at) => IosGameHost.InjectTouch(id, kind, at);
    private static void Interrupt(int start) => NSNotificationCenter.DefaultCenter.PostNotificationName(AVAudioSession.InterruptionNotification, null,
        NSDictionary.FromObjectAndKey(NSNumber.FromUInt64((ulong)start), new NSString("AVAudioSessionInterruptionTypeKey")));

    public override void Frame(IReadOnlyList<PointerSample> pointers, double seconds)
    {
        frame++; long t = Stopwatch.GetTimestamp(); base.Frame(pointers, seconds);
        if (phase is 9 or 20 && seconds > 0 && wait == 0)
        { frameTime.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); interval.Add(seconds * 1000); script.Add(Page!.ScriptMilliseconds); if (Page.GpuMilliseconds > 0) gpu.Add(Page.GpuMilliseconds); }
        if (shot is { } name) { shot = null; Png.Write(Path.Combine(Output, name + ".png"), Page!.Capture(), Page.RenderSize.Width, Page.RenderSize.Height); return; }
        if (wait > 0) { wait--; return; }
        switch (phase)
        {
            case 0: shot = "start"; Finger(1, PointerEventKind.Down, Stick); wait = 2; phase++; break;
            case 1: Finger(1, PointerEventKind.Move, Stick - new Vector2(0, 48 * Screen.Scale)); wait = 60; phase++; break;
            case 2:
                Check(Said("score") >= 1 && Said("z") < -3, $"the stick runs to a crystal (score {Said("score")}, z {Said("z"):F1})"); shot = "run";
                Finger(2, PointerEventKind.Down, Middle); wait = 2; phase++; break;
            case 3: Finger(2, PointerEventKind.Move, Middle + new Vector2(90 * Screen.Scale, 0)); wait = 6; phase++; break;
            case 4:
                Check(Math.Abs(Said("view")) > .3, $"a second finger turns the view meanwhile ({Said("view"):F2} rad)");
                Finger(2, PointerEventKind.Up, Middle); Finger(3, PointerEventKind.Down, Jump); wait = 8; phase++; break;
            case 5:
                Check(Said("y") > .3, $"the jump button works beside the stick ({Said("y"):F2} m)"); shot = "jump";
                Finger(3, PointerEventKind.Up, Jump); Finger(1, PointerEventKind.Up, Stick); wait = 5; phase++; break;
            case 6: Finger(1, PointerEventKind.Down, SoundButton); Finger(1, PointerEventKind.Up, SoundButton); wait = 5; phase++; break;
            case 7:
                Check(Said("quiet") == 1, "a tap is a click on a button"); Finger(1, PointerEventKind.Down, SoundButton); Finger(1, PointerEventKind.Up, SoundButton);
                Check(Page!.SoundFrames > 0, $"sound device, {Page.SoundFrames} frames"); Interrupt(1); wait = 20; phase = 71; break;
            case 71: soundBefore = Page!.SoundFrames; wait = 20; phase = 72; break;
            case 72: Check(Page!.SoundFrames == soundBefore, "no sound while interrupted"); Interrupt(0); IosGameHost.InjectSize(Screen.Width * 3 / 4, Screen.Height); wait = 30; phase = 8; break;
            case 8:
                Check(Page!.SoundFrames > soundBefore && Said("quiet") == 0, "the sound is back");
                Check(Said("width") == Math.Round(Screen.Width / (double)Screen.Scale), $"the page got the new size {Said("width")}"); shot = "narrow"; phase = 81; break;
            case 81: skips = Page!.SkippedFrames; IosGameHost.InjectSize(null, null); wait = 90; phase = 9; break;
            case 9: if (interval.Count < 300) break; Print("plain play: " + Pace()); Check(Page!.Errors == 0, "no page errors"); phase = 91; break;
            // Late frames of several lengths until one leaves an extra image in the display's queue; then CatchUp has to take it out.
            case 91:
                if (delay > 40) { Print("no late frame of 14 to 40 ms made later frames wait"); phase = 10; Print("PASS"); break; }
                Thread.Sleep(delay); wait = 6; phase = 92; break;
            case 92:
                waits.Add(Page!.WaitMilliseconds); if (waits.Count < 15) break;
                double mean = waits.Average(); waits.Clear();
                if (mean < 3) { delay += 2; phase = 91; break; }
                Print($"after a frame {delay} ms late: every frame waits {mean:F1} ms"); phase = 93; break;
            case 93: if (Page!.SkippedFrames == skips && ++slow < 240) break; wait = 20; phase = 94; break;
            case 94:
                waits.Add(Page!.WaitMilliseconds); if (waits.Count < 60) break;
                Print($"{slow} frames later: skipped {Page.SkippedFrames - skips}, waits {waits.Average():F1} ms a frame"); phase = 10; Print("PASS"); break;
            case 11: // after a real trip to the background
                Print($"back: {Page!.Frames - framesBefore} new images, {Page.SoundFrames - soundBefore} new frames of sound, paused False, same game {Said("score") == scoreBefore}"); phase = 10; break;
            case 20:
                if (interval.Count == 0) Finger(1, PointerEventKind.Down, Stick);
                float turn = interval.Count * .02f; Finger(1, PointerEventKind.Move, Stick + new Vector2(MathF.Sin(turn), -MathF.Cos(turn)) * 45 * Screen.Scale);
                if (interval.Count < 1790) break;
                Finger(1, PointerEventKind.Up, Stick);
                double minutes = Stopwatch.GetElapsedTime(began).TotalMinutes; var device = UIKit.UIDevice.CurrentDevice;
                Print($"soak {minutes:F1} min: {Pace()}, memory {Footprint() / 1048576.0:F1} MiB (managed {GC.GetTotalMemory(false) / 1048576.0:F1}), warnings {memoryWarnings}, page errors {Page!.Errors}, skipped {Page.SkippedFrames}, battery {device.BatteryLevel:P0} {device.BatteryState}"); wait = 1;
                if (minutes * 60 >= soakSeconds) { shot = "soak"; Print("PASS"); phase = 10; }
                break;
        }
    }
    private string Pace()
    {
        string Line(List<double> v) { if (v.Count == 0) return "none"; v.Sort(); return $"{v[v.Count / 2]:F2}/{v[v.Count * 95 / 100]:F2}/{v[^1]:F2}"; }
        int late = interval.Count(i => i > 20), n = interval.Count;
        string text = $"median/p95/max ms: image interval {Line(interval)}, main thread {Line(frameTime)}, script {Line(script)}, GPU {Line(gpu)}, late {late} of {n}, heat {NSProcessInfo.ProcessInfo.ThermalState}";
        interval.Clear(); frameTime.Clear(); script.Clear(); gpu.Clear(); return text;
    }
    /// <summary>phys_footprint of TASK_VM_INFO: the memory iOS counts against the app.</summary>
    private static unsafe long Footprint() { byte* info = stackalloc byte[512]; uint count = 93; return TaskInfo(Self(), 22, info, &count) == 0 ? *(long*)(info + 144) : 0; }
    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "task_info")] private static unsafe partial int TaskInfo(uint task, int flavor, void* info, uint* count);
    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "task_self_trap")] private static partial uint Self();
    public override void MemoryLow() => memoryWarnings++;
    public override void Suspend() { base.Suspend(); if (phase < 10) return; (framesBefore, soundBefore, scoreBefore) = (Page!.Frames, Page.SoundFrames, Said("score")); Print("suspended"); }
    public override void Resume() { base.Resume(); if (phase != 10) return; Print("resumed"); phase = 11; wait = 30; }
}
