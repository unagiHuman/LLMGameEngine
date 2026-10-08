using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal sealed partial class TidalCovePipeline
{
    internal static readonly WaterCausticsOptions Caustics = new()
    { Strength=.8f,MaximumEnhancement=2.4f,ContactFadeDepth=.15f,DepthFadeStart=6,MaximumDepth=10,Extinction=.18f };

    // Same current FFT height source, evaluated as an offshore local light footprint. It is not a ray-splat solver.
    private ShaderMaterialSurface ApplyCaustics(RenderShaderBuilder b,ShaderMaterialSurface surface,ShaderExpr<ShaderFloat3> world,
        ShaderExpr<ShaderFloat3> receiverNormal)
    {
        var g=b.Graph;var settings=scene.Waves.Settings;
        var field=b.Buffer("tidalCausticWaves",waves!.SpatialBuffer,TextureFilter.Linear,TextureAddress.Repeat);
        Native(g,"tidalCausticUv",ShaderValueType.Float2,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "(p.xz-float2(0.0,-12.0))/float2(64.0,56.0)+0.5+float2(0.0078125)",[ShaderStage.Fragment]);
        var patch=WaterCausticsAuthoring.SampleHeightPatch(b,world,MathF.Max(settings.Size.X,settings.Size.Y)/settings.Resolution,(shader,p)=>
            g.Dot(g.Rgb(g.Sample(field,g.Call<ShaderFloat2>("tidalCausticUv",null,ShaderValue.From(p)),g.Constant(0f))),g.Constant(Vector3.UnitX)));
        receiverNormal=g.Scale(receiverNormal,g.Pow(g.Max(g.Dot(receiverNormal,receiverNormal),g.Constant(1e-12f)),g.Constant(-.5f)));
        // Current sand is a surface receiver, not a field under dry dunes; fading by ground altitude confines
        // this offshore approximation while the nearshore water recipe has independent authored run-up.
        Native(g,"tidalCausticDomain",ShaderValueType.Float,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"smoothstep(0.0,0.3,-p.y)",[ShaderStage.Fragment]);
        var visible=g.Multiply(g.ShadowVisibility(b.Shadow("tidalCausticSun",scene.SunShadow),world),
            g.Call<ShaderFloat>("tidalCausticDomain",null,ShaderValue.From(world)));
        Native(g,"tidalCausticFootprint",ShaderValueType.Float,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "sqrt(max(dot(ddx(p),ddx(p)),dot(ddy(p),ddy(p))))",[ShaderStage.Fragment]);
        var footprint=g.Call<ShaderFloat>("tidalCausticFootprint",null,ShaderValue.From(world));
        var enhancement=WaterCausticsAuthoring.SampleEnhancement(b,world,receiverNormal,patch,
            g.Constant(scene.Sky.Model.Parameters.SunDirection,ShaderSemantic.WorldDirection),visible,footprint,Caustics);
        var irradiance=g.Constant(scene.Sky.Model.DirectSunIrradiance/MathF.PI,ShaderSemantic.LinearColor);
        var radiance=g.Scale(g.Multiply(g.Rgb(surface.BaseColor),irradiance),enhancement);
        return surface with {Emission=g.Add(surface.Emission,radiance)};
    }
}
