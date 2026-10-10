using System;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxSlash;

public static class SlashAppearance
{
    public static float Pulse(float time)
    {
        if (!float.IsFinite(time) || time is < 0 or > 86400) throw new RenderContractException("SLASH_LIGHT_TIME");
        float pulse = 0;
        for (int i = 0; i < SlashRibbonDefinition.EventCount; i++)
        {
            float age = time - SlashRibbonDefinition.Start(i);
            float rise = Math.Clamp(age / .04f, 0, 1);
            float fall = 1 - Math.Clamp((age - SlashRibbonDefinition.Duration(i)) / SlashRibbonDefinition.TailSeconds, 0, 1);
            pulse = Math.Max(pulse, rise * fall * (i == 2 ? 1.35f : 1));
        }
        return pulse;
    }

    public static RenderLighting Lighting(float time)
    {
        float pulse = Pulse(time);
        return new([
            RenderLight.Directional("room", new(-3, 5, 4), new(.42f, .52f, .72f), .7f),
            RenderLight.Point("slash-blue", new(-.35f, 1.25f, .55f), new(.10f, .50f, 1), pulse * 3.2f, 3.2f),
            RenderLight.Point("slash-violet", new(.5f, 1.2f, -.2f), new(.65f, .10f, 1), pulse * 1.6f, 2.5f)
        ]);
    }

    public static RenderShaderDefinition Opaque()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        b.SetLighting(Lighting(0));
        surface = surface with { LightingRadiance = g.Add(MaterialLighting.Direct(g, surface),
            g.Scale(g.Rgb(surface.BaseColor), g.Constant(.11f))) };
        return b.BuildSurface("slashOpaque", surface);
    }

    public static MaterialProgramBinding Binding(RenderShaderDefinition material, float time)
        => material.MaterialBinding("slashLit").WithLighting(Lighting(time));
}
