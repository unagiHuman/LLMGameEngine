using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.ShoreFoamLab;

/// <summary>No historical colour accumulation or foam texture: current geometry owns all foam contours.</summary>
internal sealed class ShoreFoamPipeline
{
    internal const string SolidProgram = "shoreSolid";
    internal const string MixedProgram = "shoreFluid";
    internal static RenderTargetProfile Profile => new("windows-shore-foam", 1, "windows",
        ["forward-v1", "fxaa-v1"], requiredFeatures: ["forward-premultiplied-hdr-v1"]);
    internal RenderLighting Lighting { get; }
    internal RenderDirectionalShadow Shadow { get; }
    internal RenderShaderDefinition Solid { get; }
    internal RenderShaderDefinition Fluid { get; }
    internal bool ShadowEnabled { get; }
    internal Vector3 SunDirection { get; } = Vector3.Normalize(new(-.58f, .72f, -.38f));

    internal ShoreFoamPipeline()
    {
        ShadowEnabled = Environment.GetEnvironmentVariable("SHORE_FOAM_SHADOW") switch {
            null or "" or "On" => true, "Off" => false,
            _ => throw new RenderContractException("SHORE_FOAM_SHADOW") };
        var sun = RenderLight.Directional("shore-sun", SunDirection, new(1f, .96f, .89f), 3.1f, true);
        // The diagnostic light no longer requests a dependency when its map is explicitly off.
        // Keep the separate unused descriptor Sun shadow-capable so its construction stays valid.
        Lighting = new([ShadowEnabled ? sun : RenderLight.Directional("shore-sun", SunDirection, new(1f, .96f, .89f), 3.1f, false)]);
        var target = new Vector3(0, 0, .7f);
        var projection = Matrix4x4.CreateOrthographic(3.2f, 3.2f, .1f, 14);
        projection.M22 = -projection.M22;
        Shadow = new("shore-shadow", "world", sun,
            Matrix4x4.CreateLookAt(target + SunDirection * 7, target, Vector3.UnitY) * projection,
            2048, depthBias: .00012f, pcfRadius: 0, filter: RenderShadowFilter.Interpolated);
        Solid = SolidSurface();
        Fluid = FluidSurface();
    }

