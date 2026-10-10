using System;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxExplosion;

/// <summary>Small original procedural atlases and explicit finite stage illumination.</summary>
public static class ExplosionAppearance
{
    public static float LightAmount(float time)
    {
        if (!float.IsFinite(time) || time is < 0 or > 86400) throw new RenderContractException("EXPLOSION_LIGHT_TIME");
        float age = time - ExplosionVolume.StartSeconds;
        if (age < 0 || age >= ExplosionVolume.FireDurationSeconds) return 0;
        return MathF.Exp(-age * 3.8f) * (1 - age / ExplosionVolume.FireDurationSeconds);
    }
    public static RenderLighting Lighting(float time) => new([
        RenderLight.Directional("room", new(-3, 5, 4), new(.42f, .52f, .70f), .62f),
        RenderLight.Point("explosion-fire", new(0, .55f, 0), new(1, .31f, .055f), LightAmount(time) * 10, 4.2f) ]);
    public static RenderShaderDefinition Opaque()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var s = b.MaterialSurface();
        b.SetLighting(Lighting(0));
        s = s with { LightingRadiance = g.Add(MaterialLighting.Direct(g, s), g.Scale(g.Rgb(s.BaseColor), g.Constant(.11f))) };
        return b.BuildSurface("explosionOpaque", s);
    }
    public static MaterialProgramBinding Binding(RenderShaderDefinition material, float time)
        => material.MaterialBinding("explosionLit").WithLighting(Lighting(time));

    public static RenderShaderDefinition Ring()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        g.EnsureNative(new("explosionRingRadiance", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("uv", ShaderValueType.Float2)],
            "float4(float3(4.0,1.42,0.27)*uv.x*pow(saturate(1-abs(uv.y*2-1)),1.4),1)", [ShaderStage.Fragment], ["float32"]));
        var radiance = g.Call<ShaderFloat4>("explosionRingRadiance", null, ShaderValue.From(uv));
        var surface = new ShaderMaterialSurface(g.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor),
            g.Constant(0f), g.Constant(1f), g.Rgb(radiance), g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)) {
            LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        return b.BuildSurface("explosionShockwave", surface);
    }
    public static MaterialProgramBinding RingBinding(RenderShaderDefinition material)
        => material.MaterialBinding("explosionRing");

    public static Texture2DAsset EmberAtlas()
    {
        const int n = 24; var pixels = new byte[n * n * 4];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) {
            float u = (x + .5f) / n * 2 - 1, v = (y + .5f) / n * 2 - 1;
            float opacity = Math.Clamp(MathF.Exp(-u * u * 30 - v * v * 8) - .002f, 0, 1);
            int k = (y * n + x) * 4; pixels[k] = 255; pixels[k + 1] = 245; pixels[k + 2] = 202;
            pixels[k + 3] = (byte)Math.Clamp((int)MathF.Round(opacity * 255), 0, 255);
        }
        return new(n, n, pixels, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
    }

    /// <summary>Four 64x64 frames: separated billows with eroding curled sheets, deliberately lit from upper left.</summary>
    public static Texture2DAsset SmokeAtlas()
    {
        const int tile = 64, width = tile * 4; var pixels = new byte[width * tile * 4];
        static float Sat(float a) => Math.Clamp(a, 0, 1);
        static float Hash(int x, int y) { uint n = unchecked((uint)(x * 374761393 + y * 668265263)); n = (n ^ (n >> 13)) * 1274126177u; return (n ^ (n >> 16)) / (float)uint.MaxValue; }
        static float Noise(float x, float y) {
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y); float a = x - ix, b = y - iy; a *= a * (3 - 2 * a); b *= b * (3 - 2 * b);
            return (Hash(ix, iy) * (1 - a) + Hash(ix + 1, iy) * a) * (1 - b) + (Hash(ix, iy + 1) * (1 - a) + Hash(ix + 1, iy + 1) * a) * b;
        }
        static float Fbm(float x, float y) => .57f * Noise(x, y) + .28f * Noise(x * 2.13f + 17.2f, y * 2.13f - 9.4f) + .15f * Noise(x * 4.37f - 4.8f, y * 4.37f + 21.3f);
        for (int frame = 0; frame < 4; frame++) for (int y = 0; y < tile; y++) for (int x = 0; x < tile; x++) {
            float age = frame / 3f, u = (x + .5f) / tile * 2 - 1, v = (y + .5f) / tile * 2 - 1;
            float xx = u + .22f * (Fbm(u * 3 + 23, v * 3 - age * .5f) - .5f), yy = v + .24f * (Fbm(u * 3 - 11, v * 3 + age * .4f) - .5f);
            float cloud = .86f * MathF.Exp(-((xx + .22f) * (xx + .22f) * 5 + (yy - .14f) * (yy - .14f) * 4.4f))
                + .66f * MathF.Exp(-((xx - .34f) * (xx - .34f) * 9 + (yy + .23f) * (yy + .23f) * 7))
                + .53f * MathF.Exp(-((xx + .09f) * (xx + .09f) * 13 + (yy + .47f) * (yy + .47f) * 11));
            float folds = Fbm(xx * 5.1f + 7.6f - age * .35f, yy * 5.1f + 13.2f + age * .45f);
            float rim = Sat((.96f - u * u - v * v) * 4);
            float erosion = Sat((folds - (.19f + .11f * age)) / .38f);
            float density = Sat(cloud * erosion * rim * rim) * (1 - .28f * age);
            float light = Sat(.49f - .10f * xx - .15f * yy + .44f * folds);
            byte shade = (byte)Math.Clamp((int)MathF.Round(255 * light), 0, 255);
            int k = (y * width + frame * tile + x) * 4;
            pixels[k] = pixels[k + 1] = pixels[k + 2] = shade;
            pixels[k + 3] = (byte)Math.Clamp((int)MathF.Round(density * 255), 0, 255);
        }
        return new(width, tile, pixels, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
    }
}
