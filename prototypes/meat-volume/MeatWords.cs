using System.Numerics;
using Engine.Assets;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>What the eater says, low in the picture. Each text is drawn once and kept.</summary>
internal sealed partial class MeatWords
{
    internal bool Thumb { get; init; }
    // Larger letters on a small screen, but only reserve the width the line uses.
    private int TextWidth(string text, int size) => Thumb ? Math.Min(1024, (text.Length + 1) * size + 16) : 1024;
    private const int Width = 1920, Height = 1080; private readonly Dictionary<(string, int), Texture2DAsset> made = [];
    /// <summary>There is nothing to click on a phone.</summary>
    private static string Finger(string text) =>
#if IOS
        text.Replace("クリック", "タップ");
#else
        text;
#endif
    private Texture2DAsset Text(string text, int size)
    { text = Finger(text);
        if (made.TryGetValue((text, size), out var found)) return found; if (made.Count > 60) made.Clear();
        return made[(text, size)] = WindowsTextRasterizer.Cook(text, new(FontSize: size, Width: TextWidth(text, size), Height: size * 3 / 2 + 16, Wrap: false, Alignment: TextAlignment.Center, Weight: size > 50 ? 800 : 600)).Texture;
    }

    /// <param name="age">Seconds since the words began.</param>
    /// <param name="stars">0 to 3, or less than 0 for none.</param>
    public UiLayer? Layer(string title, string words, string detail, int stars, float age, float stay = 2.6f)
    {
        float show = Ease(age / .22f) * (1 - Ease((age - stay) / .4f)); if (show <= 0) return null; var canvas = new UiCanvas(Width, Height); float rise = 14 * (1 - Ease(age / .3f));
        var warm = stars switch { 3 => new Vector3(1, .62f, .16f), 2 => new(1, .82f, .52f), 0 => new(.62f, .60f, .58f), _ => new Vector3(.92f, .88f, .82f) };
        if (stars >= 0) Line(new string('★', stars) + new string('☆', 3 - stars), 34, 762, warm); if (title.Length > 0) Line(title, 78, 800, warm); if (words.Length > 0) Line(words, 40, 912, new(.96f, .93f, .88f)); if (detail.Length > 0) Line(detail, 26, 976, new(.70f, .66f, .60f)); return canvas.Build();
        void Line(string text, int size, float y, Vector3 colour)
        {
            var t = Text(text, size); float x = (Width - t.Width) / 2f; foreach (var (dx, dy, a) in new[] { (0, 4, .55f), (3, 1, .35f), (-3, 1, .35f), (0, -2, .30f) }) canvas.AddImage(t, new(x + dx, y + dy + rise, t.Width, t.Height), new(0, 0, 0, a * show)); canvas.AddImage(t, new(x, y + rise, t.Width, t.Height), new(colour, show));
        }
    }
    private Texture2DAsset Side(string text, int size)
    { text = Finger(text);
        if (made.TryGetValue((text, -size), out var found)) return found; if (made.Count > 60) made.Clear();
        return made[(text, -size)] = WindowsTextRasterizer.Cook(text, new(FontSize: size, Width: TextWidth(text, size), Height: size * 3 / 2 + 16, Wrap: false, Alignment: TextAlignment.Leading, Weight: 600)).Texture;
    }
    private static void Put(UiCanvas canvas, Texture2DAsset t, float x, float y, Vector3 colour, float show, int soft = 1)
    {
        foreach (var (dx, dy, a) in new[] { (0, 3, .55f), (2, 1, .35f), (-2, 1, .35f), (0, -2, .30f) }) canvas.AddImage(t, new(x + dx * soft, y + dy * soft, t.Width, t.Height), new(0, 0, 0, a * show)); canvas.AddImage(t, new(x, y, t.Width, t.Height), new(colour, show));
    }
    private void Middle(UiCanvas canvas, string text, int size, float y, Vector3 colour, float show) { var t = Text(text, size); Put(canvas, t, (Width - t.Width) / 2f, y, colour, show); }
    private static readonly Vector3 Pale = new(.92f, .88f, .82f), Dim = new(.42f, .39f, .35f), Gold = new(1, .62f, .16f);

