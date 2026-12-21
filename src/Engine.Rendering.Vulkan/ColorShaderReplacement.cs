using System.Diagnostics;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>CPU eligibility only. A compatible declaration still needs private GPU output validation.</summary>
public sealed record ColorShaderReplacementInspection(bool Compatible,string Code,string? PassId=null,
    string? PreviousShaderCacheKey=null,string? CandidateShaderCacheKey=null);

/// <summary>A same-Device replacement receipt. Unsupported requests need a complete candidate;
/// a supported but rejected GPU result retains the accepted declaration and all frame resources.</summary>
public sealed record ColorShaderReplacementResult(bool Supported,bool Applied,string? Code,string? PassId,
    string DeviceGeneration,double PreparationMilliseconds,double ValidationMilliseconds,double CommitMilliseconds,
    long HostMappedBytes,ForwardNativeResources Before,ForwardNativeResources After)
{
    public string[] ReplayedPasses { get; init; } = [];
    public string[] ValidatedResources { get; init; } = [];
    public ulong ScratchLogicalBytes { get; init; }
    public ulong ScratchAllocationBytes { get; init; }
    public RenderMotionObservation? MotionBefore { get; init; }
    public RenderMotionObservation? MotionAfter { get; init; }
#if SHADER_DEVELOPMENT_WORKER
    /// <summary>For an applied replacement, reports whether History was preserved, reset, or absent.</summary>
    public string? HistoryDisposition { get; init; }
    /// <summary>Changed buffer, History and metadata resources installed by a shape replacement.</summary>
    public string[] RecreatedResources { get; init; } = [];
    /// <summary>History identities explicitly reset by a shape replacement.</summary>
    public string[] ResetHistories { get; init; } = [];
#endif
    /// <summary>The immutable installed bindings, returned by the same owner command as commit.
    /// Rejected/unsupported replacements publish no plan. No native handles or author callbacks.</summary>
    [JsonIgnore]
    public ColorPipelinePlan? AcceptedBindingPlan { get; init; }
}

