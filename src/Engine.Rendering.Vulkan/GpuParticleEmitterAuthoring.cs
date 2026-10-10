using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Finite ring emission. Replacing the oldest scheduled birth is explicit; no atomic/dead list or indirect draw.</summary>
public sealed record GpuParticleEmitterOptions
{
    public const int MaximumSections=16,MaximumOrdinal=16777215;
    public const string OverflowPolicy="replace-oldest-scheduled",RestartPolicy="reconstruct-finite-timeline";
    public int Capacity {get;init;}=2048;
    public int Seed {get;init;}=17;
    public float Rate {get;init;}=256;
    public float LifetimeSeconds {get;init;}=2;
    public float Radius {get;init;}=.02f;
    public float MaximumDeltaSeconds {get;init;}=.25f;
    /// <summary>Opt in to one interleaved birth/velocity History plus the accepted packet History.
    /// The current birth and velocity buffers remain separate; packing adds one Compute pass.</summary>
    public bool PackStateHistory {get;init;}
    public Vector3 Origin {get;init;}=new(0,1,0);
    public Vector3 OriginMinimum {get;init;}=new(-4,0,-4);
    public Vector3 OriginMaximum {get;init;}=new(4,5,4);
    public Vector3 SpawnExtent {get;init;}=Vector3.Zero;
    public Vector3 Velocity {get;init;}=new(0,2,0);
    public Vector3 VelocitySpread {get;init;}=new(2,1,2);
    public Vector3 Gravity {get;init;}=new(0,-3,0);
    /// <summary>Opt-in immutable world-axis offset evaluated at each scheduled birth clock.
    /// Section Origin remains an additive translation; null retains the legacy generated Source and snapshot format.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GpuParticleBirthPathOptions? BirthPath {get;init;}
    public RenderBufferExtent StateExtent=>new(Math.Min(Capacity,128),Math.Max(1,Capacity/128));
    public RenderBufferExtent PackedStateExtent=>new(StateExtent.Width*2,StateExtent.Height);
    public RenderBufferExtent VertexExtent=>new(Math.Min(Capacity*8,512),Math.Max(1,Capacity*8/512));
    public long LogicalStateAndVertexBytes=>Capacity*(PackStateHistory?384L:352L)+3072;
    internal static bool Finite(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z);
    public bool ContainsOrigin(Vector3 origin)=>Finite(origin)&&origin.X>=OriginMinimum.X&&origin.Y>=OriginMinimum.Y&&origin.Z>=OriginMinimum.Z
        &&origin.X<=OriginMaximum.X&&origin.Y<=OriginMaximum.Y&&origin.Z<=OriginMaximum.Z;
    public void Validate()
    {
        static bool R(float f,float lo,float hi)=>float.IsFinite(f)&&f>=lo&&f<=hi;
        if(Capacity is <8 or >16384||(Capacity&(Capacity-1))!=0||Seed is <0 or >1023||!R(Rate,0,16384)
            ||!R(LifetimeSeconds,.01f,10)||!R(Radius,.0001f,1)||!R(MaximumDeltaSeconds,.0001f,1)
            ||!Finite(OriginMinimum)||!Finite(OriginMaximum)||OriginMinimum.Length()>10000||OriginMaximum.Length()>10000
            ||!ContainsOrigin(Origin)||!Finite(SpawnExtent)||SpawnExtent.X<0||SpawnExtent.Y<0||SpawnExtent.Z<0||SpawnExtent.Length()>100
            ||!Finite(Velocity)||!Finite(VelocitySpread)||VelocitySpread.X<0||VelocitySpread.Y<0||VelocitySpread.Z<0
            ||(Vector3.Abs(Velocity)+VelocitySpread).Length()>50||!Finite(Gravity)||Gravity.Length()>50)
            throw new RenderContractException("GPU_EMITTER_OPTIONS");
        BirthPath?.Validate();
    }
    public RenderGeometryBounds Bounds
    {
        get{var r=SpawnExtent+(Vector3.Abs(Velocity)+VelocitySpread)*LifetimeSeconds+Vector3.Abs(Gravity)*(.5f*LifetimeSeconds*LifetimeSeconds)+new Vector3(Radius);
            var pad=r*.00001f+new Vector3(.0001f);var lo=OriginMinimum-r-pad;var hi=OriginMaximum+r+pad;
            if(BirthPath is{} path)
            {
                var offset=path.OffsetBounds;
                // Preserve the canonical dead point and the old origin envelope as well as all live path offsets.
                lo=Vector3.Min(lo,OriginMinimum+offset.Minimum-r-pad);
                hi=Vector3.Max(hi,OriginMaximum+offset.Maximum+r+pad);
            }
            return new(new(MathF.BitDecrement(lo.X),MathF.BitDecrement(lo.Y),MathF.BitDecrement(lo.Z)),new(MathF.BitIncrement(hi.X),MathF.BitIncrement(hi.Y),MathF.BitIncrement(hi.Z)));}
    }
}

