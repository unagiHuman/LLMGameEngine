using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxImpact;

/// <summary>Two authored hits. Finite tracer, directional sparks, flash and thin rings share one GPU mesh.</summary>
public sealed class ImpactGeometry
{
    public const int VertexCount = 512, SparkCount = 64, RingSegments = 48;
    public const float FinishedTime = 3.85f;
    public const string TimeUniform = "impactTime";
    private static readonly ShaderSourceSpan Source = new("<ImpactGeometry>");
    private readonly RenderShaderParameter<ShaderFloat> time;
    public RenderGeometryBounds Bounds { get; } = new(new(-2.8f, -.3f, -.2f), new(2.8f, 3.3f, 2.2f));
    public RenderBufferExtent VertexExtent { get; } = new(256, 4);
    public string PassId { get; private set; } = "user-impact-vertices";
    public RenderShaderDefinition Shader { get; }
    public static float Start(int index) => index switch { 0 => .65f, 1 => 3f, _ => throw new RenderContractException("IMPACT_EVENT") };
    public static Vector3 Target(int index) => index switch { 0 => new(-.30f, 1.22f, .10f), 1 => new(.30f, .92f, .10f), _ => throw new RenderContractException("IMPACT_EVENT") };
    public static Vector3 ProjectileStart(int index) => Target(index) + new Vector3(-1.75f, .32f, .65f);
    public static float SparkLife(int index) { ValidateSpark(index); return .28f + .38f * (.5f + .5f * MathF.Sin(index * 4.31f + .7f)); }
    public static Vector3 SparkVelocity(int index)
    {
        ValidateSpark(index);
        float a = index * 2.39996323f + .4f * MathF.Sin(index * 3.11f);
        float speed = .70f + 1.5f * MathF.Pow(.5f + .5f * MathF.Sin(index * 5.17f + .9f), 2);
        return new(MathF.Cos(a) * speed, MathF.Sin(a) * speed + .45f, .32f + .65f * (.5f + .5f * MathF.Sin(index * 1.73f)));
    }
    public static Vector3 EvaluateSpark(float clock, int eventIndex, int spark)
    {
        ValidateTime(clock); ValidateSpark(spark);
        float age = clock - Start(eventIndex) - spark * .0007f;
        return Target(eventIndex) + SparkVelocity(spark) * age + new Vector3(0, -1.8f, 0) * age * age;
    }
    public static float Pulse(float clock)
    {
        ValidateTime(clock); float pulse = 0;
        for (int i = 0; i < 2; i++) { float age = clock - Start(i); if (age is >= 0 and < .28f) pulse = Math.Max(pulse, MathF.Exp(-age * 15)); }
        return pulse;
    }
    public ImpactGeometry(float initialTime = 0)
    {
        ValidateTime(initialTime);
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        time = b.Uniform(TimeUniform, initialTime); var uv = g.Input<ShaderFloat2>("uv");
        Native(g, "impactElement", ShaderValueType.Float, [P("uv", ShaderValueType.Float2)], "floor(uv.x*256.0)+floor(uv.y*4.0)*256.0");
        var element = Call<ShaderFloat>(g, "impactElement", ShaderValue.From(uv));
        Native(g, "impactMeta", ShaderValueType.Float4, [P("element", ShaderValueType.Float)],
            "floor(element*0.5)<256.0?float4(0.0,floor(floor(element*0.5)/128.0),floor((floor(element*0.5)-floor(floor(element*0.5)/128.0)*128.0)*0.25),floor(element*0.5)-floor(floor(element*0.5)*0.25)*4.0):floor(element*0.5)<452.0?float4(1.0,floor((floor(element*0.5)-256.0)/98.0),floor((floor(element*0.5)-256.0-floor((floor(element*0.5)-256.0)/98.0)*98.0)*0.5)/48.0,floor(element*0.5)-floor(floor(element*0.5)*0.5)*2.0):floor(element*0.5)<460.0?float4(2.0,floor((floor(element*0.5)-452.0)*0.25),0.0,floor(element*0.5)-452.0-floor((floor(element*0.5)-452.0)*0.25)*4.0):floor(element*0.5)<468.0?float4(3.0,floor((floor(element*0.5)-460.0)*0.25),0.0,floor(element*0.5)-460.0-floor((floor(element*0.5)-460.0)*0.25)*4.0):float4(4.0,0.0,0.0,0.0)");
        var meta = Call<ShaderFloat4>(g, "impactMeta", ShaderValue.From(element));
        var clock = Clock(g, meta);
        Native(g, "impactBirth", ShaderValueType.Float, [P("meta", ShaderValueType.Float4), P("clock", ShaderValueType.Float4)], "clock.x+(meta.x==0.0?meta.z*0.0007:0.0)");
        var birth = Call<ShaderFloat>(g, "impactBirth", ShaderValue.From(meta), ShaderValue.From(clock));
        Native(g, "impactAge", ShaderValueType.Float, [P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float)], "time-birth");
        var age = Call<ShaderFloat>(g, "impactAge", ShaderValue.From(time.Expression), ShaderValue.From(birth));
        Native(g, "impactTarget", ShaderValueType.Float3, [P("meta", ShaderValueType.Float4)], "meta.y<0.5?float3(-0.3,1.22,0.10):float3(0.3,0.92,0.10)", ShaderSemantic.WorldPosition);
        var target = Call<ShaderFloat3>(g, "impactTarget", ShaderValue.From(meta));
        Native(g, "impactVelocity", ShaderValueType.Float3, [P("meta", ShaderValueType.Float4)],
            "float3(cos(meta.z*2.39996323+0.4*sin(meta.z*3.11))*(0.70+1.5*pow(0.5+0.5*sin(meta.z*5.17+0.9),2.0)),sin(meta.z*2.39996323+0.4*sin(meta.z*3.11))*(0.70+1.5*pow(0.5+0.5*sin(meta.z*5.17+0.9),2.0))+0.45,0.32+0.65*(0.5+0.5*sin(meta.z*1.73)))", ShaderSemantic.WorldDirection);
        var velocity = Call<ShaderFloat3>(g, "impactVelocity", ShaderValue.From(meta));
        Native(g, "impactLife", ShaderValueType.Float, [P("meta", ShaderValueType.Float4)], "meta.x==0.0?0.28+0.38*(0.5+0.5*sin(meta.z*4.31+0.7)):meta.x==1.0?0.24:meta.x==2.0?0.095:0.26");
        var life = Call<ShaderFloat>(g, "impactLife", ShaderValue.From(meta));
        Native(g, "impactCenter", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("target", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("velocity", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("age", ShaderValueType.Float)],
            "meta.x==0.0?target+velocity*age+float3(0.0,-1.8,0.0)*age*age:meta.x==3.0?lerp(target+float3(-1.75,0.32,0.65),target,saturate((age+0.26)/0.26)):target", ShaderSemantic.WorldPosition);
        var center = Call<ShaderFloat3>(g, "impactCenter", ShaderValue.From(meta), ShaderValue.From(target), ShaderValue.From(velocity), ShaderValue.From(age));
        Native(g, "impactAlive", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("age", ShaderValueType.Float), P("life", ShaderValueType.Float), P("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "meta.x==3.0?(age>=-0.26&&age<0.0?1.0:0.0):meta.x<3.0&&age>=0.0&&age<life&&(meta.x!=0.0||center.y>=0.08)?1.0:0.0");
        var alive = Call<ShaderFloat>(g, "impactAlive", ShaderValue.From(meta), ShaderValue.From(age), ShaderValue.From(life), ShaderValue.From(center));
        var basis = Basis(g);
        Native(g, "impactProjection", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("velocity", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("age", ShaderValueType.Float),
                P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "right*(meta.x==3.0?dot(float3(1.75,-0.32,-0.65),right):dot(velocity+float3(0.0,-3.6,0.0)*age,right))+up*(meta.x==3.0?dot(float3(1.75,-0.32,-0.65),up):dot(velocity+float3(0.0,-3.6,0.0)*age,up))", ShaderSemantic.WorldDirection);
        var projected = Call<ShaderFloat3>(g, "impactProjection", ShaderValue.From(meta), ShaderValue.From(velocity), ShaderValue.From(age), ShaderValue.From(basis.Right), ShaderValue.From(basis.Up));
        Native(g, "impactAxis", ShaderValueType.Float3, [P("projected", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "dot(projected,projected)>0.000001?normalize(projected):right", ShaderSemantic.WorldDirection);
        var axis = Call<ShaderFloat3>(g, "impactAxis", ShaderValue.From(projected), ShaderValue.From(basis.Right));
        Native(g, "impactCorner", ShaderValueType.Float2, [P("meta", ShaderValueType.Float4)], "float2(meta.w==1.0||meta.w==2.0?1.0:0.0,meta.w>=2.0?1.0:0.0)");
        var corner = Call<ShaderFloat2>(g, "impactCorner", ShaderValue.From(meta));
        Native(g, "impactPosition", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("age", ShaderValueType.Float), P("life", ShaderValueType.Float), P("alive", ShaderValueType.Float),
                P("corner", ShaderValueType.Float2), P("axis", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "alive>0.0?(meta.x==0.0?center+axis*((corner.x*2.0-1.0)*(0.025+0.075*(0.5+0.5*sin(meta.z*3.91)))*pow(saturate(1.0-age/life),0.4))+normalize(cross(axis,normal))*((corner.y*2.0-1.0)*0.007*pow(saturate(1.0-age/life),0.6)):meta.x==1.0?center+float3(cos(meta.z*6.283185307),sin(meta.z*6.283185307),0.0)*(0.025+(meta.y<0.5?0.55:0.72)*pow(saturate(age/0.24),0.6)+(meta.w*2.0-1.0)*0.01*pow(saturate(1.0-age/0.24),0.5)):meta.x==2.0?center+float3(corner.x*2.0-1.0,corner.y*2.0-1.0,0.0)*(0.07+0.22*exp(-age*32.0)):center+axis*((corner.x*2.0-1.0)*0.24)+normalize(cross(axis,normal))*((corner.y*2.0-1.0)*0.008)):float3(0.0)", ShaderSemantic.WorldPosition);
        var position = Call<ShaderFloat3>(g, "impactPosition", ShaderValue.From(meta), ShaderValue.From(center), ShaderValue.From(age), ShaderValue.From(life), ShaderValue.From(alive), ShaderValue.From(corner), ShaderValue.From(axis), ShaderValue.From(basis.Normal));
        Native(g, "impactNormal", ShaderValueType.Float3, [P("meta", ShaderValueType.Float4), P("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal)], "meta.x==1.0||meta.x==2.0?float3(0.0,0.0,1.0):normal", ShaderSemantic.WorldNormal);
        var normal = Call<ShaderFloat3>(g, "impactNormal", ShaderValue.From(meta), ShaderValue.From(basis.Normal));
        Native(g, "impactUv", ShaderValueType.Float2, [P("meta", ShaderValueType.Float4), P("corner", ShaderValueType.Float2)],
            "meta.x==0.0?float2(meta.z*2.0+corner.x,meta.y*2.0+corner.y):meta.x==1.0?float2(meta.z,4.0+meta.y*2.0+meta.w):meta.x==2.0?float2(corner.x,8.0+meta.y*2.0+corner.y):meta.x==3.0?float2(corner.x,12.0+meta.y*2.0+corner.y):float2(0.0,16.0)");
        var vertexUv = Call<ShaderFloat2>(g, "impactUv", ShaderValue.From(meta), ShaderValue.From(corner));
        Native(g, "impactPack", ShaderValueType.Float4, [P("element", ShaderValueType.Float), P("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), P("uv", ShaderValueType.Float2)], "element-floor(element*0.5)*2.0<0.5?float4(position,normal.x):float4(normal.yz,uv)");
        Shader = b.Build("impactVertices", Call<ShaderFloat4>(g, "impactPack", ShaderValue.From(element), ShaderValue.From(position), ShaderValue.From(normal), ShaderValue.From(vertexUv)));
    }
    public RenderStorageBuffer Compose(RenderAuthoringComposer c, string id, string meshId)
    {
        var stream = c.Resources.StorageBuffer(id + "-vertices", VertexExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        c.Compute(id + "-vertices", stream, Shader); c.Resources.GeometryVertices(meshId, stream, Bounds); PassId = "user-" + id + "-vertices"; return stream;
    }
    public RenderShaderDefinition WithTime(float clock) { ValidateTime(clock); return Shader.WithParameter(time, clock); }
    public ForwardMesh CreateMesh(string id)
    {
        var vertices = new ForwardVertex[512]; for (int i = 0; i < vertices.Length; i++) vertices[i] = new(Vector3.Zero, Vector3.UnitZ, Vector2.Zero);
        var indices = new List<uint>();
        void Quad(int first) { uint a = (uint)first; indices.AddRange([a, a + 1, a + 2, a, a + 2, a + 3]); }
        for (int spark = 0; spark < 64; spark++) Quad(spark * 4);
        for (int lane = 0; lane < 2; lane++) for (int node = 0; node < 48; node++) { uint a = (uint)(256 + lane * 98 + node * 2); indices.AddRange([a, a + 2, a + 1, a + 1, a + 2, a + 3]); }
        for (int first = 452; first < 468; first += 4) Quad(first);
        var ix = indices.ToArray(); using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan())); hash.AppendData(MemoryMarshal.AsBytes(ix.AsSpan()));
        return new(id, vertices, ix, Convert.ToHexStringLower(hash.GetHashAndReset()), "ImpactGeometry.CreateMesh");
    }
    public static RenderShaderDefinition Material()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var time = b.Uniform(TimeUniform, 0); var uv = g.Input<ShaderFloat2>("uv");
        Native(g, "impactMaterialMeta", ShaderValueType.Float4, [P("uv", ShaderValueType.Float2)],
            "float4(floor(uv.y*0.25),floor(uv.y*0.5)-floor(uv.y*0.25)*2.0,uv.x,uv.y-floor(uv.y*0.5)*2.0)", stage: ShaderStage.Fragment);
        var meta = Call<ShaderFloat4>(g, "impactMaterialMeta", ShaderValue.From(uv)); var clock = Clock(g, meta, ShaderStage.Fragment);
        Native(g, "impactMaterialAge", ShaderValueType.Float, [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("clock", ShaderValueType.Float4)], "time-clock.x-(meta.x==0.0?floor(meta.z*0.5)*0.0007:0.0)", stage: ShaderStage.Fragment);
        var age = Call<ShaderFloat>(g, "impactMaterialAge", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(clock));
        Native(g, "impactMaterialLocal", ShaderValueType.Float2, [P("meta", ShaderValueType.Float4)], "float2(meta.x==0.0?meta.z-floor(meta.z*0.5)*2.0:meta.z,meta.w)*2.0-1.0", stage: ShaderStage.Fragment);
        var local = Call<ShaderFloat2>(g, "impactMaterialLocal", ShaderValue.From(meta));
        Native(g, "impactMaterialEmission", ShaderValueType.Float3, [P("meta", ShaderValueType.Float4), P("local", ShaderValueType.Float2), P("age", ShaderValueType.Float)],
            "meta.x==0.0?(meta.y<0.5?float3(18.0,7.5,1.7):float3(8.0,13.0,21.0))*pow(saturate(1.0-age/(0.28+0.38*(0.5+0.5*sin(floor(meta.z*0.5)*4.31+0.7)))),1.1)*pow(saturate(1.0-abs(local.x)),0.45)*exp(-local.y*local.y*4.0):meta.x==1.0?(meta.y<0.5?float3(5.0,2.4,0.5):float3(1.0,4.5,8.0))*pow(saturate(1.0-age/0.24),1.8)*pow(saturate(1.0-abs(local.y)),0.65):meta.x==2.0?float3(30.0,27.0,20.0)*pow(saturate(1.0-age/0.095),2.0)*(exp(-dot(local,local)*12.0)+0.7*exp(-local.x*local.x*170.0-local.y*local.y*3.0)+0.7*exp(-local.y*local.y*170.0-local.x*local.x*3.0)):meta.x==3.0?float3(13.0,9.0,4.0)*pow(saturate(1.0-abs(local.x)),0.45)*pow(saturate(1.0-abs(local.y)),0.7):float3(0.0)", ShaderSemantic.LinearColor, ShaderStage.Fragment);
        var emission = Call<ShaderFloat3>(g, "impactMaterialEmission", ShaderValue.From(meta), ShaderValue.From(local), ShaderValue.From(age));
        var surface = new ShaderMaterialSurface(g.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor), g.Constant(0f), g.Constant(1f), emission,
            g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)) { LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        return b.BuildSurface("impactSurface", surface);
    }
    private static ShaderExpr<ShaderFloat4> Clock(ShaderGraphBuilder g, ShaderExpr<ShaderFloat4> meta, ShaderStage stage = ShaderStage.Compute)
    {
        Native(g, "impactClock", ShaderValueType.Float4, [P("meta", ShaderValueType.Float4)], "meta.y<0.5?float4(0.65,0.70,0.24,1.0):float4(3.0,0.70,0.24,1.0)", stage: stage);
        return Call<ShaderFloat4>(g, "impactClock", ShaderValue.From(meta));
    }
    private static void ValidateTime(float value) { if (!float.IsFinite(value) || value is < 0 or > 86400) throw new RenderContractException("IMPACT_TIME"); }
    private static void ValidateSpark(int value) { if (value is < 0 or >= 32) throw new RenderContractException("IMPACT_SPARK"); }
    private static ShaderNativeParameter P(string name, ShaderValueType type, ShaderSemantic semantic = ShaderSemantic.None) => new(name, type, semantic);
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression,
        ShaderSemantic semantic = ShaderSemantic.None, ShaderStage stage = ShaderStage.Compute)
        => g.EnsureNative(new(name, type, semantic, parameters, expression, [stage], ["float32"]) { Source = Source with { Symbol = name } });
    private static ShaderExpr<T> Call<T>(ShaderGraphBuilder g, string name, params ShaderValue[] args) where T : struct => g.Call<T>(name, Source, args);
    private static (ShaderExpr<ShaderFloat3> Right, ShaderExpr<ShaderFloat3> Up, ShaderExpr<ShaderFloat3> Normal) Basis(ShaderGraphBuilder g)
    {
        var center = RenderViewShader.Reconstruct(g, g.Constant(new Vector2(.5f)), g.Constant(.5f)).WorldPosition;
        var rightPoint = RenderViewShader.Reconstruct(g, g.Constant(new Vector2(.75f, .5f)), g.Constant(.5f)).WorldPosition;
        var upPoint = RenderViewShader.Reconstruct(g, g.Constant(new Vector2(.5f, .25f)), g.Constant(.5f)).WorldPosition;
        Native(g, "impactBasisDirection", ShaderValueType.Float3, [P("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "normalize(a-b)", ShaderSemantic.WorldDirection);
        var right = Call<ShaderFloat3>(g, "impactBasisDirection", ShaderValue.From(rightPoint), ShaderValue.From(center));
        var rawUp = Call<ShaderFloat3>(g, "impactBasisDirection", ShaderValue.From(upPoint), ShaderValue.From(center));
        Native(g, "impactBasisUp", ShaderValueType.Float3, [P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], "normalize(up-right*dot(up,right))", ShaderSemantic.WorldDirection);
        var up = Call<ShaderFloat3>(g, "impactBasisUp", ShaderValue.From(rawUp), ShaderValue.From(right));
        Native(g, "impactBasisNormal", ShaderValueType.Float3, [P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("incident", ShaderValueType.Float3, ShaderSemantic.WorldDirection)], "dot(cross(right,up),incident)<0.0?normalize(cross(right,up)):-normalize(cross(right,up))", ShaderSemantic.WorldNormal);
        var normal = Call<ShaderFloat3>(g, "impactBasisNormal", ShaderValue.From(right), ShaderValue.From(up), ShaderValue.From(RenderViewShader.IncidentDirection(g, center)));
        return (right, up, normal);
    }
}
