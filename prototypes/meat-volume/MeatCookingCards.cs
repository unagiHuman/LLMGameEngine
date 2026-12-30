using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatWords
{
    private readonly List<MeatFireView.Label> lastCards = [];
    private UiLayer? lastTimers;
    private string? lastNotice;
    private int lastCardFont;

#if WEB
    [System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "web_css_height")]
    private static extern int CssHeight();
#endif

    internal static int TimerFont(bool thumb, int height) =>
        thumb ? Math.Max(38, (13 * 1080 + height - 1) / height) : 30;

    internal int CardFont => TimerFont(Thumb,
#if WEB
        Thumb ? Math.Max(1, CssHeight()) : 390
#else
        390
#endif
    );

    // Row reuses the glyph textures in MeatWords. Moving a label only
    // changes quad positions, not the cooked text or WebGL images.
    internal UiLayer CookingCards(IReadOnlyList<MeatFireView.Label> cards, string? notice, int font)
    {
        if (lastTimers != null && lastCardFont == font && lastNotice == notice && lastCards.SequenceEqual(cards)) return lastTimers;
        lastCardFont = font;
        lastNotice = notice;
        lastCards.Clear();
        lastCards.AddRange(cards);
        var canvas = new UiCanvas(Width, Height);
        var ink = new Vector4(.012f, .008f, .006f, .86f);
        void Stem(Vector2 from, Vector2 to, bool selected)
        {
            var line = to - from;
            if (line.LengthSquared() < 1) return;
            var side = Vector2.Normalize(new Vector2(-line.Y, line.X)) * (Thumb ? 1.8f : 1.1f);
            canvas.AddImageQuad(White, new(from - side, to - side, to + side, from + side),
                new(selected ? Gold : Pale, selected ? .98f : .78f));
        }
        foreach (var item in cards)
        {
            var b = item.At;
            var to = item.Tip;
            var from = new Vector2(Math.Clamp(to.X, b.X + 14, b.X + b.Width - 14), b.Y + b.Height);
            // A straight line from a stacked label can disappear behind the
            // one below. Route it through the nearer gap between the labels.
            float lo = Math.Min(from.X, to.X), hi = Math.Max(from.X, to.X);
            foreach (var other in cards)
            {
                var r = other.At;
                if (r.Y >= to.Y || r.Y + r.Height <= from.Y || r.X >= hi || r.X + r.Width <= lo) continue;
                lo = Math.Min(lo, r.X - 5);
                hi = Math.Max(hi, r.X + r.Width + 5);
            }
            if (lo < Math.Min(from.X, to.X) || hi > Math.Max(from.X, to.X))
            {
                float x = to.X - lo < hi - to.X ? lo : hi;
                var a = new Vector2(x, from.Y + 4);
                var z = new Vector2(x, to.Y - 6);
                Stem(from, a, item.Selected);
                Stem(a, z, item.Selected);
                from = z;
            }
            Stem(from, to, item.Selected);
        }
        foreach (var item in cards)
        {
            var c = item.Card;
            var b = item.At;
            float left = b.X + 10, y = b.Y - 2, width = b.Width - 20;
            var tone = c.Mood == 1 ? Gold : c.Mood == 2 ? new Vector3(1, .34f, .22f) : Pale;
            canvas.AddPanel(b, ink);
            float state = Row(null, c.State, font, 0, 0, tone);
            float time = Row(null, item.Time, font, 0, 0, Pale);
            Row(canvas, c.State, font, time == 0 ? left + (width - state) / 2 : left, y, tone);
            Row(canvas, item.Time, font, left + width - time, y, Pale);

            float bar = b.Y + b.Height - (Thumb ? 15 : 12), thick = Thumb ? 6 : 4;
            float start = 0;
            for (int i = 0; i < c.Ends.Length; i++)
            {
                float end = c.Ends[i];
                bool here = c.At >= start && (c.At < end || i == c.Ends.Length - 1);
                canvas.AddPanel(new(left + width * start, bar, width * (end - start) - 1, thick),
                    new(Stretch[i], here ? 1 : .62f));
                start = end;
            }
            float x = left + width * c.At;
            canvas.AddPanel(new(x - 2, bar - 3, 4, thick + 6), Vector4.One);
            if (item.Selected)
            {
                float border = Thumb ? 4 : 3;
                canvas.AddPanel(new(b.X, b.Y, b.Width, border), new(Gold, 1));
                canvas.AddPanel(new(b.X, b.Y + b.Height - border, b.Width, border), new(Gold, 1));
                canvas.AddPanel(new(b.X, b.Y, border, b.Height), new(Gold, 1));
                canvas.AddPanel(new(b.X + b.Width - border, b.Y, border, b.Height), new(Gold, 1));
            }
        }
        if (notice != null)
        {
            float w = Row(null, notice, font, 0, 0, Gold);
            float left = (Width - w) / 2;
            canvas.AddPanel(new(left - 14, 24, w + 28, font * 1.75f), ink);
            Row(canvas, notice, font, left, 25, Gold);
        }
        return lastTimers = canvas.Build();
    }
}
