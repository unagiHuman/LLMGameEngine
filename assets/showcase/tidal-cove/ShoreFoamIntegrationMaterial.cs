using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>共通密度場・流送 chart・所有 Texture と泡専用拡散照明。既存の premultiplied 層を使用する。</summary>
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
        var surface = b.MaterialSurface();
        var point = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
        var view = g.Input<ShaderFloat3>("worldViewDirection", ShaderSemantic.WorldDirection);
        // Raster triangles conservatively support the current world field. The
        // fragment reads its actual density instead of interpolating a coarse
        // triangle's binary iso decision or a decorative opacity texture.
        var current = b.Buffer("shoreCurrentState", state, TextureFilter.Linear, TextureAddress.Clamp);
        g.EnsureNative(new("shoreFoamWorldPoint", ShaderValueType.Float2, ShaderSemantic.None,
            [new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "point.xz", [ShaderStage.Fragment], ["float32"]));
        var metres = g.Call<ShaderFloat2>("shoreFoamWorldPoint", Source, ShaderValue.From(point));
        g.EnsureNative(new("shoreFoamCurrentUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float2)],
            "(clamp(float2(p.x< -6.0?(p.x+32.0)*(96.0/26.0):(p.x<0.0?96.0+(p.x+6.0)*(320.0/6.0):416.0+p.x*(95.0/32.0)),"
            +"p.y< -2.0?(p.y+6.0)*8.0:(p.y<6.0?32.0+(p.y+2.0)*24.0:224.0+(p.y-6.0)*(31.0/18.0))),float2(0.0,0.001),float2(511.0,254.999))+float2(0.5))/float2(512.0,1024.0)",
            [ShaderStage.Fragment], ["float32"]));
        var fieldUv = g.Call<ShaderFloat2>("shoreFoamCurrentUv", Source, ShaderValue.From(metres));
        var sample = g.Sample(current, fieldUv, g.Constant(0f));
        var world = g.Sample(current, g.Add(fieldUv,g.Constant(new Vector2(0,1f/4))), g.Constant(0f));
        var materialChart0 = g.Sample(current, g.Add(fieldUv,g.Constant(new Vector2(0,2f/4))), g.Constant(0f));
        var materialChart1 = g.Sample(current, g.Add(fieldUv,g.Constant(new Vector2(0,3f/4))), g.Constant(0f));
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
        // bilinear atlas の局所 ddx/ddy は texel の境界で跳ぶ。
        // 世界単位の中央差分で連続化し、適用密度 .32 の矩形切れを抑える。
        ShaderExpr<ShaderFloat4> ProbeSeat(Vector2 offset)
        {
            var uv = g.Call<ShaderFloat2>("shoreFoamCurrentUv",Source,ShaderValue.From(g.Add(metres,g.Constant(offset))));
            return g.Sample(current,g.Add(uv,g.Constant(new Vector2(0,1f/4))),g.Constant(0f));
        }
        g.EnsureNative(new("shoreFoamContinuousSeatGradient",ShaderValueType.Float2,ShaderSemantic.None,
            [new("left",ShaderValueType.Float4),new("right",ShaderValueType.Float4),
             new("down",ShaderValueType.Float4),new("up",ShaderValueType.Float4)],
            "float2((right.x-left.x)/0.125,(up.x-down.x)*12.0)",[ShaderStage.Fragment],["float32"]));
        var seatGradient=g.Call<ShaderFloat2>("shoreFoamContinuousSeatGradient",Source,
            ShaderValue.From(ProbeSeat(new(-.0625f,0))),ShaderValue.From(ProbeSeat(new(.0625f,0))),
            ShaderValue.From(ProbeSeat(new(0,-1f/24))),ShaderValue.From(ProbeSeat(new(0,1f/24))));
        g.EnsureNative(new("shoreFoamPixelApplication",ShaderValueType.Float,ShaderSemantic.None,
            [new("world",ShaderValueType.Float4),new("gradient",ShaderValueType.Float2),new("p",ShaderValueType.Float2)],
            "(1.0-smoothstep(0.45,0.9,length(gradient)))*(1.0-smoothstep(0.08,0.18,world.y))*smoothstep(0.0,0.04,min(min(p.x+32.0,32.0-p.x),min(p.y+6.0,24.0-p.y)))",
            [ShaderStage.Fragment],["float32"]));
        var application = g.Call<ShaderFloat>("shoreFoamPixelApplication", Source, ShaderValue.From(world), ShaderValue.From(seatGradient),ShaderValue.From(metres));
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
        // 年齢はcoverageだけに適用し、色・起伏・照明はtex4のpackingから計算する。
        g.EnsureNative(new("foamAgePacking",ShaderValueType.Float,ShaderSemantic.None,
            [new("state",ShaderValueType.Float4)],
            "min(1.0,0.90/max(state.x,0.000001))*(1.0-0.48*smoothstep(0.30,1.80,state.z/max(state.y,0.00000001)))",
            [ShaderStage.Fragment],["float32"]));
        var agePacking=g.Call<ShaderFloat>("foamAgePacking",Source,ShaderValue.From(sample));
        var coverage0=g.Saturate(Channel(materialChart0,2,rawDensity));
        var coverage1=g.Saturate(Channel(materialChart1,2,rawDensity));
        // Each raft retains its own material phase. Conditional coverage of the
        // second layer gives 1-(1-C0)*(1-C1/(1-C0))=C0+C1 in the mean.
        var conditionalCoverage1=g.Saturate(g.Divide(coverage1,g.Max(g.Subtract(g.Constant(1f),coverage0),g.Constant(.000001f))));
        surface = surface with { BaseColor = g.Constant(new Vector4(.97f,.97f,.97f,1), ShaderSemantic.LinearColor),
            Metallic = g.Constant(0f), Roughness = g.Constant(.76f),
            Emission = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        // Preserve smooth closed-shell normals. A per-fragment face cross exposed
        // the coarse interior triangles as hard facets in the native near capture.
        // Full contact-shear/ground Jacobian transport remains an explicit follow-up.
        var geometryNormal = surface.Normal;
        var foamTexture = b.Texture("foamCoverageTexture", FoamTexture.Value);
        var micro0 = FoamMicroSurface(b,foamTexture,surface,point,chart0,data,coverage0,confidence0);
        var micro1 = FoamMicroSurface(b,foamTexture,surface,point,chart1,data,conditionalCoverage1,confidence1);
        var agedCoverage0=g.Saturate(Channel(materialChart0,2,g.Multiply(rawDensity,agePacking)));
        var agedCoverage1=g.Saturate(Channel(materialChart1,2,g.Multiply(rawDensity,agePacking)));
        var agedConditionalCoverage1=g.Saturate(g.Divide(agedCoverage1,g.Max(g.Subtract(g.Constant(1f),agedCoverage0),g.Constant(.000001f))));
        var agedMicro0=FoamMicroSurface(b,foamTexture,surface,point,chart0,data,agedCoverage0,confidence0,coverage0);
        var agedMicro1=FoamMicroSurface(b,foamTexture,surface,point,chart1,data,agedConditionalCoverage1,confidence1,conditionalCoverage1);
        var mix=g.Saturate(g.Divide(coverage1,g.Max(g.Add(coverage0,coverage1),g.Constant(.000001f))));
        var mixedNormal=g.Lerp(micro0.Surface.Normal,micro1.Surface.Normal,mix);
        // Normalize with existing typed arithmetic: no additional Native or
        // backend special case. Both input normals remain same-facing.
        var unitMixedNormal=g.Scale(mixedNormal,g.Pow(g.Max(g.Dot(mixedNormal,mixedNormal),g.Constant(.00000001f)),g.Constant(-.5f)));
        var micro=(Surface: surface with {BaseColor=g.Lerp(micro0.Surface.BaseColor,micro1.Surface.BaseColor,mix),Normal=unitMixedNormal,Roughness=g.Lerp(micro0.Surface.Roughness,micro1.Surface.Roughness,mix)},
            Coverage:g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),agedMicro0.Coverage),g.Subtract(g.Constant(1f),agedMicro1.Coverage))));
        // Contour reconstruction uses effective coverage after the same
        // shallow/slope applicability that used to affect the extracted iso.
        var gradient = Pair(Gradient(density));
        // 密度／接触の検査は保持。遠景の平均coverageを再びC倍せず、未解像の薄部は光学厚みで残す。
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
            +"*saturate(coverage)*application*(1.0-exp(-max(data.x,0.0)*lerp(2400.0,6000.0,smoothstep(0.008,0.035,max(length(ddx(point.xz)),length(ddy(point.xz)))))))"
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
        // 泡は拡散性の多重散乱体として近似し、鏡面環境反射を加えない。
        // 下の水は coverage で露出する。薄部の roughness 低下は使わない。
        var foam = micro.Surface with { BaseColor = color, Roughness = g.Constant(.86f) };
        var sunlight = b.Shadow("tidalSunDepth", shadow);
        var visibility = g.ShadowVisibility(sunlight, point);
        var sun = lighting.Lights.Single(l => l.Id == shadow.LightId);
        var sunDirection = b.Uniform("foamSunDirection", sun.DirectionToLight, ShaderSemantic.WorldDirection).Expression;
        var sunEnergy = b.Uniform("foamSunIrradiance", sun.LinearColor * sun.Intensity, ShaderSemantic.LinearColor).Expression;
        // 既存の法線半球積分済み Sky irradiance/pi を一度だけ使用する。
        var sky = g.Rgb(g.SampleCube(b.Cube("foamDiffuseSky", environment.DiffuseCube), foam.Normal, g.Constant(0f)));
        g.EnsureNative(new("tidalFoamDiffuseLighting", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("albedo", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
             new("sunDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("sunEnergy", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("sky", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("visibility", ShaderValueType.Float), new("data", ShaderValueType.Float2)],
            // 泡の多重散乱を意図した作者側の無彩色拡散近似。Emissionは0。
            "albedo*(float3(dot(sunEnergy,float3(0.2126,0.7152,0.0722)))"
            +"*(4.5*saturate((dot(normalize(normal),normalize(sunDirection))+0.45)/1.45)*visibility/3.14159265359)"
            +"+float3(dot(sky,float3(0.2126,0.7152,0.0722))))",
            [ShaderStage.Fragment], ["float32"]));
        var radiance = g.Call<ShaderFloat3>("tidalFoamDiffuseLighting", Source,
            ShaderValue.From(g.Rgb(color)), ShaderValue.From(foam.Normal), ShaderValue.From(sunDirection),
            ShaderValue.From(sunEnergy), ShaderValue.From(sky), ShaderValue.From(visibility), ShaderValue.From(data));
        return b.BuildPremultipliedSurface("tidalIntegratedShoreFoamSurface", foam with { LightingRadiance = radiance });
    }

    // 流送済みの二つの chart を共有し、追加の History や flow map は持たない。
    private static (ShaderMaterialSurface Surface,ShaderExpr<ShaderFloat> Coverage) FoamMicroSurface(
        RenderShaderBuilder b, ShaderSampled2D texture, ShaderMaterialSurface surface, ShaderExpr<ShaderFloat3> point,
        ShaderExpr<ShaderFloat2> metres, ShaderExpr<ShaderFloat2> foamData,
        ShaderExpr<ShaderFloat> rawCoverage, ShaderExpr<ShaderFloat> confidence, ShaderExpr<ShaderFloat>? opticalCoverage = null)
    {
        var g = b.Graph;
        g.EnsureNative(new("foamTextureUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p",ShaderValueType.Float2), new("scale",ShaderValueType.Float)],
            "p/scale", [ShaderStage.Fragment], ["float32"]));
        g.EnsureNative(new("foamTextureLod", ShaderValueType.Float, ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2)],
            "clamp(log2(max(0.000001,256.0*max(length(ddx(uv)),length(ddy(uv))))),0.0,8.0)",
            [ShaderStage.Fragment], ["float32"]));
        var uv0 = g.Call<ShaderFloat2>("foamTextureUv", Source, ShaderValue.From(metres), ShaderValue.From(g.Constant(.60f)));
        var uv1 = g.Call<ShaderFloat2>("foamTextureUv", Source, ShaderValue.From(metres), ShaderValue.From(g.Constant(.17f)));
        // Aを低周波と数cmの第3帯域で共有する。全sampleで同じ有効mip制限を使う。
        var uv2 = g.Call<ShaderFloat2>("foamTextureUv", Source, ShaderValue.From(metres), ShaderValue.From(g.Constant(.09f)));
        var uvLow = g.Call<ShaderFloat2>("foamTextureUv", Source, ShaderValue.From(metres), ShaderValue.From(g.Constant(9.6f)));
        var lod2 = g.Call<ShaderFloat>("foamTextureLod", Source, ShaderValue.From(uv2));
        var lodLow = g.Call<ShaderFloat>("foamTextureLod", Source, ShaderValue.From(uvLow));
        var tiny = g.Sample(texture, uv2, lod2);
        var low = g.Sample(texture, uvLow, lodLow);
        var lod0 = g.Call<ShaderFloat>("foamTextureLod", Source, ShaderValue.From(uv0));
        var lod1 = g.Call<ShaderFloat>("foamTextureLod", Source, ShaderValue.From(uv1));
        var broad = g.Sample(texture, uv0, lod0);
        var fine = g.Sample(texture, g.Add(uv1,g.Constant(new Vector2(.371f,.619f))), lod1);
        // 二帯域を別々に閾値化して union する。高さの平均による孔の消失を避ける。
        g.EnsureNative(new("foamTextureBandTarget", ShaderValueType.Float, ShaderSemantic.None,
            [new("coverage",ShaderValueType.Float),new("low",ShaderValueType.Float4)],
            "1.0-sqrt(1.0-saturate(coverage+0.12*(low.a-0.5)*4.0*coverage*(1.0-coverage)))", [ShaderStage.Fragment], ["float32"]));
        var target = g.Call<ShaderFloat>("foamTextureBandTarget",Source,ShaderValue.From(rawCoverage),ShaderValue.From(low));
        // 年齢のpackingは孔の占有率だけに使う。残存部分の厚みは元のpackingを保持する。
        var opticalTarget = opticalCoverage is null ? target
            : g.Call<ShaderFloat>("foamTextureBandTarget",Source,ShaderValue.From(opticalCoverage.Value),ShaderValue.From(low));
        string value = "(channel<0.5?tex.r:tex.b)";
        string aa = "max(0.012,0.5*(abs(ddx("+value+"))+abs(ddy("+value+"))))";
        // 縁の厚み幅.20は画素AAと独立。閾値直上はalpha約.15、芯は1。
        string delta = "("+value+"-(1.0-target))";
        string localBody = "smoothstep(1.0-target-"+aa+",1.0-target+"+aa+","+value+")"
            +"*(0.15+0.85*smoothstep(0.0,0.20,("+value+"-(1.0-opticalTarget))))";
        // rank高さを0..1で積分した近似。薄膜の平均も含め、遠景で二値に戻さない。
        // 元の厚み関数を、新しいcoverageの占有区間だけ積分する。
        g.EnsureNative(new("foamIntegratedThickness",ShaderValueType.Float,ShaderSemantic.None,
            [new("x",ShaderValueType.Float)],
            "0.15*x+0.85*(x>=0.20?x-0.10:x*x*x/(0.20*0.20)-0.5*x*x*x*x/(0.20*0.20*0.20))",
            [ShaderStage.Fragment],["float32"]));
        var meanBody=g.Subtract(g.Call<ShaderFloat>("foamIntegratedThickness",Source,ShaderValue.From(opticalTarget)),
            g.Call<ShaderFloat>("foamIntegratedThickness",Source,ShaderValue.From(g.Max(g.Subtract(opticalTarget,target),g.Constant(0f)))));
        string film = "0.025*smoothstep(-0.12,-0.02,"+delta+")*(1.0-smoothstep(-0.02,0.02,"+delta+"))";
        g.EnsureNative(new("foamTextureBandCoverage", ShaderValueType.Float, ShaderSemantic.None,
            [new("tex",ShaderValueType.Float4),new("target",ShaderValueType.Float),new("opticalTarget",ShaderValueType.Float),new("meanBody",ShaderValueType.Float),new("confidence",ShaderValueType.Float),
             new("lod",ShaderValueType.Float),new("channel",ShaderValueType.Float)],
            "target<=0.0?0.0:(target>=1.0?1.0:lerp(meanBody+0.0015*(1.0-target),"
            +"saturate("+localBody+"+"+film+"),confidence*(1.0-smoothstep(1.5,4.0,lod))))",
            [ShaderStage.Fragment], ["float32"]));
        var c0 = g.Call<ShaderFloat>("foamTextureBandCoverage",Source,ShaderValue.From(broad),ShaderValue.From(target),ShaderValue.From(opticalTarget),ShaderValue.From(meanBody),
            ShaderValue.From(confidence),ShaderValue.From(lod0),ShaderValue.From(g.Constant(0f)));
        var c1 = g.Call<ShaderFloat>("foamTextureBandCoverage",Source,ShaderValue.From(fine),ShaderValue.From(target),ShaderValue.From(opticalTarget),ShaderValue.From(meanBody),
            ShaderValue.From(confidence),ShaderValue.From(lod1),ShaderValue.From(g.Constant(1f)));
        var baseCoverage = g.Subtract(g.Constant(1f),g.Multiply(g.Subtract(g.Constant(1f),c0),g.Subtract(g.Constant(1f),c1)));
        g.EnsureNative(new("foamTextureThirdBand",ShaderValueType.Float,ShaderSemantic.None,
            [new("coverage",ShaderValueType.Float),new("raw",ShaderValueType.Float),new("tiny",ShaderValueType.Float4),
             new("lod",ShaderValueType.Float),new("confidence",ShaderValueType.Float),
             new("fine",ShaderValueType.Float4),new("fineLod",ShaderValueType.Float)],
            "saturate(coverage*(1.0-0.065*raw)"
            +"+confidence*(1.0-smoothstep(1.5,4.0,fineLod))*raw*coverage"
            +"*(0.065-0.26*(1.0-smoothstep(0.10,0.40,fine.a)))"
            +"+confidence*(1.0-smoothstep(0.5,3.0,lod))"
            +"*(0.07*(1.0-coverage)*smoothstep(0.66,0.90,tiny.a)"
            +"-0.16*coverage*(1.0-smoothstep(0.18,0.42,tiny.a))))",[ShaderStage.Fragment],["float32"]));
        var coverage=g.Call<ShaderFloat>("foamTextureThirdBand",Source,ShaderValue.From(baseCoverage),ShaderValue.From(rawCoverage),
            ShaderValue.From(tiny),ShaderValue.From(lod2),ShaderValue.From(confidence),ShaderValue.From(fine),ShaderValue.From(lod1));
        // 閾値の丸い肩を2.8mmの高さとみなす。陰影だけでGeometryは動かさない。
        ShaderExpr<ShaderFloat> Rounded(ShaderExpr<ShaderFloat4> tex,int component)
        {
            var value=g.Call<ShaderFloat>("shoreFoamCurrentDensity",Source,ShaderValue.From(tex),ShaderValue.From(g.Constant(1f)),ShaderValue.From(g.Constant((float)component)));
            var t=g.Saturate(g.Scale(g.Add(g.Subtract(value,g.Constant(.76f)),target),g.Constant(1f/.48f)));
            return g.Multiply(g.Multiply(t,t),g.Subtract(g.Constant(3f),g.Scale(t,g.Constant(2f))));
        }
        var relief=g.Add(g.Scale(Rounded(broad,0),g.Constant(.0024f)),g.Scale(Rounded(fine,2),g.Constant(.0008f)));
        g.EnsureNative(new("foamTextureAlbedo", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("coverage",ShaderValueType.Float),
             new("lod",ShaderValueType.Float),new("data",ShaderValueType.Float2),new("confidence",ShaderValueType.Float),
             new("broad",ShaderValueType.Float4),new("tiny",ShaderValueType.Float4),new("tinyLod",ShaderValueType.Float),
             new("fine",ShaderValueType.Float4),new("fineLod",ShaderValueType.Float)],
            "float4(color.rgb*(1.0+confidence*(1.0-smoothstep(1.5,4.0,lod))"
            +"*(-0.10*(1.0-smoothstep(0.2,0.85,coverage))"
            +"-0.045*(1.0-smoothstep(0.00015,0.004,data.x))*(1.0-coverage)"
            +"+0.08*(broad.g-0.5)-0.12*(1.0-smoothstep(0.18,0.65,broad.r))"
            +"-0.25*4.0*coverage*(1.0-coverage)*smoothstep(0.001,0.012,data.x))"
            +"+confidence*(1.0-smoothstep(1.5,4.0,fineLod))*(-0.08*(1.0-smoothstep(0.10,0.40,fine.a))+0.020*4.0*fine.a*(1.0-fine.a))"
            +"+confidence*(1.0-smoothstep(0.5,3.0,tinyLod))"
            +"*(-0.055*(1.0-smoothstep(0.18,0.42,tiny.a))+0.018*4.0*tiny.a*(1.0-tiny.a))),color.a)",
            [ShaderStage.Fragment], ["float32"]));
        var albedo = g.Call<ShaderFloat4>("foamTextureAlbedo", Source, ShaderValue.From(surface.BaseColor),
            ShaderValue.From(baseCoverage), ShaderValue.From(lod0),ShaderValue.From(foamData),ShaderValue.From(confidence),ShaderValue.From(broad),ShaderValue.From(tiny),ShaderValue.From(lod2),ShaderValue.From(fine),ShaderValue.From(lod1));
        string det="(ddx(point).x*ddy(point).z-ddx(point).z*ddy(point).x)";
        string den="("+det+">=0.0?max("+det+",0.000000000001):min("+det+",-0.000000000001))";
        g.EnsureNative(new("foamTextureNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("point",ShaderValueType.Float3,ShaderSemantic.WorldPosition),
             new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("height",ShaderValueType.Float),
             new("confidence",ShaderValueType.Float),new("lod",ShaderValueType.Float)],
            "normalize(normal-confidence*(1.0-smoothstep(1.5,4.0,lod))*float3("
            +"clamp((ddx(height)*ddy(point).z-ddy(height)*ddx(point).z)/"+den+",-0.35,0.35),0.0,"
            +"clamp((ddx(point).x*ddy(height)-ddy(point).x*ddx(height))/"+den+",-0.35,0.35)))",
            [ShaderStage.Fragment], ["float32"]));
        var normal = g.Call<ShaderFloat3>("foamTextureNormal", Source, ShaderValue.From(point), ShaderValue.From(surface.Normal),
            ShaderValue.From(relief),ShaderValue.From(confidence),ShaderValue.From(lod0));
        return (surface with { BaseColor=albedo,Normal=normal },coverage);
    }

    internal static Texture2DAsset SharedFoamTexture => FoamTexture.Value;
    private static readonly Lazy<Texture2DAsset> FoamTexture = new(BakeFoamTexture);
    private static Texture2DAsset BakeFoamTexture()
    {
        const int size=256;
        // 固定整数 hash と周期格子。Random、外部画像、時刻に依存しない。
        static uint Hash(int x,int y,uint seed)
        {
            unchecked { uint h=(uint)x*0x8da6b343u^(uint)y*0xd8163841u^seed;
                h^=h>>16;h*=0x7feb352du;h^=h>>15;h*=0x846ca68bu;return h^(h>>16); }
        }
        static int Wrap(int x,int n)=>(x%n+n)%n;
        static float Unit(uint h)=>(h>>8)*(1f/16777216f);
        static float Noise(float u,float v,int n,uint seed)
        {
            float px=u*n,py=v*n;int x=(int)MathF.Floor(px),y=(int)MathF.Floor(py);
            float a=px-x,b=py-y;a=a*a*(3-2*a);b=b*b*(3-2*b);
            float H(int dx,int dy)=>Unit(Hash(Wrap(x+dx,n),Wrap(y+dy,n),seed));
            float lo=H(0,0)+(H(1,0)-H(0,0))*a,hi=H(0,1)+(H(1,1)-H(0,1))*a;
            return lo+(hi-lo)*b;
        }
        static float Worley(float u,float v,int n,uint seed)
        {
            float px=u*n,py=v*n;int x=(int)MathF.Floor(px),y=(int)MathF.Floor(py);float best=4;
            for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++)
            {
                uint h=Hash(Wrap(x+i,n),Wrap(y+j,n),seed);
                float dx=px-(x+i+.15f+.7f*Unit(h)),dy=py-(y+j+.15f+.7f*Unit(Hash(Wrap(x+i,n),Wrap(y+j,n),seed^0x9e3779b9u)));
                best=MathF.Min(best,dx*dx+dy*dy);
            }
            return MathF.Min(1,MathF.Sqrt(best));
        }
        static float Height(float u,float v,uint seed)
        {
            float wu=u+.065f*(Noise(u,v,4,seed+1)-.5f)+.025f*(Noise(u,v,8,seed+2)-.5f);
            float wv=v+.065f*(Noise(u,v,4,seed+3)-.5f)+.025f*(Noise(u,v,8,seed+4)-.5f);
            return .48f*Worley(wu,wv,17,seed)+.22f*Worley(wu,wv,37,seed+5)
                +.10f*Worley(wu,wv,71,seed+6)+.14f*Noise(wu,wv,3,seed+7)+.06f*Noise(wu,wv,12,seed+8);
        }
        var r=new float[size*size];var variant=new float[r.Length];var small=new float[r.Length];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
        {int at=y*size+x;float u=(x+.5f)/size,v=(y+.5f)/size;r[at]=Height(u,v,719u);variant[at]=Height(u,v,1907u);small[at]=Worley(u+.05f*Noise(u,v,3,411u),v,3,917u);}
        // R/B の分布を rank 化し、同じ C で大小の孔・塊を連続的に閾値化する。
        static byte[] Rank(float[] values)
        {
            var order=Enumerable.Range(0,values.Length).OrderBy(i=>values[i]).ThenBy(i=>i).ToArray();var result=new byte[values.Length];
            for(int i=0;i<order.Length;i++)result[order[i]]=(byte)((long)i*255/(order.Length-1));return result;
        }
        var red=Rank(r);var blue=Rank(variant);var alpha=Rank(small);var bytes=new byte[r.Length*4];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
        {
            int at=y*size+x;bytes[at*4]=red[at];bytes[at*4+2]=blue[at];bytes[at*4+3]=alpha[at];
            bytes[at*4+1]=(byte)Math.Clamp((int)(255*(.35f+.65f*Noise((x+.5f)/size,(y+.5f)/size,47,991u))),0,255);
        }
        return new Texture2DAsset(size,size,bytes,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Repeat,generateMips:true);
    }

}
