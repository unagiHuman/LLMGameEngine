using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Shared packet, stable original-slot numerical state and one globally sorted billboard mesh.
/// Velocity.w is global identity; shape noise decodes the local generation. Exactly two shared particle Histories.</summary>
public sealed class GpuParticleEffectComposition
{
    public GpuParticleEffectOptions Options {get;}
    public RenderStorageBuffer Packet {get;}
    public RenderStorageBuffer Births {get;}
    public RenderStorageBuffer Velocities {get;}
    public RenderStorageBuffer PackedState {get;}
    public RenderStorageBuffer Centers {get;internal set;}=null!;
    public RenderStorageBuffer Keys {get;internal set;}=null!;
    public RenderStorageBuffer Ranks {get;internal set;}=null!;
    public RenderStorageBuffer SortedSlots {get;internal set;}=null!;
    public RenderStorageBuffer PreviousShape {get;internal set;}=null!;
    public RenderStorageBuffer Correspondence {get;internal set;}=null!;
    public RenderStorageBuffer Vertices {get;internal set;}=null!;
    public string PassId {get;}
    public RenderShaderDefinition Shader {get;}
    private readonly RenderShaderParameter<ShaderFloat> clock,epoch;
    private readonly RenderShaderParameter<ShaderFloat4>[] controls;
    private readonly RenderShaderParameter<ShaderFloat4>[][] schedules,origins;
    internal GpuParticleEffectComposition(GpuParticleEffectOptions options,RenderStorageBuffer packet,RenderStorageBuffer births,
        RenderStorageBuffer velocities,RenderStorageBuffer packed,string passId,RenderShaderDefinition shader,
        RenderShaderParameter<ShaderFloat> clock,RenderShaderParameter<ShaderFloat> epoch,RenderShaderParameter<ShaderFloat4>[] controls,
        RenderShaderParameter<ShaderFloat4>[][] schedules,RenderShaderParameter<ShaderFloat4>[][] origins)
    {Options=options;Packet=packet;Births=births;Velocities=velocities;PackedState=packed;PassId=passId;Shader=shader;
        this.clock=clock;this.epoch=epoch;this.controls=controls;this.schedules=schedules;this.origins=origins;}
    public RenderShaderDefinition WithFrame(GpuParticleEffectFrame frame)
    {
        frame.Validate(Options);var result=Shader.WithParameter(clock,frame.Time).WithParameter(epoch,(float)frame.Epoch);
        for(int e=0;e<Options.Emitters.Count;e++)
        {
            var input=frame.Emitters[e].Frame;var rows=input.Sections;
            result=result.WithParameter(controls[e],new Vector4(input.Epoch,rows.Length,input.KillTime,input.KilledBirthCount));
            for(int i=0;i<GpuParticleEffectOptions.MaximumSections;i++)result=result
                .WithParameter(schedules[e][i],i<rows.Length?rows[i].Schedule:Vector4.Zero)
                .WithParameter(origins[e][i],i<rows.Length?new Vector4(rows[i].Origin,0):Vector4.Zero);
        }
        return result;
    }
}

