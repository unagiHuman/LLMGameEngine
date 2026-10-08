namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int WaterFoamDetailApiRun() => CoastalFocusedRun(() => Checks.AddRange(WaterFoamDetailApiChecks.Run()));
}
