using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Not available yet: sampler3D is not lowered. The constructor explains the 2D-atlas alternative.</summary>
    public sealed class Data3DTexture : Texture
    {
        public Data3DTexture(Array? data = null, int width = 1, int height = 1, int depth = 1)
            => throw ThreeContract.Unsupported("Data3DTexture (sampler3D)",
                "Lay the depth slices side by side in one DataTexture (width * depth by height) and read two neighboring slices with texture2D, mixing by the fractional slice.");

        public Format format { get; set; } = RGBAFormat;
        public TextureType type { get; set; } = UnsignedByteType;
        public int unpackAlignment { get; set; } = 4;
        public Wrapping wrapR { get; set; } = ClampToEdgeWrapping;
    }

    /// <summary>Not available yet: sampler2DArray is not lowered. The constructor explains the 2D-atlas alternative.</summary>
    public sealed class DataArrayTexture : Texture
    {
        public DataArrayTexture(Array? data = null, int width = 1, int height = 1, int depth = 1)
            => throw ThreeContract.Unsupported("DataArrayTexture (sampler2DArray)",
                "Lay the layers side by side in one DataTexture (width * layers by height) and offset u by the layer index.");

        public Format format { get; set; } = RGBAFormat;
        public TextureType type { get; set; } = UnsignedByteType;
        public int unpackAlignment { get; set; } = 4;
        public Wrapping wrapR { get; set; } = ClampToEdgeWrapping;
    }
}
