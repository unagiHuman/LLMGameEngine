using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Continuous H/rho transmission over the real water/ground HDR result.
/// Current density, thickness and advected material chart come from one atlas.
/// Same Scene Sun/Sky/Shadow as the opaque surfaces;
/// the explicit late raster owns no opaque depth or History. Every instance has CastShadow=false.</summary>
internal static class ShoreFoamIntegrationMaterial
{
    internal const string ProgramId = "tidalIntegratedShoreFoam";
    private static readonly ShaderSourceSpan Source = new(
        "assets/showcase/tidal-cove/ShoreFoamIntegrationMaterial.cs", Symbol: nameof(ShoreFoamIntegrationMaterial));

    /// <summary>Scene metadata declares the same current field identity as the
    /// real composer. This creates authoring references only, with no GPU allocation.</summary>
    internal static MaterialProgramBinding InitialBinding(RenderLighting lighting, EnvironmentLighting environment,
        RenderDirectionalShadow shadow)
    {
        var references = new ColorPipelineBuilder();
        var state = references.StorageBuffer("shore-foam-field", ShoreFoamIntegrationAuthoring.AtlasExtent);
        return Definition(lighting, environment, shadow, state).MaterialBinding(ProgramId);
    }

    internal static RenderShaderDefinition Definition(RenderLighting lighting, EnvironmentLighting environment,
        RenderDirectionalShadow shadow, RenderStorageBuffer state)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var surface = b.MaterialSurface(); b.SetLighting(lighting);
        var point = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var view = g.Input<ShaderFloat3>("worldViewDirection", ShaderSemantic.WorldDirection);
        // Raster triangles conservatively support the current world field. The
        // fragment reads its actual density instead of interpolating a coarse
        // triangle's binary iso decision or a decorative opacity texture.
        var field = RenderFieldBinding.BindCurrent(b,ShoreFoamIntegrationAuthoring.FieldLayout,state,"shoreCurrentState");
        var metres = g.Vector2(g.Dot(point,g.Constant(Vector3.UnitX)),g.Dot(point,g.Constant(Vector3.UnitZ)));
        var at = field.At(metres); // Explicit expression reuse: one mapping for all four records.
        var sample = at.Sample("state").Record;
        var world = at.Sample("world").Record;
        var materialChart0 = at.Sample("chart0").Record;
        var materialChart1 = at.Sample("chart1").Record;
        // All four slots share the same current atlas. The scalar accessor serves
        // seat height and effective density without another sampled resource.
        g.EnsureNative(new("shoreFoamCurrentDensity", ShaderValueType.Float, ShaderSemantic.None,
            [new("record", ShaderValueType.Float4),new("scale",ShaderValueType.Float),new("component",ShaderValueType.Float)],
            "(component<0.5?record.x:(component<1.5?record.y:(component<2.5?record.z:(component<3.5?record.w:"
            +"(component<4.5?record.x/max(record.z,0.000001):record.y/max(record.z,0.000001))))))*scale",[ShaderStage.Fragment],["float32"]));
        ShaderExpr<ShaderFloat> Channel(ShaderExpr<ShaderFloat4> record,int component,ShaderExpr<ShaderFloat> scale)
            =>g.Call<ShaderFloat>("shoreFoamCurrentDensity",Source,ShaderValue.From(record),ShaderValue.From(scale),ShaderValue.From(g.Constant((float)component)));
        var seat = Channel(world,0,g.Constant(1f));
        // Invert the fragment's XZ differential map for either scalar field.
        // Bound its determinant for vanishing/edge-on fragment footprints.
        string determinant = "(ddx(p).x*ddy(p).y-ddx(p).y*ddy(p).x)";
        string denominator = "("+determinant+">=0.0?max("+determinant+",0.000000000001):min("+determinant+",-0.000000000001))";
        // Pack the numerical gradient so the existing scalar accessor can
        // expose its components without Fragment-only component operations.
        g.EnsureNative(new("shoreFoamDensityGradient", ShaderValueType.Float4, ShaderSemantic.None,
            [new("p", ShaderValueType.Float2),new("density", ShaderValueType.Float)],
            "float4(float2(ddx(density)*ddy(p).y-ddy(density)*ddx(p).y,ddx(p).x*ddy(density)-ddy(p).x*ddx(density))/"+denominator+",0.0,0.0)",
            [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("tidalIntegratedFoamChart", ShaderValueType.Float2, ShaderSemantic.None,
            [new("chart", ShaderValueType.Float4)],"chart.xy", [ShaderStage.Fragment], ["float32"]));
        ShaderExpr<ShaderFloat4> Gradient(ShaderExpr<ShaderFloat> scalar)
            =>g.Call<ShaderFloat4>("shoreFoamDensityGradient",Source,ShaderValue.From(metres),ShaderValue.From(scalar));
        ShaderExpr<ShaderFloat2> Pair(ShaderExpr<ShaderFloat4> packed)
            =>g.Call<ShaderFloat2>("tidalIntegratedFoamChart",Source,ShaderValue.From(packed));
        var seatGradient = Pair(Gradient(seat));
        g.EnsureNative(new("shoreFoamPixelApplication",ShaderValueType.Float,ShaderSemantic.None,
            [new("world",ShaderValueType.Float4),new("gradient",ShaderValueType.Float2)],
            "(1.0-smoothstep(0.45,0.9,length(gradient)))*(1.0-smoothstep(0.08,0.18,world.y))",
            [ShaderStage.Fragment],["float32"]));
        var application = g.Call<ShaderFloat>("shoreFoamPixelApplication", Source, ShaderValue.From(world), ShaderValue.From(seatGradient));
        g.EnsureNative(new("shoreFoamCurrentData", ShaderValueType.Float2, ShaderSemantic.None,
            [new("state", ShaderValueType.Float4),new("application",ShaderValueType.Float)],
            "float2("+ShoreFoamIntegrationAuthoring.ProfileThicknessExpression+",saturate(state.x)*application)",
            [ShaderStage.Fragment], ["float32"]));
        var data = g.Call<ShaderFloat2>("shoreFoamCurrentData", Source, ShaderValue.From(sample), ShaderValue.From(application));
        var density = Channel(sample,0,application);
        // A folded, severely strained or non-finite material chart has no
        // trustworthy resolved detail. Return its mean, preserving the state
        // and seed rather than showing an indefinitely stretched wire mesh.
        g.EnsureNative(new("shoreFoamChartConfidence",ShaderValueType.Float,ShaderSemantic.None,
            [new("minimum",ShaderValueType.Float),new("maximum",ShaderValueType.Float),new("determinant",ShaderValueType.Float)],
            "all((asuint(float3(minimum,maximum,determinant))&2139095040)!=2139095040)"
            // Per-band screen derivatives already filter unresolved cells.
            // A 2.5x compression was rejecting resolved small bubbles as a
            // uniform slab. Keep fold/stretch bounds, but allow compressed
            // rafts to retain their holes until the actual pixel footprint
            // averages them. Extremely elongated/folded labels still fade.
            +"?smoothstep(0.0,0.05,determinant)*smoothstep(0.25,0.50,minimum)*(1.0-smoothstep(8.0,16.0,maximum))"
            +"*(1.0-smoothstep(6.0,12.0,maximum/max(minimum,0.000001))):0.0",
            [ShaderStage.Fragment],["float32"]));
        ShaderExpr<ShaderFloat> ChartConfidence(ShaderExpr<ShaderFloat4> materialChart)
        {
            var chartXGradient=Gradient(Channel(materialChart,0,g.Constant(1f)));
            var chartZGradient=Gradient(Channel(materialChart,1,g.Constant(1f)));
            // Each continuous coordinate field exists even where C is zero.
            // No C*q/C reconstruction or density-driven phase seam is needed.
            var filterJx=g.Min(g.Max(chartXGradient,g.Constant(new Vector4(-64f))),g.Constant(new Vector4(64f)));
            var filterJz=g.Min(g.Max(chartZGradient,g.Constant(new Vector4(-64f))),g.Constant(new Vector4(64f)));
            var jxx=Channel(filterJx,0,g.Constant(1f));var jxz=Channel(filterJx,1,g.Constant(1f));
            var jzx=Channel(filterJz,0,g.Constant(1f));var jzz=Channel(filterJz,1,g.Constant(1f));
            var chartTrace=g.Add(g.Add(g.Multiply(jxx,jxx),g.Multiply(jxz,jxz)),g.Add(g.Multiply(jzx,jzx),g.Multiply(jzz,jzz)));
            var chartDeterminant=g.Subtract(g.Multiply(jxx,jzz),g.Multiply(jxz,jzx));
            var discriminant=g.Max(g.Subtract(g.Multiply(chartTrace,chartTrace),g.Scale(g.Multiply(chartDeterminant,chartDeterminant),g.Constant(4f))),g.Constant(0f));
            var maximumStretch=g.Pow(g.Max(g.Scale(g.Add(chartTrace,g.Pow(discriminant,g.Constant(.5f))),g.Constant(.5f)),g.Constant(0f)),g.Constant(.5f));
            var absoluteDeterminant=g.Max(chartDeterminant,g.Scale(chartDeterminant,g.Constant(-1f)));
            var minimumStretch=g.Divide(absoluteDeterminant,g.Max(maximumStretch,g.Constant(.000001f)));
            return g.Call<ShaderFloat>("shoreFoamChartConfidence",Source,ShaderValue.From(minimumStretch),ShaderValue.From(maximumStretch),ShaderValue.From(chartDeterminant));
        }
        var chart0=Pair(materialChart0);var chart1=Pair(materialChart1);
        var confidence0=ChartConfidence(materialChart0);var confidence1=ChartConfidence(materialChart1);
        var rawDensity=Channel(sample,0,g.Constant(1f));
        var coverage0=g.Saturate(Channel(materialChart0,2,rawDensity));
        var coverage1=g.Saturate(Channel(materialChart1,2,rawDensity));
        // Each raft retains its own material phase. Conditional coverage of the
        // second layer gives 1-(1-C0)*(1-C1/(1-C0))=C0+C1 in the mean.
        var conditionalCoverage1=g.Saturate(g.Divide(coverage1,g.Max(g.Subtract(g.Constant(1f),coverage0),g.Constant(.000001f))));
        surface = surface with { BaseColor = g.Constant(new Vector4(.84f,.86f,.84f,1), ShaderSemantic.LinearColor),
            Metallic = g.Constant(0f), Roughness = g.Constant(.76f),
            Emission = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        // Preserve smooth closed-shell normals. A per-fragment face cross exposed
        // the coarse interior triangles as hard facets in the native near capture.
        // Full contact-shear/ground Jacobian transport remains an explicit follow-up.
        var geometryNormal = surface.Normal;
        var micro0 = FoamMicroSurface(g,surface,point,chart0,data,coverage0,confidence0);
        var micro1 = FoamMicroSurface(g,surface,point,chart1,data,conditionalCoverage1,confidence1);
        var mix=g.Saturate(g.Divide(coverage1,g.Max(g.Add(coverage0,coverage1),g.Constant(.000001f))));
        var mixedNormal=g.Lerp(micro0.Surface.Normal,micro1.Surface.Normal,mix);
        // Normalize with existing typed arithmetic: no additional Native or
        // backend special case. Both input normals remain same-facing.
        var unitMixedNormal=g.Scale(mixedNormal,g.Pow(g.Max(g.Dot(mixedNormal,mixedNormal),g.Constant(.00000001f)),g.Constant(-.5f)));
        var micro=(Surface: surface with {Normal=unitMixedNormal,Roughness=g.Lerp(micro0.Surface.Roughness,micro1.Surface.Roughness,mix)},
            Coverage:g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),micro0.Coverage),g.Subtract(g.Constant(1f),micro1.Coverage))));
        // Contour reconstruction uses effective coverage after the same
        // shallow/slope applicability that used to affect the extracted iso.
        var gradient = Pair(Gradient(density));
        string densityWidth = "max(0.0005*max(length(gradient),0.0001),0.5*(abs(ddx(data.y))+abs(ddy(data.y))))";
        g.EnsureNative(new("tidalIntegratedFoamOpacity", ShaderValueType.Float, ShaderSemantic.None,
            [new("data", ShaderValueType.Float2),new("gradient",ShaderValueType.Float2),
                new("coverage",ShaderValueType.Float),new("application",ShaderValueType.Float),
                new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("view", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("world",ShaderValueType.Float4)],
            // Resolved cellular coverage has mean raw C. Application scales it
            // once; Ceff only owns the silhouette/AA. H is the same raw-state
            // profile that seats geometry. Do not multiply by mean C again.
            "smoothstep(0.32-"+densityWidth+",0.32+"+densityWidth+",data.y)"
            +"*saturate(coverage)*application*(1.0-exp(-max(data.x,0.0)*900.0))"
            +"*smoothstep(-0.015,0.035,dot(normalize(normal),normalize(view)))"
            // Keep the primitive steep/deep guard. This additional contact test
            // rejects interpolation bridges, rather than replacing that guard
            // with an opacity mask across an overturning water surface.
            +"*(1.0-smoothstep(0.002,0.008,abs(point.y-world.x-data.x)))",
            [ShaderStage.Fragment], ["float32"]));
        var opacity = g.Call<ShaderFloat>("tidalIntegratedFoamOpacity", Source, ShaderValue.From(data),
            ShaderValue.From(gradient),ShaderValue.From(micro.Coverage),ShaderValue.From(application),ShaderValue.From(geometryNormal), ShaderValue.From(view),
            ShaderValue.From(point),ShaderValue.From(world));
        g.EnsureNative(new("tidalIntegratedFoamAlpha", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("opacity", ShaderValueType.Float)],
            "float4(color.rgb,saturate(opacity))", [ShaderStage.Fragment], ["float32"]));
        var color = g.Call<ShaderFloat4>("tidalIntegratedFoamAlpha", Source, ShaderValue.From(micro.Surface.BaseColor),
            ShaderValue.From(opacity));
        g.EnsureNative(new("tidalIntegratedFoamWetRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("roughness", ShaderValueType.Float), new("opacity", ShaderValueType.Float)],
            "lerp(0.16,roughness,saturate(opacity))", [ShaderStage.Fragment], ["float32"]));
        var foam = micro.Surface with { BaseColor = color,
            Roughness = g.Call<ShaderFloat>("tidalIntegratedFoamWetRoughness", Source,
                ShaderValue.From(micro.Surface.Roughness), ShaderValue.From(opacity)) };
        var sunlight = b.Shadow("tidalSunDepth", shadow);
        var radiance = g.Add(MaterialLighting.Direct(g, foam, sunlight),
            MaterialEnvironment.Radiance(b, foam, environment, intensity: 1, name: "tidalEnvironment"));
        return b.BuildPremultipliedSurface("tidalIntegratedShoreFoamSurface", foam with { LightingRadiance = radiance });
    }

    private static (ShaderMaterialSurface Surface,ShaderExpr<ShaderFloat> Coverage) FoamMicroSurface(ShaderGraphBuilder g, ShaderMaterialSurface surface,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat2> metres, ShaderExpr<ShaderFloat2> foamData,ShaderExpr<ShaderFloat> rawCoverage,ShaderExpr<ShaderFloat> confidence)
    {
        // A 48 cells/metre pore layer (2.1cm cells) joins a rotated
        // 173 cells/metre layer (5.8mm cells). Both use advected chart metres,
        // with bounded irregular sites/warp; no clock-switched random seeds.
        // Each band's target p satisfies 1-(1-p)^2=C for the filtered union.
        g.EnsureNative(new("shoreFoamMicroWeight",ShaderValueType.Float,ShaderSemantic.None,
            [new("data",ShaderValueType.Float2),new("coverage",ShaderValueType.Float),new("mode",ShaderValueType.Float)],
            "mode<0.5?(data.y>0.32?1.0:0.0):smoothstep(0.10,0.18,coverage)",[ShaderStage.Fragment],["float32"]));
        var weight = g.Call<ShaderFloat>("shoreFoamMicroWeight",Source,ShaderValue.From(foamData),ShaderValue.From(rawCoverage),ShaderValue.From(g.Constant(0f)));
        // Very sparse phases use their mean. In the resolved range C>=.10,
        // calibrated hole radii fit the same 3x3 neighborhood; this avoids a
        // large low-coverage hole reaching beyond the sampled sites.
        var phaseResolution=g.Call<ShaderFloat>("shoreFoamMicroWeight",Source,ShaderValue.From(foamData),ShaderValue.From(rawCoverage),ShaderValue.From(g.Constant(1f)));
        var resolvedConfidence=g.Multiply(confidence,phaseResolution);
        var resolvedWeight=g.Multiply(weight,resolvedConfidence);
        g.EnsureNative(new("shoreFoamBandTarget",ShaderValueType.Float,ShaderSemantic.None,
            [new("coverage",ShaderValueType.Float)],"1.0-sqrt(1.0-saturate(coverage))",[ShaderStage.Fragment],["float32"]));
        var target = g.Call<ShaderFloat>("shoreFoamBandTarget",Source,ShaderValue.From(rawCoverage));
        var broad = FoamCells(g, metres, weight, target, 48f, new(.23f, .71f));
        g.EnsureNative(new("shoreFoamFineChart",ShaderValueType.Float2,ShaderSemantic.None,
            [new("point",ShaderValueType.Float2)],
            "float2(0.921061*point.x-0.389418*point.y,0.389418*point.x+0.921061*point.y)",[ShaderStage.Fragment],["float32"]));
        var fineChart=g.Call<ShaderFloat2>("shoreFoamFineChart",Source,ShaderValue.From(metres));
        var fine = FoamCells(g, fineChart, weight, target, 173f, new(.61f, .19f));
        g.EnsureNative(new("shoreFoamMicroFade", ShaderValueType.Float, ShaderSemantic.None,
            [new("point", ShaderValueType.Float2)],
            "1.0-smoothstep(0.0011,0.0045,max(length(ddx(point)),length(ddy(point))))",
            [ShaderStage.Fragment], ["float32"]));
        var fade = g.Call<ShaderFloat>("shoreFoamMicroFade", Source, ShaderValue.From(metres));
        g.EnsureNative(new("shoreFoamMicroHeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("broad", ShaderValueType.Float), new("fine", ShaderValueType.Float), new("data", ShaderValueType.Float2)],
            "min(0.00060,0.30*max(data.x,0.0))*smoothstep(0.08,0.65,saturate(data.y))*(0.60*broad+0.40*fine)",
            [ShaderStage.Fragment], ["float32"]));
        var height = g.Call<ShaderFloat>("shoreFoamMicroHeight", Source, ShaderValue.From(broad), ShaderValue.From(fine), ShaderValue.From(foamData));
        g.EnsureNative(new("shoreFoamMicroCross", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("height", ShaderValueType.Float)],
            "cross(ddy(point)+normalize(normal)*clamp(ddy(height),-0.35*length(ddy(point)),0.35*length(ddy(point))),ddx(point)+normalize(normal)*clamp(ddx(height),-0.35*length(ddx(point)),0.35*length(ddx(point))))",
            [ShaderStage.Fragment], ["float32"]));
        var baseCross = g.Call<ShaderFloat3>("shoreFoamMicroCross", Source, ShaderValue.From(point),
            ShaderValue.From(surface.Normal), ShaderValue.From(g.Constant(0f)));
        var microCross = g.Call<ShaderFloat3>("shoreFoamMicroCross", Source, ShaderValue.From(point),
            ShaderValue.From(surface.Normal), ShaderValue.From(height));
        g.EnsureNative(new("shoreFoamMicroNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("original", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("perturbed", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                new("fade", ShaderValueType.Float), new("weight", ShaderValueType.Float)],
            "normalize(normal+weight*fade*((dot(perturbed,normal)<0.0?-perturbed:perturbed)/max(length(perturbed),0.00000001)-(dot(original,normal)<0.0?-original:original)/max(length(original),0.00000001)))",
            [ShaderStage.Fragment], ["float32"]));
        var normal = g.Call<ShaderFloat3>("shoreFoamMicroNormal", Source, ShaderValue.From(surface.Normal),
            ShaderValue.From(baseCross), ShaderValue.From(microCross), ShaderValue.From(fade), ShaderValue.From(resolvedWeight));
        // Foam albedo is independent of the arbitrary cap seed. Scattering
        // contrast comes from the common optical mass and real normal relief,
        // rather than a second painted brightness pattern.
        g.EnsureNative(new("shoreFoamMicroRoughness", ShaderValueType.Float, ShaderSemantic.None,
            [new("roughness", ShaderValueType.Float), new("broad", ShaderValueType.Float), new("fine", ShaderValueType.Float),
                new("fade", ShaderValueType.Float), new("weight", ShaderValueType.Float)],
            "clamp(roughness+weight*fade*(0.085*(1.0-saturate(fine))-0.035*saturate(broad)),0.045,1.0)",
            [ShaderStage.Fragment], ["float32"]));
        var roughness = g.Call<ShaderFloat>("shoreFoamMicroRoughness", Source, ShaderValue.From(surface.Roughness),
            ShaderValue.From(broad), ShaderValue.From(fine), ShaderValue.From(fade), ShaderValue.From(resolvedWeight));
        var coverage = g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),broad),g.Subtract(g.Constant(1f),fine)));
        return (surface with { Roughness = roughness, Normal = normal },g.Lerp(rawCoverage,coverage,resolvedConfidence));
    }

    private static ShaderExpr<ShaderFloat> FoamCells(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> metres,
        ShaderExpr<ShaderFloat> foam,ShaderExpr<ShaderFloat> target, float frequency, Vector2 shift)
    {
        var original = g.Add(g.Scale(metres, g.Constant(frequency)), g.Constant(shift));
        g.EnsureNative(new("shoreFoamCellWarp",ShaderValueType.Float2,ShaderSemantic.None,
            [new("point",ShaderValueType.Float2)],
            "point+0.12*sin(float2(dot(point,float2(0.73,1.13)),dot(point,float2(-1.17,0.61))))",
            [ShaderStage.Fragment],["float32"]));
        var q=g.Call<ShaderFloat2>("shoreFoamCellWarp",Source,ShaderValue.From(original));
        g.EnsureNative(new("shoreFoamSiteCell", ShaderValueType.Float2, ShaderSemantic.None,
            [new("point", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            "floor(point)+offset", [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("shoreFoamSiteHash", ShaderValueType.Float2, ShaderSemantic.None,
            [new("cell", ShaderValueType.Float2),new("foam",ShaderValueType.Float)],
            "foam>0.5?frac(sin(float2(dot(cell,float2(127.1,311.7)),dot(cell,float2(269.5,183.3))))*43758.5453):float2(0.0)",
            [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("shoreFoamCellDistance", ShaderValueType.Float, ShaderSemantic.None,
            [new("point", ShaderValueType.Float2), new("cell", ShaderValueType.Float2), new("seed", ShaderValueType.Float2)],
            "dot(point-cell-0.5-(seed-0.5)*0.84,point-cell-0.5-(seed-0.5)*0.84)/((0.65+0.70*frac(seed.x*7.31+seed.y*3.71))*(0.65+0.70*frac(seed.x*7.31+seed.y*3.71)))",
            [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("shoreFoamNearestPair",ShaderValueType.Float2,ShaderSemantic.None,
            [new("nearest",ShaderValueType.Float2),new("d2",ShaderValueType.Float)],
            "float2(min(nearest.x,d2),min(nearest.y,max(nearest.x,d2)))",[ShaderStage.Fragment],["float32"]));
        var nearest = g.Constant(new Vector2(16f));
        for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
        {
            var cell = g.Call<ShaderFloat2>("shoreFoamSiteCell", Source, ShaderValue.From(q),
                ShaderValue.From(g.Constant(new Vector2(x, y))));
            var seed = g.Call<ShaderFloat2>("shoreFoamSiteHash", Source, ShaderValue.From(cell),ShaderValue.From(foam));
            var distance = g.Call<ShaderFloat>("shoreFoamCellDistance", Source,
                ShaderValue.From(q), ShaderValue.From(cell), ShaderValue.From(seed));
            nearest=g.Call<ShaderFloat2>("shoreFoamNearestPair",Source,ShaderValue.From(nearest),ShaderValue.From(distance));
        }
        g.EnsureNative(new("shoreFoamCellGap",ShaderValueType.Float,ShaderSemantic.None,
            [new("nearest",ShaderValueType.Float2)],"sqrt(max(nearest.x,0.0))",[ShaderStage.Fragment],["float32"]));
        var gap=g.Call<ShaderFloat>("shoreFoamCellGap",Source,ShaderValue.From(nearest));
        // Approximate 1-p quantiles of variable-radius round-hole distance on
        // a finite 400x400 float32 chart spanning 32x32 cells with this warp,
        // jitter and hash. White lies outside the holes. This CDF calibration
        // is not exact physical conservation; unresolved coverage is exact p.
        float[] probabilities=[0,.05f,.10f,.20f,.35f,.50f,.65f,.80f,.90f,.95f,1];
        float[] widths=[1.2372308f,.7378142f,.6651461f,.5769941f,.4859296f,.4093085f,.3340192f,.2489484f,.1752277f,.1236245f,.0015223131f];
        string width=widths[^1].ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        for(int i=probabilities.Length-2;i>=0;i--)
        {
            string a=probabilities[i].ToString("R",System.Globalization.CultureInfo.InvariantCulture),
                b=probabilities[i+1].ToString("R",System.Globalization.CultureInfo.InvariantCulture),
                lo=widths[i].ToString("R",System.Globalization.CultureInfo.InvariantCulture),
                hi=widths[i+1].ToString("R",System.Globalization.CultureInfo.InvariantCulture);
            width="(target<"+b+"?lerp("+lo+","+hi+",saturate((target-"+a+")/("+b+"-"+a+"))):"+width+")";
        }
        g.EnsureNative(new("shoreFoamWallWidth",ShaderValueType.Float,ShaderSemantic.None,
            [new("target",ShaderValueType.Float)],width,[ShaderStage.Fragment],["float32"]));
        var wallWidth=g.Call<ShaderFloat>("shoreFoamWallWidth",Source,ShaderValue.From(target));
        string aa="max(0.0001,0.5*(abs(ddx(gap))+abs(ddy(gap))))";
        g.EnsureNative(new("shoreFoamBandCoverage",ShaderValueType.Float,ShaderSemantic.None,
            [new("gap",ShaderValueType.Float),new("width",ShaderValueType.Float),new("target",ShaderValueType.Float),
                new("point",ShaderValueType.Float2),new("foam",ShaderValueType.Float)],
            "target<=0.0?0.0:(target>=1.0?1.0:(foam>0.5?lerp(smoothstep(width-"+aa+",width+"+aa+",gap),"
            +"target,smoothstep(0.28,0.80,max(length(ddx(point)),length(ddy(point))))):target))",
            [ShaderStage.Fragment],["float32"]));
        return g.Call<ShaderFloat>("shoreFoamBandCoverage",Source,ShaderValue.From(gap),ShaderValue.From(wallWidth),
            ShaderValue.From(target),ShaderValue.From(q),ShaderValue.From(foam));
    }

}
