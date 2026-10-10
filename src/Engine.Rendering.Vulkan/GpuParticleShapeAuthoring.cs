using System.Numerics;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Four immutable (normalized age,value) knots. Ages cover [0,1], with at least 0.0001 between knots.</summary>
public sealed record RenderScalarCurve4(Vector2 P0,Vector2 P1,Vector2 P2,Vector2 P3)
{
    [JsonIgnore] public float MaximumValue=>MathF.Max(MathF.Max(P0.Y,P1.Y),MathF.Max(P2.Y,P3.Y));
    [JsonIgnore] public float MinimumValue=>MathF.Min(MathF.Min(P0.Y,P1.Y),MathF.Min(P2.Y,P3.Y));
    public void Validate(float minimum=-65504,float maximum=65504)
    {
        static bool Finite(Vector2 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y);
        if(!float.IsFinite(minimum)||!float.IsFinite(maximum)||minimum>maximum
            ||!Finite(P0)||!Finite(P1)||!Finite(P2)||!Finite(P3)||P0.X!=0||P3.X!=1
            ||P1.X-P0.X<.0001f||P2.X-P1.X<.0001f||P3.X-P2.X<.0001f
            ||MinimumValue<minimum||MaximumValue>maximum)throw new RenderContractException("RENDER_SCALAR_CURVE4");
    }
    public float Evaluate(float age)
    {
        Validate();if(!float.IsFinite(age))throw new RenderContractException("RENDER_SCALAR_CURVE_AGE");age=Math.Clamp(age,0,1);
        var a=age<=P1.X?P0:age<=P2.X?P1:P2;var b=age<=P1.X?P1:age<=P2.X?P2:P3;
        return a.Y+(b.Y-a.Y)*Math.Clamp((age-a.X)/(b.X-a.X),0,1);
    }
}

/// <summary>Public bounded scalar life curves, built from the existing typed Native expression API.</summary>
public static class RenderScalarCurveAuthoring
{
    public static ShaderExpr<ShaderFloat> Evaluate(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> age,RenderScalarCurve4 curve,
        ShaderStage stage=ShaderStage.Compute)
    {
        ArgumentNullException.ThrowIfNull(graph);ArgumentNullException.ThrowIfNull(curve);curve.Validate();
        if(stage is not(ShaderStage.Compute or ShaderStage.Fragment))throw new RenderContractException("RENDER_SCALAR_CURVE_STAGE");
        graph.EnsureNative(new("particleScalarCurve4",ShaderValueType.Float,ShaderSemantic.None,
            [new("age",ShaderValueType.Float),new("times",ShaderValueType.Float4),new("values",ShaderValueType.Float4)],
            "saturate(age)<=times.y?lerp(values.x,values.y,saturate((saturate(age)-times.x)/(times.y-times.x))):saturate(age)<=times.z?lerp(values.y,values.z,saturate((saturate(age)-times.y)/(times.z-times.y))):lerp(values.z,values.w,saturate((saturate(age)-times.z)/(times.w-times.z)))",
            [stage],["float32"]){Source=new("<RenderScalarCurveAuthoring>",Symbol:"Evaluate")});
        return graph.Call<ShaderFloat>("particleScalarCurve4",null,ShaderValue.From(age),
            ShaderValue.From(graph.Constant(new Vector4(curve.P0.X,curve.P1.X,curve.P2.X,curve.P3.X))),
            ShaderValue.From(graph.Constant(new Vector4(curve.P0.Y,curve.P1.Y,curve.P2.Y,curve.P3.Y))));
    }
}

