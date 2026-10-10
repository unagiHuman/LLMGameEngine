using System.Numerics;

namespace Engine.Rendering;

/// <summary>A Fresnel-free GGX/Smith incident-radiance sample; the caller applies material response once.</summary>
public sealed record ShaderGgxReflectionSample(ShaderExpr<ShaderFloat3> Direction, ShaderExpr<ShaderFloat> Weight);

public static partial class ReflectionSignalFilter
{
    public const int MaximumGgxSamples = 16;
    public const float SmoothGgxRoughness = .02f;

    private static void GgxFunction(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<ReflectionSignalFilter.Ggx>", Symbol: name) });

    /// <summary>
    /// Sample isotropic GGX NDF using perceptual alpha=roughness² and an explicit unit-square point.
    /// Weight is G1(V)G1(L)(V.H)/((N.V)(N.H)), from division by the reflected NDF sampling PDF.
    /// Normalize these Fresnel-free weights when filtering incident HDR; this is not the shaded BRDF.
    /// </summary>
    public static ShaderGgxReflectionSample GgxSample(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> normal,
        ShaderExpr<ShaderFloat3> viewDirection, ShaderExpr<ShaderFloat> roughness, Vector2 sample)
    {
        ArgumentNullException.ThrowIfNull(g);
        if (!float.IsFinite(sample.X) || !float.IsFinite(sample.Y) || sample.X < 0 || sample.X >= 1 || sample.Y < 0 || sample.Y >= 1)
            throw new RenderContractException("SCREEN_GGX_SAMPLE");
        ShaderNativeParameter N(string name) => new(name, ShaderValueType.Float3, ShaderSemantic.WorldNormal);
        ShaderNativeParameter D(string name) => new(name, ShaderValueType.Float3, ShaderSemantic.WorldDirection);
        GgxFunction(g, "ggxFilterAlpha", ShaderValueType.Float, ShaderSemantic.None, [Scalar("r")],
            "(" + Finite("r") + "&&r>=0&&r<=1?max(r*r,0.0004):" + Invalid + ")");
        GgxFunction(g, "ggxFilterNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal, [N("n")],
            "(" + Finite("n") + "&&dot(n,n)>=0.99&&dot(n,n)<=1.01?normalize(n):float3(" + Invalid + "))");
        GgxFunction(g, "ggxFilterView", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [D("v")],
            "(" + Finite("v") + "&&dot(v,v)>=0.99&&dot(v,v)<=1.01?normalize(v):float3(" + Invalid + "))");
        GgxFunction(g, "ggxFilterTangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [N("n")],
            "normalize(cross(abs(n.z)<0.999?float3(0,0,1):float3(0,1,0),n))");
        GgxFunction(g, "ggxFilterLocalHalf", ShaderValueType.Float3, ShaderSemantic.None,
            [Scalar("a"), new("xi", ShaderValueType.Float3)],
            "float3(xi.y*sqrt(max(0,1-(1-xi.x)/(1+(a*a-1)*xi.x))),xi.z*sqrt(max(0,1-(1-xi.x)/(1+(a*a-1)*xi.x))),sqrt((1-xi.x)/(1+(a*a-1)*xi.x)))");
        GgxFunction(g, "ggxFilterHalf", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [N("n"), D("t"), new("h", ShaderValueType.Float3)], "normalize(t*h.x+cross(n,t)*h.y+n*h.z)");
        GgxFunction(g, "ggxFilterRay", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [D("v"), D("h")], "2*dot(v,h)*h-v");
        GgxFunction(g, "ggxFilterCosine", ShaderValueType.Float, ShaderSemantic.None, [N("n"), D("d")], "dot(n,d)");
        GgxFunction(g, "ggxFilterHalfCosine", ShaderValueType.Float, ShaderSemantic.None, [D("v"), D("h")], "dot(v,h)");
        GgxFunction(g, "ggxFilterSmith", ShaderValueType.Float, ShaderSemantic.None, [Scalar("c"), Scalar("a")],
            "(c>0?2*c/max(c+sqrt(a*a+(1-a*a)*c*c),0.00000001):0)");
        GgxFunction(g, "ggxFilterKernelWeight", ShaderValueType.Float, ShaderSemantic.None,
            [Scalar("nv"), Scalar("nl"), Scalar("vh"), Scalar("nh"), Scalar("gv"), Scalar("gl")],
            "(nv>0.00001&&nl>0&&vh>0&&nh>0?gv*gl*vh/max(nv*nh,0.00000001):0)");
        ShaderExpr<ShaderFloat> CallF(string name, params ShaderValue[] args) => g.Call<ShaderFloat>(name, null, args);
        var a = g.Divide(CallF("ggxFilterAlpha", ShaderValue.From(roughness)), g.Constant(1f));
        var n = g.Divide(g.Call<ShaderFloat3>("ggxFilterNormal", null, ShaderValue.From(normal)), g.Constant(Vector3.One));
        var v = g.Divide(g.Call<ShaderFloat3>("ggxFilterView", null, ShaderValue.From(viewDirection)), g.Constant(Vector3.One));
        var tangent = g.Call<ShaderFloat3>("ggxFilterTangent", null, ShaderValue.From(n));
        float phi = 2 * MathF.PI * sample.Y;
        var local = g.Call<ShaderFloat3>("ggxFilterLocalHalf", null, ShaderValue.From(a),
            ShaderValue.From(g.Constant(new Vector3(sample.X, MathF.Cos(phi), MathF.Sin(phi)))));
        var half = g.Call<ShaderFloat3>("ggxFilterHalf", null, ShaderValue.From(n), ShaderValue.From(tangent), ShaderValue.From(local));
        var ray = g.Call<ShaderFloat3>("ggxFilterRay", null, ShaderValue.From(v), ShaderValue.From(half));
        var nv = CallF("ggxFilterCosine", ShaderValue.From(n), ShaderValue.From(v));
        var nl = CallF("ggxFilterCosine", ShaderValue.From(n), ShaderValue.From(ray));
        var nh = CallF("ggxFilterCosine", ShaderValue.From(n), ShaderValue.From(half));
        var vh = CallF("ggxFilterHalfCosine", ShaderValue.From(v), ShaderValue.From(half));
        var weight = CallF("ggxFilterKernelWeight", ShaderValue.From(nv), ShaderValue.From(nl), ShaderValue.From(vh), ShaderValue.From(nh),
            ShaderValue.From(CallF("ggxFilterSmith", ShaderValue.From(nv), ShaderValue.From(a))),
            ShaderValue.From(CallF("ggxFilterSmith", ShaderValue.From(nl), ShaderValue.From(a))));
        return new(ray, weight);
    }

    /// <summary>
    /// Bounded local planar GGX gather around the existing SSR hit. No additional visibility rays are traced.
    /// Same-source identity, normal and reconstructed-position gates reject discontinuities; rejected and
    /// offscreen directions reduce confidence for an explicitly composed Probe fallback. Current misses stay zero.
    /// Bind nearest, same-view/same-extent resources. Guide is (deviceDepth, worldNormal.xyz).
    /// </summary>
    public static ShaderExpr<ShaderFloat4> Ggx(ShaderGraphBuilder g, ShaderSampled2D signal, ShaderSampled2D sceneColor,
        ShaderSampled2D roughness, ShaderSampled2D guide, ShaderSampled2D identity, ShaderSampled2D hits,
        ShaderExpr<ShaderFloat> sourceDistanceTolerance, ShaderExpr<ShaderFloat> sourceNormalCosine,
        ShaderExpr<ShaderFloat> maxRadiusPixels, int samples = 8)
    {
        ArgumentNullException.ThrowIfNull(g);
        if (samples is not (8 or 16)) throw new RenderContractException("SCREEN_GGX_SAMPLES");
        void Resource(ShaderSampled2D r, string kind, ShaderSemantic space)
        { if (r is null || r.Kind != kind || r.Semantic != space) throw new RenderContractException("SCREEN_GGX_RESOURCE"); }
        Resource(signal, "colorBuffer", ShaderSemantic.LinearColor); Resource(sceneColor, "colorBuffer", ShaderSemantic.LinearColor);
        Resource(guide, "storageBuffer", ShaderSemantic.None); Resource(identity, "storageBuffer", ShaderSemantic.None); Resource(hits, "storageBuffer", ShaderSemantic.None);
        if (roughness is null || roughness.Kind is not (RenderSurfaceSampling.RoughnessKind or RenderSurfaceSampling.RoughnessBufferKind))
            throw new RenderContractException("SCREEN_GGX_RESOURCE");
        ShaderNativeParameter P(string name) => new(name, ShaderValueType.Float3, ShaderSemantic.WorldPosition);
        ShaderNativeParameter D(string name) => new(name, ShaderValueType.Float3, ShaderSemantic.WorldDirection);
        ShaderNativeParameter N(string name) => new(name, ShaderValueType.Float3, ShaderSemantic.WorldNormal);
        void F(string name, ShaderValueType type, ShaderSemantic space, ShaderNativeParameter[] ps, string expression)
            => GgxFunction(g, name, type, space, ps, expression);
        F("ggxGatherSettings", ShaderValueType.Float3, ShaderSemantic.None,
            [Scalar("distance"), Scalar("normal"), Scalar("radius")],
            "(" + Finite("distance") + "&&" + Finite("normal") + "&&" + Finite("radius")
            + "&&distance>0&&normal>=0&&normal<=1&&radius>0&&radius<=256?float3(distance,normal,radius):float3(" + Invalid + "))");
        F("ggxGatherGuide", ShaderValueType.Float4, ShaderSemantic.None, [Record("v")],
            "(" + Finite("v") + "&&(" + Guide("v") + "||(v.x==1&&all(v.yzw==0)))?v:float4(" + Invalid + "))");
        F("ggxGatherIdentity", ShaderValueType.Float4, ShaderSemantic.None, [Record("v")],
            "(" + Finite("v") + "&&(" + Identity("v") + "||all(v==0))?v:float4(" + Invalid + "))");
        F("ggxGatherDepth", ShaderValueType.Float, ShaderSemantic.None, [Record("v")], "v.x");
        F("ggxGatherNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal, [Record("v")],
            "(dot(v.yzw,v.yzw)>0?normalize(v.yzw):float3(0,0,1))");
        F("ggxGatherView", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [D("incident")],
            "(dot(incident,incident)>0?-incident:float3(0,0,1))");
        F("ggxGatherDistance", ShaderValueType.Float, ShaderSemantic.None, [P("origin"), P("hit"), N("n"), D("ray")],
            "(abs(dot(ray,n))>0.0001?max(0,dot(hit-origin,n)/dot(ray,n)):0)");
        F("ggxGatherPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition, [P("origin"), D("ray"), Scalar("distance")], "origin+ray*distance");
        F("ggxGatherCanRead", ShaderValueType.Bool, ShaderSemantic.None,
            [new("projected", ShaderValueType.Bool), new("hit", ShaderValueType.Bool), Scalar("rough"), Scalar("weight"), Scalar("distance"),
             new("uv", ShaderValueType.Float2), new("center", ShaderValueType.Float2), new("texel", ShaderValueType.Float2), new("settings", ShaderValueType.Float3)],
            "projected&&hit&&rough>0.02&&weight>0&&distance>0&&all(uv>=0)&&all(uv<=1)&&length((uv-center)/texel)<=settings.z");
        F("ggxGatherAccept", ShaderValueType.Bool, ShaderSemantic.None,
            [new("read", ShaderValueType.Bool), Record("centerGuide"), Record("tapGuide"), Record("centerId"), Record("tapId"),
             P("expected"), P("actual"), new("valid", ShaderValueType.Bool), new("settings", ShaderValueType.Float3)],
            "read&&valid&&" + Guide("centerGuide") + "&&" + Guide("tapGuide") + "&&" + Identity("centerId") + "&&" + Identity("tapId")
            + "&&all(centerId.xy==tapId.xy)&&dot(centerGuide.yzw,tapGuide.yzw)/max(sqrt(dot(centerGuide.yzw,centerGuide.yzw)*dot(tapGuide.yzw,tapGuide.yzw)),0.00000001)>=settings.y"
            + "&&length(expected-actual)<=settings.x");
        F("ggxGatherContribution", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [Record("value", ShaderSemantic.LinearColor), Scalar("weight"), new("accepted", ShaderValueType.Bool)],
            "(" + Finite("value") + "&&" + Finite("weight") + "?float4(accepted?value.rgb*weight:float3(0),accepted?weight:0):float4(" + Invalid + "))");
        F("ggxGatherResult", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [Record("raw", ShaderSemantic.LinearColor), Record("sum", ShaderSemantic.LinearColor), Scalar("total"), Scalar("rough"),
             Record("receiver"), Record("receiverId"), new("hit", ShaderValueType.Bool)],
            "(" + Finite("raw") + "&&" + Finite("sum") + "&&" + Finite("total") + "&&raw.w>=0&&raw.w<=1?"
            + "(" + Guide("receiver") + "&&" + Identity("receiverId") + "&&hit&&raw.w>0?"
            + "(rough<=0.02?raw:(sum.w>0&&total>0?float4(sum.rgb/max(sum.w,0.00000001),raw.w*saturate(sum.w/max(total,0.00000001))):float4(0))):float4(0)):float4(" + Invalid + "))");
        var zero = g.Constant(0f); var uv = RenderViewShader.TexelUv(g, g.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
        var settings = g.Divide(g.Call<ShaderFloat3>("ggxGatherSettings", null, ShaderValue.From(sourceDistanceTolerance),
            ShaderValue.From(sourceNormalCosine), ShaderValue.From(maxRadiusPixels)), g.Constant(Vector3.One));
        ShaderExpr<ShaderFloat4> Checked(ShaderSampled2D r, ShaderExpr<ShaderFloat2> at, string function)
            => g.Divide(g.Call<ShaderFloat4>(function, null, ShaderValue.From(g.Sample(r, at, zero))), g.Constant(Vector4.One));
        ShaderExpr<ShaderFloat> Depth(ShaderExpr<ShaderFloat4> v) => g.Call<ShaderFloat>("ggxGatherDepth", null, ShaderValue.From(v));
        ShaderExpr<ShaderFloat3> Normal(ShaderExpr<ShaderFloat4> v) => g.Call<ShaderFloat3>("ggxGatherNormal", null, ShaderValue.From(v));
        var raw = g.Sample(signal, uv, zero); var center = Checked(guide, uv, "ggxGatherGuide"); var receiverId = Checked(identity, uv, "ggxGatherIdentity");
        var receiver = RenderViewShader.Reconstruct(g, uv, Depth(center));
        var hit = ScreenReflectionHitRecord.Read(g, hits, uv); var hitUv = RenderViewShader.TexelUv(g, hit.HitUv);
        var hitGuide = Checked(guide, hitUv, "ggxGatherGuide"); var hitId = Checked(identity, hitUv, "ggxGatherIdentity");
        var hitSurface = RenderViewShader.Reconstruct(g, hitUv, Depth(hitGuide));
        var rough = g.SampleRoughness(roughness, uv);
        var view = g.Call<ShaderFloat3>("ggxGatherView", null, ShaderValue.From(RenderViewShader.IncidentDirection(g, receiver.WorldPosition)));
        var sum = g.Constant(Vector4.Zero, ShaderSemantic.LinearColor); var total = zero;
        for (int i = 0; i < samples; i++)
        {
            // Fixed Hammersley point; no per-frame jitter or hidden stochastic state.
            uint bits = (uint)i; bits = (bits << 16) | (bits >> 16);
            bits = ((bits & 0x55555555) << 1) | ((bits & 0xAAAAAAAA) >> 1);
            bits = ((bits & 0x33333333) << 2) | ((bits & 0xCCCCCCCC) >> 2);
            bits = ((bits & 0x0F0F0F0F) << 4) | ((bits & 0xF0F0F0F0) >> 4);
            bits = ((bits & 0x00FF00FF) << 8) | ((bits & 0xFF00FF00) >> 8);
            var sample = GgxSample(g, Normal(center), view, rough, new((i + .5f) / samples, bits * 2.3283064365386963e-10f));
            total = g.Add(total, sample.Weight);
            var distance = g.Call<ShaderFloat>("ggxGatherDistance", null, ShaderValue.From(receiver.WorldPosition), ShaderValue.From(hitSurface.WorldPosition),
                ShaderValue.From(Normal(hitGuide)), ShaderValue.From(sample.Direction));
            var expected = g.Call<ShaderFloat3>("ggxGatherPosition", null, ShaderValue.From(receiver.WorldPosition), ShaderValue.From(sample.Direction), ShaderValue.From(distance));
            var projected = RenderViewShader.Project(g, expected);
            var read = g.Call<ShaderBool>("ggxGatherCanRead", null, ShaderValue.From(projected.Valid), ShaderValue.From(hit.Hit), ShaderValue.From(rough),
                ShaderValue.From(sample.Weight), ShaderValue.From(distance), ShaderValue.From(projected.Uv), ShaderValue.From(hit.HitUv),
                ShaderValue.From(RenderViewShader.TexelSize(g)), ShaderValue.From(settings));
            // Bounds are tested on the original projection; clamped sampling never turns an offscreen tap into a hit.
            var tapUv = RenderViewShader.TexelUv(g, projected.Uv);
            var tapGuide = Checked(guide, tapUv, "ggxGatherGuide"); var tapId = Checked(identity, tapUv, "ggxGatherIdentity");
            var tapSurface = RenderViewShader.Reconstruct(g, tapUv, Depth(tapGuide));
            var accepted = g.Call<ShaderBool>("ggxGatherAccept", null, ShaderValue.From(read), ShaderValue.From(hitGuide), ShaderValue.From(tapGuide),
                ShaderValue.From(hitId), ShaderValue.From(tapId), ShaderValue.From(expected), ShaderValue.From(tapSurface.WorldPosition),
                ShaderValue.From(tapSurface.Valid), ShaderValue.From(settings));
            var value = g.SampleWhen(sceneColor, tapUv, zero, accepted, g.Constant(Vector4.Zero, ShaderSemantic.LinearColor));
            sum = g.Add(sum, g.Call<ShaderFloat4>("ggxGatherContribution", null, ShaderValue.From(value), ShaderValue.From(sample.Weight), ShaderValue.From(accepted)));
        }
        return g.Call<ShaderFloat4>("ggxGatherResult", null, ShaderValue.From(raw), ShaderValue.From(sum), ShaderValue.From(total), ShaderValue.From(rough),
            ShaderValue.From(center), ShaderValue.From(receiverId), ShaderValue.From(hit.Hit));
    }
}
