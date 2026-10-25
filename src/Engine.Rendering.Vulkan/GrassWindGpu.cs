namespace Engine.Rendering.Vulkan;
public sealed record GpuGrassObservation(int ColorInstances,int ColorDrawCalls,int ShadowInstances,int ShadowDrawCalls,bool Batching);
public sealed unsafe partial class ForwardRenderer
{
    private int _grassColorInstances,_grassColorDraws,_grassShadowInstances,_grassShadowDraws;
    private bool _grassBatching;
    public GpuGrassObservation InspectGpuGrass(){Own();return new(_grassColorInstances,_grassColorDraws,_grassShadowInstances,_grassShadowDraws,_grassBatching);}
}
