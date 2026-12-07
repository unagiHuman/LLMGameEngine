using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        private IReadOnlyList<ThreeMaterialRecipe> ShaderRecipes()
        {
            if (!recipeOrder.Any(recipe => recipe.Standard?.Imported is not null)) return recipeOrder.AsReadOnly();
            var named = recipeOrder.Where(recipe => recipe.Standard?.Imported is null).ToArray();
            if (named.Length != 0) return named;

            // The skeleton named-material library requires a program. No draw
            // refers to this ID when all materials use the native glTF path.
            var placeholder = new ThreeForwardMaterial(new MeshBasicMaterial(), null, perView: true);
            return [new ThreeMaterialRecipe("threeUnusedSurface", new ShaderMaterial(new(), register: false))
            {
                Standard = placeholder, InitialForwardValues = placeholder.ReadValues(null)
            }];
        }
    }

    public sealed partial class MeshStandardMaterial
    {
        internal ForwardMaterial? Imported { get; }
        private readonly string? importedPath;

        public Texture? normalMap { get; set; }
        public Texture? roughnessMap { get; set; }
        public Texture? metalnessMap { get; set; }
        public Texture? emissiveMap { get; set; }

        internal MeshStandardMaterial(ForwardMaterial source, string path) : this(new()
        {
            color = new(source.BaseColorLinear.X, source.BaseColorLinear.Y, source.BaseColorLinear.Z),
            opacity = source.BaseColorLinear.W,
            roughness = source.Roughness,
            metalness = source.Metallic,
            emissive = new(source.PbrMaps?.EmissionColorLinear.X ?? 0,
                source.PbrMaps?.EmissionColorLinear.Y ?? 0, source.PbrMaps?.EmissionColorLinear.Z ?? 0),
            emissiveIntensity = source.PbrMaps?.EmissionStrength ?? 1,
            transparent = source.Blend == ForwardMaterialBlend.AlphaBlend,
            depthWrite = source.Blend == ForwardMaterialBlend.Opaque,
            side = source.RasterState.Side == ForwardSide.Double ? DoubleSide : FrontSide
        })
        {
            Imported = source;
            importedPath = path;
            map = View(source.BaseTexture);
            normalMap = View(source.PbrMaps?.Normal?.Texture);
            roughnessMap = metalnessMap = View(source.PbrMaps?.MetallicRoughness?.Texture);
            emissiveMap = View(source.PbrMaps?.Emission?.Texture);
        }

        private static Texture? View(Texture2DAsset? source) => source is null ? null : new GltfMapTexture(source);

        internal void CheckImportedSlots()
        {
            if (Imported is not { } source)
            {
                if (normalMap is not null || roughnessMap is not null || metalnessMap is not null || emissiveMap is not null)
                    throw UnsupportedProperty("MeshStandardMaterial auxiliary maps", "Use the cooked maps from GLTFLoader.");
                return;
            }
            if (!Matches(map, source.BaseTexture) || !Matches(normalMap, source.PbrMaps?.Normal?.Texture) ||
                !Matches(roughnessMap, source.PbrMaps?.MetallicRoughness?.Texture) ||
                !Matches(metalnessMap, source.PbrMaps?.MetallicRoughness?.Texture) ||
                !Matches(emissiveMap, source.PbrMaps?.Emission?.Texture))
                throw new RenderContractException("THREE_GLTF_MAP", $"GLTFLoader '{importedPath}': edit imported map slots and samplers in the model, then Cook it again.");
        }

        private static bool Matches(Texture? slot, Texture2DAsset? source)
            => source is null ? slot is null : slot is GltfMapTexture map && map.IsUnchanged(source);
    }

    private sealed class GltfMapTexture : Texture
    {
        private readonly Texture2DAsset source;
        private readonly TextureLayout initialLayout;
        private readonly string initialColorSpace;

        internal GltfMapTexture(Texture2DAsset source)
        {
            this.source = source;
            var sampler = source.Sampler;
            magFilter = sampler.MagFilter == TextureFilter.Linear ? LinearFilter : NearestFilter;
            minFilter = (sampler.MinFilter, sampler.MipFilter) switch
            {
                (TextureFilter.Linear, TextureMipFilter.Linear) => LinearMipmapLinearFilter,
                (TextureFilter.Linear, TextureMipFilter.Nearest) => LinearMipmapNearestFilter,
                (TextureFilter.Nearest, TextureMipFilter.Linear) => NearestMipmapLinearFilter,
                (TextureFilter.Nearest, TextureMipFilter.Nearest) => NearestMipmapNearestFilter,
                (TextureFilter.Linear, _) => LinearFilter,
                _ => NearestFilter
            };
            wrapS = Wrap(sampler.WrapU);
            wrapT = Wrap(sampler.WrapV);
            generateMipmaps = source.GenerateMips;
            colorSpace = source.ColorSpace == TextureColorSpace.Srgb ? SRGBColorSpace : NoColorSpace;
            (initialLayout, initialColorSpace) = (Layout, colorSpace);
        }

        internal bool IsUnchanged(Texture2DAsset expected)
            => ReferenceEquals(source, expected) && Layout == initialLayout && colorSpace == initialColorSpace
            && !flipY && repeat.value == N.Vector2.One && offset.value == N.Vector2.Zero && center.value == N.Vector2.Zero
            && rotation == 0 && anisotropy == 1 && version == 0;

        private static Wrapping Wrap(TextureWrap mode) => mode switch
        {
            TextureWrap.Repeat => RepeatWrapping,
            TextureWrap.MirroredRepeat => MirroredRepeatWrapping,
            _ => ClampToEdgeWrapping
        };
    }
}
