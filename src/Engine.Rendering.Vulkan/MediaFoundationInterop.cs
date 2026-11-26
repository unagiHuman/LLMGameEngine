using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// Use the Windows SDK ABI directly so the decoder works with static NativeAOT COM calls.
internal static unsafe partial class MediaFoundationInterop
{
    private const uint AllStreams = 0xfffffffe, VideoStream = 0xfffffffc, MediaSource = 0xffffffff;
    private static readonly Guid VideoProcessing = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid Video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid Rgb32 = new("00000016-0000-0010-8000-00aa00389b71");
    private static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid DisplayAperture = new("d7388766-18fe-48c6-a177-ee894867c8c4");
    private static readonly Guid GeometricAperture = new("66758743-7e5f-400d-980a-aa8596c85696");
    private static readonly Guid Duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

    internal readonly record struct FrameLayout(int Width, int Height, int X, int Y, int SurfaceHeight, int Stride);

    [StructLayout(LayoutKind.Sequential)]
    private struct VideoArea
    {
        public ushort FractionX;
        public short X;
        public ushort FractionY;
        public short Y;
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public long Value;
    }

    [LibraryImport("ole32.dll")]
    internal static partial int CoInitializeEx(nint reserved, uint flags);
    [LibraryImport("ole32.dll")]
    internal static partial void CoUninitialize();
    [LibraryImport("ole32.dll")]
    private static partial int PropVariantClear(ref PropertyValue value);
    [LibraryImport("mfplat.dll")]
    internal static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")]
    internal static partial int MFShutdown();
    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateAttributes(out nint attributes, uint size);
    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateMediaType(out nint mediaType);
    [LibraryImport("mfplat.dll")]
    private static partial int MFGetStrideForBitmapInfoHeader(uint format, uint width, out int stride);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MFCreateSourceReaderFromURL(string filename, nint attributes, out nint reader);

    private static nint Slot(nint handle, int index) => (*(nint**)handle)[index];
    internal static void Release(nint handle)
    {
        if (handle != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(handle, 2))(handle);
    }

    internal static void Check(int result, string operation)
    {
        if (result < 0) throw new RenderContractException("VIDEO_MEDIA_FOUNDATION", $"{operation}: HRESULT 0x{result:X8}");
    }

    internal static nint OpenRgb32(string filename)
    {
        nint attributes = 0, mediaType = 0, reader = 0;
        try
        {
            Check(MFCreateAttributes(out attributes, 1), "MFCreateAttributes");
            var setUint32 = (delegate* unmanaged[Stdcall]<nint, in Guid, uint, int>)Slot(attributes, 21); // IMFAttributes
            Check(setUint32(attributes, VideoProcessing, 1), "EnableVideoProcessing");
            Check(MFCreateSourceReaderFromURL(filename, attributes, out reader), "MFCreateSourceReaderFromURL");
            var select = (delegate* unmanaged[Stdcall]<nint, uint, int, int>)Slot(reader, 4); // IMFSourceReader::SetStreamSelection
            Check(select(reader, AllStreams, 0), "DeselectStreams");
            Check(select(reader, VideoStream, 1), "SelectVideo");
            Check(MFCreateMediaType(out mediaType), "MFCreateMediaType");
            var setGuid = (delegate* unmanaged[Stdcall]<nint, in Guid, in Guid, int>)Slot(mediaType, 24); // IMFAttributes
            Check(setGuid(mediaType, MajorType, Video), "SetMajorType");
            Check(setGuid(mediaType, Subtype, Rgb32), "SetRgb32");
            var setMedia = (delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)Slot(reader, 7); // IMFSourceReader::SetCurrentMediaType
            Check(setMedia(reader, VideoStream, 0, mediaType), "SetCurrentMediaType");
            return reader;
        }
        catch { Release(reader); throw; }
        finally { Release(mediaType); Release(attributes); }
    }

