using Engine.Rendering;
using N = System.Numerics;
using Rgba = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat4>;
using Scalar = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat>;
using Uv = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat2>;
using Vec3 = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat3>;

namespace Engine.Three;

public static partial class THREE
{
    internal sealed partial class ThreeForwardMaterial
    {
        private const string SecondaryUv = "threeAoUv";
        private string MapFactors => anisotropyVariant ? MaterialShaderAuthoring.ThreeAnisotropyFactors : "threeMapFactors";
        private const string Coat = "threeCoat", Film = "threeFilm", SpecularFactors = "threeSpecular",
            Optics = "threeOptics", Sheen = "threeSheen";
        private static readonly ShaderSourceSpan MapSource = new(MaterialShaderAuthoring.ThreePbrMapSource, 1, 1);
        private static readonly ShaderGlslVarying AoVarying = new(SecondaryUv, ShaderValueType.Float2, null, MapSource);
        private static readonly string[] StandardMaps = ["roughnessMap", "metalnessMap", "normalMap", "emissiveMap", "aoMap"];
        private static readonly string[] PhysicalMaps = ["clearcoatMap", "clearcoatRoughnessMap", "clearcoatNormalMap", "sheenColorMap",
            "sheenRoughnessMap", "transmissionMap", "specularIntensityMap", "specularColorMap", "iridescenceMap", "iridescenceThicknessMap", "anisotropyMap"];
        private readonly bool alphaTestVariant, transmissionVariant, volumeVariant, anisotropyVariant, aoUv1;
        private readonly string[] mapSlots;
        private Dictionary<string, ThreeImageLayout>? cookedDataLayouts;
        internal bool UsesSecondaryUv => aoUv1;
        internal bool UsesMaterialAdditions => alphaTestVariant || mapSlots.Length != 0 || Material is MeshPhysicalMaterial;
        internal bool ExpandedMapProgram { get; private set; }

        internal void EnableExpandedMapProgram()
        {
            if (UsesMaterialAdditions) return;
            ExpandedMapProgram = true;
            cookedDataLayouts = CookDataMapLayouts();
        }

        internal static bool UseSecondaryUv(MeshColorMaterial material, BufferGeometry geometry) =>
            material is MeshStandardMaterial { Imported: null, aoMap: not null } && geometry.getAttribute("uv1") is not null;

        internal sealed record PbrValues(N.Vector4 Maps, N.Vector4 Coat, N.Vector4 Film, N.Vector4 Specular,
            N.Vector4 Optics, N.Vector4 Sheen);

        private Texture? Map(string slot)
        {
            if (slot == "alphaMap") return Material.alphaMap;
            if (slot == "emissiveMap") return ((MeshLitMaterial)Material).emissiveMap;
            if (slot == MaterialShaderAuthoring.ClassicGradientMap) return ((MeshToonMaterial)Material).gradientMap;
            var standard = (MeshStandardMaterial)Material;
            if (standard is MeshPhysicalMaterial physical)
            {
                switch (slot)
                {
                    case "clearcoatMap": return physical.clearcoatMap;
                    case "clearcoatRoughnessMap": return physical.clearcoatRoughnessMap;
                    case "clearcoatNormalMap": return physical.clearcoatNormalMap;
                    case "sheenColorMap": return physical.sheenColorMap;
                    case "sheenRoughnessMap": return physical.sheenRoughnessMap;
                    case "transmissionMap": return physical.transmissionMap;
                    case "specularIntensityMap": return physical.specularIntensityMap;
                    case "specularColorMap": return physical.specularColorMap;
                    case "iridescenceMap": return physical.iridescenceMap;
                    case "iridescenceThicknessMap": return physical.iridescenceThicknessMap;
                    case "anisotropyMap": return physical.anisotropyMap;
                }
            }
            return slot switch
            {
                "roughnessMap" => standard.roughnessMap,
                "metalnessMap" => standard.metalnessMap,
                "normalMap" => standard.normalMap,
                "emissiveMap" => standard.emissiveMap,
                "aoMap" => standard.aoMap,
                _ => throw new InvalidOperationException(slot)
            };
        }

