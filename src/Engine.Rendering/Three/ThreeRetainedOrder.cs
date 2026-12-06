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
}
