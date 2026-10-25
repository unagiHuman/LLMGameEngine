using Engine.Rendering;

namespace Engine.Assets;

public static class GltfTextureSampling
{
    /// <summary>All six core glTF min filters, both mag filters and independent core S/T wrap modes.</summary>
    public static TextureSampler Sampler(GltfTextureAsset texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        TextureFilter Filter(int value) => value is 9728 or 9984 or 9986 ? TextureFilter.Nearest
            : value is 9729 or 9985 or 9987 ? TextureFilter.Linear : throw new AssetImportException("GLTF_SAMPLER", "filter");
        TextureWrap Wrap(int value) => value switch { 33071 => TextureWrap.Clamp, 10497 => TextureWrap.Repeat,
            33648 => TextureWrap.MirroredRepeat, _ => throw new AssetImportException("GLTF_SAMPLER", "wrap") };
        if (texture.MagFilter is not (9728 or 9729)) throw new AssetImportException("GLTF_SAMPLER", "magFilter");
        return new(Filter(texture.MinFilter), Filter(texture.MagFilter), texture.MinFilter switch {
            9728 or 9729 => TextureMipFilter.None, 9984 or 9985 => TextureMipFilter.Nearest,
            9986 or 9987 => TextureMipFilter.Linear, _ => throw new AssetImportException("GLTF_SAMPLER", "minFilter") }, Wrap(texture.WrapS), Wrap(texture.WrapT));
    }
}