/// <summary>Conservative replacement scope: one Color Shader, identical parameter/Uniform/Pass/resource/Target
/// declarations, no generated geometry. Development builds can read supported unchanged resources and
/// preserve History and upstream reuse while validating the same private suffix. Other configurations require a complete candidate.</summary>
public static class ColorShaderReplacement
{
#if SHADER_DEVELOPMENT_WORKER
    private static ColorPipelinePlan WithToneForComparison(ColorPipelinePlan plan, PostShaderPackage tone)
    {
        var passes = plan.Passes.Select(pass => pass.Id == "user-target-tone" ? pass with { Shader = tone } : pass).ToArray();
        ColorPipelinePlan Declaration(RenderCompositionDeclaration? composition) => new(passes, plan.OutputResource,
            plan.Histories, plan.Buffers, plan.StorageBufferBudget, plan.Images, plan.ResourceProfile,
            plan.GeometryInputs, plan.MaterialInputs, plan.BudgetPolicy) { Deferred = plan.Deferred, Composition = composition };
        var target = plan.Composition!;
        return Declaration(new RenderCompositionDeclaration(target.ForwardId, target.SceneId, target.ViewId, target.Profile,
            target.CompiledAgainst, target.Requirements, Declaration(null)));
    }
#endif
#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Make a private one-shader candidate from the current exported bindings. All other
    /// declarations and dynamic values remain owned by the accepted plan; Compare still checks it.</summary>
    public static ColorPipelinePlan CreateCandidate(ColorPipelinePlan accepted,string passId,PostShaderPackage shader)
    {
        ArgumentNullException.ThrowIfNull(accepted);ArgumentNullException.ThrowIfNull(shader);
        ArgumentException.ThrowIfNullOrWhiteSpace(passId);
        var previous=accepted.Passes.SingleOrDefault(p=>p.Id==passId&&p.Kind=="shader"&&p.Shader is not null);
        if(previous is null)
            throw new RenderContractException("COLOR_SHADER_REPLACEMENT_COLOR_PASS_REQUIRED");
        if(previous.Shader!.Program.ColorOutputEncoding!=shader.Program.ColorOutputEncoding)
            throw new RenderContractException("COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED");
        var passes=accepted.Passes.Select(p=>p.Id==passId?p with{Shader=shader}:p).ToArray();
        ColorPipelinePlan Plan(RenderCompositionDeclaration? composition)=>new(passes,accepted.OutputResource,
            accepted.Histories,accepted.Buffers,accepted.StorageBufferBudget,accepted.Images,accepted.ResourceProfile,
            accepted.GeometryInputs,accepted.MaterialInputs,accepted.BudgetPolicy){Deferred=accepted.Deferred,Composition=composition};
        var valuePlan=Plan(null);
        var composition=accepted.Composition is{} declaration?new RenderCompositionDeclaration(declaration.ForwardId,declaration.SceneId,
            declaration.ViewId,declaration.Profile,declaration.CompiledAgainst,declaration.Requirements,valuePlan):null;
        var candidate=Plan(composition);var inspection=Compare(accepted,candidate);
        if(!inspection.Compatible||inspection.PassId!=passId)
            throw new RenderContractException(inspection.Compatible?"COLOR_SHADER_REPLACEMENT_EXPECTED_CANDIDATE_MISMATCH":inspection.Code);
        return candidate;
    }
#endif
    public static ColorShaderReplacementInspection Compare(ColorPipelinePlan accepted,ColorPipelinePlan candidate)
    {
        ArgumentNullException.ThrowIfNull(accepted);ArgumentNullException.ThrowIfNull(candidate);
        ColorShaderReplacementInspection Reject(string code)=>new(false,code);
        try
        {
            if (!accepted.Images.Where(image => image.RasterClear.HasValue).SequenceEqual(
                    candidate.Images.Where(image => image.RasterClear.HasValue)))
                return Reject("COLOR_RASTER_MRT_REBUILD_REQUIRED");
#if !SHADER_DEVELOPMENT_WORKER
            if(accepted.Histories.Count!=0||candidate.Histories.Count!=0)
                return Reject("COLOR_SHADER_REPLACEMENT_HISTORY_UNSUPPORTED");
#endif
#if SHADER_DEVELOPMENT_WORKER
            if(accepted.UsesComputeGeometry||candidate.UsesComputeGeometry)
#else
            if(accepted.UsesComputeReuse||candidate.UsesComputeReuse||accepted.UsesComputeGeometry||candidate.UsesComputeGeometry
                ||accepted.UsesMaterialFields||candidate.UsesMaterialFields)
#endif
                return Reject("COLOR_SHADER_REPLACEMENT_STATEFUL_PLAN_UNSUPPORTED");
            if(accepted.Buffers.Any(b=>b.Lifetime==RenderResourceLifetime.FrameTransient)
                ||candidate.Buffers.Any(b=>b.Lifetime==RenderResourceLifetime.FrameTransient))
                return Reject("COLOR_SHADER_REPLACEMENT_TRANSIENT_UNSUPPORTED");
            if(accepted.Passes.Count!=candidate.Passes.Count)
                return Reject("COLOR_SHADER_REPLACEMENT_PASS_STRUCTURE_CHANGED");
            var differences=accepted.Passes.Zip(candidate.Passes)
                .Where(p=>p.First.Shader?.Manifest.CacheKey!=p.Second.Shader?.Manifest.CacheKey).ToArray();
            if(differences.Length!=1)return Reject("COLOR_SHADER_REPLACEMENT_ONE_SHADER_REQUIRED");
            var before=differences[0].First;var after=differences[0].Second;
            if(before.Id!=after.Id||before.Kind!="shader"||after.Kind!="shader"||before.Shader is null||after.Shader is null)
                return Reject("COLOR_SHADER_REPLACEMENT_COLOR_PASS_REQUIRED");
            // The in-place candidate recorder owns a compute-only scratch
            // pipeline. Rebuild the generation for a fullscreen raster plan.
            if (accepted.Passes.Concat(candidate.Passes).Any(p => p.Shader?.Program.FullscreenFragment == true))
                return Reject("COLOR_SHADER_REPLACEMENT_FULLSCREEN_REBUILD");
            bool Simple(ColorPassDefinition p)=>
#if SHADER_DEVELOPMENT_WORKER
                p.Shader!.Program.Resources.All(r=>r.Kind is "colorBuffer" or "storageBuffer" or "texture2D" or "depth2D")
                &&p.Samples.Values.All(s=>s.Kind is "colorBuffer" or "storageBuffer" or "texture2D" or "depth2D")
                &&!p.ReadsSurface&&!p.ReadsMotion&&!p.ReadsIdentity&&p.ComputePair is null
                &&p.UpdateMode==RenderComputeUpdateMode.EveryFrame&&p.HistoryClockUniforms.Length==0
                &&p.NumericHistoryInputUniforms.Length==0;
#else
                p.Samples.Count==0&&p.Shader!.Program.Resources.Length==0
                &&!p.ReadsDepth&&!p.ReadsSurface&&!p.ReadsMotion&&!p.ReadsIdentity&&p.ComputePair is null
                &&p.UpdateMode==RenderComputeUpdateMode.EveryFrame&&p.HistoryClockUniforms.Length==0
                &&p.NumericHistoryInputUniforms.Length==0&&RenderViewInputs.RequiredUniformFloatCount(p.Shader.Program)==0;
#endif
            if(!Simple(before)||!Simple(after))return Reject("COLOR_SHADER_REPLACEMENT_RESOURCE_OR_VIEW_UNSUPPORTED");
            int changed=accepted.Passes.ToList().FindIndex(p=>p.Id==before.Id);
#if SHADER_DEVELOPMENT_WORKER
            if(accepted.Passes.Skip(changed+1).Any(p=>p.Kind=="shader"?!Simple(p):
                p.Kind is not("bloom" or "tone" or "fxaa" or "copy")||p.Shader is not null||p.ComputePair is not null||p.Samples.Count!=0))
#else
            if(accepted.Passes.Skip(changed+1).Any(p=>p.Kind is not("bloom" or "tone" or "fxaa" or "copy")
                ||p.Shader is not null||p.ComputePair is not null||p.Samples.Count!=0))
#endif
                return Reject("COLOR_SHADER_REPLACEMENT_DOWNSTREAM_UNSUPPORTED");
            if(before.Shader.Manifest.BindingAbi!=after.Shader.Manifest.BindingAbi
                || before.Shader.HasDisplayImage != after.Shader.HasDisplayImage
                || before.Shader.HasSceneImage != after.Shader.HasSceneImage
                || ColorShaderAuthoring.CanPackDisplay(before.Shader.Program) != ColorShaderAuthoring.CanPackDisplay(after.Shader.Program)
                || !PostImageSampling.Names(before.Shader.Program).SequenceEqual(PostImageSampling.Names(after.Shader.Program))
                ||!before.Shader.Program.Parameters.SequenceEqual(after.Shader.Program.Parameters)
#if SHADER_DEVELOPMENT_WORKER
                ||!before.Shader.Program.Resources.SequenceEqual(after.Shader.Program.Resources)
#endif
                ||before.Shader.Program.Stage!=after.Shader.Program.Stage
                ||before.Shader.Program.OutputSemantic!=after.Shader.Program.OutputSemantic
                ||before.Shader.Program.ColorOutputEncoding!=after.Shader.Program.ColorOutputEncoding)
                return Reject("COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED");
            // Canonical recipe comparison includes every other product, sample, Uniform,
            // resource, History and Target declaration. Only this one product key is masked.
            string Stamp(ColorPipelinePlan p)=>ColorPipelineJson.Write(p,
                shader=>shader.Manifest.CacheKey==after.Shader.Manifest.CacheKey?before.Shader.Manifest.CacheKey:shader.Manifest.CacheKey,
                sample=>sample.ContentSha256??sample.Resource,
                deferred=>RenderDeferredPipelineJson.Write(deferred,g=>g.Manifest.CacheKey,l=>l.Manifest.CacheKey,t=>t.ContentSha256));
            var comparisonPlan = candidate;
#if SHADER_DEVELOPMENT_WORKER
            // Both composition constructors prove the built-in tone IR from the operator
            // and exposure. Compare every other input, including the target declaration.
            if (before.Id == "user-target-tone"
                && accepted.Composition is { ToneMapExposure: not null } oldTone
                && candidate.Composition is { ToneMapExposure: not null } newTone
                && oldTone.ToneMapOperator == newTone.ToneMapOperator)
                comparisonPlan = WithToneForComparison(candidate, before.Shader);
#endif
            if(Stamp(accepted)!=Stamp(comparisonPlan))return Reject("COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED");
            foreach(var pair in accepted.Passes.Zip(candidate.Passes))
                if(pair.First.Uniforms.Count!=pair.Second.Uniforms.Count||pair.First.Uniforms.Any(p=>
                    !pair.Second.Uniforms.TryGetValue(p.Key,out var values)||!p.Value.Select(BitConverter.SingleToInt32Bits)
                        .SequenceEqual(values.Select(BitConverter.SingleToInt32Bits))))
                    return Reject("COLOR_SHADER_REPLACEMENT_UNIFORM_VALUES_CHANGED");
            return new(true,"COLOR_SHADER_REPLACEMENT_COMPATIBLE",before.Id,before.Shader.Manifest.CacheKey,after.Shader.Manifest.CacheKey);
        }
        catch(Exception error) when(error is RenderContractException or ArgumentException or InvalidOperationException)
        {return Reject(error is RenderContractException contract?contract.Code:"COLOR_SHADER_REPLACEMENT_DECLARATION_UNSUPPORTED");}
    }
}

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>On the permanent GPU owner, prepare one compatible Color Shader and replay
    /// its built-in Color suffix, scale and packing into private buffers. Scan all retained
    /// float outputs with only a 16-byte readback. Accepted buffers are read-only throughout;
    /// the new Pipeline and declarations commit together after successful validation.</summary>
    public ColorShaderReplacementResult TryReplaceColorShader(ColorPipelinePlan candidate,string finiteValidationShaderPath)
        => TryReplaceColorShaderCore(candidate,finiteValidationShaderPath,null,null);

    /// <summary>Additionally require the changed pass and cooked key to match the caller's prepared candidate.
    /// The check and ordinary validation run together on the GPU owner.</summary>
    public ColorShaderReplacementResult TryReplaceColorShader(ColorPipelinePlan candidate,string finiteValidationShaderPath,string expectedPassId,string expectedShaderKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedPassId);ArgumentException.ThrowIfNullOrWhiteSpace(expectedShaderKey);
        return TryReplaceColorShaderCore(candidate,finiteValidationShaderPath,expectedPassId,expectedShaderKey);
    }

    private ColorShaderReplacementResult TryReplaceColorShaderCore(ColorPipelinePlan candidate,string finiteValidationShaderPath,string? expectedPassId,string? expectedShaderKey)
    {
        Pipeline staged=default;
        return TryReplaceColorShaderCore(candidate,finiteValidationShaderPath,expectedPassId,expectedShaderKey,ref staged);
    }

    private ColorShaderReplacementResult TryReplaceColorShaderCore(ColorPipelinePlan candidate,string finiteValidationShaderPath,string? expectedPassId,string? expectedShaderKey,ref Pipeline staged
#if SHADER_DEVELOPMENT_WORKER
        ,Action? combinedCommit=null,string? combinedMaterialHash=null
#endif
        )
    {
        Own();ArgumentNullException.ThrowIfNull(candidate);ArgumentException.ThrowIfNullOrWhiteSpace(finiteValidationShaderPath);
        var resources=Resources();var motionBefore=InspectRenderMotion();
        ColorShaderReplacementResult Unsupported(string code,string? pass=null)=>new(false,false,code,pass,_deviceGeneration,0,0,0,0,resources,Resources());
        var current=_pipelinePaths?.ColorPipeline;
        if(current is null)return Unsupported("COLOR_SHADER_REPLACEMENT_PLAN_REQUIRED");
        // Direct output changes both the attachment and the material color contract.
        // A post-only swap cannot change that contract. Request a private owner instead.
        if (_threeDirectMode is not null || candidate.Passes.Any(p => p.Shader?.Program.EntryPoint == Engine.Three.THREE.DirectEntry))
            return Unsupported("COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED");
        var inspection=ColorShaderReplacement.Compare(current,candidate);
#if SHADER_DEVELOPMENT_WORKER
        if(!inspection.Compatible&&inspection.Code=="COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED")
        {
            if(combinedCommit is not null)return Unsupported("COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED");
            DevelopmentColorShapeInventory shape;
            try{shape=DevelopmentColorShapeAnalysis.Inspect(current,candidate,(int)_renderWidth,(int)_renderHeight);}
            catch(RenderContractException error){return Unsupported(error.Code);}
            var changed=candidate.Passes.Single(p=>p.Id==shape.PassId);
            if(expectedPassId is not null&&(shape.PassId!=expectedPassId||changed.Shader!.Manifest.CacheKey!=expectedShaderKey))
                return Unsupported("COLOR_SHADER_REPLACEMENT_EXPECTED_CANDIDATE_MISMATCH",shape.PassId);
            long began=Stopwatch.GetTimestamp();
            Pipeline supplied=staged;
            try
            {
                var result=InspectPrivateColorShapeStaging(candidate,finiteShader:finiteValidationShaderPath,commit:true,preparedPipeline:staged);
                if(result.Applied)staged=default;
                return new(true,result.Applied,null,shape.PassId,_deviceGeneration,result.PreparationMilliseconds,result.ValidationMilliseconds,result.CommitMilliseconds,result.HostMappedBytes,resources,Resources())
                {RecreatedResources=result.RecreatedResources,ResetHistories=result.Histories,HistoryDisposition=result.Histories.Length==0?"none":"reset",
                    ValidatedResources=result.ValidatedResources,ReplayedPasses=result.ReplayedPasses,AcceptedBindingPlan=result.Applied?candidate:null,MotionBefore=motionBefore,MotionAfter=InspectRenderMotion()};
            }
            catch(RenderContractException error)
            {
                return new(true,false,error.Code,shape.PassId,_deviceGeneration,Stopwatch.GetElapsedTime(began).TotalMilliseconds,0,0,0,resources,Resources())
                    {MotionBefore=motionBefore,MotionAfter=InspectRenderMotion()};
            }
            finally
            {
                if(supplied.Handle!=0&&_colorPipelines.TryGetValue(shape.PassId,out var installedPipeline)&&installedPipeline.Handle==supplied.Handle)staged=default;
            }
        }
#endif
        if(!inspection.Compatible)return Unsupported(inspection.Code,inspection.PassId);
        if(expectedPassId is not null && (inspection.PassId!=expectedPassId || inspection.CandidateShaderCacheKey!=expectedShaderKey))
            return Unsupported("COLOR_SHADER_REPLACEMENT_EXPECTED_CANDIDATE_MISMATCH",inspection.PassId);
        string id=inspection.PassId!;
        if(!_pipelineFrameAvailable)return Unsupported("COLOR_SHADER_REPLACEMENT_FRAME_REQUIRED",id);
        // GPU2 owns per-slot Uniform/descriptors and inputs; this first scope uses the
        // completed GPU1 buffers only. ConfigureGpuFramesInFlight(1) leaves this list empty.
        if(_gpuFrames.Count!=0||_recordingGpuFrame is not null)
            return Unsupported("COLOR_SHADER_REPLACEMENT_GPU1_REQUIRED",id);
        // Unchanged upstream Motion readers keep their completed table and previous-frame
        // baseline. The target rejects Motion/View inputs, and its built-in private suffix
        // never prepares, writes, resets or commits Motion state.
        if(UsesTransparentTemporal||_neuralModel is not null)
            return Unsupported("COLOR_SHADER_REPLACEMENT_MOTION_UNSUPPORTED",id);
#if SHADER_DEVELOPMENT_WORKER
        if(UsesFsr1Upscale||UsesNisUpscale)
            return Unsupported("COLOR_SHADER_REPLACEMENT_SPATIAL_UPSCALE_UNSUPPORTED",id);
        if (_fusedPostStarts.ContainsKey(id) || _fusedPostEnds.ContainsKey(id))
            return Unsupported("COLOR_SHADER_REPLACEMENT_FUSED_PASS_UNSUPPORTED", id);
#endif
        if(_transientBufferIds.Count!=0||_inlineTransientValidationIds.Count!=0)
            return Unsupported("COLOR_SHADER_REPLACEMENT_TRANSIENT_UNSUPPORTED",id);
        if(_finiteValidationPipeline.Handle==0||_finiteValidationDescriptorLayout.Handle==0)
            return Unsupported("COLOR_SHADER_REPLACEMENT_FINITE_VALIDATOR_REQUIRED",id);
        var finiteAsset=SpirvAsset.Read(finiteValidationShaderPath,5);ValidateFiniteValidationMetadata(finiteAsset);
        if(finiteAsset.Sha256!=_finiteValidationShaderHash)
            return Unsupported("COLOR_SHADER_REPLACEMENT_FINITE_VALIDATOR_CHANGED",id);
        var old=current.Passes.Single(p=>p.Id==id);var next=candidate.Passes.Single(p=>p.Id==id);
        int stepIndex=_effectSteps.FindIndex(p=>p.Id==id);
        if(stepIndex<0)return Unsupported("COLOR_SHADER_REPLACEMENT_EFFECT_REQUIRED",id);
        var replay=OutputPackProofSteps(_effectSteps.Skip(stepIndex)).ToArray();
#if SHADER_DEVELOPMENT_WORKER
        if(replay.Length>8||replay[0].Mode!=6||replay.Skip(1).Any(p=>p.Mode is not(1 or 2 or 3 or 4 or 5 or 6 or 7)
            ||p.Mode==6&&p.Custom?.Shader is null))
#else
        if(replay.Length>8||replay[0].Mode!=6||replay.Skip(1).Any(p=>p.Mode is not(1 or 2 or 3 or 4 or 5 or 7)
            ||p.Custom?.Shader is not null||p.Custom?.Samples.Count>0))
#endif
            return Unsupported("COLOR_SHADER_REPLACEMENT_DOWNSTREAM_UNSUPPORTED",id);
#if SHADER_DEVELOPMENT_WORKER
        for(int i=0;i<replay.Length;i++)
            if(replay[i].Custom?.Samples.Values.Any(s=>RenderSurfaceSampling.IsStorageSample(s.Kind)
                &&replay.Skip(i).Any(p=>p.Output==s.Resource))==true)
                return Unsupported("COLOR_SHADER_REPLACEMENT_SAMPLE_ALIAS_UNSUPPORTED",id);
#endif
        // Resource-free Color passes and these built-ins consume/write one Render Float4.
        // Scale uses an Output Float4 and packing writes uint32, never a float tensor.
        var settings=_pipelineSettings!;ulong renderBytes=checked((ulong)_renderWidth*_renderHeight*16);
        ulong outputBytes=checked((ulong)settings.OutputWidth*(uint)settings.OutputHeight*16);
        foreach(var effect in replay)
        {
            var buffer=_pipelineBuffers[effect.Output];
            var definition=current.Buffers.FirstOrDefault(b=>b.Resource==effect.Output);
            if(effect.Mode!=5&&(buffer.Bytes!=(effect.Mode==4?outputBytes:renderBytes)
                ||definition is not null&&(definition.Format!=RenderBufferFormat.Rgba32Float
                    ||definition.Lifetime!=RenderResourceLifetime.Retained||definition.Extent!=RenderBufferExtent.Render)))
                return Unsupported("COLOR_SHADER_REPLACEMENT_OUTPUT_LAYOUT_UNSUPPORTED",id);
            if(effect.Mode==7&&_pipelineBuffers[effect.Input].Bytes!=buffer.Bytes)
                return Unsupported("COLOR_SHADER_REPLACEMENT_COPY_LAYOUT_UNSUPPORTED",id);
        }
        ulong logicalBytes=checked(replay.Aggregate(0UL,(sum,p)=>sum+_pipelineBuffers[p.Output].Bytes)+FiniteValidationFlagBytes*2);
        if(logicalBytes>256UL*1024*1024)return Unsupported("COLOR_SHADER_REPLACEMENT_SCRATCH_BUDGET",id);
        // Preserve the existing complete finite-validation domain. Affected outputs map to
        // private buffers; unaffected extracted/Deferred/upstream outputs stay read-only.
        string[] validated=FiniteOutputIds().Concat(replay.Where(p=>p.Mode!=5).Select(p=>p.Output)).Distinct(StringComparer.Ordinal).ToArray();
        if(validated.Any(p=>p is "dummy" or "packed"||!_pipelineBuffers.TryGetValue(p,out var b)
            ||b.Bytes==0||b.Bytes%4!=0||b.Bytes/4>uint.MaxValue))
            return Unsupported("COLOR_SHADER_REPLACEMENT_FINITE_LAYOUT_UNSUPPORTED",id);
        candidate.Composition?.ValidateDevice(Capabilities,candidate);
        // Build every managed declaration/graph before touching accepted state. Shader is
        // the only replaced product; current producer handles and dynamic values survive.
        var installed=old with{Shader=next.Shader};
        ColorPipelinePlan WithReplacementShader(ColorPipelinePlan source)
        {
            var passes=source.Passes.Select(p=>p.Id==id?p with{Shader=next.Shader}:p).ToArray();
            var valuePlan=new ColorPipelinePlan(passes,source.OutputResource,source.Histories,source.Buffers,source.StorageBufferBudget,
                source.Images,source.ResourceProfile,source.GeometryInputs,source.MaterialInputs,source.BudgetPolicy){Deferred=source.Deferred};
            var composition=source.Composition is{} declaration?new RenderCompositionDeclaration(declaration.ForwardId,declaration.SceneId,
                declaration.ViewId,declaration.Profile,declaration.CompiledAgainst,declaration.Requirements,valuePlan):null;
            return new ColorPipelinePlan(passes,source.OutputResource,source.Histories,source.Buffers,source.StorageBufferBudget,
                source.Images,source.ResourceProfile,source.GeometryInputs,source.MaterialInputs,source.BudgetPolicy){Deferred=source.Deferred,Composition=composition};
        }
        var installedPlan=WithReplacementShader(current);
        var paths=_pipelinePaths! with{ColorPipeline=installedPlan};
        CompiledRenderGraph? Graph(CompiledRenderGraph? graph)=>graph is null?null:graph with{Passes=graph.Passes.Select(p=>p.Id==id?
#if SHADER_DEVELOPMENT_WORKER
            p with{ShaderSha256=next.Shader!.Manifest.BinarySha256}:combinedMaterialHash is not null&&p.Id=="forward-pass"?p with{ShaderSha256=combinedMaterialHash}:p).ToArray()};
#else
            p with{ShaderSha256=next.Shader!.Manifest.BinarySha256}:p).ToArray()};
