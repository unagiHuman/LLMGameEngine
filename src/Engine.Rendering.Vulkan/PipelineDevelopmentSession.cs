using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record PipelineApplyResult(bool Applied,long Revision,string? Code,PipelineFrameCapture? Frame,ForwardNativeResources? CandidateTeardown,ForwardNativeResources? PreviousTeardown)
{
    public RenderingAuthoringDiagnostic[] AuthoringDiagnostics {get;init;}=[];
    public RenderGeometryFailureDiagnostic? GeometryFailure {get;init;}
}

/// <summary>One-owner transaction boundary for the opt-in pipeline, independent of simulation and legacy Console snapshots.</summary>
public sealed partial class PipelineDevelopmentSession:IDisposable
{
    private readonly int owner=Environment.CurrentManagedThreadId;
    private ForwardShaderPaths forward;
    private ForwardRenderer current;
    private RenderPipelineSettings settings;
    private RenderPipelineShaderPaths effects;
    private bool disposed;
    public long Revision { get; private set; }=1;
    public PipelineDevelopmentSession(ForwardShaderPaths forward,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,FsrcnnModel? model=null)
    {
        this.forward=OwnFixed(forward);this.settings=settings;this.effects=OwnFixed(effects);
        current=new(this.forward,settings,this.effects,model);
    }
    private static ForwardShaderPaths OwnFixed(ForwardShaderPaths paths)=>paths with{
        OwnedUiVertex=paths.OwnedUiVertex??SpirvAsset.Read(paths.UiVertex,0),OwnedUiFragment=paths.OwnedUiFragment??SpirvAsset.Read(paths.UiFragment,4)};
    private static RenderPipelineShaderPaths OwnFixed(RenderPipelineShaderPaths paths)=>paths with{
        OwnedEffects=paths.OwnedEffects??SpirvAsset.Read(paths.EffectsCompute,5),
        OwnedFsr1=paths.OwnedFsr1??(paths.PresentationUpscale==RenderSpatialUpscale.Fsr1?SpirvAsset.Read(paths.Fsr1Compute??Path.Combine(Path.GetDirectoryName(paths.EffectsCompute)!,"fsr1-upscale.comp.spv"),5):null),
        OwnedNis=paths.OwnedNis??(paths.PresentationUpscale==RenderSpatialUpscale.Nis?SpirvAsset.Read(paths.NisCompute??Path.Combine(Path.GetDirectoryName(paths.EffectsCompute)!,"nis-upscale.comp.spv"),5):null),
        OwnedGeometryValidation=paths.OwnedGeometryValidation??(paths.ColorPipeline?.UsesComputeGeometry==true
            ?SpirvAsset.Read(paths.GeometryValidationCompute??Path.Combine(Path.GetDirectoryName(paths.EffectsCompute)!,DevelopmentPipelinePackage.GeometryValidationName),5):null),
        OwnedTransientValidation=paths.OwnedTransientValidation??(paths.ColorPipeline?.Buffers.Any(b=>b.Lifetime==RenderResourceLifetime.FrameTransient)==true
            ?SpirvAsset.Read(paths.TransientValidationCompute??Path.Combine(Path.GetDirectoryName(paths.EffectsCompute)!,DevelopmentPipelinePackage.TransientValidationName),5):null),
        OwnedImagePacking=paths.OwnedImagePacking??(paths.ColorPipeline?.HasPackedImages==true
            ?SpirvAsset.Read(paths.ImagePackingCompute??Path.Combine(Path.GetDirectoryName(paths.EffectsCompute)!,DevelopmentPipelinePackage.ImagePackingName),5):null)};
    public PipelineFrameCapture Capture(ForwardFrameInput input){Own();return current.CapturePipeline(input);}
    public ForwardNativeResources Resources()=>current.Resources();
    public RenderRuntimeBudgetInspection InspectResourceBudget(){Own();return current.InspectResourceBudget();}
    public TransientBufferReuseObservation InspectTransientBufferReuse(){Own();return current.InspectTransientBufferReuse();}
    public RenderComputeReuseObservation[] InspectComputeReuse(){Own();return current.InspectComputeReuse();}
    public RenderGeometryValidationObservation[] InspectGeometryValidation(){Own();return current.InspectGeometryValidation();}
    public RenderGeometryFailureDiagnostic? InspectGeometryFailure(){Own();return current.InspectGeometryFailure();}
    public void ResetComputeReuse(string reason="explicit"){Own();current.ResetComputeReuse(reason);}
    public RenderDeviceCapabilities Capabilities=>current.Capabilities;
    public VulkanDeviceInfo DeviceInfo {get{Own();return current.DeviceInfo;}}
    public MaterialProgramObservation[] InspectMaterialPrograms(){Own();return current.InspectMaterialPrograms();}
    public RenderMaterialFieldObservation[] InspectMaterialFields(){Own();return current.InspectMaterialFields();}
    public DirectionalShadowObservation[] InspectDirectionalShadows(){Own();return current.InspectDirectionalShadows();}
    public float[] ReadDirectionalShadow(string id,int cascadeIndex=0){Own();return current.ReadDirectionalShadow(id,cascadeIndex);}
    public DirectionalShadowObservation[] InspectDeferredShadows(){Own();return current.InspectDeferredShadows();}
    public float[] ReadDeferredShadow(int cascadeIndex=0){Own();return current.ReadDeferredShadow(cascadeIndex);}
    public float[] ReadDeferredShadow(int x,int y,int width,int height,int cascadeIndex=0){Own();return current.ReadDeferredShadow(x,y,width,height,cascadeIndex);}
    public ForwardReadbackObservation? LastDirectionalShadowReadback(){Own();return current.LastDirectionalShadowReadback();}
    public ForwardReadbackObservation? LastReadbackObservation(){Own();return current.LastReadbackObservation();}
    public RenderCompositionDeclaration? Composition=>current.InspectComposition();
    public RenderPipelineSettings Settings { get { Own(); return settings; } }
    public MaterialShaderPackage? MaterialPackage { get { Own(); return forward.MaterialPackage; } }
    public MaterialProgramLibrary? MaterialPrograms { get { Own(); return current.ExportMaterialPrograms(); } }
    internal ForwardShaderPaths ActiveForward { get { Own(); return forward; } }
    internal RenderPipelineShaderPaths ActiveEffects { get { Own(); return effects; } }
    public ColorPipelinePlan ExportColorPipeline() { Own(); return current.ExportColorPipeline(); }
    public GBufferProducerInspection InspectDeferredGeometry(){Own();return current.InspectDeferredGeometry();}
    public GBufferLightingInspection InspectDeferredLighting(){Own();return current.InspectDeferredLighting();}
    public GBufferLightingInspection InspectDeferredOutput(string id){Own();return current.InspectDeferredOutput(id);}
    public RenderDeferredGuideInspection InspectDeferredGuideStorage(){Own();return current.InspectDeferredGuideStorage();}
    public DirectionalShadowObservation[] InspectDeferredOutputShadows(string id){Own();return current.InspectDeferredOutputShadows(id);}
    public float[] ReadDeferredOutputShadow(string id,int cascadeIndex=0){Own();return current.ReadDeferredOutputShadow(id,cascadeIndex);}
    public GBufferLightingInspection InspectDeferredGuides(){Own();return current.InspectDeferredGuides();}
    public GBufferPlaneCapture ReadDeferredGBuffer(string attachmentId,int x=0,int y=0,int width=0,int height=0)
    {Own();return current.ReadDeferredGBuffer(attachmentId,x,y,width,height);}
    public GBufferLightingCapture ReadDeferredLighting(int x=0,int y=0,int width=0,int height=0)
    {Own();return current.ReadDeferredLighting(x,y,width,height);}
    public long SetDeferredLighting(long expectedRevision,RenderGBufferLightingDefinition values)
    {Own();if(expectedRevision!=Revision)throw new RenderContractException("PIPELINE_REVISION_CONFLICT");current.SetDeferredLighting(values);return ++Revision;}
    /// <summary>Update existing Shadow values without Cook or native replacement. A successful operation increments Revision, including an identical-value no-op.</summary>
    public long SetDirectionalShadowValues(long expectedRevision,RenderDirectionalShadow values,RenderSceneFrame? frame=null)
    {
        Own();if(expectedRevision!=Revision)throw new RenderContractException("PIPELINE_REVISION_CONFLICT");ArgumentNullException.ThrowIfNull(values);
        if(frame is not null)ForwardRenderer.ValidateCompositionFrame(current.ExportColorPipeline(),frame,values.SceneId);
        current.SetDirectionalShadowValues(values,frame?.ToForwardFrameInput());return ++Revision;
    }
    public ColorHistoryState[] InspectColorHistory() { Own(); return current.InspectColorHistory(); }
    public RenderAppearanceResetObservation? InspectAppearanceReset() { Own(); return current.InspectAppearanceReset(); }
    public RenderMotionObservation? InspectRenderMotion(){Own();return current.InspectRenderMotion();}
    public void ResetTemporalHistory(string reason="explicit"){Own();current.ResetTemporalHistory(reason);}
    public void ResetViewHistory(string reason="camera-cut"){Own();current.ResetViewHistory(reason);}
    public float[] ReadColorHistory(string id) { Own(); return current.ReadColorHistory(id); }
    public PipelineFrameCapture Draw(ForwardFrameInput input) { Own(); return current.DrawPipeline(input); }
    public float[] ReadPipelineTensor(string resourceId) { Own(); return current.ReadPipelineTensor(resourceId); }
    public float[] ReadPipelineImage(string resourceId) { Own(); return current.ReadPipelineImage(resourceId); }
    public long SetParameters(long expectedRevision,string passId,RenderShaderDefinition values)
    {
        Own();if(expectedRevision!=Revision)throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
        current.SetShaderParameters(passId,values);Revision++;return Revision;
    }
    /// <summary>Replace the authored composition and its Material library. Null explicitly removes the previous library.</summary>
    public PipelineApplyResult TryApplyAuthoring(long expectedRevision,ColorPipelinePlan plan,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,
        RenderSceneFrame scene,string sceneId,MaterialProgramLibrary? materialPrograms=null)
    {
        Own();if(expectedRevision!=Revision)return new(false,Revision,"PIPELINE_REVISION_CONFLICT",null,null,null);
        if(effects.AuthoredPost is not null)return new(false,Revision,"COLOR_PLAN_POST_CONFLICT",null,null,null);
        try{ForwardRenderer.ValidateCompositionFrame(plan,scene,sceneId);}catch(RenderContractException e){return new(false,Revision,e.Code,null,null,null);}
        var next=forward with{MaterialPrograms=materialPrograms};
        return TryApplyCore(expectedRevision,next,settings,effects with{ColorPipeline=plan,AuthoredPost=null},scene.ToForwardFrameInput(),null);
    }
    /// <summary>Profile candidate uses the same owned Scene/Material frame. Failure keeps the old renderer and warm history; success starts cold.</summary>
    public PipelineApplyResult TryApplyComposition(long expectedRevision,ColorPipelinePlan plan,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,RenderSceneFrame scene,string sceneId)
    {
        Own();if(expectedRevision!=Revision)return new(false,Revision,"PIPELINE_REVISION_CONFLICT",null,null,null);
        if(effects.AuthoredPost is not null)return new(false,Revision,"COLOR_PLAN_POST_CONFLICT",null,null,null);
        try{ForwardRenderer.ValidateCompositionFrame(plan,scene,sceneId);}catch(RenderContractException e){return new(false,Revision,e.Code,null,null,null);}
        return TryApplyCore(expectedRevision,forward,settings,effects with{ColorPipeline=plan,AuthoredPost=null},scene.ToForwardFrameInput(),null);
    }
    public PipelineApplyResult TryApply(long expectedRevision,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,ForwardFrameInput input,FsrcnnModel? model=null)
        =>TryApplyCore(expectedRevision,forward,settings,effects,input,model);
    public PipelineApplyResult TryApplyMaterial(long expectedRevision,MaterialShaderPackage package,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,ForwardFrameInput input,FsrcnnModel? model=null)
    {
        ArgumentNullException.ThrowIfNull(package);return TryApplyCore(expectedRevision,forward with{MaterialPackage=package},settings,effects,input,model);
    }
    /// <summary>Validate the complete material library on the GPU before adopting its Forward vertex, fragment and shadow stages together.</summary>
    public PipelineApplyResult TryApplyPrograms(long expectedRevision,MaterialProgramLibrary library,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,ForwardFrameInput input,FsrcnnModel? model=null)
    {
        ArgumentNullException.ThrowIfNull(library);return TryApplyCore(expectedRevision,forward with{MaterialPrograms=library},settings,effects,input,model);
    }
    private PipelineApplyResult TryApplyCore(long expectedRevision,ForwardShaderPaths nextForward,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,ForwardFrameInput input,FsrcnnModel? model)
    {
        Own();if(expectedRevision!=Revision)return new(false,Revision,"PIPELINE_REVISION_CONFLICT",null,null,null);
        ForwardRenderer? candidate=null;
        PipelineFrameCapture frame;
        string? subject=null;string[] connection=[];
        try
        {
            nextForward=OwnFixed(nextForward);effects=OwnFixed(effects);
            candidate=new(nextForward,settings,effects,model);frame=PipelineCandidateValidation.Validate(candidate,effects,input,out subject,out connection);
        }
        catch(Exception error)when(error is RenderContractException or InvalidDataException or IOException or InvalidOperationException)
        {
            if(error is RenderContractException failed&&failed.Code.StartsWith("PIPELINE_NONFINITE_RESULT: resource=",StringComparison.Ordinal))
            {
                string resource=failed.Code["PIPELINE_NONFINITE_RESULT: resource=".Length..];
                if(effects.ColorPipeline?.Passes.FirstOrDefault(p=>p.Writes(resource)) is {} producer)
                {subject="pass:"+producer.Id;connection=[subject,"resource:"+resource];}
            }
            var geometryFailure=PipelineCandidateFailure.Snapshot(error);
            ForwardNativeResources? teardown=error.Data["RendererCandidateTeardown"] as ForwardNativeResources;if(candidate is not null){candidate.Dispose();teardown=candidate.Resources();}
            return new(false,Revision,error is RenderContractException contract?contract.Code:error.GetType().Name,null,teardown,null)
            {GeometryFailure=geometryFailure,AuthoringDiagnostics=[geometryFailure is not null
                ?geometryFailure.ToAuthoringDiagnostic(Revision,effects.ColorPipeline?.Composition?.Profile.Target)
                :RenderingAuthoringDiagnostics.FromException(error,subject,Revision,effects.ColorPipeline?.Composition?.Profile.Target,connection)]};
        }
        var old=current;current=candidate;forward=nextForward;this.settings=settings;this.effects=effects;Revision++;old.Dispose();
        return new(true,Revision,null,frame,null,old.Resources());
    }
    private void Own(){ObjectDisposedException.ThrowIf(disposed,this);if(owner!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");}
    public void Dispose(){if(disposed)return;Own();backgroundChange?.Dispose();current.Dispose();disposed=true;}
}
