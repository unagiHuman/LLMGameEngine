using System.Buffers.Binary;
using Engine.Gameplay;
using Engine.Platform.Windows;

namespace MeatVolumePrototype;

/// <summary>
/// The sound of frying, made here and not recorded. Water that meets the hot plate boils in bubbles, and each bubble that bursts is one
/// short click; hundreds in a second are the sizzle. Loudness and kind follow the water that <see cref="MeatHeat"/> says boils away.
/// </summary>
public sealed partial class MeatSound : IDisposable
{
    public const int Rate = 48000;
    public readonly AudioMixer Mixer = new(Rate, 80); private readonly WindowsAudioOutput? output; private readonly AudioVoiceHandle fierce, gentle; private readonly Random random = new(9); private float loud, wet, popDue;
    public bool Muted { get; private set; }
    public float Loudness => loud;
    public string Status => output?.Observation() is { } o ? $"{o.Status}, {o.SubmittedBlocks} blocks sent, {o.CompletedBlocks} played{(o.Fault is null ? "" : ", " + o.Fault)}" : "no device";

    public MeatSound(bool device, bool muted = false)
    {
        pull = !device;
        Music = new MeatMusic(Mixer, device);
        Mixer.AddBus("events");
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
        Music.Sizzle = loud;
        Music.Activity = Math.Min(1, Math.Max(simmer, Math.Max(roar - .45f, loud)));
        long frame = Mixer.Observation().MixedFrames;
        Music.Update(frame);
        // Lift the body of the sizzle without making the driest contact loud.
        float knee = Math.Clamp((loud - .38f) / .28f, 0, 1);
        float power = float.Lerp(loud * (1.34f - .30f * loud), .98f + .05f * loud,
            knee * knee * (3 - 2 * knee));
        sizzlePeak = .165f * power * (MathF.Sqrt(wet) + MathF.Sqrt(1 - wet));
        if (ringing.Count != 0) Balance(frame);
        BedGain(fierce, (int)(1000 * power * MathF.Sqrt(wet)));
        BedGain(gentle, (int)(1000 * power * MathF.Sqrt(1 - wet)));
        // Now and then a larger bubble or a drop of fat bursts.
        popDue -= dt * loud * 5; if (popDue < 0 && loud > .03f) { popDue = -MathF.Log(1 - random.NextSingle()); Hit(Clips.Value.Pops[random.Next(Clips.Value.Pops.Length)], new(GainPermille: (int)(1000 * Math.Min(1, .35f + loud) * (.25f + .75f * random.NextSingle())))); }
    }
    private AudioVoiceHandle? blaze; private float roar;
    /// <summary>The fire burns on its own; every drop that falls into it hisses.</summary>
    public void Burn(MeatFire fire, float dt)
    {
        blaze ??= Mixer.Play(Camp.Value.Burning, new(Loop: true, GainPermille: 0)); float want = (.90f + .05f * Math.Min(2, fire.Blaze)) * MathF.Sqrt(fire.Wild ? fire.WoodFire : fire.Strength); roar += (want - roar) * (1 - MathF.Exp(-dt / .12f)); BedGain(blaze.Value, (int)(1000 * Math.Clamp(roar, 0, 1)));
        foreach (float grams in fire.Heard) Hit(Camp.Value.Hiss[random.Next(6)], new(GainPermille: (int)(1000 * Math.Min(1, .30f + grams * 14) * (.7f + .3f * random.NextSingle())))); fire.Heard.Clear();
    }
    private AudioVoiceHandle? rub, blow; private float rubs, blows; private MeatKindle.Step heardOf;
    /// <summary>The spindle grates while it turns, breath rushes into the nest, and the nest bursts into flame.</summary>
    internal void Kindle(MeatKindle k, float dt)
    {
        bool starting = rub is null;
        rub ??= Mixer.Play(Making.Value.Rub, new(Loop: true, GainPermille: 0)); blow ??= Mixer.Play(Making.Value.Breath, new(Loop: true, GainPermille: 0)); float ease = 1 - MathF.Exp(-dt / .03f);
        if (starting) Balance(Mixer.Observation().MixedFrames);
        rubs += ((k.Now == MeatKindle.Step.Drill ? Math.Min(1, MathF.Abs(k.Speed) / 1.3f) * (.55f + .45f * Math.Clamp((k.Tip - 100) / 300, 0, 1)) : 0) - rubs) * ease; blows += ((k.Now == MeatKindle.Step.Blow ? k.Breath : 0) - blows) * ease; BedGain(rub.Value, (int)(1000 * rubs)); BedGain(blow.Value, (int)(1000 * Math.Clamp(blows, 0, 1)));
        if (heardOf != k.Now) { if (k.Now == MeatKindle.Step.Lay) Hit(Making.Value.Catch, new(GainPermille: 820 + 50 * random.Next(3))); heardOf = k.Now; }
    }
    /// <summary>Teeth: the first bite tears, later ones only chew. A browned outside crackles, the inside is soft and wet.</summary>
    public void Chew(bool first, float crust, float juice)
    {
        var random = this.random; float crisp = Math.Clamp(crust * 1.3f, 0, 1.2f) * (first ? 1 : .45f), soft = (first ? .85f : .55f) * (.5f + .5f * juice) * (1 - .3f * Math.Clamp(crust, 0, 1));
        if (crisp > .05f) Hit(Teeth.Value.Crisp[random.Next(4)], new(GainPermille: (int)(1000 * crisp * .75f))); Hit((first ? Teeth.Value.Tear : Teeth.Value.Wet)[random.Next(4)], new(GainPermille: (int)(1000 * soft)));
    }
    private static readonly Lazy<AudioClip[]> Stick = new(() => Group(1, () => [[.. Enumerable.Range(0, 9).Select(i => Squash(21 + i, i < 3 ? .11 : i < 6 ? .08 : .14, (i < 3 ? 520 : i < 6 ? 760 : 170) * (.93 + .07 * (i % 3)), .8, .34))]])[0]);
    /// <summary>A pointed stick goes in through the skin (1), comes out (2), or is set into the ground (3).</summary>
    public void Stab(int what) => Hit(Stick.Value[(Math.Clamp(what, 1, 3) - 1) * 3 + Cycle(30 + Math.Clamp(what, 1, 3))], new(GainPermille: 850));
    private static readonly Lazy<(AudioClip[] Draw, AudioClip[] Rock)> Knife = new(() => Group(2, () => [[.. Enumerable.Range(0, 4).Select(Drawn)], [Struck(0), Struck(1), Struck(2)]]) is var g ? (g[0], g[1]) : default);
    /// <summary>A sharp blade drawn through raw meat, and its edge that comes to rest on the rock.</summary>
    public void Slice() => Hit(Knife.Value.Draw[random.Next(4)], new(GainPermille: 900));
    /// <summary>The edge strikes a bone and stops: a dull knock with a little steel in it.</summary>
    public void Bone() { Hit(Knife.Value.Rock[Cycle(34)], new(GainPermille: 520)); Hit(Stick.Value[6 + Cycle(33)], new(GainPermille: 1000)); }
    /// <summary>Hide that comes off the meat: small wet threads give way.</summary>
    public void Peel(float loud) => Hit(Teeth.Value.Tear[random.Next(4)], new(GainPermille: (int)(1000 * Math.Clamp(loud, .1f, .8f))));
    public void Rock() => Hit(Knife.Value.Rock[Cycle(34)], new(GainPermille: 750));
    private static readonly Lazy<AudioClip> Rasp = new(SawStroke);
    internal void Saw() => Hit(Rasp.Value, new(GainPermille: 770));
    private static AudioClip SawStroke()
    {
        var grain = new Random(209);
        int n = Rate * 2 / 5;
        var ears = new[] { new double[n], new double[n] };
        var drag = new double[n];
        for (int i = 0; i < n; i++) drag[i] = grain.NextDouble() * 2 - 1;
        Band(drag, 880, .77);
        double body = .65 / Rms(drag);
        foreach (var ear in ears)
        {
            for (int i = 0; i < n; i++) ear[i] = grain.NextDouble() * 2 - 1;
            Band(ear, 3380, 1.2);
            double grit = .80 / Rms(ear);
            for (int i = 0; i < n; i++)
            {
                double phase = Math.Tau * i / n, speed = Math.Abs(Math.Sin(phase));
                double teeth = .72 + .28 * Math.Cos(Math.Tau * 22 * Math.Cos(phase));
                ear[i] = (drag[i] * body + grit * ear[i] * speed) * speed * teeth * (i < n / 2 ? 1 : .78);
            }
        }
        return Clip(ears, .72 / ears.Max(e => e.Max(Math.Abs)));
    }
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
    private static AudioClip Struck(int v)
    {
        var random = new Random(540 + v); int n = Rate / 5; var ears = new[] { new double[n], new double[n] }; Burst(ears, 10, 1, 210, .012, .5, random); foreach (var (pitch, strong, last) in new[] { (1730.0, .55, .009), (2960.0, .40, .014), (4870.0, .22, .010) }) Burst(ears, 10, strong, pitch * (.94 + .06 * v), last, .5, random);
        double peak = ears.Max(e => e.Max(Math.Abs)); return Clip(ears, .6 / peak);
    }
    /// <summary>Two warm notes for meat done just right.</summary>
    public void Praise() => Hit(Teeth.Value.Bell[Cycle(35)], new(GainPermille: 600));
    /// <summary>The device in use, for an iPhone that has to pause it for a call.</summary>
    public static WindowsAudioOutput? Playing { get; private set; }
    public void Dispose() { if (Playing == output) Playing = null; output?.Dispose(); }

