using System.Buffers.Binary;
using Engine.Gameplay;

namespace Engine.Assets;

public sealed record WaveAudioInfo(int FormatTag, int ContainerBits, int ValidBits, uint ChannelMask, int Frames, int ClampedFloatSamples);
public sealed record ImportedWaveAudio(AudioClip Clip, WaveAudioInfo Info);
public sealed record CachedAudioAsset(bool Hit, string Key, string ManifestPath, AudioClip Clip);

/// <summary>Bounded little-endian RIFF/WAVE PCM/IEEE-float import to canonical Q1.31. Unknown chunks are skipped with RIFF padding.</summary>
public static class WaveAudioImport
{
    public static ImportedWaveAudio Load(string path) => FromBytes(AssetInput.ReadFile(path));
    public static ImportedWaveAudio FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 12 or > AssetInput.MaximumSourceBytes) throw Error("WAVE_BOUNDS");
        if (!bytes[..4].SequenceEqual("RIFF"u8) || !bytes.Slice(8, 4).SequenceEqual("WAVE"u8)) throw Error("WAVE_CONTAINER");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) + 8L != bytes.Length) throw Error("WAVE_RIFF_SIZE");
        ReadOnlySpan<byte> fmt = default, data = default; bool haveData = false, haveFact = false; uint factFrames = 0; int cursor = 12, chunks = 0;
        while (cursor < bytes.Length)
        {
            if (++chunks > 4096 || bytes.Length - cursor < 8) throw Error("WAVE_CHUNKS");
            var id = bytes.Slice(cursor, 4); uint length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(cursor + 4)..]);
            long next = cursor + 8L + length + (length & 1); if (next > bytes.Length) throw Error("WAVE_CHUNK_BOUNDS");
            var body = bytes.Slice(cursor + 8, checked((int)length));
            if (id.SequenceEqual("fmt "u8)) { if (!fmt.IsEmpty) throw Error("WAVE_DUPLICATE_FORMAT"); if (body.Length < 16) throw Error("WAVE_FORMAT"); fmt = body; }
            else if (id.SequenceEqual("data"u8)) { if (haveData) throw Error("WAVE_DUPLICATE_DATA"); haveData = true; data = body; }
            else if (id.SequenceEqual("fact"u8)) { if (haveFact || body.Length < 4) throw Error("WAVE_FACT"); haveFact = true; factFrames = BinaryPrimitives.ReadUInt32LittleEndian(body); }
            cursor = (int)next;
        }
        if (fmt.IsEmpty || !haveData || data.IsEmpty) throw Error("WAVE_REQUIRED_CHUNK");
        int tag = U16(fmt, 0), channels = U16(fmt, 2), rate = checked((int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(fmt[4..]), int.MaxValue));
        uint byteRate = BinaryPrimitives.ReadUInt32LittleEndian(fmt[8..]); int align = U16(fmt, 12), bits = U16(fmt, 14), valid = bits; uint mask = 0;
        if (fmt.Length == 17 || fmt.Length > 16 && (fmt.Length < 18 || 18 + U16(fmt, 16) != fmt.Length)) throw Error("WAVE_FORMAT_SIZE");
        int encoding = tag;
        if (tag == 0xfffe)
        {
            if (fmt.Length < 40 || U16(fmt, 16) < 22) throw Error("WAVE_EXTENSIBLE");
            valid = U16(fmt, 18); mask = BinaryPrimitives.ReadUInt32LittleEndian(fmt[20..]); var subtype = new Guid(fmt.Slice(24, 16));
            encoding = subtype == new Guid("00000001-0000-0010-8000-00aa00389b71") ? 1 : subtype == new Guid("00000003-0000-0010-8000-00aa00389b71") ? 3 : 0;
            if (mask != 0 && !(channels == 1 && mask == 4 || channels == 2 && mask == 3)) throw Error("WAVE_CHANNEL_MASK");
        }
        if (channels is not (1 or 2) || rate is < 8000 or > 192000) throw Error("WAVE_CHANNELS_RATE");
        if (encoding is not (1 or 3) || encoding == 1 && bits is not (8 or 16 or 24 or 32) || encoding == 3 && bits is not (32 or 64)) throw Error("WAVE_ENCODING");
        if (valid < 1 || valid > bits || encoding == 3 && valid != bits) throw Error("WAVE_VALID_BITS");
        if (align != channels * (bits / 8) || byteRate != (long)rate * align || data.Length % align != 0) throw Error("WAVE_ALIGNMENT");
        int count = data.Length / (bits / 8); if (count > AudioClip.MaximumSamples) throw Error("WAVE_SAMPLE_BUDGET");
        int frames = count / channels; if (haveFact && factFrames != 0 && factFrames != frames) throw Error("WAVE_FACT");
        var pcm = new int[count]; int clamped = 0, step = bits / 8;
        for (int i = 0; i < count; i++)
        {
            var value = data.Slice(i * step, step);
            if (encoding == 1)
            {
                uint raw = bits switch { 8 => value[0], 16 => BinaryPrimitives.ReadUInt16LittleEndian(value), 24 => (uint)(value[0] | value[1] << 8 | value[2] << 16), _ => BinaryPrimitives.ReadUInt32LittleEndian(value) };
                if (valid < bits && (raw & ((1UL << (bits - valid)) - 1)) != 0) throw Error("WAVE_PADDING_BITS");
                pcm[i] = bits == 8 ? ((int)raw - 128) << 24 : unchecked((int)(raw << (32 - bits)));
            }
            else
            {
                double sample = bits == 32 ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(value)) : BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(value));
                if (!double.IsFinite(sample)) throw Error("WAVE_NONFINITE_SAMPLE");
                if (sample > 1 || sample < -1) clamped++;
                pcm[i] = sample >= 1 ? int.MaxValue : sample <= -1 ? int.MinValue : (int)Math.Clamp(Math.Round(sample * 2147483648d, MidpointRounding.ToEven), int.MinValue, int.MaxValue);
            }
        }
        return new(new AudioClip(rate, channels, pcm), new(tag, bits, valid, mask, frames, clamped));
    }
    public static CachedAudioAsset ImportCached(AssetCache cache, string source)
    {
        ArgumentNullException.ThrowIfNull(cache);
        var result = cache.GetOrImport(new(source, "wave-q31-1", "{}", "audio", "portable-audio-q31-v1", []), static (bytes, _) => FromBytes(bytes).Clip.ToBytes());
        return new(result.Hit, result.Manifest.Key, result.ManifestPath, AudioClip.FromBytes(result.CookedBytes));
    }
    private static int U16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
    private static AssetImportException Error(string code) => new(code, "wave");
}
