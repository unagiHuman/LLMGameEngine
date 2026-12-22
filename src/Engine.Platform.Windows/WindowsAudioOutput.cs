using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Gameplay;

namespace Engine.Platform.Windows;

public sealed class AudioOutputException(string code, uint result) : Exception(code + ": " + result)
{ public string Code { get; } = code; public uint NativeResult { get; } = result; }
public sealed record AudioOutputOptions(int BlockFrames = 1024, int BufferCount = 4);
public sealed record AudioOutputObservation(string Status, int SampleRate, int BlockFrames, int QueuedBlocks, long SubmittedBlocks,
    long CompletedBlocks, long CancelledBlocks, long PlayedFrames, int Peak, string SubmittedPcmSha256, long HandlesOpened, long HandlesClosed,
    long Allocations, long Frees, long Prepared, long Unprepared, bool Paused, string? Fault, string Scope);

/// <summary>Continuous stereo PCM16 waveOut (on macOS and iOS: AudioQueue) adapter over a shared mixer. Its worker advances audio independently of rendering.
/// Only game PCM gain is changed. Driver-owned memory is freed only after successful unprepare.</summary>
public sealed unsafe class WindowsAudioOutput : IDisposable
{
    private sealed class Slot { internal nint Data, Header; internal bool Prepared, Pending; }
    private readonly object gate = new();
    private readonly AudioMixer mixer;
    private readonly AudioOutputOptions options;
    private readonly Slot[] slots;
    private readonly short[] pcm;
    private readonly byte[] bytes;
    private readonly IncrementalHash hash;
    private readonly Thread worker;
    private nint device;
    private bool stopping, closed, paused, quarantined;
    private string? fault;
    private string finalHash = new('0', 64);
    private long submitted, completed, cancelled, positionBase, handlesOpened, handlesClosed, allocations, frees, prepared, unprepared;
    private int peak;
    private static readonly List<object> quarantine = [];
    public WindowsAudioOutput(AudioMixer mixer, AudioOutputOptions? options = null)
    {
        if (!OperatingSystem.IsWindows() && !AudioNative.Apple) throw new PlatformNotSupportedException("AUDIO_WINDOWS_ONLY");
        this.mixer = mixer ?? throw new ArgumentNullException(nameof(mixer)); this.options = options ?? new();
        if (this.options.BlockFrames is < 64 or > 8192 || this.options.BufferCount is < 2 or > 8) throw new GameException("AUDIO_OUTPUT_SETTINGS");
        hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        slots = Enumerable.Range(0, this.options.BufferCount).Select(_ => new Slot()).ToArray(); pcm = new short[this.options.BlockFrames * 2]; bytes = new byte[pcm.Length * 2];
        worker = new Thread(Run) { IsBackground = true, Name = "LLMGameEngine.Audio" };
        var format = new AudioNative.WaveFormat { Tag = 1, Channels = 2, Rate = (uint)mixer.SampleRate, ByteRate = (uint)mixer.SampleRate * 4, Align = 4, Bits = 16 };
        uint result = AudioNative.Open(out device, uint.MaxValue, ref format, 0, 0, 0);
        if (result != 0) { device = 0; hash.Dispose(); throw new AudioOutputException("AUDIO_DEVICE_OPEN", result); }
        handlesOpened++;
        try
        {
            foreach (var slot in slots)
            {
                slot.Data = Marshal.AllocHGlobal(bytes.Length); allocations++; slot.Header = Marshal.AllocHGlobal(sizeof(AudioNative.WaveHeader)); allocations++;
                *(AudioNative.WaveHeader*)slot.Header = new() { Data = slot.Data, Length = (uint)bytes.Length };
                Check(AudioNative.Prepare(device, slot.Header, (uint)sizeof(AudioNative.WaveHeader)), "AUDIO_PREPARE"); slot.Prepared = true; prepared++;
            }
            worker.Start();
        }
        catch { Cleanup(); throw; }
    }
    private void Run()
    {
        try
        {
            while (true)
            {
                lock (gate)
                {
                    if (Volatile.Read(ref stopping)) break; Reap();
                    if (!paused)
                    {
                        foreach (var slot in slots)
                        {
                            if (slot.Pending || mixer.Observation().PlayingVoices == 0) continue;
                            var result = mixer.Mix(pcm); peak = Math.Max(peak, result.Peak);
                            // Windows x64 PCM is little endian; explicit encoding also fixes the submitted hash contract.
                            for (int i = 0; i < pcm.Length; i++) { bytes[i * 2] = (byte)pcm[i]; bytes[i * 2 + 1] = (byte)(pcm[i] >> 8); }
                            Marshal.Copy(bytes, 0, slot.Data, bytes.Length);
                            Check(AudioNative.Write(device, slot.Header, (uint)sizeof(AudioNative.WaveHeader)), "AUDIO_WRITE");
                            slot.Pending = true; submitted++; hash.AppendData(bytes);
                        }
                    }
                }
                Thread.Sleep(1);
            }
        }
        catch (Exception error) { lock (gate) fault = error is AudioOutputException audio ? audio.Code + ":" + audio.NativeResult : error.GetType().Name + ":" + error.Message; }
        finally { lock (gate) Cleanup(); }
    }
    public void Pause()
    { lock (gate) { Alive(); if (!paused) { Check(AudioNative.Pause(device), "AUDIO_PAUSE"); paused = true; } } }
    public void Resume()
    { lock (gate) { Alive(); if (paused) { Check(AudioNative.Restart(device), "AUDIO_RESTART"); paused = false; } } }
    public void StopAndFlush()
    { lock (gate) { Alive(); mixer.StopAll(); ResetPending(); } }
    public bool Drain(int timeoutMilliseconds = 2000)
    {
        if (timeoutMilliseconds is < 0 or > 10000) throw new GameException("AUDIO_DRAIN_TIMEOUT");
        var clock = Stopwatch.StartNew();
        do { lock (gate) { Alive(); Reap(); if (slots.All(s => !s.Pending) && mixer.Observation().PlayingVoices == 0) return true; } Thread.Sleep(1); } while (clock.ElapsedMilliseconds < timeoutMilliseconds);
        return false;
    }
    public AudioOutputObservation Observation()
    {
        lock (gate)
        {
            long position = device != 0 && !closed ? Position() : positionBase;
            string sha = closed ? finalHash : Convert.ToHexStringLower(hash.GetCurrentHash());
            return new(quarantined ? "quarantined" : fault is not null ? "faulted" : closed ? "closed" : "running", mixer.SampleRate, options.BlockFrames,
                slots.Count(s => s.Pending), submitted, completed, cancelled, position, peak, sha, handlesOpened, handlesClosed, allocations, frees, prepared, unprepared, paused, fault,
                (AudioNative.Apple ? "Actual AudioQueue enqueue / callback / stop / free." : "Actual waveOut submit / WHDR_DONE / reset / unprepare.") + " Submitted PCM and device clock are observations; speaker audibility is not asserted.");
        }
    }
    public void Dispose()
    {
        if (Thread.CurrentThread == worker) throw new GameException("AUDIO_DISPOSE_WORKER");
        Volatile.Write(ref stopping, true);
        if (!worker.Join(5000)) throw new GameException("AUDIO_WORKER_STOP_TIMEOUT");
        GC.SuppressFinalize(this);
    }
    private void Alive()
    { if (closed || stopping) throw new ObjectDisposedException(nameof(WindowsAudioOutput)); if (fault is not null) throw new InvalidOperationException(fault); }
    private void Reap()
    {
        foreach (var slot in slots) if (slot.Pending && Done(slot)) { slot.Pending = false; completed++; }
    }
    private void ResetPending()
    {
        Reap(); long before = Position(); uint result = AudioNative.Reset(device); if (result != 0) throw new AudioOutputException("AUDIO_RESET", result);
        positionBase = before;
        var clock = Stopwatch.StartNew();
        while (slots.Any(s => s.Pending && !Done(s)) && clock.ElapsedMilliseconds < 2000) Thread.Sleep(1);
        foreach (var slot in slots)
        {
            if (!slot.Pending) continue;
            if (!Done(slot)) throw new AudioOutputException("AUDIO_RESET_RETURN", 33);
            slot.Pending = false; cancelled++;
        }
    }
    private long Position()
    {
        var time = new AudioNative.WaveTime { Type = 2 };
        if (AudioNative.Position(device, ref time, (uint)sizeof(AudioNative.WaveTime)) != 0) return positionBase;
        return positionBase + (time.Type == 2 ? time.Value : time.Type == 1 ? (long)time.Value * mixer.SampleRate / 1000 : 0);
    }
    private void Cleanup()
    {
        if (closed) return;
        try { if (device != 0) ResetPending(); } catch (Exception error) { fault ??= error.Message; }
        foreach (var slot in slots)
        {
            if (slot.Prepared)
            {
                uint result = AudioNative.Unprepare(device, slot.Header, (uint)sizeof(AudioNative.WaveHeader));
                if (result != 0) { quarantined = true; fault ??= "AUDIO_UNPREPARE:" + result; continue; }
                slot.Prepared = false; unprepared++;
            }
            if (slot.Header != 0) { Marshal.FreeHGlobal(slot.Header); slot.Header = 0; frees++; }
            if (slot.Data != 0) { Marshal.FreeHGlobal(slot.Data); slot.Data = 0; frees++; }
        }
        if (device != 0 && !quarantined)
        {
            uint result = AudioNative.Close(device);
            if (result == 0) { device = 0; handlesClosed++; } else { quarantined = true; fault ??= "AUDIO_CLOSE:" + result; }
        }
        if (quarantined) { lock (quarantine) quarantine.Add(new object[] { device, slots }); }
        finalHash = Convert.ToHexStringLower(hash.GetHashAndReset()); hash.Dispose(); closed = true;
    }
    private static bool Done(Slot slot) => slot.Header != 0 && (Volatile.Read(ref ((AudioNative.WaveHeader*)slot.Header)->Flags) & 1) != 0;
    private static void Check(uint result, string code) { if (result != 0) throw new AudioOutputException(code, result); }
}