#endif
        var normalGraph=Graph(_pipelineGraph);var diagnosticGraph=Graph(_pipelineDiagnosticGraph);var gpuGraph=Graph(_pipelineGpuGraph);
        var installedStep=_effectSteps[stepIndex] with{Custom=installed};
        var retainedBuffers=_buffers.ToHashSet();var privateBuffers=new Dictionary<string,NativeBuffer>(StringComparer.Ordinal);
        var sets=new Dictionary<string,DescriptorSet>(StringComparer.Ordinal);var finiteSets=new DescriptorSet[validated.Length];
        Pipeline pipeline=default;DescriptorPool pool=default;NativeBuffer? flag=null,readback=null;
        int allocatedSets=0;ulong scratchAllocation=0;long stageStarted=0;int timingStage=0;
        double preparation=0,validation=0,commit=0;long mappedBytes=0;bool applied=false;string? code=null;
        ColorPipelinePlan? acceptedBindingPlan=null;
        NativeBuffer Source(string resource)=>privateBuffers.GetValueOrDefault(resource)??_pipelineBuffers[resource];
        try
        {
            timingStage=1;stageStarted=Stopwatch.GetTimestamp();
            // Export validates and allocates. Prepare the receipt before GPU commit, so a
            // failure cannot install a Shader while Main retains the preceding Module.
            // Keep actual Uniform/Shadow values in the outgoing bindings, while the runtime
            // Plan above retains its original producer ownership declarations.
            acceptedBindingPlan=WithReplacementShader(ExportColorPipelineCore());
            Wait();
            var layout=_colorLayouts.GetValueOrDefault(id,_effectLayout);
            pipeline=staged;staged=default;
            if(pipeline.Handle==0) pipeline=CreateReplacementColorPipeline(next.Shader!.Asset(),layout);
            foreach(var effect in replay)privateBuffers.Add(effect.Output,Buffer(_pipelineBuffers[effect.Output].Bytes,
                BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit|BufferUsageFlags.TransferDstBit,BufferMemoryRole.GpuStorage));
            flag=CreateFiniteValidationFlag();readback=Buffer(FiniteValidationFlagBytes,BufferUsageFlags.TransferDstBit);
            uint dispatchCount=checked((uint)replay.Count(p=>p.Mode!=7));
            uint extraImages=0,extraBuffers=0;
#if SHADER_DEVELOPMENT_WORKER
            foreach(var sample in replay.Where(p=>p.Custom?.Shader is not null).SelectMany(p=>p.Custom!.Samples.Values))
                if(RenderSurfaceSampling.IsStorageSample(sample.Kind))extraBuffers++;else extraImages++;
#endif
            uint samplers = checked((uint)replay.Where(p => p.Mode != 7)
                .Sum(p => p.Custom?.Shader is { } shader ? ColorSamplerCount(shader.Program) : 0));
            uint combined = ColorCombinedSamplerCount(replay.Where(p => p.Mode != 7));
            var sizes=stackalloc DescriptorPoolSize[4];
            uint poolSizeCount = PopulateColorPoolSizes(sizes, checked(dispatchCount + extraImages),
                checked(dispatchCount * 4 + (uint)validated.Length * 2 + extraBuffers), samplers, combined);
            var poolInfo=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,
                MaxSets=checked(dispatchCount+(uint)validated.Length),PoolSizeCount=poolSizeCount,PPoolSizes=sizes};
            Check(CreateBudgetDescriptorPool(_device,in poolInfo,null,out pool),"CreateColorReplacementPool");Created();
            var descriptor=_effectDescriptorLayout;
            var allocation=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=pool,DescriptorSetCount=1,PSetLayouts=&descriptor};
            foreach(var effect in replay.Where(p=>p.Mode!=7))
            {
                descriptor=_colorDescriptorLayouts.GetValueOrDefault(effect.Id,_effectDescriptorLayout);
                Check(_vk.AllocateDescriptorSets(_device,in allocation,out DescriptorSet set),"AllocateColorReplacementSet");Created();allocatedSets++;
                sets.Add(effect.Id,set);bool custom=
#if SHADER_DEVELOPMENT_WORKER
                    effect.Custom?.Shader is not null;
#else
                    effect.Id==id;
#endif
                WriteReplacementColorDescriptors(set,Source(effect.Input),Source(effect.Output),
                    custom?_pipelineBuffers[ColorUniformId(effect.Id)]:_pipelineUi!,
                    Source(custom?effect.Custom!.AuxiliaryInput??effect.Input:_neuralRgbSource),custom);
#if SHADER_DEVELOPMENT_WORKER
                if(custom)WriteColorSampleDescriptors(effect,set,privateBuffers);
#endif
            }
            descriptor=_finiteValidationDescriptorLayout;
            for(int index=0;index<validated.Length;index++)
            {
                Check(_vk.AllocateDescriptorSets(_device,in allocation,out DescriptorSet set),"AllocateColorReplacementFiniteSet");Created();allocatedSets++;
                finiteSets[index]=set;WriteReplacementFiniteDescriptors(set,Source(validated[index]),flag);
            }
            preparation=Stopwatch.GetElapsedTime(stageStarted).TotalMilliseconds;
            timingStage=2;stageStarted=Stopwatch.GetTimestamp();Begin();
