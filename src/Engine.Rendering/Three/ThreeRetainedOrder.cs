namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    // Only used inside the renderer's validated retained scene transaction.
    internal void SetThreeRenderOrder(string id, float order)
    {
        BeginEdit(RenderSceneElementKind.Instance, id);
        ValidateRenderOrder(id, order);
        var entry = Find(instances, id, "instance");
        instances[id] = entry with { RenderOrder = order };
        Changed(RenderSceneChangeImpact.Values);
    }

    internal void SetThreeFrustumCulling(string id, bool enabled)
    {
        BeginEdit(RenderSceneElementKind.Instance, id);
        var entry = Find(instances, id, "instance");
        instances[id] = entry with { DisableFrustumCulling = !enabled };
        Changed(RenderSceneChangeImpact.Values);
    }

    internal void SetThreeReceiveShadow(string id, bool enabled)
    {
        BeginEdit(RenderSceneElementKind.Instance, id);
        var entry = Find(instances, id, "instance");
        instances[id] = entry with { ReceiveShadow = enabled };
        Changed(RenderSceneChangeImpact.Values);
    }

    private RenderSceneBuilder? batchValueSource;

    // CPU-only staging. A committed frame receives immutable payloads and
    // private copies of the changed indices and subjects, never these maps.
    private sealed class BatchScratch
    {
        internal readonly Dictionary<string, InstanceEntry> Entries = new(StringComparer.Ordinal);
        internal readonly Dictionary<(RenderSceneElementKind? Kind, string Id), RenderSceneChangeImpact> Changes = [];
        internal readonly Dictionary<(RenderSceneElementKind Kind, string Id), long> Generations = [];
        internal readonly HashSet<string> Subjects = new(StringComparer.Ordinal);

        internal void Clear()
        {
            Entries.Clear();
            Generations.Clear();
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
        InstanceEntry entry;
        if (batchValueSource is { } source)
        {
            if (!batchScratch!.Entries.TryGetValue(id, out var pending))
            {
                entry = Find(source.instances, id, "instance");
                // The ordinary full-row path still resolves motion identity from the registration.
                generations.Add((RenderSceneElementKind.Instance, id), source.Generation(RenderSceneElementKind.Instance, id));
            }
            else entry = pending;
        }
        else entry = Find(instances, id, "instance");
        ForwardInstance.ValidateInstanceValues(id, color, attributes);
        var next = entry with { Color = color, Attributes = attributes.Length == 0 ? null : Array.AsReadOnly(attributes) };
        if (batchValueSource is null) instances[id] = next;
        else batchScratch!.Entries[id] = next;
        Changed(RenderSceneChangeImpact.Values);
    }
}