        private string[] ReadAuxiliarySlots()
        {
            List<string> names = [];
            if (Material.alphaMap is not null) names.Add("alphaMap");
            if (Material is MeshStandardMaterial)
                foreach (string slot in StandardMaps)
                    if (Map(slot) is not null) names.Add(slot);
            if (Material is MeshLitMaterial { emissiveMap: not null } and not MeshStandardMaterial) names.Add("emissiveMap");
            if (Material is MeshToonMaterial { gradientMap: not null }) names.Add(MaterialShaderAuthoring.ClassicGradientMap);
            if (Material is MeshPhysicalMaterial)
                foreach (string slot in PhysicalMaps)
                    if (Map(slot) is not null) names.Add(slot);
            return names.Count == 0 ? [] : names.ToArray();
        }

        internal void AddAuxiliarySamplers(Uniforms uniforms)
        {
            foreach (string slot in mapSlots) uniforms.Add(slot, new(Map(slot)!));
        }

        private bool HasMap(string slot) => Array.IndexOf(mapSlots, slot) >= 0;

        private void CheckAdvancedMaterial(ShaderMaterial sampler)
        {
            if (Imported is null && alphaTestVariant != (Material.alphaTest > 0))
                throw new RenderContractException("THREE_MATERIAL_VARIANT", $"{Material.GetType().Name}.alphaTest changed between zero and positive after Cook. Assign a cooked material variant.");
            if (transmissionVariant != (Material is MeshPhysicalMaterial { transmission: > 0 }))
                throw new RenderContractException("THREE_MATERIAL_VARIANT", "MeshPhysicalMaterial.transmission changed between zero and positive after Cook. Assign a cooked material variant.");
            if (Material is MeshStandardMaterial s)
            {
                Reject(s.bumpMap is not null, "bumpMap");
                Reject(s.bumpScale != 1, "bumpScale");
                Reject(s.displacementMap is not null, "displacementMap");
                Reject(s.displacementScale != 1, "displacementScale");
                Reject(s.displacementBias != 0, "displacementBias");
            }
            if (Material is MeshPhysicalMaterial p)
            {
                if (p.thickness != 0 && Range(p.thickness, "thickness") == 0) throw Invalid("thickness");
                Reject(!transmissionVariant && p.thickness != 0, "thickness without transmission");
                if (volumeVariant != (p.thickness > 0))
                    throw new RenderContractException("THREE_MATERIAL_VARIANT", "Changing between thin transmission and positive thickness requires a cooked material variant.");
                Reject(p.thicknessMap is not null, "thicknessMap");
                Reject(!double.IsPositiveInfinity(p.attenuationDistance), "attenuationDistance");
                Reject(p.attenuationColor?.value != N.Vector3.One, "attenuationColor");
                if (!(p.anisotropy >= 0 && p.anisotropy <= 1))
                    throw new RenderContractException("THREE_MATERIAL_VALUE", "MeshPhysicalMaterial.anisotropy must be finite and in [0, 1].");
                if (!double.IsFinite(p.anisotropyRotation)) throw Invalid("anisotropyRotation");
                if (!anisotropyVariant && p.anisotropy != 0)
                    throw new RenderContractException("THREE_MATERIAL_VARIANT", "Set MeshPhysicalMaterial.anisotropy, anisotropyRotation or anisotropyMap before Cook to animate the strength.");
                if (p.anisotropyMap is DataTexture { colorSpace: SRGBColorSpace })
                    throw new RenderContractException("THREE_MATERIAL_MAP_COLOR_SPACE", "MeshPhysicalMaterial.anisotropyMap reads numeric RG direction and B strength. Use NoColorSpace.");
                Reject(p.dispersion != 0, "dispersion");
            }
            if (Imported is not null)
            {
                Reject(Material.alphaMap is not null, "alphaMap on a GLTFLoader material");
                return;
            }
            bool hasStandardMaps = Material is MeshStandardMaterial standard && (standard.roughnessMap is not null ||
                standard.metalnessMap is not null || standard.normalMap is not null || standard.emissiveMap is not null || standard.aoMap is not null) ||
                Material is MeshLitMaterial { emissiveMap: not null } || Material is MeshToonMaterial { gradientMap: not null };
            if (mapSlots.Length == 0 && cookedDataLayouts is null && Material.alphaMap is null && !hasStandardMaps && Material is not MeshPhysicalMaterial)
                return;
            if (cookedDataLayouts?.TryGetValue("map", out var baseLayout) == true &&
                Material.map is DataTexture baseData && DataMapLayout(baseData) != baseLayout)
                throw new RenderContractException("THREE_MATERIAL_VARIANT", "Material.map changed its DataTexture UV transform or color space after Cook.");
            CheckMap("alphaMap");
            if (Material is MeshStandardMaterial)
                foreach (string slot in StandardMaps) CheckMap(slot);
            else if (Material is MeshLitMaterial) CheckMap("emissiveMap");
            if (Material is MeshToonMaterial) CheckMap(MaterialShaderAuthoring.ClassicGradientMap);
            if (Material is MeshPhysicalMaterial)
                foreach (string slot in PhysicalMaps) CheckMap(slot);

            void Reject(bool supplied, string property)
            {
                if (supplied) throw new RenderContractException("THREE_MATERIAL_PARAMETER", $"{Material.GetType().Name}.{property} is unsupported in the Three Forward material.");
            }
            void CheckMap(string slot)
            {
                var texture = Map(slot);
                if ((texture is not null) != sampler.uniforms.ContainsKey(slot))
                    throw new RenderContractException("THREE_MATERIAL_VARIANT", $"{Material.GetType().Name}.{slot} presence changed after Cook. Assign a cooked material variant.");
                if (texture is null) return;
                if (texture is not (DataTexture or ImageTexture or RenderTargetTexture))
                    throw new RenderContractException("THREE_MATERIAL_MAP", $"{Material.GetType().Name}.{slot} requires a DataTexture, TextureLoader image or color target texture.");
                if (texture is ImageTexture { colorSpace: SRGBColorSpace } && !ColorMap(slot))
                    throw new RenderContractException("THREE_MATERIAL_MAP_COLOR_SPACE", $"{Material.GetType().Name}.{slot} reads numeric channels. Set the image to NoColorSpace.");
                if (cookedDataLayouts?.TryGetValue(slot, out var dataLayout) == true && texture is DataTexture data && DataMapLayout(data) != dataLayout)
                    throw new RenderContractException("THREE_MATERIAL_VARIANT", $"{Material.GetType().Name}.{slot} changed its DataTexture UV transform or color space after Cook.");
                sampler.uniforms[slot].value = texture;
            }
        }

