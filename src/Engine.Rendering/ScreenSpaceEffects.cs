using System.Numerics;

namespace Engine.Rendering;

/// <summary>A bounded, current-frame hemisphere occlusion estimate. Visibility is one for an unoccluded surface.</summary>
public static class ScreenSpaceAmbientOcclusion
{
    public const int MaximumSamples=32;
    /// <summary>World radius and normal bias are explicit. Off-screen and background samples contribute no occlusion.</summary>
    public static ShaderExpr<ShaderFloat> Visibility(ShaderGraphBuilder graph,ShaderSampled2D depth,ShaderSampled2D normal,
        ShaderExpr<ShaderFloat> radius,ShaderExpr<ShaderFloat> bias,int samples=16)
        =>Visibility(graph,depth,normal,radius,bias,samples,conditionalDepthFetch:false);

    /// <summary>Optionally skip irrelevant Depth fetches while retaining every upstream expression, sample and addition.</summary>
    public static ShaderExpr<ShaderFloat> Visibility(ShaderGraphBuilder graph,ShaderSampled2D depth,ShaderSampled2D normal,
        ShaderExpr<ShaderFloat> radius,ShaderExpr<ShaderFloat> bias,int samples,bool conditionalDepthFetch)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if(samples is <8 or >MaximumSamples)throw new RenderContractException("SCREEN_AO_SAMPLES");
        ScreenSpaceShaderFunctions.Register(graph);
        if(conditionalDepthFetch)graph.EnsureNative(new("screenAoReadDepth",ShaderValueType.Bool,ShaderSemantic.None,
            [new("center",ShaderValueType.Bool),new("projected",ShaderValueType.Bool)],"center&&projected",[ShaderStage.Compute],["float32"])
            {Source=new("<ScreenSpaceEffects>",Symbol:"screenAoReadDepth")});
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var center=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,uv),graph.SampleDepth(depth,uv));
        var n=graph.SampleNormal(normal,uv);var sum=graph.Constant(0f);
        for(int i=0;i<samples;i++)
        {
            // A fixed golden-angle hemisphere; no random state or simulation dependency.
            float z=(i+.5f)/samples,angle=i*2.39996323f,r=MathF.Sqrt(1-z*z);
            var kernel=graph.Constant(new Vector3(r*MathF.Cos(angle),r*MathF.Sin(angle),z));
            var direction=graph.Call<ShaderFloat3>("screenHemisphere",null,ShaderValue.From(n),ShaderValue.From(kernel));
            var distance=graph.Multiply(radius,graph.Constant(.25f+.75f*z));
            var probe=ScreenSpaceShaderFunctions.Shift(graph,center.WorldPosition,direction,distance);
            var projected=RenderViewShader.Project(graph,probe);
            var sampledDepth=conditionalDepthFetch?graph.SampleDepthWhen(depth,projected.Uv,
                graph.Call<ShaderBool>("screenAoReadDepth",null,ShaderValue.From(center.Valid),ShaderValue.From(projected.Valid)),graph.Constant(1f))
                :graph.SampleDepth(depth,projected.Uv);
            var neighbor=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,projected.Uv),sampledDepth);
            var contribution=graph.Call<ShaderFloat>("screenAoContribution",null,
                ShaderValue.From(center.Valid),ShaderValue.From(projected.Valid),ShaderValue.From(neighbor.Valid),
                ShaderValue.From(center.WorldPosition),ShaderValue.From(neighbor.WorldPosition),ShaderValue.From(n),
                ShaderValue.From(projected.DeviceDepth),ShaderValue.From(sampledDepth),ShaderValue.From(radius),ShaderValue.From(bias));
            sum=graph.Add(sum,contribution);
        }
        return graph.Call<ShaderFloat>("screenAoVisibility",null,ShaderValue.From(sum),ShaderValue.From(graph.Constant((float)samples)),ShaderValue.From(radius),ShaderValue.From(bias));
    }
    /// <summary>Explicit whole-color multiplication. Authors can instead apply Visibility to only their ambient term.</summary>
    public static ShaderExpr<ShaderFloat4> Apply(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> color,ShaderExpr<ShaderFloat> visibility,ShaderExpr<ShaderFloat> strength)
    {
        ScreenSpaceShaderFunctions.Register(graph);
        return graph.Call<ShaderFloat4>("screenAoApply",null,ShaderValue.From(color),ShaderValue.From(visibility),ShaderValue.From(strength));
    }
}

