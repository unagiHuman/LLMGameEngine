using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>Conservative one-bounce donor/occluder influence. RGB units and GPU history count remain unchanged.</summary>
public readonly record struct ScreenGlobalIlluminationReactiveRegion(Vector3 Minimum,Vector3 Maximum)
{
    public bool Contains(Vector3 position)=>position.X>=Minimum.X&&position.Y>=Minimum.Y&&position.Z>=Minimum.Z&&position.X<=Maximum.X&&position.Y<=Maximum.Y&&position.Z<=Maximum.Z;
}
/// <summary>Small owned snapshots of the previous successful geometry. Prepare never commits. Light/material/shadow
/// changes still require the temporal caller's global revision. More than four changed objects fail closed to a full reset.</summary>
public sealed class ScreenGlobalIlluminationReactiveState
{
    internal sealed record Snapshot(string Key,Matrix4x4 World,RenderLodCrossfade? Fade,ScreenGlobalIlluminationReactiveRegion Bounds,bool Shadow);
    private Dictionary<uint,Snapshot>? previous;
    private long version;
    public ScreenGlobalIlluminationReactiveFrame Prepare(ForwardScene scene,float influenceDistance=8.3f)
    {
        scene.Validate();if(!float.IsFinite(influenceDistance)||influenceDistance<=0||influenceDistance>10000)throw new RenderContractException("SCREEN_GI_REACTIVE_DISTANCE");
        var hashes=scene.Meshes.ToDictionary(m=>m.Id,m=>RenderMeshContentHasher.ComputeOwned(MemoryMarshal.AsBytes(m.Vertices.AsSpan()),MemoryMarshal.AsBytes(m.Indices.AsSpan())));
        var next=new Dictionary<uint,Snapshot>();
        foreach(var i in scene.Instances){
            var m=scene.Meshes[i.MeshIndex];var lo=new Vector3(float.PositiveInfinity);var hi=new Vector3(float.NegativeInfinity);
            void Include(ForwardMesh mesh){foreach(var v in mesh.Vertices){var p=Vector3.Transform(v.Position,i.World);lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);}}
            Include(m);if(i.LodCrossfade is {} fade)Include(scene.Meshes[fade.PreviousMeshIndex]);
            next.Add(i.ObjectId,new(i.SourceEntityId+"/"+i.MotionIdentity+"/"+hashes[m.Id]+"/"+i.MaterialIndex+"/"+i.CastShadow,i.World,i.LodCrossfade,new(lo,hi),i.CastShadow));
        }
        bool shadowChanged=false;var regions=new List<ScreenGlobalIlluminationReactiveRegion>();
        if(previous is not null)foreach(uint id in previous.Keys.Concat(next.Keys).Distinct().Order()){
            previous.TryGetValue(id,out var old);next.TryGetValue(id,out var now);
            if(old==now&&now?.Fade is null)continue;
            shadowChanged|=old?.Shadow==true||now?.Shadow==true;
            var lo=Vector3.Min(old?.Bounds.Minimum??now!.Bounds.Minimum,now?.Bounds.Minimum??old!.Bounds.Minimum)-new Vector3(influenceDistance);
            var hi=Vector3.Max(old?.Bounds.Maximum??now!.Bounds.Maximum,now?.Bounds.Maximum??old!.Bounds.Maximum)+new Vector3(influenceDistance);
            if(!RenderMath.Finite(lo)||!RenderMath.Finite(hi))throw new RenderContractException("SCREEN_GI_REACTIVE_BOUNDS");
            regions.Add(new(lo,hi));
        }
        return new(this,version,next,regions.ToArray(),previous is null||regions.Count>4||shadowChanged);
    }
    public void Commit(ScreenGlobalIlluminationReactiveFrame frame)
    {
        if(frame.Owner!=this||frame.Version!=version)throw new RenderContractException("SCREEN_GI_REACTIVE_RECEIPT");
        previous=frame.Next;version++;
    }
    public void Reset(){previous=null;version++;}
}
public sealed class ScreenGlobalIlluminationReactiveFrame
{
    internal ScreenGlobalIlluminationReactiveState Owner {get;}
    internal long Version {get;}
    internal Dictionary<uint,ScreenGlobalIlluminationReactiveState.Snapshot> Next {get;}
    private readonly ScreenGlobalIlluminationReactiveRegion[] regions;
    public ScreenGlobalIlluminationReactiveRegion[] Regions=>regions.ToArray();
    public bool Reset {get;}
    public IReadOnlyDictionary<string,float[]> Uniforms=>Enumerable.Range(0,4).SelectMany(i=>{
        var b=i<regions.Length&&!Reset?regions[i]:default;float active=i<regions.Length&&!Reset?1:0;
        float[] values=[b.Minimum.X,b.Minimum.Y,b.Minimum.Z,active,b.Maximum.X,b.Maximum.Y,b.Maximum.Z,active];
        return values.Select((v,j)=>new KeyValuePair<string,float[]>("ssgiR"+(i*8+j),[v]));
    }).ToDictionary(x=>x.Key,x=>x.Value);
    internal ScreenGlobalIlluminationReactiveFrame(ScreenGlobalIlluminationReactiveState owner,long version,Dictionary<uint,ScreenGlobalIlluminationReactiveState.Snapshot> next,ScreenGlobalIlluminationReactiveRegion[] regions,bool reset)
    {Owner=owner;Version=version;Next=next;this.regions=regions;Reset=reset;}
}
