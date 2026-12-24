using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Text of visible HTML, cooked with the engine's UI font (<see cref="FontFamily"/>; CSS font-family is not read).</summary>
public sealed class HtmlTextRasterizer : IHtmlTextRasterizer
{
    public const string FontFamily = "Yu Gothic UI";
    public static HtmlTextRasterizer Shared { get; } = new();
    public int Padding => 2;

    /// <summary>Width and height (device pixels) of one line of text at <paramref name="pixels"/> device pixels.</summary>
    public (double Width, double Height) Measure(string text, double pixels, int weight)
    {
        text = Clean(text);
        if (text.Length == 0) return (0, 0);
        var m = WindowsTextRasterizer.Measure(text, Options(pixels, weight, 1024, 1024));
        return (m.RequiredWidth - 2 * Padding, m.RequiredHeight - 2 * Padding);
    }

    /// <summary>The right edge (device pixels) of each UTF-16 unit of one line of text, or null where only Measure is there. The
    /// units of one character share its edge; letters drawn as one shape divide it.</summary>
    public float[]? Advances(string text, double pixels, int weight)
        => text.Length == 0 ? [] : WindowsTextRasterizer.Advances(Clean(text), Options(pixels, weight, 1024, 1024));

    public Texture2DAsset Cook(string text, double pixels, int weight) => Cook(text, pixels, weight, 0);
    public Texture2DAsset Cook(string text, double pixels, int weight, double spacing)
    {
        text = Clean(text);
        var m = WindowsTextRasterizer.Measure(text, Options(pixels, weight, 1024, 1024) with { CharacterSpacing = (float)spacing });
        return WindowsTextRasterizer.Cook(text, Options(pixels, weight, Math.Clamp(m.RequiredWidth, 2 * Padding + 1, 1024),
            Math.Clamp(m.RequiredHeight, 2 * Padding + 1, 1024)) with { CharacterSpacing = (float)spacing }).Texture;
    }

    private TextCookOptions Options(double pixels, int weight, int w, int h)
        => new(FontFamily, (float)Math.Clamp(pixels, 1, 256), w, h, Padding, Wrap: false, Weight: Math.Clamp(weight / 100 * 100, 100, 900), AllowClipping: true);

    private static string Clean(string s)
    {
        if (s.Length > 4000) s = s[..4000];
        return string.Create(s.Length, s, static (span, text) => { for (int i = 0; i < span.Length; i++) span[i] = char.IsControl(text[i]) ? ' ' : text[i]; });
    }
}
