using System.Collections.ObjectModel;
using System.Numerics;

namespace Engine.Gameplay;

/// <summary>Presentation/authoring hierarchy. Float matrices never update authoritative Simulation implicitly.</summary>
public sealed partial class SceneGraph
{
    public const int MaximumNodes = 4096, MaximumComponentsPerNode = 16;
    public const int MaximumOwnedUtf8Bytes = 16 * 1024 * 1024;
    internal long? InputBudget { get; }
    internal int NodeLimit => InputBudget is long bytes ? (int)Math.Min(Array.MaxLength, bytes / 64) : MaximumNodes;

    public SceneGraph() { }
    public SceneGraph(long inputBytes)
    {
        if (inputBytes < 1) throw new GameException("SCENE_OWNED_BUDGET");
        InputBudget = inputBytes;
    }

    private Dictionary<string, SceneNodeDefinition> nodes = new(StringComparer.Ordinal);
    private Dictionary<string, Matrix4x4> worlds = new(StringComparer.Ordinal);
    private bool mutating;
    public int Count => nodes.Count;
    public long Revision { get; private set; }

    public bool Contains(string id) => nodes.ContainsKey(id);
    public SceneNode Get(string id)
    {
        var node = Find(nodes, id);
        return new(node.Id, node.Name ?? node.Id, node.ParentId, node.LocalTransform, worlds[id], node.Components ?? []);
    }
    public SceneNode[] Nodes => nodes.Keys.Order(StringComparer.Ordinal).Select(Get).ToArray();
    public string[] Children(string? parentId = null)
    {
        if (parentId is not null) _ = Find(nodes, parentId);
        return nodes.Values.Where(n => n.ParentId == parentId).Select(n => n.Id).Order(StringComparer.Ordinal).ToArray();
    }
    public string[] Subtree(string id)
    {
        _ = Find(nodes, id);
        var children = nodes.Values.Where(n => n.ParentId is not null).ToLookup(n => n.ParentId!, StringComparer.Ordinal);
        var result = new List<string>(); var queue = new Queue<string>(); queue.Enqueue(id);
        while (queue.TryDequeue(out var current))
        {
            result.Add(current);
            foreach (var child in children[current].OrderBy(n => n.Id, StringComparer.Ordinal)) queue.Enqueue(child.Id);
        }
        return result.ToArray();
    }

    public void Create(string id, Matrix4x4 localTransform, string? parentId = null, string? name = null,
        IEnumerable<SceneComponent>? components = null)
        => AddNodes([new(id, parentId, localTransform, name, components?.Take(MaximumComponentsPerNode + 1).ToArray())]);

