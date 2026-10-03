using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Lossless PNG packaging of unchanged Vulkan readback bytes. No pixel generation.</summary>
internal static class PngCapture
{
    internal static void Write(string path, byte[] rgba, int width, int height)
    {
        if (rgba.Length != checked(width * height * 4)) throw new ArgumentException("Invalid readback length.");
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, checked((uint)width));
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), checked((uint)height));
        header[8] = 8; header[9] = 6;
        WriteChunk(output, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            for (int row = 0; row < height; row++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, row * width * 4, width * 4);
            }
        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", []);
    }

    private static void WriteChunk(Stream output, string name, byte[] bytes)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, checked((uint)bytes.Length));
        output.Write(size);
        byte[] type = Encoding.ASCII.GetBytes(name);
        output.Write(type); output.Write(bytes);
        uint crc = 0xffffffff;
        foreach (byte value in type) crc = UpdateCrc(crc, value);
        foreach (byte value in bytes) crc = UpdateCrc(crc, value);
        BinaryPrimitives.WriteUInt32BigEndian(size, crc ^ 0xffffffff);
        output.Write(size);
    }

    private static uint UpdateCrc(uint crc, byte value)
    {
        crc ^= value;
        for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        return crc;
    }
}
