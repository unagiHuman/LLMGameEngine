using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// The fire controls and their labels use the same visible meat as the picker.
/// A timer is paint only. It never enters the list of input targets.
/// </summary>
internal sealed class MeatFireView
{
    internal readonly record struct Label(int Piece, UiBounds Meat, UiBounds At, Vector2 Tip,
        MeatWords.Card Card, string Time, bool Selected);
    private readonly List<Label> labels = [];
    internal IReadOnlyList<Label> Cards => labels;
    internal bool PoleVisible { get; private set; }
    internal bool NetVisible { get; private set; }
    // The keys of a fire belong to the fire one looks at, not to one at the rim of the picture.
    internal bool PoleFaced { get; private set; }
    internal bool NetFaced { get; private set; }
    internal bool Visible(int piece) => shown.Contains(piece);

    private HashSet<int> shown = [], next = [];
    private readonly List<(MeatVisible Food, MeatPole.Load? Load, MeatGauge.Lump? Reading)> cooking = [];
    private IReadOnlyList<MeatVisible> food = [];
    private MeatScene scene = null!;
    private MeatPole? pole;
    private MeatGauge? gauge;
    private int carried, lastTick;
    private readonly List<UiBounds> keep = [];
    private readonly Dictionary<int, (Vector2 Anchor, Vector2 Offset)> previous = [];
    private readonly Dictionary<MeatGauge.Lump, int> marks = [];
    private (int Until, int Priority, MeatGauge.Lump? Source, string? Text) alert;
    internal string? Notice { get; private set; }

    internal void Refresh(MeatScene world, MeatPole? shaft, MeatGauge? net, int tick, int held)
    {
        if (scene != world || pole != shaft || gauge != net || tick < lastTick)
        {
            previous.Clear();
            shown.Clear();
            marks.Clear();
            alert = default;
        }
        (scene, pole, gauge, lastTick) = (world, shaft, net, tick);
        var soft = world.Soft;
        carried = soft.PieceOf(held);
        food = world.VisibleMeat();
        PoleVisible = NetVisible = PoleFaced = NetFaced = false;
        next.Clear();
        cooking.Clear();
        for (int i = 0; i < food.Count; i++)
        {
            var m = food[i];
            int p = m.Piece;
            if (p < 0 || p == carried || p == soft.NailedPiece || soft.IsServed(p)) continue;
            var load = shaft?.On(p);
            var reading = load?.Card ?? net?.Of(p);
            if (load != null)
            {
                if (load.Ticks < MeatPole.FixFrames) continue;
            }
            else if (!world.Fire!.OnNet(m.Middle, .05f)) continue;
            // Geometric visibility is immediate. The gauge can lag a freshly
            // dropped cut by 15 ticks, and tiny cuts can have no sample at all.
            // A cut on the grate needs its label even when another one stands half before it.
#if WEB
            if (WebCookingHud.Visible(m.VisibleRatio,load == null ? 0 : 1,shown.Contains(p) ? 1 : 0) == 0) continue;
#else
            if (m.VisibleRatio < (load == null ? shown.Contains(p) ? .10f : .18f : shown.Contains(p) ? .40f : .60f)) continue;
#endif
            bool faced = m.Bounds.X < 1344 && m.Bounds.X + m.Bounds.Width > 576;
            if (load != null) { PoleVisible = true; PoleFaced |= faced; } else { NetVisible = true; NetFaced |= faced; }
            next.Add(p);
            if (reading != null && soft.PieceOf(reading.Anchor) != p) reading = null;
            cooking.Add((m, load, reading));
        }
        (shown, next) = (next, shown);
    }

