namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private long profilingCoverageBuild, profilingCoverageUpdate, profilingCurrentDiscovery;
    private long profilingFutureDiscovery, profilingMotionGuard, profilingFinalRepair;
    private long profilingCoverageTreeBuild, profilingCoverageTreeRefit, profilingCoverageTreeQuery;
    private long profilingPredictionIntegration, profilingAdvanceIntegration;

    private void ResetSphereDetailTimings()
    {
        profilingCoverageBuild = profilingCoverageUpdate = profilingCurrentDiscovery = 0;
        profilingFutureDiscovery = profilingMotionGuard = profilingFinalRepair = 0;
        profilingCoverageTreeBuild = profilingCoverageTreeRefit = profilingCoverageTreeQuery = 0;
        profilingPredictionIntegration = profilingAdvanceIntegration = 0;
    }

    private RiceGrainTimings CaptureSphereDetailTimings() => new()
    {
        CoverageBuild = profilingCoverageBuild, CoverageUpdate = profilingCoverageUpdate,
        CurrentDiscovery = profilingCurrentDiscovery, FutureDiscovery = profilingFutureDiscovery,
        MotionGuard = profilingMotionGuard, FinalRepair = profilingFinalRepair,
        CoverageTreeBuild = profilingCoverageTreeBuild, CoverageTreeRefit = profilingCoverageTreeRefit,
        CoverageTreeQuery = profilingCoverageTreeQuery,
        PredictionIntegration = profilingPredictionIntegration, AdvanceIntegration = profilingAdvanceIntegration
    };

    private static RiceGrainTimings AddSphereDetailTimings(RiceGrainTimings a, RiceGrainTimings b) => new()
    {
        CoverageBuild = a.CoverageBuild + b.CoverageBuild, CoverageUpdate = a.CoverageUpdate + b.CoverageUpdate,
        CurrentDiscovery = a.CurrentDiscovery + b.CurrentDiscovery, FutureDiscovery = a.FutureDiscovery + b.FutureDiscovery,
        MotionGuard = a.MotionGuard + b.MotionGuard, FinalRepair = a.FinalRepair + b.FinalRepair,
        CoverageTreeBuild = a.CoverageTreeBuild + b.CoverageTreeBuild,
        CoverageTreeRefit = a.CoverageTreeRefit + b.CoverageTreeRefit,
        CoverageTreeQuery = a.CoverageTreeQuery + b.CoverageTreeQuery,
        PredictionIntegration = a.PredictionIntegration + b.PredictionIntegration,
        AdvanceIntegration = a.AdvanceIntegration + b.AdvanceIntegration
    };

    private static RiceGrainTimings WithSphereDetailTimings(RiceGrainTimings timing, RiceGrainTimings detail) => timing with
    {
        CoverageBuild = detail.CoverageBuild, CoverageUpdate = detail.CoverageUpdate,
        CurrentDiscovery = detail.CurrentDiscovery, FutureDiscovery = detail.FutureDiscovery,
        MotionGuard = detail.MotionGuard, FinalRepair = detail.FinalRepair,
        CoverageTreeBuild = detail.CoverageTreeBuild, CoverageTreeRefit = detail.CoverageTreeRefit,
        CoverageTreeQuery = detail.CoverageTreeQuery,
        PredictionIntegration = detail.PredictionIntegration, AdvanceIntegration = detail.AdvanceIntegration
    };
}