/// <summary>Opt-in analytic sprite shape. Rotation/aspect are in the Camera plane; sway is a bounded world displacement.</summary>
public sealed record GpuBillboardShapeOptions
{
    public RenderScalarCurve4 SizeOverLife {get;init;}=new(new(0,.4f),new(.25f,.55f),new(.75f,.85f),new(1,1));
    public Vector2 Aspect {get;init;}=Vector2.One;
    public float InitialRotationRadians {get;init;}
    public float RotationSpreadRadians {get;init;}
    public float AngularVelocityRadians {get;init;}
    public float AngularVelocitySpreadRadians {get;init;}
    public Vector3 SwayAmplitude {get;init;}
    public float SwayFrequencyHz {get;init;}=1;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public GpuParticleCurlFlowOptions? CurlFlow {get;init;}
    public void Validate()
    {
        if(SizeOverLife is null)throw new RenderContractException("GPU_BILLBOARD_SHAPE_OPTIONS");SizeOverLife.Validate(0,4);
        static bool Range(float v,float lo,float hi)=>float.IsFinite(v)&&v>=lo&&v<=hi;
        if(!Range(Aspect.X,.01f,4)||!Range(Aspect.Y,.01f,4)
            ||!Range(InitialRotationRadians,-MathF.Tau,MathF.Tau)||!Range(RotationSpreadRadians,0,MathF.Tau)
            ||!Range(AngularVelocityRadians,-8,8)||!Range(AngularVelocitySpreadRadians,0,8)
            ||!GpuParticleEmitterOptions.Finite(SwayAmplitude)||MathF.Abs(SwayAmplitude.X)>1||MathF.Abs(SwayAmplitude.Y)>1||MathF.Abs(SwayAmplitude.Z)>1
            ||!Range(SwayFrequencyHz,0,8))throw new RenderContractException("GPU_BILLBOARD_SHAPE_OPTIONS");
        CurlFlow?.Validate();
    }
}

