using System.Buffers.Binary;
using Engine.Gameplay;
using Engine.Platform.Windows;

namespace MeatVolumePrototype;

/// <summary>
/// The sound of frying, made here and not recorded. Water that meets the hot plate boils in bubbles, and each bubble that bursts is one
/// short click; hundreds in a second are the sizzle. Loudness and kind follow the water that <see cref="MeatHeat"/> says boils away.
/// </summary>
public sealed class MeatSound : IDisposable
{
    public const int Rate = 48000;
    public readonly AudioMixer Mixer = new(Rate, 24); private readonly WindowsAudioOutput? output; private readonly AudioVoiceHandle fierce, gentle; private readonly Random random = new(9); private float loud, wet, popDue;
    public bool Muted { get; private set; }
    public float Loudness => loud;
    public string Status => output?.Observation() is { } o ? $"{o.Status}, {o.SubmittedBlocks} blocks sent, {o.CompletedBlocks} played{(o.Fault is null ? "" : ", " + o.Fault)}" : "no device";

    public MeatSound(bool device, bool muted = false)
    {
        // The two endless sounds never stop; silence is a gain of zero.
        fierce = Mixer.Play(Clips.Value.Fierce, new(Loop: true, GainPermille: 0)); gentle = Mixer.Play(Clips.Value.Gentle, new(Loop: true, GainPermille: 0)); Mute(muted);
        if (device) try { output = new(Mixer, new(512, 4)); } catch (Exception e) when (e is AudioOutputException or PlatformNotSupportedException) { Console.WriteLine("No sound: " + e.Message); }
    }
    public void Mute(bool muted) { Muted = muted; Mixer.SetMuted(muted); }

    public void Step(IReadOnlyList<MeatHeat.Vent> vents, float dt, float pool = 0)
    {
        float boiling = pool, smoke = 0; foreach (var v in vents) if (v.Contact > 1e-5f) { boiling += v.Boiling; smoke += v.Smoke; }
        // Sound power grows with the number of bubbles, so amplitude grows with its root. Dry meat that browns still crackles in its fat.
        float want = Math.Min(1.25f, MathF.Sqrt(boiling / .28f) + .16f * MathF.Sqrt(Math.Min(1, smoke / .04f))), kind = Math.Clamp((boiling - .03f) / .20f, 0, 1);
        loud += (want - loud) * (1 - MathF.Exp(-dt / (want > loud ? .045f : .12f))); wet += (kind - wet) * (1 - MathF.Exp(-dt / .15f)); if (loud < .002f) loud = 0;
        Mixer.SetGain(fierce, (int)(1000 * loud * MathF.Sqrt(wet))); Mixer.SetGain(gentle, (int)(1000 * loud * MathF.Sqrt(1 - wet)));
        // Now and then a larger bubble or a drop of fat bursts.
        popDue -= dt * loud * 5; if (popDue < 0 && loud > .03f) { popDue = -MathF.Log(1 - random.NextSingle()); if (Mixer.Observation().Voices < 20) Mixer.Play(Clips.Value.Pops[random.Next(Clips.Value.Pops.Length)], new(GainPermille: (int)(1000 * Math.Min(1, .35f + loud) * (.25f + .75f * random.NextSingle())))); }
    }
    public void Dispose() => output?.Dispose();

    /// <summary>For checks and films: the next stretch of sound, without a device.</summary>
    public short[] Take(int frames) { var pcm = new short[frames * 2]; Mixer.Mix(pcm); return pcm; }

