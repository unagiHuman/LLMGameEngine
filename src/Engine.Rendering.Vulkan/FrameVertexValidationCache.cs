using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // The arrays and bounds belong to the isolated owner only. Bounds are adopted after the
    // complete original frame validator succeeds, and never authorize an external mutable frame.
    private sealed record VertexInput(int MeshIndex, Matrix4x4 World, bool NoLod);
    private sealed record VertexReceipt(ForwardVertex[][] Meshes, ConservativeMeshProof.Bounds[] Bounds,
        Dictionary<uint, VertexInput> Instances, Matrix4x4 View, Matrix4x4 LightView, Vector3 Eye, bool Orthographic);
    private VertexReceipt? _vertexReceipt;
    private long _vertexReceiptReuses, _vertexReceiptScans;

    private static bool SameBits<T>(T a,T b) where T:unmanaged =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a,1)).SequenceEqual(
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b,1)));

    private void ValidateIsolatedVertices(ForwardFrameInput input)
    {
        var scene=input.Scene;var prior=_vertexReceipt;
        bool eligible=prior is not null&&scene.Instances is {Length:<=4096}&&scene.Camera is not null;
        bool sameCamera=eligible&&SameBits(prior!.View,scene.Camera!.ViewProjection)
            &&SameBits(prior.LightView,scene.Camera.LightViewProjection)&&SameBits(prior.Eye,scene.Camera.Eye)
            &&prior.Orthographic==scene.Camera.Orthographic;
        var meshMatches=new Dictionary<(int Current,int Previous),bool>();
        bool Match(ForwardInstance instance,out VertexInput? previous,bool requireSameWorld=true)
        {
            previous=null;
            if(!eligible||prior is null||instance.LodCrossfade is not null
                ||!prior.Instances.TryGetValue(instance.ObjectId,out previous)||!previous.NoLod
                ||requireSameWorld&&!SameBits(previous.World,instance.World)||instance.MeshIndex<0||instance.MeshIndex>=scene.Meshes.Length
                ||previous.MeshIndex<0||previous.MeshIndex>=prior.Meshes.Length)return false;
            var key=(instance.MeshIndex,previous.MeshIndex);
            if(!meshMatches.TryGetValue(key,out bool same))
            {
                var mesh=scene.Meshes[instance.MeshIndex];
                same=mesh is not null&&mesh.Vertices is not null&&MemoryMarshal.AsBytes(mesh.Vertices.AsSpan())
                    .SequenceEqual(MemoryMarshal.AsBytes(prior.Meshes[previous.MeshIndex].AsSpan()));
                meshMatches.Add(key,same);
            }
            return same;
        }
        bool Reuse(ForwardInstance instance)
        {
            if(sameCamera&&Match(instance,out _)){_vertexReceiptReuses++;return true;}
            return false;
        }
        bool Prove(ForwardInstance instance,Matrix4x4 clip,Matrix4x4 lightClip,Matrix4x4 normal)
        {
            if(Match(instance,out var previous,false)&&prior is not null&&previous is not null
                &&ConservativeMeshProof.Proves(prior.Bounds[previous.MeshIndex],instance.World,scene.Camera!,clip,lightClip,normal))
            {_vertexReceiptReuses++;return true;}
            _vertexReceiptScans++;return false;
        }
        // The original validator and all non-vertex checks execute before publishing new receipts.
        _=ForwardFrameValidation.ValidateOwnedWithBounds(input,Reuse,null,Prove);
        const long maxCachedVertexBytes=16L*1024*1024;
        const int maxCachedInstances=4096;
        if(scene.Instances.Length>maxCachedInstances){_vertexReceipt=null;return;}
        long bytes=0;
        foreach(var mesh in scene.Meshes)
        {
            // Charge the new bounds metadata inside, not above, the existing optional 16 MiB cap.
            bytes+=checked((long)mesh.Vertices.Length*sizeof(ForwardVertex)+64);
            if(bytes>maxCachedVertexBytes){_vertexReceipt=null;return;}
        }
        var saved=new ForwardVertex[scene.Meshes.Length][];var bounds=new ConservativeMeshProof.Bounds[scene.Meshes.Length];
        for(int i=0;i<scene.Meshes.Length;i++)
        {
            var current=scene.Meshes[i].Vertices;
            // This owner-private copy cannot change between Match and receipt publication.
            // Reuse the exact byte comparison already performed for this same pair only;
            // a pair not compared by an instance must still be checked here.
            bool same=prior is not null&&i<prior.Meshes.Length
                &&(meshMatches.TryGetValue((i,i),out bool matched)?matched:
                    MemoryMarshal.AsBytes(current.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(prior.Meshes[i].AsSpan())));
            if(same&&prior is not null)
            {saved[i]=prior.Meshes[i];bounds[i]=prior.Bounds[i];}
            else{saved[i]=current;bounds[i]=ConservativeMeshProof.CaptureValidated(current);}
        }
        _vertexReceipt=new(saved,bounds,scene.Instances.ToDictionary(i=>i.ObjectId,
            i=>new VertexInput(i.MeshIndex,i.World,i.LodCrossfade is null)),scene.Camera!.ViewProjection,
            scene.Camera.LightViewProjection,scene.Camera.Eye,scene.Camera.Orthographic);
    }
}
