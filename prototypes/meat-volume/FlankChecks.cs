using System.Diagnostics;
using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>Checks of the free side of the deer: a knife may go anywhere, and what it went round comes off. No GPU.</summary>
public static class FlankChecks
{
    public static bool Run(double length, int seed, int rounds)
    {
        MeatFlank.On = true; MeatFlank.Long = length; bool all = true; void Say(string name, bool ok, string detail) { all &= ok; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: {detail}"); }
        long before = GC.GetTotalMemory(true); long t0 = Stopwatch.GetTimestamp(); var v = new MeatVolume(MeatFlank.Size, .002, MeatFlank.Outer, MeatFlank.Kind); var s = new MeatSurface(v); s.Update(); var soft = new MeatSoft(v, s); double built = Stopwatch.GetElapsedTime(t0).TotalSeconds; long held = GC.GetTotalMemory(true) - before;
        int bone = v.Kind!.Count(k => k == MeatLeg.Bone), corners = s.Patches.Values.Sum(p => p.Vertices.Count); int root = Enumerable.Range(0, v.Inside.Length).First(v.IsBone);
        soft.Nail(root, Quaternion.Identity, default, default); soft.BoardTop = -1; soft.TableTop = -1;
        Say("one side of a deer", soft.Pieces.Count == 1, $"{length * 100:F0} cm, {v.Nx}x{v.Ny}x{v.Nz}, flesh {(v.GrainCount - bone) * 8e-3 * 1.06:F0} g, cells {soft.CellCount}, corners drawn {corners}, built in {built:F1} s, memory {held / 1e6:F0} MB");
        var rest = Pace(soft, 60); Console.WriteLine($"     at rest one step takes {rest}");
        int crossed = 0, tries = 0; var any = new Random(seed); int off = 0, tried = 0; var moves = new List<double>(); var frees = new List<double>(); var finds = new List<double>(); var steps = new List<double>(); double grams = 0;
        for (int round = 0; round < rounds; round++)
        {
            // Some closed line of any shape and way round, drawn as a hand would: the end misses the beginning.
            bool over = MeatFlank.Hip && round % 2 == 0; /* every other line goes over from the trunk into the leg */ double x0 = over ? .050 + .035 * any.NextDouble() : (any.NextDouble() - .5) * (length - .14), a0 = over ? .5 * any.NextDouble() - .2 : (any.NextDouble() - .5) * 1.7, wide = over ? .046 + .016 * any.NextDouble() : .018 + .030 * any.NextDouble(), high = .018 + .026 * any.NextDouble() + (over ? .008 : 0), lean = any.NextDouble() * Math.PI, miss = (any.NextDouble() - .5) * .010; int corners2 = any.Next(3, 9);
            Vector3 On(double t) { double turn = Math.Tau * t, k = corners2 < 7 ? Math.Cos(Math.PI / corners2) / Math.Cos((turn + 20 * Math.PI) % (2 * Math.PI / corners2) - Math.PI / corners2) : 1; double p = wide * k * Math.Cos(turn) + miss * t, q = high * k * Math.Sin(turn), px = x0 + p * Math.Cos(lean) - q * Math.Sin(lean), pz = p * Math.Sin(lean) + q * Math.Cos(lean); return MeatFlank.Place(px, a0 + pz / .095); }
            var middle = MeatFlank.Place(x0, a0); var way = Vector3.Normalize(MeatFlank.Place(x0, a0, .02) - middle); const int n = 48; int links = 0, bonecut = 0;
            for (int k = 0; k <= n; k++) { var p = On(k / (double)n); long t = Stopwatch.GetTimestamp(); links += soft.Slice(p - way * .012f, p + way * .075f); if (k > 0) moves.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } soft.LiftBlade(); soft.Loosened();
            for (int i = 0; i < v.Inside.Length; i++) if (v.IsBone(i)) for (int axis = 0; axis < 3; axis++) if (v.IsBone(i + v.Step(axis)) && !v.Linked(i, axis)) bonecut++;
            int body = soft.PieceOf(root), grain = -1; bool already; float best = 9; for (int i = 0; i < v.Inside.Length; i++) if (v.Inside[i] && !v.IsBone(i)) { float d = Vector3.Distance(v.Position(i % v.Nx, i / v.Nx % v.Ny, i / (v.Nx * v.Ny)).ToVector3(), middle + way * .006f); if (d < best) (best, grain) = (d, i); }
            if (MeatFlank.Hip && grain >= 0 && soft.PieceOf(grain) != body) { Console.WriteLine($"     round {round}: that lump is off already"); continue; }
            if (best > .004f || links == 0) { Console.WriteLine($"     round {round}: nothing left there"); continue; }
            already = soft.PieceOf(grain) != body; tried++; long f0 = Stopwatch.GetTimestamp(); var own = soft.Bounded(grain); finds.Add(Stopwatch.GetElapsedTime(f0).TotalMilliseconds); bool closed = own.Count > 0; var set = own.ToHashSet(); if (closed) { var from = v.Position(grain % v.Nx, grain / v.Nx % v.Ny, grain / (v.Nx * v.Ny)).ToVector3(); for (int k = 1; k <= 12; k++) { long t = Stopwatch.GetTimestamp(); soft.Free(set, from, k * .008f); frees.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } soft.Loosened(); }
            string both = ""; if (over && closed && !already) { double g(Func<P3, bool> w) => own.Count(i => w(v.Position(i % v.Nx, i / v.Nx % v.Ny, i / (v.Nx * v.Ny)))) * 8e-3 * 1.06; double leg = g(q => MeatFlank.ToTrunk(q) > 0), low = g(q => MeatFlank.ToLeg(q) > 0); both = $"; over the hip, of it only leg {leg:F0} g, only trunk {low:F0} g"; crossed += leg > 2 && low > 2 ? 1 : 0; tries++; }
            int piece = soft.PieceOf(grain); bool loose = (closed || already) && piece != body; if (loose) { off++; grams += own.Count * 8e-3 * 1.06; soft.Grab(soft.At(grain), grain); var hand = soft.Hand; for (int k = 0; k < 90; k++) { soft.MoveHand(hand - way * (.0025f * k)); long t = Stopwatch.GetTimestamp(); soft.Step(); steps.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } soft.Release(); for (int k = 0; k < 60; k++) soft.Step(); }
            Say($"round {round}, {corners2} corners, {wide * 2000:F0} x {high * 2000:F0} mm at {x0 * 1000:F0} / {a0:F1}", loose && bonecut == 0, $"{links} links, closed {closed}{(closed ? "" : " (" + soft.Why.Split((char)10)[0] + ")")}, {own.Count * 8e-3 * 1.06:F0} g came off, bone cut {bonecut}, lumps {soft.Pieces.Count}{both}");
        }
        if (MeatFlank.Hip)
        {
            // Three quarters of a ring leave the piece where it is, in the thigh and on the trunk.
            foreach (var (x0, a0) in new[] { (.185, .15), (-.215, .1) }) { var middle = MeatFlank.Place(x0, a0); var way = Vector3.Normalize(MeatFlank.Place(x0, a0, .02) - middle); for (int k = 0; k <= 36; k++) { double turn = Math.Tau * .75 * k / 36; var p = MeatFlank.Place(x0 + .022 * Math.Cos(turn), a0 + .022 * Math.Sin(turn) / .095); soft.Slice(p - way * .012f, p + way * .075f); } soft.LiftBlade(); int grain = -1; float best = 9; for (int i = 0; i < v.Inside.Length; i++) if (v.Inside[i] && !v.IsBone(i) && Vector3.Distance(v.Position(i % v.Nx, i / v.Nx % v.Ny, i / (v.Nx * v.Ny)).ToVector3(), middle + way * .006f) is var d && d < best) (best, grain) = (d, i); int many = soft.Bounded(grain).Count; if (best < .004f && soft.PieceOf(grain) == soft.PieceOf(root)) Say($"an open ring at {x0 * 1000:F0} holds", many == 0, $"{many} grains"); else Console.WriteLine($"     an open ring at {x0 * 1000:F0}: nothing left there"); }
        }
        if (MeatFlank.Hip) Say("lumps of trunk and leg in one", crossed > 0, $"{crossed} of {tries}");
        var m = soft.Measure(); Say("all of it is sound", m.Inverted < 5, $"{off} of {tried} came off, {grams:F0} g, inverted {m.Inverted}, swept crumbs {soft.Swept}, memory {(GC.GetTotalMemory(true) - before) / 1e6:F0} MB");
        Console.WriteLine($"time one move of the knife {Of(moves)}; asking what is bounded {Of(finds)}; one row off the bone {Of(frees)}; a step with a lump in the hand {Of(steps)}"); MeatFlank.On = false; return all;
    }
    /// <summary>The hind leg: cut across its root, it comes off at the joint. A stroke that leaves out a part, or one across the middle of the thigh, does not free it.</summary>
    public static bool Leg(int seed, int rounds)
    {
        MeatFlank.On = MeatFlank.Hip = true; MeatFlank.Long = .55; bool all = true; void Say(string name, bool ok, string detail) { all &= ok; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: {detail}"); } var any = new Random(seed); var j0 = MeatFlank.JointAt; Console.WriteLine($"     joint at {j0.ToVector3() * 1000:F0}");
        for (int round = 0; round < rounds; round++)
        {
            var v = new MeatVolume(MeatFlank.Size, .002, MeatFlank.Outer, MeatFlank.Kind); var s = new MeatSurface(v); s.Update(); var soft = new MeatSoft(v, s); int root = Enumerable.Range(0, v.Inside.Length).First(v.IsBone); soft.Nail(root, Quaternion.Identity, default, default); soft.BoardTop = soft.TableTop = -1;
            int kind = round % 4; /* whole, whole, a part left, too high */ double x0 = (kind == 3 ? .175 : .045) + (kind == 3 ? .02 : .045) * any.NextDouble(), lean = (any.NextDouble() - .5) * .05, bow = (any.NextDouble() - .5) * .03; var said = new List<string>(); int ways = 0; bool free = false;
            while (ways < 3 && !free)
            {
                ways++; double off = (any.NextDouble() - .5) * .006; for (int k = 0; k <= 60; k++) { double t = -1 + 2 * k / 60.0; if (kind == 2 && t > .1) break; double a = 1.5 * t; var p = MeatFlank.Place(x0 + off + lean * t + bow * (1 - t * t), a); var way = Vector3.Normalize(MeatFlank.Inward(p) * .7f + new Vector3(0, -.3f, 0)); soft.Slice(p - way * .030f, p + way * .085f); } soft.LiftBlade(); soft.Loosened(350);
                foreach (int b in new[] { 2, 3, 4 }) { long t0 = Stopwatch.GetTimestamp(); var own = soft.Limb(b); if (b == 3) free = own.Count > 0; said.Add($"[{b}: {own.Count * 8e-3 * 1.06:F0} g, {soft.Why}, {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms]"); }
            }
            string more = ""; if (free) { var own = soft.Limb().ToHashSet(); for (int k = 1; k <= 60; k++) soft.Free(own, MeatFlank.JointAt.ToVector3(), k * .006f); soft.Loosened(); int thigh = own.First(v.IsBone); more = $", parted {soft.PieceOf(thigh) != soft.PieceOf(root)}, bones {own.Count(v.IsBone)}, lumps {soft.Pieces.Count}, inverted {soft.Measure().Inverted}"; free = soft.PieceOf(thigh) != soft.PieceOf(root); }
            Say($"round {round} {(kind < 2 ? "across the root" : kind == 2 ? "a part left" : "too high")} at {x0 * 1000:F0}", free == kind < 2, $"{ways} strokes {string.Join(" ", said.TakeLast(3))}{more}");
        }
        MeatFlank.On = MeatFlank.Hip = false; return all;
    }
    /// <summary>The hide: a slit of any way and length anywhere, and the edge beside it drawn away.</summary>
    public static bool Hide(double length, int seed, int rounds)
    {
        MeatFlank.On = true; MeatFlank.Long = length; bool all = true; void Say(string name, bool ok, string detail) { all &= ok; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: {detail}"); }
        long t0 = Stopwatch.GetTimestamp(); var v = new MeatVolume(MeatFlank.Size, .002, MeatFlank.Outer, MeatFlank.Kind); var s = new MeatSurface(v); s.Update(); var soft = new MeatSoft(v, s); int root = Enumerable.Range(0, v.Inside.Length).First(v.IsBone); soft.Nail(root, Quaternion.Identity, default, default); soft.BoardTop = -1; soft.TableTop = -1; soft.PrepareDrawing();
        var hide = new MeatSkin(soft, s, MeatTissue.For(v), true) { Helped = true }; Say("the hide", hide.Points > 500 && hide.Free == 0, $"{hide.Points} points, built in {Stopwatch.GetElapsedTime(t0).TotalSeconds:F1} s"); var any = new Random(seed); var cuts = new List<double>(); var pulls = new List<double>();
        for (int round = 0; round < rounds; round++)
        {
            double x0 = (any.NextDouble() - .5) * (length - .16), a0 = (any.NextDouble() - .5) * 1.5, lean = any.NextDouble() * Math.PI, half = .025 + .035 * any.NextDouble(), bend = (any.NextDouble() - .5) * 10;
            Vector3 On(double t, double beside) { double p = (t - .5) * 2 * half, q = bend * (p * p - half * half) + beside; return MeatFlank.Place(x0 + p * Math.Cos(lean) - q * Math.Sin(lean), a0 + (p * Math.Sin(lean) + q * Math.Cos(lean)) / .095); }
            Vector3 way = Vector3.Normalize(MeatFlank.Place(x0, a0) - MeatFlank.Place(x0, a0, .02)); int cut = 0; const int n = 30; for (int k = 1; k <= n; k++) { Vector3 p = On((k - 1) / (double)n, 0), q = On(k / (double)n, 0); long t = Stopwatch.GetTimestamp(); cut += hide.Cut(p + way * .02f, p - way * .006f, q + way * .02f, q - way * .006f); cuts.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } hide.LiftBlade(); hide.Gape();
            if (cut == 0 && hide.Bare(MeatFlank.Place(x0, a0), .02f)) { Console.WriteLine($"     round {round}: the hide is already off there"); continue; } int was = hide.Free, sides = 0; foreach (int sign in new[] { -1, 1 })
            {
                int before = hide.Free; var at = On(.5, sign * .010); if (hide.Pinch(at, .04f) is not { } start) continue; var aside = Vector3.Normalize(On(.5, sign * .05) - On(.5, sign * .01)); for (int k = 0; k < 150; k++) { float far = Math.Min(1, k / 70f); hide.MoveHand(start + aside * (.16f * far) + way * (.05f * Math.Min(1, far * 3))); long t = Stopwatch.GetTimestamp(); soft.Step(); hide.Step(); pulls.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } hide.Release(); for (int k = 0; k < 30; k++) { soft.Step(); hide.Step(); } if (hide.Free > before + 12) sides++;
            }
            var m = hide.Measure(); Say($"round {round}, a slit of {half * 2000:F0} mm at {x0 * 1000:F0} / {a0:F1}", cut > 3 && sides > 0 && m.Finite, $"{cut} sides cut, {was} to {hide.Free} of {hide.Points} points came off, on {sides} sides of it, stretch {m.Stretch:F2}");
        }
        Console.WriteLine($"time one move of the knife {Of(cuts)}; a step while the hide is drawn {Of(pulls)}"); MeatFlank.On = false; return all;
    }
    private static string Of(List<double> t) { if (t.Count == 0) return "-"; t.Sort(); return $"median {t[t.Count / 2]:F1}, p95 {t[t.Count * 95 / 100]:F1}, worst {t[^1]:F1} ms"; }
    private static string Pace(MeatSoft soft, int n) { var t = new List<double>(); for (int k = 0; k < n; k++) { long a = Stopwatch.GetTimestamp(); soft.Step(); t.Add(Stopwatch.GetElapsedTime(a).TotalMilliseconds); } return Of(t); }
}
