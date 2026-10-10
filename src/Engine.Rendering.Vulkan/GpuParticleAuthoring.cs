using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One bounded presentation-only burst. Structural values require a complete candidate.
/// The absolute clock is a value update. A cold owner, rewind or oversized gap starts a new burst.</summary>
public sealed record GpuParticleBurstOptions
{
    public int Capacity {get;init;}=2048;
    public int Seed {get;init;}=17;
    public Vector3 Origin {get;init;}=new(0,1,0);
    public float Speed {get;init;}=3;
    public Vector3 Gravity {get;init;}=new(0,-3,0);
    public float LifetimeSeconds {get;init;}=2;
    public float Radius {get;init;}=.025f;
    public float MaximumDeltaSeconds {get;init;}=.25f;
    /// <summary>Two state fields, four physical History buffers and generated/safe vertex streams.
    /// Excludes static mesh/index buffers, Material, attachments and renderer metadata.</summary>
    public long LogicalStateAndVertexBytes=>Capacity*352L;
    public RenderBufferExtent StateExtent=>new(Math.Min(Capacity,128),Math.Max(1,Capacity/128));
    public RenderBufferExtent VertexExtent=>new(Math.Min(Capacity*8,512),Math.Max(1,Capacity*8/512));
    /// <summary>Conservative analytical envelope, padded for float32 evaluation and rounded outward for the vertex guard.</summary>
    public RenderGeometryBounds Bounds
    {
        get { var r=new Vector3(Speed*LifetimeSeconds+Radius)+Vector3.Abs(Gravity)*(.5f*LifetimeSeconds*LifetimeSeconds);
            var margin=r*.00001f+new Vector3(.0001f);
            var minimum=Origin-r-margin;var maximum=Origin+r+margin;
            return new(new(MathF.BitDecrement(minimum.X),MathF.BitDecrement(minimum.Y),MathF.BitDecrement(minimum.Z)),
                new(MathF.BitIncrement(maximum.X),MathF.BitIncrement(maximum.Y),MathF.BitIncrement(maximum.Z))); }
    }
    public void Validate()
    {
        static bool F(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z);
        static bool R(float v,float a,float b)=>float.IsFinite(v)&&v>=a&&v<=b;
        if(Capacity is <8 or >16384||(Capacity&(Capacity-1))!=0||Seed is <0 or >1023||!F(Origin)||Origin.Length()>10000
            ||!F(Gravity)||Gravity.Length()>50||!R(Speed,0,50)||!R(LifetimeSeconds,.01f,10)||!R(Radius,.0001f,1)
            ||!R(MaximumDeltaSeconds,.0001f,1))throw new RenderContractException("GPU_PARTICLE_BURST_OPTIONS");
    }
}

/// <summary>RGBA position/age and velocity/last-clock state. No per-particle CPU updates or readback.
/// Constant acceleration is evaluated analytically from GPU-held age, without accumulated position integration error.
/// Geometry is four fixed tetrahedral vertices per slot; dead slots collapse to a point.</summary>
public sealed class GpuParticleBurstComposition
{
    public GpuParticleBurstOptions Options {get;}
    public RenderStorageBuffer Positions {get;}
    public RenderStorageBuffer Velocities {get;}
    public RenderStorageBuffer Vertices {get;}
    public string PassId {get;}
    public RenderShaderDefinition Shader {get;}
    public RenderShaderParameter<ShaderFloat> Time {get;}
    internal GpuParticleBurstComposition(GpuParticleBurstOptions options,RenderStorageBuffer positions,RenderStorageBuffer velocities,
        RenderStorageBuffer vertices,string passId,RenderShaderDefinition shader,RenderShaderParameter<ShaderFloat> time)
    {Options=options;Positions=positions;Velocities=velocities;Vertices=vertices;PassId=passId;Shader=shader;Time=time;}
    public RenderShaderDefinition WithTime(float seconds)
    {GpuParticleAuthoring.ValidateTime(seconds);return Shader.WithParameter(Time,seconds);}
}

