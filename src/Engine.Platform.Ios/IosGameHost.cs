using System.Numerics;
using AVFoundation;
using CoreAnimation;
using CoreGraphics;
using Engine.Gameplay;
using Foundation;
using ObjCRuntime;
using UIKit;

namespace Engine.Platform.Ios;

/// <summary>Runs an <see cref="IosGame"/>. Info.plist names EngineSceneDelegate as the UISceneDelegateClassName.</summary>
public static class IosGameHost
{
    internal static Func<IosGame> Create = null!;
    internal static EngineSceneDelegate? Active;

    /// <summary>The whole Main of a game: <c>IosGameHost.Run(args, () => new MyGame());</c></summary>
    public static void Run(string[] args, Func<IosGame> create)
    {
        ArgumentNullException.ThrowIfNull(create); Create = create;
        UIApplication.Main(args, null, typeof(EngineApp));
    }

    /// <summary>Read-only files of the app.</summary>
    public static string BundleDirectory => NSBundle.MainBundle.BundlePath;
    /// <summary>For saves: kept across updates and in the owner's backup.</summary>
    public static string SaveDirectory => Make(NSSearchPathDirectory.ApplicationSupportDirectory);
    /// <summary>For files that can be made again. The system empties it when storage runs low.</summary>
    public static string CacheDirectory => Make(NSSearchPathDirectory.CachesDirectory);
    private static string Make(NSSearchPathDirectory directory)
    { string path = NSSearchPath.GetDirectories(directory, NSSearchPathDomain.User)[0]; Directory.CreateDirectory(path); return path; }

    /// <summary>Replace a save completely or not at all: a crash or a full disk keeps the old file.</summary>
    public static void WriteSave(string name, ReadOnlySpan<byte> bytes)
    {
        string path = Path.Combine(SaveDirectory, name), temporary = path + ".new";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write)) { file.Write(bytes); file.Flush(true); }
        File.Move(temporary, path, true);
    }

    /// <summary>Covers the game with a page of text, such as the licenses, until the player closes it. The game pauses meanwhile,
    /// with the same calls as for a trip to the background.</summary>
    public static void ShowText(string title, string text, string close) => Active?.ShowText(title, text, close);

    /// <summary>Checks only: a finger without a hand. Positions are pixels; the sample joins the next frame like a real touch.</summary>
    public static void InjectTouch(int finger, PointerEventKind kind, Vector2 position) => Active?.Touch(100 + finger, kind, position);
    /// <summary>Checks only: give the game view another size in pixels, or the whole screen again.</summary>
    public static void InjectSize(int? width, int? height) => Active?.Resize(width, height);
}

[Register("EngineApp")]
internal sealed class EngineApp : UIApplicationDelegate
{
}

/// <summary>A view whose own layer is the CAMetalLayer the presenter draws to, and which reports every finger.</summary>
[Register("EngineGameView")]
internal sealed class EngineGameView : UIView
{
    private readonly List<(UITouch Touch, int Finger)> fingers = [];
    internal EngineSceneDelegate Owner = null!;
    public EngineGameView() { MultipleTouchEnabled = true; BackgroundColor = UIColor.Black; }
    [Export("layerClass")] public static Class LayerClass() => new(typeof(CAMetalLayer));
    public override void TouchesBegan(NSSet touches, UIEvent? evt) => Report(touches, PointerEventKind.Down);
    public override void TouchesMoved(NSSet touches, UIEvent? evt) => Report(touches, PointerEventKind.Move);
    public override void TouchesEnded(NSSet touches, UIEvent? evt) => Report(touches, PointerEventKind.Up);
    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => Report(touches, PointerEventKind.Cancel);
    private void Report(NSSet touches, PointerEventKind kind)
    {
        foreach (UITouch touch in touches.ToArray<UITouch>())
        {
            int at = fingers.FindIndex(f => f.Touch.Handle == touch.Handle);
            if (at < 0)
            {
                if (kind != PointerEventKind.Down) continue; // already cancelled by a pause
                int free = 0; while (fingers.Any(f => f.Finger == free)) free++;
                at = fingers.Count; fingers.Add((touch, free));
            }
            var point = touch.LocationInView(this);
            Owner.Touch(fingers[at].Finger, kind, new((float)(point.X * ContentScaleFactor), (float)(point.Y * ContentScaleFactor)));
            if (kind is PointerEventKind.Up or PointerEventKind.Cancel) fingers.RemoveAt(at);
        }
    }
    internal void Forget() => fingers.Clear();
}

[Register("EngineGameController")]
internal sealed class EngineGameController : UIViewController
{
    public override bool PrefersStatusBarHidden() => true;
    public override bool PrefersHomeIndicatorAutoHidden => true;
    // The first swipe from an edge belongs to the game; a second one leaves it.
    public override UIRectEdge PreferredScreenEdgesDeferringSystemGestures => UIRectEdge.All;
}

