#if ENGINE_ANDROID
using System.Runtime.InteropServices;
using Engine.Rendering.AudioGraph;

namespace Engine.Assets.WebAudio;

internal sealed unsafe partial class WasapiOutput
{
    // Serialize stream control with AAudioStream_write. Publish a pause first, so the writer won't
    // start another blocking call while the activity is trying to pause. The native timeout is 50 ms.
    private int HoldAndroid(bool on)
    {
        if (on) Volatile.Write(ref held, true);
        lock (queueLock)
        {
            int status = liveQueue == 0 ? 0 : android_audio_hold(liveQueue, on ? 1 : 0);
            Volatile.Write(ref held, on);
            return status;
        }
    }

    private void RunAndroid()
    {
        nint output = 0;
        try
        {
            MixRate = graph.SampleRate;
            const int frames = WebAudioGraph.Quantum * 2;
            BufferFrames = frames;
            if ((output = android_audio_open((int)MixRate)) == 0)
            {
                Error = "JS_AUDIO_NO_DEVICE: AAudio unavailable, time runs on a clock";
                Clock();
                return;
            }
            lock (queueLock)
            {
                liveQueue = output;
                if (held) android_audio_hold(output, 1);
            }
            Device = "AAudio";
            ready.Set();
            float* samples = stackalloc float[frames * 2];
            int consumed = frames;
            while (!stop)
            {
                if (Volatile.Read(ref held)) { consumed = frames; Thread.Sleep(5); continue; }
                if (consumed == frames)
                {
                    Fill(new Span<float>(samples, frames * 2), frames);
                    consumed = 0;
                }
                int written;
                lock (queueLock)
                    written = held ? 0 : android_audio_write(output, samples + 2 * consumed, frames - consumed);
                if (written < 0)
                {
                    Error = $"JS_AUDIO_DEVICE_WRITE: AAudio {written}, time runs on a clock";
                    Console.Error.WriteLine(Error);
                    lock (queueLock) liveQueue = 0;
                    android_audio_close(output);
                    output = 0;
                    Clock();
                    return;
                }
                if (written == 0) { Thread.Sleep(1); continue; }
                Writes++;
                Interlocked.Add(ref FramesWritten, written);
                consumed += written;
            }
        }
        catch (Exception e) { Error = "JS_AUDIO_THREAD_FAILED: " + e.Message; Console.Error.WriteLine(Error); }
        finally
        {
            lock (queueLock) liveQueue = 0;
            if (output != 0) android_audio_close(output);
            ready.Set();
        }
    }

    [DllImport("__Internal")] private static extern nint android_audio_open(int rate);
    [DllImport("__Internal")] private static extern int android_audio_write(nint output, float* samples, int frames);
    [DllImport("__Internal")] private static extern int android_audio_hold(nint output, int paused);
    [DllImport("__Internal")] private static extern void android_audio_close(nint output);
}
#endif