    private RenderShaderDefinition SolidSurface()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var s = b.MaterialSurface(); b.SetLighting(Lighting);
        var point = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var uv = g.Input<ShaderFloat2>("uv");
        var sandWeight = b.Uniform("shoreSandWeight", 0f).Expression;
        var fine = SandGrain(g, point, 333f); var coarse = SandGrain(g, point, 71f);
        g.EnsureNative(new("shoreSandColor", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("weight", ShaderValueType.Float),
                new("fine", ShaderValueType.Float), new("coarse", ShaderValueType.Float), new("uv", ShaderValueType.Float2)],
            "float4(color.rgb*(1.0+weight*(0.18*(fine-0.5)+0.055*(coarse-0.5)))*lerp(1.0,0.57,weight*saturate(uv.x)),color.a)",
            [ShaderStage.Fragment], ["float32"]));
        s = s with { BaseColor = g.Call<ShaderFloat4>("shoreSandColor", null, ShaderValue.From(s.BaseColor),
            ShaderValue.From(sandWeight), ShaderValue.From(fine), ShaderValue.From(coarse), ShaderValue.From(uv)) };
        g.EnsureNative(new("shoreWetRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("roughness", ShaderValueType.Float), new("weight", ShaderValueType.Float), new("uv", ShaderValueType.Float2)],
            "lerp(roughness,0.20,weight*saturate(uv.x))", [ShaderStage.Fragment], ["float32"]));
        s = s with { Roughness = g.Call<ShaderFloat>("shoreWetRoughness", null,
            ShaderValue.From(s.Roughness), ShaderValue.From(sandWeight), ShaderValue.From(uv)) };
        var direct = Direct(b, s, "shoreSunDepth", point);
        // Matte sky illumination accompanies the same PBR Sun. No animated noise masks the shape.
        var sky = g.Multiply(g.Rgb(s.BaseColor), g.Constant(new Vector3(.18f, .205f, .235f), ShaderSemantic.LinearColor));
        return b.BuildSurface("shoreSolidSurface", s with { LightingRadiance = g.Add(direct, sky) });
    }

    private static (ShaderMaterialSurface Surface,ShaderExpr<ShaderFloat> Coverage) FoamMicroSurface(ShaderGraphBuilder g, ShaderMaterialSurface surface,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat2> metres, ShaderExpr<ShaderFloat> weight)
    {
        // The optical chart follows continuous material travel. Real H/rho arrive
        // separately in UV; this micro chart is not the photograph's exact birth chart.
        var broad = FoamSites(g, metres, weight, 149f, new(.23f, .71f));
        g.EnsureNative(new("shoreFoamFineChart",ShaderValueType.Float2,ShaderSemantic.None,
            [new("point",ShaderValueType.Float2)],
            "float2(0.921061*point.x-0.389418*point.y,0.389418*point.x+0.921061*point.y)",[ShaderStage.Fragment],["float32"]));
        var fineChart=g.Call<ShaderFloat2>("shoreFoamFineChart",null,ShaderValue.From(metres));
        var fine = FoamSites(g, fineChart, weight, 367f, new(.61f, .19f));
        g.EnsureNative(new("shoreFoamMicroFade", ShaderValueType.Float, ShaderSemantic.None,
            [new("point", ShaderValueType.Float2)],
            "1.0-smoothstep(0.0011,0.0045,max(length(ddx(point)),length(ddy(point))))",
            [ShaderStage.Fragment], ["float32"]));
        var fade = g.Call<ShaderFloat>("shoreFoamMicroFade", null, ShaderValue.From(metres));
        g.EnsureNative(new("shoreFoamMicroHeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("broad", ShaderValueType.Float), new("fine", ShaderValueType.Float)],
            "0.00020*(0.60*broad+0.40*fine)",
            [ShaderStage.Fragment], ["float32"]));
        var height = g.Call<ShaderFloat>("shoreFoamMicroHeight", null, ShaderValue.From(broad), ShaderValue.From(fine));
        g.EnsureNative(new("shoreFoamMicroCross", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("height", ShaderValueType.Float)],
            "cross(ddy(point)+normalize(normal)*clamp(ddy(height),-0.35*length(ddy(point)),0.35*length(ddy(point))),ddx(point)+normalize(normal)*clamp(ddx(height),-0.35*length(ddx(point)),0.35*length(ddx(point))))",
            [ShaderStage.Fragment], ["float32"]));
        var baseCross = g.Call<ShaderFloat3>("shoreFoamMicroCross", null, ShaderValue.From(point),
            ShaderValue.From(surface.Normal), ShaderValue.From(g.Constant(0f)));
        var microCross = g.Call<ShaderFloat3>("shoreFoamMicroCross", null, ShaderValue.From(point),
            ShaderValue.From(surface.Normal), ShaderValue.From(height));
        g.EnsureNative(new("shoreFoamMicroNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("original", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("perturbed", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("fade", ShaderValueType.Float), new("weight", ShaderValueType.Float)],
            "normalize(normal+weight*fade*((dot(perturbed,normal)<0.0?-perturbed:perturbed)/max(length(perturbed),0.00000001)-(dot(original,normal)<0.0?-original:original)/max(length(original),0.00000001)))",
            [ShaderStage.Fragment], ["float32"]));
        var normal = g.Call<ShaderFloat3>("shoreFoamMicroNormal", null, ShaderValue.From(surface.Normal),
            ShaderValue.From(baseCross), ShaderValue.From(microCross), ShaderValue.From(fade), ShaderValue.From(weight));
        g.EnsureNative(new("shoreFoamMicroColor", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("broad", ShaderValueType.Float),
                new("fine", ShaderValueType.Float), new("fade", ShaderValueType.Float), new("weight", ShaderValueType.Float)],
            "float4(color.rgb*(1.0+weight*fade*(-0.04+0.05*saturate(0.65*broad+0.35*fine))),color.a)",
            [ShaderStage.Fragment], ["float32"]));
        var color = g.Call<ShaderFloat4>("shoreFoamMicroColor", null, ShaderValue.From(surface.BaseColor),
            ShaderValue.From(broad), ShaderValue.From(fine), ShaderValue.From(fade), ShaderValue.From(weight));
        g.EnsureNative(new("shoreFoamMicroRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("roughness", ShaderValueType.Float), new("broad", ShaderValueType.Float), new("fine", ShaderValueType.Float),
                new("fade", ShaderValueType.Float), new("weight", ShaderValueType.Float)],
            "clamp(roughness+weight*fade*(0.085*(1.0-saturate(fine))-0.035*saturate(broad)),0.045,1.0)",
            [ShaderStage.Fragment], ["float32"]));
        var roughness = g.Call<ShaderFloat>("shoreFoamMicroRoughness", null, ShaderValue.From(surface.Roughness),
            ShaderValue.From(broad), ShaderValue.From(fine), ShaderValue.From(fade), ShaderValue.From(weight));
        g.EnsureNative(new("shoreFoamMicroCoverage",ShaderValueType.Float,ShaderSemantic.None,
            [new("broad",ShaderValueType.Float),new("fine",ShaderValueType.Float),new("fade",ShaderValueType.Float)],
            "lerp(0.40,1.0-(1.0-saturate(1.10*broad))*(1.0-saturate(1.30*fine)),fade)",[ShaderStage.Fragment],["float32"]));
        return (surface with { BaseColor = color, Roughness = roughness, Normal = normal },
            g.Call<ShaderFloat>("shoreFoamMicroCoverage",null,ShaderValue.From(broad),ShaderValue.From(fine),ShaderValue.From(fade)));
    }

    private static ShaderExpr<ShaderFloat> FoamSites(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> metres,
        ShaderExpr<ShaderFloat> foam, float frequency, Vector2 shift)
    {
        var q = g.Add(g.Scale(metres, g.Constant(frequency)), g.Constant(shift));
        g.EnsureNative(new("shoreFoamSiteCell", ShaderValueType.Float2, ShaderSemantic.None,
            [new("point", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            "floor(point-0.5)+offset", [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("shoreFoamSiteHash", ShaderValueType.Float4, ShaderSemantic.None,
            [new("cell", ShaderValueType.Float2),new("foam",ShaderValueType.Float)],
            "foam>0.5?frac(sin(float4(dot(cell,float2(127.1,311.7)),dot(cell,float2(269.5,183.3)),dot(cell,float2(419.2,371.9)),dot(cell,float2(73.7,91.3))))*43758.5453):float4(0,0,0,0)",
            [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("shoreFoamCapDistance", ShaderValueType.Float, ShaderSemantic.None,
            [new("point", ShaderValueType.Float2), new("cell", ShaderValueType.Float2), new("seed", ShaderValueType.Float4)],
            "dot(point-cell-0.5-(seed.xy-0.5)*0.70,point-cell-0.5-(seed.xy-0.5)*0.70)/pow(0.26+0.38*seed.z,2.0)",
            [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("shoreFoamCapCoverage",ShaderValueType.Float,ShaderSemantic.None,
            [new("d2",ShaderValueType.Float),new("seed",ShaderValueType.Float4),new("foam",ShaderValueType.Float)],
            "foam>0.5?(0.45+0.55*seed.w)*(1.0-smoothstep(0.20,1.0,d2)):0.0",[ShaderStage.Fragment],["float32"]));
        // Centres jitter by at most .35 and radius <=.64. Outside these four
        // neighbours the nearest possible centre is .65 away: omitted caps are zero.
        var result = g.Constant(0f);
        for (int y = 0; y <= 1; y++) for (int x = 0; x <= 1; x++)
        {
            var cell = g.Call<ShaderFloat2>("shoreFoamSiteCell", null, ShaderValue.From(q),
                ShaderValue.From(g.Constant(new Vector2(x, y))));
            var seed = g.Call<ShaderFloat4>("shoreFoamSiteHash", null, ShaderValue.From(cell),ShaderValue.From(foam));
            var distance = g.Call<ShaderFloat>("shoreFoamCapDistance", null,
                ShaderValue.From(q), ShaderValue.From(cell), ShaderValue.From(seed));
            var cap=g.Call<ShaderFloat>("shoreFoamCapCoverage",null,ShaderValue.From(distance),ShaderValue.From(seed),ShaderValue.From(foam));
            result=g.Add(result,cap);
        }
        g.EnsureNative(new("shoreFoamBandFilter",ShaderValueType.Float,ShaderSemantic.None,
            [new("sum",ShaderValueType.Float),new("point",ShaderValueType.Float2)],
            "lerp(saturate(sum),0.35,smoothstep(0.18,0.50,max(length(ddx(point)),length(ddy(point)))))",[ShaderStage.Fragment],["float32"]));
        return g.Call<ShaderFloat>("shoreFoamBandFilter",null,ShaderValue.From(result),ShaderValue.From(q));
    }

    private RenderShaderDefinition FluidSurface()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var s = b.MaterialSurface(); b.SetLighting(Lighting);
        var geometryNormal=s.Normal;
        var uv = g.Input<ShaderFloat2>("uv");
        var view = g.Input<ShaderFloat3>("worldViewDirection", ShaderSemantic.WorldDirection);
        var point = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var travel=b.Uniform("shoreMaterialTravel",0f).Expression;
        g.EnsureNative(new("shoreFluidChart",ShaderValueType.Float2,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("travel",ShaderValueType.Float)],
            "float2(p.x,p.z-travel)",[ShaderStage.Fragment],["float32"]));
        var chart=g.Call<ShaderFloat2>("shoreFluidChart",null,ShaderValue.From(point),ShaderValue.From(travel));
        g.EnsureNative(new("shoreFluidFoamTag",ShaderValueType.Float,ShaderSemantic.None,
            [new("data",ShaderValueType.Float2)],"data.x>=0.0?1.0:0.0",[ShaderStage.Fragment],["float32"]));
        var tag=g.Call<ShaderFloat>("shoreFluidFoamTag",null,ShaderValue.From(uv));
        g.EnsureNative(new("shoreFluidBase",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("data",ShaderValueType.Float2)],"data.x>=0.0?float4(0.84,0.86,0.84,1.0):float4(0.015,0.022,0.020,1.0)",[ShaderStage.Fragment],["float32"]));
        s=s with {BaseColor=g.Call<ShaderFloat4>("shoreFluidBase",null,ShaderValue.From(uv))};
        var micro=FoamMicroSurface(g,s,point,chart,tag);s=micro.Surface;
        g.EnsureNative(new("shoreFluidOpacity",ShaderValueType.Float,ShaderSemantic.None,
            [new("data",ShaderValueType.Float2),new("rim",ShaderValueType.Float),
                new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("v",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
            "data.x>=0.0?(1.0-exp(-max(data.x,0.0)*pow(saturate(data.y),2.0)*1050.0*(0.18+0.82*max(rim,0.14*smoothstep(0.002,0.014,data.x)))))*smoothstep(-0.015,0.035,dot(normalize(n),normalize(v))):saturate(1.0-(1.0-(0.02+0.98*pow(1.0-saturate(dot(normalize(n),normalize(v))),5.0)))*exp(-0.35*max(0.0,-1.0-data.x)*6.0))*smoothstep(0.0,0.0015,0.35*max(0.0,-1.0-data.x))",
            [ShaderStage.Fragment],["float32"]));
        // Original geometry normal selects the facing shell, so the closed bottom
        // does not add the same optical thickness a second time. This is a smooth
        // normal based approximation, not order-independent volume transparency.
        var opacity=g.Call<ShaderFloat>("shoreFluidOpacity",null,ShaderValue.From(uv),ShaderValue.From(micro.Coverage),
            ShaderValue.From(geometryNormal),ShaderValue.From(view));
        g.EnsureNative(new("shoreFluidAlpha",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("a",ShaderValueType.Float)],
            "float4(color.rgb,a)",[ShaderStage.Fragment],["float32"]));
        g.EnsureNative(new("shoreFluidRoughness",ShaderValueType.Float,ShaderSemantic.None,
            [new("data",ShaderValueType.Float2),new("a",ShaderValueType.Float)],
            "data.x>=0.0?lerp(0.16,0.76,saturate(a)):0.095",[ShaderStage.Fragment],["float32"]));
        s=s with {BaseColor=g.Call<ShaderFloat4>("shoreFluidAlpha",null,ShaderValue.From(s.BaseColor),ShaderValue.From(opacity)),
            Roughness=g.Call<ShaderFloat>("shoreFluidRoughness",null,ShaderValue.From(uv),ShaderValue.From(opacity))};
        var direct = Direct(b, s, "shoreWaterSunDepth", point);
        g.EnsureNative(new("shoreFluidSky",ShaderValueType.Float3,ShaderSemantic.LinearColor,
            [new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("data",ShaderValueType.Float2),
                new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("v",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("a",ShaderValueType.Float)],
            "data.x>=0.0?color.rgb*float3(0.19,0.22,0.26):float3(0.30,0.48,0.72)*(0.02+0.98*pow(1.0-saturate(dot(normalize(n),normalize(v))),5.0))*smoothstep(0.0,0.0015,0.35*max(0.0,-1.0-data.x))/max(a,0.001)",
            [ShaderStage.Fragment],["float32"]));
        var sky=g.Call<ShaderFloat3>("shoreFluidSky",null,ShaderValue.From(s.BaseColor),ShaderValue.From(uv),
            ShaderValue.From(s.Normal),ShaderValue.From(view),ShaderValue.From(opacity));
        g.EnsureNative(new("shoreFluidDirect",ShaderValueType.Float3,ShaderSemantic.LinearColor,
            [new("direct",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("data",ShaderValueType.Float2),new("a",ShaderValueType.Float)],
            "data.x>=0.0?direct:direct*smoothstep(0.0,0.0015,0.35*max(0.0,-1.0-data.x))/max(a,0.001)",[ShaderStage.Fragment],["float32"]));
        var compensated=g.Call<ShaderFloat3>("shoreFluidDirect",null,ShaderValue.From(direct),ShaderValue.From(uv),ShaderValue.From(opacity));
        return b.BuildPremultipliedSurface("shoreFluidSurface", s with { LightingRadiance = g.Add(compensated, sky) });
    }

    private static ShaderExpr<ShaderFloat> SandGrain(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> point, float frequency)
    {
        g.EnsureNative(new("shoreSandCell", ShaderValueType.Float2, ShaderSemantic.None,
            [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("frequency", ShaderValueType.Float)],
            "point.xz*frequency", [ShaderStage.Fragment], ["float32"]));
        var cell = g.Call<ShaderFloat2>("shoreSandCell", null, ShaderValue.From(point), ShaderValue.From(g.Constant(frequency)));
        g.EnsureNative(new("shoreSandHashes", ShaderValueType.Float4, ShaderSemantic.None,
            [new("cell", ShaderValueType.Float2)],
            "frac(sin(float4(dot(floor(cell),float2(127.1,311.7)),dot(floor(cell)+float2(1,0),float2(127.1,311.7)),dot(floor(cell)+float2(0,1),float2(127.1,311.7)),dot(floor(cell)+float2(1,1),float2(127.1,311.7))))*43758.5453)",
            [ShaderStage.Fragment], ["float32"]));
        var hashes = g.Call<ShaderFloat4>("shoreSandHashes", null, ShaderValue.From(cell));
        g.EnsureNative(new("shoreSandInterpolation", ShaderValueType.Float, ShaderSemantic.None,
            [new("cell", ShaderValueType.Float2), new("corners", ShaderValueType.Float4)],
            "lerp(lerp(corners.x,corners.y,smoothstep(0.0,1.0,frac(cell.x))),lerp(corners.z,corners.w,smoothstep(0.0,1.0,frac(cell.x))),smoothstep(0.0,1.0,frac(cell.y)))",
            [ShaderStage.Fragment], ["float32"]));
        return g.Call<ShaderFloat>("shoreSandInterpolation", null, ShaderValue.From(cell), ShaderValue.From(hashes));
    }

    private ShaderExpr<ShaderFloat3> Direct(RenderShaderBuilder b, ShaderMaterialSurface surface, string shadowName,
        ShaderExpr<ShaderFloat3> position)
    {
        var g = b.Graph;
        var direct = MaterialLighting.Direct(g, surface);
        if (!ShadowEnabled) return direct;
        // PCF compares adjacent texels to one receiver depth. Move that receiver a bounded
        // 0.5--2 mm along its real normal to avoid plane self-shadow stripes, retaining
        // the mesh's genuine front/pore occlusion. This does not move visible geometry.
        g.EnsureNative(new("shoreShadowReceiver", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "point+normalize(normal)*(0.0005+0.0015*(1.0-saturate(dot(normalize(normal),sun))))",
            [ShaderStage.Fragment], ["float32"]));
        var receiver = g.Call<ShaderFloat3>("shoreShadowReceiver", null, ShaderValue.From(position),
            ShaderValue.From(surface.Normal), ShaderValue.From(g.Constant(SunDirection, ShaderSemantic.WorldDirection)));
        var visibility = g.ShadowVisibility(b.Shadow(shadowName, Shadow), receiver);
        // This controlled Scene has one Sun, so only its direct term receives this shadow.
        return g.Scale(direct, visibility);
    }

    internal RenderColor Compose(RenderAuthoringComposer composer)
    {
        if (ShadowEnabled) composer.DirectionalShadow(Shadow);
        composer.Material(SolidProgram, Solid);
        composer.Material(MixedProgram, Fluid);
        var view = composer.Forward("shore-scene", "world", "view");
        var b = new RenderShaderBuilder(); var g = b.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var incoming = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = g.SampleDepth(b.Depth("shoreSkyDepth", view.Depth), uv);
        var sky = g.Constant(new Vector4(.22f, .45f, .78f, 1), ShaderSemantic.LinearColor);
        return composer.Color("shore-sky", view.Color,
            b.Build("shoreBlueSky", g.Select(g.Less(depth, g.Constant(.999999f)), incoming, sky)));
    }
}
