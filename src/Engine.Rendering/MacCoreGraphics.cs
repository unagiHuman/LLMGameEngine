using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>macOS and iOS image decode (ImageIO) and font lookup (CoreText), shared by the asset cooker and the JS host.</summary>
internal static unsafe partial class MacCoreGraphics
{
    internal const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    internal const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    internal const string CT = "/System/Library/Frameworks/CoreText.framework/CoreText";
    private const string ImageIO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    private const string Accelerate = "/System/Library/Frameworks/Accelerate.framework/Accelerate";

    [StructLayout(LayoutKind.Sequential)] private struct VImageBuffer { internal byte* Data; internal nuint Height, Width, RowBytes; }
    [StructLayout(LayoutKind.Sequential)]
    private struct VImageFormat { internal uint BitsPerComponent, BitsPerPixel; internal nint ColorSpace; internal uint BitmapInfo, Version; internal nint Decode; internal uint RenderingIntent; }

    /// <summary>RGBA8, not premultiplied, top row first, in the file's own colour values (no colour management), like the
    /// WIC decode of Windows. The caller bounds the extent before pixel allocation.</summary>
    internal static (int Width, int Height, byte[] Rgba, string SourceHash) Decode(byte[] encoded, Func<uint, uint, long> validateExtent)
    {
        byte[] rgba = [];
        var (width, height) = Decode(encoded, validateExtent, bytes => rgba = new byte[bytes]);
        return (width, height, rgba, Convert.ToHexStringLower(SHA256.HashData(encoded)));
    }
    /// <summary>The memory for the pixels of a decoded image, whose size in bytes is given. Called once.</summary>
    internal delegate Span<byte> PixelMemory(int bytes);
    /// <summary>The same pixels, written into the caller's memory.</summary>
    internal static (int Width, int Height) Decode(byte[] encoded, Func<uint, uint, long> validateExtent, PixelMemory memory)
    {
        nint data = 0, source = 0, image = 0;
        VImageBuffer buffer = default;
        try
        {
            fixed (byte* bytes = encoded) data = CFDataCreate(0, bytes, encoded.Length);
            source = CGImageSourceCreateWithData(data, 0);
            if (source == 0) throw Failed("not an image");
            nint frames = CGImageSourceGetCount(source);
            if (frames == 0) throw Failed("not an image");
            if (frames != 1) throw new RenderContractException("IMAGE_FRAMES", "A texture is a single image.");
            image = CGImageSourceCreateImageAtIndex(source, 0, 0);
            int status = CGImageSourceGetStatusAtIndex(source, 0);
            if (image == 0 || status != 0) throw Failed("ImageIO status " + status);
            uint width = checked((uint)CGImageGetWidth(image)), height = checked((uint)CGImageGetHeight(image));
            var pixels = memory(checked((int)validateExtent(width, height)));
            // Convert only the layout: the destination keeps the image's own colour space.
            nint space = CGImageGetColorSpace(image);
            if (space != 0 && CGColorSpaceGetModel(space) == 5 /* indexed */) space = CGColorSpaceGetBaseColorSpace(space);
            int model = space == 0 ? -1 : CGColorSpaceGetModel(space);
            bool gray = model == 0;
            nint owned = 0;
            if (!gray && model != 1) space = owned = CGColorSpaceCreateDeviceRGB(); // CMYK, Lab...: converted
            try
            {
                var format = new VImageFormat { BitsPerComponent = 8, BitsPerPixel = gray ? 16u : 32u, ColorSpace = space, BitmapInfo = 3 /* alpha last */ };
                nint result = vImageBuffer_InitWithCGImage(&buffer, &format, null, image, 0);
                if (result != 0) throw Failed("vImage " + result);
            }
            finally { if (owned != 0) CFRelease(owned); }
            for (int y = 0; y < height; y++)
            {
                byte* row = buffer.Data + (nuint)y * buffer.RowBytes;
                var target = pixels.Slice(checked((int)(y * width * 4)), (int)width * 4);
                if (!gray) { new ReadOnlySpan<byte>(row, target.Length).CopyTo(target); continue; }
                for (int x = 0; x < width; x++)
                { target[4 * x] = target[4 * x + 1] = target[4 * x + 2] = row[2 * x]; target[4 * x + 3] = row[2 * x + 1]; }
            }
            return ((int)width, (int)height);
        }
        finally
        {
            NativeMemory.Free(buffer.Data);
            if (image != 0) CFRelease(image);
            if (source != 0) CFRelease(source);
            if (data != 0) CFRelease(data);
        }
    }
    private static RenderContractException Failed(string detail) => new("IMAGE_DECODE", "ImageIO: " + detail);

