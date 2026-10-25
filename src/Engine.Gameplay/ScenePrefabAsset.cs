using System.Collections.ObjectModel;
using System.Numerics;

namespace Engine.Gameplay;

/// <summary>Immutable subtree template with arbitrary versioned component data and explicitly remapped internal references.</summary>
public sealed class ScenePrefabAsset
{
    private readonly SceneGraph template;
    public string RootId { get; }
    public int Count => template.Count;
    private ScenePrefabAsset(SceneGraph template, string rootId) { this.template = template; RootId = rootId; }

    public static ScenePrefabAsset Capture(SceneGraph source, string rootId)
    {
        ArgumentNullException.ThrowIfNull(source);
        var nodes = source.Subtree(rootId).Select(source.Get).Select(n => new SceneNodeDefinition(n.Id,
            n.Id == rootId ? null : n.ParentId, n.LocalTransform, n.Name, n.Components.ToArray()));
        var owned = new SceneGraph();
        try { owned.AddNodes(nodes); }
        catch (GameException error) when (error.Code == "SCENE_REFERENCE_UNRESOLVED") { throw new GameException("PREFAB_EXTERNAL_REFERENCE"); }
        return new(owned, rootId);
    }
    /// <summary>Root local = template root local * placement. All namespaced IDs/references adopt in one graph change.</summary>
    public ScenePrefabInstance Instantiate(SceneGraph destination, string instanceId, Matrix4x4? placement = null, string? parentId = null)
    {
        ArgumentNullException.ThrowIfNull(destination); SceneGraph.ValidateId(instanceId);
        Matrix4x4 transform = placement ?? Matrix4x4.Identity; SceneGraph.ValidateTransform(transform);
        var map = template.Nodes.ToDictionary(n => n.Id, n => instanceId + "/" + n.Id, StringComparer.Ordinal);
        var declarations = template.Nodes.Select(n => new SceneNodeDefinition(map[n.Id],
            n.Id == RootId ? parentId : map[n.ParentId!], n.Id == RootId ? n.LocalTransform * transform : n.LocalTransform,
            n.Name, n.Components.Select(c => c.Remap(map)).ToArray())).ToArray();
        destination.AddNodes(declarations);
        return new(map[RootId], new ReadOnlyDictionary<string, string>(map));
    }
    public string ToJson() => SceneGraphJson.Write(template, RootId);
    public static ScenePrefabAsset FromJson(string json)
    {
        var (graph, root) = SceneGraphJson.Read(json, true);
        if (root is null || !graph.Contains(root) || graph.Subtree(root).Length != graph.Count) throw new GameException("PREFAB_ROOT");
        return new(graph, root);
    }
}

public sealed record ScenePrefabInstance(string RootId, ReadOnlyDictionary<string, string> NodeIds);
