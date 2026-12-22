using System.Diagnostics;
using System.Numerics;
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

/// <summary>--self-test: plays the whole game on the device with made-up fingers, on a save of its own.</summary>
internal sealed class TrailCheck : TrailPhone
{
    protected override string SaveName => "trail-check.save";
    private static string Output => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private readonly List<double> frameTime = [], interval = [];
    private int frame, phase, wait, target, fullWidth;
    private string? shot;
    private long playedBefore, imagesBefore, tickBefore;
    private bool dashing, held;
    private Vector2 thumb;
    private long stopwatch;

    public override void Start()
    {
        foreach (string old in Directory.Exists(Output) ? Directory.GetFiles(Output) : []) File.Delete(old);
        Directory.CreateDirectory(Output);
        // GPU time of each pass at the size of the screen, before the game owns the display.
        using (var renderer = DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(IosGameHost.BundleDirectory, "trail.dpv"))).CreateGpuPresentationRenderer(RenderSize.Width, RenderSize.Height))
        {
            var input = new TrailScene(Game.State, new string('0', 64)).Bind(Game.Capture(), TrailLook.Day, Game.World.Save(), aspect: (float)Screen.Width / Screen.Height).ToForwardFrameInput();
            var image = renderer.CapturePipeline(input); for (int n = 0; n < 8; n++) image = renderer.CapturePipeline(input);
            Print($"image {RenderSize.Width}x{RenderSize.Height} color {Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(image.ColorRgba))[..12]} gpu {image.PassTimings.Sum(p => p.GpuMilliseconds):F2} ms: " + string.Join(", ", image.PassTimings.Where(p => p.GpuMilliseconds > .05).Select(p => $"{p.PassId} {p.GpuMilliseconds:F2}")));
        }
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
        if (phase == 9 && seconds > 0) { frameTime.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds); interval.Add(seconds * 1000); }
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
                shot = "narrow"; IosGameHost.InjectSize(null, null); wait = 20; phase = 5; break;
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
                Vector2[] round = [new(2900, -2600), new(2900, 700), new(-2900, 700), new(-2900, -2600)];
                if (Steer(round[target % 4])) target++;
                if (interval.Count < 300) break;
                Release(); frameTime.Sort(); interval.Sort();
                Print($"plain play: image interval median {interval[150]:F2} p95 {interval[285]:F2} max {interval[^1]:F2} ms, main thread median {frameTime[150]:F2} p95 {frameTime[285]:F2} max {frameTime[^1]:F2} ms, late images {interval.Count(i => i > 20)}, heat {NSProcessInfo.ProcessInfo.ThermalState}");
                Print("PASS"); phase++; break;
            case 11: // after a real trip to the background
                Print($"back: {Presenter.Observation().PresentCount - imagesBefore} new images, {Audio!.Observation().PlayedFrames - playedBefore} new frames of sound, paused {Audio.Observation().Paused}, same game {Game.World.Tick >= tickBefore && Game.World.Tick < tickBefore + 60}"); phase = 10; break;
        }
    }
    /// <summary>Drags the left thumb toward a point of the floor, with the dash button held for the long ways. True on arrival.</summary>
    private bool Steer(Vector2 goal)
    {
        var way = goal - Player; if (way.Length() < 260) return true;
        var origin = new Vector2(Screen.Width * .2f, Screen.Height * .6f);
        if (!held) { thumb = origin; IosGameHost.InjectTouch(1, PointerEventKind.Down, origin); held = true; }
        if (phase is 5 or 9 && !dashing) { IosGameHost.InjectTouch(2, PointerEventKind.Down, Center(DashButton)); dashing = true; }
        // The game steers in eight directions of the floor: first the axis that is still far.
        var axis = new Vector2(MathF.Abs(way.X) > 130 ? MathF.Sign(way.X) : 0, MathF.Abs(way.Y) > 130 ? MathF.Sign(way.Y) : 0);
        var next = origin + ToScreen(Vector2.Normalize(axis)) * 40 * Screen.Scale;
        if (next != thumb) IosGameHost.InjectTouch(1, PointerEventKind.Move, thumb = next);
        return false;
    }
    // The notification iOS sends for a phone call; a real call cannot be made from here.
    private static void Interrupt(int began) => NSNotificationCenter.DefaultCenter.PostNotificationName(AVAudioSession.InterruptionNotification, null,
        NSDictionary.FromObjectAndKey(NSNumber.FromUInt64((ulong)began), new NSString("AVAudioSessionInterruptionTypeKey")));

    protected override void Present(ForwardFrameInput input)
    {
        Presenter.Present(input, shot is not null);
        if (shot is null) return;
        var (width, height) = Renderer.OutputExtent; Png.Write(Path.Combine(Output, shot + ".png"), Presenter.CaptureDiagnosticRgba(), width, height); shot = null;
    }
    public override void Suspend()
    {
        base.Suspend(); if (phase < 10) return;
        (imagesBefore, playedBefore, tickBefore) = ((long)Presenter.Observation().PresentCount, Audio!.Observation().PlayedFrames, Game.World.Tick);
        Print($"suspended, sound paused {Audio.Observation().Paused}");
    }
    public override void Resume() { if (phase < 10) return; Print("resumed"); phase = 11; wait = 30; }
}
