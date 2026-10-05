using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record GpuProfilePhase(string Name,double Milliseconds);
public sealed record GpuProfileMemory(string Resource,ulong Bytes,ulong AllocationBytes,uint MemoryType,uint Heap,string Properties,string HeapProperties,ulong HeapBytes);
public sealed record GpuProducerFrameProfile(int ProcessId,Guid ConnectionId,long Sequence,string Pipeline,uint Width,uint Height,double TotalMilliseconds,GpuProfilePhase[] CpuPhases,GpuProfilePhase[] FenceWaits,ForwardPassTiming[] Passes,ForwardGpuTimestamp[] Timestamps,GpuProfileMemory[] Memory)
{
    public DeferredGpuStageTiming[] DeferredStages{get;init;}=[];
    public double? GpuStageMilliseconds{get;init;}
    // First Geometry timestamp through last Post completion. Includes gaps between submissions;
    // this is deliberately distinct from the sum of active submission intervals above.
    public double? GpuFrameSpanMilliseconds{get;init;}
    public string AllocationMode{get;init;}="forward";
    public long AllocationBytes{get;init;}
    public ColorHistoryInitializationObservation? HistoryInitialization{get;init;}
    public string? DiagnosticStagingMode{get;init;}
    public TransientBufferReuseObservation? TransientBufferReuse{get;init;}
}
public sealed record GpuConsumerFrameProfile(int ProcessId,Guid ConnectionId,long Sequence,double TotalMilliseconds,GpuProfilePhase[] CpuPhases);

