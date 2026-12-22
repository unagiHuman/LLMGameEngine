using Engine.Gameplay;
using Engine.Platform.Windows;

namespace Engine.Platform.Ios;

/// <summary>Pixels at each edge that the camera, the rounded corners or the home bar can cover.</summary>
public readonly record struct IosSafeArea(int Left, int Top, int Right, int Bottom);

/// <summary>The screen a game draws to. Sizes and positions are pixels, as in the pointer samples.</summary>
/// <param name="Layer">The CAMetalLayer for CreateWindowPresenter. It stays the same until <see cref="IosGame.Stop"/>.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Scale">Pixels per point. A finger needs a target of about 44 points.</param>
/// <param name="SafeArea">Keep controls and text inside.</param>
public sealed record IosScreen(nint Layer, int Width, int Height, float Scale, IosSafeArea SafeArea);

/// <summary>A game on an iPhone. The host calls every method on the main thread.
/// A game can be ended by the system at any time after <see cref="Suspend"/>, without another call, so save there.</summary>
public abstract class IosGame
{
    /// <summary>The current screen; set before <see cref="Start"/>.</summary>
    public IosScreen Screen { get; internal set; } = null!;
    /// <summary>The output the host pauses while the app is not active or another app interrupts the sound. The game disposes it.</summary>
    public WindowsAudioOutput? Audio { get; protected set; }
    /// <summary>Frames per second the game asks for. More than 60 also needs CADisableMinimumFrameDurationOnPhone in Info.plist.</summary>
    public virtual int FrameRate => 60;
    /// <summary>Create the renderer, load the last save and start the sound.</summary>
    public abstract void Start();
    /// <summary>One displayed frame. Seconds are 0 for the first frame after a start or a pause.</summary>
    public abstract void Frame(IReadOnlyList<PointerSample> pointers, double seconds);
    /// <summary>The size, the scale or the safe area changed; <see cref="Screen"/> already has the new values.</summary>
    public virtual void Resized() { }
    /// <summary>The app stops being active, or <see cref="IosGameHost.ShowText"/> covers the game: finish GPU work, which iOS refuses in the background, and save.</summary>
    public virtual void Suspend() { }
    /// <summary>The app is active again; frames follow.</summary>
    public virtual void Resume() { }
    /// <summary>For sound the game plays without <see cref="Audio"/>: false when the app must be silent (paused, a call), true when it may play.</summary>
    public virtual void SoundAllowed(bool allowed) { }
    /// <summary>The system restarted its sound service and the old output is dead. Dispose it and create a new one.</summary>
    public virtual void AudioLost() { }
    /// <summary>iOS is short of memory and may end the app: drop what can be loaded again.</summary>
    public virtual void MemoryLow() { }
    /// <summary>The window goes away. Dispose everything; a later window starts a new game object.</summary>
    public abstract void Stop();
}
