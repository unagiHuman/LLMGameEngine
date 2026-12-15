using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Assets;

internal sealed partial class GltfReader
{
    internal const string TextureTransformExtension = "KHR_texture_transform";
    internal const string EmissiveStrengthExtension = "KHR_materials_emissive_strength";
    internal const string UnlitExtension = "KHR_materials_unlit";
    internal const string IorExtension = "KHR_materials_ior";
    internal const string SpecularExtension = "KHR_materials_specular";
    internal const string TransmissionExtension = "KHR_materials_transmission";
    internal const string VolumeExtension = "KHR_materials_volume";
    internal const string SheenExtension = "KHR_materials_sheen";
    internal const string AnisotropyExtension = "KHR_materials_anisotropy";
    internal const string IridescenceExtension = "KHR_materials_iridescence";
    internal const string ClearcoatExtension = "KHR_materials_clearcoat";
    internal const string BasisTextureExtension = "KHR_texture_basisu";

    internal static ForwardClearcoat? ReadClearcoat(JsonElement extensions, string path,
        Func<GltfTextureInfo?, string, TextureColorSpace, ForwardMaterialMap?>? map, int textureCount)
    {
        if (!extensions.TryGetProperty(ClearcoatExtension, out var value)) return null;
        string coatPath = path + ".extensions." + ClearcoatExtension;
        if (value.ValueKind != JsonValueKind.Object)
            Fail("GLTF_MATERIAL_CLEARCOAT", coatPath, "Expected an object.");
        float amount = Number(value, "clearcoatFactor", 0);
        float roughness = Number(value, "clearcoatRoughnessFactor", 0);
        if (amount is < 0 or > 1 || roughness is < 0 or > 1)
            Fail("GLTF_MATERIAL_CLEARCOAT", coatPath, "Factors must be in [0,1].");
        var amountTexture = map is null ? null : ReadTextureInfo(value, "clearcoatTexture", textureCount);
        var roughnessTexture = map is null ? null : ReadTextureInfo(value, "clearcoatRoughnessTexture", textureCount);
        var normalTexture = map is null ? null : ReadTextureInfo(value, "clearcoatNormalTexture", textureCount, "scale");
        return new(amount, roughness)
        {
            AmountMap = map?.Invoke(amountTexture, "clearcoat", TextureColorSpace.Data),
            RoughnessMap = map?.Invoke(roughnessTexture, "clearcoatRoughness", TextureColorSpace.Data),
            NormalMap = map?.Invoke(normalTexture, "clearcoatNormal", TextureColorSpace.Data),
            NormalScale = normalTexture is null ? null : new Vector2(normalTexture.Scale)
        };
    }

    internal static ForwardDielectricSpecular? ReadDielectricSpecular(JsonElement extensions, string path,
        Func<GltfTextureInfo?, string, TextureColorSpace, ForwardMaterialMap?>? map, int textureCount)
    {
        bool hasIor = extensions.TryGetProperty(IorExtension, out var iorValue);
        bool hasSpecular = extensions.TryGetProperty(SpecularExtension, out var specular);
        if (!hasIor && !hasSpecular) return null;
        if (hasIor && iorValue.ValueKind != JsonValueKind.Object)
            Fail("GLTF_MATERIAL_IOR", path + ".extensions." + IorExtension, "Expected an object.");
        string specularPath = path + ".extensions." + SpecularExtension;
        if (hasSpecular && specular.ValueKind != JsonValueKind.Object)
            Fail("GLTF_MATERIAL_SPECULAR", specularPath, "Expected an object.");
        float ior = hasIor ? Number(iorValue, "ior", 1.5f) : 1.5f;
        float intensity = hasSpecular ? Number(specular, "specularFactor", 1) : 1;
        float[] color = hasSpecular ? Vector(specular, "specularColorFactor", 3, [1, 1, 1]) : [1, 1, 1];
        if (ior < 1) Fail("GLTF_MATERIAL_IOR", path + ".extensions." + IorExtension + ".ior", "IOR must be at least one.");
        if (intensity is < 0 or > 1 || color.Any(value => value is < 0 or > 1))
            Fail("GLTF_MATERIAL_SPECULAR", specularPath, "Factors must be in [0,1].");
        var intensityTexture = map is not null && hasSpecular ? ReadTextureInfo(specular, "specularTexture", textureCount) : null;
        var colorTexture = map is not null && hasSpecular ? ReadTextureInfo(specular, "specularColorTexture", textureCount) : null;
        return new()
        {
            Ior = ior, Intensity = intensity, ColorLinear = new(color[0], color[1], color[2]),
            IntensityMap = map?.Invoke(intensityTexture, "specularIntensity", TextureColorSpace.Data),
            ColorMap = map?.Invoke(colorTexture, "specularColor", TextureColorSpace.Srgb)
        };
    }

