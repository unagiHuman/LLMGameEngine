using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Engine.Js;

/// <summary>J9b: the OS fonts for Canvas 2D text (js/canvas2d.js). DirectWrite finds a family by name in the system font
/// collection (as the engine UI does), and gives the font's metrics and each glyph's advance and outline in design units.
/// The page fills or strokes the outlines with its own Canvas 2D rasterizer. One thread (the page's); faces are kept.</summary>
internal static unsafe partial class JsFontOutlines
{
    private static readonly Dictionary<string, nint> faces = [];
    private static nint factory, collection;

    /// <summary>"found|unitsPerEm|ascent|descent|lineGap|capHeight|xHeight|typoAscender|typoDescender|typoLineGap" or "missing".
    /// weight 1..1000 (CSS), style 0 normal, 1 oblique, 2 italic.</summary>
    public static string Font(string family, int weight, int style)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) return MacFont(family, weight, style);
        nint face = Face(family, weight, style);
        if (face == 0) return "missing";
        FontMetrics m;
        ((delegate* unmanaged[Stdcall]<nint, FontMetrics*, void>)Table(face)[8])(face, &m);
        // OS/2 typographic metrics (Chrome's textBaseline top / middle / bottom use them, normalized to the em).
        int typoAsc = m.Ascent, typoDesc = -m.Descent, typoGap = m.LineGap;
        void* data; uint size; nint context; int exists;
        uint tag = 'O' | 'S' << 8 | '/' << 16 | (uint)'2' << 24;
        if (((delegate* unmanaged[Stdcall]<nint, uint, void**, uint*, nint*, int*, int>)Table(face)[12])(face, tag, &data, &size, &context, &exists) >= 0 && exists != 0)
        {
            if (size >= 74)
            {
                var b = (byte*)data;
                typoAsc = (short)(b[68] << 8 | b[69]); typoDesc = (short)(b[70] << 8 | b[71]); typoGap = (short)(b[72] << 8 | b[73]);
            }
            ((delegate* unmanaged[Stdcall]<nint, nint, void>)Table(face)[13])(face, context);
        }
        return string.Join('|', "found", m.UnitsPerEm, m.Ascent, m.Descent, m.LineGap, m.CapHeight, m.XHeight, typoAsc, typoDesc, typoGap);
    }

    /// <summary>For each code point of <paramref name="text"/>: "glyphIndex advance path" joined by '\n'. The path is SVG-like
    /// (M x y, L x y, C x1 y1 x2 y2 x y, Z) in design units, y down from the baseline. Glyph index 0: the font lacks it.</summary>
    public static string Glyphs(string family, int weight, int style, string text)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) return MacGlyphs(family, weight, style, text);
        nint face = Face(family, weight, style);
        if (face == 0) throw new InvalidOperationException("JS_FONT_MISSING: " + family);
        nint wide = family.StartsWith('\u0001') ? Engine.Rendering.WebFonts.CanvasFace(family, true) : face; // a simulated bold is no wider, as in Chrome
        FontMetrics m;
        ((delegate* unmanaged[Stdcall]<nint, FontMetrics*, void>)Table(face)[8])(face, &m);
        var result = new StringBuilder();
        var sink = new SinkState();
        var handle = GCHandle.Alloc(sink);
        try
        {
            nint* vtable = stackalloc nint[10];
            vtable[0] = (nint)(delegate* unmanaged[Stdcall]<Sink*, Guid*, nint*, int>)&Query;
            vtable[1] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint>)&AddRef;
            vtable[2] = (nint)(delegate* unmanaged[Stdcall]<Sink*, uint>)&Release;
            vtable[3] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int, void>)&SetFillMode;
            vtable[4] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int, void>)&SetSegmentFlags;
            vtable[5] = (nint)(delegate* unmanaged[Stdcall]<Sink*, Point, int, void>)&BeginFigure;
            vtable[6] = (nint)(delegate* unmanaged[Stdcall]<Sink*, Point*, uint, void>)&AddLines;
            vtable[7] = (nint)(delegate* unmanaged[Stdcall]<Sink*, Point*, uint, void>)&AddBeziers;
            vtable[8] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int, void>)&EndFigure;
            vtable[9] = (nint)(delegate* unmanaged[Stdcall]<Sink*, int>)&CloseSink;
            var native = new Sink { Vtable = vtable, State = GCHandle.ToIntPtr(handle), References = 1 };
            for (int i = 0; i < text.Length; i++)
            {
                uint cp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? (uint)char.ConvertToUtf32(text[i], text[++i]) : text[i];
                ushort glyph = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, uint*, uint, ushort*, int>)Table(face)[11])(face, &cp, 1, &glyph));
                GlyphMetrics gm;
                Check(((delegate* unmanaged[Stdcall]<nint, ushort*, uint, GlyphMetrics*, int, int>)Table(wide)[10])(wide, &glyph, 1, &gm, 0));
                sink.Path.Clear();
                float advance = 0; GlyphOffset offset = default;
                if (glyph != 0)
                    Check(((delegate* unmanaged[Stdcall]<nint, float, ushort*, float*, GlyphOffset*, uint, int, int, Sink*, int>)Table(face)[14])(
                        face, m.UnitsPerEm, &glyph, &advance, &offset, 1, 0, 0, &native));
                if (result.Length > 0) result.Append('\n');
                result.Append(glyph).Append(' ').Append(gm.AdvanceWidth).Append(' ').Append(sink.Path);
            }
            if (native.References != 1) throw new InvalidOperationException("JS_FONT_SINK_REFERENCES");
        }
        finally { handle.Free(); }
        return result.ToString();
    }

    private static nint Face(string family, int weight, int style)
    {
        if (family.StartsWith('\u0001')) return Engine.Rendering.WebFonts.CanvasFace(family); // a font of the page's own
        string key = family.ToLowerInvariant() + "|" + weight.ToString(CultureInfo.InvariantCulture) + "|" + style.ToString(CultureInfo.InvariantCulture);
        if (faces.TryGetValue(key, out var cached)) return cached;
        if (factory == 0)
        {
            Guid iid = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48"); // IDWriteFactory
            nint f; Check(CreateFactory(0, &iid, &f)); factory = f;
            nint c; Check(((delegate* unmanaged[Stdcall]<nint, nint*, int, int>)Table(factory)[3])(factory, &c, 0)); collection = c;
        }
        nint face = 0;
        uint index = 0; int exists = 0;
        fixed (char* name = family)
            Check(((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)Table(collection)[5])(collection, name, &index, &exists));
        if (exists != 0)
        {
            nint fam = 0, font = 0;
            try
            {
                Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Table(collection)[4])(collection, index, &fam));
                Check(((delegate* unmanaged[Stdcall]<nint, int, int, int, nint*, int>)Table(fam)[7])(fam, Math.Clamp(weight, 1, 999), 5, Math.Clamp(style, 0, 2), &font));
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(font)[13])(font, &face));
            }
            finally { Close(font); Close(fam); }
        }
        faces[key] = face;
        return face;
    }

    private sealed class SinkState { internal readonly StringBuilder Path = new(); }
    [StructLayout(LayoutKind.Sequential)] private struct Sink { internal nint* Vtable; internal nint State; internal int References; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { internal float X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct GlyphOffset { internal float Advance, Ascender; }
    [StructLayout(LayoutKind.Sequential)] private struct FontMetrics { internal ushort UnitsPerEm, Ascent, Descent; internal short LineGap; internal ushort CapHeight, XHeight; internal short UnderlinePosition; internal ushort UnderlineThickness; internal short StrikethroughPosition; internal ushort StrikethroughThickness; }
    [StructLayout(LayoutKind.Sequential)] private struct GlyphMetrics { internal int LeftSideBearing; internal uint AdvanceWidth; internal int RightSideBearing, TopSideBearing; internal uint AdvanceHeight; internal int BottomSideBearing, VerticalOriginY; }

    private static StringBuilder Path(Sink* self) => ((SinkState)GCHandle.FromIntPtr(self->State).Target!).Path;
    private static void Num(StringBuilder b, float v) => b.Append(' ').Append(MathF.Round(v, 3).ToString("R", CultureInfo.InvariantCulture));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Query(Sink* self, Guid* iid, nint* output)
    { if (output == null) return unchecked((int)0x80004003); Interlocked.Increment(ref self->References); *output = (nint)self; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static uint AddRef(Sink* self) => (uint)Interlocked.Increment(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static uint Release(Sink* self) => (uint)Interlocked.Decrement(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static void SetFillMode(Sink* self, int mode) { }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static void SetSegmentFlags(Sink* self, int flags) { }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static void BeginFigure(Sink* self, Point p, int begin)
    { var b = Path(self); if (b.Length > 0) b.Append(' '); b.Append('M'); Num(b, p.X); Num(b, p.Y); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static void AddLines(Sink* self, Point* p, uint count)
    { var b = Path(self); for (uint i = 0; i < count; i++) { b.Append(" L"); Num(b, p[i].X); Num(b, p[i].Y); } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static void AddBeziers(Sink* self, Point* p, uint count)
    { var b = Path(self); for (uint i = 0; i < count * 3; i += 3) { b.Append(" C"); for (uint k = 0; k < 3; k++) { Num(b, p[i + k].X); Num(b, p[i + k].Y); } } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static void EndFigure(Sink* self, int end) => Path(self).Append(" Z");
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int CloseSink(Sink* self) => 0;

    private static nint* Table(nint value) => *(nint**)value;
    private static void Check(int hr) { if (hr < 0) throw new InvalidOperationException("JS_FONT_DIRECTWRITE_" + unchecked((uint)hr).ToString("x8", CultureInfo.InvariantCulture)); }
    private static void Close(nint value) { if (value != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Table(value)[2])(value); }
    [LibraryImport("dwrite.dll", EntryPoint = "DWriteCreateFactory")] private static partial int CreateFactory(uint type, Guid* iid, nint* factory);
}
