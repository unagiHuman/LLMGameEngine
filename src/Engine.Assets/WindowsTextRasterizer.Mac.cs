using System.Runtime.InteropServices;
using Native = Engine.Rendering.MacCoreGraphics;

namespace Engine.Assets;

// macOS: the same layout contract with CoreText lines and grayscale CoreGraphics coverage. Glyph shapes, line breaks and
// sizes are those of macOS, so cooked bytes differ from Windows; the provider name says which system cooked them.
public static unsafe partial class WindowsTextRasterizer
{
    [StructLayout(LayoutKind.Sequential)] private struct MacRange { internal nint Location, Length; }
    private readonly record struct MacRect(double X, double Y, double Width, double Height);
    [StructLayout(LayoutKind.Sequential)] private struct MacParagraphSetting { internal uint Specifier; internal nuint Size; internal void* Value; }
    private sealed record MacLine(nint Line, TextLineMetrics Metrics, double Width, double Trailing, double Top, double Ascent);

    private static (TextAsset? Asset, TextMeasurement Measurement) LayoutMac(ReadOnlySpan<char> text, string? original,
        TextCookOptions options, bool measureOnly, DrawContext? live)
    {
        bool italic = options.Style != TextFontStyle.Normal, rightToLeft = options.Direction == TextDirection.RightToLeft;
        nint font = Native.CreateFont(options.FontFamily, options.Weight, italic, options.FontSize);
        // The engine's default UI font is a Windows font; macOS draws its own Japanese UI font instead.
        if (font == 0 && options.FontFamily.Equals("Yu Gothic UI", StringComparison.OrdinalIgnoreCase))
            font = Native.CreateFont("Hiragino Sans", options.Weight, italic, options.FontSize);
        if (font == 0) throw new TextAssetException("TEXT_FONT_FAMILY_NOT_FOUND");
        nint content = 0, style = 0, attributes = 0, attributed = 0, typesetter = 0, kern = 0; var lines = new List<MacLine>();
        try
        {
            sbyte direction = rightToLeft ? (sbyte)1 : (sbyte)0;
            var setting = new MacParagraphSetting { Specifier = 13 /* base writing direction */, Size = 1, Value = &direction };
            style = CTParagraphStyleCreate(&setting, 1);
            double spacing = options.CharacterSpacing; if (spacing != 0) kern = Native.CFNumberCreate(0, 13 /* double */, &spacing);
            attributes = Native.Dictionary((Native.Constant(Native.CT, "kCTFontAttributeName"), font),
                (Native.Constant(Native.CT, "kCTParagraphStyleAttributeName"), style),
                (Native.Constant(Native.CT, kern != 0 ? "kCTKernAttributeName" : "kCTParagraphStyleAttributeName"), kern != 0 ? kern : style),
                (Native.Constant(Native.CT, "kCTForegroundColorFromContextAttributeName"), Native.Constant(Native.CF, "kCFBooleanTrue")));
            content = Native.Text(text);
            attributed = CFAttributedStringCreate(0, content, attributes);
            typesetter = CTTypesetterCreateWithAttributedString(attributed);
            double boxWidth = options.Width - 2 * options.Padding, boxHeight = options.Height - 2 * options.Padding;
            double baseAscent = CTFontGetAscent(font), baseDescent = CTFontGetDescent(font), baseGap = CTFontGetLeading(font), top = 0;
            for (int start = 0; ;)
            {
                int rest = text[start..].IndexOfAny('\r', '\n'), end = rest < 0 ? text.Length : start + rest;
                int newline = rest < 0 ? 0 : text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1;
                do
                {
                    int length = end - start;
                    if (options.Wrap && length > 0) length = (int)Math.Clamp(CTTypesetterSuggestLineBreak(typesetter, start, boxWidth), 1, length);
                    int breaks = start + length == end ? newline : 0;
                    double ascent = 0, descent = 0, gap = 0, width = 0, trailing = 0; nint line = 0;
                    if (length > 0)
                    {
                        line = CTTypesetterCreateLine(typesetter, new MacRange { Location = start, Length = length });
                        width = CTLineGetTypographicBounds(line, &ascent, &descent, &gap); trailing = CTLineGetTrailingWhitespaceWidth(line);
                    }
                    ascent = Math.Max(ascent, baseAscent); descent = Math.Max(descent, baseDescent); gap = Math.Max(gap, baseGap);
                    int spaces = 0; while (spaces < length && char.IsWhiteSpace(text[start + length - 1 - spaces])) spaces++;
                    double height = ascent + descent + gap;
                    lines.Add(new(line, new(length + breaks, spaces + breaks, breaks, (float)height, (float)(gap / 2 + ascent)), width, trailing, top, gap / 2 + ascent));
                    if (lines.Count > 16_385) throw new TextAssetException("TEXT_LINE_LIMIT");
                    top += height; start += length;
                } while (start < end);
                if (newline == 0) break;
                start = end + newline;
            }
            bool right = options.Alignment == TextAlignment.Trailing != rightToLeft;
            double Left(MacLine l) => options.Alignment == TextAlignment.Center ? (boxWidth - (l.Width - l.Trailing)) / 2 : right ? boxWidth - (l.Width - l.Trailing) : 0;
            double contentWidth = lines.Max(l => l.Width - l.Trailing), fullWidth = lines.Max(l => l.Width);
            double inkLeft = double.MaxValue, inkTop = double.MaxValue, inkRight = double.MinValue, inkBottom = double.MinValue;
            foreach (var l in lines)
            {
                if (l.Line == 0) continue;
                var ink = CTLineGetBoundsWithOptions(l.Line, 8 /* glyph paths */);
                if (!(ink.Width > 0 && ink.Height > 0) || double.IsInfinity(ink.X)) continue;
                double x = Left(l), baseline = l.Top + l.Ascent;
                inkLeft = Math.Min(inkLeft, x + ink.X); inkRight = Math.Max(inkRight, x + ink.X + ink.Width);
                inkTop = Math.Min(inkTop, baseline - ink.Y - ink.Height); inkBottom = Math.Max(inkBottom, baseline - ink.Y);
            }
            bool drawn = inkRight > inkLeft;
            // As DirectWrite reports it: how far the ink reaches past each side of the layout box (negative inside).
            float overLeft = drawn ? (float)-inkLeft : 0, overTop = drawn ? (float)-inkTop : 0;
            float overRight = drawn ? (float)(inkRight - boxWidth) : 0, overBottom = drawn ? (float)(inkBottom - boxHeight) : 0;
            bool overflow = top > boxHeight + .01 || fullWidth > boxWidth + .01;
            bool inkClipped = Math.Max(Math.Max(overLeft, overTop), Math.Max(overRight, overBottom)) > options.Padding;
            double layoutWidth = drawn ? boxWidth + overLeft + overRight : 0, layoutHeight = drawn ? boxHeight + overTop + overBottom : 0;
            int requiredWidth = checked((int)Math.Ceiling(Math.Max(fullWidth, layoutWidth) + 2 * options.Padding));
            int requiredHeight = checked((int)Math.Ceiling(Math.Max(top, layoutHeight) + 2 * options.Padding));
            bool fits = !overflow && !inkClipped && requiredWidth <= options.Width && requiredHeight <= options.Height;
            void Draw(DrawContext target)
            {
                Array.Clear(target.Alpha); target.Runs = target.Glyphs = 0; target.Error = null; target.Clipped = inkClipped;
                fixed (byte* pixels = target.Alpha)
                {
                    nint context = CGBitmapContextCreate(pixels, options.Width, options.Height, 8, options.Width, 0, 7 /* alpha only */);
                    if (context == 0) throw new TextAssetException("TEXT_COVERAGE");
                    CGContextSetShouldSmoothFonts(context, 0); // grayscale coverage without stem darkening
                    foreach (var l in lines)
                    {
                        if (l.Line == 0) continue;
                        CGContextSetTextPosition(context, options.Padding + Left(l), options.Height - (options.Padding + l.Top + l.Ascent));
                        CTLineDraw(l.Line, context);
                        target.Runs += (int)Native.CFArrayGetCount(CTLineGetGlyphRuns(l.Line)); target.Glyphs += (int)CTLineGetGlyphCount(l.Line);
                    }
                    Native.CFRelease(context);
                }
            }
            if (live is not null && fits) { Draw(live); return default; }
            var measurement = new TextMeasurement(requiredWidth, requiredHeight, options.Width, options.Height, lines.Count, fits)
            { LeftOverhang = overLeft, TopOverhang = overTop, RightOverhang = overRight, BottomOverhang = overBottom };
            if (measureOnly) return (null, measurement);
            if ((overflow || inkClipped) && !options.AllowClipping) throw Overflow(options, measurement, overflow ? "layout exceeds canvas" : "glyph coverage exceeds canvas");
            var cooked = new DrawContext(options.Width, options.Height);
            Draw(cooked);
            return (new TextAsset(original!, options, new((float)contentWidth, (float)fullWidth, (float)top, lines.Count, cooked.Runs, cooked.Glyphs, overflow || inkClipped),
                lines.Select(l => l.Metrics).ToArray(), cooked.Alpha, "macos-coretext-grayscale-v1"), measurement);
        }
        finally
        {
            foreach (var l in lines) if (l.Line != 0) Native.CFRelease(l.Line);
            foreach (nint value in (ReadOnlySpan<nint>)[typesetter, attributed, content, attributes, kern, style, font]) if (value != 0) Native.CFRelease(value);
        }
    }

