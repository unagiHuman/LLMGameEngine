using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int CoastalRunupApiRun() => CoastalFocusedRun(CoastalRunupCpuChecks);
    private static int WorldTerrainHeightApiRun() => CoastalFocusedRun(() => Checks.AddRange(WorldTerrainHeightApiChecks.Run()));
    private static int CoastalFocusedRun(Action run)
    {
        var report = new PipelineReport { GpuStatus = "not-requested", Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT" };
        try { run(); report.Status = "passed"; }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); }
        report.Checks = Checks.ToArray(); Console.WriteLine(JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        return report.Status == "passed" ? 0 : 1;
    }
}
