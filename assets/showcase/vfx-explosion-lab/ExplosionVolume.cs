using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxExplosion;

/// <summary>A finite, expanding four-lobe artistic fireball. No fluid or combustion state is simulated.</summary>
public static class ExplosionVolume
{
    public const float StartSeconds = .65f;
    public const float FireDurationSeconds = 1.20f;
    private static readonly ShaderSourceSpan Source = new("<ExplosionVolume>");

    public static float Amount(float time)
    {
        if (!float.IsFinite(time) || time is < 0 or > 86400) throw new RenderContractException("EXPLOSION_TIME");
        return time >= StartSeconds && time < StartSeconds + FireDurationSeconds ? 1 : 0;
    }

    public static BoundedVolumeOptions Options(float initialClock = 0) => new() {
        Center = new(0, .90f, 0), Radii = new(1.15f, 1.30f, 1.15f), Steps = 16,
        MaximumDistance = 32, InitialClock = initialClock, InitialAmount = Amount(initialClock) };

    public static BoundedVolumeSampleBuilder Medium(RenderShaderBuilder shader, ShaderExpr<ShaderFloat> clock)
    {
        var g = shader.Graph;
        static ShaderNativeParameter P(string name, ShaderValueType type) => new(name, type);
        void Native(string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression,
            ShaderSemantic semantic = ShaderSemantic.None)
            => g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
                { Source = Source with { Symbol = name } });
        Native("explosionPoint", ShaderValueType.Float3, [P("p", ShaderValueType.Float3), P("time", ShaderValueType.Float)],
            "(p-float3(0.075*sin(max(0,time-0.65)*2.1),-0.38+0.31*saturate((time-0.65)/1.20),0.03))/(0.13+0.71*smoothstep(0,0.38,time-0.65))");
        Native("explosionLobes", ShaderValueType.Float4, [P("q", ShaderValueType.Float3)],
            "float4(pow(saturate(1-dot((q-float3(-0.29,0.14,0.10))/float3(0.63,0.62,0.57),(q-float3(-0.29,0.14,0.10))/float3(0.63,0.62,0.57))),1.5),"
            + "pow(saturate(1-dot((q-float3(0.32,0.28,-0.16))/float3(0.52,0.63,0.55),(q-float3(0.32,0.28,-0.16))/float3(0.52,0.63,0.55))),1.5),"
            + "pow(saturate(1-dot((q-float3(0.09,-0.21,0.32))/float3(0.61,0.46,0.43),(q-float3(0.09,-0.21,0.32))/float3(0.61,0.46,0.43))),1.5),"
            + "pow(saturate(1-dot((q-float3(-0.12,-0.16,-0.36))/float3(0.41,0.57,0.46),(q-float3(-0.12,-0.16,-0.36))/float3(0.41,0.57,0.46))),1.5))");
        Native("explosionNoisePoint", ShaderValueType.Float3, [P("q", ShaderValueType.Float3), P("time", ShaderValueType.Float), P("frequency", ShaderValueType.Float)],
            "q*frequency+float3(3.7,11.3,19.1)+float3(0.22,-0.65,0.17)*(time-0.65)");
        Native("explosionNoiseCell", ShaderValueType.Float3, [P("p", ShaderValueType.Float3), P("offset", ShaderValueType.Float3)], "floor(p)+offset");
        // All eight corners use the same scalar hash body. Different expanded dot expressions
        // can reassociate floating operations and amplify a tiny rounding difference into a seam.
        Native("explosionHash", ShaderValueType.Float, [P("cell", ShaderValueType.Float3)],
            "frac(sin(dot(cell,float3(127.1,311.7,74.7)))*43758.5453)");
        Native("explosionNoisePack", ShaderValueType.Float4, [P("a", ShaderValueType.Float), P("b", ShaderValueType.Float), P("c", ShaderValueType.Float), P("d", ShaderValueType.Float)], "float4(a,b,c,d)");
        Native("explosionNoiseFraction", ShaderValueType.Float3, [P("p", ShaderValueType.Float3)], "frac(p)*frac(p)*(3-2*frac(p))");
        Native("explosionNoiseBlend", ShaderValueType.Float, [P("lo", ShaderValueType.Float4), P("hi", ShaderValueType.Float4), P("f", ShaderValueType.Float3)],
            "lerp(lerp(lerp(lo.x,lo.y,f.x),lerp(lo.z,lo.w,f.x),f.y),lerp(lerp(hi.x,hi.y,f.x),lerp(hi.z,hi.w,f.x),f.y),f.z)");
        Native("explosionFbm", ShaderValueType.Float, [P("coarse", ShaderValueType.Float), P("fine", ShaderValueType.Float)], "coarse*0.68+fine*0.32");
        Native("explosionField", ShaderValueType.Float2,
            [P("q", ShaderValueType.Float3), P("lobes", ShaderValueType.Float4), P("noise", ShaderValueType.Float), P("time", ShaderValueType.Float)],
            "float2(saturate(lobes.x+0.86*lobes.y+0.72*lobes.z+0.66*lobes.w)*smoothstep(0.18+0.12*saturate((time-0.65)/1.20),0.78,noise)*(1-smoothstep(0.42,1.20,time-0.65)),"
            + "saturate(1-dot(q-float3(0,-0.04,0),q-float3(0,-0.04,0))*2.2)*(1-smoothstep(0.02,0.32,time-0.65)))");
        Native("explosionExtinction", ShaderValueType.Float, [P("field", ShaderValueType.Float2)], "field.x*5.2");
        Native("explosionEmission", ShaderValueType.Float3,
            [P("field", ShaderValueType.Float2), P("noise", ShaderValueType.Float), P("time", ShaderValueType.Float)],
            "field.x*(float3(1.8,0.09,0.006)+float3(18,3.1,0.07)*pow(saturate((noise-0.25)*2.2),2.0)*(1-smoothstep(0.35,1.20,time-0.65))+float3(60,55,40)*field.y*field.x)",
            ShaderSemantic.LinearColor);
        g.OutlineComputeNativeFunctions("explosionPoint", "explosionLobes", "explosionNoisePoint", "explosionNoiseCell", "explosionHash", "explosionNoisePack", "explosionNoiseFraction", "explosionNoiseBlend", "explosionFbm", "explosionField", "explosionExtinction", "explosionEmission");
        ShaderExpr<ShaderFloat> Noise(ShaderExpr<ShaderFloat3> q, float frequency) {
            var p = g.Call<ShaderFloat3>("explosionNoisePoint", Source, ShaderValue.From(q), ShaderValue.From(clock), ShaderValue.From(g.Constant(frequency)));
            ShaderExpr<ShaderFloat> Hash(float x, float y, float z) {
                var cell = g.Call<ShaderFloat3>("explosionNoiseCell", Source, ShaderValue.From(p), ShaderValue.From(g.Constant(new Vector3(x, y, z))));
                return g.Call<ShaderFloat>("explosionHash", Source, ShaderValue.From(cell));
            }
            ShaderExpr<ShaderFloat4> Plane(float z) => g.Call<ShaderFloat4>("explosionNoisePack", Source,
                ShaderValue.From(Hash(0, 0, z)), ShaderValue.From(Hash(1, 0, z)), ShaderValue.From(Hash(0, 1, z)), ShaderValue.From(Hash(1, 1, z)));
            var lo = Plane(0); var hi = Plane(1);
            var f = g.Call<ShaderFloat3>("explosionNoiseFraction", Source, ShaderValue.From(p));
            return g.Call<ShaderFloat>("explosionNoiseBlend", Source, ShaderValue.From(lo), ShaderValue.From(hi), ShaderValue.From(f));
        }
        return point => {
            var q = g.Call<ShaderFloat3>("explosionPoint", Source, ShaderValue.From(point.LocalPosition), ShaderValue.From(clock));
            var lobes = g.Call<ShaderFloat4>("explosionLobes", Source, ShaderValue.From(q));
            var noise = g.Call<ShaderFloat>("explosionFbm", Source, ShaderValue.From(Noise(q, 2.8f)), ShaderValue.From(Noise(q, 5.3f)));
            var field = g.Call<ShaderFloat2>("explosionField", Source, ShaderValue.From(q), ShaderValue.From(lobes), ShaderValue.From(noise), ShaderValue.From(clock));
            return new(g.Call<ShaderFloat>("explosionExtinction", Source, ShaderValue.From(field)),
                g.Call<ShaderFloat3>("explosionEmission", Source, ShaderValue.From(field), ShaderValue.From(noise), ShaderValue.From(clock)));
        };
    }
}
