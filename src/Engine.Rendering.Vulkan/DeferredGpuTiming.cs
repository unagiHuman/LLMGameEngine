using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>An opt-in source-stage GPU completion interval, excluding CPU work and fence waits.</summary>
public sealed record DeferredGpuStageTiming(string Name,string PassId,long CompletedSubmission,
    double? Milliseconds,string? UnavailableReason,ForwardGpuTimestamp Timestamp)
{
    public long SourceDrawRevision{get;init;}
}

public sealed unsafe partial class ForwardRenderer
{
    private DeferredGpuStageTiming[] _deferredGpuStageTimings=[];

    private QueryPool CreateDeferredStageQueries(uint count)
    {
        if(!_gpuProfileEnabled||!IsDeferred||_timestampBits==0)return default;
        var create=new QueryPoolCreateInfo{SType=StructureType.QueryPoolCreateInfo,QueryType=QueryType.Timestamp,QueryCount=count};
        Check(_vk.CreateQueryPool(_device,in create,null,out var pool),"CreateDeferredStageQueries");Created();return pool;
    }
    private void DestroyDeferredStageQueries(ref QueryPool pool)
    {
        if(pool.Handle==0)return;_vk.DestroyQueryPool(_device,pool,null);Destroyed();pool=default;
    }
    private void ResetDeferredStageQueries(QueryPool pool,uint count)
    {
        if(_gpuProfileActive&&pool.Handle!=0)_vk.CmdResetQueryPool(_command,pool,0,count);
    }
    private void WriteDeferredStageTimestamp(QueryPool pool,uint index,bool completed)
    {
        if(_gpuProfileActive&&pool.Handle!=0)_vk.CmdWriteTimestamp(_command,
            completed?PipelineStageFlags.BottomOfPipeBit:PipelineStageFlags.TopOfPipeBit,pool,index);
    }
    private DeferredGpuStageTiming[] ReadDeferredStageQueries(QueryPool pool,long sourceDrawRevision,params (string Name,string PassId)[] stages)
    {
        if(!_gpuProfileActive)return [];
        var result=new DeferredGpuStageTiming[stages.Length];ulong* ticks=stackalloc ulong[2];ulong? previousEnd=null;
        ulong mask=_timestampBits==64?ulong.MaxValue:_timestampBits==0?0:(1UL<<(int)_timestampBits)-1;
        for(int i=0;i<stages.Length;i++)
        {
            int? status=null;
            if(pool.Handle!=0)
            {
                // The submission fence is already complete. Never add a query wait or image readback.
                var query=_vk.GetQueryPoolResults(_device,pool,(uint)i*2,2,16,ticks,8,QueryResultFlags.Result64Bit);
                if(query==Result.ErrorDeviceLost)Check(query,"DeferredStageTimestampQuery");status=(int)query;
            }
            bool available=status==(int)Result.Success;
            // Shadow and lighting share one submission. Successive completion timestamps partition it;
            // summing independent top/bottom spans would double-count any overlap.
            double? milliseconds=available?((ticks[1]-(previousEnd??ticks[0]))&mask)*_timestampPeriod/1_000_000.0:null;
            result[i]=new(stages[i].Name,stages[i].PassId,_completed,milliseconds,
                available?null:"GPU timestamp unavailable; CPU work and fence waits are separate.",
                new(stages[i].PassId,pool.Handle,(uint)i*2,(uint)i*2+1,
                    available?ticks[0]:null,available?ticks[1]:null,_timestampPeriod,_timestampBits,status))
                {SourceDrawRevision=sourceDrawRevision};
            previousEnd=available?ticks[1]:null;
        }
        return result;
    }
    /// <summary>Copies the last opt-in Deferred source GPU timing records. Post/Present are measured separately.</summary>
    public DeferredGpuStageTiming[] LastDeferredGpuStageTimings()
    {
        Own();if(!IsDeferred)throw new RenderContractException("DEFERRED_NOT_CONFIGURED");return _deferredGpuStageTimings.ToArray();
    }
}
