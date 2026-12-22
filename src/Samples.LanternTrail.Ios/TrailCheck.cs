using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AVFoundation;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Ios;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Foundation;
using Samples.Scene;

using PointerSample = Engine.Gameplay.PointerSample;

namespace Samples.LanternTrail.Ios;

/// <summary>--self-test: plays the whole game on the device with made-up fingers, on a save of its own.
/// --brief reports every four seconds. --one-frame waits for the GPU inside each frame, to compare.
/// --move: writes every image of slow pans (far, near), of the way from far to near and of a camera at rest.
/// --soak N: keeps playing for N seconds and prints pace, GPU time, memory, heat and battery every half minute.</summary>
internal sealed partial class TrailCheck(int soakSeconds, bool brief, bool overlap, bool move) : TrailPhone
{
    protected override string SaveName => "trail-check.save";
    private static string Output => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private readonly List<double> frameTime = [], interval = [];
    private int frame, phase, wait, target, fullWidth;
    private string? shot;
    private long playedBefore, imagesBefore, tickBefore;
    private bool dashing, held;
    private int measure, view, memoryWarnings;
    private long began, reported;
    private readonly List<double> gpu = [];
    private Vector2 thumb;
    private long stopwatch;

    public override void Start()
    {
        foreach (string old in Directory.Exists(Output) ? Directory.GetFiles(Output) : []) File.Delete(old);
        Directory.CreateDirectory(Output);
        if (soakSeconds > 0) { UIKit.UIApplication.SharedApplication.IdleTimerDisabled = true; UIKit.UIDevice.CurrentDevice.BatteryMonitoringEnabled = true; base.Start(); phase = 20; began = Stopwatch.GetTimestamp(); return; }
        if (move) { base.Start(); phase = 30; wait = 5; return; }
        // A damaged save must not stop the game or disappear.
        string path = Path.Combine(IosGameHost.SaveDirectory, SaveName); File.Delete(path + ".refused"); File.WriteAllBytes(path, new byte[100]);
        stopwatch = Stopwatch.GetTimestamp(); base.Start(); fullWidth = Screen.Width;
        Check(File.Exists(path + ".refused") && !File.Exists(path) && PlayTicks == 0, "damaged save kept aside");
        Print($"start {Stopwatch.GetElapsedTime(stopwatch).TotalMilliseconds:F0} ms, screen {Screen.Width}x{Screen.Height} scale {Screen.Scale} safe {Screen.SafeArea}");
    }
    private static void Print(string text) => Console.WriteLine("PROBE " + text);
    private static void Check(bool value, string what) { if (!value) { Print("FAIL"); throw new Exception("TRAIL_CHECK " + what); } Print("ok " + what); }
    private Vector2 Player { get { var p = Game.Capture().Get("player"); return new(p.Read(Game.State.X), p.Read(Game.State.Z)); } }
    private long Count => Game.Capture().Get("progress").Read(Game.State.Count);
    private bool Won => Game.Capture().Get("progress").Read(Game.State.Won);
    private Vector2 Center(UiWidgetHandle handle) { Layout.TryGet(handle, out var node); return new(node.Bounds.X + node.Bounds.Width / 2, node.Bounds.Y + node.Bounds.Height / 2); }
    private void Tap(UiWidgetHandle handle) { IosGameHost.InjectTouch(3, PointerEventKind.Down, Center(handle)); IosGameHost.InjectTouch(3, PointerEventKind.Up, Center(handle)); }
    private void Release()
    {
        if (held) IosGameHost.InjectTouch(1, PointerEventKind.Up, thumb); if (dashing) IosGameHost.InjectTouch(2, PointerEventKind.Up, Center(DashButton));
        held = dashing = false;
    }

