using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Engine.Platform.Windows;

/// <summary>macOS and iOS: an AudioQueue behind the waveOut calls <see cref="WindowsAudioOutput"/> makes, so that the mixing,
/// the submitted hash and the observations stay one implementation. Buffers are owned by the queue.</summary>
internal static unsafe partial class AppleWaveOut
{
    private const string AudioToolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    [StructLayout(LayoutKind.Sequential)] private struct StreamFormat { internal double Rate; internal uint Id, Flags, PacketBytes, PacketFrames, FrameBytes, Channels, Bits, Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct Buffer { internal uint Capacity; internal nint Data; internal uint Bytes; internal nint User; }

    private sealed class Queue
    {
        internal nint Handle; internal GCHandle Self; internal bool Started, Paused;
        internal readonly Dictionary<nint, nint> Buffers = []; // wave header -> AudioQueueBuffer
        internal long PlayedFrames; internal volatile bool Discard;
    }
    private static readonly Dictionary<nint, Queue> queues = [];
    private static Queue Of(nint device) { lock (queues) return queues[device]; }

    internal static uint Open(out nint device, in AudioNative.WaveFormat format)
    {
        device = 0; var queue = new Queue(); queue.Self = GCHandle.Alloc(queue);
        var stream = new StreamFormat { Rate = format.Rate, Id = 0x6c70636d /* lpcm */, Flags = 4 | 8 /* signed, packed */, PacketBytes = format.Align, PacketFrames = 1, FrameBytes = format.Align, Channels = format.Channels, Bits = format.Bits };
        nint handle; int status = AudioQueueNewOutput(&stream, &Finished, GCHandle.ToIntPtr(queue.Self), 0, 0, 0, &handle);
        if (status != 0) { queue.Self.Free(); return (uint)status; }
        queue.Handle = device = handle; lock (queues) queues.Add(handle, queue); return 0;
    }
    internal static uint Prepare(nint device, nint header)
    {
        var wave = (AudioNative.WaveHeader*)header; nint buffer;
        int status = AudioQueueAllocateBuffer(device, wave->Length, &buffer);
        if (status == 0) Of(device).Buffers.Add(header, buffer);
        return (uint)status;
    }
    internal static uint Write(nint device, nint header)
    {
        var queue = Of(device); var wave = (AudioNative.WaveHeader*)header; var buffer = (Buffer*)queue.Buffers[header];
        System.Buffer.MemoryCopy((void*)wave->Data, (void*)buffer->Data, buffer->Capacity, wave->Length);
        buffer->Bytes = wave->Length; buffer->User = header; Volatile.Write(ref wave->Flags, wave->Flags & ~1u);
        int status = AudioQueueEnqueueBuffer(device, (nint)buffer, 0, 0);
        if (status == 0 && !queue.Started && !queue.Paused) { status = AudioQueueStart(device, 0); queue.Started = status == 0; }
        return (uint)status;
    }
    internal static uint Pause(nint device) { var queue = Of(device); queue.Paused = true; return queue.Started ? (uint)AudioQueuePause(device) : 0; }
    internal static uint Restart(nint device)
    {
        var queue = Of(device); int status = AudioQueueStart(device, 0);
        if (status == 0) { queue.Paused = false; queue.Started = true; }
        return (uint)status;
    }
    /// <summary>Drops what is queued. As with waveOutReset, every pending header comes back marked done and the position returns to 0.</summary>
    internal static uint Reset(nint device)
    {
        var queue = Of(device); queue.Discard = true;
        // The immediate stop also works on a queue that was interrupted, and returns each buffer through the callback.
        int status = AudioQueueStop(device, 1); queue.Started = false;
        var clock = Stopwatch.StartNew();
        while (status == 0 && queue.Buffers.Keys.Any(header => ((AudioNative.WaveHeader*)header)->Flags is var flags && (flags & 1) == 0 && ((Buffer*)queue.Buffers[header])->User != 0) && clock.ElapsedMilliseconds < 2000) Thread.Sleep(1);
        queue.Discard = false; Interlocked.Exchange(ref queue.PlayedFrames, 0); return (uint)status;
    }
    internal static uint Unprepare(nint device, nint header)
    {
        var queue = Of(device); if (!queue.Buffers.TryGetValue(header, out nint buffer)) return 0;
        int status = AudioQueueFreeBuffer(device, buffer); if (status == 0) queue.Buffers.Remove(header);
        return (uint)status;
    }
    internal static uint Close(nint device)
    {
        var queue = Of(device); int status = AudioQueueDispose(device, 1); if (status != 0) return (uint)status;
        lock (queues) queues.Remove(device); queue.Self.Free(); return 0;
    }
    /// <summary>Frames of the buffers the system finished; a queue that ran dry does not count silence.</summary>
    internal static uint Position(nint device, ref AudioNative.WaveTime time)
    { time.Type = 2; time.Value = (uint)Interlocked.Read(ref Of(device).PlayedFrames); return 0; }

    [UnmanagedCallersOnly]
    private static void Finished(nint user, nint handle, nint buffer)
    {
        var queue = (Queue)GCHandle.FromIntPtr(user).Target!; var wave = (AudioNative.WaveHeader*)((Buffer*)buffer)->User;
        if (!queue.Discard) Interlocked.Add(ref queue.PlayedFrames, ((Buffer*)buffer)->Bytes / 4);
        Volatile.Write(ref wave->Flags, wave->Flags | 1);
    }

    [LibraryImport(AudioToolbox)] private static partial int AudioQueueNewOutput(StreamFormat* format, delegate* unmanaged<nint, nint, nint, void> callback, nint user, nint runLoop, nint mode, uint flags, nint* queue);
    [LibraryImport(AudioToolbox)] private static partial int AudioQueueAllocateBuffer(nint queue, uint bytes, nint* buffer);
    [LibraryImport(AudioToolbox)] private static partial int AudioQueueEnqueueBuffer(nint queue, nint buffer, uint packets, nint descriptions);
    [LibraryImport(AudioToolbox)] private static partial int AudioQueueStart(nint queue, nint time);
    [LibraryImport(AudioToolbox)] private static partial int AudioQueuePause(nint queue);
    [LibraryImport(AudioToolbox)] private static partial int AudioQueueStop(nint queue, byte immediate);
    [LibraryImport(AudioToolbox)] private static partial int AudioQueueFreeBuffer(nint queue, nint buffer);
    [LibraryImport(AudioToolbox)] private static partial int AudioQueueDispose(nint queue, byte immediate);
}
