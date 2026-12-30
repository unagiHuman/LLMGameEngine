#nullable disable
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Rendering.AudioGraph;

namespace Engine.Assets.WebAudio;

// macOS and iOS: the same render thread writes an AudioQueue of the default output device (float stereo at the context's rate; the
// queue converts for the device). The queue's own thread only says which buffer is free.
internal sealed unsafe partial class WasapiOutput
{
    private const string Toolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    private const string CoreAudio = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    private const int MacBuffers = 4, MacFrames = 512;

    [StructLayout(LayoutKind.Sequential)]
    internal struct StreamFormat
    {
        internal double Rate; internal uint Format, Flags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved;
        internal static StreamFormat Float(double rate, uint channels) => new()
        { Rate = rate, Format = 0x6c70636d /* lpcm */, Flags = 9 /* float, packed */, BytesPerPacket = 4 * channels, FramesPerPacket = 1, BytesPerFrame = 4 * channels, Channels = channels, Bits = 32 };
    }
    [StructLayout(LayoutKind.Sequential)] private struct QueueBuffer { internal uint Capacity; internal float* Data; internal uint Size; }
    [StructLayout(LayoutKind.Sequential)] private struct PropertyAddress { internal uint Selector, Scope, Element; }

    private sealed class MacQueue
    {
        internal readonly nint[] Buffers = new nint[MacBuffers];
        internal readonly int[] Free = new int[MacBuffers];
        internal readonly AutoResetEvent Signal = new(false);
    }

    private static (double Rate, string Device) ProbeMac()
    {
        // iOS has no device list; the queue follows the route and converts.
        if (OperatingSystem.IsIOS()) return (48000, "default");
        var address = new PropertyAddress { Selector = 0x644f7574 /* dOut */, Scope = 0x676c6f62 /* glob */ };
        uint device = 0, size = 4;
        if (AudioObjectGetPropertyData(1, &address, 0, 0, &size, &device) != 0 || device == 0) return (48000, null);
        address.Selector = 0x6e737274; // nsrt: the nominal sample rate
        double rate = 0; size = 8;
        return AudioObjectGetPropertyData(device, &address, 0, 0, &size, &rate) != 0 || rate <= 0 ? (48000, null) : (rate, "default");
    }

    // The app loses the sound (background, a call): the queue stops asking for buffers and the graph's time stands still.
    private readonly object queueLock = new();
    private nint liveQueue;
    private bool held;
    /// <summary>Apple systems: stops or restarts the device queue. Any thread. Returns the system's status (0: done).</summary>
    public int Hold(bool on)
    {
#if ENGINE_ANDROID
        return HoldAndroid(on);
#else
        lock (queueLock) { held = on; return liveQueue == 0 ? 0 : on ? AudioQueuePause(liveQueue) : AudioQueueStart(liveQueue, 0); }
#endif
    }

    private void RunMac()
    {
        var state = new MacQueue(); var handle = GCHandle.Alloc(state); nint queue = 0;
        try
        {
            var (rate, device) = ProbeMac();
            if (device == null) { Error = "JS_AUDIO_NO_DEVICE: no default output device; time runs on a clock, nothing is heard"; Clock(); return; }
            MixRate = rate;
            var format = StreamFormat.Float(graph.SampleRate, 2);
            int status = AudioQueueNewOutput(&format, &MacBufferFree, GCHandle.ToIntPtr(handle), 0, 0, 0, &queue);
            for (int i = 0; i < MacBuffers && status == 0; i++)
            {
                nint buffer = 0; status = AudioQueueAllocateBuffer(queue, MacFrames * 8, &buffer); state.Buffers[i] = buffer;
                if (status == 0) status = MacWrite(queue, buffer);
            }
            if (status == 0) lock (queueLock) { liveQueue = queue; if (!held) status = AudioQueueStart(queue, 0); if (status != 0) liveQueue = 0; }
            if (status != 0) { Error = "JS_AUDIO_DEVICE_INIT: " + status; if (queue != 0) { AudioQueueDispose(queue, 1); queue = 0; } Clock(); return; }
            BufferFrames = MacBuffers * MacFrames; Device = device;
            ready.Set();
            long blocks = 0, before = 0;
            while (!stop)
            {
                if (!state.Signal.WaitOne(200)) { if (!held) Underruns++; continue; }
                if (blocks == 100) before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < MacBuffers && status == 0; i++)
                    if (Interlocked.Exchange(ref state.Free[i], 0) != 0) status = MacWrite(queue, state.Buffers[i]);
                if (status != 0) { Error = "JS_AUDIO_DEVICE_LOST: " + status; break; }
                if (++blocks > 100) BlockBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }
        catch (Exception e) { Error = "JS_AUDIO_THREAD_FAILED: " + e.Message; }
        finally
        {
            ready.Set(); lock (queueLock) liveQueue = 0;
            if (queue != 0) { AudioQueueStop(queue, 1); AudioQueueDispose(queue, 1); } // no callback after this
            handle.Free(); state.Signal.Dispose();
        }
    }

