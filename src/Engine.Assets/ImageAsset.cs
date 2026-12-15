using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Cooked unassociated RGBA8, top-left first. No GPU object or file/decoder lifetime is retained.</summary>
public sealed class ImageAsset
{
    public const int MaximumDimension = 1024;
    public const int MaximumBudgetedDimension = 4096;
    private readonly byte[] rgba;
    private readonly RenderBudgetPolicy? deviceBudget;
    public int Width { get; }
    public int Height { get; }
    public string SourceSha256 { get; }
    public string PixelSha256 { get; }
    public byte[] Rgba => rgba.ToArray();
    public ImageAsset(int width, int height, ReadOnlySpan<byte> pixels, string sourceSha256)
        : this(width, height, pixels, sourceSha256, null) { }

    /// <summary>Allow RGBA8 images up to 4096 per axis under an explicit input budget.</summary>
    public ImageAsset(int width, int height, ReadOnlySpan<byte> pixels, string sourceSha256, RenderBudgetPolicy? deviceBudget)
    {
        long bytes = ValidateExtent(width, height, deviceBudget);
        if (pixels.Length != bytes)
            throw new AssetImportException("IMAGE_EXTENT", "$", "Expected four RGBA bytes per pixel.");
        if (sourceSha256.Length != 64 || !sourceSha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw new AssetImportException("IMAGE_SOURCE_HASH", "$");
        this.deviceBudget = deviceBudget;
        Width = width; Height = height; rgba = pixels.ToArray(); SourceSha256 = sourceSha256; PixelSha256 = AssetInput.Hash(rgba);
    }

    internal static long ValidateExtent(long width, long height, RenderBudgetPolicy? deviceBudget)
    {
        int limit = deviceBudget is null ? MaximumDimension : Array.MaxLength / 4;
        if (width < 1 || height < 1 || width > limit || height > limit)
            throw new AssetImportException("IMAGE_EXTENT", "$", $"{width}x{height}; accepted extent is 1..{limit} per axis.");
        long bytes = width * height * 4;
        if (bytes > Array.MaxLength) throw new AssetImportException("IMAGE_EXTENT", "$", $"RGBA requires {bytes} bytes.");
        try { deviceBudget?.ValidateInput(bytes); }
        catch (RenderContractException error) { throw new AssetImportException(error.Code, "$", error.Message); }
        return bytes;
    }
    public Texture2DAsset ToTexture(TextureColorSpace colorSpace = TextureColorSpace.Srgb,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Repeat,
        bool generateMips = true, bool ignoreAlpha = false)
        => ToTexture(TextureSampler.Legacy(filter, address, generateMips), colorSpace, ignoreAlpha);
    public Texture2DAsset ToTexture(TextureSampler sampler, TextureColorSpace colorSpace = TextureColorSpace.Srgb, bool ignoreAlpha = false)
    {
        var pixels = Rgba;
        if (ignoreAlpha) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return new(Width, Height, pixels, colorSpace, sampler, deviceBudget);
    }
}

/// <summary>A platform cook service; decoded pixels are portable. Browser/offline hosts may provide another implementation.</summary>
public interface IAssetImageDecoder
{
    ImageAsset Decode(ReadOnlySpan<byte> encoded);

    /// <summary>Budget-aware decoders may use the supplied policy to validate dimensions before allocating pixels.</summary>
    ImageAsset Decode(ReadOnlySpan<byte> encoded, RenderBudgetPolicy? deviceBudget) => Decode(encoded);
}

public static class ImageAssetCooker
{
    public static ImageAsset CookFile(string path, IAssetImageDecoder? decoder = null) => Cook(AssetInput.ReadFile(path), decoder);
    public static ImageAsset CookFile(string path, IAssetImageDecoder? decoder, RenderBudgetPolicy? deviceBudget)
        => Cook(AssetInput.ReadFile(path), decoder, deviceBudget);
    public static ImageAsset Cook(ReadOnlySpan<byte> encoded, IAssetImageDecoder? decoder = null)
        => Cook(encoded, decoder, null);
    public static ImageAsset Cook(ReadOnlySpan<byte> encoded, IAssetImageDecoder? decoder, RenderBudgetPolicy? deviceBudget)
    {
        if (encoded.Length < 8 || encoded.Length > (deviceBudget?.InputBytes ?? AssetInput.MaximumSourceBytes)) throw new AssetImportException("IMAGE_SOURCE_BUDGET", "$");
        if (!encoded[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            && !(encoded[0] == 255 && encoded[1] == 216 && encoded[2] == 255)) throw new AssetImportException("IMAGE_FORMAT", "$", "Expected PNG or JPEG.");
        var image = (decoder ?? WindowsImageDecoder.Instance).Decode(encoded, deviceBudget);
        _ = ImageAsset.ValidateExtent(image.Width, image.Height, deviceBudget);
        return image;
    }
}
