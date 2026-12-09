using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public enum Mapping { UV = 300, CubeReflection = 301, EquirectangularReflection = 303 }
    public const Mapping UVMapping = Mapping.UV;
    public const Mapping CubeReflectionMapping = Mapping.CubeReflection;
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
        public PMREMDataResult fromEquirectangular(DataTexture texture)
        {
            ArgumentNullException.ThrowIfNull(texture);
            texture.mapping = EquirectangularReflectionMapping;
            return new(texture);
        }
        public void dispose() { }
    }

    public sealed record PMREMResult(HDRTexture texture);
    public sealed record PMREMDataResult(DataTexture texture);

    public sealed partial class Scene
    {
        public Texture? environment { get; set; }
        public double environmentIntensity { get; set; } = 1;
        public double backgroundBlurriness { get; set; }
        public double backgroundIntensity { get; set; } = 1;
    }

    private readonly record struct ThreeEnvironment(ForwardEnvironment? Lighting, ForwardEnvironmentBackground? Background,
        float? MaterialEnvironmentIntensity = null, bool MaterialCube = false);

    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<DataTexture, (int Version, bool Flip, string ColorSpace, EnvironmentLighting Lighting)> dataEnvironments = new();
        public ForwardEnvironment? SceneEnvironment => acceptedForward.Environment.Lighting;
        public ForwardEnvironmentBackground? SceneEnvironmentBackground => acceptedForward.Environment.Background;

        private ThreeEnvironment ReadEnvironment(Scene scene)
        {
            var backdrop = scene.background as HDRTexture;
            if (sceneLayers.Count > 1)
                foreach (var root in sceneLayers.Keys)
                    if (root != scene && (root.environment is not null || root.background is HDRTexture))
                        throw UnsupportedProperty("Distinct HDR environments in WebGLRenderer.render scenes", "Share one Scene across these views.");
            bool materialCube = false;
            foreach (var recipe in forwardRecipeOrder)
            {
                if (materialCube || recipe.Standard!.EnvironmentMap is not CubeRenderTargetTexture cube) continue;
                CheckCubeTexture(cube, "MeshStandardMaterial.envMap");
                materialCube = true;
            }
            if (scene.environment is null && backdrop is null && !materialCube) return default;

            ForwardEnvironment? lighting = null;
            float? overrideIntensity = null;
            if (scene.environment is CubeRenderTargetTexture sceneCube)
                CheckCubeTexture(sceneCube, "Scene.environment");
            if (materialCube && scene.environment is null or CubeRenderTargetTexture)
            {
                overrideIntensity = scene.environment is null ? 0 : ToFloat(scene.environmentIntensity);
                ForwardEnvironment.ValidateIntensity(overrideIntensity.Value);
                lighting = ForwardEnvironment.FromScene(CubeId);
            }
            else if (scene.environment is CubeRenderTargetTexture)
                lighting = ForwardEnvironment.FromScene(CubeId, ToFloat(scene.environmentIntensity));
            else if (scene.environment is { } texture)
            {
                lighting = new(ReadEquirectangular(texture, "Scene.environment"), ToFloat(scene.environmentIntensity));
                lighting.Validate();
            }
            ForwardEnvironmentBackground? background = null;
            if (backdrop is not null)
            {
                background = new(ReadEquirectangular(backdrop, "Scene.background").SpecularCube,
                    ToFloat(scene.backgroundBlurriness), ToFloat(scene.backgroundIntensity));
                background.Validate();
            }
            if (frozen && !cubePrefilter && (lighting?.ViewCaptureId == CubeId || materialCube))
                throw new RenderContractException("THREE_CUBE_ENV_NOT_COOKED", "Assign the cube to envMap or Scene.environment in the first frame to Cook its lighting filter.");
            return new(lighting, background, overrideIntensity, materialCube);
        }

        private ForwardEnvironment? ReadMaterialEnvironment(ThreeForwardMaterial material, ThreeEnvironment scene)
        {
            if (material.EnvironmentMap is not { } map) return null;
            const string property = "MeshStandardMaterial.envMap";
            if (map is CubeRenderTargetTexture cube)
            {
                CheckCubeTexture(cube, property);
                return scene.Lighting?.ViewCaptureId == CubeId ? null : ForwardEnvironment.FromScene(CubeId);
            }
            var lighting = ReadEquirectangular(map, property);
            return scene.Lighting is { Intensity: 1, WorldToEnvironmentYaw: 0 } shared && shared.Lighting == lighting
                ? null : new(lighting);
        }

        private EnvironmentLighting ReadEquirectangular(Texture texture, string property)
        {
            if (texture.mapping != EquirectangularReflectionMapping)
                throw new RenderContractException("THREE_ENV_MAP", $"{property}: set EquirectangularReflectionMapping on an HDRTexture or a DataTexture.");
            if (texture is HDRTexture hdr && createdResources?.Environments.Contains(hdr) == true) return hdr.Lighting;
            if (texture is not DataTexture { format: RGBAFormat } data || createdResources?.Textures.Contains(data) != true)
                throw new RenderContractException("THREE_ENV_MAP", $"{property}: create an RGBA DataTexture inside ThreeScene.Create(), use HDRLoader, or supply a cooked cube target texture.");
            if (dataEnvironments.TryGetValue(data, out var cached))
            {
                if (cached.Version != data.version || cached.Flip != data.flipY || cached.ColorSpace != data.colorSpace)
                    throw new RenderContractException("THREE_ENV_MAP_LAYOUT_CHANGED", $"{property}: Cook an updated equirectangular DataTexture in a new scene generation.");
                return cached.Lighting;
            }
            if (data.colorSpace is not (NoColorSpace or LinearSRGBColorSpace or SRGBColorSpace))
                throw new RenderContractException("THREE_ENV_MAP", $"{property}: choose a linear or sRGB color space.");
            EnvironmentImage.ValidateSize(data.width, data.height, budget);
            var rgba = data.CopyPixels();
            var rgb = new float[checked(data.width * data.height * 3)];
            for (int y = 0; y < data.height; y++)
            {
                int sourceRow = data.flipY ? y : data.height - 1 - y;
                for (int x = 0; x < data.width; x++)
                for (int channel = 0; channel < 3; channel++)
                {
                    float value = rgba[(sourceRow * data.width + x) * 4 + channel];
                    rgb[(y * data.width + x) * 3 + channel] = data.colorSpace == SRGBColorSpace ? RenderMath.DecodeSrgb(value) : value;
                }
            }
            var image = EnvironmentImage.FromLinearRgb(data.width, data.height, rgb, budget);
            var lighting = EnvironmentLighting.Cook(image, new(SpecularSize: 64, DiffuseSize: 16, Samples: 64), budget).Lighting;
            long retainedBytes = lighting.DiffuseCube.LogicalBytes + (long)lighting.SpecularCube.LogicalBytes;
            foreach (var entry in dataEnvironments.Values) retainedBytes += entry.Lighting.DiffuseCube.LogicalBytes + (long)entry.Lighting.SpecularCube.LogicalBytes;
            budget.ValidateInput(retainedBytes);
            dataEnvironments.Add(data, (data.version, data.flipY, data.colorSpace, lighting));
            return lighting;
        }
    }
}
