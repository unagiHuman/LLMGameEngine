using Engine.Rendering;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

// One authoring request owns its decoded image snapshot. No runtime renderer
// or product needs a decoder, a source directory, or a file handle.
internal sealed class ThreeImageCook : IDisposable
{
    private readonly string root;
    private readonly Func<string, THREE.ThreeImage>? previous;
    private readonly Dictionary<string, THREE.ThreeImage> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> hashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly long input = THREE.CurrentDataBudget?.InputBytes ?? (16L << 20);
    private readonly uint dimension = THREE.CurrentLimits?.Texture ?? 4096;
    private long used;
    public IReadOnlyDictionary<string, string> Hashes => hashes;

    internal ThreeImageCook(string sceneFile)
    {
        root = Path.GetDirectoryName(Path.GetDirectoryName(sceneFile)!)!;
        previous = THREE.ImageCooker;
        THREE.ImageCooker = Decode;
    }

    private THREE.ThreeImage Decode(string relative)
    {
        if (images.TryGetValue(relative, out var cached)) return cached;
        try
        {
            if (!OperatingSystem.IsWindows()) throw new RenderContractException("THREE_TEXTURE_PLATFORM", "PNG/JPEG Cook requires Windows WIC.");
            string path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new RenderContractException("THREE_TEXTURE_PATH", "Image escaped the game folder.");
            for (string? entry = path; entry is not null; entry = Path.GetDirectoryName(entry))
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                    throw new RenderContractException("THREE_TEXTURE_PATH", "Image path includes a redirected file or directory.");
            using var file = File.OpenRead(path);
            if (file.Length < 8 || file.Length > Math.Min(input, Array.MaxLength))
                throw new RenderContractException("THREE_TEXTURE_BUDGET",
                    $"Encoded image needs {file.Length} bytes, supported range 8..{Math.Min(input, Array.MaxLength)}. Input budget {input} bytes, GPU available at Cook {THREE.CurrentDataBudget?.NativeBytes} bytes.");
            var encoded = new byte[(int)file.Length];
            file.ReadExactly(encoded);
            if (!encoded.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
                !(encoded[0] == 255 && encoded[1] == 216 && encoded[2] == 255))
                throw new RenderContractException("THREE_TEXTURE_FORMAT", "Expected PNG or JPEG bytes.");
            var (width, height, rgba, sourceHash) = WindowsRgbaImageDecode.Decode(encoded, (w, h) =>
            {
                long pixels = (long)w * h;
                if (w < 1 || h < 1 || w > dimension || h > dimension ||
                    pixels > Array.MaxLength / 4 || pixels > (input - used) / 16)
                    throw new RenderContractException("THREE_TEXTURE_BUDGET",
                        $"Image {w}x{h} needs {(decimal)pixels * 16} expanded bytes, {input - used} bytes remaining of {input}, " +
                        $"maxImageDimension2D={dimension}, GPU available={THREE.CurrentDataBudget?.NativeBytes} bytes.");
                return (long)w * h * 4;
            });
            used += (long)width * height * 16;
            var pixels = new THREE.ThreeImage(width, height, rgba);
            images.Add(relative, pixels);
            hashes.Add(relative, sourceHash);
            return pixels;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or RenderContractException or ArgumentException)
        {
            string code = error is RenderContractException contract ? contract.Code : "THREE_TEXTURE_IMAGE";
            throw new RenderContractException(code, $"TextureLoader '{relative}': {error.Message}");
        }
    }

    public void Dispose() => THREE.ImageCooker = previous;
}
