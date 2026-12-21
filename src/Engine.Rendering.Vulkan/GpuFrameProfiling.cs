using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record GpuProfilePhase(string Name,double Milliseconds)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long EndQpc { get; init; }
}
public sealed record GpuProfileClock(long QpcFrequency, ulong? GpuTick, ulong? QpcTick,
    ulong? MaxDeviationNanoseconds, int? Result);
public sealed record GpuProfileMemory(string Resource,ulong Bytes,ulong AllocationBytes,uint MemoryType,uint Heap,string Properties,string HeapProperties,ulong HeapBytes);
public sealed record GpuProfileDrawCoverage(string PassId, ulong? PassedSamples);
public sealed record GpuProfileShadowStatistics(string? LightId, int Face, uint Size, int Result,
    ulong? InputPrimitives, ulong? VertexInvocations, ulong? FragmentInvocations);
public sealed record GpuProfileShadowStatisticsReport(bool Supported, GpuProfileShadowStatistics[] Maps);
public sealed record GpuProfileColorStatistics(string PassId, uint Width, uint Height, int Result,
    ulong? InputPrimitives, ulong? VertexInvocations, ulong? ClippingPrimitives, ulong? FragmentInvocations);
public sealed record GpuProfileColorStatisticsReport(bool Supported, GpuProfileColorStatistics[] Views);
public sealed record GpuProfileShadowWork(string? LightId, int Face, uint Size, int DrawCalls, int Instances)
{
    public int CulledInstances { get; init; }
    /// <summary>Casters excluded by the projection test with an explicit GLSL vertex displacement bound.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int DisplacementCulledInstances { get; init; }
    /// <summary>Casters left out by the cascade layer mask (RenderShadowCascade.Layers).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int LayerExcludedInstances { get; init; }
    /// <summary>Why a cascade with Update WhenChanged or Manual was drawn, or "reused" when the previous map was kept.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Update { get; init; }
    /// <summary>CPU-recorded triangle list primitives before raster clipping, when work counting is enabled.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? SubmittedTriangles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CutoutDrawCalls { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int OmittedDrawTimings { get; init; }
}
public sealed record GpuProfileViewWork(string Id, int VisibleInstances, int CulledInstances, string? SkipReason);
public sealed record GpuProfileRasterWork(string PassId, int DrawCalls, int MeshInstances)
{
    /// <summary>Indexed mesh triangles before raster clipping. Excludes fullscreen, UI and indirect draws.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? SubmittedMeshTriangles { get; init; }
}
public sealed record GpuProfileInstanceWork(long PackedRows, long ComparedBytes, long MainUploads,
    long MainUploadReuses, long ViewRowsCopied, long ViewUploadReuses, long RetainedCandidateRows);
public sealed record GpuProfileTaaPreparation(int MotionRows, int AssignmentRowsHashed, int MaterialReceiptsUpdated,
    int UniformsHashed);
