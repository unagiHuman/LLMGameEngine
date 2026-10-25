using System.Numerics;

namespace Engine.Rendering;

public readonly record struct ScreenGiEmitterSample(Vector3 Direction,float Weight,ScreenGiProxyHit Hit);

public sealed partial class ScreenGiProxyScene
{
    /// <summary>Sample each emitter's solid angle, using four-way antithetic strata and the cosine/PDF weight.
    /// Rays must be a multiple of four (4..32), per emitter. Optional reference mode exposes
    /// ssgiOffscreenSampling=0 (legacy cosine) or 1 (importance); production defaults to importance only.</summary>
    public ScreenGiOffscreenFallback CreateImportanceSampledFallback(bool includeCosineReference=false)
    {
        var bindings=new Dictionary<string,float[]>{{"ssgiOffscreenTint",[1,1,1]},{"ssgiOffscreenOcclusion",[1]}};
        if(!includeCosineReference)return new(BuildImportance,bindings);
        bindings.Add("ssgiOffscreenSampling",[1]);
        return new(c=>BuildImportanceCore(c,true),bindings);
    }

    public ShaderExpr<ShaderFloat4> BuildImportance(ScreenGiOffscreenContext c)
        =>BuildImportanceCore(c,false);
    private ShaderExpr<ShaderFloat4> BuildImportanceCore(ScreenGiOffscreenContext c,bool includeCosineReference)
    {
        if(c.Rays is <4 or >32||c.Rays%4!=0||!float.IsFinite(c.Thickness)||c.Thickness<=0)throw new RenderContractException("SCREEN_GI_IMPORTANCE_RAYS");
        var g=c.Graph;
        ShaderExpr<ShaderFloat> mode=g.Constant(1f);
        if(includeCosineReference){
            F(g,"offscreenSamplingCheck",ShaderValueType.Float,ShaderSemantic.None,[P("v",ShaderValueType.Float)],"v==0||v==1?v:asfloat(2143289344)");
            mode=g.Divide(g.Call<ShaderFloat>("offscreenSamplingCheck",null,ShaderValue.From(g.Uniform<ShaderFloat>("ssgiOffscreenSampling"))),g.Constant(1f));
        }
        F(g,"giEmitterTint",ShaderValueType.Float3,ShaderSemantic.LinearColor,[P("v",ShaderValueType.Float3)],"all(v>=0)&&all(v<=4)?v:float3(asfloat(2143289344))");
        F(g,"giEmitterBlocking",ShaderValueType.Float,ShaderSemantic.None,[P("v",ShaderValueType.Float)],"v==0||v==1?v:asfloat(2143289344)");
        var tint=g.Divide(g.Call<ShaderFloat3>("giEmitterTint",null,ShaderValue.From(g.Uniform<ShaderFloat3>("ssgiOffscreenTint"))),g.Constant(Vector3.One,ShaderSemantic.LinearColor));
        var blocking=g.Equal(g.Divide(g.Call<ShaderFloat>("giEmitterBlocking",null,ShaderValue.From(g.Uniform<ShaderFloat>("ssgiOffscreenOcclusion"))),g.Constant(1f)),g.Constant(1f));
        F(g,"giEmitterOrigin",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("t",ShaderValueType.Float)],"p+n*t*.5");
        F(g,"giEmitterDistance",ShaderValueType.Float,ShaderSemantic.None,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("q",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"length(q-p)");
        F(g,"giEmitterAxis",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("q",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"normalize(q-p)");
        F(g,"giEmitterConeWidth",ShaderValueType.Float,ShaderSemantic.None,[P("r",ShaderValueType.Float),P("d",ShaderValueType.Float)],"(r*r/(d*d))/(1+sqrt(max(0,1-r*r/(d*d))))");
        F(g,"giEmitterTangent",ShaderValueType.Float3,ShaderSemantic.None,[P("a",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],"normalize(cross(abs(a.z)<.999?float3(0,0,1):float3(0,1,0),a))");
        F(g,"giEmitterJitter",ShaderValueType.Float2,ShaderSemantic.None,[P("uv",ShaderValueType.Float2),P("s",ShaderValueType.Float2),P("phase",ShaderValueType.Float)],"(float2((uint3(float3(floor(uv*ceil(round(1/s)*.5)),phase)).x*1664525^uint3(float3(floor(uv*ceil(round(1/s)*.5)),phase)).y*1013904223^uint3(float3(0,0,phase)).z*747796405)&65535,(uint3(float3(floor(uv*ceil(round(1/s)*.5)),phase)).x*22695477^uint3(float3(floor(uv*ceil(round(1/s)*.5)),phase)).y*1103515245^uint3(float3(0,0,phase)).z*668265263)&65535)+.5)/65536.0");
        F(g,"giEmitterRadial",ShaderValueType.Float,ShaderSemantic.None,[P("i",ShaderValueType.Float),P("n",ShaderValueType.Float),P("j",ShaderValueType.Float)],"(i-floor(i/4)*4)<2?(floor(i/4)+j)/(n/4):1-(floor(i/4)+j)/(n/4)");
        F(g,"giEmitterAzimuth",ShaderValueType.Float,ShaderSemantic.None,[P("i",ShaderValueType.Float),P("j",ShaderValueType.Float)],"frac(floor(i/4)*.61803398875+j+(i-floor(i/2)*2)*.5)");
        F(g,"giEmitterDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[P("a",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("t",ShaderValueType.Float3),P("w",ShaderValueType.Float),P("u",ShaderValueType.Float),P("v",ShaderValueType.Float)],"normalize(a*(1-w*u)+(t*cos(v*6.28318530718)+cross(a,t)*sin(v*6.28318530718))*sqrt(max(0,w*u*(2-w*u))))");
        F(g,"giEmitterSpan",ShaderValueType.Float2,ShaderSemantic.None,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("q",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("r",ShaderValueType.Float)],"float2(dot(p-q,d),dot(p-q,d)*dot(p-q,d)-dot(p-q,p-q)+r*r)");
        F(g,"giEmitterEntry",ShaderValueType.Float,ShaderSemantic.None,[P("s",ShaderValueType.Float2)],"-s.x-sqrt(max(s.y,0))");
        F(g,"giEmitterBox",ShaderValueType.Float2,ShaderSemantic.None,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("lo",ShaderValueType.Float3),P("hi",ShaderValueType.Float3)],"float2(max(max(abs(d.x)<1e-8?(p.x>=lo.x&&p.x<=hi.x?-1e20:1e20):min((lo.x-p.x)/d.x,(hi.x-p.x)/d.x),abs(d.y)<1e-8?(p.y>=lo.y&&p.y<=hi.y?-1e20:1e20):min((lo.y-p.y)/d.y,(hi.y-p.y)/d.y)),abs(d.z)<1e-8?(p.z>=lo.z&&p.z<=hi.z?-1e20:1e20):min((lo.z-p.z)/d.z,(hi.z-p.z)/d.z)),min(min(abs(d.x)<1e-8?(p.x>=lo.x&&p.x<=hi.x?1e20:-1e20):max((lo.x-p.x)/d.x,(hi.x-p.x)/d.x),abs(d.y)<1e-8?(p.y>=lo.y&&p.y<=hi.y?1e20:-1e20):max((lo.y-p.y)/d.y,(hi.y-p.y)/d.y)),abs(d.z)<1e-8?(p.z>=lo.z&&p.z<=hi.z?1e20:-1e20):max((lo.z-p.z)/d.z,(hi.z-p.z)/d.z)))");
        F(g,"giEmitterPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("t",ShaderValueType.Float)],"p+d*t");
        F(g,"giEmitterResponse",ShaderValueType.Float4,ShaderSemantic.None,[P("l",ShaderValueType.Float3,ShaderSemantic.LinearColor),P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("gn",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("w",ShaderValueType.Float),P("mode",ShaderValueType.Float)],"float4(l*(dot(gn,d)>0?(mode==0?1:max(dot(n,d),0)*2*w):0),dot(gn,d)>0?1:0)");
        var origin=g.Call<ShaderFloat3>("giEmitterOrigin",null,ShaderValue.From(c.Receiver.WorldPosition),ShaderValue.From(c.GeometricNormal),ShaderValue.From(g.Constant(c.Thickness)));
        var jitter=g.Call<ShaderFloat2>("giEmitterJitter",null,ShaderValue.From(c.Uv),ShaderValue.From(RenderViewShader.TexelSize(g)),ShaderValue.From(c.Phase));
        var epsilon=g.Constant(c.Thickness*2);var total=g.Constant(Vector4.Zero);
        ShaderExpr<ShaderFloat3>? legacyTangent=null;ShaderExpr<ShaderFloat>? legacyRotation=null;
        if(includeCosineReference){
            F(g,"giLegacyTangent",ShaderValueType.Float3,ShaderSemantic.None,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"normalize(cross(abs(n.z)<.999?float3(0,0,1):float3(0,1,0),n))");
            F(g,"giLegacyRotation",ShaderValueType.Float,ShaderSemantic.None,[P("uv",ShaderValueType.Float2),P("s",ShaderValueType.Float2)],"float((uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).x*1664525^uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).y*1013904223)&65535)/65536.0");
            F(g,"giLegacyDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("t",ShaderValueType.Float3),P("u",ShaderValueType.Float),P("v",ShaderValueType.Float)],"normalize(t*sqrt(u)*cos(v*6.28318530718)+cross(n,t)*sqrt(u)*sin(v*6.28318530718)+n*sqrt(1-u))");
            legacyTangent=g.Call<ShaderFloat3>("giLegacyTangent",null,ShaderValue.From(c.Normal));legacyRotation=g.Frac(g.Add(g.Call<ShaderFloat>("giLegacyRotation",null,ShaderValue.From(c.Uv),ShaderValue.From(RenderViewShader.TexelSize(g))),g.Scale(c.Phase,g.Constant(.754877666f))));
        }
        for(int eIndex=0;eIndex<emitters.Length;eIndex++)
        {
            int selected=eIndex;var e=emitters[selected];var center=g.Constant(e.Center,ShaderSemantic.WorldPosition);var radius=g.Constant(e.Radius);
            var separation=g.Call<ShaderFloat>("giEmitterDistance",null,ShaderValue.From(origin),ShaderValue.From(center));
            var contribution=g.When(g.Less(g.Add(radius,epsilon),separation),g.Constant(Vector4.Zero),()=>{
                var axis=g.Call<ShaderFloat3>("giEmitterAxis",null,ShaderValue.From(origin),ShaderValue.From(center));
                var tangent=g.Call<ShaderFloat3>("giEmitterTangent",null,ShaderValue.From(axis));
                var width=g.Call<ShaderFloat>("giEmitterConeWidth",null,ShaderValue.From(radius),ShaderValue.From(separation));
                return g.FoldRange(c.Rays,g.Constant(Vector4.Zero),(index,accum)=>{
                    var radial=g.Call<ShaderFloat>("giEmitterRadial",null,ShaderValue.From(index),ShaderValue.From(g.Constant((float)c.Rays)),ShaderValue.From(g.Component(jitter,0)));
                    var azimuth=g.Call<ShaderFloat>("giEmitterAzimuth",null,ShaderValue.From(index),ShaderValue.From(g.Component(jitter,1)));
                    var direction=g.Call<ShaderFloat3>("giEmitterDirection",null,ShaderValue.From(axis),ShaderValue.From(tangent),ShaderValue.From(width),ShaderValue.From(radial),ShaderValue.From(azimuth));
                    if(includeCosineReference){var legacy=g.Call<ShaderFloat3>("giLegacyDirection",null,ShaderValue.From(c.Normal),ShaderValue.From(legacyTangent!.Value),ShaderValue.From(g.Divide(g.Add(index,g.Constant(.5f)),g.Constant((float)c.Rays))),ShaderValue.From(g.Frac(g.Add(g.Scale(index,g.Constant(.61803398875f)),legacyRotation!.Value))));direction=g.Select(g.Equal(mode,g.Constant(0f)),legacy,direction);}
                    ShaderExpr<ShaderFloat2> Span(ScreenGiSphereEmitter sphere)=>g.Call<ShaderFloat2>("giEmitterSpan",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(g.Constant(sphere.Center,ShaderSemantic.WorldPosition)),ShaderValue.From(g.Constant(sphere.Radius)));
                    var span=Span(e);var distance=g.Call<ShaderFloat>("giEmitterEntry",null,ShaderValue.From(span));var blocked=g.Constant(false);
                    for(int other=0;other<emitters.Length;other++)if(other!=selected){var s=Span(emitters[other]);var t=g.Call<ShaderFloat>("giEmitterEntry",null,ShaderValue.From(s));blocked=g.Or(blocked,g.And(g.Not(g.Less(g.Component(s,1),g.Constant(0f))),g.And(g.Less(epsilon,t),other<selected?g.Not(g.Less(distance,t)):g.Less(t,distance))));}
                    var opaque=g.Constant(false);
                    foreach(var box in occluders){var interval=g.Call<ShaderFloat2>("giEmitterBox",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(g.Constant(box.Minimum)),ShaderValue.From(g.Constant(box.Maximum)));var lo=g.Component(interval,0);var hi=g.Component(interval,1);opaque=g.Or(opaque,g.And(g.Not(g.Less(hi,g.Max(lo,g.Constant(0f)))),g.And(g.Less(epsilon,hi),g.Less(lo,g.Subtract(distance,epsilon)))));}
                    blocked=g.Or(blocked,g.And(blocking,opaque));
                    var point=g.Call<ShaderFloat3>("giEmitterPoint",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(distance));
                    var hit=g.And(g.Not(g.Less(g.Component(span,1),g.Constant(0f))),g.And(g.Less(epsilon,distance),g.And(g.Not(g.Less(g.Constant(MaximumDistance),distance)),g.And(g.Not(blocked),g.Not(RenderViewShader.ProjectWithDepth(g,point).Valid)))));
                    var sample=g.Call<ShaderFloat4>("giEmitterResponse",null,ShaderValue.From(g.Multiply(g.Constant(e.Radiance,ShaderSemantic.LinearColor),tint)),ShaderValue.From(c.Normal),ShaderValue.From(c.GeometricNormal),ShaderValue.From(direction),ShaderValue.From(width),ShaderValue.From(mode));
                    return g.Add(accum,g.Select(hit,sample,g.Constant(Vector4.Zero)));
                });
            });
            total=g.Add(total,contribution);
        }
        F(g,"giEmitterAverage",ShaderValueType.Float4,ShaderSemantic.None,[P("s",ShaderValueType.Float4),P("r",ShaderValueType.Float),P("e",ShaderValueType.Float)],"float4(s.rgb/r,s.a/(r*e))");
        g.ReuseComputeConstantProofs();return g.Call<ShaderFloat4>("giEmitterAverage",null,ShaderValue.From(total),ShaderValue.From(g.Constant((float)c.Rays)),ShaderValue.From(g.Constant((float)emitters.Length)));
    }

    /// <summary>Independent CPU double-precision cone construction and existing analytic visibility oracle.
    /// Origin already includes the receiver offset. Weight is cos(theta)/(pi*PDF); camera rejection is caller owned.</summary>
    public ScreenGiEmitterSample SampleEmitter(Vector3 origin,Vector3 normal,int emitterIndex,int rayIndex,int rays,float jitter,float minimumDistance=.001f,bool occlusion=true,float? azimuthJitter=null)
    {
        if((uint)emitterIndex>=emitters.Length||rays is <4 or >32||rays%4!=0||(uint)rayIndex>=rays||!float.IsFinite(jitter)||jitter<0||jitter>=1||!float.IsFinite(origin.LengthSquared())||!float.IsFinite(minimumDistance)||minimumDistance<0||Math.Abs(normal.LengthSquared()-1)>1e-4||!float.IsFinite(normal.LengthSquared()))throw new RenderContractException("SCREEN_GI_EMITTER_SAMPLE");
        float angle=azimuthJitter??jitter;if(!float.IsFinite(angle)||angle<0||angle>=1)throw new RenderContractException("SCREEN_GI_EMITTER_SAMPLE");
        var e=emitters[emitterIndex];var delta=e.Center-origin;double distance=delta.Length();if(distance<=e.Radius+minimumDistance)return default;
        var axis=Vector3.Normalize(delta);var tangent=Vector3.Normalize(Vector3.Cross(Math.Abs(axis.Z)<.999f?Vector3.UnitZ:Vector3.UnitY,axis));var bitangent=Vector3.Cross(axis,tangent);
        double sin2=(double)e.Radius*e.Radius/(distance*distance),width=sin2/(1+Math.Sqrt(Math.Max(0,1-sin2)));
        double u=(rayIndex/4+jitter)/(rays/4);if(rayIndex%4>=2)u=1-u;
        double phi=(rayIndex/4*.61803398875+angle+rayIndex%2*.5)%1*2*Math.PI,cos=1-width*u,sin=Math.Sqrt(Math.Max(0,width*u*(2-width*u)));
        var direction=Vector3.Normalize(axis*(float)cos+(tangent*(float)Math.Cos(phi)+bitangent*(float)Math.Sin(phi))*(float)sin);
        var hit=TraceRay(origin,direction,minimumDistance,occlusion);
        return new(direction,(float)(Math.Max(0,Vector3.Dot(normal,direction))*2*width),hit.Hit&&hit.EmitterIndex==emitterIndex?hit:default);
    }
}
