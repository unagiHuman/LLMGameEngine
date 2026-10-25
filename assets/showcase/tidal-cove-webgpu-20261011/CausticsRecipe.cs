using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal sealed partial class TidalCovePipeline
{
    internal const int CausticResolution = 128;
    internal static readonly Vector2 CausticOrigin = new(-10, -10), CausticSize = new(16);
    internal static readonly WaterCausticsOptions Caustics = new()
    { Strength=.8f,MaximumEnhancement=2.4f,ContactFadeDepth=.15f,DepthFadeStart=6,MaximumDepth=10,Extinction=.18f };

    // The public Coast record is RGBA=(coverage, absolute clock, wetness, valid).
    private (ShaderExpr<ShaderFloat> Wetness, ShaderExpr<ShaderFloat> Clock, ShaderExpr<ShaderFloat>? Coverage) SampleCoastMaterialRecord(
        RenderShaderBuilder b, ShaderExpr<ShaderFloat3> world, bool includeCoverage=false)
    {
        var g=b.Graph;
        if (materialCoast is not null)
        {
            var materialRecord = materialCoast.SampleRecord(b,world,"coastWetness");
            if (b.Kind != RenderShaderKind.Material) return (g.Component(materialRecord,2),g.Component(materialRecord,1),includeCoverage ? g.Component(materialRecord,0) : null);
            Native(g,"tidalCoastMaterialComponents",ShaderValueType.Float3,ShaderSemantic.None,
                [new("v",ShaderValueType.Float4)],"v.xyz",[ShaderStage.Fragment,ShaderStage.Compute]);
            var components=g.Call<ShaderFloat3>("tidalCoastMaterialComponents",null,ShaderValue.From(materialRecord));
            return (g.Dot(components,g.Constant(Vector3.UnitZ)),g.Dot(components,g.Constant(Vector3.UnitY)),includeCoverage ? g.Dot(components,g.Constant(Vector3.UnitX)) : null);
        }
        var options=coast!.Options.Foam;
        Native(g,"tidalCoastMaterialUv",ShaderValueType.Float2,ShaderSemantic.None,
            [new("world",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("origin",ShaderValueType.Float3),
                new("u",ShaderValueType.Float3),new("v",ShaderValueType.Float3),new("size",ShaderValueType.Float2)],
            "float2(dot(world-origin,u),dot(world-origin,v))/size",[ShaderStage.Fragment,ShaderStage.Compute]);
        var uv=g.Call<ShaderFloat2>("tidalCoastMaterialUv",null,ShaderValue.From(world),ShaderValue.From(g.Constant(options.Origin)),
            ShaderValue.From(g.Constant(options.AxisU)),ShaderValue.From(g.Constant(options.AxisV)),ShaderValue.From(g.Constant(options.Size)));
        var record=g.Sample(b.Buffer("coastWetness",coast.Field,TextureFilter.Linear,TextureAddress.Clamp),uv,g.Constant(0f));
        Native(g,"tidalCoastMaterialRecord",ShaderValueType.Float3,ShaderSemantic.None,
            [new("v",ShaderValueType.Float4),new("uv",ShaderValueType.Float2)],
            "(all((asuint(v)&2139095040)!=2139095040)&&v.x>=0.0&&v.x<=1.0&&abs(v.y)<=86400.0"
            +"&&v.z>=0.0&&v.z<=1.0&&(v.w==0.0||v.w==1.0)&&all((asuint(uv)&2139095040)!=2139095040)?"
            +"float3(all(uv>=0.0)&&all(uv<1.0)&&v.w==1.0?v.z:0.0,v.y,0.0):float3(asfloat(2143289344)))",
            [ShaderStage.Fragment,ShaderStage.Compute]);
        var values=g.Call<ShaderFloat3>("tidalCoastMaterialRecord",null,ShaderValue.From(record),ShaderValue.From(uv));
        return (g.Dot(values,g.Constant(Vector3.UnitX)),g.Dot(values,g.Constant(Vector3.UnitY)),null);
    }

    private GridSplatComposition BuildForwardCaustics(RenderAuthoringComposer c, OceanGeometryComposition geometry)
    {
        var sun=scene.Sky.Model.Parameters.SunDirection;
        var flat=WaterForwardCausticsAuthoring.Evaluate(new(0,1,0),Vector3.UnitY,sun,_=>0,
            new(){Origin=CausticOrigin,Size=CausticSize,MaximumRayDistance=4});
        // Centre the declared [0, 1.5m] shallow source band. A 1m reference already
        // exceeds the 1m residual envelope at the dry edge under the low Beach Sun.
        bool reference=scene.ReferenceView==TidalCoveReferenceView.Clearwater; bool sharp=ReadCausticQuality()==TidalCoveCausticQuality.Sharp;
        // The reference camera targets 1.6m terrain depth, outside the ordinary shallow band.
        // Declare a limited deeper band and re-centre its nominal ray; do not enlarge the guard.
        float nominalDepth=reference?1.55f:.75f;
        var offset=new Vector2(flat.RefractedDirection.X,flat.RefractedDirection.Z)/MathF.Max(-flat.RefractedDirection.Y,.01f)*nominalDepth/CausticSize;
        var options=new GridSplatOptions{Width=CausticResolution,Height=CausticResolution,
            ReuseGatherCoordinates=ReadReuseOption("TIDAL_GRID_COORDINATE_REUSE"),Filter=sharp?GridSplatFilter.NormalizedQuadratic:GridSplatFilter.LinearTent,
            NominalOffsetUv=offset,MaximumResidualCells=8,MaximumMass=1,MappingLifetime=RenderResourceLifetime.Retained,DensityFormat=RenderBufferFormat.Rgba32Float};
        return GridSplatAuthoring.Build(c,"tidal-caustics",(b,uv)=>
        {
            var g=b.Graph;g.OutlineComputeValidation();g.ReuseComputeConstantProofs();
            Native(g,"tidalCausticSource",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
                [new("uv",ShaderValueType.Float2),new("origin",ShaderValueType.Float2),new("size",ShaderValueType.Float2)],
                "float3(origin.x+uv.x*size.x,0.0,origin.y+uv.y*size.y)",[ShaderStage.Compute]);
            var rest=g.Call<ShaderFloat3>("tidalCausticSource",null,ShaderValue.From(uv),ShaderValue.From(g.Constant(CausticOrigin)),ShaderValue.From(g.Constant(CausticSize)));
            var (point,normal)=CausticSourceSurface(b,geometry,rest,(p,clock)=>sharp?SampleCausticSharpRipple(b,p,clock)
                :SampleRippleHeightGradient(b,p,clock,g.Constant(CausticSize.X / CausticResolution * .5f)));
            WaterCausticsReceiverHeight receiver=UsesWideSeabed?MemoizeCausticReceiver(b):SeabedHeight;var projected=WaterForwardCausticsAuthoring.ProjectToHeightfield(b,point,normal,g.Constant(sun,ShaderSemantic.WorldDirection),
                receiver,new(){Origin=CausticOrigin,Size=CausticSize,MaximumRayDistance=4,MarchSteps=4,RefinementSteps=6});
            // A declared shallow source band bounds ray displacement. Misses and excluded depths deposit no mass.
            Native(g,"tidalCausticActive",ShaderValueType.Bool,ShaderSemantic.None,
                [new("hit",ShaderValueType.Bool),new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("h",ShaderValueType.Float)],
                reference?"hit&&p.y-h>=0.9&&p.y-h<=2.2":"hit&&p.y-h>0.0&&p.y-h<=1.5",[ShaderStage.Compute]);
            var active=g.Call<ShaderBool>("tidalCausticActive",null,ShaderValue.From(projected.Hit),ShaderValue.From(point),ShaderValue.From(receiver(b,point)));if(UsesWideSeabed&&CausticNativeFunctionCalls)g.OutlineComputeNativeFunctions("terrainHeightDecode","terrainHeightAtlasTapUv","terrainHeightTriangle");
            var baseUv = g.Add(uv, g.Constant(offset));
            var mass = g.Constant(1f);
            if (scene.LightingPreset == TidalCoveLightingPreset.CoastalDay)
            {
                // Explicit finite source-deposition domain for the lower showcase Sun.
                // Keep the 8-cell gather envelope. Do not clamp a ray or enlarge its budget.
                // Divide keeps malformed coordinates observable before the eligibility select.
                var residual = g.Divide(g.Subtract(projected.TargetUv, baseUv), g.Constant(new Vector2(1f / CausticResolution)));
                Native(g, "tidalCausticResidualCells", ShaderValueType.Float, ShaderSemantic.None,
                    [new("delta", ShaderValueType.Float2)], "max(abs(delta.x),abs(delta.y))", [ShaderStage.Compute]);
                var cells = g.Divide(g.Call<ShaderFloat>("tidalCausticResidualCells", null, ShaderValue.From(residual)), g.Constant(1f));
                mass = g.Subtract(g.Constant(1f), LightingRamp(g, cells, 6.8f, 7.8f));
                active = g.Select(active, g.Less(cells, g.Constant(7.8f)), g.Constant(false));
            }
            return new(g.Select(active,projected.TargetUv,baseUv),mass,active);
        },options);
    }

    private ShaderMaterialSurface ApplyCaustics(RenderShaderBuilder b,ShaderMaterialSurface surface,ShaderExpr<ShaderFloat3> world,
        ShaderExpr<ShaderFloat3> receiverNormal,ShaderExpr<ShaderFloat> clock)
    {
        var g=b.Graph;
        ShaderExpr<ShaderFloat2> uv;ShaderExpr<ShaderFloat> density;
        if(tiledCaustics is not null)
        {
            Native(g,"tidalCausticReceiverUv",ShaderValueType.Float2,ShaderSemantic.None,
                [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("origin",ShaderValueType.Float2),new("size",ShaderValueType.Float2)],
                "(p.xz-origin)/size",[ShaderStage.Fragment]);
            uv=g.Call<ShaderFloat2>("tidalCausticReceiverUv",null,ShaderValue.From(world),ShaderValue.From(g.Constant(CausticOrigin)),ShaderValue.From(g.Constant(CausticSize)));
            var nearUv=g.Call<ShaderFloat2>("tidalCausticReceiverUv",null,ShaderValue.From(world),ShaderValue.From(g.Constant(NearCausticOrigin)),ShaderValue.From(g.Constant(NearCausticSize)));
            density=tiledCaustics.Bind(b,"tidalCausticDensity").SampleBlended(uv,nearUv);
        }
        else
        {
        Native(g,"tidalCausticReceiverUv",ShaderValueType.Float2,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"(p.xz-float2(-10.0,-10.0))/16.0",[ShaderStage.Fragment]);
        uv=g.Call<ShaderFloat2>("tidalCausticReceiverUv",null,ShaderValue.From(world));
        density=forwardCaustics!.Sample(b,uv,"tidalCausticDensity");
        }
        var visibility=g.ShadowVisibility(b.Shadow("tidalCausticSun",scene.SunShadow),world);
        Native(g,"tidalCausticFluxResponse",ShaderValueType.Float,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("uv",ShaderValueType.Float2),new("density",ShaderValueType.Float),new("visibility",ShaderValueType.Float)],
            "(min(density,3.4)-1.0)*0.8*visibility*"+(scene.ReferenceView==TidalCoveReferenceView.Clearwater
                ? "smoothstep(1.0,1.15,-p.y)*(1.0-smoothstep(1.85,2.2,-p.y))"
                : "smoothstep(0.0,0.15,-p.y)*(1.0-smoothstep(1.15,1.5,-p.y))")
            +"*smoothstep(0.0,0.08,min(min(uv.x,uv.y),min(1.0-uv.x,1.0-uv.y)))*exp(-0.18*max(-p.y,0.0))",[ShaderStage.Fragment]);
        var response=g.Call<ShaderFloat>("tidalCausticFluxResponse",null,ShaderValue.From(world),ShaderValue.From(uv),ShaderValue.From(density),ShaderValue.From(visibility));
        // Signed correction redistributes the selected Sun's diffuse term, so empty cells also darken.
        // Deferred validates nonnegative Emission: move the negative part to albedo and compensate Sky.
        receiverNormal=g.Scale(receiverNormal,g.Pow(g.Max(g.Dot(receiverNormal,receiverNormal),g.Constant(1e-12f)),g.Constant(-.5f)));
        Native(g,"tidalCausticCosine",ShaderValueType.Float,ShaderSemantic.None,
            [new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("sun",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
            "max(dot(normal,sun),0.0)",[ShaderStage.Fragment]);
        var cosine=g.Call<ShaderFloat>("tidalCausticCosine",null,ShaderValue.From(receiverNormal),
            ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection,ShaderSemantic.WorldDirection)));
        var direct=g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance/MathF.PI,ShaderSemantic.LinearColor),cosine);
        var baseRgb=g.Rgb(surface.BaseColor);var dark=g.Min(response,g.Constant(0f));
        Native(g,"tidalCausticBase",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("base",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("dark",ShaderValueType.Float)],
            "float4(base.rgb*(1.0+dark),base.a)",[ShaderStage.Fragment]);
        var skyValue=scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
        var sky=g.Constant(new Vector3(skyValue.X,skyValue.Y,skyValue.Z),ShaderSemantic.LinearColor);
        var correction=g.Add(g.Scale(direct,g.Max(response,g.Constant(0f))),g.Scale(sky,g.Subtract(g.Constant(0f),dark)));
        return surface with {BaseColor=g.Call<ShaderFloat4>("tidalCausticBase",null,ShaderValue.From(surface.BaseColor),ShaderValue.From(dark)),
            Emission=g.Add(surface.Emission,g.Multiply(baseRgb,correction))};
    }
}

