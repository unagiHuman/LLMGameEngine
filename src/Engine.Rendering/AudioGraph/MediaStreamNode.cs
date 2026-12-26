#nullable disable
namespace Engine.Rendering.AudioGraph;

/// <summary>What a media element's decoder, the audio thread and the page share. The decoder makes a new <see cref="MediaRing"/> at each
/// seek, so that the audio thread never reads a buffer that is being emptied.</summary>
internal sealed class MediaTrack
{
    public volatile MediaRing Ring;
    /// <summary>The node that reads; null: nobody hears it and the page's clock moves the place (a muted film opens no device).</summary>
    public volatile MediaStreamNode Reader;
    public volatile bool Playing;
    public volatile float Volume = 1, Rate = 1;
}

/// <summary>Decoded sound from one place in the file on: one writer (the decoder), one reader (the audio thread, whose place is the clock of the
/// element). Nothing is allocated after it is made.</summary>
internal sealed class MediaRing(double start, double sampleRate, int channels, int frames)
{
    public readonly double Start = start, SampleRate = sampleRate;
    public readonly int Channels = channels, Capacity = frames;
    private readonly float[] data = new float[channels * frames];
    private long written;
    private double position;
    private volatile bool ended;
    public long Written => Volatile.Read(ref written);
    public double Position => Volatile.Read(ref position);
    /// <summary>The time in the file of what is heard now.</summary>
    public double Time => Start + Position / SampleRate;
    public bool Ended { get => ended; set => ended = value; }
    public int Starved;
    public void MoveTo(double time) => Volatile.Write(ref position, Math.Min(Math.Max(0, (time - Start) * SampleRate), ended ? double.MaxValue : Written));
    /// <summary>Frames the reader has not taken yet.</summary>
    public long Ahead => Written - (long)Position;
    /// <summary>The interpolation still reads the frame before the reader's place.</summary>
    public int Room => (int)Math.Max(0, Capacity - (Written - Math.Max(0, (long)Position - 1)));

    public void Write(ReadOnlySpan<float> interleaved)
    {
        int n = interleaved.Length / Channels, at = (int)(written % Capacity), first = Math.Min(n, Capacity - at);
        interleaved[..(first * Channels)].CopyTo(data.AsSpan(at * Channels));
        interleaved[(first * Channels)..(n * Channels)].CopyTo(data);
        Volatile.Write(ref written, written + n);
    }

    private float At(long frame, int channel, long end) => frame < 0 || frame >= end ? 0 : data[(int)(frame % Capacity) * Channels + channel];

    // Past the end of the sound the time goes on in silence (the pictures may be longer); before the decoder's next frames it waits.
    public void Read(float[][] to, double step, float from, float volume)
    {
        long end = Written; double at = position; int n = to[0].Length;
        bool last = ended; if (last) end = Written;
        for (int i = 0; i < n; i++)
        {
            long k = (long)at;
            if (!last && k + 2 >= end) { Starved++; for (int c = 0; c < Channels; c++) Array.Clear(to[c], i, n - i); break; }
            float x = (float)(at - k), gain = from + (volume - from) * (i + 1) / n;
            for (int c = 0; c < Channels; c++)
            {
                float b = At(k, c, end);
                if (x != 0)
                {
                    float a = At(k - 1, c, end), d = At(k + 1, c, end), e = At(k + 2, c, end);
                    b += 0.5f * x * (d - a + x * (2 * a - 5 * b + 4 * d - e + x * (3 * (b - d) + e - a)));
                }
                to[c][i] = b * gain;
            }
            at += step;
        }
        Volatile.Write(ref position, at);
    }
}

/// <summary>MediaElementAudioSourceNode: the sound of a page's &lt;audio&gt; or &lt;video&gt;, at the element's volume and speed.</summary>
internal sealed class MediaStreamNode(WebAudioGraph g, int id, MediaTrack track) : AudioNodeBase(g, id)
{
    private float volume = track.Volume;
    protected override void Process(long f)
    {
        var ring = track.Ring; float to = track.Volume;
        if (ring == null || !track.Playing || track.Reader != this) { Array.Clear(Out[0]); Array.Clear(Out[1]); OutChannels = 1; volume = to; return; }
        OutChannels = ring.Channels;
        ring.Read(OutChannels == 1 ? one ??= [Out[0]] : Out, track.Rate * ring.SampleRate / G.SampleRate, volume, to);
        volume = to;
    }
    private float[][] one;
}
