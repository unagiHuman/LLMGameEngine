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

    internal void SetThreeBatchValues(string id, System.Numerics.Vector3 color, ForwardInstanceAttribute[] attributes)
    {
        BeginEdit(RenderSceneElementKind.Instance, id, batchValue: true);
        if (batchValueSource is { } source && !instances.ContainsKey(id))
        {
            instances.Add(id, Find(source.instances, id, "instance"));
            generations.Add((RenderSceneElementKind.Instance, id), source.Generation(RenderSceneElementKind.Instance, id));
        }
        var entry = Find(instances, id, "instance");
        var check = new ForwardInstance(entry.ObjectId, 0, 0, entry.World, false, id)
        {
            InstanceColor = color,
            InstanceAttributes = attributes
        };
        check.ValidateInstanceValues();
        instances[id] = entry with { Color = color, Attributes = check.InstanceAttributes };
        Changed(RenderSceneChangeImpact.Values);
    }
}