    // Remember crossings even while a label is visible. Leaving the fire
    // must not replay an old "ready" event. The bits belong to the same
    // observations that stop fast-forward, and are never modified here.
    private void Notifications(int tick, bool byDeer)
    {
        if (alert.Until <= tick) alert = default;
        bool stillCooking = false;
        void Check(MeatGauge.Lump g, bool shaft)
        {
            int p = scene.Soft.PieceOf(g.Anchor);
            if (p != g.Piece || p < 0 || carried == p || scene.Soft.IsServed(p)) return;
            if (!shaft && (pole?.On(p) != null || !scene.Fire!.OnNet(g.Top with { Y = scene.Fire.Top }, .05f))) return;
            int crossed = g.Marks & ~marks.GetValueOrDefault(g);
            marks[g] = g.Marks;
            if (!byDeer && Visible(p)) return;
            if (alert.Source == g) stillCooking = true;
            int priority = (crossed & 4) != 0 ? 3 : (crossed & 2) != 0 ? 2 : (crossed & 1) != 0 ? 1 : 0;
            if (priority == 0 || priority < alert.Priority) return;
#if WEB
            var text = WebCookingHud.Read(CookCaption.Notice,shaft ? TimerFact.Shaft : 0,n:priority).State;
            alert = (tick + 150, priority, g, text);
#else
            string state = priority == 3 ? "焦げそう" : priority == 2 ? "食べごろ" : shaft ? "回しどき" : "裏返しどき";
            alert = (tick + 150, priority, g, (shaft ? "竿の肉　" : "網の肉　") + state);
#endif
            stillCooking = true;
        }
        if (gauge != null) foreach (var g in gauge.Lumps) Check(g, false);
        if (pole != null) foreach (var load in pole.Loads) if (load.Prepared) Check(load.Card, true);
        if (!stillCooking) alert = default;
        Notice = alert.Text;
        if (marks.Count > (gauge?.Lumps.Count ?? 0) + (pole?.Loads.Count ?? 0))
            foreach (var g in marks.Keys)
                if (gauge?.Of(g.Piece) != g && pole?.On(g.Piece)?.Card != g) marks.Remove(g);
    }

    // Fixed envelope of the rotating cut. The antlers can rise above its
    // back once a turn, but the label does not bob up and down with them.
    private Vector2 Anchor(MeatVisible m, MeatPole.Load? load, in Matrix4x4 camera)
    {
        var b = m.Bounds;
        if (load == null) return new(b.X + b.Width / 2, b.Y);
        var origin = pole!.Centre;
        var centre = Vector4.Transform(pole.Middle(load), camera);
        if (centre.W < .02f) return m.Top;
        float x = (1 + centre.X / centre.W) * 960, y = 1080;
        float radius = load.Reach + .005f;
        for (int n = 0; n < 8; n++)
        {
            var corner = origin + new Vector3((n & 1) == 0 ? load.Low : load.High,
                (n & 2) == 0 ? -radius : radius, (n & 4) == 0 ? -radius : radius);
            var v = Vector4.Transform(corner, camera);
            if (v.W > .02f) y = Math.Min(y, (1 + v.Y / v.W) * 540);
        }
        return new(Math.Clamp(x, 0, 1920), Math.Max(0, y));
    }

    private static readonly float[] Ends = [(MeatGauge.Rare - 25) / 50, (MeatGauge.Ready - 25) / 50,
        (MeatGauge.Late - 25) / 50, (MeatGauge.Over - 25) / 50, 1];

