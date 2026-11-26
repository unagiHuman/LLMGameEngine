using System.Numerics;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderSceneDocumentJson
{
    private static void WritePbrMaps(Utf8JsonWriter writer, ForwardPbrMaps? maps)
    {
        if (maps is null) { writer.WriteNull("pbr"); return; }
        writer.WriteStartObject("pbr");
        if (maps.Unlit) writer.WriteBoolean("unlit", true);
        if (maps.DielectricSpecular is { } specular)
        {
            writer.WriteStartObject("dielectricSpecular");
            writer.WriteNumber("ior", specular.Ior);
            writer.WriteNumber("intensity", specular.Intensity);
            Numbers(writer, "colorLinear", [specular.ColorLinear.X, specular.ColorLinear.Y, specular.ColorLinear.Z]);
            if (specular.HasMaps)
            {
                writer.WriteStartObject("maps");
                WriteMap("intensity", specular.IntensityMap);
                WriteMap("color", specular.ColorMap);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        if (maps.Clearcoat is { } coat)
        {
            writer.WriteStartObject("clearcoat");
            writer.WriteNumber("amount", coat.Amount);
            writer.WriteNumber("roughness", coat.Roughness);
            if (coat.HasMaps || coat.NormalScale is not null)
            {
                writer.WriteStartObject("maps");
                WriteMap("amount", coat.AmountMap);
                WriteMap("roughness", coat.RoughnessMap);
                WriteMap("normal", coat.NormalMap);
                if (coat.NormalScale is { } scale) Numbers(writer, "normalScale", [scale.X, scale.Y]);
                else writer.WriteNull("normalScale");
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        if (maps.Transmission is { } transmission)
        {
            writer.WriteStartObject("transmission");
            writer.WriteNumber("amount", transmission.Amount);
            writer.WriteNumber("thickness", transmission.Thickness);
            if (float.IsPositiveInfinity(transmission.AttenuationDistance)) writer.WriteNull("attenuationDistance");
            else writer.WriteNumber("attenuationDistance", transmission.AttenuationDistance);
            Vector3 color = transmission.AttenuationColorLinear;
            Numbers(writer, "attenuationColorLinear", [color.X, color.Y, color.Z]);
            WriteMap("amountMap", transmission.AmountMap);
            WriteMap("thicknessMap", transmission.ThicknessMap);
            writer.WriteEndObject();
        }
        if (maps.Sheen is { } sheen)
        {
            writer.WriteStartObject("sheen");
            writer.WriteNumber("amount", sheen.Amount);
            writer.WriteNumber("roughness", sheen.Roughness);
            Numbers(writer, "colorLinear", [sheen.ColorLinear.X, sheen.ColorLinear.Y, sheen.ColorLinear.Z]);
            WriteMap("colorMap", sheen.ColorMap);
            WriteMap("roughnessMap", sheen.RoughnessMap);
            writer.WriteEndObject();
        }
        if (maps.Anisotropy is { } anisotropy)
        {
            writer.WriteStartObject("anisotropy");
            writer.WriteNumber("strength", anisotropy.Strength);
            writer.WriteNumber("rotation", anisotropy.Rotation);
            WriteMap("map", anisotropy.Map);
            writer.WriteEndObject();
        }
        if (maps.Iridescence is { } film)
        {
            writer.WriteStartObject("iridescence");
            writer.WriteNumber("amount", film.Amount);
            writer.WriteNumber("ior", film.Ior);
            writer.WriteNumber("thicknessMinimum", film.ThicknessMinimum);
            writer.WriteNumber("thicknessMaximum", film.ThicknessMaximum);
            WriteMap("amountMap", film.AmountMap);
            WriteMap("thicknessMap", film.ThicknessMap);
            writer.WriteEndObject();
        }
        WriteUvTransform(writer, "baseTransform", maps.BaseTransform);
        Numbers(writer, "normalScale", [maps.NormalScale.X, maps.NormalScale.Y]);
        writer.WriteNumber("occlusionStrength", maps.OcclusionStrength);
        Numbers(writer, "emissionColorLinear", [maps.EmissionColorLinear.X, maps.EmissionColorLinear.Y, maps.EmissionColorLinear.Z]);
        writer.WriteNumber("emissionStrength", maps.EmissionStrength);
        WriteMap("normal", maps.Normal);
        WriteMap("metallicRoughness", maps.MetallicRoughness);
        WriteMap("occlusion", maps.Occlusion);
        WriteMap("emission", maps.Emission);
        writer.WriteEndObject();

        void WriteMap(string name, ForwardMaterialMap? map)
        {
            if (map is null) { writer.WriteNull(name); return; }
            writer.WriteStartObject(name);
            Texture(writer, "image", map.Texture);
            WriteUvTransform(writer, "transform", map.Transform);
            writer.WriteEndObject();
        }
    }

    private static ForwardPbrMaps? ReadPbrMaps(JsonElement value, RenderBudgetPolicy? budget, Action<long> charge)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        string[] fields = ["baseTransform", "normalScale", "occlusionStrength", "emissionColorLinear",
            "emissionStrength", "normal", "metallicRoughness", "occlusion", "emission"];
        bool hasUnlit = value.TryGetProperty("unlit", out var unlit);
        if (hasUnlit) fields = [.. fields, "unlit"];
        ForwardDielectricSpecular? specular = null;
        if (value.TryGetProperty("dielectricSpecular", out var specularValue))
        {
            fields = [.. fields, "dielectricSpecular"];
            bool hasMaps = specularValue.TryGetProperty("maps", out var specularMaps);
            Fields(specularValue, hasMaps ? ["ior", "intensity", "colorLinear", "maps"] : ["ior", "intensity", "colorLinear"]);
            if (hasMaps) Fields(specularMaps, "intensity", "color");
            float[] color = FloatArray(specularValue, "colorLinear", 3, 3);
            specular = new()
            {
                Ior = Number(specularValue, "ior"), Intensity = Number(specularValue, "intensity"),
                ColorLinear = new(color[0], color[1], color[2]),
                IntensityMap = hasMaps ? ReadMap("intensity", specularMaps) : null,
                ColorMap = hasMaps ? ReadMap("color", specularMaps) : null
            };
        }
        ForwardClearcoat? clearcoat = null;
        if (value.TryGetProperty("clearcoat", out var coat))
        {
            fields = [.. fields, "clearcoat"];
            bool hasMaps = coat.TryGetProperty("maps", out var coatMaps);
            Fields(coat, hasMaps ? ["amount", "roughness", "maps"] : ["amount", "roughness"]);
            clearcoat = new(Number(coat, "amount"), Number(coat, "roughness"));
            if (hasMaps)
            {
                Fields(coatMaps, "amount", "roughness", "normal", "normalScale");
                float[]? scale = coatMaps.GetProperty("normalScale").ValueKind == JsonValueKind.Null
                    ? null : FloatArray(coatMaps, "normalScale", 2, 2);
                clearcoat = clearcoat with
                {
                    AmountMap = ReadMap("amount", coatMaps), RoughnessMap = ReadMap("roughness", coatMaps),
                    NormalMap = ReadMap("normal", coatMaps), NormalScale = scale is null ? null : new(scale[0], scale[1])
                };
            }
        }
        ForwardTransmission? transmission = null;
        if (value.TryGetProperty("transmission", out var volume))
        {
            fields = [.. fields, "transmission"];
            Fields(volume, "amount", "thickness", "attenuationDistance", "attenuationColorLinear", "amountMap", "thicknessMap");
            var color = FloatArray(volume, "attenuationColorLinear", 3, 3);
            transmission = new(Number(volume, "amount"), Number(volume, "thickness"))
            {
                AttenuationColorLinear = new(color[0], color[1], color[2]),
                AttenuationDistance = volume.GetProperty("attenuationDistance").ValueKind == JsonValueKind.Null
                    ? float.PositiveInfinity : Number(volume, "attenuationDistance"),
                AmountMap = ReadMap("amountMap", volume), ThicknessMap = ReadMap("thicknessMap", volume)
            };
        }
        ForwardSheen? sheen = null;
        if (value.TryGetProperty("sheen", out var sheenValue))
        {
            fields = [.. fields, "sheen"];
            Fields(sheenValue, "amount", "roughness", "colorLinear", "colorMap", "roughnessMap");
            var color = FloatArray(sheenValue, "colorLinear", 3, 3);
            sheen = new(Number(sheenValue, "amount"), new(color[0], color[1], color[2]), Number(sheenValue, "roughness"))
            {
                ColorMap = ReadMap("colorMap", sheenValue),
                RoughnessMap = ReadMap("roughnessMap", sheenValue)
            };
        }
        ForwardAnisotropy? anisotropy = null;
        if (value.TryGetProperty("anisotropy", out var anisotropyValue))
        {
            fields = [.. fields, "anisotropy"];
            Fields(anisotropyValue, "strength", "rotation", "map");
            anisotropy = new(Number(anisotropyValue, "strength"), Number(anisotropyValue, "rotation"))
            {
                Map = ReadMap("map", anisotropyValue)
            };
        }
        ForwardIridescence? film = null;
        if (value.TryGetProperty("iridescence", out var filmValue))
        {
            fields = [.. fields, "iridescence"];
            Fields(filmValue, "amount", "ior", "thicknessMinimum", "thicknessMaximum", "amountMap", "thicknessMap");
            film = new(Number(filmValue, "amount"), Number(filmValue, "ior"),
                Number(filmValue, "thicknessMinimum"), Number(filmValue, "thicknessMaximum"))
            {
                AmountMap = ReadMap("amountMap", filmValue),
                ThicknessMap = ReadMap("thicknessMap", filmValue)
            };
        }
        Fields(value, fields);
        var normalScale = FloatArray(value, "normalScale", 2, 2);
        var emission = FloatArray(value, "emissionColorLinear", 3, 3);
        return new()
        {
            Unlit = hasUnlit && unlit.GetBoolean(),
            DielectricSpecular = specular,
            Clearcoat = clearcoat,
            Transmission = transmission,
            Sheen = sheen,
            Anisotropy = anisotropy,
            Iridescence = film,
            BaseTransform = ReadUvTransform(value.GetProperty("baseTransform")),
            NormalScale = new(normalScale[0], normalScale[1]),
            OcclusionStrength = Number(value, "occlusionStrength"),
            EmissionColorLinear = new(emission[0], emission[1], emission[2]),
            EmissionStrength = Number(value, "emissionStrength"),
            Normal = ReadMap("normal"), MetallicRoughness = ReadMap("metallicRoughness"),
            Occlusion = ReadMap("occlusion"), Emission = ReadMap("emission")
        };

        ForwardMaterialMap? ReadMap(string name, JsonElement owner = default)
        {
            var map = (owner.ValueKind == JsonValueKind.Undefined ? value : owner).GetProperty(name);
            if (map.ValueKind == JsonValueKind.Null) return null;
            Fields(map, "image", "transform");
            var image = ReadTexture(map.GetProperty("image"), budget);
            charge(image.LogicalBytes);
            return new(image, ReadUvTransform(map.GetProperty("transform")));
        }
    }

    private static void WriteUvTransform(Utf8JsonWriter writer, string name, TextureUvTransform? transform)
    {
        if (transform is null) { writer.WriteNull(name); return; }
        writer.WriteStartObject(name);
        Numbers(writer, "offset", [transform.Offset.X, transform.Offset.Y]);
        Numbers(writer, "repeat", [transform.Repeat.X, transform.Repeat.Y]);
        writer.WriteNumber("rotation", transform.Rotation);
        writer.WriteNumber("texCoord", transform.TexCoord);
        writer.WriteEndObject();
    }

    private static TextureUvTransform? ReadUvTransform(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        Fields(value, "offset", "repeat", "rotation", "texCoord");
        var offset = FloatArray(value, "offset", 2, 2);
        var repeat = FloatArray(value, "repeat", 2, 2);
        return new(new(offset[0], offset[1]), new(repeat[0], repeat[1]), Number(value, "rotation"), value.GetProperty("texCoord").GetInt32());
    }
}