/// <summary>Shared finite emitters, one packet and two shared Histories with identity-world billboard geometry.</summary>
public static partial class GpuParticleEffectAuthoring
{
    private static readonly ShaderSourceSpan Source=new("<GpuParticleEffectAuthoring>");
    private static ShaderNativeParameter P(string name,ShaderValueType type,ShaderSemantic semantic=ShaderSemantic.None)=>new(name,type,semantic);
    private static void Native(ShaderGraphBuilder g,string name,ShaderValueType type,ShaderNativeParameter[] args,string expression,
        ShaderSemantic semantic=ShaderSemantic.None,ShaderStage stage=ShaderStage.Compute)
        =>g.EnsureNative(new(name,type,semantic,args,expression,[stage],["float32"]){Source=Source with{Symbol=name}});
    private static ShaderExpr<ShaderFloat> Element(ShaderGraphBuilder g,ShaderExpr<ShaderFloat2> uv,RenderBufferExtent extent)
    {
        Native(g,"effectElement",ShaderValueType.Float,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],"floor(uv.x*extent.x)+floor(uv.y*extent.y)*extent.x");
        return g.Call<ShaderFloat>("effectElement",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(extent.Width,extent.Height))));
    }
    private static Vector2 PacketUv(int index,RenderBufferExtent extent)=>new((index%8+.5f)/8,(index/8+.5f)/extent.Height);
    private static ShaderExpr<T> Pick<T>(ShaderGraphBuilder g,ShaderExpr<ShaderFloat> slot,int offset,int capacity,ShaderExpr<T> value,
        ShaderExpr<T> previous,ShaderValueType type,ShaderSemantic semantic=ShaderSemantic.None,ShaderStage stage=ShaderStage.Compute) where T:struct
    {
        string suffix=type switch{ShaderValueType.Float=>"1",ShaderValueType.Float2=>"2",ShaderValueType.Float3=>"3",ShaderValueType.Float4=>"4",_=>throw new RenderContractException("GPU_EFFECT_PICK")};
        string name="effectSelect"+suffix+(semantic==ShaderSemantic.None?"":"Meaning"+(int)semantic);
        Native(g,name,type,[P("slot",ShaderValueType.Float),P("range",ShaderValueType.Float2),P("value",type,semantic),P("previous",type,semantic)],
            "slot>=range.x&&slot<range.x+range.y?value:previous",semantic,stage);
        return g.Call<T>(name,Source,ShaderValue.From(slot),ShaderValue.From(g.Constant(new Vector2(offset,capacity))),ShaderValue.From(value),ShaderValue.From(previous));
    }
    private static ShaderExpr<ShaderFloat> LocalGeneration(ShaderGraphBuilder g,ShaderExpr<ShaderFloat> identity,int count,ShaderStage stage=ShaderStage.Compute)
    {
        Native(g,"effectLocalGeneration",ShaderValueType.Float,[P("identity",ShaderValueType.Float),P("count",ShaderValueType.Float)],"identity>0.0?floor((identity-1.0)/count)+1.0:0.0",stage:stage);
        return g.Call<ShaderFloat>("effectLocalGeneration",Source,ShaderValue.From(identity),ShaderValue.From(g.Constant((float)count)));
    }
    private static ShaderExpr<ShaderFloat> Lane(ShaderGraphBuilder g,ShaderExpr<ShaderFloat4> value,int lane,ShaderStage stage=ShaderStage.Compute)
    {
        string name="effectLane"+lane;Native(g,name,ShaderValueType.Float,[P("value",ShaderValueType.Float4)],"value."+"xyzw"[lane],stage:stage);
        return g.Call<ShaderFloat>(name,Source,ShaderValue.From(value));
    }
    public static ForwardMesh CreateMesh(string meshId,GpuParticleEffectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);RenderCompositionDeclaration.Id(meshId);
        var vertices=new ForwardVertex[options.TotalCapacity*4];var indices=new uint[options.TotalCapacity*6];Vector2[] corners=[new(0,0),new(1,0),new(1,1),new(0,1)];
        for(int slot=0;slot<options.TotalCapacity;slot++)
        {
            for(int i=0;i<4;i++)vertices[slot*4+i]=new(options.DeadPosition,Vector3.UnitZ,corners[i]);
            uint first=(uint)(slot*4);var triangles=indices.AsSpan(slot*6,6);
            triangles[0]=first;triangles[1]=first+1;triangles[2]=first+2;
            triangles[3]=first;triangles[4]=first+2;triangles[5]=first+3;
        }
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan()));
        digest.AppendData(MemoryMarshal.AsBytes(indices.AsSpan()));
        string hash=Convert.ToHexStringLower(digest.GetHashAndReset());
        return new(meshId,vertices,indices,hash,"GpuParticleEffectAuthoring.CreateMesh");
    }
    public static GpuParticleEffectComposition Build(RenderAuthoringComposer composer,string id,string meshId,GpuParticleEffectOptions options,GpuParticleEffectFrame initialFrame)
    {
        ArgumentNullException.ThrowIfNull(composer);ArgumentNullException.ThrowIfNull(options);ArgumentNullException.ThrowIfNull(initialFrame);
        initialFrame.Validate(options);RenderCompositionDeclaration.Id(id);RenderCompositionDeclaration.Id(meshId);
        if(id.Length>32)throw new RenderContractException("GPU_EFFECT_ID");
        var r=composer.Resources;var packetExtent=options.PacketExtent;
        if(options.DeviceBudget is not null)
        {
            var active=r.SceneScaleBudget??throw new RenderContractException("GPU_EFFECT_DEVICE_BUDGET_REQUIRED",
                "Call UseDeviceBudget before composing this effect.");
            active.ValidateInput(options.InputBytes);
        }
        var previousPacket=r.NumericHistory(id+"-packet-history",packetExtent,new(0,-1,0,0));var previousState=r.NumericHistory(id+"-state-history",options.PackedStateExtent);
        var packet=r.StorageBuffer(id+"-packet",packetExtent);var births=r.StorageBuffer(id+"-births",options.StateExtent);var velocities=r.StorageBuffer(id+"-velocities",options.StateExtent);
        var packed=r.StorageBuffer(id+"-packed-state",options.PackedStateExtent);var input=EffectShader(options,RenderShaderKind.Compute);var g=input.Graph;var uv=g.Input<ShaderFloat2>("uv");
        var clock=input.HistoryClockUniform("effectTime",initialFrame.Time);var epoch=input.NumericHistoryInputUniform("effectEpoch",(float)initialFrame.Epoch);
        var controls=new RenderShaderParameter<ShaderFloat4>[options.Emitters.Count];var schedules=new RenderShaderParameter<ShaderFloat4>[controls.Length][];var origins=new RenderShaderParameter<ShaderFloat4>[controls.Length][];
        Native(g,"effectHeader",ShaderValueType.Float4,[P("time",ShaderValueType.Float),P("epoch",ShaderValueType.Float),P("count",ShaderValueType.Float)],"float4(time,epoch,count,1.0)");
        var common=g.Call<ShaderFloat4>("effectHeader",Source,ShaderValue.From(clock.Expression),ShaderValue.From(epoch.Expression),ShaderValue.From(g.Constant((float)controls.Length)));
        Native(g,"effectEmitterHeader",ShaderValueType.Float4,[P("time",ShaderValueType.Float),P("control",ShaderValueType.Float4)],"float4(time,control.xy,0.0)");
        Native(g,"effectEmitterKill",ShaderValueType.Float4,[P("rate",ShaderValueType.Float),P("control",ShaderValueType.Float4)],"float4(rate,control.zw,0.0)");
        var element=Element(g,uv,packetExtent);var record=g.Constant(Vector4.Zero);
        Native(g,"effectPacketPick",ShaderValueType.Float4,[P("element",ShaderValueType.Float),P("index",ShaderValueType.Float),P("value",ShaderValueType.Float4),P("previous",ShaderValueType.Float4)],"element==index?value:previous");
        ShaderExpr<ShaderFloat4> Select(int index,ShaderExpr<ShaderFloat4> value)=>g.Call<ShaderFloat4>("effectPacketPick",Source,ShaderValue.From(element),ShaderValue.From(g.Constant((float)index)),ShaderValue.From(value),ShaderValue.From(record));
        record=Select(0,common);
        var previous=input.NumericHistory("effectPreviousPacket",previousPacket,TextureFilter.Nearest);var oldCommon=g.Sample(previous,g.Constant(PacketUv(0,packetExtent)),g.Constant(0f));var oldRecord=g.Sample(previous,uv,g.Constant(0f));
        Native(g,"effectPacketHold",ShaderValueType.Bool,[P("current",ShaderValueType.Float4),P("previous",ShaderValueType.Float4),P("emitter",ShaderValueType.Float4),P("oldEmitter",ShaderValueType.Float4)],"current.x==previous.x&&current.y==previous.y&&emitter.y==oldEmitter.y");
        Native(g,"effectAcceptStripe",ShaderValueType.Float4,[P("element",ShaderValueType.Float),P("stripe",ShaderValueType.Float),P("hold",ShaderValueType.Bool),P("record",ShaderValueType.Float4),P("previous",ShaderValueType.Float4)],"element>=stripe*32.0&&element<(stripe+1.0)*32.0&&hold?previous:record");
        var headers=new ShaderExpr<ShaderFloat4>[controls.Length];
        for(int e=0;e<controls.Length;e++)
        {
            var f=initialFrame.Emitters[e].Frame;var rows=f.Sections;int stripe=(e+1)*32;
            controls[e]=input.NumericHistoryInputUniform("effectControl"+e,new Vector4(f.Epoch,rows.Length,f.KillTime,f.KilledBirthCount));
            headers[e]=g.Call<ShaderFloat4>("effectEmitterHeader",Source,ShaderValue.From(clock.Expression),ShaderValue.From(controls[e].Expression));record=Select(stripe,headers[e]);
            record=Select(stripe+1,g.Call<ShaderFloat4>("effectEmitterKill",Source,ShaderValue.From(g.Constant(options.Emitters[e].Geometry.Emitter.Rate)),ShaderValue.From(controls[e].Expression)));
            schedules[e]=new RenderShaderParameter<ShaderFloat4>[GpuParticleEffectOptions.MaximumSections];origins[e]=new RenderShaderParameter<ShaderFloat4>[GpuParticleEffectOptions.MaximumSections];
            for(int i=0;i<schedules[e].Length;i++)
            {
                schedules[e][i]=input.NumericHistoryInputUniform("effectSchedule"+e+"x"+i,i<rows.Length?rows[i].Schedule:Vector4.Zero);
                origins[e][i]=input.NumericHistoryInputUniform("effectOrigin"+e+"x"+i,i<rows.Length?new Vector4(rows[i].Origin,0):Vector4.Zero);
                record=Select(stripe+2+i*2,schedules[e][i].Expression);record=Select(stripe+3+i*2,origins[e][i].Expression);
            }
        }
        for(int e=0;e<controls.Length;e++)
        {
            var oldHeader=g.Sample(previous,g.Constant(PacketUv((e+1)*32,packetExtent)),g.Constant(0f));var hold=g.Call<ShaderBool>("effectPacketHold",Source,ShaderValue.From(common),ShaderValue.From(oldCommon),ShaderValue.From(headers[e]),ShaderValue.From(oldHeader));
            record=g.Call<ShaderFloat4>("effectAcceptStripe",Source,ShaderValue.From(element),ShaderValue.From(g.Constant((float)(e+1))),ShaderValue.From(hold),ShaderValue.From(record),ShaderValue.From(oldRecord));
        }
        var shader=input.Build("sharedFiniteEffectPacket",record);composer.Compute(id+"-input",packet,shader);r.StoreHistory(previousPacket,packet);
        var effect=new GpuParticleEffectComposition(options,packet,births,velocities,packed,"user-"+id+"-input",shader,clock,epoch,controls,schedules,origins);
        BuildState(composer,id,effect,previousPacket,previousState);BuildGeometry(composer,id,meshId,effect,previousPacket,previousState);return effect;
    }
    private static RenderShaderBuilder EffectShader(GpuParticleEffectOptions options,RenderShaderKind kind) =>
        options.DeviceBudget is null ? new(kind) : new(kind,ShaderCapacity.DeviceBudget);

    private static ShaderExpr<ShaderFloat3> Random(ShaderGraphBuilder g,ShaderExpr<ShaderFloat> ordinal,ShaderExpr<ShaderFloat> seed)
    {
        string bits="asuint(float3(ordinal+1.0))^(asuint(float3(seed+1.0))+uint3(17,31,53))";
        string mixed="("+bits+"^61)^("+bits+")>>16",nine="("+mixed+")*9",shifted=nine+"^"+nine+">>4",multiplied="("+shifted+")*668265261",hashed=multiplied+"^"+multiplied+">>15";
        Native(g,"effectRandom",ShaderValueType.Float3,[P("ordinal",ShaderValueType.Float),P("seed",ShaderValueType.Float)],"float3(("+hashed+")>>8)/16777216.0");
        return g.Call<ShaderFloat3>("effectRandom",Source,ShaderValue.From(ordinal),ShaderValue.From(seed));
    }
    private static void BuildState(RenderAuthoringComposer c,string id,GpuParticleEffectComposition effect,RenderHistory previousPacket,RenderHistory previousState)
    {
        var options=effect.Options;var b=EffectShader(options,RenderShaderKind.Compute);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");var slot=Element(g,uv,options.StateExtent);
        var packet=b.Buffer("effectPacket",effect.Packet,TextureFilter.Nearest);ShaderExpr<ShaderFloat4> Read(int index)=>g.Sample(packet,g.Constant(PacketUv(index,options.PacketExtent)),g.Constant(0f));
        var oldPacket=b.NumericHistory("effectOldPacket",previousPacket,TextureFilter.Nearest);
        Native(g,"effectPacketTexel",ShaderValueType.Float2,[P("partition",ShaderValueType.Float4),P("record",ShaderValueType.Float)],"float2(record-8.0*floor(record/8.0),(partition.x+1.0)*4.0+floor(record/8.0))");
        ShaderExpr<ShaderFloat2> Texel(ShaderExpr<ShaderFloat4> partition,int record)=>g.Call<ShaderFloat2>("effectPacketTexel",Source,ShaderValue.From(partition),ShaderValue.From(g.Constant((float)record)));
        var oldState=b.NumericHistory("effectOldState",previousState,TextureFilter.Nearest);
        Native(g,"effectPackedTexel",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2),P("lane",ShaderValueType.Float)],"floor(uv*extent)*float2(2.0,1.0)+float2(lane,0.0)");
        ShaderExpr<ShaderFloat4> Previous(float lane)=>g.LoadBufferTexel(oldState,g.Call<ShaderFloat2>("effectPackedTexel",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(options.StateExtent.Width,options.StateExtent.Height))),ShaderValue.From(g.Constant(lane))));
        var oldBirth=Previous(0);var oldVelocity=Previous(1);var common=Read(0);var oldCommon=g.Sample(oldPacket,g.Constant(PacketUv(0,options.PacketExtent)),g.Constant(0f));
        // Select the structural recipe first. Every real slot then evaluates its eight finite rows once.
        // Padding selects stripe zero and a nonzero capacity, keeping speculative arithmetic finite;
        // the explicit partition gate below always restores the canonical dead-state sentinels.
        var partition=g.Constant(new Vector4(-1,0,1,0));var spawnExtent=g.Constant(Vector3.Zero);
        var initialVelocity=g.Constant(Vector3.Zero);var velocitySpread=g.Constant(Vector3.Zero);
        for(int e=0;e<options.Emitters.Count;e++)
        {
            var o=options.Emitters[e].Geometry.Emitter;int offset=options.SlotOffset(e);
            partition=Pick(g,slot,offset,o.Capacity,g.Constant(new Vector4(e,offset,o.Capacity,o.Seed)),partition,ShaderValueType.Float4);
            spawnExtent=Pick(g,slot,offset,o.Capacity,g.Constant(o.SpawnExtent),spawnExtent,ShaderValueType.Float3);
            initialVelocity=Pick(g,slot,offset,o.Capacity,g.Constant(o.Velocity),initialVelocity,ShaderValueType.Float3);
            velocitySpread=Pick(g,slot,offset,o.Capacity,g.Constant(o.VelocitySpread),velocitySpread,ShaderValueType.Float3);
        }
        ShaderExpr<ShaderFloat4> Row(int record)=>g.LoadBufferTexel(packet,Texel(partition,record));
        var header=Row(0);var kill=Row(1);var previousHeader=g.LoadBufferTexel(oldPacket,Texel(partition,0));
        Native(g,"effectLocalSlot",ShaderValueType.Float,[P("slot",ShaderValueType.Float),P("offset",ShaderValueType.Float)],"slot-offset");
        Native(g,"effectRowCount",ShaderValueType.Float,[P("row",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("kill",ShaderValueType.Float4),P("index",ShaderValueType.Float)],"index<header.z&&header.x>=row.x&&row.w<1.0?(row.w<0.0?-row.w:floor(max(0.0,min(header.x,row.y)-row.x)*kill.x+row.w)):0.0");
        Native(g,"effectKillSelect",ShaderValueType.Float4,[P("row",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("previous",ShaderValueType.Float4),P("index",ShaderValueType.Float)],"index<header.z&&row.w==2.0&&header.x>=row.x?float4(previous.x,row.x,row.z,0.0):previous");
        string ordinal="slot+capacity*floor((row.z+count-1.0-slot)/capacity)";
        Native(g,"effectRowOrdinal",ShaderValueType.Float,[P("slot",ShaderValueType.Float),P("capacity",ShaderValueType.Float),P("row",ShaderValueType.Float4),P("count",ShaderValueType.Float)],"count>0.0&&("+ordinal+")>=row.z?"+ordinal+":-1.0");
        Native(g,"effectCandidate",ShaderValueType.Float4,[P("ordinal",ShaderValueType.Float),P("row",ShaderValueType.Float4),P("kill",ShaderValueType.Float4),P("index",ShaderValueType.Float)],"ordinal>=0.0?float4(row.w<0.0?row.x:row.x+(ordinal-row.z+1.0-row.w)/max(kill.x,.000001),ordinal+1.0,index,1.0):float4(0.0,0.0,-1.0,0.0)");
        Native(g,"effectBest",ShaderValueType.Float4,[P("candidate",ShaderValueType.Float4),P("previous",ShaderValueType.Float4)],"candidate.y>previous.y?candidate:previous");
        Native(g,"effectOriginSelect",ShaderValueType.Float3,[P("candidate",ShaderValueType.Float4),P("index",ShaderValueType.Float),P("origin",ShaderValueType.Float4),P("previous",ShaderValueType.Float3)],"candidate.z==index?origin.xyz:previous");
        Native(g,"effectOrdinal",ShaderValueType.Float,[P("candidate",ShaderValueType.Float4)],"max(0.0,candidate.y-1.0)");
        Native(g,"effectSpread",ShaderValueType.Float3,[P("random",ShaderValueType.Float3),P("initial",ShaderValueType.Float3),P("spread",ShaderValueType.Float3)],"initial+(random*2.0-1.0)*spread");
        Native(g,"effectGlobalCandidate",ShaderValueType.Float4,[P("candidate",ShaderValueType.Float4),P("partition",ShaderValueType.Float4),P("count",ShaderValueType.Float)],"float4(candidate.x,candidate.y>0.0?(candidate.y-1.0)*count+partition.x+1.0:0.0,candidate.zw)");
        var args=new[]{P("localCandidate",ShaderValueType.Float4),P("candidate",ShaderValueType.Float4),P("header",ShaderValueType.Float4),P("kill",ShaderValueType.Float4),P("origin",ShaderValueType.Float3),P("velocity",ShaderValueType.Float3),P("oldP",ShaderValueType.Float4),P("oldV",ShaderValueType.Float4),P("previousHeader",ShaderValueType.Float4),P("common",ShaderValueType.Float4),P("oldCommon",ShaderValueType.Float4)};
        string alive="localCandidate.y>0.0&&!(header.x>=kill.y&&localCandidate.y<=kill.z)",reuse="oldV.w==candidate.y&&header.y==previousHeader.y&&common.y==oldCommon.y&&oldP.w==candidate.x&&all(oldP.xyz==origin)&&all(oldV.xyz==velocity)";
        Native(g,"effectBirth",ShaderValueType.Float4,args,alive+"?("+reuse+"?oldP:float4(origin,candidate.x)):float4(0.0,0.0,0.0,-86400.0)");
        Native(g,"effectVelocity",ShaderValueType.Float4,args,alive+"?("+reuse+"?oldV:float4(velocity,candidate.y)):float4(0.0)");
        var best=g.Constant(new Vector4(0,0,-1,0));
        var localSlot=g.Call<ShaderFloat>("effectLocalSlot",Source,ShaderValue.From(slot),ShaderValue.From(Lane(g,partition,1)));
        var capacity=Lane(g,partition,2);
        for(int i=0;i<GpuParticleEffectOptions.MaximumSections;i++)
        {
            var row=Row(2+i*2);var index=g.Constant((float)i);var count=g.Call<ShaderFloat>("effectRowCount",Source,ShaderValue.From(row),ShaderValue.From(header),ShaderValue.From(kill),ShaderValue.From(index));
            var number=g.Call<ShaderFloat>("effectRowOrdinal",Source,ShaderValue.From(localSlot),ShaderValue.From(capacity),ShaderValue.From(row),ShaderValue.From(count));
            var candidate=g.Call<ShaderFloat4>("effectCandidate",Source,ShaderValue.From(number),ShaderValue.From(row),ShaderValue.From(kill),ShaderValue.From(index));
            best=g.Call<ShaderFloat4>("effectBest",Source,ShaderValue.From(candidate),ShaderValue.From(best));kill=g.Call<ShaderFloat4>("effectKillSelect",Source,ShaderValue.From(row),ShaderValue.From(header),ShaderValue.From(kill),ShaderValue.From(index));
        }
        var origin=g.Constant(Vector3.Zero);for(int i=0;i<GpuParticleEffectOptions.MaximumSections;i++)origin=g.Call<ShaderFloat3>("effectOriginSelect",Source,ShaderValue.From(best),ShaderValue.From(g.Constant((float)i)),ShaderValue.From(Row(3+i*2)),ShaderValue.From(origin));
        if(options.Emitters.Any(e=>e.Geometry.Emitter.BirthPath is not null))
        {
            var birthClock=Lane(g,best,0);var offset=g.Constant(Vector3.Zero);
            for(int e=0;e<options.Emitters.Count;e++)
            {
                var emitter=options.Emitters[e].Geometry.Emitter;
                if(emitter.BirthPath is{} path)
                    offset=Pick(g,slot,options.SlotOffset(e),emitter.Capacity,GpuParticleBirthPathAuthoring.Evaluate(g,birthClock,path),offset,ShaderValueType.Float3);
            }
            origin=g.Add(origin,offset);
        }
        var emission=g.Call<ShaderFloat>("effectOrdinal",Source,ShaderValue.From(best));var seed=Lane(g,partition,3);var random=Random(g,emission,seed);var spawn=Random(g,emission,g.Add(seed,g.Constant(197f)));
        var birthOrigin=g.Call<ShaderFloat3>("effectSpread",Source,ShaderValue.From(spawn),ShaderValue.From(origin),ShaderValue.From(spawnExtent));
        var velocity=g.Call<ShaderFloat3>("effectSpread",Source,ShaderValue.From(random),ShaderValue.From(initialVelocity),ShaderValue.From(velocitySpread));
        var global=g.Call<ShaderFloat4>("effectGlobalCandidate",Source,ShaderValue.From(best),ShaderValue.From(partition),ShaderValue.From(g.Constant((float)options.Emitters.Count)));
        var values=new[]{ShaderValue.From(best),ShaderValue.From(global),ShaderValue.From(header),ShaderValue.From(kill),ShaderValue.From(birthOrigin),ShaderValue.From(velocity),ShaderValue.From(oldBirth),ShaderValue.From(oldVelocity),ShaderValue.From(previousHeader),ShaderValue.From(common),ShaderValue.From(oldCommon)};
        Native(g,"effectActiveBirth",ShaderValueType.Float4,[P("partition",ShaderValueType.Float4),P("value",ShaderValueType.Float4)],"partition.x>=0.0?value:float4(0.0,0.0,0.0,-86400.0)");
        Native(g,"effectActiveVelocity",ShaderValueType.Float4,[P("partition",ShaderValueType.Float4),P("value",ShaderValueType.Float4)],"partition.x>=0.0?value:float4(0.0)");
        var outputBirth=g.Call<ShaderFloat4>("effectActiveBirth",Source,ShaderValue.From(partition),ShaderValue.From(g.Call<ShaderFloat4>("effectBirth",Source,values)));
        var outputVelocity=g.Call<ShaderFloat4>("effectActiveVelocity",Source,ShaderValue.From(partition),ShaderValue.From(g.Call<ShaderFloat4>("effectVelocity",Source,values)));
        c.ComputePair(id+"-state",b.BuildComputePair("sharedFiniteEffectBirths",new("births",outputBirth),new("velocities",outputVelocity)),new("births",effect.Births),new("velocities",effect.Velocities));
        b=EffectShader(options,RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");
        Native(g,"effectPackSource",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2)],"floor(uv*extent)*float2(0.5,1.0)-float2(frac(floor(uv.x*extent.x)*0.5),0.0)");
        var packedExtent=g.Constant(new Vector2(options.PackedStateExtent.Width,options.PackedStateExtent.Height));
        var texel=g.Call<ShaderFloat2>("effectPackSource",Source,ShaderValue.From(uv),ShaderValue.From(packedExtent));
        var birth=g.LoadBufferTexel(b.Buffer("effectBirths",effect.Births,TextureFilter.Nearest),texel);var v=g.LoadBufferTexel(b.Buffer("effectVelocities",effect.Velocities,TextureFilter.Nearest),texel);
        Native(g,"effectPackRecord",ShaderValueType.Float4,[P("uv",ShaderValueType.Float2),P("extent",ShaderValueType.Float2),P("birth",ShaderValueType.Float4),P("velocity",ShaderValueType.Float4)],"floor(uv.x*extent.x)-2.0*floor(uv.x*extent.x*.5)==0.0?birth:velocity");
        c.Compute(id+"-pack-state",effect.PackedState,b.Build("sharedFiniteEffectPackedState",g.Call<ShaderFloat4>("effectPackRecord",Source,ShaderValue.From(uv),ShaderValue.From(packedExtent),ShaderValue.From(birth),ShaderValue.From(v))));c.Resources.StoreHistory(previousState,effect.PackedState);
    }
}
