using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

internal static class Fixtures
{
    internal static readonly byte[] Pixels = [255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 0, 255, 255, 0, 255];
    internal static readonly byte[] Geometry = GeometryBytes();
    internal static readonly byte[] Png = EncodePng(Pixels, 2, 2);
    internal static JsonObject Model() => JsonNode.Parse("""
        {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],
         "nodes":[{"name":"親","translation":[2,0,0],"children":[1,2]},
                  {"name":"first","translation":[1,0,0],"rotation":[0,0,0.70710677,0.70710677],"scale":[2,3,1],"mesh":0},
                  {"name":"second","translation":[-1,0,0],"mesh":0}],
         "buffers":[{"uri":"geometry.bin","byteLength":140}],
         "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":128,"byteStride":32},
                        {"buffer":0,"byteOffset":128,"byteLength":6},{"buffer":0,"byteOffset":134,"byteLength":6}],
         "accessors":[{"bufferView":0,"byteOffset":0,"componentType":5126,"count":4,"type":"VEC3","min":[-0.5,-0.5,0],"max":[0.5,0.5,0]},
                      {"bufferView":0,"byteOffset":12,"componentType":5126,"count":4,"type":"VEC3"},
                      {"bufferView":0,"byteOffset":24,"componentType":5126,"count":4,"type":"VEC2"},
                      {"bufferView":1,"componentType":5123,"count":3,"type":"SCALAR"},
                      {"bufferView":2,"componentType":5123,"count":3,"type":"SCALAR"}],
         "meshes":[{"primitives":[{"attributes":{"POSITION":0,"NORMAL":1,"TEXCOORD_0":2},"indices":3,"material":0},
                                   {"attributes":{"POSITION":0,"NORMAL":1,"TEXCOORD_0":2},"indices":4,"material":1}]}],
         "images":[{"uri":"paint.png"}],"textures":[{"source":0}],
         "materials":[{"pbrMetallicRoughness":{"baseColorTexture":{"index":0},"metallicFactor":0,"roughnessFactor":0.5}},
                      {"pbrMetallicRoughness":{"baseColorTexture":{"index":0},"baseColorFactor":[0.8,0.7,0.9,0.3],"metallicFactor":0.1,"roughnessFactor":0.6}}]}
        """)!.AsObject();
    internal static byte[] GeometryBytes()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        float[][] vertices = [[-.5f,-.5f,0,0,0,1,0,0],[.5f,-.5f,0,0,0,1,1,0],[.5f,.5f,0,0,0,1,1,1],[-.5f,.5f,0,0,0,1,0,1]];
        foreach (var v in vertices) foreach (float f in v) writer.Write(f);
        foreach (ushort i in new ushort[] { 0, 1, 2, 0, 2, 3 }) writer.Write(i);
        return stream.ToArray();
    }
    internal static byte[] Json(JsonObject model) => Encoding.UTF8.GetBytes(model.ToJsonString());
    internal static byte[] Glb(JsonObject original)
    {
        var model = original.DeepClone().AsObject();
        int imageOffset = (Geometry.Length + 3) & ~3;
        model["buffers"]![0]!.AsObject().Remove("uri"); model["buffers"]![0]!["byteLength"] = imageOffset + Png.Length;
        model["bufferViews"]!.AsArray().Add((JsonNode)new JsonObject { ["buffer"] = 0, ["byteOffset"] = imageOffset, ["byteLength"] = Png.Length });
        model["images"]![0] = new JsonObject { ["bufferView"] = 3, ["mimeType"] = "image/png" };
        byte[] json = Json(model); int jsonLength = (json.Length + 3) & ~3, binLength = (imageOffset + Png.Length + 3) & ~3;
        byte[] bytes = new byte[12 + 8 + jsonLength + 8 + binLength]; "glTF"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 2); BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), jsonLength); "JSON"u8.CopyTo(bytes.AsSpan(16));
        bytes.AsSpan(20, jsonLength).Fill(32); json.CopyTo(bytes, 20);
        int offset = 20 + jsonLength; BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), binLength); bytes[offset + 4] = 66; bytes[offset + 5] = 73; bytes[offset + 6] = 78;
        Geometry.CopyTo(bytes, offset + 8); Png.CopyTo(bytes, offset + 8 + imageOffset); return bytes;
    }
    private static byte[] EncodePng(byte[] rgba, int width, int height)
    {
        using var output = new MemoryStream(); output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] header = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(header, width); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height); header[8] = 8; header[9] = 6;
        Chunk(output, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zip = new ZLibStream(compressed, CompressionLevel.SmallestSize, true))
            for (int y = 0; y < height; y++) { zip.WriteByte(0); zip.Write(rgba.AsSpan(y * width * 4, width * 4)); }
        Chunk(output, "IDAT", compressed.ToArray()); Chunk(output, "IEND", []); return output.ToArray();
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
