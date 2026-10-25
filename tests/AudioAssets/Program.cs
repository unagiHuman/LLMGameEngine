using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Platform.Windows;

if (args.Length is < 1 or > 2 || args.Length == 2 && args[1] != "--device") throw new ArgumentException("new-output [--device]");
string output = Path.GetFullPath(args[0]); GameFormat.NewDirectory(output); int checks = 0;
const int AssetInputLimit = 64 * 1024 * 1024;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
void BadWave(string code, byte[] bytes) { try { WaveAudioImport.FromBytes(bytes); throw new Exception("ACCEPTED " + code); } catch (AssetImportException e) when (e.Code == code) { Check(true, code); } }
void Bad(string code, Action action) { try { action(); throw new Exception("ACCEPTED " + code); } catch (GameException e) when (e.Code == code) { Check(true, code); } }
var wave = WaveFixture.Build(WaveFixture.Pcm16(short.MinValue, -1, 0, 1, short.MaxValue), junk: true, dataFirst: true);
var decoded = WaveAudioImport.FromBytes(wave); var clip = decoded.Clip;
Check(clip.Channels == 1 && clip.SampleRate == 48000 && clip.FrameCount == 5, "PCM16 RIFF chunks / odd padding / data before format");
Check(clip.CopyPcmQ31().SequenceEqual(new[] { int.MinValue, -65536, 0, 65536, 2147418112 }), "signed PCM16 converted without losing amplitude");
var s8 = WaveAudioImport.FromBytes(WaveFixture.Build([0, 128, 255], bits: 8)).Clip.CopyPcmQ31(); Check(s8.SequenceEqual(new[] { int.MinValue, 0, 2130706432 }), "PCM8 unsigned midpoint");
Check(WaveAudioImport.FromBytes(WaveFixture.Build([0, 0, 128, 255, 255, 127], bits: 24)).Clip.CopyPcmQ31().SequenceEqual(new[] { int.MinValue, 2147483392 }), "PCM24 sign extension");
byte[] full = new byte[8]; BinaryPrimitives.WriteInt32LittleEndian(full, int.MinValue); BinaryPrimitives.WriteInt32LittleEndian(full.AsSpan(4), int.MaxValue);
Check(WaveAudioImport.FromBytes(WaveFixture.Build(full, bits: 32)).Clip.CopyPcmQ31().SequenceEqual(new[] { int.MinValue, int.MaxValue }), "PCM32 preserves extrema");
byte[] floats = new byte[16]; for (int i = 0; i < 4; i++) BinaryPrimitives.WriteInt32LittleEndian(floats.AsSpan(i * 4), BitConverter.SingleToInt32Bits(new[] { -.5f, 0, .5f, 2 }[i]));
var floatClip = WaveAudioImport.FromBytes(WaveFixture.Build(floats, bits: 32, tag: 3));
Check(floatClip.Clip.CopyPcmQ31().SequenceEqual(new[] { -1073741824, 0, 1073741824, int.MaxValue }) && floatClip.Info.ClampedFloatSamples == 1, "IEEE float conversion and explicit over-range clipping count");
byte[] doubles = new byte[16]; BinaryPrimitives.WriteInt64LittleEndian(doubles, BitConverter.DoubleToInt64Bits(-1)); BinaryPrimitives.WriteInt64LittleEndian(doubles.AsSpan(8), BitConverter.DoubleToInt64Bits(.25));
Check(WaveAudioImport.FromBytes(WaveFixture.Build(doubles, bits: 64, tag: 3)).Clip.CopyPcmQ31().SequenceEqual(new[] { int.MinValue, 536870912 }), "IEEE float64");
var ext = WaveAudioImport.FromBytes(WaveFixture.Build(full, bits: 32, channels: 2, valid: 32, mask: 3)); Check(ext.Clip.Channels == 2 && ext.Info.ChannelMask == 3, "extensible stereo channel layout");
byte[] padded = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(padded, 0x12345000);
Check(WaveAudioImport.FromBytes(WaveFixture.Build(padded, bits: 32, valid: 20, mask: 4)).Clip.CopyPcmQ31()[0] == 0x12345000, "extensible valid bits are left-aligned");
padded[0] = 1; BadWave("WAVE_PADDING_BITS", WaveFixture.Build(padded, bits: 32, valid: 20));
BadWave("WAVE_CHANNEL_MASK", WaveFixture.Build(full, bits: 32, channels: 2, valid: 32, mask: 12));
BadWave("WAVE_ENCODING", WaveFixture.Build([0, 0], tag: 2));
BadWave("WAVE_CHANNELS_RATE", WaveFixture.Build(new byte[6], channels: 3));
BadWave("WAVE_CHANNELS_RATE", WaveFixture.Build(new byte[2], rate: 1));
BadWave("WAVE_REQUIRED_CHUNK", WaveFixture.Build([]));
BadWave("WAVE_ALIGNMENT", WaveFixture.Build([1], bits: 16));
byte[] broken = (byte[])wave.Clone(); broken[0] = 0; BadWave("WAVE_CONTAINER", broken);
broken = (byte[])wave.Clone(); broken[4]++; BadWave("WAVE_RIFF_SIZE", broken);
broken = WaveFixture.Build([0, 0]); BinaryPrimitives.WriteUInt32LittleEndian(broken.AsSpan(40), uint.MaxValue); BadWave("WAVE_CHUNK_BOUNDS", broken);
byte[] nonfinite = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(nonfinite, BitConverter.SingleToInt32Bits(float.NaN)); BadWave("WAVE_NONFINITE_SAMPLE", WaveFixture.Build(nonfinite, bits: 32, tag: 3));
var bytes = clip.ToBytes(); var restored = AudioClip.FromBytes(bytes); Check(restored.ToBytes().SequenceEqual(bytes) && restored.ContentSha256 == clip.ContentSha256, "AUDIQ001 canonical byte roundtrip");
var mutable = clip.CopyPcmQ31(); mutable[0] = 7; Check(clip.CopyPcmQ31()[0] == int.MinValue, "clip does not expose mutable samples");
broken = (byte[])bytes.Clone(); broken[^1] ^= 1; Bad("AUDIO_PAYLOAD_HASH", () => AudioClip.FromBytes(broken));
Bad("AUDIO_CLIP", () => new AudioClip(0, 1, [1])); Bad("AUDIO_CLIP", () => new AudioClip(48000, 2, [1]));
clip.Save(Path.Combine(output, "roundtrip.audio")); Check(AudioClip.Load(Path.Combine(output, "roundtrip.audio")).ContentSha256 == clip.ContentSha256, "cooked clip file load");

