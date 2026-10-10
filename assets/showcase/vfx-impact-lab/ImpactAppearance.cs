using System;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxImpact;

public static class ImpactAppearance
{
    public static RenderLighting Lighting(float time)
    {
        float p0 = time >= ImpactGeometry.Start(0) && time < ImpactGeometry.Start(0) + .28f ? MathF.Exp(-(time - ImpactGeometry.Start(0)) * 15) : 0;
        float p1 = time >= ImpactGeometry.Start(1) && time < ImpactGeometry.Start(1) + .28f ? MathF.Exp(-(time - ImpactGeometry.Start(1)) * 15) : 0;
        return new([RenderLight.Directional("room", new(-3, 5, 4), new(.42f, .51f, .70f), .75f),
            RenderLight.Point("warm-hit", ImpactGeometry.Target(0) + new Vector3(0, 0, .20f), new(1, .42f, .08f), p0 * 8, 3),
            RenderLight.Point("cool-hit", ImpactGeometry.Target(1) + new Vector3(0, 0, .20f), new(.22f, .52f, 1), p1 * 9, 3)]);
    }
    public static RenderShaderDefinition Opaque()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface(); b.SetLighting(Lighting(0));
        surface = surface with { LightingRadiance = g.Add(MaterialLighting.Direct(g, surface), g.Scale(g.Rgb(surface.BaseColor), g.Constant(.10f))) };
        return b.BuildSurface("impactOpaque", surface);
    }
    public static MaterialProgramBinding Binding(RenderShaderDefinition material, float time) => material.MaterialBinding("impactLit").WithLighting(Lighting(time));
}
