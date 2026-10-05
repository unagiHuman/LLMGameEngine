using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private RenderGBufferProducer? _deferredGeometry;
    private RenderGBufferLightingProducer? _deferredLighting;
    private RenderGBufferLightingProducer? _deferredGuides;
    private CompiledRenderGraph? _deferredCompletedGraph;
    private bool IsDeferred => _pipelinePaths?.ColorPipeline?.Deferred is not null;
    private bool UsesDeferredScreenGuides => IsDeferred && _pipelinePaths!.ColorPipeline!.Passes.Any(p=>p.ReadsDepth||p.ReadsSurface||p.ReadsMotion);
    private bool UsesForwardSurfaceData => _usesSurfaceData && !IsDeferred;
    private bool UsesSurfaceImage => _pipelinePaths?.ColorPipeline?.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresImage(p.Shader.Program))==true;
    private NativeImage PipelineDepth => IsDeferred ? GBuffer(_deferredGeometry!).Depth! : _depth;
    private NativeImage PipelineObjectIds => IsDeferred ? GBuffer(_deferredGeometry!).Ids! : _ids;
    private const string DeferredGuideBuffer = "deferred-guide-buffer";
    private void CreateDeferredPipeline(RenderDeferredPipelineDefinition definition)
    {
        var s=_pipelineSettings!;definition.ValidatePlan(_pipelinePaths!.ColorPipeline!);
        if(_neuralModel is not null)throw new RenderContractException("DEFERRED_NEURAL_UNSUPPORTED");
        if(definition.LogicalBytes(s.RenderWidth,s.RenderHeight,(int)DepthBytes,includeSurfaceGuides:_usesSurfaceData,includeGuideImage:UsesSurfaceImage)>definition.MemoryBudget)
            throw new RenderContractException("DEFERRED_MEMORY_BUDGET");
        _deferredGeometry=CreateGBufferProducer(definition.Id,definition.SceneId,definition.ViewId,definition.DefaultGeometry,
            definition.GeometryPrograms,s.RenderWidth,s.RenderHeight,definition.MemoryBudget);
        _deferredLighting=CreateGBufferLightingProducer(definition.Id,_deferredGeometry,definition.Lighting,definition.Binding,definition.MemoryBudget);
        var lighting=GBufferLighting(_deferredLighting);
        if(GBuffer(_deferredGeometry).LogicalBytes+lighting.LogicalBytes>definition.MemoryBudget)
            throw new RenderContractException("DEFERRED_MEMORY_BUDGET");
        // This is an alias of the producer's owned buffer; no GPU copy or second allocation.
        _pipelineBuffers.Add("extracted",lighting.Output!);
        if(_usesSurfaceData)
        {
            _deferredGuides=CreateGBufferLightingProducer(definition.GuidesProducerId,_deferredGeometry,
                definition.Guides!,RenderDeferredGuidesAuthoring.Definition(definition.Layout).Binding,definition.MemoryBudget);
            _pipelineBuffers.Add(DeferredGuideBuffer,GBufferLighting(_deferredGuides).Output!);
        }
    }
    private void DrawDeferredGeometry(ForwardFrameInput input)
    {
        _deferredGpuStageTimings=[];_gpuProfileSubmission="deferred-geometry";
        var geometryTarget=GBuffer(_deferredGeometry!);
        var geometry=DrawGBufferCore(geometryTarget,CopyInput(input));
        _gpuProfileSubmission="deferred-lighting";
        var lighting=DrawGBufferLighting(_deferredLighting!);
        var graphs=new List<CompiledRenderGraph>{geometry.Graph,lighting.Graph};
        if(_deferredGuides is not null)
        {
            _gpuProfileSubmission="deferred-guides";graphs.Add(DrawGBufferLighting(_deferredGuides).Graph);
        }
        if(_gpuProfileActive)
        {
            var timings=new List<DeferredGpuStageTiming>(geometryTarget.GpuTimings);
            timings.AddRange(GBufferLighting(_deferredLighting!).GpuTimings);
            if(_deferredGuides is not null)timings.AddRange(GBufferLighting(_deferredGuides).GpuTimings);
            _deferredGpuStageTimings=timings.ToArray();
        }
        _gpuProfileSubmission="draw";
        _deferredCompletedGraph=MergeDeferredGraph(graphs.ToArray());
    }
    private CompiledRenderGraph MergeDeferredGraph(params CompiledRenderGraph[] graphs)
    {
        string hdr="gbuffer-lighting-"+_deferredLighting!.Id+"-hdr";
        string root="gbuffer-"+_deferredGeometry!.Id;
        string? guideHdr=_deferredGuides is null?null:"gbuffer-lighting-"+_deferredGuides.Id+"-hdr";
        string Alias(string id)=>id==hdr?"extracted":id==guideHdr?DeferredGuideBuffer:UsesDeferredScreenGuides&&id==root+"-depth"?"depth":UsesDeferredScreenGuides&&id==root+"-objectId"?"objectId":id;
        var resources=graphs.SelectMany(g=>g.Resources).Select(r=>r with{Id=Alias(r.Id)}).GroupBy(r=>r.Id,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
        var passes=graphs.SelectMany(g=>g.Passes).Select(p=>p with{Accesses=p.Accesses.Select(a=>a with{ResourceId=Alias(a.ResourceId)}).ToArray()}).ToArray();
        return RenderGraphCompiler.Compile(new(resources,passes),PipelineGraphCapacity) with{Scope=_deferredGuides is null?"Deferred Geometry → authored Lighting → Post; three ordered submissions. Opt-in source-stage GPU profiling measures Geometry and Lighting (with separate Shadow when present); ordinary capture timestamps cover Post only.":"Deferred Geometry → authored Lighting → typed numeric Surface guides → Post; four ordered submissions. Opt-in source-stage GPU profiling measures Geometry, Lighting (with separate Shadow when present) and Guides; ordinary capture timestamps cover Post including guide image copy only."};
    }
    private void RecordDeferredGuideCopy()
    {
        var buffer=_pipelineBuffers[DeferredGuideBuffer];var image=_surfaceData!;
        var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_renderWidth,_renderHeight,1)};
        _vk.CmdCopyBufferToImage(_command,buffer.Handle,image.Handle,ImageLayout.TransferDstOptimal,1,in copy);
    }
    private bool ApplyDeferredGuideBarrier(GraphBarrier barrier)
    {
        if(!IsDeferred || barrier.ResourceId is not ("depth" or "objectId"))return false;
        var image=barrier.ResourceId=="depth"?PipelineDepth:PipelineObjectIds;
        var src=Stage(barrier.SourceStage);var dst=Stage(barrier.DestinationStage);
        var sa=Mask(barrier.SourceMask);var da=Mask(barrier.DestinationMask);
        Transition(image,Layout(barrier.OldLayout),Layout(barrier.NewLayout),src,dst,sa,da);
        _executedBarriers.Add(new(barrier,image.Handle.Handle,0,(uint)src,(uint)dst,(uint)sa,(uint)da,"vkCmdPipelineBarrier-image"));
        return true;
    }
    public GBufferProducerInspection InspectDeferredGeometry()
    {Own();return InspectGBuffer(_deferredGeometry??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"));}
    public GBufferLightingInspection InspectDeferredLighting()
    {Own();return InspectGBufferLighting(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"));}
    public DirectionalShadowObservation[] InspectDeferredShadows()
    {Own();return InspectGBufferLightingShadows(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"));}
    public float[] ReadDeferredShadow(int cascadeIndex=0)
    {Own();return ReadGBufferLightingShadow(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"),cascadeIndex);}
    public GBufferLightingInspection InspectDeferredGuides()
    {Own();return InspectGBufferLighting(_deferredGuides??throw new RenderContractException("DEFERRED_SURFACE_GUIDES_NOT_CONFIGURED"));}
    public GBufferPlaneCapture ReadDeferredGBuffer(string attachmentId,int x=0,int y=0,int width=0,int height=0)
    {Own();return ReadGBuffer(_deferredGeometry??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"),attachmentId,x,y,width,height);}
    public GBufferLightingCapture ReadDeferredLighting(int x=0,int y=0,int width=0,int height=0)
    {Own();return ReadGBufferLighting(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"),x,y,width,height);}
    public GBufferLightingCapture ReadDeferredGuides(int x=0,int y=0,int width=0,int height=0)
    {Own();return ReadGBufferLighting(_deferredGuides??throw new RenderContractException("DEFERRED_SURFACE_GUIDES_NOT_CONFIGURED"),x,y,width,height);}
    /// <summary>Updates values of the accepted lighting program. Static Cube/Shadow changes require a candidate; accepted Shadow value updates use SetDirectionalShadowValues.</summary>
    public void SetDeferredLighting(RenderGBufferLightingDefinition values)
    {
        Own();ArgumentNullException.ThrowIfNull(values);var t=GBufferLighting(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"));
        if(values.Program.IrSha256!=t.Package.Program.IrSha256||values.Layout.ContentSha256!=t.Package.Layout.ContentSha256)
            throw new RenderContractException("DEFERRED_PARAMETER_PROGRAM");
        var binding=CurrentLightingShadowBinding(t,values.Binding);ValidateGBufferLightingBinding(t.Source,t.Package,binding);
        if(binding.StaticContentSha256!=t.Binding.StaticContentSha256)
            throw new RenderContractException("GBUFFER_LIGHTING_RESOURCE_CANDIDATE_REQUIRED");
        Wait();WriteGBufferLightingValues(t,binding);_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;
    }
}