internal static partial class AudioNative
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)] internal struct WaveFormat { internal ushort Tag, Channels; internal uint Rate, ByteRate; internal ushort Align, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct WaveHeader { internal nint Data; internal uint Length, Recorded; internal nuint User; internal uint Flags, Loops; internal nint Next; internal nuint Reserved; }
    [StructLayout(LayoutKind.Sequential)] internal struct WaveTime { internal uint Type, Value, Padding; }
    internal static readonly bool Apple = OperatingSystem.IsMacOS() || OperatingSystem.IsIOS();
    internal static uint Open(out nint handle, uint device, ref WaveFormat format, nint callback, nuint instance, uint flags) => Apple ? AppleWaveOut.Open(out handle, format) : WaveOpen(out handle, device, ref format, callback, instance, flags);
    internal static uint Prepare(nint device, nint header, uint bytes) => Apple ? AppleWaveOut.Prepare(device, header) : WavePrepare(device, header, bytes);
    internal static uint Write(nint device, nint header, uint bytes) => Apple ? AppleWaveOut.Write(device, header) : WaveWrite(device, header, bytes);
    internal static uint Unprepare(nint device, nint header, uint bytes) => Apple ? AppleWaveOut.Unprepare(device, header) : WaveUnprepare(device, header, bytes);
    internal static uint Reset(nint device) => Apple ? AppleWaveOut.Reset(device) : WaveReset(device);
    internal static uint Close(nint device) => Apple ? AppleWaveOut.Close(device) : WaveClose(device);
    internal static uint Pause(nint device) => Apple ? AppleWaveOut.Pause(device) : WavePause(device);
    internal static uint Restart(nint device) => Apple ? AppleWaveOut.Restart(device) : WaveRestart(device);
    internal static uint Position(nint device, ref WaveTime time, uint bytes) => Apple ? AppleWaveOut.Position(device, ref time) : WavePosition(device, ref time, bytes);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutOpen")] private static partial uint WaveOpen(out nint handle, uint device, ref WaveFormat format, nint callback, nuint instance, uint flags);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutPrepareHeader")] private static partial uint WavePrepare(nint device, nint header, uint bytes);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutWrite")] private static partial uint WaveWrite(nint device, nint header, uint bytes);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutUnprepareHeader")] private static partial uint WaveUnprepare(nint device, nint header, uint bytes);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutReset")] private static partial uint WaveReset(nint device);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutClose")] private static partial uint WaveClose(nint device);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutPause")] private static partial uint WavePause(nint device);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutRestart")] private static partial uint WaveRestart(nint device);
    [LibraryImport("winmm.dll", EntryPoint = "waveOutGetPosition")] private static partial uint WavePosition(nint device, ref WaveTime time, uint bytes);
}
