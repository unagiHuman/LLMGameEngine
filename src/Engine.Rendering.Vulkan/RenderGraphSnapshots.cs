using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Cached execution graphs are private. Public arrays remain independent snapshots.
    private static CompiledRenderGraph SnapshotGraph(CompiledRenderGraph graph)=>graph with
    {
        Resources=graph.Resources.ToArray(),
        Passes=graph.Passes.Select(p=>p with{Accesses=p.Accesses.ToArray(),After=p.After.ToArray()}).ToArray(),
        Barriers=graph.Barriers.ToArray(),Lifetimes=graph.Lifetimes.ToArray()
    };
}