// Opt-in metadata only; it never reads image bytes, changes memory selection, or removes synchronization.
internal static class GpuProfileOutput
{
    internal static string? DirectoryPath=>Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY");
    internal static double Milliseconds(long start,long end)=>(end-start)*1000.0/Stopwatch.Frequency;
}

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _gpuProfileEnabled=GpuProfileOutput.DirectoryPath is not null;
    private readonly GpuProfileOutputWriter? _gpuProfileOutput=GpuProfileOutput.DirectoryPath is null?null:new("producer-"+Environment.ProcessId+".ndjson");
    private void DisposeGpuProfileOutput()=>_gpuProfileOutput?.Dispose();
    private readonly bool _gpuProfileLocalBuffers=GpuProfileOutput.DirectoryPath is not null&&Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_LOCAL_BUFFERS")=="1";
    private readonly bool _gpuProfileLegacyBuffers=GpuProfileOutput.DirectoryPath is not null&&Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_LEGACY_BUFFERS")=="1";
    private bool _gpuProfileActive;
    private long _gpuProfileStart,_gpuProfileCursor;
    private readonly List<GpuProfilePhase> _gpuProfilePhases=[],_gpuProfileFenceWaits=[];
    private ForwardPassTiming[] _gpuProfilePasses=[];
    private ForwardGpuTimestamp[] _gpuProfileTimestamps=[];
    private string _gpuProfileSubmission="draw";
    private void ProfileMark(string name)
    {
        if(!_gpuProfileActive)return;
        long now=Stopwatch.GetTimestamp();_gpuProfilePhases.Add(new(name,GpuProfileOutput.Milliseconds(_gpuProfileCursor,now)));_gpuProfileCursor=now;
    }
    private void ProfileGpuPasses(CompiledRenderGraph graph,double[] cpu,QueryPool pool)
    {
        if(!_gpuProfileActive)return;
        // GPU-only skips the final readback/host passes. Read each executed pair independently;
        // never wait for unwritten query slots. Completed draw fence is already observed.
        var passes=new List<ForwardPassTiming>();var timestamps=new List<ForwardGpuTimestamp>();
        ulong mask=_timestampBits==64?ulong.MaxValue:_timestampBits==0?0:(1UL<<(int)_timestampBits)-1;
        ulong* ticks=stackalloc ulong[2];ulong? previousEnd=null;
        for(int i=0;i<graph.Passes.Length;i++)
        {
            string id=graph.Passes[i].Id;if(id is "readback-pass" or "host-pass")continue;
            int? status=null;if(pool.Handle!=0){var result=_vk.GetQueryPoolResults(_device,pool,(uint)i*2,2,16,ticks,8,QueryResultFlags.Result64Bit);if(result==Result.ErrorDeviceLost)Check(result,"ProfileGpuQuery");status=(int)result;}
            // Successive bottom-of-pipe completion deltas partition the whole GPU interval;
            // top/bottom spans can overlap and must not be added. Raw timestamps are retained.
            double? ms=status==(int)Result.Success?((ticks[1]-(previousEnd??ticks[0]))&mask)*_timestampPeriod/1_000_000.0:null;
            previousEnd=status==(int)Result.Success?ticks[1]:null;
            passes.Add(new(id,cpu[i],ms,ms is null?"GPU timestamp unavailable":null));
            timestamps.Add(new(id,pool.Handle,(uint)i*2,(uint)i*2+1,status==(int)Result.Success?ticks[0]:null,status==(int)Result.Success?ticks[1]:null,_timestampPeriod,_timestampBits,status));
        }
        _gpuProfilePasses=passes.ToArray();_gpuProfileTimestamps=timestamps.ToArray();ProfileMark("timestamp-results");
    }
    private GpuProfileMemory[]? _gpuProfilePipelineMemory;
    private TransientBufferReuseObservation? _gpuProfileTransientReuse;
    // This dictionary describes constructor-owned pipeline allocations, which do not change between draws.
    // Retain the complete receipt on every profile record without querying/formating it again each frame.
    private GpuProfileMemory[] ProfileMemory()=>_gpuProfilePipelineMemory??=ObserveBufferMemory(_pipelineBuffers.Select(pair=>(pair.Key,pair.Value)));
    private TransientBufferReuseObservation ProfileTransientReuse()=>_gpuProfileTransientReuse??=InspectTransientBufferReuse();
    private GpuProfileMemory[] ObserveBufferMemory(IEnumerable<(string Id,NativeBuffer Buffer)> buffers)
    {
        _vk.GetPhysicalDeviceMemoryProperties(_physical,out var memory);
        return buffers.Select(pair=>
        {
            var b=pair.Buffer;var type=memory.MemoryTypes[(int)b.MemoryTypeIndex];var heap=memory.MemoryHeaps[(int)type.HeapIndex];
            return new GpuProfileMemory(pair.Id,b.Bytes,b.Allocation,b.MemoryTypeIndex,type.HeapIndex,type.PropertyFlags.ToString(),heap.Flags.ToString(),heap.Size);
        }).ToArray();
    }
    /// <summary>Explicit, allocating inspection of actual buffer memory placement; never called by normal rendering.</summary>
    public GpuProfileMemory[] PipelineMemoryObservation()
    {
        Own();var buffers=_pipelineBuffers.Select(pair=>(pair.Key,pair.Value)).ToList();
        buffers.AddRange([("frame-uniform",_uniform),("frame-instances",_instances),("frame-ui",_ui),("frame-readback",_readback)]);
        if(_pipelineUi is {} ui)buffers.Add(("pipeline-ui",ui));if(_pipelineReadback is {} readback)buffers.Add(("pipeline-readback",readback));
        if(_neuralWeights is {} weights)buffers.Add(("neural-weights",weights));if(_pipelineTensorReadback is {} tensor)buffers.Add(("tensor-readback",tensor));
        foreach(var target in _gBuffers.Values)if(target.Staging is{}stage)buffers.Add(("gbuffer-"+target.Handle.Id+"-roi-staging",stage));
        foreach(var target in _gBufferLighting.Values)if(target.Readback is{}stage)buffers.Add(("gbuffer-lighting-"+target.Handle.Id+"-roi-staging",stage));
        return ObserveBufferMemory(buffers);
    }
    public string DeferredAllocationMode{get{Own();return !IsDeferred?"forward":_legacyDeferredAllocations?"legacy-reference":"optimized";}}
    private double? ProfileStageMilliseconds()
    {
        if(!IsDeferred||_deferredGpuStageTimings.Length==0||_gpuProfilePasses.Length==0
            ||_deferredGpuStageTimings.Any(t=>t.Milliseconds is null)||_gpuProfilePasses.Any(t=>t.GpuMilliseconds is null))return null;
        return _deferredGpuStageTimings.Sum(t=>t.Milliseconds!.Value)+_gpuProfilePasses.Sum(t=>t.GpuMilliseconds!.Value);
    }
    private double? ProfileDeferredFrameSpan()
    {
        if(!IsDeferred||_deferredGpuStageTimings.Length==0||_gpuProfileTimestamps.Length==0)return null;
        var first=_deferredGpuStageTimings[0].Timestamp;var last=_gpuProfileTimestamps[^1];
        if(first.StartTicks is not {} start||last.EndTicks is not {} end||first.QueryResult!=0||last.QueryResult!=0
            ||first.ValidBits==0||first.ValidBits!=last.ValidBits||first.PeriodNanoseconds!=last.PeriodNanoseconds)return null;
        ulong mask=first.ValidBits==64?ulong.MaxValue:(1UL<<(int)first.ValidBits)-1;
        return ((end-start)&mask)*first.PeriodNanoseconds/1_000_000.0;
    }
    public ForwardReadbackObservation? LastPipelineTensorReadbackObservation()
    {
        Own();return _pipelineTensorReadbackObservation is {} value?value with{Copies=value.Copies.ToArray()}:null;
    }
    private SharedGpuFrame ProfiledDrawSharedGpuFrame(ForwardFrameInput input,long sequence)
    {
        _gpuProfileActive=_gpuProfileEnabled;
        if(_gpuProfileActive){_gpuProfilePhases.Clear();_gpuProfileFenceWaits.Clear();_gpuProfilePasses=[];_gpuProfileTimestamps=[];_gpuProfileStart=_gpuProfileCursor=Stopwatch.GetTimestamp();_gpuProfileSubmission="draw";}
        try
        {
            SharedGpuFrame frame;
            if(_pipelineSettings is not null){_=CapturePipelineCore(input,false,true);ProfileMark("draw-result-metadata");_gpuProfileSubmission="shared-copy";frame=PublishSharedGpuImage(_pipelineOutput!.Handle,_pipelineOutput.Width,_pipelineOutput.Height,ImageLayout.TransferDstOptimal,sequence);}
            else{_=RecordFrame(input,true,false,true);_lastReadbackObservation=new([],0,_submitted,_completed);ProfileMark("draw-result-metadata");_gpuProfileSubmission="shared-copy";frame=PublishSharedGpuImage(_color.Handle,_color.Width,_color.Height,ImageLayout.ColorAttachmentOptimal,sequence);}
            ProfileMark("shared-copy-record-submit-and-fence");
            if(_gpuProfileActive)
            {
                var record=new GpuProducerFrameProfile(Environment.ProcessId,frame.ConnectionId,frame.Sequence,_pipelineSettings is null?"forward":"pipeline",_renderWidth,_renderHeight,GpuProfileOutput.Milliseconds(_gpuProfileStart,Stopwatch.GetTimestamp()),_gpuProfilePhases.ToArray(),_gpuProfileFenceWaits.ToArray(),_gpuProfilePasses,_gpuProfileTimestamps,ProfileMemory())
                {DeferredStages=IsDeferred?_deferredGpuStageTimings:[],GpuStageMilliseconds=ProfileStageMilliseconds(),GpuFrameSpanMilliseconds=ProfileDeferredFrameSpan(),AllocationMode=DeferredAllocationMode,AllocationBytes=_allocation,
                    HistoryInitialization=IsDeferred?_historyInitialization:null,DiagnosticStagingMode=IsDeferred?DeferredDiagnosticStagingMode:null,TransientBufferReuse=ProfileTransientReuse()};
                _gpuProfileOutput!.Append(GpuProfileOutput.DirectoryPath,record,GpuFrameProfileJson.Default.GpuProducerFrameProfile);
            }
            return frame;
        }
        finally{_gpuProfileActive=false;}
    }
}