/// <summary>Independent hit information; a miss has zero radiance/confidence and no implicit environment substitution.</summary>
public sealed record ShaderScreenReflection(ShaderExpr<ShaderFloat3> Radiance,ShaderExpr<ShaderBool> Hit,
    ShaderExpr<ShaderFloat> Confidence,ShaderExpr<ShaderFloat2> HitUv,ShaderExpr<ShaderFloat> HitDistance);

/// <summary>Bounded world-space ray marching against the current visible Depth. No temporal cache or hidden passes.</summary>
public static class ScreenSpaceReflection
{
    public const int MaximumSteps=64;
    public static ShaderScreenReflection Trace(ShaderGraphBuilder graph,ShaderSampled2D color,ShaderSampled2D depth,
        ShaderSampled2D normal,ShaderSampled2D roughness,ShaderExpr<ShaderFloat> maxDistance,
        ShaderExpr<ShaderFloat> thickness,ShaderExpr<ShaderFloat> maxRoughness,int steps=32)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if(steps is <8 or >MaximumSteps)throw new RenderContractException("SCREEN_SSR_STEPS");
        ScreenSpaceShaderFunctions.Register(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var center=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,uv),graph.SampleDepth(depth,uv));
        var n=graph.SampleNormal(normal,uv);var rough=graph.SampleRoughness(roughness,uv);
        var direction=graph.Call<ShaderFloat3>("screenReflectionDirection",null,ShaderValue.From(RenderViewShader.IncidentDirection(graph,center.WorldPosition)),ShaderValue.From(n));
        var offset=graph.Min(graph.Scale(thickness,graph.Constant(.5f)),graph.Scale(maxDistance,graph.Constant(.01f)));
        var origin=graph.Call<ShaderFloat3>("screenNormalOffset",null,ShaderValue.From(center.WorldPosition),ShaderValue.From(n),ShaderValue.From(offset));
        var found=graph.Constant(false);var hitUv=graph.Constant(Vector2.Zero);var hitDistance=graph.Constant(0f);
        for(int i=1;i<=steps;i++)
        {
            var distance=graph.Scale(maxDistance,graph.Constant((float)i/steps));
            var position=ScreenSpaceShaderFunctions.Shift(graph,origin,direction,distance);
            var projected=RenderViewShader.Project(graph,position);
            var sampleDepth=graph.SampleDepth(depth,projected.Uv);
            var surface=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,projected.Uv),sampleDepth);
            var probe=RenderViewShader.Reconstruct(graph,projected.Uv,projected.DeviceDepth);
            var take=graph.Call<ShaderBool>("screenReflectionHit",null,
                ShaderValue.From(found),ShaderValue.From(center.Valid),ShaderValue.From(projected.Valid),ShaderValue.From(surface.Valid),
                ShaderValue.From(probe.ViewDepth),ShaderValue.From(surface.ViewDepth),ShaderValue.From(surface.WorldPosition),
                ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(rough),ShaderValue.From(maxRoughness),ShaderValue.From(thickness));
            hitUv=graph.Select(take,projected.Uv,hitUv);hitDistance=graph.Select(take,distance,hitDistance);
            found=graph.Select(take,graph.Constant(true),found);
        }
        var sampled=graph.Rgb(graph.Sample(color,hitUv,graph.Constant(0f)));
        var radiance=graph.Select(found,sampled,graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor));
        var confidence=graph.Call<ShaderFloat>("screenReflectionConfidence",null,ShaderValue.From(found),ShaderValue.From(hitUv),ShaderValue.From(hitDistance),
            ShaderValue.From(rough),ShaderValue.From(maxDistance),ShaderValue.From(thickness),ShaderValue.From(maxRoughness));
        return new(radiance,found,confidence,hitUv,hitDistance);
    }
    /// <summary>An explicit additive artistic composite. It does not claim a complete energy-conserving Material response.</summary>
    public static ShaderExpr<ShaderFloat4> Add(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> color,ShaderScreenReflection reflection,ShaderExpr<ShaderFloat> strength)
    {
        ArgumentNullException.ThrowIfNull(reflection);ScreenSpaceShaderFunctions.Register(graph);
        return graph.Call<ShaderFloat4>("screenReflectionAdd",null,ShaderValue.From(color),ShaderValue.From(reflection.Radiance),ShaderValue.From(reflection.Confidence),ShaderValue.From(strength));
    }
}