        private static bool ColorMap(string slot) => slot is "emissiveMap" or "specularColorMap" or "sheenColorMap";

        private ThreeImageLayout DataMapLayout(DataTexture texture)
            => new(texture.Layout, texture.colorSpace, texture.flipY, texture.repeat.value, texture.offset.value, texture.center.value,
                Finite(texture.rotation, "DataTexture.rotation"), (int)texture.anisotropy);

        private Dictionary<string, ThreeImageLayout>? CookDataMapLayouts()
        {
            Dictionary<string, ThreeImageLayout>? layouts = null;
            if (Material.map is DataTexture color && (UsesMaterialAdditions || ExpandedMapProgram))
                (layouts ??= new()).Add("map", DataMapLayout(color));
            foreach (string slot in mapSlots)
                if (Map(slot) is DataTexture texture) (layouts ??= new()).Add(slot, DataMapLayout(texture));
            return layouts;
        }

        private string? AdvancedShape(Texture? map)
        {
            if (!UsesMaterialAdditions && !ExpandedMapProgram) return null;
            var baseLayout = map is DataTexture dataMap ? (dataMap.type, dataMap.format, DataMapLayout(dataMap)).ToString() : map?.colorSpace;
            return (anisotropyVariant ? "anisotropic/" : "") + $"{alphaTestVariant}/{Material.alphaToCoverage}/{transmissionVariant}/{volumeVariant}/{aoUv1}/{baseLayout}:" + string.Join(";", mapSlots.Select(slot =>
            {
                var texture = Map(slot)!;
                return (slot, texture.GetType(), texture.colorSpace, texture.Layout,
                    texture is DataTexture data ? (data.type, data.format, DataMapLayout(data)) : default,
                    (texture as ImageTexture)?.ImageLayout(), (texture as RenderTargetTexture)?.Target.type).ToString();
            }));
        }