    /// <summary>The opening picture's words.</summary>
    public UiLayer Opening(float age, string goal = "")
    {
        var canvas = new UiCanvas(Width, Height); float a = Ease(age / 1.2f), b = Ease((age - .7f) / 1.0f), c = Ease((age - 1.6f) / .8f); Middle(canvas, "キャンプの夜", 104, 150, Pale, a); Middle(canvas, "狩りの獲物は、鹿の後ろ脚。火を起こし、さばいて、焼いて食べる。", 30, 330, Pale, b);
        if (goal.Length > 0) Middle(canvas, "今夜の目標：" + goal, 32, 860, Pale, c);
        Middle(canvas, "クリックで始める", 34, 940, new(1, .74f, .28f), c * (.85f + .15f * MathF.Cos(age * 2.2f))); return canvas.Build();
    }
    /// <summary>Upper left: the steps of the evening, and one line on what the hands do now.</summary>
    public UiLayer Aim(string[] steps, bool[] done, int now, string hint, float age)
    {
        var canvas = new UiCanvas(Width, Height); for (int n = 0; n < 12; n++) canvas.AddPanel(new(0, 0, 640 + n * 24, 176 + n * 7), new(0, 0, 0, .055f)); /* a soft shade below the words */ float x = 60; for (int n = 0; n < steps.Length; n++) { bool here = n == now; int size = here ? 38 : 28; Put(canvas, Side(steps[n], size), x, here ? 44 : 52, here ? Gold : done[n] ? Pale : Dim, 1); float wide = steps[n].Length * size; canvas.AddPanel(new(x + 2, 104, wide, here ? 4 : 2), new(here ? Gold : done[n] ? Pale : Dim, here ? 1 : .7f)); x += wide + 34; }
        if (hint.Length > 0) Put(canvas, Side(hint, 27), 60, 122, Pale, Ease(age / .3f)); return canvas.Build();
    }
    /// <summary>Words to click. The rectangles are in the picture's 1920 by 1080.</summary>
    public UiLayer? Buttons(IReadOnlyList<(string Text, UiBounds At)> list, Vector2 pointer)
    {
        if (list.Count == 0) return null;
        var canvas = new UiCanvas(Width, Height);
        foreach (var (text, r) in list)
        {
            bool on = Inside(r, pointer);
            canvas.AddPanel(r, new(on ? new Vector3(.30f, .16f, .03f) : new(.03f, .025f, .02f), on ? .92f : .72f));
            canvas.AddPanel(new(r.X, r.Y + r.Height - 3, r.Width, 3), new(Gold, on ? 1 : .55f));
            if (Thumb)
            {
                var label = Text(text, MeatThumb.Main);
                Put(canvas, label, r.X + (r.Width - label.Width) / 2, r.Y + (r.Height - label.Height) / 2, on ? Pale : Gold, 1);
            }
            else Put(canvas, Side(text, 28), r.X + 24, r.Y + (r.Height - 52) / 2, on ? Pale : Gold, 1);
        }
        return canvas.Build();
    }
    public static bool Inside(UiBounds r, Vector2 at) => at.X * Width >= r.X && at.X * Width < r.X + r.Width && at.Y * Height >= r.Y && at.Y * Height < r.Y + r.Height;
    private readonly UiLayer?[] toolMarks = new UiLayer?[12];
    internal UiLayer Tool(UiBounds r, bool saw, bool selected = true)
    {
        int dock = r.X < 400 ? 0 : r.X > 1550 ? 2 : 1;
        ref var mark = ref toolMarks[dock * 4 + (saw ? 1 : 0) + (selected ? 0 : 2)];
        if (mark is not null) return mark;
        var canvas = new UiCanvas(Width, Height);
        float x = r.X + r.Width * .5f;
        if (Thumb)
        {
            // The illuminated rail is exactly the tappable tool area.
            canvas.AddPanel(r, new(.026f, .018f, .01f, .15f));
            float bottom = r.Y + r.Height;
            canvas.AddPanel(new(r.X, bottom - 68, r.Width, 68), new(.026f, .018f, .01f, .83f));
            if (selected) canvas.AddPanel(new(r.X, bottom - 4, r.Width, 4), new(Gold, 1));
            var label = Text(saw ? "弓のこ" : "包丁", MeatThumb.Main);
            Put(canvas, label, x - label.Width / 2f, bottom - 66, selected ? Gold : Pale, 1);
        }
        else
        {
            canvas.AddPanel(new(x - 55, 714, 110, 40), new(.026f, .018f, .01f, .83f));
            if (selected) canvas.AddPanel(new(x - 55, 753, 110, 4), new(Gold, 1));
            string name = saw ? "のこぎり" : "包丁";
            Put(canvas, Side(name, 24), x - name.Length * 12, 714, selected ? Gold : Pale, 1);
        }
        return mark = canvas.Build();
    }
    /// <summary>Actions for the line just drawn.</summary>
    public UiLayer Confirm(IReadOnlyList<(string Text, UiBounds At)> list, Vector2 pointer)
    {
        var canvas = new UiCanvas(Width, Height); for (int n = 0; n < list.Count; n++)
        {
            var (text, r) = list[n]; bool on = Inside(r, pointer); if (!Thumb) canvas.AddPanel(new(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6), new(0, 0, 0, .5f)); canvas.AddPanel(r, new(n == 0 ? on ? new Vector3(1, .62f, .16f) : new(.72f, .36f, .05f) : on ? new Vector3(.30f, .16f, .03f) : new(.06f, .045f, .035f), .95f));
            string label = text == "線のとおり" ? "描いた線のまま" : text;
            int size = Thumb ? MeatThumb.Main : label.Length >= 7 ? 36 : 42;
            var t = Side(label, size);
            Put(canvas, t, r.X + (r.Width - label.Length * size) / 2, r.Y + (r.Height - t.Height) / 2f, Pale, 1);
        }
        return canvas.Build();
    }
    /// <summary>One short line below, on what the finger can do.</summary>
    public UiLayer Hint(string text, bool creating = false)
    {
        var canvas = new UiCanvas(Width, Height);
        int size = Thumb ? MeatThumb.Detail : 32;
        float wide = text.Length * size + 56, y = creating ? 51 : Thumb ? 986 : 964;
        canvas.AddPanel(new((Width - wide) / 2, y, wide, 66), new(.012f, .008f, .006f, .72f));
        if (Thumb && text.Length * size > 1000)
        {
            // The rasterizer accepts at most 1024 pixels per texture.
            float left = (Width - Row(null, text, size, 0, 0, Pale)) * .5f;
            Row(canvas, text, size, left, y, Pale);
        }
        else Middle(canvas, text, size, y + 8, Pale, 1);
        return canvas.Build();
    }
    // Keep just the current weight label. A gram value may never be shown again.
    private string? huntText;
    private UiLayer? huntHint;
    private bool creatingHint;
    internal UiLayer HuntHint(string text, bool creating = false)
    {
        if (creatingHint == creating && text == huntText && huntHint is { } same) return same;
        huntText = text;
        creatingHint = creating;
        var layer = Hint(text, creating);
        if (text.EndsWith('g')) made.Remove((text, Thumb ? MeatThumb.Detail : 32));
        huntHint = layer;
        return layer;
    }
    /// <summary>A shining line through places of the picture.</summary>
    public UiLayer Shine(IReadOnlyList<Vector2> way, bool closed, float strong = 1, float thick = 4)
    {
        way = Fewer(way, closed);
        var canvas = new UiCanvas(Width, Height); var full = new Vector2(Width, Height);
        foreach (var (wide, alpha, colour) in new[] { (thick * 3.2f, .20f, Gold), (thick, .95f, new Vector3(1, .80f, .42f)) })
            for (int n = closed ? 0 : 1; n < way.Count; n++) { Vector2 a = way[(n + way.Count - 1) % way.Count] * full, b = way[n] * full, d = b - a; float l = d.Length(); if (l < .5f) continue; d /= l; var s = new Vector2(-d.Y, d.X) * (wide / 2); if (wide == thick) { a -= d * .5f; b += d * .5f; } canvas.AddImageQuad(White, new(a - s, b - s, b + s, a + s), new(colour, alpha * strong)); }
        return canvas.Build();
    }
    // A picture holds 512 patches. Every edge takes two of them, and two outlines, the labels
    // and the buttons can be in it at once: the corners that bend an outline least are left out.
    private static IReadOnlyList<Vector2> Fewer(IReadOnlyList<Vector2> way, bool closed, int most = 52)
    {
        if (way.Count <= most) return way;
        var left = way.ToList();
        while (left.Count > most)
        {
            int at = -1; float least = float.MaxValue;
            for (int n = closed ? 0 : 1; n < left.Count - (closed ? 0 : 1); n++)
            {
                Vector2 a = left[(n + left.Count - 1) % left.Count], b = left[n], c = left[(n + 1) % left.Count];
                float size = Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X));
                if (size < least) (least, at) = (size, n);
            }
            left.RemoveAt(at);
        }
        return left;
    }
    /// <summary>The line the finger draws, with a dot at either end; bright where meat will part, and the weight of either side.</summary>
    public UiLayer Cut(Vector2 a, Vector2 b, IReadOnlyList<(Vector2 A, Vector2 B)> marks, IReadOnlyList<(int Grams, Vector2 At)> weights)
    {
        var canvas = new UiCanvas(Width, Height); var full = new Vector2(Width, Height); a *= full; b *= full; var colour = marks.Count > 0 ? new Vector3(1, .80f, .42f) : new Vector3(.55f, .53f, .50f);
        void Bar(Vector2 p, Vector2 q, float wide, Vector4 c) { var d = q - p; float l = d.Length(); if (l < .5f) return; d /= l; var s = new Vector2(-d.Y, d.X) * (wide / 2); canvas.AddImageQuad(White, new(p - s, q - s, q + s, p + s), c); }
        void Dot(Vector2 p) { foreach (var (r, c) in new[] { (11f, new Vector4(0, 0, 0, .5f)), (8f, new Vector4(colour, 1)) }) for (int n = 0; n < 4; n++) { var (s0, c0) = MathF.SinCos(n * MathF.PI / 8); var u = new Vector2(c0, s0) * r; Bar(p - u, p + u, r * .84f, c); } }
        float length = Vector2.Distance(a, b); if (length > 1) { var d = (b - a) / length; float step = Math.Max(30, length / 40); Bar(a, b, 9, new(0, 0, 0, .35f)); for (float s = 0; s < length; s += step) Bar(a + d * s, a + d * Math.Min(length, s + step * .62f), 5, new(colour, 1)); }
        foreach (var (p, q) in marks) { Bar(p * full, q * full, 14, new(1, .62f, .16f, .30f)); Bar(p * full, q * full, 6, new(1, .90f, .62f, 1)); } Dot(a); Dot(b);
        foreach (var (grams, at) in weights)
        {
            string text = $"{grams}g"; const int size = 46; const float step = 28; float x = Math.Clamp(at.X * Width, 90, Width - 90) - text.Length * step / 2, y = Math.Clamp(at.Y * Height, 60, Height - 60) - size * .75f; canvas.AddPanel(new(x - 14, y + 2, text.Length * step + 28, size * 1.4f), new(0, 0, 0, .55f));
            for (int n = 0; n < text.Length; n++) { var t = Side(text[n].ToString(), size); canvas.AddImage(t, new(x + n * step, y, t.Width, t.Height), new(Pale, 1)); }
        }
        return canvas.Build();
    }
    internal static readonly Texture2DAsset White = new(1, 1, [255, 255, 255, 255], TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Repeat, generateMips: false);
    /// <summary>Shown only when asked for: what the finger can do.</summary>
    /// <summary>How much salt lies on what is under the finger, and where enough begins and ends.</summary>
    public UiLayer Salt(float now, Season of = Season.Salt)
    {
        bool leaf = of == Season.Sansho; string name = MeatPantry.Name(of); float low = leaf ? MeatPantry.Scent : Taste.Bland, high = leaf ? MeatPantry.Numb : Taste.Salty, most = leaf ? .70f : 2.2f; const float x = 660, y = 118, wide = 600; float At(float t) => x + wide * Math.Clamp(t / most, 0, 1); var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(x - 30, y - 74, wide + 60, 118), new(.012f, .008f, .006f, .82f));
        string word = now < (leaf ? .002f : .02f) ? $"振るたびに、{name}がかかる" : now < low ? name + "　もう少し" : now <= high ? name + (leaf ? "　いい香り" : of == Season.Miso ? "　塩気はちょうどいい" : "　ちょうどいい") : name + (leaf ? "　かけすぎ。しびれる" : of == Season.Miso ? "　しょっぱい" : "　かけすぎ"); Middle(canvas, word, 32, y - 70, now < low ? Pale : now <= high ? Gold : new(1, .35f, .25f), 1);
        canvas.AddPanel(new(x, y, wide, 16), new(.16f, .14f, .12f, 1)); canvas.AddPanel(new(At(low), y, At(high) - At(low), 16), new(.50f, .33f, .10f, 1)); canvas.AddPanel(new(x, y + 4, Math.Max(1, At(now) - x), 8), new(.96f, .94f, .90f, 1)); canvas.AddPanel(new(At(now) - 3, y - 6, 6, 28), new(1, 1, 1, 1)); return canvas.Build();
    }
    /// <summary>One thing over the fire. At and the ends of the stretches run from 0 to 1. Mood: 0 not yet, 1 good now, 2 too much. Without a bar it is one short line.</summary>
    public readonly record struct Card(string Name, string State, int Mood, float At, float[] Ends, string Line, bool Call, Vector2 Where, bool Bar, bool OnPole = false, int Anchor = -1);
    private static readonly Vector3[] Stretch = [new(.40f, .050f, .055f), new(.62f, .17f, .09f), new(1, .62f, .16f), new(.46f, .24f, .12f), new(.17f, .11f, .08f)];
    private readonly Dictionary<(char, int), Texture2DAsset> glyphs = [];
    /// <summary>Text whose numbers change all the time: letter by letter, each drawn once.</summary>
    private float Row(UiCanvas? canvas, string text, int size, float x, float y, Vector3 colour) { foreach (char c in text) { if (canvas is not null) { if (!glyphs.TryGetValue((c, size), out var t)) glyphs[(c, size)] = t = WindowsTextRasterizer.Cook(c.ToString(), new(FontSize: size, Width: size * 2, Height: size * 3 / 2 + 16, Wrap: false, Alignment: TextAlignment.Leading, Weight: 700)).Texture; canvas.AddImage(t, new(x, y, t.Width, t.Height), new(colour, 1)); } x += c < 128 ? size * .62f : size; } return x; }
    /// <summary>Beside everything that cooks: what it is, how far it is, and how long it still takes. Cards make room for each other.</summary>
    public UiLayer? Labels(IReadOnlyList<Card> cards, IReadOnlyList<UiBounds> keep)
    {
        if (cards.Count == 0) return null; var canvas = new UiCanvas(Width, Height); var taken = new List<UiBounds>(keep); var ink = new Vector3(.008f, .006f, .005f);
        foreach (var c in cards.OrderByDescending(c => c.Where.Y))
        {
            var tone = c.Mood == 1 ? Gold : c.Mood == 2 ? new Vector3(1, .34f, .22f) : Pale; float w, h; string brief = c.State + (c.Line.Length > 0 ? "　" + c.Line : ""); if (c.Bar) (w, h) = (Math.Max(300, Math.Max(Row(null, c.Name, 25, 0, 0, tone) + Row(null, c.State, 25, 0, 0, tone) + 62, Row(null, c.Line, 25, 0, 0, tone) + 36)), c.Line.Length > 0 ? 116 : 78); else (w, h) = (Row(null, brief, 25, 0, 0, tone) + 28, 42);
            float x = Math.Clamp(c.Where.X * Width - w / 2, 30, Width - w - 30), y = Math.Clamp(c.Where.Y * Height - h - 14, 30, 880 - h); for (int n = 0; n < 12; n++) { int hit = taken.FindIndex(t => x < t.X + t.Width + 8 && x + w + 8 > t.X && y < t.Y + t.Height + 8 && y + h + 8 > t.Y); if (hit < 0) break; var o = taken[hit]; if (o.Y - h - 10 > 24) y = o.Y - h - 10; else x = o.X + o.Width + 10 + w < Width - 30 ? o.X + o.Width + 10 : Math.Max(30, o.X - w - 10); }
            taken.Add(new(x, y, w, h)); canvas.AddPanel(new(x, y, w, h), new(ink, .80f)); canvas.AddPanel(new(x, y, 5, h), new(tone, c.Mood == 0 ? .45f : 1)); if (!c.Bar) { Row(canvas, brief, 25, x + 16, y - 6, tone); continue; }
            Row(canvas, c.Name, 25, x + 18, y - 2, Pale); Row(canvas, c.State, 25, x + w - 16 - Row(null, c.State, 25, 0, 0, tone), y - 2, tone); float left = x + 18, wide = w - 36, from = 0;
            for (int n = 0; n < c.Ends.Length; n++) { bool here = c.At >= from && (c.At < c.Ends[n] || n == c.Ends.Length - 1); canvas.AddPanel(new(left + wide * from + 1, y + 48, wide * (c.Ends[n] - from) - 2, 14), new(Stretch[c.Ends.Length switch { 5 => n, 4 => n == 3 ? 4 : n, _ => n }], here ? 1 : .55f)); from = c.Ends[n]; }
            float at = left + wide * Math.Clamp(c.At, .01f, .99f); canvas.AddPanel(new(at - 5, y + 41, 10, 28), new(0, 0, 0, .85f)); canvas.AddPanel(new(at - 3, y + 43, 6, 24), new(1, 1, 1, 1)); if (c.Line.Length > 0) Row(canvas, c.Line, 25, x + 18, y + 66, c.Call ? Gold : Pale);
        }
        return canvas.Build();
    }
    /// <summary>Lines of so many letters; none begins with a mark that belongs to the word before it.</summary>
    private static List<string> Wrap(string text, int most)
    {
        if (text.Contains('\n')) return [.. text.Split('\n').SelectMany(t => Wrap(t, most))]; var lines = new List<string>(); while (text.Length > most) { int cut = most; if ("、。」…？！ー".Contains(text[cut])) cut = "、。」…？！ー".Contains(text[cut - 1]) ? cut - 2 : cut - 1; lines.Add(text[..cut]); text = text[cut..]; }
        if (text.Length > 0) lines.Add(text); return lines;
    }
    /// <summary>Seconds until the stars below a review are seen.</summary>
    public float StarsAfter(string review) => .6f + Wrap(review, 18).Count * .25f;
    /// <summary>Beside the dish: who ate it, what they wrote, and small below it the stars and what the dish was.</summary>
    public UiLayer Review(string head, string title, string review, int stars, float age)
    {
        float show = Ease(age / .4f); var canvas = new UiCanvas(Width, Height); var lines = Wrap(review, 18); float tall = review.Length > 0 ? 176 + lines.Count * 62 : 150; canvas.AddPanel(new(0, 70, 800, tall), new(.012f, .009f, .007f, .78f * show)); canvas.AddPanel(new(0, 70, 8, tall), new(Gold, show)); Put(canvas, Side(head, 28), 60, 84, Dim * 1.8f, show);
        if (review.Length == 0) { Put(canvas, Side(title, title.Length > 15 ? 38 : 46), 60, 130, Pale, show); return canvas.Build(); }
        for (int n = 0; n < lines.Count; n++) Put(canvas, Side(lines[n], 40), 60, 140 + n * 62, Pale, show * Ease((age - .3f - n * .25f) / .4f));
        float last = 156 + lines.Count * 62, late = Ease((age - .6f - lines.Count * .25f) / .4f); Put(canvas, Side(new string('★', stars) + new string('☆', 3 - stars), 28), 60, last, stars > 0 ? Gold : Dim * 1.6f, late); Put(canvas, Side(title, 26), 168, last + 1, Dim * 1.8f, late); return canvas.Build();
    }

    /// <summary>Who waits at the fire, and what they feel like.</summary>
    public UiLayer Order(string name, string wish, float x, float age)
    {
        float show = Ease(age / .5f); var canvas = new UiCanvas(Width, Height); float wide = Math.Max(300, 24 + wish.Length * 27 + 60); canvas.AddPanel(new(x, 40, wide, 104), new(.012f, .009f, .007f, .66f * show)); canvas.AddPanel(new(x, 40, 5, 104), new(Gold, show)); Put(canvas, Side("お客：" + name, 23), x + 22, 50, Dim * 2.0f, show); Put(canvas, Side($"「{wish}」", 27), x + 14, 90, Pale, show); return canvas.Build();
    }
    /// <summary>While the cook is on the air: a small mark, and at most two lines of what those who watch say.</summary>
    public UiLayer Air(params ReadOnlySpan<string> said)
    {
        var canvas = new UiCanvas(Width, Height);
        float x = Thumb ? 24 : 48, y = Thumb ? 24 : 44;
        int size = Thumb ? MeatThumb.Main : 34;
        canvas.AddPanel(new(x, y, Thumb ? 200 : 196, Thumb ? 80 : 60), new(.03f, .025f, .02f, .72f));
        canvas.AddPanel(new(x + 20, y + (Thumb ? 32 : 22), 16, 16), new(.90f, .10f, .07f, 1));
        Put(canvas, Side("配信中", Thumb ? size : 30), x + 52, y + (Thumb ? 6 : 0), Pale, 1);
        for (int n = 0; n < said.Length; n++)
        {
            float top = (Thumb ? 984 : 1000) - (said.Length - n) * (Thumb ? 66 : 74);
            canvas.AddPanel(new(x, top, 40 + said[n].Length * size, 62), new(.02f, .016f, .013f, .58f));
            Put(canvas, Side(said[n], size), x + 18, top - 2, Pale, 1);
        }
        return canvas.Build();
    }
    /// <summary>After the broadcast: that it is over, and the way to a new deer.</summary>
    public static readonly UiBounds AgainAt = new(740, 560, 440, 100);
    public static readonly UiBounds OnwardAt = new(200, 902, 480, 128), ReviewAt = new(710, 902, 470, 128),
        ShootAt = new(1210, 902, 510, 128), AlbumAt = new(960, 50, 240, 128), AnewAt = new(1230, 50, 370, 128),
        SameForestAt = new(130, 50, 410, 128), OtherForestAt = new(570, 50, 360, 128);
    internal readonly record struct FinishButton(ControlKind Key, string Text, UiBounds Box);
    private static FinishButton[] FinishRow(bool review)
    {
        List<FinishButton> row = [new(ControlKind.Resume, "この鹿を続ける", OnwardAt),
            new(review ? ControlKind.CloseReview : ControlKind.Review, review ? "評価を閉じる" : "評価を見る", ReviewAt)];
        if (MeatAlbum.Here) row.Add(new(ControlKind.Photo, "写真を撮る", ShootAt));
        row.Add(new(ControlKind.SameForest, "同じ森でもう一頭", SameForestAt));
        row.Add(new(ControlKind.OtherForest, "別の森へ", OtherForestAt));
        if (review)
        {
            if (MeatAlbum.Here) row.Add(new(ControlKind.Album, "アルバム", AlbumAt));
            row.Add(new(ControlKind.Restart, "もう一度さばく", AnewAt));
        }
        return [.. row];
    }
    private static readonly FinishButton[] closedRow = FinishRow(false), openRow = FinishRow(true);
    internal static FinishButton[] FinishKeys(bool review) => review ? openRow : closedRow;

    internal UiLayer? Printed(MeatVerdict? verdict)
    {
        if (verdict is not { } v) return null;
        var canvas = new UiCanvas(Width, Height);
        for (int n = 0; n < 5; n++) Put(canvas, Side(n < v.Stars ? "★" : "☆", 46), 60 + n * 54, 962, n < v.Stars ? Gold : Pale, 1);
        return canvas.Build();
    }
    internal UiLayer Over(Vector2 pointer, bool dished = false, MeatVerdict? verdict = null, int age = 999,
        IReadOnlyList<MeatControl>? controls = null, MeatWildSite? forest = null, bool making = false)
    {
        if (dished)
        {
            var page = new UiCanvas(Width, Height);
            if (age >= 0 && verdict is { } v)
            {
                // Leave the antlers and face in view, with space for two lines of comment.
                float left = Thumb ? 1160 : 1220;
                // How it turned out, beside the plate. The stars light up one after the other.
                page.AddPanel(new(left, 262, Thumb ? 740 : 640, Thumb ? 570 : 520), new(.012f, .009f, .007f, .74f)); page.AddPanel(new(left, 262, 8, Thumb ? 570 : 520), new(Gold, 1));
                Put(page, Side(v.Dish, Thumb ? MeatThumb.Main : 32), left + 40, 282, Pale, 1);
                int lit = Math.Min(v.Stars, Math.Max(0, age / 11));
                for (int n = 0; n < 5; n++) Put(page, Side(n < lit ? "★" : "☆", 76), left + 36 + n * 92, 336, n < lit ? Gold : Dim * 1.6f, 1);
                Put(page, Side("火の通り", Thumb ? MeatThumb.Detail : 26), left + 40, 470, Dim * 1.6f, 1); Put(page, Side(v.Inside, Thumb ? MeatThumb.Main : 34), left + 40, Thumb ? 516 : 504, Pale, 1);
                if (v.Outside.Length > 0) { Put(page, Side(v.Steamed ? "肉汁" : "焼き目", Thumb ? MeatThumb.Detail : 26), left + 40, 574, Dim * 1.6f, 1); Put(page, Side(v.Outside, Thumb ? MeatThumb.Main : 34), left + 40, Thumb ? 620 : 608, Pale, 1); }
                if (Thumb)
                {
                    float y = 696;
                    foreach (var line in Wrap(v.Words, 19))
                    {
                        Put(page, Side(line, MeatThumb.Detail), left + 40, y, Gold, 1);
                        y += 48;
                    }
                }
                else Put(page, Side(v.Words, 28), left + 40, 700, Gold, 1);
            }
            var buttons = controls == null
                ? FinishKeys(age >= 0).Select(b => (b.Key == ControlKind.Photo, b.Text, b.Box,
                    b.Key == ControlKind.SameForest ? forest : b.Key == ControlKind.OtherForest ? forest?.Other() : null))
                : controls.Select(b => (b.Id.Kind is ControlKind.Photo or ControlKind.MakePhoto, b.Text, b.At,
                    b.Id.Kind == ControlKind.SameForest ? forest : b.Id.Kind == ControlKind.OtherForest ? forest?.Other() : null));
            foreach (var (photo, text, r, site) in buttons)
            {
                bool here = Inside(r, pointer);
                Vector3 background = photo ? here ? new(1, .74f, .32f) : Gold :
                    here ? new(.24f, .12f, .034f) : new(.026f, .016f, .010f);
                page.AddPanel(r, new(background, photo ? 1 : .90f));
                if (!photo) page.AddPanel(new(r.X, r.Y + r.Height - 4, r.Width, 4), new(Gold, .88f));
                var t = Text(text, photo ? 48 : 42);
                float x = r.X + (r.Width - t.Width) / 2, y = r.Y + (r.Height - t.Height) / 2;
                if (site is { } s)
                {
                    var stones = making ? "石7" : s.SmallStones ? "小石2" : "大石1";
                    var preview = Text($"森{s.Number:D2}  {(s.LongLeaf ? "長葉" : "丸葉")}  {stones}", Thumb ? MeatThumb.Detail : 30);
                    Put(page, preview, r.X + (r.Width - preview.Width) / 2, r.Y + 90 - preview.Height / 2, Gold, 1);
                    y -= 24;
                }
                if (photo) page.AddImage(t, new(x, y, t.Width, t.Height), new(.034f, .014f, .004f, 1));
                else Put(page, t, x, y, Pale, 1);
            }
            return page.Build();
        }
        var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(0, 0, Width, Height), new(.008f, .006f, .005f, .45f)); Middle(canvas, "配信を終了しました", 52, 420, Pale, 1); bool on = Inside(AgainAt, pointer);
        canvas.AddPanel(AgainAt, new(on ? new Vector3(.30f, .16f, .03f) : new(.13f, .070f, .022f), .92f)); canvas.AddPanel(new(AgainAt.X, AgainAt.Y, 8, AgainAt.Height), new(Gold, 1)); Middle(canvas, "もう一度さばく", 40, AgainAt.Y + 20, Pale, 1); return canvas.Build();
    }
    /// <summary>The first page: the restaurant large, and below it what was built on the way.</summary>
    public UiLayer Stages(IReadOnlyList<MeatStage> list, Vector2 pointer, bool begun)
    {
        var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(0, 0, Width, Height), new(.008f, .006f, .005f, .62f)); Put(canvas, Side("ワイルドクッキング", 56), 260, 60, Pale, 1); Put(canvas, Side("本ステージ", 26), 262, 160, Gold, 1); Put(canvas, Side("試作ステージ", 26), 262, 456, Gold, 1);
        for (int n = 0; n < list.Count; n++)
        {
            var r = MeatStage.Place(n); bool on = Inside(r, pointer), main = n < MeatStage.Main; canvas.AddPanel(r, new(on ? new Vector3(.30f, .16f, .03f) : main ? new(.13f, .070f, .022f) : new(.045f, .036f, .028f), .90f)); canvas.AddPanel(new(r.X, r.Y, main ? 8 : 5, r.Height), new(Gold, on || main ? 1 : .5f));
            Put(canvas, Side(list[n].Name, main ? 44 : 34), r.X + 28, r.Y + (main ? 26 : 18), Pale, 1); string about = n == 0 && begun ? "続きから料理する" : list[n].About; int per = main ? 15 : 17; for (int k = 0; k * per < about.Length; k++) Put(canvas, Side(about.Substring(k * per, Math.Min(per, about.Length - k * per)), main ? 26 : 23), r.X + 28, r.Y + (main ? 100 + k * 38 : 82 + k * 38), new(.74f, .69f, .62f), 1);
        }
        return canvas.Build();
    }
    /// <summary>The tool in hand is underlined.</summary>
    public UiLayer Chosen(UiBounds r) { var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(r.X, r.Y - 6, r.Width, 6), new(Gold, 1)); return canvas.Build(); }
    public UiLayer Wait() { var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(0, 0, Width, Height), new(0, 0, 0, .72f)); Middle(canvas, "準備しています", 40, 500, Pale, 1); return canvas.Build(); }
    public UiLayer Curtain(float dark) { var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(0, 0, Width, Height), new(0, 0, 0, Math.Clamp(1.15f * dark, .001f, 1))); return canvas.Build(); }

    public UiLayer Help(string[] lines)
    {
        var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(360, 190, 1200, 700), new(.012f, .009f, .007f, .90f)); canvas.AddPanel(new(360, 190, 1200, 3), new(Gold, .8f)); Middle(canvas, "手の使い方", 44, 220, Pale, 1);
        for (int n = 0; n < lines.Length; n++) Put(canvas, Side(lines[n], 34), 450, 312 + n * 58, Pale, 1); return canvas.Build();
    }
    /// <summary>Beside the pointer: what a press would do there.</summary>
    public UiLayer Mark(string text, Vector2 at)
    {
        var canvas = new UiCanvas(Width, Height); var t = Side(text, 24); float x = Math.Clamp(at.X * Width + 26, 0, Width - text.Length * 24 - 40), y = Math.Clamp(at.Y * Height + 18, 0, Height - 60); canvas.AddPanel(new(x - 10, y + 4, text.Length * 24 + 20, 40), new(0, 0, 0, .5f)); Put(canvas, t, x, y, Pale, 1); return canvas.Build();
    }
    /// <summary>Above the finger, clear of it: what it has got hold of.</summary>
    public UiLayer Tag(string text, Vector2 at, float show)
    {
        var canvas = new UiCanvas(Width, Height); float wide = text.Length * 34 + 36, x = Math.Clamp(at.X * Width - wide / 2, 20, Width - wide - 20), y = at.Y * Height - 230; if (y < 20) { y = Math.Max(20, at.Y * Height - 30); x = at.X * Width + (at.X > .7f ? -170 - wide : 170); }
        canvas.AddPanel(new(x, y, wide, 60), new(.012f, .009f, .007f, .78f * show)); canvas.AddPanel(new(x, y + 57, wide, 3), new(Gold, show)); Put(canvas, Side(text, 34), x + 18, y + 2, Pale, show); return canvas.Build();
    }
    /// <summary>A magnifying glass on a small plate: look closely here.</summary>
    public UiLayer Lens(UiBounds r, bool on)
    {
        var canvas = new UiCanvas(Width, Height); canvas.AddPanel(r, new(on ? new Vector3(.30f, .16f, .03f) : new(.03f, .025f, .02f), on ? .92f : .72f)); canvas.AddPanel(new(r.X, r.Y + r.Height - 3, r.Width, 3), new(Gold, .7f));
        void Bar(Vector2 p, Vector2 q, float wide) { var d = Vector2.Normalize(q - p); var s = new Vector2(-d.Y, d.X) * (wide / 2); canvas.AddImageQuad(White, new(p - s, q - s, q + s, p + s), new(Gold, 1)); }
        var c = new Vector2(r.X + r.Width * .43f, r.Y + r.Height * .41f); float big = r.Width * .22f; for (int n = 0; n < 28; n++) { var (s0, c0) = MathF.SinCos(n * MathF.Tau / 28); var (s1, c1) = MathF.SinCos((n + 1.25f) * MathF.Tau / 28); Bar(c + new Vector2(c0, s0) * big, c + new Vector2(c1, s1) * big, 6); } var way = new Vector2(.7071f, .7071f); Bar(c + way * big, c + way * (big + r.Width * .24f), 10); return canvas.Build();
    }
    // Keep a blocked cut distinct from a place to grab.
    private (Vector2 At, UiLayer? Layer) joined;
    public UiLayer Joined(Vector2 at)
    {
        if (joined.Layer is { } cached && joined.At == at) return cached;
        var canvas = new UiCanvas(Width, Height);
        var p = at * new Vector2(Width, Height);
        for (int pass = 0; pass < 2; pass++)
        {
            var ink = pass == 0 ? new Vector4(.055f, .008f, .004f, .85f) : new Vector4(1, .80f, .44f, 1);
            for (int side = -1; side <= 1; side += 2)
            {
                var d = new Vector2(1, side) * (pass == 0 ? 9 : 8);
                var w = new Vector2(side, -1) * (pass == 0 ? 2 : 1);
                canvas.AddImageQuad(White, new(p - d + w, p + d + w, p + d - w, p - d - w), ink);
            }
        }
        var layer = canvas.Build(); joined = (at, layer); return layer;
    }
    private (Vector2 At, Vector2 Pull, float Large, UiLayer? Layer) grip;
    public UiLayer Grip(Vector2 at, Vector2 pull, float large = 1)
    {
        if (grip.Layer is { } cached && grip.At == at && grip.Pull == pull && grip.Large == large) return cached;
        var size = new Vector2(Width, Height);
        var canvas = new UiCanvas(Width, Height);
        var centre = at * size;
        if (Thumb)
        {
            // A fine outline leaves the cut and the direction mark visible inside the touch area.
            Vector2 Edge(int n)
            {
                var (s, c) = MathF.SinCos(n * MathF.Tau / 32);
                return new(c, s);
            }
            for (int n = 0; n < 32; n++)
            {
                Vector2 a = Edge(n), b = Edge(n + 1);
                const float r = MeatThumb.Grip;
                canvas.AddImageQuad(White, new(centre + a * (r - 3), centre + a * r,
                    centre + b * r, centre + b * (r - 3)), new(1, .87f, .54f, .66f));
            }
        }
        var direction = pull * size;
        bool arrow = direction.LengthSquared() > 1;
        float angle = arrow ? MathF.Atan2(direction.Y, direction.X) : 0;
        for (int pass = 0; pass < 2; pass++)
        {
            var ink = pass == 0 ? new Vector4(.055f, .008f, .004f, .78f) : new Vector4(1, .87f, .54f, 1);
            float half = pass == 0 ? 2.3f : 1.15f;
            Vector2 Rim(int n)
            {
                var (s, c) = MathF.SinCos(angle + n * MathF.Tau / 24);
                return new Vector2(c, s) * (arrow && n % 24 == 0 ? 15 : 10) * large;
            }
            for (int n = 0; n < 24; n++)
            {
                Vector2 a = Rim(n), b = Rim(n + 1);
                float outer = 1 + half * .10f / MathF.Sqrt(large), inner = 1 - half * .10f / MathF.Sqrt(large);
                canvas.AddImageQuad(White, new(centre + a * inner, centre + a * outer, centre + b * outer, centre + b * inner), ink);
            }
        }
        var layer = canvas.Build(); grip = (at, pull, large, layer); return layer;
    }
    /// <summary>For films: where the pointer is, and whether its button is down.</summary>
    public UiLayer Dot(Vector2 at, bool down) { var canvas = new UiCanvas(Width, Height); var t = Side(down ? "●" : "○", 44); Put(canvas, t, at.X * Width - 23, at.Y * Height - t.Height / 2f, down ? Gold : Pale, 1); return canvas.Build(); }
    /// <summary>The near edge of the picture, where meat is let go to be eaten.</summary>
    public UiLayer Mouth(bool here)
    {
        var canvas = new UiCanvas(Width, Height); for (int n = 0; n < 8; n++) canvas.AddPanel(new(0, 908 + n * 12, Width, 172 - n * 12), new(here ? new Vector3(.36f, .17f, .02f) : new(0, 0, 0), here ? .10f : .06f)); Middle(canvas, here ? "離すと食べる" : "ここへ引き寄せて食べる", 36, 978, here ? new(1, .82f, .40f) : Pale, 1); return canvas.Build();
    }
    /// <summary>How done the meat is, from raw to grey, with the best stretch in gold. The mark is the mouthful that would be bitten now.</summary>
    public UiLayer Doneness(float core, float cold, float warm, float show)
    {
        const float x = 560, y = 1000, wide = 800, low = 25, high = 75; float At(float t) => x + wide * Math.Clamp((t - low) / (high - low), 0, 1); var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(x - 24, y - 52, wide + 48, 100), new(.012f, .008f, .006f, .86f * show));
        foreach (var (from, to, colour, name) in new[] { (low, 45f, new Vector3(.34f, .035f, .045f), "生"), (45f, 54f, new(.56f, .10f, .07f), "レア"), (54f, 59f, new(1, .62f, .16f), "食べごろ"), (59f, 67f, new(.46f, .24f, .12f), ""), (67f, high, new(.20f, .13f, .09f), "焼きすぎ") })
        {
            bool here = core >= from && (core < to || to == high); float a = At(from), b = At(to); canvas.AddPanel(new(a + 1, y, b - a - 2, 16), new(colour, (here ? 1 : .62f) * show)); if (name.Length > 0) Put(canvas, Side(name, 24), (a + b) / 2 - name.Length * 12, y - 46, here ? from == 54 ? Gold : Pale : Dim * 1.5f, show);
        }
        canvas.AddPanel(new(At(cold), y + 20, Math.Max(2, At(warm) - At(cold)), 5), new(1, .93f, .80f, .80f * show)); float at = At(core); canvas.AddPanel(new(at - 6, y - 10, 12, 36), new(0, 0, 0, .8f * show)); canvas.AddPanel(new(at - 3, y - 8, 6, 32), new(1, 1, 1, show)); return canvas.Build();
    }
    /// <summary>The same for one of several, small, above its meat. Here: it is the one the hands turn.</summary>
    public UiLayer Small(float core, float cold, float warm, Vector2 at, bool here)
    {
        const float wide = 210, low = 25, high = 75; float x = Math.Clamp(at.X * Width - wide / 2, 40, Width - wide - 40), y = Math.Clamp(at.Y * Height - 70, 210, Height - 120); float At(float t) => x + wide * Math.Clamp((t - low) / (high - low), 0, 1); var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(x - 12, y - 42, wide + 24, 70), new(.012f, .008f, .006f, .80f));
        string name = core < 45 ? "生" : core < 54 ? "レア" : core < 59 ? "食べごろ" : core < 67 ? "焼けてきた" : "焼きすぎ"; Put(canvas, Side(name, 24), x + wide / 2 - name.Length * 12, y - 40, core is >= 54 and < 59 ? Gold : Pale, 1);
        foreach (var (from, to, colour) in new[] { (low, 45f, new Vector3(.34f, .035f, .045f)), (45f, 54f, new(.56f, .10f, .07f)), (54f, 59f, new(1, .62f, .16f)), (59f, 67f, new(.46f, .24f, .12f)), (67f, high, new(.20f, .13f, .09f)) }) canvas.AddPanel(new(At(from) + 1, y, At(to) - At(from) - 2, 10), new(colour, .9f));
        canvas.AddPanel(new(At(cold), y + 13, Math.Max(2, At(warm) - At(cold)), 4), new(1, .93f, .80f, .80f)); float now = At(core); canvas.AddPanel(new(now - 4, y - 6, 8, 22), new(0, 0, 0, .8f)); canvas.AddPanel(new(now - 2, y - 5, 4, 20), new(1, 1, 1, 1)); if (here) canvas.AddPanel(new(x - 12, y + 25, wide + 24, 3), new(Gold, 1)); return canvas.Build();
    }
    /// <summary>The evening is over: one dish, and what it took.</summary>
    public UiLayer Plate(MeatNight.Summary dish, float age)
    {
        var canvas = new UiCanvas(Width, Height); float a = Ease(age / .5f); canvas.AddPanel(new(0, 170, Width, 740), new(.004f, .003f, .003f, .80f * a)); canvas.AddPanel(new(0, 170, Width, 3), new(Gold, .8f * a)); canvas.AddPanel(new(0, 907, Width, 3), new(Gold, .8f * a));
        if (dish.Photo is { } photo)
        {
            // The plate as it was served, like a print on the left; the words stand beside it.
            const float mid = 1405; float p = Ease((age - .2f) / .6f); if (p > 0) { canvas.AddPanel(new(118, 222, 884, 598), new(new Vector3(.80f, .76f, .68f), p)); canvas.AddImage(photo, new(130, 234, 860, 574), new(1, 1, 1, p)); }
            void Beside(string text, int size, float y, Vector3 colour, float show) { if (show <= 0) return; var t = Text(text, size); Put(canvas, t, mid - t.Width / 2f, y, colour, show); }
            Beside("今夜の一皿", 32, 214, Dim * 1.6f, a); Beside(dish.Dish, 54, 266, Pale, Ease((age - .4f) / .5f)); Beside(new string('★', dish.Stars) + new string('☆', 3 - dish.Stars), 52, 356, dish.Stars > 0 ? Gold : Dim, Ease((age - 1.0f) / .4f));
            for (int n = 0; n < dish.Lines.Count; n++) { float b = Ease((age - 1.4f - .2f * n) / .4f); if (b <= 0) continue; Put(canvas, Side(dish.Lines[n].Name, 28), 1110, 456 + n * 47, Dim * 1.6f, b); Put(canvas, Side(dish.Lines[n].Value, 28), 1380, 456 + n * 47, Pale, b); }
            if (dish.Why.Length > 0) Beside(dish.Why, 26, 752, Gold, Ease((age - 2.6f) / .5f)); Beside(dish.Words, 28, dish.Why.Length > 0 ? 802 : 762, Pale, Ease((age - 2.8f) / .5f)); return canvas.Build();
        }
        Middle(canvas, "今夜の一皿", 34, 200, Dim * 1.6f, a); Middle(canvas, dish.Dish, 80, 262, Pale, Ease((age - .4f) / .5f)); Middle(canvas, new string('★', dish.Stars) + new string('☆', 3 - dish.Stars), 56, 392, dish.Stars > 0 ? Gold : Dim, Ease((age - 1.0f) / .4f));
        for (int n = 0; n < dish.Lines.Count; n++) { float b = Ease((age - 1.4f - .2f * n) / .4f); if (b <= 0) continue; Put(canvas, Side(dish.Lines[n].Name, 32), 640, 510 + n * 56, Dim * 1.6f, b); Put(canvas, Side(dish.Lines[n].Value, 32), 980, 510 + n * 56, Pale, b); }
        bool why = dish.Why.Length > 0; Middle(canvas, why ? dish.Why : dish.Words, 34, 764, why ? Gold : Pale, Ease((age - 2.4f) / .5f)); return canvas.Build();
    }
    /// <summary>Below the dish: whether tonight's goal was met, and what is worth trying next.</summary>
    public UiLayer Next(MeatBook.Page page, string next, string trouble, float age)
    {
        var canvas = new UiCanvas(Width, Height); float a = Ease((age - 3.2f) / .5f), b = Ease((age - 3.8f) / .5f); if (page.Met && a > 0) Middle(canvas, $"目標達成！「{page.Goal}」", 34, 104, Gold, a);
        if (b > 0) Middle(canvas, trouble.Length > 0 ? "記録帳に書けなかった（この皿は、閉じると消える）" : "次の夜の目標：" + next, 32, 934, Pale, b); return canvas.Build();
    }
    public const int Cards = 8, FreeCards = 4;
    /// <summary>The book of dishes, the newest first, eight to a leaf.</summary>
    public UiLayer Book(MeatBook book, int leaf, bool free = false)
    {
        const float w = 400, h = 267, x0 = 100; var canvas = new UiCanvas(Width, Height); canvas.AddPanel(new(0, 0, Width, Height), new(.010f, .008f, .007f, .94f)); Put(canvas, Side("記録帳", 44), x0, 22, Pale, 1); Put(canvas, Side($"{book.Pages.Count} 皿", 28), x0 + 170, 38, Dim * 1.6f, 1);
        float x = x0; if (!free) { var eaten = book.PartsEaten; Put(canvas, Side($"食べた部位 {eaten.Length}/{MeatBook.AllParts.Count}", 26), x0 + 620, 40, Dim * 1.6f, 1); x = x0 + 880; foreach (string part in MeatBook.AllParts) { bool had = eaten.Contains(part); Put(canvas, Side(part, 26), x, 40, had ? Gold : Dim, 1); x += part.Length * 26 + 26; } }
        if (free) { Guests(canvas, book, leaf); return canvas.Build(); }
        for (int n = 0; n < Cards; n++)
        {
            int k = book.Pages.Count - 1 - leaf * Cards - n; if (k < 0) break; var page = book.Pages[k]; x = x0 + n % 4 * (w + 40); float y = 108 + n / 4 * 402;
            canvas.AddPanel(new(x - 5, y - 5, w + 10, h + 10), new(new Vector3(.80f, .76f, .68f) * (book.Photo(page) is null ? .25f : 1), 1)); if (book.Photo(page) is { } photo) canvas.AddImage(photo, new(x, y, w, h), new(1, 1, 1, 1)); else { canvas.AddPanel(new(x, y, w, h), new(.03f, .025f, .02f, 1)); Put(canvas, Side("皿に盛ると、写真が残る", 22), x + 78, y + 108, Dim * 1.6f, 1); }
            if (page.Met) { canvas.AddPanel(new(x, y, 124, 38), new(new Vector3(.30f, .16f, .03f), .92f)); Put(canvas, Side("目標達成", 22), x + 18, y - 4, Gold, 1); }
            Put(canvas, Side(new string('★', page.Stars) + new string('☆', 3 - page.Stars), 26), x, y + h + 6, page.Stars > 0 ? Gold : Dim, 1); Put(canvas, Side(page.Dish, 25), x + 90, y + h + 7, Pale, 1);
            Put(canvas, Side($"{page.When:M/d}" + (page.Core > 0 ? $"　{page.Core:F0}℃" : "") + (page.Thin is { } thin ? thin ? "　薄切り" : "　厚め" : "") + (page.Salt.Length > 0 ? "　塩" + page.Salt switch { "ちょうどいい" => "よし", "足りない" => "不足", "多すぎる" => "多い", _ => "むら" } : ""), 23), x, y + h + 46, Dim * 1.6f, 1);
        }
        Middle(canvas, "次の夜の目標：" + book.Goal.Text, 32, 916, Gold, 1); return canvas.Build();
    }
    /// <summary>The leaves of the restaurant: four to a leaf, the guest's words beside each photograph. Pages from before the reviews show what was wished for.</summary>
    private void Guests(UiCanvas canvas, MeatBook book, int leaf)
    {
        const float w = 400, h = 267;
        for (int n = 0; n < FreeCards; n++)
        {
            int k = book.Pages.Count - 1 - leaf * FreeCards - n; if (k < 0) break; var page = book.Pages[k]; float x = 80 + n % 2 * 900, y = 116 + n / 2 * 420, side = x + w + 28; var photo = book.Photo(page);
            canvas.AddPanel(new(x - 5, y - 5, w + 10, h + 10), new(new Vector3(.80f, .76f, .68f) * (photo is null ? .25f : 1), 1)); if (photo is not null) canvas.AddImage(photo, new(x, y, w, h), new(1, 1, 1, 1)); else canvas.AddPanel(new(x, y, w, h), new(.03f, .025f, .02f, 1));
            if (page.Met) { canvas.AddPanel(new(x, y, 124, 38), new(new Vector3(.30f, .16f, .03f), .92f)); Put(canvas, Side("注文どおり", 22), x + 7, y - 4, Gold, 1); }
            Put(canvas, Side(page.Guest.Length > 0 ? page.Guest : "お客", 25), side, y - 12, Gold, 1); var lines = Wrap(page.Review.Length > 0 ? page.Review : page.Goal.Length > 0 ? $"注文「{page.Goal}」" : "", 14); for (int i = 0; i < lines.Count; i++) Put(canvas, Side(lines[i], 28), side, y + 32 + i * 42, Pale, 1);
            Put(canvas, Side(new string('★', page.Stars) + new string('☆', 3 - page.Stars), 26), x, y + h + 8, page.Stars > 0 ? Gold : Dim, 1); Put(canvas, Side($"{page.Dish}　{page.When:M/d}", 25), x + 96, y + h + 9, Dim * 1.8f, 1);
        }
    }
    private static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
}
