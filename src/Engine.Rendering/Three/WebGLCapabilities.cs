using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Three.js compatibility properties and the limits of the host's selected device when available.</summary>
    public sealed class WebGLCapabilities
    {
        private int maxAnisotropy = TextureSampler.MaximumAnisotropy;
        private readonly bool recorded;

        public WebGLCapabilities()
        {
            if (CurrentDataBudget?.ThreeCapabilities is not { } limits) return;
            recorded = true;
            maxTextureSize = limits.TextureSize;
            maxCubemapSize = limits.CubeSize;
            maxTextures = limits.Textures;
            maxAttributes = limits.Attributes;
            maxSamples = limits.Samples;
            maxVaryings = limits.Varyings;
            maxVertexUniforms = maxFragmentUniforms = limits.UniformVectors;
            maxAnisotropy = (int)limits.Anisotropy;
        }

        public bool isWebGL2 => true;
        public string precision => "highp";
        public double maxTextureSize { get; private set; } = 2048;
        public double maxCubemapSize { get; private set; } = 2048;
        public double maxTextures { get; private set; } = 16;
        public double maxVertexTextures => maxTextures;
        public double maxAttributes { get; private set; } = 16;
        public double maxSamples { get; } = 1;
        public double maxVaryings { get; } = 15;
        public double maxVertexUniforms { get; } = 256;
        public double maxFragmentUniforms { get; } = 224;
        public bool vertexTextures => maxVertexTextures > 0;
        public double getMaxAnisotropy() => maxAnisotropy;

        /// <summary>Legacy hosts update unrecorded declarations only. The renderer validates recorded limits at startup.</summary>
        public void SetDeviceLimits(int anisotropy, uint textureSize, uint cubemapSize, uint textures, uint attributes)
        {
            if (recorded) return;
            maxAnisotropy = anisotropy > 1 ? Math.Min(anisotropy, TextureSampler.MaximumAnisotropy) : 0;
            (maxTextureSize, maxCubemapSize, maxTextures, maxAttributes) = (textureSize, cubemapSize, textures, attributes);
        }
    }
}
