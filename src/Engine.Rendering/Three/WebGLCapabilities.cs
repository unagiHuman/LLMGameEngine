using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Three.js compatibility properties and the limits of the host's selected device when available.</summary>
    public sealed class WebGLCapabilities
    {
        private int maxAnisotropy = TextureSampler.MaximumAnisotropy;

        public bool isWebGL2 => true;
        public string precision => "highp";
        public double maxTextureSize { get; private set; } = 2048;
        public double maxCubemapSize { get; private set; } = 2048;
        public double maxTextures { get; private set; } = 16;
        public double maxVertexTextures => maxTextures;
        public double maxAttributes { get; private set; } = 16;
        public bool vertexTextures => maxVertexTextures > 0;
        public double getMaxAnisotropy() => maxAnisotropy;

        /// <summary>Accept the Windows host's device limits after the initial scene declaration has been recorded.</summary>
        public void SetDeviceLimits(int anisotropy, uint textureSize, uint cubemapSize, uint textures, uint attributes)
        {
            maxAnisotropy = anisotropy > 1 ? Math.Min(anisotropy, TextureSampler.MaximumAnisotropy) : 0;
            (maxTextureSize, maxCubemapSize, maxTextures, maxAttributes) = (textureSize, cubemapSize, textures, attributes);
        }
    }
}
