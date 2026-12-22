#nullable disable
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Engine.Rendering.AudioGraph;

/// <summary>The test tap (J22): what goes to WASAPI (or to the clock / the fixed-step run), float stereo, as a WAV file.
/// Set by ENGINE_JS_AUDIO_PCM=&lt;path&gt; (a JS game) or ENGINE_THREE_AUDIO_PCM=&lt;path&gt; (a C# Three game).</summary>
internal sealed class PcmTap : IDisposable
{
    private readonly FileStream file;
    private long frames;
    private readonly int rate;
    public PcmTap(string path, int rate = 0)
    {
        this.rate = rate;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
        file.Write(new byte[44]);
    }
    public int Rate { get; set; }
    public void Write(ReadOnlySpan<float> interleaved)
    {
        file.Write(MemoryMarshal.AsBytes(interleaved));
        frames += interleaved.Length / 2;
    }
    public void Dispose()
    {
        int r = Rate > 0 ? Rate : rate > 0 ? rate : 48000;
        Span<byte> h = stackalloc byte[44];
        "RIFF"u8.CopyTo(h); BinaryPrimitives.WriteUInt32LittleEndian(h[4..], (uint)(36 + frames * 8)); "WAVE"u8.CopyTo(h[8..]);
        "fmt "u8.CopyTo(h[12..]); BinaryPrimitives.WriteUInt32LittleEndian(h[16..], 16); BinaryPrimitives.WriteUInt16LittleEndian(h[20..], 3);
        BinaryPrimitives.WriteUInt16LittleEndian(h[22..], 2); BinaryPrimitives.WriteUInt32LittleEndian(h[24..], (uint)r); BinaryPrimitives.WriteUInt32LittleEndian(h[28..], (uint)r * 8);
        BinaryPrimitives.WriteUInt16LittleEndian(h[32..], 8); BinaryPrimitives.WriteUInt16LittleEndian(h[34..], 32);
        "data"u8.CopyTo(h[36..]); BinaryPrimitives.WriteUInt32LittleEndian(h[40..], (uint)(frames * 8));
        file.Position = 0; file.Write(h);
        file.Dispose();
    }
}
