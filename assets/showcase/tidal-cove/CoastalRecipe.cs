using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using AppearanceAssets = Samples.TidalCove.TidalCoveAppearanceAssets;

namespace Samples.TidalCove;

// A bounded authored swash. This shared recipe is not a conserved shallow-water simulation.
internal sealed partial class TidalCovePipeline
{
    internal static readonly CoastalRunupOptions Runup = new()
    {
        SourceMaximumHeightDisplacement = 5, SourceMaximumSlope = 80, SourceMaximumHeightRate = 300,
        RunupGain = 2.5f, MaximumRunupHeight = .65f, MaximumBackwashDepth = .28f,
        CoastBlendDepth = .05f, OffshoreBlendDepth = 1.1f,
        MaximumFlowSpeed = 2.8f, ContactThickness = .025f
    };
    internal static readonly WaterFilmOptions Film = new()
    { TransitionThickness = .03f, DrySeparation = .025f, CoverageThickness = .025f };
    private readonly Dictionary<RenderShaderBuilder, ShaderCoastalRunupSample> coastSamples = [];
    private readonly Dictionary<RenderShaderBuilder, WorldTerrainHeightBinding> opticalGround = [];
    private WorldTerrainHeightBinding OpticalGround(RenderShaderBuilder b)
    {
        if (!opticalGround.TryGetValue(b, out var binding))
            opticalGround.Add(b, binding = WorldTerrainHeightAuthoring.Bind(b, scene.Ground, "opticalGround"));
        return binding;
    }
    private ShaderExpr<ShaderFloat4> FallbackGroundRadiance(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat3> incident)
    {
        var g = b.Graph; var ground = OpticalGround(b).SampleWithGradient(point);
        Native(g, "tidalFallbackSandUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "p.xz/6.0");
        var albedo = g.Sample(b.Texture("fallbackSand", AppearanceAssets.SandAlbedo),
            g.Call<ShaderFloat2>("tidalFallbackSandUv", null, ShaderValue.From(point)), g.Constant(2f));
        var irradiance = scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
        Native(g, "tidalFallbackGroundRadiance", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("albedo", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("gradient", ShaderValueType.Float3),
                new("sun", ShaderValueType.Float3), new("solar", ShaderValueType.Float3), new("sky", ShaderValueType.Float3)],
            "float4(albedo.rgb*float3(0.76,0.69,0.51)*0.45*(solar*max(dot(normalize(float3(-gradient.x,1.0,-gradient.z)),sun),0.0)/3.14159265+sky),1.0)");
        // Explicit local Lambertian approximation; screen donors retain actual shadow/occlusion.
        // The fallback uses this same-Scene sand texture, solar source and baked diffuse sky.
        return g.Call<ShaderFloat4>("tidalFallbackGroundRadiance", null, ShaderValue.From(albedo), ShaderValue.From(ground.WorldGradient),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection)), ShaderValue.From(g.Constant(scene.Sky.Model.DirectSunIrradiance)),
            ShaderValue.From(g.Constant(new Vector3(irradiance.X, irradiance.Y, irradiance.Z))));
    }
    private readonly record struct CoastalSurface(OceanSurfaceExpressions Surface, ShaderCoastalRunupSample Contact,
        ShaderExpr<ShaderFloat4> Events);
    private RenderGeometryBounds CoastalBounds() => CoastalBounds(scene);
    // The draw declaration and the shadow receiver coverage use the same displacement envelope.
    internal static RenderGeometryBounds CoastalBounds(TidalCoveScene scene)
    {
        var bounds = Runup.ExpandBounds(InteractionOptions.ExpandBounds(scene.Waves.Bounds));
        return new(new(bounds.Minimum.X, MathF.Min(bounds.Minimum.Y, scene.Ground.MinimumHeight - .03f), bounds.Minimum.Z),
            new(bounds.Maximum.X, MathF.Max(bounds.Maximum.Y, scene.Ground.MaximumHeight), bounds.Maximum.Z));
    }
    private static ShaderExpr<ShaderFloat3> Rest(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> uv)
    {
        Native(b.Graph, "coastRest", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("uv", ShaderValueType.Float2)], "float3((uv.x-0.5)*64.0,0.0,-12.0+(uv.y-0.5)*56.0)");
        return b.Graph.Call<ShaderFloat3>("coastRest", null, ShaderValue.From(uv));
    }
    private static ShaderExpr<ShaderFloat2> WorldUv(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> world)
    {
        Native(b.Graph, "coastUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "(p.xz-float2(-32.0,-40.0))/float2(64.0,56.0)");
        return b.Graph.Call<ShaderFloat2>("coastUv", null, ShaderValue.From(world));
    }
    private static ShaderExpr<ShaderFloat> Taper(RenderShaderBuilder b, ShaderExpr<ShaderFloat> height)
    {
        Native(b.Graph, "coastTaper", ShaderValueType.Float, ShaderSemantic.None,
            [new("h", ShaderValueType.Float)], "smoothstep(0.0,0.8,-h)");
        return b.Graph.Call<ShaderFloat>("coastTaper", null, ShaderValue.From(height));
    }
    private CoastalSurface CoastalSample(RenderShaderBuilder b, ShaderExpr<ShaderFloat2> parameterUv,
        WorldTerrainHeightBinding terrain, ShaderExpr<ShaderFloat3>? expectedWorld = null)
    {
        var g = b.Graph; var rest = Rest(b, parameterUv);
        var raw = waves!.SampleSurface(b, parameterUv, "coastalWave");
        var groundRest = terrain.SampleWithGradient(rest); var factor = Taper(b, groundRest.Height);
        Native(g, "coastTaperDerivative", ShaderValueType.Float, ShaderSemantic.None,
            [new("h", ShaderValueType.Float)], "(-h>0.0&&-h<0.8?-6.0*saturate(-h/0.8)*(1.0-saturate(-h/0.8))/0.8:0.0)");
        var derivative = g.Call<ShaderFloat>("coastTaperDerivative", null, ShaderValue.From(groundRest.Height));
        var fx = g.Multiply(derivative, g.Dot(groundRest.WorldGradient, g.Constant(Vector3.UnitX)));
        var fz = g.Multiply(derivative, g.Dot(groundRest.WorldGradient, g.Constant(Vector3.UnitZ)));
        Native(g, "coastHorizontalPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("rest", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("raw", ShaderValueType.Float3), new("f", ShaderValueType.Float)],
            "float3(lerp(rest.x,raw.x,f),raw.y,lerp(rest.z,raw.z,f))");
        Native(g, "coastHorizontalTangent", ShaderValueType.Float3, ShaderSemantic.None,
            [new("t", ShaderValueType.Float3), new("axis", ShaderValueType.Float3), new("delta", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("f", ShaderValueType.Float), new("df", ShaderValueType.Float)],
            "float3(lerp(axis.x,t.x,f)+delta.x*df,t.y,lerp(axis.z,t.z,f)+delta.z*df)");
        var point = g.Call<ShaderFloat3>("coastHorizontalPosition", null, ShaderValue.From(rest), ShaderValue.From(raw.Position), ShaderValue.From(factor));
        var delta = g.Subtract(raw.Position, rest);
        ShaderExpr<ShaderFloat3> Tangent(ShaderExpr<ShaderFloat3> t, Vector3 axis, ShaderExpr<ShaderFloat> df)
            => g.Call<ShaderFloat3>("coastHorizontalTangent", null, ShaderValue.From(t), ShaderValue.From(g.Constant(axis)),
                ShaderValue.From(delta), ShaderValue.From(factor), ShaderValue.From(df));
        var tx = Tangent(raw.TangentX, Vector3.UnitX, fx); var tz = Tangent(raw.TangentZ, Vector3.UnitZ, fz);
        var eventSignal = g.Sample(b.Buffer("coastEvents", interactions!.Field, TextureFilter.Linear, TextureAddress.Clamp), WorldUv(b, point), g.Constant(0f));
        // Convert parametric slope through the actual horizontal Jacobian. Rate is an explicitly authored
        // propagation proxy (-gradient dot velocity), not the exact multi-frequency FFT time derivative.
        Native(g, "coastWavePack", ShaderValueType.Float4, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3),
                new("event", ShaderValueType.Float4), new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "(tx.x*tz.z-tx.z*tz.x>0.0&&all(abs(p.xz-world.xz)*float2(1.0,1.1428572)<=0.05)?"
            + "float4(p.y+event.x, (tx.y*tz.z-tz.y*tx.z)/(tx.x*tz.z-tx.z*tz.x)+event.y,"
            + "(tz.y*tx.x-tx.y*tz.x)/(tx.x*tz.z-tx.z*tz.x)+event.z,"
            + "-dot(float2((tx.y*tz.z-tz.y*tx.z),(tz.y*tx.x-tx.y*tz.x))/(tx.x*tz.z-tx.z*tz.x),float2(1.3,1.8))):float4(asfloat(2143289344)))");
        var packed = g.Call<ShaderFloat4>("coastWavePack", null, ShaderValue.From(point), ShaderValue.From(tx), ShaderValue.From(tz),
            ShaderValue.From(eventSignal), ShaderValue.From(expectedWorld ?? point));
        Native(g, "coastReadFloat", ShaderValueType.Float, ShaderSemantic.None, [new("v", ShaderValueType.Float4), new("channel", ShaderValueType.Float)], "channel==0.0?v.x:v.w");
        Native(g, "coastReadGradient", ShaderValueType.Float2, ShaderSemantic.None, [new("v", ShaderValueType.Float3)], "v.xz");
        Native(g, "coastReadWaveGradient", ShaderValueType.Float2, ShaderSemantic.None, [new("v", ShaderValueType.Float4)], "v.yz");
        var ground = terrain.SampleWithGradient(point);
        var contact = CoastalRunupAuthoring.SampleExpressions(b, point, ground.Height,
            g.Call<ShaderFloat2>("coastReadGradient", null, ShaderValue.From(ground.WorldGradient)),
            new(g.Call<ShaderFloat>("coastReadFloat", null, ShaderValue.From(packed), ShaderValue.From(g.Constant(0f))),
                g.Call<ShaderFloat2>("coastReadWaveGradient", null, ShaderValue.From(packed)),
                g.Call<ShaderFloat>("coastReadFloat", null, ShaderValue.From(packed), ShaderValue.From(g.Constant(1f)))), Runup);
        if (expectedWorld is not null) return new(new(point, tx, tz), contact, eventSignal);
        // A C1 continuous render-only transition avoids a whole triangle jumping at a thickness threshold.
        // The wet/dry history still uses the unmodified authored contact, independently of radiance coverage.
        var groundGradient = g.Call<ShaderFloat2>("coastReadGradient", null, ShaderValue.From(ground.WorldGradient));
        var film = WaterFilmAuthoring.Surface(b, contact.SurfaceHeight, contact.HeightGradient, ground.Height, groundGradient, Film);
        Native(g, "coastFilmPosition", ShaderValueType.Float3, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("h", ShaderValueType.Float)],
            "float3(p.x,h,p.z)");
        Native(g, "coastFilmTangent", ShaderValueType.Float3, ShaderSemantic.None,
            [new("t", ShaderValueType.Float3), new("slope", ShaderValueType.Float2)],
            "float3(t.x,dot(t.xz,slope),t.z)");
        return new(new(g.Call<ShaderFloat3>("coastFilmPosition", null, ShaderValue.From(point), ShaderValue.From(film.Height)),
                g.Call<ShaderFloat3>("coastFilmTangent", null, ShaderValue.From(tx), ShaderValue.From(film.HeightGradient)),
                g.Call<ShaderFloat3>("coastFilmTangent", null, ShaderValue.From(tz), ShaderValue.From(film.HeightGradient))), contact, eventSignal);
    }
}
