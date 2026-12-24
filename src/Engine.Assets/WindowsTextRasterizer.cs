using Engine.Rendering;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine.Assets;

public sealed record TextNativeObservation(long Acquired, long Released, long Live);

/// <summary>DirectWrite paragraph shaping and grayscale glyph coverage. Windows 8.1+ cooker, not a runtime font dependency.
/// System font versions/fallback affect the cooked bytes. Color glyphs are intentionally rasterized as monochrome outlines.</summary>
public static unsafe partial class WindowsTextRasterizer
{
    private static readonly Guid Factory2Id = new("0439fc60-ca44-4994-8dee-3a9af7b732ec");
    private static readonly Guid UnknownId = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid RendererId = new("ef8a8135-5cc6-45fe-8825-c5a0724eb819");
    private static readonly Guid PixelId = new("eaf3a2da-ecf4-4d24-b644-b34f6842024b");
    private static long acquired, released;
    public static TextNativeObservation NativeObservation()
    { long a = Interlocked.Read(ref acquired), r = Interlocked.Read(ref released); return new(a, r, a - r); }
    /// <summary>Shape and rasterize text. Overflow is an error unless AllowClipping is explicitly true.
    /// Choose Measure / Fit first, Wrap=true, or explicit AllowClipping=true; the default never silently clips.</summary>
    public static TextAsset Cook(string text, TextCookOptions? options = null) => Layout(text, options, false).Asset!;

    /// <summary>Measure the same DirectWrite layout as Cook without rasterizing or allocating a coverage texture.
    /// Width / Height include Padding; wrapping uses the provided Width. Required dimensions include glyph overhang.</summary>
    public static TextMeasurement Measure(string text, TextCookOptions? options = null) => Layout(text, options, true).Measurement;