    /// <summary>The installed face of <paramref name="family"/> nearest to a CSS weight and slant, or 0. The caller releases it.</summary>
    internal static nint CreateFont(string family, int weight, bool italic, double size)
    {
        nint name = Text(family), familyKey = Constant(CT, "kCTFontFamilyNameAttribute"), attributes = 0, set = 0, wanted = 0, found = 0;
        try
        {
            attributes = Dictionary((familyKey, name));
            set = CFSetCreate(0, &familyKey, 1, Address(CF, "kCFTypeSetCallBacks"));
            wanted = CTFontDescriptorCreateWithAttributes(attributes);
            found = CTFontDescriptorCreateMatchingFontDescriptors(wanted, set);
            if (found == 0) return 0;
            nint best = 0; double bestScore = double.MaxValue, target = CoreTextWeight(weight);
            for (nint i = 0, n = CFArrayGetCount(found); i < n; i++)
            {
                nint face = CFArrayGetValueAtIndex(found, i), traits = CTFontDescriptorCopyAttribute(face, Constant(CT, "kCTFontTraitsAttribute"));
                double w = 0; long symbolic = 0;
                if (traits != 0)
                {
                    nint value = CFDictionaryGetValue(traits, Constant(CT, "kCTFontWeightTrait")); if (value != 0) CFNumberGetValue(value, 13, &w);
                    value = CFDictionaryGetValue(traits, Constant(CT, "kCTFontSymbolicTrait")); if (value != 0) CFNumberGetValue(value, 4, &symbolic);
                    CFRelease(traits);
                }
                double score = Math.Abs(w - target) + ((symbolic & 1) != 0 != italic ? 10 : 0) + ((symbolic & 0x60) != 0 ? 5 : 0);
                if (score < bestScore) { bestScore = score; best = face; }
            }
            return best == 0 ? 0 : CTFontCreateWithFontDescriptor(best, size, 0);
        }
        finally
        {
            if (found != 0) CFRelease(found);
            if (wanted != 0) CFRelease(wanted);
            if (set != 0) CFRelease(set);
            if (attributes != 0) CFRelease(attributes);
            CFRelease(name);
        }
    }
    // CoreText's normalized weights of the CSS steps 100..900.
    private static double CoreTextWeight(int weight)
    {
        ReadOnlySpan<double> steps = [-0.8, -0.6, -0.4, 0, 0.23, 0.3, 0.4, 0.56, 0.62];
        double at = Math.Clamp(weight, 100, 900) / 100.0 - 1; int low = Math.Min((int)at, 7);
        return steps[low] + (steps[low + 1] - steps[low]) * (at - low);
    }

    internal static nint Text(ReadOnlySpan<char> text) { fixed (char* p = text) return CFStringCreateWithCharacters(0, p, text.Length); }
    internal static nint Address(string library, string symbol) => NativeLibrary.GetExport(NativeLibrary.Load(library), symbol);
    internal static nint Constant(string library, string symbol) => *(nint*)Address(library, symbol);
    internal static nint Dictionary(params ReadOnlySpan<(nint Key, nint Value)> entries)
    {
        nint* keys = stackalloc nint[entries.Length], values = stackalloc nint[entries.Length];
        for (int i = 0; i < entries.Length; i++) (keys[i], values[i]) = entries[i];
        return CFDictionaryCreate(0, keys, values, entries.Length, Address(CF, "kCFTypeDictionaryKeyCallBacks"), Address(CF, "kCFTypeDictionaryValueCallBacks"));
    }

    [LibraryImport(CF)] internal static partial void CFRelease(nint value);
    [LibraryImport(CF)] private static partial nint CFDataCreate(nint allocator, byte* bytes, nint length);
    [LibraryImport(CF)] internal static partial byte* CFDataGetBytePtr(nint data);
    [LibraryImport(CF)] internal static partial nint CFDataGetLength(nint data);
    [LibraryImport(CF)] private static partial nint CFStringCreateWithCharacters(nint allocator, char* characters, nint length);
    [LibraryImport(CF)] private static partial nint CFDictionaryCreate(nint allocator, nint* keys, nint* values, nint count, nint keyCallbacks, nint valueCallbacks);
    [LibraryImport(CF)] private static partial nint CFDictionaryGetValue(nint dictionary, nint key);
    [LibraryImport(CF)] private static partial nint CFSetCreate(nint allocator, nint* values, nint count, nint callbacks);
    [LibraryImport(CF)] internal static partial nint CFArrayGetCount(nint array);
    [LibraryImport(CF)] private static partial nint CFArrayGetValueAtIndex(nint array, nint index);
    [LibraryImport(CF)] internal static partial nint CFNumberCreate(nint allocator, nint type, void* value);
    [LibraryImport(CF)] private static partial byte CFNumberGetValue(nint number, nint type, void* value);
    [LibraryImport(CT)] private static partial nint CTFontDescriptorCreateWithAttributes(nint attributes);
    [LibraryImport(CT)] private static partial nint CTFontDescriptorCreateMatchingFontDescriptors(nint descriptor, nint mandatory);
    [LibraryImport(CT)] private static partial nint CTFontDescriptorCopyAttribute(nint descriptor, nint attribute);
    [LibraryImport(CT)] private static partial nint CTFontCreateWithFontDescriptor(nint descriptor, double size, nint matrix);
    [LibraryImport(CG)] private static partial nint CGImageGetWidth(nint image);
    [LibraryImport(CG)] private static partial nint CGImageGetHeight(nint image);
    [LibraryImport(CG)] private static partial nint CGImageGetColorSpace(nint image);
    [LibraryImport(CG)] private static partial int CGColorSpaceGetModel(nint space);
    [LibraryImport(CG)] private static partial nint CGColorSpaceGetBaseColorSpace(nint space);
    [LibraryImport(CG)] private static partial nint CGColorSpaceCreateDeviceRGB();
    [LibraryImport(ImageIO)] private static partial nint CGImageSourceCreateWithData(nint data, nint options);
    [LibraryImport(ImageIO)] private static partial nint CGImageSourceGetCount(nint source);
    [LibraryImport(ImageIO)] private static partial nint CGImageSourceCreateImageAtIndex(nint source, nint index, nint options);
    [LibraryImport(ImageIO)] private static partial int CGImageSourceGetStatusAtIndex(nint source, nint index);
    [LibraryImport(Accelerate)] private static partial nint vImageBuffer_InitWithCGImage(VImageBuffer* buffer, VImageFormat* format, double* background, nint image, uint flags);
}
