namespace Engine.Rendering.AudioGraph;

/// <summary>What the graph of a context plays into. Engine.Assets has the system's device; captures and Cook have none.</summary>
internal interface IWebAudioOutput : IDisposable
{
    bool Suspended { get; set; }
    string? Error { get; }
    /// <summary>Seconds from a rendered sample to the speaker, about.</summary>
    double Latency { get; }
}
internal interface IWebAudioDevice
{
    double SampleRate();
    IWebAudioOutput Start(WebAudioGraph graph, string? tapPath);
}

/// <summary>The process's sound for Engine.Three. The host connects it (Engine.Assets.WebAudio.WebAudioPlayback).</summary>
internal static class WebAudioRuntime
{
    /// <summary>null: contexts render with the scene's time (a capture, a replay, Cook) and nothing is heard.</summary>
    internal static IWebAudioDevice? Device;
    internal static Func<byte[], double, AudioBufferData>? Decode;
}
