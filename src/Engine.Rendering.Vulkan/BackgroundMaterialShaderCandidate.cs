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
    internal readonly Task<BackgroundMaterialPipelines> Work;
    internal readonly Dictionary<string,(ForwardMaterialBlend Blend,ulong Handle,object Identity)> TransparentTargets;
    internal BackgroundMaterialShaderCandidate(string generation,string previous,MaterialShaderPackage package,RenderPipelineShaderPaths effects,Task<BackgroundMaterialPipelines> work,Dictionary<string,(ForwardMaterialBlend Blend,ulong Handle,object Identity)> targets)
    { DeviceGeneration=generation;PreviousKey=previous;Package=package;Effects=effects;Work=work;TransparentTargets=targets; }
    public Task Ready=>Work;
    public double ProofMilliseconds { get; internal set; }
    public double PipelineMilliseconds { get; internal set; }
    /// <summary>True when the checked private renderer was reused rather than created for this candidate.</summary>
    public bool ResidentProofReused { get; internal set; }
    /// <summary>Live native resource count and allocation bytes retained by the development proof renderer.</summary>
    public long ResidentProofLive { get; internal set; }
    public long ResidentProofAllocationBytes { get; internal set; }
}
internal sealed record BackgroundMaterialPipelines(Pipeline Forward,Dictionary<string,Pipeline> Transparent);
internal sealed class BackgroundMaterialPipelineException(Result result,string operation):Exception(operation+": "+result)
{ internal Result Result=>result; internal string Operation=>operation; }

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>Return the current owner-thread declaration for a subsequent development Material candidate.</summary>
    public RenderPipelineShaderPaths DevelopmentActivePipelinePaths()
    {
        Own();
        return _pipelinePaths ?? throw new RenderContractException("SHADER_DEV_MATERIAL_UNSUPPORTED");
    }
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
    private static void CompareDevelopmentMaterial(MaterialShaderPackage old,MaterialShaderPackage candidate,bool boundTexture=false)
    {
        bool usesScene=MaterialSceneSampling.UsesScene(old.Fragment)||MaterialSceneSampling.UsesScene(candidate.Fragment);
        const string sceneReadDetail="Background fragment replacement keeps the renderer's scene copy resources. Use PipelineDevelopmentSession.TryApplyPrograms to validate and exchange the vertex, fragment and scene copy requirements together.";
        if((old.Vertex.HasGlslVertex||candidate.Vertex.HasGlslVertex)&&old.Vertex.IrSha256!=candidate.Vertex.IrSha256)
            throw new RenderContractException("SHADER_DEV_MATERIAL_CONTRACT_CHANGED",
                usesScene?sceneReadDetail:"Background fragment replacement keeps the existing Forward and shadow vertex stages. Use PipelineDevelopmentSession to validate and exchange the complete material.");
        var a=old.Manifest;var b=candidate.Manifest;
        if(a.BindingAbi!=b.BindingAbi||a.SchemaVersion!=b.SchemaVersion||a.MaskedShadowVersion!=b.MaskedShadowVersion||a.TextureSamplingVersion!=b.TextureSamplingVersion
            ||old.HasScreenData||candidate.HasScreenData||a.MaskedShadowVersion!=0
            ||old.Fragment.Capacity!=candidate.Fragment.Capacity||old.Fragment.InputBudgetBytes!=candidate.Fragment.InputBudgetBytes
            ||!old.Fragment.Parameters.SequenceEqual(candidate.Fragment.Parameters)||!old.Fragment.Resources.SequenceEqual(candidate.Fragment.Resources)
            ||old.Fragment.Stage!=candidate.Fragment.Stage||old.Fragment.OutputSemantic!=candidate.Fragment.OutputSemantic
            ||old.Vertex.IrSha256!=candidate.Vertex.IrSha256||a.Products.Length!=b.Products.Length)
            throw new RenderContractException("SHADER_DEV_MATERIAL_CONTRACT_CHANGED",usesScene?sceneReadDetail:null);
        for(int i=0;i<a.Products.Length;i++)
        {
            var x=a.Products[i];var y=b.Products[i];
            if(x.Name!=y.Name||x.Entry!=y.Entry||x.Stage!=y.Stage||x.ReflectionSha256!=y.ReflectionSha256
                ||x.Name is "vertex" or "shadow" && x.BinarySha256!=y.BinarySha256)
                throw new RenderContractException("SHADER_DEV_MATERIAL_CONTRACT_CHANGED",usesScene?sceneReadDetail:null);
        }
        if((boundTexture ? !MaterialShaderAuthoring.IsBound(old.Fragment)||!MaterialShaderAuthoring.IsBound(candidate.Fragment)
                ||old.Fragment.Resources.Any(r=>r.Kind!="texture2D")||candidate.Fragment.Resources.Any(r=>r.Kind!="texture2D")
                ||MaterialShaderAuthoring.IsStraightAlpha(old.Fragment)||MaterialShaderAuthoring.IsStraightAlpha(candidate.Fragment)
                ||MaterialShaderAuthoring.IsPremultiplied(old.Fragment)||MaterialShaderAuthoring.IsPremultiplied(candidate.Fragment)
                : old.Fragment.Resources.Length!=0||candidate.Fragment.Resources.Length!=0
                    ||MaterialShaderAuthoring.IsBound(old.Fragment)||MaterialShaderAuthoring.IsBound(candidate.Fragment))
            ||MaterialShaderAuthoring.IsTemporal(old.Fragment)||MaterialShaderAuthoring.IsTemporal(candidate.Fragment)
            ||MaterialShaderAuthoring.RequiresOpaqueDepth(old.Fragment)||MaterialShaderAuthoring.RequiresOpaqueDepth(candidate.Fragment)
            ||usesScene)
            throw new RenderContractException("SHADER_DEV_MATERIAL_UNSUPPORTED",usesScene?sceneReadDetail:null);
    }
    // Only reuse a proof for a bounded emission-only graph edit. All other edits retain
    // the original cold-renderer proof, including any native, divide, or unsafe surface change.
    private static bool BoundedEmissionOnlyChange(MaterialShaderPackage previous,MaterialShaderPackage candidate)
    {
        var a=previous.Fragment;var b=candidate.Fragment;var outputs=a.SurfaceOutputs;
        if(outputs is null||outputs!=b.SurfaceOutputs||a.OutputNodeId!=b.OutputNodeId||outputs.LightingRadiance is not null||outputs.Temporal is not null
            ||a.NativeFunctions.Length!=0||b.NativeFunctions.Length!=0||a.Resources.Length!=0||b.Resources.Length!=0)return false;
        var old=a.Nodes;var next=b.Nodes;if(old.Length!=next.Length)return false;
        var changed=new HashSet<int>();
        for(int i=0;i<old.Length;i++)
        {
            var x=old[i];var y=next[i];
            if(x.Id!=y.Id||x.Operation!=y.Operation||x.Type!=y.Type||x.Semantic!=y.Semantic||x.Name!=y.Name
                ||!x.Arguments.SequenceEqual(y.Arguments)||x.Values.Length!=y.Values.Length)return false;
            if(!x.Values.Select(BitConverter.SingleToInt32Bits).SequenceEqual(y.Values.Select(BitConverter.SingleToInt32Bits)))
            {
                if(x.Operation!="Constant"||x.Values.Any(v=>!float.IsFinite(v)||v<0||v>1)
                    ||y.Values.Any(v=>!float.IsFinite(v)||v<0||v>1))return false;
                changed.Add(x.Id);
            }
        }
        if(changed.Count==0)return false;
        var nodes=next.ToDictionary(n=>n.Id);
        bool Depends(int id)
        {
            var seen=new HashSet<int>();var pending=new Stack<int>();pending.Push(id);
            while(pending.TryPop(out int current))
            {
                if(!seen.Add(current))continue;if(changed.Contains(current))return true;
                foreach(int dependency in nodes[current].Arguments)pending.Push(dependency);
            }
            return false;
        }
        if(Depends(outputs.BaseColor)||Depends(outputs.Metallic)||Depends(outputs.Roughness)||Depends(outputs.Normal))return false;
        bool SafeEmission(int id)
        {
            var seen=new HashSet<int>();var pending=new Stack<int>();pending.Push(id);
            while(pending.TryPop(out int current))
            {
                if(!seen.Add(current))continue;var node=nodes[current];
                bool allowed=node.Operation switch
                {
                    "Constant"=>node.Values.All(v=>float.IsFinite(v)&&v>=0&&v<=1),
                    "Input"=>node.Name=="sampled",
                    "Uniform"=>node.Name=="factor",
                    "Multiply" or "Rgb" or "Scale"=>true,
                    _=>false
                };
                if(!allowed)return false;foreach(int dependency in node.Arguments)pending.Push(dependency);
            }
            return true;
        }
        return Depends(outputs.Emission)&&SafeEmission(outputs.Emission);
    }
    /// <summary>Validate an unbound Material in a private renderer and build its owner-device pipelines on a worker.</summary>
    public BackgroundMaterialShaderCandidate BeginBackgroundMaterialShader(MaterialShaderPackage candidate,ForwardShaderPaths paths,
        RenderPipelineSettings settings,RenderPipelineShaderPaths effects,RenderSceneFrame scene,string finiteValidationShaderPath,
        ColorPipelinePlan? combinedColor=null)
    {
        Own();ArgumentNullException.ThrowIfNull(candidate);ArgumentNullException.ThrowIfNull(paths);ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(effects);ArgumentNullException.ThrowIfNull(scene);ArgumentException.ThrowIfNullOrWhiteSpace(finiteValidationShaderPath);
        if(_backgroundMaterial is not null||_backgroundBoundMaterial is not null)throw new RenderContractException("SHADER_DEV_PIPELINE_BUSY");
        if(_gpuFrames.Count!=0||_recordingGpuFrame is not null)throw new RenderContractException("SHADER_DEV_MATERIAL_GPU1_REQUIRED");
        if(IsDeferred||UsesForwardSurfaceData||_materialProgramLibrary is not null||_pipelineSettings is null||!_gpuPresentation)
            throw new RenderContractException("SHADER_DEV_MATERIAL_UNSUPPORTED");
        var old=_defaultMaterialPackage??throw new RenderContractException("SHADER_DEV_MATERIAL_REQUIRED");
        if(paths.MaterialPackage?.Manifest.CacheKey!=old.Manifest.CacheKey||paths.MaterialPrograms is not null||settings!=_pipelineSettings
            ||!ReferenceEquals(effects,_pipelinePaths)||paths.PhysicalDeviceIndex!=_requestedPhysicalDeviceIndex
            ||SpirvAsset.Read(paths.UiVertex,0).Sha256!=_uiVertex.Sha256||SpirvAsset.Read(paths.UiFragment,4).Sha256!=_uiFragment.Sha256)
            throw new RenderContractException("SHADER_DEV_MATERIAL_INPUT_MISMATCH");
        CompareDevelopmentMaterial(old,candidate);
        if(combinedColor is not null && (effects.ColorPipeline is null || !ColorShaderReplacement.Compare(effects.ColorPipeline,combinedColor).Compatible))
            throw new RenderContractException("COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED");
        var proofEffects=combinedColor is null?effects:effects with{ColorPipeline=combinedColor};
        if(effects.ColorPipeline?.Composition is not {} composition)throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
        ValidateCompositionFrame(effects.ColorPipeline,scene,composition.SceneId);
        var input=scene.ToForwardFrameInput();ForwardFrameValidation.Validate(input);
        var pathSnapshot=paths with{MaterialPackage=candidate};
        string validator=Path.GetFullPath(finiteValidationShaderPath);
        var vertex=_vertex;var fragment=candidate.Asset("hdr");
        var plan=effects.ColorPipeline;
        bool residentEligible=combinedColor is null&&BoundedEmissionOnlyChange(old,candidate)&&input.Scene.Materials.All(m=>m.Blend==ForwardMaterialBlend.Opaque)&&plan is not null&&plan.ResourceProfile!=RenderResourceProfile.DeviceBudget
            &&plan.Histories.Count==0&&plan.Buffers.Count==0&&plan.Images.Count==0&&!plan.UsesComputeReuse
            &&!plan.UsesComputeGeometry&&!plan.UsesMaterialFields&&!_usesMotion
            &&plan.Passes.All(p=>p.Shader is null&&p.Kind is "bloom" or "tone" or "fxaa" or "copy")
            &&paths.OverlayShaders is null&&paths.DefaultFxaaCompute is null&&paths.InitialForwardFragmentPayload is null&&paths.PipelineCacheBudget is null
            &&effects.AuthoredPost is null&&effects.NeuralCompute is null&&effects.PresentationUpscale is null
            &&effects.Fsr1Compute is null&&effects.NisCompute is null&&effects.ImagePackingCompute is null
            &&effects.GeometryValidationCompute is null&&effects.TransientValidationCompute is null;
        var retiredProof=residentEligible?null:_developmentMaterialProof;
        if(!residentEligible)_developmentMaterialProof=null;
        var resident=residentEligible?(_developmentMaterialProof??=new DevelopmentMaterialProof()):null;
        var transparentTargets=_materials.Where(p=>p.Value.AdditivePipeline.Handle!=0).ToDictionary(p=>p.Key,
            p=>(p.Value.Blend,p.Value.AdditivePipeline.Handle,(object)p.Value),StringComparer.Ordinal);
        var transparentPass=UsesSortedAlphaLayer?_premultipliedLayerPass:UsesOpaqueDepthPhase?_transparentPass:_forwardPass;
        BackgroundMaterialShaderCandidate? ticket=null;
        var assigned=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var work=Task.Run(()=>
        {
            assigned.Task.GetAwaiter().GetResult();
            long proofStart=Stopwatch.GetTimestamp();
            retiredProof?.Dispose();
            if(resident is not null)
            {
                var observation=resident.Verify(pathSnapshot,settings,effects,scene,input,validator).GetAwaiter().GetResult();
                ticket!.ResidentProofReused=observation.Reused;ticket.ResidentProofLive=observation.Live;
                ticket.ResidentProofAllocationBytes=observation.AllocationBytes;
            }
            else
            {
                ForwardRenderer? proof=null;
                try
                {
                    proof=CreatePipeline(pathSnapshot,settings,proofEffects,gpuPresentation:true);
                    PipelineCandidateValidation.Validate(proof,proofEffects,input,out _,out _);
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
            }
            ticket!.ProofMilliseconds=Stopwatch.GetElapsedTime(proofStart).TotalMilliseconds;
            long pipelineStart=Stopwatch.GetTimestamp();
            Pipeline forward=default;var transparent=new Dictionary<string,Pipeline>(StringComparer.Ordinal);
            try
            {
                forward=Pipeline(vertex,fragment,_forwardPass,_pipelineLayout,false,false,true,background:true);
                foreach(var target in transparentTargets)
                    transparent.Add(target.Key,Pipeline(vertex,fragment,transparentPass,_pipelineLayout,false,false,true,materialBlend:target.Value.Blend,background:true));
                return new BackgroundMaterialPipelines(forward,transparent);
            }
            catch
            {
                FreePipeline(forward);foreach(var pipeline in transparent.Values)FreePipeline(pipeline);throw;
            }
            finally { ticket.PipelineMilliseconds=Stopwatch.GetElapsedTime(pipelineStart).TotalMilliseconds; }
        });
        ticket=_backgroundMaterial=new(_deviceGeneration,old.Manifest.CacheKey,candidate,effects,work,transparentTargets);
        assigned.SetResult();
        return ticket;
    }
    /// <summary>Commit a validated Material pipeline only after the previous frame fence completes.</summary>
    public void FinishBackgroundMaterialShader(BackgroundMaterialShaderCandidate candidate)
    {
        Own();ArgumentNullException.ThrowIfNull(candidate);
        if(!ReferenceEquals(candidate,_backgroundMaterial)||candidate.DeviceGeneration!=_deviceGeneration)throw new RenderContractException("SHADER_DEV_PIPELINE_OWNER");
        if(!candidate.Work.IsCompleted)throw new RenderContractException("SHADER_DEV_PIPELINE_PENDING");
        _backgroundMaterial=null;BackgroundMaterialPipelines? staged=null;
        try
        {
            try{staged=candidate.Work.GetAwaiter().GetResult();}
            catch(BackgroundMaterialPipelineException e){CandidateCheck(e.Result,e.Operation);throw;}
            var old=_defaultMaterialPackage??throw new RenderContractException("SHADER_DEV_MATERIAL_REQUIRED");
            if(old.Manifest.CacheKey!=candidate.PreviousKey||!ReferenceEquals(candidate.Effects,_pipelinePaths))throw new RenderContractException("SHADER_DEV_SOURCE_CHANGED");
            CompareDevelopmentMaterial(old,candidate.Package);
            var currentTargets=_materials.Where(p=>p.Value.AdditivePipeline.Handle!=0).ToArray();
            if(currentTargets.Length!=candidate.TransparentTargets.Count||currentTargets.Any(p=>!candidate.TransparentTargets.TryGetValue(p.Key,out var expected)
                ||!ReferenceEquals(p.Value,expected.Identity)||p.Value.Blend!=expected.Blend||p.Value.AdditivePipeline.Handle!=expected.Handle))throw new RenderContractException("SHADER_DEV_MATERIAL_TARGET_CHANGED");
            Wait();
            var asset=candidate.Package.Asset("hdr");
            CompiledRenderGraph? Graph(CompiledRenderGraph? graph)=>graph is null?null:graph with{Passes=graph.Passes.Select(p=>p.Id=="forward-pass"?p with{ShaderSha256=asset.Sha256}:p).ToArray()};
            var normal=Graph(_pipelineGraph);var diagnostic=Graph(_pipelineDiagnosticGraph);var gpu=Graph(_pipelineGpuGraph);
            var previous=_forwardPipeline;var previousTransparent=new List<Pipeline>();
            foreach(var pair in staged.Transparent){var target=_materials[pair.Key];previousTransparent.Add(target.AdditivePipeline);target.AdditivePipeline=pair.Value;}
            _forwardPipeline=staged.Forward;staged=null;_fragment=asset;_defaultMaterialPackage=candidate.Package;ShaderLayoutJson=candidate.Package.Reflection;
            _pipelineGraph=normal;_pipelineDiagnosticGraph=diagnostic;_pipelineGpuGraph=gpu;
            _pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;_lastFiniteValidation=null;_pipelineTensorReadbackObservation=null;
            FreePipeline(previous);
            foreach(var pipeline in previousTransparent)FreePipeline(pipeline);
        }
        finally { if(staged is not null)DisposeDevelopmentMaterialPipelines(staged); }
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
        try{DisposeDevelopmentMaterialPipelines(candidate.Work.GetAwaiter().GetResult());}catch{}
    }
    private void DisposeDevelopmentMaterialPipelines(BackgroundMaterialPipelines pipelines)
    {
        foreach(var pipeline in pipelines.Transparent.Values.Prepend(pipelines.Forward))
            if(pipeline.Handle!=0){if(_poisoned)_reloadPipelineQuarantine.Add(pipeline);else FreePipeline(pipeline);}
    }
}
#endif
