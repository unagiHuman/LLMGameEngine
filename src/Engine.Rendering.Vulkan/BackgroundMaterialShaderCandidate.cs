#if SHADER_DEVELOPMENT_WORKER
using System.Diagnostics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Development-only pending Material pipeline, prepared and validated while old frames draw.</summary>
public sealed class BackgroundMaterialShaderCandidate
{
    internal readonly string DeviceGeneration, PreviousKey;
    internal readonly MaterialShaderPackage Package;
    internal readonly RenderPipelineShaderPaths Effects;
    internal readonly Task<Pipeline> Work;
    internal BackgroundMaterialShaderCandidate(string generation,string previous,MaterialShaderPackage package,RenderPipelineShaderPaths effects,Task<Pipeline> work)
    { DeviceGeneration=generation;PreviousKey=previous;Package=package;Effects=effects;Work=work; }
    public Task Ready=>Work;
    public double ProofMilliseconds { get; internal set; }
    public double PipelineMilliseconds { get; internal set; }
}
internal sealed class BackgroundMaterialPipelineException(Result result,string operation):Exception(operation+": "+result)
{ internal Result Result=>result; internal string Operation=>operation; }

public sealed unsafe partial class ForwardRenderer
{
    private BackgroundMaterialShaderCandidate? _backgroundMaterial;
    private ShaderModule BackgroundMaterialModule(SpirvAsset asset)
    {
        ValidateModuleWorkgroup(asset);
        fixed(uint* words=asset.Words)
        {
            var create=new ShaderModuleCreateInfo{SType=StructureType.ShaderModuleCreateInfo,CodeSize=(nuint)(asset.Words.Length*4),PCode=words};
            Result result=_vk.CreateShaderModule(_device,in create,null,out var module);
            if(module.Handle!=0)Created();
            if(result!=Result.Success)
            {
                if(module.Handle!=0){_vk.DestroyShaderModule(_device,module,null);Destroyed();}
                throw new BackgroundMaterialPipelineException(result,"CreateModule");
            }
            return module;
        }
    }
    private static void CompareDevelopmentMaterial(MaterialShaderPackage old,MaterialShaderPackage candidate)
    {
        var a=old.Manifest;var b=candidate.Manifest;
        if(a.BindingAbi!=b.BindingAbi||a.SchemaVersion!=b.SchemaVersion||a.MaskedShadowVersion!=b.MaskedShadowVersion||a.TextureSamplingVersion!=b.TextureSamplingVersion
            ||old.HasScreenData||candidate.HasScreenData||a.MaskedShadowVersion!=0
            ||old.Fragment.Capacity!=candidate.Fragment.Capacity||old.Fragment.InputBudgetBytes!=candidate.Fragment.InputBudgetBytes
            ||!old.Fragment.Parameters.SequenceEqual(candidate.Fragment.Parameters)||!old.Fragment.Resources.SequenceEqual(candidate.Fragment.Resources)
            ||old.Fragment.Stage!=candidate.Fragment.Stage||old.Fragment.OutputSemantic!=candidate.Fragment.OutputSemantic
            ||old.Vertex.IrSha256!=candidate.Vertex.IrSha256||a.Products.Length!=b.Products.Length)
            throw new RenderContractException("SHADER_DEV_MATERIAL_CONTRACT_CHANGED");
        for(int i=0;i<a.Products.Length;i++)
        {
            var x=a.Products[i];var y=b.Products[i];
            if(x.Name!=y.Name||x.Entry!=y.Entry||x.Stage!=y.Stage||x.ReflectionSha256!=y.ReflectionSha256
                ||x.Name is "vertex" or "shadow" && x.BinarySha256!=y.BinarySha256)
                throw new RenderContractException("SHADER_DEV_MATERIAL_CONTRACT_CHANGED");
        }
        if(old.Fragment.Resources.Length!=0 || candidate.Fragment.Resources.Length!=0
            ||MaterialShaderAuthoring.IsBound(old.Fragment)||MaterialShaderAuthoring.IsBound(candidate.Fragment)
            ||MaterialShaderAuthoring.IsStraightAlpha(old.Fragment)||MaterialShaderAuthoring.IsStraightAlpha(candidate.Fragment)
            ||MaterialShaderAuthoring.IsTemporal(old.Fragment)||MaterialShaderAuthoring.IsTemporal(candidate.Fragment)
            ||MaterialShaderAuthoring.RequiresOpaqueDepth(old.Fragment)||MaterialShaderAuthoring.RequiresOpaqueDepth(candidate.Fragment))
            throw new RenderContractException("SHADER_DEV_MATERIAL_UNSUPPORTED");
    }
    /// <summary>Validate an unbound opaque Material in a private renderer and build its owner-device pipeline on a worker.</summary>
    public BackgroundMaterialShaderCandidate BeginBackgroundMaterialShader(MaterialShaderPackage candidate,ForwardShaderPaths paths,
        RenderPipelineSettings settings,RenderPipelineShaderPaths effects,RenderSceneFrame scene,string finiteValidationShaderPath)
    {
        Own();ArgumentNullException.ThrowIfNull(candidate);ArgumentNullException.ThrowIfNull(paths);ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(effects);ArgumentNullException.ThrowIfNull(scene);ArgumentException.ThrowIfNullOrWhiteSpace(finiteValidationShaderPath);
        if(_backgroundColor is not null||_backgroundMaterial is not null)throw new RenderContractException("SHADER_DEV_PIPELINE_BUSY");
        if(_gpuFrames.Count!=0||_recordingGpuFrame is not null)throw new RenderContractException("SHADER_DEV_MATERIAL_GPU1_REQUIRED");
        if(IsDeferred||UsesForwardSurfaceData||_materialProgramLibrary is not null||_pipelineSettings is null||!_gpuPresentation)
            throw new RenderContractException("SHADER_DEV_MATERIAL_UNSUPPORTED");
        var old=_defaultMaterialPackage??throw new RenderContractException("SHADER_DEV_MATERIAL_REQUIRED");
        if(paths.MaterialPackage?.Manifest.CacheKey!=old.Manifest.CacheKey||paths.MaterialPrograms is not null||settings!=_pipelineSettings
            ||!ReferenceEquals(effects,_pipelinePaths)||paths.PhysicalDeviceIndex!=_requestedPhysicalDeviceIndex
            ||SpirvAsset.Read(paths.UiVertex,0).Sha256!=_uiVertex.Sha256||SpirvAsset.Read(paths.UiFragment,4).Sha256!=_uiFragment.Sha256)
            throw new RenderContractException("SHADER_DEV_MATERIAL_INPUT_MISMATCH");
        CompareDevelopmentMaterial(old,candidate);
        if(effects.ColorPipeline?.Composition is not {} composition)throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
        ValidateCompositionFrame(effects.ColorPipeline,scene,composition.SceneId);
        var input=scene.ToForwardFrameInput();ForwardFrameValidation.Validate(input);
        var pathSnapshot=paths with{MaterialPackage=candidate};
        string validator=Path.GetFullPath(finiteValidationShaderPath);
        var vertex=_vertex;var fragment=candidate.Asset("hdr");
        BackgroundMaterialShaderCandidate? ticket=null;
        var assigned=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var work=Task.Run(()=>
        {
            assigned.Task.GetAwaiter().GetResult();
            ForwardRenderer? proof=null;
            long proofStart=Stopwatch.GetTimestamp();
            try
            {
                proof=CreatePipeline(pathSnapshot,settings,effects,gpuPresentation:true);
                PipelineCandidateValidation.Validate(proof,effects,input,out _,out _);
                proof.ValidatePipelineFiniteOutputs(validator);
            }
            finally
            {
                if(proof is not null)
                {
                    proof.Dispose();var resources=proof.Resources();
                    if(resources.Live!=0||resources.AllocationBytes!=0||resources.Poisoned)throw new RenderContractException("SHADER_DEV_MATERIAL_PROOF_TEARDOWN");
                }
            }
            ticket!.ProofMilliseconds=Stopwatch.GetElapsedTime(proofStart).TotalMilliseconds;
            long pipelineStart=Stopwatch.GetTimestamp();
            try { return Pipeline(vertex,fragment,_forwardPass,_pipelineLayout,false,false,true,background:true); }
            finally { ticket.PipelineMilliseconds=Stopwatch.GetElapsedTime(pipelineStart).TotalMilliseconds; }
        });
        ticket=_backgroundMaterial=new(_deviceGeneration,old.Manifest.CacheKey,candidate,effects,work);
        assigned.SetResult();
        return ticket;
    }
    /// <summary>Commit a validated Material pipeline only after the previous frame fence completes.</summary>
    public void FinishBackgroundMaterialShader(BackgroundMaterialShaderCandidate candidate)
    {
        Own();ArgumentNullException.ThrowIfNull(candidate);
        if(!ReferenceEquals(candidate,_backgroundMaterial)||candidate.DeviceGeneration!=_deviceGeneration)throw new RenderContractException("SHADER_DEV_PIPELINE_OWNER");
        if(!candidate.Work.IsCompleted)throw new RenderContractException("SHADER_DEV_PIPELINE_PENDING");
        _backgroundMaterial=null;Pipeline staged=default;
        try
        {
            try{staged=candidate.Work.GetAwaiter().GetResult();}
            catch(BackgroundMaterialPipelineException e){CandidateCheck(e.Result,e.Operation);throw;}
            var old=_defaultMaterialPackage??throw new RenderContractException("SHADER_DEV_MATERIAL_REQUIRED");
            if(old.Manifest.CacheKey!=candidate.PreviousKey||!ReferenceEquals(candidate.Effects,_pipelinePaths))throw new RenderContractException("SHADER_DEV_SOURCE_CHANGED");
            CompareDevelopmentMaterial(old,candidate.Package);
            Wait();
            var asset=candidate.Package.Asset("hdr");
            CompiledRenderGraph? Graph(CompiledRenderGraph? graph)=>graph is null?null:graph with{Passes=graph.Passes.Select(p=>p.Id=="forward-pass"?p with{ShaderSha256=asset.Sha256}:p).ToArray()};
            var normal=Graph(_pipelineGraph);var diagnostic=Graph(_pipelineDiagnosticGraph);var gpu=Graph(_pipelineGpuGraph);
            var previous=_forwardPipeline;_forwardPipeline=staged;staged=default;_fragment=asset;_defaultMaterialPackage=candidate.Package;ShaderLayoutJson=candidate.Package.Reflection;
            _pipelineGraph=normal;_pipelineDiagnosticGraph=diagnostic;_pipelineGpuGraph=gpu;
            _pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;_lastFiniteValidation=null;_pipelineTensorReadbackObservation=null;
            FreePipeline(previous);
        }
        finally { if(staged.Handle!=0){if(_poisoned)_reloadPipelineQuarantine.Add(staged);else FreePipeline(staged);} }
    }
    public void DiscardBackgroundMaterialShader(BackgroundMaterialShaderCandidate candidate)
    {
        Own();if(!ReferenceEquals(candidate,_backgroundMaterial))throw new RenderContractException("SHADER_DEV_PIPELINE_OWNER");
        if(!candidate.Work.IsCompleted)throw new RenderContractException("SHADER_DEV_PIPELINE_PENDING");DisposeBackgroundMaterialPipeline();
    }
    private void DisposeBackgroundMaterialPipeline()
    {
        if(_backgroundMaterial is not {} candidate)return;
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        _backgroundMaterial=null;
        try{var pipeline=candidate.Work.GetAwaiter().GetResult();if(pipeline.Handle!=0)FreePipeline(pipeline);}catch{}
    }
}
#endif
