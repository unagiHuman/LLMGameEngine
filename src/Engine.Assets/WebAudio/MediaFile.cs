using System.Buffers.Binary;
#nullable disable
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Engine.Assets.WebAudio;

/// <summary>One stream (pictures or sound) of a media file through Windows Media Foundation, read on one thread. Pictures come as NV12 and are
/// made RGBA here, by the matrix and range the file names (where it names none, as Chrome: BT.601 below 720 lines, else BT.709).</summary>
internal sealed unsafe partial class MediaFile : IDisposable
{
    private const uint AllStreams = 0xfffffffe, Video = 0xfffffffc, Audio = 0xfffffffd, Source = 0xffffffff;
    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        VideoMajor = new("73646976-0000-0010-8000-00aa00389b71"), AudioMajor = new("73647561-0000-0010-8000-00aa00389b71"),
        Nv12 = new("3231564e-0000-0010-8000-00aa00389b71"), Float = new("00000003-0000-0010-8000-00aa00389b71"),
        FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
        DisplayAperture = new("d7388766-18fe-48c6-a177-ee894867c8c4"), GeometricAperture = new("66758743-7e5f-400d-980a-aa8596c85696"),
        Matrix = new("3e23d450-2c75-4d25-a00e-b91670d12327"), Range = new("c21b8ee5-b956-4071-8daf-325edf5cab11"), Rotation = new("c380465d-2271-428c-9b83-ecea3b4a85c1"),
        DurationKey = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a"), Processing = new("0f81da2c-b537-4672-a8b2-a681b17307a3"),
        ChannelsKey = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), RateKey = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba"),
        ByteStreamAttributes = new("2cd2d921-c447-44a7-a13c-4adabfc247e3"), ContentType = new("fc358289-3cb6-460c-a424-b6681260375a");

    private readonly bool pictures;
    private readonly string path, mime; private readonly byte[] bytes;
    private nint reader, stream, byteStream, sample;
    private int codedWidth, codedHeight, stride, x0, y0, shownWidth, shownHeight, rotation; private uint matrix, range; private (uint Matrix, uint Range)? named;
    private byte[] turned;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Channels { get; private set; }
    public double SampleRate { get; private set; }
    /// <summary>Seconds; infinite when the file does not say.</summary>
    public double Duration { get; private set; } = double.PositiveInfinity;
    private double listed = double.PositiveInfinity;
    public bool Ended { get; private set; }
    /// <summary>The time of the sample held, in seconds.</summary>
    public double Time { get; private set; }

    private MediaFile(string path, byte[] bytes, string mime, bool pictures) { this.path = path; this.bytes = bytes; this.mime = mime; this.pictures = pictures; }

    /// <summary>The stream of a file (path) or of its bytes, or null when the file has no such stream. The thread must have COM (<see cref="Enter"/>).</summary>
    public static MediaFile Open(string path, byte[] bytes, string mime, bool pictures)
    {
        for (int processing = 0; ; processing++)
        {
            var f = new MediaFile(path, bytes, mime, pictures);
            try { if (f.OpenReader(processing != 0)) return f; f.Dispose(); return null; }
            catch (MediaException) when (pictures && processing == 0) { f.Dispose(); } // a decoder without NV12 (10 bits, RGB): Media Foundation converts
            catch { f.Dispose(); throw; }
        }
    }

    public static int Enter()
    {
        int init = CoInitializeEx(0, 0); Check(MFStartup(0x00020070, 1), "MFStartup"); return init;
    }
    public static void Leave(int init) { _ = MFShutdown(); if (init >= 0) CoUninitialize(); }

    private uint Stream => pictures ? Video : Audio;

    private bool OpenReader(bool processing)
    {
        nint attributes = 0, type = 0;
        try
        {
            Check(MFCreateAttributes(out attributes, 1), "MFCreateAttributes");
            if (processing) Check(((delegate* unmanaged[Stdcall]<nint, in Guid, uint, int>)Slot(attributes, 21))(attributes, Processing, 1), "video processing");
            if (path != null) Check(MFCreateSourceReaderFromURL(path, attributes, out reader), "open");
            else
            {
                fixed (byte* p = bytes) stream = SHCreateMemStream(p, (uint)bytes.Length);
                Check(MFCreateMFByteStreamOnStream(stream, out byteStream), "open bytes");
                nint own = 0;
                if (!string.IsNullOrEmpty(mime) && ((delegate* unmanaged[Stdcall]<nint, in Guid, out nint, int>)Slot(byteStream, 0))(byteStream, ByteStreamAttributes, out own) >= 0)
                { fixed (char* m = mime) ((delegate* unmanaged[Stdcall]<nint, in Guid, char*, int>)Slot(own, 25))(own, ContentType, m); Release(own); }
                Check(MFCreateSourceReaderFromByteStream(byteStream, attributes, out reader), "open bytes (" + mime + ")");
            }
            var select = (delegate* unmanaged[Stdcall]<nint, uint, int, int>)Slot(reader, 4);
            Check(select(reader, AllStreams, 0), "select streams");
            if (select(reader, Stream, 1) < 0) return false; // MF_E_INVALIDSTREAMNUMBER
            Check(MFCreateMediaType(out type), "MFCreateMediaType");
            var set = (delegate* unmanaged[Stdcall]<nint, in Guid, in Guid, int>)Slot(type, 24);
            Check(set(type, MajorType, pictures ? VideoMajor : AudioMajor), "type"); Check(set(type, Subtype, pictures ? Nv12 : Float), "type");
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)Slot(reader, 7))(reader, Stream, 0, type), pictures ? "no decoder for the pictures" : "no decoder for the sound");
            ReadFormat();
            Property value = default;
            if (((delegate* unmanaged[Stdcall]<nint, uint, in Guid, ref Property, int>)Slot(reader, 12))(reader, Source, DurationKey, ref value) >= 0)
            { if (value.Type == 21 && value.Value > 0) Duration = listed = value.Value / 1e7; _ = PropVariantClear(ref value); }
            try { using Stream f = bytes != null ? new MemoryStream(bytes, false) : File.OpenRead(path); double end = Fragments(f); if (end > 0) Duration = end; }
            catch (Exception e) when (e is IOException or ArgumentOutOfRangeException or OverflowException) { } // the reader itself says what is wrong with the file
            return true;
        }
        finally { Release(type); Release(attributes); }
    }

    private void ReadFormat()
    {
        Check(((delegate* unmanaged[Stdcall]<nint, uint, out nint, int>)Slot(reader, 6))(reader, Stream, out nint type), "format");
        try
        {
            uint Number(in Guid key) => ((delegate* unmanaged[Stdcall]<nint, in Guid, out uint, int>)Slot(type, 7))(type, key, out uint v) < 0 ? 0 : v;
            if (!pictures)
            {
                Channels = (int)Number(ChannelsKey); SampleRate = Number(RateKey);
                if (Channels == 0 || SampleRate == 0) throw new MediaException("the sound has no channels or rate");
                return;
            }
            Check(((delegate* unmanaged[Stdcall]<nint, in Guid, out ulong, int>)Slot(type, 8))(type, FrameSize, out ulong size), "frame size");
            codedWidth = (int)(size >> 32); codedHeight = (int)(uint)size; stride = (int)Number(DefaultStride); if (stride <= 0) stride = codedWidth;
            matrix = Number(Matrix); range = Number(Range); if (matrix == 0 && range == 0) (matrix, range) = named ??= WebmColour(); rotation = (int)Number(Rotation);
            x0 = y0 = 0; shownWidth = codedWidth; shownHeight = codedHeight; Area a = default;
            var blob = (delegate* unmanaged[Stdcall]<nint, in Guid, Area*, uint, out uint, int>)Slot(type, 15);
            if (blob(type, DisplayAperture, &a, (uint)sizeof(Area), out uint n) >= 0 || blob(type, GeometricAperture, &a, (uint)sizeof(Area), out n) >= 0)
                if (n == sizeof(Area) && a.X >= 0 && a.Y >= 0 && a.Width > 0 && a.Height > 0 && a.X + a.Width <= codedWidth && a.Y + a.Height <= codedHeight)
                { x0 = a.X; y0 = a.Y; shownWidth = a.Width; shownHeight = a.Height; }
            bool side = rotation is 90 or 270; if (rotation != 0) turned = new byte[shownWidth * shownHeight * 4]; Width = side ? shownHeight : shownWidth; Height = side ? shownWidth : shownHeight;
            if (codedWidth < 1 || codedHeight < 1 || (long)Width * Height > 1 << 26) throw new MediaException($"a picture of {codedWidth}x{codedHeight}");
        }
        finally { Release(type); }
    }

    // Media Foundation leaves out what a WebM file says of its colours: Segment, Tracks, TrackEntry, Video, Colour, then the matrix and the range.
    private (uint, uint) WebmColour()
    {
        Span<byte> head = new byte[65536];
        if (bytes != null) { head = head[..Math.Min(bytes.Length, head.Length)]; bytes.AsSpan(0, head.Length).CopyTo(head); } else { using var f = File.OpenRead(path); head = head[..f.ReadAtLeast(head, head.Length, false)]; }
        if (!head.StartsWith((ReadOnlySpan<byte>)[0x1a, 0x45, 0xdf, 0xa3])) return default;
        uint m = 0, r = 0;
        void Walk(ReadOnlySpan<byte> b)
        {
            for (int at = 0; at < b.Length;)
            {
                int n = System.Numerics.BitOperations.LeadingZeroCount((uint)b[at]) - 23; if (n > 4 || at + n >= b.Length) return;
                uint id = 0; for (int i = 0; i < n; i++) id = id << 8 | b[at++];
                n = System.Numerics.BitOperations.LeadingZeroCount((uint)b[at]) - 23; if (n > 8 || at + n > b.Length) return;
                long size = b[at++] & (0xff >> n), all = (1L << 7 * n) - 1; for (int i = 1; i < n; i++) size = size << 8 | b[at++];
                var body = b[at..(size == all || size > b.Length - at ? b.Length : at + (int)size)];
                if (id is 0x18538067 or 0x1654AE6B or 0xAE or 0xE0 or 0x55B0) Walk(body);
                else if (body.Length > 0 && id == 0x55B1) m = body[^1]; else if (body.Length > 0 && id == 0x55B9) r = body[^1];
                else if (id == 0x1F43B675) return; // the pictures begin
                at += body.Length;
            }
        }
        Walk(head); return (m switch { 1 => 1u, 5 or 6 => 2u, 7 => 3u, 9 or 10 => 4u, _ => 0u }, r == 2 ? 1u : 2u);
    }

    // Media Foundation's length of an MP4 file written in fragments (moof) can leave out the last ones: the end of the last sample of any track, from the
    // boxes' headers; 0 for other files.
    private static double Fragments(Stream f)
    {
        var tracks = new Dictionary<uint, (uint Scale, uint Step, long End)>(); uint id = 0; long length = f.Length; uint step = 0; double last = 0; bool any = false; var head = new byte[16];
        for (long at = 0; at + 8 <= length;)
        {
            f.Position = at; int n = f.ReadAtLeast(head, 16, false); long size = BinaryPrimitives.ReadUInt32BigEndian(head), skip = 8; uint kind = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(4));
            if (at == 0 && kind != 0x66747970) return 0; // ftyp
            if (size == 1) { if (n < 16) break; size = BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8)); skip = 16; } else if (size == 0) size = length - at;
            if (size < skip || size > length - at) break;
            if (kind is 0x6d6f6f76 or 0x6d6f6f66 && size <= 1 << 26) { any |= kind == 0x6d6f6f66; var box = new byte[size - skip]; f.Position = at + skip; f.ReadExactly(box); Walk(box); } // moov, moof
            at += size;
        }
        if (any) foreach (var t in tracks.Values) if (t.Scale > 0) last = Math.Max(last, (double)t.End / t.Scale);
        return last;

        void Walk(ReadOnlySpan<byte> b)
        {
            while (b.Length >= 8)
            {
                uint size = BinaryPrimitives.ReadUInt32BigEndian(b); if (size < 8 || size > b.Length) return;
                var d = b[8..(int)size]; uint U(ReadOnlySpan<byte> d, int i) => BinaryPrimitives.ReadUInt32BigEndian(d[i..]);
                switch (U(b, 4))
                {
                    case 0x7472616b or 0x6d646961 or 0x6d766578 or 0x74726166: Walk(d); break; // trak, mdia, mvex, traf
                    case 0x746b6864: id = U(d, d[0] == 1 ? 20 : 12); tracks.TryAdd(id, default); break; // tkhd
                    case 0x6d646864: tracks[id] = tracks.GetValueOrDefault(id) with { Scale = U(d, d[0] == 1 ? 20 : 12) }; break; // mdhd
                    case 0x74726578: { uint of = U(d, 4); tracks[of] = tracks.GetValueOrDefault(of) with { Step = U(d, 12) }; break; } // trex
                    case 0x74666864: { uint flags = U(d, 0); id = U(d, 4); int i = 8 + ((flags & 1) != 0 ? 8 : 0) + ((flags & 2) != 0 ? 4 : 0); step = (flags & 8) != 0 ? U(d, i) : tracks.GetValueOrDefault(id).Step; break; } // tfhd
                    case 0x74666474: tracks[id] = tracks.GetValueOrDefault(id) with { End = d[0] == 1 ? BinaryPrimitives.ReadInt64BigEndian(d[4..]) : U(d, 4) }; break; // tfdt
                    case 0x7472756e: // trun
                    {
                        uint flags = U(d, 0), count = U(d, 4); long sum = (long)count * step; int i = 8 + ((flags & 1) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 4 : 0), wide = 4 * System.Numerics.BitOperations.PopCount(flags & 0xf00);
                        if ((flags & 0x100) != 0) { sum = 0; for (uint k = 0; k < count; k++, i += wide) sum += U(d, i); }
                        var t = tracks.GetValueOrDefault(id); tracks[id] = t with { End = t.End + sum }; break;
                    }
                }
                b = b[(int)size..];
            }
        }
    }

    /// <summary>To the last place to start from at or before the time: the caller reads on to it. Never past the length Media Foundation knows, from where
    /// it does not come back although the file goes on (fragments).</summary>
    public void Seek(double seconds)
    {
        Drop(); Ended = false;
        var value = new Property { Type = 20, Value = (long)(Math.Max(0, Math.Min(seconds, listed - 0.05)) * 1e7) };
        Check(((delegate* unmanaged[Stdcall]<nint, in Guid, in Property, int>)Slot(reader, 8))(reader, Guid.Empty, value), "seek");
    }

    /// <summary>Holds the next sample; false at the end of the stream.</summary>
    public bool Next()
    {
        Drop();
        while (!Ended)
        {
            Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, nint, out uint, out long, out nint, int>)Slot(reader, 9))(reader, Stream, 0, 0, out uint flags, out long time, out sample), "read");
            if ((flags & 1) != 0) throw new MediaException("read: the stream is broken");
            if ((flags & 0x20) != 0) ReadFormat();
            Ended = (flags & 2) != 0; Time = time / 1e7;
            if (sample != 0) return true;
        }
        return false;
    }

    /// <summary>Takes the sample held out of the file (a picture a little ahead), to look at the next one first.</summary>
    public (nint Sample, double Time) Take() { var s = sample; sample = 0; return (s, Time); }
    public void Hold((nint Sample, double Time) s) { Drop(); sample = s.Sample; Time = s.Time; }
    public static void Free((nint Sample, double Time) s) => Release(s.Sample);

    private delegate void WithData(nint data, int length);
    private void Locked(WithData use)
    {
        Check(((delegate* unmanaged[Stdcall]<nint, out nint, int>)Slot(sample, 41))(sample, out nint buffer), "sample");
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, out nint, nint, out uint, int>)Slot(buffer, 3))(buffer, out nint data, 0, out uint length), "sample data");
            try { use(data, (int)length); } finally { ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer); }
        }
        finally { Release(buffer); }
    }

    /// <summary>The sound held: interleaved, into a buffer that grows; the count of floats.</summary>
    public int Sound(ref float[] to)
    {
        float[] into = to; int n = 0;
        Locked((data, length) => { n = length / 4; if (into.Length < n) into = new float[n]; new ReadOnlySpan<float>((void*)data, n).CopyTo(into); });
        to = into; return n;
    }

    /// <summary>The picture held as RGBA8, top row first.</summary>
    public void Picture(byte[] rgba) => Locked((data, length) =>
    {
        if ((long)stride * codedHeight * 3 / 2 > length) throw new MediaException($"a picture of {length} bytes");
        byte* y = (byte*)data + y0 * stride + x0, uv = (byte*)data + (long)stride * codedHeight + y0 / 2 * stride + x0 / 2 * 2;
        byte[] to = rotation == 0 ? rgba : turned; int w = shownWidth, h = shownHeight;
        var (kr, kb) = matrix switch { 1 => (0.2126, 0.0722), 2 => (0.299, 0.114), 3 => (0.212, 0.087), 4 or 5 => (0.2627, 0.0593), _ => codedHeight < 720 ? (0.299, 0.114) : (0.2126, 0.0722) };
        int parts = h >= 480 ? 4 : 1;
        if (parts == 1) Rows(y, uv, to, w, h, 0, h, kr, kb, range == 1);
        else Parallel.For(0, parts, k => Rows(y, uv, to, w, h, h * k / parts, h * (k + 1) / parts, kr, kb, range == 1));
        if (rotation != 0) Turn(to, rgba, w, h, rotation);
    });

    // Chroma stands left between two columns' luma and in the middle of two rows; it is spread linearly.
    private void Rows(byte* y, byte* uv, byte[] to, int w, int h, int from, int end, double kr, double kb, bool full)
    {
        double kg = 1 - kr - kb, ys = full ? 1 : 255.0 / 219, cs = full ? 1 : 255.0 / 224; const double One = 65536;
        int cy = (int)Math.Round(ys * One), yo = full ? 0 : 16, rv = (int)Math.Round(2 * (1 - kr) * cs * One / 8), bu = (int)Math.Round(2 * (1 - kb) * cs * One / 8),
            gu = (int)Math.Round(2 * (1 - kb) * kb / kg * cs * One / 8), gv = (int)Math.Round(2 * (1 - kr) * kr / kg * cs * One / 8), cw = (w + 1) / 2, ch = (h + 1) / 2;
        int[] us = new int[w + 8], vs = new int[w + 8];
        fixed (byte* o = to) fixed (int* u = us, v = vs)
        for (int row = from; row < end; row++)
        {
            int c = row >> 1, other = Math.Clamp((row & 1) == 0 ? c - 1 : c + 1, 0, ch - 1); byte* near = uv + (long)c * stride, far = uv + (long)other * stride, line = y + (long)row * stride;
            int pu = 3 * near[0] + far[0], pv = 3 * near[1] + far[1];
            for (int k = 0; k < cw; k++)
            {
                int n = Math.Min(k + 1, cw - 1) * 2, nu = 3 * near[n] + far[n], nv = 3 * near[n + 1] + far[n + 1];
                u[2 * k] = 2 * pu - 1024; v[2 * k] = 2 * pv - 1024; u[2 * k + 1] = pu + nu - 1024; v[2 * k + 1] = pv + nv - 1024; pu = nu; pv = nv;
            }
            uint* p = (uint*)(o + (long)row * w * 4); int x = 0;
            if (Vector256.IsHardwareAccelerated)
            {
                Vector256<int> vy = Vector256.Create(cy), vo = Vector256.Create(yo), half = Vector256.Create(32768), max = Vector256.Create(255), alpha = Vector256.Create(unchecked((int)0xff000000)),
                    vrv = Vector256.Create(rv), vbu = Vector256.Create(bu), vgu = Vector256.Create(gu), vgv = Vector256.Create(gv), none = Vector256<int>.Zero;
                for (; x + 8 <= w; x += 8)
                {
                    var l = Vector256.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(ulong*)(line + x)).AsByte()).ToVector256Unsafe()).AsInt32();
                    l = (l - vo) * vy + half; var a = Vector256.Load(u + x); var b = Vector256.Load(v + x);
                    var red = Vector256.Min(max, Vector256.Max(none, (l + b * vrv) >> 16)); var green = Vector256.Min(max, Vector256.Max(none, (l - a * vgu - b * vgv) >> 16)); var blue = Vector256.Min(max, Vector256.Max(none, (l + a * vbu) >> 16));
                    (red | green << 8 | blue << 16 | alpha).AsUInt32().Store(p + x);
                }
            }
            for (; x < w; x++)
            {
                int l = (line[x] - yo) * cy + 32768;
                p[x] = (uint)Math.Clamp((l + v[x] * rv) >> 16, 0, 255) | (uint)Math.Clamp((l - u[x] * gu - v[x] * gv) >> 16, 0, 255) << 8 | (uint)Math.Clamp((l + u[x] * bu) >> 16, 0, 255) << 16 | 0xff000000;
            }
        }
    }

    // rotation: degrees counter-clockwise the picture was turned in the file (MFVideoRotationFormat): turned back clockwise here.
    private static void Turn(byte[] from, byte[] to, int w, int h, int degrees)
    {
        var a = MemoryMarshal.Cast<byte, uint>(from.AsSpan()); var b = MemoryMarshal.Cast<byte, uint>(to.AsSpan());
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            b[degrees switch { 90 => x * h + (h - 1 - y), 180 => (h - 1 - y) * w + (w - 1 - x), _ => (w - 1 - x) * h + y }] = a[y * w + x];
    }

    private void Drop() { Release(sample); sample = 0; }
    public void Dispose() { Drop(); Release(reader); Release(byteStream); Release(stream); reader = byteStream = stream = 0; }

    private static nint Slot(nint o, int k) => (*(nint**)o)[k];
    private static void Release(nint o) { if (o != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(o, 2))(o); }
    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new MediaException(hr switch
        {
            unchecked((int)0xC00D36C4) => what + ": not a kind of file Windows reads (0xC00D36C4)", unchecked((int)0xC00D5212) or unchecked((int)0xC00D36B4) => what + $": no decoder in this Windows (0x{hr:X8})",
            _ => what + $" (0x{hr:X8})"
        });
    }
    [StructLayout(LayoutKind.Sequential)] private struct Area { public ushort FractionX; public short X; public ushort FractionY; public short Y; public int Width, Height; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct Property { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public long Value; }
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint flags);
    [LibraryImport("ole32.dll")] private static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] private static partial int PropVariantClear(ref Property value);
    [LibraryImport("mfplat.dll")] private static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")] private static partial int MFShutdown();
    [LibraryImport("mfplat.dll")] private static partial int MFCreateAttributes(out nint attributes, uint size);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMediaType(out nint type);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMFByteStreamOnStream(nint stream, out nint byteStream);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);
    [LibraryImport("mfreadwrite.dll")] private static partial int MFCreateSourceReaderFromByteStream(nint byteStream, nint attributes, out nint reader);
    [LibraryImport("shlwapi.dll")] private static partial nint SHCreateMemStream(byte* data, uint size);
}

internal sealed class MediaException(string message) : Exception(message);