internal static class ScreenSpaceShaderFunctions
{
    private static string Finite(string value)=>"all((asuint("+value+")&2139095040)!=2139095040)";
    private const string Invalid="asfloat(2143289344)";
    private static ShaderNativeParameter F(string name)=>new(name,ShaderValueType.Float);
    private static ShaderNativeParameter B(string name)=>new(name,ShaderValueType.Bool);
    private static ShaderNativeParameter P(string name)=>new(name,ShaderValueType.Float3,ShaderSemantic.WorldPosition);
    private static ShaderNativeParameter N(string name)=>new(name,ShaderValueType.Float3,ShaderSemantic.WorldNormal);
    private static ShaderNativeParameter D(string name)=>new(name,ShaderValueType.Float3,ShaderSemantic.WorldDirection);
    internal static ShaderExpr<ShaderFloat3> Shift(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> position,ShaderExpr<ShaderFloat3> direction,ShaderExpr<ShaderFloat> distance)
        =>graph.Call<ShaderFloat3>("screenPositionShift",null,ShaderValue.From(position),ShaderValue.From(direction),ShaderValue.From(distance));
    internal static void Register(ShaderGraphBuilder graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        void Function(string name,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] parameters,string expression)
            =>graph.EnsureNative(new(name,type,semantic,parameters,expression,[ShaderStage.Compute],["float32"]){Source=new("<ScreenSpaceEffects>",Symbol:name)});
        const string axis="(abs(n.z)<0.999?float3(0,0,1):float3(1,0,0))";
        string tangent="(cross("+axis+",n)/max(length(cross("+axis+",n)),0.00000001))";
        Function("screenHemisphere",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[N("n"),new("k",ShaderValueType.Float3)],tangent+"*k.x+cross(n,"+tangent+")*k.y+n*k.z");
        Function("screenPositionShift",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("position"),D("direction"),F("distance")],"position+direction*distance");
        Function("screenNormalOffset",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("position"),N("normal"),F("distance")],"position+normal*distance");
        string length="length(q-p)";
        Function("screenAoContribution",ShaderValueType.Float,ShaderSemantic.None,[B("center"),B("projected"),B("neighbor"),P("p"),P("q"),N("n"),F("probeDepth"),F("sampleDepth"),F("radius"),F("bias")],
            "(center&&projected&&neighbor&&probeDepth>sampleDepth&&"+length+">0.00000001&&"+length+"<radius&&dot(n,q-p)>bias?saturate(dot(n,q-p)/max("+length+",0.00000001))*(1.0-"+length+"/max(radius,0.00000001)):0.0)");
        Function("screenAoVisibility",ShaderValueType.Float,ShaderSemantic.None,[F("sum"),F("count"),F("radius"),F("bias")],
            "("+Finite("radius")+"&&"+Finite("bias")+"&&radius>0.0&&bias>=0.0&&bias<radius?saturate(1.0-sum/count):"+Invalid+")");
        Function("screenAoApply",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),F("visibility"),F("strength")],
            "("+Finite("strength")+"&&strength>=0.0&&strength<=1.0?float4(color.rgb*(1.0-strength+strength*visibility),color.a):float4("+Invalid+"))");
        Function("screenReflectionDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[D("incident"),N("normal")],"incident-2.0*dot(incident,normal)*normal");
        Function("screenReflectionHit",ShaderValueType.Bool,ShaderSemantic.None,[B("found"),B("center"),B("projected"),B("surface"),F("rayDepth"),F("sceneDepth"),P("hitPosition"),P("origin"),D("direction"),F("rough"),F("maxRoughness"),F("thickness")],
            "(!found&&center&&projected&&surface&&rough<maxRoughness&&dot(hitPosition-origin,direction)>2.0*thickness&&rayDepth-sceneDepth>=0.0&&rayDepth-sceneDepth<=thickness)");
        Function("screenReflectionConfidence",ShaderValueType.Float,ShaderSemantic.None,[B("found"),new("uv",ShaderValueType.Float2),F("distance"),F("rough"),F("maxDistance"),F("thickness"),F("maxRoughness")],
            "("+Finite("maxDistance")+"&&"+Finite("thickness")+"&&"+Finite("maxRoughness")+"&&maxDistance>0.0&&thickness>0.0&&thickness<maxDistance&&maxRoughness>0.0&&maxRoughness<=1.0?(found?saturate(1.0-rough/maxRoughness)*saturate(1.0-rough/maxRoughness)*saturate(1.0-distance/maxDistance)*saturate(min(min(uv.x,uv.y),min(1.0-uv.x,1.0-uv.y))*10.0):0.0):"+Invalid+")");
        Function("screenReflectionAdd",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("radiance",ShaderValueType.Float3,ShaderSemantic.LinearColor),F("confidence"),F("strength")],
            "("+Finite("strength")+"&&strength>=0.0&&strength<=1.0?float4(color.rgb+radiance*(confidence*strength),color.a):float4("+Invalid+"))");
    }
}