/// <summary>Reusable typed Compute/History/Geometry composition. GPU state never becomes authoritative Simulation.</summary>
public static class GpuParticleAuthoring
{
    private static readonly ShaderSourceSpan Source=new("<GpuParticleAuthoring>");
    private static ShaderNativeParameter P(string name,ShaderValueType type)=>new(name,type);
    private static void Native(ShaderGraphBuilder g,string name,ShaderValueType type,ShaderNativeParameter[] args,string expression,
        ShaderStage stage=ShaderStage.Compute,ShaderSemantic semantic=ShaderSemantic.None)
        =>g.EnsureNative(new(name,type,semantic,args,expression,[stage],["float32"]){Source=Source with{Symbol=name}});
    internal static void ValidateTime(float time)
    {if(!float.IsFinite(time)||MathF.Abs(time)>86400)throw new RenderContractException("GPU_PARTICLE_CLOCK");}
    /// <summary>Register same-owner numerical state and its guarded fixed indexed vertex consumer.
    /// Evaluate constant-acceleration position and velocity analytically from GPU-held age.
    /// Same clock is bit-idempotent; a rewind/gap restarts at Origin, age zero. The first draw also starts at age zero.</summary>
    public static GpuParticleBurstComposition BuildBurst(RenderAuthoringComposer composer,string id,string meshId,
        GpuParticleBurstOptions? options=null,float initialTime=0)
    {
        ArgumentNullException.ThrowIfNull(composer);options??=new();options.Validate();ValidateTime(initialTime);
        RenderCompositionDeclaration.Id(id);if(id.Length>32)throw new RenderContractException("GPU_PARTICLE_ID");
        var r=composer.Resources;var e=options.StateExtent;
        var hp=r.NumericHistory(id+"-position-history",e,new(options.Origin,0));
        var hv=r.NumericHistory(id+"-velocity-history",e,new(0,0,0,-86401));
        var positions=r.StorageBuffer(id+"-positions",e);var velocities=r.StorageBuffer(id+"-velocities",e);
        var vertices=r.StorageBuffer(id+"-vertices",options.VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
        var uv=g.Input<ShaderFloat2>("uv");var time=b.HistoryClockUniform("particleTime",initialTime);
        var oldP=g.Sample(b.NumericHistory("particlePositionPrevious",hp,TextureFilter.Nearest),uv,g.Constant(0f));
        var oldV=g.Sample(b.NumericHistory("particleVelocityPrevious",hv,TextureFilter.Nearest),uv,g.Constant(0f));
        Native(g,"particleSlot",ShaderValueType.Float,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],
            "floor(uv.x*extent.x)+floor(uv.y*extent.y)*extent.x");
        var slot=g.Call<ShaderFloat>("particleSlot",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(e.Width,e.Height))));
        // Vectorized Wang32 hashes use independent salts for angle, radial speed and vertical speed.
        // Keep each pure expression within the existing 64-parenthesis Native contract.
        string bits="asuint(float3(slot+1.0))^(asuint(float3(seed+1.0))+uint3(17,31,53))";
        string mixed="("+bits+"^61)^("+bits+")>>16";
        string nine="("+mixed+")*9";
        string shifted=nine+"^"+nine+">>4";
        string multiplied="("+shifted+")*668265261";
        string hashed=multiplied+"^"+multiplied+">>15";
        Native(g,"particleRandom",ShaderValueType.Float3,[P("slot",ShaderValueType.Float),P("seed",ShaderValueType.Float)],
            "float3(("+hashed+")>>8)/16777216.0");
        var random=g.Call<ShaderFloat3>("particleRandom",Source,ShaderValue.From(slot),ShaderValue.From(g.Constant((float)options.Seed)));
        Native(g,"particleInitialVelocity",ShaderValueType.Float3,[P("random",ShaderValueType.Float3),P("speed",ShaderValueType.Float)],
            "float3(cos(random.x*6.28318531)*(.3+.7*random.y),.5+.5*random.z,sin(random.x*6.28318531)*(.3+.7*random.y))*speed*.7");
        var initial=g.Call<ShaderFloat3>("particleInitialVelocity",Source,ShaderValue.From(random),ShaderValue.From(g.Constant(options.Speed)));
        string reset="(v.w < -86400.0 || time < v.w || time-v.w > maximum)";
        string nextAge="min(life,p.w+(time-v.w))";
        var args=new[]{P("p",ShaderValueType.Float4),P("v",ShaderValueType.Float4),P("origin",ShaderValueType.Float3),P("initial",ShaderValueType.Float3),
            P("gravity",ShaderValueType.Float3),P("time",ShaderValueType.Float),P("life",ShaderValueType.Float),P("maximum",ShaderValueType.Float)};
        Native(g,"particlePositionAdvance",ShaderValueType.Float4,args,
            reset+"?float4(origin,0.0):(time==v.w?p:float4(origin+initial*("+nextAge+")+gravity*(.5*("+nextAge+")*("+nextAge+")),"+nextAge+"))");
        Native(g,"particleVelocityAdvance",ShaderValueType.Float4,args,
            reset+"?float4(initial,time):(time==v.w?v:float4(initial+gravity*("+nextAge+"),time))");
        var values=new[]{ShaderValue.From(oldP),ShaderValue.From(oldV),ShaderValue.From(g.Constant(options.Origin)),ShaderValue.From(initial),ShaderValue.From(g.Constant(options.Gravity)),
            ShaderValue.From(time.Expression),ShaderValue.From(g.Constant(options.LifetimeSeconds)),ShaderValue.From(g.Constant(options.MaximumDeltaSeconds))};
        var definition=b.BuildComputePair("particleBurstUpdate",new("positions",g.Call<ShaderFloat4>("particlePositionAdvance",Source,values)),
            new("velocities",g.Call<ShaderFloat4>("particleVelocityAdvance",Source,values)));
        composer.ComputePair(id+"-update",definition,new("positions",positions),new("velocities",velocities));
        r.StoreHistory(hp,positions);r.StoreHistory(hv,velocities);

        var expand=new RenderShaderBuilder(RenderShaderKind.Compute);var x=expand.Graph;var vertexUv=x.Input<ShaderFloat2>("uv");
        var ve=options.VertexExtent;
        Native(x,"particleVertexElement",ShaderValueType.Float,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],"floor(uv.x*extent.x)+floor(uv.y*extent.y)*extent.x");
        var element=x.Call<ShaderFloat>("particleVertexElement",Source,ShaderValue.From(vertexUv),ShaderValue.From(x.Constant(new Vector2(ve.Width,ve.Height))));
        Native(x,"particleStateUv",ShaderValueType.Float2,[P("element",ShaderValueType.Float),P("extent",ShaderValueType.Float2)],
            "(float2(floor(element/8.0)-extent.x*floor(element/(8.0*extent.x)),floor(floor(element/8.0)/extent.x))+.5)/extent");
        var stateUv=x.Call<ShaderFloat2>("particleStateUv",Source,ShaderValue.From(element),ShaderValue.From(x.Constant(new Vector2(e.Width,e.Height))));
        var state=x.Sample(expand.Buffer("particlePositions",positions,TextureFilter.Nearest),stateUv,x.Constant(0f));
        Native(x,"particleTetraCorner",ShaderValueType.Float3,[P("element",ShaderValueType.Float)],
            "((floor(element/2.0)-4.0*floor(element/8.0))==0.0?float3(1,1,1):(floor(element/2.0)-4.0*floor(element/8.0))==1.0?float3(-1,-1,1):(floor(element/2.0)-4.0*floor(element/8.0))==2.0?float3(-1,1,-1):float3(1,-1,-1))*.577350269");
        var corner=x.Call<ShaderFloat3>("particleTetraCorner",Source,ShaderValue.From(element));
        Native(x,"particleVertexRecord",ShaderValueType.Float4,[P("element",ShaderValueType.Float),P("p",ShaderValueType.Float4),P("corner",ShaderValueType.Float3),P("radius",ShaderValueType.Float),P("life",ShaderValueType.Float)],
            "frac(element*.5)==0.0?float4(p.xyz+corner*(p.w<life?radius:0.0),corner.x):float4(corner.yz,saturate(p.w/life),1.0)");
        var geometry=expand.Build("particleTetraVertices",x.Call<ShaderFloat4>("particleVertexRecord",Source,ShaderValue.From(element),ShaderValue.From(state),ShaderValue.From(corner),
            ShaderValue.From(x.Constant(options.Radius)),ShaderValue.From(x.Constant(options.LifetimeSeconds))));
        composer.Compute(id+"-expand",vertices,geometry);r.GeometryVertices(meshId,vertices,options.Bounds);
        return new(options,positions,velocities,vertices,"user-"+id+"-update",definition,time);
    }
    /// <summary>Static topology only. The GPU replaces Position/Normal/UV every draw.</summary>
    public static ForwardMesh CreateMesh(string meshId,GpuParticleBurstOptions? options=null)
    {
        options??=new();options.Validate();var vertices=new ForwardVertex[options.Capacity*4];var indices=new uint[options.Capacity*12];
        uint[] tetra=[0,2,1,0,1,3,0,3,2,1,2,3];
        for(int slot=0;slot<options.Capacity;slot++)
        {for(int v=0;v<4;v++)vertices[slot*4+v]=new(Vector3.Zero,Vector3.UnitY,Vector2.Zero);
            for(int i=0;i<12;i++)indices[slot*12+i]=(uint)(slot*4)+tetra[i];}
        string identity=$"particle-tetra-v1:{options.Capacity}:{meshId}";
        return new(meshId,vertices,indices,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity))),"GpuParticleAuthoring.CreateMesh");
    }
    /// <summary>Linear HDR emission with age fade in UV.x. Use an Additive material and CastShadow=false.</summary>
    public static RenderShaderDefinition EmissiveMaterial(Vector3 radiance)
    {
        if(!float.IsFinite(radiance.X)||!float.IsFinite(radiance.Y)||!float.IsFinite(radiance.Z)||radiance.X<0||radiance.Y<0||radiance.Z<0||radiance.Length()>10000)
            throw new RenderContractException("GPU_PARTICLE_RADIANCE");
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;var surface=b.MaterialSurface();var uv=g.Input<ShaderFloat2>("uv");
        Native(g,"particleAgeRadiance",ShaderValueType.Float3,[P("uv",ShaderValueType.Float2),new ShaderNativeParameter("radiance",ShaderValueType.Float3,ShaderSemantic.LinearColor)],
            "radiance*(1.0-saturate(uv.x))*(1.0-saturate(uv.x))",ShaderStage.Fragment,ShaderSemantic.LinearColor);
        return b.BuildSurface("particleEmissive",surface with{Emission=g.Call<ShaderFloat3>("particleAgeRadiance",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(radiance,ShaderSemantic.LinearColor))),
            LightingRadiance=g.Constant(Vector3.Zero,ShaderSemantic.LinearColor)});
    }
}