public sealed record GpuProfileSceneWork(int SubmittedInstances, GpuProfileViewWork MainView, GpuProfileViewWork[] AdditionalViews,
    int ColorDrawCalls, int BatchedColorDrawCalls, GpuProfilePhase[] PreparationPhases, GpuProfileShadowWork[] ShadowPasses)
{
    /// <summary>Shared vertex and instance attribute storage, including its actual Vulkan memory type.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileMemory? AttributeStorage { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileRasterWork[]? RasterPasses { get; init; }
    public GpuProfileInstanceWork? InstanceWork { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileTaaPreparation? TemporalPreparation { get; init; }
}
public sealed record GpuProducerFrameProfile(int ProcessId,Guid ConnectionId,long Sequence,string Pipeline,uint Width,uint Height,double TotalMilliseconds,GpuProfilePhase[] CpuPhases,GpuProfilePhase[] FenceWaits,ForwardPassTiming[] Passes,ForwardGpuTimestamp[] Timestamps,GpuProfileMemory[] Memory)
{
    public DeferredGpuStageTiming[] DeferredStages{get;init;}=[];
    public double? GpuStageMilliseconds{get;init;}
    // First pre-source Compute (when present), otherwise Geometry, through last Post completion. Includes gaps between submissions;
    // this is deliberately distinct from the sum of active submission intervals above.
    public double? GpuFrameSpanMilliseconds{get;init;}
    public string AllocationMode{get;init;}="forward";
    public long AllocationBytes{get;init;}
    public ColorHistoryInitializationObservation? HistoryInitialization{get;init;}
    public string? DiagnosticStagingMode{get;init;}
    public TransientBufferReuseObservation? TransientBufferReuse{get;init;}
    /// <summary>Submission containing the producer shared-image copy; GPU pass timestamps still cover declared Post passes only.</summary>
    public string SharedCopySubmission{get;init;}="separate";
    /// <summary>Whether Deferred Source and Post share one submission or retain the diagnostic comparison path.</summary>
    public string DeferredFrameSubmission{get;init;}="forward";
    /// <summary>Optional Forward subintervals and publication work outside the declared graph.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForwardGpuTimestamp[]? DetailTimestamps { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileDrawCoverage[]? DrawCoverage { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileShadowStatisticsReport? ShadowStatistics { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileColorStatisticsReport? ColorStatistics { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileSceneWork? SceneWork { get; init; }
    /// <summary>Why this window frame could not record ahead of the previous frame's fence, when the split path was requested.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EarlyPreparationSkip { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileClock? Clock { get; init; }
    /// <summary>Opt-in CPU sections and unchanged input counts for GPU1 early preparation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GpuProfileFramePreparation? FramePreparation { get; init; }
}
public sealed record GpuConsumerFrameProfile(int ProcessId,Guid ConnectionId,long Sequence,double TotalMilliseconds,GpuProfilePhase[] CpuPhases)
{
    public SharedGpuPresentObservation? Presentation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long QpcFrequency { get; init; }
}

// Opt-in metadata only; it never reads image bytes, changes memory selection, or removes synchronization.
internal static class GpuProfileOutput
{
    internal static string? DirectoryPath
    {
        get
        {
            // Windows launchers can preserve an unset option as an empty environment value.
            // Empty/whitespace must not enable per-frame queries or write into the working directory.
            var path=Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY");
            return string.IsNullOrWhiteSpace(path)?null:path;
        }
    }
    internal static double Milliseconds(long start,long end)=>(end-start)*1000.0/Stopwatch.Frequency;
    internal static bool TimelineEnabled => DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_TIMELINE") == "1";
}

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>Whether this owner's optional per-frame GPU metadata collection was enabled at construction.</summary>
    public bool IsGpuProfilingEnabled{get{Own();return _gpuProfileEnabled;}}
    private readonly bool _gpuProfileEnabled=GpuProfileOutput.DirectoryPath is not null;
    private readonly bool _gpuProfileTimeline = GpuProfileOutput.TimelineEnabled;
    private readonly bool _gpuProfileFramePreparation = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_FRAME_PREPARATION") == "1";
    private ForwardScene? _profilePreviousPreparationScene;
    private GpuProfileFramePreparation? _profileFramePreparation;
    private bool _measureWindowDraw;
    private bool _measureWindowProfile;
#if SHADER_DEVELOPMENT_WORKER
    private bool _windowProfileStatisticsSupported;
#else
    private const bool _windowProfileStatisticsSupported = false;
#endif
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
    private readonly bool _gpuProfileSceneRequested = Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SCENE") == "1";
    private readonly List<GpuProfilePhase> _gpuProfileScenePhases = [];
    private readonly List<GpuProfileShadowWork> _gpuProfileShadows = [];
    private readonly List<GpuProfileRasterWork> _gpuProfileRasterPasses = [];
    private int? _gpuProfileRasterInstances;
    private long _gpuProfileRasterTriangles;
    private readonly bool _gpuProfileWorkRequested = Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_WORK") == "1";
    private GpuProfileInstanceWork? _gpuProfileInstanceStart;
    private int _profileTaaMotionRows;
    private bool ProfileSceneWork => _gpuProfileActive && (_gpuProfileSceneRequested || _measureWindowProfile) &&
        _pipelineSettings is not null && !IsDeferred;
    private bool RecordShadowWork => ProfileSceneWork || _measureWindowDraw && _pipelineSettings is not null && !IsDeferred;

    private long BeginSceneProfile() => ProfileSceneWork ? Stopwatch.GetTimestamp() : 0;

    private void ProfileScenePhase(ref long start, string name)
    {
        if (start == 0) return;
        long end = Stopwatch.GetTimestamp();
        _gpuProfileScenePhases.Add(new(name, GpuProfileOutput.Milliseconds(start, end)));
        start = end;
    }

    private GpuProfileSceneWork CaptureSceneWork(ForwardScene scene)
    {
        var main = new GpuProfileViewWork("main", _prepared.VisibleCount, _prepared.CulledCount, null);
        var views = _renderViewTargets.Select(view => new GpuProfileViewWork(view.Key.Id, view.VisibleCount,
            view.CulledCount, view.SkipReason)).ToArray();
        return new(scene.Instances.Length, main, views, _pipelineDraws, _pipelineInstanceDraws,
            _gpuProfileScenePhases.ToArray(), _gpuProfileShadows.ToArray())
        {
            AttributeStorage = _attributeStorage is { } attributes
                ? _profileAttributeMemory ??= ObserveBufferMemory([("frame-attributes", attributes)])[0] : null,
            RasterPasses = _gpuProfileRasterPasses.Count == 0 ? null : _gpuProfileRasterPasses.ToArray(),
            TemporalPreparation = UsesForwardTaa ? new(_profileTaaMotionRows, _profileTaaAssignmentRows,
                _profileTaaMaterials, _profileTaaUniforms) : null,
            InstanceWork = _gpuProfileInstanceStart is { } start ? new(
                _cpuInstanceRowsPacked - start.PackedRows, _cpuInstancePackingComparedBytes - start.ComparedBytes,
                _cpuInstanceUploads - start.MainUploads, _cpuInstanceUploadReuses - start.MainUploadReuses,
                _cpuAdditionalViewInstanceRowsCopied - start.ViewRowsCopied,
                _cpuAdditionalViewInstanceUploadReuses - start.ViewUploadReuses,
                _cpuRetainedInstanceCandidateRows - start.RetainedCandidateRows) : null
        };
    }

    private void BeginRasterWork()
    {
        if (!ProfileSceneWork) return;
        _gpuProfileRasterInstances = 0;
        _gpuProfileRasterTriangles = 0;
    }

    private void EndRasterWork(string passId, int draws)
    {
        if (_gpuProfileRasterInstances is not { } instances) return;
        _gpuProfileRasterInstances = null;
        _gpuProfileRasterPasses.Add(new(passId, draws, instances)
        {
            SubmittedMeshTriangles = _gpuProfileWorkRequested ? _gpuProfileRasterTriangles : null
        });
    }
    private void ProfileMark(string name)
    {
        if(!_gpuProfileActive)return;
        long now=Stopwatch.GetTimestamp();_gpuProfilePhases.Add(new(name,GpuProfileOutput.Milliseconds(_gpuProfileCursor,now))
            { EndQpc = _gpuProfileTimeline ? now : 0 });_gpuProfileCursor=now;
    }

    private long BeginPipelineDetailProfile() =>
        _gpuProfileActive && ProfileViewTimings ? Stopwatch.GetTimestamp() : 0;

    private void ProfilePipelineDetail(string name, long ticks)
    {
        if (_gpuProfileActive && ProfileViewTimings)
            _gpuProfilePhases.Add(new(name, GpuProfileOutput.Milliseconds(0, ticks)));
    }
    private void ProfileGpuPasses(CompiledRenderGraph graph,double[] cpu,QueryPool pool)
    {
        if(!_gpuProfileActive)return;
        // GPU-only skips the final readback/host passes. Read each executed pair independently;
        // never wait for unwritten query slots. Completed draw fence is already observed.
        var passes=new List<ForwardPassTiming>();var timestamps=new List<ForwardGpuTimestamp>();
        ulong mask=_timestampBits==64?ulong.MaxValue:_timestampBits==0?0:(1UL<<(int)_timestampBits)-1;
        ulong* ticks=stackalloc ulong[2];ulong? previousEnd=null;
        if (_dataTextureUploadQuery is { } upload && _dataTextureUploadRecordMilliseconds is { } recordMilliseconds)
        {
            const string id = "data-texture-upload";
            var result = _vk.GetQueryPoolResults(_device, pool, upload, 2, 16, ticks, 8, QueryResultFlags.Result64Bit);
            if (result == Result.ErrorDeviceLost) Check(result, "ProfileDataTextureUpload");
            bool ready = result == Result.Success;
            double? milliseconds = ready ? ((ticks[1] - ticks[0]) & mask) * _timestampPeriod / 1_000_000.0 : null;
            previousEnd = ready ? ticks[1] : null;
            passes.Add(new(id, recordMilliseconds, milliseconds, ready ? null : "GPU timestamp unavailable"));
            timestamps.Add(new(id, pool.Handle, upload, upload + 1, ready ? ticks[0] : null, previousEnd,
                _timestampPeriod, _timestampBits, (int)result));
        }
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
    private GpuProfileMemory? _profileAttributeMemory;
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
        buffers.AddRange([("frame-uniform",_uniform),("frame-instances",_instances),("frame-ui",_ui)]);
        if (_attributeStorage is { } attributes) buffers.Add(("frame-attributes", attributes));
        if (_readback is { } frameReadback) buffers.Add(("frame-readback", frameReadback));
        if(_deferredSourceUniform is {} source)buffers.Add(("deferred-source-uniform",source));
        if(_pipelineUi is {} ui)buffers.Add(("pipeline-ui",ui));if(_pipelineReadback is {} readback)buffers.Add(("pipeline-readback",readback));
        if(_neuralWeights is {} weights)buffers.Add(("neural-weights",weights));if(_pipelineTensorReadback is {} tensor)buffers.Add(("tensor-readback",tensor));
        foreach(var target in _gBuffers.Values)if(target.Staging is{}stage)buffers.Add(("gbuffer-"+target.Handle.Id+"-roi-staging",stage));
        foreach(var target in _gBufferLighting.Values)if(target.Readback is{}stage)buffers.Add(("gbuffer-lighting-"+target.Handle.Id+"-roi-staging",stage));
        foreach (var (id, mesh) in _meshes)
        {
            buffers.Add(($"mesh/{id}/vertices", mesh.Vertices));
            buffers.Add(($"mesh/{id}/indices", mesh.Indices));
            if (mesh.Tangents is { } tangents) buffers.Add(($"mesh/{id}/tangents", tangents));
            if (mesh.LocalShadowGeometry is not { } local) continue;
            if (local.Vertices is { } vertices) buffers.Add(($"shadow-mesh/{id}/vertices", vertices));
            if (local.Indices is { } indices) buffers.Add(($"shadow-mesh/{id}/indices", indices));
        }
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
        var first=HasPreSourceCompute&&IsSourcePrepass(_gpuProfileTimestamps[0].PassId)?_gpuProfileTimestamps[0]:_deferredGpuStageTimings[0].Timestamp;var last=_gpuProfileTimestamps[^1];
        if(first.StartTicks is not {} start||last.EndTicks is not {} end||first.QueryResult!=0||last.QueryResult!=0
            ||first.ValidBits==0||first.ValidBits!=last.ValidBits||first.PeriodNanoseconds!=last.PeriodNanoseconds)return null;
        ulong mask=first.ValidBits==64?ulong.MaxValue:(1UL<<(int)first.ValidBits)-1;
        return ((end-start)&mask)*first.PeriodNanoseconds/1_000_000.0;
    }
    public ForwardReadbackObservation? LastPipelineTensorReadbackObservation()
    {
        Own();return _pipelineTensorReadbackObservation is {} value?value with{Copies=value.Copies.ToArray()}:null;
    }
    private SharedGpuFrame ProfiledDrawSharedGpuFrame(ForwardFrameInput input,long sequence,RenderSceneFrame.RenderInput? preparedFrame=null,long? profileStart=null,
        PreparedSharedViewFrame? sharedPreparation=null)
    {
        // A submitted split frame owns its shared slot until EndDrawSharedGpuFrame commits it.
        if(_pendingSharedFrame is not null)throw new RenderContractException("GPU_SHARED_SPLIT_PENDING","End the submitted frame before drawing the next one.");
        SharedGpuPublication? publication=null;
        bool split = SplitSharedEligible;
        bool skin = split && (_gpuSkins.Count != 0 || Array.Exists(input.Scene.Meshes, mesh => mesh.UsesGpuDeformation));
        if (skin && (preparedFrame?.BorrowsSnapshot != true || input.Scene.RetainedVersion is null)) split = false;
        if (_splitSharedRequested && !split)
            _sharedPreparationSkip = SplitSharedEligible ? "gpu-deformation" : "synchronous-renderer";
        _gpuProfileActive=_gpuProfileEnabled || _measureWindowDraw;
        _profileFramePreparation = sharedPreparation?.Profile;
        _profileShadowPackReuses = 0;
        if(_gpuProfileActive){_gpuProfilePhases.Clear();_gpuProfileFenceWaits.Clear();_gpuProfilePasses=[];_gpuProfileTimestamps=[];_gpuProfileStart=_gpuProfileCursor=profileStart??Stopwatch.GetTimestamp();_gpuProfileSubmission="draw";}
        if (_gpuProfileActive && sharedPreparation is not null)
            _gpuProfilePhases.Add(new("prepare-before-previous-fence", sharedPreparation.PreparationMilliseconds)
                { EndQpc = sharedPreparation.PreparationEndQpc });
        if (RecordShadowWork) _gpuProfileShadows.Clear();
        if (ProfileSceneWork)
        {
            _gpuProfileScenePhases.Clear();
            _gpuProfileInstanceStart = new(_cpuInstanceRowsPacked, _cpuInstancePackingComparedBytes, _cpuInstanceUploads,
                _cpuInstanceUploadReuses, _cpuAdditionalViewInstanceRowsCopied, _cpuAdditionalViewInstanceUploadReuses,
                _cpuRetainedInstanceCandidateRows);
            _gpuProfileRasterPasses.Clear();
        }
        _gpuProfileRasterInstances = null;
        var intervalFrame = BeginSynchronousGpuInterval(sequence);
        // GPU1 may publish in another command when using the legacy copy or an image overlay.
        // Keep the first draw timestamp through to the publication fence in that case.
        _synchronousFrameTimingActive = ProductGpuStatistics is not null && _timestampBits != 0;
        try
        {
            SharedGpuFrame frame;
            if(_pipelineSettings is not null&&!_legacySharedCopy)
            {
                // Reject busy/unacknowledged/old-sequence connections before any Draw or History mutation.
                publication=ReserveSharedGpuPublication(sequence);frame=publication.Value.Frame;
                if(split && !skin){_pendingSharedFrame=NewPendingSharedFrame(publication.Value);_splitSharedRecording=true;}
                _=ExecutePipelineCore(input,false,true,_legacyFrameMetadata,publication,preparedFrame,sharedPreparation,
                    splitAfterSkin: split && skin);
                // A split frame returns submitted; EndDrawSharedGpuFrame or the next owner call completes and commits it.
                if(split)
                {
                    _splitSharedRecording=false;
                    if(_pendingSharedFrame is{Completed:false} submitted)
                    {
                        submitted.SubmitSerial=_sharedCopySubmitted;
                        if (_gpuProfileActive)
                        {
                            ProfileMark("draw-submit");
                            string? skip = _sharedPreparationSkip ?? (sharedPreparation is null ? "not-requested" : null);
                            var finish=submitted.Completion;
                            submitted.Completion=()=>
                            {
                                finish?.Invoke();
                                ProfileMark("draw-result-metadata");
                                AppendSharedFrameProfile(frame,input.Scene,"post",split:true,earlyPreparationSkip:skip);
                            };
                        }
                        if (intervalFrame is not null)
                        {
                            var finish = submitted.Completion;
                            submitted.Completion = () =>
                            {
                                finish?.Invoke();
                                FinishSynchronousGpuInterval(intervalFrame);
                            };
                        }
                        return frame;
                    }
                    _pendingSharedFrame=null;
                }
                ProfileMark("draw-result-metadata");
            }
            else if(_pipelineSettings is not null){_=ExecutePipelineCore(input,false,true,_legacyFrameMetadata,preparedFrame:preparedFrame);ProfileMark("draw-result-metadata");_gpuProfileSubmission="shared-copy";frame=PublishSharedGpuImage(_pipelineOutput!.Handle,_pipelineOutput.Width,_pipelineOutput.Height,ImageLayout.TransferDstOptimal,sequence);}
            else if (CanPresentImageCandidate(input))
            {
                publication = ReserveSharedGpuPublication(sequence);
                frame = publication.Value.Frame;
                _ = RecordFrame(input, true, false, true, publication);
                _lastReadbackObservation = new([], 0, _submitted, _completed);
            }
            else{_=RecordFrame(input,true,false,true);_lastReadbackObservation=new([],0,_submitted,_completed);ProfileMark("draw-result-metadata");_gpuProfileSubmission="shared-copy";var presented=_defaultFxaaOutput??_color;frame=PublishSharedGpuImage(presented.Handle,presented.Width,presented.Height,ImageLayout.ColorAttachmentOptimal,sequence);}
            ProfileMark(publication is null?"shared-copy-record-submit-and-fence":"shared-copy-completed-with-post");
            if(_gpuProfileEnabled)AppendSharedFrameProfile(frame,input.Scene,publication is null?"separate":"post",split:false,
                earlyPreparationSkip: _splitSharedRequested ? _sharedPreparationSkip : null);
            // Commit slot metadata last, after completed cache/History and optional profile output.
            // A pre-commit exception must never make a signalled binary semaphore reusable.
            if (publication is {} completed) frame = CommitSharedGpuPublication(completed);
#if SHADER_DEVELOPMENT_WORKER
            _pendingDevelopmentMaterialDiagnostic?.Invoke();
#endif
            FinishSynchronousGpuInterval(intervalFrame);
            return frame;
        }
        catch{if(split)_pendingSharedFrame=null;if(publication is {} failed)PoisonSubmittedSharedPublication(failed);throw;}
        finally
        {
#if SHADER_DEVELOPMENT_WORKER
            _pendingDevelopmentMaterialDiagnostic = null;
#endif
            _recordingIntervalCommand=null;_synchronousIntervalFrame=null;
            _synchronousFrameTimingActive = _synchronousFrameTimingStarted = false;
            _gpuProfileActive=false;_splitSharedRecording=false;
        }
    }

    internal (SharedGpuFrame Frame, double PreparationMs, double FenceMs, ForwardPassTiming[] Passes,
        GpuProfileShadowWork[] ShadowPasses, WindowGpuProfile? GpuProfile) MeasureWindowDraw(
        ForwardFrameInput? input, RenderSceneFrame? scene, string? sceneId, long sequence, bool profile)
    {
        Own();
        _measureWindowDraw = true;
        _measureWindowProfile = profile;
        try
        {
            var frame = scene is null ? DrawSharedGpuFrame(input!, sequence)
                : sceneId is null ? DrawSharedGpuFrame(scene, sequence) : DrawSharedGpuFrame(scene, sceneId, sequence);
            double preparation = 0;
            foreach (var phase in _gpuProfilePhases)
            {
                if (phase.Name == "draw-submit-and-fence") break;
                preparation += phase.Milliseconds;
            }
            var gpu = profile ? new WindowGpuProfile(
                ReadGpuProfileDetails(),
                CollectShadowStatistics ? ReadShadowStatistics() : new(false, []),
                CollectColorStatistics ? ReadColorStatistics() : new(false, [])) : null;
            return (frame, preparation, _gpuProfileFenceWaits.Sum(wait => wait.Milliseconds), _gpuProfilePasses,
                RecordShadowWork ? _gpuProfileShadows.ToArray() : [], gpu);
        }
        finally { _measureWindowProfile = _measureWindowDraw = false; }
    }

    private void AppendSharedFrameProfile(SharedGpuFrame frame,ForwardScene scene,string sharedCopySubmission,bool split,string? earlyPreparationSkip=null)
    {
        var milliseconds=split?_gpuProfilePhases.Sum(phase=>phase.Milliseconds):GpuProfileOutput.Milliseconds(_gpuProfileStart,Stopwatch.GetTimestamp());
        var record=new GpuProducerFrameProfile(Environment.ProcessId,frame.ConnectionId,frame.Sequence,_pipelineSettings is null?"forward":"pipeline",_renderWidth,_renderHeight,milliseconds,_gpuProfilePhases.ToArray(),_gpuProfileFenceWaits.ToArray(),_gpuProfilePasses,_gpuProfileTimestamps,ProfileMemory())
        {DeferredStages=IsDeferred?_deferredGpuStageTimings:[],GpuStageMilliseconds=ProfileStageMilliseconds(),GpuFrameSpanMilliseconds=ProfileDeferredFrameSpan(),AllocationMode=DeferredAllocationMode,AllocationBytes=_allocation,
            HistoryInitialization=IsDeferred?_historyInitialization:null,DiagnosticStagingMode=IsDeferred?DeferredDiagnosticStagingMode:null,TransientBufferReuse=ProfileTransientReuse(),
            SharedCopySubmission=sharedCopySubmission,DeferredFrameSubmission=DeferredFrameSubmissionMode,
            DetailTimestamps=_gpuProfileDetailsEnabled||_gpuProfileDrawsEnabled||_gpuProfileShadowDrawsEnabled?ReadGpuProfileDetails():null,
            DrawCoverage=_gpuProfileDrawsEnabled?ReadGpuProfileDrawCoverage():null,
            ShadowStatistics=_shadowStatisticsRequested?ReadShadowStatistics():null,
            ColorStatistics=_colorStatisticsRequested?ReadColorStatistics():null,
            SceneWork=ProfileSceneWork ? CaptureSceneWork(scene) : null,EarlyPreparationSkip=earlyPreparationSkip,
            Clock=_gpuProfileTimeline ? ReadGpuProfileClock() : null,
            FramePreparation=_profileFramePreparation is { } preparation ? preparation with { ReusedShadowPacks = _profileShadowPackReuses } : null};
        _gpuProfileOutput!.Append(GpuProfileOutput.DirectoryPath,record,GpuFrameProfileJson.Default.GpuProducerFrameProfile);
    }
}

