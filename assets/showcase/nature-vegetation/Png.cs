namespace Samples.BrowserSurface;

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

// Only packages the unchanged GPU readback bytes; it does not create or modify scene pixels.
internal static class Png
{
    internal static void Write(string path, byte[] rgba, int width, int height)
    {
        if(width<1||height<1||rgba.Length!=checked(width*height*4))throw new ArgumentException("PNG_CAPTURE_EXTENT");
        using var output = File.Create(path); output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] header = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(header, width); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height); header[8] = 8; header[9] = 6;
        Chunk(output, "IHDR", header); using var compressed = new MemoryStream();
        using (var zip = new ZLibStream(compressed, CompressionLevel.Fastest, true))
            for (int y = 0; y < height; y++) { zip.WriteByte(0); zip.Write(rgba.AsSpan(y * width * 4, width * 4)); }
        Chunk(output, "IDAT", compressed.ToArray()); Chunk(output, "IEND", []);
    }
    private static void Chunk(Stream output, string type, byte[] data)
    {
        byte[] name = Encoding.ASCII.GetBytes(type); Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length); output.Write(word); output.Write(name); output.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte b in name.Concat(data)) { crc ^= b; for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0); }
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc); output.Write(word);
    }
}
