using System.Diagnostics;
using System.Text.Json;

namespace Engine.Gameplay.Browser;

/// <summary>Tool-only, bounded phase vocabulary. Durations and managed byte deltas are nested inclusive.</summary>
public enum BrowserRenderPreparationPhase
{
    InputUtf8Validation, InputJsonParsing, InputOwnership, ModuleUpdate,
    LiveConfiguration, LiveClock, LiveFrame, LiveSceneConversion, LiveCamera,
    LiveParameters, LiveMeshComparison, LiveMeshBase64, LiveFrameDto,
    OutputStateAndFrameOwnership, OutputInstancesOwnership, OutputUniformsOwnership,
    OutputMeshesOwnership, OutputMeshBase64Decode, OutputMeshFiniteValidation,
    OutputMeshCanonicalBase64, ProposalSerialization, ProposalPublication,
    NativePublicationAllocation, NativePublicationCopy,
    RenderBuilderFrame, RenderMeshValidation, RenderSceneAssetsValidation,
    RenderSceneInstancesValidation, RenderMeshCopy,
    RenderMeshVertexGeneration, RenderMeshStrandGeneration, RenderMeshTriangleNormals,
    RenderMeshNormalNormalization, RenderMeshContentHash, RenderTerrainHeightSampling,
    Count
}

public sealed record BrowserRenderPreparationPhaseReport(string Phase,int Calls,double ElapsedMs,long? AllocatedManagedBytes);
public sealed record BrowserRenderPreparationReport(int SchemaVersion,string Recipe,bool Enabled,long Attempt,string Status,
    string? FailureCode,bool NestedInclusive,double ElapsedMs,long? AllocatedManagedBytes,bool AllocationCounterAvailable,
    bool ClockAvailable,int AcceptedSequence,int AcceptedTick,double AcceptedTimeSeconds,int? PendingSequence,
    int? InputUtf8Bytes,int? ProposalUtf8Bytes,int MeshUpdates,long MeshVertexBytes,int Instances,int Uniforms,
    int NativeAllocations,long NativeAllocatedBytes,BrowserRenderPreparationPhaseReport[] Phases);

/// <summary>Opt-in owner-local observations. Null/default disabled scopes perform no clock, GC, JSON or allocation work.
/// Active contexts are synchronous/thread-local and restored even for nested hosts and failures.</summary>
public sealed class BrowserRenderPreparationDiagnostics
{
    public const int MaximumJsonUtf8Bytes=16*1024;
    [ThreadStatic] private static BrowserRenderPreparationDiagnostics? active;
    private static int activeThreads;
    // The common disabled path does not enter the thread-local runtime at all.
    private static BrowserRenderPreparationDiagnostics? Current=>Volatile.Read(ref activeThreads)==0?null:active;
    private static void ChangeCurrent(BrowserRenderPreparationDiagnostics? previous,BrowserRenderPreparationDiagnostics? next)
    {
        if(ReferenceEquals(previous,next))return;
        // Publish the count before installing a non-null context, and clear the context before
        // withdrawing its count. Other inactive threads may read TLS, but cannot miss an active context.
        if(previous is null&&next is not null){Interlocked.Increment(ref activeThreads);active=next;}
        else if(previous is not null&&next is null){active=null;Interlocked.Decrement(ref activeThreads);}
        else active=next;
    }
    private readonly long[] ticks=new long[(int)BrowserRenderPreparationPhase.Count],allocations=new long[(int)BrowserRenderPreparationPhase.Count];
    private readonly int[] calls=new int[(int)BrowserRenderPreparationPhase.Count];
    private bool allocationAvailable=true,clockAvailable=true;
    private long attempt,totalTicks,totalAllocations,startTicks,startAllocated;
    private string status="no-attempt";
    private string? failureCode;
    private int acceptedSequence,acceptedTick,nativeAllocations,meshUpdates,instances,uniforms;
    private int? pendingSequence,inputUtf8Bytes,proposalUtf8Bytes;
    private double acceptedTime;
    private long nativeBytes,meshBytes;
    public static bool HasActive=>Current is not null;
    /// <summary>Imports the same Stopwatch-tick and allocated-byte deltas from Rendering without reading counters again.</summary>
    public static void RecordExternalPhase(BrowserRenderPreparationPhase phase,long elapsedTicks,long? allocatedManagedBytes)
    {
        var recorder=Current;int index=(int)phase;
        if(recorder is null||index<(int)BrowserRenderPreparationPhase.RenderBuilderFrame||index>=(int)BrowserRenderPreparationPhase.Count)return;
        recorder.calls[index]++;recorder.ticks[index]+=Math.Max(0,elapsedTicks);
        if(allocatedManagedBytes is { } bytes)recorder.allocations[index]+=Math.Max(0,bytes);else recorder.allocationAvailable=false;
    }

