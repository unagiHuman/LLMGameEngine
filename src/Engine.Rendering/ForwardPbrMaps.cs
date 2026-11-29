using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering;

/// <summary>Scale top-left UV0, rotate the sample coordinates around the origin (positive U toward negative V), then add the offset.</summary>
public sealed record TextureUvTransform(Vector2 Offset, Vector2 Repeat, float Rotation = 0, int TexCoord = 0)
{
    public static TextureUvTransform Identity { get; } = new(Vector2.Zero, Vector2.One);

    internal void Validate(string slot)
    {
        if (TexCoord != 0)
            throw new RenderContractException("MATERIAL_TEXTURE_UV_SET", $"Map '{slot}' selects UV{TexCoord}. Windows Forward standard maps support UV0.");
        if (!float.IsFinite(Offset.X) || !float.IsFinite(Offset.Y) || !float.IsFinite(Repeat.X)
            || !float.IsFinite(Repeat.Y) || !float.IsFinite(Rotation))
            throw new RenderContractException("MATERIAL_TEXTURE_UV_TRANSFORM", $"Map '{slot}' requires finite offset, repeat and rotation.");
    }

    internal (Vector4 U, Vector4 V) Rows()
    {
        float sine = MathF.Sin(Rotation), cosine = MathF.Cos(Rotation);
        return (new(Repeat.X * cosine, Repeat.Y * sine, Offset.X, 0),
            new(-Repeat.X * sine, Repeat.Y * cosine, Offset.Y, 0));
    }
}

/// <summary>An owned image and its optional UV0 transform.</summary>
public sealed record ForwardMaterialMap(Texture2DAsset Texture, TextureUvTransform? Transform = null);

/// <summary>Image inputs and factors for the standard Windows Forward metallic-roughness surface.</summary>
public sealed record ForwardPbrMaps
{
    /// <summary>Shade only the base color, texture and vertex color. Mask and alpha blend still apply.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unlit { get; init; }
    /// <summary>Draw only the shadows this surface receives, as Three.js <c>ShadowMaterial</c>: the base color with
    /// alpha = opacity * (1 - shadow), where shadow is the product of every shadowed light's visibility. Use
    /// <see cref="ForwardMaterial.Shadow"/>; it needs AlphaBlend and accepts only the base color map.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShadowOnly { get; init; }
    /// <summary>Optional IOR and specular factors. Null preserves the standard lighting model.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardDielectricSpecular? DielectricSpecular { get; init; }
    /// <summary>Optional second specular lobe over the base material.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardClearcoat? Clearcoat { get; init; }

    /// <summary>Transmission and volume. The IOR shares DielectricSpecular.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardTransmission? Transmission { get; init; }

    /// <summary>Optional sheen for fabric, including mapped color and roughness.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardSheen? Sheen { get; init; }

    /// <summary>Optional directional GGX reflection using the mesh's UV0 tangent frame.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardAnisotropy? Anisotropy { get; init; }

    /// <summary>Optional thin-film interference for the base specular lobe.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForwardIridescence? Iridescence { get; init; }

    internal bool UsesExtras => Anisotropy is { Strength: > 0 } || Iridescence is { Amount: > 0, ThicknessMaximum: > 0 }
        || DielectricSpecular?.HasMaps == true || Clearcoat is { Amount: > 0, HasMaps: true };

    internal bool UsesTransmission => Transmission is { Amount: > 0 };
    internal bool UsesSheen => Sheen?.Enabled == true;

    /// <summary>Transform for ForwardMaterial.BaseTexture.</summary>
    public TextureUvTransform? BaseTransform { get; init; }
    /// <summary>Linear tangent-space XYZ in RGB, decoded from [0,1] to [-1,1]. The derived frame uses positive Y toward decreasing V for top-left UVs.</summary>
    public ForwardMaterialMap? Normal { get; init; }
    /// <summary>Signed multipliers for the decoded tangent-space X and Y.</summary>
    public Vector2 NormalScale { get; init; } = Vector2.One;
    /// <summary>Linear roughness in G and metallic in B, multiplied by the material's factors.</summary>
    public ForwardMaterialMap? MetallicRoughness { get; init; }
    /// <summary>Linear ambient occlusion in R. Only indirect light is attenuated.</summary>
    public ForwardMaterialMap? Occlusion { get; init; }
    /// <summary>Indirect light occlusion strength between zero and one.</summary>
    public float OcclusionStrength { get; init; } = 1;
    /// <summary>sRGB emissive map, multiplied in linear space by EmissionColorLinear and EmissionStrength.</summary>
    public ForwardMaterialMap? Emission { get; init; }
    /// <summary>Linear RGB emitted light.</summary>
    public Vector3 EmissionColorLinear { get; init; }
    /// <summary>Nonnegative multiplier for emitted light.</summary>
    public float EmissionStrength { get; init; } = 1;

    internal long TextureBytes => Images().Sum(image => (long)(image.Map.Texture?.LogicalBytes ?? 0));

    internal ForwardMaterialMap?[] TransmissionSlots() => [Transmission?.AmountMap, Transmission?.ThicknessMap];

