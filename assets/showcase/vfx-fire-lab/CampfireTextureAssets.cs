using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Samples.VfxFire;

/// <summary>Caller-owned scene albedo: exact generated sources imported to the public texture extent.</summary>
public static class CampfireTextureAssets
{
    public const int SourceExtent = 1254;
    public const int ImportExtent = 512;
    private static readonly object Sync = new();
    private static Texture2DAsset? soil;
    private static Texture2DAsset? bark;

    public static Texture2DAsset Soil([CallerFilePath] string sourceFile = "")
    {
        lock (Sync) return soil ??= Load("soil-v1.rgba.gz",
            "1d2642f1787a4c7a3cb70fde8a9cd18f58741829f97696c3818db1b6ae0325cb", sourceFile);
    }

    public static Texture2DAsset Bark([CallerFilePath] string sourceFile = "")
    {
        lock (Sync) return bark ??= Load("bark-v1.rgba.gz",
            "a5af8be78e94380ca175a22dde9478ee78a89585e12154ac75e7ccd3df6f2950", sourceFile);
    }

    private static Texture2DAsset Load(string filename, string rgbaSha256, string sourceFile)
    {
        string folder = Path.GetDirectoryName(sourceFile)
            ?? throw new IOException("CAMPFIRE_TEXTURE_SOURCE");
        byte[] source = new byte[checked(SourceExtent * SourceExtent * 4)];
        using (var file = File.OpenRead(Path.Combine(folder, "textures", filename)))
        using (var gzip = new GZipStream(file, CompressionMode.Decompress))
        {
            gzip.ReadExactly(source);
            if (gzip.ReadByte() != -1) throw new InvalidDataException("CAMPFIRE_TEXTURE_LENGTH");
        }
        if (Convert.ToHexStringLower(SHA256.HashData(source)) != rgbaSha256)
            throw new InvalidDataException("CAMPFIRE_TEXTURE_HASH");

        // Import sampling is a rendering operation. Generated source pixels are retained unchanged.
        var decoded = new float[256];
        for (int i = 0; i < decoded.Length; i++) decoded[i] = RenderMath.DecodeSrgb(i / 255f);
        var imported = new byte[ImportExtent * ImportExtent * 4];
        Vector3 Pixel(int x, int y)
        {
            int index = (y * SourceExtent + x) * 4;
            if (source[index + 3] != 255) throw new InvalidDataException("CAMPFIRE_TEXTURE_ALPHA");
            return new(decoded[source[index]], decoded[source[index + 1]], decoded[source[index + 2]]);
        }
        static byte Encode(float value) => (byte)Math.Clamp(
            (int)MathF.Round(RenderMath.EncodeSrgb(value) * 255f), 0, 255);
        float scale = (float)SourceExtent / ImportExtent;
        for (int y = 0; y < ImportExtent; y++)
        for (int x = 0; x < ImportExtent; x++)
        {
            float sx = (x + .5f) * scale - .5f, sy = (y + .5f) * scale - .5f;
            int x0 = (int)MathF.Floor(sx), y0 = (int)MathF.Floor(sy);
            int x1 = Math.Min(x0 + 1, SourceExtent - 1), y1 = Math.Min(y0 + 1, SourceExtent - 1);
            Vector3 top = Vector3.Lerp(Pixel(x0, y0), Pixel(x1, y0), sx - x0);
            Vector3 bottom = Vector3.Lerp(Pixel(x0, y1), Pixel(x1, y1), sx - x0);
            Vector3 rgb = Vector3.Lerp(top, bottom, sy - y0);
            int output = (y * ImportExtent + x) * 4;
            imported[output] = Encode(rgb.X); imported[output + 1] = Encode(rgb.Y);
            imported[output + 2] = Encode(rgb.Z); imported[output + 3] = 255;
        }
        return new Texture2DAsset(ImportExtent, ImportExtent, imported,
            TextureColorSpace.Srgb, TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
    }
}
