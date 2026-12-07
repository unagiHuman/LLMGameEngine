using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public enum Mapping { UV = 300, EquirectangularReflection = 303 }
    public const Mapping UVMapping = Mapping.UV;
    public const Mapping EquirectangularReflectionMapping = Mapping.EquirectangularReflection;

    public sealed class HDRTexture : Texture
    {
        public string url { get; }
        public TextureType type => HalfFloatType;
        internal EnvironmentLighting Lighting { get; }

        internal HDRTexture(string url, EnvironmentLighting lighting)
        {
            (this.url, Lighting) = (url, lighting);
            colorSpace = LinearSRGBColorSpace;
            flipY = true;
            needsUpdate = true;
            resourceRegistration!.Environments.Add(this);
        }
    }

    public sealed class PMREMGenerator
    {
        public PMREMGenerator(WebGLRenderer renderer) => ArgumentNullException.ThrowIfNull(renderer);
        public void compileEquirectangularShader() { }
        public PMREMResult fromEquirectangular(HDRTexture texture)
        {
            ArgumentNullException.ThrowIfNull(texture);
            texture.mapping = EquirectangularReflectionMapping;
            return new(texture);
        }
        public void dispose() { }
    }

    public sealed record PMREMResult(HDRTexture texture);

    public sealed partial class Scene
    {
        public Texture? environment { get; set; }
        public double environmentIntensity { get; set; } = 1;
        public double backgroundBlurriness { get; set; }
        public double backgroundIntensity { get; set; } = 1;
    }

    private readonly record struct ThreeEnvironment(ForwardEnvironment? Lighting, ForwardEnvironmentBackground? Background);

    public sealed partial class WebGLRenderer
    {
        public ForwardEnvironment? SceneEnvironment => acceptedForward.Environment.Lighting;
        public ForwardEnvironmentBackground? SceneEnvironmentBackground => acceptedForward.Environment.Background;

        private ThreeEnvironment ReadEnvironment(Scene scene)
        {
            var backdrop = scene.background as HDRTexture;
            if (sceneLayers.Count > 1)
                foreach (var root in sceneLayers.Keys)
                    if (root != scene && (root.environment is not null || root.background is HDRTexture))
                        throw UnsupportedProperty("Distinct HDR environments in WebGLRenderer.render scenes", "Share one Scene across these views.");
            if (scene.environment is null && backdrop is null) return default;

            HDRTexture Owned(Texture texture, string property)
            {
                if (texture is not HDRTexture hdr || hdr.mapping != EquirectangularReflectionMapping ||
                    createdResources?.Environments.Contains(hdr) != true)
                    throw UnsupportedProperty(property, "Use HDRLoader in this ThreeScene.Create() and set EquirectangularReflectionMapping.");
                return hdr;
            }
            ForwardEnvironment? lighting = null;
            if (scene.environment is { } texture)
            {
                lighting = new(Owned(texture, "Scene.environment").Lighting, ToFloat(scene.environmentIntensity));
                lighting.Validate();
            }
            ForwardEnvironmentBackground? background = null;
            if (backdrop is not null)
            {
                background = new(Owned(backdrop, "Scene.background").Lighting.SpecularCube,
                    ToFloat(scene.backgroundBlurriness), ToFloat(scene.backgroundIntensity));
                background.Validate();
            }
            return new(lighting, background);
        }
    }
}