    internal ForwardMaterialMap?[] SheenSlots() => [Sheen?.ColorMap, Sheen?.RoughnessMap];

    internal const int ExtraMapCount = 8;
    internal ForwardMaterialMap?[] ExtraSlots() =>
    [
        Anisotropy?.Map, Iridescence?.AmountMap, Iridescence?.ThicknessMap,
        Clearcoat?.AmountMap, Clearcoat?.RoughnessMap, Clearcoat?.NormalMap,
        DielectricSpecular?.IntensityMap, DielectricSpecular?.ColorMap
    ];

    internal ForwardMaterialMap?[] MapSlots() => [Normal, MetallicRoughness, Occlusion, Emission];

    internal IEnumerable<(string Name, ForwardMaterialMap Map)> Images()
    {
        if (Normal is { } normal) yield return ("normal", normal);
        if (MetallicRoughness is { } metallicRoughness) yield return ("metallicRoughness", metallicRoughness);
        if (Occlusion is { } occlusion) yield return ("occlusion", occlusion);
        if (Emission is { } emission) yield return ("emission", emission);
        if (Transmission?.AmountMap is { } amount) yield return ("transmission", amount);
        if (Transmission?.ThicknessMap is { } thickness) yield return ("thickness", thickness);
        if (Sheen?.ColorMap is { } sheenColor) yield return ("sheenColor", sheenColor);
        if (Sheen?.RoughnessMap is { } sheenRoughness) yield return ("sheenRoughness", sheenRoughness);
        if (Anisotropy?.Map is { } anisotropy) yield return ("anisotropy", anisotropy);
        if (Iridescence?.AmountMap is { } filmAmount) yield return ("iridescence", filmAmount);
        if (Iridescence?.ThicknessMap is { } filmThickness) yield return ("iridescenceThickness", filmThickness);
        if (Clearcoat?.AmountMap is { } coat) yield return ("clearcoat", coat);
        if (Clearcoat?.RoughnessMap is { } coatRough) yield return ("clearcoatRoughness", coatRough);
        if (Clearcoat?.NormalMap is { } coatNormal) yield return ("clearcoatNormal", coatNormal);
        if (DielectricSpecular?.IntensityMap is { } specular) yield return ("specularIntensity", specular);
        if (DielectricSpecular?.ColorMap is { } specularColor) yield return ("specularColor", specularColor);
    }

    internal Vector4[] Parameters()
    {
        var slots = MapSlots();
        var data = new Vector4[UsesExtras ? 27 + 2 * ExtraMapCount : UsesSheen ? 24 : UsesTransmission ? 18 : 12];
        int flags = (Unlit ? 16 : 0) | (ShadowOnly ? 32 : 0);
        (data[0], data[1]) = (BaseTransform ?? TextureUvTransform.Identity).Rows();
        for (int i = 0; i < slots.Length; i++)
        {
            var map = slots[i];
            if (map is not null) flags |= 1 << i;
            (data[2 + i * 2], data[3 + i * 2]) = (map?.Transform ?? TextureUvTransform.Identity).Rows();
        }
        data[10] = new(NormalScale.X, NormalScale.Y, OcclusionStrength, flags);
        data[11] = new(EmissionColorLinear * EmissionStrength, 0);
        if (DielectricSpecular is { } specular)
        {
            // The unused W components leave all existing UV transforms and the uniform size intact.
            Vector3 f0 = specular.Reflectance();
            data[0].W = f0.X;
            data[1].W = f0.Y;
            data[2].W = f0.Z;
            data[3].W = specular.Intensity;
            data[10].W = flags | 32;
        }
        if (Clearcoat is { Amount: > 0 } coat)
        {
            data[4].W = coat.Amount;
            data[5].W = coat.Roughness;
            data[10].W = (int)data[10].W | 64;
        }
        if (UsesTransmission)
        {
            var transmission = Transmission!;
            data[12] = new(transmission.Amount, transmission.Thickness, DielectricSpecular?.Ior ?? 1.5f,
                float.IsPositiveInfinity(transmission.AttenuationDistance) ? 0 : transmission.AttenuationDistance);
            data[13] = new(transmission.AttenuationColorLinear, 0);
            var maps = TransmissionSlots();
            for (int i = 0; i < maps.Length; i++)
            {
                if (maps[i] is not null) data[13].W += 1 << i;
                (data[14 + 2 * i], data[15 + 2 * i]) = (maps[i]?.Transform ?? TextureUvTransform.Identity).Rows();
            }
        }
        if (UsesSheen)
        {
            var sheen = Sheen!;
            data[18] = new(sheen.ColorLinear * sheen.Amount, sheen.Roughness);
            var maps = SheenSlots();
            for (int i = 0; i < maps.Length; i++)
            {
                if (maps[i] is not null) data[19].X += 1 << i;
                (data[20 + 2 * i], data[21 + 2 * i]) = (maps[i]?.Transform ?? TextureUvTransform.Identity).Rows();
            }
        }
        if (UsesExtras)
        {
            if (Anisotropy is { } anisotropy)
                data[24] = new(anisotropy.Strength, MathF.Cos(anisotropy.Rotation), MathF.Sin(anisotropy.Rotation), 0);
            if (Iridescence is { } film)
                data[26] = new(film.Amount, film.Ior, film.ThicknessMinimum, film.ThicknessMaximum);
            Vector2 coatScale = Clearcoat?.NormalScale ?? Vector2.One;
            data[25] = new(0, coatScale.X, coatScale.Y, 0);
            var maps = ExtraSlots();
            for (int i = 0; i < maps.Length; i++)
            {
                if (maps[i] is not null) data[25].X += 1 << i;
                (data[27 + 2 * i], data[28 + 2 * i]) = (maps[i]?.Transform ?? TextureUvTransform.Identity).Rows();
            }
        }
        return data;
    }

