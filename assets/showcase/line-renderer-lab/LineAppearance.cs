using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.RenderLine;

public static class LineAppearance
{
    public static RenderLighting Lighting() => new([
        RenderLight.Directional("room", new(-2, 5, 3), new(.4f, .45f, .6f), .7f),
        RenderLight.Point("blue-line", new(0, .9f, .25f), new(.07f, .5f, 1), .85f, 2.1f),
        RenderLight.Point("pink-line", new(0, 1.65f, 0), new(.65f, .06f, 1), .7f, 2.1f)]);
    public static RenderShaderDefinition Opaque()
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Material); var graph = builder.Graph;
        var surface = builder.MaterialSurface(); builder.SetLighting(Lighting());
        surface = surface with { LightingRadiance = graph.Add(MaterialLighting.Direct(graph, surface),
            graph.Scale(graph.Rgb(surface.BaseColor), graph.Constant(.14f))) };
        return builder.BuildSurface("lineOpaque", surface);
    }
    public static MaterialProgramBinding Binding(RenderShaderDefinition material) => material.MaterialBinding("lineLit").WithLighting(Lighting());
}
