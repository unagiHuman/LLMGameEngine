#if !IOS
using System.Diagnostics;
using System.Numerics;
using Engine.Gameplay;
using Engine.Rendering;
using static Engine.Gameplay.PointerEventKind;

namespace MeatVolumePrototype;

// CPU-only. The only shortcuts are fixture setup and the initial camera for
// each case. Every gesture, including cancellations, goes through MapTouch.
internal sealed class MeatControlChecks(MeatScene scene, MeatVolume volume, MeatPole pole,
    MeatFireView fire, Func<Vector3, Vector2> screen, Action<int> frames, Action<int> look,
    Action<PointerEventKind, Vector2, string> pointer, Func<List<MeatControl>> draw,
    Func<MeatControlChecks.State> read, bool thumb)
{
    internal readonly record struct State(int Selected, int Down, ControlId? Pressed, bool Fast,
        bool Flying, bool Line, bool Holding, bool Turning, int Place);
    private const int Deer = 1, Work = 2, Rock = 3, Grate = 4, Dish = 5, Pole = 6;
    private static readonly int[] Delays = [0, 1, 3, 6, 7, 8, 15];
    private readonly MeatSoft soft = scene.Soft;
    private readonly int[] cuts = MeatControlFixture.Grains(volume, scene.Soft);
    private int failed, count;
    private int Piece(int n) => soft.PieceOf(cuts[n]);
    private bool Check(bool pass, string name)
    {
        count++;
        if (!pass) { failed++; Console.WriteLine($"FAIL {name}, {read()}"); }
        return pass;
    }
    private static Vector2 Centre(UiBounds b) => new((b.X + b.Width / 2) / 1920, (b.Y + b.Height / 2) / 1080);
    private void Send(PointerEventKind kind, Vector2 at) => pointer(kind, at, "A");
    private void Tap(Vector2 at) { Send(Down, at); Send(Up, at); }
    private void Second(Vector2 at)
    {
        var other = new Vector2(.17f, .26f);
        pointer(Down, other, "B");
        pointer(Up, other, "B");
        Send(Up, at);
    }
    private bool Press(ControlKind kind)
    {
        var controls = draw();
        var key = controls.FirstOrDefault(b => b.Id.Kind == kind);
        if (!Check(key.Do != null && key.Enabled, $"missing {kind} in {string.Join("/", controls.Select(b => b.Text))}")) return false;
        Tap(Centre(key.At));
        return true;
    }

    // These expectations use the physical corners of a known rectangular
    // fillet, never the picker's result, a label or a search for a passing pixel.
    private Vector2 Point(int n, float x = 0)
    {
        var (lo, hi) = soft.BoundsOf(Piece(n), Quaternion.Identity, default);
        var p = (lo + hi) / 2;
        return screen(new(p.X + x * (hi.X - lo.X) / 2, hi.Y - .001f, p.Z));
    }
    private Vector3[] Pose(int n) => [soft.At(cuts[n]), soft.At(cuts[n] + 3),
        soft.At(cuts[n] + volume.Nx), soft.At(cuts[n] + 3 * volume.Nx * volume.Ny)];
    private float Drift(int n, Vector3[] before) => Pose(n).Zip(before, Vector3.Distance).Max();
    private (float, float, float, Vector3) Camera() => (scene.Yaw, scene.Pitch, scene.Distance, scene.Target);

    private void Audit(string name)
    {
        var list = draw();
        if (thumb) Check(MeatThumb.Fits(list.Select(b => b.At)), $"{name} touch gaps");
        foreach (var b in list)
        {
            var at = Centre(b.At);
            Send(Down, at);
            Check(read().Pressed == (b.Enabled ? b.Id : null), $"{name} drawn/hit {b.Text}");
            Send(Cancel, at);
        }
        Check(list.All(b => b.Text != "次へ" && !b.Text.StartsWith("火へ")), $"{name} no old targets");
    }
    private void Supports(int number)
    {
        var f = scene.Fire!;
        for (int n = 0; n < number; n++)
            soft.Put(Piece(n), Quaternion.Identity, f.NetMiddle + new Vector2((n - (number - 1) * .5f) * .044f, 0), f.Top + .001f);
        look(Grate);
        frames(38);
        var camera = Camera();
        Audit($"grate x{number}");
        var targets = Enumerable.Range(0, number).Select(n => Point(n)).ToArray();
        foreach (float x in new[] { 0, -.85f, .85f })
            for (int n = 0; n < number; n++)
            {
                var at = Point(n, x);
                Send(Down, at);
                var list = draw();
                Check(soft.PieceOf(read().Down) == Piece(n) && fire.Cards.Any(t => t.Piece == Piece(n) && t.Selected),
                    $"x{number} down {n} edge {x} at {at}");
                Send(Up, at);
                list = draw();
                Check(soft.PieceOf(read().Selected) == Piece(n) &&
                    list.Any(b => b.Id.Kind == ControlKind.Flip && b.Id.Piece == Piece(n)), $"x{number} select {n} edge {x}");
                Check(!read().Flying && camera == Camera(), $"x{number} selection stable");
                Check(list.All(b => scene.VisibleMeat().All(m => MeatControl.Overlap(b.At, m.Bounds) == 0)) &&
                    targets.All(p => MeatControl.Hit(list, p) == null), $"x{number} clear of food");
            }
        Audit($"selected x{number}");
        Tap(targets[1]);
        var before = Enumerable.Range(0, number).Select(Pose).ToArray();
        if (Press(ControlKind.Flip))
        {
            Check(read().Turning, "B started turning");
            frames(HeatChecks.Turning + 32);
            Check(Drift(1, before[1]) > .006f && !read().Turning, "B turned");
            foreach (int n in Enumerable.Range(0, number).Where(i => i != 1))
                Check(Drift(n, before[n]) < .002f, $"x{number} neighbour {n} displacement {Drift(n, before[n])}");
        }
        Check(Camera() == camera && !read().Flying, "no auto frame on flip");
        draw();
        var labels = fire.Cards.ToArray();
        Check(labels.Length == number, $"x{number} label count {labels.Length}");
        foreach (var t in labels)
        {
            int i = Array.FindIndex(cuts, g => soft.PieceOf(g) == t.Piece);
            float x = targets[i].X * 1920;
            Check(t.At.Y + t.At.Height <= t.Meat.Y && t.At.X <= x && t.At.X + t.At.Width >= x &&
                Math.Abs(t.Tip.X - x) < t.Meat.Width / 2 + 4, $"x{number} {i} label {t.At} food {t.Meat}");
            Check(labels.All(b => b.Piece == t.Piece || MeatControl.Overlap(t.At, b.At) == 0), $"x{number} timer overlap");
        }
        if (labels.Length > 0)
        {
            var start = Centre(labels[0].At);
            Tap(start);
            Check(Camera() == camera && !read().Flying && read().Selected < 0, "label tap does not approach");
            Send(Down, start); Send(Move, start + new Vector2(.065f, 0)); Send(Up, start + new Vector2(.065f, 0));
            Check(!read().Flying && read().Selected < 0 && Camera() != camera, "pan through label");
        }
    }

    private void Interrupted(int n, int place, bool turn = false)
    {
        bool plate = place == Dish;
        string site = turn ? "plate angle" : plate ? "plate" : place == Work ? "rock" : "net";
        var view = Camera();
        foreach (int delay in Delays.Append(-1).Append(-2))
        {
            Vector2 from = plate ? screen(soft.PlateCentre(Piece(n))) : Point(n);
            if (turn)
            {
                Tap(from);
                from = soft.PlateHandle(Piece(n), screen).Ring;
            }
            Vector2 to = from + new Vector2(.054f, .035f);
            var before = Pose(n);
            Send(Down, from); Send(Move, to);
            Check(read().Holding, $"begin {site} move");
            frames(Math.Max(delay, 0));
            Check(view == Camera() && !read().Flying, $"no camera change moving {site} at {delay}");
            if (delay == -1) Send(CancelAll, to);
            else if (delay == -2) Send(Up, new(-.01f, .4f));
            else Second(to);
            Check(!read().Holding && !soft.Holding && !soft.Placing && Drift(n, before) < .0001f &&
                (plate ? soft.IsServed(Piece(n)) : scene.Fire!.OnNet(soft.At(cuts[n])) == (place == Grate)),
                $"restore {site} at {delay}, drift {Drift(n, before)}");
            scene.Move();
        }
    }

    private void Bench()
    {
        var floor = scene.BoardTop + .002f;
        soft.Put(Piece(0), Quaternion.Identity, default, floor);
        look(Work);
        frames(30);
        var view = Camera();
        Tap(Point(0));
        Check(soft.PieceOf(read().Selected) == Piece(0) &&
            draw().Count(b => b.Id.Grain >= 0) == 4, "rock menu");
        Audit("rock menu");
        Tap(new(.39f, .28f));
        Check(read().Selected < 0 && !read().Flying && Camera() == view, "empty tap dismisses without moving");
        Interrupted(0, Work);

        // Put a second piece between the viewer and A, along the ray to A.
        // A is still present at the same point and must never win this press.
        var at = Point(0);
        var (lo, hi) = soft.BoundsOf(Piece(0), Quaternion.Identity, default);
        var front = Vector3.Lerp((lo + hi) / 2, scene.Eye, .09f);
        soft.Put(Piece(1), Quaternion.Identity, new(front.X, front.Z), front.Y - .009f);
        scene.Move();
        Tap(at);
        Check(soft.PieceOf(read().Selected) == Piece(1), "front cut hides A");
        Tap(new(.39f, .28f));

        soft.Put(Piece(1), Quaternion.Identity, new(.12f, .02f), floor);
        frames(20);
        Tap(Point(0));
        if (!Press(ControlKind.Net)) return;
        frames(90);
        Check(read().Place == Grate && !read().Flying, "first cut approaches fire");
        look(Work);
        view = Camera();
        Tap(Point(1));
        if (!Press(ControlKind.Net)) return;
        frames(90);
        Check(read().Place == Work && !read().Flying && view == Camera() &&
            scene.Fire!.OnNet(soft.At(cuts[1]), .05f), "extra cut stays at bench");
    }

    private void Contacts()
    {
        look(Deer);
        var start = screen(scene.Kitchen!.LoinSet.To);
        foreach (int delay in Delays)
        {
            Send(Down, start); Send(Move, start + new Vector2(.035f, .05f));
            Check(read().Line, $"begin line {delay}");
            frames(delay); Second(start);
            Check(!read().Line && !soft.Holding && read().Place == Deer, $"cancel line {delay}");
        }
        Audit("deer");
        var key = draw().Single(b => b.Id.Kind == ControlKind.Bench);
        var centre = Centre(key.At);
        Send(Down, centre); Send(Move, new(.55f,.65f)); Send(Move, centre); Send(Up, centre);
        Check(read().Place == Deer && !read().Flying, "leave button and return");
        foreach (int delay in Delays)
        {
            Send(Down, centre); frames(delay); Second(centre);
            Check(read().Place == Deer && !read().Flying, $"cancel button {delay}");
        }
    }

    private void Spit()
    {
        look(Pole);
        if (!Check(pole.Mount(cuts[4], true, false, 0), "mount spit")) return;
        frames(MeatPole.FixFrames + 12);
        pole.Auto = false;
        var handle = screen(pole.Handle);
        Audit("spit");
        foreach (int delay in Delays.Append(-1).Append(-2))
        {
            float angle = pole.Angle;
            var to = handle + new Vector2(0, .11f);
            Send(Down, handle); Send(Move, to);
            Check(Math.Abs(pole.Angle - angle) > .5f, "vertical crank");
            frames(Math.Max(0, delay));
            if (delay == -2) Send(Up, new(1.01f, .7f)); else if (delay < 0) Send(CancelAll, to); else Second(to);
            Check(!pole.Auto && Math.Abs(pole.Angle - angle) < .0001f && read().Selected < 0,
                $"cancel crank {delay}");
        }
        var spin = draw().Single(b => b.Id.Kind == ControlKind.Spin);
        Send(Down, Centre(spin.At));
        pole.Auto = true; // same rectangle now holds Stop
        Send(Up, Centre(spin.At));
        Check(pole.Auto, "a changed command must not fire on release");
        pole.Auto = false;
        // A tied cut sits below the rod. The point on the axis is bare wood.
        var wood = screen(pole.Middle(pole.Loads[0]));
        Tap(wood);
        Check(read().Selected < 0, "wood does not select the meat below");
        var dinner = screen(Vector3.Transform(soft.At(cuts[4]), pole.Rotation));
        Tap(dinner);
        Check(soft.PieceOf(read().Selected) == Piece(4) && draw().Any(b => b.Id.Kind == ControlKind.Plate) &&
            fire.Cards.Any(b => b.Selected && b.Card.OnPole), $"select roast at {dinner}, rod {wood}");
        Tap(new(.4f,.30f));
        pole.Auto = true;
        var was = Camera();
        Send(Down, handle); Send(Move, handle - new Vector2(.06f,0)); Send(Up, handle - new Vector2(.06f,0));
        Check(pole.Auto && Camera() != was, "horizontal crank pans without stopping");
        draw();
        var timer = fire.Cards.Single(c => c.Card.OnPole);
        for (int step = 0; step < 4; step++)
        {
            frames(10); draw();
            Check(fire.Cards.Any(c => c.Card.OnPole && c.At.Y == timer.At.Y),
                $"stable label while turning at {pole.Angle:F2}, start {timer.At.Y}, now {fire.Cards.FirstOrDefault(c => c.Card.OnPole).At.Y}");
        }
        if (Press(ControlKind.Fast))
            Check(read().Fast && draw().Any(b => b.Enabled && b.Id.Kind == ControlKind.Normal), "can always restore speed");
        if (Press(ControlKind.Normal))
            Check(!read().Fast, "normal speed is operable");
        Press(ControlKind.Fast);
        var a = new Vector2(.25f, .59f);
        Send(Down, a);
        for (int i = 1; i <= 7; i++) Send(Move, a + new Vector2(.09f * i, 0));
        Send(Up, a + new Vector2(.63f, 0));
        frames(1);
        var after = Camera();
        var controls = draw();
        Check(read().Place == Pole && !read().Flying && pole.Auto && !read().Fast &&
            !fire.PoleVisible && !fire.Cards.Any(c => c.Card.OnPole) &&
            controls.All(b => b.Id.Kind is not (ControlKind.Spin or ControlKind.Stop or ControlKind.Fast or ControlKind.Normal)) &&
            Camera() == after, "spit offscreen, no control and no camera reset");
        foreach (var place in new[] { Work, Rock })
        {
            look(place);
            Check(!read().Fast && draw().All(b => b.Id.Kind is not (ControlKind.Fast or ControlKind.Normal)), $"no speed control in {place}");
            var d = scene.Dish!;
            foreach (var offset in new[] { Vector2.Zero, new Vector2(d.Half.X, 0), new Vector2(0, d.Half.Y) })
            {
                var p = d.Middle + offset;
                var point = screen(new(p.X, d.Floor, p.Y));
                if (place == Work) Check(point is { X: >= 0 and <= 1, Y: >= 0 and <= 1 }, $"plate point {point} in view");
                Send(Down, point);
                Check(read().Pressed?.Kind != ControlKind.Fast, $"plate at {point} not a speed button");
                Send(Up, point);
                Check(!read().Fast, "no speed change");
                if (read().Flying) look(place);
            }
        }
    }

    internal bool Run()
    {
        var watch = Stopwatch.StartNew();
        if (thumb)
            foreach (int height in new[] { 180, 219, 320, 360, 375, 390, 430 })
                Check(MeatWords.TimerFont(true, height) * height >= 13 * 1080, $"timer size at {height} CSS pixels");
        if (thumb)
            for (int n = 1; n <= 9; n++)
            {
                var items = Enumerable.Repeat(default(MeatControl), n).ToList();
                MeatControl.Arrange(items, true, false, [], [new(248, 24, 276, 128), new(24, 822, 480, 174)]);
                Check(MeatThumb.Fits(items.Select(b => b.At)), $"plate menu x{n} at 390 CSS pixels");
            }
        Contacts();
        Bench();
        for (int n = 3; n <= 5; n++) Supports(n);
        look(Grate);
        Interrupted(0, Grate);
        Tap(Point(0));
        if (Press(ControlKind.Plate))
        {
            frames(65);
            if (Check(soft.IsServed(Piece(0)), "served cut"))
            {
                var p = screen(soft.PlateCentre(Piece(0)));
                var pose = Pose(0);
                Send(Down, p); Send(Move, p + new Vector2(.004f, .004f)); Send(Up, p);
                Check(Drift(0, pose) < .0001f && soft.PieceOf(read().Selected) == Piece(0), "plate tap jitter");
                Interrupted(0, Dish);
                Interrupted(0, Dish, true);
                look(Grate);
                Tap(Point(1));
                if (Press(ControlKind.Plate))
                {
                    frames(90);
                    if (Check(soft.IsServed(Piece(1)) && soft.IsServed(Piece(0)), "two servings"))
                    {
                        if (read().Place != Dish) look(Dish);
                        foreach (int n in new[] { 0, 1, 0 })
                        {
                            Tap(screen(soft.PlateCentre(Piece(n))));
                            var menu = draw();
                            Check(soft.PieceOf(read().Selected) == Piece(n) &&
                                menu.Any(b => b.Id.Kind == ControlKind.Net && b.Id.Piece == Piece(n)) &&
                                menu.All(b => b.Id.Grain < 0 || b.Id.Piece == Piece(n)), $"plate switches directly to {n}");
                        }
                        Audit("plate");
                    }
                }
            }
        }
        Spit();
        Console.WriteLine($"controls {(thumb ? "thumb" : "mouse")}: {count} checks, {failed} failed, {watch.Elapsed.TotalSeconds:F2}s");
        return failed == 0;
    }
}
#endif