    /// <summary>Explicitly choose the largest font size that fits the given canvas, down to minimumFontSize.
    /// Returns options for Cook; does not silently enable clipping or change the canvas / wrapping policy.</summary>
    public static TextCookOptions Fit(string text, TextCookOptions options, float minimumFontSize = 1)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        if (!float.IsFinite(minimumFontSize) || minimumFontSize < 1 || minimumFontSize > options.FontSize)
            throw new TextAssetException("TEXT_OPTIONS",
                $"minimumFontSize={minimumFontSize}; allowed=1..FontSize={options.FontSize}. Pass a finite minimum font size in this range to Fit.");
        if (Measure(text, options).Fits) return options;
        var smallest = options with { FontSize = minimumFontSize };
        var minimum = Measure(text, smallest);
        if (!minimum.Fits) throw Overflow(smallest, minimum, "minimumFontSize cannot fit");
        float low = minimumFontSize, high = options.FontSize;
        for (int i = 0; i < 16; i++)
        {
            float mid = (low + high) / 2;
            if (Measure(text, options with { FontSize = mid }).Fits) low = mid; else high = mid;
        }
        return options with { FontSize = low };
    }
    private static TextAssetException Overflow(TextCookOptions options, TextMeasurement measurement, string reason) =>
        new("TEXT_LAYOUT_OVERFLOW", $"Width={options.Width}, Height={options.Height}, Padding={options.Padding}, FontSize={options.FontSize}, Wrap={options.Wrap}; requiredWidth={measurement.RequiredWidth}, requiredHeight={measurement.RequiredHeight}; glyphOverhang=({measurement.LeftOverhang},{measurement.TopOverhang},{measurement.RightOverhang},{measurement.BottomOverhang}); {reason}. Choose Measure/Fit, Wrap=true, or explicit AllowClipping=true.");

    private static (TextAsset? Asset, TextMeasurement Measurement) Layout(string text, TextCookOptions? options, bool measureOnly)
    {
        options ??= new(); options.Validate();
        if (text is null) throw new TextAssetException("TEXT_STRING");
        return LayoutCore(text, text, options, measureOnly, null);
    }

    private static (TextAsset? Asset, TextMeasurement Measurement) LayoutCore(ReadOnlySpan<char> text, string? original,
        TextCookOptions options, bool measureOnly, DrawContext? live, float[]? advances = null)
    {
        if (!TextAsset.ValidString(text, 16_384, true)) throw new TextAssetException("TEXT_STRING");
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) return LayoutMac(text, original, options, measureOnly, live);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("TEXT_COOK_WINDOWS");
        nint factory = 0, collection = 0, format = 0, layout = 0;
        TextMetrics metrics = default; LineMetrics[] lines = [];
        try
        {
            Guid iid = Factory2Id; Check(CreateFactory(0, &iid, &factory)); Own(factory);
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int, int>)Table(factory)[3])(factory, &collection, 0)); Own(collection);
            uint index = 0; int exists = 0;
            fixed (char* family = options.FontFamily)
            {
                Check(((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)Table(collection)[5])(collection, family, &index, &exists));
                if (exists == 0) throw new TextAssetException("TEXT_FONT_FAMILY_NOT_FOUND");
                fixed (char* locale = options.Locale)
                    Check(((delegate* unmanaged[Stdcall]<nint, char*, nint, uint, uint, uint, float, char*, nint*, int>)Table(factory)[15])(
                        factory, family, collection, (uint)options.Weight, (uint)options.Style, 5, options.FontSize, locale, &format));
            }
            Own(format);
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Table(format)[3])(format, (uint)options.Alignment));
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Table(format)[5])(format, options.Wrap ? 0u : 1u));
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Table(format)[6])(format, (uint)options.Direction));
            fixed (char* content = text)
                Check(((delegate* unmanaged[Stdcall]<nint, char*, uint, nint, float, float, nint*, int>)Table(factory)[18])(
                    factory, content, (uint)text.Length, format, options.Width - 2 * options.Padding, options.Height - 2 * options.Padding, &layout));
            Own(layout);
            if (options.CharacterSpacing != 0) SetSpacing(layout, options.CharacterSpacing, text.Length);
            if (advances is not null) { ReadAdvances(layout, text, advances); return default; }
            Check(((delegate* unmanaged[Stdcall]<nint, TextMetrics*, int>)Table(layout)[60])(layout, &metrics));
            bool clipped = metrics.Height > options.Height - 2 * options.Padding + .01f
                || metrics.WidthIncludingTrailingWhitespace > options.Width - 2 * options.Padding + .01f;
            TextOverhang overhang = default;
            Check(((delegate* unmanaged[Stdcall]<nint, TextOverhang*, int>)Table(layout)[61])(layout, &overhang));
            float extraLeft = MathF.Max(0, overhang.Left - options.Padding), extraRight = MathF.Max(0, overhang.Right - options.Padding);
            float extraTop = MathF.Max(0, overhang.Top - options.Padding), extraBottom = MathF.Max(0, overhang.Bottom - options.Padding);
            int requiredWidth = checked((int)MathF.Ceiling(MathF.Max(metrics.WidthIncludingTrailingWhitespace, metrics.LayoutWidth + overhang.Left + overhang.Right) + 2 * options.Padding));
            int requiredHeight = checked((int)MathF.Ceiling(MathF.Max(metrics.Height, metrics.LayoutHeight + overhang.Top + overhang.Bottom) + 2 * options.Padding));
            bool fits = !clipped && requiredWidth <= options.Width && requiredHeight <= options.Height &&
                extraLeft == 0 && extraRight == 0 && extraTop == 0 && extraBottom == 0;
            if (live is not null && fits)
            {
                Array.Clear(live.Alpha);
                live.Factory = factory;
                live.Runs = live.Glyphs = 0;
                live.Error = null;
                live.Clipped = false;
                DrawLayout(layout, live, options.Padding, options.Padding, &DrawGlyphs);
                if (!live.Clipped) return default;
            }
            var measurement = new TextMeasurement(requiredWidth, requiredHeight, options.Width, options.Height, checked((int)metrics.LineCount),
                fits)
                { LeftOverhang=overhang.Left, TopOverhang=overhang.Top, RightOverhang=overhang.Right, BottomOverhang=overhang.Bottom };
            if (measureOnly) return (null, measurement);
            if (clipped && !options.AllowClipping) throw Overflow(options, measurement, "layout exceeds canvas");
            var context = new DrawContext(options.Width, options.Height) { Factory = factory };
            uint count = 0; int result = ((delegate* unmanaged[Stdcall]<nint, LineMetrics*, uint, uint*, int>)Table(layout)[59])(layout, null, 0, &count);
            if (result < 0 && result != unchecked((int)0x8007007a)) Check(result);
            if (count > 16_385) throw new TextAssetException("TEXT_LINE_LIMIT");
            lines = new LineMetrics[count];
            fixed (LineMetrics* data = lines) Check(((delegate* unmanaged[Stdcall]<nint, LineMetrics*, uint, uint*, int>)Table(layout)[59])(layout, data, count, &count));
            DrawLayout(layout, context, options.Padding, options.Padding, &DrawGlyphs);
            clipped |= context.Clipped;
            if (clipped && !options.AllowClipping) throw Overflow(options, measurement, "glyph coverage exceeds canvas");
            var publicLines = lines.Select(l => new TextLineMetrics(checked((int)l.Length), checked((int)l.Trailing), checked((int)l.Newline), l.Height, l.Baseline)).ToArray();
            return (new TextAsset(original!, options, new(metrics.Width, metrics.WidthIncludingTrailingWhitespace, metrics.Height,
                checked((int)metrics.LineCount), context.Runs, context.Glyphs, clipped), publicLines, context.Alpha, "windows-directwrite2-grayscale-v1"), measurement);
        }
        finally { Close(layout); Close(format); Close(collection); Close(factory); }
    }

    /// <summary>Single-owner DirectWrite surface for a synchronous window HUD. Submit the returned
    /// layer before the next update. Do not retain, compose or queue it as a snapshot.</summary>
    public sealed class WindowHud
    {
        private readonly TextCookOptions options;
        private readonly DrawContext context;
        private readonly UiLayer layer;
        private readonly char[] previous = new char[16384];
        private int length = -1;

        public WindowHud(int width, int height, TextCookOptions options)
        {
            options.Validate();
            this.options = options;
            context = new(options.Width, options.Height) { Scratch = new byte[checked(options.Width * options.Height)] };
            var texture = new Texture2DAsset(options.Width, options.Height, new byte[checked(context.Alpha.Length * 4)],
                TextureColorSpace.Data, TextureFilter.Linear);
            layer = new UiLayer(width, height, [new(texture, new(16, 16, options.Width, options.Height),
                new(0, 0, 1, 1), System.Numerics.Vector4.One)]) { LiveCoverage = context.Alpha };
        }

        /// <summary>Returns null when the host needs its normal smaller-font fit and overflow diagnostics.</summary>
        public UiLayer? Update(ReadOnlySpan<char> text)
        {
            if (length == text.Length && text.SequenceEqual(previous.AsSpan(0, length))) return layer;
            length = -1;
            if (LayoutCore(text, null, options, true, context).Measurement is not null) return null;
            text.CopyTo(previous);
            length = text.Length;
            layer.CoverageRevision++;
            return layer;
        }
    }

    /// <summary>The right edge of each UTF-16 unit of a line, from DirectWrite's clusters; null where they are not read (macOS).</summary>
    internal static float[]? Advances(string text, TextCookOptions options)
    {
        if (!OperatingSystem.IsWindows()) return null;
        options.Validate(); var edges = new float[text.Length]; LayoutCore(text, text, options, true, null, edges); return edges;
    }
    // IDWriteTextLayout.GetClusterMetrics.
    private static void ReadAdvances(nint layout, ReadOnlySpan<char> text, float[] edges)
    {
        var clusters = new ClusterMetrics[text.Length]; uint count = 0;
        fixed (ClusterMetrics* p = clusters) Check(((delegate* unmanaged[Stdcall]<nint, ClusterMetrics*, uint, uint*, int>)Table(layout)[62])(layout, p, (uint)clusters.Length, &count));
        float x = 0; int at = 0;
        for (int i = 0; i < count; i++)
        {
            int n = clusters[i].Length; bool shape = n > 1; for (int k = 0; k < n && shape; k++) shape = char.IsAsciiLetter(text[at + k]);
            for (int k = 0; k < n && at + k < edges.Length; k++) edges[at + k] = x + (shape ? clusters[i].Width * (k + 1) / n : clusters[i].Width);
            x += clusters[i].Width; at += n;
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct ClusterMetrics { public float Width; public ushort Length, Flags; }

    // IDWriteTextLayout1.SetCharacterSpacing(leading, trailing, minimum advance, range).
    private static void SetSpacing(nint layout, float trailing, int length)
    {
        Guid iid = new("9064d822-80a7-465c-a986-df65f78b8feb"); nint layout1 = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Table(layout)[0])(layout, &iid, &layout1)); Own(layout1);
        try { Check(((delegate* unmanaged[Stdcall]<nint, float, float, float, ulong, int>)Table(layout1)[69])(layout1, 0, trailing, 0, (ulong)(uint)length << 32)); }
        finally { Close(layout1); }
    }

    private static void DrawLayout(nint layout, LayoutDrawContext context, float x, float y,
        delegate* unmanaged[Stdcall]<Renderer*, nint, float, float, uint, GlyphRun*, nint, nint, int> glyphCallback)
    {
        var handle = GCHandle.Alloc(context);
        try
        {
            nint* vtable = stackalloc nint[10];
            vtable[0] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, Guid*, nint*, int>)&Query;
            vtable[1] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, uint>)&AddRef;
            vtable[2] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, uint>)&ReleaseRenderer;
            vtable[3] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, nint, int*, int>)&Snapping;
            vtable[4] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, nint, Matrix*, int>)&Transform;
            vtable[5] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, nint, float*, int>)&Pixels;
            vtable[6] = (nint)glyphCallback;
            vtable[7] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, nint, float, float, nint, nint, int>)&UnsupportedLine;
            vtable[8] = vtable[7];
            vtable[9] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, nint, float, float, nint, int, int, nint, int>)&UnsupportedInline;
            var renderer = new Renderer { Vtable = vtable, Context = GCHandle.ToIntPtr(handle), References = 1 };
            int result = ((delegate* unmanaged[Stdcall]<nint, nint, Renderer*, float, float, int>)Table(layout)[58])(layout, 0, &renderer, x, y);
            if (context.Error is not null) throw context.Error;
            Check(result);
            if (renderer.References != 1) throw new TextAssetException("TEXT_CALLBACK_REFERENCE_BALANCE");
        }
        finally { handle.Free(); }
    }

    private abstract class LayoutDrawContext { internal Exception? Error; }
    private sealed class DrawContext(int width, int height) : LayoutDrawContext
    {
        internal readonly int Width = width, Height = height;
        internal readonly byte[] Alpha = new byte[checked(width * height)];
        internal byte[]? Scratch;
        internal nint Factory;
        internal int Runs, Glyphs;
        internal bool Clipped;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Renderer { internal nint* Vtable; internal nint Context; internal int References; }
    [StructLayout(LayoutKind.Sequential)] private struct Matrix { internal float M11, M12, M21, M22, Dx, Dy; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct GlyphRun { internal nint FontFace; internal float FontEmSize; internal uint Count; internal nint Indices, Advances, Offsets; internal int Sideways; internal uint BidiLevel; }
    [StructLayout(LayoutKind.Sequential)] private struct TextOverhang { internal float Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct TextMetrics { internal float Left, Top, Width, WidthIncludingTrailingWhitespace, Height, LayoutWidth, LayoutHeight; internal uint BidiDepth, LineCount; }
    [StructLayout(LayoutKind.Sequential)] private struct LineMetrics { internal uint Length, Trailing, Newline; internal float Height, Baseline; internal int Trimmed; }
    private static nint* Table(nint value) => *(nint**)value;
    private static void Check(int result) { if (result < 0) throw new TextAssetException("TEXT_NATIVE_" + unchecked((uint)result).ToString("x8")); }
    private static void Own(nint value) { if (value == 0) throw new TextAssetException("TEXT_NATIVE_NULL"); Interlocked.Increment(ref acquired); }
    private static void Close(nint value)
    { if (value == 0) return; ((delegate* unmanaged[Stdcall]<nint, uint>)Table(value)[2])(value); Interlocked.Increment(ref released); }
    [LibraryImport("dwrite.dll", EntryPoint = "DWriteCreateFactory")] private static partial int CreateFactory(uint type, Guid* iid, nint* factory);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Query(Renderer* self, Guid* iid, nint* output)
    { if (output == null || iid == null) return unchecked((int)0x80004003); *output = 0; if (*iid != UnknownId && *iid != RendererId && *iid != PixelId) return unchecked((int)0x80004002); Interlocked.Increment(ref self->References); *output = (nint)self; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static uint AddRef(Renderer* self) => (uint)Interlocked.Increment(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static uint ReleaseRenderer(Renderer* self) => (uint)Interlocked.Decrement(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Snapping(Renderer* self, nint context, int* disabled) { *disabled = 1; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Transform(Renderer* self, nint context, Matrix* matrix) { *matrix = new Matrix { M11 = 1, M22 = 1 }; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int Pixels(Renderer* self, nint context, float* value) { *value = 1; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int UnsupportedLine(Renderer* self, nint context, float x, float y, nint line, nint effect) => unchecked((int)0x80004001);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static int UnsupportedInline(Renderer* self, nint context, float x, float y, nint item, int sideways, int rtl, nint effect) => unchecked((int)0x80004001);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DrawGlyphs(Renderer* self, nint drawingContext, float x, float y, uint measuring, GlyphRun* run, nint description, nint effect)
    {
        var context = (DrawContext)GCHandle.FromIntPtr(self->Context).Target!;
        nint analysis = 0;
        try
        {
            if (run == null || run->Count > 65_536 || !float.IsFinite(x) || !float.IsFinite(y)) throw new TextAssetException("TEXT_GLYPH_RUN");
            GlyphRun own; if (effect != 0) { own = *run; own.FontFace = effect; run = &own; } // a page's own font (WindowsTextRasterizer.Web.cs)
            context.Runs++; context.Glyphs = checked(context.Glyphs + (int)run->Count);
            // Factory2 supports grayscale AA directly. DWRITE_TEXTURE_ALIASED_1x1 carries its 8-bit coverage.
            Check(((delegate* unmanaged[Stdcall]<nint, GlyphRun*, Matrix*, uint, uint, uint, uint, float, float, nint*, int>)Table(context.Factory)[30])(
                context.Factory, run, null, 5, measuring, 0, 1, x, y, &analysis)); Own(analysis);
            Rect bounds = default;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, Rect*, int>)Table(analysis)[3])(analysis, 0, &bounds));
            context.Clipped |= bounds.Left < 0 || bounds.Top < 0 || bounds.Right > context.Width || bounds.Bottom > context.Height;
            bounds.Left = Math.Clamp(bounds.Left, 0, context.Width); bounds.Right = Math.Clamp(bounds.Right, 0, context.Width);
            bounds.Top = Math.Clamp(bounds.Top, 0, context.Height); bounds.Bottom = Math.Clamp(bounds.Bottom, 0, context.Height);
            int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
            if (width <= 0 || height <= 0) return 0;
            byte[] alpha = context.Scratch ?? new byte[checked(width * height)];
            fixed (byte* buffer = alpha) Check(((delegate* unmanaged[Stdcall]<nint, uint, Rect*, byte*, uint, int>)Table(analysis)[4])(analysis, 0, &bounds, buffer, (uint)(width * height)));
            for (int row = 0; row < height; row++) for (int column = 0; column < width; column++)
            {
                int destination = (row + bounds.Top) * context.Width + column + bounds.Left, a = alpha[row * width + column], old = context.Alpha[destination];
                context.Alpha[destination] = (byte)(a + (old * (255 - a) + 127) / 255);
            }
            return 0;
        }
        catch (Exception error) { context.Error ??= error; return unchecked((int)0x80004005); }
        finally { Close(analysis); }
    }
}
