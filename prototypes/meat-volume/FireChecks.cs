using System.Numerics;
using System.Text;

namespace MeatVolumePrototype;

/// <summary>Numerical checks of roasting over embers. No GPU.</summary>
public static class FireChecks
{
    public static bool Run(string? report)
    {
        var text = new StringBuilder(); bool all = true; object gate = new();
        void Check(string name, bool ok, string detail) { lock (gate) { all &= ok; string s = $"{(ok ? "ok  " : "FAIL")} {name}: {detail}"; Console.WriteLine(s); text.AppendLine(s); } }
        Parallel.Invoke(
        () => {
            // Ninety seconds on the grate: green sticks stay cool and keep the glow off, the embers brown what lies between, and every gram of juice is somewhere.
            var (v, soft, heat, fire, juice) = Set(true); double given = 0, worst = 0; int most = 0, inverted = 0; float cold = heat.Temperature[v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2)];
            for (int n = 0; n < 180; n++) { heat.Advance(.5f); foreach (var x in heat.Vents) given += x.Juice + x.Bleeding + (x.Rim.Count > 0 ? .3 * x.Boiling * .5 : 0); juice.Take(.5f); for (int k = 0; k < 2; k++) { soft.Step(); juice.Step(MeatSoft.StepTime); fire.Step(MeatSoft.StepTime); } most = Math.Max(most, fire.Flares); worst = Math.Max(worst, Math.Abs(juice.Waiting + juice.Riding + juice.Plate.Grams + juice.Board.Grams + juice.Plate.Boiled + juice.Dried + juice.Lost + fire.Burnt - given)); }
            inverted = soft.Measure().Inverted; double on = 0, between = 0, top = 0; int a = 0, b = 0, c = 0; int j0 = Enumerable.Range(0, v.Ny).First(j => v.Inside[v.Index(v.Nx / 2, j, v.Nz / 2)]);
            for (int i = 0; i < v.Inside.Length; i++) { if (!v.Inside[i]) continue; int x = i % v.Nx, y = i / v.Nx % v.Ny, z = i / v.Nx / v.Ny; bool under = y == 0 || !v.Inside[v.Index(x, y - 1, z)], over = y == v.Ny - 1 || !v.Inside[v.Index(x, y + 1, z)]; if (!under && !over) continue; if (over) { top += heat.Brown[i]; c++; continue; } float off = MathF.Abs(MathF.IEEERemainder(soft.At(i).X - fire.Middle.X - MeatFire.Pitch / 2, MeatFire.Pitch)); if (off < .002f) { on += heat.Brown[i]; a++; } else if (off > .006f) { between += heat.Brown[i]; b++; } }
            on /= Math.Max(1, a); between /= Math.Max(1, b); top /= Math.Max(1, c);
            Check("pale marks of the sticks", a > 50 && b > 50 && on < .5 * between && between is > .3 and < 1.6 && top < .1 && inverted == 0, $"browning on the sticks {on:F2}, between them {between:F2}, on top {top:F2}, middle from {cold:F0} to {heat.Temperature[v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2)]:F0} degrees, inverted {inverted}");
            Check("juice drips into the embers", fire.Drops > 20 && fire.Burnt > .5 * (given - juice.Waiting - juice.Riding) && worst < .001 * given + .002 && juice.Plate.Grams == 0 && most > 2, $"{given:F2} g given, {fire.Burnt:F2} g burnt in {fire.Drops} drops, {juice.Riding:F2} g on the meat, {juice.Lost:F2} g beside the fire, unaccounted at most {worst * 1000:F2} mg, at most {most} flares");
        },
        () => {
            // One drop: the fire answers at once and is calm again soon; above it the meat is heated more, elsewhere it is not.
            var (_, soft, _, fire, _) = Set(true); var at = new Vector3(fire.Middle.X, fire.Top + .001f, fire.Middle.Y); var beside = at + new Vector3(.09f, 0, 0); float calm = fire.At(at, -Vector3.UnitY).Glow, far = fire.At(beside, -Vector3.UnitY).Glow, high = 0, warm = 0, other = 0, back = 0; fire.Drop(at, .05f); int fumes = fire.Fumes.Count;
            for (int n = 1; n <= 240; n++) { fire.Step(1 / 60f); high = Math.Max(high, fire.Blaze); warm = Math.Max(warm, fire.At(at, -Vector3.UnitY).Glow); other = Math.Max(other, fire.At(beside, -Vector3.UnitY).Glow); if (back == 0 && n > 20 && fire.Blaze < .05f) back = n / 60f; }
            Check("a drop flares up", fire.Drops == 1 && fumes == 1 && high is > .4f and < 1.1f && back is > .3f and < 2.5f && warm > 1.2f * calm && other < 1.05f * far, $"flame {high:F2}, calm after {back:F2} s, heat above it {calm:F2} to {warm:F2}, 90 mm beside {far:F2} to {other:F2}");
        },
        () => {
            // No fire far away, and none upwards; meat held above it still roasts, only slower.
            var (v, soft, heat, fire, _) = Set(false); heat.Advance(60); float hot = Enumerable.Range(0, v.Inside.Length).Where(i => v.Inside[i]).Max(i => heat.Temperature[i]); var m = new Vector3(fire.Middle.X, 0, fire.Middle.Y); float near = fire.At(m with { Y = fire.Top }, -Vector3.UnitY).Glow, held = fire.At(m with { Y = fire.Top + .08f }, -Vector3.UnitY).Glow, up = fire.At(m with { Y = fire.Top + .02f }, Vector3.UnitY).Glow;
            Check("heat only above the fire", hot < 20.5f && near > .8f && held < .7f * near && held > .3f * near && up < .05f, $"beside it {hot:F1} degrees after a minute; radiation {near:F2} on the grate, {held:F2} held 80 mm above, {up:F2} from above");
        },
        () => {
            // The fire is heard all the time but softly; a drop is louder, high and short.
            using var sound = new MeatSound(false); var (_, _, _, fire, _) = Set(false); var heard = new List<short>(); int clipped = 0; double Play(float seconds, Action<int> each) { int from = heard.Count; for (int n = 0; n < seconds * 60; n++) { each(n); fire.Step(1 / 60f); sound.Burn(fire, 1 / 60f); var pcm = new short[1600]; clipped += sound.Mixer.Mix(pcm).ClippedSamples; heard.AddRange(pcm); } double s = 0; for (int i = from; i < heard.Count; i++) s += Math.Pow(heard[i] / 32768.0, 2); return Math.Sqrt(s / (heard.Count - from)); }
            Play(1, _ => { }); double quiet = Play(4, _ => { }), hiss = Play(4, n => { if (n % 12 == 0) fire.Drop(new(fire.Middle.X, 0, fire.Middle.Y), .05f); });
            Check("fire and drops are heard", quiet is > .005 and < .10 && hiss > 1.3 * quiet && clipped == 0, $"fire {20 * Math.Log10(quiet):F1} dB, with five drops a second {20 * Math.Log10(hiss):F1} dB, {clipped} samples clipped");
        });
        if (report is not null) File.WriteAllText(report, text.ToString()); return all;
    }

    private static (MeatVolume V, MeatSoft Soft, MeatHeat Heat, MeatFire Fire, MeatJuice Juice) Set(bool on)
    {
        var (v, _, soft) = HeatChecks.Steak(.010); if (on) HeatChecks.OnPlate(soft); else { soft.PlateMiddle = new(.6f, 0); soft.PlateHalf = new(.13f, .15f); } var fire = new MeatFire(soft); if (on) soft.BoardHalf = new(-1, -1); var heat = new MeatHeat(v, soft) { Fire = fire }; var juice = new MeatJuice(v, soft, heat) { Fire = fire }; for (int n = 0; n < 40; n++) soft.Step(); return (v, soft, heat, fire, juice);
    }
}