    // The player-built hearth has one cut, which can be completely hidden
    // under a stone. Its timer follows the thermal samples, not net visibility.
    internal UiLayer? DrawYard(MeatWords words, MeatMake yard, IEnumerable<UiBounds> buttons,
        Vector2 at, bool visible, bool draw)
    {
        labels.Clear();
        Notice = null;
#if WEB
        if (!visible || yard.Meat is not { } food)
#else
        if (!visible || yard.MovingFood || yard.Meat is not { } food)
#endif
        {
            previous.Clear();
            return null;
        }
        var soft = yard.Scene.Soft;
        bool head = soft.SkullGrain >= 0 && soft.PieceOf(soft.SkullGrain) == yard.Piece;
        float t = yard.Core;
        bool hot = yard.Heating;
        var reading = MeatGauge.Read(t, yard.BrownTop, yard.BrownBottom, brown: yard.Brown);
#if WEB
        var label = WebCookingHud.Read(CookCaption.Yard,
            (head ? TimerFact.Head : 0) | (hot ? TimerFact.Hot : 0) | (food.Wrap ? TimerFact.Wrap : 0) |
            (food.Suspension > 0 ? TimerFact.Hanging : 0) | (yard.Hottest != null ? TimerFact.Fire : 0),
            reading.Bits, a:yard.Remaining,b:yard.Elapsed,c:yard.Wet);
        string time = label.Time;
        var card = new MeatWords.Card("", label.State, label.Mood, Math.Clamp((t - 25) / 50, 0, 1),
            Ends, time, false, at, true, false, yard.Grain);
#else
        string state = reading.Scorched ? "焦げ" : reading.Over ? "焼きすぎ" :
            reading.Ready ? "食べごろ" : !hot ? "生" : reading.Turn ? "裏返しどき" :
            reading.Rare ? "レア" : yard.Wet > .4f ? "蒸し焼き中" : "加熱中";
        string name = head ? "頭" : "鹿肉";
        string method = food.Wrap ? "葉包み" : food.Suspension > 0 ? "吊るし" :
            yard.Hottest == null && hot ? "余熱" : name;
        int elapsed = (int)yard.Elapsed;
        string time = !hot ? yard.Hottest == null ? "火なし" : "火が遠い" :
            yard.Remaining > 0 && !reading.Ready && !reading.Scorched ?
                $"あと約{(int)MathF.Ceiling(yard.Remaining)}秒" : $"経過{elapsed / 60}:{elapsed % 60:00}";
        int mood = reading.Over || reading.Scorched ? 2 : reading.Ready ? 1 : 0;
        var card = new MeatWords.Card(name, method + "・" + state, mood, Math.Clamp((t - 25) / 50, 0, 1),
            Ends, time, false, at, true, false, yard.Grain);
#endif
        var tip = at * new Vector2(1920,1080);
        keep.Clear();
        keep.AddRange(buttons);
        keep.Add(new(0, 0, 1920, 150));
        var font = words.CardFont;
        var box = Place(tip - new Vector2(0, 96), yard.Piece, words.Thumb, font, 15);
        // A cut at the back of the clearing can leave no space above it.
        if (yard.Creating && box.Y < 150 && box.Width <= 1224)
            box = box with { X = Math.Clamp(tip.X - box.Width / 2, 348, 1572 - box.Width),
                Y = Math.Max(158, tip.Y + 84) };
        labels.Add(new(yard.Piece, default, box, tip, card, time, yard.Selected == food.Id));
        return draw ? words.CookingCards(labels, null, font) : null;
    }
    private static (MeatWords.Card Card, string Time) Reading(MeatVisible m, MeatPole.Load? load,
        MeatGauge.Lump? g, Vector2 at, bool brief, int many=0)
    {
        float t = g?.Core ?? 0;
        var reading = g?.Reading ?? default;
#if WEB
        var label = WebCookingHud.Read(CookCaption.Hearth,
            (g != null ? TimerFact.Sample : 0) | (load != null ? TimerFact.Shaft : 0) |
            (load is { Whole:true, Prepared:true, Heat.OnRack:true } ? TimerFact.Rack : 0) |
            (load is { Prepared:true, Heat.HasFire:true } ? TimerFact.Fire : 0) | (brief ? TimerFact.Brief : 0),
            reading.Bits, many, g?.Left ?? -1, g?.Seconds ?? 0);
        return (new MeatWords.Card("", label.State, label.Mood, Math.Clamp((t - 25) / 50, 0, 1), Ends, "",
            false, at / new Vector2(1920, 1080), true, load != null, g?.Anchor ?? m.Grain), label.Time);
#else
        int mood = !reading.Ready ? 0 : reading.Over ? 2 : 1;
        string state = g == null ? "計測中" : !reading.Rare ? "生" : !reading.Ready ? "レア" :
            !reading.Late ? "食べごろ" : !reading.Over ? "よく焼けた" : "焼きすぎ";
        bool flip = load == null && reading.Turn && mood == 0;
        if (flip) state = "裏返しどき";
        if (reading.Black) (mood, state) = (2, "焦げてきた");
        else if (reading.Dark) (mood, state) = (2, "焦げそう");
        float grams = g?.Grams ?? 0;
        string name = (load?.Whole == true ? "鹿の丸焼き" : "鹿肉") +
            (grams >= 1000 ? $"　{grams / 1000:F1}kg" : grams > 0 ? $"{grams:F0}g" : "");
        string time = "", line = "";
        if (g is { Left: >= 0 })
        {
            int s = g.Left > 10 ? (int)(g.Left / 5 + .5f) * 5 : Math.Max(1, (int)MathF.Ceiling(g.Left));
            line = g.Left >= 60 ? $"約{s / 60}分{s % 60:00}秒" : $"約{s}秒";
            time = (brief ? "" : "あと") + (s >= 60 ? $"{(s + 59) / 60}分" : $"{s}秒");
        }
        if (load is { Whole:true, Prepared:true, Heat.OnRack:true } && g != null)
        {
            if (!load.Heat.HasFire) (mood, state, time) = (0, "火なし", "再点火");
            else if (mood == 0)
            {
                state = !reading.Rare ? "丸焼き中" : "レア";
                if (g.Left >= 0) time = $"あと約{(int)MathF.Ceiling(g.Left)}秒";
                if (g.Left < 0) time = $"経過{(int)g.Seconds}秒";
            }
        }
        // "About to burn" beside a time would read as the time until it burns. Say what helps instead.
        if (mood == 2) time = reading.Dark && !reading.Black && !reading.Ready ? load == null ? "裏返して" : "回して" : "";
        if (many > 0) state = $"{many}枚　{state}";
        return (new MeatWords.Card(name, state, mood, Math.Clamp((t - 25) / 50, 0, 1), Ends, line,
            flip, at / new Vector2(1920, 1080), true, load != null, g?.Anchor ?? m.Grain), time);
#endif
    }

