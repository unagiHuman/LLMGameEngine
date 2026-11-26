using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Windows WIC cook adapter. Raw COM calls avoid reflection/RCW state; every interface is released in the call.</summary>
public sealed unsafe partial class WindowsImageDecoder : IAssetImageDecoder
{
    public static WindowsImageDecoder Instance { get; } = new();
    public ImageAsset Decode(ReadOnlySpan<byte> encoded) => Decode(encoded, null);
    public ImageAsset Decode(ReadOnlySpan<byte> encoded, RenderBudgetPolicy? deviceBudget)
    {
        if (!OperatingSystem.IsWindows()) throw new AssetImportException("IMAGE_DECODER_PLATFORM", "$", "Supply a PNG/JPEG decoder or cook images before distribution.");
        if (encoded.Length is < 8 or > AssetInput.MaximumSourceBytes) throw new AssetImportException("IMAGE_SOURCE_BUDGET", "$");
        byte[] owned = encoded.ToArray(); nint factory = 0, stream = 0, decoder = 0, frame = 0, converter = 0;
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
                Hr(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, uint, nint*, int>)Vtable(factory)[4])(factory, stream, null, 1, &decoder));
                uint frames = 0;
                Hr(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Vtable(decoder)[12])(decoder, &frames));
                if (frames != 1) throw new AssetImportException("IMAGE_FRAMES", "$", "A texture is a single image.");
                Hr(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Vtable(decoder)[13])(decoder, 0, &frame));
                uint width = 0, height = 0;
                Hr(((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Vtable(frame)[3])(frame, &width, &height));
                long pixelBytes = ImageAsset.ValidateExtent(width, height, deviceBudget);
                Hr(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtable(factory)[10])(factory, &converter));
                Guid rgbaFormat = new("f5c7ad2d-6a8d-43dd-a7a8-a29935261ae9");
                Hr(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, uint, nint, double, uint, int>)Vtable(converter)[8])
                    (converter, frame, &rgbaFormat, 0, 0, 0, 0));
                byte[] pixels = new byte[checked((int)pixelBytes)];
                fixed (byte* destination = pixels)
                    Hr(((delegate* unmanaged[Stdcall]<nint, void*, uint, uint, byte*, int>)Vtable(converter)[7])
                        (converter, null, width * 4, (uint)pixels.Length, destination));
                return new((int)width, (int)height, pixels, AssetInput.Hash(owned), deviceBudget);
            }
        }
        finally
        {
            Release(converter); Release(frame); Release(decoder); Release(stream); Release(factory);
            pin.Free();
            if (initialized >= 0) CoUninitialize();
        }
    }
    private static nint* Vtable(nint value) => *(nint**)value;
    private static void Release(nint value) { if (value != 0) _ = ((delegate* unmanaged[Stdcall]<nint, uint>)Vtable(value)[2])(value); }
    private static void Hr(int result) { if (result < 0) throw new AssetImportException("IMAGE_DECODE", "$", "WIC HRESULT 0x" + result.ToString("X8")); }
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint apartment);
    [LibraryImport("ole32.dll")] private static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* value);
}