public sealed unsafe partial class SharedGpuPresenter
{
    private readonly bool _gpuProfileEnabled=GpuProfileOutput.DirectoryPath is not null;
    private readonly GpuProfileOutputWriter? _gpuProfileOutput=GpuProfileOutput.DirectoryPath is null?null:new("consumer-"+Environment.ProcessId+".ndjson");
    private void DisposeGpuProfileOutput()=>_gpuProfileOutput?.Dispose();
    private long _gpuProfileStart,_gpuProfileCursor;
    private readonly List<GpuProfilePhase> _gpuProfilePhases=[];
    private void ProfileStart(){if(!_gpuProfileEnabled)return;_gpuProfilePhases.Clear();_gpuProfileStart=_gpuProfileCursor=Stopwatch.GetTimestamp();}
    private void ProfileMark(string name){if(!_gpuProfileEnabled)return;long now=Stopwatch.GetTimestamp();_gpuProfilePhases.Add(new(name,GpuProfileOutput.Milliseconds(_gpuProfileCursor,now)));_gpuProfileCursor=now;}
    private void ProfileFinish(SharedGpuFrame frame)
    {
        if(!_gpuProfileEnabled)return;
        var record=new GpuConsumerFrameProfile(Environment.ProcessId,frame.ConnectionId,frame.Sequence,GpuProfileOutput.Milliseconds(_gpuProfileStart,Stopwatch.GetTimestamp()),_gpuProfilePhases.ToArray());
        _gpuProfileOutput!.Append(GpuProfileOutput.DirectoryPath,record,GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GpuProducerFrameProfile))]
[JsonSerializable(typeof(GpuConsumerFrameProfile))]
internal partial class GpuFrameProfileJson:JsonSerializerContext;
