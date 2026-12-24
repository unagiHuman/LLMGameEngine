using System.Text;

namespace MeatVolumePrototype;

/// <summary>Numerical checks of making fire. No GPU.</summary>
public static class KindleChecks
{
    private const float Dt = 1 / 60f;
    /// <summary>A hand that saws at a given number of strokes a second.</summary>
    internal static float Saw(float seconds, float perSecond, float wide = .9f) => wide * MathF.Sin(seconds * perSecond * MathF.Tau);
    public static bool Run(string? report)
    {
        var text = new StringBuilder(); bool all = true; void Check(string name, bool ok, string detail) { all &= ok; string s = $"{(ok ? "ok  " : "FAIL")} {name}: {detail}"; Console.WriteLine(s); text.AppendLine(s); }
        static (MeatKindle Kit, MeatFire Fire) New() { var (_, _, soft) = HeatChecks.Steak(.010); var fire = new MeatFire(HeatChecks.OnPlate(soft)); return (new(fire), fire); }
        float Drill(MeatKindle k, float rate, float limit) { float t = 0; while (k.Now == MeatKindle.Step.Drill && t < limit) { k.Advance(Dt, Saw(t, rate), false); t += Dt; } return t; }
        {
            var (quick, _) = New(); float fast = Drill(quick, 1.5f, 60); var (mid, _) = New(); float even = Drill(mid, 1.2f, 60); var (slow, _) = New(); Drill(slow, .5f, 60);
            Check("brisk strokes light the dust", quick.Now == MeatKindle.Step.Carry && fast is > 5 and < 20 && even > fast && even < 40, $"ember after {fast:F1} s at 1.5 strokes a second, {even:F1} s at 1.2"); Check("slow strokes never do", slow.Now == MeatKindle.Step.Drill && slow.Ember == 0 && slow.Tip < 330, $"after a minute at 0.5 strokes a second the tip has {slow.Tip:F0} degrees, dust {slow.Dust:F2} g");
        }
        {
            var (k, _) = New(); float t = 0; for (; t < 4; t += Dt) k.Advance(Dt, Saw(t, 1.5f), false); float hot = k.Tip; for (int n = 0; n < 600; n++) k.Advance(Dt, null, false); Check("a rest cools it", hot > 200 && k.Tip < .4f * hot && k.Now == MeatKindle.Step.Drill, $"{hot:F0} degrees after 4 s of work, {k.Tip:F0} ten seconds later");
        }
        {
            var (k, _) = New(); Drill(k, 1.5f, 60); int n = 0; while (k.Now != MeatKindle.Step.Drill && n++ < 3600) k.Advance(Dt, null, false); Check("without breath the ember dies", k.Now == MeatKindle.Step.Drill && k.Lost == 1 && k.Dust == 0 && n * Dt > 5, $"dead {n * Dt:F1} s after it was made; the work starts again");
        }
        {
            var (k, fire) = New(); var way = -System.Numerics.Vector3.UnitY; var meat = new System.Numerics.Vector3(fire.Middle.X, fire.Top, fire.Middle.Y); float cold = fire.At(meat, way).Glow + fire.At(meat, way).Press; Drill(k, 1.5f, 60); while (k.Now == MeatKindle.Step.Carry) k.Advance(Dt, null, false); int n = 0, breaths = 0; bool blow = false; float weak = 1;
            while (k.Now == MeatKindle.Step.Blow && n++ < 3600) { if (blow && k.Air < .05f) blow = false; else if (!blow && k.Air > .95f) { blow = true; breaths++; } k.Advance(Dt, null, blow); weak = Math.Min(weak, k.Glow); } float lit = n * Dt; bool rises = true; float last = 0; int m = 0; while (k.Active && m++ < 3600) { k.Advance(Dt, null, false); fire.Step(Dt); rises &= fire.Strength >= last; last = fire.Strength; } float warm = fire.At(meat, way).Glow;
            Check("breath makes it flame", breaths is >= 2 and <= 8 && lit is > 4 and < 25, $"{breaths} breaths, {lit:F1} s, weakest glow {weak:F2}"); Check("the wood catches", !k.Active && rises && fire.Strength == 1 && cold == 0 && warm > .8f && m * Dt < 25, $"a full fire {m * Dt:F1} s after the nest flamed; heat at the grate {cold:F2} before, {warm:F2} after");
        }
        if (report is not null) File.WriteAllText(report, text.ToString()); return all;
    }
}
