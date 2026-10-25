using System.Text;

internal static class WaveFixture
{
    internal static byte[] Build(byte[] pcm, int bits = 16, int channels = 1, int rate = 48000, int tag = 1, int? valid = null, uint mask = 0, bool dataFirst = false, bool junk = false)
    {
        using var fmt = new MemoryStream(); using (var w = new BinaryWriter(fmt, Encoding.UTF8, true))
        {
            w.Write((ushort)(valid is null ? tag : 0xfffe)); w.Write((ushort)channels); w.Write(rate); w.Write(rate * channels * bits / 8); w.Write((ushort)(channels * bits / 8)); w.Write((ushort)bits);
            if (valid is not null) { w.Write((ushort)22); w.Write((ushort)valid.Value); w.Write(mask); w.Write(new Guid(tag == 1 ? "00000001-0000-0010-8000-00aa00389b71" : "00000003-0000-0010-8000-00aa00389b71").ToByteArray()); }
        }
        using var file = new MemoryStream(); using var writer = new BinaryWriter(file, Encoding.UTF8, true); writer.Write("RIFF"u8); writer.Write(0); writer.Write("WAVE"u8);
        if (junk) Chunk("JUNK", [1, 2, 3]);
        if (dataFirst) { Chunk("data", pcm); Chunk("fmt ", fmt.ToArray()); } else { Chunk("fmt ", fmt.ToArray()); Chunk("data", pcm); }
        writer.Flush(); file.Position = 4; writer.Write(checked((int)file.Length - 8)); return file.ToArray();
        void Chunk(string name, byte[] bytes) { writer.Write(Encoding.ASCII.GetBytes(name)); writer.Write(bytes.Length); writer.Write(bytes); if (bytes.Length % 2 != 0) writer.Write((byte)0); }
    }
    internal static byte[] Pcm16(params short[] values) { byte[] bytes = new byte[values.Length * 2]; for (int i = 0; i < values.Length; i++) System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), values[i]); return bytes; }
    internal static byte[] Tone(int rate, int channels, int frames, int frequency, int amplitude = 4000)
    {
        var samples = new short[frames * channels];
        for (int i = 0; i < frames; i++) for (int c = 0; c < channels; c++) samples[i * channels + c] = (short)Math.Round(Math.Sin(2 * Math.PI * frequency * i / rate) * amplitude);
        return Build(Pcm16(samples), channels: channels, rate: rate);
    }
}