/// <summary>Versioned V2 birth layout: xyz birth-origin / w birth-clock; xyz initial-velocity / w ordinal+1.
/// The packet contains accepted clock, epoch, kill cursor and at most sixteen finite sections.</summary>
public sealed class GpuParticleEmitterComposition
{
    public GpuParticleEmitterOptions Options {get;}
    public RenderStorageBuffer Births {get;}
    public RenderStorageBuffer Velocities {get;}
    public RenderStorageBuffer Vertices {get;}
    public RenderStorageBuffer Packet {get;}
    /// <summary>Present only when PackStateHistory is enabled. Even x texels contain birth records; odd x texels contain velocity records.</summary>
    public RenderStorageBuffer? PackedState {get;internal init;}
    public string PassId {get;}
    public RenderShaderDefinition Shader {get;}
    private readonly RenderShaderParameter<ShaderFloat> clock;
    private readonly RenderShaderParameter<ShaderFloat4> control;
    private readonly RenderShaderParameter<ShaderFloat4>[] schedules,origins;
    internal GpuParticleEmitterComposition(GpuParticleEmitterOptions options,RenderStorageBuffer births,RenderStorageBuffer velocities,
        RenderStorageBuffer vertices,RenderStorageBuffer packet,string passId,RenderShaderDefinition shader,RenderShaderParameter<ShaderFloat> clock,
        RenderShaderParameter<ShaderFloat4> control,RenderShaderParameter<ShaderFloat4>[] schedules,RenderShaderParameter<ShaderFloat4>[] origins)
    {Options=options;Births=births;Velocities=velocities;Vertices=vertices;Packet=packet;PassId=passId;Shader=shader;this.clock=clock;this.control=control;this.schedules=schedules;this.origins=origins;}
    public RenderShaderDefinition WithFrame(GpuParticleEmitterFrame frame)
    {
        frame.Validate(Options);var rows=frame.Sections;
        var result=Shader.WithParameter(clock,frame.Time).WithParameter(control,new Vector4(frame.Epoch,rows.Length,frame.KillTime,frame.KilledBirthCount));
        for(int i=0;i<GpuParticleEmitterOptions.MaximumSections;i++)
        {result=result.WithParameter(schedules[i],i<rows.Length?rows[i].Schedule:Vector4.Zero)
            .WithParameter(origins[i],i<rows.Length?new Vector4(rows[i].Origin,0):Vector4.Zero);}
        return result;
    }
}

/// <summary>Current accepted numerical emitter records, before its chosen public Geometry consumer.</summary>
public sealed record GpuParticleEmitterGeometryInputs(GpuParticleEmitterOptions Options,RenderStorageBuffer Packet,
    RenderStorageBuffer Births,RenderStorageBuffer Velocities)
{
    /// <summary>Last completed packet, including clock and epoch. Sample it with NumericHistory; current Packet is the accepted input for this frame.</summary>
    public RenderHistory? PreviousPacket {get;init;}
    /// <summary>Opt-in interleaved previous state: birth at (2*x,y), velocity/generation at (2*x+1,y). Null for the legacy separate Histories.</summary>
    public RenderHistory? PreviousState {get;init;}
}

