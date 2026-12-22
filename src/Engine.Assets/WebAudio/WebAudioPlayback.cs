using System.Runtime.CompilerServices;
using Engine.Rendering.AudioGraph;

[assembly: InternalsVisibleTo("Engine.Js.Game")]

namespace Engine.Assets.WebAudio;

/// <summary>Connects the sound of Engine.Three scenes (THREE.Audio, THREE.WebAudio) to the system.</summary>
public static class WebAudioPlayback
{
    /// <summary>Reading sound files (WAV, MP3, AAC) for THREE.AudioLoader and decodeAudioData.</summary>
    public static void ConnectDecoder() => WebAudioRuntime.Decode = AudioDecode.Decode;

    /// <summary>A game window calls this before it makes the scene: contexts play on the default device. Without it (captures,
    /// replays, Cook) a context renders silently with the scene's time, the same on every run.</summary>
    public static void ConnectDevice() { ConnectDecoder(); WebAudioRuntime.Device ??= new Device(); }

    private sealed class Device : IWebAudioDevice
    {
        private double rate;
        public double SampleRate() => rate > 0 ? rate : rate = WasapiOutput.Probe().Rate;
        public IWebAudioOutput Start(WebAudioGraph graph, string? tapPath) => WasapiOutput.Start(graph, tapPath);
    }
}
