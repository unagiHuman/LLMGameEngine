#if SHADER_DEVELOPMENT_WORKER
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Development-only pending named Material candidate. Ready does not mean installed.</summary>
public sealed class BackgroundBoundMaterialShaderCandidate
{
    internal readonly string Generation, ProgramId, PreviousKey;
    internal readonly MaterialProgramLibrary PreviousLibrary, CandidateLibrary;
    internal readonly MaterialShaderPackage Package;
    internal readonly RenderPipelineShaderPaths Effects;
    internal readonly object ProgramTarget;
    internal readonly Dictionary<string,(object Identity,string Binding,ulong Descriptor,string NextNativeHash)> Targets;
    internal readonly Task<Pipeline> Work;
    internal BackgroundBoundMaterialShaderCandidate(string generation,string programId,string previousKey,
        MaterialProgramLibrary previousLibrary,MaterialProgramLibrary candidateLibrary,MaterialShaderPackage package,
        RenderPipelineShaderPaths effects,object target,Dictionary<string,(object Identity,string Binding,ulong Descriptor,string NextNativeHash)> targets,Task<Pipeline> work)
    {Generation=generation;ProgramId=programId;PreviousKey=previousKey;PreviousLibrary=previousLibrary;CandidateLibrary=candidateLibrary;
        Package=package;Effects=effects;ProgramTarget=target;Targets=targets;Work=work;}
    public Task Ready=>Work;
}

public sealed unsafe partial class ForwardRenderer
{
    private BackgroundBoundMaterialShaderCandidate? _backgroundBoundMaterial;

