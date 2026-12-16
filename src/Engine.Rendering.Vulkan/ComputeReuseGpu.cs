using System.Runtime.InteropServices;
using System.Text;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Completed renderer-local numerical generations. Valid means a frame completed; it is not a standalone quality certificate.</summary>
public sealed record RenderComputeReuseObservation(string PassId,string Output,RenderComputeUpdateMode UpdateMode,bool Valid,
    long Generation,long Executions,long Reuses,string LastReason)
{
    public string ImmutableInputsSha256 {get;init;}="";
    public string[] ProducerPasses {get;init;}=[];
    public int ViewUniformFloats {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public string[]? Outputs {get;init;}
}

public sealed unsafe partial class ForwardRenderer
{
    private sealed class ComputeReuseState(ColorPassDefinition pass,int index,int[] uniformBits,int viewFloats,string immutableHash)
    {
        internal readonly ColorPassDefinition Pass=pass;
        internal readonly int Index=index;
        internal readonly int[] UniformBits=uniformBits,CompletedUniformBits=new int[uniformBits.Length];
        internal readonly int[] PendingView=new int[viewFloats],CompletedView=new int[viewFloats];
        internal readonly string ImmutableHash=immutableHash;
        internal ComputeReuseState[] Producers=[];
        internal DataTextureGpu[] DataTextures=[];
        internal long[] PendingProducers=[],CompletedProducers=[];
        internal long Generation,PendingGeneration,Executions,Reuses;
        internal bool Valid,Execute;
        internal string LastReason="created",PendingReason="created";
    }
    private sealed record ComputeReuseFrameEntry(ComputeReuseState State,int[] UniformBits,int[] View,long[] Producers,
        bool Execute,long Generation,string Reason);
    private sealed class ComputeReuseFrameReceipt(ComputeReuseFrameEntry[] entries)
    {
        internal readonly ComputeReuseFrameEntry[] Entries=entries;
    }
    private readonly Dictionary<string,ComputeReuseState> _computeReuse=new(StringComparer.Ordinal);
    private readonly List<ComputeReuseState> _computeReuseOrder=[];
    // Only accepted submissions are eligible as the next ordered GPU frame's retained-input baseline.
    // Entries own their input arrays: Prepare for a later frame must not rewrite a pending receipt.
    private ComputeReuseFrameReceipt? _scheduledComputeReuse;
    // At most one current variant for each of the three existing Draw/Capture graphs. Do not accumulate 2^N masks.
    private readonly Dictionary<CompiledRenderGraph,(bool[] Skips,CompiledRenderGraph Graph)> _computeReuseGraphs=new();

    public RenderComputeReuseObservation[] InspectComputeReuse()
    {
        Own();return _computeReuseOrder.Select(s=>new RenderComputeReuseObservation(s.Pass.Id,s.Pass.Output,s.Pass.UpdateMode,
            s.Valid,s.Generation,s.Executions,s.Reuses,s.LastReason)
        {ImmutableInputsSha256=s.ImmutableHash,ProducerPasses=s.Producers.Select(p=>p.Pass.Id).ToArray(),ViewUniformFloats=s.PendingView.Length,Outputs=s.Pass.ComputePair is null?null:s.Pass.OutputResources}).ToArray();
    }

    /// <summary>Invalidate derived generations on this owner after submitted GPU work completes. The next Draw regenerates them.</summary>
    public void ResetComputeReuse(string reason="explicit")
    {
        Own();if(reason is not{Length:>0 and <=128})throw new RenderContractException("RENDER_COMPUTE_REUSE_RESET_REASON");
        if(_computeReuse.Count==0)throw new RenderContractException("RENDER_COMPUTE_REUSE_NOT_CONFIGURED");
        Wait();_scheduledComputeReuse=null;foreach(var state in _computeReuseOrder){state.Valid=false;state.Execute=false;state.LastReason="reset:"+reason;}
        _pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;
    }

    private void ConfigureComputeReuse()
    {
        if(_pipelinePaths?.ColorPipeline is not {} plan)return;
        foreach(var pass in plan.Passes.Where(p=>p.UpdateMode==RenderComputeUpdateMode.WhenInputsChange))
        {
            var outputs=pass.OutputResources.Select(id=>plan.Buffers.Single(b=>b.Resource==id)).ToArray();var output=outputs[0];
            if(pass.Kind!="compute"||pass.Shader is null||outputs.Any(b=>b.Lifetime!=RenderResourceLifetime.Retained))
                throw new RenderContractException("RENDER_COMPUTE_REUSE_RETAINED_REQUIRED");
            string identity=string.Join("\n",pass.Shader.Manifest.CacheKey,pass.Shader.Program.IrSha256,pass.Output,
                output.Extent.ToString(),output.Format.ToString(),string.Join("\n",pass.Samples.OrderBy(p=>p.Key,StringComparer.Ordinal)
                    .Select(p=>string.Join("|",p.Key,p.Value.Kind,p.Value.Resource,p.Value.ContentSha256??"",p.Value.Filter,p.Value.Address))));
            if(pass.ComputePair is {} pair)identity+="\npaired:"+pair.FirstName+"|"+pair.SecondName+"|"+pair.SecondResource;
            if(pass.ComputePair is {} multiple)foreach(var extra in multiple.Extras)identity+="\nmrt:"+extra.Name+"|"+extra.Resource;
            var state=new ComputeReuseState(pass,_computeReuse.Count,MemoryMarshal.Cast<float,int>(pass.UniformValues.AsSpan()).ToArray(),
                RenderViewInputs.RequiredUniformFloatCount(pass.Shader.Program),PostShaderPackage.Hash(Encoding.UTF8.GetBytes(identity)));
            var producers=new List<ComputeReuseState>();
            var dataTextures=new List<DataTextureGpu>();
            foreach(var sample in pass.Samples.Values)
            {
                if(sample.Kind=="texture2D"&&sample.Asset is not null||sample.Kind=="textureCube"&&sample.CubeAsset is not null)continue;
                if(sample.Kind!="storageBuffer"||sample.BufferProducer is not {} buffer||buffer.Lifetime!=RenderResourceLifetime.Retained)
                    throw new RenderContractException("RENDER_COMPUTE_REUSE_FRAME_RESOURCE");
                if(_dataTexturesByResource.TryGetValue(buffer.ResourceId,out var texture))
                {
                    if(!dataTextures.Contains(texture))dataTextures.Add(texture);
                    continue;
                }
                var producer=plan.Passes.Single(p=>p.Writes(buffer.ResourceId));
                if(!_computeReuse.TryGetValue(producer.Id,out var dependency))throw new RenderContractException("RENDER_COMPUTE_REUSE_PRODUCER");
                if(!producers.Contains(dependency))producers.Add(dependency);
            }
            state.Producers=producers.ToArray();state.DataTextures=dataTextures.ToArray();
            state.PendingProducers=new long[producers.Count+dataTextures.Count];state.CompletedProducers=new long[state.PendingProducers.Length];
            _computeReuse.Add(pass.Id,state);_computeReuseOrder.Add(state);
        }
    }

    private void ComputeReuseUniformsChanged(string passId,float[] values)
    {
        if(!_computeReuse.TryGetValue(passId,out var state))return;
        var bits=MemoryMarshal.Cast<float,int>(values.AsSpan());
        if(bits.SequenceEqual(state.UniformBits))return;
        bits.CopyTo(state.UniformBits);
    }

    private void PrepareComputeReuse(RenderViewInputs? view)
    {
        Span<float> payload=stackalloc float[RenderViewInputs.CoordinateUniformFloatCount];
        foreach(var state in _computeReuseOrder)
        {
            if(state.PendingView.Length!=0)
            {
                if(view is null)throw new RenderContractException("RENDER_COMPUTE_REUSE_VIEW_REQUIRED");
                if(state.PendingView.Length==RenderViewInputs.CoordinateUniformFloatCount)view.WriteCoordinates(payload,(int)_renderWidth,(int)_renderHeight);
                else view.WriteUniforms(payload);
                MemoryMarshal.Cast<float,int>(payload[..state.PendingView.Length]).CopyTo(state.PendingView);
            }
            for(int i=0;i<state.Producers.Length;i++)state.PendingProducers[i]=state.Producers[i].PendingGeneration;
            for(int i=0;i<state.DataTextures.Length;i++)state.PendingProducers[state.Producers.Length+i]=state.DataTextures[i].Generation;
            var scheduled=_scheduledComputeReuse?.Entries[state.Index];
            bool valid=scheduled is not null||state.Valid;
            bool uniform=!state.UniformBits.AsSpan().SequenceEqual(scheduled?.UniformBits??state.CompletedUniformBits);
            bool camera=!state.PendingView.AsSpan().SequenceEqual(scheduled?.View??state.CompletedView);
            bool producer=!state.PendingProducers.AsSpan().SequenceEqual(scheduled?.Producers??state.CompletedProducers);
            state.Execute=!valid||uniform||camera||producer;
            state.PendingGeneration=(scheduled?.Generation??state.Generation)+(state.Execute?1:0);
            state.PendingReason=!valid?state.LastReason:uniform?"uniform-input-changed":camera?"view-input-changed":producer?"producer-generation-changed":"inputs-unchanged";
        }
    }

    private CompiledRenderGraph ComputeReuseGraph(CompiledRenderGraph original)
    {
        if (_computeReuseOrder.Count == 0) return original;
        bool[] skips=_computeReuseOrder.Select(state=>!state.Execute).ToArray();
        if(!skips.Contains(true))return original;
        if(_computeReuseGraphs.TryGetValue(original,out var existing)&&existing.Skips.AsSpan().SequenceEqual(skips))return existing.Graph;
        var resources=original.Resources.Select(r=>_computeReuseOrder.Any(s=>!s.Execute&&s.Pass.Writes(r.Id))
            ?r with{Imported=true,InitialAccess="compute-write"}:r).ToArray();
        var passes=original.Passes.Select(p=>_computeReuse.TryGetValue(p.Id,out var state)&&!state.Execute
            ?p with{Label="Retained Compute result reused; no dispatch",Accesses=state.Pass.OutputResources.Select(id=>new GraphAccess(id,"compute-read")).ToArray(),SourceSymbol="ForwardRenderer.ReuseComputeResult",ShaderSha256=""}:p).ToArray();
        var graph=RenderGraphCompiler.Compile(new(resources,passes),PipelineGraphCapacity,_pipelinePaths?.ColorPipeline?.BudgetPolicy.InputBytes??RenderBudgetPolicy.DefaultInputBytes);
        _computeReuseGraphs[original]=(skips,graph);return graph;
    }

    private void RecordComputeReuseBarrier(string passId)
    {
        if(!_computeReuse.TryGetValue(passId,out var state))return;
        foreach(string output in state.Pass.OutputResources)
        {
        var buffer=_pipelineBuffers[output];
        // A completed retained result may have been consumed by Compute, Copy or diagnostics in another submission.
        // Cover those uses both before replacement and before reading a reused result; no transient slot participates.
        var stages=PipelineStageFlags.AllCommandsBit;var access=AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit;
        FiniteValidationBarrier(buffer,stages,stages,access,access);
        var barrier=new GraphBarrier(passId,output,"retained-compute-prior-use",state.Execute?"retained-compute-refresh":"retained-compute-reuse",
            "buffer","buffer","all-commands","all-commands","memory-read-write","memory-read-write");
        _executedBarriers.Add(new(barrier,0,buffer.Handle.Handle,(uint)stages,(uint)stages,(uint)access,(uint)access,"vkCmdPipelineBarrier-compute-reuse"));
        }
    }

    private bool SkipComputeDispatch(string passId)=>_computeReuse.TryGetValue(passId,out var state)&&!state.Execute;

    private static readonly ComputeReuseFrameReceipt NoComputeUpdates = new([]);
    private ComputeReuseFrameReceipt CaptureComputeReuse()
        => _computeReuseOrder.Count == 0 ? NoComputeUpdates : new(_computeReuseOrder.Select(state=>new ComputeReuseFrameEntry(state,state.UniformBits.ToArray(),
            state.PendingView.ToArray(),state.PendingProducers.ToArray(),state.Execute,state.PendingGeneration,state.PendingReason)).ToArray());

    private void ScheduleComputeReuse(ComputeReuseFrameReceipt receipt)=>_scheduledComputeReuse=receipt;

    private void CommitComputeReuse(ComputeReuseFrameReceipt receipt)
    {
        // A successful FIFO fence commits the snapshot for that frame, even if Prepare has since changed Pending.
        foreach(var entry in receipt.Entries)
        {
            var state=entry.State;
            if(entry.Execute)
            {
                state.Generation=entry.Generation;state.Executions++;state.Valid=true;
                entry.UniformBits.CopyTo(state.CompletedUniformBits,0);
                entry.View.CopyTo(state.CompletedView,0);entry.Producers.CopyTo(state.CompletedProducers,0);
            }
            else state.Reuses++;
            state.LastReason=entry.Reason;
        }
        // An older completion must leave the latest accepted submission as the preparation baseline.
        if(ReferenceEquals(_scheduledComputeReuse,receipt))_scheduledComputeReuse=null;
    }

    private void CommitComputeReuse()
    {
        CommitComputeReuse(CaptureComputeReuse());
        foreach(var state in _computeReuseOrder)state.Execute=false;
    }

    private void AbortComputeReuse()
    {
        foreach(var state in _computeReuseOrder)
        {
            // An unsubmitted preparation has not overwritten GPU results. Preserve prior accepted and completed state.
            state.Execute=false;state.PendingGeneration=_scheduledComputeReuse?.Entries[state.Index].Generation??state.Generation;
        }
    }
}
