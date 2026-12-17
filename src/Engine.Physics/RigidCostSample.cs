using System.Diagnostics;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Engine.Physics.CostProbe")]

namespace Engine.Physics;

// Opt-in observation of one serial StepChanges call. No state flows back into
// the solver. Broad/narrow are nested in the existing phase clocks.
internal sealed class RigidCostSample
{
    [ThreadStatic] internal static RigidCostSample? Current;
    internal long Broad, Narrow, Topology, Mirror, Validation, Size, Capture;
    internal RigidStepTiming Physics;
    internal string? Failure;
    internal long Start() => Stopwatch.GetTimestamp();
    internal long Mark(long start, ref long ticks)
    {
        long end = Start();
        ticks += end - start;
        return end;
    }
}
