using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxFire;

/// <summary>Six swept flame lanes around the fuel, with continuous advected noise. Artistic emission/absorption,
/// evaluated in a bounded world volume; this is not a combustion simulation.</summary>
public static class CampfireVolume
{
    private static readonly ShaderSourceSpan Source = new("<CampfireVolume>");
    public static BoundedVolumeOptions Options(int steps = 16, float initialClock = 0, float initialAmount = 1)
        => new() { Center = new(0,.32f,0), Radii = new(.38f,.28f,.36f), Steps = steps,
            MaximumDistance = 32, InitialClock = initialClock, InitialAmount = initialAmount };
    public static BoundedVolumeSampleBuilder Medium(RenderShaderBuilder shader, ShaderExpr<ShaderFloat> clock)
    {
        var g = shader.Graph;
        static ShaderNativeParameter P(string name, ShaderValueType type) => new(name,type);
        void Native(string name, ShaderValueType type, ShaderNativeParameter[] arguments, string expression,
            ShaderSemantic semantic = ShaderSemantic.None)
            => g.EnsureNative(new(name,type,semantic,arguments,expression,[ShaderStage.Compute],["float32"])
                { Source = Source with { Symbol = name } });
        Native("campfireVolumePoint",ShaderValueType.Float3,[P("p",ShaderValueType.Float3)],
            "float3(p.x,saturate(p.y*0.5+0.5),p.z)");
        Native("campfireVolumeBend",ShaderValueType.Float3,[P("q",ShaderValueType.Float3),P("time",ShaderValueType.Float)],
            "float3(q.x-pow(q.y,1.4)*(0.17*sin(q.y*10-time*4.7)+0.07*sin(q.y*21-time*7.3)),q.y,q.z-pow(q.y,1.4)*(0.14*cos(q.y*11-time*4.1)+0.06*sin(q.y*19-time*6.7)))");
        Native("campfireVolumeLane",ShaderValueType.Float,
            [P("q",ShaderValueType.Float3),P("time",ShaderValueType.Float),P("direction",ShaderValueType.Float2),P("height",ShaderValueType.Float),P("phase",ShaderValueType.Float)],
            "pow(saturate(1-dot((q.xz-direction*(0.64*(1-saturate(q.y/0.78)))-q.y*float2(0.07*sin(time*3.7+q.y*15+phase),0.06*cos(time*4.3+q.y*13+phase)))/(0.085+0.105*pow(saturate(1-q.y),2)),(q.xz-direction*(0.64*(1-saturate(q.y/0.78)))-q.y*float2(0.07*sin(time*3.7+q.y*15+phase),0.06*cos(time*4.3+q.y*13+phase)))/(0.085+0.105*pow(saturate(1-q.y),2)))-pow(q.y/(height+0.055*sin(time*3.1+phase)),6)),1.25)");
        Native("campfireVolumePackLanes",ShaderValueType.Float3,[P("a",ShaderValueType.Float),P("b",ShaderValueType.Float),P("c",ShaderValueType.Float)],"float3(a,b,c)");
        Native("campfireNoisePoint",ShaderValueType.Float3,[P("q",ShaderValueType.Float3),P("time",ShaderValueType.Float),P("frequency",ShaderValueType.Float)],
            "q*float3(frequency,frequency*0.65,frequency)+float3(3.7,11.3,19.1)+float3(0.19,-2.3,0.12)*time");
        Native("campfireNoiseCell",ShaderValueType.Float3,[P("p",ShaderValueType.Float3),P("offset",ShaderValueType.Float3)],"floor(p)+offset");
        Native("campfireNoiseHash",ShaderValueType.Float,[P("cell",ShaderValueType.Float3)],"frac(sin(dot(cell,float3(127.1,311.7,74.7)))*43758.5453)");
        Native("campfireNoisePack",ShaderValueType.Float4,[P("a",ShaderValueType.Float),P("b",ShaderValueType.Float),P("c",ShaderValueType.Float),P("d",ShaderValueType.Float)],"float4(a,b,c,d)");
        Native("campfireNoiseFraction",ShaderValueType.Float3,[P("p",ShaderValueType.Float3)],"frac(p)*frac(p)*(3-2*frac(p))");
        Native("campfireNoiseBlend",ShaderValueType.Float,[P("lo",ShaderValueType.Float4),P("hi",ShaderValueType.Float4),P("f",ShaderValueType.Float3)],
            "lerp(lerp(lerp(lo.x,lo.y,f.x),lerp(lo.z,lo.w,f.x),f.y),lerp(lerp(hi.x,hi.y,f.x),lerp(hi.z,hi.w,f.x),f.y),f.z)");
        Native("campfireNoiseFbm",ShaderValueType.Float,[P("coarse",ShaderValueType.Float),P("fine",ShaderValueType.Float)],"0.46*coarse+0.54*fine");
        Native("campfireVolumeField",ShaderValueType.Float2,
            [P("q",ShaderValueType.Float3),P("a",ShaderValueType.Float3),P("b",ShaderValueType.Float3),P("noise",ShaderValueType.Float)],
            "float2(smoothstep(0.12,0.8,max(max(max(a.x,a.y),a.z),max(max(b.x,b.y),b.z)))*smoothstep(0.24,0.62,noise)*smoothstep(0,0.035,q.y)*(1-smoothstep(0.20,0.68,q.y)),saturate((noise-0.2)*1.5)*(1-0.55*q.y))");
        Native("campfireVolumeExtinction",ShaderValueType.Float,[P("field",ShaderValueType.Float2)],"field.x*1.8");
        Native("campfireVolumeEmission",ShaderValueType.Float3,[P("field",ShaderValueType.Float2)],
            "field.x*(float3(12,1.5,0.06)+float3(28,15,5)*pow(field.y,1.2))",ShaderSemantic.LinearColor);
        g.OutlineComputeNativeFunctions("campfireVolumePoint","campfireVolumeBend","campfireVolumeLane","campfireVolumePackLanes",
            "campfireNoisePoint","campfireNoiseCell","campfireNoiseHash","campfireNoisePack","campfireNoiseFraction",
            "campfireNoiseBlend","campfireNoiseFbm","campfireVolumeField","campfireVolumeExtinction","campfireVolumeEmission");
        ShaderExpr<ShaderFloat> Noise(ShaderExpr<ShaderFloat3> q,float frequency) {
            var p=g.Call<ShaderFloat3>("campfireNoisePoint",Source,ShaderValue.From(q),ShaderValue.From(clock),ShaderValue.From(g.Constant(frequency)));
            ShaderExpr<ShaderFloat> Hash(float x,float y,float z) {
                var cell=g.Call<ShaderFloat3>("campfireNoiseCell",Source,ShaderValue.From(p),ShaderValue.From(g.Constant(new Vector3(x,y,z))));
                return g.Call<ShaderFloat>("campfireNoiseHash",Source,ShaderValue.From(cell));
            }
            ShaderExpr<ShaderFloat4> Plane(float z)=>g.Call<ShaderFloat4>("campfireNoisePack",Source,
                ShaderValue.From(Hash(0,0,z)),ShaderValue.From(Hash(1,0,z)),ShaderValue.From(Hash(0,1,z)),ShaderValue.From(Hash(1,1,z)));
            var lo=Plane(0);var hi=Plane(1);
            var f=g.Call<ShaderFloat3>("campfireNoiseFraction",Source,ShaderValue.From(p));
            return g.Call<ShaderFloat>("campfireNoiseBlend",Source,ShaderValue.From(lo),ShaderValue.From(hi),ShaderValue.From(f));
        }
        return point => {
            var q=g.Call<ShaderFloat3>("campfireVolumePoint",Source,ShaderValue.From(point.LocalPosition));
            var bent=g.Call<ShaderFloat3>("campfireVolumeBend",Source,ShaderValue.From(q),ShaderValue.From(clock));
            ShaderExpr<ShaderFloat> Lane(float x,float z,float height,float phase)=>g.Call<ShaderFloat>("campfireVolumeLane",Source,
                ShaderValue.From(bent),ShaderValue.From(clock),ShaderValue.From(g.Constant(new Vector2(x,z))),ShaderValue.From(g.Constant(height)),ShaderValue.From(g.Constant(phase)));
            var a=g.Call<ShaderFloat3>("campfireVolumePackLanes",Source,ShaderValue.From(Lane(-.91f,.41f,.87f,.3f)),ShaderValue.From(Lane(.75f,.66f,.78f,2.1f)),ShaderValue.From(Lane(.95f,-.31f,.94f,4.7f)));
            var b=g.Call<ShaderFloat3>("campfireVolumePackLanes",Source,ShaderValue.From(Lane(-.34f,-.94f,.81f,1.3f)),ShaderValue.From(Lane(-.76f,-.65f,.91f,3.5f)),ShaderValue.From(Lane(.36f,.93f,.72f,5.8f)));
            var noise=g.Call<ShaderFloat>("campfireNoiseFbm",Source,ShaderValue.From(Noise(bent,5.2f)),ShaderValue.From(Noise(bent,11.1f)));
            var field=g.Call<ShaderFloat2>("campfireVolumeField",Source,ShaderValue.From(bent),ShaderValue.From(a),ShaderValue.From(b),ShaderValue.From(noise));
            return new(g.Call<ShaderFloat>("campfireVolumeExtinction",Source,ShaderValue.From(field)),
                g.Call<ShaderFloat3>("campfireVolumeEmission",Source,ShaderValue.From(field)));
        };
    }
}
