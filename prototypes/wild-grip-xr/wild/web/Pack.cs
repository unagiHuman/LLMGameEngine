// The browser build has no zlib. The book of the evening writes its photographs through this instead: the same format, not made smaller,
// and it reads back only what it wrote. The files live in the memory of the page. (A type outside every namespace goes before a "using".)
using System.IO.Compression;

internal sealed class ZLibStream : Stream
{
    private readonly Stream outside; private readonly bool open; private readonly MemoryStream inside = new(); private readonly bool writes;
    public ZLibStream(Stream to, CompressionLevel level, bool leaveOpen) => (outside, open, writes) = (to, leaveOpen, true);
    public ZLibStream(Stream from, CompressionMode mode)
    {
        outside = from; if (mode != CompressionMode.Decompress) throw new NotSupportedException(); using var all = new MemoryStream(); from.CopyTo(all); byte[] b = all.ToArray(); int at = 2; bool last;
        do { if (at + 5 > b.Length || b[at] > 1) throw new InvalidDataException("not written by this page"); last = b[at] == 1; int many = b[at + 1] | b[at + 2] << 8; if (at + 5 + many > b.Length) throw new InvalidDataException("cut short"); inside.Write(b, at + 5, many); at += 5 + many; } while (!last);
        inside.Position = 0;
    }
    public override void Write(byte[] buffer, int offset, int count) => inside.Write(buffer, offset, count);
    public override int Read(byte[] buffer, int offset, int count) => inside.Read(buffer, offset, count);
    protected override void Dispose(bool disposing)
    {
        if (disposing && writes && inside.CanRead)
        {
            byte[] b = inside.ToArray(); uint x = 1, y = 0; foreach (byte v in b) { x = (x + v) % 65521; y = (y + x) % 65521; } outside.Write([0x78, 0x01]); int at = 0;
            do { int many = Math.Min(65535, b.Length - at); outside.Write([(byte)(at + many == b.Length ? 1 : 0), (byte)many, (byte)(many >> 8), (byte)~many, (byte)(~many >> 8)]); outside.Write(b, at, many); at += many; } while (at < b.Length);
            outside.Write([(byte)(y >> 8), (byte)y, (byte)(x >> 8), (byte)x]);
        }
        if (disposing) { inside.Dispose(); if (!open) outside.Dispose(); } base.Dispose(disposing);
    }
    public override bool CanRead => !writes; public override bool CanWrite => writes; public override bool CanSeek => false; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { } public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException();
}