    internal string NativeHash(string baseTextureHash)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("forward-pbr-maps-v1"u8);
        hash.AppendData(Encoding.UTF8.GetBytes(baseTextureHash));
        hash.AppendData(MemoryMarshal.AsBytes(Parameters().AsSpan()));
        foreach (var (_, map) in Images())
            hash.AppendData(Encoding.UTF8.GetBytes(map.Texture.ContentSha256));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    internal void Validate()
    {
        BaseTransform?.Validate("baseColor");
        if (Unlit && (Normal is not null || MetallicRoughness is not null || Occlusion is not null ||
            Emission is not null || EmissionColorLinear != Vector3.Zero || DielectricSpecular is not null || Clearcoat is not null || Transmission is not null || Sheen is not null || Anisotropy is not null || Iridescence is not null))
            throw new RenderContractException("MATERIAL_UNLIT_LIGHTING_MAP", "An unlit material only accepts the base color map.");
        if (ShadowOnly && (Unlit || Normal is not null || MetallicRoughness is not null || Occlusion is not null ||
            Emission is not null || EmissionColorLinear != Vector3.Zero || DielectricSpecular is not null || Clearcoat is not null || Transmission is not null || Sheen is not null || Anisotropy is not null || Iridescence is not null))
            throw new RenderContractException("MATERIAL_SHADOW_ONLY_MAPS", "A shadow-only material (Three.js ShadowMaterial) uses only the base color, the base color map's alpha and the opacity.");
        DielectricSpecular?.Validate();
        Clearcoat?.Validate();
        Transmission?.Validate();
        Sheen?.Validate();
        Anisotropy?.Validate();
        ValidateMap(Anisotropy?.Map, "anisotropy", TextureColorSpace.Data);
        Iridescence?.Validate();
        ValidateMap(Iridescence?.AmountMap, "iridescence", TextureColorSpace.Data);
        ValidateMap(Iridescence?.ThicknessMap, "iridescenceThickness", TextureColorSpace.Data);
        ValidateMap(Clearcoat?.AmountMap, "clearcoat", TextureColorSpace.Data);
        ValidateMap(Clearcoat?.RoughnessMap, "clearcoatRoughness", TextureColorSpace.Data);
        ValidateMap(Clearcoat?.NormalMap, "clearcoatNormal", TextureColorSpace.Data);
        ValidateMap(DielectricSpecular?.IntensityMap, "specularIntensity", TextureColorSpace.Data);
        ValidateMap(DielectricSpecular?.ColorMap, "specularColor", TextureColorSpace.Srgb);
        ValidateMap(Sheen?.ColorMap, "sheenColor", TextureColorSpace.Srgb);
        ValidateMap(Sheen?.RoughnessMap, "sheenRoughness", TextureColorSpace.Data);
        ValidateMap(Transmission?.AmountMap, "transmission", TextureColorSpace.Data);
        ValidateMap(Transmission?.ThicknessMap, "thickness", TextureColorSpace.Data);
        ValidateMap(Normal, "normal", TextureColorSpace.Data);
        ValidateMap(MetallicRoughness, "metallicRoughness", TextureColorSpace.Data);
        ValidateMap(Occlusion, "occlusion", TextureColorSpace.Data);
        ValidateMap(Emission, "emission", TextureColorSpace.Srgb);
        if (!float.IsFinite(NormalScale.X) || !float.IsFinite(NormalScale.Y) ||
            !float.IsFinite(OcclusionStrength) || OcclusionStrength is < 0 or > 1 ||
            !float.IsFinite(EmissionStrength) || EmissionStrength < 0 ||
            !RenderMath.Finite(EmissionColorLinear) || Vector3.Min(EmissionColorLinear, Vector3.Zero) != Vector3.Zero ||
            !RenderMath.Finite(EmissionColorLinear * EmissionStrength))
            throw new RenderContractException("MATERIAL_PBR_MAP_FACTOR", "Expected finite normal scale and emission, and occlusion strength in [0,1].");
    }

    private static void ValidateMap(ForwardMaterialMap? map, string name, TextureColorSpace colorSpace)
    {
        if (map is null) return;
        if (map.Texture is null || map.Texture.ColorSpace != colorSpace)
            throw new RenderContractException("MATERIAL_PBR_MAP_COLOR_SPACE", $"Map '{name}' requires {colorSpace} pixels. Received {map.Texture?.ColorSpace.ToString() ?? "no image"}.");
        map.Transform?.Validate(name);
    }
}