        private PbrValues? ReadPbrValues(MeshStandardMaterial? material)
        {
            if (material is null || Imported is not null || mapSlots.Length == 0 && material is not MeshPhysicalMaterial) return null;
            var maps = new N.Vector4(Scale(material.normalScale, "normalScale"), Range(material.aoMapIntensity, "aoMapIntensity", 1), 0);
            if (material is not MeshPhysicalMaterial p) return new(maps, default, default, default, default, default);
            if (p.iridescenceThicknessRange is not [double minimum, double maximum] || minimum < 0 || maximum < minimum)
                throw Invalid("iridescenceThicknessRange");
            var coat = new N.Vector4(Range(p.clearcoat, "clearcoat", 1), Range(p.clearcoatRoughness, "clearcoatRoughness", 1),
                volumeVariant ? Range(p.thickness, "thickness") : 0, Range(p.anisotropy, "anisotropy", 1));
            var film = new N.Vector4(Range(p.iridescence, "iridescence", 1), Ior(p.iridescenceIOR, "iridescenceIOR"),
                Range(minimum, "iridescenceThicknessRange"), Range(maximum, "iridescenceThicknessRange"));
            var specular = new N.Vector4(CheckedColor(p.specularColor, "specularColor"), Range(p.specularIntensity, "specularIntensity", 1));
            var optics = new N.Vector4(Ior(p.ior, "ior"), Range(p.transmission, "transmission", 1), 0, 0);
            var coatScale = Scale(p.clearcoatNormalScale, "clearcoatNormalScale");
            optics.Z = coatScale.X;
            optics.W = coatScale.Y;
            var sheen = new N.Vector4(CheckedColor(p.sheenColor, "sheenColor") * Range(p.sheen, "sheen", 1), Range(p.sheenRoughness, "sheenRoughness", 1));
            // The two spare lanes keep the material uniform budget unchanged, including volume.
            maps.W = Finite(Math.IEEERemainder(p.anisotropyRotation, Math.Tau), "anisotropyRotation");
            return new(maps, coat, film, specular, optics, sheen);
        }

        private N.Vector2 Scale(Vector2? value, string name) => value is null ? throw Invalid(name) : new(Finite(value.x, name), Finite(value.y, name));
        private float Ior(double value, string name) => value >= 1 ? Range(value, name) : throw Invalid(name);

        private IEnumerable<(string Name, ThreeUniformValue Value)> PbrUniformValues(PbrValues? values)
        {
            if (values is null) yield break;
            if (UsesMapFactors) yield return (MapFactors, new(ShaderValueType.Float4, values.Maps));
            if (Material is not MeshPhysicalMaterial) yield break;
            yield return (Coat, new(ShaderValueType.Float4, values.Coat));
            yield return (Film, new(ShaderValueType.Float4, values.Film));
            yield return (SpecularFactors, new(ShaderValueType.Float4, values.Specular));
            yield return (Optics, new(ShaderValueType.Float4, values.Optics));
            yield return (Sheen, new(ShaderValueType.Float4, values.Sheen));
        }

        private bool UsesMapFactors => anisotropyVariant || HasMap("normalMap") || HasMap("aoMap");

