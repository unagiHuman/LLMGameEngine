using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A bounded analytic displacement derived from a sine vector potential at the birth position.
/// The curl is divergence free in birth-position coordinates; this is not iterative fluid advection.</summary>
public sealed record GpuParticleCurlFlowOptions
{
    public Vector3 WindVelocity {get;init;}
    public Vector3 CurlAmplitude {get;init;}
    /// <summary>Angular spatial frequency, radians per metre.</summary>
    public float SpatialFrequencyPerMetre {get;init;}=10;
    public float FrequencyHz {get;init;}=.35f;
    public void Validate()
    {
        if(!GpuParticleEmitterOptions.Finite(WindVelocity)||Vector3.Abs(WindVelocity).X>2||Vector3.Abs(WindVelocity).Y>2||Vector3.Abs(WindVelocity).Z>2
            ||!GpuParticleEmitterOptions.Finite(CurlAmplitude)||Vector3.Abs(CurlAmplitude).X>.5f||Vector3.Abs(CurlAmplitude).Y>.5f||Vector3.Abs(CurlAmplitude).Z>.5f
            ||!float.IsFinite(SpatialFrequencyPerMetre)||SpatialFrequencyPerMetre is <.1f or >64
            ||!float.IsFinite(FrequencyHz)||FrequencyHz is <0 or >8)throw new RenderContractException("GPU_PARTICLE_CURL_FLOW_OPTIONS");
    }
    public Vector3 MaximumDisplacement(float lifetimeSeconds)
    {
        Validate();if(!float.IsFinite(lifetimeSeconds)||lifetimeSeconds is <0 or >60)throw new RenderContractException("GPU_PARTICLE_CURL_FLOW_DOMAIN");
        var a=Vector3.Abs(CurlAmplitude);return Vector3.Abs(WindVelocity)*lifetimeSeconds+2*new Vector3(a.Y+a.Z,a.X+a.Z,a.X+a.Y);
    }
    public Vector3 Displacement(Vector4 birth,float elapsedSeconds)
    {
        Validate();if(!GpuParticleEmitterOptions.Finite(new(birth.X,birth.Y,birth.Z))||MathF.Abs(birth.X)>1000000||MathF.Abs(birth.Y)>1000000||MathF.Abs(birth.Z)>1000000||!float.IsFinite(birth.W)||birth.W is <0 or >86400
            ||!float.IsFinite(elapsedSeconds)||elapsedSeconds is <0 or >60)throw new RenderContractException("GPU_PARTICLE_CURL_FLOW_DOMAIN");
        if(elapsedSeconds==0)return Vector3.Zero;
        float w=MathF.Tau*FrequencyHz;var phase=new Vector3(birth.X,birth.Y,birth.Z)*SpatialFrequencyPerMetre+new Vector3(0,.7f,2.1f);
        // Keep the elapsed angle separate from the potentially large birth phase.
        // cos(base+dt)-cos(base) = cos(base)*(-2*sin(dt/2)^2)-sin(base)*sin(dt).
        float half=MathF.Sin(w*elapsedSeconds*.5f),dc=-2*half*half,ds=MathF.Sin(w*elapsedSeconds);
        float D(float p)=>MathF.Cos(p+w*birth.W)*dc-MathF.Sin(p+w*birth.W)*ds;
        float x=D(phase.X),y=D(phase.Y),z=D(phase.Z);var a=CurlAmplitude;
        return WindVelocity*elapsedSeconds+new Vector3(a.Z*y-a.Y*z,a.X*z-a.Z*x,a.Y*x-a.X*y);
    }
}

public static class GpuParticleCurlFlowAuthoring
{
    public static ShaderExpr<ShaderFloat3> Displacement(ShaderGraphBuilder g,ShaderExpr<ShaderFloat4> birth,ShaderExpr<ShaderFloat> age,
        GpuBillboardParticleOptions options)
    {
        options.Validate();var flow=options.Shape?.CurlFlow??throw new RenderContractException("GPU_PARTICLE_CURL_FLOW_REQUIRED");
        // Bounded elapsed is used for both current and previous shape; no new state/History or CPU particle update.
        g.EnsureNative(new("particleCurlDelta",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [new("birth",ShaderValueType.Float4),new("age",ShaderValueType.Float),new("life",ShaderValueType.Float),new("frequency",ShaderValueType.Float2)],
            "cos(birth.xyz*frequency.x+float3(0,0.7,2.1)+frequency.y*birth.w)*(-2.0*sin(saturate(age)*life*frequency.y*0.5)*sin(saturate(age)*life*frequency.y*0.5))-sin(birth.xyz*frequency.x+float3(0,0.7,2.1)+frequency.y*birth.w)*sin(saturate(age)*life*frequency.y)",
            [ShaderStage.Compute],["float32"]));
        var delta=g.Call<ShaderFloat3>("particleCurlDelta",null,ShaderValue.From(birth),ShaderValue.From(age),ShaderValue.From(g.Constant(options.Emitter.LifetimeSeconds)),
            ShaderValue.From(g.Constant(new Vector2(flow.SpatialFrequencyPerMetre,flow.FrequencyHz*MathF.Tau))));
        g.EnsureNative(new("particleCurlDisplacement",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [new("delta",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("age",ShaderValueType.Float),new("life",ShaderValueType.Float),new("wind",ShaderValueType.Float3),new("amplitude",ShaderValueType.Float3)],
            "wind*(saturate(age)*life)+float3(amplitude.z*delta.y-amplitude.y*delta.z,amplitude.x*delta.z-amplitude.z*delta.x,amplitude.y*delta.x-amplitude.x*delta.y)",
            [ShaderStage.Compute],["float32"]));
        return g.Call<ShaderFloat3>("particleCurlDisplacement",null,ShaderValue.From(delta),ShaderValue.From(age),ShaderValue.From(g.Constant(options.Emitter.LifetimeSeconds)),
            ShaderValue.From(g.Constant(flow.WindVelocity)),ShaderValue.From(g.Constant(flow.CurlAmplitude)));
    }
}