short[] Mix(AudioMixer mixer, int frames) { var data = new short[frames * 2]; mixer.Mix(data); return data; }
var mono = new AudioClip(48000, 1, [65536000, -65536000, 32768000]); var mixer = new AudioMixer(); var handle = mixer.Play(mono);
Check(Mix(mixer, 4).SequenceEqual(new short[] { 1000, 1000, -1000, -1000, 500, 500, 0, 0 }), "one shot duplicates mono / stops exactly / leaves silence");
Check(mixer.Observation().Voices == 0 && mixer.TakeEvents().Single() == new AudioVoiceEvent(AudioVoiceEventKind.Completed, handle), "completion event refers to original voice lifetime");
Check(!mixer.Stop(handle) && !mixer.SetPaused(handle, true), "completed handle cannot affect a later voice");
var stereo = new AudioClip(48000, 2, [65536000, -131072000]); mixer.Play(stereo); Check(Mix(mixer, 1).SequenceEqual(new short[] { 1000, -2000 }), "stereo channel order preserved");
mixer.Play(mono); mixer.Play(mono); Check(Mix(mixer, 1).SequenceEqual(new short[] { 2000, 2000 }), "simultaneous voices sum"); mixer.StopAll();
var loop = mixer.Play(mono, new(Loop: true, LoopStartFrame: 1, LoopEndFrame: 3));
Check(Mix(mixer, 6).Where((_, i) => i % 2 == 0).SequenceEqual(new short[] { 1000, -1000, 500, -1000, 500, -1000 }), "loop plays intro then wraps exact loop interval");
mixer.SetPaused(loop, true); var frozen = mixer.Voices().Single(); Check(Mix(mixer, 3).All(x => x == 0) && mixer.Voices().Single().SourceFrame == frozen.SourceFrame, "voice pause freezes cursor");
mixer.SetPaused(loop, false); mixer.Seek(loop, 2); Check(Mix(mixer, 1)[0] == 500, "seek uses source frames and clears fractional cursor");
Bad("AUDIO_SEEK", () => mixer.Seek(loop, 3));
var outsider = new AudioMixer(); Check(!outsider.Stop(loop), "foreign mixer cannot stop equal generation"); mixer.StopAll();
mixer.AddBus("music", 500); mixer.SetMasterGain(500); mixer.Play(mono, new(Loop: true, GainPermille: 500, Bus: "music"));
Check(Mix(mixer, 1)[0] == 125, "voice / bus / master gain compose"); mixer.SetBusMuted("music", true); Check(Mix(mixer, 1).All(x => x == 0), "muted bus produces silence");
mixer.SetBusMuted("music", false); mixer.SetMuted(true); Check(Mix(mixer, 1).All(x => x == 0), "master mute is game PCM only");
mixer.SetMuted(false); mixer.StopAll(); mixer.SetMasterGain(1000);
Bad("AUDIO_GAIN", () => mixer.SetMasterGain(4001)); Bad("AUDIO_BUS_UNKNOWN", () => mixer.Play(mono, new(Bus: "unknown"))); Bad("AUDIO_BUS", () => mixer.AddBus("main"));
Bad("AUDIO_LOOP_RANGE", () => mixer.Play(mono, new(Loop: true, LoopStartFrame: 2, LoopEndFrame: 2))); Bad("AUDIO_MIX_BLOCK", () => mixer.Mix(new short[3]));
var fullScale = new AudioClip(48000, 1, [int.MaxValue, int.MinValue]); var limiter = new AudioMixer(); limiter.Play(fullScale); limiter.Play(fullScale);
short[] saturated = new short[4]; var saturation = limiter.Mix(saturated); Check(saturated.SequenceEqual(new short[] { 32767, 32767, -32768, -32768 }) && saturation.ClippedSamples == 4, "integer accumulation saturates instead of wrapping");
var limited = new AudioMixer(maximumVoices: 1); limited.Play(mono, new(Loop: true)); Bad("AUDIO_VOICE_CAPACITY", () => limited.Play(mono)); Check(limited.Observation().Voices == 1, "capacity rejection preserves active voice");
var halfRate = new AudioClip(24000, 1, [0, 65536000]); var up = new AudioMixer(); up.Play(halfRate); Check(Mix(up, 4).Where((_, i) => i % 2 == 0).SequenceEqual(new short[] { 0, 500, 1000, 1000 }), "rational linear resampling / final sample hold");
var music = WaveAudioImport.FromBytes(WaveFixture.Tone(44100, 2, 44100, 220)).Clip;
short[] RenderChunks(int block)
{
    var source = new AudioMixer(); source.Play(music, new(Loop: true)); short[] result = new short[48000 * 2]; int frame = 0;
    while (frame < 48000) { int count = Math.Min(block, 48000 - frame); source.Mix(result.AsSpan(frame * 2, count * 2)); frame += count; }
    Check(source.Voices().Single().SourceFrame == 0 && source.Voices().Single().Fraction == 0, "44100/48000 clock returns to exact loop origin / block " + block); return result;
}
var render = RenderChunks(512); Check(render.SequenceEqual(RenderChunks(777)), "block partition does not change resampled PCM bytes");
var stress = new AudioMixer(maximumVoices: 256); Parallel.For(0, 128, _ => stress.Play(mono)); Check(stress.Observation().Voices == 128 && stress.Voices().Select(v => v.Voice).Distinct().Count() == 128, "concurrent Play has unique voice lifetimes");
Mix(stress, 4); Check(stress.Observation().CompletedVoices == 128, "all concurrent one shots complete");
var drops = new AudioMixer(); for (int i = 0; i < 1100; i++) { var v = drops.Play(mono); drops.Stop(v); } Check(drops.TakeEvents().Length == 1024 && drops.Observation().DroppedEvents == 76, "undrained presentation event history is bounded and reports loss");
string assets = Path.Combine(output, "assets"); Directory.CreateDirectory(assets); File.WriteAllBytes(Path.Combine(assets, "music.wav"), WaveFixture.Tone(44100, 2, 44100, 220));
var cache = new AssetCache(assets, Path.Combine(output, "cache"), new(AssetInputLimit, AssetInputLimit));
var first = WaveAudioImport.ImportCached(cache, "music.wav"); var hit = WaveAudioImport.ImportCached(cache, "music.wav"); Check(!first.Hit && hit.Hit && cache.ImportCalls == 1 && first.Clip.ContentSha256 == music.ContentSha256, "WAV uses typed common audio-domain AssetCache");
File.WriteAllBytes(Path.Combine(assets, "music.wav"), WaveFixture.Tone(44100, 2, 44100, 330)); Check(WaveAudioImport.ImportCached(cache, "music.wav").Key != first.Key, "changed WAV source gets a new immutable cache entry");
File.WriteAllBytes(Path.Combine(output, "preview.wav"), WaveFixture.Build(WaveFixture.Pcm16(render), channels: 2));
File.WriteAllBytes(Path.Combine(output, "mixed.pcm"), WaveFixture.Pcm16(render));
Console.WriteLine($"Audio CPU: {checks} checks passed; pcm={Convert.ToHexStringLower(SHA256.HashData(WaveFixture.Pcm16(render)))}");

