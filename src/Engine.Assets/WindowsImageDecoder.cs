using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Windows WIC cook adapter. Every native interface is released within the decode.</summary>
public sealed partial class WindowsImageDecoder : IAssetImageDecoder
{
    public static WindowsImageDecoder Instance { get; } = new();
    public ImageAsset Decode(ReadOnlySpan<byte> encoded) => Decode(encoded, null);
    public ImageAsset Decode(ReadOnlySpan<byte> encoded, RenderBudgetPolicy? deviceBudget)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS()) throw new AssetImportException("IMAGE_DECODER_PLATFORM", "$", "Supply a PNG/JPEG decoder or cook images before distribution.");
        if (encoded.Length < 8 || encoded.Length > (deviceBudget?.InputBytes ?? AssetInput.MaximumSourceBytes)) throw new AssetImportException("IMAGE_SOURCE_BUDGET", "$");
        try
        {
            var (width, height, rgba, sourceHash) = WindowsRgbaImageDecode.Decode(encoded,
                (w, h) => ImageAsset.ValidateExtent(w, h, deviceBudget));
            return new(width, height, rgba, sourceHash, deviceBudget);
        }
        catch (RenderContractException error)
        {
            throw new AssetImportException(error.Code, "$", error.Message == error.Code ? "" : error.Message[(error.Code.Length + 2)..]);
        }
    }
}