public sealed unsafe partial class SharedGpuPresenter
{
    private readonly bool _gpuProfileEnabled=GpuProfileOutput.DirectoryPath is not null;
    private readonly bool _gpuProfileTimeline = GpuProfileOutput.TimelineEnabled;
    private readonly GpuProfileOutputWriter? _gpuProfileOutput=GpuProfileOutput.DirectoryPath is null?null:new("consumer-"+Environment.ProcessId+".ndjson");
    private readonly GpuProfileOutputWriter? _gpuProfilePresentOutput=GpuProfileOutput.DirectoryPath is null?null:new("consumer-present-"+Environment.ProcessId+".ndjson");
    private void DisposeGpuProfileOutput(){_gpuProfileOutput?.Dispose();_gpuProfilePresentOutput?.Dispose();}
    private void ProfilePresentCompletion(SharedGpuPresentCompletion receipt)
    {if(_gpuProfileEnabled)_gpuProfilePresentOutput!.Append(GpuProfileOutput.DirectoryPath,receipt,GpuFrameProfileJson.Default.SharedGpuPresentCompletion);}
    private long _gpuProfileStart,_gpuProfileCursor;
    private readonly List<GpuProfilePhase> _gpuProfilePhases=[];
    private void ProfileStart(){if(!_gpuProfileEnabled)return;_gpuProfilePhases.Clear();_gpuProfileStart=_gpuProfileCursor=Stopwatch.GetTimestamp();}
    private void ResumePresentProfile(){if(_gpuProfileEnabled)_gpuProfileCursor=Stopwatch.GetTimestamp();}
    private void ProfileMark(string name){if(!_gpuProfileEnabled)return;long now=Stopwatch.GetTimestamp();_gpuProfilePhases.Add(new(name,GpuProfileOutput.Milliseconds(_gpuProfileCursor,now))
        { EndQpc = _gpuProfileTimeline ? now : 0 });_gpuProfileCursor=now;}
    private void ProfileFinish(LocalGpuFrame frame)
    {
        if(!_gpuProfileEnabled)return;
        var record=new GpuConsumerFrameProfile(Environment.ProcessId,frame.ConnectionId,frame.Sequence,GpuProfileOutput.Milliseconds(_gpuProfileStart,Stopwatch.GetTimestamp()),_gpuProfilePhases.ToArray())
        { Presentation=Observation(), QpcFrequency = _gpuProfileTimeline ? Stopwatch.Frequency : 0 };
        _gpuProfileOutput!.Append(GpuProfileOutput.DirectoryPath,record,GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GpuProducerFrameProfile))]
[JsonSerializable(typeof(GpuConsumerFrameProfile))]
[JsonSerializable(typeof(SharedGpuPresentCompletion))]
internal partial class GpuFrameProfileJson:JsonSerializerContext;