    /// <summary>Declarations may refer to later nodes. Validate the complete candidate before publication.</summary>
    public void AddNodes(IEnumerable<SceneNodeDefinition> definitions) => Change(candidate =>
    {
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions.Take(NodeLimit + 1))
        {
            if (definition is null) throw new GameException("SCENE_NODE_NULL");
            ValidateId(definition.Id);
            if (!candidate.TryAdd(definition.Id, definition with { Components = definition.Components?.ToArray() }))
                throw new GameException("SCENE_NODE_DUPLICATE");
            if (candidate.Count > NodeLimit) throw new GameException("SCENE_NODE_CAPACITY");
        }
    });
    public void SetLocalTransform(string id, Matrix4x4 value) => Change(candidate =>
        candidate[id] = Find(candidate, id) with { LocalTransform = value });
    public void SetWorldTransform(string id, Matrix4x4 value) => Change(candidate =>
    {
        var node = Find(candidate, id);
        candidate[id] = node with { LocalTransform = ToLocal(value, node.ParentId) };
    });
    /// <summary>Row-vector convention: world = local * parentWorld. PreserveWorld retains shear without TRS decomposition.</summary>
    public void Attach(string id, string parentId, bool preserveWorld = true) => Reparent(id, parentId, preserveWorld);
    public void Detach(string id, bool preserveWorld = true) => Reparent(id, null, preserveWorld);
    public void Reparent(string id, string? parentId, bool preserveWorld = true) => Change(candidate =>
    {
        var node = Find(candidate, id);
        if (parentId is not null) _ = Find(candidate, parentId);
        var local = preserveWorld ? ToLocal(worlds[id], parentId) : node.LocalTransform;
        candidate[id] = node with { ParentId = parentId, LocalTransform = local };
    });
    public void SetComponent(string id, SceneComponent component) => Change(candidate =>
    {
        ArgumentNullException.ThrowIfNull(component); var node = Find(candidate, id);
        candidate[id] = node with { Components = (node.Components ?? []).Where(c => c.TypeId != component.TypeId).Append(component).ToArray() };
    });
    public void RemoveComponent(string id, string typeId) => Change(candidate =>
    {
        ValidateId(typeId); var node = Find(candidate, id);
        if (!(node.Components ?? []).Any(c => c.TypeId == typeId)) throw new GameException("SCENE_COMPONENT_MISSING");
        candidate[id] = node with { Components = node.Components!.Where(c => c.TypeId != typeId).ToArray() };
    });
    /// <summary>Remove the entire subtree. References from retained nodes reject removal atomically.</summary>
    public void RemoveSubtree(string id) => Change(candidate =>
    {
        foreach (string child in Subtree(id)) candidate.Remove(child);
    });

    private Matrix4x4 ToLocal(Matrix4x4 world, string? parentId)
    {
        ValidateTransform(world);
        if (parentId is null) return world;
        _ = Find(nodes, parentId);
        if (!Matrix4x4.Invert(worlds[parentId], out var inverse)) throw new GameException("SCENE_PARENT_SINGULAR");
        // The input is affine. The general inverse can round its homogeneous 1;
        // retain that exact affine column rather than introducing projective drift.
        ValidateFinite(inverse);
        inverse.M14 = inverse.M24 = inverse.M34 = 0; inverse.M44 = 1;
        return world * inverse;
    }
    private void Change(Action<Dictionary<string, SceneNodeDefinition>> edit)
    {
        if (mutating) throw new GameException("SCENE_REENTRANT_MUTATION");
        if (Revision == long.MaxValue) throw new GameException("SCENE_REVISION_OVERFLOW");
        mutating = true;
        try
        {
            var candidate = new Dictionary<string, SceneNodeDefinition>(nodes, StringComparer.Ordinal);
            edit(candidate); var transforms = Validate(candidate);
            nodes = candidate; worlds = transforms; Revision++;
        }
        finally { mutating = false; }
    }
    private static SceneNodeDefinition Find(Dictionary<string, SceneNodeDefinition> source, string id)
    {
        ValidateId(id);
        return source.TryGetValue(id, out var node) ? node : throw new GameException("SCENE_NODE_MISSING");
    }
    internal static void ValidateId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128 || id.Any(char.IsControl)) throw new GameException("SCENE_ID");
        try { _ = new System.Text.UTF8Encoding(false, true).GetByteCount(id); }
        catch (System.Text.EncoderFallbackException) { throw new GameException("SCENE_ID"); }
    }
    internal static void ValidateTransform(Matrix4x4 matrix)
    {
        ValidateFinite(matrix);
        if (matrix.M14 != 0 || matrix.M24 != 0 || matrix.M34 != 0 || matrix.M44 != 1) throw new GameException("SCENE_TRANSFORM_AFFINE");
    }
    private static void ValidateFinite(Matrix4x4 matrix)
    {
        ReadOnlySpan<float> values = [matrix.M11,matrix.M12,matrix.M13,matrix.M14,matrix.M21,matrix.M22,matrix.M23,matrix.M24,
            matrix.M31,matrix.M32,matrix.M33,matrix.M34,matrix.M41,matrix.M42,matrix.M43,matrix.M44];
        foreach (float value in values) if (!float.IsFinite(value)) throw new GameException("SCENE_TRANSFORM_NONFINITE");
    }
    private Dictionary<string, Matrix4x4> Validate(Dictionary<string, SceneNodeDefinition> candidate)
    {
        if (candidate.Count > NodeLimit) throw new GameException("SCENE_NODE_CAPACITY");
        long bytes = 0;
        foreach (var node in candidate.Values)
        {
            ValidateId(node.Id); ValidateId(node.Name ?? node.Id); ValidateTransform(node.LocalTransform);
            bytes += System.Text.Encoding.UTF8.GetByteCount(node.Id) + System.Text.Encoding.UTF8.GetByteCount(node.Name ?? node.Id) + 64;
            if (node.ParentId is not null) { _ = Find(candidate, node.ParentId); bytes += System.Text.Encoding.UTF8.GetByteCount(node.ParentId); }
            var components = node.Components ?? [];
            if (components.Length > MaximumComponentsPerNode) throw new GameException("SCENE_COMPONENT_CAPACITY");
            var types = new HashSet<string>(StringComparer.Ordinal);
            foreach (var component in components)
            {
                if (component is null || !types.Add(component.TypeId)) throw new GameException("SCENE_COMPONENT_DUPLICATE");
                bytes += component.OwnedUtf8Bytes;
                foreach (var target in component.References.Values)
                    if (!candidate.ContainsKey(target)) throw new GameException("SCENE_REFERENCE_UNRESOLVED");
            }
            if (bytes > (InputBudget ?? MaximumOwnedUtf8Bytes)) throw new GameException("SCENE_OWNED_BUDGET");
        }
        var children = candidate.Values.Where(n => n.ParentId is not null).ToLookup(n => n.ParentId!, StringComparer.Ordinal);
        var result = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        var queue = new Queue<SceneNodeDefinition>(candidate.Values.Where(n => n.ParentId is null).OrderBy(n => n.Id, StringComparer.Ordinal));
        while (queue.TryDequeue(out var node))
        {
            var world = node.ParentId is null ? node.LocalTransform : node.LocalTransform * result[node.ParentId];
            ValidateTransform(world); result.Add(node.Id, world);
            foreach (var child in children[node.Id].OrderBy(n => n.Id, StringComparer.Ordinal)) queue.Enqueue(child);
        }
        if (result.Count != candidate.Count) throw new GameException("SCENE_HIERARCHY_CYCLE");
        return result;
    }
}

