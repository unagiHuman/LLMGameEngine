using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record PipelineApplyResult(bool Applied,long Revision,string? Code,PipelineFrameCapture? Frame,ForwardNativeResources? CandidateTeardown,ForwardNativeResources? PreviousTeardown)
{ public RenderingAuthoringDiagnostic[] AuthoringDiagnostics {get;init;}=[]; }

/// <summary>One-owner transaction boundary for the opt-in pipeline, independent of simulation and legacy Console snapshots.</summary>
public sealed class PipelineDevelopmentSession:IDisposable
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
        OwnedTransientValidation=paths.OwnedTransientValidation??(paths.ColorPipeline?.Buffers.Any(b=>b.Lifetime==RenderResourceLifetime.FrameTransient)==true
            ?SpirvAsset.Read(paths.TransientValidationCompute??Path.Combine(Path.GetDirectoryName(paths.EffectsCompute)!,DevelopmentPipelinePackage.TransientValidationName),5):null),
        OwnedImagePacking=paths.OwnedImagePacking??(paths.ColorPipeline?.Images.Count>0
            ?SpirvAsset.Read(paths.ImagePackingCompute??Path.Combine(Path.GetDirectoryName(paths.EffectsCompute)!,DevelopmentPipelinePackage.ImagePackingName),5):null)};
    public PipelineFrameCapture Capture(ForwardFrameInput input){Own();return current.CapturePipeline(input);}
    public ForwardNativeResources Resources()=>current.Resources();
    public TransientBufferReuseObservation InspectTransientBufferReuse(){Own();return current.InspectTransientBufferReuse();}
    public RenderDeviceCapabilities Capabilities=>current.Capabilities;
    public VulkanDeviceInfo DeviceInfo {get{Own();return current.DeviceInfo;}}
    public MaterialProgramObservation[] InspectMaterialPrograms(){Own();return current.InspectMaterialPrograms();}
    public DirectionalShadowObservation[] InspectDirectionalShadows(){Own();return current.InspectDirectionalShadows();}
    public float[] ReadDirectionalShadow(string id,int cascadeIndex=0){Own();return current.ReadDirectionalShadow(id,cascadeIndex);}
    public DirectionalShadowObservation[] InspectDeferredShadows(){Own();return current.InspectDeferredShadows();}
    public float[] ReadDeferredShadow(int cascadeIndex=0){Own();return current.ReadDeferredShadow(cascadeIndex);}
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
    public RenderMotionObservation? InspectRenderMotion(){Own();return current.InspectRenderMotion();}
    public void ResetTemporalHistory(string reason="explicit"){Own();current.ResetTemporalHistory(reason);}
    public float[] ReadColorHistory(string id) { Own(); return current.ReadColorHistory(id); }
    public PipelineFrameCapture Draw(ForwardFrameInput input) { Own(); return current.DrawPipeline(input); }
    public float[] ReadPipelineTensor(string resourceId) { Own(); return current.ReadPipelineTensor(resourceId); }
    public float[] ReadPipelineImage(string resourceId) { Own(); return current.ReadPipelineImage(resourceId); }
    public long SetParameters(long expectedRevision,string passId,RenderShaderDefinition values)
    {
        Own();if(expectedRevision!=Revision)throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
        if(values.Kind is not(RenderShaderKind.Color or RenderShaderKind.Compute))throw new RenderContractException("AUTHORING_SHADER_KIND");
        var plan=current.ExportColorPipeline();var pass=plan.Inspect().SingleOrDefault(p=>p.Id==passId)??plan.Inspect().SingleOrDefault(p=>p.Id=="user-"+passId)
            ??throw new RenderContractException("COLOR_PLAN_PASS");
        var shader=plan.ShaderPackage(pass.Id);
        if(shader.Program.IrSha256!=values.Program.IrSha256||((pass.Kind=="compute")!=(values.Kind==RenderShaderKind.Compute)))throw new RenderContractException("AUTHORING_PARAMETER_PROGRAM");
        var nextSamples=values.Samples;
        var previousSamples=plan.Passes.Single(p=>p.Id==pass.Id).Samples;
        if(pass.Samples.Length!=nextSamples.Count||pass.Samples.Any(s=>!nextSamples.TryGetValue(s.Name,out var next)
            ||s.Kind!=next.Kind||s.Resource!=next.Resource||s.Semantic!=next.Semantic||(s.ContentSha256!=next.ContentSha256&&!current.SameAcceptedShadowSample(previousSamples[s.Name],next))
            ||s.Filter!=next.Filter||s.Address!=next.Address))throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        if(previousSamples.Any(p=>!ReferenceEquals(p.Value.Producer,nextSamples[p.Key].Producer)
            ||!ReferenceEquals(p.Value.BufferProducer,nextSamples[p.Key].BufferProducer)
            ||(!ReferenceEquals(p.Value.ShadowProducer,nextSamples[p.Key].ShadowProducer)&&!current.SameAcceptedShadowSample(p.Value,nextSamples[p.Key]))
            ||!ReferenceEquals(p.Value.ImageProducer,nextSamples[p.Key].ImageProducer)
            ||!ReferenceEquals(p.Value.DepthProducer,nextSamples[p.Key].DepthProducer)
            ||!ReferenceEquals(p.Value.NormalProducer,nextSamples[p.Key].NormalProducer)
            ||!ReferenceEquals(p.Value.RoughnessProducer,nextSamples[p.Key].RoughnessProducer)
            ||!ReferenceEquals(p.Value.MotionProducer,nextSamples[p.Key].MotionProducer)
            ||!ReferenceEquals(p.Value.HistoryHandle,nextSamples[p.Key].HistoryHandle)))throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        current.SetColorUniforms(pass.Id,values.Uniforms);Revision++;return Revision;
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
            candidate=new(nextForward,settings,effects,model);frame=candidate.CapturePipeline(input);
            if(!candidate.ReadPipelineTensor("extracted").All(float.IsFinite))
            {
                if(effects.ColorPipeline?.Deferred is {} deferred)
                {subject="pass:gbuffer-lighting-"+deferred.Id+"-compute";connection=[subject,"resource:extracted"];throw new RenderContractException("DEFERRED_LIGHTING_NONFINITE_RESULT");}
                throw new RenderContractException("MATERIAL_NONFINITE_RESULT");
            }
            if(effects.AuthoredPost is not null&&!candidate.ReadPipelineTensor("tone").All(float.IsFinite))throw new RenderContractException("POST_NONFINITE_RESULT");
            if(effects.ColorPipeline is {} plan)foreach(var pass in plan.Passes)
                if(!candidate.ReadPipelineCandidateOutput(pass).All(float.IsFinite))
                {subject="pass:"+pass.Id;connection=[subject,"resource:"+pass.Output];throw new RenderContractException("COLOR_PASS_NONFINITE_RESULT");}
        }
        catch(Exception error)when(error is RenderContractException or InvalidDataException or IOException or InvalidOperationException)
        {
            if(error is RenderContractException failed&&failed.Code.StartsWith("PIPELINE_NONFINITE_RESULT: resource=",StringComparison.Ordinal))
            {
                string resource=failed.Code["PIPELINE_NONFINITE_RESULT: resource=".Length..];
                if(effects.ColorPipeline?.Passes.FirstOrDefault(p=>p.Output==resource) is {} producer)
                {subject="pass:"+producer.Id;connection=[subject,"resource:"+resource];}
            }
            ForwardNativeResources? teardown=null;if(candidate is not null){candidate.Dispose();teardown=candidate.Resources();}
            return new(false,Revision,error is RenderContractException contract?contract.Code:error.GetType().Name,null,teardown,null)
            {AuthoringDiagnostics=[RenderingAuthoringDiagnostics.FromException(error,subject,Revision,effects.ColorPipeline?.Composition?.Profile.Target,connection)]};
        }
        var old=current;current=candidate;forward=nextForward;this.settings=settings;this.effects=effects;Revision++;old.Dispose();
        return new(true,Revision,null,frame,null,old.Resources());
    }
    private void Own(){ObjectDisposedException.ThrowIf(disposed,this);if(owner!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");}
    public void Dispose(){if(disposed)return;Own();current.Dispose();disposed=true;}
}