#if SHADER_DEVELOPMENT_WORKER
            // Sampled resources belong to the completed accepted frame and are read only.
            // Publish its writes before the private replay reads buffers or image views.
            if(replay.Any(p=>p.Custom?.Samples.Count>0||p.Custom?.ReadsDepth==true))
            {
                var readable=new MemoryBarrier{SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.MemoryWriteBit,
                    DstAccessMask=AccessFlags.ShaderReadBit};
                _vk.CmdPipelineBarrier(_command,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ComputeShaderBit,0,1,in readable,0,null,0,null);
            }
#endif
            // NaN filling detects incomplete Float4 writes. Packed uint32 is initialized
            // separately and excluded from the all-float scanner by its known Mode5 type.
            foreach(var effect in replay)
            {
                var buffer=Source(effect.Output);
                _vk.CmdFillBuffer(_command,buffer.Handle,0,buffer.Bytes,effect.Mode==5?0u:0x7fc00000u);
                FiniteValidationBarrier(buffer,PipelineStageFlags.TransferBit,PipelineStageFlags.AllCommandsBit,
                    AccessFlags.TransferWriteBit,AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit);
            }
            _vk.CmdFillBuffer(_command,flag.Handle,4,12,uint.MaxValue);_vk.CmdFillBuffer(_command,flag.Handle,0,4,0);
            foreach(var effect in replay)
            {
                var input=Source(effect.Input);var destination=Source(effect.Output);
                if(effect.Mode==7)
                {
                    FiniteValidationBarrier(input,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,
                        AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,AccessFlags.TransferReadBit);
                    var copy=new BufferCopy(0,0,input.Bytes);_vk.CmdCopyBuffer(_command,input.Handle,destination.Handle,1,in copy);
                    continue;
                }
                bool custom=
#if SHADER_DEVELOPMENT_WORKER
                    effect.Custom?.Shader is not null;
#else
                    effect.Id==id;
#endif
                var aux=custom?_pipelineBuffers[ColorUniformId(effect.Id)]:_pipelineUi!;
                var secondary=Source(custom?effect.Custom!.AuxiliaryInput??effect.Input:_neuralRgbSource);
                foreach(var source in new[]{input,aux,secondary}.Distinct())
                    FiniteValidationBarrier(source,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ComputeShaderBit,
                        AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,AccessFlags.ShaderReadBit);
#if SHADER_DEVELOPMENT_WORKER
                if(custom&&effect.Custom!.Samples.Count>0)
                {
                    var readable=new MemoryBarrier{SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.MemoryWriteBit,
                        DstAccessMask=AccessFlags.ShaderReadBit};
                    _vk.CmdPipelineBarrier(_command,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ComputeShaderBit,0,1,in readable,0,null,0,null);
                }
#endif
                var parameters=new EffectParameters{Width=(uint)(effect.Mode==5?settings.OutputWidth:settings.RenderWidth),
                    Height=(uint)(effect.Mode==5?settings.OutputHeight:settings.RenderHeight),
                    OutWidth=(uint)(effect.Mode is 4 or 5?settings.OutputWidth:settings.RenderWidth),
                    OutHeight=(uint)(effect.Mode is 4 or 5?settings.OutputHeight:settings.RenderHeight),Mode=effect.Mode,
                    UiCount=_pipelineUiCount,Threshold=settings.BloomThreshold,Intensity=settings.BloomIntensity,
                    Exposure=settings.Exposure,Contrast=settings.Contrast,Saturation=settings.Saturation};
                var effectLayout=custom?_colorLayouts.GetValueOrDefault(effect.Id,_effectLayout):_effectLayout;var set=sets[effect.Id];
                _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,effect.Id==id?pipeline:custom?_colorPipelines[effect.Id]:
                    effect.Mode==2&&_authoredPostPipeline.Handle!=0?_authoredPostPipeline:_effectPipeline);
                _vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,effectLayout,0,1,in set,0,null);
                if (effect.Custom?.Shader?.HasDisplayImage == true) BindDisplayImage(effectLayout, null);
                _vk.CmdPushConstants(_command,effectLayout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(EffectParameters),&parameters);
                BudgetDispatch(_command,(parameters.OutWidth+7)/8,(parameters.OutHeight+7)/8,1);
            }
            FiniteValidationBarrier(flag,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit,
                AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit);
            _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,_finiteValidationPipeline);
            for(int index=0;index<validated.Length;index++)
            {
                var source=Source(validated[index]);
                FiniteValidationBarrier(source,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ComputeShaderBit,
                    AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,AccessFlags.ShaderReadBit);
                if(index>0)FiniteValidationBarrier(flag,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.ComputeShaderBit,
                    AccessFlags.ShaderWriteBit,AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit);
                var set=finiteSets[index];_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,_finiteValidationLayout,0,1,in set,0,null);
                var finite=new FiniteValidationParameters{Count=checked((uint)(source.Bytes/4)),CountStride=FiniteValidationStride,ResourceIndex=(uint)index};
                _vk.CmdPushConstants(_command,_finiteValidationLayout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(FiniteValidationParameters),&finite);
                BudgetDispatch(_command,(uint)(((ulong)finite.Count+FiniteValidationStride-1)/FiniteValidationStride),1,1);
            }
            FiniteValidationBarrier(flag,PipelineStageFlags.TransferBit|PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.TransferBit,
                AccessFlags.TransferWriteBit|AccessFlags.ShaderWriteBit,AccessFlags.TransferReadBit);
            var flagCopy=new BufferCopy(0,0,FiniteValidationFlagBytes);_vk.CmdCopyBuffer(_command,flag.Handle,readback.Handle,1,in flagCopy);
            FiniteValidationBarrier(readback,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,AccessFlags.TransferWriteBit,AccessFlags.HostReadBit);Submit();
            void* pointer=null;Check(_vk.MapMemory(_device,readback.Memory,0,FiniteValidationFlagBytes,0,ref pointer),"MapColorReplacementFinite");
            mappedBytes=(long)FiniteValidationFlagBytes;
            try
            {
                uint* flags=(uint*)pointer;
                if(flags[2]!=uint.MaxValue||flags[3]!=uint.MaxValue||flags[0]>1||(flags[0]==0?flags[1]!=uint.MaxValue:flags[1]>=validated.Length))
                    throw new RenderContractException("COLOR_SHADER_REPLACEMENT_FINITE_RESULT");
                if(flags[0]!=0)throw new RenderContractException("COLOR_SHADER_REPLACEMENT_NONFINITE: resource="+validated[flags[1]]);
            }
            finally{_vk.UnmapMemory(_device,readback.Memory);}
            validation=Stopwatch.GetElapsedTime(stageStarted).TotalMilliseconds;
            timingStage=3;stageStarted=Stopwatch.GetTimestamp();
            var previous=_colorPipelines[id];_colorPipelines[id]=pipeline;pipeline=default;
            _pipelinePaths=paths;_effectSteps[stepIndex]=installedStep;
            _pipelineGraph=normalGraph;_pipelineDiagnosticGraph=diagnosticGraph;_pipelineGpuGraph=gpuGraph;
