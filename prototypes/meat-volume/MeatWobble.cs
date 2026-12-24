using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>Measures how raw meat goes on moving after it was disturbed: how far, how often a second, and how long. No GPU.</summary>
public static class MeatWobble
{
    public static void Run(IReadOnlyList<(float Shear, float Damping, float Quiet)> trials)
    {
        var lines = new string[trials.Count * 4]; Parallel.For(0, lines.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, n =>
        {
            var (shear, damping, quiet) = trials[n / 4]; var (v, s) = MeatChecks.Make(MeatShapes.Size, .002, MeatShapes.Haunch); var soft = new MeatSoft(v, s) { Shear = shear, Damping = damping, Quiet = quiet, Tack = quiet > 0 ? 8 : 0, Hangs = quiet > 0 ? 3 : 0, TableTop = -.30f }; soft.BoardTop = SoftChecks.Bottom(soft); for (int k = 0; k < 90; k++) soft.Step();
            string what; int piece;
            switch (n % 4)
            {
                case 0: what = "lump pushed sideways"; soft.SetVelocity(p => new(0, 0, 8 * (p.Y - soft.BoardTop))); piece = Smallest(v, soft); break;
                case 1: what = "18 mm slice cut off and let fall"; SoftChecks.Slice(soft, .070f, .12f); piece = Smallest(v, soft); break;
                case 2: what = "8 mm slice cut off and let fall"; SoftChecks.Slice(soft, .080f, .12f); piece = Smallest(v, soft); break;
                default:
                    what = "18 mm slice held by its edge, shaken"; SoftChecks.Slice(soft, .070f, .12f); piece = Smallest(v, soft); for (int k = 0; k < 60; k++) soft.Step();
                    var c = s.Patches.Values.SelectMany(p => p.Vertices).Where(p => soft.PieceOf(p.Anchor) == piece).MaxBy(p => p.Position.Y); if (!soft.Grab(soft.At(c.Anchor), c.Anchor)) { lines[n] = "no grip"; return; }
                    var hand = soft.Hand; for (int k = 0; k < 60; k++) { soft.MoveHand(hand + new Vector3(.12f, .2f, 0) * Math.Min(1, k / 40f)); soft.Step(); } for (int k = 0; k < 60; k++) soft.Step(); hand = soft.Hand; for (int k = 1; k <= 6; k++) { soft.MoveHand(hand + new Vector3(.05f * k / 6, 0, 0)); soft.Step(); } break;
            }
            // What is left of the movement when travelling and turning are taken out.
            var grains = Enumerable.Range(0, v.Piece.Length).Where(i => v.Inside[i] && soft.PieceOf(i) == piece).ToArray(); int skip = Math.Max(1, grains.Length / 1500); grains = [.. grains.Where((_, i) => i % skip == 0)];
            var old = At(); var rest = old; var speed = new List<float>(); var lean = new List<float>(); float swing = 0;
            for (int k = 0; k < 150; k++)
            {
                soft.Step(); var now = At(); Vector3 mid = default, go = default, spin = default; for (int i = 0; i < now.Length; i++) { mid += now[i]; go += now[i] - old[i]; } mid /= now.Length; go /= now.Length; float xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
                for (int i = 0; i < now.Length; i++) { var r = now[i] - mid; spin += Vector3.Cross(r, now[i] - old[i] - go); xx += r.Y * r.Y + r.Z * r.Z; yy += r.X * r.X + r.Z * r.Z; zz += r.X * r.X + r.Y * r.Y; xy -= r.X * r.Y; xz -= r.X * r.Z; yz -= r.Y * r.Z; }
                Matrix4x4.Invert(new(xx, xy, xz, 0, xy, yy, yz, 0, xz, yz, zz, 0, 0, 0, 0, 1), out var back); var turn = Vector3.Transform(spin, back); float sum = 0; for (int i = 0; i < now.Length; i++) { var u = now[i] - old[i] - go - Vector3.Cross(turn, now[i] - mid); sum += u.LengthSquared(); }
                speed.Add(MathF.Sqrt(sum / now.Length) * 60000); // mm/s
                lean.Add(n % 4 == 0 ? now.Select(p => (p.Z - mid.Z) * (p.Y - mid.Y)).Sum() : n % 4 == 3 ? mid.X : now.Max(p => p.Y)); old = now;
            }
            float end = lean.TakeLast(20).Average(), wide = lean.Max() - lean.Min(); int turns = 0, last = 0, first = -1, final = 0; for (int k = 1; k < lean.Count; k++) { int sign = lean[k] > end + wide * .02f ? 1 : lean[k] < end - wide * .02f ? -1 : 0; if (sign == 0) continue; if (last != 0 && sign != last) { if (first < 0) first = k; else turns++; final = k; } last = sign; }
            int Still(float below) { int k = speed.Count; while (k > 0 && speed[k - 1] < below) k--; return k; } swing = turns > 0 ? turns / 2f / ((final - first) / 60f) : 0;
            lines[n] = $"{shear / 1000,4:F0} kPa {damping * 1000,3:F0} ms quiet {quiet,4:F1} {what,-38} swings {turns / 2f,4:F1} at {swing,4:F1} Hz; shape changes at most {speed.Max(),4:F0} mm/s, below 20 mm/s after {Still(20) / 60f:F2} s, below 5 after {Still(5) / 60f:F2} s; at .25/.5/1/2 s {speed[15],3:F0} {speed[30],3:F0} {speed[60],3:F0} {speed[120],3:F0}";
            Vector3[] At() => [.. grains.Select(g => soft.PieceOf(g) < 0 ? default : soft.At(g))];
        });
        for (int k = 0; k < 4; k++) for (int n = k; n < lines.Length; n += 4) Console.WriteLine(lines[n]);
    }

