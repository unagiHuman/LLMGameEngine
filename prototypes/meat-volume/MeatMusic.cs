using Engine.Gameplay;

namespace MeatVolumePrototype;

public enum MusicScene { Off, Title, CookA, CookB, Serve }

/// <summary>All parts share the same transport. Changing rooms never starts a second clock.</summary>
public sealed class MeatMusic
{
    public const int Beat = 36000; // 80 bpm at the mixer
    private const int Hz = 9600, Pulse = Beat / 5;
    private static readonly Lazy<AudioClip>[] parts =
    [
        new(() => MeatSound.Group(50 + 0, () => [[Score(0)]])[0][0]), new(() => MeatSound.Group(50 + 1, () => [[Score(1)]])[0][0]), new(() => MeatSound.Group(50 + 2, () => [[Score(2)]])[0][0]),
        new(() => MeatSound.Group(50 + 3, () => [[Score(3)]])[0][0]), new(() => MeatSound.Group(50 + 4, () => [[Score(4)]])[0][0])
    ];
    /// <summary>Only the deer is played: the title and the second cooking tune are never heard there, and are not made.</summary>
    internal static bool Hunt;
    private static bool Heard(int part) => !Hunt || part is not (0 or 2);
    internal static void Prepare(int index) { if (Heard(index)) _ = parts[index].Value; }
    internal static IEnumerable<AudioClip> Tracks => parts.Where(p => p.IsValueCreated).Select(p => p.Value);
    private readonly AudioMixer mixer;
    private readonly bool device;
    private readonly bool[] running = new bool[5], has = new bool[5];
    private readonly int[] gains = new int[5];
    private readonly AudioVoiceHandle[] stems = new AudioVoiceHandle[5];
    private readonly float[] start = new float[4], levels = new float[4];
    private MusicScene next, active;
    private long due = long.MaxValue, fade = -Beat, last;
    private float busy, reduction;
    internal float Sizzle;
    private float Target => .22f * Math.Clamp((Sizzle - .18f) / .44f, 0, 1);
    internal long LastChange { get; private set; } = -1;
    internal MeatMusic(AudioMixer mixer, bool device)
    {
        this.mixer = mixer; this.device = device;
        mixer.AddBus("music");
        for (int i = 0; i < stems.Length; i++)
        {
            if (!(has[i] = Heard(i))) continue;
            stems[i] = mixer.Play(parts[i].Value, new(true, 0, "music"));
            if (!device) mixer.SetPaused(stems[i], true);
        }
    }

    public void Scene(MusicScene scene)
    {
        if (next == scene) return;
        next = scene;
        long now = mixer.Observation().MixedFrames;
        due = next == active ? long.MaxValue : (now + Beat - 1) / Beat * Beat;
        Update(now);
    }
    /// <summary>What is heard now; a change waits for the next beat.</summary>
    public MusicScene Now => active;
    public void Volume(float value) => mixer.SetBusGain("music", (int)(1000 * Math.Clamp(value, 0, 1)));
    public void Mute(bool muted) => mixer.SetBusMuted("music", muted);
    internal float Activity;
    // Pull hosts can skip silent parts and resume at their exact source frame.
    // With a live device, keep every part running to avoid a seek racing the audio thread.
    private void Gain(int i, int value, long now)
    {
        if (gains[i] == value || !has[i]) return;
        gains[i] = value;
        if (!device && running[i] != (value > 0))
        {
            running[i] = value > 0;
            if (running[i]) mixer.Seek(stems[i], (int)(now / 5 % parts[i].Value.FrameCount));
            mixer.SetPaused(stems[i], !running[i]);
        }
        mixer.SetGain(stems[i], value);
    }
    internal void Update(long frame)
    {
        long now = frame - frame % 240;
        if (now >= due)
        {
            levels.CopyTo(start, 0);
            active = next;
            LastChange = fade = due;
            due = long.MaxValue;
        }
        float x = Math.Clamp((now - fade) / (float)Beat, 0, 1);
        x = x * x * (3 - 2 * x);
        float seconds = (now - last) / 48000f;
        float target = Target;
        reduction += (target - reduction) * (1 - MathF.Exp(-seconds / (target > reduction ? .42f : 1.65f)));
        float trim = 1000 * (1 - reduction);
        for (int i = 0; i < 4; i++)
        {
            levels[i] = float.Lerp(start[i], (int)active == i + 1 ? 1 : 0, x);
            Gain(i, (int)(levels[i] * trim), frame);
        }
        busy += (Activity - busy) * (1 - MathF.Exp(-(now - last) / 48000f));
        Gain(4, (int)(trim * (levels[1] + levels[2]) * busy), frame);
        last = now;
    }