/// <summary>One analytic shape for current Geometry and previous corresponding Material points. No new state or History is allocated.</summary>
public static class GpuBillboardShapeAuthoring
{
    private static ShaderNativeParameter P(string name,ShaderValueType type,ShaderSemantic semantic=ShaderSemantic.None)=>new(name,type,semantic);
    private static void Native(ShaderGraphBuilder graph,string name,ShaderValueType type,ShaderSemantic semantic,
        ShaderNativeParameter[] parameters,string expression,ShaderStage stage)
        =>graph.EnsureNative(new(name,type,semantic,parameters,expression,[stage],["float32"]){Source=new("<GpuBillboardShapeAuthoring>",Symbol:name)});
    private static float Unit(uint generation,int seed,int modulus,int multiplier,int seedMultiplier)
        =>((generation*(uint)multiplier+(uint)seed*(uint)seedMultiplier)%(uint)modulus)/(float)modulus;
    private static void Domain(float age,uint generation,GpuBillboardParticleOptions options)
    {options.Validate();if(!float.IsFinite(age)||generation>GpuParticleEmitterOptions.MaximumOrdinal+1u)throw new RenderContractException("GPU_BILLBOARD_SHAPE_DOMAIN");}
    public static float Rotation(float age,uint generation,GpuBillboardParticleOptions options)
    {
        Domain(age,generation,options);if(options.Shape is not{} shape||generation==0)return 0;
        return shape.InitialRotationRadians+shape.RotationSpreadRadians*(2*Unit(generation,options.Emitter.Seed,1021,1,17)-1)
            +Math.Clamp(age,0,1)*options.Emitter.LifetimeSeconds*(shape.AngularVelocityRadians
                +shape.AngularVelocitySpreadRadians*(2*Unit(generation,options.Emitter.Seed,1031,17,13)-1));
    }
    public static Vector3 Sway(float age,uint generation,GpuBillboardParticleOptions options)
    {
        Domain(age,generation,options);if(options.Shape is not{} shape||generation==0||age<=0)return Vector3.Zero;
        float phase=MathF.Tau*Unit(generation,options.Emitter.Seed,1021,1,17),elapsed=Math.Clamp(age,0,1)*options.Emitter.LifetimeSeconds;
        float wave=elapsed*shape.SwayFrequencyHz*MathF.Tau;
        var shifts=new Vector3(0,2.094395102f,4.188790205f);var result=Vector3.Zero;
        result.X=shape.SwayAmplitude.X*(MathF.Sin(wave+phase+shifts.X)-MathF.Sin(phase+shifts.X));
        result.Y=shape.SwayAmplitude.Y*(MathF.Sin(wave+phase+shifts.Y)-MathF.Sin(phase+shifts.Y));
        result.Z=shape.SwayAmplitude.Z*(MathF.Sin(wave+phase+shifts.Z)-MathF.Sin(phase+shifts.Z));return result;
    }
    public static ShaderExpr<ShaderFloat> Generation(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> velocity,ShaderStage stage=ShaderStage.Compute)
    {
        Native(graph,"particleShapeGeneration",ShaderValueType.Float,ShaderSemantic.None,[P("velocity",ShaderValueType.Float4)],"velocity.w",stage);
        return graph.Call<ShaderFloat>("particleShapeGeneration",null,ShaderValue.From(velocity));
    }
    public static ShaderExpr<ShaderFloat> Radius(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> age,GpuBillboardParticleOptions options,
        ShaderStage stage=ShaderStage.Compute)
    {
        options.Validate();var shape=options.Shape??throw new RenderContractException("GPU_BILLBOARD_SHAPE_REQUIRED");
        var size=RenderScalarCurveAuthoring.Evaluate(graph,age,shape.SizeOverLife,stage);
        Native(graph,"particleShapeRadius",ShaderValueType.Float,ShaderSemantic.None,[P("age",ShaderValueType.Float),P("size",ShaderValueType.Float),P("radius",ShaderValueType.Float)],
            "age<1.0?radius*0.707106781*size:0.0",stage);
        return graph.Call<ShaderFloat>("particleShapeRadius",null,ShaderValue.From(age),ShaderValue.From(size),ShaderValue.From(graph.Constant(options.Emitter.Radius)));
    }
    public static ShaderExpr<ShaderFloat> Rotation(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> age,ShaderExpr<ShaderFloat> generation,
        GpuBillboardParticleOptions options,ShaderStage stage=ShaderStage.Compute)
    {
        options.Validate();var shape=options.Shape??throw new RenderContractException("GPU_BILLBOARD_SHAPE_REQUIRED");
        Native(graph,"particleShapeRotation",ShaderValueType.Float,ShaderSemantic.None,
            [P("age",ShaderValueType.Float),P("generation",ShaderValueType.Float),P("seed",ShaderValueType.Float),P("life",ShaderValueType.Float),P("rotation",ShaderValueType.Float4)],
            "generation>0.0?rotation.x+rotation.y*(2.0*float3((uint3(generation)+uint3(seed)*17)%1021).x/1021.0-1.0)+saturate(age)*life*(rotation.z+rotation.w*(2.0*float3((uint3(generation)*17+uint3(seed)*13)%1031).x/1031.0-1.0)):0.0",stage);
        return graph.Call<ShaderFloat>("particleShapeRotation",null,ShaderValue.From(age),ShaderValue.From(generation),ShaderValue.From(graph.Constant((float)options.Emitter.Seed)),
            ShaderValue.From(graph.Constant(options.Emitter.LifetimeSeconds)),ShaderValue.From(graph.Constant(new Vector4(shape.InitialRotationRadians,shape.RotationSpreadRadians,shape.AngularVelocityRadians,shape.AngularVelocitySpreadRadians))));
    }
    public static ShaderExpr<ShaderFloat3> Sway(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> age,ShaderExpr<ShaderFloat> generation,
        GpuBillboardParticleOptions options,ShaderStage stage=ShaderStage.Compute)
    {
        options.Validate();var shape=options.Shape??throw new RenderContractException("GPU_BILLBOARD_SHAPE_REQUIRED");
        const string phase="(6.283185307*float3((uint3(generation)+uint3(seed)*17)%1021).x/1021.0)";
        const string shifts="float3(0.0,2.094395102,4.188790205)";
        Native(graph,"particleShapeSway",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [P("age",ShaderValueType.Float),P("generation",ShaderValueType.Float),P("seed",ShaderValueType.Float),P("life",ShaderValueType.Float),P("amplitude",ShaderValueType.Float3),P("frequency",ShaderValueType.Float)],
            "generation>0.0?amplitude*(sin(float3(saturate(age)*life*frequency*6.283185307+"+phase+")+"+shifts+")-sin(float3("+phase+")+"+shifts+")):float3(0.0)",stage);
        return graph.Call<ShaderFloat3>("particleShapeSway",null,ShaderValue.From(age),ShaderValue.From(generation),ShaderValue.From(graph.Constant((float)options.Emitter.Seed)),
            ShaderValue.From(graph.Constant(options.Emitter.LifetimeSeconds)),ShaderValue.From(graph.Constant(shape.SwayAmplitude)),ShaderValue.From(graph.Constant(shape.SwayFrequencyHz)));
    }
    public static ShaderExpr<ShaderFloat3> Center(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> center,ShaderExpr<ShaderFloat> age,
        ShaderExpr<ShaderFloat> generation,GpuBillboardParticleOptions options)
    {
        var sway=Sway(graph,age,generation,options);
        Native(graph,"particleShapeCenter",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
            [P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("sway",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],"center+sway",ShaderStage.Compute);
        return graph.Call<ShaderFloat3>("particleShapeCenter",null,ShaderValue.From(center),ShaderValue.From(sway));
    }
    public static ShaderExpr<ShaderFloat3> Center(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> center,ShaderExpr<ShaderFloat> age,
        ShaderExpr<ShaderFloat> generation,GpuBillboardParticleOptions options,ShaderExpr<ShaderFloat4> birth)
    {
        var result=Center(graph,center,age,generation,options);
        if(options.Shape?.CurlFlow is null)return result;
        var flow=GpuParticleCurlFlowAuthoring.Displacement(graph,birth,age,options);
        Native(graph,"particleShapeFlowCenter",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
            [P("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("flow",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("generation",ShaderValueType.Float)],
            "generation>0.0?center+flow:center",ShaderStage.Compute);
        return graph.Call<ShaderFloat3>("particleShapeFlowCenter",null,ShaderValue.From(result),ShaderValue.From(flow),ShaderValue.From(generation));
    }
    public static ShaderExpr<ShaderFloat2> Corner(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat2> corner,ShaderExpr<ShaderFloat> rotation,
        GpuBillboardParticleOptions options,ShaderStage stage=ShaderStage.Compute)
    {
        options.Validate();var shape=options.Shape??throw new RenderContractException("GPU_BILLBOARD_SHAPE_REQUIRED");
        Native(graph,"particleShapeCorner",ShaderValueType.Float2,ShaderSemantic.None,
            [P("corner",ShaderValueType.Float2),P("angle",ShaderValueType.Float),P("aspect",ShaderValueType.Float2)],
            "float2((corner.x*2.0-1.0)*aspect.x*cos(angle)-(corner.y*2.0-1.0)*aspect.y*sin(angle),(corner.x*2.0-1.0)*aspect.x*sin(angle)+(corner.y*2.0-1.0)*aspect.y*cos(angle))",stage);
        return graph.Call<ShaderFloat2>("particleShapeCorner",null,ShaderValue.From(corner),ShaderValue.From(rotation),ShaderValue.From(graph.Constant(shape.Aspect)));
    }
    /// <summary>Reconstruct the old rotated/aspect-scaled local point using correspondence.y generation and .z old age,
    /// previousShape.xyz already containing old sway, and the previous successfully accepted Camera basis.</summary>
    public static ShaderExpr<ShaderFloat3> PreviousPoint(RenderShaderBuilder builder,ShaderExpr<ShaderFloat2> packedUv,
        ShaderExpr<ShaderFloat4> previousShape,ShaderExpr<ShaderFloat4> correspondence,GpuBillboardParticleOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);options.Validate();if(builder.Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");
        var graph=builder.Graph;
        Native(graph,"particleShapePriorAge",ShaderValueType.Float,ShaderSemantic.None,[P("prior",ShaderValueType.Float4)],"prior.z",ShaderStage.Fragment);
        Native(graph,"particleShapePriorGeneration",ShaderValueType.Float,ShaderSemantic.None,[P("prior",ShaderValueType.Float4)],"prior.y",ShaderStage.Fragment);
        var age=graph.Call<ShaderFloat>("particleShapePriorAge",null,ShaderValue.From(correspondence));
        var generation=graph.Call<ShaderFloat>("particleShapePriorGeneration",null,ShaderValue.From(correspondence));
        Native(graph,"particleShapeLocalUv",ShaderValueType.Float2,ShaderSemantic.None,[P("uv",ShaderValueType.Float2)],
            "saturate(float2(uv.x-floor(uv.x*0.5)*2.0,uv.y))",ShaderStage.Fragment);
        var local=graph.Call<ShaderFloat2>("particleShapeLocalUv",null,ShaderValue.From(packedUv));
        ShaderExpr<ShaderFloat2> corner;
        if(options.Shape is not null)corner=Corner(graph,local,Rotation(graph,age,generation,options,ShaderStage.Fragment),options,ShaderStage.Fragment);
        else
        {
            Native(graph,"particleShapeDefaultCorner",ShaderValueType.Float2,ShaderSemantic.None,[P("uv",ShaderValueType.Float2)],"uv*2.0-1.0",ShaderStage.Fragment);
            corner=graph.Call<ShaderFloat2>("particleShapeDefaultCorner",null,ShaderValue.From(local));
        }
        Native(graph,"particleShapePriorPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
            [P("corner",ShaderValueType.Float2),P("shape",ShaderValueType.Float4),P("right",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("up",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
            "shape.xyz+(corner.x*right+corner.y*up)*shape.w",ShaderStage.Fragment);
        return graph.Call<ShaderFloat3>("particleShapePriorPoint",null,ShaderValue.From(corner),ShaderValue.From(previousShape),
            ShaderValue.From(builder.MaterialPreviousCameraRight()),ShaderValue.From(builder.MaterialPreviousCameraUp()));
    }
}
