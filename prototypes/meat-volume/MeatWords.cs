using System.Numerics;
using Engine.Assets;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>What the eater says, low in the picture. Each text is drawn once and kept.</summary>
internal sealed class MeatWords
{
    private const int Width = 1920, Height = 1080; private readonly Dictionary<(string, int), Texture2DAsset> made = [];
    private Texture2DAsset Text(string text, int size)
    {
        if (made.TryGetValue((text, size), out var found)) return found; if (made.Count > 60) made.Clear();
        return made[(text, size)] = WindowsTextRasterizer.Cook(text, new(FontSize: size, Width: 1024, Height: size * 3 / 2 + 16, Wrap: false, Alignment: TextAlignment.Center, Weight: size > 50 ? 800 : 600)).Texture;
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
    {
        if (made.TryGetValue((text, -size), out var found)) return found; if (made.Count > 60) made.Clear();
        return made[(text, -size)] = WindowsTextRasterizer.Cook(text, new(FontSize: size, Width: 1024, Height: size * 3 / 2 + 16, Wrap: false, Alignment: TextAlignment.Leading, Weight: 600)).Texture;
    }
    private static void Put(UiCanvas canvas, Texture2DAsset t, float x, float y, Vector3 colour, float show, int soft = 1)
    {
        foreach (var (dx, dy, a) in new[] { (0, 3, .55f), (2, 1, .35f), (-2, 1, .35f), (0, -2, .30f) }) canvas.AddImage(t, new(x + dx * soft, y + dy * soft, t.Width, t.Height), new(0, 0, 0, a * show)); canvas.AddImage(t, new(x, y, t.Width, t.Height), new(colour, show));
    }
    private void Middle(UiCanvas canvas, string text, int size, float y, Vector3 colour, float show) { var t = Text(text, size); Put(canvas, t, (Width - t.Width) / 2f, y, colour, show); }
    private static readonly Vector3 Pale = new(.92f, .88f, .82f), Dim = new(.42f, .39f, .35f), Gold = new(1, .62f, .16f);

    /// <summary>The opening picture's words.</summary>
    public UiLayer Opening(float age)
    {
        var canvas = new UiCanvas(Width, Height); float a = Ease(age / 1.2f), b = Ease((age - .7f) / 1.0f), c = Ease((age - 1.6f) / .8f); Middle(canvas, "キャンプの夜", 104, 150, Pale, a); Middle(canvas, "狩りの獲物は、鹿の後ろ脚。火を起こし、さばいて、焼いて食べる。", 30, 330, Pale, b);
        Middle(canvas, "クリックで始める", 34, 940, new(1, .74f, .28f), c * (.85f + .15f * MathF.Cos(age * 2.2f))); return canvas.Build();
    }
    /// <summary>Upper left: the steps of the evening, and one line on what the hands do now.</summary>
    public UiLayer Aim(string[] steps, bool[] done, int now, string hint, float age)
    {
        var canvas = new UiCanvas(Width, Height); for (int n = 0; n < 12; n++) canvas.AddPanel(new(0, 0, 640 + n * 24, 176 + n * 7), new(0, 0, 0, .055f)); /* a soft shade below the words */ float x = 60; for (int n = 0; n < steps.Length; n++) { bool here = n == now; int size = here ? 38 : 28; Put(canvas, Side(steps[n], size), x, here ? 44 : 52, here ? Gold : done[n] ? Pale : Dim, 1); float wide = steps[n].Length * size; canvas.AddPanel(new(x + 2, 104, wide, here ? 4 : 2), new(here ? Gold : done[n] ? Pale : Dim, here ? 1 : .7f)); x += wide + 34; }
        if (hint.Length > 0) Put(canvas, Side(hint, 27), 60, 122, Pale, Ease(age / .3f)); return canvas.Build();
    }
    /// <summary>The evening is over: one dish, and what it took.</summary>
    public UiLayer Plate(MeatNight.Summary dish, float age)
    {
        var canvas = new UiCanvas(Width, Height); float a = Ease(age / .5f); canvas.AddPanel(new(0, 170, Width, 740), new(.004f, .003f, .003f, .80f * a)); canvas.AddPanel(new(0, 170, Width, 3), new(Gold, .8f * a)); canvas.AddPanel(new(0, 907, Width, 3), new(Gold, .8f * a));
        Middle(canvas, "今夜の一皿", 34, 200, Dim * 1.6f, a); Middle(canvas, dish.Dish, 80, 262, Pale, Ease((age - .4f) / .5f)); Middle(canvas, new string('★', dish.Stars) + new string('☆', 3 - dish.Stars), 56, 392, dish.Stars > 0 ? Gold : Dim, Ease((age - 1.0f) / .4f));
        for (int n = 0; n < dish.Lines.Count; n++) { float b = Ease((age - 1.4f - .2f * n) / .4f); if (b <= 0) continue; Put(canvas, Side(dish.Lines[n].Name, 32), 640, 510 + n * 56, Dim * 1.6f, b); Put(canvas, Side(dish.Lines[n].Value, 32), 980, 510 + n * 56, Pale, b); }
        Middle(canvas, dish.Words, 34, 764, Pale, Ease((age - 2.4f) / .5f)); Middle(canvas, "R でもう一度　　Esc で終わる", 26, 846, Gold, Ease((age - 3.0f) / .5f)); return canvas.Build();
    }
    private static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
}