    /// <summary>Six thin slices cut one after another, at eight slightly different places: how many fall, how deep they press into each other, when the pile rests.</summary>
    public static void Piles(IReadOnlyList<(string Name, float Shear, float Quiet, float Tack, float Hangs, float Thin, Vector2 Sticks)> trials)
    {
        const int Places = 8; var found = new (int Fallen, float Deep, float Fold, float Fast, float Until)[trials.Count * Places]; Parallel.For(0, found.Length, new ParallelOptions { MaxDegreeOfParallelism = 5 }, n =>
        {
            var t = trials[n / Places]; var (v, s) = MeatChecks.Make(MeatShapes.Size, .002, MeatShapes.Haunch); var soft = new MeatSoft(v, s) { Shear = t.Shear, Quiet = t.Quiet, Tack = t.Tack, Hangs = t.Hangs, ThinStiff = t.Thin, Sticks = t.Sticks, TableTop = -.30f }; soft.BoardTop = SoftChecks.Bottom(soft); for (int k = 0; k < 60; k++) soft.Step();
            for (int k = 0; k < 6; k++) { SoftChecks.Slice(soft, .085f - n % Places * .0011f - k * .0055f, .12f); for (int j = 0; j < 15; j++) soft.Step(); } int rest = 0; for (int k = 1; k <= 180; k++) { soft.Step(); if (soft.Measure().Fastest > .02f) rest = k; } float fast = soft.Measure().Fastest;
            int fallen = Enumerable.Range(0, v.Piece.Length).Where(i => v.Inside[i] && soft.PieceOf(i) >= 0).GroupBy(soft.PieceOf).OrderByDescending(g => g.Count()).Skip(1).Count(g => g.Max(i => soft.At(i).Y) - soft.BoardTop < .06f); found[n] = (fallen, soft.Overlaps().DefaultIfEmpty().Last() * 1000, soft.Overlaps(folds: true).DefaultIfEmpty().Last() * 1000, fast * 1000, rest / 60f);
        });
        for (int k = 0; k < trials.Count; k++) { var f = found[(k * Places)..((k + 1) * Places)]; Console.WriteLine($"{trials[k].Name,-26} fallen {string.Join(" ", f.Select(o => o.Fallen))}; overlap mm {string.Join(" ", f.Select(o => o.Deep.ToString("F1")))}; folds {string.Join(" ", f.Select(o => o.Fold.ToString("F1")))}; still moving after 3 s {f.Count(o => o.Fast > 100)}; rests after {string.Join(" ", f.Select(o => o.Until.ToString("F1")))} s"); }
    }

    private static int Smallest(MeatVolume v, MeatSoft soft) => Enumerable.Range(0, v.Piece.Length).Where(i => v.Inside[i]).GroupBy(soft.PieceOf).Where(g => g.Key >= 0 && g.Count() > 500).MinBy(g => g.Count())!.Key;
}