    // In pull mode subdivide fades on the absolute timeline, independent of callback length.
    internal int Block(long now, int count)
    {
        Update(now);
        long end = Math.Min(now + count, due);
        if (now < fade + Beat || MathF.Abs(busy - Activity) > .0001f || MathF.Abs(reduction - Target) > .00001f)
            end = Math.Min(end, now + 240 - now % 240);
        return (int)(end - now);
    }

    // Piano-key numbers. Open fifths, sixths and ninths leave space for the flute.
    private static readonly int[][] chords =
    [
        [38,45,54,57,64,66], [43,50,59,62,66,69], [35,42,50,57,62,66],
        [40,47,55,59,62,66], [45,52,57,59,64,69], [42,49,57,61,64,69]
    ];
    private static readonly int[][] path =
    [
        [0,1,0,4,2,3,1,0], [0,5,1,3,2,4,0,0], [1,4,2,5,3,1,4,4],
        [2,1,3,4,0,5,2,1], [3,2,1,0,5,3,4,4], [0,1,5,2,3,4,0,0]
    ];
    // A climbs in two short steps before settling; B leans on the off-beat and falls.
    // The same two calls trade instruments in the title and after serving.
    private static readonly int[] a = [69, 74, 78, 76, 74];
    private static readonly int[] b = [81, 78, 76, 71, 74];
    private static readonly double[] straight = [.5, 1, 2, 2.75, 3.5];
    private static readonly double[] swung = [2.0/3, 2, 8.0/3, 10.0/3, 4];

