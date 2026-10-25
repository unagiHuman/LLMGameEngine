using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private RenderGBufferProducer? _deferredGeometry;
    private RenderGBufferLightingProducer? _deferredLighting;
    private RenderGBufferLightingProducer? _deferredGuides;
    private readonly Dictionary<string,RenderGBufferLightingProducer> _deferredOutputs=new(StringComparer.Ordinal);
    private readonly Dictionary<string,RenderDeferredLightingOutput> _deferredOutputDefinitions=new(StringComparer.Ordinal);
    private CompiledRenderGraph? _deferredCompletedGraph;
    private CompiledRenderGraph? _deferredGeometryGraph,_deferredLightingGraph,_deferredGuidesGraph;
    private CompiledRenderGraph[] _deferredOutputGraphs=[];
    private readonly bool _legacyDeferredSubmissions=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS")=="1";
    private readonly bool _legacyDeferredFrameSubmission=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION")=="1";
    private bool FusedDeferredFrame=>IsDeferred&&!_legacyDeferredSubmissions&&!_legacyDeferredFrameSubmission;
    private NativeBuffer? _deferredSourceUniform;
    private DescriptorPool _deferredSourceFramePool;
    private DescriptorSet _deferredSourceFrameSet;
    private long _deferredFramePendingSubmission;
    public string DeferredSubmissionMode{get{Own();return _legacyDeferredSubmissions?"serial-source":"batched-source";}}
    /// <summary>One completed owner Fence for Source and Post, or the retained comparison path. History resets and explicit diagnostics are separate submissions.</summary>
    public string DeferredFrameSubmissionMode{get{Own();return !IsDeferred?"forward":_legacyDeferredSubmissions?"serial-source":_legacyDeferredFrameSubmission?"source-post":"frame-batch";}}
    private bool IsDeferred => _pipelinePaths?.ColorPipeline?.Deferred is not null;
    private bool UsesDeferredScreenGuides => IsDeferred && _pipelinePaths!.ColorPipeline!.Passes.Any(p=>p.ReadsDepth||p.ReadsSurface||p.ReadsMotion||p.Samples.Values.Any(s=>s.IdentityProducer?.DepthResourceId=="depth"));
    private bool UsesForwardSurfaceData => _usesSurfaceData && !IsDeferred;
    private bool UsesSurfaceImage => UsesTransparentTemporal||_pipelinePaths?.ColorPipeline?.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresImage(p.Shader.Program))==true;
    private NativeImage PipelineDepth => IsDeferred ? GBuffer(_deferredGeometry!).Depth! : _depth;
    private NativeImage PipelineObjectIds => IsDeferred ? GBuffer(_deferredGeometry!).Ids! : _ids;
    private const string DeferredGuideBuffer = "deferred-guide-buffer";
    private long DeferredLogicalBytes(RenderDeferredPipelineDefinition definition,int width,int height)
    {
        try
        {
            // The declaration conservatively assigns a map to each lighting producer.
            // Only an exact Material owner that the native producer will borrow can
            // replace those maps. Outputs already exclude their shared source maps.
            long logical=definition.LogicalBytes(width,height,(int)DepthBytes,includeSurfaceGuides:_usesSurfaceData,includeGuideImage:UsesSurfaceImage);
            logical=checked(logical-DeferredBorrowedMaterialShadowBytes(definition.SceneId,definition.GeometryPrograms,definition.Binding));
            foreach(var layer in definition.Layers.Values)
                logical=checked(logical-DeferredBorrowedMaterialShadowBytes(definition.SceneId,layer.GeometryPrograms??definition.GeometryPrograms,layer.Binding));
            return checked(logical+_directionalShadows.Values.Sum(shadow=>Enumerable.Range(0,shadow.Maps.Length).Sum(index=>
                checked((long)ShadowMapSize(shadow.Definition,index)*ShadowMapSize(shadow.Definition,index)*DepthBytes+208))));
        }
        catch(OverflowException){throw new RenderContractException("DEFERRED_MEMORY_BUDGET");}
    }
    private long DeferredBorrowedMaterialShadowBytes(string sceneId,IReadOnlyDictionary<string,RenderGBufferPackage> programs,RenderGBufferLightingBinding binding)
    {
        // Match GBufferUsesMaterialShadows: the default package is not a named
        // Material program and does not authorize borrowing a Material shadow map.
        if(binding.Shadows.Count==0||!(programs.Values.Any(p=>MaterialShaderAuthoring.ShadowResources(p.Fragment).Length>0)||HasLateMaterialShadows))return 0;
        var shadow=binding.Shadows.Values.Single();
        if(!_directionalShadows.TryGetValue(shadow.Id,out var declared))return 0;
        if(shadow.SceneId!=sceneId||!declared.Definition.HasSameLayout(shadow)||declared.Definition.ContentSha256!=shadow.ContentSha256||declared.Maps.Length!=ShadowMapCount(shadow))
            throw new RenderContractException("GBUFFER_LIGHTING_MATERIAL_SHADOW_SHARED_REQUIRED");
        // Each lighting producer retains its own metadata, Cube and Light buffers.
        return Enumerable.Range(0,declared.Maps.Length).Sum(index=>checked((long)ShadowMapSize(shadow,index)*ShadowMapSize(shadow,index)*DepthBytes+208));
    }
    private void CreateDeferredPipeline(RenderDeferredPipelineDefinition definition)
    {
        var s=_pipelineSettings!;definition.ValidatePlan(_pipelinePaths!.ColorPipeline!);
        if(definition.Layers.Count>0&&!FusedDeferredFrame)throw new RenderContractException("DEFERRED_LAYER_FUSED_FRAME_REQUIRED");
        if(definition.Layers.Count>0&&!Capabilities.Supports(RenderDeferredLayerDefinition.Capability))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: deferred-layer/"+RenderDeferredLayerDefinition.Capability);
        if(_neuralModel is not null)throw new RenderContractException("DEFERRED_NEURAL_UNSUPPORTED");
        if(DeferredLogicalBytes(definition,s.RenderWidth,s.RenderHeight)>definition.MemoryBudget)
            throw new RenderContractException("DEFERRED_MEMORY_BUDGET");
        _deferredGeometry=CreateGBufferProducer(definition.Id,definition.SceneId,definition.ViewId,definition.DefaultGeometry,
            definition.GeometryPrograms,s.RenderWidth,s.RenderHeight,definition.MemoryBudget);
        _deferredLighting=CreateDeferredGBufferLightingProducer(definition.Id,_deferredGeometry,definition.Lighting,definition.Binding,definition.MemoryBudget);
        var lighting=GBufferLighting(_deferredLighting);
        // This is an alias of the producer's owned buffer; no GPU copy or second allocation.
        _pipelineBuffers.Add("extracted",lighting.Output!);
        if(_usesSurfaceData&&!UsesDirectDeferredGuide)
        {
            _deferredGuides=CreateDeferredGBufferLightingProducer(definition.GuidesProducerId,_deferredGeometry,
                definition.Guides!,RenderDeferredGuidesAuthoring.Definition(definition.Layout).Binding,definition.MemoryBudget);
            _pipelineBuffers.Add(DeferredGuideBuffer,GBufferLighting(_deferredGuides).Output!);
        }
        foreach(var pair in definition.Outputs.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            var output=pair.Value;
            // Extra outputs own their Cube/Light resources; this is only a buffer alias, never a GPU copy.
            var producer=CreateDeferredGBufferLightingProducer(output.ProducerId,_deferredGeometry,
                output.Package,output.Binding,definition.MemoryBudget,output.Id,_deferredLighting);
            _deferredOutputs.Add(output.Id,producer);_deferredOutputDefinitions.Add(output.Id,output);
            _pipelineBuffers.Add(output.ResourceId,GBufferLighting(producer).Output!);
        }
        CreateDeferredLayers(definition);
        long dedicated=checked(GBuffer(_deferredGeometry).LogicalBytes+lighting.LogicalBytes
            +(_deferredGuides is null?0:GBufferLighting(_deferredGuides).LogicalBytes)
            +_deferredOutputs.Values.Sum(p=>GBufferLighting(p).LogicalBytes)
            +_deferredLayers.Values.Sum(layer=>GBuffer(layer.Geometry).LogicalBytes+GBufferLighting(layer.Lighting).LogicalBytes)
            +_directionalShadows.Values.Sum(shadow=>Enumerable.Range(0,shadow.Maps.Length).Sum(index=>checked((long)ShadowMapSize(shadow.Definition,index)*ShadowMapSize(shadow.Definition,index)*DepthBytes+208)))
            +(_deferredLayers.Count>0?208:0)
            +(_usesSurfaceData&&UsesSurfaceImage&&!UsesDirectDeferredGuide?(long)s.RenderWidth*s.RenderHeight*16:0));
        if(dedicated>definition.MemoryBudget)throw new RenderContractException("DEFERRED_MEMORY_BUDGET");
        if(FusedDeferredFrame)CreateDeferredSourceFrame();
    }
    private void DrawDeferredGeometry(ForwardFrameInput input,PreparedFrameAssets? preparedAssets=null)
    {
        _deferredGpuStageTimings=[];_gpuProfileSubmission="deferred-geometry";
        var geometryTarget=GBuffer(_deferredGeometry!);
        CompiledRenderGraph geometryGraph,lightingGraph;
        CompiledRenderGraph? guides=null;
        CompiledRenderGraph[] outputGraphs=_deferredOutputs.Count==0?[]:new CompiledRenderGraph[_deferredOutputs.Count];
        int outputIndex=0;
        if(_legacyDeferredSubmissions)
        {
            _cpuFrameIsolations++;geometryGraph=DrawGBufferCore(geometryTarget,CopyInput(input),false).Graph;
            _gpuProfileSubmission="deferred-lighting";lightingGraph=DrawGBufferLightingCore(_deferredLighting!,null,false).Graph;
            if(_deferredGuides is not null){_gpuProfileSubmission="deferred-guides";guides=DrawGBufferLightingCore(_deferredGuides,null,false).Graph;}
            foreach(var pair in _deferredOutputs){_gpuProfileSubmission="deferred-output-"+pair.Key;outputGraphs[outputIndex++]=DrawGBufferLightingCore(pair.Value,null,false).Graph;}
        }
        else
        {
            // Finish uploads and host writes before recording. Geometry and shadows use
            // the same original instance order. Post may rewrite it only after this Fence.
            var owned=preparedAssets is null?CopyInput(input):input;if(preparedAssets is null)_cpuFrameIsolations++;ProfileMark("deferred-geometry-isolation");
            var geometry=PrepareGBufferDraw(geometryTarget,owned,preparedAssets);
            var lightingTarget=GBufferLighting(_deferredLighting!);
            var lighting=PrepareGBufferLighting(lightingTarget,geometry.Input,geometry.Uniform,preparedGeometry:preparedAssets is null?null:geometry);
            var guidesTarget=_deferredGuides is null?null:GBufferLighting(_deferredGuides);
            var guide=guidesTarget is null?null:PrepareGBufferLighting(guidesTarget,geometry.Input,geometry.Uniform,preparedGeometry:preparedAssets is null?null:geometry);
            (GBufferLightingTarget Target,PreparedGBufferLighting Prepared)[] outputs=_deferredOutputs.Count==0?[]:new (GBufferLightingTarget,PreparedGBufferLighting)[_deferredOutputs.Count];
            foreach(var producer in _deferredOutputs.Values)
            {
                var target=GBufferLighting(producer);var prepared=PrepareGBufferLighting(target,geometry.Input,geometry.Uniform,preparedGeometry:preparedAssets is null?null:geometry);
                outputs[outputIndex]=(target,prepared);outputGraphs[outputIndex++]=prepared.Graph;
            }
            _gpuProfileSubmission="deferred-source-batch";Begin();
            int draws=RecordGBufferDraw(geometryTarget,geometry);RecordGBufferLighting(lightingTarget,lighting);
            if(guide is not null)RecordGBufferLighting(guidesTarget!,guide);
            foreach(var output in outputs)RecordGBufferLighting(output.Target,output.Prepared);
            Submit();CompleteGBufferDraw(geometryTarget,geometry,draws);CompleteGBufferLighting(lightingTarget,lighting);
            if(guidesTarget is not null)CompleteGBufferLighting(guidesTarget,guide!);
            foreach(var output in outputs)CompleteGBufferLighting(output.Target,output.Prepared);
            geometryGraph=geometry.Graph;lightingGraph=lighting.Graph;guides=guide?.Graph;
        }
        if(_gpuProfileActive)
        {
            var timings=new List<DeferredGpuStageTiming>(geometryTarget.GpuTimings);
            timings.AddRange(GBufferLighting(_deferredLighting!).GpuTimings);
            if(_deferredGuides is not null)timings.AddRange(GBufferLighting(_deferredGuides).GpuTimings);
            foreach(var producer in _deferredOutputs.Values)timings.AddRange(GBufferLighting(producer).GpuTimings);
            if(!_legacyDeferredSubmissions)
            {
                // A common command buffer may overlap stages across different QueryPools.
                // Partition all source stages by successive bottom-of-pipe completions.
                ulong? previousEnd=null;
                for(int i=0;i<timings.Count;i++)
                {
                    var stamp=timings[i].Timestamp;
                    if(stamp.QueryResult==0&&stamp.StartTicks is {} start&&stamp.EndTicks is {} end&&stamp.ValidBits>0)
                    {
                        ulong mask=stamp.ValidBits==64?ulong.MaxValue:(1UL<<(int)stamp.ValidBits)-1;
                        timings[i]=timings[i] with{Milliseconds=((end-(previousEnd??start))&mask)*stamp.PeriodNanoseconds/1_000_000.0};
                        previousEnd=end;
                    }
                    else previousEnd=null;
                }
            }
            _deferredGpuStageTimings=timings.ToArray();
        }
        _gpuProfileSubmission="draw";
        bool outputsChanged=outputGraphs.Length!=_deferredOutputGraphs.Length;
        if(!outputsChanged)for(int i=0;i<outputGraphs.Length;i++)if(!ReferenceEquals(outputGraphs[i],_deferredOutputGraphs[i])){outputsChanged=true;break;}
        if(!ReferenceEquals(_deferredGeometryGraph,geometryGraph)||!ReferenceEquals(_deferredLightingGraph,lightingGraph)||!ReferenceEquals(_deferredGuidesGraph,guides)||outputsChanged)
        {
            if(outputGraphs.Length==0)_deferredCompletedGraph=guides is null?MergeDeferredGraph(geometryGraph,lightingGraph):MergeDeferredGraph(geometryGraph,lightingGraph,guides);
            else
            {
                var graphs=new List<CompiledRenderGraph>{geometryGraph,lightingGraph};if(guides is not null)graphs.Add(guides);graphs.AddRange(outputGraphs);
                _deferredCompletedGraph=MergeDeferredGraph(graphs.ToArray());
            }
            _deferredGeometryGraph=geometryGraph;_deferredLightingGraph=lightingGraph;_deferredGuidesGraph=guides;
            _deferredOutputGraphs=outputGraphs;
        }
    }
    private CompiledRenderGraph MergeDeferredGraph(params CompiledRenderGraph[] graphs)
    {
        string hdr="gbuffer-lighting-"+_deferredLighting!.Id+"-hdr";
        string root="gbuffer-"+_deferredGeometry!.Id;
        string? guideHdr=_deferredGuides is null?null:"gbuffer-lighting-"+_deferredGuides.Id+"-hdr";
        var outputAliases=_deferredOutputs.ToDictionary(p=>"gbuffer-lighting-"+p.Value.Id+"-hdr",p=>_deferredOutputDefinitions[p.Key].ResourceId,StringComparer.Ordinal);
        var layerAliases=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var layer in _deferredLayers.Values){layerAliases.Add("gbuffer-lighting-"+layer.Lighting.Id+"-hdr",layer.Definition.ColorResourceId);layerAliases.Add("gbuffer-"+layer.Geometry.Id+"-depth",layer.Definition.DepthResourceId);}
        var shadowAliases=new Dictionary<string,string>(StringComparer.Ordinal);
        if(_pipelinePaths?.ColorPipeline is {} shadowPlan&&shadowPlan.UsesGenericShadows)
        {
            var shadowOwner=GBufferLighting(_deferredLighting!);
            foreach(var shadow in GenericShadowDefinitions())
            {
                var binding=ColorSampleBinding.Shadow(shadow);
                // Descriptor binding already borrows these exact maps. Preserve its strict Scene/Id/hash
                // proof when naming the graph resource, including a Material-owned map shared by Lighting.
                _=GenericShadowImages(binding);
                var generic=GenericShadowResources(binding,shadowPlan);
                for(int index=0;index<generic.Length;index++)
                {
                    string actual=GBufferShadowResource(shadowOwner,index);
                    if(generic[index]!=actual)shadowAliases.Add(generic[index],actual);
                }
            }
        }
        string Alias(string id)=>id==hdr?"extracted":id==guideHdr?DeferredGuideBuffer:outputAliases.TryGetValue(id,out var output)?output:layerAliases.TryGetValue(id,out var layerResource)?layerResource:shadowAliases.TryGetValue(id,out var shadowResource)?shadowResource:UsesDeferredScreenGuides&&id==root+"-depth"?"depth":UsesDeferredScreenGuides&&id==root+"-objectId"?"objectId":UsesSurfaceImage&&id==DirectDeferredGuideResource?"surface-data":id;
        var resources=graphs.SelectMany(g=>g.Resources).Select(r=>r with{Id=Alias(r.Id)}).GroupBy(r=>r.Id,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
        var passes=graphs.SelectMany(g=>g.Passes).Select(p=>p with{Accesses=p.Accesses.Select(a=>a with{ResourceId=Alias(a.ResourceId)}).ToArray()}).ToArray();
        // Reused retained results have no current writer edge to move their preparation
        // ahead of raster. Preserve the actual fused pre-source execution order explicitly.
        if(HasPreSourceCompute)passes=passes.Where(p=>IsSourcePrepass(p.Id)).Concat(passes.Where(p=>!IsSourcePrepass(p.Id))).ToArray();
        string scope=_deferredGuides is null?"Deferred Geometry → authored Lighting → Post; two ordered submissions in batched-source mode (legacy source: three). Opt-in source-stage GPU profiling measures Geometry and Lighting (with separate Shadow when present); ordinary capture timestamps cover Post only.":"Deferred Geometry → authored Lighting → typed numeric Surface guides → Post; two ordered submissions in batched-source mode (legacy source: four). Opt-in source-stage GPU profiling measures Geometry, Lighting (with separate Shadow when present) and Guides; ordinary capture timestamps cover Post including guide image copy only.";
        if(_deferredOutputs.Count>0)scope="Deferred Geometry → authored Lighting / "+_deferredOutputs.Count+" declared HDR outputs"+(_deferredGuides is null?"":" / typed numeric Surface guides")+" → Post; two ordered submissions in batched-source mode (legacy: "+(3+(_deferredGuides is null?0:1)+_deferredOutputs.Count)+"). Each output owns Cube/Light/Shadow metadata, borrows declared main Shadow maps and shares the same completed G-buffer revision. Opt-in source-stage GPU profiling includes every output; ordinary capture timestamps cover Post only.";
        if(FusedDeferredFrame)scope="Deferred Geometry → authored Lighting / declared HDR outputs / guides → Post in one owner Submit/Fence. Explicit Material Shadows are produced before Surface raster and included in Geometry GPU time; an exact matching Lighting declaration borrows those maps without another draw/allocation. Source frame Uniform is isolated from Post options; instance order is shared exactly. Source-stage and Post QueryPools are read only after the common Fence. Optional shared copy belongs to the same submission; explicit History initialization and diagnostics remain separate.";
        try{return RenderGraphCompiler.Compile(new(resources,passes),PipelineGraphCapacity) with{Scope=scope};}
        catch(RenderContractException error) when(error.Code=="GRAPH_BOUNDS")
        {
            error.Data["resourceCount"]=resources.Length;error.Data["passCount"]=passes.Length;
            error.Data["resourceLimit"]=RenderGraphCompiler.ResourceLimit(PipelineGraphCapacity);
            error.Data["passLimit"]=RenderGraphCompiler.PassLimit(PipelineGraphCapacity);
            throw;
        }
    }
    private void RecordDeferredGuideCopy()
    {
        var buffer=_pipelineBuffers[DeferredGuideBuffer];var image=_surfaceData!;
        var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_renderWidth,_renderHeight,1)};
        _vk.CmdCopyBufferToImage(_command,buffer.Handle,image.Handle,ImageLayout.TransferDstOptimal,1,in copy);
    }
    private bool ApplyDeferredGuideBarrier(GraphBarrier barrier)
    {
        if(!IsDeferred || barrier.ResourceId is not ("depth" or "objectId")&&!_deferredLayerDepths.ContainsKey(barrier.ResourceId)&&!_deferredLayerIdentities.ContainsKey(barrier.ResourceId))return false;
        var image=barrier.ResourceId=="objectId"?PipelineObjectIds:_deferredLayerIdentities.ContainsKey(barrier.ResourceId)?PipelineIdentityResource(barrier.ResourceId):PipelineDepthResource(barrier.ResourceId);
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
    public float[] ReadDeferredShadow(int x,int y,int width,int height,int cascadeIndex=0)
    {Own();return ReadGBufferLightingShadow(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"),cascadeIndex,x,y,width,height);}
    public GBufferLightingInspection InspectDeferredGuides()
    {Own();return InspectGBufferLighting(_deferredGuides??throw new RenderContractException("DEFERRED_SURFACE_GUIDES_NOT_CONFIGURED"));}
    public GBufferPlaneCapture ReadDeferredGBuffer(string attachmentId,int x=0,int y=0,int width=0,int height=0)
    {Own();return ReadGBuffer(_deferredGeometry??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"),attachmentId,x,y,width,height);}
    public GBufferLightingCapture ReadDeferredLighting(int x=0,int y=0,int width=0,int height=0)
    {Own();return ReadGBufferLighting(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"),x,y,width,height);}
    public GBufferLightingCapture ReadDeferredGuides(int x=0,int y=0,int width=0,int height=0)
    {Own();return ReadGBufferLighting(_deferredGuides??throw new RenderContractException("DEFERRED_SURFACE_GUIDES_NOT_CONFIGURED"),x,y,width,height);}
    /// <summary>Inspect an authored extra HDR output by its declared ID; its producer ID identifies the actual GPU Pass.</summary>
    public GBufferLightingInspection InspectDeferredOutput(string id)
    {Own();return InspectGBufferLighting(DeferredOutput(id));}
    /// <summary>Inspect the main producer's maps borrowed by this output; sampling metadata remains output-owned.</summary>
    public DirectionalShadowObservation[] InspectDeferredOutputShadows(string id)
    {Own();return InspectGBufferLightingShadows(DeferredOutput(id));}
    public float[] ReadDeferredOutputShadow(string id,int cascadeIndex=0)
    {Own();return ReadGBufferLightingShadow(DeferredOutput(id),cascadeIndex);}
    /// <summary>Read a completed extra HDR output without advancing Geometry, Lighting, Post or History.</summary>
    public GBufferLightingCapture ReadDeferredOutput(string id,int x=0,int y=0,int width=0,int height=0)
    {Own();return ReadGBufferLighting(DeferredOutput(id),x,y,width,height);}
    private RenderGBufferLightingProducer DeferredOutput(string id)
    {
        if(_deferredGeometry is null)throw new RenderContractException("DEFERRED_NOT_CONFIGURED");
        RenderCompositionDeclaration.Id(id);
        return _deferredOutputs.TryGetValue(id,out var output)?output:throw new RenderContractException("DEFERRED_OUTPUT_ID: "+id);
    }
    /// <summary>Updates values of the accepted lighting program. Static Cube/Shadow changes require a candidate; accepted Shadow value updates use SetDirectionalShadowValues.</summary>
    public void SetDeferredLighting(RenderGBufferLightingDefinition values)
    {
        Own();ArgumentNullException.ThrowIfNull(values);var t=GBufferLighting(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED"));
        if(values.Program.IrSha256!=t.Package.Program.IrSha256||values.Layout.ContentSha256!=t.Package.Layout.ContentSha256)
            throw new RenderContractException("DEFERRED_PARAMETER_PROGRAM");
        var binding=CurrentLightingShadowBinding(t,values.Binding);ValidateGBufferLightingBinding(t.Source,t.Package,binding);
        if(binding.StaticContentSha256!=t.Binding.StaticContentSha256)
            throw new RenderContractException("GBUFFER_LIGHTING_RESOURCE_CANDIDATE_REQUIRED");
        Wait();WriteGBufferLightingValues(t,binding);t.ValuesPending=true;_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;
    }
}
