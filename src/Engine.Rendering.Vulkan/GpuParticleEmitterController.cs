using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A bounded emission interval or one identified burst. Coordinates are mesh-local;
/// an identity Instance.World makes them world coordinates. Birth origin is fixed for this section.</summary>
public sealed record GpuParticleEmissionSection(float StartTime,float EndTime,int FirstOrdinal,float RateFraction,
    int BurstCount,int EventId,Vector3 Origin,bool Open=false,bool Kill=false)
{
    public Vector4 Schedule=>new(StartTime,EndTime,FirstOrdinal,Kill?2:BurstCount>0?-BurstCount:RateFraction);
    public int CountAt(float time,float rate)
    {
        if(Kill)return 0;if(BurstCount>0)return time>=StartTime?BurstCount:0;
        float count=MathF.Floor(MathF.Max(0,MathF.Min(time,EndTime)-StartTime)*rate+RateFraction);
        if(!float.IsFinite(count)||count<0||count>GpuParticleEmitterOptions.MaximumOrdinal)throw new RenderContractException("GPU_EMITTER_ORDINAL_EXHAUSTED");
        return (int)count;
    }
}

/// <summary>Owned finite emitter input. A single GPU control pass accepts this packet atomically.
/// Ordinary same-clock changes wait for the next advance; a new Epoch explicitly resets the packet.</summary>
public sealed class GpuParticleEmitterFrame
{
    private readonly GpuParticleEmissionSection[] sections;
    public float Time {get;}
    public int Epoch {get;}
    public float KillTime {get;}
    public int KilledBirthCount {get;}
    public Vector3 EmitterOrigin {get;}
    public bool Paused {get;}
    public float LastCommandTime {get;}
    public GpuParticleEmissionSection[] Sections=>sections.ToArray();
    public GpuParticleEmitterFrame(float time,int epoch,float killTime,int killedBirthCount,Vector3 emitterOrigin,
        IEnumerable<GpuParticleEmissionSection> sections,bool paused=false,float? lastCommandTime=null)
    {Time=time;Epoch=epoch;KillTime=killTime;KilledBirthCount=killedBirthCount;EmitterOrigin=emitterOrigin;
        this.sections=sections?.ToArray()??throw new RenderContractException("GPU_EMITTER_SECTIONS");Paused=paused;
        LastCommandTime=lastCommandTime??Math.Max(time,this.sections.LastOrDefault() is {} last?(last.Open?last.StartTime:last.EndTime):time);}
    public int ScheduledBirthCount(GpuParticleEmitterOptions options)=>sections.Sum(row=>row.CountAt(Time,options.Rate));
    public int SlotReuseCount(GpuParticleEmitterOptions options)=>Math.Max(0,ScheduledBirthCount(options)-options.Capacity);
    public void Validate(GpuParticleEmitterOptions options)
    {
        options.Validate();GpuParticleAuthoring.ValidateTime(Time);GpuParticleAuthoring.ValidateTime(KillTime);GpuParticleAuthoring.ValidateTime(LastCommandTime);
        if(Epoch is <1 or >GpuParticleEmitterOptions.MaximumOrdinal||KilledBirthCount is <0 or >GpuParticleEmitterOptions.MaximumOrdinal
            ||sections.Length>GpuParticleEmitterOptions.MaximumSections||!options.ContainsOrigin(EmitterOrigin))throw new RenderContractException("GPU_EMITTER_FRAME");
        int first=0;float fraction=0,last=-86400;var ids=new HashSet<int>();
        for(int i=0;i<sections.Length;i++)
        {
            var row=sections[i]??throw new RenderContractException("GPU_EMITTER_SECTION_ORDER");GpuParticleAuthoring.ValidateTime(row.StartTime);GpuParticleAuthoring.ValidateTime(row.EndTime);
            if(row.StartTime<last||row.EndTime<row.StartTime||row.FirstOrdinal!=first||!options.ContainsOrigin(row.Origin)
                ||row.BurstCount<0||row.RateFraction!=fraction||row.Open&&i!=sections.Length-1)
                throw new RenderContractException("GPU_EMITTER_SECTION_ORDER");
            if(row.Kill)
            {if(row.BurstCount!=0||row.EventId!=0||row.Open||row.StartTime!=row.EndTime)throw new RenderContractException("GPU_EMITTER_KILL_SECTION");}
            else if(row.BurstCount>0)
            {
                if(row.EventId is <1 or >GpuParticleEmitterOptions.MaximumOrdinal||!ids.Add(row.EventId)||row.EndTime!=row.StartTime||row.Open)
                    throw new RenderContractException("GPU_EMITTER_EVENT_ID");
            }
            else
            {
                if(row.EventId!=0||!float.IsFinite(row.RateFraction)||row.RateFraction is <0 or >=1)
                    throw new RenderContractException("GPU_EMITTER_RATE_PHASE");
                float phase=(row.EndTime-row.StartTime)*options.Rate+fraction;fraction=phase-MathF.Floor(phase);
            }
            long count=(long)first+row.CountAt(row.EndTime,options.Rate);
            if(count>GpuParticleEmitterOptions.MaximumOrdinal)throw new RenderContractException("GPU_EMITTER_ORDINAL_EXHAUSTED");
            first=(int)count;last=row.EndTime;
        }
        if(KilledBirthCount>first)throw new RenderContractException("GPU_EMITTER_KILL_CURSOR");
        if(sections.LastOrDefault() is {} final&&LastCommandTime<(final.Open?final.StartTime:final.EndTime))throw new RenderContractException("GPU_EMITTER_COMMAND_ORDER");
    }
}

