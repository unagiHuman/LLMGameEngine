using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Text of visible HTML, cooked with the engine's UI font (<see cref="FontFamily"/>), or with the page's own fonts (font: the number of their list),
/// or for elements in Chinese or Korean with the system's font for it (font: -1 simplified, -2 traditional Chinese, -3 Korean).</summary>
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
    public Texture2DAsset Cook(string text, double pixels, int weight, double spacing) => CookIn(text, pixels, weight, spacing, 0);
    private Texture2DAsset CookIn(string text, double pixels, int weight, double spacing, int font)
    {
        text = Clean(text);
        var m = WindowsTextRasterizer.Measure(text, Options(pixels, weight, 1024, 1024, font) with { CharacterSpacing = (float)spacing });
        return WindowsTextRasterizer.Cook(text, Options(pixels, weight, Math.Clamp(m.RequiredWidth, 2 * Padding + 1, 1024),
            Math.Clamp(m.RequiredHeight, 2 * Padding + 1, 1024), font) with { CharacterSpacing = (float)spacing }).Texture;
    }

    // The system's fonts for Chinese and Korean, whose characters differ in form from the Japanese ones: [Windows, macOS and iOS, locale].
    private static readonly (string Windows, string Apple, string Locale)[] Tongues =
        [("Microsoft YaHei UI", "PingFang SC", "zh-cn"), ("Microsoft JhengHei UI", "PingFang TC", "zh-tw"), ("Malgun Gothic", "Apple SD Gothic Neo", "ko-kr")];
    private readonly string?[] families = new string?[3]; // Tongues is not there yet when Shared is made
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, double), (float Baseline, float Height)> bases = new();

    // The family for a font below 0: the engine's own where the system does not have it.
    private string Family(int font)
    {
        ref string? known = ref families[-font - 1]; if (known is not null) return known;
        var tongue = Tongues[-font - 1]; string name = OperatingSystem.IsWindows() ? tongue.Windows : tongue.Apple;
        try { WindowsTextRasterizer.Measure("x", Options(16, 400, 64, 64) with { FontFamily = name }); } catch (TextAssetException) { name = FontFamily; }
        return known = name;
    }
    private TextCookOptions Options(double pixels, int weight, int w, int h, int font)
        => font < 0 ? Options(pixels, weight, w, h) with { FontFamily = Family(font), Locale = Tongues[-font - 1].Locale } : Options(pixels, weight, w, h);
    private (float Baseline, float Height) Base(double pixels, int font) => bases.GetOrAdd((font, Pixels(pixels)), _ =>
    {
        var line = WindowsTextRasterizer.Cook("Xg", Options(pixels, 400, 1024, 512, font)).Lines[0]; return (line.Baseline, line.Height);
    });

    public int PaddingOf(int font, double pixels) => font <= 0 ? Padding : Padding + (int)Math.Ceiling(Pixels(pixels) / 2);
    public (double Width, double Height) Measure(string text, double pixels, int weight, int font)
    {
        if (font == 0) return Measure(text, pixels, weight);
        if (font < 0)
        {
            text = Clean(text); if (text.Length == 0) return (0, 0);
            var m = WindowsTextRasterizer.Measure(text, Options(pixels, weight, 1024, 1024, font));
            return (m.RequiredWidth - 2 * Padding, Math.Ceiling(Base(pixels, font).Height));
        }
        var (ascent, descent, _) = WindowsTextRasterizer.WebLine(font, Pixels(pixels));
        return (WindowsTextRasterizer.WebWidth(Clean(text), font, Pixels(pixels), weight), ascent + descent);
    }
    /// <summary>The ascent, descent and line gap of the first font of a list, in whole device pixels.</summary>
    public (int Ascent, int Descent, int Gap) Line(double pixels, int font)
    {
        if (font >= 0) return WindowsTextRasterizer.WebLine(font, Pixels(pixels));
        var (baseline, height) = Base(pixels, font); int ascent = (int)MathF.Round(baseline); return (ascent, (int)MathF.Ceiling(height) - ascent, 0);
    }
    public double XHeight(double pixels, int font) => font < 0 ? Pixels(pixels) * .54 : WindowsTextRasterizer.WebXHeight(font, Pixels(pixels));
    public float[]? Advances(string text, double pixels, int weight, int font)
        => font < 0 && text.Length > 0 ? WindowsTextRasterizer.Advances(Clean(text), Options(pixels, weight, 1024, 1024, font)) : font == 0 || text.Length == 0 ? Advances(text, pixels, weight) : WindowsTextRasterizer.WebAdvances(Clean(text), font, Pixels(pixels), weight);
    public Texture2DAsset Cook(string text, double pixels, int weight, double spacing, int font)
        => font <= 0 ? CookIn(text, pixels, weight, spacing, font) : WindowsTextRasterizer.WebCook(Clean(text), font, Pixels(pixels), weight, spacing, PaddingOf(font, pixels));

    private static double Pixels(double pixels) => Math.Clamp(pixels, 1, 256);
    private TextCookOptions Options(double pixels, int weight, int w, int h)
        => new(FontFamily, (float)Math.Clamp(pixels, 1, 256), w, h, Padding, Wrap: false, Weight: Math.Clamp(weight / 100 * 100, 100, 900), AllowClipping: true);

    private static string Clean(string s)
    {
        if (s.Length > 4000) s = s[..4000];
        return string.Create(s.Length, s, static (span, text) => { for (int i = 0; i < span.Length; i++) span[i] = char.IsControl(text[i]) ? ' ' : text[i]; });
    }
}
