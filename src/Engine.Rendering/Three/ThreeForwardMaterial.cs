using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    internal sealed partial class ThreeForwardMaterial
    {
        private const string Tint = "threeTint", Metalness = "threeMetalness", Roughness = "threeRoughness", Emission = "threeEmission";
        private readonly bool transparent;
        private readonly bool straightOutput;
        private readonly bool flat;
        private readonly bool mapped;
        private readonly bool srgbDataMap;
        private readonly bool wireframe;
        private readonly ThreeDisplay? display;
        private readonly bool perView;
        private readonly bool softSpotShadows;
        private readonly bool cascadeReceiver;
        internal bool RectangularShadows { get; init; }
        internal bool VolumeBackground { get; set; }
        private readonly bool instanceColor;
        internal MeshColorMaterial Material { get; }
        internal Texture? EnvironmentMap => (Material as MeshStandardMaterial)?.envMap;
        internal ForwardMaterial? Imported => (Material as MeshStandardMaterial)?.Imported;
        // Native glTF PBR draws have no per-material fog uniforms. When fog is
        // requested, the base-only subset can keep its original texture and sampler
        // on the named surface. Never drop a map or vertex color to use that path.
        private readonly bool importedFog;
        internal bool UsesNativeGltf => Imported is not null && !importedFog;

        internal ThreeForwardMaterial(MeshColorMaterial material, ThreeDisplay? display, bool perView, bool instanceColor = false, bool aoUv1 = false,
            bool sceneFog = false, bool softSpotShadows = false)
        {
            Material = material;
            importedFog = (sceneFog && material.fog || display is { BlendOnScreen: true }) && Imported is
                { Blend: ForwardMaterialBlend.Opaque, AlphaCutoff: null, PbrMaps: null, VertexColors: false };
            transparent = material.UsesTranslucentProgram;
            var blend = material.CaptureBlend();
            if (blend is not null && Imported is not null)
                throw new RenderContractException("THREE_BLEND_IMPORTED", "Apply explicit blending to a MeshStandardMaterial created by the scene.");
            straightOutput = blend is not null && !material.premultipliedAlpha;
            flat = material is MeshLitMaterial { flatShading: true };
            mapped = material.map is not null;
            srgbDataMap = material.map is DataTexture { colorSpace: SRGBColorSpace };
            wireframe = material.wireframe;
            this.display = display;
            this.perView = perView;
            this.softSpotShadows = softSpotShadows;
            cascadeReceiver = material is MeshLitMaterial { CascadeOwner: not null };
            if (cascadeReceiver && UsesNativeGltf)
                throw new RenderContractException("THREE_CSM_MATERIAL", "Use a scene-created MeshStandardMaterial for setupMaterial instead of a native glTF program.");
            this.instanceColor = instanceColor;
            this.aoUv1 = aoUv1;
            alphaTestVariant = Imported is null && material.alphaTest > 0;
            transmissionVariant = material is MeshPhysicalMaterial { transmission: > 0 };
            volumeVariant = transmissionVariant && material is MeshPhysicalMaterial { thickness: > 0 };
            anisotropyVariant = material is MeshPhysicalMaterial p && (p.anisotropy != 0 || p.anisotropyRotation != 0 || p.anisotropyMap is not null);
            if (display is { BlendOnScreen: true } && (UsesNativeGltf || transmissionVariant))
                throw new RenderContractException("THREE_ADDITIVE_LINEAR_MATERIAL",
                    "Screen blending of mapped additive billboards requires display-aware materials. Render transmission or glTF with extra maps to a linear target first.");
            if (transmissionVariant && blend is not null)
                throw UnsupportedProperty("MeshPhysicalMaterial.transmission with explicit blending", "Use the normal premultiplied transmission composition.");
            mapSlots = Imported is null ? ReadAuxiliarySlots() : [];
            // The compact map path samples numeric data as-is. Use the same RGB
            // transfer function and layout key as a Physical material for tagged data.
            ExpandedMapProgram = srgbDataMap && !UsesMaterialAdditions;
            cookedDataLayouts = CookDataMapLayouts();
        }

        internal readonly record struct ProgramShape(Type MaterialType, bool Transparent, bool StraightOutput, bool Flat, bool InstanceColor, bool CascadeReceiver,
            SourceKind? MapKind, RenderViewPlane MapPlane, TextureMipFilter Mip, bool Half, ThreeImageLayout? Image, string? Options, ThreeImageSampler? TargetSampler);

        internal ProgramShape Shape(ThreeTextureSource? map)
            => new(Material.GetType(), transparent, straightOutput, flat, instanceColor, cascadeReceiver, map?.Kind, map?.Plane ?? default,
                map?.Texture.SamplingMip ?? default,
                map?.Texture is DataTexture { IsHalf: true } ||
                    map is { Kind: SourceKind.NumericTarget, Texture: RenderTargetTexture target } && target.Target.type == HalfFloatType,
                (map?.Texture as ImageTexture)?.ImageLayout(), AdvancedShape(map?.Texture),
                map is { Kind: SourceKind.NumericTarget } ? ThreeImageSampler.For(map.Texture) : null);

        internal void SyncSampler(ShaderMaterial sampler)
        {
            var material = Material;
            if (!cascadeReceiver && material is MeshLitMaterial { CascadeOwner: not null })
                throw new RenderContractException("THREE_CSM_VARIANT", "Call csm.setupMaterial(material) in ThreeScene.Create() before Cook.");
            if (material is MeshStandardMaterial standard) standard.CheckImportedSlots();
            if (srgbDataMap != (material.map is DataTexture { colorSpace: SRGBColorSpace }))
                throw new RenderContractException("THREE_MATERIAL_VARIANT", "Material.map changed its DataTexture sRGB decoding after Cook.");
            CheckAdvancedMaterial(sampler);
            if (material.wireframe != wireframe)
                throw UnsupportedProperty(material.GetType().Name + ".wireframe changed after Cook",
                    "Create a wireframe and a filled material in ThreeScene.Create() and assign the one to draw to mesh.material.");
            _ = material.CaptureBlend();
            if (transparent != material.UsesTranslucentProgram || flat != (material is MeshLitMaterial { flatShading: true }) || mapped != (material.map is not null))
                throw UnsupportedProperty(material.GetType().Name + " changed transparent, flatShading or map presence after Cook",
                    "Create each material variant in ThreeScene.Create() and assign it to mesh.material.");
            if (Imported is null && material.map is { } map)
            {
                if (map is not (ImageTexture or DataTexture or RenderTargetTexture))
                    throw UnsupportedProperty(material.GetType().Name + ".map", "Use a TextureLoader image, DataTexture or color target texture.");
                sampler.uniforms["map"].value = map;
            }
        }

        internal ForwardRasterState Raster()
        {
            var material = Material;
            return new()
            {
                Side = material.side switch
                {
                    FrontSide => ForwardSide.Front, BackSide => ForwardSide.Back, DoubleSide => ForwardSide.Double,
                    _ => throw UnsupportedProperty(material.GetType().Name + ".side", "Use FrontSide, BackSide or DoubleSide.")
                },
                ShadowSide = ForwardShadowSide.ThreeJs,
                // Triangle edges 1 pixel wide (Vulkan polygon mode line), shaded by the same material.
                Wireframe = wireframe,
                DepthCompare = ForwardDepthCompare.LessOrEqual,
                DepthTest = material.depthTest ? null : false,
                DepthWrite = (!transmissionVariant || volumeVariant) && material.depthWrite,
                PolygonOffset = material.polygonOffset ? new ForwardPolygonOffset(
                    Finite(material.polygonOffsetFactor, "polygonOffsetFactor"), Finite(material.polygonOffsetUnits, "polygonOffsetUnits")) : null,
                ThreeAlphaToCoverage = material.alphaToCoverage,
                ColorBlend = material.CaptureBlend(),
                SortBackToFront = transparent && Imported is null
            };
        }

        internal ForwardMaterial Forward(string id, ForwardRasterState raster, Values values = default)
        {
            if (importedFog)
                return Imported! with
                {
                    Id = id, RasterState = raster, BaseColorLinear = N.Vector4.One, Metallic = 0, Roughness = 1,
                    EnvironmentIntensity = values.EnvironmentIntensity, MaterialEnvironment = values.Environment
                };
            if (Imported is { } imported)
                return imported with
                {
                    Id = id, RasterState = raster, BaseColorLinear = values.Color, EnvironmentIntensity = values.EnvironmentIntensity,
                    MaterialEnvironment = values.Environment,
                    AlphaCutoff = values.AlphaCutoff > 0 ? values.AlphaCutoff : imported.AlphaCutoff,
                    Metallic = values.Metal, Roughness = Math.Max(.045f, values.Rough),
                    // Even a base-color-only glTF material uses the same PBR
                    // lighting path before and after assigning an environment.
                    PbrMaps = (imported.PbrMaps ?? new()) with { EmissionColorLinear = values.Emissive, EmissionStrength = 1 }
                };
            return new(id, N.Vector4.One, 0, 1, [255, 255, 255, 255], new string('0', 64), "THREE." + Material.GetType().Name)
            {
                // Like ShaderMaterial, bind the blend together with the named
                // program before submitting the scene to Forward.
                RasterState = raster,
                EnvironmentIntensity = values.EnvironmentIntensity,
                MaterialEnvironment = values.Environment,
                ThreeAlphaTest = alphaTestVariant
            };
        }

        internal readonly record struct Values(N.Vector4 Color, float Metal, float Rough, N.Vector3 Emissive,
            N.Vector3 Specular, float Shininess, N.Vector3 FogColor, N.Vector4 FogSettings, float? EnvironmentIntensity,
            float AlphaCutoff, PbrValues? Pbr, ForwardEnvironment? Environment)
        {
            internal float CascadeGroup { get; init; }
        }

        internal Values ReadValues(ForwardDepthFogSettings? fog, float? cubeEnvironmentIntensity = null, ForwardEnvironment? environment = null)
        {
            var material = Material;
            var color = CheckedColor(material.color, "color");
            float opacity = Range(material.opacity, "opacity", 1);
            var standard = material as MeshStandardMaterial;
            var lit = material as MeshLitMaterial;
            var phong = material as MeshPhongMaterial;
            if (!material.fog) fog = null;
            var emission = lit is null ? N.Vector3.Zero : CheckedColor(lit.emissive, "emissive") * Range(lit.emissiveIntensity, "emissiveIntensity");
            if (!RenderMath.Finite(emission)) throw Invalid("emissiveIntensity");
            float alpha = Range(material.alphaTest, "alphaTest", 1);
            float? environmentIntensity = EnvironmentMap is not null || standard is { envMapIntensity: not 1 }
                ? Range(standard!.envMapIntensity, "envMapIntensity", 10000) : cubeEnvironmentIntensity;
            return new(new(color, transparent || Imported?.AlphaCutoff is not null || alpha > 0 ? opacity : 1), Range(standard?.metalness ?? 0, "metalness", 1),
                Range(standard?.roughness ?? 1, "roughness", 1), emission,
                phong is null ? N.Vector3.Zero : CheckedColor(phong.specular, "specular"), Range(phong?.shininess ?? 30, "shininess"),
                fog?.ColorLinear ?? N.Vector3.Zero, fog is { Mode: ForwardDepthFogMode.Range }
                    ? new(0, fog.Near, fog.Far, 0) : new(1, 0, 1, fog?.Density ?? 0),
                environmentIntensity, alpha, ReadPbrValues(standard), environment);
        }

        private N.Vector3 CheckedColor(Color? color, string property)
            => color is { value: var rgb } && RenderMath.Finite(rgb) && N.Vector3.Min(rgb, N.Vector3.Zero) == N.Vector3.Zero &&
                N.Vector3.Max(rgb, N.Vector3.One) == N.Vector3.One ? rgb : throw Invalid(property);

        private float Range(double value, string property, float max = float.MaxValue)
            => value >= 0 && value <= max ? (float)value : throw Invalid(property);

        private float Finite(double value, string property) => float.IsFinite((float)value) ? (float)value : throw Invalid(property);

        private RenderContractException Invalid(string property)
            => new("THREE_MATERIAL_VALUE", $"{Material.GetType().Name}.{property} is outside its supported finite range.");

        internal IEnumerable<(string Name, ThreeUniformValue Value)> UniformValues(Values values)
        {
            yield return (Tint, new(ShaderValueType.Float4, values.Color));
            if (cascadeReceiver) yield return (MaterialShaderAuthoring.ThreeCascadeGroup, new(ShaderValueType.Float, new(values.CascadeGroup, 0, 0, 0)));
            if (Material is MeshStandardMaterial)
            {
                yield return (Metalness, new(ShaderValueType.Float, new(values.Metal, 0, 0, 0)));
                yield return (Roughness, new(ShaderValueType.Float, new(values.Rough, 0, 0, 0)));
            }
            if (Material is MeshLitMaterial) yield return (Emission, new(ShaderValueType.Float3, new(values.Emissive, 0)));
            if (Material is MeshPhongMaterial)
            {
                yield return (MaterialShaderAuthoring.ClassicSpecularUniform, new(ShaderValueType.Float3, new(values.Specular, 0)));
                yield return (MaterialShaderAuthoring.ClassicShininessUniform, new(ShaderValueType.Float, new(values.Shininess, 0, 0, 0)));
            }
            yield return (MaterialShaderAuthoring.OutputFogColor, new(ShaderValueType.Float3, new(values.FogColor, 0)));
            yield return (MaterialShaderAuthoring.OutputFogSettings, new(ShaderValueType.Float4, values.FogSettings));
            if (alphaTestVariant) yield return (MaterialShaderAuthoring.ThreeAlphaTestUniform, new(ShaderValueType.Float, new(values.AlphaCutoff, 0, 0, 0)));
            foreach (var value in PbrUniformValues(values.Pbr)) yield return value;
        }

        internal ShaderProgram CookFragment(ThreeMaterialRecipe recipe)
        {
            bool advanced = UsesMaterialAdditions || ExpandedMapProgram;
            var g = advanced ? ThreeGlslMath.Graph() : new ShaderGraphBuilder(ShaderCapacity.DeviceBudget);
            var tint = g.Uniform<ShaderFloat4>(Tint, ShaderSemantic.LinearColor);
            if (cascadeReceiver) _ = g.Uniform<ShaderFloat>(MaterialShaderAuthoring.ThreeCascadeGroup);
            if (instanceColor)
                tint = g.Multiply(tint, g.Uniform<ShaderFloat4>("factor", ShaderSemantic.LinearColor));
            var rgba = tint;
            if (importedFog)
                rgba = g.Multiply(tint, g.Input<ShaderFloat4>("sampled", ShaderSemantic.LinearColor));
            else if (mapped && advanced)
            {
                var texel = SampleMap(recipe, g, "map", Material.map!, color: true).Texel;
                rgba = g.Multiply(tint, texel);
                if (!transparent && !alphaTestVariant) rgba = g.Compose(g.Rgb(rgba), g.Constant(1f));
            }
            else if (mapped)
            {
                var sampler = recipe.Sample!("map", g);
                var uv = g.Input<ShaderFloat2>("uv");
                if (sampler.ThreeTarget) uv = g.ToThreeTargetUv(uv);
                var texel = sampler.ThreeImage is { } image
                    ? SampleImage(g, sampler, image, uv)
                    : sampler.Binding.Kind == "texture2D" || sampler.Binding.ThreeSampler is not null
                        ? g.SampleImage(sampler, uv) : g.Sample(sampler, uv, g.Constant(0f));
                if (texel.Semantic != ShaderSemantic.LinearColor)
                {
                    g.EnsureNative(new("threeMapLinear", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                        [new("value", ShaderValueType.Float4)], "value", [ShaderStage.Fragment], ["float32"]));
                    texel = g.Call<ShaderFloat4>("threeMapLinear", null, ShaderValue.From(texel));
                }
                rgba = g.Multiply(tint, texel);
                if (!transparent && !alphaTestVariant) rgba = g.Compose(g.Rgb(rgba), g.Constant(1f));
            }
            if (HasMap("alphaMap"))
                rgba = g.Compose(g.Rgb(rgba), g.Multiply(g.Component(NumericTexel(g, rgba), 3), g.Component(SampleAuxiliary(recipe, g, "alphaMap").Texel, 1)));
            bool lit = Material is MeshLitMaterial;
            bool standard = Material is MeshStandardMaterial;
            var classic = Material switch
            {
                MeshPhongMaterial => ForwardClassicLighting.Phong,
                MeshLambertMaterial => ForwardClassicLighting.Lambert,
                MeshToonMaterial => ForwardClassicLighting.Toon,
                _ => (ForwardClassicLighting?)null
            };
            var zero = g.Constant(N.Vector3.Zero, ShaderSemantic.LinearColor);
            var normal = g.Input<ShaderFloat3>(flat ? MaterialShaderAuthoring.FlatNormalInput : "worldNormal", ShaderSemantic.WorldNormal);
            var surface = new ShaderMaterialSurface(rgba, standard ? g.Uniform<ShaderFloat>(Metalness) : g.Constant(0f),
                standard ? g.Uniform<ShaderFloat>(Roughness) : g.Constant(1f),
                lit ? g.Uniform<ShaderFloat3>(Emission, ShaderSemantic.LinearColor) : g.Rgb(rgba), normal)
            { GlslLit = lit, GlslOpaque = advanced && !lit && !transparent, ClassicLighting = classic, LightingRadiance = lit ? null : zero };
            if (standard && (mapSlots.Length != 0 || Material is MeshPhysicalMaterial)) surface = ApplyPbr(recipe, g, surface, normal);
            else if (lit && HasMap("emissiveMap"))
                surface = surface with { Emission = g.Multiply(surface.Emission, g.Rgb(SampleAuxiliary(recipe, g, "emissiveMap").Texel)) };

            // The classic toon response samples this row by name (MaterialShaderAuthoring.ClassicGradientMap).
            if (classic == ForwardClassicLighting.Toon && HasMap(MaterialShaderAuthoring.ClassicGradientMap))
                _ = recipe.Sample!(MaterialShaderAuthoring.ClassicGradientMap, g);
            if (classic == ForwardClassicLighting.Phong)
            {
                _ = g.Uniform<ShaderFloat3>(MaterialShaderAuthoring.ClassicSpecularUniform);
                _ = g.Uniform<ShaderFloat>(MaterialShaderAuthoring.ClassicShininessUniform);
            }
            _ = g.Uniform<ShaderFloat3>(MaterialShaderAuthoring.OutputFogColor);
            _ = g.Uniform<ShaderFloat4>(MaterialShaderAuthoring.OutputFogSettings);
            // Transparent entry names already include the blend and lighting prefixes.
            // Reuse the short stem for the soft receiver to stay inside the identifier limit.
            string stem = !transparent ? recipe.Id : straightOutput ? "" : "shade";
            bool lambert = standard && Imported is null;
            if (lambert)
                stem = (softSpotShadows ? MaterialShaderAuthoring.ThreeSoftLambertMarker :
                    RectangularShadows ? "" : MaterialShaderAuthoring.ThreeLambertMarker)
                    + (transparent ? "" : recipe.Id);
            else if (lit && softSpotShadows)
                stem = MaterialShaderAuthoring.ThreeSoftSpotMarker + (transparent ? "" : recipe.Id);
            if (VolumeBackground && !transparent && standard)
                stem = MaterialShaderAuthoring.ThreeBackdropMarker + stem;
            if (lit && RectangularShadows)
                stem = (lambert ? MaterialShaderAuthoring.RectangularLambertMarker : MaterialShaderAuthoring.RectangularShadowMarker) + stem;
            if (cascadeReceiver && !transparent) stem = MaterialShaderAuthoring.IndexedSunMarker + stem;
            string entry = stem + (display is { } output
                ? ThreeForwardFog.EntrySuffix(output, perView) : MaterialShaderAuthoring.OutputFogSuffix);
            if (transmissionVariant) entry = MaterialShaderAuthoring.ThreeTransmissionMarker + entry;
            if (alphaTestVariant)
            {
                _ = g.Uniform<ShaderFloat>(MaterialShaderAuthoring.ThreeAlphaTestUniform);
                entry = (Material.alphaToCoverage ? MaterialShaderAuthoring.ThreeCoverageMarker
                    : MaterialShaderAuthoring.ThreeAlphaTestMarker) + entry;
            }
            if (transparent)
                entry = MaterialShaderAuthoring.ForwardPremultipliedEntryPoint(
                    straightOutput ? MaterialShaderAuthoring.ThreeStraightBlendMarker + entry : entry, lit, classic);
            return g.BuildSurface(entry, surface, deviceMaterialAbi: true);
        }

        private static ShaderExpr<ShaderFloat4> SampleImage(ShaderGraphBuilder graph, ShaderSampled2D sampler,
            ThreeImageLayout image, ShaderExpr<ShaderFloat2> uv)
        {
            // TextureLoader Cook already linearizes sRGB texels before filtering and mip generation.
            var source = new ShaderSourceSpan("<three-map>", 1, 0, "map");
            var sampling = new ThreeImageSampling(graph, sampler, image, source);
            return sampling.SampleWithGradients(sampling.Transform(uv), graph.FragmentDerivativeX(uv, source), graph.FragmentDerivativeY(uv, source));
        }
    }
}
