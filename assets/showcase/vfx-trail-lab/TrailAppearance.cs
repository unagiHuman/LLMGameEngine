using System;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxTrail;

/// <summary>Ordinary scene lighting makes the dark stage and the ribbons' foreground occlusion readable.</summary>
public static class TrailAppearance
{
    public static RenderShaderDefinition Opaque(bool crystal = false)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        b.SetLighting(Lighting(0));
        surface = surface with {
            LightingRadiance = g.Add(MaterialLighting.Direct(g, surface), g.Scale(g.Rgb(surface.BaseColor), g.Constant(.14f))),
            Emission = g.Constant(crystal ? new Vector3(.08f, .15f, .20f) : Vector3.Zero, ShaderSemantic.LinearColor) };
        return b.BuildSurface(crystal ? "trailCrystalOpaque" : "trailOpaque", surface);
    }
    public static RenderLighting Lighting(float time)
    {
        if (!float.IsFinite(time) || time is < 0 or > 86400) throw new RenderContractException("TRAIL_LIGHT_TIME");
        float appear = Math.Clamp((time - TrailRibbonDefinition.StartTime) / .12f, 0, 1);
        float fade = 1 - Math.Clamp((time - TrailRibbonDefinition.EndTime) / .42f, 0, 1);
        float strength = appear * fade;
        return new([RenderLight.Directional("room", new(-2, 5, 3), new(.37f, .45f, .60f), .55f),
            RenderLight.Point("cyan-head", TrailRibbonDefinition.EvaluatePath(time, 0), new(.08f, .70f, 1), 1.35f * strength, 2.25f),
            RenderLight.Point("violet-head", TrailRibbonDefinition.EvaluatePath(time, 1), new(.72f, .10f, 1), 1.15f * strength, 2.25f)]);
    }
    public static MaterialProgramBinding Binding(RenderShaderDefinition material, float time, bool crystal = false)
        => material.MaterialBinding(crystal ? "trailCrystalLit" : "trailLit").WithLighting(Lighting(time));
}
