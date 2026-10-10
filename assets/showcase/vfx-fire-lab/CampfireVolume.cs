using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxFire;

/// <summary>Game-authored artistic emission/absorption. Three asymmetric rising tongues occupy a world volume;
/// this density field does not simulate combustion or fluid advection.</summary>
public static class CampfireVolume
{
    private static readonly ShaderSourceSpan Source = new("<CampfireVolume>");
    public static BoundedVolumeOptions Options(int steps = 8, float initialClock = 0, float initialAmount = 1)
        => new() { Center = new(0,.61f,0), Radii = new(.28f,.51f,.26f), Steps = steps,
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
            "float3(q.x-q.y*(0.16*sin(q.y*8-time*3.7)+0.07*sin(q.y*17-time*6.1)),q.y,q.z-q.y*(0.14*cos(q.y*9-time*4.3)+0.05*sin(q.y*15-time*5.7)))");
        Native("campfireVolumeLobes",ShaderValueType.Float3,[P("q",ShaderValueType.Float3),P("time",ShaderValueType.Float)],
            "float3(pow(saturate(1-dot((q.xz-float2(-0.28,0.12))/float2(0.58,0.46),(q.xz-float2(-0.28,0.12))/float2(0.58,0.46))-pow(q.y/(0.87+0.06*sin(time*2.7)),4)),1.2),"
            +"pow(saturate(1-dot((q.xz-float2(0.31,-0.24))/float2(0.39,0.44),(q.xz-float2(0.31,-0.24))/float2(0.39,0.44))-pow(q.y/(0.73+0.06*sin(time*3.1+1.4)),4)),1.2),"
            +"pow(saturate(1-dot((q.xz-float2(0.11,0.35))/float2(0.33,0.30),(q.xz-float2(0.11,0.35))/float2(0.33,0.30))-pow(q.y/(0.91+0.07*sin(time*2.1+2.2)),4)),1.2))");
        Native("campfireVolumeNoise",ShaderValueType.Float,[P("q",ShaderValueType.Float3),P("time",ShaderValueType.Float)],
            "0.52+0.26*sin(q.y*10-time*5.1+q.x*7)*sin(q.z*9+q.x*5-time*2.7)+0.14*sin(q.x*17-q.z*11+q.y*6-time*3.2)+0.08*sin(q.z*15-q.y*12+time*6.4)");
        Native("campfireVolumeField",ShaderValueType.Float2,
            [P("q",ShaderValueType.Float3),P("lobes",ShaderValueType.Float3),P("noise",ShaderValueType.Float),P("time",ShaderValueType.Float)],
            "float2(saturate(0.92*lobes.x+0.78*lobes.y+0.68*lobes.z)*(0.03+0.97*smoothstep(0.25,0.80,noise))*smoothstep(0,0.055,q.y)*(0.90+0.07*sin(time*7.1)+0.03*sin(time*11.9)),saturate(1-1.8*q.y-4.8*dot(q.xz,q.xz)))");
        Native("campfireVolumeExtinction",ShaderValueType.Float,[P("field",ShaderValueType.Float2)],"field.x*2.9");
        Native("campfireVolumeEmission",ShaderValueType.Float3,[P("field",ShaderValueType.Float2)],
            "field.x*(7+14*field.y)*(float3(1,0.11,0.004)+float3(0,0.44,0.052)*sqrt(field.y)+float3(0.22,0.30,0.37)*pow(field.y,3))",ShaderSemantic.LinearColor);
        g.OutlineComputeNativeFunctions("campfireVolumePoint","campfireVolumeBend","campfireVolumeLobes",
            "campfireVolumeNoise","campfireVolumeField","campfireVolumeExtinction","campfireVolumeEmission");
        return point =>
        {
            var q = g.Call<ShaderFloat3>("campfireVolumePoint",Source,ShaderValue.From(point.LocalPosition));
            var bent = g.Call<ShaderFloat3>("campfireVolumeBend",Source,ShaderValue.From(q),ShaderValue.From(clock));
            var lobes = g.Call<ShaderFloat3>("campfireVolumeLobes",Source,ShaderValue.From(bent),ShaderValue.From(clock));
            var noise = g.Call<ShaderFloat>("campfireVolumeNoise",Source,ShaderValue.From(bent),ShaderValue.From(clock));
            var field = g.Call<ShaderFloat2>("campfireVolumeField",Source,ShaderValue.From(bent),ShaderValue.From(lobes),ShaderValue.From(noise),ShaderValue.From(clock));
            var sigma = g.Call<ShaderFloat>("campfireVolumeExtinction",Source,ShaderValue.From(field));
            var emission = g.Call<ShaderFloat3>("campfireVolumeEmission",Source,ShaderValue.From(field));
            return new(sigma,emission);
        };
    }
}