    private long Timestamp()
    {
        if(!clockAvailable)return 0;
        try{return Stopwatch.GetTimestamp();}catch{clockAvailable=false;return 0;}
    }
    private long Allocated()
    {
        if(!allocationAvailable)return 0;
        try{return GC.GetAllocatedBytesForCurrentThread();}catch{allocationAvailable=false;return 0;}
    }
    public static AttemptScope BeginAttempt(BrowserRenderPreparationDiagnostics? recorder,int acceptedSequence,int acceptedTick,double acceptedTime,int? pendingSequence,int? inputUtf8Bytes)
    {
        var previous=Current;if(previous is null&&recorder is null)return default;
        ChangeCurrent(previous,recorder);
        if(recorder is not null)
        {
            Array.Clear(recorder.ticks);Array.Clear(recorder.allocations);Array.Clear(recorder.calls);
            recorder.attempt=recorder.attempt==long.MaxValue?long.MaxValue:recorder.attempt+1;
            recorder.status="failed";recorder.failureCode=null;recorder.pendingSequence=pendingSequence;
            recorder.acceptedSequence=acceptedSequence;recorder.acceptedTick=acceptedTick;recorder.acceptedTime=acceptedTime;
            recorder.inputUtf8Bytes=inputUtf8Bytes;recorder.proposalUtf8Bytes=null;recorder.meshUpdates=recorder.instances=recorder.uniforms=recorder.nativeAllocations=0;
            recorder.meshBytes=recorder.nativeBytes=0;recorder.totalTicks=recorder.totalAllocations=0;
            recorder.startTicks=recorder.Timestamp();recorder.startAllocated=recorder.Allocated();
        }
        return new(recorder,previous,true);
    }
    public readonly struct AttemptScope(BrowserRenderPreparationDiagnostics? recorder,BrowserRenderPreparationDiagnostics? previous,bool entered):IDisposable
    {
        public void Dispose()
        {
            if(!entered)return;
            try
            {
                if(recorder is not null)
                {
                    recorder.totalTicks=Math.Max(0,recorder.Timestamp()-recorder.startTicks);
                    recorder.totalAllocations=Math.Max(0,recorder.Allocated()-recorder.startAllocated);
                }
            }
            finally{ChangeCurrent(Current,previous);}
        }
    }
    public static PhaseScope Measure(BrowserRenderPreparationPhase phase)
    {
        var recorder=Current;return recorder is null?default:new(recorder,phase,recorder.Timestamp(),recorder.Allocated());
    }
    public readonly struct PhaseScope:IDisposable
    {
        private readonly BrowserRenderPreparationDiagnostics? recorder;
        private readonly BrowserRenderPreparationPhase phase;
        private readonly long started,allocated;
        internal PhaseScope(BrowserRenderPreparationDiagnostics recorder,BrowserRenderPreparationPhase phase,long started,long allocated)
        {this.recorder=recorder;this.phase=phase;this.started=started;this.allocated=allocated;}
        public void Dispose()
        {
            if(recorder is null)return;
            int index=(int)phase;recorder.calls[index]++;
            recorder.ticks[index]+=Math.Max(0,recorder.Timestamp()-started);
            recorder.allocations[index]+=Math.Max(0,recorder.Allocated()-allocated);
        }
    }
    public static void RecordOutput(BrowserRenderInstance[] instances,BrowserRenderUniform[] uniforms,BrowserRenderMeshUpdate[] meshes)
    {if(Current is { } recorder){recorder.instances=instances.Length;recorder.uniforms=uniforms.Length;recorder.meshUpdates=meshes.Length;foreach(var mesh in meshes)recorder.meshBytes+=(long)mesh.VertexCount*32;}}
    public static void RecordProposalBytes(int bytes){if(Current is { } recorder)recorder.proposalUtf8Bytes=bytes;}
    public static void RecordNativeAllocation(int bytes)
    {if(Current is { } recorder){recorder.nativeAllocations++;recorder.nativeBytes+=bytes;}}
    public void Succeeded(int sequence){status="prepared";pendingSequence=sequence;}
    public void Failed(Exception error){status="failed";string code=error is GameException game?game.Code??"BROWSER_RENDER_MODULE_FAILURE":"BROWSER_RENDER_MODULE_FAILURE";failureCode=code.Length<=128?code:code[..128];}
    public string Json()
    {
        var phases=new BrowserRenderPreparationPhaseReport[calls.Count(c=>c!=0)];int next=0;
        for(int index=0;index<calls.Length;index++)if(calls[index]!=0)
            phases[next++]=new(((BrowserRenderPreparationPhase)index).ToString(),calls[index],Milliseconds(ticks[index]),allocationAvailable?allocations[index]:null);
        var report=new BrowserRenderPreparationReport(1,"engine-browser-native-prepare-diagnostics-v1",true,attempt,status,failureCode,true,
            Milliseconds(totalTicks),attempt!=0&&allocationAvailable?totalAllocations:null,attempt!=0&&allocationAvailable,attempt!=0&&clockAvailable,
            acceptedSequence,acceptedTick,acceptedTime,pendingSequence,inputUtf8Bytes,proposalUtf8Bytes,meshUpdates,meshBytes,instances,uniforms,nativeAllocations,nativeBytes,phases);
        string json=JsonSerializer.Serialize(report,BrowserRenderJson.Default.BrowserRenderPreparationReport);
        if(System.Text.Encoding.UTF8.GetByteCount(json)>MaximumJsonUtf8Bytes)throw new GameException("BROWSER_RENDER_DIAGNOSTICS_BOUNDS");
        return json;
    }
    private double Milliseconds(long value)=>clockAvailable?(double)value/Stopwatch.Frequency*1000:0;
}