    internal static ForwardTransmission? ReadTransmission(JsonElement extensions, string path,
        Func<GltfTextureInfo?, string, TextureColorSpace, ForwardMaterialMap?>? map, int textureCount)
    {
        bool hasAmount = extensions.TryGetProperty(TransmissionExtension, out var transmission);
        bool hasVolume = extensions.TryGetProperty(VolumeExtension, out var volume);
        if (!hasAmount && !hasVolume) return null;
        string transmissionPath = path + ".extensions." + TransmissionExtension;
        string volumePath = path + ".extensions." + VolumeExtension;
        if (hasAmount && transmission.ValueKind != JsonValueKind.Object)
            Fail("GLTF_MATERIAL_TRANSMISSION", transmissionPath, "Expected an object.");
        if (hasVolume && volume.ValueKind != JsonValueKind.Object)
            Fail("GLTF_MATERIAL_VOLUME", volumePath, "Expected an object.");
        float amount = hasAmount ? Number(transmission, "transmissionFactor", 0) : 0;
        if (amount is < 0 or > 1)
            Fail("GLTF_MATERIAL_TRANSMISSION", transmissionPath, "Factor must be in [0,1].");
        float thickness = hasVolume ? Number(volume, "thicknessFactor", 0) : 0;
        float distance = hasVolume && volume.TryGetProperty("attenuationDistance", out _)
            ? Number(volume, "attenuationDistance", 0) : float.PositiveInfinity;
        float[] color = hasVolume ? Vector(volume, "attenuationColor", 3, [1, 1, 1]) : [1, 1, 1];
        if (thickness < 0 || distance <= 0 || color.Any(channel => channel is < 0 or > 1))
            Fail("GLTF_MATERIAL_VOLUME", volumePath, "Expected nonnegative thickness, positive distance and color in [0,1].");
        var amountMap = hasAmount ? ReadTextureInfo(transmission, "transmissionTexture", textureCount) : null;
        var thicknessMap = hasVolume ? ReadTextureInfo(volume, "thicknessTexture", textureCount) : null;
        return new(amount, thickness)
        {
            AttenuationDistance = distance,
            AttenuationColorLinear = new(color[0], color[1], color[2]),
            AmountMap = map?.Invoke(amountMap, "transmission", TextureColorSpace.Data),
            ThicknessMap = map?.Invoke(thicknessMap, "thickness", TextureColorSpace.Data)
        };
    }

    internal static ForwardSheen? ReadSheen(JsonElement extensions, string path,
        Func<GltfTextureInfo?, string, TextureColorSpace, ForwardMaterialMap?>? map, int textureCount)
    {
        if (!extensions.TryGetProperty(SheenExtension, out var sheen)) return null;
        string sheenPath = path + ".extensions." + SheenExtension;
        if (sheen.ValueKind != JsonValueKind.Object) Fail("GLTF_MATERIAL_SHEEN", sheenPath, "Expected an object.");
        float roughness = Number(sheen, "sheenRoughnessFactor", 0);
        float[] color = Vector(sheen, "sheenColorFactor", 3, [0, 0, 0]);
        if (roughness is < 0 or > 1 || color.Any(channel => channel is < 0 or > 1))
            Fail("GLTF_MATERIAL_SHEEN", sheenPath, "Factors must be in [0,1].");
        var colorMap = ReadTextureInfo(sheen, "sheenColorTexture", textureCount);
        var roughnessMap = ReadTextureInfo(sheen, "sheenRoughnessTexture", textureCount);
        return new(1, new(color[0], color[1], color[2]), roughness)
        {
            ColorMap = map?.Invoke(colorMap, "sheenColor", TextureColorSpace.Srgb),
            RoughnessMap = map?.Invoke(roughnessMap, "sheenRoughness", TextureColorSpace.Data)
        };
    }