    internal UiLayer? Draw(MeatWords words, int tick, int selected, IEnumerable<UiBounds> buttons, bool byDeer, bool far, bool draw = true)
    {
        labels.Clear();
        Notifications(tick, byDeer);
        int font = words.CardFont;
        if (byDeer || cooking.Count == 0)
        {
            previous.Clear();
            return !draw || Notice == null ? null : words.CookingCards(labels, Notice, font);
        }

        keep.Clear();
        keep.AddRange(buttons);
        keep.Add(new(24, 24, 220, 80));    // on air
        keep.Add(new(24, 848, 760, 144));  // comments
        keep.Add(new(400, 978, 1120, 85)); // bottom hint
        keep.Add(new(1710, 30, 160, 136)); // full screen
        if (Notice != null) keep.Add(new(946 - font * 5, 24, font * 10 + 28, font * 1.75f));
        for (int i = 0; i < food.Count; i++) keep.Add(food[i].Bounds);
        int wanted = scene.Soft.PieceOf(selected);
        var camera = PoleVisible ? scene.Camera().ViewProjection : default;
        // Never reorder on a change in temperature, selection or a tiny
        // movement of the camera. Displace horizontally or stack upward.
        cooking.Sort(static (a, b) => a.Food.Piece.CompareTo(b.Food.Piece));
        // From afar the cuts on the grate are smaller than their labels and hide each other.
        // One label then speaks for the grate: how many there are, and the one that is due first.
        int together = far ? OnGrate() : 0;
        if (together > 1) Group(words.Thumb, font);
        else together = 0;
        foreach (var (meat, load, gaugeNow) in cooking)
        {
            if (together > 0 && load == null) continue;
            Vector2 anchor = Anchor(meat, load, camera);
            var (card, time) = Reading(meat, load, gaugeNow, anchor, cooking.Count > 3);
            var box = Place(anchor, meat.Piece, words.Thumb, font);
            labels.Add(new(meat.Piece, meat.Bounds, box, meat.Top, card, time, meat.Piece == wanted));
        }
        foreach (int piece in previous.Keys) if (!shown.Contains(piece) && (piece != Grate || together == 0)) previous.Remove(piece);
        return draw ? words.CookingCards(labels, Notice, font) : null;
    }

    private const int Grate = -7;
    private bool Counts(MeatGauge.Lump g)
    {
        int p = scene.Soft.PieceOf(g.Anchor);
        return p >= 0 && p == g.Piece && p != carried && !scene.Soft.IsServed(p) && pole?.On(p) == null &&
            scene.Fire!.OnNet(g.Top with { Y = scene.Fire.Top }, .05f);
    }
    internal int OnGrate() => scene == null ? 0 : gauge?.Lumps.Count(Counts) ?? 0;