/// <summary>Input declaration; arrays are copied before adoption. Null components means none.</summary>
public sealed record SceneNodeDefinition(string Id, string? ParentId, Matrix4x4 LocalTransform,
    string? Name = null, SceneComponent[]? Components = null);

/// <summary>Immutable owned observation. Components carry data, never plugin CLR objects or callbacks.</summary>
public sealed class SceneNode
{
    public string Id { get; }
    public string Name { get; }
    public string? ParentId { get; }
    public Matrix4x4 LocalTransform { get; }
    public Matrix4x4 WorldTransform { get; }
    public ReadOnlyCollection<SceneComponent> Components { get; }
    internal SceneNode(string id, string name, string? parentId, Matrix4x4 local, Matrix4x4 world, SceneComponent[] components)
    { Id = id; Name = name; ParentId = parentId; LocalTransform = local; WorldTransform = world; Components = Array.AsReadOnly(components.ToArray()); }
    public SceneComponent Component(string typeId) => Components.FirstOrDefault(c => c.TypeId == typeId)
        ?? throw new GameException("SCENE_COMPONENT_MISSING");
}

public static class SceneTransform
{
    /// <summary>Metres/radians, row vectors, S * R * T. Singular scale is legal until an inverse is required.</summary>
    public static Matrix4x4 Trs(Vector3 translation, Quaternion rotation, Vector3 scale)
    {
        float length = rotation.LengthSquared();
        if (!float.IsFinite(length) || length < 1e-12f) throw new GameException("SCENE_ROTATION");
        var result = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(rotation)) * Matrix4x4.CreateTranslation(translation);
        SceneGraph.ValidateTransform(result); return result;
    }
}
