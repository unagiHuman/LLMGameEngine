using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Versioned authored Deferred declarations. Owned closures provide bounded resolvers instead of accessing paths.</summary>
public static class RenderDeferredPipelineJson
{
    public static string Write(RenderDeferredPipelineDefinition definition)
        => Write(definition, p => p.PackagePath, p => p.PackagePath, _ => throw new RenderContractException("GBUFFER_LIGHTING_CUBE_EXPORT_REQUIRED"));
    public static string Write(RenderDeferredPipelineDefinition definition, Func<RenderGBufferPackage, string> geometryReference,
        Func<RenderGBufferLightingPackage, string> lightingReference, Func<TextureCubeAsset, string> cubeReference)
    {
        ArgumentNullException.ThrowIfNull(definition); ArgumentNullException.ThrowIfNull(geometryReference); ArgumentNullException.ThrowIfNull(lightingReference); ArgumentNullException.ThrowIfNull(cubeReference);
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("method", "deferred-v1");
            writer.WriteString("id", definition.Id); writer.WriteString("sceneId", definition.SceneId); writer.WriteString("viewId", definition.ViewId);
            writer.WriteNumber("memoryBudget", definition.MemoryBudget); writer.WriteString("layoutHash", definition.DefaultGeometry.Layout.ContentSha256);
            void Geometry(RenderGBufferPackage package) { writer.WriteStartObject(); writer.WriteString("path", geometryReference(package)); writer.WriteString("hash", package.Manifest.CacheKey); writer.WriteEndObject(); }
            writer.WritePropertyName("defaultGeometry"); Geometry(definition.DefaultGeometry); writer.WriteStartObject("geometryPrograms");
            foreach (var program in definition.GeometryPrograms.OrderBy(p => p.Key, StringComparer.Ordinal)) { writer.WritePropertyName(program.Key); Geometry(program.Value); }
            writer.WriteEndObject(); writer.WriteStartObject("lighting"); writer.WriteString("path", lightingReference(definition.Lighting)); writer.WriteString("hash", definition.Lighting.Manifest.CacheKey); writer.WriteEndObject();
            if (definition.Guides is { } guides) { writer.WriteStartObject("guides"); writer.WriteString("path", lightingReference(guides)); writer.WriteString("hash", guides.Manifest.CacheKey); writer.WriteEndObject(); }
            writer.WritePropertyName("binding"); RenderGBufferLightingBindingJson.WriteTo(writer, definition.Binding, cubeReference); writer.WriteEndObject();
        }
        if (stream.Length > 1048576) throw new RenderContractException("DEFERRED_PIPELINE_JSON_SIZE"); return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static RenderDeferredPipelineDefinition Read(ReadOnlyMemory<byte> json, string baseDirectory = "",
        Func<string, RenderGBufferPackage>? geometryResolver = null, Func<string, RenderGBufferLightingPackage>? lightingResolver = null, Func<string, TextureCubeAsset>? cubeResolver = null)
    {
        if (json.Length is <= 0 or > 1048576) throw new RenderContractException("DEFERRED_PIPELINE_JSON_SIZE");
        try { using var document = JsonDocument.Parse(json, new() { MaxDepth = 16 }); return Read(document.RootElement, baseDirectory, geometryResolver, lightingResolver, cubeResolver); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("DEFERRED_PIPELINE_JSON_SCHEMA"); }
    }
    public static RenderDeferredPipelineDefinition Read(JsonElement root, string baseDirectory = "",
        Func<string, RenderGBufferPackage>? geometryResolver = null, Func<string, RenderGBufferLightingPackage>? lightingResolver = null, Func<string, TextureCubeAsset>? cubeResolver = null)
    {
        geometryResolver ??= path => RenderGBufferPackage.Load(Path.GetFullPath(path, baseDirectory));
        lightingResolver ??= path => RenderGBufferLightingPackage.Load(Path.GetFullPath(path, baseDirectory));
        try
        {
            bool hasGuides = root.TryGetProperty("guides", out var guidesValue);
            string[] fields = ["schemaVersion", "method", "id", "sceneId", "viewId", "memoryBudget", "layoutHash", "defaultGeometry", "geometryPrograms", "lighting", "binding"];
            Fields(root, hasGuides ? [.. fields, "guides"] : fields);
            if (root.GetProperty("schemaVersion").GetInt32() != 1 || Text(root, "method") != "deferred-v1") throw new RenderContractException("DEFERRED_PIPELINE_JSON_VERSION");
            RenderGBufferPackage Geometry(JsonElement value) { Fields(value, "path", "hash"); var package = geometryResolver(Text(value, "path")); if (package.Manifest.CacheKey != Text(value, "hash")) throw new RenderContractException("DEFERRED_PIPELINE_GEOMETRY_HASH"); return package; }
            var geometry = Geometry(root.GetProperty("defaultGeometry")); var programs = new Dictionary<string, RenderGBufferPackage>(StringComparer.Ordinal); var entries = root.GetProperty("geometryPrograms"); Object(entries, MaterialProgramLibrary.MaximumPrograms);
            foreach (var entry in entries.EnumerateObject()) programs.Add(entry.Name, Geometry(entry.Value));
            var lightingValue = root.GetProperty("lighting"); Fields(lightingValue, "path", "hash"); var lighting = lightingResolver(Text(lightingValue, "path"));
            if (lighting.Manifest.CacheKey != Text(lightingValue, "hash")) throw new RenderContractException("DEFERRED_PIPELINE_LIGHTING_HASH");
            RenderGBufferLightingPackage? guides = null;
            if (hasGuides) { Fields(guidesValue, "path", "hash"); guides = lightingResolver(Text(guidesValue, "path")); if (guides.Manifest.CacheKey != Text(guidesValue, "hash")) throw new RenderContractException("DEFERRED_PIPELINE_GUIDE_HASH"); }
            if (geometry.Layout.ContentSha256 != Text(root, "layoutHash")) throw new RenderContractException("DEFERRED_PIPELINE_LAYOUT_HASH");
            var binding = RenderGBufferLightingBindingJson.Read(root.GetProperty("binding"), baseDirectory, cubeResolver);
            return new(Text(root, "id"), Text(root, "sceneId"), Text(root, "viewId"), geometry, lighting, binding, programs, root.GetProperty("memoryBudget").GetInt64(), guides);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("DEFERRED_PIPELINE_JSON_SCHEMA"); }
    }
    private static string Text(JsonElement value, string name) => value.GetProperty(name).GetString() ?? throw new RenderContractException("DEFERRED_PIPELINE_JSON_SCHEMA");
    private static void Object(JsonElement value, int maximum)
    { if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() > maximum || value.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != value.EnumerateObject().Count()) throw new RenderContractException("DEFERRED_PIPELINE_JSON_SCHEMA"); }
    private static void Fields(JsonElement value, params string[] names)
    { Object(value, names.Length); if (value.EnumerateObject().Count() != names.Length || value.EnumerateObject().Any(p => !names.Contains(p.Name, StringComparer.Ordinal))) throw new RenderContractException("DEFERRED_PIPELINE_JSON_SCHEMA"); }
}
