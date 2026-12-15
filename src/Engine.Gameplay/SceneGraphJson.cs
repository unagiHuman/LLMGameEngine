using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Gameplay;

public sealed partial class SceneGraph
{
    public string ToJson() => SceneGraphJson.Write(this, null);
    public static SceneGraph FromJson(string json, long inputBytes) => SceneGraphJson.Read(json, false, inputBytes).Graph;
    public static SceneGraph FromJson(string json) => SceneGraphJson.Read(json, false).Graph;
}

/// <summary>Explicit schema independent of GameScene v1, with no reflection or polymorphic CLR type loading.</summary>
internal static class SceneGraphJson
{
    private const int MaximumJsonBytes = 32 * 1024 * 1024;
    internal static string Write(SceneGraph graph, string? prefabRoot)
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1);
            writer.WriteString("format", prefabRoot is null ? "scene-graph-v1" : "scene-prefab-v1");
            if (prefabRoot is not null) writer.WriteString("rootId", prefabRoot);
            writer.WriteStartArray("nodes");
            foreach (var node in graph.Nodes)
            {
                writer.WriteStartObject(); writer.WriteString("id", node.Id); writer.WriteString("name", node.Name);
                writer.WriteString("parentId", node.ParentId); writer.WriteStartArray("localTransform");
                Matrix4x4 m = node.LocalTransform;
                foreach (float value in new[] { m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44 }) writer.WriteNumberValue(value);
                writer.WriteEndArray(); writer.WriteStartArray("components");
                foreach (var component in node.Components.OrderBy(c => c.TypeId, StringComparer.Ordinal))
                {
                    writer.WriteStartObject(); writer.WriteString("typeId", component.TypeId); writer.WriteNumber("version", component.Version);
                    writer.WritePropertyName("data"); writer.WriteRawValue(component.Json);
                    writer.WriteStartObject("references");
                    foreach (var pair in component.References.OrderBy(p => p.Key, StringComparer.Ordinal)) writer.WriteString(pair.Key, pair.Value);
                    writer.WriteEndObject(); writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        if (stream.Length > (graph.InputBudget ?? MaximumJsonBytes)) throw new GameException("SCENE_JSON_BUDGET");
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    internal static (SceneGraph Graph, string? Root) Read(string json, bool prefab, long? inputBytes = null)
    {
        var result = inputBytes is long bytes ? new SceneGraph(bytes) : new SceneGraph();
        int jsonLimit = (int)Math.Min(inputBytes ?? MaximumJsonBytes, Array.MaxLength);
        if (json is null || Encoding.UTF8.GetByteCount(json) > jsonLimit) throw new GameException("SCENE_JSON_BUDGET");
        try
        {
            using var document = GameFormat.ParseStrict(Encoding.UTF8.GetBytes(json), jsonLimit); var root = document.RootElement;
            Fields(root, prefab ? ["schemaVersion", "format", "rootId", "nodes"] : ["schemaVersion", "format", "nodes"]);
            if (root.GetProperty("schemaVersion").GetInt32() != 1 || Text(root, "format") != (prefab ? "scene-prefab-v1" : "scene-graph-v1")) throw new GameException("SCENE_JSON_SCHEMA");
            var array = root.GetProperty("nodes");
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > result.NodeLimit) throw new GameException("SCENE_NODE_CAPACITY");
            var nodes = new List<SceneNodeDefinition>();
            foreach (var node in array.EnumerateArray())
            {
                Fields(node, "id", "name", "parentId", "localTransform", "components"); var matrix = node.GetProperty("localTransform");
                if (matrix.ValueKind != JsonValueKind.Array || matrix.GetArrayLength() != 16) throw new GameException("SCENE_TRANSFORM_SHAPE");
                float[] m = matrix.EnumerateArray().Select(v => v.GetSingle()).ToArray();
                var transform = new Matrix4x4(m[0],m[1],m[2],m[3],m[4],m[5],m[6],m[7],m[8],m[9],m[10],m[11],m[12],m[13],m[14],m[15]);
                var components = node.GetProperty("components");
                if (components.ValueKind != JsonValueKind.Array || components.GetArrayLength() > SceneGraph.MaximumComponentsPerNode) throw new GameException("SCENE_COMPONENT_CAPACITY");
                var values = components.EnumerateArray().Select(c =>
                {
                    Fields(c, "typeId", "version", "data", "references"); var references = c.GetProperty("references");
                    if (references.ValueKind != JsonValueKind.Object) throw new GameException("SCENE_JSON_SCHEMA");
                    return new SceneComponent(Text(c, "typeId"), c.GetProperty("version").GetInt32(), c.GetProperty("data").GetRawText(),
                        references.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? throw new GameException("SCENE_JSON_SCHEMA"), StringComparer.Ordinal));
                }).ToArray();
                var parent = node.GetProperty("parentId");
                nodes.Add(new(Text(node, "id"), parent.ValueKind == JsonValueKind.Null ? null : parent.GetString(), transform, Text(node, "name"), values));
            }
            result.AddNodes(nodes); return (result, prefab ? Text(root, "rootId") : null);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new GameException("SCENE_JSON_SCHEMA"); }
    }
    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString() ?? throw new GameException("SCENE_JSON_SCHEMA");
    private static void Fields(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Count() != names.Length
            || element.EnumerateObject().Any(p => !names.Contains(p.Name, StringComparer.Ordinal))) throw new GameException("SCENE_JSON_SCHEMA");
    }
}