    [LibraryImport(Native.CF)] private static partial nint CFAttributedStringCreate(nint allocator, nint text, nint attributes);
    [LibraryImport(Native.CT)] private static partial nint CTParagraphStyleCreate(MacParagraphSetting* settings, nint count);
    [LibraryImport(Native.CT)] private static partial double CTFontGetAscent(nint font);
    [LibraryImport(Native.CT)] private static partial double CTFontGetDescent(nint font);
    [LibraryImport(Native.CT)] private static partial double CTFontGetLeading(nint font);
    [LibraryImport(Native.CT)] private static partial nint CTTypesetterCreateWithAttributedString(nint text);
    [LibraryImport(Native.CT)] private static partial nint CTTypesetterSuggestLineBreak(nint typesetter, nint start, double width);
    [LibraryImport(Native.CT)] private static partial nint CTTypesetterCreateLine(nint typesetter, MacRange range);
    [LibraryImport(Native.CT)] private static partial double CTLineGetTypographicBounds(nint line, double* ascent, double* descent, double* leading);
    [LibraryImport(Native.CT)] private static partial double CTLineGetTrailingWhitespaceWidth(nint line);
    [LibraryImport(Native.CT)] private static partial MacRect CTLineGetBoundsWithOptions(nint line, nuint options);
    [LibraryImport(Native.CT)] private static partial nint CTLineGetGlyphRuns(nint line);
    [LibraryImport(Native.CT)] private static partial nint CTLineGetGlyphCount(nint line);
    [LibraryImport(Native.CT)] private static partial void CTLineDraw(nint line, nint context);
    [LibraryImport(Native.CG)] private static partial nint CGBitmapContextCreate(byte* data, nint width, nint height, nint bits, nint rowBytes, nint space, uint info);
    [LibraryImport(Native.CG)] private static partial void CGContextSetShouldSmoothFonts(nint context, byte value);
    [LibraryImport(Native.CG)] private static partial void CGContextSetTextPosition(nint context, double x, double y);
}
