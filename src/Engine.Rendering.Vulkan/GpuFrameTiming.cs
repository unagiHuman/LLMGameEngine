using System.Diagnostics;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Lightweight GPU2 timing; CPU phases and calibrated GPU timestamps use the same sequence.</summary>
public sealed record GpuFrameTimingRecord(int ProcessId,Guid ConnectionId,long Sequence,string Pipeline,uint Width,uint Height,
    double TotalMilliseconds,GpuProfilePhase[] CpuPhases,GpuProfilePhase[] FenceWaits,
    ForwardPassTiming[] Passes,DeferredGpuStageTiming[] DeferredStages,double? GpuStageMilliseconds,double? GpuFrameSpanMilliseconds,
    ulong? GpuStart,ulong? GpuEnd,float TimestampPeriodNanoseconds,uint TimestampValidBits,int? QueryResult,
    ulong? CalibrationGpu,ulong? CalibrationQpc,ulong? CalibrationMaxDeviationNanoseconds,int? CalibrationResult,
    long OwnerStartTicks,long AssetsReadyTicks,long PreparedTicks,long SubmittedTicks,long FenceObservedTicks,long QpcFrequency)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SubmitStartedTicks { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BeginPresentTicks { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double FenceWaitMilliseconds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FenceWaitReason { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FenceRequestedBySequence { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int PendingBeforeSubmit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long PeakNativeAllocationBytes { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GpuFrameTimingRecord))]
internal partial class GpuFrameTimingJson:JsonSerializerContext;

public sealed unsafe partial class ForwardRenderer
{
    private readonly string? _gpuFrameTimingDirectory;
    private bool _gpuFrameCalibrated;
    private GpuProfileOutputWriter? _gpuFrameTimingOutput;
    private string? _gpuFrameTimingFailure;
    private static string? GpuFrameTimingEnvironment()
    {
        var path=Environment.GetEnvironmentVariable("ENGINE_GPU2_TIMING_DIRECTORY");
        return string.IsNullOrWhiteSpace(path)?null:Path.GetFullPath(path);
    }
    private void CreateGpuFrameTiming(GpuFrameSlot slot)
    {
        if(_gpuFrameTimingDirectory is null || _timestampBits==0)return;
        var create=new QueryPoolCreateInfo{SType=StructureType.QueryPoolCreateInfo,QueryType=QueryType.Timestamp,QueryCount=2};
        Check(_vk.CreateQueryPool(_device,in create,null,out slot.TimingQueries),"Gpu2TimingQueryPool");Created();
    }
    private void BeginGpuFrameTiming()
    {
        if(_recordingGpuFrame is not {} slot || slot.TimingQueries.Handle==0)return;
        _vk.CmdResetQueryPool(_command,slot.TimingQueries,0,2);
        _vk.CmdWriteTimestamp(_command,slot.Local ? PipelineStageFlags.AllCommandsBit : PipelineStageFlags.TopOfPipeBit,slot.TimingQueries,0);
    }
    private void EndGpuFrameTiming()
    {
        if(_recordingGpuFrame is {} slot && slot.TimingQueries.Handle!=0)
            _vk.CmdWriteTimestamp(_command,PipelineStageFlags.BottomOfPipeBit,slot.TimingQueries,1);
    }
    private void CollectGpuFrameTiming(GpuFrameSlot slot,long fenceObserved)
    {
        if(_gpuFrameTimingDirectory is null || _gpuFrameTimingFailure is not null)return;
        double drawFenceAndCommit = slot.Local
            ? slot.FenceWaitMilliseconds + Stopwatch.GetElapsedTime(fenceObserved).TotalMilliseconds : 0;
        ulong* ticks=stackalloc ulong[2];int? queryResult=null;double? milliseconds=null;
        ulong? start=null,end=null;
        if(slot.TimingQueries.Handle!=0)
        {
            var result=_vk.GetQueryPoolResults(_device,slot.TimingQueries,0,2,16,ticks,8,QueryResultFlags.Result64Bit);
            if(result==Result.ErrorDeviceLost)Check(result,"Gpu2TimingQuery");queryResult=(int)result;
            if(result==Result.Success)
            {
                start=ticks[0];end=ticks[1];ulong mask=_timestampBits==64?ulong.MaxValue:(1UL<<(int)_timestampBits)-1;
                milliseconds=((ticks[1]-ticks[0])&mask)*_timestampPeriod/1_000_000.0;
            }
        }
        var (calibratedGpu, calibratedQpc, deviation, calibrationResult) = CalibrateGpuQpc();
        static double Ms(long a,long b)=>a>0&&b>=a?(b-a)*1000.0/Stopwatch.Frequency:0;
        GpuProfilePhase[] phases=[new("owner-assets",Ms(slot.PreparationStarted,slot.AssetsReady)),
            new("owner-prepare",Ms(slot.AssetsReady,slot.Prepared)),
            new("owner-record-submit",Ms(slot.Prepared,slot.SubmittedAt))];
        if (slot.Local) phases = [..phases, new("draw-fence-and-commit", drawFenceAndCommit)];
        GpuProfilePhase[] fenceWaits = slot.Local
            ? [new(_pipelineSettings is null ? "forward-shared-copy" : "post-shared-copy", slot.FenceWaitMilliseconds)]
            : [];
        var record=new GpuFrameTimingRecord(Environment.ProcessId,slot.Publication.Frame.ConnectionId,
            slot.Publication.Frame.Sequence,slot.Local ? "local-forward-timestamp-only" : "gpu2-timestamp-only",_renderWidth,_renderHeight,
            Ms(slot.PreparationStarted,slot.SubmittedAt),phases,fenceWaits,[],[],milliseconds,milliseconds,start,end,
            _timestampPeriod,_timestampBits,queryResult,calibratedGpu,calibratedQpc,deviation,calibrationResult,
            slot.PreparationStarted,slot.AssetsReady,slot.Prepared,slot.SubmittedAt,fenceObserved,Stopwatch.Frequency)
        {
            SubmitStartedTicks = slot.Local ? slot.SubmitStarted : 0,
            BeginPresentTicks = slot.Local ? slot.Enqueued : 0,
            FenceWaitMilliseconds = slot.Local ? slot.FenceWaitMilliseconds : 0,
            FenceWaitReason = slot.FenceWaitReason,
            FenceRequestedBySequence = slot.FenceRequestedBySequence,
            PendingBeforeSubmit = slot.Local ? slot.PendingBeforeSubmit : 0,
            PeakNativeAllocationBytes = slot.Local ? _peakAllocation : 0
        };
        try
        {
            _gpuFrameTimingOutput??=new((slot.Local ? "producer-local-" : "producer-gpu2-")+Environment.ProcessId+".ndjson");
            _gpuFrameTimingOutput.Append(_gpuFrameTimingDirectory,record,GpuFrameTimingJson.Default.GpuFrameTimingRecord);
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { _gpuFrameTimingFailure=error.GetType().Name+": "+error.Message; }
    }

    private GpuProfileClock ReadGpuProfileClock()
    {
        var (gpu, qpc, deviation, result) = CalibrateGpuQpc();
        return new(Stopwatch.Frequency, gpu, qpc, deviation, result);
    }

    private (ulong? Gpu, ulong? Qpc, ulong? Deviation, int? Result) CalibrateGpuQpc()
    {
        int? calibrationResult = null;
        if(_gpuFrameCalibrated)
        {
            // Unsupported clock domains or unavailable entrypoints yield missing calibration,
            // not a fabricated cross-clock overlap or a wait for another frame.
            try
            {
                var domainFn=(delegate* unmanaged<PhysicalDevice,uint*,TimeDomainKHR*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkGetPhysicalDeviceCalibrateableTimeDomainsEXT");
                uint count=0;var status=domainFn(_physical,&count,null);
                if(status==Result.Success&&count>0&&count<=64)
                {
                    TimeDomainKHR* domains=stackalloc TimeDomainKHR[(int)count];status=domainFn(_physical,&count,domains);
                    bool device=false,qpc=false;if(status==Result.Success)for(int i=0;i<count;i++){device|=(int)domains[i]==0;qpc|=(int)domains[i]==3;}
                    if(status==Result.Success&&device&&qpc)
                    {
                        var info=stackalloc CalibratedTimestampInfoEXT[2];
                        info[0]=new(){SType=(StructureType)1000184000,TimeDomain=(TimeDomainKHR)0};
                        info[1]=new(){SType=(StructureType)1000184000,TimeDomain=(TimeDomainKHR)3};
                        ulong* pair=stackalloc ulong[2];ulong maximum=0;
                        var fn=(delegate* unmanaged<Device,uint,CalibratedTimestampInfoEXT*,ulong*,ulong*,Result>)SharedGpuNative.DeviceProc(_vk,_device,"vkGetCalibratedTimestampsEXT");
                        status=fn(_device,2,info,pair,&maximum);calibrationResult=(int)status;
                        if(status==Result.Success) return (pair[0], pair[1], maximum, calibrationResult);
                    }
                }
            }
            catch(NotSupportedException){ }
        }
        return (null, null, null, calibrationResult);
    }
    internal string? InspectGpuFrameTimingFailure() { Own();return _gpuFrameTimingFailure; }
    private void DisposeGpuFrameTiming()=>_gpuFrameTimingOutput?.Dispose();
}
