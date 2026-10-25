using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering;

/// <summary>Caller-owned integer-clock hysteresis and reversible two-mesh ordered coverage transition.</summary>
public sealed class RenderSceneLodCrossfadeState
{
    private sealed record Entry(uint ObjectId,string? Incarnation,string Definition,int From,int Target,long Elapsed);
    private Dictionary<string,Entry> entries=new(StringComparer.Ordinal);
    private long? clock;
    public long DurationMicroseconds {get;}
    public int Count=>entries.Count;
    public RenderSceneLodCrossfadeState(long durationMicroseconds=250000)
    {if(durationMicroseconds is <1 or >10000000)throw new RenderContractException("LOD_CROSSFADE_DURATION");DurationMicroseconds=durationMicroseconds;}
    public void Clear(){entries.Clear();clock=null;}
    public ForwardScene Apply(ForwardScene scene,IEnumerable<RenderSceneLodGroup> groups,long timestampMicroseconds)
    {
        if(timestampMicroseconds<0||clock is{} previousTime&&timestampMicroseconds<previousTime)throw new RenderContractException("LOD_CROSSFADE_CLOCK");
        var owned=RenderSceneLodState.Validate(scene,groups);
        var next=new Dictionary<string,Entry>(StringComparer.Ordinal);var retainedIds=owned.Select(g=>g.InstanceId).ToHashSet(StringComparer.Ordinal);
        var instances=scene.Instances.Select(i=>entries.ContainsKey(i.SourceEntityId)&&!retainedIds.Contains(i.SourceEntityId)?i with{LodCrossfade=null}:i).ToArray();
        long delta=clock is{} last?timestampMicroseconds-last:0;
        foreach(var group in owned)
        {
            int index=Array.FindIndex(instances,i=>i.SourceEntityId==group.InstanceId);var i=instances[index];
            bool retained=entries.TryGetValue(group.InstanceId,out var old)&&old.ObjectId==i.ObjectId&&old.Incarnation==i.MotionIdentity&&old.Definition==group.Definition;
            Entry e;
            if(!retained){int level=group.SelectLevel(scene.Camera.Eye,i.World);e=new(i.ObjectId,i.MotionIdentity,group.Definition,level,level,DurationMicroseconds);}
            else
            {
                long elapsed=delta>=DurationMicroseconds-old!.Elapsed?DurationMicroseconds:old.Elapsed+delta;
                int wanted=group.SelectLevel(scene.Camera.Eye,i.World,old.Target);e=old with{Elapsed=elapsed};
                if(elapsed==DurationMicroseconds){e=e with{From=e.Target};if(wanted!=e.Target)e=e with{From=e.Target,Target=wanted,Elapsed=0};}
                else if(wanted==e.From)e=e with{From=e.Target,Target=e.From,Elapsed=DurationMicroseconds-elapsed};
                // A third level waits for this pair to complete. At most two resident meshes draw per object.
            }
            next.Add(group.InstanceId,e);
            int target=Array.FindIndex(scene.Meshes,m=>m.Id==group.Mesh(e.Target));
            int from=Array.FindIndex(scene.Meshes,m=>m.Id==group.Mesh(e.From));
            // Quantize in integer coarse-level time, not 1-float(reverse progress): otherwise a long,
            // non-power-of-two duration can cross a Bayer rank by one ULP when reversing.
            long coarseElapsed=e.Target>e.From?e.Elapsed:DurationMicroseconds-e.Elapsed;
            int coarseSteps=(int)((coarseElapsed*128+DurationMicroseconds)/(DurationMicroseconds*2));
            float weight=(e.Target>e.From?coarseSteps:64-coarseSteps)/64f;
            instances[index]=i with{MeshIndex=target,LodCrossfade=e.From==e.Target?null:new(from,weight,e.Target>e.From)};
        }
        var candidate=scene with{Instances=instances,LodCrossfadeEnabled=true};candidate.Validate();entries=next;clock=timestampMicroseconds;return candidate;
    }
    public byte[] Save()
    {
        using var stream=new MemoryStream();using(var w=new BinaryWriter(stream,new UTF8Encoding(false,true),true))
        {
            w.Write("LODXFD01"u8);w.Write(DurationMicroseconds);w.Write(clock??-1);w.Write(entries.Count);
            foreach(var p in entries.OrderBy(p=>p.Key,StringComparer.Ordinal)){byte[] name=new UTF8Encoding(false,true).GetBytes(p.Key);w.Write(name.Length);w.Write(name);w.Write(p.Value.ObjectId);w.Write(p.Value.From);w.Write(p.Value.Target);w.Write(p.Value.Elapsed);w.Write(Convert.FromHexString(p.Value.Definition));}
        }
        byte[] body=stream.ToArray();stream.Write(SHA256.HashData(body));return stream.ToArray();
    }
    public void Restore(ReadOnlySpan<byte> bytes,ForwardScene scene,IEnumerable<RenderSceneLodGroup> groups,long timestampMicroseconds)
    {
        var owned=RenderSceneLodState.Validate(scene,groups);
        RenderLodCrossfade.Validate(scene with{LodCrossfadeEnabled=true});
        if(timestampMicroseconds<0||bytes.Length is <60 or >68*1024*1024||!bytes[..8].SequenceEqual("LODXFD01"u8)||!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw Invalid();
        long duration=BinaryPrimitives.ReadInt64LittleEndian(bytes[8..]),savedClock=BinaryPrimitives.ReadInt64LittleEndian(bytes[16..]);int count=BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]);
        if(duration!=DurationMicroseconds||savedClock<0||count!=owned.Length)throw Invalid();
        var definitions=owned.ToDictionary(g=>g.InstanceId,StringComparer.Ordinal);var next=new Dictionary<string,Entry>(StringComparer.Ordinal);int offset=28;
        for(int n=0;n<count;n++)
        {
            if(offset>bytes.Length-36)throw Invalid();int length=BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);offset+=4;
            if(length is <1 or >16384||offset>bytes.Length-32-52-length)throw Invalid();string name;
            try{name=new UTF8Encoding(false,true).GetString(bytes.Slice(offset,length));}catch(DecoderFallbackException){throw Invalid();}offset+=length;
            uint id=BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);offset+=4;int from=BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);offset+=4;int target=BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);offset+=4;
            long elapsed=BinaryPrimitives.ReadInt64LittleEndian(bytes[offset..]);offset+=8;string definition=Convert.ToHexStringLower(bytes.Slice(offset,32));offset+=32;
            if(!definitions.TryGetValue(name,out var group)||definition!=group.Definition||(uint)from>=group.MeshIds.Length||(uint)target>=group.MeshIds.Length||elapsed<0||elapsed>duration||from==target&&elapsed!=duration)throw Invalid();
            var i=scene.Instances.Single(i=>i.SourceEntityId==name);if(id!=i.ObjectId||!next.TryAdd(name,new(id,i.MotionIdentity,definition,from,target,elapsed)))throw Invalid();
        }
        if(offset!=bytes.Length-32)throw Invalid();entries=next;clock=timestampMicroseconds;
    }
    private static RenderContractException Invalid()=>new("LOD_CROSSFADE_SAVE");
}
