using Engine.Rendering;
using System.Runtime.InteropServices;

namespace Engine.Assets;

// A line of HTML text in the page's own fonts (WebFonts): each character in the first font of the list that has it, else in the
// engine's UI font. The line stands on the baseline of the list's first font, whatever the other fonts in it are.
public static unsafe partial class WindowsTextRasterizer
{
    /// <summary>Whole pixels, as Chrome rounds them: the ascent and descent of the font of a space, and its line gap.</summary>
    internal static (int Ascent, int Descent, int Gap) WebLine(int list, double pixels)
    {
        var look = (Array.Find(WebFonts.Of(list), e => e.Covers(' ')) ?? WebFonts.Of(list)[0]).At(pixels);
        int Round(int units) => (int)Math.Floor(units * pixels / look.Em + .5);
        return (Round(look.Ascent), Round(look.Descent), Round(look.Gap));
    }

    /// <summary>The height of an x in the first font of a list, in device pixels.</summary>
    internal static double WebXHeight(int list, double pixels)
    {
        var look = (Array.Find(WebFonts.Of(list), e => e.Covers(' ')) ?? WebFonts.Of(list)[0]).At(pixels);
        return look.XHeight * pixels / look.Em;
    }

    internal static double WebWidth(string text, int list, double pixels, int weight)
    {
        if (text.Length == 0) return 0;
        double width = 0;
        WebLayout(text, list, pixels, weight, 0, 0, 0, (layout, _) =>
        { TextMetrics m; Check(((delegate* unmanaged[Stdcall]<nint, TextMetrics*, int>)Table(layout)[60])(layout, &m)); width = m.WidthIncludingTrailingWhitespace; });
        return width;
    }

    internal static float[] WebAdvances(string text, int list, double pixels, int weight)
    {
        var edges = new float[text.Length];
        WebLayout(text, list, pixels, weight, 0, 0, 0, (layout, _) => ReadAdvances(layout, text, edges));
        return edges;
    }

    /// <summary>The coverage of a line with <paramref name="padding"/> pixels around it.</summary>
    internal static Texture2DAsset WebCook(string text, int list, double pixels, int weight, double spacing, int padding)
    {
        Texture2DAsset? made = null; var (ascent, descent, _) = WebLine(list, pixels); double width = WebWidth(text, list, pixels, weight) + spacing * text.Length;
        int w = (int)Math.Clamp(Math.Ceiling(width) + 2 * padding, 2 * padding + 1, 1024), h = Math.Clamp(ascent + descent + 2 * padding, 1, 1024);
        WebLayout(text, list, pixels, weight, spacing, ascent + descent, ascent, (layout, factory) =>
        {
            var context = new DrawContext(w, h) { Factory = factory };
            DrawLayout(layout, context, padding, padding, &DrawGlyphs);
            byte[] rgba = new byte[w * h * 4];
            for (int p = 0; p < context.Alpha.Length; p++) { rgba[4 * p] = rgba[4 * p + 1] = rgba[4 * p + 2] = 255; rgba[4 * p + 3] = context.Alpha[p]; }
            made = new Texture2DAsset(w, h, rgba, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
        });
        return made!;
    }

    private static void WebLayout(string text, int list, double pixels, int weight, double spacing, double height, double baseline, Action<nint, nint> use)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("TEXT_COOK_WINDOWS");
        nint factory = 0, format = 0, layout = 0; var fonts = WebFonts.Of(list);
        try
        {
            Guid iid = Factory2Id; Check(CreateFactory(0, &iid, &factory)); Own(factory);
            fixed (char* family = HtmlTextRasterizer.FontFamily) fixed (char* locale = new TextCookOptions().Locale)
                Check(((delegate* unmanaged[Stdcall]<nint, char*, nint, uint, uint, uint, float, char*, nint*, int>)Table(factory)[15])(
                    factory, family, 0, (uint)weight, 0, 5, (float)pixels, locale, &format));
            Own(format);
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Table(format)[5])(format, 1));
            if (height > 0) Check(((delegate* unmanaged[Stdcall]<nint, uint, float, float, int>)Table(format)[10])(format, 1, (float)height, (float)baseline));
            fixed (char* content = text)
                Check(((delegate* unmanaged[Stdcall]<nint, char*, uint, nint, float, float, nint*, int>)Table(factory)[18])(factory, content, (uint)text.Length, format, 1e6f, 1e6f, &layout));
            Own(layout);
            for (int from = 0; from < text.Length;)
            {
                var first = Font(from, out int at);
                while (at < text.Length) { var next = Font(at, out int after); if (next != first) break; at = after; }
                if (first is not null) Set(layout, first.At(pixels), (ulong)(uint)(at - from) << 32 | (uint)from);
                from = at;
            }
            if (spacing != 0) SetSpacing(layout, (float)spacing, text.Length);
            use(layout, factory);
        }
        finally { Close(layout); Close(format); Close(factory); }

        // The font of the character at i with the marks and joiners that follow it.
        WebFonts.Entry? Font(int i, out int after)
        {
            int c = Character(i, out after); var font = Array.Find(fonts, e => e.Covers(c) && e.At(pixels).Has(c));
            while (after < text.Length)
            {
                int m = Character(after, out int next); var kind = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(m);
                if (m != 0x200d && kind is not (System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark)) break;
                after = next;
            }
            return font;
        }
        int Character(int i, out int after)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { after = i + 2; return char.ConvertToUtf32(text[i], text[i + 1]); }
            after = i + 1; return text[i];
        }
    }

    // IDWriteTextLayout.SetFontCollection, SetFontFamilyName, SetFontWeight, SetDrawingEffect (the face DrawGlyphs draws with) and, for a kern table, IDWriteTextLayout1.SetPairKerning.
    private static void Set(nint layout, WebFonts.Look look, ulong range)
    {
        Check(((delegate* unmanaged[Stdcall]<nint, nint, ulong, int>)Table(layout)[30])(layout, look.Collection, range));
        fixed (char* family = look.Family) Check(((delegate* unmanaged[Stdcall]<nint, char*, ulong, int>)Table(layout)[31])(layout, family, range));
        Check(((delegate* unmanaged[Stdcall]<nint, uint, ulong, int>)Table(layout)[32])(layout, 400, range));
        if (look.Simulated) Check(((delegate* unmanaged[Stdcall]<nint, nint, ulong, int>)Table(layout)[38])(layout, look.Face, range));
        Guid iid = new("9064d822-80a7-465c-a986-df65f78b8feb"); nint layout1 = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Table(layout)[0])(layout, &iid, &layout1)); Own(layout1);
        try { Check(((delegate* unmanaged[Stdcall]<nint, int, ulong, int>)Table(layout1)[67])(layout1, 1, range)); }
        finally { Close(layout1); }
    }
}
