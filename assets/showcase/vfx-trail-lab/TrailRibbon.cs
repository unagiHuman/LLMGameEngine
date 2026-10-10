using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxTrail;

/// <summary>Two connected camera-facing ribbons, their small heads and detached sparks in one additive mesh.
/// A finite authored path is evaluated on the GPU at the age of each ribbon node; this is not an attachment history.</summary>
public sealed class TrailRibbonDefinition
{
    public const int Segments = 80;
    public const int VertexCount = 512;
    public const int SparkCount = 24;
    public const float StartTime = .45f;
    public const float EndTime = 4.65f;
    public const float TailSeconds = 1.05f;
    public const float FinishedTime = 5.7f;
    public const string TimeUniform = "trailTime";
    private const int RibbonVertices = (Segments + 1) * 2;
    private const int HeadOffset = RibbonVertices * 2;
    private const int SparkOffset = HeadOffset + 8;
    private const int PaddingOffset = SparkOffset + SparkCount * 4;
    private static readonly ShaderSourceSpan Source = new("<TrailRibbonDefinition>");
    private readonly RenderShaderParameter<ShaderFloat> time;
    public RenderGeometryBounds Bounds { get; } = new(new(-1.6f, -.15f, -1.2f), new(1.6f, 2.2f, 1.2f));
    public RenderBufferExtent VertexExtent { get; } = new(256, 4);
    public RenderShaderDefinition Shader { get; }
    /// <summary>The inspected pass ID, assigned when Compose declares the vertex producer.</summary>
    public string PassId { get; private set; } = "user-trail-vertices";

