using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxSlash;

/// <summary>Three finite authored sword sweeps. Their connected crescent strips and small detached sparks
/// are regenerated from the current clock on the GPU; this does not record an arbitrary weapon attachment.</summary>
public sealed class SlashRibbonDefinition
{
    public const int EventCount = 3;
    public const int Segments = 64;
    public const int VertexCount = 512;
    public const int SparkCount = 24;
    public const float TailSeconds = .22f;
    public const float SparkSeconds = .32f;
    public const float FinishedTime = 4.86f;
    public const string TimeUniform = "slashTime";
    private const int RibbonVertices = (Segments + 1) * 2;
    private const int SparkOffset = EventCount * RibbonVertices;
    private const int PaddingOffset = SparkOffset + SparkCount * 4;
    private static readonly ShaderSourceSpan Source = new("<SlashRibbonDefinition>");
    private static readonly Vector3 Pivot = new(0, 1.15f, 0);
    private readonly RenderShaderParameter<ShaderFloat> time;
    public RenderGeometryBounds Bounds { get; } = new(new(-2.05f, -.5f, -1.1f), new(2.05f, 3.15f, 1.1f));
    public RenderBufferExtent VertexExtent { get; } = new(256, 4);
    public RenderShaderDefinition Shader { get; }
    public string PassId { get; private set; } = "user-slash-vertices";
    public readonly record struct SlashPose(Vector3 Root, Vector3 Tip, Vector3 Normal);