/// <summary>A page of text over the game.</summary>
[Register("EngineTextController")]
internal sealed class EngineTextController(string title, string text, string close, Action closed) : UIViewController
{
    public override bool PrefersStatusBarHidden() => true;
    public override void ViewDidLoad()
    {
        base.ViewDidLoad(); View!.BackgroundColor = UIColor.SystemBackground;
        var heading = new UILabel { Text = title, Font = UIFont.PreferredHeadline, AdjustsFontForContentSizeCategory = true };
        var button = new UIButton(UIButtonType.System); button.SetTitle(close, UIControlState.Normal);
        button.TitleLabel!.Font = UIFont.PreferredHeadline; button.TitleLabel.AdjustsFontForContentSizeCategory = true;
        button.TouchUpInside += (_, _) => { button.Enabled = false; DismissViewController(true, closed); };
        var body = new UITextView { Text = text, Editable = false, Font = UIFont.PreferredFootnote, AdjustsFontForContentSizeCategory = true, AlwaysBounceVertical = true };
        foreach (var part in new UIView[] { heading, button, body }) { part.TranslatesAutoresizingMaskIntoConstraints = false; View.AddSubview(part); }
        var area = View.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints([
            heading.LeadingAnchor.ConstraintEqualTo(area.LeadingAnchor, 16), heading.CenterYAnchor.ConstraintEqualTo(button.CenterYAnchor),
            button.TrailingAnchor.ConstraintEqualTo(area.TrailingAnchor, -16), button.TopAnchor.ConstraintEqualTo(area.TopAnchor, 8), button.HeightAnchor.ConstraintGreaterThanOrEqualTo(44), button.WidthAnchor.ConstraintGreaterThanOrEqualTo(44),
            body.TopAnchor.ConstraintEqualTo(button.BottomAnchor, 4), body.BottomAnchor.ConstraintEqualTo(area.BottomAnchor),
            body.LeadingAnchor.ConstraintEqualTo(area.LeadingAnchor, 12), body.TrailingAnchor.ConstraintEqualTo(area.TrailingAnchor, -12)]);
    }
}

