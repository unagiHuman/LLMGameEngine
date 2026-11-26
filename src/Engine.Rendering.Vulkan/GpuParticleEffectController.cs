using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One immutable recipe in a shared finite particle effect.</summary>
public sealed record GpuParticleEffectEmitter(string Id,GpuBillboardParticleOptions Geometry,
    GpuBillboardAppearanceOptions Appearance,Texture2DAsset Atlas);

/// <summary>Ordered emitter partitions and two shared particle Histories. Larger effects require an explicit DeviceBudget.
/// Recipe, order, partition and atlas changes require a complete authored candidate.</summary>
public sealed class GpuParticleEffectOptions
{
    public const int MaximumEmitters=3,MaximumSections=8,MaximumCapacity=128;
    public const int BudgetedMaximumEmitters=8,BudgetedMaximumCapacity=131072;
    private readonly GpuParticleEffectEmitter[] emitters;
    private readonly int[] offsets;
    public IReadOnlyList<GpuParticleEffectEmitter> Emitters=>Array.AsReadOnly(emitters);
    public int TotalCapacity {get;}
    public RenderBudgetPolicy? DeviceBudget {get;}
    public ForwardMaterialBlend Blend {get;}
    public int MaximumBirthCount=>GpuParticleEmitterOptions.MaximumOrdinal/emitters.Length;
    public RenderBufferExtent StateExtent=>new(Math.Min(TotalCapacity,512),Math.Max(1,TotalCapacity/512));
    public RenderBufferExtent PackedStateExtent=>new(StateExtent.Width*2,StateExtent.Height);
    public RenderBufferExtent VertexExtent=>new(Math.Min(TotalCapacity*8,512),Math.Max(1,TotalCapacity*8/512));
    public RenderGeometryBounds GeometryBounds {get;}
    public Vector3 DeadPosition=>emitters[0].Geometry.Emitter.Origin;
    public GpuParticleEffectOptions(IEnumerable<GpuParticleEffectEmitter> emitters,int? totalCapacity=null)
        :this(emitters,totalCapacity,null) { }