    public override void Frame(IReadOnlyList<PointerSample> pointers, double seconds)
    {
        frame++; long start = Stopwatch.GetTimestamp(); base.Frame(pointers, seconds);
        if (phase is 9 or 20 && seconds > 0 && measure == 0) { frameTime.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds); interval.Add(seconds * 1000); }
        if (wait > 0) { wait--; return; }
        switch (phase)
        {
            case 0: shot = "start"; phase++; break;
            case 1: if (Steer(new(-2400, -1200))) { Release(); shot = "one-light"; wait = 2; phase++; } break;
            case 2:
                Check(Count == 1 && Player != new Vector2(0, -2500), "a finger steers to a lantern");
                Tap(MuteButton); wait = 2; phase++; break;
            case 3:
                Check(Muted, "a tap mutes"); Tap(MuteButton);
                Suspend(); var before = Game.World.Save();
                var save = TrailSave.Decode(File.ReadAllBytes(Path.Combine(IosGameHost.SaveDirectory, SaveName)))!;
                var other = new TrailGame(); other.World.Restore(save.World);
                Check(other.World.Save().SequenceEqual(before) && save.PlayTicks == PlayTicks, "the save holds the running game");
                Interrupt(1); playedBefore = -1; wait = 20; phase++; break;
            case 4:
                if (playedBefore < 0) { Check(!Muted && Audio!.Observation().Paused, "an interruption pauses the sound"); playedBefore = Audio!.Observation().PlayedFrames; wait = 20; return; }
                Check(Audio!.Observation().PlayedFrames == playedBefore, "no sound while interrupted"); Interrupt(0);
                IosGameHost.InjectSize(Screen.Width * 3 / 4, Screen.Height); target = 1; wait = 30; phase = 40; break;
            case 40:
                Check(Screen.Width == fullWidth * 3 / 4 && Renderer.OutputExtent == RenderSize && !Audio!.Observation().Paused && Audio.Observation().PlayedFrames > playedBefore, "a new window size rebuilds the display; the sound is back");
                shot = "narrow"; phase = 41; break;
            case 41: if (shot is not null) break; IosGameHost.InjectSize(null, null); wait = 20; phase = 5; break;
            case 5:
                Vector2[] route = [default, new(2400, -1200), new(0, 1600), new(0, 2500), new(0, 3600)];
                if (Steer(route[target]) || Won) target++;
                if (!Won) break;
                Release(); wait = 10; phase++; break;
            case 6:
                shot = "won"; Check(Count == 3 && BestTicks == PlayTicks && PlayTicks > 0, "the gate opens and the goal is reached with two fingers"); wait = 2; phase++; break;
            case 7:
                Tap(AgainButton); wait = 2; phase++; break;
            case 8:
                Check(!Won && Count == 0 && BestTicks > 0, "again starts a new game and keeps the best time");
                var sound = Audio!.Observation();
                Check(sound.Status == "running" && sound.Fault is null && sound.PlayedFrames > 0 && sound.Peak > 0, "sound device");
                Print($"played {sound.PlayedFrames} frames of sound, {frame} images"); target = 0; wait = 10; phase++; break;
            case 9: // five seconds of plain play, without image captures: along the edges, so that the game does not end
                Walk();
                if (interval.Count < 300) break;
                Release(); frameTime.Sort(); interval.Sort();
                Print($"plain play: image interval median {interval[150]:F2} p95 {interval[285]:F2} max {interval[^1]:F2} ms, main thread median {frameTime[150]:F2} p95 {frameTime[285]:F2} max {frameTime[^1]:F2} ms, late images {interval.Count(i => i > 20)}, heat {NSProcessInfo.ProcessInfo.ThermalState}");
                measure = 60; phase = 12; break;
            case 12: if (measure > 0) break; Print(Gpu()); phase = 13; break;
            case 13: // from the far view to the near one, on the way through the middle distances
                if (view < Views) { shot = "view-" + view; phase = 14; break; }
                phase = 10;
                Print("PASS"); break;
            case 14: view++; phase = 13; break;
            case 30: if (view == Moves.Sum(m => m.Count)) { Print($"moves {view} images"); Print("PASS"); phase = 10; break; } phase = 31; break;
            case 31: view++; phase = 30; break;
            case 20:
                Walk(); double minutes = Stopwatch.GetElapsedTime(began).TotalMinutes;
                if (interval.Count < (brief ? 230 : 1750)) break;
                if (reported == 0) { reported = 1; measure = brief ? 5 : 60; break; }
                if (measure > 0) break;
                frameTime.Sort(); interval.Sort(); int n = interval.Count; var device = UIKit.UIDevice.CurrentDevice;
                Print($"soak {minutes:F1} min: image interval median {interval[n / 2]:F2} p95 {interval[n * 95 / 100]:F2} max {interval[^1]:F2} ms, late {interval.Count(i => i > 20)} of {n}, main thread p95 {frameTime[n * 95 / 100]:F2} ms, {Gpu()}, memory {Footprint() / 1048576.0:F1} MiB (managed {GC.GetTotalMemory(false) / 1048576.0:F1}), warnings {memoryWarnings}, heat {NSProcessInfo.ProcessInfo.ThermalState}, battery {device.BatteryLevel:P0} {device.BatteryState}");
                interval.Clear(); frameTime.Clear(); reported = 0;
                if (minutes * 60 >= soakSeconds) { Release(); Print("PASS"); phase = 10; }
                break;
            case 11: // after a real trip to the background
                Print($"back: {Presenter.Observation().PresentCount - imagesBefore} new images, {Audio!.Observation().PlayedFrames - playedBefore} new frames of sound, paused {Audio.Observation().Paused}, same game {Game.World.Tick >= tickBefore && Game.World.Tick < tickBefore + 60}"); phase = 10; break;
        }
    }
    protected override float PixelsPerPoint => Array.IndexOf(NSProcessInfo.ProcessInfo.Arguments, "--pixels") is > 0 and var at ? float.Parse(NSProcessInfo.ProcessInfo.Arguments[at + 1], System.Globalization.CultureInfo.InvariantCulture) : base.PixelsPerPoint;
    private const int Views = 5;
    /// <summary>The pans move the whole orthographic image by a quarter of a pixel to the side and an eighth up or down for each image.</summary>
    private static readonly (string Name, int Count)[] Moves = [("rest", 4), ("pan-far", 33), ("pan-near", 33), ("dolly", 49)];
    private static ForwardCamera Between(ForwardCamera far, ForwardCamera near, float t) => far with
    { ViewProjection = Matrix4x4.Lerp(far.ViewProjection, near.ViewProjection, t), Eye = Vector3.Lerp(far.Eye, near.Eye, t), ViewDirection = Vector3.Normalize(Vector3.Lerp(far.ViewDirection, near.ViewDirection, t)) };
    private void PresentMove(ForwardFrameInput input)
    {
        int at = view, move = 0; while (at >= Moves[move].Count) at -= Moves[move++].Count;
        float aspect = (float)Screen.Width / Screen.Height; var (width, height) = RenderSize; string name = Moves[move].Name;
        ForwardCamera far = TrailScene.Camera(TrailLook.Day, false, aspect), near = TrailScene.Camera(TrailLook.Day, true, aspect), camera = name == "pan-near" ? near : far;
        if (name == "dolly") camera = Between(far, near, at / (Moves[move].Count - 1f));
        else if (name != "rest") camera = camera with { ViewProjection = camera.ViewProjection * Matrix4x4.CreateTranslation(.5f * at / width, .25f * at / height, 0) };
        Presenter.Present(input with { Overlay = null, Scene = input.Scene with { Camera = camera } }, true);
        Png.Write(Path.Combine(Output, $"{name}-{at:00}.png"), Presenter.CaptureDiagnosticRgba(), width, height);
    }
    /// <summary>Along the edges, so that the game does not end.</summary>
    private void Walk()
    {
        Vector2[] round = [new(2900, -2600), new(2900, 700), new(-2900, 700), new(-2900, -2600)];
        if (Steer(round[target % 4])) target++;
    }
    private string Gpu() { gpu.Sort(); string text = $"GPU per image median {gpu[gpu.Count / 2]:F2} max {gpu[^1]:F2} ms"; gpu.Clear(); return text; }
    /// <summary>phys_footprint of TASK_VM_INFO: the memory iOS counts against the app.</summary>
    private static unsafe long Footprint()
    {
        byte* info = stackalloc byte[512]; uint count = 93;
        return TaskInfo(Self(), 22, info, &count) == 0 ? *(long*)(info + 144) : 0;
    }
    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "task_info")] private static unsafe partial int TaskInfo(uint task, int flavor, void* info, uint* count);
    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "task_self_trap")] private static partial uint Self();
    public override void MemoryLow() => memoryWarnings++;
    /// <summary>Drags the left thumb toward a point of the floor, with the dash button held for the long ways. True on arrival.</summary>
    private bool Steer(Vector2 goal)
    {
        var way = goal - Player; if (way.Length() < 260) return true;
        var origin = new Vector2(Screen.Width * .2f, Screen.Height * .6f);
        if (!held) { thumb = origin; IosGameHost.InjectTouch(1, PointerEventKind.Down, origin); held = true; }
        if (phase is 5 or 9 or 20 && !dashing) { IosGameHost.InjectTouch(2, PointerEventKind.Down, Center(DashButton)); dashing = true; }
        // The game steers in eight directions of the floor: first the axis that is still far.
        var axis = new Vector2(MathF.Abs(way.X) > 130 ? MathF.Sign(way.X) : 0, MathF.Abs(way.Y) > 130 ? MathF.Sign(way.Y) : 0);
        var next = origin + ToScreen(Vector2.Normalize(axis)) * 40 * Screen.Scale;
        if (next != thumb) IosGameHost.InjectTouch(1, PointerEventKind.Move, thumb = next);
        return false;
    }
    // The notification iOS sends for a phone call; a real call cannot be made from here.
    private static void Interrupt(int began) => NSNotificationCenter.DefaultCenter.PostNotificationName(AVAudioSession.InterruptionNotification, null,
        NSDictionary.FromObjectAndKey(NSNumber.FromUInt64((ulong)began), new NSString("AVAudioSessionInterruptionTypeKey")));

    protected override void Present(RenderSceneFrame frame)
    {
        if (phase == 31) { PresentMove(frame.ToForwardFrameInput()); return; }
        if (measure == 0 && phase != 14 && shot is null && overlap) { base.Present(frame); return; }
        var input = frame.ToForwardFrameInput();
        if (measure > 0)
        {
            var timings = Presenter.PresentWithTimings(input); gpu.Add(timings.Passes.Sum(p => p.GpuMilliseconds ?? 0)); if (--measure > 0 || soakSeconds > 0 && !brief) return;
            Print("last image, GPU ms: " + string.Join(", ", timings.Passes.Select(p => $"{p.PassId} {p.GpuMilliseconds:F2}"))); return;
        }
        if (phase == 14)
        {
            ForwardCamera far = TrailScene.Camera(TrailLook.Day, false, (float)Screen.Width / Screen.Height), near = TrailScene.Camera(TrailLook.Day, true, (float)Screen.Width / Screen.Height);
            float t = view / (Views - 1f);
            input = input with { Scene = input.Scene with { Camera = Between(far, near, t) } };
        }
        Presenter.Present(input, shot is not null);
        if (shot is null) return;
        var (width, height) = Renderer.OutputExtent; var shown = Presenter.CaptureDiagnosticRgba();
        // The display draws its last passes straight into the window image; the full pipeline must give the same pixels.
        var full = Renderer.CapturePipeline(input).ColorRgba; int different = 0, worst = 0;
        for (int i = 0; i < full.Length; i++) { int d = Math.Abs(full[i] - shown[i]); if (d > 0) { different++; worst = Math.Max(worst, d); } }
        Print($"shot {shot} {width}x{height}: {different} of {full.Length} bytes differ from the full pipeline, at most by {worst}");
        Png.Write(Path.Combine(Output, shot + ".png"), shown, width, height); shot = null;
    }
    public override void Suspend()
    {
        base.Suspend(); if (phase < 10) return;
        (imagesBefore, playedBefore, tickBefore) = ((long)Presenter.Observation().PresentCount, Audio!.Observation().PlayedFrames, Game.World.Tick);
        Print($"suspended, sound paused {Audio.Observation().Paused}");
    }
    public override void Resume() { if (phase < 10) return; Print("resumed"); phase = 11; wait = 30; }
}
