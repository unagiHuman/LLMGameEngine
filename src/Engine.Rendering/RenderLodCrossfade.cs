using System.Numerics;

namespace Engine.Rendering;

/// <summary>Two opaque topologies for one semantic instance. Weight belongs to MeshIndex; endpoints draw only one mesh.</summary>
public sealed record RenderLodCrossfade(int PreviousMeshIndex,float Weight,bool TargetUsesLowerMask=true)
{
    // Reserved normal-row W lanes. No vertex attribute, descriptor or 160-byte instance ABI is added.
    [System.Text.Json.Serialization.JsonIgnore] public Vector2 DrawMask {get;init;}
    public static void Validate(ForwardScene scene)
    {
        if(!scene.LodCrossfadeEnabled){if(scene.Instances.Any(i=>i.LodCrossfade is not null))throw new RenderContractException("LOD_CROSSFADE_OPT_IN");return;}
        if(scene.Instances.Length>2048||scene.Meshes.Any(m=>m.FixedTopologyMotion)||scene.Materials.Any(m=>m.Blend!=ForwardMaterialBlend.Opaque))throw new RenderContractException("LOD_CROSSFADE_SCOPE");
        foreach(var i in scene.Instances)if(i.LodCrossfade is{} f)
        {
            if(f.PreviousMeshIndex<0||f.PreviousMeshIndex>=scene.Meshes.Length||f.PreviousMeshIndex==i.MeshIndex||!float.IsFinite(f.Weight)||f.Weight is <0 or >1||f.DrawMask!=Vector2.Zero)
                throw new RenderContractException("LOD_CROSSFADE_VALUE");
        }
    }
    /// <summary>Private raster work list: semantic IDs are intentionally shared. Never publish or validate this as a Scene.</summary>
    public static List<ForwardInstance> DrawInstances(ForwardScene scene)
    {
        if(!scene.LodCrossfadeEnabled)return scene.Instances.ToList();
        var result=new List<ForwardInstance>(scene.Instances.Length*2);
        foreach(var i in scene.Instances)
        {
            if(i.LodCrossfade is not{} f){result.Add(i);continue;}
            if(f.Weight==0){result.Add(i with{MeshIndex=f.PreviousMeshIndex,LodCrossfade=null});continue;}
            if(f.Weight==1){result.Add(i with{LodCrossfade=null});continue;}
            float split=f.TargetUsesLowerMask?f.Weight:1-f.Weight;
            bool targetCasts=f.Weight>.5f||f.Weight==.5f&&f.TargetUsesLowerMask;
            result.Add(i with{MeshIndex=f.PreviousMeshIndex,CastShadow=i.CastShadow&&!targetCasts,LodCrossfade=f with{DrawMask=f.TargetUsesLowerMask?new(split,1):new(0,split)}});
            result.Add(i with{CastShadow=i.CastShadow&&targetCasts,LodCrossfade=f with{DrawMask=f.TargetUsesLowerMask?new(0,split):new(split,1)}});
        }
        return result;
    }
    /// <summary>Stable 8x8 ordered rank, identical in C#, Slang and WGSL. Midpoint ranks make both endpoints exact.</summary>
    public static float Rank(int x,int y)
    {
        uint px=(uint)x&7,py=(uint)y&7,value=0;
        for(int bit=0;bit<3;bit++){value|=((px>>bit&1)^(py>>bit&1))<<(5-2*bit);value|=(py>>bit&1)<<(4-2*bit);}
        return (value+.5f)/64;
    }
}
