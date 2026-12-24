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
    private static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
}
