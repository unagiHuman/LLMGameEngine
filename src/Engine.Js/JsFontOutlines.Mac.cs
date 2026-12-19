using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Native = Engine.Rendering.MacCoreGraphics;

namespace Engine.Js;

// macOS: the same strings from CoreText. A cached face has the size of its em, so every value is in design units.
internal static unsafe partial class JsFontOutlines
{
    private static nint MacFace(string family, int weight, int style)
    {
        string key = family.ToLowerInvariant() + "|" + weight.ToString(CultureInfo.InvariantCulture) + "|" + style.ToString(CultureInfo.InvariantCulture);
        if (faces.TryGetValue(key, out var cached)) return cached;
        nint font = Native.CreateFont(family, weight, style != 0, 1000);
        if (font != 0)
        {
            uint em = CTFontGetUnitsPerEm(font);
            if (em != 1000) { nint sized = CTFontCreateCopyWithAttributes(font, em, 0, 0); Native.CFRelease(font); font = sized; }
        }
        return faces[key] = font;
    }

    private static string MacFont(string family, int weight, int style)
    {
        nint face = MacFace(family, weight, style);
        if (face == 0) return "missing";
        static int R(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
        int ascent = R(CTFontGetAscent(face)), descent = R(CTFontGetDescent(face)), gap = R(CTFontGetLeading(face));
        int typoAsc = ascent, typoDesc = -descent, typoGap = gap;
        nint table = CTFontCopyTable(face, 'O' << 24 | 'S' << 16 | '/' << 8 | '2', 0);
        if (table != 0)
        {
            if (Native.CFDataGetLength(table) >= 74)
            {
                var b = Native.CFDataGetBytePtr(table);
                typoAsc = (short)(b[68] << 8 | b[69]); typoDesc = (short)(b[70] << 8 | b[71]); typoGap = (short)(b[72] << 8 | b[73]);
            }
            Native.CFRelease(table);
        }
        return string.Join('|', "found", CTFontGetUnitsPerEm(face), ascent, descent, gap, R(CTFontGetCapHeight(face)), R(CTFontGetXHeight(face)), typoAsc, typoDesc, typoGap);
    }

    private static string MacGlyphs(string family, int weight, int style, string text)
    {
        nint face = MacFace(family, weight, style);
        if (face == 0) throw new InvalidOperationException("JS_FONT_MISSING: " + family);
        var result = new StringBuilder(); var state = new MacPath();
        var handle = GCHandle.Alloc(state);
        try
        {
            char* characters = stackalloc char[2]; ushort* glyphs = stackalloc ushort[2];
            for (int i = 0; i < text.Length; i++)
            {
                int count = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                characters[0] = text[i]; if (count == 2) characters[1] = text[++i];
                glyphs[0] = glyphs[1] = 0;
                CTFontGetGlyphsForCharacters(face, characters, glyphs, count);
                double advance = CTFontGetAdvancesForGlyphs(face, 1, glyphs, 0, 1);
                state.Path.Clear();
                nint path = glyphs[0] == 0 ? 0 : CTFontCreatePathForGlyph(face, glyphs[0], 0);
                if (path != 0) { CGPathApply(path, GCHandle.ToIntPtr(handle), &AddElement); Native.CFRelease(path); }
                if (result.Length > 0) result.Append('\n');
                result.Append(glyphs[0]).Append(' ').Append((long)Math.Round(advance)).Append(' ').Append(state.Path);
            }
        }
        finally { handle.Free(); }
        return result.ToString();
    }

    private sealed class MacPath { internal readonly StringBuilder Path = new(); internal double X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MacPathElement { internal int Type; internal double* Points; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AddElement(nint info, MacPathElement* element)
    {
        var s = (MacPath)GCHandle.FromIntPtr(info).Target!; var b = s.Path; double* p = element->Points;
        void Point(double x, double y) { Num(b, (float)x); Num(b, (float)-y); }
        switch (element->Type)
        {
            case 0: if (b.Length > 0) b.Append(' '); b.Append('M'); Point(p[0], p[1]); (s.X, s.Y) = (p[0], p[1]); break;
            case 1: b.Append(" L"); Point(p[0], p[1]); (s.X, s.Y) = (p[0], p[1]); break;
            case 2: // a quadratic curve as the equal cubic
                b.Append(" C");
                Point(s.X + 2 * (p[0] - s.X) / 3, s.Y + 2 * (p[1] - s.Y) / 3); Point(p[2] + 2 * (p[0] - p[2]) / 3, p[3] + 2 * (p[1] - p[3]) / 3); Point(p[2], p[3]);
                (s.X, s.Y) = (p[2], p[3]); break;
            case 3: b.Append(" C"); Point(p[0], p[1]); Point(p[2], p[3]); Point(p[4], p[5]); (s.X, s.Y) = (p[4], p[5]); break;
            case 4: b.Append(" Z"); break;
        }
    }

    [LibraryImport(Native.CT)] private static partial uint CTFontGetUnitsPerEm(nint font);
    [LibraryImport(Native.CT)] private static partial double CTFontGetAscent(nint font);
    [LibraryImport(Native.CT)] private static partial double CTFontGetDescent(nint font);
    [LibraryImport(Native.CT)] private static partial double CTFontGetLeading(nint font);
    [LibraryImport(Native.CT)] private static partial double CTFontGetCapHeight(nint font);
    [LibraryImport(Native.CT)] private static partial double CTFontGetXHeight(nint font);
    [LibraryImport(Native.CT)] private static partial nint CTFontCreateCopyWithAttributes(nint font, double size, nint matrix, nint attributes);
    [LibraryImport(Native.CT)] private static partial nint CTFontCopyTable(nint font, uint tag, uint options);
    [LibraryImport(Native.CT)] private static partial byte CTFontGetGlyphsForCharacters(nint font, char* characters, ushort* glyphs, nint count);
    [LibraryImport(Native.CT)] private static partial double CTFontGetAdvancesForGlyphs(nint font, uint orientation, ushort* glyphs, nint advances, nint count);
    [LibraryImport(Native.CT)] private static partial nint CTFontCreatePathForGlyph(nint font, ushort glyph, nint matrix);
    [LibraryImport(Native.CG)] private static partial void CGPathApply(nint path, nint info, delegate* unmanaged[Cdecl]<nint, MacPathElement*, void> function);
}