    internal static FrameLayout GetFrameLayout(nint reader)
    {
        nint type = 0;
        try
        {
            var getMedia = (delegate* unmanaged[Stdcall]<nint, uint, out nint, int>)Slot(reader, 6); // IMFSourceReader::GetCurrentMediaType
            Check(getMedia(reader, VideoStream, out type), "GetCurrentMediaType");
            var getGuid = (delegate* unmanaged[Stdcall]<nint, in Guid, out Guid, int>)Slot(type, 10); // IMFAttributes::GetGUID
            Check(getGuid(type, Subtype, out Guid subtype), "GetVideoSubtype");
            if (subtype != Rgb32) throw new RenderContractException("VIDEO_FORMAT_CHANGED");
            var getSize = (delegate* unmanaged[Stdcall]<nint, in Guid, out ulong, int>)Slot(type, 8); // IMFAttributes::GetUINT64
            Check(getSize(type, FrameSize, out ulong size), "GetFrameSize");
            uint w = (uint)(size >> 32), h = (uint)size;
            if (w == 0 || h == 0 || w > int.MaxValue / 4 || h > int.MaxValue)
                throw new RenderContractException("VIDEO_FRAME_SIZE");
            var getStride = (delegate* unmanaged[Stdcall]<nint, in Guid, out uint, int>)Slot(type, 7); // IMFAttributes::GetUINT32
            int result = getStride(type, DefaultStride, out uint rawStride);
            int stride = unchecked((int)rawStride);
            if (result < 0) Check(MFGetStrideForBitmapInfoHeader(22, w, out stride), "GetRgb32Stride");
            if (Math.Abs((long)stride) < w * 4L) throw new RenderContractException("VIDEO_FRAME_STRIDE");
            // Decoders may allocate coded surfaces larger than the display aperture, e.g. 1088 rows for 1080p.
            var getBlob = (delegate* unmanaged[Stdcall]<nint, in Guid, out VideoArea, uint, out uint, int>)Slot(type, 15);
            if (getBlob(type, DisplayAperture, out var area, (uint)sizeof(VideoArea), out uint areaBytes) < 0 &&
                getBlob(type, GeometricAperture, out area, (uint)sizeof(VideoArea), out areaBytes) < 0)
                return new((int)w, (int)h, 0, 0, (int)h, stride);
            if (areaBytes != sizeof(VideoArea) || area.FractionX != 0 || area.FractionY != 0 ||
                area.X < 0 || area.Y < 0 || area.Width <= 0 || area.Height <= 0 ||
                (long)area.X + area.Width > w || (long)area.Y + area.Height > h)
                throw new RenderContractException("VIDEO_FRAME_APERTURE");
            return new(area.Width, area.Height, area.X, area.Y, (int)h, stride);
        }
        finally { Release(type); }
    }

    internal static long GetDuration(nint reader)
    {
        PropertyValue value = default;
        try
        {
            var get = (delegate* unmanaged[Stdcall]<nint, uint, in Guid, ref PropertyValue, int>)Slot(reader, 12);
            Check(get(reader, MediaSource, Duration, ref value), "GetPresentationDuration");
            if (value.Type != 21 || value.Value <= 0) throw new RenderContractException("VIDEO_DURATION");
            return value.Value;
        }
        finally { PropVariantClear(ref value); }
    }

    internal static void Seek(nint reader, long target)
    {
        var seek = (delegate* unmanaged[Stdcall]<nint, in Guid, in PropertyValue, int>)Slot(reader, 8);
        var value = new PropertyValue { Type = 20, Value = target }; // VT_I8 in 100 ns units
        Check(seek(reader, Guid.Empty, value), "SetCurrentPosition");
    }

    internal static uint ReadSample(nint reader, out long timestamp, out nint sample)
    {
        var read = (delegate* unmanaged[Stdcall]<nint, uint, uint, nint, out uint, out long, out nint, int>)Slot(reader, 9);
        Check(read(reader, VideoStream, 0, 0, out uint flags, out timestamp, out sample), "ReadSample");
        return flags;
    }

    internal static void CopyPixels(nint sample, FrameLayout layout, Span<byte> rgba)
    {
        nint buffer = 0;
        try
        {
            var contiguous = (delegate* unmanaged[Stdcall]<nint, out nint, int>)Slot(sample, 41); // IMFSample::ConvertToContiguousBuffer
            Check(contiguous(sample, out buffer), "ConvertToContiguousBuffer");
            var @lock = (delegate* unmanaged[Stdcall]<nint, out byte*, nint, out uint, int>)Slot(buffer, 3); // IMFMediaBuffer::Lock
            Check(@lock(buffer, out byte* data, 0, out uint length), "LockVideoBuffer");
            try
            {
                var (width, height, xOffset, yOffset, surfaceHeight, stride) = layout;
                long rowPitch = Math.Abs((long)stride);
                int memoryRow = stride < 0 ? surfaceHeight - yOffset - 1 : yOffset;
                int lastMemoryRow = stride < 0 ? memoryRow : memoryRow + height - 1;
                if (data is null || lastMemoryRow * rowPitch + (xOffset + width) * 4L > length)
                    throw new RenderContractException("VIDEO_FRAME_BYTES");
                var firstRow = data + rowPitch * memoryRow + xOffset * 4L;
                for (int y = 0; y < height; y++)
                {
                    var source = new ReadOnlySpan<byte>(firstRow + (long)y * stride, width * 4);
                    var destination = rgba.Slice(y * width * 4, width * 4);
                    for (int x = 0; x < source.Length; x += 4)
                    {
                        destination[x] = source[x + 2];
                        destination[x + 1] = source[x + 1];
                        destination[x + 2] = source[x];
                        destination[x + 3] = 255;
                    }
                }
            }
            finally
            {
                var unlock = (delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4);
                _ = unlock(buffer);
            }
        }
        finally { Release(buffer); }
    }
}
