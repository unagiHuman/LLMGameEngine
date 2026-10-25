using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

namespace Engine.Gameplay;

/// <summary>Owned mono/stereo signed Q1.31 PCM. Presentation data, never authoritative simulation state.</summary>
public sealed class AudioClip
{
    public const int MaximumSamples = 16_000_000;
    public const int MaximumPayloadBytes = MaximumSamples * 4 + 52;
    private readonly int[] samples;
    public int SampleRate { get; }
    public int Channels { get; }
    public int FrameCount => samples.Length / Channels;
    public long PcmBytes => (long)samples.Length * 4;
    public string ContentSha256 { get; }
    public AudioClip(int sampleRate, int channels, ReadOnlySpan<int> pcmQ31)
    {
        Validate(sampleRate, channels, pcmQ31.Length); SampleRate = sampleRate; Channels = channels; samples = pcmQ31.ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(word, sampleRate); hash.AppendData(word); BinaryPrimitives.WriteInt32LittleEndian(word, channels); hash.AppendData(word);
        if (BitConverter.IsLittleEndian) hash.AppendData(MemoryMarshal.AsBytes(samples.AsSpan()));
        else foreach (int sample in samples) { BinaryPrimitives.WriteInt32LittleEndian(word, sample); hash.AppendData(word); }
        ContentSha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    public int[] CopyPcmQ31() => (int[])samples.Clone();
    internal int Sample(int frame, int channel) => samples[frame * Channels + (Channels == 1 ? 0 : channel)];
    public byte[] ToBytes()
    {
        byte[] bytes = new byte[20 + samples.Length * 4 + 32]; "AUDIQ001"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), SampleRate); BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), Channels);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), samples.Length);
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20 + i * 4), samples[i]);
        SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32), bytes.AsSpan(bytes.Length - 32)); return bytes;
    }
    public static AudioClip FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 56 or > MaximumPayloadBytes) throw new GameException("AUDIO_PAYLOAD_BOUNDS");
        if (!bytes[..8].SequenceEqual("AUDIQ001"u8)) throw new GameException("AUDIO_PAYLOAD_VERSION");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new GameException("AUDIO_PAYLOAD_HASH");
        int rate = BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]), channels = BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]), count = BinaryPrimitives.ReadInt32LittleEndian(bytes[16..]);
        Validate(rate, channels, count); if (20L + count * 4L + 32 != bytes.Length) throw new GameException("AUDIO_PAYLOAD_SHAPE");
        int[] pcm = new int[count]; for (int i = 0; i < count; i++) pcm[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes[(20 + i * 4)..]);
        return new(rate, channels, pcm);
    }
    public void Save(string path) => File.WriteAllBytes(path, ToBytes());
    public static AudioClip Load(string path)
    {
        using var file = File.OpenRead(path); if (file.Length > MaximumPayloadBytes) throw new GameException("AUDIO_PAYLOAD_BOUNDS");
        byte[] bytes = new byte[checked((int)file.Length)]; file.ReadExactly(bytes); return FromBytes(bytes);
    }
    private static void Validate(int rate, int channels, int count)
    { if (rate is < 8000 or > 192000 || channels is not (1 or 2) || count is < 1 or > MaximumSamples || count % channels != 0) throw new GameException("AUDIO_CLIP"); }
}