    public TrailRibbonDefinition(float initialTime = 0)
    {
        ValidateTime(initialTime);
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        time = b.Uniform(TimeUniform, initialTime);
        var clock = g.Constant(new Vector4(StartTime, EndTime, TailSeconds, 16));
        var phase = g.Constant(new Vector2(-.75f * MathF.PI, MathF.Tau * 1.4f));
        var uv = g.Input<ShaderFloat2>("uv");
        Native(g, "trailElement", ShaderValueType.Float,
            [P("uv", ShaderValueType.Float2)], "floor(uv.x*256.0)+floor(uv.y*4.0)*256.0");
        var element = Call<ShaderFloat>(g, "trailElement", ShaderValue.From(uv));
        Native(g, "trailVertexIndex", ShaderValueType.Float,
            [P("element", ShaderValueType.Float)], "floor(element*0.5)");
        var vertex = Call<ShaderFloat>(g, "trailVertexIndex", ShaderValue.From(element));
        // Metadata is kind, lane, node fraction/local spark index, side/quad corner.
        Native(g, "trailVertexMeta", ShaderValueType.Float4, [P("vertex", ShaderValueType.Float)],
            "vertex<324.0?float4(0.0,floor(vertex/162.0),floor((vertex-floor(vertex/162.0)*162.0)*0.5)/80.0,vertex-floor(vertex*0.5)*2.0):vertex<332.0?float4(1.0,floor((vertex-324.0)*0.25),0.0,vertex-324.0-floor((vertex-324.0)*0.25)*4.0):vertex<428.0?float4(2.0,floor(floor((vertex-332.0)*0.25)/12.0),floor((vertex-332.0)*0.25)-floor(floor((vertex-332.0)*0.25)/12.0)*12.0,vertex-332.0-floor((vertex-332.0)*0.25)*4.0):float4(3.0,0.0,0.0,0.0)");
        var meta = Call<ShaderFloat4>(g, "trailVertexMeta", ShaderValue.From(vertex));
        Native(g, "trailBirth", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x==0.0?lerp(clamp(time,clock.x,clock.y),min(clamp(time,clock.x,clock.y),max(clock.x,time-clock.z)),meta.z):meta.x==2.0?clock.x+(floor(max(0.0,min(time,clock.y)-clock.x)*clock.w)-meta.z)/clock.w:clamp(time,clock.x,clock.y)");
        var birth = Call<ShaderFloat>(g, "trailBirth", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(clock));
        Native(g, "trailPathU", ShaderValueType.Float,
            [P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)], "saturate((birth-clock.x)/(clock.y-clock.x))");
        var u = Call<ShaderFloat>(g, "trailPathU", ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "trailPath", ShaderValueType.Float3,
            [P("u", ShaderValueType.Float), P("meta", ShaderValueType.Float4), P("phase", ShaderValueType.Float2)],
            "float3(1.12*cos(phase.x+phase.y*u+meta.y*3.141592653589793),0.62+1.03*u+0.12*sin(3.141592653589793*u),0.65*sin(phase.x+phase.y*u+meta.y*3.141592653589793))", ShaderSemantic.WorldPosition);
        var center = Call<ShaderFloat3>(g, "trailPath", ShaderValue.From(u), ShaderValue.From(meta), ShaderValue.From(phase));
        Native(g, "trailTangent", ShaderValueType.Float3,
            [P("u", ShaderValueType.Float), P("meta", ShaderValueType.Float4), P("phase", ShaderValueType.Float2)],
            "normalize(float3(-1.12*sin(phase.x+phase.y*u+meta.y*3.141592653589793)*phase.y,1.03+0.12*3.141592653589793*cos(3.141592653589793*u),0.65*cos(phase.x+phase.y*u+meta.y*3.141592653589793)*phase.y))", ShaderSemantic.WorldDirection);
        var tangent = Call<ShaderFloat3>(g, "trailTangent", ShaderValue.From(u), ShaderValue.From(meta), ShaderValue.From(phase));
        Native(g, "trailSide", ShaderValueType.Float3,
            [P("tangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("incident", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "normalize(dot(cross(tangent,incident),cross(tangent,incident))>0.00000001?cross(tangent,incident):(abs(tangent.y)<0.9?cross(tangent,float3(0.0,1.0,0.0)):cross(tangent,float3(1.0,0.0,0.0))))", ShaderSemantic.WorldDirection);
        var side = Call<ShaderFloat3>(g, "trailSide", ShaderValue.From(tangent), ShaderValue.From(RenderViewShader.IncidentDirection(g, center)));
        var basis = Basis(g);
        Native(g, "trailCorner", ShaderValueType.Float2, [P("meta", ShaderValueType.Float4)],
            "float2(meta.w==1.0||meta.w==2.0?1.0:0.0,meta.w>=2.0?1.0:0.0)");
        var corner = Call<ShaderFloat2>(g, "trailCorner", ShaderValue.From(meta));
        Native(g, "trailAlive", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x==0.0?(time>=clock.x&&time<clock.y+clock.z&&min(time,clock.y)>max(clock.x,time-clock.z)?1.0:0.0):meta.x==1.0?(time>=clock.x&&time<clock.y+0.18?1.0:0.0):meta.x==2.0?(birth>=clock.x&&birth<=clock.y&&time>=birth&&time-birth<0.75?1.0:0.0):0.0");
        var alive = Call<ShaderFloat>(g, "trailAlive", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "trailRadius", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x==0.0?0.05*pow(saturate(1.0-(time-birth)/clock.z),0.65)*pow(saturate(1.0-meta.z),0.25):meta.x==1.0?(0.065+0.01*meta.y)*(1.0-smoothstep(clock.y,clock.y+0.18,time)):0.018*pow(saturate(1.0-(time-birth)/0.75),0.7)");
        var radius = Call<ShaderFloat>(g, "trailRadius", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "trailPosition", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("side", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("corner", ShaderValueType.Float2),
                P("radius", ShaderValueType.Float), P("alive", ShaderValueType.Float), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "alive>0.0?(meta.x==0.0?center+side*((meta.w*2.0-1.0)*radius):center+(right*(corner.x*2.0-1.0)+up*(corner.y*2.0-1.0))*radius+(meta.x==2.0?float3(sin((meta.z+1.0)*2.73+(birth-clock.x)*3.0+meta.y),0.45+0.45*sin((meta.z+1.0)*4.91+meta.y),sin((meta.z+1.0)*3.61+meta.y))*(0.18*(time-birth)/0.75):float3(0.0))):float3(0.0)", ShaderSemantic.WorldPosition);
        var position = Call<ShaderFloat3>(g, "trailPosition", ShaderValue.From(meta), ShaderValue.From(center), ShaderValue.From(side), ShaderValue.From(basis.Right),
            ShaderValue.From(basis.Up), ShaderValue.From(corner), ShaderValue.From(radius), ShaderValue.From(alive), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "trailNormal", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("tangent", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("side", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("facing", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "meta.x==0.0?normalize(cross(tangent,side)):meta.x<3.0?facing:float3(0.0,0.0,1.0)", ShaderSemantic.WorldNormal);
        var normal = Call<ShaderFloat3>(g, "trailNormal", ShaderValue.From(meta), ShaderValue.From(tangent), ShaderValue.From(side), ShaderValue.From(basis.Normal));
        Native(g, "trailUv", ShaderValueType.Float2, [P("meta", ShaderValueType.Float4), P("corner", ShaderValueType.Float2)],
            "meta.x==0.0?float2(meta.z,meta.y*2.0+meta.w):meta.x==1.0?float2(corner.x,4.0+meta.y*2.0+corner.y):meta.x==2.0?float2(meta.z*2.0+corner.x,8.0+meta.y*2.0+corner.y):float2(0.0,12.0)");
        var vertexUv = Call<ShaderFloat2>(g, "trailUv", ShaderValue.From(meta), ShaderValue.From(corner));
        Native(g, "trailPackVertex", ShaderValueType.Float4,
            [P("element", ShaderValueType.Float), P("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), P("uv", ShaderValueType.Float2)],
            "element-floor(element*0.5)*2.0<0.5?float4(position,normal.x):float4(normal.yz,uv)");
        Shader = b.Build("trailVertices", Call<ShaderFloat4>(g, "trailPackVertex", ShaderValue.From(element), ShaderValue.From(position), ShaderValue.From(normal), ShaderValue.From(vertexUv)));
    }

    /// <summary>Declare one EveryFrame retained producer and the existing generated-geometry guard.</summary>
    public RenderStorageBuffer Compose(RenderAuthoringComposer composer, string id, string meshId)
    {
        ArgumentNullException.ThrowIfNull(composer);
        var vertices = composer.Resources.StorageBuffer(id + "-vertices", VertexExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        composer.Compute(id + "-vertices", vertices, Shader);
        composer.Resources.GeometryVertices(meshId, vertices, Bounds);
        PassId = "user-" + id + "-vertices";
        return vertices;
    }

    public RenderShaderDefinition WithTime(float value) { ValidateTime(value); return Shader.WithParameter(time, value); }

    /// <summary>CPU diagnostic for one authored path; particle/vertex evaluation remains GPU-side.</summary>
    public static Vector3 EvaluatePath(float birth, int lane)
    {
        ValidateTime(birth);
        if (lane is < 0 or > 1) throw new RenderContractException("TRAIL_PATH_LANE");
        float u = Math.Clamp((birth - StartTime) / (EndTime - StartTime), 0, 1);
        float angle = -.75f * MathF.PI + MathF.Tau * 1.4f * u + lane * MathF.PI;
        return new(1.12f * MathF.Cos(angle), .62f + 1.03f * u + .12f * MathF.Sin(MathF.PI * u), .65f * MathF.Sin(angle));
    }

    public ForwardMesh CreateMesh(string meshId)
    {
        var vertices = new ForwardVertex[VertexCount]; var indices = new List<uint>(Segments * 12 + (SparkCount + 2) * 6);
        for (int lane = 0; lane < 2; lane++)
        {
            int first = lane * RibbonVertices;
            for (int node = 0; node <= Segments; node++) for (int side = 0; side < 2; side++)
                vertices[first + node * 2 + side] = new(Vector3.Zero, Vector3.UnitZ, new((float)node / Segments, lane * 2 + side));
            for (int node = 0; node < Segments; node++)
            {
                uint a = (uint)(first + node * 2);
                indices.AddRange([a, a + 2, a + 1, a + 1, a + 2, a + 3]);
            }
        }
        Vector2[] corners = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
        void Quad(int first, float uOffset, float vOffset)
        {
            for (int corner = 0; corner < 4; corner++) vertices[first + corner] = new(Vector3.Zero, Vector3.UnitZ, corners[corner] + new Vector2(uOffset, vOffset));
            uint a = (uint)first; indices.AddRange([a, a + 1, a + 2, a, a + 2, a + 3]);
        }
        for (int lane = 0; lane < 2; lane++) Quad(HeadOffset + lane * 4, 0, 4 + lane * 2);
        for (int spark = 0; spark < SparkCount; spark++) Quad(SparkOffset + spark * 4, (spark % 12) * 2, 8 + spark / 12 * 2);
        for (int vertex = PaddingOffset; vertex < VertexCount; vertex++) vertices[vertex] = new(Vector3.Zero, Vector3.UnitZ, new(0, 12));
        var triangleIndices = indices.ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan())); hash.AppendData(MemoryMarshal.AsBytes(triangleIndices.AsSpan()));
        return new(meshId, vertices, triangleIndices, Convert.ToHexStringLower(hash.GetHashAndReset()), "TrailRibbonDefinition.CreateMesh");
    }

    /// <summary>Unlit additive HDR emission. Coverage is folded into radiance once; ordinary Surface ABI preserves opaque depth.</summary>
    public static RenderShaderDefinition Material()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var time = b.Uniform(TimeUniform, 0); var uv = g.Input<ShaderFloat2>("uv");
        var clock = g.Constant(new Vector4(StartTime, EndTime, TailSeconds, 16));
        Native(g, "trailMaterialMeta", ShaderValueType.Float4, [P("uv", ShaderValueType.Float2)],
            "float4(floor(uv.y*0.5),floor(uv.y*0.5)-floor(floor(uv.y*0.5)*0.5)*2.0,uv.x,uv.y-floor(uv.y*0.5)*2.0)", stage: ShaderStage.Fragment);
        var meta = Call<ShaderFloat4>(g, "trailMaterialMeta", ShaderValue.From(uv));
        Native(g, "trailMaterialBirth", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x<2.0?lerp(clamp(time,clock.x,clock.y),min(clamp(time,clock.x,clock.y),max(clock.x,time-clock.z)),meta.z):meta.x<4.0?clamp(time,clock.x,clock.y):clock.x+(floor(max(0.0,min(time,clock.y)-clock.x)*clock.w)-floor(meta.z*0.5))/clock.w", stage: ShaderStage.Fragment);
        var birth = Call<ShaderFloat>(g, "trailMaterialBirth", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(clock));
        Native(g, "trailMaterialLocal", ShaderValueType.Float2, [P("meta", ShaderValueType.Float4)],
            "float2(meta.x>=4.0?meta.z-floor(meta.z*0.5)*2.0:meta.z,meta.w)*2.0-1.0", stage: ShaderStage.Fragment);
        var local = Call<ShaderFloat2>(g, "trailMaterialLocal", ShaderValue.From(meta));
        Native(g, "trailMaterialAge", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "saturate((time-birth)/(meta.x<2.0?clock.z:0.75))", stage: ShaderStage.Fragment);
        var age = Call<ShaderFloat>(g, "trailMaterialAge", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "trailMaterialAlive", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x<2.0?(time>=clock.x&&time<clock.y+clock.z&&min(time,clock.y)>max(clock.x,time-clock.z)?1.0:0.0):meta.x<4.0?(time>=clock.x&&time<clock.y+0.18?1.0-smoothstep(clock.y,clock.y+0.18,time):0.0):meta.x<6.0?(birth>=clock.x&&birth<=clock.y&&time>=birth&&time-birth<0.75?1.0:0.0):0.0", stage: ShaderStage.Fragment);
        var alive = Call<ShaderFloat>(g, "trailMaterialAlive", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "trailMaterialColor", ShaderValueType.Float3, [P("meta", ShaderValueType.Float4)],
            "meta.y<0.5?float3(0.045,0.62,1.0):float3(0.65,0.085,1.0)", ShaderSemantic.LinearColor, ShaderStage.Fragment);
        var color = Call<ShaderFloat3>(g, "trailMaterialColor", ShaderValue.From(meta));
        Native(g, "trailMaterialEmission", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("local", ShaderValueType.Float2), P("color", ShaderValueType.Float3, ShaderSemantic.LinearColor),
                P("age", ShaderValueType.Float), P("alive", ShaderValueType.Float), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "alive*(meta.x<2.0?(color*4.0+float3(0.85,0.94,1.0)*12.0*exp(-local.y*local.y*90.0))*pow(saturate(1.0-abs(local.y)),1.4)*pow(1.0-age,0.65)*(0.88+0.12*sin((birth-clock.x)*30.0-time*9.0+meta.y*3.141592653589793)):meta.x<4.0?(color*7.0*exp(-dot(local,local)*5.0)+float3(0.85,0.94,1.0)*17.0*exp(-dot(local,local)*36.0))*pow(saturate(1.0-dot(local,local)),2.0):(color*8.0+float3(0.85,0.94,1.0)*9.0*exp(-dot(local,local)*20.0))*exp(-dot(local,local)*5.0)*pow(saturate(1.0-dot(local,local)),2.0)*pow(1.0-age,0.6))",
            ShaderSemantic.LinearColor, ShaderStage.Fragment);
        var emission = Call<ShaderFloat3>(g, "trailMaterialEmission", ShaderValue.From(meta), ShaderValue.From(local), ShaderValue.From(color), ShaderValue.From(age),
            ShaderValue.From(alive), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        var surface = new ShaderMaterialSurface(g.Compose(g.Constant(Vector3.Zero, ShaderSemantic.LinearColor), g.Constant(1f)), g.Constant(0f), g.Constant(1f),
            emission, g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)) { LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        return b.BuildSurface("trailSurface", surface);
    }

    private static void ValidateTime(float value)
    { if (!float.IsFinite(value) || value is < 0 or > 86400) throw new RenderContractException("TRAIL_TIME"); }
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
        Native(g, "trailBasisDirection", ShaderValueType.Float3,
            [P("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "normalize(a-b)", ShaderSemantic.WorldDirection);
        var right = Call<ShaderFloat3>(g, "trailBasisDirection", ShaderValue.From(rightPoint), ShaderValue.From(center));
        var rawUp = Call<ShaderFloat3>(g, "trailBasisDirection", ShaderValue.From(upPoint), ShaderValue.From(center));
        Native(g, "trailBasisUp", ShaderValueType.Float3,
            [P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "normalize(up-right*dot(up,right))", ShaderSemantic.WorldDirection);
        var up = Call<ShaderFloat3>(g, "trailBasisUp", ShaderValue.From(rawUp), ShaderValue.From(right));
        Native(g, "trailBasisNormal", ShaderValueType.Float3,
            [P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("incident", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "dot(cross(right,up),incident)<0.0?normalize(cross(right,up)):-normalize(cross(right,up))", ShaderSemantic.WorldNormal);
        var normal = Call<ShaderFloat3>(g, "trailBasisNormal", ShaderValue.From(right), ShaderValue.From(up), ShaderValue.From(RenderViewShader.IncidentDirection(g, center)));
        return (right, up, normal);
    }
}
