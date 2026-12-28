using System.Diagnostics;
using System.Numerics;
using System.Text;

namespace MeatVolumePrototype;

/// <summary>Numerical checks of cooking. No GPU.</summary>
public static class HeatChecks
{
    public static bool Run(string? report)
    {
        var text = new StringBuilder(); bool all = true; object gate = new();
        void Line(string s) { lock (gate) { Console.WriteLine(s); text.AppendLine(s); } }
        void Check(string name, bool ok, string detail) { lock (gate) all &= ok; Line($"{(ok ? "ok  " : "FAIL")} {name}: {detail}"); }
        Parallel.Invoke(
        () => {
            // A slab 16 mm thick in a 60 degree bath, against the textbook series.
            const double half = .008, a = MeatHeat.Conductivity / MeatHeat.HeatPerVolume; var (v, _, soft) = Make(new(.10, .02, .10), MeatShapes.Box(.045, half, .045)); var heat = new MeatHeat(v, soft) { Bath = 60, PlateContact = 1e5f, Evaporates = false };
            double worst = 0; string list = ""; for (int t = 1; t <= 180; t++)
            {
                heat.Advance(1); if (t % 60 != 0) continue; double sum = 0; int count = 0; for (int i = 0; i < heat.Temperature.Length; i++) { if (!v.Inside[i]) continue; var p = v.Position(i % v.Nx, i / v.Nx % v.Ny, i / (v.Nx * v.Ny)); if (Math.Abs(p.X) < .004 && Math.Abs(p.Z) < .004 && Math.Abs(p.Y) < .0011) { sum += heat.Temperature[i]; count++; } }
                double y = .001, exact = 60; for (int k = 0; k < 20; k++) { double m = (2 * k + 1) * Math.PI / 2; exact += (20 - 60) * 2 * (k % 2 == 0 ? 1 : -1) / m * Math.Cos(m * y / half) * Math.Exp(-m * m * a * t / (half * half)); }
                worst = Math.Max(worst, Math.Abs(sum / count - exact)); list += $" {t} s {sum / count:F2} (exact {exact:F2})";
            }
            Check("heat reaching the middle of a 16 mm slab", worst < .8, $"degrees after{list}");
        },
        () => {
            // No heat may be lost inside, and none may cross a cut.
            var (v, s, soft) = Make(new(.10, .04, .06), MeatShapes.Box(.045, .015, .025)); v.CutSweep(new(.0003, -.1, -.1), new(.0003, -.1, .1), new(.0003, .1, -.1), new(.0003, .1, .1)); v.FindPieces(); s.Update(); soft = new(v, s); var heat = new MeatHeat(v, soft) { Bath = 0, PlateContact = 0, Evaporates = false };
            for (int i = 0; i < heat.Temperature.Length; i++) if (v.Inside[i] && i % v.Nx > v.Nx / 2 + 5) heat.Temperature[i] = 80; heat.Advance(.001f); double before = heat.Heat(); for (int n = 0; n < 300; n++) heat.Advance(1); double after = heat.Heat(); float left = 0, right = 0; for (int i = 0; i < heat.Temperature.Length; i++) if (v.Inside[i]) { if (i % v.Nx < v.Nx / 2 - 1) left = Math.Max(left, heat.Temperature[i]); else if (i % v.Nx == v.Nx / 2 + 2) right = Math.Max(right, heat.Temperature[i]); }
            Check("heat kept, and stopped by a cut", soft.Pieces.Count == 2 && Math.Abs(after / before - 1) < .001 && left < 20.01 && right > 25, $"lumps {soft.Pieces.Count}, heat after 300 s {after / before * 100:F3} %, warmest grain beyond the cut {left:F2}, near the cut on the warm side {right:F1}");
        },
        () => {
            // The same steak fried twice, once with miso under it: it browns sooner there, and nothing else differs.
            (float Below, float Beside, float Core) Fried(bool dabbed, float seconds) { var (v, _, soft) = Steak(.007); var heat = new MeatHeat(v, soft); int x = v.Nx / 2, z = v.Nz / 2, low = Enumerable.Range(0, v.Ny).First(j => v.Inside[v.Index(x, j, z)]), at = v.Index(x, low, z); if (dabbed) for (int n = 0; n < 3; n++) heat.Spread(at); Fry(soft, heat, seconds); return (heat.Brown[at], heat.Brown[v.Index(x + 8, low, z)], heat.Temperature[v.Index(x, v.Ny / 2, z)]); }
            var bare = Fried(false, 60); var miso = Fried(true, 60); Check("miso browns sooner", miso.Below > bare.Below * 1.8f && miso.Below < bare.Below * 2.4f && miso.Beside == bare.Beside && miso.Core == bare.Core, $"after 60 s {miso.Below:F2} where it was dabbed, {bare.Below:F2} without; beside it {miso.Beside:F2} and {bare.Beside:F2}, core {miso.Core:F1} and {bare.Core:F1}");
        },
        () => {
            // A 14 mm steak: two minutes, turned over, two minutes more. Then one left on for ten.
            var (v, _, soft) = Steak(.007); var heat = new MeatHeat(v, soft); int anchor = v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2); Fry(soft, heat, 120); float side = Mean(v, heat, heat.Brown, true), top = Mean(v, heat, heat.Brown, false), middle = heat.Temperature[anchor]; int inverted = soft.Measure().Inverted;
            float up = Up(soft, v); bool held = Turn(soft, anchor); for (int n = 0; n < 60; n++) soft.Step(); float over = Up(soft, v); Fry(soft, heat, 120); float second = Mean(v, heat, heat.Brown, false); var end = soft.Measure();
            Check("steak, 2 + 2 minutes at 210 degrees", held && up * over < 0 && side > .4f && side < 2.5f && top < .05f && second > .4f && heat.Temperature[anchor] is > 45 and < 72 && inverted + end.Inverted == 0, $"middle {middle:F0} then {heat.Temperature[anchor]:F0} degrees, crust {side:F2} below and {top:F2} above, after turning {second:F2}; colour in the middle {heat.Cooked[anchor]:F2}, inverted cells {inverted + end.Inverted}");
        },
        () => {
            var (v, _, soft) = Steak(.007); for (int n = 0; n < 30; n++) soft.Step(); double whole = soft.Measure().Volume; var heat = new MeatHeat(v, soft); int anchor = v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2); int inverted = 0; for (int k = 0; k < 4; k++) { Fry(soft, heat, 180); inverted += soft.Measure().Inverted; Turn(soft, anchor); for (int n = 0; n < 40; n++) soft.Step(); }
            for (int n = 0; n < 120; n++) soft.Step(); var end = soft.Measure(); var (size, stiff) = soft.MeanForm(soft.PieceOf(anchor)); double wet = 0; int count = 0; for (int i = 0; i < heat.Water.Length; i++) if (v.Inside[i]) { wet += heat.Water[i]; count++; } wet /= count;
            Check("steak, 12 minutes: well done", heat.Cooked[anchor] > .9f && end.Volume / whole is > .60 and < .85 && Math.Abs(end.Volume / whole / (size.X * size.Y * size.Z) - 1) < .05 && stiff > 2.5f && inverted + end.Inverted == 0 && end.Fastest < .1f, $"middle {heat.Temperature[anchor]:F0} degrees, volume {end.Volume / whole * 100:F0} % (asked for {size.X * size.Y * size.Z * 100:F0}), length along fibres {size.X * 100:F0} %, across {size.Y * 100:F0} %, water {wet * 100:F0} %, {stiff:F1} times as stiff, inverted {inverted + end.Inverted}, fastest {end.Fastest * 1000:F0} mm/s");
        },
        () => {
            // What leaves the meat drives smoke and sound, so it must start at once, end when the meat is lifted, and never exceed what the plate can boil.
            var (v, _, soft) = Steak(.007); for (int n = 0; n < 30; n++) soft.Step(); var heat = new MeatHeat(v, soft); var boiled = new List<float>(); double water = 0; float share = 0, smokeEarly = 0, smokeLate = 0, area = 0;
            for (int n = 0; n < 240; n++) { soft.Step(); heat.Advance(.5f); var vent = heat.Vents.Single(); boiled.Add(vent.Boiling); water += (vent.Boiling + vent.Steaming) * .5; share = Math.Max(share, vent.Boiling / (vent.Contact * heat.PlateContact * (heat.PlateTemperature - 100) / MeatHeat.BoilHeat * 1000)); if (n == 0) { smokeEarly = vent.Smoke / vent.Contact; area = vent.Contact; } smokeLate = vent.Smoke / vent.Contact; if (n == 239) area = vent.Contact / area; }
            int anchor = v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2); soft.GrabMiddle(anchor); var from = soft.Hand; for (int n = 0; n < 40; n++) { soft.MoveHand(from + new Vector3(0, .002f * n, 0)); soft.Step(); } heat.Advance(.5f); var lifted = heat.Vents.Single(); double weight = soft.Measure().Mass * 1000;
            Check("steam and smoke", boiled.Take(12).Average() > boiled.TakeLast(12).Average() && boiled.Take(12).Average() > .02f && share < 1.05f && smokeLate > 3 * smokeEarly && lifted.Contact == 0 && lifted.Smoke < 1e-6f && lifted.Steaming > 0 && water < .25 * weight, $"boiling {boiled.Take(12).Average():F3} g/s at first, {boiled.TakeLast(12).Average():F3} after 2 minutes, never more than {share * 100:F0} % of what the plate can boil where the meat touches it; {area * 100:F0} % of the contact left as it curls; lost {water:F1} of {weight:F0} g; smoke per area {smokeEarly:F2} then {smokeLate:F2}; lifted: contact {lifted.Contact:F4}, boiling {lifted.Boiling:F3}, steaming {lifted.Steaming:F4}");
        },
        () => {
            // Every gram of juice that leaves the meat must be somewhere: on it, on the plate, boiled off or fallen beside. Raw meat gives none; a cut through warm meat gives some at once.
            var (v, s, soft) = Steak(.007); for (int n = 0; n < 30; n++) soft.Step(); soft.PlateMiddle = default; soft.PlateHalf = new(.13f, .15f); var heat = new MeatHeat(v, soft); var juice = new MeatJuice(v, soft, heat); double given = 0, bled = 0, worst = 0, off = 0; int most = 0, inverted = 0; int anchor = v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2);
            void Pass(float seconds) { heat.Advance(seconds); foreach (var x in heat.Vents) { given += x.Juice + x.Bleeding + (x.Rim.Count > 0 ? .3 * x.Boiling * seconds : 0); bled += x.Bleeding; } juice.Take(seconds); for (int k = 0; k < 2; k++) { soft.Step(); juice.Step(MeatSoft.StepTime); } most = Math.Max(most, juice.Count); worst = Math.Max(worst, Math.Abs(juice.Waiting + juice.Riding + juice.Plate.Grams + juice.Board.Grams + juice.Plate.Boiled + juice.Dried + juice.Lost - given)); off = Math.Max(off, juice.WorstOff()); }
            heat.PlateTemperature = 20; for (int n = 0; n < 40; n++) Pass(.5f); double raw = given; heat.PlateTemperature = 210; for (int n = 0; n < 240; n++) Pass(.5f); double fried = given, riding = juice.Riding, pool = juice.Plate.WetArea * 1e4; bool turned = Turn(soft, anchor); for (int n = 0; n < 200; n++) Pass(.5f); double early = bled;
            Vector3 half = new(0, 0, .08f); soft.LiftBlade(); for (float y = soft.PlateTop + .05f; y > soft.PlateTop - .004f; y -= .003f) { soft.Slice(new Vector3(.003f, y, 0) - half, new Vector3(.003f, y, 0) + half); soft.Step(); } soft.LiftBlade(); s.Update(); for (int n = 0; n < 60; n++) Pass(1 / 30f); inverted = soft.Measure().Inverted;
            Check("juice", raw < 1e-6 && fried > .5 && riding > .1 && pool > 3 && turned && early == 0 && bled > .02 && soft.Pieces.Count >= 2 && worst < .001 * given + .002 && juice.Lost < .05 * given && off < .0035 && inverted == 0, $"{raw:F3} g from cold meat, {fried:F2} g after 2 minutes with {riding:F2} g on the skin and {pool:F0} cm2 wet plate, {bled:F2} g at once from a cut ({soft.Pieces.Count} lumps); {given:F2} g in all, unaccounted at most {worst * 1000:F2} mg, beside the plate {juice.Lost:F2} g; at most {most} beads, at most {off * 1000:F1} mm from a grain");
        },
        () => {
            // The whole lump on the plate: the dearest case.
            var (v, s) = MeatChecks.Make(MeatShapes.Size, .002, MeatShapes.Haunch); var soft = OnPlate(new MeatSoft(v, s)); for (int n = 0; n < 60; n++) soft.Step(); var heat = new MeatHeat(v, soft); var time = new List<double>(); for (int n = 0; n < 200; n++) { if (n % 2 == 0) soft.Step(); long t = Stopwatch.GetTimestamp(); heat.Advance(1); time.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } time.Sort();
            float middle = 0, skin = 0; for (int i = 0; i < heat.Temperature.Length; i++) if (v.Inside[i]) { skin = Math.Max(skin, heat.Temperature[i]); } middle = heat.Temperature[v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2)];
            Check("whole lump, 200 s", middle < 21 && skin > 90, $"middle {middle:F1}, hottest grain {skin:F0} degrees, {heat.ActiveGrains} grains"); Line($"time  one heat step, whole lump, beside the other checks: median {time[100]:F2}, p95 {time[190]:F2} ms");
        });
        if (report is not null) File.WriteAllText(report, text.ToString()); return all;
    }

    private static (MeatVolume, MeatSurface, MeatSoft) Make(P3 size, Func<P3, double> f) { var (v, s) = MeatChecks.Make(size, .002, f); return (v, s, new MeatSoft(v, s)); }
    internal static MeatSoft OnPlate(MeatSoft soft) { float low = soft.Measure().Lowest; soft.PlateHalf = new(.2f, .2f); soft.PlateTop = low; soft.TableTop = low - .02f; return soft; }
    internal static (MeatVolume, MeatSurface, MeatSoft) Thick(double half, double h) { var (v, s) = MeatChecks.Make(new(.13, half * 2 + .02, .10), h, p => { double x = p.X / .052, z = p.Z / .037; return Math.Max((Math.Sqrt(x * x + z * z) - 1) * .037, Math.Abs(p.Y) - half); }); return (v, s, OnPlate(new MeatSoft(v, s))); }
    internal static (MeatVolume, MeatSurface, MeatSoft) Steak(double half) { var (v, s, soft) = Make(new(.12, half * 2 + .006, .09), p => { double x = p.X / .052, z = p.Z / .037; return Math.Max((Math.Sqrt(x * x + z * z) - 1) * .037, Math.Abs(p.Y) - half); }); return (v, s, OnPlate(soft)); }
    internal static void Fry(MeatSoft soft, MeatHeat heat, float seconds) { for (float t = 0; t < seconds; t += 1 / 3f) { soft.Step(); heat.Advance(1 / 3f); } }
    private static float Up(MeatSoft soft, MeatVolume v) => soft.At(v.Index(v.Nx / 2, v.Ny / 2 + 2, v.Nz / 2)).Y - soft.At(v.Index(v.Nx / 2, v.Ny / 2 - 2, v.Nz / 2)).Y;
    private static float Mean(MeatVolume v, MeatHeat heat, Paged<float> of, bool below) { double sum = 0; int count = 0; for (int i = 0; i < of.Length; i++) { if (!v.Inside[i]) continue; int y = i / v.Nx % v.Ny; if (below ? !v.Inside[i - v.Step(1)] : !v.Inside[i + v.Step(1)]) { sum += of[i]; count++; } } return (float)(sum / count); }

    /// <summary>Lifts a lump by its middle, turns it over and lets it down. The game uses the same movement.</summary>
    internal static bool Turn(MeatSoft soft, int anchor) { if (!soft.GrabMiddle(anchor)) return false; var from = soft.Hand; for (int n = 0; n <= Turning; n++) { (var to, var turn) = TurnAt(n, from, Vector3.UnitX); soft.MoveHand(to); soft.TurnHand(turn); soft.Step(); } soft.Release(); return true; }
    internal const int Turning = 84;
    internal static (Vector3, Quaternion) TurnAt(int n, Vector3 from, Vector3 axis)
    {
        static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
        float up = Ease(n / 26f) - Ease((n - 56) / 26f), turn = Ease((n - 14) / 48f); return (from + new Vector3(0, .085f * up, 0), Quaternion.CreateFromAxisAngle(axis, MathF.PI * turn));
    }
}
