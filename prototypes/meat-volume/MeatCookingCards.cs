using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatWords
{
    // Between the travel and photo keys. A fixed target stays under the
    // finger even if the timer, the camera or the food moves during a tap.
    internal UiBounds CookingBox(int index, int count, bool more, bool byDeer)
    {
        if (index == 2) return new(1356, 24, 128, 128);
        int w = more ? 380 : 456;
        // Leave both slots in place on an odd last page so "next" stays clear.
        int x = count == 1 && !more ? byDeer ? 1028 : 732 : 548 + (w + 24) * index;
        return new(x, 24, w, 128);
    }

    internal UiLayer CookingCards(Card[] cards, bool more, bool byDeer)
    {
        var canvas = new UiCanvas(Width, Height);
        int font = Thumb ? MeatThumb.Detail : 29;
        for (int i = 0; i < cards.Length; i++)
        {
            var c = cards[i];
            var box = CookingBox(i, cards.Length, more, byDeer);
            float x = box.X + 14, y = box.Y, wide = box.Width - 28;
            var tone = c.Mood == 1 ? Gold : c.Mood == 2 ? new Vector3(1, .34f, .22f) : Pale;
            canvas.AddPanel(box, new(.012f, .008f, .006f, .86f));
            canvas.AddPanel(new(box.X, y, 5, box.Height), new(tone, .9f));
            string name = c.Name.Replace("鹿の丸焼き", "丸焼き").Replace("鹿肉", c.OnPole ? "竿 " : "網 ");
            string state = c.State.Replace("竿の肉　", "").Replace("網の肉　", "");
            float right = x + wide - Row(null, state, font, 0, 0, tone);
            if (x + Row(null, name, font, 0, 0, Pale) + 8 > right)
                name = c.OnPole ? "竿の肉" : "網の肉";
            Row(canvas, name, font, x, y - 6, Pale);
            Row(canvas, state, font, right, y - 6, tone);
            if (c.Bar)
            {
                float from = 0;
                for (int n = 0; n < c.Ends.Length; n++)
                {
                    bool here = c.At >= from && (c.At < c.Ends[n] || n == c.Ends.Length - 1);
                    canvas.AddPanel(new(x + wide * from + 1, y + 55, wide * (c.Ends[n] - from) - 2, 12),
                        new(Stretch[n], here ? 1 : .55f));
                    from = c.Ends[n];
                }
                float at = x + wide * Math.Clamp(c.At, .01f, .99f);
                canvas.AddPanel(new(at - 5, y + 48, 10, 26), new(0, 0, 0, .85f));
                canvas.AddPanel(new(at - 3, y + 50, 6, 22), new(1, 1, 1, 1));
            }
            string line = c.Line.Length > 0 ? c.Line : "肉に寄る";
            if (Row(null, line, font, 0, 0, Pale) > wide)
                line = line.Replace("食べごろまで", "あと").Replace("で食べごろ過ぎ", "で過ぎる");
            Row(canvas, line, font, x, y + 63, c.Call ? Gold : Pale);
            canvas.AddPanel(new(box.X, y + box.Height - 3, box.Width, 3), new(Gold, .72f));
        }
        if (more)
        {
            var next = CookingBox(2, cards.Length, true, byDeer);
            canvas.AddPanel(next, new(.03f, .025f, .02f, .88f));
            Row(canvas, "次へ", 40, next.X + 24, next.Y + 24, Gold);
        }
        return canvas.Build();
    }
}
