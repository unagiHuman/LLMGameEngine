#nullable disable
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Engine.Rendering.AudioGraph;

namespace Engine.Assets.WebAudio;

/// <summary>J22: a realtime context's output. A thread of its own renders the graph quantum by quantum into the default
/// render device through WASAPI shared mode (event driven, float stereo at the device's mix rate, converted by the audio
/// engine if the device mixes in another format). No device: the same thread runs on a clock (JS_AUDIO_NO_DEVICE) so
/// that time still goes on. Rendering allocates nothing per block (checked: <see cref="BlockBytes"/>).</summary>
internal sealed unsafe partial class WasapiOutput : IWebAudioOutput
{
    private readonly WebAudioGraph graph;
    private readonly Thread thread;
    private volatile bool stop;
    private volatile bool suspended;
    private static readonly bool Apple = OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();
    private readonly ManualResetEventSlim ready = new();
    private readonly float[] left = new float[WebAudioGraph.Quantum], right = new float[WebAudioGraph.Quantum];
    private int staged, stagedAt;
    private readonly float[] stage = new float[WebAudioGraph.Quantum * 2];
    private readonly PcmTap tap;
    public string Device = "", Error;
    string IWebAudioOutput.Error => Error;
    double IWebAudioOutput.Latency => StreamLatency + BufferFrames / Math.Max(1, MixRate);
    public double MixRate;
    public int BufferFrames;
    public double StreamLatency;
    /// <summary>Device buffer writes (GetBuffer / ReleaseBuffer pairs with frames) and frames written.</summary>
    public long Writes, FramesWritten, Underruns;
    /// <summary>Managed bytes the render thread allocated over its blocks after the first second (0 expected).</summary>
    public long BlockBytes = -1;
    public float Peak;
    /// <summary>Audio threads running now and started so far in this process (a reload stops the old page's).</summary>
    public static int Live, Started;

    private WasapiOutput(WebAudioGraph graph, string tapPath)
    {
        this.graph = graph;
        if (!string.IsNullOrEmpty(tapPath)) tap = new PcmTap(tapPath);
        thread = new Thread(Run) { IsBackground = true, Name = "Engine.Js audio", Priority = ThreadPriority.Highest };
    }

    /// <summary>Opens the default device to learn its mix rate (the context's sampleRate); the graph is made for it.</summary>
    public static (double Rate, string Device) Probe()
    {
#if ENGINE_ANDROID
        return (48000, "AAudio");
#else
        if (Apple) return ProbeMac();
        int hr = CoInitializeEx(0, 0);
        nint enumerator = 0, device = 0, client = 0;
        try
        {
            Guid clsid = ClsidEnumerator, iid = IidEnumerator, iidClient = IidAudioClient;
            if (CoCreateInstance(&clsid, 0, 0x17, &iid, &enumerator) < 0) return (48000, null);
            if (Call(enumerator, 4, 0, 0, &device) < 0) return (48000, null); // GetDefaultAudioEndpoint(eRender, eConsole)
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)Vtable(device)[3])(device, &iidClient, 0x17, 0, &client) < 0) return (48000, null);
            nint fmt = 0;
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtable(client)[8])(client, &fmt) < 0) return (48000, null);
            double rate = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>((void*)(fmt + 4), 4));
            CoTaskMemFree(fmt);
            return (rate, "default");
        }
        finally { Release(client); Release(device); Release(enumerator); if (hr >= 0) CoUninitialize(); }
