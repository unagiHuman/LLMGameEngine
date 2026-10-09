using System;
using System.Collections.Generic;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxFire;

/// <summary>Small deterministic game assets and an ordinary scene-light PBR material.</summary>
public static class CampfireAppearance
{
    public static RenderShaderDefinition Opaque()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var s = b.MaterialSurface();
        b.SetLighting(Lighting(1, 0));
        var kind = b.Uniform("campKind", 0f); var clock = b.Uniform("campTime", 0f); var heat = b.Uniform("campHeat", 0f);
        var p = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        g.EnsureNative(new("campfireAlbedo", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("kind", ShaderValueType.Float)],
            "float4(color.rgb*(kind>1.5&&kind<2.5?0.62+0.38*pow(0.5+0.5*sin(p.x*38),12):kind>0.5&&kind<1.5?0.55+0.45*pow(0.5+0.5*sin(p.x*61+p.y*93+p.z*17),3):0.86+0.14*sin(p.x*37+p.z*29)*sin(p.x*73-p.z*51)),1)",
            [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("campfireCoals", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("kind", ShaderValueType.Float), new("time", ShaderValueType.Float), new("heat", ShaderValueType.Float)],
            "kind>2.5?float3(1.1,0.075,0.006)*heat*pow(saturate(0.38+0.3*sin(p.x*71+p.z*43)+0.25*sin(p.x*139-p.z*97)*sin(p.z*67+p.y*13)),3)*(0.9+0.1*sin(time*1.7+p.x*13)):kind>0.5&&kind<1.5?float3(0.3,0.024,0.002)*heat*pow(saturate(0.3+0.28*sin(p.x*83+p.z*47)+0.28*sin(p.y*101-p.z*73)*sin(p.x*127+p.z*31)),12):float3(0)",
            [ShaderStage.Fragment], ["float32"]));
        s = s with { BaseColor = g.Call<ShaderFloat4>("campfireAlbedo", null, ShaderValue.From(s.BaseColor), ShaderValue.From(p), ShaderValue.From(kind.Expression)),
            Emission = g.Call<ShaderFloat3>("campfireCoals", null, ShaderValue.From(p), ShaderValue.From(kind.Expression), ShaderValue.From(clock.Expression), ShaderValue.From(heat.Expression)) };
        var direct = MaterialLighting.Direct(g, s);
        s = s with { LightingRadiance = g.Add(direct, g.Scale(g.Rgb(s.BaseColor), g.Constant(.06f))) };
        return b.BuildSurface("campfireOpaque", s);
    }
    public static RenderLighting Lighting(float heat, float time)
    {
        float flicker = .85f + .08f * MathF.Sin(time * 6.7f) + .045f * MathF.Sin(time * 11.3f + .8f) + .025f * MathF.Sin(time * 17.1f + 2.1f);
        return new([RenderLight.Directional("room", new(-2, 4, 2), new(.48f, .57f, .72f), .45f),
            RenderLight.Point("flame", new(0, .34f, 0), new(1, .29f, .055f), 2.4f * heat * flicker, 2.5f)]);
    }
    public static MaterialProgramBinding Binding(RenderShaderDefinition material, float kind, float time, float heat)
        => material.MaterialBinding("campLit").WithUniforms(new Dictionary<string, float[]> {
            ["campKind"] = [kind], ["campTime"] = [time], ["campHeat"] = [heat] }).WithLighting(Lighting(heat, time));

    public static Texture2DAsset Embers()
    {
        const int n = 32; var pixels = new byte[n * n * 4];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            float u = (x + .5f) / n * 2 - 1, v = (y + .5f) / n * 2 - 1;
            float r = u * u * 10 + v * v * 3.2f;
            float alpha = Math.Clamp(MathF.Exp(-r * 2) - .006f, 0, 1);
            int k = (y * n + x) * 4;
            pixels[k] = 255; pixels[k + 1] = 235; pixels[k + 2] = 165;
            pixels[k + 3] = (byte)Math.Clamp((int)MathF.Round(alpha * 255), 0, 255);
        }
        return new(n, n, pixels, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
    }
    public static Texture2DAsset Smoke()
    {
        const int tile = 24, n = tile * 4; var pixels = new byte[n * n * 4];
        for (int frame = 0; frame < 16; frame++) for (int y = 0; y < tile; y++) for (int x = 0; x < tile; x++)
        {
            float age = frame / 15f, u = (x + .5f) / tile * 2 - 1, v = (y + .5f) / tile * 2 - 1;
            float cx = u + .10f * MathF.Sin(v * 5 + age * 2), cy = v + .06f * MathF.Sin(u * 7 - age * 3);
            float noise = .60f + .20f * MathF.Sin(cx * 9 + age * 2.7f) * MathF.Sin(cy * 11 - age * 2.1f)
                + .13f * MathF.Sin(cx * 17 + cy * 13 - age * 3.1f) + .07f * MathF.Sin(cx * 31 - cy * 27 + age * 1.7f);
            float r = cx * cx + cy * cy;
            float rim = Math.Clamp((.91f - r) * 3.6f, 0, 1);
            float density = rim * rim * MathF.Exp(-r * 1.2f) * Math.Clamp(noise, .05f, 1);
            int k = (((frame / 4) * tile + y) * n + (frame % 4) * tile + x) * 4;
            pixels[k] = pixels[k + 1] = pixels[k + 2] = 210;
            pixels[k + 3] = (byte)Math.Clamp((int)MathF.Round(density * 255), 0, 255);
        }
        return new(n, n, pixels, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
    }
    /// <summary>Keep the legacy 4x4 flame layout while disabling its artwork in the volume recipe.</summary>
    public static Texture2DAsset TransparentFlame()
        => new(4,4,new byte[4*4*4],TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp);

    /// <summary>Sixteen evolving torn wisps in a bounded 128x128 owned Data footprint. The outer mask
    /// follows narrow warped sheets and life erosion rather than a fixed round puff.</summary>
    public static Texture2DAsset SmokeWisps()
    {
        const int tile=32,n=tile*4;var pixels=new byte[n*n*4];
        static float Sat(float v)=>Math.Clamp(v,0,1);
        for(int frame=0;frame<16;frame++)for(int y=0;y<tile;y++)for(int x=0;x<tile;x++)
        {
            float age=frame/15f,u=(x+.5f)/tile*2-1,v=(y+.5f)/tile*2-1;
            float cx=u+.14f*MathF.Sin(v*4-age*3)+.08f*MathF.Sin(v*8-age*5);
            float a=cx-.10f*MathF.Sin(v*6-age*4.1f);
            float b=cx+.32f-.11f*MathF.Sin(v*8-age*3.4f);
            float c=cx-.37f+.08f*MathF.Sin(v*11-age*5.2f);
            float sheets=.80f*MathF.Exp(-a*a*24-(v+.10f)*(v+.10f)*1.7f)
                +.48f*MathF.Exp(-b*b*54-(v-.17f)*(v-.17f)*2.4f)
                +.32f*MathF.Exp(-c*c*66-(v+.23f)*(v+.23f)*3.1f);
            float folds=.57f+.24f*MathF.Sin(cx*9+v*8-age*5.4f)
                +.13f*MathF.Sin(cx*15-v*12+age*4.1f)+.06f*MathF.Sin(v*17+cx*7-age*7.2f);
            float edge=Sat(1-u*u)*Sat(1-v*v);
            float erosion=Sat((folds-(.18f+.24f*age))/.60f);
            float breakup=1-age*.55f;
            float density=Sat(sheets*erosion*edge*edge*breakup);
            byte shade=(byte)Math.Clamp((int)MathF.Round(210*(.76f+.24f*Sat(folds))),0,255);
            int k=(((frame/4)*tile+y)*n+(frame%4)*tile+x)*4;
            pixels[k]=pixels[k+1]=pixels[k+2]=shade;
            pixels[k+3]=(byte)Math.Clamp((int)MathF.Round(density*255),0,255);
        }
        return new(n,n,pixels,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp);
    }
}