internal enum TidalCoveCausticQuality { Legacy, Sharp, Near }

internal sealed partial class TidalCovePipeline
{
    // Rich mapping only. This closure lives for one Shader construction with no When bodies.
    // Identity reuse shares the exact eager height/guard at surfaceWorld; every independent
    // march/refinement Node retains its own full receiver evaluation.
    private WaterCausticsReceiverHeight MemoizeCausticReceiver(RenderShaderBuilder owner)
    {
        var values=new Dictionary<ShaderExpr<ShaderFloat3>,ShaderExpr<ShaderFloat>>();
        return (shader,point)=>
        {
            if(!ReferenceEquals(shader,owner))throw new RenderContractException("TIDAL_CAUSTIC_RECEIVER_OWNER");
            // ShaderExpr value identity includes its private graph reference and node ID.
            // A foreign expression cannot hit this cache; the public reader checks its owner.
            if(values.TryGetValue(point,out var height))return height;
            height=SeabedHeight(shader,point);values.Add(point,height);return height;
        };
    }
    // The general API remains opt-in. This rich recipe selects three expensive decoders;
    // Legacy here permits a memo-only cost comparison without changing fields or rays.
    private static bool CausticNativeFunctionCalls=>Environment.GetEnvironmentVariable("TIDAL_CAUSTIC_NATIVE_OUTLINING") switch
    {
        null or "" or "FunctionCalls"=>true,
        "Legacy"=>false,
        _=>throw new InvalidOperationException("TIDAL_CAUSTIC_NATIVE_OUTLINING: Expected Legacy or FunctionCalls.")
    };
    internal static TidalCoveCausticQuality ReadCausticQuality() => Environment.GetEnvironmentVariable("TIDAL_CAUSTIC_QUALITY") switch
    {
        null or "" or "Legacy" => TidalCoveCausticQuality.Legacy,
        "Sharp" => TidalCoveCausticQuality.Sharp,
        "Near" => TidalCoveCausticQuality.Near,
        _ => throw new InvalidOperationException("TIDAL_CAUSTIC_QUALITY: Expected Legacy, Sharp or Near.")
    };
    // Match the variance of a source cell's uniform area average. This remains a Gaussian
    // approximation, not exact integration of a moving photon quad or a finer receiver grid.
    internal static float CausticSharpRippleSigma => CausticSize.X / CausticResolution / MathF.Sqrt(12);
    internal static int CausticSharpRippleWaveCount => ActiveRippleSpectrum.Count(ResolvesCausticWave);
    private static bool ResolvesCausticWave(Vector4 wave) => MathF.Abs(wave.X) * RippleCausticNyquistMargin <= MathF.PI * CausticResolution / CausticSize.X
        && MathF.Abs(wave.Y) * RippleCausticNyquistMargin <= MathF.PI * CausticResolution / CausticSize.Y;
    private static ShaderExpr<ShaderFloat3> SampleCausticSharpRipple(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> clock)
    {
        var g=b.Graph; bool legacy=ReadFineWaveQuality()==TidalCoveFineWaveQuality.Legacy;
        ShaderNativeParameter[] parameters=[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("time",ShaderValueType.Float),
            new("wave",ShaderValueType.Float4),new("footprint",ShaderValueType.Float)];
        if(!legacy)parameters=[..parameters,new("phaseOffset",ShaderValueType.Float)];
        Native(g,"tidalRippleHeightGradient",ShaderValueType.Float3,ShaderSemantic.None,parameters,
            (legacy?LegacyRippleCode:RippleCode).HeightGradient,[ShaderStage.Compute,ShaderStage.Fragment]);
        var packed=g.Constant(Vector3.Zero);var footprint=g.Constant(CausticSharpRippleSigma);var spectrum=ActiveRippleSpectrum;
        for(int i=0;i<spectrum.Length;i++)
        {
            var wave=spectrum[i];if(!ResolvesCausticWave(wave))wave.W=0;
            ShaderValue[] arguments=[ShaderValue.From(point),ShaderValue.From(clock),ShaderValue.From(g.Constant(wave)),ShaderValue.From(footprint)];
            if(!legacy)arguments=[..arguments,ShaderValue.From(g.Constant(RipplePhases[i]))];
            packed=g.Add(packed,g.Call<ShaderFloat3>("tidalRippleHeightGradient",null,arguments));
        }
        return packed;
    }
}
