namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    // Only used inside the renderer's validated retained scene transaction.
    internal void SetThreeRenderOrder(string id, float order)
    {
        BeginEdit(RenderSceneElementKind.Instance, id, valueEdit: true);
        ValidateRenderOrder(id, order);
        var entry = FindValueRow(id);
        ValueRows[id] = entry with { RenderOrder = order };
        Changed(RenderSceneChangeImpact.Values);
    }

    internal void SetThreeFrustumCulling(string id, bool enabled)
    {
        BeginEdit(RenderSceneElementKind.Instance, id, valueEdit: true);
        var entry = FindValueRow(id);
        ValueRows[id] = entry with { DisableFrustumCulling = !enabled };
        Changed(RenderSceneChangeImpact.Values);
    }

    internal void SetThreeReceiveShadow(string id, bool enabled)
    {
        BeginEdit(RenderSceneElementKind.Instance, id, valueEdit: true);
        var entry = FindValueRow(id);
        ValueRows[id] = entry with { ReceiveShadow = enabled };
        Changed(RenderSceneChangeImpact.Values);
    }

    private RenderSceneBuilder? batchValueSource;

    // A second edit of the same row must see the first edit in this transaction.
    private IDictionary<string, InstanceEntry> ValueRows => batchValueSource is null ? instances : batchScratch!.Entries;
    private InstanceEntry? ValueRow(string id)
    {
        if (!ValueRows.TryGetValue(id, out var entry) && batchValueSource is { } source)
            source.instances.TryGetValue(id, out entry);
        return entry;
    }

    private InstanceEntry FindValueRow(string id) => ValueRow(id) ?? throw MissingReference("instance", id);

    // CPU-only staging. A committed frame receives immutable payloads and
    // private copies of the changed indices and subjects, never these maps.
    private sealed class BatchScratch
    {
        internal readonly Dictionary<string, InstanceEntry> Entries = new(StringComparer.Ordinal);
        internal readonly Dictionary<(RenderSceneElementKind? Kind, string Id), RenderSceneChangeImpact> Changes = [];
        internal bool AttributesOnly = true;
        internal RenderSceneBuilder? Candidate;
        private object? layout;
        private readonly Dictionary<string, BatchKey> paths = new(StringComparer.Ordinal);
        internal BatchKey PathFor(object currentLayout, string id)
        {
            if (layout != currentLayout) { paths.Clear(); layout = currentLayout; }
            if (!paths.TryGetValue(id, out var key)) paths[id] = key = new(id);
            return key;
        }
        internal readonly HashSet<string> Subjects = new(StringComparer.Ordinal);

        internal void Clear()
        {
            Entries.Clear();
            AttributesOnly = true;
            Changes.Clear();
            Subjects.Clear();
        }
    }
    private BatchScratch? batchScratch;

    internal sealed class BatchKey(string id)
    {
        internal readonly string Id = id;
        internal readonly string[] Path = ["Instance:" + id];
    }

    internal void SetThreeBatchValues(string id, System.Numerics.Vector3 color, ForwardInstanceAttribute[] attributes)
        => SetOwnedThreeBatchValues(new(id), color, (ForwardInstanceAttribute[])attributes.Clone());

    internal void SetOwnedThreeBatchValues(BatchKey key, System.Numerics.Vector3 color, ForwardInstanceAttribute[] attributes)
    {
        string id = key.Id;
        BeginEdit(RenderSceneElementKind.Instance, id, key);
        var entry = FindValueRow(id);
        ForwardInstance.ValidateInstanceValues(id, color, attributes, deviceBudget: deviceBudget is not null);
        var next = entry with { Color = color, Attributes = attributes.Length == 0 ? null : Array.AsReadOnly(attributes) };
        ValueRows[id] = next;
        Changed(RenderSceneChangeImpact.Values);
    }
}
