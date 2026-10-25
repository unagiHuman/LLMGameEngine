using System.Buffers.Binary;
using Engine.Gameplay;

/// <summary>Small original generated sounds, owned by this example. No download or external music rights.</summary>
internal static class AudioAssets
{
    internal static byte[] Music()
    {
        const int rate = 44100; var pcm = new short[rate * 2]; int[] notes = [220, 277, 330, 440, 330, 277, 247, 220];
        for (int i = 0; i < pcm.Length; i++)
        {
            int note = i * 4 / rate, local = i - note * rate / 4, length = rate / 4;
            int envelope = Math.Min(1000, Math.Min(local * 1000 / 600, (length - local) * 1000 / 1200));
            pcm[i] = (short)(Triangle(i, notes[note], rate) * 4500L * envelope / 1_000_000);
        }
        return Wave(pcm, rate, 1);
    }
    internal static byte[] Effect()
    {
        const int count = 5760; var pcm = new short[count * 2];
        for (int i = 0; i < count; i++)
        {
            int envelope = Math.Min(1000, i * 1000 / 120) * (count - i) / count;
            pcm[i * 2] = (short)(Triangle(i, 880, 48000) * 6500L * envelope / 1_000_000);
            pcm[i * 2 + 1] = (short)(Triangle(i, 660, 48000) * 6500L * envelope / 1_000_000);
        }
        return Wave(pcm, 48000, 2);
    }
    private static int Triangle(int frame, int frequency, int rate)
    { long phase = (long)frame * frequency * 4000 / rate % 4000; return (int)(phase < 2000 ? phase - 1000 : 3000 - phase); }
    internal static byte[] Wave(ReadOnlySpan<short> pcm, int rate, int channels)
    {
        byte[] bytes = new byte[checked(44 + pcm.Length * 2)]; "RIFF"u8.CopyTo(bytes); I32(4, bytes.Length - 8); "WAVEfmt "u8.CopyTo(bytes.AsSpan(8));
        I32(16, 16); I16(20, 1); I16(22, channels); I32(24, rate); I32(28, rate * channels * 2); I16(32, channels * 2); I16(34, 16); "data"u8.CopyTo(bytes.AsSpan(36)); I32(40, pcm.Length * 2);
        for (int i = 0; i < pcm.Length; i++) I16(44 + i * 2, pcm[i]); return bytes;
        void I16(int offset, int value) => BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(offset), (short)value);
        void I32(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
    }
    internal static byte[] Preview(AudioClip music, AudioClip effect)
    {
        var mixer = new AudioMixer(); mixer.AddBus("music", 250); mixer.AddBus("sfx", 400); mixer.Play(music, new(Loop: true, Bus: "music"));
        short[] pcm = new short[48000 * 2 * 2]; int frame = 0;
        while (frame < 96000)
        {
            if (frame % 12000 == 0 && frame != 0) mixer.Play(effect, new(Bus: "sfx"));
            int count = Math.Min(512, Math.Min(96000 - frame, 12000 - frame % 12000)); mixer.Mix(pcm.AsSpan(frame * 2, count * 2)); frame += count;
        }
        return Wave(pcm, 48000, 2);
    }
}
