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
    public static TextAsset Cook(string text, TextCookOptions? options = null)
    {
        options ??= new(); options.Validate();
        if (!TextAsset.ValidString(text, 16_384, true)) throw new TextAssetException("TEXT_STRING");
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("TEXT_COOK_WINDOWS");
        nint factory = 0, collection = 0, format = 0, layout = 0;
        var context = new DrawContext(options.Width, options.Height);
        TextMetrics metrics = default; LineMetrics[] lines = [];
        try
        {
            Guid iid = Factory2Id; Check(CreateFactory(0, &iid, &factory)); Own(factory); context.Factory = factory;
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
            Check(((delegate* unmanaged[Stdcall]<nint, TextMetrics*, int>)Table(layout)[60])(layout, &metrics));
            bool clipped = metrics.Height > options.Height - 2 * options.Padding + .01f
                || metrics.WidthIncludingTrailingWhitespace > options.Width - 2 * options.Padding + .01f;
            if (clipped && !options.AllowClipping) throw new TextAssetException("TEXT_LAYOUT_OVERFLOW");
            uint count = 0; int result = ((delegate* unmanaged[Stdcall]<nint, LineMetrics*, uint, uint*, int>)Table(layout)[59])(layout, null, 0, &count);
            if (result < 0 && result != unchecked((int)0x8007007a)) Check(result);
            if (count > 16_385) throw new TextAssetException("TEXT_LINE_LIMIT");
            lines = new LineMetrics[count];
            fixed (LineMetrics* data = lines) Check(((delegate* unmanaged[Stdcall]<nint, LineMetrics*, uint, uint*, int>)Table(layout)[59])(layout, data, count, &count));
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
                vtable[6] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, nint, float, float, uint, GlyphRun*, nint, nint, int>)&DrawGlyphs;
                vtable[7] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, nint, float, float, nint, nint, int>)&UnsupportedLine;
                vtable[8] = vtable[7];
                vtable[9] = (nint)(delegate* unmanaged[Stdcall]<Renderer*, nint, float, float, nint, int, int, nint, int>)&UnsupportedInline;
                var renderer = new Renderer { Vtable = vtable, Context = GCHandle.ToIntPtr(handle), References = 1 };
                int hr = ((delegate* unmanaged[Stdcall]<nint, nint, Renderer*, float, float, int>)Table(layout)[58])(layout, 0, &renderer, options.Padding, options.Padding);
                if (context.Error is not null) throw context.Error;
                Check(hr);
                if (renderer.References != 1) throw new TextAssetException("TEXT_CALLBACK_REFERENCE_BALANCE");
            }
            finally { handle.Free(); }
            clipped |= context.Clipped;
            if (clipped && !options.AllowClipping) throw new TextAssetException("TEXT_LAYOUT_OVERFLOW");
            var publicLines = lines.Select(l => new TextLineMetrics(checked((int)l.Length), checked((int)l.Trailing), checked((int)l.Newline), l.Height, l.Baseline)).ToArray();
            return new TextAsset(text, options, new(metrics.Width, metrics.WidthIncludingTrailingWhitespace, metrics.Height,
                checked((int)metrics.LineCount), context.Runs, context.Glyphs, clipped), publicLines, context.Alpha, "windows-directwrite2-grayscale-v1");
        }
        finally { Close(layout); Close(format); Close(collection); Close(factory); }
    }
    private sealed class DrawContext(int width, int height)
    {
        internal readonly int Width = width, Height = height;
        internal readonly byte[] Alpha = new byte[checked(width * height)];
        internal nint Factory;
        internal int Runs, Glyphs;
        internal bool Clipped;
        internal Exception? Error;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Renderer { internal nint* Vtable; internal nint Context; internal int References; }
    [StructLayout(LayoutKind.Sequential)] private struct Matrix { internal float M11, M12, M21, M22, Dx, Dy; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct GlyphRun { internal nint FontFace; internal float FontEmSize; internal uint Count; internal nint Indices, Advances, Offsets; internal int Sideways; internal uint BidiLevel; }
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
            byte[] alpha = new byte[checked(width * height)];
            fixed (byte* buffer = alpha) Check(((delegate* unmanaged[Stdcall]<nint, uint, Rect*, byte*, uint, int>)Table(analysis)[4])(analysis, 0, &bounds, buffer, (uint)alpha.Length));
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