    private enum Wood { String, Flute, Block }
    private static AudioClip Score(int part)
    {
        int bars = part is 1 or 2 ? 48 : part == 4 ? 8 : 16;
        var wave = new float[bars * Pulse * 4];
        var plucks = new Dictionary<(int Key, int Samples, int Style),float[]>();
        var rand = new Random(472 + part);
        for (int bar = 0; bar < bars; bar++)
        {
            int phrase = bar / 8, j = bar % 8;
            int root = path[part == 2 ? (phrase + 3) % 6 : part == 3 ? 5 - phrase : phrase][j];
            int[] c = chords[root];
            void Note(double at, int key, double strength, double beats = 2.5, Wood instrument = Wood.String)
            {
                int pos = (int)Math.Round((bar * 4 + at) * Pulse);
                double amp = strength * (.89 + .17 * rand.NextDouble());
                if (instrument != Wood.String) { Tone(wave, pos, key, amp, beats, instrument, rand); return; }
                var id = (key, (int)(Pulse * beats), rand.Next(2));
                if (!plucks.TryGetValue(id, out var note))
                {
                    note = new float[id.Item2];
                    Tone(note, 0, key, 1, beats, instrument, rand);
                    plucks.Add(id, note);
                }
                for (int i = 0; i < note.Length; i++) wave[(pos+i) % wave.Length] += (float)amp * note[i];
            }
            void Call(bool rising, Wood voice, int variation, double gain, double pace = 1)
            {
                int[] notes = rising ? a : b;
                double[] rhythm = rising ? straight : swung;
                for (int k = 0; k < notes.Length; k++)
                {
                    int key = notes[k];
                    double at = rhythm[k] * pace;
                    if (k == 3 && variation % 3 == 1) key = rising ? 81 : 69;
                    if (k == 4 && variation % 3 == 2) key = rising ? 71 : 76;
                    if (k == 0 && variation % 2 != 0) at -= .16;
                    double length = k == 4 ? 1.42 : rhythm[k+1] * pace - at + .08;
                    double strength = gain * (k is 0 or 2 ? 1 : k == 3 ? .72 : .88);
                    Note(at, key, strength, voice == Wood.String ? 1.85 : length, voice);
                }
                if (variation % 4 == 3) Note(4.95, rising ? 69 : 78, gain * .38, 1.3);
            }
            if (part == 4)
            {
                if (j != 7) Note(1.5, 74, .40, .4, Wood.Block);
                if (j is 1 or 4 or 6) Note(3.25, 69, .29, .36, Wood.Block);
                continue;
            }
            if (part is 0 or 3)
            {
                bool title = part == 0;
                Note(0, c[0], .42); Note(title ? .31 : .065, c[2] + 12, .36);
                Note(title ? 1.5 : .14, c[4] + 12, .29);
                if (j % 2 == 0)
                {
                    bool up = (j == 0 || j == 6) == title;
                    bool plucked = (up == title) == (phrase == 0);
                    Call(up, plucked ? Wood.String : Wood.Flute, j / 2 + part + phrase * 4,
                        plucked ? .78 : .47, title ? .87 + phrase * .08 : 1.16 - phrase * .12);
                }
                else if (j != 7)
                {
                    Note(2.25, c[3]+12, .36, .68, Wood.Block);
                    Note(3, c[5]+12, .30);
                }
            }
            else if (part == 1)
            {
                if (j == 7 || j == 6 && phrase is 1 or 4) continue;
                Note(0, c[0], .48);
                Note(.32, c[2] + 12, .32);
                Note(1.5 + .016 * (bar % 3), c[3] + 12, .30);
                if (j != 6) Note(2, c[1], .33);
                if (j is 0 or 4) Call(true, Wood.String, phrase * 2 + j / 4, .84);
                else if (j == 2) Call(true, Wood.Flute, phrase + 1, .43, .92);
                else if (j != 6)
                {
                    Note(2.5, c[4] + 12, .52);
                    Note(3.5, c[5] + (phrase % 2 == 0 ? 0 : 12), .35);
                }
            }
            else
            {
                if (j == 3 || j == 7) continue;
                Note(0, c[0], .43, 3.4);
                Note(1.0 / 3, c[2] + 12, .53, .52, Wood.Block);
                if (j != 2) Note(2, c[3] + 12, .31);
                if (j is 0 or 4) Call(false, Wood.Flute, phrase * 2 + j / 4, .57);
                if (j == 5) Call(false, Wood.String, phrase + 2, .54, .82);
                if (j is 1 or 2 or 6)
                {
                    Note(4.0 / 3, c[4] + 12, .45);
                    Note(8.0 / 3, c[3] + 12, .50, .66, Wood.Block);
                    if (j == 2 && phrase % 2 == 0) Note(2, c[5] + 12, .32, 1.72, Wood.Flute);
                }
            }
        }
        // Reflections wrap with the score. Leave long rests intact, level the whole take.
        var pcm = new int[wave.Length];
        const int tail = 8093;
        var room = new float[tail + wave.Length];
        Array.Copy(wave, wave.Length-tail, room, 0, tail);
        Array.Copy(wave, 0, room, tail, wave.Length);
        double energy = 0;
        for (int i = 0; i < wave.Length; i++)
        {
            float Echo(int d) => room[i + tail - d];
            double s = wave[i] + .17 * Echo(569) - .12 * Echo(967) + .10 * Echo(1627)
                + .076 * Echo(2357) - .060 * Echo(3301) + .046 * Echo(4507)
                + .031 * Echo(5647) - .022 * Echo(6871) + .014 * Echo(8093);
            wave[i] = (float)s;
            energy += s * s;
        }
        double scale = (part == 4 ? .0032 : .0375) * Math.Sqrt(wave.Length / energy);
        double limit = part == 4 ? .033 : .155;
        for (int i = 0; i < pcm.Length; i++)
            pcm[i] = (int)(int.MaxValue * limit * Math.Tanh(wave[i] * scale / limit));
        return new(Hz, 1, pcm);
    }

