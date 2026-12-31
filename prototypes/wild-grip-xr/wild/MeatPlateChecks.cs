using System.Diagnostics;
using System.Numerics;
using Engine.Gameplay;

namespace MeatVolumePrototype;

// All changes in this route go through CampCheck's pointer, including the
// knife, transfers, handle and buttons. Read back the actual sleeping shell.
internal sealed class MeatPlateChecks(MeatScene scene, MeatVolume volume, Func<Vector3, Vector2> screen,
    Func<int, int> serve, Action<PointerEventKind, Vector2> pointer, Action<Vector2> tap, Func<string, bool> button,
    Func<Vector2, bool> blocked, Func<int> selected, Action frame, Action draw, Action<string> shot, Action<string, bool> say)
{
    internal static string[] Arguments(string[] args)
    {
        bool named = args.Length > 1 && !args[1].StartsWith('-');
        string folder = named ? args[1] : Path.Combine(Path.GetTempPath(), $"meat-plate-{Guid.NewGuid():N}");
        Console.WriteLine("plate check: " + Path.GetFullPath(folder));
        return ["campcheck", folder, "--deer", "3", .. args.Skip(named ? 2 : 1)];
    }

    private MeatSoft Soft => scene.Soft;
    private readonly int[] cuts = new int[5];
    private int Id(int n) => Soft.PieceOf(cuts[n]);
    private Vector3 Centre(int n) => Soft.PlateCentre(Id(n));
    private static Vector2 XZ(Vector3 p) => new(p.X, p.Z);
    private List<Vector3> Shell(int n) => Soft.ServingPoints(Id(n), out _);
    private bool Miss(string name)
    {
        say(name, false);
        shot("plate-missed");
        return false;
    }

    private (Vector2 At, Vector3 Point)? Grip(int n)
    {
        draw();
        int id = Id(n);
        var centre = screen(Centre(n));
        bool Usable(Vector2 p)
        {
            if (p.X is < .02f or > .98f || p.Y is < .02f or > .95f || blocked(p)) return false;
            int asked = Soft.PieceOf(selected());
            if (Soft.IsServed(asked) && Vector2.Distance((p - Soft.PlateHandle(asked, screen).Ring) * new Vector2(1920, 1080), Vector2.Zero) < 66) return false;
            return true;
        }
        if (Usable(centre) && scene.Pick(centre) is { } hit && Soft.PieceOf(hit.Grain) == id)
            return (centre, hit.Point);
        var points = Shell(n);
        // Seek visible meat on the near face too, even when the antlers
        // or another serving cover the projection of the centre.
        for (int i = 0; i < points.Count; i += Math.Max(1, points.Count / 180))
        {
            var at = screen(points[i]);
            if (Usable(at) && scene.Pick(at) is { } q && Soft.PieceOf(q.Grain) == id) return (at, q.Point);
        }
        return null;
    }

    private double slowest, total, work, workMost;
    private int moves, overBudget;
    private void Move(Vector2 at)
    {
        long t = Stopwatch.GetTimestamp();
        pointer(PointerEventKind.Move, at);
        frame(); // includes the scheduled move, scene update, overlay and presentation
        double ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        slowest = Math.Max(slowest, ms); total += ms; moves++;
        work += Soft.PlateTime; workMost = Math.Max(workMost, Soft.PlateTime);
        if (ms > 16.7) overBudget++;
    }
    private bool Slide(int n, Vector2 target, string? photo = null, string? guide = null)
    {
        if (Grip(n) is not { } grip) return Miss($"no grip on cut {n}");
        var delta = target - XZ(Centre(n));
        var end = screen(grip.Point + new Vector3(delta.X, 0, delta.Y));
        if (end.X is < 0 or > 1 || end.Y is < 0 or > 1) return Miss($"stroke outside picture {end}");
        pointer(PointerEventKind.Down, grip.At); frame();
        bool took = Soft.Placing && Soft.PieceOf(selected()) == Id(n);
        for (int k = 1; k <= 15; k++) Move(Vector2.Lerp(grip.At, end, k / 15f));
        if (photo != null) shot(photo);
        string hint = Soft.PlateHint(true);
        pointer(PointerEventKind.Up, end); frame();
        if (!took || Soft.Placing) return Miss($"wrong grip on cut {n}");
        if (guide != null && hint != guide) return Miss($"expected {guide}, saw {hint}");
        return true;
    }

    private bool Rotate(int n, float angle)
    {
        if (Soft.PieceOf(selected()) != Id(n)) return Miss("no selection for the ring");
        var (pivot, ring) = Soft.PlateHandle(Id(n), screen);
        var size = new Vector2(1920, 1080);
        Vector2 v = (ring - pivot) * size;
        var at = ring;
        pointer(PointerEventKind.Down, ring); frame();
        for (int i = 1; i <= 24; i++)
        {
            var (sin, cos) = MathF.SinCos(i * angle / 24);
            at = pivot + new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos) / size;
            Move(at);
        }
        pointer(PointerEventKind.Up, at); frame();
        return Soft.PieceOf(selected()) == Id(n) || Miss("lost the handle");
    }

    private static float Turned(List<Vector3> before, List<Vector3> after, bool vertical)
    {
        if (before.Count != after.Count) return float.NaN;
        int a = 0, b = 0;
        float best = 0;
        for (int i = 0; i < before.Count; i++)
        {
            var d = before[i] - before[0];
            float width = vertical ? Math.Abs(d.Y) : XZ(d).LengthSquared();
            if (width > best) (best, b) = (width, i);
        }
        if (vertical) a = before[0].Y < before[b].Y ? before.IndexOf(before.MinBy(p => p.Y)) : before.IndexOf(before.MaxBy(p => p.Y));
        var u = before[b] - before[a]; var v = after[b] - after[a];
        if (!vertical) return MathF.Atan2(u.X * v.Z - u.Z * v.X, u.X * v.X + u.Z * v.Z) * 180 / MathF.PI;
        // Recover the rotation of the whole shell from two independent
        // surface directions and their normal, regardless of the hinge axis.
        int c = 0; best = 0;
        for (int i = 0; i < before.Count; i++)
        {
            float area = Vector3.Cross(u, before[i] - before[a]).LengthSquared();
            if (area > best) (best, c) = (area, i);
        }
        var x = Vector3.Normalize(u); var y = Vector3.Normalize(v);
        var p = Vector3.Normalize(Vector3.Cross(x, before[c] - before[a]));
        var q = Vector3.Normalize(Vector3.Cross(y, after[c] - after[a]));
        float trace = Vector3.Dot(x, y) + Vector3.Dot(p, q) + Vector3.Dot(Vector3.Cross(p, x), Vector3.Cross(q, y));
        return MathF.Acos(Math.Clamp((trace - 1) / 2, -1, 1)) * 180 / MathF.PI;
    }

    private float Hottest(int n)
    {
        int piece = Id(n);
        float hottest = float.NegativeInfinity;
        for (int i = 0; i < volume.Inside.Length; i++)
            if (volume.Inside[i] && Soft.PieceOf(i) == piece) hottest = Math.Max(hottest, scene.Heat.Temperature[i]);
        return hottest;
    }

    internal bool Run()
    {
        var middle = scene.Dish!.Middle;
        Vector2[] places = [new(-.056f, -.051f), new(.056f, -.051f), new(.056f, .051f), new(-.056f, .051f)];
        for (int i = 0; i < 4; i++)
        {
            cuts[i] = serve(i);
            if (cuts[i] < 0 || !Soft.IsServed(Id(i))) return Miss($"cannot plate slice {i + 1}");
            if (!Slide(i, middle + places[i])) return false;
        }
        say("1 four separate slices", Soft.ServedCount == 4 && Enumerable.Range(0, 4).Select(Id).Distinct().Count() == 4);
        say("four slices keep the small plate", !scene.Dish.LongPlate && scene.Dish.Middle == scene.Dish.Home &&
            scene.Dish.Half == new Vector2(MeatDish.Edge));
        shot("plate-01-four");
        const int a = 3, b = 2;
        var first = Soft.At(cuts[a]);
        if (!Slide(a, XZ(Centre(a)) + new Vector2(.005f, 0))) return false;
        var change = XZ(Soft.At(cuts[a]) - first);
        say($"2 moved {change * 1000} mm", Vector2.Distance(change, new(.005f, 0)) <= .0015f);
        shot("plate-02-fine");
        var before = Shell(a);
        if (!Rotate(a, MathF.PI * .5f)) return false;
        var turned = Shell(a);
        float degrees = Turned(before, turned, false);
        say($"3 handle {degrees:F2} degrees", Math.Abs(degrees - 90) < 1);
        shot("plate-03-turn");
        if (!button("立てる")) return false;
        float tilt = Turned(turned, Shell(a), true);
        say($"4 stood on edge {tilt:F2} degrees", Math.Abs(tilt - 90) < 1);
        shot("plate-04-up");
        if (!button("倒す")) return false;
        float back = Turned(turned, Shell(a), true);
        say($"4 laid down again, residual turn {back:F3} degrees", back < 1);

        // Aim just short of the exposed opposite edges, without consulting
        // the snap resolver. Measure the resulting gap from the real shell.
        var left = Shell(a).MaxBy(p => p.X);
        var right = Shell(b).MinBy(p => p.X);
        var target = XZ(Centre(a) + right - left) - new Vector2(.0022f, 0);
        if (!Slide(a, target, "plate-05-edge", "縁をそろえる")) return false;
        float gap = right.X - Shell(a).Max(p => p.X);
        say($"5 adjacent edges {gap * 1000:F3} mm", gap >= 0 && gap <= .002f && gap < .0022f);
        if (!Slide(a, XZ(Centre(a)) - new Vector2(.022f, 0))) return false;
        float away = right.X - Shell(a).Max(p => p.X);
        say($"6 pulled free {away * 1000:F2} mm", away - gap > .015f);
        shot("plate-06-away");
        if (!Slide(a, XZ(Centre(b)) + new Vector2(.0015f, 0), "plate-07-above", "真上に重ねる")) return false;
        float support = Shell(a).Min(p => Soft.ServingGap(Id(a), p));
        say($"7 stacked {1000 * support:F3} mm from support", Vector2.Distance(XZ(Centre(a)), XZ(Centre(b))) < .0005f &&
            Centre(a).Y > Centre(b).Y && support is >= -.002f and <= .002f);
        if (!button("くっつける")) return false;
        var start = Soft.At(cuts[b]);
        var relative = Soft.At(cuts[a]) - start;
        if (!Slide(a, XZ(Centre(a)) - new Vector2(.026f, .011f))) return false;
        float drift = Vector3.Distance(Soft.At(cuts[a]) - Soft.At(cuts[b]), relative);
        say($"8 joined, relative drift {drift * 1000:F4} mm", Soft.JoinedPlate(Id(a)) && Soft.JoinedPlate(Id(b)) &&
            Vector3.Distance(start, Soft.At(cuts[b])) > .015f && drift <= .0005f);
        shot("plate-08-joined");
        var one = Shell(a); var two = Shell(b);
        if (!Rotate(a, MathF.PI * .5f)) return false;
        float angleA = Turned(one, Shell(a), false), angleB = Turned(two, Shell(b), false);
        var expected = new Vector3(-relative.Z, relative.Y, relative.X);
        say($"8 both turned {angleA:F2} and {angleB:F2} degrees", Math.Abs(angleA - 90) < 1 && Math.Abs(angleB - 90) < 1 &&
            Vector3.Distance(Soft.At(cuts[a]) - Soft.At(cuts[b]), expected) <= .0005f);
        if (!button("はずす")) return false;
        var fixedAt = Soft.At(cuts[b]);
        if (!Slide(a, XZ(Centre(a)) + new Vector2(.005f, 0))) return false;
        say("9 detached, the lower slice stayed", !Soft.JoinedPlate(Id(a)) && !Soft.JoinedPlate(Id(b)) &&
            Vector3.Distance(Soft.At(cuts[b]), fixedAt) <= .0005f && Vector3.Distance(Soft.At(cuts[a]) - fixedAt, expected) > .0035f);
        shot("plate-09-apart");
        if (!button("くっつける")) return false;
        cuts[4] = serve(4);
        if (cuts[4] < 0 || !Soft.IsServed(Id(4))) return Miss("cannot plate the head");
        say("the head expands the wood", scene.Dish.LongPlate);
        var skull = Soft.At(cuts[4]);
        if (!Slide(4, XZ(Centre(4)) + new Vector2(-.024f, 0))) return false;
        say("10 moved head, pair still together", XZ(Soft.At(cuts[4]) - skull).Length() > .015f &&
            Soft.JoinedPlate(Id(a)) && Soft.JoinedPlate(Id(b)));
        shot("plate-10-head");
        if (!button("岩にのせる") || Grip(a) is not { } visible) return Miss("pair not accessible after removing head");
        tap(visible.At);
        float cold = Hottest(a);
        if (Soft.PieceOf(selected()) != Id(a) || !button("網で焼く")) return Miss("cannot send the upper slice to the grate");
        for (int i = 0; i < 120; i++) frame();
        float hot = Hottest(a);
        say($"11 detached on grate, {cold:F1} to {hot:F1} C", !Soft.IsServed(Id(a)) && !Soft.JoinedPlate(Id(b)) &&
            Soft.IsServed(Id(b)) && scene.Fire!.OnNet(Soft.At(cuts[a]), .01f) && hot > cold);
        shot("plate-11-grate");
        var resting = Enumerable.Range(0, 3).Select(Shell).ToArray();
        var pins = cuts.Take(3).Select(Soft.At).ToArray();
        float slide = 0, penetration = 0;
        for (int k = 0; k < 300; k++)
        {
            frame();
            for (int i = 0; i < 3; i++) slide = Math.Max(slide, Vector3.Distance(Soft.At(cuts[i]), pins[i]));
        }
        for (int i = 0; i < 3; i++)
        {
            var points = Shell(i);
            if (!Soft.IsServed(Id(i)) || points.Count != resting[i].Count) return Miss("resting shell changed");
            for (int j = 0; j < points.Count; j++)
            {
                slide = Math.Max(slide, Vector3.Distance(points[j], resting[i][j]));
                penetration = Math.Max(penetration, -Soft.ServingGap(Id(i), points[j]));
            }
        }
        say($"12 after 300 frames, drift {slide * 1000:F4} mm, penetration {penetration * 1000:F4} mm",
            Soft.ServedCount == 3 && slide <= .00001f && penetration <= .002f && Soft.FiniteOff());
        // The check waits for every picture, which play does not: a frame is set against the same frame with nothing moved.
        double still = 0;
        for (int k = 0; k < 20; k++) { long t = Stopwatch.GetTimestamp(); draw(); still += Stopwatch.GetElapsedTime(t).TotalMilliseconds / 20; }
        say($"moving a piece costs {work / moves:F3} ms, at most {workMost:F3}; a picture alone {still:F1} ms", workMost < 8);
        say($"drawn move frames {moves}, mean {total / moves:F3} ms, max {slowest:F3} ms, over 16.7 ms: {overBudget}",
            moves > 0 && double.IsFinite(total));
        shot("plate-12-still");
        return true;
    }
}