    public GpuParticleEffectOptions(IEnumerable<GpuParticleEffectEmitter> emitters,int? totalCapacity,
        RenderBudgetPolicy? deviceBudget,ForwardMaterialBlend blend=ForwardMaterialBlend.Premultiplied)
    {
        if(blend is not (ForwardMaterialBlend.Premultiplied or ForwardMaterialBlend.Additive))
            throw new RenderContractException("GPU_EFFECT_BLEND");
        DeviceBudget=deviceBudget;Blend=blend;
        int emitterLimit=deviceBudget is null?MaximumEmitters:BudgetedMaximumEmitters;
        int capacityLimit=deviceBudget is null?MaximumCapacity:BudgetedMaximumCapacity;
        this.emitters=emitters?.Take(emitterLimit+1).ToArray()??throw new RenderContractException("GPU_EFFECT_OPTIONS");
        if(this.emitters.Length<1||this.emitters.Length>emitterLimit)
            throw new RenderContractException("GPU_EFFECT_EMITTERS",$"Requires 1..{emitterLimit} emitters.");
        var ids=new HashSet<string>(StringComparer.Ordinal);offsets=new int[this.emitters.Length];int count=0;
        Vector3 lo=new(float.PositiveInfinity),hi=new(float.NegativeInfinity);
        for(int i=0;i<this.emitters.Length;i++)
        {
            var e=this.emitters[i]??throw new RenderContractException("GPU_EFFECT_OPTIONS");
            RenderCompositionDeclaration.Id(e.Id);if(e.Id.Length>32||!ids.Add(e.Id))throw new RenderContractException("GPU_EFFECT_EMITTER_ID");
            if(e.Geometry is null||e.Appearance is null||e.Atlas is null)throw new RenderContractException("GPU_EFFECT_OPTIONS");
            if(deviceBudget is not null)
                this.emitters[i]=e=e with { Geometry=e.Geometry with {DeviceBudget=deviceBudget} };
            e.Geometry.Validate();e.Appearance.Validate();
            if(!e.Geometry.InterpolatedAppearance||!e.Geometry.TemporalAppearance||!e.Geometry.Emitter.PackStateHistory
                ||e.Atlas.ColorSpace!=TextureColorSpace.Data||e.Atlas.Width%e.Geometry.AtlasColumns!=0||e.Atlas.Height%e.Geometry.AtlasRows!=0)
                throw new RenderContractException("GPU_EFFECT_APPEARANCE");
            offsets[i]=count;count=checked(count+e.Geometry.Emitter.Capacity);
            var bounds=e.Geometry.GeometryBounds;lo=Vector3.Min(lo,bounds.Minimum);hi=Vector3.Max(hi,bounds.Maximum);
        }
        int capacity=8;while(capacity<count&&capacity<=capacityLimit)capacity*=2;
        TotalCapacity=totalCapacity??capacity;
        if(TotalCapacity<8||TotalCapacity>capacityLimit||(TotalCapacity&(TotalCapacity-1))!=0||TotalCapacity<count)
            throw new RenderContractException("GPU_EFFECT_CAPACITY",$"Power-of-two capacity must cover {count} slots and be within 8..{capacityLimit}.");
        deviceBudget?.ValidateInput(InputBytes);
        GeometryBounds=new(lo,hi);GeometryBounds.Validate();
    }
    internal long InputBytes=>checked(TotalCapacity*152L + emitters.Sum(e=>(long)e.Atlas.LogicalBytes+MaximumSections*32L));
    internal RenderBufferExtent PacketExtent=>new(8,Math.Max(16,(emitters.Length+1)*4));
    public int SlotOffset(int emitterIndex)
    {if(emitterIndex<0||emitterIndex>=emitters.Length)throw new RenderContractException("GPU_EFFECT_EMITTER_INDEX");return offsets[emitterIndex];}
    internal int Index(string id)
    {int i=Array.FindIndex(emitters,e=>e.Id==id);if(i<0)throw new RenderContractException("GPU_EFFECT_EMITTER_ID");return i;}
    public int GlobalIdentity(int emitterIndex,int localGeneration)
    {
        _=SlotOffset(emitterIndex);if(localGeneration is <1||localGeneration>MaximumBirthCount)throw new RenderContractException("GPU_EFFECT_ORDINAL_EXHAUSTED");
        return checked((localGeneration-1)*emitters.Length+emitterIndex+1);
    }
}

public sealed record GpuParticleEffectEmitterFrame(string Id,GpuParticleEmitterFrame Frame);

/// <summary>Owned common-clock input. All emitter rows are validated before one shared input definition is updated.</summary>
public sealed class GpuParticleEffectFrame
{
    private readonly GpuParticleEffectEmitterFrame[] emitters;
    public float Time {get;}
    public int Epoch {get;}
    public bool Paused {get;}
    public IReadOnlyList<GpuParticleEffectEmitterFrame> Emitters=>Array.AsReadOnly(emitters);
    public GpuParticleEffectFrame(float time,int epoch,IEnumerable<GpuParticleEffectEmitterFrame> emitters,bool paused=false)
    {Time=time;Epoch=epoch;Paused=paused;this.emitters=emitters?.Take(GpuParticleEffectOptions.BudgetedMaximumEmitters+1).ToArray()??throw new RenderContractException("GPU_EFFECT_FRAME");}
    public void Validate(GpuParticleEffectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);GpuParticleAuthoring.ValidateTime(Time);
        if(Epoch is <1 or >GpuParticleEmitterOptions.MaximumOrdinal||emitters.Length!=options.Emitters.Count)throw new RenderContractException("GPU_EFFECT_FRAME");
        for(int i=0;i<emitters.Length;i++)
        {
            var e=emitters[i]??throw new RenderContractException("GPU_EFFECT_FRAME");var recipe=options.Emitters[i];
            if(e.Id!=recipe.Id||e.Frame is null||e.Frame.Time!=Time||e.Frame.Paused!=Paused)throw new RenderContractException("GPU_EFFECT_FRAME_ORDER");
            var rows=e.Frame.Sections;if(rows.Length>GpuParticleEffectOptions.MaximumSections)throw new RenderContractException("GPU_EFFECT_SECTIONS");
            e.Frame.Validate(recipe.Geometry.Emitter);
            foreach(var row in rows)
            {
                long count=(long)row.FirstOrdinal+row.CountAt(row.EndTime,recipe.Geometry.Emitter.Rate);
                if(count>options.MaximumBirthCount)throw new RenderContractException("GPU_EFFECT_ORDINAL_EXHAUSTED");
            }
        }
    }
}