/// <summary>Small CPU presentation-input controller. It never updates or reads individual GPU particles.
/// Commands are chronological; bursts are identified and idempotent; total schedule is bounded.</summary>
public sealed class GpuParticleEmitterController
{
    private sealed class State
    {
        public List<GpuParticleEmissionSection> Rows=[];
        public Vector3 Origin;public float Fraction,LastCommand,KillTime=-86400;public int Next,Epoch=1,Killed;
        public State Copy()=>new(){Rows=Rows.ToList(),Origin=Origin,Fraction=Fraction,LastCommand=LastCommand,
            KillTime=KillTime,Next=Next,Epoch=Epoch,Killed=Killed};
    }
    private State state;
    public GpuParticleEmitterOptions Options {get;}
    public float Time {get;private set;}
    public bool Paused {get;private set;}
    public bool Running=>state.Rows.LastOrDefault()?.Open==true;
    public GpuParticleEmitterController(GpuParticleEmitterOptions options,float initialTime=0,bool running=true)
    {
        Options=options??throw new ArgumentNullException(nameof(options));options.Validate();GpuParticleAuthoring.ValidateTime(initialTime);
        Time=initialTime;state=new(){Origin=options.Origin,LastCommand=initialTime};if(running)Start(initialTime);
    }
    public void Pause()=>Paused=true;
    public void Resume()=>Paused=false;
    public void Seek(float time){GpuParticleAuthoring.ValidateTime(time);Time=time;}
    public void Advance(float delta){ValidateDelta(delta);if(!Paused)Seek(Time+delta);}
    public void Step(float delta){ValidateDelta(delta);Seek(Time+delta);}
    private void ValidateDelta(float delta)
    {if(!float.IsFinite(delta)||delta<0||delta>Options.MaximumDeltaSeconds)throw new RenderContractException("GPU_EMITTER_STEP");}
    private void Change(float time,Action<State> mutate)
    {
        GpuParticleAuthoring.ValidateTime(time);if(time<state.LastCommand)throw new RenderContractException("GPU_EMITTER_COMMAND_ORDER");
        var next=state.Copy();mutate(next);next.LastCommand=time;
        MakeFrame(next,Math.Max(time,Time),Paused).Validate(Options);state=next;
    }
    private void Close(State next,float time)
    {
        if(next.Rows.LastOrDefault() is not {Open:true} row)return;
        row=row with{EndTime=time,Open=false};next.Rows[^1]=row;
        float phase=(time-row.StartTime)*Options.Rate+row.RateFraction;
        int births=row.CountAt(time,Options.Rate);next.Next=checked(next.Next+births);next.Fraction=phase-births;
    }
    private static void Open(State next,float time)
        =>next.Rows.Add(new(time,time,next.Next,next.Fraction,0,0,next.Origin,true));
    public void Start()=>Start(Time);
    public void Start(float time)=>Change(time,next=>{if(next.Rows.LastOrDefault()?.Open!=true)Open(next,time);});
    public void Stop()=>Stop(Time);
    public void Stop(float time)=>Change(time,next=>Close(next,time));
    public void Move(Vector3 origin)=>Move(Time,origin);
    public void Move(float time,Vector3 origin)
    {
        if(!Options.ContainsOrigin(origin))throw new RenderContractException("GPU_EMITTER_ORIGIN_BOUNDS");
        Change(time,next=>{bool running=next.Rows.LastOrDefault()?.Open==true;Close(next,time);next.Origin=origin;if(running)Open(next,time);});
    }
    public void Burst(int eventId,int count)=>Burst(Time,eventId,count);
    public void Burst(float time,int eventId,int count)
    {
        if(eventId is <1 or >GpuParticleEmitterOptions.MaximumOrdinal||count is <1 or >GpuParticleEmitterOptions.MaximumOrdinal)
            throw new RenderContractException("GPU_EMITTER_BURST");
        var prior=state.Rows.SingleOrDefault(row=>row.EventId==eventId);
        if(prior is not null)
        {if(prior.StartTime==time&&prior.BurstCount==count)return;
            throw new RenderContractException("GPU_EMITTER_EVENT_CONFLICT");}
        Change(time,next=>
        {
            bool running=next.Rows.LastOrDefault()?.Open==true;Close(next,time);
            next.Rows.Add(new(time,time,next.Next,next.Fraction,count,eventId,next.Origin));next.Next=checked(next.Next+count);
            if(running)Open(next,time);
        });
    }
    public void Kill()=>Kill(Time);
    public void Kill(float time)=>Change(time,next=>
    {Close(next,time);next.Rows.Add(new(time,time,next.Next,next.Fraction,0,0,next.Origin,Kill:true));next.KillTime=time;next.Killed=next.Next;});
    public void Reset(float time,bool running=true)
    {
        GpuParticleAuthoring.ValidateTime(time);
        if(state.Epoch==GpuParticleEmitterOptions.MaximumOrdinal)throw new RenderContractException("GPU_EMITTER_EPOCH_EXHAUSTED");
        var next=new State{Epoch=state.Epoch+1,Origin=state.Origin,LastCommand=time};if(running)Open(next,time);
        MakeFrame(next,time,Paused).Validate(Options);state=next;Time=time;
    }
    private static GpuParticleEmitterFrame MakeFrame(State state,float time,bool paused)
        =>new(time,state.Epoch,state.KillTime,state.Killed,state.Origin,
            state.Rows.Select(row=>row.Open?row with{EndTime=Math.Max(row.StartTime,time)}:row),paused,state.LastCommand);
    public GpuParticleEmitterFrame Frame()=>Frame(Time);
    public GpuParticleEmitterFrame Frame(float time)
    {var result=MakeFrame(state,time,Paused);result.Validate(Options);return result;}
    public string Save()=>GpuParticleEmitterSnapshotJson.Write(Options,Frame());
    public static GpuParticleEmitterController Restore(string json)
    {
        var snapshot=GpuParticleEmitterSnapshotJson.Parse(json);var frame=snapshot.Frame;
        var result=new GpuParticleEmitterController(snapshot.Options,frame.Time,false){Paused=frame.Paused};
        var rows=frame.Sections;var open=rows.LastOrDefault() is {Open:true};
        int next=rows.Length==0?0:open?rows[^1].FirstOrdinal:rows[^1].FirstOrdinal+rows[^1].CountAt(rows[^1].EndTime,snapshot.Options.Rate);
        float fraction=rows.Length==0?0:rows[^1].RateFraction;
        if(rows.LastOrDefault() is {BurstCount:0,Open:false} rate)
        {float phase=(rate.EndTime-rate.StartTime)*snapshot.Options.Rate+rate.RateFraction;fraction=phase-MathF.Floor(phase);}
        result.state=new(){Rows=rows.ToList(),Origin=frame.EmitterOrigin,Epoch=frame.Epoch,KillTime=frame.KillTime,Killed=frame.KilledBirthCount,
            Next=next,Fraction=fraction,LastCommand=frame.LastCommandTime};
        return result;
    }
}

