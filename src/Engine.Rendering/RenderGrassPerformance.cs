using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit Population v6 shadow policy. Color placement, mesh and wind retain v5 behavior.</summary>
public static class RenderGrassPerformance
{
    public const int ShadowIndexLimit=192; // An authored eight-blade, four-segment index prefix.
    public const float ShadowFadeStart=12,ShadowFadeEnd=18;
    public static uint IndexCount(int batch,int view,uint count)=>view==1&&batch==0?Math.Min(count,ShadowIndexLimit):count;
    public static float ShadowScale(Vector3 root,Vector3 observer,float unit=1)
    {
        float t=Math.Clamp((Vector2.Distance(new(root.X,root.Z),new(observer.X,observer.Z))-ShadowFadeStart*unit)/((ShadowFadeEnd-ShadowFadeStart)*unit),0,1);
        return 1-t*t*(3-2*t);
    }
}

public static partial class RenderGrassPopulationShader
{
    public static bool IsPerformance(ShaderProgram fragment)=>fragment.EntryPoint.EndsWith("_perf",StringComparison.Ordinal)||fragment.EntryPoint.EndsWith("_sperf",StringComparison.Ordinal);
    // Only the new opt-in source changes. V1-V5 source and raster contracts remain intact.
    public static string ShadowSource=>RegionalSource
        .Replace("float2 delta=root.xz-grass.d[8].xz;", "float2 delta=root.xz-grass.d[8].xz;if(view==1&&(batch!=0||length(delta)>=grass.d[18].x*2))return false;",StringComparison.Ordinal)
        .Replace("float3 pos=float3(asint(roots[r+1]),asint(roots[r+2]),asint(roots[r+3]))*.001;", "float3 pos=float3(asint(roots[r+1]),asint(roots[r+2]),asint(roots[r+3]))*.001;if(slot>=U(43)*4){float fade=1-smoothstep(grass.d[18].x*1.333333333333,grass.d[18].x*2,length(pos.xz-grass.d[8].xz));height*=max(fade,.000001);width*=max(fade,.000001);}",StringComparison.Ordinal)
        .Replace("arguments[a]=U(68+batch);","arguments[a]=view==1&&batch==0?min(U(68+batch),192u):U(68+batch);",StringComparison.Ordinal);
    public static string PerformanceSource=>ShadowSource[..ShadowSource.IndexOf("groupshared uint scan[64]",StringComparison.Ordinal)]+ParallelCompaction;
    // Each lane owns a contiguous interval. One scan of interval counts gives globally stable
    // offsets; every lane then writes its interval in source order. Five private words retain
    // at most144 visibility bits (96 squared roots /64 lanes), avoiding repeated clipping.
    // No atomic ordering, extra storage binding or scratch buffer.
    private const string ParallelCompaction="""
 groupshared uint scan[64];
 [numthreads(64,1,1)] void grassCompactMain(uint3 gid:SV_GroupID,uint lane:SV_GroupIndex){
  uint batch=gid.x%4,view=gid.x/4,cap=U(43),a=gid.x*5;
  if(view==1&&batch!=0){if(lane==0){arguments[a]=U(68+batch);arguments[a+1]=0;arguments[a+2]=0;arguments[a+3]=0;arguments[a+4]=0;}return;}
  uint size=cap/2,chunk=(size+63)/64,begin=(batch/2)*size,first=begin+lane*chunk,last=min(first+chunk,begin+size),count=0;
  uint keepBits[5]={0,0,0,0,0};
  for(uint n=first;n<last;n++)if(grassVisible(n,batch,view)){count++;uint k=n-first;keepBits[k/32]|=1u<<(k%32);}
  scan[lane]=count;GroupMemoryBarrierWithGroupSync();
  for(uint step=1;step<64;step*=2){uint v=lane>=step?scan[lane-step]:0;GroupMemoryBarrierWithGroupSync();scan[lane]+=v;GroupMemoryBarrierWithGroupSync();}
  uint start=lane==0?0:scan[lane-1],total=scan[63];
  for(uint n=first;n<last;n++){uint k=n-first;if((keepBits[k/32]&(1u<<(k%32)))!=0){grassPack(n,batch,gid.x*cap+start);start++;}}
  if(lane==0){arguments[a]=view==1&&batch==0?min(U(68+batch),192u):U(68+batch);arguments[a+1]=total;arguments[a+2]=0;arguments[a+3]=0;arguments[a+4]=0;}
 }
 """;

}
