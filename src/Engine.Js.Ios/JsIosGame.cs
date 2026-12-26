using Engine.Gameplay;
using Engine.Js.Game;
using Engine.Platform.Ios;

namespace Engine.Js.Ios;

/// <summary>A three.js game on an iPhone. The whole Main of an app: <c>IosGameHost.Run(args, () => new JsIosGame());</c>
/// The app carries the game as eng/ios/build-js-game-package.sh made it, in its folder "js-game".
/// Fingers arrive as pointer events (pointerType 'touch') and a tap also as click. The page gets blur before a pause and focus after it.</summary>
public class JsIosGame : IosGame
{
    /// <summary>The running game, between Start and Stop.</summary>
    protected JsScreenGame? Page { get; private set; }

    /// <summary>The packed game's folder, the pixels drawn per point and the C# hooks. Called once, in Start.</summary>
    protected virtual JsScreenGameOptions Options => new() { Folder = Path.Combine(IosGameHost.BundleDirectory, "js-game"), StorageFolder = StorageFolder };

    /// <summary>For the options of a game that makes its own: the page's localStorage, kept across updates and in the owner's backup.</summary>
    protected static string StorageFolder => Path.Combine(IosGameHost.SaveDirectory, "js-storage");

    public override void Start() => Page = new JsScreenGame(Screen.Layer, Screen.Width, Screen.Height, Screen.Scale, Options);
    public override void Frame(IReadOnlyList<PointerSample> pointers, double seconds) => Page!.Frame(pointers, seconds);
    public override void Resized() => Page!.Resize(Screen.Width, Screen.Height, Screen.Scale);
    public override void Suspend() => Page!.Suspend();
    public override void Resume() => Page!.Resume();
    public override void SoundAllowed(bool allowed) => Page?.SoundAllowed(allowed);
    public override void AudioLost() => Page!.SoundLost();
    public override void Stop() { Page?.Dispose(); Page = null; }
}
