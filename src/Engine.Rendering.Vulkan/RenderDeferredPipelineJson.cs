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
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion",definition.DeviceBudget is not null?6: definition.Layers.Values.Any(l=>l.DefaultGeometry is not null) ? 5 : definition.Layers.Count > 0 ? 4 : definition.GuideStorage != RenderDeferredGuideStorage.Decoded || definition.Outputs.Values.Any(o=>o.Binding.Shadows.Count>0) ? 3 : definition.Outputs.Count == 0 ? 1 : 2);
            if(definition.DeviceBudget is not null||definition.Layers.Count > 0 || definition.GuideStorage != RenderDeferredGuideStorage.Decoded || definition.Outputs.Values.Any(o=>o.Binding.Shadows.Count>0))writer.WriteString("guideStorage",definition.GuideStorage.ToString()); if(definition.DeviceBudget is{} policy){writer.WriteString("capability",MaterialShaderAuthoring.DeviceMaterialCapability);writer.WritePropertyName("budget");policy.WriteTo(writer);}writer.WriteString("method", "deferred-v1");
            writer.WriteString("id", definition.Id); writer.WriteString("sceneId", definition.SceneId); writer.WriteString("viewId", definition.ViewId);
            writer.WriteNumber("memoryBudget", definition.MemoryBudget); writer.WriteString("layoutHash", definition.DefaultGeometry.Layout.ContentSha256);
            void Geometry(RenderGBufferPackage package) { writer.WriteStartObject(); writer.WriteString("path", geometryReference(package)); writer.WriteString("hash", package.Manifest.CacheKey); writer.WriteEndObject(); }
            writer.WritePropertyName("defaultGeometry"); Geometry(definition.DefaultGeometry); writer.WriteStartObject("geometryPrograms");
            foreach (var program in definition.GeometryPrograms.OrderBy(p => p.Key, StringComparer.Ordinal)) { writer.WritePropertyName(program.Key); Geometry(program.Value); }
            writer.WriteEndObject(); writer.WriteStartObject("lighting"); writer.WriteString("path", lightingReference(definition.Lighting)); writer.WriteString("hash", definition.Lighting.Manifest.CacheKey); writer.WriteEndObject();
            if (definition.Guides is { } guides) { writer.WriteStartObject("guides"); writer.WriteString("path", lightingReference(guides)); writer.WriteString("hash", guides.Manifest.CacheKey); writer.WriteEndObject(); }
            if (definition.DeviceBudget is not null||definition.Layers.Count > 0 || definition.Outputs.Count != 0 || definition.GuideStorage != RenderDeferredGuideStorage.Decoded)
            {
                writer.WriteStartObject("outputs");
                foreach(var o in definition.Outputs.OrderBy(p=>p.Key,StringComparer.Ordinal))
                {
                    writer.WriteStartObject(o.Key);writer.WriteString("path",lightingReference(o.Value.Package));writer.WriteString("hash",o.Value.Package.Manifest.CacheKey);
                    writer.WritePropertyName("binding");RenderGBufferLightingBindingJson.WriteTo(writer,o.Value.Binding,cubeReference);writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
            if (definition.DeviceBudget is not null||definition.Layers.Count > 0)
            {
                writer.WriteStartObject("layers");
                foreach (var layer in definition.Layers.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WriteStartObject(layer.Key); writer.WriteString("path", lightingReference(layer.Value.Package)); writer.WriteString("hash", layer.Value.Package.Manifest.CacheKey);
                    writer.WriteStartObject("selection"); writer.WriteString("mode", layer.Value.Selection.Mode.ToString()); writer.WriteStartArray("objectIds");
                    foreach (uint id in layer.Value.Selection.ObjectIds) writer.WriteNumberValue(id); writer.WriteEndArray(); writer.WriteEndObject();
                    if(layer.Value.DefaultGeometry is {} layerGeometry)
                    {
                        writer.WritePropertyName("defaultGeometry");Geometry(layerGeometry);writer.WriteStartObject("geometryPrograms");
                        foreach(var program in layer.Value.GeometryPrograms!.OrderBy(p=>p.Key,StringComparer.Ordinal))
                        {writer.WritePropertyName(program.Key);Geometry(program.Value);}
                        writer.WriteEndObject();
                    }
                    writer.WritePropertyName("binding"); RenderGBufferLightingBindingJson.WriteTo(writer, layer.Value.Binding, cubeReference); writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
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
            int version=root.GetProperty("schemaVersion").GetInt32();
            if(hasGuides)fields=[..fields,"guides"];
            if(version>=2)fields=[..fields,"outputs"];
            if(version>=3)fields=[..fields,"guideStorage"];
            if(version>=4)fields=[..fields,"layers"];
            RenderBudgetPolicy? deviceBudget=null;if(version==6){fields=[..fields,"capability","budget"];if(root.GetProperty("capability").GetString()!=MaterialShaderAuthoring.DeviceMaterialCapability)throw new RenderContractException("DEFERRED_PIPELINE_JSON_VERSION");deviceBudget=RenderBudgetPolicy.Read(root.GetProperty("budget"));}
            Fields(root,fields);
            if (version is not (1 or 2 or 3 or 4 or 5 or 6) || Text(root, "method") != "deferred-v1") throw new RenderContractException("DEFERRED_PIPELINE_JSON_VERSION");
            RenderGBufferPackage Geometry(JsonElement value) { Fields(value, "path", "hash"); var package = geometryResolver(Text(value, "path")); if (package.Manifest.CacheKey != Text(value, "hash")) throw new RenderContractException("DEFERRED_PIPELINE_GEOMETRY_HASH"); return package; }
            var geometry = Geometry(root.GetProperty("defaultGeometry")); var programs = new Dictionary<string, RenderGBufferPackage>(StringComparer.Ordinal); var entries = root.GetProperty("geometryPrograms"); Object(entries,deviceBudget is null?MaterialProgramLibrary.MaximumPrograms:(int)Math.Min(deviceBudget.InputBytes/256,int.MaxValue));
            foreach (var entry in entries.EnumerateObject()) programs.Add(entry.Name, Geometry(entry.Value));
            var lightingValue = root.GetProperty("lighting"); Fields(lightingValue, "path", "hash"); var lighting = lightingResolver(Text(lightingValue, "path"));
            if (lighting.Manifest.CacheKey != Text(lightingValue, "hash")) throw new RenderContractException("DEFERRED_PIPELINE_LIGHTING_HASH");
            RenderGBufferLightingPackage? guides = null;
            if (hasGuides) { Fields(guidesValue, "path", "hash"); guides = lightingResolver(Text(guidesValue, "path")); if (guides.Manifest.CacheKey != Text(guidesValue, "hash")) throw new RenderContractException("DEFERRED_PIPELINE_GUIDE_HASH"); }
            if (geometry.Layout.ContentSha256 != Text(root, "layoutHash")) throw new RenderContractException("DEFERRED_PIPELINE_LAYOUT_HASH");
            var binding = RenderGBufferLightingBindingJson.Read(root.GetProperty("binding"), baseDirectory, cubeResolver);
            var outputs=new Dictionary<string,RenderDeferredLightingOutput>(StringComparer.Ordinal);
            if(version>=2)
            {
                var outputValues=root.GetProperty("outputs");Object(outputValues,RenderDeferredLightingOutput.MaximumOutputs);
                if(version==2&&!outputValues.EnumerateObject().Any())throw new RenderContractException("DEFERRED_PIPELINE_JSON_SCHEMA");
                foreach(var o in outputValues.EnumerateObject())
                {
                    Fields(o.Value,"path","hash","binding");var package=lightingResolver(Text(o.Value,"path"));
                    if(package.Manifest.CacheKey!=Text(o.Value,"hash"))throw new RenderContractException("DEFERRED_PIPELINE_OUTPUT_HASH: "+o.Name);
                    outputs.Add(o.Name,new(o.Name,package,RenderGBufferLightingBindingJson.Read(o.Value.GetProperty("binding"),baseDirectory,cubeResolver)));
                }
            }
            var layers = new Dictionary<string, RenderDeferredLayerDefinition>(StringComparer.Ordinal);
            if (version >= 4&&version!=6||version==6&&root.GetProperty("layers").EnumerateObject().Any())
            {
                var layerValues = root.GetProperty("layers"); Object(layerValues, RenderDeferredLayerDefinition.MaximumLayers);
                if (!layerValues.EnumerateObject().Any()) throw new RenderContractException("DEFERRED_PIPELINE_JSON_SCHEMA");
                foreach (var layer in layerValues.EnumerateObject())
                {
                    bool ownGeometry=layer.Value.TryGetProperty("defaultGeometry",out var layerGeometry);
                    if(ownGeometry&&version<5)throw new RenderContractException("DEFERRED_PIPELINE_JSON_VERSION");
                    Fields(layer.Value,ownGeometry?["path","hash","selection","binding","defaultGeometry","geometryPrograms"]:["path","hash","selection","binding"]);
                    var package = lightingResolver(Text(layer.Value, "path"));
                    if (package.Manifest.CacheKey != Text(layer.Value, "hash")) throw new RenderContractException("DEFERRED_PIPELINE_LAYER_HASH");
                    var selection = layer.Value.GetProperty("selection"); Fields(selection, "mode", "objectIds");
                    if (!Enum.TryParse<RenderSceneSelectionMode>(Text(selection, "mode"), false, out var mode) || !Enum.IsDefined(mode)) throw new RenderContractException("DEFERRED_LAYER_SELECTION");
                    var ids = selection.GetProperty("objectIds"); if (ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() > 4096) throw new RenderContractException("DEFERRED_LAYER_SELECTION");
                    RenderGBufferPackage? layerDefault=null;Dictionary<string,RenderGBufferPackage>? layerPrograms=null;
                    if(ownGeometry)
                    {
                        layerDefault=Geometry(layerGeometry);layerPrograms=new(StringComparer.Ordinal);
                        var layerProgramValues=layer.Value.GetProperty("geometryPrograms");Object(layerProgramValues,deviceBudget is null?MaterialProgramLibrary.MaximumPrograms:(int)Math.Min(deviceBudget.InputBytes/256,int.MaxValue));
                        foreach(var program in layerProgramValues.EnumerateObject())layerPrograms.Add(program.Name,Geometry(program.Value));
                    }
                    layers.Add(layer.Name, new(layer.Name, new(mode, ids.EnumerateArray().Select(v => v.GetUInt32())), package,
                        RenderGBufferLightingBindingJson.Read(layer.Value.GetProperty("binding"), baseDirectory, cubeResolver),layerDefault,layerPrograms,deviceBudget));
                }
            }
            if(version!=6&&(version==5)!=layers.Values.Any(l=>l.DefaultGeometry is not null))throw new RenderContractException("DEFERRED_PIPELINE_JSON_VERSION");
            return new(Text(root, "id"), Text(root, "sceneId"), Text(root, "viewId"), geometry, lighting, binding, programs, root.GetProperty("memoryBudget").GetInt64(), guides, outputs, version>=3&&Enum.TryParse<RenderDeferredGuideStorage>(Text(root,"guideStorage"),false,out var storage)&&Enum.IsDefined(storage)?storage:version>=3?throw new RenderContractException("DEFERRED_GUIDE_STORAGE"):RenderDeferredGuideStorage.Decoded, layers,deviceBudget);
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