    internal static ForwardAnisotropy? ReadAnisotropy(JsonElement extensions, string path,
        Func<GltfTextureInfo?, string, TextureColorSpace, ForwardMaterialMap?>? map, int textureCount)
    {
        if (!extensions.TryGetProperty(AnisotropyExtension, out var value)) return null;
        string extensionPath = path + ".extensions." + AnisotropyExtension;
        if (value.ValueKind != JsonValueKind.Object)
            Fail("GLTF_MATERIAL_ANISOTROPY", extensionPath, "Expected an object.");
        float strength = Number(value, "anisotropyStrength", 0);
        float rotation = Number(value, "anisotropyRotation", 0);
        if (strength is < 0 or > 1)
            Fail("GLTF_MATERIAL_ANISOTROPY", extensionPath, "Strength must be in [0,1].");
        var texture = map is null ? null : ReadTextureInfo(value, "anisotropyTexture", textureCount);
        return new(strength, rotation) { Map = map?.Invoke(texture, "anisotropy", TextureColorSpace.Data) };
    }

    internal static ForwardIridescence? ReadIridescence(JsonElement extensions, string path,
        Func<GltfTextureInfo?, string, TextureColorSpace, ForwardMaterialMap?>? map, int textureCount)
    {
        if (!extensions.TryGetProperty(IridescenceExtension, out var value)) return null;
        string extensionPath = path + ".extensions." + IridescenceExtension;
        if (value.ValueKind != JsonValueKind.Object)
            Fail("GLTF_MATERIAL_IRIDESCENCE", extensionPath, "Expected an object.");
        float amount = Number(value, "iridescenceFactor", 0);
        float ior = Number(value, "iridescenceIor", 1.3f);
        float minimum = Number(value, "iridescenceThicknessMinimum", 100);
        float maximum = Number(value, "iridescenceThicknessMaximum", 400);
        if (amount is < 0 or > 1 || ior < 1 || minimum < 0 || maximum < minimum)
            Fail("GLTF_MATERIAL_IRIDESCENCE", extensionPath, "Expected an amount in [0,1], IOR >= 1 and ordered nonnegative thicknesses.");
        var amountTexture = map is null ? null : ReadTextureInfo(value, "iridescenceTexture", textureCount);
        var thicknessTexture = map is null ? null : ReadTextureInfo(value, "iridescenceThicknessTexture", textureCount);
        return new(amount, ior, minimum, maximum)
        {
            AmountMap = map?.Invoke(amountTexture, "iridescence", TextureColorSpace.Data),
            ThicknessMap = map?.Invoke(thicknessTexture, "iridescenceThickness", TextureColorSpace.Data)
        };
    }