#endif
    }

    // wait: until the device is open (some 70 ms), so that its error and latency are known on return. Without it
    // they come when the output's thread has opened the device; the graph already takes commands.
    public static WasapiOutput Start(WebAudioGraph graph, string tapPath, bool wait = true)
    {
        var o = new WasapiOutput(graph, tapPath);
        o.thread.Start();
        if (wait) o.ready.Wait(TimeSpan.FromSeconds(5));
        return o;
    }

    public bool Suspended { get => suspended; set => suspended = value; }

    // One quantum into the stage (or silence while suspended: time stays).
    private void Fill(Span<float> dst, int frames)
    {
        int at = 0;
        while (at < frames)
        {
            if (staged == stagedAt)
            {
                if (suspended) { left.AsSpan().Clear(); right.AsSpan().Clear(); }
                else graph.Render(left, right);
                for (int i = 0; i < WebAudioGraph.Quantum; i++) { stage[2 * i] = left[i]; stage[2 * i + 1] = right[i]; }
                staged = WebAudioGraph.Quantum; stagedAt = 0;
            }
            int n = Math.Min(frames - at, staged - stagedAt);
            stage.AsSpan(stagedAt * 2, n * 2).CopyTo(dst.Slice(at * 2, n * 2));
            stagedAt += n; at += n;
        }
        tap?.Write(dst[..(frames * 2)]);
    }

    private void Run()
    {
        Interlocked.Increment(ref Live); Interlocked.Increment(ref Started);
        try
        {
#if ENGINE_ANDROID
            RunAndroid();
#else
            RunDevice();
#endif
        }
        finally { Interlocked.Decrement(ref Live); }
    }

    private void RunDevice()
    {
        if (Apple) { RunMac(); return; }
        int init = CoInitializeEx(0, 0);
        nint enumerator = 0, device = 0, client = 0, render = 0, evt = 0;
        try
        {
            Guid clsid = ClsidEnumerator, iid = IidEnumerator, iidClient = IidAudioClient, iidRender = IidRenderClient;
            int hr = CoCreateInstance(&clsid, 0, 0x17, &iid, &enumerator);
            if (hr >= 0) hr = Call(enumerator, 4, 0, 0, &device);
            if (hr >= 0) hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)Vtable(device)[3])(device, &iidClient, 0x17, 0, &client);
            if (hr < 0) { Error = $"JS_AUDIO_NO_DEVICE: no default render device (0x{hr:x8}); time runs on a clock, nothing is heard"; Clock(); return; }
            nint mix = 0;
            hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtable(client)[8])(client, &mix);
            if (hr < 0) { Error = $"JS_AUDIO_DEVICE_FORMAT: 0x{hr:x8}"; Clock(); return; }
            uint rate = *(uint*)(mix + 4);
            CoTaskMemFree(mix);
            MixRate = rate;
            // WAVEFORMATEXTENSIBLE: float32 stereo at the mix rate (the audio engine converts if the device mixes otherwise).
            byte* wf = stackalloc byte[40];
            new Span<byte>(wf, 40).Clear();
            *(ushort*)wf = 0xFFFE; *(ushort*)(wf + 2) = 2; *(uint*)(wf + 4) = (uint)graph.SampleRate; *(uint*)(wf + 8) = (uint)graph.SampleRate * 8;
            *(ushort*)(wf + 12) = 8; *(ushort*)(wf + 14) = 32; *(ushort*)(wf + 16) = 22; *(ushort*)(wf + 18) = 32; *(uint*)(wf + 20) = 3;
            *(Guid*)(wf + 24) = new Guid("00000003-0000-0010-8000-00aa00389b71");
            const uint EventCallback = 0x00040000, AutoConvert = 0x80000000, SrcDefault = 0x08000000;
            hr = ((delegate* unmanaged[Stdcall]<nint, int, uint, long, long, byte*, Guid*, int>)Vtable(client)[3])(client, 0, EventCallback | AutoConvert | SrcDefault, 0, 0, wf, null);
            if (hr < 0) { Error = $"JS_AUDIO_DEVICE_INIT: 0x{hr:x8}"; Clock(); return; }
            uint frames = 0; long latency = 0;
            Call(client, 4, &frames);
            ((delegate* unmanaged[Stdcall]<nint, long*, int>)Vtable(client)[5])(client, &latency);
            BufferFrames = (int)frames; StreamLatency = latency / 1e7;
            evt = CreateEventW(0, 0, 0, 0);
            ((delegate* unmanaged[Stdcall]<nint, nint, int>)Vtable(client)[13])(client, evt);
            ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Vtable(client)[14])(client, &iidRender, &render);
            Device = "default";
            // Fill the whole buffer once (silence ahead of the first quantum), then start.
            Write(client, render, frames);
            ((delegate* unmanaged[Stdcall]<nint, int>)Vtable(client)[10])(client);
            ready.Set();
            long blocks = 0, before = 0;
            while (!stop)
            {
                if (WaitForSingleObject(evt, 200) != 0) { Underruns++; continue; }
                if (blocks == 100) before = GC.GetAllocatedBytesForCurrentThread();
                if (!Write(client, render, frames)) break;
                if (++blocks > 100) BlockBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            ((delegate* unmanaged[Stdcall]<nint, int>)Vtable(client)[11])(client);
        }
        catch (Exception e) { Error = "JS_AUDIO_THREAD_FAILED: " + e.Message; }
        finally
        {
            ready.Set();
            Release(render); Release(client); Release(device); Release(enumerator);
            if (evt != 0) CloseHandle(evt);
            if (init >= 0) CoUninitialize();
        }
    }

    private bool Write(nint client, nint render, uint frames)
    {
        uint padding = 0;
        int hr = Call(client, 6, &padding);
        if (hr < 0) { Error = $"JS_AUDIO_DEVICE_LOST: 0x{hr:x8}"; return false; }
        uint avail = frames - padding;
        if (avail == 0) return true;
        byte* data = null;
        if (((delegate* unmanaged[Stdcall]<nint, uint, byte**, int>)Vtable(render)[3])(render, avail, &data) < 0) return true;
        Fill(new Span<float>(data, (int)avail * 2), (int)avail);
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Vtable(render)[4])(render, avail, 0);
        Writes++; FramesWritten += avail;
        return true;
    }

    // No device: the graph on a clock, about every 10 ms.
    private void Clock()
    {
        MixRate = graph.SampleRate; ready.Set();
        var buf = new float[2 * 480];
        var sw = System.Diagnostics.Stopwatch.StartNew(); long done = 0;
        while (!stop)
        {
#if ENGINE_ANDROID
            if (Volatile.Read(ref held)) { sw.Stop(); Thread.Sleep(10); continue; }
            sw.Start();
#endif
            long due = (long)(sw.Elapsed.TotalSeconds * graph.SampleRate);
            while (done + 480 <= due) { Fill(buf, 480); done += 480; }
            Thread.Sleep(5);
        }
    }

    public void Dispose()
    {
        stop = true;
        thread.Join(2000);
        tap?.Dispose();
        Peak = graph.TakePeak();
    }

    private static readonly Guid ClsidEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid IidAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IidRenderClient = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
    internal static nint* Vtable(nint o) => *(nint**)o;
    private static int Call(nint o, int slot, int a, int b, nint* r) => ((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)Vtable(o)[slot])(o, a, b, r);
    private static int Call(nint o, int slot, uint* r) => ((delegate* unmanaged[Stdcall]<nint, uint*, int>)Vtable(o)[slot])(o, r);
    internal static void Release(nint o) { if (o != 0) _ = ((delegate* unmanaged[Stdcall]<nint, uint>)Vtable(o)[2])(o); }
    [LibraryImport("ole32.dll")] internal static partial int CoInitializeEx(nint reserved, uint apartment);
    [LibraryImport("ole32.dll")] internal static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] internal static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* value);
    [LibraryImport("ole32.dll")] internal static partial void CoTaskMemFree(nint p);
    [LibraryImport("kernel32.dll")] private static partial nint CreateEventW(nint attributes, int manual, int initial, nint name);
    [LibraryImport("kernel32.dll")] private static partial uint WaitForSingleObject(nint handle, uint ms);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
}

