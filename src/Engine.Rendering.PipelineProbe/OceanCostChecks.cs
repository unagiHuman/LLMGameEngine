using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void OceanCostGpu(string packagePath,string output,PipelineReport report)
    {
        // One fixed representative Motion/Temporal scene, two seconds warmup and one second measurement.
        // The existing shared producer/consumer probe records actual source/post queries and retirement.
        var input=WaterScene(report.BuildHash,PriorityFft(n:32,chop:.3f),width:1920,height:1080).ToForwardFrameInput();
        var measurement=GpuSharingProbe.Performance(packagePath,Path.Combine(output,"motion-1080p"),()=>input,0,measureSeconds:1);
        Check("ocean-cost-1080p-source-post",measurement.Status=="passed"&&measurement.DeferredGpu is not null&&measurement.DeferredFrameSpan is not null,
            "Fixed N32/grid32 true deformation Motion + HDR Temporal; actual 1080p shared Present with source/post GPU queries. GPU median="+measurement.DeferredGpu?.P50+"ms; frame span median="+measurement.DeferredFrameSpan?.P50+"ms. Short representative run, not long 60FPS or the complete sea composition.");
        Check("ocean-cost-recovery",measurement.ProducerResources is{Live:0,AllocationBytes:0}&&measurement.ConsumerResources is{Live:0,AllocationBytes:0},
            "Existing performance route verifies normal image transfer zero, retired Presents and both process resource recovery.");
        report.Teardowns.Add(measurement.ProducerResources!);
    }
}
