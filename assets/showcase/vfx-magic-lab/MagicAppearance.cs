using System;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxMagic;

/// <summary>Small owned Data atlases and ordinary scene-light PBR surroundings for the magic shot.</summary>
public static class MagicAppearance
{
    public static RenderShaderDefinition Opaque()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        b.SetLighting(Lighting(0));
        surface = surface with { LightingRadiance = g.Add(MaterialLighting.Direct(g, surface), g.Scale(g.Rgb(surface.BaseColor), g.Constant(.12f))) };
        return b.BuildSurface("magicOpaque", surface);
    }
    public static RenderLighting Lighting(float time)
    {
        float inFlight = time >= MagicLabScene.ShotStart && time < MagicLabScene.ImpactTime ? 1 : 0;
        float impactAge = time - MagicLabScene.ImpactTime;
        float pulse = impactAge is >= 0 and < .55f ? (1 - impactAge / .55f) * (1 - impactAge / .55f) : 0;
        return new([RenderLight.Directional("room", new(-2, 4, 2), new(.40f, .48f, .65f), .50f),
            RenderLight.Point("shot", MagicLabScene.ShotPosition(time), new(.18f, .43f, 1), 1.1f * inFlight, 2.2f),
            RenderLight.Point("impact", MagicLabScene.End, new(.30f, .48f, 1), 2.4f * pulse, 2.8f)]);
    }
    public static MaterialProgramBinding Binding(RenderShaderDefinition material, float time)
        => material.MaterialBinding("magicLit").WithLighting(Lighting(time));
    public static Texture2DAsset Core() => Atlas(0, 64);
    public static Texture2DAsset Afterglow() => Atlas(1, 32);
    public static Texture2DAsset Spark() => Atlas(2, 32);
    private static Texture2DAsset Atlas(int kind, int size)
    {
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            float u = (x + .5f) / size * 2 - 1, v = (y + .5f) / size * 2 - 1;
            float square = u * u + v * v, r = MathF.Sqrt(square), angle = MathF.Atan2(v, u);
            float alpha = kind switch {
                0 => MathF.Exp(-square * 7) * (.75f + .25f * MathF.Pow(.5f + .5f * MathF.Cos(angle * 5 + r * 8), 3))
                    + .22f * MathF.Exp(-square * 28) + .10f * MathF.Exp(-MathF.Abs(r - .55f) * 25) * (.5f + .5f * MathF.Sin(angle * 7)),
                1 => MathF.Exp(-square * 3.5f) * (.92f + .08f * MathF.Cos(u * 10 + v * 7) * MathF.Sin(v * 9 - u * 5)),
                _ => MathF.Exp(-(u * u * 32 + v * v * 2.5f)) * .85f + MathF.Exp(-square * 38) * .30f };
            alpha = Math.Clamp(alpha * Math.Clamp((.97f - r) * 8, 0, 1) - .003f, 0, 1);
            int k = (y * size + x) * 4;
            pixels[k] = pixels[k + 1] = pixels[k + 2] = 255;
            pixels[k + 3] = (byte)Math.Clamp((int)MathF.Round(alpha * 255), 0, 255);
        }
        return new(size, size, pixels, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
    }
}