    /// <summary>For checks and films: the next stretch of sound, without a device.</summary>
    public short[] Take(int frames) { var pcm = new short[frames * 2]; Mix(pcm); return pcm; }

    public static void Wave(string path, IReadOnlyCollection<short> stereo)
    {
        using var file = File.Create(path); var head = new byte[44]; "RIFF"u8.CopyTo(head); BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(4), 36 + stereo.Count * 2); "WAVEfmt "u8.CopyTo(head.AsSpan(8)); BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(16), 16); head[20] = 1; head[22] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(24), Rate); BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(28), Rate * 4); head[32] = 4; head[34] = 16; "data"u8.CopyTo(head.AsSpan(36)); BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(40), stereo.Count * 2); file.Write(head);
        var body = new byte[stereo.Count * 2]; int at = 0; foreach (short s in stereo) { BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan(at), s); at += 2; } file.Write(body);
    }

    // ---- making the clips ------------------------------------------------------------------------------------------

    private static readonly Lazy<(AudioClip Fierce, AudioClip Gentle, AudioClip[] Pops)> Clips = new(() =>
    {
        var all = Group(3, () => [[Boil(1, 6.1f, 2600, .9f, .119f), Boil(2, 7.3f, 420, .32f, .119f)],
            [.. Enumerable.Range(0, 10).Select(Pop)]]);
        return (all[0][0], all[0][1], all[1]);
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
        double gain = level / Math.Sqrt((Math.Pow(Rms(ears[0]), 2) + Math.Pow(Rms(ears[1]), 2)) / 2); return Clip(ears, gain, .165);
    }

    private static readonly Lazy<(AudioClip[] Crisp, AudioClip[] Tear, AudioClip[] Wet, AudioClip[] Bell)> Teeth = new(() => Group(4, () => [[.. Enumerable.Range(0, 4).Select(Crunch)], [.. Enumerable.Range(0, 4).Select(n => Squash(n, .26, 1100, .9, .34))], [.. Enumerable.Range(4, 4).Select(n => Squash(n, .19, 620, .7, .26))], [Chime(0), Chime(1), Chime(2)]]) is var g ? (g[0], g[1], g[2], g[3]) : default);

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

    private static readonly Lazy<(AudioClip Burning, AudioClip[] Hiss)> Camp = new(() =>
        Group(5, () => [[Embers()], [.. Enumerable.Range(0, 6).Select(Hiss)]]) is var g ? (g[0][0], g[1]) : default);

    /// <summary>A small wood fire: a soft low flutter of flames, and dry wood that cracks now and then, often in little runs.</summary>
    private static AudioClip Embers()
    {
        int n = Rate * 9; var random = new Random(61); var ears = new[] { new double[n], new double[n] }; var flap = new double[n]; for (int i = 0; i < n; i++) flap[i] = random.NextDouble() * 2 - 1; Low(flap, 7); Low(flap, 7); double rms = Rms(flap);
        for (int ear = 0; ear < 2; ear++) { var noise = new double[n]; for (int i = 0; i < n; i++) noise[i] = random.NextDouble() * 2 - 1; Low(noise, 285); Band(noise, 157, .57); double k = .035 / Rms(noise); for (int i = 0; i < n; i++) ears[ear][i] = noise[i] * k * Math.Exp(.5 * flap[i] / rms); }
        for (int run = 0; run < 26; run++) { int at = random.Next(n), many = 1 + (int)(5 * Math.Pow(random.NextDouble(), 2)); double loud = .30 * Math.Exp(.7 * Normal(random)); for (int m = 0; m < many; m++) { Burst(ears, at % n, loud * (.4 + .6 * random.NextDouble()), 1300 + 3600 * random.NextDouble(), .0006 + .0016 * random.NextDouble(), random.NextDouble(), random); at += (int)(Rate * (.012 + .09 * random.NextDouble())); } }
        // Centre part of the flame so a mono speaker retains the low flutter.
        for (int i = 0; i < n; i++)
        {
            double mid = .5 * (ears[0][i] + ears[1][i]);
            for (int e = 0; e < 2; e++) ears[e][i] = .73 * ears[e][i] + .27 * mid;
        }
        double gain = .105 / Math.Sqrt((Math.Pow(Rms(ears[0]), 2) + Math.Pow(Rms(ears[1]), 2)) / 2); return Clip(ears, gain, .184);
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
            return Clip(ears, level * .65 / Rms(ears[0]), .07);
        }
        var burst = new Random(77); int m = (int)(Rate * 1.1); var wave = new[] { new double[m], new double[m] }; foreach (var ear in wave) { for (int i = 0; i < m; i++) ear[i] = burst.NextDouble() * 2 - 1; Low(ear, 520); double k = 1 / Rms(ear); for (int i = 0; i < m; i++) { double t = i / (double)Rate; ear[i] *= k * Math.Min(1, t / .07) * Math.Exp(-t / .26) * Math.Min(1, (m - i) / 2000.0); } }
        return (Rush(71, 2.1, 640, .8, 2300, .55, .10), Rush(72, 2.7, 900, .6, 3400, .16, .055), Clip(wave, .16));
    });

    private static AudioClip Chime(int v)
    {
        int n = Rate * 5 / 4; var ears = new[] { new double[n], new double[n] };
        foreach (var (start, pitch) in new[] { (0.0, 440.0), (.12 + .013 * v, 659.25) }) for (int i = (int)(start * Rate); i < n; i++) { double t = i / (double)Rate - start, s = Math.Min(1, t / .004) * (Math.Sin(Math.Tau * pitch * t) * Math.Exp(-t / .32) + .30 * Math.Sin(Math.Tau * pitch * (3.88 + .04 * v) * t) * Math.Exp(-t / .07)) * Math.Min(1, (n - i) / 2000.0); ears[0][i] += s; ears[1][i] += s; }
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
    private static AudioClip Clip(double[][] ears, double gain, double ceiling = .24)
    {
        // Rare peaks bend softly instead of clipping.
        int n = ears[0].Length; var pcm = new int[n * 2]; for (int i = 0; i < n; i++) for (int e = 0; e < 2; e++) pcm[i * 2 + e] = (int)(ceiling * Math.Tanh(ears[e][i] * gain / ceiling) * int.MaxValue); return Remember(new(Rate, 2, pcm));
    }

    // Controls and pull output. The SDK device uses Step for envelope updates.
    public MeatMusic Music { get; }
    public void EffectsVolume(float value)
    {
        effects = Math.Clamp(value, 0, 1);
        Mixer.SetBusGain("main", (int)(1000 * effects));
        Balance(Mixer.Observation().MixedFrames);
    }
    public void MuteEffects(bool muted)
    {
        Mixer.SetBusMuted("main", muted);
        Mixer.SetBusMuted("events", muted);
    }
    public AudioMixResult Mix(Span<short> stereo)
    {
        if (stereo.Length < 2 || stereo.Length % 2 != 0) throw new ArgumentException(nameof(stereo));
        long now = Mixer.Observation().MixedFrames;
        if (pull && pending.Count != 0)
        {
            if (pendingAt == now && pending.Count >= 3) Combine(now);
            pending.Clear();
        }
        int peak = 0, clipped = 0, frames = stereo.Length / 2;
        while (stereo.Length > 0)
        {
            int n = Music.Block(now, Math.Min(8192, stereo.Length / 2));
            var result = Mixer.Mix(stereo[..(2 * n)]);
            peak = Math.Max(peak, result.Peak);
            clipped += result.ClippedSamples;
            now = result.TotalFrames;
            stereo = stereo[(2 * n)..];
        }
        return new(frames, peak, clipped, now);
    }

    // Reserve headroom for the continuous beds, then share the remaining peak among overlapping hits.
    private void BedGain(AudioVoiceHandle voice, int gain)
    {
        Mixer.SetGain(voice, gain);
        Mixer.SetPaused(voice, gain == 0);
    }
    // Worst case: music .155 + wood .033, sizzle .165 * 1.06 * sqrt(2),
    // fire .184, forest .016. Keep further space for the kettle and fire drill.
    private float sizzlePeak;
    private float eventRoom => Math.Min(.25f, .497f - sizzlePeak
        - (small.HasValue ? .085f : 0) - (rub.HasValue ? .07f : 0));
    private float effects = 1;
    private readonly List<(long End, float Peak)> ringing = new(64);
    private void Balance(long now)
    {
        float sum = 0;
        for (int i = ringing.Count - 1; i >= 0; i--)
            if (ringing[i].End <= now) ringing.RemoveAt(i); else sum += ringing[i].Peak;
        Mixer.SetBusGain("events", (int)(1000 * effects * Math.Min(1, eventRoom / Math.Max(.01f, sum))));
    }
    private void Hit(AudioClip clip, AudioPlayOptions options)
    {
        long now = Mixer.Observation().MixedFrames;
        Balance(now);
        if (ringing.Count >= 64) return;
        int gain = Math.Clamp(options.GainPermille, 0, 1100);
        long duration = (long)clip.FrameCount * Rate / clip.SampleRate;
        ringing.Add((now + duration, .24f * gain / 1000));
        Balance(now);
        var handle = Mixer.Play(clip, new(GainPermille: gain, Bus: "events"));
        if (pull && clip.SampleRate == 24000 && clip.Channels == 1)
        {
            if (pendingAt != now) pending.Clear();
            pendingAt = now;
            pending.Add((clip, gain, handle));
        }
        ringing[^1] = (Mixer.Observation().MixedFrames + duration, .24f * gain / 1000);
    }

    // Only the pull host owns the cursor. Merge simultaneous mono hits before their
    // first sample. Allow overlapping short groups, leaving a slot for a big burst.
    private readonly bool pull;
    private long pendingAt;
    private const int Slots = 4, GroupBytes = 24000 * 4 * 13 / 10;
    private readonly long[] combinedUntil = new long[Slots];
    private readonly List<(AudioClip Clip, int Gain, AudioVoiceHandle Voice)> pending = new(64);
    internal int CombinedVoices { get; private set; }
    internal const int ExtraPcmLimit = Slots * GroupBytes;
    private void Combine(long now)
    {
        int slot = pending.Count >= 8 ? 0 : 1;
        while (slot < Slots && combinedUntil[slot] > now) slot++;
        if (slot == Slots) return;
        int n = 0;
        foreach (var item in pending) n = Math.Max(n, item.Clip.FrameCount);
        if (n * 4 > GroupBytes) return;
        var sums = new long[n];
        foreach (var item in pending)
        {
            var q = item.Clip.CopyPcmQ31();
            for (int i = 0; i < q.Length; i++) sums[i] += (long)q[i] * item.Gain;
        }
        var pcm = new int[n];
        for (int i = 0; i < n; i++)
        {
            long sample = sums[i] / 4000;
            if (sample is < int.MinValue or > int.MaxValue) return;
            pcm[i] = (int)sample;
        }
        var merged = new AudioClip(24000, 1, pcm);
        foreach (var item in pending) Mixer.Stop(item.Voice);
        Mixer.Play(merged, new(GainPermille: 4000, Bus: "events"));
        CombinedVoices += pending.Count;
        combinedUntil[slot] = now + 2L * n;
    }

    private enum Cue
    {
        Meat, Mushroom, Greens, Stone, Grate, Hot, Dish, Flip, Handle, Pot, Plunge, Stir,
        Salt, Miso, Pepper, Carry, Land, Guest, One, Two, Three, Four, Five, Page, Press, Deny
    }
    private readonly int[] cycles = new int[40];
    private int Cycle(int i) => cycles[i] = (cycles[i] + 1) % 3;
    private static readonly Lazy<AudioClip[]>[] sets = Enumerable.Range(0, (int)Cue.Deny + 1)
        .Select(i => new Lazy<AudioClip[]>(() => Group(20 + i, () => [[Make((Cue)i, 0), Make((Cue)i, 1), Make((Cue)i, 2)]])[0])).ToArray();
    private readonly long[] again = new long[sets.Length];
    /// <summary>For the checks: the names of the short sounds as they begin.</summary>
    public List<string>? Told { get; set; }
    private void Play(Cue cue, int gain = 900, int gap = 0)
    {
        int i = (int)cue;
        long at = Mixer.Observation().MixedFrames;
        if (at < again[i]) return;
        again[i] = at + gap * 48; Told?.Add(cue.ToString());
        Hit(sets[i].Value[Cycle(i)], new(GainPermille: gain));
    }
    public void PickMeat() => Play(Cue.Meat);
    public void PickMushroom() => Play(Cue.Mushroom);
    public void PickGreens() => Play(Cue.Greens);
    public void OnStone() => Play(Cue.Stone);
    internal void Dig() { Play(Cue.Meat, 800); Play(Cue.Pepper, 650); }
    internal void Steam() => Hit(Camp.Value.Hiss[random.Next(6)], new(GainPermille: 920));
    public void OnGrate(bool hot) => Play(hot ? Cue.Hot : Cue.Grate);
    public void OnDish() => Play(Cue.Dish);
    public void Flip() => Play(Cue.Flip);
    public void LiftPot() => Play(Cue.Handle);
    public void SetPot() => Play(Cue.Pot);
    public void IntoPot() => Play(Cue.Plunge);
    public void Stir() => Play(Cue.Stir, 750, 320);
    public void Salt() => Play(Cue.Salt, 780, 160);
    public void Miso() => Play(Cue.Miso, 800, 225);
    public void Sansho() => Play(Cue.Pepper, 800, 190);
    public void LiftPlate() => Play(Cue.Carry);
    public void SetPlate() => Play(Cue.Land);
    public void Serve() => Play(Cue.Guest);
    public void Star(int count) => Play(Cue.One + Math.Clamp(count, 1, 5) - 1, 740);
    public void TurnPage() => Play(Cue.Page, 700);
    public void Button() => Play(Cue.Press, 550);
    public void Cannot() => Play(Cue.Deny, 440, 200);

    private AudioVoiceHandle? wind, small, large;
    private static readonly Lazy<AudioClip> night = new(() => Group(6, () => [[Bed(0)]])[0][0]), low = new(() => Group(7, () => [[Bed(1)]])[0][0]), high = new(() => Group(8, () => [[Bed(2)]])[0][0]);
    private float simmer;
    public void Forest(float level)
    {
        wind ??= Mixer.Play(night.Value, new(true, 0));
        BedGain(wind.Value, (int)(1000 * Math.Clamp(level, 0, 1)));
    }
    public void Simmer(float fizz, float dt)
    {
        if (small is null && fizz <= 0) return;
        if (small is null)
        {
            small = Mixer.Play(low.Value, new(true, 0));
            Balance(Mixer.Observation().MixedFrames);
        }
        large ??= Mixer.Play(high.Value, new(true, 0));
        simmer += (Math.Clamp(fizz, 0, 1) - simmer) * (1 - MathF.Exp(-dt * 5));
        float strong = Math.Clamp((simmer - .28f) / .72f, 0, 1);
        BedGain(small.Value, (int)(1000 * Math.Min(1, simmer * 4) * (1 - strong)));
        BedGain(large.Value, (int)(1000 * strong));
    }

    // The console can warm one group per loading tick. Count only retained PCM, including the old clips.
    private static long stored;
    internal static AudioClip Remember(AudioClip clip) { stored += clip.PcmBytes; return clip; }
    public static long PcmBytes => stored + MeatMusic.Tracks.Sum(t => t.PcmBytes);
    /// <summary>Sounds that are made together, under a number of their own. A page lets its helpers make them.</summary>
    internal static AudioClip[][] Group(int number, Func<AudioClip[][]> make) =>
#if WEB
        MeatAhead.Sounds(number, make);
    /// <summary>For the helpers of the page: everything that <see cref="Prepare"/> makes, and the sizzle that the first picture asks for; the longest first.</summary>
    internal static readonly Action[] Parts = [() => _ = Clips.Value, () => _ = Camp.Value, () => MeatMusic.Prepare(1), () => MeatMusic.Prepare(3), () => MeatMusic.Prepare(4), () => _ = Knife.Value, () => _ = Teeth.Value, () => _ = Stick.Value, () => _ = night.Value, () => _ = low.Value, () => _ = high.Value, .. sets.Select(bank => new Action(() => _ = bank.Value))];
#else
        make();
#endif
    public static IEnumerable<string> Prepare()
    {
        for (int i = 0; i < 5; i++) { MeatMusic.Prepare(i); yield return "music-" + i; }
        _ = Clips.Value; yield return "sizzle";
        _ = Camp.Value; yield return "fire";
        if (!MeatMusic.Hunt) _ = Making.Value; yield return "kindle";
        _ = Knife.Value; _ = Stick.Value; _ = Teeth.Value; yield return "tools";
        foreach (var bank in sets) { _ = bank.Value; yield return "event"; }
        _ = low.Value; _ = high.Value; yield return "pot";
        _ = night.Value; yield return "forest";
    }

    // Short gestures: combine a rubbing surface, damped modes and individual grains.
    private sealed class Body(double seconds, int seed)
    {
        private const int Fs = 24000;
        internal readonly Random R = new(seed);
        private readonly double[] a = new double[(int)(seconds * Fs)];
        internal void Ring(double at, double hz, double amp, double decay, double bend = 0)
        {
            int n = (int)(at * Fs);
            double phase = 0, k = Math.Exp(-1 / (decay * Fs)), pitch = Math.Tau * hz / Fs;
            for (int i = 0; i < 7 * decay * Fs && i < a.Length; i++)
            {
                phase += pitch * (1 + bend * i / (decay * Fs));
                a[(n + i) % a.Length] += amp * Math.Sin(phase) * Math.Min(1, i / 9.0);
                amp *= k;
            }
        }
        internal void Rub(double at, double duration, double hz, double amp, double attack = .15)
        {
            double l = 0, b = 0, f = 2 * Math.Sin(Math.PI * hz / Fs);
            int n = (int)(at * Fs);
            for (int i = 0; i < duration * Fs; i++)
            {
                double u = i / (duration * Fs);
                l += f * b;
                b += f * (R.NextDouble() * 2 - 1 - l - .47 * b);
                a[(n + i) % a.Length] += b * amp * Math.Min(u / attack, (1 - u) / (1 - attack));
            }
        }
        internal void Grains(double at, int count, double duration, double hz, double amp, double decay)
        {
            for (int i = 0; i < count; i++)
            {
                double p = R.NextDouble();
                Ring(at + p * duration, hz * (.65 + .72 * R.NextDouble()), amp * (.2 + R.NextDouble()) * (1 - p * .7), decay, .032);
            }
        }
        internal AudioClip Finish(double target, double top, bool loop = false)
        {
            double gain = target / Rms(a);
            var pcm = new int[a.Length];
            for (int i = 0; i < pcm.Length; i++)
            {
                double edge = loop ? 1 : Math.Min(1, Math.Min(i / 28.0, (pcm.Length - 1 - i) / 420.0));
                pcm[i] = (int)(int.MaxValue * top * Math.Tanh(a[i] * gain * edge / top));
            }
            int length = pcm.Length;
            if (!loop)
                while (length > 2 && Math.Abs(pcm[length-2]) < 32768 && Math.Abs(pcm[length-1]) < 32768) length--;
            return Remember(new(Fs, 1, pcm.AsSpan(0,length)));
        }
    }

    private static AudioClip Make(Cue cue, int v)
    {
        var a = new Body(cue switch {
            Cue.Guest => 1.3, >= Cue.One and <= Cue.Five => .75, Cue.Stir or Cue.Hot => .61,
            Cue.Pot or Cue.Handle or Cue.Page or Cue.Plunge => .48, Cue.Press or Cue.Deny => .19, _ => .31
        }, 801 + 13 * (int)cue + v);
        double d = .928 + v * .071, t = .014 + .004 * v;
        void Wood(double at, double f)
        {
            a.Ring(at, f * d, .85, .031, -.014); a.Ring(at, f * d * 2.54, .37, .016);
            a.Rub(at, .045, 940 * d, .27);
        }
        void Steel(double at)
        {
            a.Ring(at, 284 * d, .65, .078); a.Ring(at, 712 * d, .41, .084);
            a.Ring(at, 1223 * d, .32, .07); a.Ring(at, 2530 * d, .21, .028);
        }
        void Water(double at, int drops)
        {
            a.Rub(at, .22, 485 * d, .66, .35);
            for (int i = 0; i < drops; i++) a.Ring(at + a.R.NextDouble() * .24, 330 + a.R.NextDouble() * 960, .32, .018, .16);
        }
        void Bell(double at, double f)
        {
            a.Ring(at, f, .75, .132, -.0007); a.Ring(at, f * (2.003 + .003 * v), .22, .085);
            a.Ring(at, f * 3.94, .11, .045); a.Rub(at, .026, 1340 * d, .22);
        }
        switch (cue)
        {
            case Cue.Meat: a.Rub(0, .17, 383 * d, 1, .61); a.Grains(.076, 12, .12, 860, .27, .006); a.Ring(.13, 156 * d, .53, .02, .1); break;
            case Cue.Mushroom: a.Rub(0, .12, 994 * d, .64, .48); Wood(.059, 386); a.Grains(.07, 11, .077, 2100, .22, .001); break;
            case Cue.Greens: a.Rub(0, .18, 3240 * d, .35, .6); a.Rub(.11, .14, 1980, .37); a.Grains(.04, 43, .16, 4430, .22, .002); break;
            case Cue.Stone: a.Ring(.002, 128 * d, .91, .039, -.08); a.Rub(0, .115, 570, 1); a.Grains(t, 9, .053, 2500, .29, .003); break;
            case Cue.Grate:
            case Cue.Hot:
                Wood(0, 184); Wood(t, 265); a.Rub(0, .12, 550, .75);
                if (cue == Cue.Hot) { a.Rub(.01, .46, 4070, .27, .035); a.Grains(.012, 270, .45, 4710, .27, .0015); }
                break;
            case Cue.Dish: Wood(.006, 330); a.Rub(0, .107, 320, .8); a.Ring(.025, 142 * d, .5, .042); break;
            case Cue.Flip: a.Rub(0, .17, 1680 * d, .42, .58); a.Rub(.13, .14, 326, 1); a.Grains(.14, 45, .14, 3700, .35, .002); break;
            case Cue.Handle: a.Rub(0, .16, 860, .35, .61); Steel(.05); Steel(.11 + t); Water(.17, 3); break;
            case Cue.Pot: a.Ring(.001, 98 * d, 1.4, .046); Steel(0); Steel(t); a.Rub(.016, .16, 213, .66); break;
            case Cue.Plunge: a.Ring(.02, 153 * d, 1, .041, .27); Water(.034, 14); a.Grains(.04, 45, .15, 2860, .18, .003); break;
            case Cue.Stir: Water(0, 8); a.Rub(t, .4, 782, .17, .48); Water(.24, 10); a.Ring(.28, 728 * d, .23, .041); break;
            case Cue.Salt: a.Grains(.002, 143, .22, 6050, .54, .0012); a.Rub(0,.173, 3850, .12); break;
            case Cue.Miso: a.Rub(0, .22, 461 * d, 1, .4); a.Ring(.09, 216 * d, .49, .026, -.06); a.Grains(.058, 19, .09, 1170, .23, .004); break;
            case Cue.Pepper: a.Grains(.005, 46, .19, 2430, .46, .0021); a.Rub(t, .092, 1780, .38); a.Rub(.112, .14, 2710, .26); break;
            case Cue.Carry: a.Rub(0, .18, 586 * d, .65, .6); Wood(.103, 236); break;
            case Cue.Land: Wood(.003, 172); Wood(t + .011, 232); a.Ring(.003, 94 * d, .73, .051); break;
            case Cue.Guest: Wood(.002, 196); Bell(.09, 293.665); Bell(.21 + t, 440); Bell(.44, 554.365); break;
            case Cue.Page: a.Rub(0, .25, 1670 * d, .5, .82); a.Rub(.13, .26, 2850, .27); a.Grains(.09, 44, .19, 3820, .15, .002); a.Rub(.224, .134, 452, .53); break;
            case Cue.Press: Wood(.001, 498); a.Ring(t, 1300 * d, .26, .009); break;
            case Cue.Deny: Wood(0, 228); Wood(.07 + t, 167); break;
            default: double[] stars = [440, 554.365, 659.255, 739.989, 880]; Bell(0, stars[cue - Cue.One]); break;
        }
        return a.Finish(.062, .21);
    }

    private static AudioClip Bed(int kind)
    {
        double seconds = kind == 0 ? 12.7 : kind == 1 ? 5.3 : 4.7;
        var a = new Body(seconds, 900 + kind);
        if (kind == 0)
        {
            for (int i = 0; i < 13; i++) a.Rub(i * .97, 3.06, 202 + a.R.Next(212), .53, .48);
            for (int i = 0; i < 9; i++)
            {
                double start = a.R.NextDouble() * seconds, f = 3050 + a.R.Next(980);
                for (int k = 0; k < 4 + i % 4; k++)
                    a.Ring(start + k * .061, f, .074, .018, .009);
            }
            return a.Finish(.003, .016, true);
        }
        for (int i = 0; i < 24; i++) a.Rub(i * seconds / 24, .57, 245 + a.R.Next(406), .33, .5);
        for (int i = 0; i < (kind == 1 ? 43 : 318); i++)
        {
            double at = a.R.NextDouble() * seconds;
            a.Ring(at, 174 + a.R.Next(522), .32 + .46 * a.R.NextDouble(), .011 + .011 * a.R.NextDouble(), .21);
            a.Grains(at, 3, .041, 1730, .1, .002);
        }
        return a.Finish(kind == 1 ? .011 : .036, .085, true);
    }
}
