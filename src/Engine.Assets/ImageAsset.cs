using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Cooked unassociated RGBA8, top-left first. No GPU object or file/decoder lifetime is retained.</summary>
public sealed class ImageAsset
{
    private readonly byte[] rgba;
    public int Width { get; }
    public int Height { get; }
    public string SourceSha256 { get; }
    public string PixelSha256 { get; }
    public byte[] Rgba => rgba.ToArray();
    public ImageAsset(int width, int height, ReadOnlySpan<byte> pixels, string sourceSha256)
    {
        if (width is < 1 or > 1024 || height is < 1 or > 1024 || pixels.Length != width * height * 4)
            throw new AssetImportException("IMAGE_EXTENT", "$", "Current Texture2D extent is 1..1024; resizing is explicit.");
        if (sourceSha256.Length != 64 || !sourceSha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw new AssetImportException("IMAGE_SOURCE_HASH", "$");
        Width = width; Height = height; rgba = pixels.ToArray(); SourceSha256 = sourceSha256; PixelSha256 = AssetInput.Hash(rgba);
    }
    public Texture2DAsset ToTexture(TextureColorSpace colorSpace = TextureColorSpace.Srgb,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Repeat,
        bool generateMips = true, bool ignoreAlpha = false)
    {
        var pixels = Rgba;
        if (ignoreAlpha) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return new(Width, Height, pixels, colorSpace, filter, address, generateMips);
    }
    public Texture2DAsset ToTexture(TextureSampler sampler, TextureColorSpace colorSpace = TextureColorSpace.Srgb, bool ignoreAlpha = false)
    {
        var pixels = Rgba;
        if (ignoreAlpha) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return new(Width, Height, pixels, colorSpace, sampler);
    }
}

/// <summary>A platform cook service; decoded pixels are portable. Browser/offline hosts may provide another implementation.</summary>
public interface IAssetImageDecoder
{
    ImageAsset Decode(ReadOnlySpan<byte> encoded);
}

public static class ImageAssetCooker
{
    public static ImageAsset CookFile(string path, IAssetImageDecoder? decoder = null) => Cook(AssetInput.ReadFile(path), decoder);
    public static ImageAsset Cook(ReadOnlySpan<byte> encoded, IAssetImageDecoder? decoder = null)
    {
        if (encoded.Length is < 8 or > AssetInput.MaximumSourceBytes) throw new AssetImportException("IMAGE_SOURCE_BUDGET", "$");
        if (!encoded[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            && !(encoded[0] == 255 && encoded[1] == 216 && encoded[2] == 255)) throw new AssetImportException("IMAGE_FORMAT", "$", "Expected PNG or JPEG.");
        return (decoder ?? WindowsImageDecoder.Instance).Decode(encoded);
    }
}