    public static void Wave(string path, IReadOnlyCollection<short> stereo)
    {
        using var file = File.Create(path); var head = new byte[44]; "RIFF"u8.CopyTo(head); BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(4), 36 + stereo.Count * 2); "WAVEfmt "u8.CopyTo(head.AsSpan(8)); BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(16), 16); head[20] = 1; head[22] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(24), Rate); BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(28), Rate * 4); head[32] = 4; head[34] = 16; "data"u8.CopyTo(head.AsSpan(36)); BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(40), stereo.Count * 2); file.Write(head);
        var body = new byte[stereo.Count * 2]; int at = 0; foreach (short s in stereo) { BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan(at), s); at += 2; } file.Write(body);
    }

    // ---- making the clips ------------------------------------------------------------------------------------------

    private static readonly Lazy<(AudioClip Fierce, AudioClip Gentle, AudioClip[] Pops)> Clips = new(() =>
    {
        AudioClip? a = null, b = null; var pops = new AudioClip[10];
        Parallel.Invoke(() => a = Boil(1, 6.1f, 2600, .9f, .16f), () => b = Boil(2, 7.3f, 420, .32f, .16f), () => { for (int n = 0; n < pops.Length; n++) pops[n] = Pop(n); }); return (a!, b!, pops);
    });

    /// <summary>An endless sizzle: many small bursts in both ears, over the hiss of steam. Everything wraps round, so the end meets the start.</summary>
    private static AudioClip Boil(int seed, float seconds, float bursts, float hiss, float level)
    {
        int n = (int)(seconds * Rate); var random = new Random(seed); var ears = new[] { new double[n], new double[n] };
        for (int ear = 0; ear < 2; ear++)
        {
            // Steam: noise between about 3 and 11 kHz whose strength flutters.
            var noise = new double[n]; for (int i = 0; i < n; i++) noise[i] = random.NextDouble() * 2 - 1; Band(noise, 6200, .55);
            var flutter = new double[n]; for (int i = 0; i < n; i++) flutter[i] = random.NextDouble() * 2 - 1; Low(flutter, 14); Low(flutter, 14); double rms = Rms(flutter); for (int i = 0; i < n; i++) ears[ear][i] = noise[i] * Math.Exp(.38 * flutter[i] / rms);
            double k = hiss * .5 / Rms(ears[ear]); for (int i = 0; i < n; i++) ears[ear][i] *= k;
        }
        for (int m = 0, all = (int)(bursts * seconds); m < all; m++)
        {
            // Bubble sizes differ a lot: many faint clicks, few strong ones. Large bubbles ring lower and longer.
            double strength = .34 * Math.Exp(.85 * Normal(random)), pitch = Math.Clamp(5200 * Math.Exp(.48 * Normal(random)) / Math.Pow(1 + strength, .45), 900, 15000), decay = (.9 + 2.2 * random.NextDouble()) / pitch, side = random.NextDouble(); Burst(ears, random.Next(n), strength, pitch, decay, side, random);
        }
        // The low bubbling of juice below the meat.
        for (int m = 0, all = (int)(bursts * .02 * seconds); m < all; m++) Burst(ears, random.Next(n), .20 * Math.Exp(.5 * Normal(random)), 380 + 700 * random.NextDouble(), .004 + .004 * random.NextDouble(), random.NextDouble(), random);
        double gain = level / Math.Sqrt((Math.Pow(Rms(ears[0]), 2) + Math.Pow(Rms(ears[1]), 2)) / 2); return Clip(ears, gain);
    }

    private static AudioClip Pop(int seed)
    {
        var random = new Random(100 + seed); int n = Rate / 12; var ears = new[] { new double[n], new double[n] }; double side = .2 + .6 * random.NextDouble(); int parts = 1 + random.Next(4), at = 20;
        for (int m = 0; m < parts; m++) { Burst(ears, at, m == 0 ? 1 : .2 + .5 * random.NextDouble(), 1500 + 3800 * random.NextDouble(), .0006 + .0012 * random.NextDouble(), side, random); at += (int)(Rate * (.002 + .012 * random.NextDouble())); }
        double peak = ears.Max(e => e.Max(Math.Abs)); return Clip(ears, .5 / peak);
    }

    /// <summary>One bubble: a sudden start, half tone and half noise, that dies away at once.</summary>
    private static void Burst(double[][] ears, int at, double strength, double pitch, double decay, double side, Random random)
    {
        int n = ears[0].Length, length = Math.Min(n - 1, (int)(decay * 7 * Rate) + 8); double left = Math.Sqrt(1 - side), right = Math.Sqrt(side), phase = random.NextDouble() * Math.Tau, last = 0;
        for (int i = 0; i < length; i++)
        {
            double t = i / (double)Rate, start = Math.Min(1, i / 3.0), w = random.NextDouble() * 2 - 1, rough = w - last; last = w; double s = strength * start * Math.Exp(-t / decay) * (.6 * Math.Sin(phase + Math.Tau * pitch * t) + .4 * rough); int k = (at + i) % n; ears[0][k] += s * left; ears[1][k] += s * right;
        }
    }
    private static double Normal(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(Math.Tau * r.NextDouble());
    private static double Rms(double[] a) { double s = 0; foreach (double v in a) s += v * v; return Math.Sqrt(s / a.Length); }
    /// <summary>Filters run twice round the loop; the second lap no longer remembers the silence before the start.</summary>
    private static void Low(double[] a, double cut) { double k = 1 - Math.Exp(-Math.Tau * cut / Rate), y = 0; var from = (double[])a.Clone(); for (int lap = 0; lap < 2; lap++) for (int i = 0; i < a.Length; i++) { y += (from[i] - y) * k; a[i] = y; } }
    private static void Band(double[] a, double middle, double q)
    {
        double w = Math.Tau * middle / Rate, alpha = Math.Sin(w) / (2 * q), a0 = 1 + alpha, b0 = alpha / a0, a1 = -2 * Math.Cos(w) / a0, a2 = (1 - alpha) / a0; var from = (double[])a.Clone();
        for (int stage = 0; stage < 2; stage++) { double x1 = 0, x2 = 0, y1 = 0, y2 = 0; for (int lap = 0; lap < 2; lap++) for (int i = 0; i < a.Length; i++) { double x = from[i], y = b0 * (x - x2) - a1 * y1 - a2 * y2; (x2, x1, y2, y1) = (x1, x, y1, y); a[i] = y; } from = (double[])a.Clone(); }
    }
    private static AudioClip Clip(double[][] ears, double gain)
    {
        // Rare peaks bend softly instead of clipping.
        int n = ears[0].Length; var pcm = new int[n * 2]; for (int i = 0; i < n; i++) for (int e = 0; e < 2; e++) pcm[i * 2 + e] = (int)(Math.Tanh(ears[e][i] * gain) * .98 * int.MaxValue); return new(Rate, 2, pcm);
    }
}
