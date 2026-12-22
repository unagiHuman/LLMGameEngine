using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    // Only the author-shader Cook supplies a decoder. Product scene creation
    // repeats the declarations and callbacks against the already-cooked fields.
    [ThreadStatic] internal static Func<string, ThreeImage>? ImageCooker;
    internal sealed record ThreeImage(int Width, int Height, byte[] Rgba);

    public sealed class TextureLoader
    {
        public ImageTexture load(string url, Action<ImageTexture>? onLoad = null)
        {
            ArgumentNullException.ThrowIfNull(url);
            string path = url.Replace('\\', '/');
            if (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..]; // the same file in a browser
            if (!path.StartsWith("assets/", StringComparison.Ordinal) || path.Length > 256 ||
                path.IndexOfAny([':', '?', '#', '\0']) >= 0 || path.Split('/').Any(part => part is "" or "." or "..") ||
                System.IO.Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg"))
                throw new RenderContractException("THREE_TEXTURE_PATH", $"TextureLoader '{url}': use a game-relative PNG or JPEG under assets/.");
            if (resourceRegistration is null)
                throw new RenderContractException("THREE_TEXTURE_NOT_COOKED", $"TextureLoader '{url}': load the image inside ThreeScene.Create().");

            var texture = new ImageTexture(path, ImageCooker?.Invoke(path));
            resourceRegistration.Images.Add(texture);
            onLoad?.Invoke(texture);
            return texture;
        }

        public Task<ImageTexture> loadAsync(string url)
        {
            try { return Task.FromResult(load(url)); }
            catch (RenderContractException error) { return Task.FromException<ImageTexture>(error); }
        }
    }

    /// <summary>Cooked PNG or JPEG, bound to the same GLSL sampler ABI as a DataTexture.</summary>
    public class ImageTexture : Texture
    {
        private readonly ThreeImage? image;
        private readonly long inputLimit = InputLimit;
        public string url { get; }
        internal ImageTexture(string url, ThreeImage? image)
        {
            this.url = url;
            this.image = image;
            generateMipmaps = true;
            minFilter = LinearMipmapLinearFilter;
            flipY = true;
            needsUpdate = true;
        }

        /// <summary>
        /// A second texture over the same image with its own sampler and UV transform (repeat, offset, wrap...).
        /// Call inside ThreeScene.Create(); the clone is cooked as its own GPU image.
        /// </summary>
        public ImageTexture clone()
        {
            if (GetType() != typeof(ImageTexture))
                throw ThreeContract.Unsupported($"{GetType().Name}.clone()", "Create another texture of that kind.");
            if (resourceRegistration is null)
                throw new RenderContractException("THREE_TEXTURE_NOT_COOKED", $"ImageTexture.clone '{url}': clone the texture inside ThreeScene.Create().");
            var copy = new ImageTexture(url, image)
            {
                mapping = mapping, minFilter = minFilter, magFilter = magFilter, wrapS = wrapS, wrapT = wrapT,
                generateMipmaps = generateMipmaps, colorSpace = colorSpace, rotation = rotation, anisotropy = anisotropy, flipY = flipY
            };
            copy.repeat.set(repeat.x, repeat.y);
            copy.offset.set(offset.x, offset.y);
            copy.center.set(center.x, center.y);
            resourceRegistration.Images.Add(copy);
            return copy;
        }

        internal ThreeImageLayout ImageLayout()
        {
            var rotationValue = ToFloat(rotation);
            if (colorSpace is not (NoColorSpace or SRGBColorSpace) || !float.IsFinite(rotationValue) ||
                !RenderMath.Finite(new N.Vector4(repeat.value, offset.value.X, offset.value.Y)) ||
                !RenderMath.Finite(new N.Vector4(center.value, 0, 0)))
                throw new RenderContractException("THREE_TEXTURE_LAYOUT", $"TextureLoader '{url}': use finite UV transforms and NoColorSpace or SRGBColorSpace.");
            if (!double.IsFinite(anisotropy) || anisotropy is < 1 or > 16 || anisotropy != Math.Truncate(anisotropy))
                throw new RenderContractException("THREE_TEXTURE_ANISOTROPY", $"TextureLoader '{url}': use a whole anisotropy value in [1,16].");
            if (wrapS is < RepeatWrapping or > MirroredRepeatWrapping || wrapT is < RepeatWrapping or > MirroredRepeatWrapping ||
                magFilter is not (LinearFilter or NearestFilter) || minFilter is < NearestFilter or > LinearMipmapLinearFilter)
                throw new RenderContractException("THREE_TEXTURE_SAMPLER", $"TextureLoader '{url}': invalid filter or wrapping.");
            return new(Layout, colorSpace, flipY, repeat.value, offset.value, center.value, rotationValue, (int)anisotropy);
        }

        internal void BindSampler(ShaderSampled2D sampler) => sampler.ThreeImage = ImageLayout();

        internal bool UsesFieldSampler => ImageLayout().UsesFieldSampler;
        internal TextureFilter FieldFilter => UsesFieldSampler ? SamplingFilter : TextureFilter.Nearest;
        internal TextureAddress FieldAddress => UsesFieldSampler ? SamplingAddress : TextureAddress.Clamp;

        internal virtual ThreeImage ReadImage() => image ??
            throw new RenderContractException("THREE_TEXTURE_NOT_COOKED", $"TextureLoader '{url}': the author shader Cook did not supply pixels.");

        internal (int Width, int Height, float[] Pixels) CookPixels()
        {
            var (width, height, bytes) = ReadImage();
            RenderDeclarationBudget.Check(checked((long)width * height * 16),
                this is CanvasTexture { image.InputBudget: { } canvasBudget } ? canvasBudget : inputLimit);
            var values = new float[bytes.Length];
            int row = width * 4;
            for (int y = 0; y < height; y++)
            {
                int source = (flipY ? height - 1 - y : y) * row;
                for (int x = 0; x < row; x++)
                {
                    float value = bytes[source + x] / 255f;
                    values[y * row + x] = colorSpace == SRGBColorSpace && x % 4 != 3 ? RenderMath.DecodeSrgb(value) : value;
                }
            }
            return (width, height, values);
        }
    }

    internal readonly record struct ThreeImageLayout(TextureLayout Sampler, string ColorSpace, bool Flip,
        N.Vector2 Repeat, N.Vector2 Offset, N.Vector2 Center, float Rotation, int Anisotropy)
    {
        internal bool UsesFieldSampler => Sampler.S == Sampler.T && Sampler.S is ClampToEdgeWrapping or RepeatWrapping &&
            (Sampler.Mip ? Sampler.Mag == LinearFilter && Sampler.Min == LinearMipmapLinearFilter : Sampler.Mag == Sampler.Min);
    }
}