    private int MacWrite(nint queue, nint buffer)
    {
        var b = (QueueBuffer*)buffer;
        Fill(new Span<float>(b->Data, MacFrames * 2), MacFrames);
        b->Size = MacFrames * 8;
        Writes++; FramesWritten += MacFrames;
        return AudioQueueEnqueueBuffer(queue, buffer, 0, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MacBufferFree(nint user, nint queue, nint buffer)
    {
        var state = (MacQueue)GCHandle.FromIntPtr(user).Target;
        for (int i = 0; i < MacBuffers; i++) if (state.Buffers[i] == buffer) Interlocked.Exchange(ref state.Free[i], 1);
        state.Signal.Set();
    }

    [LibraryImport(CoreAudio)] private static partial int AudioObjectGetPropertyData(uint id, PropertyAddress* address, uint qualifierSize, nint qualifier, uint* size, void* value);
    [LibraryImport(Toolbox)] private static partial int AudioQueueNewOutput(StreamFormat* format, delegate* unmanaged[Cdecl]<nint, nint, nint, void> callback, nint user, nint runLoop, nint mode, uint flags, nint* queue);
    [LibraryImport(Toolbox)] private static partial int AudioQueueAllocateBuffer(nint queue, uint bytes, nint* buffer);
    [LibraryImport(Toolbox)] private static partial int AudioQueueEnqueueBuffer(nint queue, nint buffer, uint packets, nint descriptions);
    [LibraryImport(Toolbox)] private static partial int AudioQueueStart(nint queue, nint time);
    [LibraryImport(Toolbox)] private static partial int AudioQueuePause(nint queue);
    [LibraryImport(Toolbox)] private static partial int AudioQueueStop(nint queue, byte immediate);
    [LibraryImport(Toolbox)] private static partial int AudioQueueDispose(nint queue, byte immediate);
}

internal static unsafe partial class AudioDecode
{
    private const string Toolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    [StructLayout(LayoutKind.Sequential)] private struct FileBytes { internal byte* Data; internal long Length; }
    [StructLayout(LayoutKind.Sequential)] private struct BufferList { internal uint Count, Pad /* the buffers start at 8 */, Channels, Bytes; internal float* Data; }

    private static (float[][], double) AudioToolbox(byte[] bytes, string mime)
    {
        static void Ok(int status, string step) { if (status != 0) throw new AudioDecodeException($"JS_AUDIO_DECODE_FAILED: {step} {status}"); }
        nint file = 0, audio = 0;
        fixed (byte* data = bytes)
        {
            var source = new FileBytes { Data = data, Length = bytes.Length };
            try
            {
                uint hint = mime switch { "audio/mpeg" => 0x4d504733u /* MPG3 */, "audio/mp4" => 0x6d703466u /* mp4f */, _ => 0x61647473u /* adts */ };
                Ok(AudioFileOpenWithCallbacks((nint)(&source), &ReadBytes, 0, &SizeOf, 0, hint, &file), "open (" + mime + ")");
                Ok(ExtAudioFileWrapAudioFileID(file, 0, &audio), "reader");
                WasapiOutput.StreamFormat format; uint size = (uint)sizeof(WasapiOutput.StreamFormat);
                Ok(ExtAudioFileGetProperty(audio, 0x66666d74 /* ffmt */, &size, &format), "format");
                uint channels = format.Channels; double rate = format.Rate;
                if (channels == 0 || rate <= 0) throw new AudioDecodeException("JS_AUDIO_DECODE_FAILED: no channel count or rate");
                var client = WasapiOutput.StreamFormat.Float(rate, channels);
                Ok(ExtAudioFileSetProperty(audio, 0x63666d74 /* cfmt */, size, &client), "float output");
                var samples = new List<float>(1 << 16); var block = new float[4096 * channels];
                fixed (float* p = block)
                    while (true)
                    {
                        uint frames = 4096; var list = new BufferList { Count = 1, Channels = channels, Bytes = (uint)block.Length * 4, Data = p };
                        Ok(ExtAudioFileRead(audio, &frames, &list), "read");
                        if (frames == 0) break;
                        samples.AddRange(block.AsSpan(0, (int)(frames * channels)));
                    }
                int c = (int)Math.Min(channels, 2), n = samples.Count / (int)channels;
                var ch = new float[c][];
                for (int k = 0; k < c; k++) { ch[k] = new float[n]; for (int i = 0; i < n; i++) ch[k][i] = samples[i * (int)channels + k]; }
                return (ch, rate);
            }
            finally
            {
                if (audio != 0) _ = ExtAudioFileDispose(audio);
                if (file != 0) _ = AudioFileClose(file);
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ReadBytes(nint user, long at, uint count, byte* target, uint* read)
    {
        var f = (FileBytes*)user; long n = at < 0 ? 0 : Math.Clamp(f->Length - at, 0, count);
        Buffer.MemoryCopy(f->Data + (n > 0 ? at : 0), target, count, n); *read = (uint)n;
        return n == 0 && count > 0 ? -39 /* end of file */ : 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static long SizeOf(nint user) => ((FileBytes*)user)->Length;

    [LibraryImport(Toolbox)] private static partial int AudioFileOpenWithCallbacks(nint user, delegate* unmanaged[Cdecl]<nint, long, uint, byte*, uint*, int> read, nint write, delegate* unmanaged[Cdecl]<nint, long> size, nint setSize, uint hint, nint* file);
    [LibraryImport(Toolbox)] private static partial int AudioFileClose(nint file);
    [LibraryImport(Toolbox)] private static partial int ExtAudioFileWrapAudioFileID(nint file, byte forWriting, nint* audio);
    [LibraryImport(Toolbox)] private static partial int ExtAudioFileGetProperty(nint audio, uint id, uint* size, void* value);
    [LibraryImport(Toolbox)] private static partial int ExtAudioFileSetProperty(nint audio, uint id, uint size, void* value);
    [LibraryImport(Toolbox)] private static partial int ExtAudioFileRead(nint audio, uint* frames, BufferList* data);
    [LibraryImport(Toolbox)] private static partial int ExtAudioFileDispose(nint audio);
}
