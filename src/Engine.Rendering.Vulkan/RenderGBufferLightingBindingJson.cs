using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Current owned lighting values, with explicit Cube references and complete Shadow declarations.</summary>
public static class RenderGBufferLightingBindingJson
{
    public static string Write(RenderGBufferLightingBinding binding, Func<TextureCubeAsset, string>? cubeReference = null)
    {
        ArgumentNullException.ThrowIfNull(binding);
        cubeReference ??= _ => throw new RenderContractException("GBUFFER_LIGHTING_CUBE_EXPORT_REQUIRED");
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) WriteTo(writer, binding, cubeReference);
        if (stream.Length > 1048576) throw new RenderContractException("GBUFFER_LIGHTING_BINDING_JSON_SIZE");
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    internal static void WriteTo(Utf8JsonWriter writer, RenderGBufferLightingBinding binding, Func<TextureCubeAsset, string> cubeReference)
    {
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("hash", binding.ContentSha256);
        writer.WriteStartObject("uniforms");
        foreach (var uniform in binding.Uniforms.OrderBy(p => p.Key, StringComparer.Ordinal))
        { writer.WriteStartArray(uniform.Key); foreach (float value in uniform.Value) writer.WriteNumberValue(value); writer.WriteEndArray(); }
        writer.WriteEndObject(); writer.WritePropertyName("lighting");
        if (binding.Lighting is { } lighting) lighting.WriteTo(writer); else writer.WriteNullValue();
        writer.WriteStartObject("cubes");
        foreach (var cube in binding.Cubes.OrderBy(p => p.Key, StringComparer.Ordinal))
        { writer.WriteStartObject(cube.Key); writer.WriteString("path", cubeReference(cube.Value)); writer.WriteString("hash", cube.Value.ContentSha256); writer.WriteEndObject(); }
        writer.WriteEndObject(); writer.WriteStartObject("shadows");
        foreach (var shadow in binding.Shadows.OrderBy(p => p.Key, StringComparer.Ordinal))
        { writer.WriteStartObject(shadow.Key); writer.WriteString("hash", shadow.Value.ContentSha256); writer.WritePropertyName("declaration"); shadow.Value.WriteTo(writer); writer.WriteEndObject(); }
        writer.WriteEndObject(); writer.WriteEndObject();
    }
    public static RenderGBufferLightingBinding Read(ReadOnlyMemory<byte> json, string baseDirectory = "", Func<string, TextureCubeAsset>? cubeResolver = null)
    {
        if (json.Length is <= 0 or > 1048576) throw new RenderContractException("GBUFFER_LIGHTING_BINDING_JSON_SIZE");
        try { using var document = JsonDocument.Parse(json, new() { MaxDepth = 12 }); return Read(document.RootElement, baseDirectory, cubeResolver); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("GBUFFER_LIGHTING_BINDING_JSON_SCHEMA"); }
    }
    public static RenderGBufferLightingBinding Read(JsonElement root, string baseDirectory = "", Func<string, TextureCubeAsset>? cubeResolver = null)
    {
        cubeResolver ??= reference =>
        {
            var file = new FileInfo(Path.GetFullPath(reference, baseDirectory));
            if (!file.Exists || file.Length is <= 0 or > CubePayload.MaximumBytes) throw new RenderContractException("GBUFFER_LIGHTING_CUBE_SIZE");
            return CubePayload.Decode(File.ReadAllBytes(file.FullName));
        };
        try
        {
            Fields(root, "schemaVersion", "hash", "uniforms", "lighting", "cubes", "shadows");
            if (root.GetProperty("schemaVersion").GetInt32() != 1) throw new RenderContractException("GBUFFER_LIGHTING_BINDING_JSON_VERSION");
            var uniforms = new Dictionary<string, float[]>(StringComparer.Ordinal); var uniformValues = root.GetProperty("uniforms"); Object(uniformValues, MaterialProgramBinding.MaximumUniforms);
            foreach (var uniform in uniformValues.EnumerateObject())
            {
                if (uniform.Value.ValueKind != JsonValueKind.Array || uniform.Value.GetArrayLength() is < 1 or > 4) throw new RenderContractException("GBUFFER_LIGHTING_UNIFORMS");
                uniforms.Add(uniform.Name, uniform.Value.EnumerateArray().Select(v => v.GetSingle()).ToArray());
            }
            var cubes = new Dictionary<string, TextureCubeAsset>(StringComparer.Ordinal); var cubeValues = root.GetProperty("cubes"); Object(cubeValues, MaterialProgramBinding.MaximumTextures);
            foreach (var cube in cubeValues.EnumerateObject())
            {
                Fields(cube.Value, "path", "hash"); var asset = cubeResolver(Text(cube.Value, "path"));
                if (asset.ContentSha256 != Text(cube.Value, "hash")) throw new RenderContractException("GBUFFER_LIGHTING_CUBE_HASH"); cubes.Add(cube.Name, asset);
            }
            var shadows = new Dictionary<string, RenderDirectionalShadow>(StringComparer.Ordinal); var shadowValues = root.GetProperty("shadows"); Object(shadowValues, RenderDirectionalShadow.MaximumMaps);
            foreach (var shadow in shadowValues.EnumerateObject())
            {
                Fields(shadow.Value, "hash", "declaration"); var declaration = RenderDirectionalShadow.ParseJson(shadow.Value.GetProperty("declaration").GetRawText());
                if (declaration.ContentSha256 != Text(shadow.Value, "hash")) throw new RenderContractException("GBUFFER_LIGHTING_SHADOW_HASH"); shadows.Add(shadow.Name, declaration);
            }
            var lightValue = root.GetProperty("lighting"); var binding = new RenderGBufferLightingBinding(uniforms,
                lightValue.ValueKind == JsonValueKind.Null ? null : RenderLighting.ParseJson(lightValue.GetRawText()), cubes, shadows);
            if (binding.ContentSha256 != Text(root, "hash")) throw new RenderContractException("GBUFFER_LIGHTING_BINDING_HASH"); return binding;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("GBUFFER_LIGHTING_BINDING_JSON_SCHEMA"); }
    }
    private static string Text(JsonElement value, string name) => value.GetProperty(name).GetString() ?? throw new RenderContractException("GBUFFER_LIGHTING_BINDING_JSON_SCHEMA");
    private static void Object(JsonElement value, int maximum)
    { if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() > maximum || value.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != value.EnumerateObject().Count()) throw new RenderContractException("GBUFFER_LIGHTING_BINDING_JSON_SCHEMA"); }
    private static void Fields(JsonElement value, params string[] names)
    { Object(value, names.Length); if (value.EnumerateObject().Count() != names.Length || value.EnumerateObject().Any(p => !names.Contains(p.Name, StringComparer.Ordinal))) throw new RenderContractException("GBUFFER_LIGHTING_BINDING_JSON_SCHEMA"); }
}
