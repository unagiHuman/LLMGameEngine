using System.Numerics;
using Engine.Gameplay;

namespace Engine.Assets;

internal sealed partial class GltfReader
{
    private (SceneGraph Graph, GltfPrimitivePlacement[] Placements, int SceneIndex) ReadHierarchy(int[][] meshes, GltfPrimitiveAsset[] primitives, GltfImportOptions options)
    {
        var nodes = Array(root, "nodes", Capacity(SceneGraph.MaximumNodes - 1, 64)); int[] parents = Enumerable.Repeat(-1, nodes.Length).ToArray();
        var definitions = new SceneNodeDefinition[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            foreach (var child in Array(nodes[i], "children", nodes.Length))
            {
                int index = child.GetInt32();
                if (index < 0 || index >= nodes.Length || parents[index] != -1) Fail("GLTF_NODE_PARENT", $"nodes[{i}].children");
                parents[index] = i;
            }
            if (!includeAnimation && nodes[i].TryGetProperty("skin", out _)) Fail("GLTF_NODE_SKIN_UNSUPPORTED", $"nodes[{i}]");
            if (nodes[i].TryGetProperty("weights", out _))
                _ = NodeMorphWeights(nodes[i], meshes, primitives, $"nodes[{i}]");
            if (includeAnimation && nodes[i].TryGetProperty("skin", out _) && !nodes[i].TryGetProperty("mesh", out _)) Fail("GLTF_SKIN_MESH", $"nodes[{i}]");
        }
        for (int i = 0; i < nodes.Length; i++) definitions[i] = new("node/" + i, parents[i] < 0 ? null : "node/" + parents[i],
            NodeTransform(nodes[i], i), Text(nodes[i], "name", "Node " + i));
        // Validate even an unselected hierarchy: a cycle or multiple parent is never silently accepted.
        var global = NewGraph(); global.AddNodes(definitions);
        var scenes = Array(root, "scenes", Capacity(256, 16)); int selected = options.SceneIndex ?? OptionalInt(root, "scene", scenes.Length == 0 ? -1 : 0);
        int[] roots;
        if (scenes.Length == 0)
        {
            if (selected != -1) Fail("GLTF_SCENE_INDEX", "scene");
            roots = Enumerable.Range(0, nodes.Length).Where(i => parents[i] < 0).ToArray();
        }
        else
        {
            if (selected < 0 || selected >= scenes.Length) Fail("GLTF_SCENE_INDEX", "scene");
            roots = Array(scenes[selected], "nodes", nodes.Length).Select(n => n.GetInt32()).ToArray();
            if (roots.Any(i => i < 0 || i >= nodes.Length || parents[i] != -1) || roots.Distinct().Count() != roots.Length) Fail("GLTF_SCENE_ROOTS", "scenes[" + selected + "]");
        }
        var included = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<int>(roots);
        while (queue.TryDequeue(out int index))
        {
            included.Add("node/" + index);
            foreach (var child in Array(nodes[index], "children", nodes.Length)) queue.Enqueue(child.GetInt32());
        }
        var declarations = new List<SceneNodeDefinition> { new("root", null, Matrix4x4.Identity, "Imported scene") };
        var placements = new List<GltfPrimitivePlacement>();
        foreach (var definition in definitions.Where(n => included.Contains(n.Id)))
        {
            int i = int.Parse(definition.Id.AsSpan(5), System.Globalization.CultureInfo.InvariantCulture); var node = nodes[i];
            var components = new List<SceneComponent>();
            if (node.TryGetProperty("extras", out var extras)) components.Add(new("gltf.extras", 1, extras.GetRawText()));
            if (node.TryGetProperty("extensions", out var extensions)) components.Add(new("gltf.extensions", 1, extensions.GetRawText()));
            if (node.TryGetProperty("camera", out var camera)) components.Add(new("gltf.camera", 1, camera.GetRawText()));
            declarations.Add(definition with { ParentId = definition.ParentId ?? "root", Components = components.ToArray() });
            if (node.TryGetProperty("mesh", out _))
            {
                int mesh = Integer(node, "mesh", 0, meshes.Length - 1);
                int? skin = node.TryGetProperty("skin", out _) ? Integer(node, "skin", 0, Array(root, "skins", Capacity(32, 16)).Length - 1) : null;
                var morphWeights = NodeMorphWeights(node, meshes, primitives, definition.Id);
                foreach (int primitive in meshes[mesh])
                {
                    if (sourceBudget is not null) CookedBudget(256);
                    placements.Add(new(definition.Id, primitive, skin) { MorphWeights = morphWeights });
                }
            }
        }
        var graph = NewGraph(); graph.AddNodes(declarations); return (graph, placements.ToArray(), selected);
    }
    private static Matrix4x4 NodeTransform(System.Text.Json.JsonElement node, int index)
    {
        if (node.TryGetProperty("matrix", out _))
        {
            if (node.TryGetProperty("translation", out _) || node.TryGetProperty("rotation", out _) || node.TryGetProperty("scale", out _)) Fail("GLTF_NODE_MATRIX_TRS", $"nodes[{index}]");
            float[] m = Vector(node, "matrix", 16, []);
            // glTF column-major values become the row-vector transpose by reading in this order.
            return new(m[0],m[1],m[2],m[3],m[4],m[5],m[6],m[7],m[8],m[9],m[10],m[11],m[12],m[13],m[14],m[15]);
        }
        float[] t = Vector(node, "translation", 3, [0, 0, 0]), r = Vector(node, "rotation", 4, [0, 0, 0, 1]), s = Vector(node, "scale", 3, [1, 1, 1]);
        var rotation = new Quaternion(r[0], r[1], r[2], r[3]);
        if (MathF.Abs(rotation.LengthSquared() - 1) > .0001f) Fail("GLTF_NODE_ROTATION", $"nodes[{index}]");
        return SceneTransform.Trs(new(t[0], t[1], t[2]), rotation, new(s[0], s[1], s[2]));
    }
}
