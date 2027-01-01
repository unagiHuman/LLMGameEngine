using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal enum ControlKind
{
    Bench, Deer, Photo, Spin, Stop, Fast, Normal, Knife, Saw, Lay, Whole,
    Back, Belly, Side, Far, Head, Tail, Cut, Hide, Shin, Exact, ChangeSaw,
    Net, Plate, Rock, Pole, Flip, Divide, Peel, Pierce, Tie, Stand, Flatten, Join, Separate,
    More, Return, Finish, Continue, Review, CloseReview, Album, Restart, Resume,
    SameForest, OtherForest, EarthDig, EarthUncover, EarthLeaf, EarthBack, EarthRewrap, EarthTurn,
    MakeView, MakeDig, MakeUndo, MakeClear, MakeTurn, MakeBack, MakePlace, MakePhoto, MakeOpen, MakePeek, MakeSide, MakeHang, MakeUntie, MakeKindle, MakeMaterial, MakeDone, DeerFull, MakeSnap, MakePlan, MakeThermal, MakeHeight, MakeEdge, MakeRack, RoastView, MakeAdjust, MakeDial, MakeBall, MakeDetails, MakeLayer
}
internal enum ControlStyle { Button, Main, Option, Knife, Saw, End }
internal readonly record struct ControlId(ControlKind Kind, int Grain, int Place, int Piece,
    CookingAction Cooking = CookingAction.None, int Part = -1);

internal readonly record struct MeatControl(ControlId Id, string Text, UiBounds At, Action Do,
    ControlStyle Style = ControlStyle.Button, string? Reason = null)
{
    internal bool Enabled => Reason == null;
    internal static MeatControl? Hit(IReadOnlyList<MeatControl> controls, Vector2 at)
    {
        for (int n = controls.Count - 1; n >= 0; n--)
            if (MeatWords.Inside(controls[n].At, at)) return controls[n];
        return null;
    }

    internal bool Left(Vector2 point, bool finger)
    {
        float d = finger ? 24 : 13;
        return point.X * 1920 < At.X - d || point.Y * 1080 < At.Y - d ||
            point.X * 1920 > At.X + At.Width + d || point.Y * 1080 > At.Y + At.Height + d;
    }

    internal static float Overlap(UiBounds a, UiBounds b, float gap = 0) =>
        Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width + gap) - Math.Max(a.X, b.X - gap)) *
        Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height + gap) - Math.Max(a.Y, b.Y - gap));

    // Try both rails, then the edges above and below the food. Keep the order
    // deterministic when several slots are equally good.
    internal static void Arrange(List<MeatControl> menu, bool thumb, bool small,
        IReadOnlyList<MeatVisible> food, IEnumerable<UiBounds> reserved)
    {
        if (menu.Count == 0) return;
        float w = thumb ? small ? 252 : 312 : small ? 195 : 248;
        float h = thumb ? 124 : small ? 74 : 92;
        float step = h + 24;
        var keep = reserved.ToList();
        var slots = new List<UiBounds>();
        int rows = Math.Min(menu.Count, thumb ? 5 : 7);
        float y0 = Math.Clamp(520 - (rows * step - 24) / 2, 176, 940);
        foreach (float x in new[] { 1896 - w, 24f })
        {
            for (int i = 0; i < rows; i++) slots.Add(new(x, y0 + step * i, w, h));
            for (float y = 176; y + h <= 1060; y += step) slots.Add(new(x, y, w, h));
        }
        for (float x = 1896 - w; x >= 24; x -= w + 24)
        {
            slots.Add(new(x, 24, w, h));
            slots.Add(new(x, 1056 - h, w, h));
        }
        for (int i = 0; i < menu.Count; i++)
        {
            float Cost(UiBounds box)
            {
                if (box.Y + h > 1060 || keep.Any(q => Overlap(box, q, 23) > 0)) return float.MaxValue;
                float cost = 0;
                foreach (var cut in food)
                    cost += Overlap(box, cut.Bounds, 8) / Math.Max(1, cut.Bounds.Width * cut.Bounds.Height);
                return cost;
            }
            var best = slots.MinBy(Cost);
            if (Cost(best) > 0)
            {
                // A free rectangle can slide left and up until it touches
                // another object. Check those edges before covering any food.
                var xs = new List<float> { 24 };
                var ys = new List<float> { 24 };
                void Edges(UiBounds b, float gap)
                {
                    if (b.X + b.Width + gap <= 1896 - w) xs.Add(b.X + b.Width + gap);
                    if (b.Y + b.Height + gap <= 1056 - h) ys.Add(b.Y + b.Height + gap);
                }
                foreach (var b in keep) Edges(b, 24);
                foreach (var cut in food) Edges(cut.Bounds, 9);
                float least = Cost(best);
                foreach (float y in ys)
                    foreach (float x in xs)
                    {
                        var candidate = new UiBounds(x, y, w, h);
                        float cost = Cost(candidate);
                        if (cost < least) (least, best) = (cost, candidate);
                    }
            }
            if (menu[i].Id.Kind == ControlKind.Pole && menu.Any(b => b.Id.Kind == ControlKind.Rock))
            {
                // The secondary spit option on a grate stays finger-sized.
                float narrow = thumb ? 244 : 196;
                best = new(best.X + (best.Width - narrow) / 2, best.Y, narrow, thumb ? h : 76);
            }
            keep.Add(best);
            menu[i] = menu[i] with { At = best };
        }
    }
}

internal sealed partial class MeatWords
{
    internal UiLayer DrawControl(MeatControl button, Vector2 pointer, bool saw)
    {
        var r = button.At;
        if (button.Style is ControlStyle.Saw or ControlStyle.Knife)
            return Tool(r, button.Style == ControlStyle.Saw, saw == (button.Style == ControlStyle.Saw));
        if (button.Style == ControlStyle.Button && button.Enabled)
            return Buttons([(button.Text, r)], pointer)!;
        var c = new UiCanvas(Width, Height);
        bool on = Inside(r, pointer), main = button.Style == ControlStyle.Main;
        c.AddPanel(r, new(!button.Enabled ? new Vector3(.035f) :
            main ? on ? new(1, .62f, .16f) : new(.72f, .36f, .05f) :
            on ? new(.30f, .16f, .03f) : new(.06f, .045f, .035f), .95f));
        void Centre(string text, float y, int size, Vector3 colour)
        {
            var t = Side(text, size);
            Put(c, t, r.X + (r.Width - text.Length * size) / 2, y - t.Height / 2f, colour, 1);
        }
        string label = button.Id.Kind == ControlKind.Exact ? "描いた線のまま" : button.Text;
        Centre(label, r.Y + r.Height * (button.Enabled ? .50f : .28f),
            Thumb ? MeatThumb.Main : Math.Min(button.Enabled ? 40 : 30, (int)((r.Width - 8) / label.Length)),
            button.Enabled ? Pale : new Vector3(.52f));
        if (button.Reason is { } reason)
            Centre(reason, r.Y + r.Height * .73f, Thumb ? 36 : 25, new Vector3(.78f));
        return c.Build();
    }
}