        internal ShaderProgram CookVertex()
        {
            if (!aoUv1) return MaterialShaderAuthoring.Vertex();
            var graph = ThreeGlslMath.Graph();
            var position = graph.Input<ShaderFloat3>("position");
            var normal = graph.Input<ShaderFloat3>("normal");
            var uv1 = graph.VertexAttribute<ShaderFloat2>("uv1");
            return graph.BuildVertex(new(position, normal) { Source = MapSource, Varyings = [(AoVarying, ShaderValue.From(uv1))] });
        }

        private ShaderMaterialSurface ApplyPbr(ThreeMaterialRecipe recipe, ShaderGraphBuilder g, ShaderMaterialSurface surface, Vec3 geometricNormal)
        {
            Scalar Multiplier(string slot, int channel) => HasMap(slot) ? g.Component(SampleAuxiliary(recipe, g, slot).Texel, channel) : g.Constant(1f);
            Rgba? maps = UsesMapFactors ? g.Uniform<ShaderFloat4>(MapFactors) : null;
            if (maps is { } factors && HasMap("normalMap"))
                surface = surface with { Normal = MapNormal(recipe, g, "normalMap", geometricNormal, g.Component(factors, 0), g.Component(factors, 1)) };
            if (HasMap("roughnessMap") || HasMap("metalnessMap"))
            {
                // The glTF Forward path uses the same ORM channels. An independently absent slot leaves that factor alone.
                surface = surface with { Roughness = g.Saturate(g.Multiply(surface.Roughness, Multiplier("roughnessMap", 1))),
                    Metallic = g.Saturate(g.Multiply(surface.Metallic, Multiplier("metalnessMap", 2))) };
            }
            if (HasMap("emissiveMap")) surface = surface with { Emission = g.Multiply(surface.Emission, g.Rgb(SampleAuxiliary(recipe, g, "emissiveMap").Texel)) };
            var occlusion = maps is { } occlusionFactors && HasMap("aoMap")
                ? g.Lerp(g.Constant(1f), g.Saturate(Multiplier("aoMap", 0)), g.Component(occlusionFactors, 2)) : g.Constant(1f);
            if (Material is not MeshPhysicalMaterial)
                return HasMap("aoMap") ? surface with { ThreePbrFactors = g.Vector2(occlusion, g.Constant(0f)) } : surface;

            var coat = g.Uniform<ShaderFloat4>(Coat);
            var film = g.Uniform<ShaderFloat4>(Film);
            var specular = g.Uniform<ShaderFloat4>(SpecularFactors);
            var optics = g.Uniform<ShaderFloat4>(Optics);
            var sheen = g.Uniform<ShaderFloat4>(Sheen);
            var coatNormal = HasMap("clearcoatNormalMap")
                ? MapNormal(recipe, g, "clearcoatNormalMap", geometricNormal, g.Component(optics, 2), g.Component(optics, 3)) : geometricNormal;
            var filmMaximum = g.Component(film, 3);
            var thickness = HasMap("iridescenceThicknessMap") ? g.Lerp(g.Component(film, 2), filmMaximum, Multiplier("iridescenceThicknessMap", 1)) : filmMaximum;
            bool samplesTransmission = transmissionVariant || HasMap("transmissionMap");
            var transmission = samplesTransmission ? g.Saturate(g.Multiply(g.Component(optics, 1), Multiplier("transmissionMap", 0))) : g.Constant(0f);
            Rgba? volumeSpecular = null;
            if (volumeVariant)
            {
                volumeSpecular = ModulateColor(specular, "specularColorMap", "specularIntensityMap");
                surface = AddRefractedLight(g, surface, g.Component(optics, 0), g.Component(coat, 2), transmission, volumeSpecular.Value);
            }
            Scalar? strength = null, rotation = null, frameStrength = null;
            if (anisotropyVariant)
            {
                frameStrength = strength = g.Component(coat, 3);
                rotation = g.Component(maps!.Value, 3);
                if (HasMap("anisotropyMap"))
                {
                    // Forward expects a polar angle. A zero-length direction has no preferred axis.
                    var texel = SampleAuxiliary(recipe, g, "anisotropyMap").Texel;
                    var x = g.Subtract(g.Component(texel, 0), g.Constant(.5f));
                    var y = g.Subtract(g.Component(texel, 1), g.Constant(.5f));
                    var directed = g.Less(g.Constant(0f), g.Add(g.Multiply(x, x), g.Multiply(y, y)));
                    frameStrength = g.Select(directed, strength.Value, g.Constant(0f));
                    strength = g.Saturate(g.Multiply(frameStrength.Value, g.Component(texel, 2)));
                    var angle = g.Add(rotation.Value, g.Atan2(y, g.Select(directed, x, g.Constant(1f))));
                    // r180 keeps the tangent frame at zero blue, with direction along U.
                    rotation = g.Select(g.Less(g.Constant(0f), strength.Value), angle, g.Constant(0f));
                }
            }
            return surface with
            {
                ThreePbrFactors = HasMap("aoMap") || samplesTransmission ? g.Vector2(occlusion, transmission) : null,
                GlslPhysical = new(
                    g.Vector4(g.Saturate(g.Multiply(g.Component(coat, 0), Multiplier("clearcoatMap", 0))),
                        g.Saturate(g.Multiply(g.Component(coat, 1), Multiplier("clearcoatRoughnessMap", 1))), strength ?? g.Constant(0f), rotation ?? g.Constant(0f)),
                    coatNormal,
                    g.Vector4(g.Saturate(g.Multiply(g.Component(film, 0), Multiplier("iridescenceMap", 0))), g.Component(film, 1), thickness, frameStrength ?? g.Constant(0f)),
                    volumeSpecular ?? ModulateColor(specular, "specularColorMap", "specularIntensityMap"), g.Component(optics, 0),
                    ModulateColor(sheen, "sheenColorMap", "sheenRoughnessMap"))
            };

            Rgba ModulateColor(Rgba value, string colorSlot, string alphaSlot)
            {
                var rgb = g.Rgb(value);
                if (HasMap(colorSlot)) rgb = g.Multiply(rgb, g.Rgb(NumericTexel(g, SampleAuxiliary(recipe, g, colorSlot).Texel)));
                return g.Compose(rgb, g.Saturate(g.Multiply(g.Component(value, 3), Multiplier(alphaSlot, 3))));
            }
        }

