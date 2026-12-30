using System.Runtime.InteropServices;
using System.Security.Cryptography;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Engine.Assets")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Engine.Js")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Engine.Js.Game")]

namespace Engine.Rendering;

/// <summary>Shared Windows WIC RGBA8 decode. The caller bounds the extent before pixel allocation.</summary>
internal static unsafe partial class WindowsRgbaImageDecode
{
    internal static (int Width, int Height, byte[] Rgba, string SourceHash) Decode(ReadOnlySpan<byte> encoded, Func<uint, uint, long> validateExtent)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) return MacCoreGraphics.Decode(encoded.ToArray(), validateExtent);
        byte[] owned = encoded.ToArray(), pixels = [];
        var (width, height) = Decode(owned, validateExtent, bytes => pixels = new byte[bytes]);
        return (width, height, pixels, Convert.ToHexStringLower(SHA256.HashData(owned)));
    }
    /// <summary>Decodes into memory of the caller's choice: <paramref name="allocate"/> gets the byte count once the extent is known.</summary>
    internal static (int Width, int Height) Decode(byte[] owned, Func<uint, uint, long> validateExtent, Func<int, Span<byte>> allocate)
    {
#if ENGINE_ANDROID
        fixed (byte* source = owned)
        {
            int width, height;
            if (android_image(source, owned.Length, &width, &height, null, 0) != 0)
                throw new RenderContractException("IMAGE_ANDROID_EXTENT", "Android could not read the image dimensions.");
            long bytes = validateExtent((uint)width, (uint)height);
            if (bytes != checked((long)width * height * 4)) throw new RenderContractException("IMAGE_ANDROID_SIZE");
            Span<byte> pixels = allocate(checked((int)bytes));
            int decodedWidth, decodedHeight;
            fixed (byte* destination = pixels)
                if (pixels.Length < bytes || android_image(source, owned.Length, &decodedWidth, &decodedHeight, destination, pixels.Length) != 0 ||
                    decodedWidth != width || decodedHeight != height)
                    throw new RenderContractException("IMAGE_ANDROID_DECODE", "Android could not decode this image.");
            return (width, height);
        }
#else
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            return MacCoreGraphics.Decode(owned, validateExtent, bytes => allocate(bytes));
        nint factory = 0, stream = 0, decoder = 0, frame = 0, converter = 0;
        int initialized = CoInitializeEx(0, 0);
        if (initialized < 0 && initialized != unchecked((int)0x80010106)) Hr(initialized);
        var pin = GCHandle.Alloc(owned, GCHandleType.Pinned);
        try
        {
            Guid clsid = new("cacaf262-9370-4615-a13b-9f5539da4c0a"), iid = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
            Hr(CoCreateInstance(&clsid, 0, 1, &iid, &factory));
            Hr(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtable(factory)[14])(factory, &stream));
            {
                byte* data = (byte*)pin.AddrOfPinnedObject();
                Hr(((delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)Vtable(stream)[16])(stream, data, (uint)owned.Length));
                // WICDecodeMetadataCacheOnDemand (0): only the pixels are read here. With CacheOnLoad (1) WIC parses every metadata
                // block first and refuses a JPEG whose Photoshop APP13 resource has an odd size without its pad byte
                // (E_INVALIDARG), a file browsers show (J16c: Poly Haven coast_sand_rocks_02).
                Hr(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, uint, nint*, int>)Vtable(factory)[4])(factory, stream, null, 0, &decoder));
                uint frames = 0;
                Hr(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Vtable(decoder)[12])(decoder, &frames));
                if (frames != 1) throw new RenderContractException("IMAGE_FRAMES", "A texture is a single image.");
                Hr(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Vtable(decoder)[13])(decoder, 0, &frame));
                uint width = 0, height = 0;
                Hr(((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Vtable(frame)[3])(frame, &width, &height));
                long pixelBytes = validateExtent(width, height);
                Hr(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtable(factory)[10])(factory, &converter));
                Guid rgbaFormat = new("f5c7ad2d-6a8d-43dd-a7a8-a29935261ae9");
                Hr(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, uint, nint, double, uint, int>)Vtable(converter)[8])
                    (converter, frame, &rgbaFormat, 0, 0, 0, 0));
                var pixels = allocate(checked((int)pixelBytes));
                fixed (byte* destination = pixels)
                    Hr(((delegate* unmanaged[Stdcall]<nint, void*, uint, uint, byte*, int>)Vtable(converter)[7])
                        (converter, null, width * 4, (uint)pixels.Length, destination));
                return ((int)width, (int)height);
            }
        }
        finally
        {
            Release(converter); Release(frame); Release(decoder); Release(stream); Release(factory);
            pin.Free();
            if (initialized >= 0) CoUninitialize();
        }
#endif
    }
    private static nint* Vtable(nint value) => *(nint**)value;
    private static void Release(nint value) { if (value != 0) _ = ((delegate* unmanaged[Stdcall]<nint, uint>)Vtable(value)[2])(value); }
#if ENGINE_ANDROID
    [DllImport("__Internal")] private static extern int android_image(byte* data, int size, int* width, int* height, byte* rgba, int capacity);
#endif
    private static void Hr(int result) { if (result < 0) throw new RenderContractException("IMAGE_DECODE", "WIC HRESULT 0x" + result.ToString("X8")); }
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint apartment);
    [LibraryImport("ole32.dll")] private static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* value);
}