    public SlashRibbonDefinition(float initialTime = 0)
    {
        ValidateTime(initialTime);
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        time = b.Uniform(TimeUniform, initialTime);
        var uv = g.Input<ShaderFloat2>("uv");
        Native(g, "slashElement", ShaderValueType.Float, [P("uv", ShaderValueType.Float2)],
            "floor(uv.x*256.0)+floor(uv.y*4.0)*256.0");
        var element = Call<ShaderFloat>(g, "slashElement", ShaderValue.From(uv));
        Native(g, "slashVertex", ShaderValueType.Float, [P("element", ShaderValueType.Float)], "floor(element*0.5)");
        var vertex = Call<ShaderFloat>(g, "slashVertex", ShaderValue.From(element));
        // Metadata: kind (crescent / spark / padding), event, tail fraction or spark index, edge or corner.
        Native(g, "slashMeta", ShaderValueType.Float4, [P("vertex", ShaderValueType.Float)],
            "vertex<390.0?float4(0.0,floor(vertex/130.0),floor((vertex-floor(vertex/130.0)*130.0)*0.5)/64.0,vertex-floor(vertex*0.5)*2.0):vertex<486.0?float4(1.0,floor(floor((vertex-390.0)*0.25)/8.0),floor((vertex-390.0)*0.25)-floor(floor((vertex-390.0)*0.25)/8.0)*8.0,vertex-390.0-floor((vertex-390.0)*0.25)*4.0):float4(2.0,0.0,0.0,0.0)");
        var meta = Call<ShaderFloat4>(g, "slashMeta", ShaderValue.From(vertex));
        Native(g, "slashEvent", ShaderValueType.Float, [P("meta", ShaderValueType.Float4)], "meta.y");
        var eventId = Call<ShaderFloat>(g, "slashEvent", ShaderValue.From(meta));
        var clock = Clock(g, eventId);
        Native(g, "slashBirth", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x==0.0?lerp(clamp(time,clock.x,clock.x+clock.y),min(clamp(time,clock.x,clock.x+clock.y),max(clock.x,time-clock.z)),meta.z):clock.x+0.025+meta.z*(clock.y-0.045)/7.0");
        var birth = Call<ShaderFloat>(g, "slashBirth", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(clock));
        Native(g, "slashMotion", ShaderValueType.Float,
            [P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "saturate((birth-clock.x)/clock.y)*saturate((birth-clock.x)/clock.y)*(3.0-2.0*saturate((birth-clock.x)/clock.y))");
        var motion = Call<ShaderFloat>(g, "slashMotion", ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "slashAngle", ShaderValueType.Float,
            [P("eventId", ShaderValueType.Float), P("motion", ShaderValueType.Float)],
            "eventId<0.5?2.65-2.41*motion:eventId<1.5?0.25+2.65*motion:-1.43+2.63*motion");
        var angle = Call<ShaderFloat>(g, "slashAngle", ShaderValue.From(eventId), ShaderValue.From(motion));
        Native(g, "slashPlaneU", ShaderValueType.Float3, [P("eventId", ShaderValueType.Float)],
            "eventId<0.5?float3(1.0,0.0,0.0):eventId<1.5?float3(0.707106781,-0.707106781,0.0):float3(0.707106781,0.707106781,0.0)", ShaderSemantic.WorldDirection);
        Native(g, "slashPlaneV", ShaderValueType.Float3, [P("eventId", ShaderValueType.Float)],
            "eventId<0.5?float3(0.0,0.957826285,0.287347886):eventId<1.5?float3(0.664463024,0.664463024,0.342020143):float3(-0.664463024,0.664463024,0.342020143)", ShaderSemantic.WorldDirection);
        var planeU = Call<ShaderFloat3>(g, "slashPlaneU", ShaderValue.From(eventId));
        var planeV = Call<ShaderFloat3>(g, "slashPlaneV", ShaderValue.From(eventId));
        Native(g, "slashRadial", ShaderValueType.Float3,
            [P("angle", ShaderValueType.Float), P("u", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "u*cos(angle)+v*sin(angle)", ShaderSemantic.WorldDirection);
        var radial = Call<ShaderFloat3>(g, "slashRadial", ShaderValue.From(angle), ShaderValue.From(planeU), ShaderValue.From(planeV));
        Native(g, "slashTip", ShaderValueType.Float3,
            [P("radial", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("clock", ShaderValueType.Float4)],
            "float3(0.0,1.15,0.0)+radial*clock.w", ShaderSemantic.WorldPosition);
        var tip = Call<ShaderFloat3>(g, "slashTip", ShaderValue.From(radial), ShaderValue.From(clock));
        Native(g, "slashAlive", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x==0.0?(time>=clock.x&&time<clock.x+clock.y+clock.z&&min(time,clock.x+clock.y)>max(clock.x,time-clock.z)?1.0:0.0):meta.x==1.0?(time>=birth&&time-birth<0.32?1.0:0.0):0.0");
        var alive = Call<ShaderFloat>(g, "slashAlive", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "slashWidth", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x==0.0?(meta.y<1.5?0.19:0.25)*pow(max(0.0,sin(3.141592653589793*meta.z)),0.6)*pow(saturate(1.0-(time-birth)/clock.z),0.22):0.018*pow(saturate(1.0-(time-birth)/0.32),0.4)");
        var width = Call<ShaderFloat>(g, "slashWidth", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "slashCorner", ShaderValueType.Float2, [P("meta", ShaderValueType.Float4)],
            "float2(meta.w==1.0||meta.w==2.0?1.0:0.0,meta.w>=2.0?1.0:0.0)");
        var corner = Call<ShaderFloat2>(g, "slashCorner", ShaderValue.From(meta));
        Native(g, "slashSparkVelocity", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("radial", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("angle", ShaderValueType.Float), P("u", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "radial*(0.65+0.35*sin(meta.z*2.17+meta.y))+(v*cos(angle)-u*sin(angle))*(meta.y<0.5?-1.0:1.0)*(1.4+0.6*sin(meta.z*4.31+meta.y))+float3(0.0,0.35+0.2*sin(meta.z*3.77),0.0)", ShaderSemantic.WorldDirection);
        var velocity = Call<ShaderFloat3>(g, "slashSparkVelocity", ShaderValue.From(meta), ShaderValue.From(radial), ShaderValue.From(angle), ShaderValue.From(planeU), ShaderValue.From(planeV));
        var basis = Basis(g);
        Native(g, "slashSparkAxis", ShaderValueType.Float3,
            [P("velocity", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "normalize(dot(right*dot(velocity,right)+up*dot(velocity,up),right*dot(velocity,right)+up*dot(velocity,up))>0.00000001?right*dot(velocity,right)+up*dot(velocity,up):right)", ShaderSemantic.WorldDirection);
        var axis = Call<ShaderFloat3>(g, "slashSparkAxis", ShaderValue.From(velocity), ShaderValue.From(basis.Right), ShaderValue.From(basis.Up));
        Native(g, "slashPosition", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("tip", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("radial", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                P("axis", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), P("corner", ShaderValueType.Float2),
                P("width", ShaderValueType.Float), P("alive", ShaderValueType.Float), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("velocity", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "alive>0.0?(meta.x==0.0?tip-radial*((1.0-meta.w)*width*2.0):tip+velocity*(time-birth)+float3(0.0,-1.5,0.0)*(time-birth)*(time-birth)+axis*((corner.x*2.0-1.0)*width*3.0)+normalize(cross(axis,normal))*((corner.y*2.0-1.0)*width*0.55)):float3(0.0)", ShaderSemantic.WorldPosition);
        var position = Call<ShaderFloat3>(g, "slashPosition", ShaderValue.From(meta), ShaderValue.From(tip), ShaderValue.From(radial), ShaderValue.From(axis), ShaderValue.From(basis.Normal),
            ShaderValue.From(corner), ShaderValue.From(width), ShaderValue.From(alive), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(velocity));
        Native(g, "slashNormal", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("u", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("facing", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "meta.x==0.0?normalize(cross(u,v)):facing", ShaderSemantic.WorldNormal);
        var normal = Call<ShaderFloat3>(g, "slashNormal", ShaderValue.From(meta), ShaderValue.From(planeU), ShaderValue.From(planeV), ShaderValue.From(basis.Normal));
        Native(g, "slashUv", ShaderValueType.Float2,
            [P("meta", ShaderValueType.Float4), P("corner", ShaderValueType.Float2)],
            "meta.x==0.0?float2(meta.z,meta.y*2.0+meta.w):meta.x==1.0?float2(meta.z*2.0+corner.x,6.0+meta.y*2.0+corner.y):float2(0.0,12.0)");
        var vertexUv = Call<ShaderFloat2>(g, "slashUv", ShaderValue.From(meta), ShaderValue.From(corner));
        Native(g, "slashPackVertex", ShaderValueType.Float4,
            [P("element", ShaderValueType.Float), P("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), P("uv", ShaderValueType.Float2)],
            "element-floor(element*0.5)*2.0<0.5?float4(position,normal.x):float4(normal.yz,uv)");
        Shader = b.Build("slashVertices", Call<ShaderFloat4>(g, "slashPackVertex", ShaderValue.From(element), ShaderValue.From(position), ShaderValue.From(normal), ShaderValue.From(vertexUv)));
    }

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
    public static float Start(int eventIndex) => eventIndex switch { 0 => .55f, 1 => 2.3f, 2 => 4.1f, _ => throw new RenderContractException("SLASH_EVENT") };
    public static float Duration(int eventIndex) => eventIndex switch { 0 => .22f, 1 => .24f, 2 => .28f, _ => throw new RenderContractException("SLASH_EVENT") };
    public static bool IsActive(float value, int eventIndex) { ValidateTime(value); return value >= Start(eventIndex) && value < Start(eventIndex) + Duration(eventIndex); }
    public static bool IsVisible(float value, int eventIndex) { ValidateTime(value); return value >= Start(eventIndex) && value < Start(eventIndex) + Duration(eventIndex) - .02f + SparkSeconds; }
    public static Vector3 EvaluatePath(float value, int eventIndex) => EvaluatePose(value, eventIndex).Tip;

    /// <summary>The CPU sword and GPU crescent share these finite authored planes and eased angular paths.</summary>
    public static SlashPose EvaluatePose(float value, int eventIndex)
    {
        ValidateTime(value);
        float progress = Math.Clamp((value - Start(eventIndex)) / Duration(eventIndex), 0, 1);
        float motion = progress * progress * (3 - 2 * progress);
        float angle = Angle(motion, eventIndex);
        var (u, v) = Plane(eventIndex);
        return new(Pivot, Pivot + (u * MathF.Cos(angle) + v * MathF.Sin(angle)) * Radius(eventIndex), Vector3.Normalize(Vector3.Cross(u, v)));
    }

    /// <summary>Independent CPU geometry diagnostic; the render producer still evaluates these vertices on the GPU.</summary>
    public static Vector3 EvaluateRibbon(float value, int eventIndex, int node, int edge)
    {
        ValidateTime(value);
        if (node is < 0 or > Segments || edge is < 0 or > 1) throw new RenderContractException("SLASH_NODE");
        float start = Start(eventIndex), end = start + Duration(eventIndex);
        float head = Math.Clamp(value, start, end), tail = Math.Min(head, Math.Max(start, value - TailSeconds));
        if (value < start || value >= end + TailSeconds || head <= tail) return Vector3.Zero;
        float fraction = (float)node / Segments, birth = head + (tail - head) * fraction;
        float width = (eventIndex < 2 ? .19f : .25f) * MathF.Pow(Math.Max(0, MathF.Sin(MathF.PI * fraction)), .6f)
            * MathF.Pow(Math.Clamp(1 - (value - birth) / TailSeconds, 0, 1), .22f);
        var pose = EvaluatePose(birth, eventIndex);
        return pose.Tip - Vector3.Normalize(pose.Tip - pose.Root) * ((1 - edge) * width * 2);
    }

    public ForwardMesh CreateMesh(string meshId)
    {
        var vertices = new ForwardVertex[VertexCount];
        var indices = new List<uint>(EventCount * Segments * 6 + SparkCount * 6);
        for (int eventIndex = 0; eventIndex < EventCount; eventIndex++)
        {
            int first = eventIndex * RibbonVertices;
            for (int node = 0; node <= Segments; node++) for (int edge = 0; edge < 2; edge++)
                vertices[first + node * 2 + edge] = new(Vector3.Zero, Vector3.UnitZ, new((float)node / Segments, eventIndex * 2 + edge));
            for (int node = 0; node < Segments; node++)
            {
                uint a = (uint)(first + node * 2);
                indices.AddRange([a, a + 2, a + 1, a + 1, a + 2, a + 3]);
            }
        }
        Vector2[] corners = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
        for (int spark = 0; spark < SparkCount; spark++)
        {
            int first = SparkOffset + spark * 4;
            for (int corner = 0; corner < 4; corner++)
                vertices[first + corner] = new(Vector3.Zero, Vector3.UnitZ, corners[corner] + new Vector2((spark % 8) * 2, 6 + spark / 8 * 2));
            uint a = (uint)first; indices.AddRange([a, a + 1, a + 2, a, a + 2, a + 3]);
        }
        for (int vertex = PaddingOffset; vertex < VertexCount; vertex++) vertices[vertex] = new(Vector3.Zero, Vector3.UnitZ, new(0, 12));
        var topology = indices.ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan())); hash.AppendData(MemoryMarshal.AsBytes(topology.AsSpan()));
        return new(meshId, vertices, topology, Convert.ToHexStringLower(hash.GetHashAndReset()), "SlashRibbonDefinition.CreateMesh");
    }

    /// <summary>White outer blade line, blue/violet inner edge and short white sparks. HDR additive coverage is applied once.</summary>
    public static RenderShaderDefinition Material()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var time = b.Uniform(TimeUniform, 0); var uv = g.Input<ShaderFloat2>("uv");
        Native(g, "slashMaterialMeta", ShaderValueType.Float4, [P("uv", ShaderValueType.Float2)],
            "float4(uv.y<6.0?0.0:uv.y<12.0?1.0:2.0,uv.y<6.0?floor(uv.y*0.5):floor(uv.y*0.5)-3.0,uv.x,uv.y-floor(uv.y*0.5)*2.0)", stage: ShaderStage.Fragment);
        var meta = Call<ShaderFloat4>(g, "slashMaterialMeta", ShaderValue.From(uv));
        Native(g, "slashMaterialEvent", ShaderValueType.Float, [P("meta", ShaderValueType.Float4)], "meta.y", stage: ShaderStage.Fragment);
        var eventId = Call<ShaderFloat>(g, "slashMaterialEvent", ShaderValue.From(meta));
        var clock = Clock(g, eventId, ShaderStage.Fragment);
        Native(g, "slashMaterialBirth", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x==0.0?lerp(clamp(time,clock.x,clock.x+clock.y),min(clamp(time,clock.x,clock.x+clock.y),max(clock.x,time-clock.z)),meta.z):clock.x+0.025+floor(meta.z*0.5)*(clock.y-0.045)/7.0", stage: ShaderStage.Fragment);
        var birth = Call<ShaderFloat>(g, "slashMaterialBirth", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(clock));
        Native(g, "slashMaterialAge", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "saturate((time-birth)/(meta.x==0.0?clock.z:0.32))", stage: ShaderStage.Fragment);
        var age = Call<ShaderFloat>(g, "slashMaterialAge", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "slashMaterialAlive", ShaderValueType.Float,
            [P("meta", ShaderValueType.Float4), P("time", ShaderValueType.Float), P("birth", ShaderValueType.Float), P("clock", ShaderValueType.Float4)],
            "meta.x==0.0?(time>=clock.x&&time<clock.x+clock.y+clock.z&&min(time,clock.x+clock.y)>max(clock.x,time-clock.z)?1.0:0.0):meta.x==1.0?(time>=birth&&time-birth<0.32?1.0:0.0):0.0", stage: ShaderStage.Fragment);
        var alive = Call<ShaderFloat>(g, "slashMaterialAlive", ShaderValue.From(meta), ShaderValue.From(time.Expression), ShaderValue.From(birth), ShaderValue.From(clock));
        Native(g, "slashMaterialColor", ShaderValueType.Float3, [P("meta", ShaderValueType.Float4)],
            "meta.y<0.5?float3(0.035,0.4,1.0):meta.y<1.5?float3(0.5,0.055,1.0):float3(0.14,0.65,1.0)", ShaderSemantic.LinearColor, ShaderStage.Fragment);
        var color = Call<ShaderFloat3>(g, "slashMaterialColor", ShaderValue.From(meta));
        Native(g, "slashMaterialLocal", ShaderValueType.Float2, [P("meta", ShaderValueType.Float4)],
            "float2(meta.z-floor(meta.z*0.5)*2.0,meta.w)*2.0-1.0", stage: ShaderStage.Fragment);
        var local = Call<ShaderFloat2>(g, "slashMaterialLocal", ShaderValue.From(meta));
        Native(g, "slashMaterialEmission", ShaderValueType.Float3,
            [P("meta", ShaderValueType.Float4), P("local", ShaderValueType.Float2), P("color", ShaderValueType.Float3, ShaderSemantic.LinearColor), P("age", ShaderValueType.Float), P("alive", ShaderValueType.Float)],
            "alive*(meta.x==0.0?(color*5.0*pow(saturate(meta.w),0.45)+float3(0.85,0.94,1.0)*14.0*exp(-(meta.w-0.84)*(meta.w-0.84)*220.0))*pow(saturate(sin(3.141592653589793*meta.w)),0.65)*pow(1.0-age,0.9)*(0.94+0.06*sin(meta.z*42.0+meta.y*2.0)):(color*7.0+float3(0.88,0.96,1.0)*14.0)*exp(-local.x*local.x*3.0-local.y*local.y*6.0)*pow(saturate(1.0-abs(local.x)),0.7)*pow(saturate(1.0-abs(local.y)),0.7)*pow(1.0-age,0.75))",
            ShaderSemantic.LinearColor, ShaderStage.Fragment);
        var emission = Call<ShaderFloat3>(g, "slashMaterialEmission", ShaderValue.From(meta), ShaderValue.From(local), ShaderValue.From(color), ShaderValue.From(age), ShaderValue.From(alive));
        var surface = new ShaderMaterialSurface(g.Compose(g.Constant(Vector3.Zero, ShaderSemantic.LinearColor), g.Constant(1f)), g.Constant(0f), g.Constant(1f),
            emission, g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)) { LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        return b.BuildSurface("slashSurface", surface);
    }

    private static float Radius(int eventIndex) => eventIndex switch { 0 => 1.28f, 1 => 1.28f, 2 => 1.42f, _ => throw new RenderContractException("SLASH_EVENT") };
    private static float Angle(float motion, int eventIndex) => eventIndex switch { 0 => 2.65f - 2.41f * motion, 1 => .25f + 2.65f * motion, 2 => -1.43f + 2.63f * motion, _ => throw new RenderContractException("SLASH_EVENT") };
    private static (Vector3 U, Vector3 V) Plane(int eventIndex) => eventIndex switch {
        0 => (Vector3.UnitX, new(0, .957826285f, .287347886f)),
        1 => (new(.707106781f, -.707106781f, 0), new(.664463024f, .664463024f, .342020143f)),
        2 => (new(.707106781f, .707106781f, 0), new(-.664463024f, .664463024f, .342020143f)),
        _ => throw new RenderContractException("SLASH_EVENT") };
    private static ShaderExpr<ShaderFloat4> Clock(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> eventId, ShaderStage stage = ShaderStage.Compute)
    {
        string name = stage == ShaderStage.Fragment ? "slashMaterialClock" : "slashClock";
        Native(g, name, ShaderValueType.Float4, [P("eventId", ShaderValueType.Float)],
            "eventId<0.5?float4(0.55,0.22,0.22,1.28):eventId<1.5?float4(2.3,0.24,0.22,1.28):float4(4.1,0.28,0.22,1.42)", stage: stage);
        return Call<ShaderFloat4>(g, name, ShaderValue.From(eventId));
    }
    private static void ValidateTime(float value) { if (!float.IsFinite(value) || value is < 0 or > 86400) throw new RenderContractException("SLASH_TIME"); }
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
        Native(g, "slashBasisDirection", ShaderValueType.Float3,
            [P("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition), P("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "normalize(a-b)", ShaderSemantic.WorldDirection);
        var right = Call<ShaderFloat3>(g, "slashBasisDirection", ShaderValue.From(rightPoint), ShaderValue.From(center));
        var rawUp = Call<ShaderFloat3>(g, "slashBasisDirection", ShaderValue.From(upPoint), ShaderValue.From(center));
        Native(g, "slashBasisUp", ShaderValueType.Float3,
            [P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "normalize(up-right*dot(up,right))", ShaderSemantic.WorldDirection);
        var up = Call<ShaderFloat3>(g, "slashBasisUp", ShaderValue.From(rawUp), ShaderValue.From(right));
        Native(g, "slashBasisNormal", ShaderValueType.Float3,
            [P("right", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("up", ShaderValueType.Float3, ShaderSemantic.WorldDirection), P("incident", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "dot(cross(right,up),incident)<0.0?normalize(cross(right,up)):-normalize(cross(right,up))", ShaderSemantic.WorldNormal);
        var normal = Call<ShaderFloat3>(g, "slashBasisNormal", ShaderValue.From(right), ShaderValue.From(up), ShaderValue.From(RenderViewShader.IncidentDirection(g, center)));
        return (right, up, normal);
    }
}