    private static void Tone(float[] dst, int offset, int key, double gain, double beats, Wood wood, Random r)
    {
        double f = 440 * Math.Pow(2, (key - 69 + .048 * (r.NextDouble() - .5)) / 12);
        int length = (int)(Pulse * beats);
        double phase = 0, drift = r.NextDouble() * 6, breath = 0, prev = 0;
        double pick = .115 + r.NextDouble() * .09, air = 0;
        // Advance each damped mode by a complex rotation.
        Span<double> re = stackalloc double[16], im = stackalloc double[16];
        Span<double> cos = stackalloc double[16], sin = stackalloc double[16];
        int modes = 0;
        if (wood == Wood.String)
        {
            for (int h = 2; h <= 15 && f * h < 3050; h++)
            {
                double angle = Math.Tau * f * h * (1 + .00011 * h * h) / Hz;
                double damp = Math.Exp(-(2.4 + h * .86) / Hz);
                re[h] = 1.05 * Math.Sin(h * Math.PI * pick) / Math.Pow(h, .78)
                    * Math.Min(1, (3200 - h * f) / 900);
                im[h] = 0;
                cos[h] = damp * Math.Cos(angle);
                sin[h] = damp * Math.Sin(angle);
                modes = h;
            }
        }
        double bend = .016, puff = .43;
        double pitchDecay = Math.Exp(-15.0/Hz), airDecay = Math.Exp(-19.0/Hz);
        for (int i = 0; i < length; i++)
        {
            double t = i / (double)Hz, noise = r.NextDouble() * 2 - 1;
            breath += .58 * (noise - breath);
            air += .14 * (breath - air);
            double grain = breath - air;
            double s;
            if (wood == Wood.Flute)
            {
                double vibrato = Math.Sin(29 * t + drift) * Math.Min(1, t * 2);
                phase += Math.Tau * f / Hz * (1 - bend + .0036 * vibrato + .004 * breath);
                var (fundamental, quadrature) = Math.SinCos(phase);
                double second = 2 * fundamental * quadrature * Math.Cos(.4)
                    + (1 - 2 * fundamental * fundamental) * Math.Sin(.4);
                double third = fundamental * (3 - 4 * fundamental * fundamental);
                s = (.67 * fundamental + .23 * second + .115 * third + (.13 + puff) * grain)
                    * (.91 + .09 * Math.Sin(8.7 * t + drift)) * Math.Min(1, t * 13) * Math.Min(1, (length - i) / 1520.0);
                bend *= pitchDecay; puff *= airDecay;
            }
            else
            {
                phase = Math.Tau * f * t;
                if (wood == Wood.Block)
                    s = Math.Sin(phase) * Math.Exp(-14 * t) + .72 * Math.Sin(2.71 * phase) * Math.Exp(-25 * t)
                        + .35 * Math.Sin(4.16 * phase) * Math.Exp(-45 * t) + .84 * grain * Math.Exp(-103 * t);
                else
                {
                    // A second string beats against the first; upper modes damp faster.
                    s = (.76 * Math.Sin(phase) + .23 * Math.Sin(phase * 1.0036)) * Math.Exp(-2.95 * t);
                    for (int h = 2; h <= modes; h++)
                    {
                        s += im[h];
                        double x = re[h];
                        re[h] = x * cos[h] - im[h] * sin[h];
                        im[h] = x * sin[h] + im[h] * cos[h];
                    }
                    s += .15 * Math.Sin(Math.Tau * 182 * t) * Math.Exp(-23 * t)
                        + .55 * grain * Math.Exp(-69 * t);
                }
                s = (s + .055 * (noise - prev) * Math.Exp(-135 * t)) * Math.Min(1, i / 13.0);
            }
            prev = noise;
            dst[(offset + i) % dst.Length] += (float)(gain * s * Math.Min(1, (length - i) / 360.0));
        }
    }
}