public static class GpuParticleEmitterAuthoring
{
    private static readonly ShaderSourceSpan Source=new("<GpuParticleEmitterAuthoring>");
    private static ShaderNativeParameter P(string name,ShaderValueType type)=>new(name,type);
    private static void Native(ShaderGraphBuilder graph,string name,ShaderValueType type,ShaderNativeParameter[] parameters,string expression)
        =>graph.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,[ShaderStage.Compute],["float32"]){Source=Source with{Symbol=name}});
    private static ShaderExpr<ShaderFloat> Element(ShaderGraphBuilder g,ShaderExpr<ShaderFloat2> uv,RenderBufferExtent extent)
    {
        Native(g,"emitterElement",ShaderValueType.Float,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],"floor(uv.x*extent.x)+floor(uv.y*extent.y)*extent.x");
        return g.Call<ShaderFloat>("emitterElement",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(extent.Width,extent.Height))));
    }
    private static Vector2 PacketUv(int element)=>new((element%8+.5f)/8,(element/8+.5f)/8);
    public static ForwardMesh CreateMesh(string meshId,GpuParticleEmitterOptions options)
    {options.Validate();return GpuParticleAuthoring.CreateMesh(meshId,new(){Capacity=options.Capacity}) with{SourceSymbol="GpuParticleEmitterAuthoring.CreateMesh"};}
    public static GpuParticleEmitterComposition BuildEmitter(RenderAuthoringComposer composer,string id,string meshId,
        GpuParticleEmitterOptions options,GpuParticleEmitterFrame initialFrame)
        =>BuildEmitterCore(composer,id,meshId,options,initialFrame,null);
    /// <summary>Use the same emitter input/state contract with a game-authored same-owner vertex producer.
    /// The callback must return a retained VertexRead stream in the existing 32-byte vertex ABI.</summary>
    public static GpuParticleEmitterComposition BuildEmitterWithGeometry(RenderAuthoringComposer composer,string id,string meshId,
        GpuParticleEmitterOptions options,GpuParticleEmitterFrame initialFrame,
        Func<RenderAuthoringComposer,GpuParticleEmitterGeometryInputs,RenderStorageBuffer> geometry)
        =>BuildEmitterCore(composer,id,meshId,options,initialFrame,geometry??throw new ArgumentNullException(nameof(geometry)));
    /// <summary>Declare explicit finite bounds for a custom analytic Geometry consumer. Particle state, clocks and History policies remain the emitter contract.</summary>
    public static GpuParticleEmitterComposition BuildEmitterWithGeometry(RenderAuthoringComposer composer,string id,string meshId,
        GpuParticleEmitterOptions options,GpuParticleEmitterFrame initialFrame,
        Func<RenderAuthoringComposer,GpuParticleEmitterGeometryInputs,RenderStorageBuffer> geometry,RenderGeometryBounds? geometryBounds)
        =>BuildEmitterCore(composer,id,meshId,options,initialFrame,geometry??throw new ArgumentNullException(nameof(geometry)),geometryBounds);
    private static GpuParticleEmitterComposition BuildEmitterCore(RenderAuthoringComposer composer,string id,string meshId,
        GpuParticleEmitterOptions options,GpuParticleEmitterFrame initialFrame,
        Func<RenderAuthoringComposer,GpuParticleEmitterGeometryInputs,RenderStorageBuffer>? geometry,RenderGeometryBounds? geometryBounds=null)
    {
        ArgumentNullException.ThrowIfNull(composer);initialFrame.Validate(options);RenderCompositionDeclaration.Id(id);geometryBounds?.Validate();
        if(id.Length>32)throw new RenderContractException("GPU_EMITTER_ID");
        var resources=composer.Resources;var packetExtent=new RenderBufferExtent(8,8);
        var packetHistory=resources.NumericHistory(id+"-packet-history",packetExtent,new(0,-1,0,0));
        var packet=resources.StorageBuffer(id+"-packet",packetExtent);
        var hp=options.PackStateHistory?null:resources.NumericHistory(id+"-birth-history",options.StateExtent,new(0,0,0,-86400));
        var hv=options.PackStateHistory?null:resources.NumericHistory(id+"-velocity-history",options.StateExtent,Vector4.Zero);
        var packedHistory=options.PackStateHistory?resources.NumericHistory(id+"-state-history",options.PackedStateExtent):null;
        var births=resources.StorageBuffer(id+"-births",options.StateExtent);var velocities=resources.StorageBuffer(id+"-velocities",options.StateExtent);
        var packedState=options.PackStateHistory?resources.StorageBuffer(id+"-packed-state",options.PackedStateExtent):null;
        RenderStorageBuffer? vertices=geometry is null?resources.StorageBuffer(id+"-vertices",options.VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead):null;
        var input=new RenderShaderBuilder(RenderShaderKind.Compute);var g=input.Graph;
        var uv=g.Input<ShaderFloat2>("uv");var clock=input.HistoryClockUniform("emitterTime",initialFrame.Time);
        var rows=initialFrame.Sections;
        var control=input.NumericHistoryInputUniform("emitterControl",new Vector4(initialFrame.Epoch,rows.Length,initialFrame.KillTime,initialFrame.KilledBirthCount));
        var schedules=new RenderShaderParameter<ShaderFloat4>[GpuParticleEmitterOptions.MaximumSections];var origins=new RenderShaderParameter<ShaderFloat4>[schedules.Length];
        Native(g,"emitterHeader",ShaderValueType.Float4,[P("time",ShaderValueType.Float),P("control",ShaderValueType.Float4)],"float4(time,control.xy,0.0)");
        Native(g,"emitterKill",ShaderValueType.Float4,[P("rate",ShaderValueType.Float),P("control",ShaderValueType.Float4)],"float4(rate,control.zw,0.0)");
        Native(g,"emitterPacketSelect",ShaderValueType.Float4,[P("element",ShaderValueType.Float),P("index",ShaderValueType.Float),P("value",ShaderValueType.Float4),P("previous",ShaderValueType.Float4)],"element==index?value:previous");
        var element=Element(g,uv,packetExtent);var record=g.Constant(Vector4.Zero);
        ShaderExpr<ShaderFloat4> Pick(int index,ShaderExpr<ShaderFloat4> value,ShaderExpr<ShaderFloat4> previous)
            =>g.Call<ShaderFloat4>("emitterPacketSelect",Source,ShaderValue.From(element),ShaderValue.From(g.Constant((float)index)),ShaderValue.From(value),ShaderValue.From(previous));
        var header=g.Call<ShaderFloat4>("emitterHeader",Source,ShaderValue.From(clock.Expression),ShaderValue.From(control.Expression));
        record=Pick(0,header,record);record=Pick(1,g.Call<ShaderFloat4>("emitterKill",Source,ShaderValue.From(g.Constant(options.Rate)),ShaderValue.From(control.Expression)),record);
        for(int i=0;i<schedules.Length;i++)
        {
            schedules[i]=input.NumericHistoryInputUniform("emitterSchedule"+i,i<rows.Length?rows[i].Schedule:Vector4.Zero);
            origins[i]=input.NumericHistoryInputUniform("emitterOrigin"+i,i<rows.Length?new Vector4(rows[i].Origin,0):Vector4.Zero);
            record=Pick(2+i*2,schedules[i].Expression,record);record=Pick(3+i*2,origins[i].Expression,record);
        }
        var previous=input.NumericHistory("emitterPacketPrevious",packetHistory,TextureFilter.Nearest);
        var previousHeader=g.Sample(previous,g.Constant(PacketUv(0)),g.Constant(0f));var previousRecord=g.Sample(previous,uv,g.Constant(0f));
        Native(g,"emitterPacketAccept",ShaderValueType.Float4,[P("header",ShaderValueType.Float4),P("previousHeader",ShaderValueType.Float4),P("record",ShaderValueType.Float4),P("previous",ShaderValueType.Float4)],
            "header.x==previousHeader.x&&header.y==previousHeader.y?previous:record");
        var definition=input.Build("finiteEmitterPacket",g.Call<ShaderFloat4>("emitterPacketAccept",Source,ShaderValue.From(header),ShaderValue.From(previousHeader),ShaderValue.From(record),ShaderValue.From(previousRecord)));
        composer.Compute(id+"-input",packet,definition);resources.StoreHistory(packetHistory,packet);
        BuildState(composer,id,options,packet,packetHistory,hp,hv,births,velocities,packedHistory,packedState);
        if(geometry is null)BuildGeometry(composer,id,meshId,options,packet,births,velocities,vertices!);
        else{vertices=geometry(composer,new(options,packet,births,velocities){PreviousPacket=packetHistory,PreviousState=packedHistory});resources.GeometryVertices(meshId,vertices,geometryBounds??options.Bounds);}
        return new(options,births,velocities,vertices!,packet,"user-"+id+"-input",definition,clock,control,schedules,origins){PackedState=packedState};
    }
    private static ShaderExpr<ShaderFloat3> Random(ShaderGraphBuilder g,ShaderExpr<ShaderFloat> ordinal,int seed)
    {
        string bits="asuint(float3(ordinal+1.0))^(asuint(float3(seed+1.0))+uint3(17,31,53))";
        string mixed="("+bits+"^61)^("+bits+")>>16";string nine="("+mixed+")*9";string shifted=nine+"^"+nine+">>4";
        string multiplied="("+shifted+")*668265261";string hashed=multiplied+"^"+multiplied+">>15";
        Native(g,"emitterRandom",ShaderValueType.Float3,[P("ordinal",ShaderValueType.Float),P("seed",ShaderValueType.Float)],"float3(("+hashed+")>>8)/16777216.0");
        return g.Call<ShaderFloat3>("emitterRandom",Source,ShaderValue.From(ordinal),ShaderValue.From(g.Constant((float)seed)));
    }
    private static void BuildState(RenderAuthoringComposer c,string id,GpuParticleEmitterOptions o,RenderStorageBuffer packet,RenderHistory packetHistory,RenderHistory? hp,RenderHistory? hv,
        RenderStorageBuffer births,RenderStorageBuffer velocities,RenderHistory? packedHistory,RenderStorageBuffer? packedState)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
        var slot=Element(g,uv,o.StateExtent);var sampler=b.Buffer("emitterPacket",packet,TextureFilter.Nearest);
        ShaderExpr<ShaderFloat4> Read(int element)=>g.Sample(sampler,g.Constant(PacketUv(element)),g.Constant(0f));
        var header=Read(0);var kill=Read(1);var best=g.Constant(new Vector4(0,0,-1,0));
        Native(g,"emitterRowCount",ShaderValueType.Float,[P("row",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("kill",ShaderValueType.Float4),P("index",ShaderValueType.Float)],
            "index<header.z&&header.x>=row.x&&row.w<1.0?(row.w<0.0?-row.w:floor(max(0.0,min(header.x,row.y)-row.x)*kill.x+row.w)):0.0");
        Native(g,"emitterKillSelect",ShaderValueType.Float4,[P("row",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("previous",ShaderValueType.Float4),P("index",ShaderValueType.Float)],
            "index<header.z&&row.w==2.0&&header.x>=row.x?float4(previous.x,row.x,row.z,0.0):previous");
        string ordinal="slot+capacity*floor((row.z+count-1.0-slot)/capacity)";
        Native(g,"emitterRowOrdinal",ShaderValueType.Float,[P("slot",ShaderValueType.Float),P("capacity",ShaderValueType.Float),P("row",ShaderValueType.Float4),P("count",ShaderValueType.Float)],
            "count>0.0&&("+ordinal+")>=row.z?"+ordinal+":-1.0");
        Native(g,"emitterCandidate",ShaderValueType.Float4,[P("ordinal",ShaderValueType.Float),P("row",ShaderValueType.Float4),P("kill",ShaderValueType.Float4),P("index",ShaderValueType.Float)],
            "ordinal>=0.0?float4(row.w<0.0?row.x:row.x+(ordinal-row.z+1.0-row.w)/max(kill.x,.000001),ordinal+1.0,index,1.0):float4(0.0,0.0,-1.0,0.0)");
        Native(g,"emitterBest",ShaderValueType.Float4,[P("candidate",ShaderValueType.Float4),P("previous",ShaderValueType.Float4)],"candidate.y>previous.y?candidate:previous");
        for(int i=0;i<GpuParticleEmitterOptions.MaximumSections;i++)
        {
            var row=Read(2+i*2);var count=g.Call<ShaderFloat>("emitterRowCount",Source,ShaderValue.From(row),ShaderValue.From(header),ShaderValue.From(kill),ShaderValue.From(g.Constant((float)i)));
            var number=g.Call<ShaderFloat>("emitterRowOrdinal",Source,ShaderValue.From(slot),ShaderValue.From(g.Constant((float)o.Capacity)),ShaderValue.From(row),ShaderValue.From(count));
            var candidate=g.Call<ShaderFloat4>("emitterCandidate",Source,ShaderValue.From(number),ShaderValue.From(row),ShaderValue.From(kill),ShaderValue.From(g.Constant((float)i)));
            best=g.Call<ShaderFloat4>("emitterBest",Source,ShaderValue.From(candidate),ShaderValue.From(best));
            kill=g.Call<ShaderFloat4>("emitterKillSelect",Source,ShaderValue.From(row),ShaderValue.From(header),ShaderValue.From(kill),ShaderValue.From(g.Constant((float)i)));
        }
        Native(g,"emitterOriginSelect",ShaderValueType.Float3,[P("candidate",ShaderValueType.Float4),P("index",ShaderValueType.Float),P("origin",ShaderValueType.Float4),P("previous",ShaderValueType.Float3)],"candidate.z==index?origin.xyz:previous");
        var origin=g.Constant(Vector3.Zero);
        for(int i=0;i<GpuParticleEmitterOptions.MaximumSections;i++)origin=g.Call<ShaderFloat3>("emitterOriginSelect",Source,ShaderValue.From(best),ShaderValue.From(g.Constant((float)i)),ShaderValue.From(Read(3+i*2)),ShaderValue.From(origin));
        if(o.BirthPath is{} path)
        {
            Native(g,"emitterBirthClock",ShaderValueType.Float,[P("candidate",ShaderValueType.Float4)],"candidate.x");
            var birthClock=g.Call<ShaderFloat>("emitterBirthClock",Source,ShaderValue.From(best));
            origin=g.Add(origin,GpuParticleBirthPathAuthoring.Evaluate(g,birthClock,path));
        }
        Native(g,"emitterOrdinal",ShaderValueType.Float,[P("candidate",ShaderValueType.Float4)],"max(0.0,candidate.y-1.0)");
        var emission=g.Call<ShaderFloat>("emitterOrdinal",Source,ShaderValue.From(best));var random=Random(g,emission,o.Seed);var spawn=Random(g,emission,o.Seed+197);
        Native(g,"emitterSpread",ShaderValueType.Float3,[P("random",ShaderValueType.Float3),P("initial",ShaderValueType.Float3),P("spread",ShaderValueType.Float3)],"initial+(random*2.0-1.0)*spread");
        var birthOrigin=g.Call<ShaderFloat3>("emitterSpread",Source,ShaderValue.From(spawn),ShaderValue.From(origin),ShaderValue.From(g.Constant(o.SpawnExtent)));
        var velocity=g.Call<ShaderFloat3>("emitterSpread",Source,ShaderValue.From(random),ShaderValue.From(g.Constant(o.Velocity)),ShaderValue.From(g.Constant(o.VelocitySpread)));
        ShaderExpr<ShaderFloat4> oldP,oldV;
        if(packedHistory is null)
        {
            oldP=g.Sample(b.NumericHistory("emitterBirthPrevious",hp!,TextureFilter.Nearest),uv,g.Constant(0f));
            oldV=g.Sample(b.NumericHistory("emitterVelocityPrevious",hv!,TextureFilter.Nearest),uv,g.Constant(0f));
        }
        else
        {
            var previous=b.NumericHistory("emitterStatePrevious",packedHistory,TextureFilter.Nearest);
            Native(g,"emitterPackedStateTexel",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2),P("lane",ShaderValueType.Float)],
                "float2(floor(uv.x*extent.x)*2.0+lane,floor(uv.y*extent.y))");
            ShaderExpr<ShaderFloat2> Texel(float lane)=>g.Call<ShaderFloat2>("emitterPackedStateTexel",Source,ShaderValue.From(uv),
                ShaderValue.From(g.Constant(new Vector2(o.StateExtent.Width,o.StateExtent.Height))),ShaderValue.From(g.Constant(lane)));
            oldP=g.LoadBufferTexel(previous,Texel(0));oldV=g.LoadBufferTexel(previous,Texel(1));
        }
        var previousHeader=g.Sample(b.NumericHistory("emitterPacketPrevious",packetHistory,TextureFilter.Nearest),g.Constant(PacketUv(0)),g.Constant(0f));
        string alive="candidate.y>0.0&&!(header.x>=kill.y&&candidate.y<=kill.z)";
        var args=new[]{P("candidate",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("kill",ShaderValueType.Float4),P("origin",ShaderValueType.Float3),P("velocity",ShaderValueType.Float3),P("oldP",ShaderValueType.Float4),P("oldV",ShaderValueType.Float4),P("previousHeader",ShaderValueType.Float4)};
        string reuse="oldV.w==candidate.y&&header.y==previousHeader.y&&oldP.w==candidate.x&&all(oldP.xyz==origin)&&all(oldV.xyz==velocity)";
        Native(g,"emitterBirthRecord",ShaderValueType.Float4,args,alive+"?("+reuse+"?oldP:float4(origin,candidate.x)):float4(0.0,0.0,0.0,-86400.0)");
        Native(g,"emitterVelocityRecord",ShaderValueType.Float4,args,alive+"?("+reuse+"?oldV:float4(velocity,candidate.y)):float4(0.0,0.0,0.0,0.0)");
        var values=new[]{ShaderValue.From(best),ShaderValue.From(header),ShaderValue.From(kill),ShaderValue.From(birthOrigin),ShaderValue.From(velocity),ShaderValue.From(oldP),ShaderValue.From(oldV),ShaderValue.From(previousHeader)};
        var shader=b.BuildComputePair("finiteEmitterBirths",new("births",g.Call<ShaderFloat4>("emitterBirthRecord",Source,values)),new("velocities",g.Call<ShaderFloat4>("emitterVelocityRecord",Source,values)));
        c.ComputePair(id+"-state",shader,new("births",births),new("velocities",velocities));
        if(packedHistory is null){c.Resources.StoreHistory(hp!,births);c.Resources.StoreHistory(hv!,velocities);}
        else BuildPackedState(c,id,o,births,velocities,packedState!,packedHistory);
    }
    private static void BuildPackedState(RenderAuthoringComposer c,string id,GpuParticleEmitterOptions o,
        RenderStorageBuffer births,RenderStorageBuffer velocities,RenderStorageBuffer packed,RenderHistory history)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
        var extent=g.Constant(new Vector2(o.PackedStateExtent.Width,o.PackedStateExtent.Height));
        Native(g,"emitterPackedSourceTexel",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],
            "float2(floor(uv.x*extent.x*.5),floor(uv.y*extent.y))");
        var texel=g.Call<ShaderFloat2>("emitterPackedSourceTexel",Source,ShaderValue.From(uv),ShaderValue.From(extent));
        var birth=g.LoadBufferTexel(b.Buffer("emitterBirths",births,TextureFilter.Nearest),texel);
        var velocity=g.LoadBufferTexel(b.Buffer("emitterVelocities",velocities,TextureFilter.Nearest),texel);
        Native(g,"emitterPackedRecord",ShaderValueType.Float4,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2),P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4)],
            "floor(uv.x*extent.x)-2.0*floor(uv.x*extent.x*.5)==0.0?birth:velocity");
        var shader=b.Build("finiteEmitterPackedState",g.Call<ShaderFloat4>("emitterPackedRecord",Source,
            ShaderValue.From(uv),ShaderValue.From(extent),ShaderValue.From(birth),ShaderValue.From(velocity)));
        c.Compute(id+"-pack-state",packed,shader);c.Resources.StoreHistory(history,packed);
    }
    private static void BuildGeometry(RenderAuthoringComposer c,string id,string meshId,GpuParticleEmitterOptions o,RenderStorageBuffer packet,
        RenderStorageBuffer births,RenderStorageBuffer velocities,RenderStorageBuffer vertices)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");var element=Element(g,uv,o.VertexExtent);
        Native(g,"emitterStateUv",ShaderValueType.Float2,[P("element",ShaderValueType.Float),P("extent",ShaderValueType.Float2)],"(float2(floor(element/8.0)-extent.x*floor(element/(8.0*extent.x)),floor(floor(element/8.0)/extent.x))+.5)/extent");
        var stateUv=g.Call<ShaderFloat2>("emitterStateUv",Source,ShaderValue.From(element),ShaderValue.From(g.Constant(new Vector2(o.StateExtent.Width,o.StateExtent.Height))));
        var p=g.Sample(b.Buffer("emitterBirths",births,TextureFilter.Nearest),stateUv,g.Constant(0f));var v=g.Sample(b.Buffer("emitterVelocities",velocities,TextureFilter.Nearest),stateUv,g.Constant(0f));
        var header=g.Sample(b.Buffer("emitterPacket",packet,TextureFilter.Nearest),g.Constant(PacketUv(0)),g.Constant(0f));
        Native(g,"emitterTetraCorner",ShaderValueType.Float3,[P("element",ShaderValueType.Float)],"((floor(element/2.0)-4.0*floor(element/8.0))==0.0?float3(1,1,1):(floor(element/2.0)-4.0*floor(element/8.0))==1.0?float3(-1,-1,1):(floor(element/2.0)-4.0*floor(element/8.0))==2.0?float3(-1,1,-1):float3(1,-1,-1))*.577350269");
        var corner=g.Call<ShaderFloat3>("emitterTetraCorner",Source,ShaderValue.From(element));
        Native(g,"emitterAge",ShaderValueType.Float,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("life",ShaderValueType.Float)],"velocity.w>0.0?clamp(header.x-birth.w,0.0,life):life");
        var age=g.Call<ShaderFloat>("emitterAge",Source,ShaderValue.From(p),ShaderValue.From(v),ShaderValue.From(header),ShaderValue.From(g.Constant(o.LifetimeSeconds)));
        Native(g,"emitterPosition",ShaderValueType.Float3,[P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4),P("gravity",ShaderValueType.Float3),P("age",ShaderValueType.Float),P("fallback",ShaderValueType.Float3)],"velocity.w>0.0?birth.xyz+velocity.xyz*age+gravity*(.5*age*age):fallback");
        var position=g.Call<ShaderFloat3>("emitterPosition",Source,ShaderValue.From(p),ShaderValue.From(v),ShaderValue.From(g.Constant(o.Gravity)),ShaderValue.From(age),ShaderValue.From(g.Constant(o.Origin)));
        Native(g,"emitterVertexRecord",ShaderValueType.Float4,[P("element",ShaderValueType.Float),P("position",ShaderValueType.Float3),P("corner",ShaderValueType.Float3),P("radius",ShaderValueType.Float),P("age",ShaderValueType.Float),P("life",ShaderValueType.Float)],
            "frac(element*.5)==0.0?float4(position+corner*(age<life?radius:0.0),corner.x):float4(corner.yz,saturate(age/life),1.0)");
        var shader=b.Build("finiteEmitterVertices",g.Call<ShaderFloat4>("emitterVertexRecord",Source,ShaderValue.From(element),ShaderValue.From(position),ShaderValue.From(corner),ShaderValue.From(g.Constant(o.Radius)),ShaderValue.From(age),ShaderValue.From(g.Constant(o.LifetimeSeconds))));
        c.Compute(id+"-geometry",vertices,shader);c.Resources.GeometryVertices(meshId,vertices,o.Bounds);
    }
}