    /// <summary>Prepare one opaque named Material with unchanged texture and Uniform declarations. Existing
    /// per-material descriptors and owned textures remain installed until the private proof succeeds.</summary>
    public BackgroundBoundMaterialShaderCandidate BeginBackgroundBoundMaterialShader(string programId,MaterialShaderPackage candidate,
        ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,RenderSceneFrame scene,string finiteValidationShaderPath)
    {
        Own();ArgumentException.ThrowIfNullOrWhiteSpace(programId);ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(paths);ArgumentNullException.ThrowIfNull(settings);ArgumentNullException.ThrowIfNull(effects);
        ArgumentNullException.ThrowIfNull(scene);ArgumentException.ThrowIfNullOrWhiteSpace(finiteValidationShaderPath);
        if(_backgroundColor is not null||_backgroundMaterial is not null||_backgroundBoundMaterial is not null)throw new RenderContractException("SHADER_DEV_PIPELINE_BUSY");
        if(_gpuFrames.Count!=0||_recordingGpuFrame is not null)throw new RenderContractException("SHADER_DEV_MATERIAL_GPU1_REQUIRED");
        if(IsDeferred||UsesForwardSurfaceData||_pipelineSettings is null||!_gpuPresentation)throw new RenderContractException("SHADER_DEV_MATERIAL_UNSUPPORTED");
        var library=_materialProgramLibrary??throw new RenderContractException("SHADER_DEV_MATERIAL_LIBRARY_REQUIRED");
        if(!ReferenceEquals(paths.MaterialPrograms,library)||paths.MaterialPackage?.Manifest.CacheKey!=_defaultMaterialPackage?.Manifest.CacheKey
            ||settings!=_pipelineSettings||!ReferenceEquals(effects,_pipelinePaths)||paths.PhysicalDeviceIndex!=_requestedPhysicalDeviceIndex
            ||SpirvAsset.Read(paths.UiVertex,0).Sha256!=_uiVertex.Sha256||SpirvAsset.Read(paths.UiFragment,4).Sha256!=_uiFragment.Sha256)
            throw new RenderContractException("SHADER_DEV_MATERIAL_INPUT_MISMATCH");
        var old=library.Package(programId);CompareDevelopmentMaterial(old,candidate,boundTexture:true);
        if(!_materialProgramPipelines.TryGetValue(programId,out var target)||!target.Bound||!ReferenceEquals(target.Package,old))
            throw new RenderContractException("SHADER_DEV_MATERIAL_PROGRAM_REQUIRED");
        if(effects.ColorPipeline?.Composition is not {} composition)throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
        ValidateCompositionFrame(effects.ColorPipeline,scene,composition.SceneId);var input=scene.ToForwardFrameInput();ForwardFrameValidation.Validate(input);
        var affected=_materials.Where(p=>ReferenceEquals(p.Value.Program,target)).ToArray();
        if(affected.Length==0||affected.Any(p=>p.Value.Blend!=ForwardMaterialBlend.Opaque||p.Value.Binding is null||p.Value.ProgramSet.Handle==0))
            throw new RenderContractException("SHADER_DEV_MATERIAL_BOUND_OPAQUE_REQUIRED");
        var frameMaterials=input.Scene.Materials.ToDictionary(m=>m.Id,StringComparer.Ordinal);
        if(affected.Any(p=>!frameMaterials.TryGetValue(p.Key,out var material)||MaterialNativeHash(material)!=p.Value.Hash))
            throw new RenderContractException("SHADER_DEV_MATERIAL_TARGET_CHANGED");
        var targets=affected.ToDictionary(p=>p.Key,p=>((object)p.Value,p.Value.Binding!.ContentSha256,p.Value.ProgramSet.Handle,
            RenderMaterialHashCache.BuildLegacy(frameMaterials[p.Key],p.Value.Binding,candidate.Manifest.CacheKey,
                _=>throw new RenderContractException("SHADER_DEV_MATERIAL_UNSUPPORTED"))),StringComparer.Ordinal);
        var programs=library.Programs.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);programs[programId]=candidate;
        var next=new MaterialProgramLibrary(programs,library.Defaults,library.DeclaredShadows,library.DeviceBudget);
        var snapshot=paths with{MaterialPrograms=next};string validator=Path.GetFullPath(finiteValidationShaderPath);
        var vertex=candidate.Asset("vertex");var fragment=candidate.Asset("hdr");var layout=target.Layout;
        var work=Task.Run(()=>
        {
            ForwardRenderer? proof=null;
            try
            {
                proof=CreatePipeline(snapshot,settings,effects,gpuPresentation:true);
                PipelineCandidateValidation.Validate(proof,effects,input,out _,out _);proof.ValidatePipelineFiniteOutputs(validator);
            }
            finally
            {
                if(proof is not null){proof.Dispose();var resources=proof.Resources();
                    if(resources.Live!=0||resources.AllocationBytes!=0||resources.Poisoned)throw new RenderContractException("SHADER_DEV_MATERIAL_PROOF_TEARDOWN");}
            }
            return Pipeline(vertex,fragment,_forwardPass,layout,false,false,true,background:true);
        });
        return _backgroundBoundMaterial=new(_deviceGeneration,programId,old.Manifest.CacheKey,library,next,candidate,effects,target,targets,work);
    }

    /// <summary>Commit the proved named shader after the frame fence and return the new immutable library for subsequent requests.</summary>
    public MaterialProgramLibrary FinishBackgroundBoundMaterialShader(BackgroundBoundMaterialShaderCandidate candidate)
    {
        Own();ArgumentNullException.ThrowIfNull(candidate);
        if(!ReferenceEquals(candidate,_backgroundBoundMaterial)||candidate.Generation!=_deviceGeneration)throw new RenderContractException("SHADER_DEV_PIPELINE_OWNER");
        if(!candidate.Work.IsCompleted)throw new RenderContractException("SHADER_DEV_PIPELINE_PENDING");
        _backgroundBoundMaterial=null;Pipeline staged=default;
        try
        {
            try{staged=candidate.Work.GetAwaiter().GetResult();}catch(BackgroundMaterialPipelineException error){CandidateCheck(error.Result,error.Operation);throw;}
            if(!ReferenceEquals(_materialProgramLibrary,candidate.PreviousLibrary)||!ReferenceEquals(_pipelinePaths,candidate.Effects)
                ||!_materialProgramPipelines.TryGetValue(candidate.ProgramId,out var target)||!ReferenceEquals(target,candidate.ProgramTarget)
                ||target.Package.Manifest.CacheKey!=candidate.PreviousKey)throw new RenderContractException("SHADER_DEV_SOURCE_CHANGED");
            CompareDevelopmentMaterial(target.Package,candidate.Package,boundTexture:true);
            var current=_materials.Where(p=>ReferenceEquals(p.Value.Program,target)).ToArray();
            if(current.Length!=candidate.Targets.Count||current.Any(p=>!candidate.Targets.TryGetValue(p.Key,out var expected)
                ||!ReferenceEquals(p.Value,expected.Identity)||p.Value.Blend!=ForwardMaterialBlend.Opaque
                ||p.Value.Binding?.ContentSha256!=expected.Binding||p.Value.ProgramSet.Handle!=expected.Descriptor))
                throw new RenderContractException("SHADER_DEV_MATERIAL_TARGET_CHANGED");
            Wait();var previous=target.Forward;target.Forward=staged;staged=default;target.Package=candidate.Package;_materialProgramLibrary=candidate.CandidateLibrary;
            foreach(var pair in candidate.Targets)_materials[pair.Key].Hash=pair.Value.NextNativeHash;
            _materialValidationProofs.Clear();_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;
            _lastFiniteValidation=null;_pipelineTensorReadbackObservation=null;
            if (!_materialProgramPipelines.Values.Any(other => other.Forward.Handle == previous.Handle)) FreePipeline(previous);
            return candidate.CandidateLibrary;
        }
        finally{if(staged.Handle!=0){if(_poisoned)_reloadPipelineQuarantine.Add(staged);else FreePipeline(staged);}}
    }

    public void DiscardBackgroundBoundMaterialShader(BackgroundBoundMaterialShaderCandidate candidate)
    {
        Own();if(!ReferenceEquals(candidate,_backgroundBoundMaterial))throw new RenderContractException("SHADER_DEV_PIPELINE_OWNER");
        if(!candidate.Work.IsCompleted)throw new RenderContractException("SHADER_DEV_PIPELINE_PENDING");DisposeBackgroundBoundMaterialPipeline();
    }
    private void DisposeBackgroundBoundMaterialPipeline()
    {
        if(_backgroundBoundMaterial is not {} candidate)return;
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        _backgroundBoundMaterial=null;try{var pipeline=candidate.Work.GetAwaiter().GetResult();if(pipeline.Handle!=0)FreePipeline(pipeline);}catch{}
    }
}
#endif
