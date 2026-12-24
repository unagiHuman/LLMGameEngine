using System.Text;

namespace MeatVolumePrototype;

/// <summary>The sound without a loudspeaker: the numbers that follow, and a file to listen to.</summary>
internal static class SoundChecks
{
    public static bool Run(string path)
    {
        bool all = true; var text = new StringBuilder(); void Check(string what, bool ok, string detail) { all &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}: {detail}"; Console.WriteLine(line); text.AppendLine(line); }
        using var sound = new MeatSound(false); var heard = new List<short>(); int clipped = 0;
        (double Level, double Middle) Play(float seconds, float boiling, float smoke) { MeatHeat.Vent[] vents = boiling + smoke > 0 ? [new() { Contact = .005f, Boiling = boiling, Smoke = smoke }] : []; int from = heard.Count; for (int n = 0; n < seconds * 60; n++) { sound.Step(vents, 1 / 60f); var pcm = new short[1600]; clipped += sound.Mixer.Mix(pcm).ClippedSamples; heard.AddRange(pcm); } return Measure(heard, Math.Max(from, heard.Count - 96000)); }
        var before = Play(1, 0, 0); var strong = Play(4, .3f, 0); var weak = Play(4, .03f, .01f); var dry = Play(3, 0, .05f); var after = Play(2, 0, 0);
        Check("silent without heat", before.Level == 0 && after.Level < 1e-4, $"{before.Level:F5} before, {after.Level:F5} after");
        Check("more boiling is louder", strong.Level > 1.8 * weak.Level && weak.Level > dry.Level && dry.Level > .003, $"strong {Db(strong.Level)}, weak {Db(weak.Level)}, only browning {Db(dry.Level)}");
        Check("no clipping", clipped == 0, $"{clipped} samples, peak {heard.Max(s => Math.Abs((int)s)) / 32768.0:F2}"); Check("mostly high", strong.Middle is > 3000 and < 9000, $"half of the power lies above {strong.Middle:F0} Hz when strong, {weak.Middle:F0} Hz when weak");
        // Teeth. Chewing must be softer than the first bite, and a crust must sound brighter than raw meat.
        (double Level, double Middle) Teeth(bool first, float crust) { using var mouth = new MeatSound(false); var own = new List<short>(); for (int k = 0; k < 6; k++) { mouth.Chew(first, crust, .9f); for (int n = 0; n < 30; n++) { var pcm = new short[1600]; clipped += mouth.Mixer.Mix(pcm).ClippedSamples; own.AddRange(pcm); } } heard.AddRange(own); return Measure(own, 0); }
        clipped = 0; var bite = Teeth(true, .8f); var chew = Teeth(false, .8f); var raw = Teeth(true, 0); Check("biting and chewing", bite.Level > 1.3 * chew.Level && chew.Level > .004 && bite.Middle > 1.2 * raw.Middle && raw.Middle is > 300 and < 2500 && clipped == 0, $"bite {Db(bite.Level)}, half above {bite.Middle:F0} Hz; chewing {Db(chew.Level)}; raw bite {Db(raw.Level)}, half above {raw.Middle:F0} Hz; {clipped} samples clipped");
        MeatSound.Wave(path, heard); File.WriteAllText(Path.ChangeExtension(path, ".txt"), text.ToString()); return all;
        static string Db(double v) => $"{20 * Math.Log10(Math.Max(v, 1e-9)):F1} dB";
    }

    /// <summary>Loudness of the last stretch and the frequency that halves its power, from short plain Fourier sums.</summary>
    private static (double Level, double Middle) Measure(List<short> pcm, int from)
    {
        double sum = 0; for (int i = from; i < pcm.Count; i++) sum += Math.Pow(pcm[i] / 32768.0, 2); const int n = 1024; var power = new double[n / 2]; int blocks = 24, step = (pcm.Count - from - n * 2) / blocks / 2 * 2;
        for (int b = 0; b < blocks; b++) for (int k = 1; k < n / 2; k++) { double re = 0, im = 0; for (int i = 0; i < n; i++) { double s = pcm[from + b * step + i * 2] * (.5 - .5 * Math.Cos(Math.Tau * i / n)), a = Math.Tau * k * i / n; re += s * Math.Cos(a); im += s * Math.Sin(a); } power[k] += re * re + im * im; }
        double all = power.Sum(), run = 0; int at = 0; while (at < n / 2 - 1 && run < all / 2) run += power[at++]; return (Math.Sqrt(sum / (pcm.Count - from)), at * (double)MeatSound.Rate / n);
    }
}