/// <summary>decodeAudioData (J22): WAV through the engine's import (Engine.Assets WaveAudioImport), MP3 and AAC (ADTS,
/// MP4 / M4A) through Windows Media Foundation, Ogg Vorbis through <see cref="OggVorbis"/>, resampled to the context's rate (as
/// browsers do). Ogg Opus, FLAC and other formats are refused with a named reason.</summary>
internal static unsafe partial class AudioDecode
{
    public static AudioBufferData Decode(byte[] bytes, double contextRate)
    {
        if (bytes.Length < 12) throw new AudioDecodeException("JS_AUDIO_DECODE_FAILED: " + bytes.Length + " bytes is not an audio file");
        float[][] ch; double rate;
        if (bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WAVE"u8))
        {
            Engine.Assets.ImportedWaveAudio w;
            // Browsers take a file whose odd-sized last chunk has no pad byte (RIFF wants one); the engine's import does not.
            if ((bytes.Length & 1) == 1 && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)) == bytes.Length - 8)
            {
                Array.Resize(ref bytes, bytes.Length + 1);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(bytes.Length - 8));
            }
            try { w = Engine.Assets.WaveAudioImport.FromBytes(bytes); }
            catch (Exception e) { throw new AudioDecodeException("JS_AUDIO_DECODE_FAILED: WAV " + e.Message); }
            var clip = w.Clip; int c = clip.Channels; int[] pcm = clip.CopyPcmQ31(); int frames = pcm.Length / c;
            // Integer samples as Chrome (media's sample traits): negative ones over 2^(n-1), positive ones over 2^(n-1) - 1.
            int bits = IsFloatWave(bytes, w.Info.FormatTag) ? 0 : w.Info.ContainerBits;
            double neg = bits == 0 ? 2147483648.0 : Math.Pow(2, bits - 1), pos = bits == 0 ? 2147483648.0 : neg - 1;
            int shift = bits == 0 ? 0 : 32 - bits;
            ch = new float[c][];
            for (int k = 0; k < c; k++)
            {
                ch[k] = new float[frames];
                for (int i = 0; i < frames; i++) { int x = pcm[i * c + k] >> shift; ch[k][i] = (float)(x < 0 ? x / neg : x / pos); }
            }
            rate = clip.SampleRate;
        }
        else if (bytes.AsSpan(0, 4).SequenceEqual("OggS"u8)) (ch, rate) = OggVorbis.Decode(bytes);
        else if (bytes.AsSpan(0, 4).SequenceEqual("fLaC"u8)) throw new AudioDecodeException("JS_AUDIO_FORMAT_UNSUPPORTED_FLAC: FLAC is not decoded by the engine (use WAV, OGG, MP3 or AAC/M4A)");
        else
        {
            string mime = Mime(bytes) ?? throw new AudioDecodeException("JS_AUDIO_FORMAT_UNKNOWN: not WAV, OGG, MP3, AAC or M4A (first bytes " + Convert.ToHexString(bytes, 0, 8) + ")");
#if ENGINE_ANDROID
            throw new AudioDecodeException($"JS_AUDIO_FORMAT_UNSUPPORTED_ANDROID: {mime}, use WAV or Ogg Vorbis");
#else
            (ch, rate) = MediaFoundation(bytes, mime);
#endif
        }
        if (ch.Length == 0 || ch[0].Length == 0) throw new AudioDecodeException("JS_AUDIO_DECODE_FAILED: no audio frames");
        if (rate != contextRate) for (int k = 0; k < ch.Length; k++) ch[k] = Resample(ch[k], rate, contextRate);
        return new AudioBufferData(ch, contextRate);
    }

    // WAVE_FORMAT_IEEE_FLOAT (3), or WAVE_FORMAT_EXTENSIBLE (0xFFFE) whose subformat is float.
    private static bool IsFloatWave(byte[] b, int tag)
    {
        if (tag == 3) return true;
        if (tag != 0xFFFE) return false;
        for (int at = 12; at + 8 <= b.Length;)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at + 4));
            if (b.AsSpan(at, 4).SequenceEqual("fmt "u8)) return at + 34 <= b.Length && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 32)) == 3;
            at += 8 + (int)size + (int)(size & 1);
        }
        return false;
    }

    private static string Mime(byte[] b)
    {
        if (b[0] == 'I' && b[1] == 'D' && b[2] == '3') return "audio/mpeg";
        if (b.Length > 8 && b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p') return "audio/mp4";
        if (b[0] == 0xFF && (b[1] & 0xF6) == 0xF0) return "audio/aac"; // ADTS
        if (b[0] == 0xFF && (b[1] & 0xE0) == 0xE0) return "audio/mpeg"; // MPEG audio frame sync
        return null;
    }

    /// <summary>Windowed-sinc resampling as Chrome's decodeAudioData (Blink's SincResampler): 32 taps, Blackman window
    /// (alpha 0.16), the cutoff at 0.9 of the lower Nyquist frequency, the sinc not normalized.</summary>
    public static float[] Resample(float[] src, double from, double to)
    {
        // The length as Chrome: the source length over the rate ratio, truncated (a whole result stays whole).
        int n = (int)Math.Floor(src.Length * to / from + 1e-6);
        var dst = new float[n];
        const int half = 16;
        double sf = 0.9 * Math.Min(1, to / from), step = from / to;
        const double a0 = 0.42, a1 = 0.5, a2 = 0.08;
        // Whole rates come back to the same fractions every to / gcd frames: their taps are made once (44100 to 48000: 160 of them).
        long period = 0, stride = 0;
        if (from == Math.Floor(from) && to == Math.Floor(to)) { long g = (long)System.Numerics.BigInteger.GreatestCommonDivisor((long)from, (long)to); period = (long)to / g; stride = (long)from / g; }
        bool kept = period is > 0 and <= 4096; var taps = new float[2 * half * (kept ? (int)period : 1)];
        void Taps(double fraction, int at)
        {
            for (int j = 0; j < 2 * half; j++)
            {
                double d = j - half + 1 - fraction, x = Math.PI * sf * d, u = (d + half) / (2 * half);
                taps[at + j] = (float)((x == 0 ? sf : sf * Math.Sin(x) / x) * (a0 - a1 * Math.Cos(2 * Math.PI * u) + a2 * Math.Cos(4 * Math.PI * u)));
            }
        }
        if (kept) for (int p = 0; p < period; p++) Taps((double)(p * stride % period) / period, p * 2 * half);
        for (int i = 0; i < n; i++)
        {
            int c, at = 0;
            if (kept) { c = (int)(i * stride / period); at = (int)(i % period) * 2 * half; }
            else { double pos = i * step; c = (int)Math.Floor(pos); Taps(pos - c, 0); }
            int first = Math.Max(0, c - half + 1), last = Math.Min(src.Length, c + half + 1); if (first >= last) continue;
            dst[i] = Dot(src.AsSpan(first, last - first), taps.AsSpan(at + first - (c - half + 1), last - first));
        }
        return dst;
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var va = MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(a); var vb = MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(b);
        var s = System.Numerics.Vector<float>.Zero; for (int i = 0; i < va.Length; i++) s += va[i] * vb[i];
        float sum = System.Numerics.Vector.Sum(s); for (int i = va.Length * System.Numerics.Vector<float>.Count; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    private static int mfStarted;
    private static (float[][], double) MediaFoundation(byte[] bytes, string mime)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) return AudioToolbox(bytes, mime);
        int init = WasapiOutput.CoInitializeEx(0, 0);
        nint stream = 0, bs = 0, attrs = 0, reader = 0, type = 0, current = 0;
        try
        {
            if (Interlocked.Exchange(ref mfStarted, 1) == 0) Hr(MFStartup(0x00020070, 1), "MFStartup");
            fixed (byte* p = bytes) stream = SHCreateMemStream(p, (uint)bytes.Length);
            if (stream == 0) throw new AudioDecodeException("JS_AUDIO_DECODE_FAILED: SHCreateMemStream");
            Hr(MFCreateMFByteStreamOnStream(stream, &bs), "MFCreateMFByteStreamOnStream");
            // The content type tells the source resolver which parser to use (no file name to go by).
            Guid iidAttributes = new("2cd2d921-c447-44a7-a13c-4adabfc247e3"), contentType = new("fc358289-3cb6-460c-a424-b6681260375a");
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)WasapiOutput.Vtable(bs)[0])(bs, &iidAttributes, &attrs) >= 0)
                fixed (char* m = mime) ((delegate* unmanaged[Stdcall]<nint, Guid*, char*, int>)WasapiOutput.Vtable(attrs)[25])(attrs, &contentType, m);
            Hr(MFCreateSourceReaderFromByteStream(bs, 0, &reader), "MFCreateSourceReaderFromByteStream (" + mime + ")");
            const uint FirstAudio = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE;
            ((delegate* unmanaged[Stdcall]<nint, uint, int, int>)WasapiOutput.Vtable(reader)[4])(reader, AllStreams, 0);
            Hr(((delegate* unmanaged[Stdcall]<nint, uint, int, int>)WasapiOutput.Vtable(reader)[4])(reader, FirstAudio, 1), "no audio stream");
            Hr(MFCreateMediaType(&type), "MFCreateMediaType");
            Guid major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
            Guid audio = new("73647561-0000-0010-8000-00AA00389B71"), flt = new("00000003-0000-0010-8000-00AA00389B71");
            ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)WasapiOutput.Vtable(type)[24])(type, &major, &audio);
            ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)WasapiOutput.Vtable(type)[24])(type, &subtype, &flt);
            Hr(((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)WasapiOutput.Vtable(reader)[7])(reader, FirstAudio, 0, type), "SetCurrentMediaType float");
            Hr(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WasapiOutput.Vtable(reader)[6])(reader, FirstAudio, &current), "GetCurrentMediaType");
            Guid keyChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), keyRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
            uint channels = 0, rate = 0;
            ((delegate* unmanaged[Stdcall]<nint, Guid*, uint*, int>)WasapiOutput.Vtable(current)[7])(current, &keyChannels, &channels);
            ((delegate* unmanaged[Stdcall]<nint, Guid*, uint*, int>)WasapiOutput.Vtable(current)[7])(current, &keyRate, &rate);
            if (channels == 0 || rate == 0) throw new AudioDecodeException("JS_AUDIO_DECODE_FAILED: no channel count or rate");
            var samples = new List<float>(1 << 16);
            while (true)
            {
                uint index = 0, flags = 0; long time = 0; nint sample = 0;
                Hr(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint*, uint*, long*, nint*, int>)WasapiOutput.Vtable(reader)[9])(reader, FirstAudio, 0, &index, &flags, &time, &sample), "ReadSample");
                if (sample != 0)
                {
                    nint buffer = 0;
                    try
                    {
                        Hr(((delegate* unmanaged[Stdcall]<nint, nint*, int>)WasapiOutput.Vtable(sample)[41])(sample, &buffer), "ConvertToContiguousBuffer");
                        byte* data = null; uint max = 0, len = 0;
                        Hr(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)WasapiOutput.Vtable(buffer)[3])(buffer, &data, &max, &len), "Lock");
                        var span = new ReadOnlySpan<float>(data, (int)(len / 4));
                        foreach (var v in span) samples.Add(v);
                        ((delegate* unmanaged[Stdcall]<nint, int>)WasapiOutput.Vtable(buffer)[4])(buffer);
                    }
                    finally { WasapiOutput.Release(buffer); WasapiOutput.Release(sample); }
                }
                if ((flags & 2) != 0 || (flags & 1) != 0) break; // end of stream / error
            }
            int c = (int)Math.Min(channels, 2), frames = samples.Count / (int)channels;
            var ch = new float[c][];
            for (int k = 0; k < c; k++) { ch[k] = new float[frames]; for (int i = 0; i < frames; i++) ch[k][i] = samples[i * (int)channels + k]; }
            return (ch, rate);
        }
        finally
        {
            WasapiOutput.Release(current); WasapiOutput.Release(type); WasapiOutput.Release(reader); WasapiOutput.Release(attrs);
            WasapiOutput.Release(bs); WasapiOutput.Release(stream);
            if (init >= 0) WasapiOutput.CoUninitialize();
        }
    }

    private static void Hr(int hr, string what) { if (hr < 0) throw new AudioDecodeException($"JS_AUDIO_DECODE_FAILED: {what} (0x{hr:x8})"); }
    [LibraryImport("mfplat.dll")] private static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMFByteStreamOnStream(nint stream, nint* byteStream);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMediaType(nint* type);
    [LibraryImport("mfreadwrite.dll")] private static partial int MFCreateSourceReaderFromByteStream(nint byteStream, nint attributes, nint* reader);
    [LibraryImport("shlwapi.dll")] private static partial nint SHCreateMemStream(byte* data, uint size);
}

internal sealed class AudioDecodeException(string message) : Exception(message);