#if SHADER_DEVELOPMENT_WORKER
            combinedCommit?.Invoke();
#endif
            // Accepted pixels still contain the preceding Shader's frame. They cannot be
            // captured under the new product/hash until its next real Draw completes.
            _pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;
            _lastFiniteValidation=null;_pipelineTensorReadbackObservation=null;_directionalShadowComposition=null;
            FreePipeline(previous);applied=true;commit=Stopwatch.GetElapsedTime(stageStarted).TotalMilliseconds;timingStage=0;
        }
        catch(RenderContractException error){code=error.Code;}
        finally
        {
            if(timingStage==1)preparation=Stopwatch.GetElapsedTime(stageStarted).TotalMilliseconds;
            else if(timingStage==2)validation=Stopwatch.GetElapsedTime(stageStarted).TotalMilliseconds;
            else if(timingStage==3)commit=Stopwatch.GetElapsedTime(stageStarted).TotalMilliseconds;
            var scratch=_buffers.Where(b=>!retainedBuffers.Contains(b)).ToArray();
            scratchAllocation=scratch.Aggregate(0UL,(sum,b)=>sum+b.Allocation);
            if(!_poisoned)
            {
                if(pipeline.Handle!=0)FreePipeline(pipeline);
                if(pool.Handle!=0){_vk.DestroyDescriptorPool(_device,pool,null);Destroyed();for(int i=0;i<allocatedSets;i++)Destroyed();}
                // Buffer() registers partial allocations before it can throw. Include those
                // in cleanup, so ordinary preparation failure also leaves native net zero.
                foreach(var buffer in scratch)Free(buffer);
            }
        }
        return new(true,applied,code,id,_deviceGeneration,preparation,validation,commit,mappedBytes,resources,Resources())
        {ReplayedPasses=replay.Select(p=>p.Id).ToArray(),ValidatedResources=validated,ScratchLogicalBytes=logicalBytes,
            ScratchAllocationBytes=scratchAllocation,MotionBefore=motionBefore,MotionAfter=InspectRenderMotion(),
#if SHADER_DEVELOPMENT_WORKER
            HistoryDisposition=applied?(current.Histories.Count==0?"none":"preserved"):null,
#endif
            AcceptedBindingPlan=applied?acceptedBindingPlan:null};
    }
    private Pipeline CreateReplacementColorPipeline(SpirvAsset asset,PipelineLayout layout)
    {
        var module=Module(asset);Pipeline pipeline=default;
        try
        {
            byte* entry=stackalloc byte[]{109,97,105,110,0};
            var create=new ComputePipelineCreateInfo{SType=StructureType.ComputePipelineCreateInfo,Layout=layout,BasePipelineIndex=-1,
                Stage=new(){SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.ComputeBit,Module=module,PName=entry}};
            var result=CreateDriverCachedComputePipeline(in create,out pipeline);
            if(pipeline.Handle!=0)Created();CandidateCheck(result,"CreateReplacementColorPipeline");return pipeline;
        }
        catch{if(pipeline.Handle!=0&&!_poisoned)FreePipeline(pipeline);throw;}
        finally{_vk.DestroyShaderModule(_device,module,null);Destroyed();}
    }

    private void WriteReplacementColorDescriptors(DescriptorSet set,NativeBuffer input,NativeBuffer output,NativeBuffer uniform,NativeBuffer secondary,bool custom)
    {
        var image=new DescriptorImageInfo{ImageView=custom?PipelineDepth.View:_color.View,
            ImageLayout=custom?ImageLayout.DepthStencilReadOnlyOptimal:ImageLayout.ShaderReadOnlyOptimal};
        var buffers=stackalloc DescriptorBufferInfo[4]{new(input.Handle,0,input.Bytes),new(output.Handle,0,output.Bytes),
            new(uniform.Handle,0,uniform.Bytes),new(secondary.Handle,0,secondary.Bytes)};
        var writes=stackalloc WriteDescriptorSet[5];
        writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&image};
        for(uint i=1;i<5;i++)writes[i]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=i,DescriptorCount=1,
            DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&buffers[i-1]};
        _vk.UpdateDescriptorSets(_device,5,writes,0,null);
    }

    private void WriteReplacementFiniteDescriptors(DescriptorSet set,NativeBuffer source,NativeBuffer flag)
    {
        var buffers=stackalloc DescriptorBufferInfo[2]{new(source.Handle,0,source.Bytes),new(flag.Handle,0,FiniteValidationFlagBytes)};
        var writes=stackalloc WriteDescriptorSet[2];
        for(uint binding=0;binding<2;binding++)writes[binding]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=binding,
            DescriptorCount=1,DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&buffers[binding]};
        _vk.UpdateDescriptorSets(_device,2,writes,0,null);
    }
}