/// <summary>One window: frames, touches, pauses and the sound session.</summary>
[Register("EngineSceneDelegate")]
internal sealed class EngineSceneDelegate : UIWindowSceneDelegate
{
    private readonly List<PointerSample> pointers = [];
    private readonly List<NSObject> observers = [];
    private EngineGameView view = null!;
    private CADisplayLink? link;
    private IosGame? game;
    private bool foreground, covered, active, interrupted, failed;
    private double last;
    private long sequence;
    private int? forcedWidth, forcedHeight;
    public override UIWindow? Window { get; set; }

    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        var windowScene = (UIWindowScene)scene;
        view = new EngineGameView { Owner = this, ContentScaleFactor = windowScene.Screen.NativeScale };
        var root = new UIView { BackgroundColor = UIColor.Black }; root.AddSubview(view);
        Window = new UIWindow(windowScene) { RootViewController = new EngineGameController { View = root } };
        Window.MakeKeyAndVisible(); IosGameHost.Active = this;
        var center = NSNotificationCenter.DefaultCenter;
        observers.Add(center.AddObserver(AVAudioSession.InterruptionNotification, Interruption));
        observers.Add(center.AddObserver(UIApplication.DidReceiveMemoryWarningNotification, _ => Guard(() => game?.MemoryLow())));
        observers.Add(center.AddObserver(AVAudioSession.MediaServicesWereResetNotification, _ => Guard(() => { interrupted = false; Session(); game?.AudioLost(); Sound(); })));
        // The first frame starts the game, after the launch: a renderer built inside it would count against the launch limit.
        link = CADisplayLink.Create(() => Guard(Frame)); link.Paused = true;
        link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
    }

    public override void DidBecomeActive(UIScene scene) { EndGrace(); foreground = true; Activate(); }
    public override void WillResignActive(UIScene scene) { Grace(); foreground = false; Deactivate(); }
    // iOS ends an app that still holds a file lock when it is put to sleep (0xDEAD10CC): two seconds for what is being written, such as the
    // system's own store of compiled shaders.
    public override void DidEnterBackground(UIScene scene)
    {
        nint mine = grace; CoreFoundation.DispatchQueue.MainQueue.DispatchAfter(new CoreFoundation.DispatchTime(CoreFoundation.DispatchTime.Now, TimeSpan.FromSeconds(2)), () => { if (grace == mine) EndGrace(); });
    }
    private nint grace = UIApplication.BackgroundTaskInvalid;
    private void Grace() { EndGrace(); grace = UIApplication.SharedApplication.BeginBackgroundTask("finish writing", EndGrace); }
    private void EndGrace() { nint old = grace; grace = UIApplication.BackgroundTaskInvalid; if (old != UIApplication.BackgroundTaskInvalid) UIApplication.SharedApplication.EndBackgroundTask(old); }
    // Later, not inside the frame that asked for it: the pause finishes the GPU work of that frame.
    internal void ShowText(string title, string text, string close) => UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
    {
        if (covered || failed || Window?.RootViewController is not { } root) return;
        covered = true; Deactivate();
        root.PresentViewController(new EngineTextController(title, text, close, () => { covered = false; Activate(); }) { ModalPresentationStyle = UIModalPresentationStyle.FullScreen }, true, null);
    });
    private void Activate() => Guard(() =>
    {
        if (!foreground || covered) return;
        active = true; last = 0; interrupted = false; // iOS does not promise the end of an interruption to a paused app
        if (game is not null) { Session(); Sound(); game.Resume(); }
        if (link is not null) link.Paused = failed;
    });
    private void Deactivate()
    {
        if (!active) return;
        active = false; if (link is not null) link.Paused = true;
        Clean(() => { view.Forget(); pointers.Clear(); Add(new(InputSource.Touch, "touch0"), PointerEventKind.CancelAll, Vector2.Zero); });
        Clean(Sound); Clean(() => game?.Suspend());
    }
    public override void DidDisconnect(UIScene scene)
    {
        link?.Invalidate(); link = null; foreach (var observer in observers) NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        if (IosGameHost.Active == this) IosGameHost.Active = null;
        Clean(() => { var old = game; game = null; old?.Stop(); });
    }

    internal void Touch(int finger, PointerEventKind kind, Vector2 position)
        => Add(new(InputSource.Touch, "touch" + finger.ToString(System.Globalization.CultureInfo.InvariantCulture), finger), kind, position);
    private void Add(PointerKey key, PointerEventKind kind, Vector2 position)
    { if (game is not null) pointers.Add(new(++sequence, key, kind, position, PointerButton.Primary, game.Screen.Width, game.Screen.Height)); }
    internal void Resize(int? width, int? height) { forcedWidth = width; forcedHeight = height; }

    private IosScreen Measure()
    {
        nfloat scale = view.ContentScaleFactor; var whole = view.Superview!.Bounds;
        var bounds = new CGRect(0, 0, forcedWidth is { } w ? w / scale : whole.Width, forcedHeight is { } h ? h / scale : whole.Height);
        if (view.Frame != bounds) { view.Frame = bounds; view.LayoutIfNeeded(); }
        var inset = view.SafeAreaInsets; int Pixels(nfloat points) => (int)Math.Round(points * scale);
        return new((nint)view.Layer.Handle, Pixels(bounds.Width), Pixels(bounds.Height), (float)scale,
            new(Pixels(inset.Left), Pixels(inset.Top), Pixels(inset.Right), Pixels(inset.Bottom)));
    }

    private void Frame()
    {
        if (!active || link is null) return;
        var screen = Measure();
        if (game is null)
        {
            game = IosGameHost.Create(); game.Screen = screen;
            float rate = game.FrameRate; link.PreferredFrameRateRange = CAFrameRateRange.Create(rate, rate, rate);
            Session(); game.Start(); Sound(); last = 0; return;
        }
        if (screen != game.Screen) { game.Screen = screen; game.Resized(); }
        double now = link.TargetTimestamp, seconds = last == 0 ? 0 : now - last; last = now;
        var samples = pointers.ToArray(); pointers.Clear();
        game.Frame(samples, seconds);
    }

    private static void Session()
    {
        // The iPhone's silent switch mutes the game, and the owner's music stops for it: what iOS games usually do.
        var session = AVAudioSession.SharedInstance();
        NSError? error = session.SetCategory(AVAudioSessionCategory.SoloAmbient) ?? (session.SetActive(true, out var inactive) ? null : inactive);
        if (error is not null) Console.WriteLine("IOS_AUDIO_SESSION " + error.LocalizedDescription);
    }
    private void Interruption(NSNotification notification) => Guard(() =>
    {
        var kind = (notification.UserInfo?[new NSString("AVAudioSessionInterruptionTypeKey")] as NSNumber)?.UInt64Value;
        interrupted = kind == 1; if (!interrupted && active) Session();
        Sound();
    });
    private void Sound()
    {
        game?.SoundAllowed(active && !interrupted);
        if (game?.Audio is not { } audio) return;
        // A call can still own the sound; the next activation or the end of the interruption tries again.
        try { if (active && !interrupted) audio.Resume(); else audio.Pause(); }
        catch (Engine.Platform.Windows.AudioOutputException error) { Console.WriteLine("IOS_AUDIO " + error.Message); }
    }

    private void Guard(Action action)
    {
        if (failed) return;
        try { action(); }
        catch (Exception error) { Fail(error); }
    }
    // Pausing and ending also run after a failure: the sound stops, the GPU work is finished, saves are written.
    private void Clean(Action action)
    {
        try { action(); }
        catch (Exception error) { if (failed) Console.WriteLine("IOS_GAME_CLEAN_UP " + error); else Fail(error); }
    }
    private void Fail(Exception error)
    {
        failed = true; if (link is not null) link.Paused = true;
        Console.WriteLine("IOS_GAME_FAILED " + error);
        var label = new UILabel(view.Superview!.Bounds) { Text = "ゲームを続けられません。アプリを開き直してください。\n" + error.Message, Lines = 0, TextAlignment = UITextAlignment.Center, TextColor = UIColor.White, BackgroundColor = UIColor.Black };
        view.Superview.AddSubview(label);
        if (!active) return;
        active = false; Clean(Sound); Clean(() => game?.Suspend());
    }
}
