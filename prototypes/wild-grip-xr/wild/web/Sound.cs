// The way from the engine's mixer to the page. The sounds, the mixing and the loudness are the game's own C#, unchanged;
// after every picture the page asks for the stereo samples it needs next (48 kHz, 16 bits) and sound.js plays them.
using Engine.Gameplay;
using Engine.Platform.Windows;
#pragma warning disable CA1050

namespace Engine.Gameplay
{
    public sealed class GameException(string code) : Exception(code);
}
namespace Engine.Platform.Windows
{
    public sealed class AudioOutputException : Exception;
    public sealed record AudioOutputOptions(int BlockFrames = 1024, int BufferCount = 4);
    /// <summary>The mixer of the stage being played. A new stage takes the page over; the one before it fades out in 10 ms.</summary>
    public sealed unsafe class WindowsAudioOutput : IDisposable
    {
        private const int Most = 8192, Fade = 480; private static Filler? now, going;
        private static readonly short[] pcm = GC.AllocateArray<short>(Most * 2, pinned: true), old = new short[Fade * 2];
        public WindowsAudioOutput(AudioMixer mixer, AudioOutputOptions? how = null) { Quiet(); now = mixer.Mix; }
        public delegate AudioMixResult Filler(Span<short> stereo);
        /// <summary>Where the samples come from: the mixer, or MeatSound.Mix once MeatSound sets it here (it then moves the fades of the music by samples, not by pictures).</summary>
        public Filler From { set => now = value; }
        public (string Status, long SubmittedBlocks, long CompletedBlocks, string? Fault) Observation() => ("Web Audio", 0, 0, null);
        public void Dispose() { } // the stage is played after the game's main method has returned
        internal static void Quiet() { going = now ?? going; now = null; }
        /// <summary>The next frames, at a place that stays; at most 8192.</summary>
        internal static short* Hear(int frames)
        {
            frames = Math.Clamp(frames, 1, Most); var sound = pcm.AsSpan(0, frames * 2); if (now is null) sound.Clear(); else now(sound);
            if (going is { } left) { going = null; left(old); for (int n = 0; n < Math.Min(old.Length, sound.Length); n++) sound[n] = (short)Math.Clamp(sound[n] + old[n] * (Fade - n / 2) / Fade, short.MinValue, short.MaxValue); }
            fixed (short* at = pcm) return at;
        }
    }
}