    private void Group(bool thumb, int font)
    {
        float left = 1920, right = 0, top = 1080, bottom = 0;
        MeatVisible? seen = null;
        foreach (var (m, load, _) in cooking)
        {
            if (load != null) continue;
            seen ??= m;
            left = Math.Min(left, m.Bounds.X); right = Math.Max(right, m.Bounds.X + m.Bounds.Width);
            top = Math.Min(top, m.Bounds.Y); bottom = Math.Max(bottom, m.Bounds.Y + m.Bounds.Height);
        }
        if (seen is not { } one) return;
        MeatGauge.Lump? first = null;
        float Need(MeatGauge.Lump g)
        {
            var reading = g.Reading;
#if WEB
            return WebCookingHud.Priority(reading.Bits,g.Left);
#else
            return reading.Black || reading.Dark ? -3000 : reading.Over ? -2500 :
                reading.Ready ? -2000 : reading.Turn ? -1000 : g.Left >= 0 ? g.Left : 5000;
#endif
        }
        int many = 0;
        foreach (var g in gauge!.Lumps)
            if (Counts(g)) { many++; if (first == null || Need(g) < Need(first)) first = g; }
        var anchor = new Vector2((left + right) / 2, top);
        var (card, time) = Reading(one, null, first, anchor, false, many);
        var box = Place(anchor, Grate, thumb, font, 12.6f);
        labels.Add(new(Grate, new(left, top, right - left, bottom - top), box, anchor,
            card, time, false));
    }

    private UiBounds Place(Vector2 anchor, int piece, bool thumb, int font, float letters = 0)
    {
        float w = Math.Min(1896, MathF.Ceiling(font * (letters > 0 ? letters : cooking.Count > 3 ? 8.1f : 10.1f)) + 26); // many labels leave out "あと"
        float h = thumb ? Math.Min(1056, MathF.Ceiling(font * 1.5f) + 23) : 66, gap = thumb ? 12 : 9;
        float left = gap, right = 1920 - w - gap;
        bool known = previous.TryGetValue(piece, out var old);
        if (known && (anchor - old.Anchor).LengthSquared() < 9) anchor = old.Anchor;
        var ideal = new Vector2(MathF.Round(anchor.X - w / 2), MathF.Round(anchor.Y - h - 16));
        float best = float.MaxValue;
        UiBounds winner = default;
        bool Hits(UiBounds a, UiBounds b) =>
            a.X < b.X + b.Width + gap && a.X + w + gap > b.X &&
            a.Y < b.Y + b.Height + gap && a.Y + h + gap > b.Y;
        void Try(float x, float y)
        {
            x = Math.Clamp(x, left, right);
            y = Math.Clamp(y, gap, 1080 - h - gap);
            var box = new UiBounds(x, y, w, h);
            var delta = new Vector2(x, y) - ideal;
            float cost = delta.Length() + (known ? (delta - old.Offset).Length() * .7f : 0);
            if (MathF.Abs(delta.X) > w / 2) cost += w;
            if (cost >= best) return;
            foreach (var other in labels) if (Hits(box, other.At)) return;
            foreach (var area in keep) if (Hits(box, area)) cost += 3000;
            if (cost < best) (best, winner) = (cost, box);
        }
        if (known) Try(ideal.X + old.Offset.X, ideal.Y + Math.Min(0, old.Offset.Y));
        for (float y = Math.Max(gap, ideal.Y);; y = Math.Max(gap, y - h - gap))
        {
            // At a given height the nearest free interval starts at the
            // desired x or at one of the edges of an occupied rectangle.
            Try(ideal.X, y);
            if (best < .01f) break;
            void Edges(UiBounds b)
            {
                if (b.Y >= y + h + gap || y >= b.Y + b.Height + gap) return;
                Try(b.X - w - gap, y);
                Try(b.X + b.Width + gap, y);
            }
            foreach (var area in keep) Edges(area);
            foreach (var other in labels) Edges(other.At);
            if (y <= gap || ideal.Y - y > best) break;
        }
        // The top strip can fill completely in a very tight close-up.
        if (best == float.MaxValue)
            for (float y = gap; y + h < 1080; y += h + gap)
                for (float x = left; x <= right; x += w + gap) Try(x, y);
        previous[piece] = (anchor, new Vector2(winner.X, winner.Y) - ideal);
        return winner;
    }
}