        private (Rgba Texel, Uv Coordinate) SampleAuxiliary(ThreeMaterialRecipe recipe, ShaderGraphBuilder g, string slot)
            => SampleMap(recipe, g, slot, Map(slot)!, ColorMap(slot));

        private (Rgba Texel, Uv Coordinate) SampleMap(ThreeMaterialRecipe recipe, ShaderGraphBuilder g, string slot, Texture texture, bool color)
        {
            var sampler = recipe.Sample!(slot, g);
            Uv uv;
            if (slot == "aoMap" && aoUv1)
            {
                uv = g.ReuseInput<ShaderFloat2>(SecondaryUv, ShaderSemantic.None);
                g.NoteGlslVaryings([AoVarying with { NodeId = uv.NodeId }]);
            }
            else uv = g.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None);
            if (sampler.ThreeTarget) uv = g.ToThreeTargetUv(uv);
            if (sampler.ThreeImage is { } image) uv = new ThreeImageSampling(g, sampler, image, MapSource).Transform(uv);
            else if (texture is DataTexture data) uv = new ThreeImageSampling(g, sampler, DataMapLayout(data), MapSource).Transform(uv);
            var texel = sampler.Binding.ThreeSampler is not null || sampler.Binding.Kind == "texture2D" ? g.SampleImage(sampler, uv, MapSource)
                : g.Sample(sampler, uv, g.Constant(0f), MapSource);
            return (color ? LinearTexel(g, texel, texture is DataTexture { colorSpace: SRGBColorSpace }) : NumericTexel(g, texel), uv);
        }