if (args.Length == 2)
{
    var live = new AudioMixer(); live.AddBus("music"); live.AddBus("sfx"); var bgm = live.Play(music, new(Loop: true, GainPermille: 250, Bus: "music"));
    WindowsAudioOutput? device = null;
    try { device = new(live); }
    catch (AudioOutputException error) when (error.Code == "AUDIO_DEVICE_OPEN") { File.WriteAllText(Path.Combine(output, "device-unavailable.txt"), error.Code + ":" + error.NativeResult); Console.WriteLine("Audio device unavailable: " + error.NativeResult); }
    if (device is not null)
    {
        try
        {
            var watch = Stopwatch.StartNew(); while (device.Observation().CompletedBlocks < 5 && watch.ElapsedMilliseconds < 3000) Thread.Sleep(5);
            Check(device.Observation().CompletedBlocks >= 5 && device.Observation().PlayedFrames > 0, "actual driver returns buffers and advances output clock");
            live.Play(clip, new(GainPermille: 150, Bus: "sfx")); live.Play(clip, new(GainPermille: 150, Bus: "sfx"));
            device.Pause(); var paused = device.Observation(); Thread.Sleep(60); Check(device.Observation().SubmittedBlocks == paused.SubmittedBlocks, "paused native output stops worker submission");
            device.Resume(); Thread.Sleep(100); Check(device.Observation().SubmittedBlocks > paused.SubmittedBlocks, "native restart resumes queued stream");
            live.SetPaused(bgm, true); live.SetPaused(bgm, false); device.StopAndFlush(); Check(device.Drain(), "stop/reset returns queued native buffers");
            live.Play(music, new(GainPermille: 100)); Check(device.Drain(3000), "one-shot stream drains without resetting completion");
        }
        finally { device.Dispose(); }
        var native = device.Observation(); Check(native.Status == "closed" && native.HandlesOpened == native.HandlesClosed && native.Allocations == native.Frees && native.Prepared == native.Unprepared && native.Fault is null, "device handle / prepared headers / native buffers fully recovered");
        using var file = File.Create(Path.Combine(output, "device.json")); using var json = new Utf8JsonWriter(file, new() { Indented = true });
        json.WriteStartObject(); json.WriteString("status", native.Status); json.WriteNumber("submitted", native.SubmittedBlocks); json.WriteNumber("completed", native.CompletedBlocks); json.WriteNumber("cancelled", native.CancelledBlocks); json.WriteNumber("playedFrames", native.PlayedFrames);
        json.WriteNumber("allocations", native.Allocations); json.WriteNumber("frees", native.Frees); json.WriteNumber("prepared", native.Prepared); json.WriteNumber("unprepared", native.Unprepared); json.WriteNumber("handlesOpened", native.HandlesOpened); json.WriteNumber("handlesClosed", native.HandlesClosed); json.WriteString("submittedPcmSha256", native.SubmittedPcmSha256); json.WriteString("scope", native.Scope); json.WriteEndObject();
        Console.WriteLine($"Audio device: {native.SubmittedBlocks} submitted / {native.CompletedBlocks} completed / {native.CancelledBlocks} cancelled; memory {native.Allocations}/{native.Frees}.");
    }
}
