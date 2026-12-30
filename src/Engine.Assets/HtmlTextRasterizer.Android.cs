#if ENGINE_ANDROID
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>HTML text using the system's Android font selection for shaping and glyph fallback.</summary>
public sealed unsafe class HtmlTextRasterizer : IHtmlTextRasterizer
{
    public const string FontFamily = "sans-serif";
    public static HtmlTextRasterizer Shared { get; } = new();
    public int Padding => 2;
    public int PaddingOf(int font, double pixels) => Padding;
    public double XHeight(double pixels, int font) => Math.Clamp(pixels, 1, 256) * .54;

    public (double Width, double Height) Measure(string text, double pixels, int weight) => Measure(text, pixels, weight, 0);

    public (double Width, double Height) Measure(string text, double pixels, int weight, int font)
    {
        if (text.Length == 0) return default;
        var m = Run(Clean(text), pixels, weight);
        return (m.Width, MathF.Ceiling(m.Ascent + m.Descent));
    }

    public (int Ascent, int Descent, int Gap) Line(double pixels, int font)
    {
        var m = Run("Xg", pixels, 400);
        return ((int)MathF.Ceiling(m.Ascent), (int)MathF.Ceiling(m.Descent), (int)MathF.Ceiling(m.Gap));
    }

    public float[] Advances(string text, double pixels, int weight) => Advances(text, pixels, weight, 0);

    public float[] Advances(string text, double pixels, int weight, int font)
    {
        if (text.Length == 0) return [];
        text = Clean(text);
        float[] result = new float[text.Length];
        Run(text, pixels, weight, advances: result);
        return result;
    }

    public Texture2DAsset Cook(string text, double pixels, int weight) => Cook(text, pixels, weight, 0, 0);
    public Texture2DAsset Cook(string text, double pixels, int weight, double spacing) => Cook(text, pixels, weight, spacing, 0);

    public Texture2DAsset Cook(string text, double pixels, int weight, double spacing, int font)
    {
        text = Clean(text);
        var m = Run(text, pixels, weight, spacing);
        int width = Math.Clamp((int)MathF.Ceiling(m.Width) + 2 * Padding, 2 * Padding + 1, 1024);
        int height = Math.Clamp((int)MathF.Ceiling(m.Ascent + m.Descent) + 2 * Padding, 2 * Padding + 1, 1024);
        byte[] rgba = new byte[width * height * 4];
        Run(text, pixels, weight, spacing, rgba: rgba, width: width, height: height);
        return new Texture2DAsset(width, height, rgba, TextureColorSpace.Srgb, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
    }

    private static string Clean(string text) => string.Create(Math.Min(4000, text.Length), text,
        static (dst, src) => { for (int i = 0; i < dst.Length; i++) dst[i] = char.IsControl(src[i]) ? ' ' : src[i]; });

    private (float Width, float Ascent, float Descent, float Gap) Run(string text, double pixels, int weight,
        double spacing = 0, float[]? advances = null, byte[]? rgba = null, int width = 0, int height = 0)
    {
        float* metrics = stackalloc float[4];
        fixed (char* s = text)
        fixed (float* a = advances)
        fixed (byte* bitmap = rgba)
            if (android_text((ushort*)s, text.Length, (float)Math.Clamp(pixels, 1, 256), Math.Clamp(weight, 100, 900),
                    (float)spacing, metrics, a, bitmap, width, height, Padding) != 0)
                throw new TextAssetException("TEXT_ANDROID_PAINT");
        return (metrics[0], metrics[1], metrics[2], metrics[3]);
    }

    [DllImport("__Internal")] private static extern int android_text(ushort* text, int length, float pixels, int weight,
        float spacing, float* metrics, float* advances, byte* rgba, int width, int height, int padding);
}
#endif