/// <summary>Transactional CPU command input. A failed command leaves every emitter and the common clock unchanged.
/// Particle state remains GPU-owned; Save stores finite declarations and commands, never a GPU checkpoint.</summary>
public sealed class GpuParticleEffectController
{
    private GpuParticleEmitterController[] controllers;
    public GpuParticleEffectOptions Options {get;}
    public float Time {get;private set;}
    public int Epoch {get;private set;}=1;
    public bool Paused {get;private set;}
    public GpuParticleEffectController(GpuParticleEffectOptions options,float initialTime=0,bool running=true)
    {
        Options=options??throw new ArgumentNullException(nameof(options));GpuParticleAuthoring.ValidateTime(initialTime);Time=initialTime;
        controllers=options.Emitters.Select(e=>new GpuParticleEmitterController(e.Geometry.Emitter,initialTime,running)).ToArray();Frame().Validate(options);
    }
    private GpuParticleEffectFrame Make(GpuParticleEmitterController[] candidate,float time,int epoch,bool paused)
        =>new(time,epoch,candidate.Select((c,i)=>new GpuParticleEffectEmitterFrame(Options.Emitters[i].Id,c.Frame(time))),paused);
    private GpuParticleEmitterController[] Copy()=>controllers.Select(c=>GpuParticleEmitterController.Restore(c.Save())).ToArray();
    private void Change(string id,Action<GpuParticleEmitterController> action)
    {
        int index=Options.Index(id);var next=Copy();action(next[index]);Make(next,Time,Epoch,Paused).Validate(Options);controllers=next;
    }
    public void Pause(){foreach(var c in controllers)c.Pause();Paused=true;}
    public void Resume(){foreach(var c in controllers)c.Resume();Paused=false;}
    public void Seek(float time)
    {
        GpuParticleAuthoring.ValidateTime(time);var next=Copy();foreach(var c in next)c.Seek(time);
        Make(next,time,Epoch,Paused).Validate(Options);controllers=next;Time=time;
    }
    private void Delta(float delta)
    {if(!float.IsFinite(delta)||delta<0||Options.Emitters.Any(e=>delta>e.Geometry.Emitter.MaximumDeltaSeconds))throw new RenderContractException("GPU_EFFECT_STEP");}
    public void Advance(float delta){Delta(delta);if(!Paused)Seek(Time+delta);}
    public void Step(float delta){Delta(delta);Seek(Time+delta);}
    public void Start(string id)=>Change(id,c=>c.Start(Time));
    public void Stop(string id)=>Change(id,c=>c.Stop(Time));
    public void Move(string id,Vector3 origin)=>Change(id,c=>c.Move(Time,origin));
    public void Burst(string id,int eventId,int count)=>Change(id,c=>c.Burst(Time,eventId,count));
    public void Kill(string id)=>Change(id,c=>c.Kill(Time));
    public void ResetEmitter(string id,bool running=true)=>Change(id,c=>c.Reset(Time,running));
    private void ChangeAt(string id,float time,Action<GpuParticleEmitterController> action)
    {
        GpuParticleAuthoring.ValidateTime(time);int index=Options.Index(id);var next=Copy();foreach(var c in next)c.Seek(time);
        action(next[index]);Make(next,time,Epoch,Paused).Validate(Options);controllers=next;Time=time;
    }
    public void Start(string id,float time)=>ChangeAt(id,time,c=>c.Start(time));
    public void Stop(string id,float time)=>ChangeAt(id,time,c=>c.Stop(time));
    public void Move(string id,float time,Vector3 origin)=>ChangeAt(id,time,c=>c.Move(time,origin));
    public void Burst(string id,float time,int eventId,int count)
    {
        GpuParticleAuthoring.ValidateTime(time);int index=Options.Index(id);
        // Validate historical retries before moving the common playback clock. The child owns exact event conflict checks.
        if(controllers[index].Frame().Sections.Any(row=>row.EventId==eventId)){controllers[index].Burst(time,eventId,count);return;}
        ChangeAt(id,time,c=>c.Burst(time,eventId,count));
    }
    public void Kill(string id,float time)=>ChangeAt(id,time,c=>c.Kill(time));
    public void ResetEmitter(string id,float time,bool running=true)=>ChangeAt(id,time,c=>c.Reset(time,running));
    public void Reset(float time,bool running=true)
    {
        GpuParticleAuthoring.ValidateTime(time);if(Epoch==GpuParticleEmitterOptions.MaximumOrdinal)throw new RenderContractException("GPU_EFFECT_EPOCH_EXHAUSTED");
        var next=Copy();foreach(var c in next)c.Reset(time,running);Make(next,time,Epoch+1,Paused).Validate(Options);controllers=next;Time=time;Epoch++;
    }
    public GpuParticleEffectFrame Frame(){var frame=Make(controllers,Time,Epoch,Paused);frame.Validate(Options);return frame;}
    public string Save()=>GpuParticleEffectSnapshotJson.Write(Options,Frame());
    public static GpuParticleEffectController Restore(string json)
    {
        var saved=GpuParticleEffectSnapshotJson.Parse(json);var result=new GpuParticleEffectController(saved.Options,saved.Frame.Time,false);
        result.Epoch=saved.Frame.Epoch;result.Paused=saved.Frame.Paused;
        result.controllers=saved.Frame.Emitters.Select((e,i)=>GpuParticleEmitterController.Restore(GpuParticleEmitterSnapshotJson.Write(saved.Options.Emitters[i].Geometry.Emitter,e.Frame))).ToArray();
        result.Frame().Validate(saved.Options);return result;
    }
}

