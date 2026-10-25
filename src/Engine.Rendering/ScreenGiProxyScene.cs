using System.Numerics;
namespace Engine.Rendering;

public sealed record ScreenGiSphereEmitter(Vector3 Center,float Radius,Vector3 Radiance);
public sealed record ScreenGiBoxOccluder(Vector3 Minimum,Vector3 Maximum);
public readonly record struct ScreenGiProxyHit(bool Hit,float Distance,Vector3 Radiance,int EmitterIndex);

/// <summary>Bounded authored world-space proxies, independent of the display camera's depth buffer.
/// Sphere emitters carry outgoing radiance; AABBs conservatively block it. This is not an automatic mesh GI cache.</summary>
public sealed partial class ScreenGiProxyScene
{
    private readonly ScreenGiSphereEmitter[] emitters;
    private readonly ScreenGiBoxOccluder[] occluders;
    public ScreenGiSphereEmitter[] Emitters=>emitters.ToArray();
    public ScreenGiBoxOccluder[] Occluders=>occluders.ToArray();
    public float MaximumDistance {get;}
    public ScreenGiProxyScene(IEnumerable<ScreenGiSphereEmitter> emitters,IEnumerable<ScreenGiBoxOccluder>? occluders=null,float maximumDistance=32)
    {
        ArgumentNullException.ThrowIfNull(emitters);this.emitters=emitters.Take(5).ToArray();this.occluders=(occluders??[]).Take(9).ToArray();
        static bool Bounded(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z)&&Math.Max(Math.Abs(v.X),Math.Max(Math.Abs(v.Y),Math.Abs(v.Z)))<=4096;
        if(this.emitters.Length is <1 or >4||this.occluders.Length>8||!float.IsFinite(maximumDistance)||maximumDistance<=0||maximumDistance>1024||
            this.emitters.Any(e=>e is null||!Bounded(e.Center)||!float.IsFinite(e.Radius)||e.Radius<.01f||e.Radius>256||!Bounded(e.Radiance)||Vector3.Min(e.Radiance,Vector3.Zero)!=Vector3.Zero||Math.Max(e.Radiance.X,Math.Max(e.Radiance.Y,e.Radiance.Z))>256)||
            this.occluders.Any(o=>o is null||!Bounded(o.Minimum)||!Bounded(o.Maximum)||o.Minimum.X>=o.Maximum.X||o.Minimum.Y>=o.Maximum.Y||o.Minimum.Z>=o.Maximum.Z))throw new RenderContractException("SCREEN_GI_PROXY_SCENE");
        MaximumDistance=maximumDistance;
    }
    public ScreenGiOffscreenFallback CreateFallback()=>new(Build,new Dictionary<string,float[]>{{"ssgiOffscreenTint",[1,1,1]},{"ssgiOffscreenOcclusion",[1]}});
    private static ShaderNativeParameter P(string n,ShaderValueType t,ShaderSemantic s=ShaderSemantic.None)=>new(n,t,s);
    private static void F(ShaderGraphBuilder g,string n,ShaderValueType t,ShaderSemantic s,ShaderNativeParameter[] p,string e)
        =>g.EnsureNative(new(n,t,s,p,e,[ShaderStage.Compute],["float32"]){Source=new("<ScreenGiProxyScene>",Symbol:n)});
    public ShaderExpr<ShaderFloat4> Build(ScreenGiOffscreenContext c)
    {
        if(c.Rays is <1 or >32||!float.IsFinite(c.Thickness)||c.Thickness<=0)throw new RenderContractException("SCREEN_GI_PROXY_TRACE");
        var g=c.Graph;
        F(g,"offscreenTint",ShaderValueType.Float3,ShaderSemantic.LinearColor,[P("v",ShaderValueType.Float3)],"all(v>=0)&&all(v<=4)?v:float3(asfloat(2143289344))");
        F(g,"offscreenOcclusion",ShaderValueType.Bool,ShaderSemantic.None,[P("v",ShaderValueType.Float)],"v==1");
        F(g,"offscreenOcclusionCheck",ShaderValueType.Float,ShaderSemantic.None,[P("v",ShaderValueType.Float)],"v==0||v==1?v:asfloat(2143289344)");
        var tint=g.Divide(g.Call<ShaderFloat3>("offscreenTint",null,ShaderValue.From(g.Uniform<ShaderFloat3>("ssgiOffscreenTint"))),g.Constant(Vector3.One,ShaderSemantic.LinearColor));
        var blocking=g.Call<ShaderBool>("offscreenOcclusion",null,ShaderValue.From(g.Divide(g.Call<ShaderFloat>("offscreenOcclusionCheck",null,ShaderValue.From(g.Uniform<ShaderFloat>("ssgiOffscreenOcclusion"))),g.Constant(1f))));
        F(g,"offscreenTangent",ShaderValueType.Float3,ShaderSemantic.None,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"normalize(cross(abs(n.z)<.999?float3(0,0,1):float3(0,1,0),n))");
        F(g,"offscreenDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("t",ShaderValueType.Float3),P("u",ShaderValueType.Float),P("v",ShaderValueType.Float)],"normalize(t*sqrt(u)*cos(v*6.28318530718)+cross(n,t)*sqrt(u)*sin(v*6.28318530718)+n*sqrt(1-u))");
        F(g,"offscreenRotation",ShaderValueType.Float,ShaderSemantic.None,[P("uv",ShaderValueType.Float2),P("s",ShaderValueType.Float2)],"float((uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).x*1664525^uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).y*1013904223)&65535)/65536.0");
        F(g,"offscreenOrigin",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("t",ShaderValueType.Float)],"p+n*t*.5");
        F(g,"offscreenPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("t",ShaderValueType.Float)],"p+d*t");
        F(g,"offscreenSphereSpan",ShaderValueType.Float2,ShaderSemantic.None,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("r",ShaderValueType.Float)],"float2(dot(p-center,d),dot(p-center,d)*dot(p-center,d)-dot(p-center,p-center)+r*r)");
        F(g,"offscreenSphereEntry",ShaderValueType.Float,ShaderSemantic.None,[P("s",ShaderValueType.Float2)],"-s.x-sqrt(max(s.y,0))");
        F(g,"offscreenBoxAxis",ShaderValueType.Float2,ShaderSemantic.None,[P("p",ShaderValueType.Float),P("d",ShaderValueType.Float),P("lo",ShaderValueType.Float),P("hi",ShaderValueType.Float)],"abs(d)<1e-8?(p>=lo&&p<=hi?float2(-1e20,1e20):float2(1e20,-1e20)):float2(min((lo-p)/d,(hi-p)/d),max((lo-p)/d,(hi-p)/d))");
        F(g,"offscreenPositionComponents",ShaderValueType.Float3,ShaderSemantic.None,[P("v",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"v");
        F(g,"offscreenDirectionComponents",ShaderValueType.Float3,ShaderSemantic.None,[P("v",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],"v");
        F(g,"offscreenPack",ShaderValueType.Float4,ShaderSemantic.None,[P("v",ShaderValueType.Float3,ShaderSemantic.LinearColor)],"float4(v,1)");
        F(g,"offscreenFront",ShaderValueType.Bool,ShaderSemantic.None,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],"dot(n,d)>0");
        var origin=g.Call<ShaderFloat3>("offscreenOrigin",null,ShaderValue.From(c.Receiver.WorldPosition),ShaderValue.From(c.GeometricNormal),ShaderValue.From(g.Constant(c.Thickness)));
        var tangent=g.Call<ShaderFloat3>("offscreenTangent",null,ShaderValue.From(c.Normal));
        var rotation=g.Frac(g.Add(g.Call<ShaderFloat>("offscreenRotation",null,ShaderValue.From(c.Uv),ShaderValue.From(RenderViewShader.TexelSize(g))),g.Scale(c.Phase,g.Constant(.754877666f))));
        var epsilon=g.Constant(c.Thickness*2);var limit=g.Constant(MaximumDistance);
        var sum=g.FoldRange(c.Rays,g.Constant(Vector4.Zero),(index,accum)=>
        {
            var direction=g.Call<ShaderFloat3>("offscreenDirection",null,ShaderValue.From(c.Normal),ShaderValue.From(tangent),ShaderValue.From(g.Divide(g.Add(index,g.Constant(.5f)),g.Constant((float)c.Rays))),ShaderValue.From(g.Frac(g.Add(g.Scale(index,g.Constant(.61803398875f)),rotation))));
            var distance=g.Constant(0f);var radiance=g.Constant(Vector3.Zero,ShaderSemantic.LinearColor);
            foreach(var e in emitters)
            {
                var span=g.Call<ShaderFloat2>("offscreenSphereSpan",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(g.Constant(e.Center,ShaderSemantic.WorldPosition)),ShaderValue.From(g.Constant(e.Radius)));
                var discriminant=g.Component(span,1);var t=g.Call<ShaderFloat>("offscreenSphereEntry",null,ShaderValue.From(span));
                var take=g.And(g.Not(g.Less(discriminant,g.Constant(0f))),g.And(g.Less(epsilon,t),g.And(g.Not(g.Less(limit,t)),g.Or(g.Equal(distance,g.Constant(0f)),g.Less(t,distance)))));
                distance=g.Select(take,t,distance);radiance=g.Select(take,g.Constant(e.Radiance,ShaderSemantic.LinearColor),radiance);
            }
            var blocked=g.Constant(false);
            var numericOrigin=g.Call<ShaderFloat3>("offscreenPositionComponents",null,ShaderValue.From(origin));
            var numericDirection=g.Call<ShaderFloat3>("offscreenDirectionComponents",null,ShaderValue.From(direction));
            foreach(var box in occluders)
            {
                ShaderExpr<ShaderFloat2> Axis(int i)=>g.Call<ShaderFloat2>("offscreenBoxAxis",null,ShaderValue.From(g.Component(numericOrigin,i)),ShaderValue.From(g.Component(numericDirection,i)),ShaderValue.From(g.Constant(i==0?box.Minimum.X:i==1?box.Minimum.Y:box.Minimum.Z)),ShaderValue.From(g.Constant(i==0?box.Maximum.X:i==1?box.Maximum.Y:box.Maximum.Z)));
                var x=Axis(0);var y=Axis(1);var z=Axis(2);var lo=g.Max(g.Component(x,0),g.Max(g.Component(y,0),g.Component(z,0)));var hi=g.Min(g.Component(x,1),g.Min(g.Component(y,1),g.Component(z,1)));
                blocked=g.Or(blocked,g.And(g.Not(g.Less(hi,g.Max(lo,g.Constant(0f)))),g.And(g.Less(epsilon,hi),g.Less(lo,g.Subtract(distance,epsilon)))));
            }
            var point=g.Call<ShaderFloat3>("offscreenPoint",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(distance));
            var hit=g.And(g.Less(g.Constant(0f),distance),g.And(g.Not(RenderViewShader.ProjectWithDepth(g,point).Valid),g.And(g.Not(g.And(blocking,blocked)),g.Call<ShaderBool>("offscreenFront",null,ShaderValue.From(c.GeometricNormal),ShaderValue.From(direction)))));
            var rgb=g.Multiply(radiance,tint);var sample=g.Call<ShaderFloat4>("offscreenPack",null,ShaderValue.From(rgb));
            return g.Add(accum,g.Select(hit,sample,g.Constant(Vector4.Zero)));
        });
        g.ReuseComputeConstantProofs();return g.Scale(sum,g.Constant(1f/c.Rays));
    }
    /// <summary>CPU reference for a unit world ray, before camera/frustum rejection or receiver response.</summary>
    public ScreenGiProxyHit TraceRay(Vector3 origin,Vector3 direction,float minimumDistance=.001f,bool occlusion=true)
    {
        if(!float.IsFinite(origin.X)||!float.IsFinite(origin.Y)||!float.IsFinite(origin.Z)||!float.IsFinite(direction.X)||!float.IsFinite(direction.Y)||!float.IsFinite(direction.Z)||Math.Abs(direction.LengthSquared()-1)>1e-4||!float.IsFinite(minimumDistance)||minimumDistance<0)throw new RenderContractException("SCREEN_GI_PROXY_RAY");
        double nearest=MaximumDistance+1;int selected=-1;
        for(int i=0;i<emitters.Length;i++){var e=emitters[i];var delta=origin-e.Center;double b=(double)delta.X*direction.X+(double)delta.Y*direction.Y+(double)delta.Z*direction.Z;double disc=b*b-((double)delta.X*delta.X+(double)delta.Y*delta.Y+(double)delta.Z*delta.Z)+(double)e.Radius*e.Radius;if(disc<0)continue;double t=-b-Math.Sqrt(disc);if(t>minimumDistance&&t<=MaximumDistance&&t<nearest){nearest=t;selected=i;}}
        if(selected<0)return default;
        if(occlusion)foreach(var box in occluders){double lo=-1e20,hi=1e20;for(int i=0;i<3;i++){double p=i==0?origin.X:i==1?origin.Y:origin.Z,d=i==0?direction.X:i==1?direction.Y:direction.Z,a=i==0?box.Minimum.X:i==1?box.Minimum.Y:box.Minimum.Z,z=i==0?box.Maximum.X:i==1?box.Maximum.Y:box.Maximum.Z;if(Math.Abs(d)<1e-8){if(p<a||p>z){lo=1e20;hi=-1e20;break;}}else{double u=(a-p)/d,v=(z-p)/d;lo=Math.Max(lo,Math.Min(u,v));hi=Math.Min(hi,Math.Max(u,v));}}if(hi>=Math.Max(lo,0)&&hi>minimumDistance&&lo<nearest-minimumDistance)return default;}
        return new(true,(float)nearest,emitters[selected].Radiance,selected);
    }
}
