using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Strict, bounded manual Scene JSON. No runtime reflection or serializer source generation is required.</summary>
public static partial class RenderSceneDocumentJson
{
    public static RenderSceneDocument Load(string path)
    {
        if (new FileInfo(path).Length > RenderSceneDocument.MaximumJsonUtf8Bytes) throw new RenderContractException("SCENE_DOCUMENT_JSON_BUDGET");
        return Parse(File.ReadAllText(path));
    }
    public static RenderSceneDocument Parse(string json)=>ParseCore(json,null,allowViews:true);
    public static RenderSceneDocument Parse(string json,RenderBudgetPolicy budget)=>ParseBudget(json,budget);
    private static RenderSceneDocument ParseCore(string json,RenderBudgetPolicy? budget,bool allowViews=false)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (Encoding.UTF8.GetByteCount(json) > (budget?.InputBytes ?? RenderSceneDocument.MaximumJsonUtf8Bytes)) throw new RenderContractException("SCENE_DOCUMENT_JSON_BUDGET");
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 }); var root = document.RootElement;
            int schema = root.GetProperty("schemaVersion").GetInt32();
            if (schema is 17 or 18 or 19 or 20 or 21 && allowViews) return ReadRenderViews(root, budget);
            bool localShadows = schema == 16;
            if (localShadows) schema = root.GetProperty("shadowBaseSchema").GetInt32();
            bool lighting = schema == 15;
            if (lighting) schema = root.GetProperty("lightingBaseSchema").GetInt32();
            bool raster = schema == 14;
            if (raster) schema = root.GetProperty("rasterBaseSchema").GetInt32();
            bool instanceStreams = schema == 13;
            bool streams = schema == 12 || instanceStreams;
            bool pbr = schema == 11 || streams;
            if (pbr) schema = root.GetProperty("baseSchema").GetInt32();
            string[] fields = ["schemaVersion", "format", "clear", "shadowEnabled", "meshes", "materials", "instances", "camera", "directionalShadowSelectionCamera"];
            if (pbr) fields = [..fields, "baseSchema"];
            if (raster) fields = [..fields, "rasterBaseSchema"];
            if (lighting) fields = [..fields, "lightingBaseSchema", "lighting"];
            if (localShadows) fields = [..fields, "shadowBaseSchema", "localShadows"];
            if(schema==7)fields=fields.Append("lodCrossfadeEnabled").ToArray();
            if(schema>=8)fields=fields.Append("gpuGrassWindTick").ToArray();if(schema==9)fields=fields.Append("gpuGrassPopulation").ToArray();
            Fields(root, schema == 3 || schema >= 4 && root.TryGetProperty("shadowSceneId", out _) ? fields.Append("shadowSceneId").ToArray() : fields);
            if (schema is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9) || Text(root, "format") != "render-scene-v1") throw new RenderContractException("SCENE_DOCUMENT_SCHEMA");
            long Charge(long used,long extra){long next=checked(used+extra);if(next>(budget?.InputBytes??RenderSceneDocument.MaximumOwnedBytes))throw new RenderContractException("SCENE_DOCUMENT_OWNED_BUDGET");return next;}
            long bytes = 0;
            var meshes = Array(root, "meshes", 1, budget is null?128:Math.Min(int.MaxValue,(int)Math.Min(budget.InputBytes/128,int.MaxValue))).Select(mesh =>
            {
                string[] meshFields = ["id", "vertices", "indices", "assetSha256", "sourceSymbol"];
                if (schema >= 4) meshFields = [..meshFields, "fixedTopologyMotion"];
                if (pbr) meshFields = [..meshFields, "tangents"];
                if (streams) meshFields = [..meshFields, "vertexColors", "vertexAttributes"];
                Fields(mesh, meshFields);
                var vertices = FloatArray(mesh, "vertices", 24, budget is null?65536*8:(int)Math.Min(budget.InputBytes/4,int.MaxValue));
                if (vertices.Length % 8 != 0)
                    throw new RenderContractException("MESH_SHAPE",
                        $"Scene document mesh id={mesh.GetProperty("id").GetRawText()}: vertex values={vertices.Length}; the count must be a multiple of 8. Supply position (3), normal (3) and UV (2) per vertex.");
                var vertexArray = new ForwardVertex[vertices.Length / 8];
                for (int i = 0; i < vertexArray.Length; i++) { int n = i * 8; vertexArray[i] = new(new(vertices[n], vertices[n + 1], vertices[n + 2]), new(vertices[n + 3], vertices[n + 4], vertices[n + 5]), new(vertices[n + 6], vertices[n + 7])); }
                var indices = Array(mesh, "indices", 3, budget is null?196608:(int)Math.Min(budget.InputBytes/4,int.MaxValue)).Select(v => v.GetUInt32()).ToArray();
                bytes = Charge(bytes, (long)vertexArray.Length * 32 + (long)indices.Length * 4);
                Vector4[]? tangents = null;
                if (pbr && mesh.GetProperty("tangents").ValueKind != JsonValueKind.Null)
                {
                    int count = checked(vertexArray.Length * 4);
                    bytes = Charge(bytes, count * 4L);
                    var floats = FloatArray(mesh, "tangents", count, count);
                    tangents = new Vector4[vertexArray.Length];
                    for (int i = 0; i < tangents.Length; i++)
                        tangents[i] = new(floats[i * 4], floats[i * 4 + 1], floats[i * 4 + 2], floats[i * 4 + 3]);
                }
                Vector4[]? colors = streams
                    ? ReadStream(mesh, "vertexColors", vertexArray.Length, extra => bytes = Charge(bytes, extra)) : null;
                var attributes = streams ? ReadAttributes(mesh, "vertexAttributes", vertexArray.Length,
                    extra => bytes = Charge(bytes, extra), budget) : null;
                return new ForwardMesh(Text(mesh, "id"), vertexArray, indices, Text(mesh, "assetSha256"), Text(mesh, "sourceSymbol"))
                {
                    FixedTopologyMotion = schema >= 4 && mesh.GetProperty("fixedTopologyMotion").GetBoolean(),
                    Tangents = tangents, VertexColors = colors, VertexAttributes = attributes
                };
            }).ToArray();
            var materials = Array(root, "materials", 1, budget is null?128:(int)Math.Min(budget.InputBytes/256,int.MaxValue)).Select(material =>
            {
                string[] materialFields = ["id", "baseColorLinear", "metallic", "roughness", "baseColorSrgbRgba", "assetSha256",
                    "sourceSymbol", "blend", "baseTexture", "importSourceSha256", "importTextureSha256", "importAdapter"];
                if (schema >= 2) materialFields = [..materialFields, "programBinding"];
                if (pbr) materialFields = [..materialFields, "pbr", "alphaCutoff", "environmentIntensity"];
                if (streams) materialFields = [..materialFields, "vertexColors"];
                if (raster) materialFields = [..materialFields, "rasterState"];
                bool hasShadowRadius = material.TryGetProperty("shadowPcfRadius", out var shadowRadius);
                if (hasShadowRadius) materialFields = [..materialFields, "shadowPcfRadius"];
                bool hasDisplacementCulling = material.TryGetProperty("cullWithVertexDisplacement", out var displacementCulling);
                if (hasDisplacementCulling) materialFields = [..materialFields, "cullWithVertexDisplacement"];
                Fields(material, materialFields);
                if (hasDisplacementCulling && displacementCulling.ValueKind != JsonValueKind.True)
                    throw new RenderContractException("MATERIAL_VERTEX_CULL_DECLARATION", "cullWithVertexDisplacement must be true when present.");
                int? radius = null;
                if (hasShadowRadius)
                {
                    if (shadowRadius.ValueKind != JsonValueKind.Number || !shadowRadius.TryGetInt32(out int value))
                        throw new RenderContractException(ForwardMaterial.ShadowPcfRadiusRangeCode, "shadowPcfRadius must be an integer from 0 to 4.");
                    radius = value;
                }
                byte[] pixel = Base64(material.GetProperty("baseColorSrgbRgba"), 4); if (pixel.Length != 4) throw new RenderContractException("MATERIAL_UNSUPPORTED");
                var texture = material.GetProperty("baseTexture").ValueKind == JsonValueKind.Null ? null : ReadTexture(material.GetProperty("baseTexture"),budget);
                bytes = Charge(bytes, texture?.LogicalBytes ?? 4);
                var binding = schema >= 2 && material.GetProperty("programBinding").ValueKind != JsonValueKind.Null ? ReadBinding(material.GetProperty("programBinding"),budget) : null;
                bytes = Charge(bytes, (binding?.Textures.Values.Sum(t => (long)t.LogicalBytes) ?? 0) + (binding?.Lighting is null ? 0 : RenderLighting.LightBufferBytes));
                return new ForwardMaterial(Text(material, "id"), Vector4Value(material, "baseColorLinear"), Number(material, "metallic"), Number(material, "roughness"), pixel, Text(material, "assetSha256"), Text(material, "sourceSymbol"))
                {
                    Blend = EnumValue<ForwardMaterialBlend>(material, "blend"), BaseTexture = texture, ProgramBinding = binding,
                    RasterState = raster ? ReadRasterState(material.GetProperty("rasterState")) : default,
                    ShadowPcfRadius = radius,
                    CullWithVertexDisplacement = hasDisplacementCulling,
                    VertexColors = streams && material.GetProperty("vertexColors").GetBoolean(),
                    ImportSourceSha256 = NullableText(material, "importSourceSha256"), ImportTextureSha256 = NullableText(material, "importTextureSha256"), ImportAdapter = NullableText(material, "importAdapter"),
                    PbrMaps = pbr ? ReadPbrMaps(material.GetProperty("pbr"), budget, extra => bytes = Charge(bytes, extra)) : null,
                    AlphaCutoff = pbr && material.GetProperty("alphaCutoff").ValueKind != JsonValueKind.Null ? Number(material, "alphaCutoff") : null,
                    EnvironmentIntensity = pbr && material.GetProperty("environmentIntensity").ValueKind != JsonValueKind.Null ? Number(material, "environmentIntensity") : null
                };
            }).ToArray();
            var meshIndices = meshes.Select((mesh, index) => (mesh.Id, index)).ToDictionary(p => p.Id, p => p.index, StringComparer.Ordinal);
            var materialIndices = materials.Select((material, index) => (material.Id, index)).ToDictionary(p => p.Id, p => p.index, StringComparer.Ordinal);
            var instances = Array(root, "instances", 1, budget is null?4096:(int)Math.Min(budget.InputBytes/256,int.MaxValue)).Select(instance =>
            {
                string[] names = ["objectId", "meshId", "materialId", "world", "castShadow", "sourceEntityId", "motionIdentity"];
                if (schema >= 8) names = [..names, "gpuGrassWind"];
                if (schema == 7) names = [..names, "lodCrossfade"];
                if (instanceStreams) names = [..names, "instanceColor", "instanceAttributes", "batchInstance"];
                if (raster) names = [..names, "renderOrder"];
                if (localShadows) names = [..names, "receiveShadow"];
                Fields(instance, names);
                if (!meshIndices.TryGetValue(Text(instance, "meshId"), out int mesh) || !materialIndices.TryGetValue(Text(instance, "materialId"), out int material)) throw new RenderContractException("INSTANCE_INVALID", $"instance={instance.GetProperty("sourceEntityId").ToString()}; objectId={instance.GetProperty("objectId").GetRawText()}; reason=unresolved meshId={Text(instance, "meshId")} or materialId={Text(instance, "materialId")}");
                RenderLodCrossfade? fade=null;
                if(schema==7&&instance.GetProperty("lodCrossfade") is var cf&&cf.ValueKind!=JsonValueKind.Null){Fields(cf,"previousMeshId","weight","targetUsesLowerMask");if(!meshIndices.TryGetValue(Text(cf,"previousMeshId"),out int previous))throw new RenderContractException("LOD_CROSSFADE_VALUE");fade=new(previous,Number(cf,"weight"),cf.GetProperty("targetUsesLowerMask").GetBoolean());}
                return new ForwardInstance(instance.GetProperty("objectId").GetUInt32(), mesh, material,
                    MatrixValue(instance, "world"), instance.GetProperty("castShadow").GetBoolean(), Text(instance, "sourceEntityId"))
                {
                    MotionIdentity = NullableText(instance, "motionIdentity"), LodCrossfade = fade,
                    RenderOrder = raster ? Number(instance, "renderOrder") : 0,
                    ReceiveShadow = !localShadows || instance.GetProperty("receiveShadow").GetBoolean(),
                    GpuGrassWind = schema >= 8 && instance.GetProperty("gpuGrassWind").GetBoolean(),
                    BatchInstance = instanceStreams && instance.GetProperty("batchInstance").GetBoolean(),
                    InstanceColor = instanceStreams && instance.GetProperty("instanceColor").ValueKind != JsonValueKind.Null
                        ? Vector3Value(instance, "instanceColor") : null,
                    InstanceAttributes = instanceStreams ? ReadInstanceAttributes(instance, extra => bytes = Charge(bytes, extra), budget) : null
                };
            }).ToArray();
            var selection = root.GetProperty("directionalShadowSelectionCamera");
            var scene = new ForwardScene(meshes, materials, instances, ReadCamera(root.GetProperty("camera"))) { DeviceBudget=budget,DirectionalShadowSelectionCamera = selection.ValueKind == JsonValueKind.Null ? null : ReadCamera(selection),LodCrossfadeEnabled=schema==7&&root.GetProperty("lodCrossfadeEnabled").GetBoolean(),GpuGrassWindTick=schema>=8?root.GetProperty("gpuGrassWindTick").GetInt64():null,GpuGrassPopulation=schema==9?RenderGrassPopulation.Parse(root.GetProperty("gpuGrassPopulation").GetRawText()):null,
                Lighting = lighting ? ReadForwardLighting(root.GetProperty("lighting"), budget,
                    localShadows ? ReadForwardLightShadows(root, budget) : null) : null };
            if (localShadows && !lighting && ReadForwardLightShadows(root).Count != 0)
                throw new RenderContractException("FORWARD_LOCAL_SHADOW_LIGHT_ID", "Local shadows require scene lights.");
            var result = RenderSceneDocument.FromScene(scene, Vector4Value(root, "clear"), root.GetProperty("shadowEnabled").GetBoolean(), root.TryGetProperty("shadowSceneId", out var shadowId) ? shadowId.GetString() : null);
            if (result.LegacyJsonSchemaVersion != schema || result.HasShadowFields != localShadows || result.HasLightingFields != lighting || result.HasRasterFields != raster || result.HasInstanceFields != instanceStreams ||
                !instanceStreams && result.HasVertexFields != streams || !streams && result.HasPbrFields != pbr)
                throw new RenderContractException("SCENE_DOCUMENT_SCHEMA");
            return result;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or OverflowException or KeyNotFoundException or ArgumentException)
        { throw new RenderContractException("SCENE_DOCUMENT_JSON"); }
    }

    internal static string Write(RenderSceneDocument document) => document.OwnedScene.Views is { } views
        ? WriteRenderViews(document, views) : WriteWithoutViews(document);
    private static string WriteWithoutViews(RenderSceneDocument document) => document.OwnedScene.DeviceBudget is{} policy?Json(writer=>{writer.WriteStartObject();writer.WriteNumber("schemaVersion",10);writer.WriteString("capability",RenderSceneBudget.Capability);writer.WritePropertyName("budget");policy.WriteTo(writer);writer.WritePropertyName("scene");writer.WriteRawValue(WriteLegacy(document));writer.WriteEndObject();}):WriteLegacy(document);
    private static string WriteLegacy(RenderSceneDocument document) => Json(writer =>
    {
        var scene = document.OwnedScene;
        bool instanceStreams = document.HasInstanceFields;
        bool streams = document.HasVertexFields || instanceStreams;
        bool pbr = streams || document.HasPbrFields;
        bool raster = document.HasRasterFields;
        int baseSchema = instanceStreams ? 13 : streams ? 12 : pbr ? 11 : document.LegacyJsonSchemaVersion;
        int rasterSchema = raster ? 14 : baseSchema;
        int lightingSchema = document.HasLightingFields ? 15 : rasterSchema;
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", document.HasShadowFields ? 16 : lightingSchema); writer.WriteString("format", "render-scene-v1");
        if (document.HasShadowFields) writer.WriteNumber("shadowBaseSchema", lightingSchema);
        if (document.HasLightingFields) writer.WriteNumber("lightingBaseSchema", rasterSchema);
        if (raster) writer.WriteNumber("rasterBaseSchema", baseSchema);
        if (pbr) writer.WriteNumber("baseSchema", document.LegacyJsonSchemaVersion);
        if(scene.LodCrossfadeEnabled)writer.WriteBoolean("lodCrossfadeEnabled",true);
        if(scene.GpuGrassWindTick is{} tick)writer.WriteNumber("gpuGrassWindTick",tick);if(scene.GpuGrassPopulation is{} population){writer.WritePropertyName("gpuGrassPopulation");writer.WriteRawValue(population.CanonicalJson);}
        Numbers(writer, "clear", [document.ClearColor.X, document.ClearColor.Y, document.ClearColor.Z, document.ClearColor.W]); writer.WriteBoolean("shadowEnabled", document.ShadowEnabled);
        if (document.ShadowSceneId is not null) writer.WriteString("shadowSceneId", document.ShadowSceneId);
        writer.WriteStartArray("meshes");
        foreach (var mesh in scene.Meshes)
        {
            writer.WriteStartObject(); writer.WriteString("id", mesh.Id);
            Numbers(writer, "vertices", mesh.Vertices.SelectMany(v => new[] { v.Position.X, v.Position.Y, v.Position.Z, v.Normal.X, v.Normal.Y, v.Normal.Z, v.Uv.X, v.Uv.Y }));
            if (pbr)
            {
                if (mesh.TangentData.IsEmpty) writer.WriteNull("tangents");
                else Numbers(writer, "tangents", mesh.TangentData.ToArray().SelectMany(tangent => new[] { tangent.X, tangent.Y, tangent.Z, tangent.W }));
            }
            if (streams)
            {
                WriteStream(writer, "vertexColors", mesh.VertexColorData);
                WriteAttributes(writer, "vertexAttributes", mesh.CustomVertexData);
            }
            writer.WriteStartArray("indices"); foreach (uint index in mesh.Indices) writer.WriteNumberValue(index); writer.WriteEndArray();
            writer.WriteString("assetSha256", mesh.AssetSha256); writer.WriteString("sourceSymbol", mesh.SourceSymbol); if (document.LegacyJsonSchemaVersion >= 4) writer.WriteBoolean("fixedTopologyMotion", mesh.FixedTopologyMotion); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartArray("materials");
        foreach (var material in scene.Materials)
        {
            writer.WriteStartObject(); writer.WriteString("id", material.Id); Numbers(writer, "baseColorLinear", [material.BaseColorLinear.X, material.BaseColorLinear.Y, material.BaseColorLinear.Z, material.BaseColorLinear.W]);
            writer.WriteNumber("metallic", material.Metallic); writer.WriteNumber("roughness", material.Roughness); writer.WriteBase64String("baseColorSrgbRgba", material.BaseColorSrgbRgba);
            writer.WriteString("assetSha256", material.AssetSha256); writer.WriteString("sourceSymbol", material.SourceSymbol); writer.WriteString("blend", material.Blend.ToString());
            if (material.BaseTexture is null) writer.WriteNull("baseTexture"); else Texture(writer, "baseTexture", material.BaseTexture);
            writer.WriteString("importSourceSha256", material.ImportSourceSha256); writer.WriteString("importTextureSha256", material.ImportTextureSha256); writer.WriteString("importAdapter", material.ImportAdapter);
            if (document.LegacyJsonSchemaVersion >= 2) { if (material.ProgramBinding is null) writer.WriteNull("programBinding"); else WriteBinding(writer, material.ProgramBinding); }
            if (pbr)
            {
                WritePbrMaps(writer, material.PbrMaps);
                if (material.AlphaCutoff is { } cutoff) writer.WriteNumber("alphaCutoff", cutoff); else writer.WriteNull("alphaCutoff");
                if (material.EnvironmentIntensity is { } intensity) writer.WriteNumber("environmentIntensity", intensity); else writer.WriteNull("environmentIntensity");
            }
            if (streams) writer.WriteBoolean("vertexColors", material.VertexColors);
            if (raster) WriteRasterState(writer, material.RasterState);
            if (material.ShadowPcfRadius is int radius) writer.WriteNumber("shadowPcfRadius", radius);
            if (material.CullWithVertexDisplacement) writer.WriteBoolean("cullWithVertexDisplacement", true);
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartArray("instances");
        foreach (var instance in scene.Instances)
        {
            writer.WriteStartObject(); writer.WriteNumber("objectId", instance.ObjectId); writer.WriteString("meshId", scene.Meshes[instance.MeshIndex].Id); writer.WriteString("materialId", scene.Materials[instance.MaterialIndex].Id);
            Numbers(writer, "world", Matrix(instance.World)); writer.WriteBoolean("castShadow", instance.CastShadow); writer.WriteString("sourceEntityId", instance.SourceEntityId); writer.WriteString("motionIdentity", instance.MotionIdentity); if(scene.LodCrossfadeEnabled)Crossfade(writer,instance,scene,"lodCrossfade");if(scene.GpuGrassWindTick is not null)writer.WriteBoolean("gpuGrassWind",instance.GpuGrassWind);
            if (instanceStreams) WriteInstanceAttributes(writer, instance);
            if (raster) writer.WriteNumber("renderOrder", instance.RenderOrder);
            if (document.HasShadowFields) writer.WriteBoolean("receiveShadow", instance.ReceiveShadow);
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); Camera(writer, "camera", scene.Camera);
        if (scene.DirectionalShadowSelectionCamera is null) writer.WriteNull("directionalShadowSelectionCamera"); else Camera(writer, "directionalShadowSelectionCamera", scene.DirectionalShadowSelectionCamera);
        if (document.HasLightingFields) WriteForwardLighting(writer, scene.Lighting!);
        if (document.HasShadowFields) WriteForwardLightShadows(writer, scene.Lighting);
        writer.WriteEndObject();
    });

    private static void WriteForwardLighting(Utf8JsonWriter writer, ForwardSceneLighting lighting)
    {
        writer.WriteStartObject("lighting");
        writer.WritePropertyName("direct");
        lighting.DirectLights.WriteTo(writer);
        writer.WritePropertyName("hemisphere");
        if (lighting.Hemispheres.Count == 0) writer.WriteNullValue();
        if (lighting.Hemispheres.Count > 1) writer.WriteStartArray();
        foreach (var hemisphere in lighting.Hemispheres)
        {
            writer.WriteStartObject();
            Numbers(writer, "sky", [hemisphere.SkyColor.X, hemisphere.SkyColor.Y, hemisphere.SkyColor.Z]);
            Numbers(writer, "ground", [hemisphere.GroundColor.X, hemisphere.GroundColor.Y, hemisphere.GroundColor.Z]);
            Numbers(writer, "direction", [hemisphere.Direction.X, hemisphere.Direction.Y, hemisphere.Direction.Z]);
            writer.WriteNumber("intensity", hemisphere.Intensity);
            writer.WriteEndObject();
        }
        if (lighting.Hemispheres.Count > 1) writer.WriteEndArray();
        writer.WriteStartArray("falloff");
        foreach (var (id, value) in lighting.Falloff.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("id", id);
            writer.WriteNumber("distance", value.Distance);
            writer.WriteNumber("decay", value.Decay);
            if (value.Penumbra is { } penumbra) writer.WriteNumber("penumbra", penumbra); else writer.WriteNull("penumbra");
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        if (lighting.SpotCookies.Count > 0)
        {
            writer.WriteStartArray("spotCookies");
            foreach (var (id, texture) in lighting.SpotCookies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", id);
                Texture(writer, "texture", texture);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        if (lighting.RectAreaLights.Count != 0)
        {
            writer.WriteStartArray("rectArea");
            foreach (var light in lighting.RectAreaLights)
            {
                writer.WriteStartObject();
                writer.WriteString("id", light.Id);
                Numbers(writer, "position", [light.Position.X, light.Position.Y, light.Position.Z]);
                Numbers(writer, "right", [light.Right.X, light.Right.Y, light.Right.Z]);
                Numbers(writer, "up", [light.Up.X, light.Up.Y, light.Up.Z]);
                Numbers(writer, "color", [light.LinearColor.X, light.LinearColor.Y, light.LinearColor.Z]);
                writer.WriteNumber("width", light.Width);
                writer.WriteNumber("height", light.Height);
                writer.WriteNumber("intensity", light.Intensity);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    private static ForwardSceneLighting ReadForwardLighting(JsonElement value, RenderBudgetPolicy? budget, IReadOnlyDictionary<string, ForwardLightShadow>? shadows)
    {
        bool hasCookies = value.TryGetProperty("spotCookies", out _);
        bool hasRectangles = value.TryGetProperty("rectArea", out _);
        string[] fields = ["direct", "hemisphere", "falloff"];
        if (hasCookies) fields = [..fields, "spotCookies"];
        if (hasRectangles) fields = [..fields, "rectArea"];
        Fields(value, fields);
        var direct = RenderLighting.ParseJson(value.GetProperty("direct").GetRawText(), budget);
        RenderHemisphereLight[] hemispheres = value.GetProperty("hemisphere").ValueKind switch
        {
            JsonValueKind.Null => [],
            JsonValueKind.Array when budget is not null => Array(value, "hemisphere", 2,
                (int)Math.Min(16_777_216, budget.InputBytes / 64)).Select(ReadHemisphere).ToArray(),
            _ => [ReadHemisphere(value.GetProperty("hemisphere"))]
        };
        static RenderHemisphereLight ReadHemisphere(JsonElement hemisphereValue)
        {
            Fields(hemisphereValue, ["sky", "ground", "direction", "intensity"]);
            return RenderHemisphereLight.Restore(Vector3Value(hemisphereValue, "sky"), Vector3Value(hemisphereValue, "ground"),
                Number(hemisphereValue, "intensity"), Vector3Value(hemisphereValue, "direction"));
        }
        var falloff = new Dictionary<string, ForwardLightFalloff>(StringComparer.Ordinal);
        foreach (var entry in Array(value, "falloff", 0, direct.Count))
        {
            Fields(entry, ["id", "distance", "decay", "penumbra"]);
            falloff.Add(Text(entry, "id"), new(Number(entry, "distance"), Number(entry, "decay"),
                entry.GetProperty("penumbra").ValueKind == JsonValueKind.Null ? null : Number(entry, "penumbra")));
        }
        var cookies = new Dictionary<string, Texture2DAsset>(StringComparer.Ordinal);
        if (hasCookies)
            foreach (var entry in Array(value, "spotCookies", 1, direct.Count))
            {
                Fields(entry, ["id", "texture"]);
                cookies.Add(Text(entry, "id"), ReadTexture(entry.GetProperty("texture"), budget));
            }
        var rectangles = new List<RenderRectAreaLight>();
        if (hasRectangles)
            foreach (var entry in Array(value, "rectArea", 1, budget is null ? ForwardSceneLighting.MaximumRectAreaLights : (int)Math.Min(16_777_216, budget.InputBytes / 64)))
            {
                Fields(entry, ["id", "position", "right", "up", "color", "width", "height", "intensity"]);
                rectangles.Add(new(Text(entry, "id"), Vector3Value(entry, "position"), Vector3Value(entry, "right"),
                    Vector3Value(entry, "up"), Number(entry, "width"), Number(entry, "height"),
                    Vector3Value(entry, "color"), Number(entry, "intensity")));
            }
        return new(direct, falloff, shadows, cookies, rectangles, hemispheres);
    }

    private static void WriteForwardLightShadows(Utf8JsonWriter writer, ForwardSceneLighting? lighting)
    {
        writer.WriteStartArray("localShadows");
        if (lighting is not null)
            foreach (var (id, shadow) in lighting.LocalShadows.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", id);
                writer.WriteNumber("mapSize", shadow.MapSize);
                if (shadow.MapHeight != shadow.MapSize) writer.WriteNumber("mapHeight", shadow.MapHeight);
                writer.WriteNumber("bias", shadow.Bias);
                writer.WriteNumber("normalBias", shadow.NormalBias);
                writer.WriteNumber("radius", shadow.Radius);
                writer.WriteNumber("near", shadow.Near);
                writer.WriteNumber("far", shadow.Far);
                if (shadow.Filter != ForwardLocalShadowFilter.Legacy) writer.WriteString("filter", shadow.Filter.ToString());
                if (shadow.DirectionalProjection is { } projection) Numbers(writer, "directionalProjection", Matrix(projection));
                if (shadow.PostCompatiblePcf) writer.WriteBoolean("postCompatiblePcf", true);
                if (shadow.Cascades is { } cascades)
                {
                    writer.WriteStartObject("cascades");
                    Numbers(writer, "farDepths", cascades.FarDepths);
                    writer.WriteNumber("nearDepth", cascades.NearDepth);
                    writer.WriteNumber("blendFraction", cascades.BlendFraction);
                    writer.WriteNumber("casterDepthPadding", cascades.CasterDepthPadding);
                    writer.WriteNumber("depthBias", cascades.DepthBias);
                    writer.WriteNumber("pcfRadius", cascades.PcfRadius);
                    writer.WriteString("filter", cascades.Filter.ToString());
                    writer.WriteEndObject();
                }
                if (shadow.ExplicitCascades is { } explicitCascades)
                {
                    writer.WritePropertyName("explicitCascades");
                    explicitCascades.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
        writer.WriteEndArray();
    }

    private static Dictionary<string, ForwardLightShadow> ReadForwardLightShadows(JsonElement root, RenderBudgetPolicy? budget = null)
    {
        var shadows = new Dictionary<string, ForwardLightShadow>(StringComparer.Ordinal);
        foreach (var shadow in Array(root, "localShadows", 0, budget is null ? ForwardSceneLighting.MaximumLocalShadows : (int)Math.Min(16_777_216, budget.InputBytes / 64)))
        {
            string[] fields = ["id", "mapSize", "bias", "normalBias", "radius", "near", "far"];
            bool rectangular = shadow.TryGetProperty("mapHeight", out var height);
            if (rectangular) fields = [.. fields, "mapHeight"];
            bool filtered = shadow.TryGetProperty("filter", out _);
            bool directional = shadow.TryGetProperty("directionalProjection", out _);
            bool postCompatible = shadow.TryGetProperty("postCompatiblePcf", out var postPcf);
            if (filtered) fields = [.. fields, "filter"];
            if (directional) fields = [.. fields, "directionalProjection"];
            if (postCompatible) fields = [.. fields, "postCompatiblePcf"];
            bool cascaded = shadow.TryGetProperty("cascades", out var cascades);
            if (cascaded) fields = [.. fields, "cascades"];
            bool explicitCascaded = shadow.TryGetProperty("explicitCascades", out var explicitCascades);
            if (explicitCascaded) fields = [.. fields, "explicitCascades"];
            Fields(shadow, fields);
            shadows.Add(Text(shadow, "id"), new(shadow.GetProperty("mapSize").GetInt32(), Number(shadow, "bias"),
                Number(shadow, "normalBias"), Number(shadow, "radius"), Number(shadow, "near"), Number(shadow, "far"))
            {
                HeightOverride = rectangular ? height.GetInt32() : null,
                Filter = filtered ? EnumValue<ForwardLocalShadowFilter>(shadow, "filter") : ForwardLocalShadowFilter.Legacy,
                DirectionalProjection = directional ? MatrixValue(shadow, "directionalProjection") : null,
                PostCompatiblePcf = postCompatible && postPcf.GetBoolean(),
                Cascades = cascaded ? ReadForwardShadowCascades(shadow, cascades) : null,
                ExplicitCascades = explicitCascaded ? RenderDirectionalShadow.ParseJson(explicitCascades.GetRawText()) : null
            });
        }
        return shadows;
    }

    private static ForwardShadowCascades ReadForwardShadowCascades(JsonElement shadow, JsonElement cascades)
    {
        Fields(cascades, "farDepths", "nearDepth", "blendFraction", "casterDepthPadding", "depthBias", "pcfRadius", "filter");
        var farDepths = Array(cascades, "farDepths", 1, RenderDirectionalShadow.MaximumCascades).Select(value => value.GetSingle()).ToArray();
        return ForwardLightShadow.DirectionalCascades(farDepths, shadow.GetProperty("mapSize").GetInt32(),
            Number(cascades, "nearDepth"), Number(cascades, "blendFraction"), Number(cascades, "casterDepthPadding"),
            Number(cascades, "depthBias"), cascades.GetProperty("pcfRadius").GetInt32(),
            EnumValue<RenderShadowFilter>(cascades, "filter")).Cascades!;
    }


    private static ForwardRasterState ReadRasterState(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return default;
        string[] fields = ["side", "shadowSide", "depthTest", "depthWrite", "depthCompare", "polygonOffset", "forceSinglePass"];
        bool hasWireframe = value.TryGetProperty("wireframe", out var wireframe);
        bool hasCoverage = value.TryGetProperty("alphaToCoverage", out var coverage);
        if (hasWireframe) fields = [.. fields, "wireframe"];
        if (hasCoverage) fields = [.. fields, "alphaToCoverage"];
        bool hasThreeCoverage = value.TryGetProperty("threeAlphaToCoverage", out var threeCoverage);
        if (hasThreeCoverage) fields = [.. fields, "threeAlphaToCoverage"];
        bool hasStencil = value.TryGetProperty("stencil", out var stencil);
        bool hasColorWrite = value.TryGetProperty("colorWrite", out var colorWrite);
        if (hasStencil) fields = [.. fields, "stencil"];
        if (hasColorWrite) fields = [.. fields, "colorWrite"];
        bool hasColorBlend = value.TryGetProperty("colorBlend", out var colorBlend);
        bool hasSort = value.TryGetProperty("sortBackToFront", out var sort);
        if (hasColorBlend) fields = [.. fields, "colorBlend"];
        if (hasSort) fields = [.. fields, "sortBackToFront"];
        Fields(value, fields);
        if (hasColorBlend) Fields(colorBlend, "enabled", "source", "destination", "operation", "sourceAlpha", "destinationAlpha", "alphaOperation");
        if (hasStencil) Fields(stencil, "func", "ref", "funcMask", "writeMask", "fail", "zFail", "zPass");
        byte StencilByte(string name)
        {
            double number = Number(stencil, name);
            if (number is < 0 or > 255 || number != Math.Floor(number)) throw new RenderContractException("MATERIAL_STENCIL_STATE", $"Stencil '{name}' must be an integer 0..255.");
            return (byte)number;
        }
        var polygonOffset = value.GetProperty("polygonOffset");
        if (polygonOffset.ValueKind != JsonValueKind.Null) Fields(polygonOffset, "factor", "units");
        bool? Flag(string name) => value.GetProperty(name).ValueKind == JsonValueKind.Null ? null : value.GetProperty(name).GetBoolean();
        return new()
        {
            Side = EnumValue<ForwardSide>(value, "side"),
            ShadowSide = value.GetProperty("shadowSide").ValueKind == JsonValueKind.Null ? null : EnumValue<ForwardShadowSide>(value, "shadowSide"),
            DepthTest = Flag("depthTest"), DepthWrite = Flag("depthWrite"),
            DepthCompare = EnumValue<ForwardDepthCompare>(value, "depthCompare"),
            PolygonOffset = polygonOffset.ValueKind == JsonValueKind.Null ? null : new(Number(polygonOffset, "factor"), Number(polygonOffset, "units")),
            ForceSinglePass = value.GetProperty("forceSinglePass").GetBoolean(),
            Wireframe = hasWireframe && wireframe.GetBoolean(),
            AlphaToCoverage = hasCoverage && coverage.GetBoolean(),
            ThreeAlphaToCoverage = hasThreeCoverage && threeCoverage.GetBoolean(),
            StencilWrite = hasStencil,
            StencilFunc = hasStencil ? EnumValue<ForwardStencilFunc>(stencil, "func") : default,
            StencilRef = hasStencil ? StencilByte("ref") : (byte)0,
            StencilFuncMask = hasStencil && StencilByte("funcMask") is var funcMask && funcMask != 255 ? funcMask : null,
            StencilWriteMask = hasStencil && StencilByte("writeMask") is var writeMask && writeMask != 255 ? writeMask : null,
            StencilFail = hasStencil ? EnumValue<ForwardStencilOp>(stencil, "fail") : default,
            StencilZFail = hasStencil ? EnumValue<ForwardStencilOp>(stencil, "zFail") : default,
            StencilZPass = hasStencil ? EnumValue<ForwardStencilOp>(stencil, "zPass") : default,
            ColorWrite = hasColorWrite ? colorWrite.GetBoolean() : null,
            SortBackToFront = hasSort && sort.GetBoolean(),
            ColorBlend = hasColorBlend ? new(colorBlend.GetProperty("enabled").GetBoolean(),
                EnumValue<ForwardBlendFactor>(colorBlend, "source"), EnumValue<ForwardBlendFactor>(colorBlend, "destination"),
                EnumValue<ForwardBlendOperation>(colorBlend, "operation"), EnumValue<ForwardBlendFactor>(colorBlend, "sourceAlpha"),
                EnumValue<ForwardBlendFactor>(colorBlend, "destinationAlpha"), EnumValue<ForwardBlendOperation>(colorBlend, "alphaOperation")) : null
        };
    }

    private static void WriteRasterState(Utf8JsonWriter writer, ForwardRasterState state)
    {
        if (state == default) { writer.WriteNull("rasterState"); return; }
        writer.WriteStartObject("rasterState");
        writer.WriteString("side", state.Side.ToString());
        writer.WriteString("shadowSide", state.ShadowSide?.ToString());
        if (state.DepthTest is { } test) writer.WriteBoolean("depthTest", test); else writer.WriteNull("depthTest");
        if (state.DepthWrite is { } write) writer.WriteBoolean("depthWrite", write); else writer.WriteNull("depthWrite");
        writer.WriteString("depthCompare", state.DepthCompare.ToString());
        if (state.PolygonOffset is { } offset)
        {
            writer.WriteStartObject("polygonOffset");
            writer.WriteNumber("factor", offset.Factor);
            writer.WriteNumber("units", offset.Units);
            writer.WriteEndObject();
        }
        else writer.WriteNull("polygonOffset");
        writer.WriteBoolean("forceSinglePass", state.ForceSinglePass);
        if (state.Wireframe) writer.WriteBoolean("wireframe", true);
        if (state.AlphaToCoverage) writer.WriteBoolean("alphaToCoverage", true);
        if (state.ThreeAlphaToCoverage) writer.WriteBoolean("threeAlphaToCoverage", true);
        if (state.StencilWrite)
        {
            // Written only when used, so documents without stencil keep their bytes.
            writer.WriteStartObject("stencil");
            writer.WriteString("func", state.StencilFunc.ToString());
            writer.WriteNumber("ref", state.StencilRef);
            writer.WriteNumber("funcMask", state.StencilFuncMask ?? 255);
            writer.WriteNumber("writeMask", state.StencilWriteMask ?? 255);
            writer.WriteString("fail", state.StencilFail.ToString());
            writer.WriteString("zFail", state.StencilZFail.ToString());
            writer.WriteString("zPass", state.StencilZPass.ToString());
            writer.WriteEndObject();
        }
        if (state.ColorWrite is { } color) writer.WriteBoolean("colorWrite", color);
        if (state.SortBackToFront) writer.WriteBoolean("sortBackToFront", true);
        if (state.ColorBlend is { } blend)
        {
            writer.WriteStartObject("colorBlend");
            writer.WriteBoolean("enabled", blend.Enabled);
            writer.WriteString("source", blend.Source.ToString());
            writer.WriteString("destination", blend.Destination.ToString());
            writer.WriteString("operation", blend.Operation.ToString());
            writer.WriteString("sourceAlpha", blend.SourceAlpha.ToString());
            writer.WriteString("destinationAlpha", blend.DestinationAlpha.ToString());
            writer.WriteString("alphaOperation", blend.AlphaOperation.ToString());
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    internal static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) action(writer); return Encoding.UTF8.GetString(stream.ToArray()); }
    internal static void Crossfade(Utf8JsonWriter writer,ForwardInstance instance,ForwardScene scene,string name)
    {if(instance.LodCrossfade is not{} f){writer.WriteNull(name);return;}writer.WriteStartObject(name);writer.WriteString("previousMeshId",scene.Meshes[f.PreviousMeshIndex].Id);writer.WriteNumber("weight",f.Weight);writer.WriteBoolean("targetUsesLowerMask",f.TargetUsesLowerMask);writer.WriteEndObject();}
    internal static void Numbers(Utf8JsonWriter writer, string name, IEnumerable<float> values)
    { writer.WriteStartArray(name); foreach (float value in values) writer.WriteNumberValue(value); writer.WriteEndArray(); }
    internal static float[] Matrix(Matrix4x4 m) => [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];
    internal static void Texture(Utf8JsonWriter writer, string name, Texture2DAsset texture)
    {
        writer.WriteStartObject(name); writer.WriteNumber("width", texture.Width); writer.WriteNumber("height", texture.Height); writer.WriteString("colorSpace", texture.ColorSpace.ToString());
        if (texture.IsBlockCompressed)
        {
            writer.WriteString("storageFormat", texture.StorageFormat.ToString());
            writer.WriteBoolean("opaque", texture.Opaque);
        }
        if(texture.HasLegacySampler){writer.WriteString("filter", texture.Filter.ToString()); writer.WriteString("address", texture.Address.ToString());}
        else
        {
            writer.WriteStartObject("sampler");writer.WriteString("minFilter",texture.Sampler.MinFilter.ToString());writer.WriteString("magFilter",texture.Sampler.MagFilter.ToString());
            writer.WriteString("mipFilter",texture.Sampler.MipFilter.ToString());writer.WriteString("wrapU",texture.Sampler.WrapU.ToString());writer.WriteString("wrapV",texture.Sampler.WrapV.ToString());
            if (texture.Sampler.Anisotropy != 1)
            {
                writer.WriteNumber("version", 2);
                writer.WriteNumber("anisotropy", texture.Sampler.Anisotropy);
            }
            writer.WriteEndObject();
        }
        writer.WriteString("contentSha256", texture.ContentSha256);
        writer.WriteStartArray("mips"); for (int i = 0; i < texture.MipCount; i++) writer.WriteBase64StringValue(texture.Mip(i)); writer.WriteEndArray(); writer.WriteEndObject();
    }
    private static Texture2DAsset ReadTexture(JsonElement value,RenderBudgetPolicy? budget=null)
    {
        bool descriptor=value.TryGetProperty("sampler",out var sampler);
        bool block = value.TryGetProperty("storageFormat", out _);
        string[] fields = descriptor ? ["width", "height", "colorSpace", "sampler", "contentSha256", "mips"]
            : ["width", "height", "colorSpace", "filter", "address", "contentSha256", "mips"];
        Fields(value, block ? [..fields, "storageFormat", "opaque"] : fields);
        int width = value.GetProperty("width").GetInt32(), height = value.GetProperty("height").GetInt32();
        if (!block) RenderSceneBudget.TextureBytes(width,height,1,4,false,budget,1024);
        var levels = Array(value, "mips", 1, budget is null?11:31);
        TextureSampler settings;
        if(descriptor)
        {
            bool versioned = sampler.TryGetProperty("version", out var version);
            Fields(sampler, versioned ? ["minFilter","magFilter","mipFilter","wrapU","wrapV","version","anisotropy"] : ["minFilter","magFilter","mipFilter","wrapU","wrapV"]);
            int anisotropy = versioned ? sampler.GetProperty("anisotropy").GetInt32() : 1;
            if (versioned && (version.GetInt32() != 2 || anisotropy == 1)) throw new RenderContractException("SCENE_DOCUMENT_TEXTURE_SAMPLER_CANONICAL");
            settings = new TextureSampler(EnumValue<TextureFilter>(sampler,"minFilter"),EnumValue<TextureFilter>(sampler,"magFilter"),
                EnumValue<TextureMipFilter>(sampler,"mipFilter"),EnumValue<TextureWrap>(sampler,"wrapU"),EnumValue<TextureWrap>(sampler,"wrapV")) { Anisotropy = anisotropy };
        }
        else settings = TextureSampler.Legacy(EnumValue<TextureFilter>(value, "filter"), EnumValue<TextureAddress>(value, "address"), levels.Length > 1);
        var colorSpace = EnumValue<TextureColorSpace>(value, "colorSpace");
        Texture2DAsset texture;
        if (block)
        {
            var format = EnumValue<TextureStorageFormat>(value, "storageFormat");
            int limit = budget is null ? 1024 : 4096;
            if (width < 1 || width > limit || height < 1 || height > limit) throw new RenderContractException("TEXTURE_BLOCK_EXTENT");
            int maxLevels = 1 + BitOperations.Log2((uint)Math.Max(width, height));
            if (levels.Length > maxLevels) throw new RenderContractException("TEXTURE_BLOCK_MIPS");
            var sizes = levels.Select((_, i) => Texture2DAsset.BlockMipBytes(format, Math.Max(1, width >> i), Math.Max(1, height >> i))).ToArray();
            budget?.ValidateInput(sizes.Sum());
            var blocks = levels.Select((level, i) => Base64(level, sizes[i])).ToArray();
            bool opaque = value.GetProperty("opaque").GetBoolean();
            texture = Texture2DAsset.FromBlockCompressed(width, height, format, colorSpace, settings, blocks, opaque, budget);
            if (texture.Opaque != opaque) throw new RenderContractException("SCENE_DOCUMENT_TEXTURE_FORMAT");
        }
        else texture = new(width, height, Base64(levels[0], checked(width * height * 4)), colorSpace, settings, budget);
        if(descriptor && texture.HasLegacySampler)throw new RenderContractException("SCENE_DOCUMENT_TEXTURE_SAMPLER_CANONICAL");
        if (texture.MipCount != levels.Length || texture.ContentSha256 != Text(value, "contentSha256")) throw new RenderContractException("SCENE_DOCUMENT_TEXTURE_HASH");
        if (block) return texture;
        for (int i = 1; i < levels.Length; i++)
        { var extent = texture.Extent(i); if (!texture.Mip(i).SequenceEqual(Base64(levels[i], extent.Width * extent.Height * 4))) throw new RenderContractException("SCENE_DOCUMENT_TEXTURE_MIP"); }
        return texture;
    }
    private static void Camera(Utf8JsonWriter writer, string name, ForwardCamera camera)
    {
        writer.WriteStartObject(name); Numbers(writer, "viewProjection", Matrix(camera.ViewProjection)); Numbers(writer, "eye", [camera.Eye.X, camera.Eye.Y, camera.Eye.Z]);
        Numbers(writer, "viewDirection", [camera.ViewDirection.X, camera.ViewDirection.Y, camera.ViewDirection.Z]); writer.WriteBoolean("orthographic", camera.Orthographic);
        Numbers(writer, "lightViewProjection", Matrix(camera.LightViewProjection)); Numbers(writer, "directionToLight", [camera.DirectionToLight.X, camera.DirectionToLight.Y, camera.DirectionToLight.Z]);
        Numbers(writer, "lightColor", [camera.LightColor.X, camera.LightColor.Y, camera.LightColor.Z]); writer.WriteNumber("lightIntensity", camera.LightIntensity); writer.WriteNumber("ambient", camera.Ambient); writer.WriteNumber("exposure", camera.Exposure);
        Numbers(writer, "jitterPixels", [camera.JitterPixels.X, camera.JitterPixels.Y]);
        if (camera.ClearColor is { } clear) Numbers(writer, "clearColor", [clear.X, clear.Y, clear.Z, clear.W]);
        writer.WriteEndObject();
    }
    private static ForwardCamera ReadCamera(JsonElement camera)
    {
        string[] fields = ["viewProjection", "eye", "viewDirection", "orthographic", "lightViewProjection", "directionToLight",
            "lightColor", "lightIntensity", "ambient", "exposure", "jitterPixels"];
        bool hasClearColor = camera.TryGetProperty("clearColor", out _);
        Fields(camera, hasClearColor ? [..fields, "clearColor"] : fields);
        var clear = hasClearColor ? FloatArray(camera, "clearColor", 4, 4) : null;
        var jitter = FloatArray(camera, "jitterPixels", 2, 2);
        return new(MatrixValue(camera, "viewProjection"), Vector3Value(camera, "eye"), Vector3Value(camera, "viewDirection"), camera.GetProperty("orthographic").GetBoolean(), MatrixValue(camera, "lightViewProjection"),
            Vector3Value(camera, "directionToLight"), Vector3Value(camera, "lightColor"), Number(camera, "lightIntensity"), Number(camera, "ambient"), Number(camera, "exposure"))
        {
            JitterPixels = new(jitter[0], jitter[1]),
            ClearColor = clear is null ? null : new(clear[0], clear[1], clear[2], clear[3])
        };
    }
    private static void Fields(JsonElement value, params string[] fields)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new RenderContractException("SCENE_DOCUMENT_FIELDS");
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject()) if (!found.Add(property.Name) || !fields.Contains(property.Name, StringComparer.Ordinal)) throw new RenderContractException("SCENE_DOCUMENT_FIELDS");
        if (fields.Any(name => !found.Contains(name))) throw new RenderContractException("SCENE_DOCUMENT_FIELDS");
    }
    private static JsonElement[] Array(JsonElement parent, string name, int minimum, int maximum)
    {
        var array = parent.GetProperty(name); if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() < minimum || array.GetArrayLength() > maximum) throw new RenderContractException("SCENE_DOCUMENT_ARRAY");
        return array.EnumerateArray().ToArray();
    }
    private static float[] FloatArray(JsonElement parent, string name, int minimum, int maximum)
    {
        var result = Array(parent, name, minimum, maximum).Select(value => value.GetSingle()).ToArray();
        if (result.Any(value => !float.IsFinite(value))) throw new RenderContractException("SCENE_DOCUMENT_NONFINITE"); return result;
    }
    private static float Number(JsonElement parent, string name)
    { float value = parent.GetProperty(name).GetSingle(); if (!float.IsFinite(value)) throw new RenderContractException("SCENE_DOCUMENT_NONFINITE"); return value; }
    private static string Text(JsonElement parent, string name)
    { var value = parent.GetProperty(name); string? text = value.GetString(); if (text is null || text.Length > 4096) throw new RenderContractException("SCENE_DOCUMENT_TEXT"); return text; }
    private static string? NullableText(JsonElement parent, string name) => parent.GetProperty(name).ValueKind == JsonValueKind.Null ? null : Text(parent, name);
    private static T EnumValue<T>(JsonElement parent, string name) where T : struct, Enum
    { string text = Text(parent, name); if (!Enum.TryParse<T>(text, false, out var value) || !Enum.IsDefined(value) || value.ToString() != text) throw new RenderContractException("SCENE_DOCUMENT_ENUM"); return value; }
    private static byte[] Base64(JsonElement value, int maximum)
    { if (value.ValueKind != JsonValueKind.String || value.GetRawText().Length > ((long)maximum + 2) / 3 * 4 + 2) throw new RenderContractException("SCENE_DOCUMENT_BASE64"); var bytes = value.GetBytesFromBase64(); if (bytes.Length > maximum) throw new RenderContractException("SCENE_DOCUMENT_BASE64"); return bytes; }
    private static Vector3 Vector3Value(JsonElement parent, string name) { var v = FloatArray(parent, name, 3, 3); return new(v[0], v[1], v[2]); }
    private static Vector4 Vector4Value(JsonElement parent, string name) { var v = FloatArray(parent, name, 4, 4); return new(v[0], v[1], v[2], v[3]); }
    private static Matrix4x4 MatrixValue(JsonElement parent, string name)
    { var m = FloatArray(parent, name, 16, 16); return new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]); }
    private static long Budget(long bytes, long additional) { long total = checked(bytes + additional); if (total > RenderSceneDocument.MaximumOwnedBytes) throw new RenderContractException("SCENE_DOCUMENT_OWNED_BUDGET"); return total; }
}
