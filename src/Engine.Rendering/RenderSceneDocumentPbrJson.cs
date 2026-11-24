using System.Numerics;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderSceneDocumentJson
{
    private static void WritePbrMaps(Utf8JsonWriter writer, ForwardPbrMaps? maps)
    {
        if (maps is null) { writer.WriteNull("pbr"); return; }
        writer.WriteStartObject("pbr");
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
        Fields(value, "baseTransform", "normalScale", "occlusionStrength", "emissionColorLinear",
            "emissionStrength", "normal", "metallicRoughness", "occlusion", "emission");
        var normalScale = FloatArray(value, "normalScale", 2, 2);
        var emission = FloatArray(value, "emissionColorLinear", 3, 3);
        return new()
        {
            BaseTransform = ReadUvTransform(value.GetProperty("baseTransform")),
            NormalScale = new(normalScale[0], normalScale[1]),
            OcclusionStrength = Number(value, "occlusionStrength"),
            EmissionColorLinear = new(emission[0], emission[1], emission[2]),
            EmissionStrength = Number(value, "emissionStrength"),
            Normal = ReadMap("normal"), MetallicRoughness = ReadMap("metallicRoughness"),
            Occlusion = ReadMap("occlusion"), Emission = ReadMap("emission")
        };

        ForwardMaterialMap? ReadMap(string name)
        {
            var map = value.GetProperty(name);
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