        private static Rgba NumericTexel(ShaderGraphBuilder g, Rgba texel)
        {
            if (texel.Semantic == ShaderSemantic.None) return texel;
            const string conversion = "threePbrNumericChannels";
            g.EnsureNative(new(conversion, ShaderValueType.Float4, ShaderSemantic.None,
                [new("value", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "value", [ShaderStage.Fragment], ["float32"]));
            return g.Call<ShaderFloat4>(conversion, MapSource, ShaderValue.From(texel));
        }

        private static Rgba LinearTexel(ShaderGraphBuilder g, Rgba texel, bool decodeSrgb)
        {
            if (texel.Semantic == ShaderSemantic.LinearColor && !decodeSrgb) return texel;
            string function = decodeSrgb ? "threePbrDecodeSrgb" : "threePbrLinear";
            g.EnsureNative(new(function, ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("value", ShaderValueType.Float4)],
                decodeSrgb ? "float4(lerp(value.rgb / 12.92, pow((max(value.rgb, 0.0) + 0.055) / 1.055, 2.4), step(0.04045, value.rgb)), value.w)" : "value",
                [ShaderStage.Fragment], ["float32"]));
            return g.Call<ShaderFloat4>(function, MapSource, ShaderValue.From(texel));
        }

        private Vec3 MapNormal(ThreeMaterialRecipe recipe, ShaderGraphBuilder g, string slot, Vec3 normal, Scalar scaleX, Scalar scaleY)
        {
            var (texel, uv) = SampleAuxiliary(recipe, g, slot);
            var position = g.ReuseInput<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
            g.EnsureNative(new("threePbrWorldCoordinates", ShaderValueType.Float3, ShaderSemantic.None,
                [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "point", [ShaderStage.Fragment], ["float32"]));
            var world = g.Call<ShaderFloat3>("threePbrWorldCoordinates", MapSource, ShaderValue.From(position));
            var dx = g.FragmentDerivativeX(world, MapSource);
            var dy = g.FragmentDerivativeY(world, MapSource);
            var du = g.FragmentDerivativeX(uv, MapSource);
            var dv = g.FragmentDerivativeY(uv, MapSource);
            // The same cotangent frame as the Forward glTF normal path, using the authored UV orientation.
            g.EnsureNative(new("threePbrCotangent", ShaderValueType.Float3, ShaderSemantic.None,
                [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("dx", ShaderValueType.Float3), new("dy", ShaderValueType.Float3),
                    new("u", ShaderValueType.Float), new("v", ShaderValueType.Float)],
                "cross(dy, n) * u + cross(n, dx) * v", [ShaderStage.Fragment], ["float32"]));
            g.EnsureNative(new("threePbrMappedNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
                [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("t", ShaderValueType.Float3), new("b", ShaderValueType.Float3),
                    new("m", ShaderValueType.Float3)],
                "max(dot(t,t),dot(b,b)) > 1e-20 ? n*m.z + (t*m.x+b*m.y)*rsqrt(max(dot(t,t),dot(b,b))) : n", [ShaderStage.Fragment], ["float32"]));
            Vec3 Axis(int channel) => g.Call<ShaderFloat3>("threePbrCotangent", MapSource, ShaderValue.From(normal), ShaderValue.From(dx), ShaderValue.From(dy),
                ShaderValue.From(g.Component(du, channel)), ShaderValue.From(g.Component(dv, channel)));
            Scalar Decode(int channel) => g.Subtract(g.Multiply(g.Component(texel, channel), g.Constant(2f)), g.Constant(1f));
            var mapped = g.Vector3(g.Multiply(Decode(0), scaleX), g.Multiply(Decode(1), scaleY), Decode(2));
            return g.Call<ShaderFloat3>("threePbrMappedNormal", MapSource, ShaderValue.From(normal), ShaderValue.From(Axis(0)),
                ShaderValue.From(Axis(1)), ShaderValue.From(mapped));
        }
    }
}