    private GltfTextureAsset[] ReadTextures()
    {
        var images = Array(root, "images", Capacity(128, 32));
        var values = Array(root, "textures", Capacity(256, 32));
        var decoded = new ImageAsset[images.Length];
        var sources = new int[values.Length];
        var ignoredBasisImages = new HashSet<int>();
        for (int i = 0; i < values.Length; i++)
        {
            string path = $"textures[{i}]";
            var texture = values[i];
            if (texture.TryGetProperty("extensions", out var extensions) && extensions.TryGetProperty(BasisTextureExtension, out var basis))
            {
                string extensionPath = path + ".extensions." + BasisTextureExtension;
                int basisImage = Integer(basis, "source", 0, images.Length - 1);
                if (!texture.TryGetProperty("source", out _))
                    Fail("GLTF_TEXTURE_BASISU_TRANSCODER_REQUIRED", extensionPath, "Supply a PNG or JPEG fallback or use a Basis Universal transcoder.");
                ignoredBasisImages.Add(basisImage);
                diagnostics.Add(new("GLTF_TEXTURE_BASISU_FALLBACK", extensionPath, $"Using the uncompressed source for {path}."));
            }
            sources[i] = Integer(texture, "source", 0, decoded.Length - 1);
        }
        ignoredBasisImages.ExceptWith(sources);
        for (int i = 0; i < images.Length; i++)
        {
            if (ignoredBasisImages.Contains(i)) continue;
            byte[] bytes; string path = $"images[{i}]";
            bool uri = images[i].TryGetProperty("uri", out var uriJson), buffer = images[i].TryGetProperty("bufferView", out var viewJson);
            if (uri == buffer) Fail("GLTF_IMAGE_SOURCE", path);
            if (uri) bytes = Resource(uriJson.GetString()!);
            else
            {
                var view = View(viewJson.GetInt32());
                if (view.Stride != 0 || !images[i].TryGetProperty("mimeType", out _)) Fail("GLTF_IMAGE_VIEW", path);
                bytes = view.Buffer.AsSpan(view.Offset, view.Length).ToArray();
            }
            if (images[i].TryGetProperty("mimeType", out var mime) && mime.GetString() is not ("image/png" or "image/jpeg")) Fail("GLTF_IMAGE_MIME", path);
            try { decoded[i] = ImageAssetCooker.Cook(bytes, imageDecoder, sourceBudget); }
            catch (AssetImportException error) { throw new AssetImportException(error.Code, path, error.Detail); }
            CookedBudget(decoded[i].Width * 4L * decoded[i].Height);
        }
        var samplers = Array(root, "samplers", Capacity(256, 32)); var result = new GltfTextureAsset[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            int source = sources[i];
            int mag = 9729, min = 9987, s = 10497, t = 10497;
            if (values[i].TryGetProperty("sampler", out _))
            {
                var sampler = samplers[Integer(values[i], "sampler", 0, samplers.Length - 1)];
                mag = OptionalInt(sampler, "magFilter", 9729); min = OptionalInt(sampler, "minFilter", 9987);
                s = OptionalInt(sampler, "wrapS", 10497); t = OptionalInt(sampler, "wrapT", 10497);
            }
            if (mag is not (9728 or 9729) || min is not (9728 or 9729 or 9984 or 9985 or 9986 or 9987)
                || s is not (33071 or 33648 or 10497) || t is not (33071 or 33648 or 10497)) Fail("GLTF_SAMPLER", $"textures[{i}]");
            result[i] = new(decoded[source], mag, min, s, t);
        }
        return result;
    }
    private GltfMaterialAsset[] ReadMaterials()
    {
        var materials = Array(root, "materials", Capacity(512, 32)); var result = new GltfMaterialAsset[materials.Length];
        for (int i = 0; i < materials.Length; i++)
        {
            var m = materials[i]; var value = DefaultMaterial(Text(m, "name", "Material " + i));
            if (m.TryGetProperty("pbrMetallicRoughness", out var pbr))
            {
                float[] color = Vector(pbr, "baseColorFactor", 4, [1, 1, 1, 1]);
                value = value with { BaseColor = new(color[0], color[1], color[2], color[3]), Metallic = Number(pbr, "metallicFactor", 1),
                    Roughness = Number(pbr, "roughnessFactor", 1), BaseColorTexture = TextureInfo(pbr, "baseColorTexture"),
                    MetallicRoughnessTexture = TextureInfo(pbr, "metallicRoughnessTexture") };
            }
            float[] emissive = Vector(m, "emissiveFactor", 3, [0, 0, 0]);
            value = value with { NormalTexture = TextureInfo(m, "normalTexture", "scale"), OcclusionTexture = TextureInfo(m, "occlusionTexture", "strength"),
                EmissiveTexture = TextureInfo(m, "emissiveTexture"), Emissive = new(emissive[0], emissive[1], emissive[2]),
                AlphaMode = Text(m, "alphaMode", "OPAQUE"), AlphaCutoff = Number(m, "alphaCutoff", .5f),
                DoubleSided = m.TryGetProperty("doubleSided", out var sided) && sided.GetBoolean(),
                ExtensionsJson = m.TryGetProperty("extensions", out var extensions) && extensions.EnumerateObject().Any() ? extensions.GetRawText() : "{}" };
            if (extensions.ValueKind == JsonValueKind.Object && extensions.TryGetProperty(EmissiveStrengthExtension, out var strength))
                value = value with { EmissiveStrength = Number(strength, "emissiveStrength", 1) };
            if (extensions.ValueKind == JsonValueKind.Object && extensions.TryGetProperty(UnlitExtension, out var unlit) &&
                unlit.ValueKind != JsonValueKind.Object)
                Fail("GLTF_MATERIAL_UNLIT", $"materials[{i}].extensions.{UnlitExtension}", "Expected an object.");
            if (extensions.ValueKind == JsonValueKind.Object)
            {
                _ = ReadDielectricSpecular(extensions, $"materials[{i}]", null, textures.Length);
                _ = ReadClearcoat(extensions, $"materials[{i}]", null, textures.Length);
                _ = ReadTransmission(extensions, $"materials[{i}]", null, textures.Length);
                _ = ReadSheen(extensions, $"materials[{i}]", null, textures.Length);
                _ = ReadAnisotropy(extensions, $"materials[{i}]", null, textures.Length);
                _ = ReadIridescence(extensions, $"materials[{i}]", null, textures.Length);
            }
            if (value.EmissiveStrength < 0 || value.Metallic is < 0 or > 1 || value.Roughness is < 0 or > 1 || value.AlphaCutoff < 0
                || value.AlphaMode is not ("OPAQUE" or "MASK" or "BLEND") || colorOut(value.BaseColor)
                || emissive.Any(v => v < 0 || v > 1) || value.OcclusionTexture?.Scale is < 0 or > 1) Fail("GLTF_MATERIAL_RANGE", $"materials[{i}]");
            result[i] = value;
        }
        return result;
        static bool colorOut(Vector4 c) => c.X is < 0 or > 1 || c.Y is < 0 or > 1 || c.Z is < 0 or > 1 || c.W is < 0 or > 1;
    }
    private GltfTextureInfo? TextureInfo(JsonElement material, string property, string? multiplier = null) =>
        ReadTextureInfo(material, property, textures.Length, multiplier);