public sealed record GpuParticleEmitterSnapshot(GpuParticleEmitterOptions Options,GpuParticleEmitterFrame Frame);

/// <summary>Versioned owned effect options, finite command schedule and playback clock. No GPU checkpoint.
/// Manual bounded JSON avoids reflection-only serialization in cooked engine paths.</summary>
public static class GpuParticleEmitterSnapshotJson
{
    private static void Fields(JsonElement value,params string[] expected)
    {
        if(value.ValueKind!=JsonValueKind.Object)throw new RenderContractException("GPU_EMITTER_SNAPSHOT_FIELDS");
        var actual=value.EnumerateObject().Select(p=>p.Name).ToArray();
        if(actual.Length!=expected.Length||actual.Distinct(StringComparer.Ordinal).Count()!=actual.Length||actual.Any(name=>!expected.Contains(name,StringComparer.Ordinal)))
            throw new RenderContractException("GPU_EMITTER_SNAPSHOT_FIELDS");
    }
    public static string Write(GpuParticleEmitterOptions options,GpuParticleEmitterFrame frame)
    {
        frame.Validate(options);using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            void V(string name,Vector3 value){w.WriteStartArray(name);w.WriteNumberValue(value.X);w.WriteNumberValue(value.Y);w.WriteNumberValue(value.Z);w.WriteEndArray();}
            w.WriteStartObject();w.WriteNumber("schemaVersion",options.BirthPath is not null?3:options.PackStateHistory?2:1);w.WriteString("algorithm","finite-ring-emitter-v1");
            w.WriteStartObject("options");w.WriteNumber("capacity",options.Capacity);w.WriteNumber("seed",options.Seed);w.WriteNumber("rate",options.Rate);
            w.WriteNumber("lifetime",options.LifetimeSeconds);w.WriteNumber("radius",options.Radius);w.WriteNumber("maximumDelta",options.MaximumDeltaSeconds);
            V("origin",options.Origin);V("originMinimum",options.OriginMinimum);V("originMaximum",options.OriginMaximum);V("spawnExtent",options.SpawnExtent);
            V("velocity",options.Velocity);V("velocitySpread",options.VelocitySpread);V("gravity",options.Gravity);
            if(options.PackStateHistory||options.BirthPath is not null)w.WriteBoolean("packStateHistory",options.PackStateHistory);
            if(options.BirthPath is{} path)
            {
                w.WriteStartObject("birthPath");w.WriteNumber("startTime",path.StartTime);w.WriteNumber("endTime",path.EndTime);
                V("startOffset",path.StartOffset);V("controlOffset",path.ControlOffset);V("endOffset",path.EndOffset);w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteStartObject("frame");w.WriteNumber("time",frame.Time);w.WriteNumber("epoch",frame.Epoch);w.WriteNumber("killTime",frame.KillTime);
            w.WriteNumber("killedBirthCount",frame.KilledBirthCount);w.WriteBoolean("paused",frame.Paused);w.WriteNumber("lastCommand",frame.LastCommandTime);V("origin",frame.EmitterOrigin);
            w.WriteStartArray("sections");foreach(var row in frame.Sections)
            {w.WriteStartObject();w.WriteNumber("start",row.StartTime);w.WriteNumber("end",row.EndTime);w.WriteNumber("firstOrdinal",row.FirstOrdinal);
                w.WriteNumber("fraction",row.RateFraction);w.WriteNumber("burstCount",row.BurstCount);w.WriteNumber("eventId",row.EventId);w.WriteBoolean("open",row.Open);w.WriteBoolean("kill",row.Kill);V("origin",row.Origin);w.WriteEndObject();}
            w.WriteEndArray();w.WriteEndObject();w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static GpuParticleEmitterSnapshot Parse(string json)
    {
        if(json is null||Encoding.UTF8.GetByteCount(json)>65536)throw new RenderContractException("GPU_EMITTER_SNAPSHOT_BOUNDS");
        try
        {
            using var doc=JsonDocument.Parse(json,new(){MaxDepth=6});var root=doc.RootElement;
            Fields(root,"schemaVersion","algorithm","options","frame");
            int version=root.GetProperty("schemaVersion").GetInt32();
            if(version is not(1 or 2 or 3)||root.GetProperty("algorithm").GetString()!="finite-ring-emitter-v1")throw new RenderContractException("GPU_EMITTER_SNAPSHOT_VERSION");
            static Vector3 V(JsonElement value,string name){var a=value.GetProperty(name);if(a.GetArrayLength()!=3)throw new RenderContractException("GPU_EMITTER_SNAPSHOT_VECTOR");return new(a[0].GetSingle(),a[1].GetSingle(),a[2].GetSingle());}
            var o=root.GetProperty("options");
            string[] optionFields=["capacity","seed","rate","lifetime","radius","maximumDelta","origin","originMinimum","originMaximum","spawnExtent","velocity","velocitySpread","gravity"];
            Fields(o,version==3?optionFields.Concat(["packStateHistory","birthPath"]).ToArray():version==2?optionFields.Append("packStateHistory").ToArray():optionFields);
            if(version==2&&!o.GetProperty("packStateHistory").GetBoolean())throw new RenderContractException("GPU_EMITTER_SNAPSHOT_VERSION");
            GpuParticleBirthPathOptions? birthPath=null;
            if(version==3)
            {
                var path=o.GetProperty("birthPath");Fields(path,"startTime","endTime","startOffset","controlOffset","endOffset");
                birthPath=new(){StartTime=path.GetProperty("startTime").GetSingle(),EndTime=path.GetProperty("endTime").GetSingle(),
                    StartOffset=V(path,"startOffset"),ControlOffset=V(path,"controlOffset"),EndOffset=V(path,"endOffset")};birthPath.Validate();
            }
            var options=new GpuParticleEmitterOptions{Capacity=o.GetProperty("capacity").GetInt32(),Seed=o.GetProperty("seed").GetInt32(),
                Rate=o.GetProperty("rate").GetSingle(),LifetimeSeconds=o.GetProperty("lifetime").GetSingle(),Radius=o.GetProperty("radius").GetSingle(),MaximumDeltaSeconds=o.GetProperty("maximumDelta").GetSingle(),
                Origin=V(o,"origin"),OriginMinimum=V(o,"originMinimum"),OriginMaximum=V(o,"originMaximum"),SpawnExtent=V(o,"spawnExtent"),Velocity=V(o,"velocity"),VelocitySpread=V(o,"velocitySpread"),Gravity=V(o,"gravity"),PackStateHistory=version>=2&&o.GetProperty("packStateHistory").GetBoolean(),BirthPath=birthPath};
            var f=root.GetProperty("frame");Fields(f,"time","epoch","killTime","killedBirthCount","paused","lastCommand","origin","sections");
            var rows=f.GetProperty("sections");if(rows.GetArrayLength()>GpuParticleEmitterOptions.MaximumSections)throw new RenderContractException("GPU_EMITTER_SECTIONS");
            foreach(var row in rows.EnumerateArray())Fields(row,"start","end","firstOrdinal","fraction","burstCount","eventId","open","kill","origin");
            var sections=rows.EnumerateArray().Select(r=>new GpuParticleEmissionSection(r.GetProperty("start").GetSingle(),r.GetProperty("end").GetSingle(),r.GetProperty("firstOrdinal").GetInt32(),
                r.GetProperty("fraction").GetSingle(),r.GetProperty("burstCount").GetInt32(),r.GetProperty("eventId").GetInt32(),V(r,"origin"),r.GetProperty("open").GetBoolean(),r.GetProperty("kill").GetBoolean())).ToArray();
            var frame=new GpuParticleEmitterFrame(f.GetProperty("time").GetSingle(),f.GetProperty("epoch").GetInt32(),f.GetProperty("killTime").GetSingle(),f.GetProperty("killedBirthCount").GetInt32(),V(f,"origin"),sections,f.GetProperty("paused").GetBoolean(),f.GetProperty("lastCommand").GetSingle());
            frame.Validate(options);return new(options,frame);
        }
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        {throw new RenderContractException("GPU_EMITTER_SNAPSHOT_INVALID: "+error.Message);}
    }
}
