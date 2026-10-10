using Engine.Rendering;
namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    public RenderCompositionDeclaration? InspectComposition(){Own();return _directionalShadowComposition??_pipelinePaths?.ColorPipeline?.Composition;}
    internal static void ValidateCompositionFrame(ColorPipelinePlan plan,RenderSceneFrame scene,string sceneId)
    {
        ArgumentNullException.ThrowIfNull(scene);var declaration=plan.Composition??throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
        if(declaration.SceneId!=sceneId||declaration.ViewId!=scene.CameraId)throw new RenderContractException("TARGET_SCENE_VIEW_BINDING: pass="+declaration.ForwardId+" scene="+sceneId+" view="+scene.CameraId);
    }
    /// <summary>Typed public Geometry/View binding. Legacy ForwardFrameInput operations remain the single-frame compatibility path.</summary>
    public PipelineFrameCapture CaptureComposition(RenderSceneFrame scene,string sceneId)
    {return ExecuteComposition(scene,sceneId,false);}
    public PipelineFrameCapture DrawComposition(RenderSceneFrame scene,string sceneId)
    {return ExecuteComposition(scene,sceneId,true);}
    private PipelineFrameCapture ExecuteComposition(RenderSceneFrame scene,string sceneId,bool gpuOnly)
    {
        Own();var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
        ValidateCompositionFrame(plan,scene,sceneId);
        if(_legacyCpuPreparation)return gpuOnly?DrawPipeline(scene.ToForwardFrameInput()):CapturePipeline(scene.ToForwardFrameInput());
        var prepared=scene.CopyForRendering(_cpuJobs is null?null:_cpuJobs.CopyFrames);
        var frame=ExecutePipelineCore(prepared.Input,false,gpuOnly,true,preparedFrame:prepared)!;
        if(gpuOnly&&IsDeferred&&(_colorHistories.Count>0||_usesMotion))
        {_pipelineRetainedInput=prepared.Input;_pipelineDevelopmentCapture=CopyPipelineCapture(frame);_pipelineDevelopmentNeedsDiagnostics=true;}
        return frame;
    }
}