public sealed record GpuParticleEffectSnapshot(GpuParticleEffectOptions Options,GpuParticleEffectFrame Frame);

/// <summary>Strict bounded fully owned recipe and finite input JSON. Texture payloads are exact RGBA8 assets; GPU accepted packet state is not serialized.</summary>
public static class GpuParticleEffectSnapshotJson
{
    public const int MaximumBytes=ForwardReloadPayload.MaximumPayloadBytes;
    private static void Fields(JsonElement e,params string[] names)
    {
        if(e.ValueKind!=JsonValueKind.Object)throw new RenderContractException("GPU_EFFECT_SNAPSHOT_FIELDS");var actual=e.EnumerateObject().Select(p=>p.Name).ToArray();
        if(actual.Length!=names.Length||actual.Distinct(StringComparer.Ordinal).Count()!=actual.Length||actual.Any(n=>!names.Contains(n,StringComparer.Ordinal)))throw new RenderContractException("GPU_EFFECT_SNAPSHOT_FIELDS");
    }
    public static string Write(GpuParticleEffectOptions options,GpuParticleEffectFrame frame)
    {
        frame.Validate(options);using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            void V(string name,Vector3 value){w.WriteStartArray(name);w.WriteNumberValue(value.X);w.WriteNumberValue(value.Y);w.WriteNumberValue(value.Z);w.WriteEndArray();}
            void S(string name,RenderScalarCurve4 value){w.WriteStartArray(name);foreach(var p in new[]{value.P0,value.P1,value.P2,value.P3}){w.WriteStartArray();w.WriteNumberValue(p.X);w.WriteNumberValue(p.Y);w.WriteEndArray();}w.WriteEndArray();}
            bool hasFlow=options.Emitters.Any(e=>e.Geometry.Shape?.CurlFlow is not null);
            bool hasPath=options.Emitters.Any(e=>e.Geometry.Emitter.BirthPath is not null);
            bool extended=options.DeviceBudget is not null||options.Blend!=ForwardMaterialBlend.Premultiplied;
            w.WriteStartObject();w.WriteNumber("schemaVersion",extended?4:hasPath?3:hasFlow?2:1);w.WriteString("algorithm","shared-finite-effect-v1");w.WriteNumber("capacity",options.TotalCapacity);
            if(extended)
            {
                w.WriteString("blend",options.Blend.ToString());
                w.WritePropertyName("deviceBudget");
                if(options.DeviceBudget is { } budget)budget.WriteTo(w);else w.WriteNullValue();
            }
            w.WriteNumber("time",frame.Time);w.WriteNumber("epoch",frame.Epoch);w.WriteBoolean("paused",frame.Paused);w.WriteStartArray("emitters");
            for(int i=0;i<options.Emitters.Count;i++)
            {
                var e=options.Emitters[i];var g=e.Geometry;var a=e.Appearance;w.WriteStartObject();w.WriteString("id",e.Id);
                using(var doc=JsonDocument.Parse(GpuParticleEmitterSnapshotJson.Write(g.Emitter,frame.Emitters[i].Frame))){w.WritePropertyName("emitter");doc.RootElement.WriteTo(w);}
                w.WriteStartObject("geometry");w.WriteNumber("columns",g.AtlasColumns);w.WriteNumber("rows",g.AtlasRows);w.WriteNumber("initialSize",g.InitialSizeFraction);
                w.WriteNumber("fadeIn",g.FadeInFraction);w.WriteNumber("fadeOut",g.FadeOutFraction);w.WritePropertyName("shape");
                if(g.Shape is not{} shape)w.WriteNullValue();else
                {w.WriteStartObject();S("size",shape.SizeOverLife);w.WriteStartArray("aspect");w.WriteNumberValue(shape.Aspect.X);w.WriteNumberValue(shape.Aspect.Y);w.WriteEndArray();
                    w.WriteNumber("rotation",shape.InitialRotationRadians);w.WriteNumber("rotationSpread",shape.RotationSpreadRadians);w.WriteNumber("angular",shape.AngularVelocityRadians);w.WriteNumber("angularSpread",shape.AngularVelocitySpreadRadians);V("sway",shape.SwayAmplitude);w.WriteNumber("frequency",shape.SwayFrequencyHz);
                    if(extended||hasFlow||hasPath){w.WritePropertyName("curlFlow");if(shape.CurlFlow is not{} flow)w.WriteNullValue();else{w.WriteStartObject();V("wind",flow.WindVelocity);V("amplitude",flow.CurlAmplitude);w.WriteNumber("spatialFrequency",flow.SpatialFrequencyPerMetre);w.WriteNumber("frequency",flow.FrequencyHz);w.WriteEndObject();}}
                    w.WriteEndObject();}w.WriteEndObject();
                w.WriteStartObject("appearance");w.WriteStartArray("color");foreach(var p in new[]{a.ColorOverLife.P0,a.ColorOverLife.P1,a.ColorOverLife.P2,a.ColorOverLife.P3})
                {w.WriteStartArray();w.WriteNumberValue(p.Age);w.WriteNumberValue(p.Value.X);w.WriteNumberValue(p.Value.Y);w.WriteNumberValue(p.Value.Z);w.WriteEndArray();}w.WriteEndArray();
                S("opacityLife",a.OpacityOverLife);S("radianceLife",a.RadianceOverLife);w.WriteNumber("radiance",a.RadianceScale);w.WriteNumber("opacity",a.Opacity);w.WriteNumber("softMetres",a.SoftDistanceMetres);w.WriteEndObject();
                w.WriteBase64String("atlas",ForwardTexturePayload.Encode(e.Atlas));w.WriteEndObject();
            }
            w.WriteEndArray();w.WriteEndObject();
        }
        if(stream.Length>MaximumBytes)throw new RenderContractException("GPU_EFFECT_SNAPSHOT_BOUNDS");return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static GpuParticleEffectSnapshot Parse(string json)
    {
        if(json is null||Encoding.UTF8.GetByteCount(json)>MaximumBytes)throw new RenderContractException("GPU_EFFECT_SNAPSHOT_BOUNDS");
        try
        {
            using var doc=JsonDocument.Parse(json,new(){MaxDepth=12});var root=doc.RootElement;
            int version=root.GetProperty("schemaVersion").GetInt32();
            if(version==4)Fields(root,"schemaVersion","algorithm","capacity","blend","deviceBudget","time","epoch","paused","emitters");
            else Fields(root,"schemaVersion","algorithm","capacity","time","epoch","paused","emitters");
            if(version is not(1 or 2 or 3 or 4)||root.GetProperty("algorithm").GetString()!="shared-finite-effect-v1")throw new RenderContractException("GPU_EFFECT_SNAPSHOT_VERSION");
            RenderBudgetPolicy? budget=null;var blend=ForwardMaterialBlend.Premultiplied;
            if(version==4)
            {
                var field=root.GetProperty("deviceBudget");
                if(field.ValueKind!=JsonValueKind.Null)budget=RenderBudgetPolicy.Read(field);
                blend=root.GetProperty("blend").GetString() switch
                {
                    nameof(ForwardMaterialBlend.Premultiplied)=>ForwardMaterialBlend.Premultiplied,
                    nameof(ForwardMaterialBlend.Additive)=>ForwardMaterialBlend.Additive,
                    _=>throw new RenderContractException("GPU_EFFECT_BLEND")
                };
                if(budget is null&&blend==ForwardMaterialBlend.Premultiplied)throw new RenderContractException("GPU_EFFECT_SNAPSHOT_VERSION");
            }
            static Vector3 V(JsonElement e){if(e.GetArrayLength()!=3)throw new RenderContractException("GPU_EFFECT_SNAPSHOT_VECTOR");return new(e[0].GetSingle(),e[1].GetSingle(),e[2].GetSingle());}
            static RenderScalarCurve4 S(JsonElement e)
            {if(e.GetArrayLength()!=4||e.EnumerateArray().Any(p=>p.GetArrayLength()!=2))throw new RenderContractException("GPU_EFFECT_SNAPSHOT_CURVE");Vector2 P(int i)=>new(e[i][0].GetSingle(),e[i][1].GetSingle());return new(P(0),P(1),P(2),P(3));}
            var rows=root.GetProperty("emitters");int emitterLimit=budget is null?GpuParticleEffectOptions.MaximumEmitters:GpuParticleEffectOptions.BudgetedMaximumEmitters;
            if(rows.GetArrayLength()<1||rows.GetArrayLength()>emitterLimit)throw new RenderContractException("GPU_EFFECT_EMITTERS");
            var recipes=new List<GpuParticleEffectEmitter>();var frames=new List<GpuParticleEffectEmitterFrame>();
            foreach(var row in rows.EnumerateArray())
            {
                Fields(row,"id","emitter","geometry","appearance","atlas");var saved=GpuParticleEmitterSnapshotJson.Parse(row.GetProperty("emitter").GetRawText());
                var g=row.GetProperty("geometry");Fields(g,"columns","rows","initialSize","fadeIn","fadeOut","shape");GpuBillboardShapeOptions? shape=null;var sh=g.GetProperty("shape");
                if(sh.ValueKind!=JsonValueKind.Null)
                {Fields(sh,version==1?["size","aspect","rotation","rotationSpread","angular","angularSpread","sway","frequency"]:["size","aspect","rotation","rotationSpread","angular","angularSpread","sway","frequency","curlFlow"]);var aspect=sh.GetProperty("aspect");if(aspect.GetArrayLength()!=2)throw new RenderContractException("GPU_EFFECT_SNAPSHOT_VECTOR");
                    GpuParticleCurlFlowOptions? flow=null;
                    if(version>=2&&sh.GetProperty("curlFlow") is{} f&&f.ValueKind!=JsonValueKind.Null)
                    {Fields(f,"wind","amplitude","spatialFrequency","frequency");flow=new(){WindVelocity=V(f.GetProperty("wind")),CurlAmplitude=V(f.GetProperty("amplitude")),SpatialFrequencyPerMetre=f.GetProperty("spatialFrequency").GetSingle(),FrequencyHz=f.GetProperty("frequency").GetSingle()};flow.Validate();}
                    shape=new(){SizeOverLife=S(sh.GetProperty("size")),Aspect=new(aspect[0].GetSingle(),aspect[1].GetSingle()),InitialRotationRadians=sh.GetProperty("rotation").GetSingle(),RotationSpreadRadians=sh.GetProperty("rotationSpread").GetSingle(),AngularVelocityRadians=sh.GetProperty("angular").GetSingle(),AngularVelocitySpreadRadians=sh.GetProperty("angularSpread").GetSingle(),SwayAmplitude=V(sh.GetProperty("sway")),SwayFrequencyHz=sh.GetProperty("frequency").GetSingle(),CurlFlow=flow};}
                var geometry=new GpuBillboardParticleOptions{Emitter=saved.Options,AtlasColumns=g.GetProperty("columns").GetInt32(),AtlasRows=g.GetProperty("rows").GetInt32(),InitialSizeFraction=g.GetProperty("initialSize").GetSingle(),FadeInFraction=g.GetProperty("fadeIn").GetSingle(),FadeOutFraction=g.GetProperty("fadeOut").GetSingle(),InterpolatedAppearance=true,TemporalAppearance=true,Shape=shape};
                var a=row.GetProperty("appearance");Fields(a,"color","opacityLife","radianceLife","radiance","opacity","softMetres");var colors=a.GetProperty("color");if(colors.GetArrayLength()!=4||colors.EnumerateArray().Any(p=>p.GetArrayLength()!=4))throw new RenderContractException("GPU_EFFECT_SNAPSHOT_CURVE");
                RenderColorCurveKey P(int i)=>new(colors[i][0].GetSingle(),new(colors[i][1].GetSingle(),colors[i][2].GetSingle(),colors[i][3].GetSingle()));
                var appearance=new GpuBillboardAppearanceOptions{ColorOverLife=new(P(0),P(1),P(2),P(3)),OpacityOverLife=S(a.GetProperty("opacityLife")),RadianceOverLife=S(a.GetProperty("radianceLife")),RadianceScale=a.GetProperty("radiance").GetSingle(),Opacity=a.GetProperty("opacity").GetSingle(),SoftDistanceMetres=a.GetProperty("softMetres").GetSingle()};
                string id=row.GetProperty("id").GetString()??throw new RenderContractException("GPU_EFFECT_EMITTER_ID");recipes.Add(new(id,geometry,appearance,ForwardTexturePayload.Decode(row.GetProperty("atlas").GetBytesFromBase64())));frames.Add(new(id,saved.Frame));
            }
            var options=new GpuParticleEffectOptions(recipes,root.GetProperty("capacity").GetInt32(),budget,blend);
            if(version==2&&!options.Emitters.Any(e=>e.Geometry.Shape?.CurlFlow is not null))throw new RenderContractException("GPU_EFFECT_SNAPSHOT_VERSION");
            bool hasPath=options.Emitters.Any(e=>e.Geometry.Emitter.BirthPath is not null);
            if(version<4&&(version==3)!=hasPath)throw new RenderContractException("GPU_EFFECT_SNAPSHOT_VERSION");
            var frame=new GpuParticleEffectFrame(root.GetProperty("time").GetSingle(),root.GetProperty("epoch").GetInt32(),frames,root.GetProperty("paused").GetBoolean());frame.Validate(options);return new(options,frame);
        }
        catch(Exception e)when(e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        {throw new RenderContractException("GPU_EFFECT_SNAPSHOT_INVALID: "+e.Message);}
    }
}
