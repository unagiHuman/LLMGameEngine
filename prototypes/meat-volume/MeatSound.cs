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
        if (device) try { Playing = output = new(Mixer, new(512, 4)); } catch (Exception e) when (e is AudioOutputException or PlatformNotSupportedException) { Console.WriteLine("No sound: " + e.Message); }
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
    private AudioVoiceHandle? blaze; private float roar;
    /// <summary>The fire burns on its own; every drop that falls into it hisses.</summary>
    public void Burn(MeatFire fire, float dt)
    {
        blaze ??= Mixer.Play(Camp.Value.Burning, new(Loop: true, GainPermille: 0)); float want = (.50f + .22f * Math.Min(2, fire.Blaze)) * MathF.Sqrt(fire.Strength); roar += (want - roar) * (1 - MathF.Exp(-dt / .12f)); Mixer.SetGain(blaze.Value, (int)(1000 * roar));
        foreach (float grams in fire.Heard) if (Mixer.Observation().Voices < 18) Mixer.Play(Camp.Value.Hiss[random.Next(6)], new(GainPermille: (int)(1000 * Math.Min(1, .30f + grams * 14) * (.7f + .3f * random.NextSingle())))); fire.Heard.Clear();
    }
    private AudioVoiceHandle? rub, blow; private float rubs, blows; private MeatKindle.Step heardOf;
    /// <summary>The spindle grates while it turns, breath rushes into the nest, and the nest bursts into flame.</summary>
    internal void Kindle(MeatKindle k, float dt)
    {
        rub ??= Mixer.Play(Making.Value.Rub, new(Loop: true, GainPermille: 0)); blow ??= Mixer.Play(Making.Value.Breath, new(Loop: true, GainPermille: 0)); float ease = 1 - MathF.Exp(-dt / .03f);
        rubs += ((k.Now == MeatKindle.Step.Drill ? Math.Min(1, MathF.Abs(k.Speed) / 1.3f) * (.55f + .45f * Math.Clamp((k.Tip - 100) / 300, 0, 1)) : 0) - rubs) * ease; blows += ((k.Now == MeatKindle.Step.Blow ? k.Breath : 0) - blows) * ease; Mixer.SetGain(rub.Value, (int)(1000 * rubs)); Mixer.SetGain(blow.Value, (int)(1000 * blows));
        if (heardOf != k.Now) { if (k.Now == MeatKindle.Step.Lay) Mixer.Play(Making.Value.Catch, new(GainPermille: 900)); heardOf = k.Now; }
    }
    /// <summary>Teeth: the first bite tears, later ones only chew. A browned outside crackles, the inside is soft and wet.</summary>
    public void Chew(bool first, float crust, float juice)
    {
        var random = this.random; float crisp = Math.Clamp(crust * 1.3f, 0, 1.2f) * (first ? 1 : .45f), soft = (first ? .85f : .55f) * (.5f + .5f * juice) * (1 - .3f * Math.Clamp(crust, 0, 1));
        if (crisp > .05f) Mixer.Play(Teeth.Value.Crisp[random.Next(4)], new(GainPermille: (int)(1000 * crisp * .75f))); Mixer.Play((first ? Teeth.Value.Tear : Teeth.Value.Wet)[random.Next(4)], new(GainPermille: (int)(1000 * soft)));
    }
    private static readonly Lazy<AudioClip[]> Stick = new(() => [Squash(21, .11, 520, .8, .34), Squash(22, .08, 760, .8, .26), Squash(23, .14, 170, .6, .42)]);
    /// <summary>A pointed stick goes in through the skin (1), comes out (2), or is set into the ground (3).</summary>
    public void Stab(int what) => Mixer.Play(Stick.Value[Math.Clamp(what, 1, 3) - 1], new(GainPermille: 850));
    private static readonly Lazy<(AudioClip[] Draw, AudioClip Rock)> Knife = new(() => ([.. Enumerable.Range(0, 4).Select(Drawn)], Struck()));
    /// <summary>A sharp blade drawn through raw meat, and its edge that comes to rest on the rock.</summary>
    public void Slice() => Mixer.Play(Knife.Value.Draw[random.Next(4)], new(GainPermille: 900));
    public void Rock() => Mixer.Play(Knife.Value.Rock, new(GainPermille: 750));
    /// <summary>Two parts as the hand moves, a short push and a longer pull: a wet rub that rises and falls with the speed, thin steel over it, and small fibres that give way.</summary>
    private static AudioClip Drawn(int seed)
    {
        var random = new Random(500 + seed); int n = (int)(Rate * .46); var ears = new[] { new double[n], new double[n] }; var stick = new double[n]; for (int i = 0; i < n; i++) stick[i] = random.NextDouble() * 2 - 1; Low(stick, 55); Low(stick, 55); double rms = Rms(stick);
        double Speed(double t) => t < .05 ? 0 : t < .18 ? Math.Sin(Math.PI * (t - .05) / .13) * .75 : t < .42 ? Math.Sin(Math.PI * (t - .18) / .24) : 0;
        for (int ear = 0; ear < 2; ear++)
        {
            var wet = new double[n]; var steel = new double[n]; for (int i = 0; i < n; i++) { wet[i] = random.NextDouble() * 2 - 1; steel[i] = random.NextDouble() * 2 - 1; } Band(wet, 950 * (.93 + .14 * random.NextDouble()), .7); Band(steel, 4300, .8); double kw = 1 / Rms(wet), ks = .38 / Rms(steel);
            for (int i = 0; i < n; i++) { double v = Speed(i / (double)Rate); ears[ear][i] = (wet[i] * kw * Math.Exp(.5 * stick[i] / rms) + steel[i] * ks * v) * Math.Pow(v, 1.2); }
        }
        double level = Rms(ears[0]); for (int m = 0; m < 16; m++) { double t = .07 + .33 * random.NextDouble(); Burst(ears, (int)(Rate * t), level * 2.2 * random.NextDouble() * Speed(t), 700 + 1900 * random.NextDouble(), .0012 + .002 * random.NextDouble(), .35 + .3 * random.NextDouble(), random); }
        double peak = ears.Max(e => e.Max(Math.Abs)); return Clip(ears, .75 / peak);
    }
    private static AudioClip Struck()
    {
        var random = new Random(540); int n = Rate / 5; var ears = new[] { new double[n], new double[n] }; Burst(ears, 10, 1, 210, .012, .5, random); foreach (var (pitch, strong, last) in new[] { (1730.0, .55, .009), (2960.0, .40, .014), (4870.0, .22, .010) }) Burst(ears, 10, strong, pitch, last, .5, random);
        double peak = ears.Max(e => e.Max(Math.Abs)); return Clip(ears, .6 / peak);
    }
    /// <summary>Two warm notes for meat done just right.</summary>
    public void Praise() => Mixer.Play(Teeth.Value.Bell, new(GainPermille: 600));
    /// <summary>The device in use, for an iPhone that has to pause it for a call.</summary>
    public static WindowsAudioOutput? Playing { get; private set; }
    public void Dispose() { if (Playing == output) Playing = null; output?.Dispose(); }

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

    private static readonly Lazy<(AudioClip[] Crisp, AudioClip[] Tear, AudioClip[] Wet, AudioClip Bell)> Teeth = new(() => ([.. Enumerable.Range(0, 4).Select(Crunch)], [.. Enumerable.Range(0, 4).Select(n => Squash(n, .26, 1100, .9, .34))], [.. Enumerable.Range(4, 4).Select(n => Squash(n, .19, 620, .7, .26))], Chime()));

    /// <summary>A crust that breaks: many small cracks within a tenth of a second, dense at first.</summary>
    private static AudioClip Crunch(int seed)
    {
        var random = new Random(300 + seed); int n = Rate / 4; var ears = new[] { new double[n], new double[n] };
        for (int m = 0; m < 150; m++) { double t = .004 + .14 * Math.Pow(random.NextDouble(), 1.7); Burst(ears, (int)(t * Rate), .5 * Math.Exp(.4 * Normal(random)) * Math.Exp(-t / .09), 1500 * Math.Pow(2, 2.0 * random.NextDouble()), .0008 + .0022 * random.NextDouble(), .35 + .3 * random.NextDouble(), random); }
        double peak = ears.Max(e => e.Max(Math.Abs)); return Clip(ears, 1.1 / peak);
    }

    /// <summary>Soft wet meat between teeth: noise low in the voice's range that swells, sticks and lets go, with a few small smacks.</summary>
    private static AudioClip Squash(int seed, double seconds, double middle, double width, double level)
    {
        var random = new Random(400 + seed); int n = (int)(Rate * (seconds + .08)); var ears = new[] { new double[n], new double[n] }; var stick = new double[n]; for (int i = 0; i < n; i++) stick[i] = random.NextDouble() * 2 - 1; Low(stick, 38); Low(stick, 38); double rms = Rms(stick);
        for (int ear = 0; ear < 2; ear++)
        {
            var noise = new double[n]; for (int i = 0; i < n; i++) noise[i] = random.NextDouble() * 2 - 1; Band(noise, middle * (.92 + .16 * random.NextDouble()), width);
            for (int i = 0; i < n; i++) { double t = i / (double)Rate / seconds; ears[ear][i] = t >= 1 ? 0 : noise[i] * Math.Pow(Math.Sin(Math.PI * Math.Pow(t, .6)), 1.5) * Math.Exp(.55 * stick[i] / rms); }
        }
        for (int m = 0; m < 5; m++) Burst(ears, (int)(Rate * seconds * (.15 + .7 * random.NextDouble())), .25 * Rms(ears[0]) * 9 * random.NextDouble(), 500 + 1100 * random.NextDouble(), .003 + .004 * random.NextDouble(), .5, random);
        double peak = ears.Max(e => e.Max(Math.Abs)); return Clip(ears, level / peak * 1.6);
    }

    private static readonly Lazy<(AudioClip Burning, AudioClip[] Hiss)> Camp = new(() => { AudioClip? fire = null; var hiss = new AudioClip[6]; Parallel.Invoke(() => fire = Embers(), () => { for (int n = 0; n < 6; n++) hiss[n] = Hiss(n); }); return (fire!, hiss); });

    /// <summary>A small wood fire: a soft low flutter of flames, and dry wood that cracks now and then, often in little runs.</summary>
    private static AudioClip Embers()
    {
        int n = Rate * 9; var random = new Random(61); var ears = new[] { new double[n], new double[n] }; var flap = new double[n]; for (int i = 0; i < n; i++) flap[i] = random.NextDouble() * 2 - 1; Low(flap, 7); Low(flap, 7); double rms = Rms(flap);
        for (int ear = 0; ear < 2; ear++) { var noise = new double[n]; for (int i = 0; i < n; i++) noise[i] = random.NextDouble() * 2 - 1; Low(noise, 420); Band(noise, 170, .5); double k = .035 / Rms(noise); for (int i = 0; i < n; i++) ears[ear][i] = noise[i] * k * Math.Exp(.5 * flap[i] / rms); }
        for (int run = 0; run < 26; run++) { int at = random.Next(n), many = 1 + (int)(5 * Math.Pow(random.NextDouble(), 2)); double loud = .30 * Math.Exp(.7 * Normal(random)); for (int m = 0; m < many; m++) { Burst(ears, at % n, loud * (.4 + .6 * random.NextDouble()), 1300 + 3600 * random.NextDouble(), .0006 + .0016 * random.NextDouble(), random.NextDouble(), random); at += (int)(Rate * (.012 + .09 * random.NextDouble())); } }
        double gain = .075 / Math.Sqrt((Math.Pow(Rms(ears[0]), 2) + Math.Pow(Rms(ears[1]), 2)) / 2); return Clip(ears, gain);
    }

    /// <summary>A drop on an ember: it bursts at once, then the water leaves as a hiss that falls and dies away.</summary>
    private static AudioClip Hiss(int seed)
    {
        var random = new Random(700 + seed); double last = .22 + .30 * random.NextDouble(); int n = (int)(Rate * (last * 2.2)); var ears = new[] { new double[n], new double[n] }; var spit = new double[n]; for (int i = 0; i < n; i++) spit[i] = random.NextDouble() * 2 - 1; Low(spit, 45); double rms = Rms(spit);
        for (int ear = 0; ear < 2; ear++) { var noise = new double[n]; for (int i = 0; i < n; i++) noise[i] = random.NextDouble() * 2 - 1; Band(noise, 4300 + 1500 * random.NextDouble(), .8); for (int i = 0; i < n; i++) { double t = i / (double)Rate; ears[ear][i] = noise[i] * Math.Min(1, t / .006) * Math.Exp(-t / last * 2.6) * Math.Exp(.45 * spit[i] / rms) * Math.Min(1, (n - i) / 900.0); } }
        double level = Rms(ears[0]); for (int m = 0; m < 9; m++) Burst(ears, (int)(Rate * last * .8 * Math.Pow(random.NextDouble(), 2)), level * 5 * random.NextDouble(), 2200 + 5000 * random.NextDouble(), .0006 + .001 * random.NextDouble(), random.NextDouble(), random);
        double peak = ears.Max(e => e.Max(Math.Abs)); return Clip(ears, .42 / peak);
    }

    private static readonly Lazy<(AudioClip Rub, AudioClip Breath, AudioClip Catch)> Making = new(() =>
    {
        // Dry wood on dry wood: a hoarse low band with a grain that comes and goes.
        AudioClip Rush(int seed, double seconds, double middle, double q, double second, double grain, double level)
        {
            var random = new Random(seed); int n = (int)(Rate * seconds), fade = Rate / 10; var rough = new double[n + fade]; for (int i = 0; i < rough.Length; i++) rough[i] = random.NextDouble() * 2 - 1; Low(rough, 60); double rms = Rms(rough); var ears = new[] { new double[n], new double[n] };
            for (int ear = 0; ear < 2; ear++) { var a = new double[n + fade]; for (int i = 0; i < a.Length; i++) a[i] = random.NextDouble() * 2 - 1; var b = (double[])a.Clone(); Band(a, middle, q); Band(b, second, 1.1); double ka = 1 / Rms(a), kb = .55 / Rms(b); for (int i = 0; i < a.Length; i++) a[i] = (a[i] * ka + b[i] * kb) * Math.Exp(grain * rough[i] / rms); for (int i = 0; i < n; i++) { double t = i < fade ? i / (double)fade : 1; ears[ear][i] = a[i] * Math.Sqrt(t) + (i < fade ? a[n + i] * Math.Sqrt(1 - t) : 0); } }
            return Clip(ears, level / Rms(ears[0]));
        }
        var burst = new Random(77); int m = (int)(Rate * 1.1); var wave = new[] { new double[m], new double[m] }; foreach (var ear in wave) { for (int i = 0; i < m; i++) ear[i] = burst.NextDouble() * 2 - 1; Low(ear, 520); double k = 1 / Rms(ear); for (int i = 0; i < m; i++) { double t = i / (double)Rate; ear[i] *= k * Math.Min(1, t / .07) * Math.Exp(-t / .26) * Math.Min(1, (m - i) / 2000.0); } }
        return (Rush(71, 2.1, 640, .8, 2300, .55, .10), Rush(72, 2.7, 900, .6, 3400, .16, .055), Clip(wave, .16));
    });

    private static AudioClip Chime()
    {
        int n = Rate * 5 / 4; var ears = new[] { new double[n], new double[n] };
        foreach (var (start, pitch) in new[] { (0.0, 523.25), (.13, 783.99) }) for (int i = (int)(start * Rate); i < n; i++) { double t = i / (double)Rate - start, s = Math.Min(1, t / .004) * (Math.Sin(Math.Tau * pitch * t) * Math.Exp(-t / .32) + .30 * Math.Sin(Math.Tau * pitch * 3.93 * t) * Math.Exp(-t / .07)) * Math.Min(1, (n - i) / 2000.0); ears[0][i] += s; ears[1][i] += s; }
        double peak = ears.Max(e => e.Max(Math.Abs)); return Clip(ears, .30 / peak);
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
