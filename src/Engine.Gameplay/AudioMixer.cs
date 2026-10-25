namespace Engine.Gameplay;

public readonly record struct AudioVoiceHandle(Guid Mixer, long Generation);
public sealed record AudioPlayOptions(bool Loop = false, int GainPermille = 1000, string Bus = "main", int StartFrame = 0, int LoopStartFrame = 0, int? LoopEndFrame = null);
public enum AudioVoiceEventKind { Completed, Stopped }
public readonly record struct AudioVoiceEvent(AudioVoiceEventKind Kind, AudioVoiceHandle Voice);
public sealed record AudioVoiceObservation(AudioVoiceHandle Voice, string ClipSha256, string Bus, int SourceFrame, int Fraction, bool Paused, bool Loop, int GainPermille);
public readonly record struct AudioMixResult(int Frames, int Peak, int ClippedSamples, long TotalFrames);
public sealed record AudioMixerObservation(int Voices, int PlayingVoices, int Buses, long MixedFrames, long StartedVoices, long CompletedVoices, long StoppedVoices, long DroppedEvents);

/// <summary>Thread-safe bounded presentation mixer. Rational source cursors avoid block-size dependent drift.
/// Linear interpolation, mono duplication, per-voice/bus/master gain and saturating stereo PCM16 output.</summary>
public sealed class AudioMixer
{
    private sealed class Bus { internal int Gain = 1000; internal bool Muted; }
    private sealed class Voice
    {
        internal required AudioVoiceHandle Handle;
        internal required AudioClip Clip;
        internal required string Bus;
        internal required int Gain, Frame, LoopStart, LoopEnd;
        internal int Fraction;
        internal bool Paused, Loop;
    }
    private readonly object gate = new();
    private readonly Guid owner = Guid.NewGuid();
    private readonly int maximumVoices;
    private readonly List<Voice> voices = [];
    private readonly Dictionary<string, Bus> buses = new(StringComparer.Ordinal) { ["main"] = new() };
    private readonly Queue<AudioVoiceEvent> events = new();
    private long generation, mixedFrames, started, completed, stopped, droppedEvents;
    private int masterGain = 1000;
    private bool muted;
    public int SampleRate { get; }
    public AudioMixer(int sampleRate = 48000, int maximumVoices = 64)
    { if (sampleRate is < 8000 or > 192000 || maximumVoices is < 1 or > 256) throw new GameException("AUDIO_MIXER_SETTINGS"); SampleRate = sampleRate; this.maximumVoices = maximumVoices; }
    public void AddBus(string name, int gainPermille = 1000)
    {
        Name(name); Gain(gainPermille); lock (gate) { if (buses.Count >= 32 || buses.ContainsKey(name)) throw new GameException("AUDIO_BUS"); buses.Add(name, new() { Gain = gainPermille }); }
    }
    public void SetMasterGain(int gainPermille) { Gain(gainPermille); lock (gate) masterGain = gainPermille; }
    public void SetMuted(bool value) { lock (gate) muted = value; }
    public void SetBusGain(string name, int gainPermille) { Gain(gainPermille); lock (gate) RequireBus(name).Gain = gainPermille; }
    public void SetBusMuted(string name, bool value) { lock (gate) RequireBus(name).Muted = value; }
    public AudioVoiceHandle Play(AudioClip clip, AudioPlayOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(clip); options ??= new(); Gain(options.GainPermille); Name(options.Bus);
        int end = options.LoopEndFrame ?? clip.FrameCount;
        if (options.StartFrame < 0 || options.StartFrame >= clip.FrameCount || options.LoopStartFrame < 0 || end > clip.FrameCount || end <= options.LoopStartFrame
            || options.Loop && options.StartFrame >= end || !options.Loop && (options.LoopStartFrame != 0 || options.LoopEndFrame is not null)) throw new GameException("AUDIO_LOOP_RANGE");
        lock (gate)
        {
            _ = RequireBus(options.Bus); if (voices.Count >= maximumVoices) throw new GameException("AUDIO_VOICE_CAPACITY");
            var handle = new AudioVoiceHandle(owner, checked(++generation));
            voices.Add(new() { Handle = handle, Clip = clip, Bus = options.Bus, Gain = options.GainPermille, Frame = options.StartFrame,
                Loop = options.Loop, LoopStart = options.LoopStartFrame, LoopEnd = end }); started++; return handle;
        }
    }
    public bool Stop(AudioVoiceHandle handle)
    {
        lock (gate) { int index = Index(handle); if (index < 0) return false; End(index, AudioVoiceEventKind.Stopped); return true; }
    }
    public void StopAll() { lock (gate) while (voices.Count > 0) End(0, AudioVoiceEventKind.Stopped); }
    public bool SetPaused(AudioVoiceHandle handle, bool value) { lock (gate) { int i = Index(handle); if (i < 0) return false; voices[i].Paused = value; return true; } }
    public bool SetGain(AudioVoiceHandle handle, int gainPermille) { Gain(gainPermille); lock (gate) { int i = Index(handle); if (i < 0) return false; voices[i].Gain = gainPermille; return true; } }
    public bool Seek(AudioVoiceHandle handle, int sourceFrame)
    {
        lock (gate)
        {
            int i = Index(handle); if (i < 0) return false; var voice = voices[i];
            if (sourceFrame < 0 || sourceFrame >= (voice.Loop ? voice.LoopEnd : voice.Clip.FrameCount)) throw new GameException("AUDIO_SEEK");
            voice.Frame = sourceFrame; voice.Fraction = 0; return true;
        }
    }
    public AudioMixResult Mix(Span<short> stereoPcm)
    {
        if (stereoPcm.Length % 2 != 0 || stereoPcm.Length is < 2 or > 16384) throw new GameException("AUDIO_MIX_BLOCK");
        lock (gate)
        {
            int peak = 0, clipped = 0, frames = stereoPcm.Length / 2;
            for (int frame = 0; frame < frames; frame++)
            {
                long left = 0, right = 0;
                for (int i = 0; i < voices.Count;)
                {
                    var v = voices[i]; if (v.Paused) { i++; continue; }
                    int next = v.Frame + 1; if (next >= (v.Loop ? v.LoopEnd : v.Clip.FrameCount)) next = v.Loop ? v.LoopStart : v.Frame;
                    var bus = buses[v.Bus];
                    if (!bus.Muted)
                    {
                        left += Scale(Interpolate(v, next, 0), v.Gain, bus.Gain);
                        right += Scale(Interpolate(v, next, 1), v.Gain, bus.Gain);
                    }
                    int phase = v.Fraction + v.Clip.SampleRate; v.Frame += phase / SampleRate; v.Fraction = phase % SampleRate;
                    if (v.Loop && v.Frame >= v.LoopEnd) v.Frame = v.LoopStart + (v.Frame - v.LoopStart) % (v.LoopEnd - v.LoopStart);
                    if (!v.Loop && v.Frame >= v.Clip.FrameCount) End(i, AudioVoiceEventKind.Completed); else i++;
                }
                stereoPcm[frame * 2] = Output(muted ? 0 : left * masterGain / 1000);
                stereoPcm[frame * 2 + 1] = Output(muted ? 0 : right * masterGain / 1000);
            }
            mixedFrames = checked(mixedFrames + frames); return new(frames, peak, clipped, mixedFrames);
            short Output(long value)
            {
                if (value > int.MaxValue || value < int.MinValue) clipped++;
                value = Math.Clamp(value, int.MinValue, int.MaxValue);
                long sample = value >= 0 ? (value + 32768) / 65536 : -((-value + 32768) / 65536);
                int result = (int)Math.Clamp(sample, short.MinValue, short.MaxValue); peak = Math.Max(peak, Math.Abs(result)); return (short)result;
            }
        }
    }
    private long Interpolate(Voice voice, int next, int channel)
        => ((long)voice.Clip.Sample(voice.Frame, channel) * (SampleRate - voice.Fraction) + (long)voice.Clip.Sample(next, channel) * voice.Fraction) / SampleRate;
    private static long Scale(long sample, int voiceGain, int busGain) => sample * voiceGain / 1000 * busGain / 1000;
    public AudioVoiceObservation[] Voices()
    { lock (gate) return voices.Select(v => new AudioVoiceObservation(v.Handle, v.Clip.ContentSha256, v.Bus, v.Frame, v.Fraction, v.Paused, v.Loop, v.Gain)).ToArray(); }
    public AudioMixerObservation Observation()
    { lock (gate) return new(voices.Count, voices.Count(v => !v.Paused), buses.Count, mixedFrames, started, completed, stopped, droppedEvents); }
    public AudioVoiceEvent[] TakeEvents() { lock (gate) { var result = events.ToArray(); events.Clear(); return result; } }
    private int Index(AudioVoiceHandle handle) => handle.Mixer == owner ? voices.FindIndex(v => v.Handle == handle) : -1;
    private void End(int index, AudioVoiceEventKind kind)
    {
        var voice = voices[index]; voices.RemoveAt(index); if (kind == AudioVoiceEventKind.Completed) completed++; else stopped++;
        if (events.Count >= 1024) { events.Dequeue(); droppedEvents++; } events.Enqueue(new(kind, voice.Handle));
    }
    private Bus RequireBus(string name) => name is not null && buses.TryGetValue(name, out var bus) ? bus : throw new GameException("AUDIO_BUS_UNKNOWN");
    private static void Gain(int value) { if (value is < 0 or > 4000) throw new GameException("AUDIO_GAIN"); }
    private static void Name(string? name) { if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl)) throw new GameException("AUDIO_BUS"); }
}
