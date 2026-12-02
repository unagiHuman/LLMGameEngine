using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record GpuProfilePreparationCount(int Total, int Unchanged);

/// <summary>Sections and reuse counts for frame preparation before the previous GPU1 fence.</summary>
public sealed record GpuProfileFramePreparation(GpuProfilePhase[] Phases, GpuProfilePreparationCount Materials,
    GpuProfilePreparationCount Meshes, GpuProfilePreparationCount Instances, GpuProfilePreparationCount Views)
{
    public bool ReusedMainSelection { get; init; }
    public int ReusedOffscreenSelections { get; init; }
    public bool ReusedRasterRequests { get; init; }
    public bool ReusedViewValidation { get; init; }
    public bool ReusedViewBindings { get; init; }
    public int ReusedMaterialResolutions { get; init; }
    public int ReusedMaterialHashes { get; init; }
    public int ReusedShadowPacks { get; init; }
}

internal sealed class FramePreparationProfile
{
    private readonly List<GpuProfilePhase> phases = [];
    private long cursor = Stopwatch.GetTimestamp();

    internal void Mark(string name)
    {
        long end = Stopwatch.GetTimestamp();
        phases.Add(new(name, GpuProfileOutput.Milliseconds(cursor, end)) { EndQpc = end });
        cursor = end;
    }

    internal GpuProfileFramePreparation Complete(ForwardScene scene, ForwardScene? previous)
    {
        var materials = Count(scene.Materials, previous?.Materials, ReferenceEquals);
        var meshes = Count(scene.Meshes, previous?.Meshes, ReferenceEquals);
        var instances = Count(scene.Instances, previous?.Instances, (a, b) => a == b);
        var views = Count(scene.Views?.Views ?? [], previous?.Views?.Views, (a, b) => a == b);
        var output = Count(scene.Views?.OutputViews ?? [], previous?.Views?.OutputViews, (a, b) => a == b);
        var cube = scene.Views?.CubeCapture;
        return new(phases.ToArray(), materials, meshes, instances,
            new(1 + views.Total + output.Total + (cube is null ? 0 : 1),
                (scene.Camera == previous?.Camera ? 1 : 0) + views.Unchanged + output.Unchanged +
                (cube is not null && cube == previous?.Views?.CubeCapture ? 1 : 0)));
    }

    private static GpuProfilePreparationCount Count<T>(IReadOnlyList<T> current, IReadOnlyList<T>? previous, Func<T, T, bool> equal)
    {
        int unchanged = 0;
        if (previous is not null)
            for (int i = 0; i < Math.Min(current.Count, previous.Count); i++)
                if (equal(current[i], previous[i])) unchanged++;
        return new(current.Count, unchanged);
    }
}