    internal static GltfTextureInfo? ReadTextureInfo(JsonElement material, string property, int textureCount, string? multiplier = null)
    {
        if (!material.TryGetProperty(property, out var value)) return null;
        int index = Integer(value, "index", 0, textureCount - 1);
        int coord = OptionalInt(value, "texCoord", 0);
        if (coord < 0) Fail("GLTF_TEXCOORD", property);
        TextureUvTransform? transform = null;
        if (value.TryGetProperty("extensions", out var extensions))
        {
            foreach (var extension in extensions.EnumerateObject())
            {
                if (!extension.NameEquals(TextureTransformExtension))
                    Fail("GLTF_TEXTURE_EXTENSION", property, $"Unsupported texture extension '{extension.Name}'.");
                var uv = extension.Value;
                coord = OptionalInt(uv, "texCoord", coord);
                if (coord < 0) Fail("GLTF_TEXCOORD", property + ".extensions." + TextureTransformExtension);
                float[] offset = Vector(uv, "offset", 2, [0, 0]);
                float[] repeat = Vector(uv, "scale", 2, [1, 1]);
                transform = new(new(offset[0], offset[1]), new(repeat[0], repeat[1]), Number(uv, "rotation", 0), coord);
            }
        }
        return new(index, coord, multiplier is null ? 1 : Number(value, multiplier, 1)) { Transform = transform };
    }
    private static GltfMaterialAsset DefaultMaterial(string name) => new(name, Vector4.One, 1, 1, null, null, null, null, null,
        Vector3.Zero, "OPAQUE", .5f, false);
}
