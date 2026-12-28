using System.Diagnostics;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;
using Engine.Three.Addons;

namespace Engine.Rendering.Vulkan;

/// <summary>Spatial reconstruction for an explicitly scaled GPU presentation. No temporal samples are used.</summary>
public enum RenderSpatialUpscale { Bilinear, EdgeAware, Fsr1, Nis }
public sealed record RenderPipelineShaderPaths(string EffectsCompute,string? NeuralCompute=null)
{public PostShaderPackage? AuthoredPost{get;init;} public ColorPipelinePlan? ColorPipeline{get;init;} public string? ImagePackingCompute{get;init;} public string? TransientValidationCompute{get;init;} public string? GeometryValidationCompute{get;init;} public string? DevelopmentNonfiniteCompute{get;init;} public bool UpscaleBeforeDisplay{get;init;} public RenderSpatialUpscale? PresentationUpscale{get;init;} public float PresentationSharpness{get;init;}=0.5f; public string? Fsr1Compute{get;init;} public string? NisCompute{get;init;}
    /// <summary>With Fsr1: one 32-bit word per pixel between the passes, and sharpening, UI and the final pack in one pass.
    /// The full-size float planes "fsr-easu" and "scaled" are not made and cannot be read back. Needs fsr1-compact.comp.spv and the standard effects.</summary>
    public bool CompactUpscale{get;init;} public string? Fsr1CompactCompute{get;init;} internal SpirvAsset? OwnedFsr1{get;init;} internal SpirvAsset? OwnedNis{get;init;} internal SpirvAsset? OwnedGeometryValidation{get;init;} internal SpirvAsset? OwnedTransientValidation{get;init;} internal SpirvAsset? OwnedImagePacking{get;init;} internal SpirvAsset? OwnedEffects{get;init;}}

public sealed unsafe partial class ForwardRenderer
{
    private readonly RenderPipelineSettings? _pipelineSettings;
    private RenderPipelineShaderPaths? _pipelinePaths;
    private DescriptorSetLayout _effectDescriptorLayout;
    private DescriptorPool _effectPool;
    private PipelineLayout _effectLayout;
    private Pipeline _effectPipeline;
    private Pipeline _spatialPipeline;
    private string _spatialShaderHash="";
    private Pipeline _authoredPostPipeline;
    private readonly Dictionary<string,Pipeline> _colorPipelines=new(StringComparer.Ordinal);
    private readonly HashSet<string> _colorUniformIds=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Dictionary<string,float[]>> _colorUniformValues=new(StringComparer.Ordinal);
    private Pipeline _neuralPipeline;
    private string _effectShaderHash="",_neuralShaderHash="";
    private readonly FsrcnnModel? _neuralModel;
    private NativeBuffer? _neuralWeights;
    private string _neuralRgbSource="tone";
    private NativeImage? _pipelineOutput;
    private readonly bool _legacyOutputSharedCopy = Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_OUTPUT_SHARED_COPY") == "1";
    private NativeBuffer? _pipelineUi,_pipelineReadback,_pipelineTensorReadback;
    private ForwardReadbackObservation? _pipelineTensorReadbackObservation;
    private QueryPool _pipelineQueries;
    private uint _pipelineQueryCount;
    private readonly Dictionary<string,NativeBuffer> _pipelineBuffers=new(StringComparer.Ordinal);
    private readonly Dictionary<string,DescriptorSet> _effectSets=new(StringComparer.Ordinal);
    private readonly List<EffectStep> _effectSteps=[];
    private CompiledRenderGraph? _pipelineGraph,_pipelineDiagnosticGraph,_pipelineGpuGraph;
    private float[] _pipelineDepth=[],_pipelineShadow=[];
    private uint[] _pipelineIds=[];
    private int _pipelineDraws,_pipelineInstanceDraws;
    private bool _pipelineFrameAvailable;
    private PipelineFrameCapture? _pipelineDevelopmentCapture;
    private ForwardFrameInput? _pipelineRetainedInput;
    private bool _pipelineDevelopmentNeedsDiagnostics;
    private byte[] _pipelineUiBytes=new byte[512*32];
    private uint _pipelineUiCount;
    private readonly bool _legacyFrameMetadata=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_FRAME_METADATA")=="1";
    private readonly List<ForwardInstance> _pipelineInstances=[];
    private readonly HashSet<uint> _pipelineUsedIds=[];
    private sealed record PipelineInstanceSelection(ForwardScene Scene, float[] Displacement, bool HasBatch,
        bool HasInstanceValues, bool HasLodCrossfade, object Order, int[]? TransformSlots = null,
        System.Runtime.CompilerServices.ConditionalWeakTable<ShadowTarget, ShadowBatchRanges>? BatchCasters = null)
    {
        // CPU recording owns the current selection; only Order escapes to packing and draw plans.
        internal ForwardScene Scene { get; set; } = Scene;
        internal float[] Displacement { get; set; } = Displacement;
    }
    private PipelineInstanceSelection? _pipelineInstanceSelection;
    private double[] _pipelineCpuTimings=[];
    private sealed record EffectStep(string Id,string Input,string Output,uint Mode,FsrcnnLayer? Layer=null,ColorPassDefinition? Custom=null)
    {
        internal (int Width, int Height)? ResizedExtent;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct EffectParameters
    {
        public uint Width,Height,OutWidth,OutHeight,Mode,UiCount,Pad0,Pad1;
        public float Threshold,Intensity,Exposure,Contrast,Saturation,Pad2,Pad3,Pad4;
    }
    private string ColorUniformId(string passId)=>_immutableColorSamplerMetadata.Resolve(passId);
    private bool ScaledSpatial=>_pipelineSettings is {} s&&(s.RenderWidth!=s.OutputWidth||s.RenderHeight!=s.OutputHeight);
    private const string DisplayHdrBuffer = "display-upscaled-hdr";
    private const string DisplayHdrUpscalePass = "display-hdr-upscale-pass";
    private readonly HashSet<string> _displayExtentPasses = new(StringComparer.Ordinal);
    private bool UpscaleBeforeDisplay => ScaledSpatial && _pipelinePaths?.UpscaleBeforeDisplay == true;
    private bool UsesFsr1Upscale=>ScaledSpatial&&_pipelinePaths?.PresentationUpscale==RenderSpatialUpscale.Fsr1;
    private bool UsesNisUpscale=>ScaledSpatial&&_pipelinePaths?.PresentationUpscale==RenderSpatialUpscale.Nis;
    private void CreateRenderPipeline()
    {
        var s=_pipelineSettings!;
        ValidateMaterialFieldDeclarations();
        PrepareTransientReuseProduct();
        CreateMotionState();
        if (!_gpuPresentation || IsDeferred || _legacyOutputSharedCopy) EnsurePipelineOutput();
        _pipelineUi=Buffer((ulong)_pipelineUiBytes.Length,BufferUsageFlags.StorageBufferBit);
        if (!_gpuPresentation && !CompactDeferredAllocations) EnsurePipelineReadbackCapacity();
        string last="extracted";if(_pipelinePaths!.ColorPipeline?.Deferred is {} deferred){CreateDeferredPipeline(deferred);BindDirectDeferredGuide();CreatePremultipliedLayer();}else AddEffect("extract-pass","dummy",last,0);
        if(_pipelinePaths!.ColorPipeline is {} plan)
        {
            SelectBounceImages(plan);
            CreateColorHistories(plan);
            var textureBindings = CollectThreeTextureBindings(plan, _materialProgramLibrary);
            CreateDataTextures(plan, textureBindings);
            CreateThreeDataImages(textureBindings.Layouts);
            bool displayExtent = false;
            foreach(var pass in plan.Passes)
            {
                bool display = UpscaleBeforeDisplay && pass.Shader?.Program.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb;
                if (display)
                {
                    AddEffect(DisplayHdrUpscalePass, pass.Input, DisplayHdrBuffer, 4);
                    displayExtent = true;
                }
                if (displayExtent) _displayExtentPasses.Add(pass.Id);
                if(pass.Kind=="image"){CreateAuthoredImage(pass);continue;}
                AddEffect(pass.Id,display ? DisplayHdrBuffer : pass.Input,pass.Output,pass.Kind switch{"premultiplied-layer" or "sorted-alpha-layer"=>15u,"bloom"=>1u,"tone"=>2u,"fxaa"=>3u,"copy"=>7u,_=>6u},buffer:plan.Buffers.FirstOrDefault(b=>b.Resource==pass.Output),
                    allowCopyDestination: pass.Kind == "shader" && pass.Shader?.Program.ColorOutputEncoding == ColorOutputEncoding.SceneLinear,
                    authorOutput: pass.Shader is not null);
                _effectSteps[^1]=_effectSteps[^1] with{Custom=pass};
                if(pass.ComputePair is {} pair)foreach(string resource in pair.OtherResources())AllocateEffectBuffer(resource,6,4,plan.Buffers.Single(b=>b.Resource==resource));
                if(pass.Shader is not null)
                {
                    CreateColorUniform(pass);
                    RegisterSsrStages(pass);
                    // Native sampler metadata may share a canonical buffer. Accepted numeric
                    // values and replay preparation remain independent for every authored pass.
                    var uniformState=new RenderUniformPreparationState(pass.Shader.Program,
                        _colorUniformValues[pass.Id],ColorUniformId(pass.Id));
                    _uniformPreparation.Add(pass.Id,uniformState);
                    _colorUniformValues[pass.Id]=uniformState.AcceptedValues;_uniformPackedBuilds++;
                }
            }
            last=plan.OutputResource;
        }
        else
        {
            if(s.Bloom){AddEffect("bloom-pass",last,"bloom",1);last="bloom";}
            AddEffect("tone-color-pass",last,"tone",2);last="tone";
            if(s.Fxaa){AddEffect("fxaa-pass",last,"fxaa",3);last="fxaa";}
        }
        var effectShader=_pipelinePaths!.OwnedEffects??SpirvAsset.Read(_pipelinePaths.EffectsCompute,5);
        if (CanPackAtNativeSize(effectShader, last)) _nativeSizeOutputPackInput = last;
        var fusedOutputPack = _nativeSizeOutputPackInput is null ? SelectFusedOutputPack(effectShader.Sha256) : null;
        _neuralRgbSource=last;
        ConfigureComputeReuse();
        if(_neuralModel is null)
        {
            if(UsesFsr1Upscale){AddEffect("fsr-easu-pass",last,"fsr-easu",4,channels:UsesCompactUpscale?1:4);last="fsr-easu";}
            if (fusedOutputPack is not null) AllocateEffectBuffer("scaled",4,4,null);
            else if (_nativeSizeOutputPackInput is null && !UpscaleBeforeDisplay && !UsesCompactUpscale) AddEffect("scale-pass",last,"scaled",4);
        }
        else
        {
            _neuralRgbSource=last;float[] weights=_neuralModel.WeightData();_neuralWeights=Buffer((ulong)weights.Length*4,BufferUsageFlags.StorageBufferBit);Write(_neuralWeights,MemoryMarshal.AsBytes(weights.AsSpan()));
            AddEffect("neural-luma-pass",last,"neural-y",10,1);last="neural-y";
            foreach(var layer in _neuralModel.Layers){string next="neural-conv"+(layer.Index+1);AddEffect(next+"-pass",last,next,11,layer.OutputChannels,layer);last=next;}
            AddEffect("neural-merge-pass",last,"scaled",12);
        }
        // Mode 5 writes one packed RGBA8 uint per pixel, not a Float4 tensor.
        if (_nativeSizeOutputPackInput is not null && _effectSteps[^1].Custom is
            { Kind: "shader", AuxiliaryInput: null, Shader: { } displayShader } final && final.Output == last &&
            ColorShaderAuthoring.CanPackDisplay(displayShader.Program))
        {
            _displayPackPass = final.Id;
            AllocateEffectBuffer("packed", 5, 1, null);
        }
        else if (fusedOutputPack is not null)
            AddEffect(FusedOutputPackPass,last,"packed",5,channels:1);
        else
            AddEffect("ui-pack-pass",_nativeSizeOutputPackInput ?? (UpscaleBeforeDisplay || UsesCompactUpscale ? last : "scaled"),"packed",5,
                channels:CompactDeferredAllocations || _nativeSizeOutputPackInput is not null ||
                    effectShader.Sha256 == StandardEffectsSha256 ? 1 : 4);
        ConfigureFusedPostEffects(effectShader);
        ConfigureGeometryCompute();
        if(HasMaterialFields)ValidateMaterialFieldSubmission();
        ConfigureTransientBufferReuse();
        ConfigureSharedEffectBuffers();
        var bindings=stackalloc DescriptorSetLayoutBinding[5];bindings[0]=new(0,DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);for(uint i=1;i<5;i++)bindings[i]=new(i,DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);
        var layout=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=5,PBindings=bindings};Check(CreateBudgetDescriptorSetLayout(_device,in layout,null,out _effectDescriptorLayout),"CreateEffectDescriptorLayout");Created();
        var range=new PushConstantRange(ShaderStageFlags.ComputeBit,0,(uint)sizeof(EffectParameters));DescriptorSetLayout dsl=_effectDescriptorLayout;var pl=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&dsl,PushConstantRangeCount=1,PPushConstantRanges=&range};Check(CreateBudgetPipelineLayout(_device,in pl,null,out _effectLayout),"CreateEffectLayout");Created();
        uint sampledCount=(uint)_effectSteps.Sum(p=>(p.Custom?.Samples.Values.Count(s=>!RenderSurfaceSampling.IsStorageSample(s.Kind))??0)+(p.Custom?.Shader is {} shader&&RenderShadowSampling.RequiresCascades(shader.Program)?3:0)+(p.Custom?.Shader is {} identityShader?RenderIdentitySampling.DescriptorCount(identityShader.Program):0)),bufferCount=(uint)_effectSteps.Sum(p=>(p.Custom?.Samples.Values.Count(s=>RenderSurfaceSampling.IsStorageSample(s.Kind))??0)+(p.Custom?.ReadsMotion==true?1:0));
        bufferCount=checked(bufferCount+(uint)_effectSteps.Sum(step=>step.Custom?.ComputePair?.Extras.Length??0));
        uint samplers=(uint)_effectSteps.Sum(p=>p.Custom?.Shader is{} shader ? ColorSamplerCount(shader.Program) : 0);
        uint combinedSamplers = ColorCombinedSamplerCount(_effectSteps);
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[4];
        uint poolSizeCount = PopulateColorPoolSizes(sizes, checked((uint)_effectSteps.Count + sampledCount),
            checked((uint)_effectSteps.Count * 4 + bufferCount - combinedSamplers), samplers, combinedSamplers);
        var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=(uint)_effectSteps.Count,PoolSizeCount=poolSizeCount,PPoolSizes=sizes};Check(CreateBudgetDescriptorPool(_device,in pool,null,out _effectPool),"CreateEffectPool");Created();
        foreach(var step in _effectSteps.Where(s=>s.Mode is not(7 or 9 or 15)))
        {
            dsl=ColorDescriptorLayout(step);
            var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=_effectPool,DescriptorSetCount=1,PSetLayouts=&dsl};Check(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateEffectSet");Created();_effectSets.Add(step.Id,set);
            WriteEffectDescriptors(step,set);
        }
        if(_pipelinePaths!.ColorPipeline?.HasPackedImages == true){var pack=_pipelinePaths!.OwnedImagePacking??SpirvAsset.Read(_pipelinePaths.ImagePackingCompute??Path.Combine(Path.GetDirectoryName(_pipelinePaths.EffectsCompute)!,"resource-pack.comp.spv"),5);_imagePackingShaderHash=pack.Sha256;_imagePackingPipeline=ComputePipeline(pack,_effectLayout);}
        _effectShaderHash=effectShader.Sha256;
        // An older/custom effects binary does not implement the reconstruction selector. Never
        // silently run its bilinear path when the caller explicitly asks for this capability.
        if(_pipelinePaths.PresentationUpscale is not null&&!string.Equals(effectShader.Sha256,StandardEffectsSha256,StringComparison.OrdinalIgnoreCase))
            throw new RenderContractException("GPU_PRESENT_UPSCALE_SHADER_UNSUPPORTED", "use the matching engine effects shader");
        _effectPipeline=ComputePipeline(effectShader,_effectLayout);
        foreach (var fusion in _fusedPostEnds.Values)
            fusion.Pipeline = ComputePipeline(fusion.Shader, _effectLayout);
        if (fusedOutputPack is not null)
        {
            _fusedOutputPackPipeline=ComputePipeline(fusedOutputPack,_effectLayout);
            _fusedOutputPackHash=fusedOutputPack.Sha256;
        }
        if(UsesCompactUpscale)CreateCompactUpscale();
        else if(UsesFsr1Upscale||UsesNisUpscale)
        {
            bool fsr=UsesFsr1Upscale;var asset=(fsr?_pipelinePaths.OwnedFsr1:_pipelinePaths.OwnedNis)??SpirvAsset.Read((fsr?_pipelinePaths.Fsr1Compute:_pipelinePaths.NisCompute)??Path.Combine(Path.GetDirectoryName(_pipelinePaths.EffectsCompute)!,fsr?"fsr1-upscale.comp.spv":"nis-upscale.comp.spv"),5);
            _spatialShaderHash=asset.Sha256;string expected=fsr?"ff1097aa8ac522f2f8e362bbd8da9a6c814fb9486b0faaa6e5cee1d8e5c77a32":"f808b681160bde0f5a2f5305328c8b3ead6a6bc8515f855fbab59366263871be";
            if(!string.Equals(asset.Sha256,expected,StringComparison.OrdinalIgnoreCase))throw new RenderContractException("GPU_PRESENT_SPATIAL_SHADER_UNSUPPORTED", "use the matching fixed spatial shader");
            _spatialPipeline=ComputePipeline(asset,_effectLayout);
        }
        if(_pipelinePaths.AuthoredPost is not null)_authoredPostPipeline=ComputePipeline(_pipelinePaths.AuthoredPost.Asset(),_effectLayout);
        foreach (var step in _effectSteps.Where(p => p.Custom?.Shader is not null))
        {
            var shader = step.Custom!.Shader!.Asset();
            var stepLayout = _colorLayouts.GetValueOrDefault(step.Id, _effectLayout);
            if (step.Custom.Shader.UsesFragmentStage)
            {
                _colorPipelines.Add(step.Id, CreateFullscreenPipeline(step, shader, stepLayout));
                continue;
            }
            if (step.Id == "user-" + ThreeSampleFrame.PassId && step.Custom.Shader.Program.EntryPoint == ThreeSampleFrame.Entry)
                CreateSampleTargets(step);
#if SHADER_DEVELOPMENT_WORKER
            if (step.Custom.Kind == "shader" && BorrowDevelopmentColorPipeline(step.Id, shader, stepLayout) is { } borrowed)
            {
                _colorPipelines.Add(step.Id, borrowed);
                continue;
            }
#endif
            _colorPipelines.Add(step.Id, ComputePipeline(shader, stepLayout));
        }
        if(_neuralModel is not null){var neuralShader=SpirvAsset.Read(_pipelinePaths.NeuralCompute!,5);_neuralShaderHash=neuralShader.Sha256;_neuralPipeline=ComputePipeline(neuralShader,_effectLayout);}
        InitializeDevelopmentNonfinite();
        WritePipelineStatistics();
        _pipelineGraph=BuildPipelineGraph();_pipelineDiagnosticGraph=BuildPipelineGraph(!IsDeferred);_pipelineGpuGraph=BuildPipelineGraph(gpuOnly:true);
        if(!IsDeferred)
        {
            // Material-only public shadows are added after the base Color graph.
            // Augment those final native raster passes too, before graph barriers
            // and query slots become the executable frame plan.
            _pipelineGraph=AddGeometrySourceGraphInputs(AddMaterialProgramGraphInputs(_pipelineGraph));
            _pipelineDiagnosticGraph=AddGeometrySourceGraphInputs(AddMaterialProgramGraphInputs(_pipelineDiagnosticGraph));
            _pipelineGpuGraph=AddGeometrySourceGraphInputs(AddMaterialProgramGraphInputs(_pipelineGpuGraph));
            if(UsesOpaqueDepthPhase){const string scope=" Backend-owned opaque-color/color are ordered versions of one HDR attachment; explicit LOAD barriers preserve contents.";_pipelineGraph=_pipelineGraph with{Scope=_pipelineGraph.Scope+scope};_pipelineDiagnosticGraph=_pipelineDiagnosticGraph with{Scope=_pipelineDiagnosticGraph.Scope+scope};_pipelineGpuGraph=_pipelineGpuGraph with{Scope=_pipelineGpuGraph.Scope+scope};}
        }
        else
        {
            // Reject the complete graph budget before any candidate draw can advance History.
            var sourceGraphs=new List<CompiledRenderGraph>{GBufferGraph(GBuffer(_deferredGeometry!)),GBufferLightingGraph(GBufferLighting(_deferredLighting!))};
            if(_deferredGuides is not null)sourceGraphs.Add(GBufferLightingGraph(GBufferLighting(_deferredGuides)));
            foreach(var output in _deferredOutputs.Values)sourceGraphs.Add(GBufferLightingGraph(GBufferLighting(output)));
            foreach(var layer in _deferredLayers.Values){sourceGraphs.Add(GBufferGraph(GBuffer(layer.Geometry)));sourceGraphs.Add(GBufferLightingGraph(GBufferLighting(layer.Lighting)));}
            var sourceGraph=MergeDeferredGraph(sourceGraphs.Select(AddGeometrySourceGraphInputs).ToArray());
            _=MergeDeferredGraph(sourceGraph,_pipelineGraph);_=MergeDeferredGraph(sourceGraph,_pipelineGpuGraph);
        }
        if (_timestampBits > 0)
        {
            uint queryCount = checked((uint)(_pipelineDiagnosticGraph.Passes.Length + SceneReadExtraPasses) * 2);
            if (_gpuProfileEnabled && _dataTextures.Length != 0)
            {
                _dataTextureUploadQuery = queryCount;
                queryCount = checked(queryCount + 2);
            }
            var queryPool = new QueryPoolCreateInfo
            {
                SType = StructureType.QueryPoolCreateInfo,
                QueryType = QueryType.Timestamp,
                QueryCount = queryCount
            };
            Check(_vk.CreateQueryPool(_device, in queryPool, null, out _pipelineQueries), "CreatePipelineQueries");
            _pipelineQueryCount = queryCount;
            Created();
        }
    }
    private void AddEffect(string id,string input,string output,uint mode,int channels=4,FsrcnnLayer? layer=null,RenderStorageBufferDefinition? buffer=null,
        bool allowCopyDestination=false, bool authorOutput=false)
    {
        var s=_pipelineSettings!;if(!_pipelineBuffers.ContainsKey(input)){if(input!="dummy"||mode!=0 && !(mode==6&&buffer is not null))throw new RenderContractException("COLOR_PLAN_INPUT");var placeholder=Buffer(16,BufferUsageFlags.StorageBufferBit);_pipelineBuffers.Add(input,placeholder);Write(placeholder,new byte[16]);}
        AllocateEffectBuffer(output,mode,channels,buffer,_displayExtentPasses.Contains(id),allowCopyDestination,authorOutput);_effectSteps.Add(new(id,input,output,mode,layer));
    }
    private void AllocateEffectBuffer(string output,uint mode,int channels,RenderStorageBufferDefinition? buffer,bool displayExtent=false,
        bool allowCopyDestination=false, bool authorOutput=false)
    {
        var s=_pipelineSettings!;
        bool outputExtent=displayExtent || mode is 4 or 5 or 12;ulong bytes=outputExtent?(ulong)s.OutputWidth*(uint)s.OutputHeight*(uint)channels*4:(ulong)s.RenderWidth*(uint)s.RenderHeight*(uint)channels*4;
        var usage=BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit;
        if(mode==15||allowCopyDestination)usage|=BufferUsageFlags.TransferDstBit;
        if(buffer is not null){var extent=buffer.Extent.Resolve(s.RenderWidth,s.RenderHeight);bytes=mode==8?(ulong)extent.Width*(uint)extent.Height*(uint)channels*4:(ulong)buffer.Bytes(s.RenderWidth,s.RenderHeight);usage|=BufferUsageFlags.TransferDstBit;if((buffer.Usage&RenderBufferUsage.VertexRead)!=0)usage|=BufferUsageFlags.VertexBufferBit;ValidateEffectBufferDeviceLimits(extent,bytes);}
        bool transient=_transientValidationAsset is not null&&buffer?.Resource==output&&CanAliasTransientBuffer(buffer);
        var retained = buffer is { Extent.Width: > 0, Lifetime: RenderResourceLifetime.Retained }
            ? BorrowResizeBuffer(output, bytes) : null;
        // A Three post target can survive a skipped draw. Never lend its contents to
        // an unaccepted development candidate as disposable scratch.
        var kind = buffer?.DataTexture is not null ? RenderMemoryKind.AuthorTextures
            : buffer is not null || authorOutput ? RenderMemoryKind.AuthorTargets : RenderMemoryKind.EngineTargets;
        // Attachment-only quads never access the storage output in normal frames.
        if (_screenImages.Contains(output)) bytes = 16;
        _pipelineBuffers.Add(output, retained ?? (transient ? new NativeBuffer { Bytes = bytes } :
            Buffer(bytes, usage, BufferMemoryRole.GpuStorage, memoryKind: kind)));
    }
    private void ValidateEffectBufferDeviceLimits((int Width, int Height) extent, ulong bytes)
    {
        _vk.GetPhysicalDeviceProperties(_physical, out var properties);
        if (bytes > properties.Limits.MaxStorageBufferRange ||
            (extent.Width + 7) / 8 > properties.Limits.MaxComputeWorkGroupCount[0] ||
            (extent.Height + 7) / 8 > properties.Limits.MaxComputeWorkGroupCount[1])
            throw new RenderContractException("RENDER_BUFFER_DEVICE_LIMIT");
    }
    private Pipeline ComputePipeline(SpirvAsset asset,PipelineLayout layout)
    {
        ShaderModule module=Module(asset);try{byte* entry=stackalloc byte[]{109,97,105,110,0};var ci=new ComputePipelineCreateInfo{SType=StructureType.ComputePipelineCreateInfo,Flags=_pipelineStatsEnabled?PipelineCreateFlags.CreateCaptureStatisticsBitKhr:0,Layout=layout,BasePipelineIndex=-1,Stage=new(){SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.ComputeBit,Module=module,PName=entry}};long timing=InitializationStart();var result=CreateDriverCachedComputePipeline(in ci,out Pipeline pipeline);InitializationEnd("compute-pipeline",timing,asset.Sha256);Check(result,"CreateEffectPipeline");Created();return pipeline;}finally{_vk.DestroyShaderModule(_device,module,null);Destroyed();}
    }
    private CompiledRenderGraph BuildPipelineGraph(bool diagnostics=false,bool gpuOnly=false,bool readColor=false,bool readDepth=false,bool transmission=false,bool volume=false)
    {
        var resources=new List<GraphResource>{new("shadow","depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",false,null),new("color","color",MainHdrGraphFormat,false,null),new("depth","depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",false,null),new("objectId","color","R32_UINT",false,null),new("output","color","RGBA8_UNORM",false,null),new("pipeline-readback","buffer","packed",false,null)};
        if (UsesForwardPostShadows)
            resources.Add(new(LocalShadowResource, "depth", _depthFormat == Format.D32Sfloat ? "D32_SFLOAT" : "D16_UNORM", false, null));
        if(IsDeferred)resources.RemoveAll(r=>r.Id is "shadow" or "color" or "depth" or "objectId");
        if(UsesDeferredScreenGuides)
        {
            resources.Add(new("depth","depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",true,null){InitialAccess="compute-sampled-read"});
            resources.Add(new("objectId","color","R32_UINT",true,null){InitialAccess="compute-sampled-read"});
        }
        AddPremultipliedLayerGraphResources(resources);
        foreach(var depth in _deferredLayerDepths)resources.Add(new(depth.Key,"depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",true,null){InitialAccess="compute-sampled-read"});
        foreach(var identity in _pipelinePaths?.ColorPipeline?.Passes.SelectMany(p=>p.Samples.Values).Select(s=>s.IdentityProducer).OfType<RenderIdentity>().DistinctBy(i=>i.ObjectIdResourceId)??[])
            if(!resources.Any(r=>r.Id==identity.ObjectIdResourceId))resources.Add(new(identity.ObjectIdResourceId,"color","R32_UINT",true,null){InitialAccess="compute-sampled-read"});
        if(diagnostics)resources.Add(new("diagnostic-readback","buffer","packed",false,null));
        if(UsesSurfaceImage)resources.Add(new("surface-data","color","RGBA32_SFLOAT",UsesDirectDeferredGuide,null){InitialAccess=UsesDirectDeferredGuide?"compute-sampled-read":"undefined"});
        resources.Add(new("ui","buffer","float32",true,null){InitialAccess="host-write"});
        if(_neuralModel is not null)resources.Add(new("model-weights","buffer","float32",true,null){InitialAccess="host-write"});
        foreach(var image in _colorSampleImages)resources.Add(new(image.Key,"color",image.Value.Format==Format.R32G32B32A32Sfloat?"RGBA32_SFLOAT":image.Value.Format==Format.R8G8B8A8Srgb?"RGBA8_SRGB":"RGBA8_UNORM",true,null){InitialAccess="compute-sampled-read"});
        foreach(var image in _authoredImages){var definition=_pipelinePaths!.ColorPipeline!.Images.Single(i=>i.Resource==image.Key);resources.Add(new(image.Key,"color",ImageFormatName(definition.Format),false,null));}
        foreach(var image in _pipelinePaths?.ColorPipeline?.Passes.SelectMany(p=>p.Samples.Values).Select(s=>s.ImageProducer).OfType<RenderImage>().Where(i=>i.DeferredAttachment is not null).DistinctBy(i=>i.ResourceId)??[])
            resources.Add(new(image.ResourceId,"color",image.StorageFormat,true,null){InitialAccess="compute-sampled-read"});
        foreach(var item in _pipelineBuffers.Where(pair=>pair.Key!="dummy"))resources.Add(_dataTexturesByResource.ContainsKey(item.Key)
            ?new GraphResource(item.Key,"buffer","float32",true,null){InitialAccess="transfer-write"}
            :new(item.Key,"buffer",item.Key=="packed"?"uint32":"float32",_colorUniformIds.Contains(item.Key)||_historyBufferIds.Contains(item.Key),null){InitialAccess=_colorUniformIds.Contains(item.Key)?"host-write":_colorHistories.Values.Any(h=>h.Resource==item.Key)?"transfer-write":_historyBufferIds.Contains(item.Key)?"compute-read":"undefined"});
        foreach (var (id, texture) in _dataTexturesByResource)
            if (texture.Destination is null)
                resources.Add(new(id, "buffer", "float32", true, null) { InitialAccess = "transfer-write" });
        if(IsDeferred){int index=resources.FindIndex(r=>r.Id=="extracted");resources[index]=resources[index] with{Imported=true,InitialAccess="compute-read"};}
        foreach(var output in _deferredOutputDefinitions.Values){int index=resources.FindIndex(r=>r.Id==output.ResourceId);resources[index]=resources[index] with{Imported=true,InitialAccess="compute-read"};}
        foreach(var layer in _deferredLayers.Values){int index=resources.FindIndex(r=>r.Id==layer.Definition.ColorResourceId);resources[index]=resources[index] with{Imported=true,InitialAccess="compute-read"};}
        if(_deferredGuides is not null){int index=resources.FindIndex(r=>r.Id==DeferredGuideBuffer);resources[index]=resources[index] with{Imported=true,InitialAccess="compute-write"};}
        var passes=new List<GraphPass>{new("shadow-pass","Directional shadow",[new("shadow","depth-write")],[],"ForwardRenderer.RecordShadow",_shadow.Sha256),new("forward-pass","Linear HDR opaque GGX",[new("shadow","sampled-read"),new("color","color-write"),new("depth","depth-write"),new("objectId","color-write")],["shadow-pass"],"ForwardRenderer.RecordForward",_fragment.Sha256)};
        if(IsDeferred)passes.Clear();if(_pipelinePaths!.ColorPipeline?.UsesGenericShadows==true)AddGenericShadowGraph(resources,passes);
        if(UsesForwardSurfaceData){int forward=passes.FindIndex(p=>p.Id=="forward-pass");passes[forward]=passes[forward] with{Accesses=passes[forward].Accesses.Append(new GraphAccess("surface-data","color-write")).ToArray()};}
        if (_rasterOutputs.Length != 0)
        {
            int forward = passes.FindIndex(pass => pass.Id == "forward-pass");
            passes[forward] = passes[forward] with
            {
                Accesses = [..passes[forward].Accesses, .._rasterOutputs.Select(output => new GraphAccess(output.Resource, "color-write"))]
            };
        }
        if(_deferredGuides is not null&&UsesSurfaceImage)passes.Add(new("deferred-guide-copy","GPU numeric Surface guide buffer to sampled image",[new(DeferredGuideBuffer,"transfer-read"),new("surface-data","transfer-write")],[],"ForwardRenderer.RecordDeferredGuideCopy",_pipelinePaths!.ColorPipeline!.Deferred!.Guides!.Manifest.CacheKey));
        foreach(var step in _effectSteps)
        {
            if (FusedPostGraphPass(step) is { } fusedPost)
            {
                passes.Add(fusedPost);
                continue;
            }
            if (step.Id == FusedOutputPackPass)
            {
                // The public composition refers to both lowering stages. The first
                // stage transitions the source; only the second dispatches a kernel.
                passes.AddRange(FusedOutputPackGraphPasses(step, _fusedOutputPackHash));
                continue;
            }
            GraphAccess[] accesses=step.Mode==0?[new("color","compute-sampled-read"),new(step.Output,"compute-write")]:step.Mode==5?[new(step.Input,"compute-read"),new("ui","compute-read"),new(step.Output,"compute-write")]:step.Mode==12?[new(step.Input,"compute-read"),new(_neuralRgbSource,"compute-read"),new("model-weights","compute-read"),new(step.Output,"compute-write")]:step.Mode>=10?[new(step.Input,"compute-read"),new("model-weights","compute-read"),new(step.Output,"compute-write")]:[new(step.Input,"compute-read"),new(step.Output,"compute-write")];
            if(step.Mode==15)accesses=PremultipliedLayerAccesses(step);
            else if(step.Mode==9)accesses=[new(step.Input,"transfer-read"),new(step.Output,"transfer-write")];
            else if(step.Mode==7)accesses=[new(step.Input,"transfer-read"),new(step.Output,"transfer-write")];
            else if(step.Custom?.Kind=="compute")accesses=step.Custom.OutputResources.Select(id=>new GraphAccess(id,"compute-write")).ToArray();
            if(step.Custom?.Shader is not null)
            {
                var list=accesses.ToList();
                if(step.Custom.AuxiliaryInput is {} second&&second!=step.Input)list.Add(new(second,"compute-read"));
                if(step.Custom.ReadsDepth)list.Add(new("depth","compute-sampled-read"));
                if(step.Custom.ReadsMotion)list.Add(new(RenderMotionSampling.TableResourceId,"compute-read"));
                list.Add(new(ColorUniformId(step.Id),"compute-read"));accesses=list.ToArray();
                foreach(var binding in step.Custom.Samples.Values)
                    if(binding.IdentityProducer is {} pair){foreach(var resource in new[]{pair.DepthResourceId,pair.ObjectIdResourceId})if(!list.Any(a=>a.ResourceId==resource))list.Add(new(resource,"compute-sampled-read"));}else if(binding.ShadowProducer is not null){foreach(var resource in GenericShadowResources(binding,_pipelinePaths!.ColorPipeline!))if(!list.Any(a=>a.ResourceId==resource))list.Add(new(resource,"compute-sampled-read"));}else { string resource = EffectiveColorSample(step, binding); if (!list.Any(a=>a.ResourceId==resource)) list.Add(new(resource,RenderSurfaceSampling.IsStorageSample(binding.Kind)?"compute-read":"compute-sampled-read")); }
                accesses=list.ToArray();
            }
            if (step.Id == _displayPackPass)
                accesses = [..accesses, new("ui", "compute-read"), new("packed", "compute-write")];
            bool authored=step.Mode==2&&_pipelinePaths!.AuthoredPost is not null;
            passes.Add(new(step.Id,step.Id,accesses,[],step.Mode==15?"ForwardRenderer.RecordPremultipliedLayer":step.Mode==9?"ColorPipelineBuilder.Image":step.Mode==8?"ColorPipelineBuilder.Image.Pack":step.Mode==7?"ColorPipelineBuilder.Copy":step.Custom?.ComputePair is not null?"ColorPipelineBuilder.ComputePair":step.Custom?.Kind=="compute"?"ColorPipelineBuilder.Compute":step.Custom?.Shader is not null?"ColorPipelineBuilder.Shader":step.Mode>=10?"ForwardRenderer.DispatchNeural":authored?"ForwardRenderer.DispatchAuthoredPost":"ForwardRenderer.DispatchEffect",step.Custom?.Shader?.Manifest.BinarySha256??(step.Mode is 7 or 9 or 15?"":step.Mode==8?_imagePackingShaderHash:step.Mode>=10?_neuralShaderHash:step.Mode==4&&(UsesFsr1Upscale||UsesNisUpscale)||IsCompactPack(step)?_spatialShaderHash:authored?_pipelinePaths!.AuthoredPost!.Manifest.BinarySha256:_effectShaderHash)));
        }
        string lastEffect = _effectSteps[^1].Id == FusedOutputPackPass ? "ui-pack-pass" : _effectSteps[^1].Id;
        foreach(var h in _colorHistories.Values)passes.Add(new("history-store-"+h.Id,"Previous completed frame cache",[new(h.Source,"transfer-read"),new(h.NextResource,"transfer-write")],[lastEffect],"ColorPipelineBuilder.StoreHistory",""));
        passes.Add(new("output-copy-pass","Packed GPU buffer to final texture",[new("packed","transfer-read"),new("output","transfer-write")],[],"ForwardRenderer.CopyPipelineOutput",""));passes.Add(new("readback-pass","Final RGBA8 only",[new("output","transfer-read"),new("pipeline-readback","transfer-write")],[],"ForwardRenderer.CopyPipelineReadback",""));if(diagnostics)passes.Add(new("diagnostic-copy-pass","Same-frame native depth/IDs/shadow",[new("depth","transfer-read"),new("objectId","transfer-read"),new("shadow","transfer-read"),new("diagnostic-readback","transfer-write")],["readback-pass"],"ForwardRenderer.CopyPipelineDiagnostics",""));
        passes.Add(new("host-pass","Completed fence / host",diagnostics?[new("pipeline-readback","host-read"),new("diagnostic-readback","host-read")]:[new("pipeline-readback","host-read")],[],"ForwardRenderer.CapturePipeline",""));if(gpuOnly){passes.RemoveAll(p=>p.Id is "readback-pass" or "host-pass");resources.RemoveAll(r=>r.Id=="pipeline-readback");}AddGeometryGraph(resources,passes);AddMaterialFieldGraph(resources,passes);AddOpaqueDepthPhaseGraph(resources,passes,readColor,readDepth,transmission,volume);AddTransparentTemporalGraph(resources,passes);if(UsesForwardPostShadows){for(int i=0;i<passes.Count;i++)passes[i]=AddLocalShadowAccess(passes[i]);}var compiled=RenderGraphCompiler.Compile(new(resources.ToArray(),passes.ToArray()),PipelineGraphCapacity,_pipelinePaths?.ColorPipeline?.BudgetPolicy.InputBytes??RenderBudgetPolicy.DefaultInputBytes);return UsesOpaqueDepthPhase||readColor||readDepth||volume?compiled with{Scope=compiled.Scope+" Backend-owned opaque-color/color are ordered versions of one HDR attachment; explicit LOAD barriers preserve contents."}:compiled;
    }
    public PipelineFrameCapture CapturePipeline(ForwardFrameInput input)=>CapturePipelineCore(input,false);
    /// <summary>Execute the GPU pipeline and advance history without any image readback. Returns frame metadata with empty ColorRgba.</summary>
    public PipelineFrameCapture DrawPipeline(ForwardFrameInput input)
    {
        Own();

        if(!IsDeferred||_colorHistories.Count==0&&!_usesMotion)return CapturePipelineCore(input,false,true);
        var owned=CopyInput(input);var frame=CapturePipelineCore(owned,false,true);
        _pipelineRetainedInput=owned;_pipelineDevelopmentCapture=CopyPipelineCapture(frame);_pipelineDevelopmentNeedsDiagnostics=true;
        return frame;
    }
    /// <summary>Update only validated parameter data after the previous GPU submission completes; no Cook, graph or pipeline rebuild.</summary>
    public void SetColorUniforms(string passId,IReadOnlyDictionary<string,float[]> uniforms)
    {
        Own();var pass=_pipelinePaths?.ColorPipeline?.Passes.FirstOrDefault(p=>p.Id==passId&&p.Shader is not null)
            ??throw new RenderContractException("COLOR_PLAN_PASS");
        var (values,owned)=ColorPipelineBuilder.ValidateUniforms(pass.Shader!.Program,uniforms);
        ApplyColorUniforms(passId, values, owned);
    }

    private void ApplyColorUniforms(string passId, float[] values, Dictionary<string, float[]> owned)
    {
        _uniformPackedBuilds++;
        Wait();if(values.Length>0)Write(_pipelineBuffers[ColorUniformId(passId)],MemoryMarshal.AsBytes(values.AsSpan()));
        _uniformPreparation[passId].CommitPublic(values,owned);_colorUniformValues[passId]=owned;_uniformPublicUpdates++;
        InvalidateTaaUniformAppearance(passId);
        ComputeReuseUniformsChanged(passId,values);_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;
    }
    public ColorPassInspection[] InspectColorPipeline()
    {
        Own();var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("COLOR_PLAN_NOT_CONFIGURED");
        return plan.Inspect().Select(p=>_colorUniformValues.TryGetValue(p.Id,out var current)?p with{Uniforms=current.ToDictionary(v=>v.Key,v=>v.Value.ToArray(),StringComparer.Ordinal)}:p).ToArray();
    }
    public SharedGpuFrame DrawSharedGpuFrame(ForwardFrameInput input,long sequence)
    {
        Own();if(!_gpuPresentation)throw new RenderContractException("GPU_PRESENT_RENDERER_REQUIRED");
        return ProfiledDrawSharedGpuFrame(input,sequence);
    }
    /// <summary>Draw a validated immutable authoring frame. Public mutable inputs keep their complete validation path.</summary>
    public SharedGpuFrame DrawSharedGpuFrame(RenderSceneFrame scene,string sceneId,long sequence)
    {
        Own();if(!_gpuPresentation)throw new RenderContractException("GPU_PRESENT_RENDERER_REQUIRED");
        var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
        ValidateCompositionFrame(plan,scene,sceneId);
        long? profileStart=_gpuProfileEnabled||_measureWindowDraw?Stopwatch.GetTimestamp():null;
        if(_legacyCpuPreparation)return ProfiledDrawSharedGpuFrame(scene.ToForwardFrameInput(),sequence,profileStart:profileStart);
        return DrawOwnedSharedGpuFrame(scene,sequence,profileStart);
    }
    /// <summary>Draw a validated immutable authoring frame on a renderer without a target declaration (the default
    /// Forward renderer). A renderer whose pipeline declares a scene binding requires the sceneId overload.</summary>
    public SharedGpuFrame DrawSharedGpuFrame(RenderSceneFrame scene,long sequence)
    {
        Own();if(!_gpuPresentation)throw new RenderContractException("GPU_PRESENT_RENDERER_REQUIRED");ArgumentNullException.ThrowIfNull(scene);
        if(_pipelinePaths?.ColorPipeline?.Composition is not null)throw new RenderContractException("TARGET_SCENE_ID_REQUIRED",
            "This renderer's pipeline declares a scene binding. Present the frame with the scene id of that declaration.");
        long? profileStart=_gpuProfileEnabled?Stopwatch.GetTimestamp():null;
        if(_legacyCpuPreparation)return ProfiledDrawSharedGpuFrame(scene.ToForwardFrameInput(),sequence,profileStart:profileStart);
        return DrawOwnedSharedGpuFrame(scene,sequence,profileStart);
    }
    // The synchronous path keeps one private copy of each unchanged immutable frame mesh, as the
    // frames-in-flight cache does. A cached copy is reused only for the identical private source
    // (or exact bytes) and is committed only after the frame was drawn and published; a failed
    // frame leaves the committed set unchanged. Pending frames-in-flight and frames with more meshes
    // than the cache holds keep the per-frame copy.
    private SharedGpuFrame DrawOwnedSharedGpuFrame(RenderSceneFrame scene,long sequence,long? profileStart)
    {
        if (_pipelineSettings is not null && !IsDeferred && !_legacyOwnedMeshCopies && !_legacySharedCopy &&
            _recordingGpuFrame is null && !HasPendingGpuFrames)
        {
            // The synchronous pipeline reads this finalized snapshot through submission and
            // completion. Its arrays are privately owned; only public exports need a copy.
            var snapshot = scene.BorrowForRendering();
            return ProfiledDrawSharedGpuFrame(snapshot.Input, sequence, snapshot, profileStart);
        }
        var cache=_legacyOwnedMeshCopies||_recordingGpuFrame is not null||HasPendingGpuFrames?null:_synchronousMeshCopies??=new();
        if(cache is null){var copied=scene.CopyForRendering(_cpuJobs is null?null:_cpuJobs.CopyFrames);return ProfiledDrawSharedGpuFrame(copied.Input,sequence,copied,profileStart);}
        RenderOwnedMeshCopyCache.Batch? batch=null;
        Func<ForwardMesh[],ForwardMesh[]> copier=_cpuJobs is null?CopySynchronousMeshes:_cpuJobs.CopyFrames;
        var prepared=scene.CopyForRendering(sources=>sources.Length>RenderOwnedMeshCopyCache.MaximumMeshes?copier(sources):(batch=cache.Prepare(sources,copier)).Copies);
        var owned=_ownedFrameMeshes;owned.Clear();
        if(batch is not null)foreach(var copy in batch.Copies)owned.Add(copy);
        try
        {
            var frame=ProfiledDrawSharedGpuFrame(prepared.Input,sequence,prepared,profileStart);
            if(batch is not null)
            {
                if(_pendingSharedFrame is{Completed:false} split){var prior=split.Completion;var accepted=batch;split.Completion=()=>{prior?.Invoke();cache.Commit(accepted);};}
                else cache.Commit(batch);
            }
            return frame;
        }
        finally{owned.Clear();}
    }
    private static ForwardMesh[] CopySynchronousMeshes(ForwardMesh[] meshes)
    {var copies=new ForwardMesh[meshes.Length];for(int i=0;i<meshes.Length;i++)copies[i]=RenderSceneBuilder.CopyMesh(meshes[i]);return copies;}
    private PipelineFrameCapture CapturePipelineCore(ForwardFrameInput input,bool diagnostics,bool gpuOnly=false)
        =>ExecutePipelineCore(input,diagnostics,gpuOnly,true)!;
    private PipelineFrameCapture? ExecutePipelineCore(ForwardFrameInput input,bool diagnostics,bool gpuOnly,bool buildMetadata,SharedGpuPublication? publication=null,RenderSceneFrame.RenderInput? preparedFrame=null,
        PreparedSharedViewFrame? sharedPreparation=null, bool splitAfterSkin = false)
    {
        Own();
        if (publication is null || !gpuOnly || input.Scene.Views?.ColorSchedule is not null) SeparateEffectBuffers("outputs-kept-for-reading");
        var command = _command;
        try{return ExecutePipelineCoreImplementation(input,diagnostics,gpuOnly,buildMetadata,publication,preparedFrame,sharedPreparation,splitAfterSkin);}
        catch{AbortComputeReuse();if(_deferredFramePendingSubmission>0&&_submitted>=_deferredFramePendingSubmission&&!_poisoned)Poison("Deferred frame failed after QueueSubmit; owner must be recreated");if(publication is {} shared)PoisonSubmittedSharedPublication(shared);throw;}
        finally
        {
            _command = command;
            if (!RecordingLocalFrame) RestoreRenderViewProgramImages();
            _renderViewProgramBindings = null;
            _deferredFramePendingSubmission=0;
        }
    }
    private void CommitViewInspections()
    {
        CommitRenderViewInspection();
        CommitForwardCubeInspection();
        CommitOutputViewports();
    }

    private (RenderViewInputs? View, Dictionary<string, PreparedColorUniforms> Uniforms)
        ValidatePipelineFrameValues(ForwardFrameInput input, long? inputBytes = null, bool owned = false,
            PipelineSceneConfiguration? prior = null)
    {
        ValidateUiOverlay(input.Overlay);
        if (prior is null)
        {
            ValidateMaterialPrograms(input.Scene);
            _cpuMaterialValidations++;
        }
        else ValidateChangedAuthorMaterialValues(input.Scene, prior.Value.Scene);
        ProfileMark("pipeline-material-program-validation");
        ValidateGeneratedGeometryFrame(input);
        var view = ValidateColorView(input.Scene.Camera);
        ValidateMotionInput(input);
        ProfileMark("pipeline-view-motion-validation");
        long capacity = owned && !_fullFrameValidation ? PipelineSceneCapacity(input.Scene) : 0;
        if (prior is null || capacity != prior.Value.Capacity)
        {
            if (inputBytes is null && owned && !_fullFrameValidation && input.Scene is { RetainedVersion: not null, DeviceBudget: not null })
                inputBytes = RenderSceneBudget.OwnedInputBytes(input.Scene);
            ValidateSceneCapacity(input.Scene, inputBytes, owned && !_fullFrameValidation && input.Scene.DeviceBudget is not null ? capacity : null);
        }
        var uniforms = ValidateFrameColorUniforms(input.ColorUniforms);
        if (owned) AcceptPipelineConfiguration(input, owned, capacity, prior);
        ProfileMark("pipeline-asset-capacity");
        return (view, uniforms);
    }

    // The native slot owns this receipt from submission until its fence. The
    // references here are accepted snapshots, never the next frame's work area.
    private readonly record struct PipelineTemporal(ForwardBinding Binding, ForwardCamera Camera, RenderViews? Views,
        RenderMotionFrame? Motion, RenderMotionTable? Table, RigidMotionFrame? Rigid, RenderViewInputs? View,
        byte[]? Appearance, byte[]? TaaIdentity, Dictionary<string, AppearanceDetail>? Details, string[]? Causes,
        string? History, bool? TaaPreserved);

    private readonly record struct PendingPipeline(PipelineTemporal Temporal, PreparedDeferredFrame? Deferred,
        ComputeReuseFrameReceipt Compute, long HistoryFrames, bool ThreeDirect, bool DeferExtraction, int DisplayStart, int Draws, int InstanceDraws);

    private void CommitTemporal(in PipelineTemporal frame, bool scheduled)
    {
        if (!scheduled)
        {
            CommitComputeReuse();
            CommitColorHistories();
            CommitColorView(frame.View, frame.Camera);
        }
        CommitMotionFrame(frame.Motion, frame.Table, frame.Binding);
        if (scheduled) CommitTransparentCamera(frame.Camera);
        _completedRigidMotion = frame.Rigid;
        if (scheduled) CommitColorView(frame.View, frame.Camera);
        else
        {
            CommitGpuSkinning();
            CommitTransparentCamera(frame.Camera);
        }
        if (UsesForwardTaa) _completedTaaViews = frame.Views;
        _completedAppearance = frame.Appearance;
        _completedTaaAppearanceIdentity = frame.TaaIdentity;
        if (frame.Details is not null) CommitAppearanceDiagnostics(frame.Details, frame.Causes, frame.History, frame.TaaPreserved);
    }

    private void CompletePendingPipeline(GpuFrameSlot slot, in PendingPipeline frame)
    {
        ValidateGeometryResult(slot);
        if (frame.Deferred is not null) CompleteDeferredFrameSource(frame.Deferred);
        CommitComputeReuse(frame.Compute);
        CommitScheduledHistories(slot.Histories, frame.HistoryFrames);
        CommitTemporal(frame.Temporal, scheduled: true);
        _threeTensorsPending = frame.ThreeDirect;
        _extractionPending = frame.DeferExtraction;
        _displayStart = frame.DisplayStart;
        _pipelineFrameAvailable = true;
        _pipelineDraws = frame.Draws;
        _pipelineInstanceDraws = frame.InstanceDraws;
    }

    // At most one split frame is pending (GPU_SHARED_SPLIT_PENDING), so its completion keeps its
    // arguments here and reuses one delegate instead of a closure per frame.
    private sealed class SplitCompletionState
    {
        internal PipelineTemporal Temporal;
        internal bool ThreeDirect, DeferExtraction;
        internal int DisplayStart;
        internal CompiledRenderGraph? Graph;
        internal double[] Cpu = [];
        internal QueryPool PostQueries;
        internal int Draws, InstanceDraws;
        internal ForwardMaterial[] Materials = [];
    }
    private readonly SplitCompletionState _splitCompletionState = new();
    private Action? _splitCompletion;

    private Action SplitCompletion(PipelineTemporal temporal, bool threeDirect, bool deferExtraction, int displayStart,
        CompiledRenderGraph graph, double[] cpu, QueryPool postQueries, int draws, int instanceDraws, ForwardMaterial[] materials)
    {
        var state = _splitCompletionState;
        state.Temporal = temporal;
        state.ThreeDirect = threeDirect;
        state.DeferExtraction = deferExtraction;
        state.DisplayStart = displayStart;
        state.Graph = graph;
        state.Cpu = cpu;
        state.PostQueries = postQueries;
        state.Draws = draws;
        state.InstanceDraws = instanceDraws;
        state.Materials = materials;
        return _splitCompletion ??= CompleteSplitFrame;
    }

    private void CompleteSplitFrame()
    {
        var state = _splitCompletionState;
        try
        {
            RetireDataTextureUploads();
            ValidateGeometryResult();
            CommitViewInspections();
            CommitTemporal(state.Temporal, scheduled: false);
            _threeTensorsPending = state.ThreeDirect;
            _extractionPending = state.DeferExtraction;
            _displayStart = state.DisplayStart;
            ClearScheduledTemporal();
            ProfileMark("draw-fence-and-commit");
            ProfileGpuPasses(state.Graph!, state.Cpu, state.PostQueries);
            PartitionFusedPostGpuTimings();
            _pipelineFrameAvailable = true;
            _pipelineDraws = state.Draws;
            _pipelineInstanceDraws = state.InstanceDraws;
            // The lazy local observation reads as the same empty-copy record.
            if (_frameCopies.Count == 0 && _submitted == _completed) { _readbackResult = null; _localReadbackSerial = _submitted; }
            else _lastReadbackObservation = new(_frameCopies.ToArray(), 0UL, _submitted, _completed);
            SetActiveMaterialIds(state.Materials);
        }
        finally
        {
            state.Temporal = default;
            state.Graph = null;
            state.Materials = [];
            RestoreRenderViewProgramImages();
        }
    }

    // Keeps the previous id array when the frame uses the same materials in the same order.
    private void SetActiveMaterialIds(ForwardMaterial[] materials)
    {
        var active = _activeMaterialIds;
        bool same = active.Length == materials.Length;
        for (int i = 0; same && i < materials.Length; i++) same = active[i] == materials[i].Id;
        if (!same) _activeMaterialIds = materials.Select(m => m.Id).ToArray();
    }

    private PipelineFrameCapture? ExecutePipelineCoreImplementation(ForwardFrameInput input,bool diagnostics,bool gpuOnly,bool buildMetadata,SharedGpuPublication? publication,RenderSceneFrame.RenderInput? preparedFrame,
        PreparedSharedViewFrame? sharedPreparation, bool splitAfterSkin)
    {
        Own();if(_pipelineSettings is null)throw new RenderContractException("PIPELINE_NOT_CONFIGURED");
        bool preparedSource=!_legacyCpuPreparation&&IsDeferred;
        if(preparedFrame is not null)
        {
            if(_legacyCpuPreparation)throw new RenderContractException("CPU_PREPARATION_INPUT");
            preparedFrame.Require(input);_cpuValidatedFrameReuses++;
        }
        else if(preparedSource)input=IsolateCpuFrame(input);
        ProfileMark("pipeline-frame-isolation");

#if SHADER_DEVELOPMENT_WORKER
        using (FirstFrameStage(DevelopmentFirstFrameTiming.Stage.InputValidation))
#endif
        // PrepareGpuFrameAssets has just validated the same value input of a local frame.
        if(preparedFrame is null&&!RecordingLocalFrame){if(preparedSource)ValidateIsolatedVertices(input);else ForwardFrameValidation.Validate(input);_cpuFrameValidations++;}
        var viewInput = input;
        string? taaViewReset = UsesForwardTaa && TemporalMotionPrevious is not null
            ? ForwardTaaViewDiscontinuity(input.Scene.Views)
            : null;
        if (UsesForwardTaa
#if SHADER_DEVELOPMENT_WORKER
            && !_developmentReuseSubmittedCamera
#endif
            )
        {
            long phase = PreservesTaaAppearance
                ? (_scheduledTemporalValid ? _scheduledMotionFrames : _motionFrames)
                : (_scheduledTemporalValid ? _scheduledHistoryFrames : _historyFrames);
            var index = taaViewReset is not null ? 0 : phase;
            var camera = CameraJitter.ApplyPixels(input.Scene.Camera, CameraJitter.Halton8(index),
                _pipelineSettings.RenderWidth, _pipelineSettings.RenderHeight);
            input = input with { Scene = input.Scene with { Camera = camera,
                DirectionalShadowSelectionCamera = input.Scene.DirectionalShadowSelectionCamera ??
                    (input.Scene.Views is null ? null : input.Scene.Camera) } };
        }
        RenderViewInputs? view;
        Dictionary<string, PreparedColorUniforms> frameUniforms;
        bool ownedConfiguration = preparedFrame?.BorrowsSnapshot == true;
        PipelineSceneConfiguration? priorConfiguration = sharedPreparation?.PriorConfiguration;
        if (sharedPreparation is null)
        {
            // A local frame admitted with the accepted configuration already holds its view contract. The proof
            // stays valid only while no material was replaced and the configuration was not re-accepted since.
            if (RecordingLocalFrame && _localPipelineConfiguration is { } admitted && ownedConfiguration &&
                admitted.Revision == _pipelineSceneConfiguration?.Revision && admitted.MaterialRevision == _materialCacheRevision)
                priorConfiguration = admitted;
            else
            {
                priorConfiguration = ReusablePipelineConfiguration(input, ownedConfiguration);
                _renderViewProgramBindings = PreparePipelineViewContract(input.Scene, priorConfiguration);
            }
            ProfileMark("pipeline-frame-contract-validation");
#if SHADER_DEVELOPMENT_WORKER
            using (FirstFrameStage(DevelopmentFirstFrameTiming.Stage.InputValidation))
#endif
                (view, frameUniforms) = ValidatePipelineFrameValues(input, owned: ownedConfiguration, prior: priorConfiguration);
        }
        else
        {
            _renderViewProgramBindings = sharedPreparation.ViewBindings;
            view = UsesForwardTaa ? ValidateColorView(input.Scene.Camera) : sharedPreparation.ColorView;
            frameUniforms = sharedPreparation.Uniforms;
        }
        Wait();if(_recordingGpuFrame is null)PrepareSceneEnvironment(input.Scene);if(_recordingGpuFrame is null)PrepareUiOverlay(input.Overlay);if(!gpuOnly)EnsurePipelineReadbackCapacity();if(diagnostics)EnsureForwardReadbackCapacity();_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;
        ProfileMark("pipeline-environment-overlay");
        foreach (var (passId, uniforms) in frameUniforms)
            ApplyColorUniforms(passId, uniforms.Packed, uniforms.Owned);
        foreach(var mesh in input.Scene.Meshes)EnsureMesh(mesh, preparedFrame?.BorrowsSnapshot == true);ProfileMark("pipeline-completion-and-mesh-ensure");
        ForwardAttributeLayout?[]? attributeLayouts = null;
        if (EnsurePipelineMaterialValues(input.Scene, priorConfiguration))
            attributeLayouts = _ensuredPipelineMaterials!.Layouts;
        else
        {
            for (int index = 0; index < input.Scene.Materials.Length; index++)
                EnsureMaterial(input.Scene.Materials[index], sharedPreparation?.MaterialHashes[index], sharedPreparation?.MaterialValues?[index]);
            if (ownedConfiguration && !_fullFrameValidation) RememberEnsuredPipelineMaterials(input.Scene);
        }
        ProfileMark("pipeline-material-ensure");
        PrepareForwardSceneLighting(input.Scene);
        ProfileMark("pipeline-scene-lighting");
        PrepareForwardRasterPipelines(input, sharedPreparation?.RasterRequests, ownedConfiguration);
        ProfileMark("pipeline-raster-prepare");
        long temporalProfile = BeginSceneProfile();
        if (temporalProfile != 0) _profileTaaAssignmentRows = _profileTaaMaterials = _profileTaaUniforms = 0;
        var preparedMotion = sharedPreparation?.Motion;
        var rigidMotion = PrepareRigidMotionFrame(input, preparedFrame);
        var motionFrame=rigidMotion?.Frame??preparedMotion?.Current??PrepareMotionFrame(input);
        ProfileScenePhase(ref temporalProfile, "motion-frame");
        var assignments=PrepareTaaAssignments(input.Scene,preparedFrame?.BorrowsSnapshot==true);
        var appearance=PrepareMotionAppearance(input,assignments);
        var taaIdentity=PreservesTaaAppearance?PrepareTaaAppearanceIdentity(input,assignments!):null;
        bool taaIdentityChanged=taaIdentity is not null&&TemporalTaaAppearanceIdentity is {} previousIdentity&&
            !taaIdentity.AsSpan().SequenceEqual(previousIdentity);
        string? resetReason=TemporalDiscontinuity(input,taaViewReset);
        bool appearanceChange=resetReason is null&&appearance is not null&&TemporalAppearancePrevious is {} oldAppearance&&
            !appearance.AsSpan().SequenceEqual(oldAppearance);
        // Changing values advances authored feedback. Only the engine's own TAA
        // pair and its reprojection can become invalid on an appearance edit.
        bool resetTaaOnly=resetReason is null&&_privateTaaHistories.Length!=0&&
            (taaIdentityChanged||appearanceChange&&!PreservesTaaAppearance);
        if(resetTaaOnly)resetReason=appearanceChange?"appearance-change":"taa-appearance-identity-change";
        bool resetMotion=resetReason is not null;
        var appearanceDetails=appearance is null?null:AppearanceDetails(input,assignments,appearance);
        if (_recordingGpuFrame is { } reader) reader.AppearanceReader = appearanceDetails;
        var appearanceCauses=appearanceChange&&appearanceDetails is not null?ChangedAppearanceDetails(TemporalAppearanceDetails,appearanceDetails):
            resetTaaOnly?["TAA producer identity"]:null;
        bool viewOnlyReset=_pipelinePaths?.ColorPipeline?.UsesViewHistory==true&&resetReason is not("run-change" or "render-identity-change" or "simulation-discontinuity" or "geometry-correspondence-change" or "taa-main-layers-change" or "taa-view-layout-change");
        string? appearanceHistory=resetTaaOnly?DescribeTaaReset():null;
        bool? appearanceTaaPreserved=UsesForwardTaa?!resetTaaOnly:null;
        ProfileScenePhase(ref temporalProfile, "appearance");
        bool inlineTaaReset=appearanceChange&&resetTaaOnly&&!viewOnlyReset&&_recordingGpuFrame is null&&
            _colorHistories.Count==2&&_privateTaaHistories is [var taaColor,_]&&taaColor.Initial==default;
        if(resetMotion)PrepareGpuSkinning(input,motionFrame);
        if(inlineTaaReset)InvalidateColorHistoryReceipts(_privateTaaHistories,resetReason!);
        else if(resetReason is not null&&(_usesMotion||_colorHistories.Count!=0))
            ResetFrameTemporalHistory(resetReason,viewOnlyReset,resetTaaOnly);
        // The provisional table is only CPU data. The previous transform must
        // now be the accepted receipt, and any reset still wins after the fence.
        var rigidUpload = PrepareRigidMotionUpload(rigidMotion, !resetMotion);
        var motionTable = rigidUpload?.Table ?? (preparedMotion is not null && !resetMotion &&
            ReferenceEquals(TemporalMotionPrevious, preparedMotion.Previous)
            ? preparedMotion.Table : PrepareMotionTable(motionFrame, !resetMotion));
        if (temporalProfile != 0) _profileTaaMotionRows = rigidUpload?.SceneRows?.Length ?? motionTable?.ObjectCount ?? 0;
        ProfileScenePhase(ref temporalProfile, "motion-table");
        var temporal = new PipelineTemporal(input.Binding, input.Scene.Camera, viewInput.Scene.Views,
            motionFrame, motionTable, rigidMotion, view, appearance, taaIdentity, appearanceDetails,
            appearanceCauses, appearanceHistory, appearanceTaaPreserved);
        if(!resetMotion)PrepareGpuSkinning(input,motionFrame,motionTable);
        PrepareCpuDeformationMotion(input,motionFrame,motionTable);
        // Skin dispatch, its fence and finite validation require the completed
        // owner. Only the subsequent draw may overlap the next scene edit.
        // EndDrawSharedGpuFrame commits the pose after the draw fence as usual.
        if (splitAfterSkin)
        {
            _pendingSharedFrame = NewPendingSharedFrame(publication!.Value);
            _splitSharedRecording = true;
        }
        ProfileMark("pipeline-motion-prepare");
        PreparedDeferredFrame? deferredFrame=null;
        if(FusedDeferredFrame)deferredFrame=PrepareDeferredFrame(input,preparedSource?new PreparedFrameAssets(input):null);
        else if(IsDeferred)DrawDeferredGeometry(input,preparedSource?new PreparedFrameAssets(input):null);
        BindColorHistories();
        if (rigidUpload is not null) WriteRigidMotion(rigidUpload); else WriteMotionTable(motionTable);
        WriteForwardTaaUniforms(input.Scene.Camera, motionTable);
        WriteTransparentPreviousView();
        ProfileMark("pipeline-history-motion-upload");
        long sceneProfile = BeginSceneProfile();
        uint shadowSize=input.Profile=="Desktop"?512u:128u;var shadow=_shadows[shadowSize];
        var displacementBounds = sharedPreparation?.Displacement ?? (IsDeferred ? [] : ForwardDisplacementBounds(input.Scene));
        var selection = StableTaaSelectionCamera(viewInput.Scene.Camera);
        var cullScene = selection is null ? input.Scene : input.Scene with { Camera = selection };
        bool ownedRows = !_fullFrameValidation && preparedFrame?.BorrowsSnapshot == true && !IsDeferred && !HasGeneratedGeometry &&
            ReferenceEquals(input.Scene.RetainedVersion?.LayoutRows, input.Scene.Instances);
        var previousSelection = ownedRows ? _pipelineInstanceSelection : null;
        bool sameSourceRows = previousSelection is not null && SameSelectionRows(previousSelection.Scene, cullScene);
        bool reuseSelection = sameSourceRows &&
            ReferenceEquals(previousSelection!.Scene.Meshes, cullScene.Meshes) &&
            SameViewLayers(previousSelection.Scene.Views, cullScene.Views) &&
            previousSelection.Displacement.AsSpan().SequenceEqual(displacementBounds) &&
            PreparedRenderWorld.SameProjection(previousSelection.Scene.Camera.ViewProjection, cullScene.Camera.ViewProjection);
        bool preparedMainSelection = sharedPreparation is not null && (!UsesForwardTaa || sharedPreparation.TaaSelectionCamera is not null);
        if (!preparedMainSelection && !reuseSelection && previousSelection is not null &&
            TryMoveMainSelection(previousSelection, cullScene, displacementBounds) is { } moved)
        {
            previousSelection = _pipelineInstanceSelection = moved;
            reuseSelection = true;
        }
        if (preparedMainSelection && (!sharedPreparation!.ReuseMainSelection || sharedPreparation.MovedMainRows is not null))
            reuseSelection = false;
        int previousVisibleCount = _prepared.VisibleCount;
        if (!reuseSelection) _pipelineInstanceSelection = null;
        else if (preparedFrame?.IsPresentation == true && ReferenceEquals(previousSelection!.Scene.Instances, cullScene.Instances))
        {
            // Always advance the camera reference, including a stationary tick.
            // An older slot may be rewritten before the next camera move.
            previousSelection.Scene = cullScene;
        }
        else if (!ReferenceEquals(previousSelection!.Scene.Instances, cullScene.Instances))
            _pipelineInstanceSelection = previousSelection with { Scene = cullScene };
        if (!preparedMainSelection)
        {
            if (!reuseSelection) _prepared.Extract(cullScene, displacementBounds, true, MeshClipBounds);
        }
        else if (!sharedPreparation!.ReuseMainSelection) (_prepared, _nextSharedCull) = (_nextSharedCull!, _prepared);
        else if (sharedPreparation.MovedMainRows is { } movedRows) _prepared.ApplyMovedRows(movedRows);
        // Once consumed or replaced by the exact route, scratch retains capacity and its
        // weak geometry proofs. The last accepted selection owns the only main-view rows.
        _nextSharedCull?.ClearSelection();
        var instances = _pipelineInstances;
        if (!reuseSelection && previousSelection is not null && preparedFrame?.IsPresentation == true &&
            (sameSourceRows || ConsecutiveRetainedDelta(previousSelection.Scene, cullScene) is { TransformsOnly: true }) &&
            SameVisibleIds(instances, previousVisibleCount, _prepared))
        {
            // Transform-only edits keep the layout, but all references must follow this slot.
            var layout = cullScene.RetainedVersion!.Layout;
            for (int i = 0; i < instances.Count; i++)
                instances[i] = cullScene.Instances[layout.Objects[instances[i].ObjectId]];
            previousSelection.Scene = cullScene;
            previousSelection.Displacement = displacementBounds;
            _pipelineInstanceSelection = previousSelection;
        }
        else if (!reuseSelection && sameSourceRows && SameVisibleOrder(instances, previousVisibleCount, _prepared))
        {
            // The source order of the culled suffix is unchanged when the visible prefix is unchanged.
            _pipelineInstanceSelection = previousSelection! with { Scene = cullScene, Displacement = displacementBounds };
        }
        else if (!reuseSelection)
        {
            instances.Clear();
            var used = _pipelineUsedIds;
            used.Clear();
            if (deferredFrame is not null) instances.AddRange(RenderLodCrossfade.DrawInstances(input.Scene));
            else if (HasGeneratedGeometry) PrepareGeometryInstances(input, instances, used, displacementBounds);
            else
            {
                for (int i = 0; i < _prepared.VisibleCount; i++)
                {
                    var instance = _prepared.At(i);
                    instances.Add(instance);
                    used.Add(instance.ObjectId);
                }
                foreach (var instance in input.Scene.Instances)
                    if (!used.Contains(instance.ObjectId)) instances.Add(instance);
            }
            if (ownedRows)
                _pipelineInstanceSelection = new(cullScene, displacementBounds,
                    instances.Any(instance => instance.BatchInstance),
                    instances.Any(instance => instance.InstanceAttributes is not null || instance.InstanceColor is not null),
                    instances.Any(instance => instance.LodCrossfade is not null), new object());
        }
        ProfileScenePhase(ref sceneProfile, "main-instance-extraction");
        PlanLocalShadowDraws(input,instances);
        ProfileScenePhase(ref sceneProfile, "local-shadow-plan");
        var frameGraph = PrepareOpaqueSceneReads(input.Scene, instances, diagnostics, gpuOnly);
        bool threeDirect = UseThreeDirectOutput(input, gpuOnly, publication is not null);
        bool blitColor = threeDirect && _defaultFxaaShaderPath is null;
        if (threeDirect) frameGraph = ThreePresentationGraph(frameGraph);
#if SHADER_DEVELOPMENT_WORKER
        frameGraph = WithProductPacingOutputPack(frameGraph);
#endif
        frameGraph = DescribeMultisampling(gpuOnly && !buildMetadata && !diagnostics && _presentation is not null
            ? PresentationShadows(frameGraph) : AddLocalShadowGraph(frameGraph, PipelineGraphCapacity));
        frameGraph = SelectColorSchedule(frameGraph, input.Scene.Views?.ColorSchedule);
        ValidatePipelinePostViewInputs(input.Scene.Views, frameGraph, ownedConfiguration);
        ProfileScenePhase(ref sceneProfile, "scene-graph");
        var additionalViews = input.Scene.Views;
        var instanceSelection = _pipelineInstanceSelection;
        bool streamedViews = HasAdditionalViews(additionalViews) &&
            ((instanceSelection?.HasInstanceValues ?? Array.Exists(input.Scene.Instances, instance =>
                instance.InstanceAttributes is not null || instance.InstanceColor is not null)) ||
                (attributeLayouts ??= SceneAttributeLayouts(input.Scene)).Any(layout => layout is not null));
        // All source rows follow the visible prefix, including rows culled by the main camera or its layers.
        bool shareViewRows = (streamedViews || !_legacyCpuPreparation && additionalViews is { Views.Count: > 0 })
            && !IsDeferred && !HasGeneratedGeometry && instances.Count == input.Scene.Instances.Length
            && !(instanceSelection?.HasLodCrossfade ?? Array.Exists(input.Scene.Instances, instance => instance.LodCrossfade is not null));
        InstancePackingSnapshot? viewRows = shareViewRows ? WriteInstances(input.Scene, instances, shareWithViews: true,
            selection: instanceSelection, attributeLayouts: attributeLayouts) : null;
        if (shareViewRows) ProfileScenePhase(ref sceneProfile, "main-instance-upload");
        foreach (var stages in _ssrStages) stages.Prepare(_colorUniformValues[stages.Composite]["modeInfo"]);
        PrepareRenderViews(viewInput, shadow, shadowSize, displacementBounds, sharedPreparation?.Views, viewRows,
            ownedRows, preparedFrame?.IsPresentation == true);
        sceneProfile = BeginSceneProfile();
        PrepareForwardCube(viewInput, shadow, shadowSize, displacementBounds, streamedViews ? viewRows : null);
        if (RecordingLocalFrame && additionalViews is not null)
            BindRenderViewProgramImages(additionalViews, _renderViewTargets);
        PrepareOutputViewports(viewInput, shadow, shadowSize, displacementBounds, streamedViews ? viewRows : null);
        ProfileScenePhase(ref sceneProfile, "cube-and-output-views");
        int sharedCommandIndex = sharedPreparation?.CommandIndex ?? -1;
        if (sharedCommandIndex < 0) WriteUniform(input, shadowSize);
        WriteLocalShadowUniforms(input,shadow);WriteDirectionalShadowUniforms();
        ProfileScenePhase(ref sceneProfile, "frame-and-shadow-uniforms");
        if (!shareViewRows)
        {
            WriteInstances(input.Scene, instances, selection: instanceSelection, attributeLayouts: attributeLayouts);
            ProfileScenePhase(ref sceneProfile, "main-instance-upload");
        }
        var sharedSlot = sharedCommandIndex < 0 ? null : _sharedPreparationCommands[sharedCommandIndex]!;
        bool imageFrame = gpuOnly && !buildMetadata && !diagnostics && CanPresentImage(publication, input) &&
            (threeDirect == (_threeDirectMode is not null && _threeDirectBlocker is null));
        int displayStart = imageFrame && !threeDirect ? _presentation!.FirstStep : -1;
        if (imageFrame) frameGraph = PresentationGraph(_presentation!, frameGraph);
        bool earlyOutput = !imageFrame && sharedSlot is not null && CanUseSharedOutputPack(sharedSlot, frameGraph);
        // Development proof pipelines also use this completed-frame UI payload.
        WritePipelineUi(input.Ui);
        WriteColorView(view);ProfileMark("validate-assets-scene-uniforms");
        WriteForwardPostShadows();
        var localViewPost = RecordingLocalFrame ? PrepareLocalRenderViewPost(input.Scene.Views) : null;
        if (!RecordingLocalFrame) WriteRenderViewPostParameters(input.Scene.Views);
        ProfileMark("pipeline-post-uniforms");
        long commandSetup = BeginPipelineDetailProfile();
        PrepareComputeReuse(view);var graph=ComputeReuseGraph(frameGraph);int draws=0,instanceDraws=0;if(_pipelineCpuTimings.Length!=graph.Passes.Length)_pipelineCpuTimings=new double[graph.Passes.Length];var cpu=_pipelineCpuTimings;Array.Clear(cpu);_executedBarriers.Clear();_frameCopies.Clear();bool recordPostQueries=!gpuOnly||_gpuProfileActive;if(_recordingGpuFrame is{} recording)recording.Prepared=FrameTimingClock();
        var recordingPlan = GetPipelineRecordingPlan(graph);
        bool deferExtraction = gpuOnly && !diagnostics && !buildMetadata && publication.HasValue &&
            !threeDirect && (input.Scene.Views?.ColorSchedule is null || _allowImagePresentation && CanUseImageInputs(input.Scene.Views.ColorSchedule)) &&
            (imageFrame && _presentation!.ImageInputs || recordingPlan is not null && _pipelineRecordingPlan!.CanDeferExtraction);
        // Ordinary GPU1 presentation already packs into the shared slot. Create a
        // local image only when readback, an image overlay or a copy path needs it.
        bool directSharedOutput = imageFrame || !_legacyOutputSharedCopy && !IsDeferred && gpuOnly && !buildMetadata &&
            (_recordingGpuFrame is null || RecordingLocalFrame) && input.Overlay is not { Quads.Count: > 0 } &&
            publication is { } sharedOutput && sharedOutput.Connection.Width == _pipelineSettings.OutputWidth &&
            sharedOutput.Connection.Height == _pipelineSettings.OutputHeight;
        if (!directSharedOutput && !blitColor) EnsurePipelineOutput();
        bool directDisplay = !imageFrame && directSharedOutput && !threeDirect && !diagnostics &&
            publication!.Value.Connection.StorageOutput && _displayPackPass is not null;
        if (_recordingGpuFrame is null) RetireDataTextureUploads();
        if (sharedCommandIndex < 0) Begin(gpuInterval: gpuOnly);
        else
        {
            var slot = _sharedPreparationCommands[sharedCommandIndex]!;
            _command = slot.Command;
            _recordingIntervalCommand = _gpuIntervalOutputFailed ? null : slot.IntervalCommands;
            BeginGpuFrameTiming(gpuOnly, _command);
            if (sharedPreparation!.UploadUniform)
            {
                RecordSharedUniformCopy(slot);
                MarkGpuInterval("gpu1-uniform-upload-end");
            }
        }
        var postQueries = sharedSlot?.SharedPipelineQueries ?? default;
        if (postQueries.Handle == 0) postQueries = _pipelineQueries;
        if (localViewPost is not null) RecordLocalRenderViewPost(localViewPost);
        if(inlineTaaReset)RecordTaaAppearanceReset();
        RecordDataTextureCopies(postQueries);
        InitializeScreenImages();
        RecordTargetImages(PreviousTargetImages);
        if(recordPostQueries&&postQueries.Handle!=0)_vk.CmdResetQueryPool(_command,postQueries,0,checked((uint)graph.Passes.Length*2));
        BeginGeometryValidation();
        if(deferredFrame is not null&&HasPreSourceCompute)
        {
            for(int i=0;i<graph.Passes.Length;i++)
            {
                var pass=graph.Passes[i];if(!IsSourcePrepass(pass.Id))continue;
                long recordStart=Stopwatch.GetTimestamp();if(recordPostQueries&&postQueries.Handle!=0)_vk.CmdWriteTimestamp(_command,PipelineStageFlags.TopOfPipeBit,postQueries,(uint)i*2);
                foreach (var barrier in recordingPlan?[i].Barriers ?? graph.Barriers)
                    if (recordingPlan is not null || barrier.BeforePass == pass.Id) ApplyPipelineBarrier(barrier, shadow);
                RecordComputeReuseBarrier(pass.Id);
                if(!SkipComputeDispatch(pass.Id)&&!RecordGeometryPass(pass.Id)){if(_effectSets.ContainsKey(pass.Id))DispatchEffect(recordingPlan?[i].Effect ?? LookupEffect(pass.Id),(uint)input.Ui.Length);else if(!RecordGeneralCopy(pass.Id))throw new RenderContractException("RENDER_SOURCE_PREPASS_IMPLEMENTATION");}
                RecordTargetImages(pass.Id);
                if(recordPostQueries&&postQueries.Handle!=0)_vk.CmdWriteTimestamp(_command,PipelineStageFlags.BottomOfPipeBit,postQueries,(uint)i*2+1);
                cpu[i]=Stopwatch.GetElapsedTime(recordStart).TotalMilliseconds;
            }
            RecordGeometrySourceBarrier(deferredFrame);
            RecordMaterialSourceBarrier(deferredFrame);
        }
        if(deferredFrame is not null)RecordDeferredFrameSource(deferredFrame);
        InitializeGpuProfileDetails();
        ResetGpuProfileDrawQueries();
#if SHADER_DEVELOPMENT_WORKER
        RecordDevelopmentScratchBarriers();
#endif
        BeginTransientValidation();
        BeginDevelopmentNonfinite();
        BeginGpuIntervalPasses();
        ProfilePipelineDetail("graph-record-setup", commandSetup == 0 ? 0 : Stopwatch.GetTimestamp() - commandSetup);
        int viewBoundary = 0;
        var sampling = input.Scene.Camera.ThreeSamples;
        if (sampling is { } requested)
        {
            if (_samples is null) throw new RenderContractException("THREE_SAMPLE_COOK",
                "Cook the same SSAARenderPass or TAARenderPass in the scene and post modules.");
            sampling = requested.Resume(_samples.Generation, _samples.Completed);
        }
        else if (_sampleResult is not null)
        {
            // An adjacent ordinary RenderPass replaces the image at unit weight
            // without advancing or resetting the retained temporal sum.
            sampling = new ThreeSampleFrame(0, false, default, null);
        }
        // Sampling consumes the color attachment directly. Keep the last raster
        // readable on held frames for explicit tensor requests after the fence.
        if (sampling.HasValue) deferExtraction = _pipelinePaths!.DevelopmentNonfiniteCompute is null;
        bool holdRaster = sampling is { Count: 0 } && !UsesTransparentLoadPass && !_activeSceneReadColor &&
            !_activeSceneReadDepth && _outputViews.Count == 0;
        var viewReaders = _pipelinePaths?.ColorPipeline?.ViewReaderPasses;
        if (viewReaders is { Count: > 0 }) InitializeCubeReaders(input.Scene.Views?.CubeCapture);
        long barrierTicks = 0, drawTicks = 0, otherPassTicks = 0;
        for(int i=0;i<graph.Passes.Length;i++)
        {
            var pass=graph.Passes[i];if(deferredFrame is not null&&IsSourcePrepass(pass.Id)||gpuOnly&&pass.Id is "readback-pass" or "host-pass")continue;long recordStart=Stopwatch.GetTimestamp();if(recordPostQueries&&postQueries.Handle!=0)_vk.CmdWriteTimestamp(_command,PipelineStageFlags.TopOfPipeBit,postQueries,(uint)i*2);
            // A skipped first reader may still own the depth transition or the
            // producer's visibility barrier. Keep graph edges and fixed query slots.
            bool omitted = _ssrStages.Count != 0 && OmitSsrStage(pass.Id);
            int passWork = omitted ? -1 : BeginGpuWork(pass.Id, pass.Id is not ("forward-pass" or "shadow-pass") &&
                !(pass.Id == "ui-pack-pass" && earlyOutput));
            long barrierStart = commandSetup == 0 ? 0 : Stopwatch.GetTimestamp();
            foreach (var barrier in recordingPlan?[i].Barriers ?? graph.Barriers)
                if ((recordingPlan is not null || barrier.BeforePass == pass.Id) && (!directSharedOutput || barrier.ResourceId != "output") &&
                    (!imageFrame || barrier.ResourceId is not ("display-fragment-image" or "display-fxaa-image")) &&
                    (!directDisplay || barrier.ResourceId != "packed") && (!holdRaster || barrier.ResourceId != "color"))
                    ApplyPipelineBarrier(barrier, shadow, earlyOutput ? sharedSlot!.SharedOutputUi : null);
            if (omitted)
            {
                if (recordPostQueries && postQueries.Handle != 0)
                    _vk.CmdWriteTimestamp(_command, PipelineStageFlags.BottomOfPipeBit, postQueries, (uint)i * 2 + 1);
                cpu[i] = Stopwatch.GetElapsedTime(recordStart).TotalMilliseconds;
                if (barrierStart != 0) barrierTicks += Stopwatch.GetTimestamp() - barrierStart;
                continue;
            }
            RecordTransientReuseBarrier(pass.Id);
            RecordSharedEffectBarrier(pass.Id);
            RecordComputeReuseBarrier(pass.Id);
            if (barrierStart != 0) barrierTicks += Stopwatch.GetTimestamp() - barrierStart;
            if (viewReaders is { Count: > 0 } && viewReaders.Contains(pass.Id) && !SkipComputeDispatch(pass.Id))
                RecordViewProducers(input.Scene.Views!, graph, i, ref viewBoundary, ref draws, ref instanceDraws);
            if(SkipComputeDispatch(pass.Id)){}else if(RecordGeometryPass(pass.Id)){}else if(pass.Id=="deferred-guide-copy")RecordDeferredGuideCopy();else if(pass.Id=="shadow-pass"){RecordShadow(input,shadow,instances);RecordLocalShadows(input,instances);}else if(RecordDirectionalShadow(pass.Id,input,instances)){}else if(pass.Id=="forward-pass")
            {
                if (viewReaders is not { Count: > 0 }) InitializeCubeReaders(input.Scene.Views?.CubeCapture);
                RecordRenderViews(ref viewBoundary, _renderViewTargets.Count, ref draws, ref instanceDraws);
                RecordCubeAt(viewBoundary, ref draws, ref instanceDraws);
                if (gpuOnly && !diagnostics && !buildMetadata && publication.HasValue &&
                    ColorOnlyPresentation(graph, out bool depthReader))
                {
                    _mainResolve = MainResolve(depthReader, input.Scene.EnvironmentBackground is not null);
                    _skipMainObjectId = true;
                }
                if (sampling is { Count: > 0 } first)
                {
                    _sampleOffset = -first.Offset(0);
                    if (first.ClearScene && first.SpatialCount > 0) _firstSampleClear = first.ScreenClear;
                }
                try
                {
                    if (!holdRaster)
                        RecordMainForward(input, shadow, instances, 0, ref draws, ref instanceDraws);
                }
                finally { _firstSampleClear = null; _skipMainObjectId = false; _mainResolve = default; }
                int viewportWork = BeginGpuWork("output-viewports");
                RecordOutputViewports(ref draws, ref instanceDraws);
                EndGpuWork("output-viewports", viewportWork);
                if (_forwardCube is { Update: true } && !graph.Passes.Any(p => p.Id == "transparent-pass"))
                    RecordCubeAt(_renderViewTargets.Count + 1 + _outputViews.Count, ref draws, ref instanceDraws);
            }
            else if (imageFrame && pass.Id == _presentation!.SceneReader)
                DispatchEffect(_effectSteps[_presentation.FirstStep - 1], (uint)input.Ui.Length, sceneImage: true);
            else if (imageFrame && pass.Id == DisplayHdrUpscalePass && _presentation is { ImageInputs: true, HdrInput.Handle: not 0 } hdr)
                DispatchDisplayInput(hdr);
            else if (imageFrame && pass.Id is DisplayPass or FilterPass or ResizePass)
                DrawPresentation(pass.Id, publication!.Value, input, ref draws);
            else if (directDisplay && pass.Id == _displayPackPass)
                DispatchSharedDisplay(publication!.Value, _effectSteps[^1], (uint)input.Ui.Length);
            else if (sampling is { } samples && pass.Id == "user-" + ThreeSampleFrame.PassId)
                RecordSamples(samples, graph, input, shadow, instances, ref draws, ref instanceDraws);
            else if (deferExtraction && pass.Id == "extract-pass") { } // Still generate requested mips below.
            else if (threeDirect && pass.Id == "forward-fxaa-pass") RecordDefaultFxaa();
            else if (pass.Id == "ui-pack-pass" && earlyOutput)
            {
                var output = sharedSlot!.SharedOutputPack;
                _vk.CmdExecuteCommands(_command, 1, in output);
            }
            else if (pass.Id == "ui-pack-pass" && ActiveFusedOutputPack.Handle != 0)
                DispatchFusedOutputPack((uint)input.Ui.Length);
#if SHADER_DEVELOPMENT_WORKER
            else if (pass.Id == "scale-pass" && ProductPacingOutputPackStep is not null) { }
#endif
            else if (RecordScheduledColorCopy(pass.Id)) { }
            else if (RecordFusedPostEffect(pass.Id)) { }
            else if (pass.Id == VolumeBackground) RecordVolumeView(input, shadow, instances, ref draws, ref instanceDraws);
            else if(pass.Id=="opaque-depth-snapshot")RecordOpaqueDepthSnapshot();else if(pass.Id=="opaque-color-snapshot")RecordOpaqueColorSnapshot();else if(pass.Id=="transmission-depth-snapshot")RecordTransmissionDepthSnapshot();else if(pass.Id=="transparent-pass")RecordTransparentForward(input,shadow,instances,0,ref draws,ref instanceDraws);else if(RecordPremultipliedLayer(pass.Id,input,shadow,instances,ref draws)){}else if(_effectSets.ContainsKey(pass.Id)){var step=recordingPlan?[i].Effect ?? LookupEffect(pass.Id);if(step.Mode>=10)DispatchNeural(step);else DispatchEffect(step,(uint)input.Ui.Length);}else if(RecordAuthoredImageCopy(pass.Id)){}else if(RecordGeneralCopy(pass.Id)){}else if(RecordColorHistory(pass.Id)){}
            else if(pass.Id=="output-copy-pass")
            {
                if (directDisplay) { } // Ownership was released by the final shader.
                else if (directSharedOutput)
                    RecordSharedGpuPublication(publication!.Value, default, 0, 0, ImageLayout.Undefined,
                        packed: threeDirect ? _defaultFxaaPacked! : _pipelineBuffers["packed"]);
                else if (threeDirect)
                    CopyPackedOutput(_defaultFxaaPacked!, _pipelineOutput!.Handle, _pipelineOutput.Width, _pipelineOutput.Height);
                else
                    CopyPipelineOutput();
            }
            else if(pass.Id=="readback-pass")CopyPipelineReadback();else if(pass.Id=="diagnostic-copy-pass")CopyPipelineDiagnostics(shadow);
            if (pass.Id == "transparent-pass")
                RecordCubeAt(_renderViewTargets.Count + 1 + _outputViews.Count, ref draws, ref instanceDraws);
            if (_targetCopies.Count != 0)
            {
                bool mip = pass.Id == "extract-pass" && _targetCopies.ContainsKey(pass.Id);
                if (mip) BeginGpuWork("resolved-mips", statistics: false);
                RecordTargetImages(pass.Id);
                if (mip) EndGpuWork("resolved-mips", -1);
            }
            RecordTransientValidation(pass.Id);
            RecordDevelopmentNonfinite(pass);
            EndGpuWork(pass.Id, passWork);
            if(recordPostQueries&&postQueries.Handle!=0)_vk.CmdWriteTimestamp(_command,PipelineStageFlags.BottomOfPipeBit,postQueries,(uint)i*2+1);
            long passTicks = Stopwatch.GetTimestamp() - recordStart;
            cpu[i] = Stopwatch.GetElapsedTime(0, passTicks).TotalMilliseconds;
            if (commandSetup != 0)
            {
                if (pass.Id is "forward-pass" or "shadow-pass" or "transparent-pass" or VolumeBackground) drawTicks += passTicks;
                else otherPassTicks += passTicks;
            }
        }
        ProfilePipelineDetail("graph-record-barriers", barrierTicks);
        ProfilePipelineDetail("graph-record-draw-passes", drawTicks);
        ProfilePipelineDetail("graph-record-other-passes", otherPassTicks);
        ProfileMark("graph-command-record");
        if(deferredFrame is not null)_deferredFramePendingSubmission=_submitted+1;
        if(input.Overlay is {Quads.Count:>0} imageUi)
        {
            if(!imageFrame&&_recordingGpuFrame is null&&!_splitSharedRecording)Submit();
            draws+=ExecuteUiOverlay(imageUi,imageFrame?publication!.Value.Slot.Attachment!:blitColor?_color:_pipelineOutput!,
                imageFrame||blitColor?ImageLayout.ColorAttachmentOptimal:gpuOnly?ImageLayout.TransferDstOptimal:ImageLayout.TransferSrcOptimal,
                gpuOnly?null:_pipelineReadback,publication);
        }
        else if(publication is {} sharedPublication)
        {
            if (imageFrame) ReleasePresentation(sharedPublication);
            else if (blitColor)
                RecordSharedGpuPublication(sharedPublication, _color.Handle, _color.Width, _color.Height, ImageLayout.ColorAttachmentOptimal);
            else if (!directSharedOutput)
                RecordSharedGpuPublication(sharedPublication,_pipelineOutput!.Handle,_pipelineOutput.Width,_pipelineOutput.Height,ImageLayout.TransferDstOptimal);
            ProfileMark("shared-copy-record");_gpuProfileSubmission=deferredFrame is null?"post-shared-copy":"deferred-frame-shared-copy";SubmitSharedGpuPublication(sharedPublication);
            if (sharedCommandIndex >= 0)
            {
                _lastSharedCommand = sharedCommandIndex;
                _sharedEarlyRecordings++;
                if (earlyOutput) _sharedEarlyOutputPacks++;
                if (sharedPreparation!.UploadUniform)
                {
                    _sharedPreparationCommands[sharedCommandIndex]!.SharedFrameUniformBytes!.CopyTo(_uploadedFrameUniform, 0);
                    _frameUniformUploaded = true;
                    _cpuUniformUploads++;
                }
                else _cpuUniformUploadReuses++;
            }
        }
        else{if(deferredFrame is not null)_gpuProfileSubmission="deferred-frame";Submit();}
        CommitDataTextureCopies();
        _colorTargetsInitialized = true;
        if(_recordingGpuFrame is{} pending)
        {
            var compute = CaptureComputeReuse();
            ScheduleComputeReuse(compute);
            ScheduleTemporalFrame(motionFrame, input.Binding, appearance, appearanceDetails, taaIdentity,
                UsesForwardTaa ? viewInput.Scene.Views : null, rigidMotion, input.Scene.Camera);
            if (RecordingLocalFrame) CommitViewInspections();
            pending.Pipeline = new(temporal, deferredFrame, compute, _scheduledHistoryFrames,
                threeDirect, deferExtraction, displayStart, draws, instanceDraws);
            return null;
        }
        if(_splitSharedRecording&&_pendingSharedFrame is{} split)
        {
            if(gpuOnly&&!diagnostics&&!buildMetadata&&deferredFrame is null&&publication is not null)
            {
                split.Motion = motionFrame;
                split.Completion = SplitCompletion(temporal, threeDirect, deferExtraction, displayStart, graph, cpu,
                    postQueries, draws, instanceDraws, input.Scene.Materials);
                return null;
            }
            Wait();split.Completed=true;
        }
        // Both normal Post and shared Post/copy have completed their owner Fence here.
        RetireDataTextureUploads();
        ValidateGeometryResult();
        CommitViewInspections();
        if(deferredFrame is not null)CompleteDeferredFrameSource(deferredFrame);
        if (CompleteDevelopmentNonfinite(input, graph, publication is not null))
        {
            if (_computeReuse.Count != 0) ResetComputeReuse("development-nonfinite");
        }
        else
        {
            CommitTemporal(temporal, scheduled: false);
            _threeTensorsPending=threeDirect;
            _extractionPending=deferExtraction;
            _displayStart=displayStart;
        }
        ClearScheduledTemporal();ProfileMark("draw-submit-and-fence");if(gpuOnly){ProfileGpuPasses(graph,cpu,postQueries);PartitionFusedPostGpuTimings();}_pipelineFrameAvailable=true;byte[] bytes=gpuOnly?[]:ReadPipelineBuffer(_pipelineReadback!,checked(_pipelineSettings.OutputWidth*_pipelineSettings.OutputHeight*4));ForwardGpuTimestamp[] records=[];var timings=gpuOnly?Array.Empty<ForwardPassTiming>():PipelineTimings(graph,cpu,out records);var s=_pipelineSettings;
        _pipelineDraws=draws;_pipelineInstanceDraws=instanceDraws;
        ulong diagnosticBytes=0;
        if(diagnostics)
        {
#if SHADER_DEVELOPMENT_WORKER
            // Keep the camera that actually went to the rasterizer, including any temporal jitter.
            _diagnosticCamera = input.Scene.Camera;
#endif
            int pixels=checked(s.RenderWidth*s.RenderHeight);diagnosticBytes=(ulong)pixels*(DepthBytes+4)+(ulong)shadowSize*shadowSize*DepthBytes;
            byte[] raw=Readback(diagnosticBytes);_pipelineDepth=Depth(raw.AsSpan(0,pixels*(int)DepthBytes));_pipelineIds=new uint[pixels];
            int idOffset=pixels*(int)DepthBytes;for(int i=0;i<pixels;i++)_pipelineIds[i]=BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(idOffset+i*4,4));
            _pipelineShadow=Depth(raw.AsSpan(idOffset+pixels*4,(int)(shadowSize*shadowSize*DepthBytes)));
            if(_pipelineDepth.Any(v=>!float.IsFinite(v)||v is <0 or >1)||_pipelineShadow.Any(v=>!float.IsFinite(v)||v is <0 or >1))throw new RenderContractException("GPU_DEPTH_INVALID");
        }
        _lastReadbackObservation=new(_frameCopies.ToArray(),(ulong)bytes.Length+diagnosticBytes,_submitted,_completed);
        _activeMaterialIds=input.Scene.Materials.Select(m=>m.Id).ToArray();
        if(!buildMetadata)return null;
        var combined=IsDeferred?MergeDeferredGraph(_deferredCompletedGraph!,graph):graph;
        var publicGraph=combined with{Resources=combined.Resources.ToArray(),Passes=combined.Passes.Select(pass=>pass with{Accesses=pass.Accesses.ToArray(),After=pass.After.ToArray()}).ToArray(),Barriers=combined.Barriers.ToArray(),Lifetimes=combined.Lifetimes.ToArray(),Scope=_transientBufferIds.Count==0?combined.Scope:"Single graphics queue / synchronous frame; explicit logical lifetimes plus native equal-size transient slot reuse. Producer timestamps include inline finite scans; reuse barriers are in ExecutedBarriers."};
        string deferredSubmissionScope=FusedDeferredFrame?"Geometry/Shadow/Lighting/Guides and Post use one completed owner Submit/Fence, including shared copy when integrated; explicit History resets and diagnostics remain separate."
            :_legacyDeferredSubmissions?"Comparison-only serial Source submissions are followed by a separate Post submission.":"Comparison-only batched Geometry/Shadow/Lighting/Guides submission is followed by a separate Post submission.";
        return new(s.RenderWidth,s.RenderHeight,s.OutputWidth,s.OutputHeight,bytes,input.Binding,s,publicGraph,timings,Resources(),gpuOnly?"vulkan-gpu-pipeline":"vulkan-gpu-pipeline-readback",IsDeferred?"Deferred Surface raster / authored HDR / Post / UI; "+deferredSubmissionScope+" Post GPU timestamps and executed-barrier records cover Post and the guide Image copy when declared; Buffer Guide readers omit that copy. Source-stage GPU receipts are recorded separately. No Forward Color/extract execution. Full Console diagnostics copy retained G-buffer depth and exact IDs; the absent legacy shadow plane is explicitly clear-one.":"Opt-in single-queue HDR/effect pipeline; final Color only. Neural, when selected, uses trained FSRCNN Y with bilinear color-difference reconstruction, not upstream bicubic chroma. Console full capture can additionally read same-frame native diagnostics at matching extents. Optional previous-frame cache belongs to this renderer only. Other Targets and physical Present certification remain separate."){ExecutedBarriers=_executedBarriers.ToArray(),GpuTimestamps=records,ModelHash=_neuralModel?.WeightSha256,PostShaderHash=_pipelinePaths!.AuthoredPost?.Manifest.CacheKey};
    }
    /// <summary>Full Console capture from this pipeline, including native diagnostic planes from the same draw.</summary>
    public ForwardFrameCapture CapturePipelineDevelopment(ForwardFrameInput input)
    {
        Own();PipelineDevelopmentShape();var copied=CopyInput(input);ValidatePipelineDevelopmentBinding(copied);var capture=CapturePipelineDevelopmentFrame(copied,true);
        // Reject authored nonfinite results before publishing a candidate or its logical epoch.
        ValidatePipelineFiniteOutputs();
        var provenance=copied.Scene.Instances.Select(i=>new ForwardObjectProvenance(i.ObjectId,i.SourceEntityId,copied.Scene.Meshes[i.MeshIndex].Id,copied.Scene.Materials[i.MaterialIndex].Id,copied.Scene.Meshes[i.MeshIndex].AssetSha256,copied.Scene.Materials[i.MaterialIndex].AssetSha256,copied.Scene.Materials[i.MaterialIndex].SourceSymbol)).ToArray();
        SyncRegistry(copied.Scene);_assetRegistry.MarkUsed(_submitted);_developmentInput=copied;_developmentEpoch=copied.Binding.RenderEpoch;_developmentManifest=copied.Binding.AssetHash;
        var visibility=PipelineGeometryVisibility(copied.Scene);
        var result=new ForwardFrameCapture(capture.OutputWidth,capture.OutputHeight,capture.ColorRgba,_pipelineDepth,_pipelineIds,_pipelineShadow,_depthFormat.ToString(),copied.Binding,copied.Profile,capture.Graph,capture.PassTimings,provenance,visibility.Visible,visibility.Culled,_pipelineDraws,_pipelineInstanceDraws,Resources(),"vulkan-gpu-pipeline-full-readback",IsDeferred?"Matching render/output extents; Deferred Color and actual G-buffer depth/IDs. Legacy ShadowDepth is an explicit clear-one compatibility plane, not an authored lighting shadow map. History is renderer-local and diagnostics do not advance it.":"Matching render/output extents; final pipeline Color and same-frame native depth/IDs/shadow. History is a renderer-local derived cache; saved Plan restoration starts cold. Diagnostics reuse the last matching draw without advancing History. Neural Console restore and physical Present certification remain separate."){ExecutedBarriers=capture.ExecutedBarriers,GpuTimestamps=capture.GpuTimestamps,Submissions=SubmissionLedger(),NativeBindings=NativeBindings(copied.Scene)};
        _developmentFrame=result;return CopyCapture(result);
    }
    public ForwardColorCapture CapturePipelineDevelopmentPreview(ForwardFrameInput input)
    {
        Own();PipelineDevelopmentShape();if(_developmentFrame is null)throw new RenderContractException("RELOAD_PREVIEW_NOT_READY");
        var copied=CopyInput(input);ValidatePipelineDevelopmentBinding(copied);var capture=CopyPipelineCapture(CapturePipelineDevelopmentFrame(copied,false));_developmentInput=copied;SyncRegistry(copied.Scene);_assetRegistry.MarkUsed(_submitted);
        var visibility=PipelineGeometryVisibility(copied.Scene);
        return new(capture.OutputWidth,capture.OutputHeight,capture.ColorRgba,copied.Binding,copied.Profile,capture.Graph,capture.PassTimings,visibility.Visible,visibility.Culled,_pipelineDraws,_pipelineInstanceDraws,Resources(),LastReadbackObservation()!,capture.Origin,capture.Scope){ExecutedBarriers=capture.ExecutedBarriers,GpuTimestamps=capture.GpuTimestamps};
    }
    private static PipelineFrameCapture CopyPipelineCapture(PipelineFrameCapture frame)=>frame with{
        ColorRgba=frame.ColorRgba.ToArray(),Graph=frame.Graph with{Resources=frame.Graph.Resources.ToArray(),Passes=frame.Graph.Passes.Select(p=>p with{Accesses=p.Accesses.ToArray(),After=p.After.ToArray()}).ToArray(),Barriers=frame.Graph.Barriers.ToArray(),Lifetimes=frame.Graph.Lifetimes.ToArray()},
        PassTimings=frame.PassTimings.ToArray(),ExecutedBarriers=frame.ExecutedBarriers.ToArray(),GpuTimestamps=frame.GpuTimestamps.ToArray()};
    // Canonical full and preview envelopes differ even for the same rendered state. Validate assets
    // before this comparison, then reuse only when every dynamic drawing input and binding identity match.
    private bool SameDevelopmentDrawing(ForwardFrameInput input)
    {
        var old=_pipelineRetainedInput??_developmentInput;
        return _pipelineDevelopmentCapture is not null&&old is not null&&input.Binding.RunId==old.Binding.RunId&&input.Binding.BuildHash==old.Binding.BuildHash
            &&input.Binding.Tick==old.Binding.Tick&&input.Binding.SimEpoch==old.Binding.SimEpoch&&input.Binding.RenderEpoch==old.Binding.RenderEpoch&&input.Binding.AssetHash==old.Binding.AssetHash
            &&input.Profile==old.Profile&&input.ShadowEnabled==old.ShadowEnabled&&input.Instanced==old.Instanced&&input.Ui.SequenceEqual(old.Ui)&&ReferenceEquals(input.Overlay,old.Overlay)
            &&input.TemporalResetReason==old.TemporalResetReason
            &&input.Scene.Camera==old.Scene.Camera&&input.Scene.DirectionalShadowSelectionCamera==old.Scene.DirectionalShadowSelectionCamera&&input.Scene.Instances.SequenceEqual(old.Scene.Instances)
            &&input.Scene.Materials.Length==old.Scene.Materials.Length&&input.Scene.Materials.Select(material=>material.Blend).SequenceEqual(old.Scene.Materials.Select(material=>material.Blend))&&input.Scene.Materials.Select(MaterialValueHash).SequenceEqual(old.Scene.Materials.Select(MaterialValueHash));
    }
    private PipelineFrameCapture CapturePipelineDevelopmentFrame(ForwardFrameInput input,bool diagnostics)
    {
        // Invalid View candidates must not reset a warm history or discard the retained frame.
        ValidateMaterialPrograms(input.Scene);_=ValidateColorView(input.Scene.Camera);ValidateMotionInput(input);
        if(_colorHistories.Count==0&&!_usesMotion)
        {
            var frame=CapturePipelineCore(input,diagnostics&&!IsDeferred);
            return diagnostics&&IsDeferred?ReadDeferredPipelineDevelopmentDiagnostics(input,frame):frame;
        }
        if(SameDevelopmentDrawing(input))
        {
            if(diagnostics&&_pipelineDevelopmentNeedsDiagnostics)
            {
                _pipelineDevelopmentCapture=ReadPipelineDevelopmentDiagnostics(input,_pipelineDevelopmentCapture!);
                _pipelineDevelopmentNeedsDiagnostics=false;
            }
            return _pipelineDevelopmentCapture! with{Binding=input.Binding,Resources=Resources()};
        }
        var capture=CapturePipelineCore(input,diagnostics&&!IsDeferred);
        if(diagnostics&&IsDeferred)capture=ReadDeferredPipelineDevelopmentDiagnostics(input,capture);
        _pipelineDevelopmentCapture=capture;_pipelineDevelopmentNeedsDiagnostics=!diagnostics;return capture;
    }
    private PipelineFrameCapture ReadPipelineDevelopmentDiagnostics(ForwardFrameInput input,PipelineFrameCapture previous)
    {
        if(IsDeferred)return ReadDeferredPipelineDevelopmentDiagnostics(input,previous);
        Wait();EnsureForwardReadbackCapacity();var shadow=_shadows[input.Profile=="Desktop"?512u:128u];
        // Imported attachments retain the layouts/accesses from the completed preview draw.
        // This graph copies that frame; it contains no draw/dispatch/history store or swap.
        string Last(string id)=>previous.Graph.Passes.SelectMany(p=>p.Accesses).Last(a=>a.ResourceId==id).Access;
        var graph=RenderGraphCompiler.Compile(new(
            previous.Graph.Resources.Where(r=>r.Id is "output" or "depth" or "objectId" or "shadow").Select(r=>r with{Imported=true,InitialAccess=Last(r.Id)}).Concat(new GraphResource[]{new("pipeline-readback","buffer","packed",false,null),new("diagnostic-readback","buffer","packed",false,null)}).ToArray(),
            [new("readback-pass","Retained final RGBA8",[new("output","transfer-read"),new("pipeline-readback","transfer-write")],[],"ForwardRenderer.CopyPipelineReadback",""),
             new("diagnostic-copy-pass","Retained native depth/IDs/shadow",[new("depth","transfer-read"),new("objectId","transfer-read"),new("shadow","transfer-read"),new("diagnostic-readback","transfer-write")],["readback-pass"],"ForwardRenderer.CopyPipelineDiagnostics",""),
             new("host-pass","Completed diagnostic copy fence",[new("pipeline-readback","host-read"),new("diagnostic-readback","host-read")],[],"ForwardRenderer.ReadPipelineDevelopmentDiagnostics","")]));
        _executedBarriers.Clear();_frameCopies.Clear();var timings=new List<ForwardPassTiming>();Begin();
        foreach(var pass in graph.Passes)
        {
            var watch=Stopwatch.StartNew();foreach(var barrier in graph.Barriers.Where(b=>b.BeforePass==pass.Id))ApplyPipelineBarrier(barrier,shadow);
            if(pass.Id=="readback-pass")CopyPipelineReadback();else if(pass.Id=="diagnostic-copy-pass")CopyPipelineDiagnostics(shadow);
            timings.Add(new(pass.Id,watch.Elapsed.TotalMilliseconds,null,"diagnostic-copy-only"));
        }
        Submit();var settings=_pipelineSettings!;byte[] color=ReadPipelineBuffer(_pipelineReadback!,checked(settings.OutputWidth*settings.OutputHeight*4));
        ulong pixels=(ulong)settings.RenderWidth*(uint)settings.RenderHeight,diagnosticBytes=pixels*(DepthBytes+4)+(ulong)shadow.Image.Width*shadow.Image.Height*DepthBytes;
        byte[] raw=Readback(diagnosticBytes);_pipelineDepth=Depth(raw.AsSpan(0,checked((int)(pixels*DepthBytes))));_pipelineIds=new uint[checked((int)pixels)];int offset=checked((int)(pixels*DepthBytes));
        for(int i=0;i<_pipelineIds.Length;i++)_pipelineIds[i]=BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(offset+i*4,4));
        _pipelineShadow=Depth(raw.AsSpan(checked(offset+(int)pixels*4)));
        if(_pipelineDepth.Any(v=>!float.IsFinite(v)||v is <0 or >1)||_pipelineShadow.Any(v=>!float.IsFinite(v)||v is <0 or >1))throw new RenderContractException("GPU_DEPTH_INVALID");
        _lastReadbackObservation=new(_frameCopies.ToArray(),(ulong)color.Length+diagnosticBytes,_submitted,_completed);
        return previous with{ColorRgba=color,Binding=input.Binding,Graph=graph,PassTimings=timings.ToArray(),Resources=Resources(),ExecutedBarriers=_executedBarriers.ToArray(),GpuTimestamps=[],Origin="vulkan-gpu-pipeline-retained-frame-diagnostics"};
    }
    private void PipelineDevelopmentShape()
    {if(_pipelineSettings is null||_neuralModel is not null||_pipelineSettings.RenderWidth!=_pipelineSettings.OutputWidth||_pipelineSettings.RenderHeight!=_pipelineSettings.OutputHeight)throw new RenderContractException("DEV_PIPELINE_EXTENT");}
    private void ValidatePipelineDevelopmentBinding(ForwardFrameInput input)
    {ForwardFrameValidation.Validate(input);ValidateMaterialPrograms(input.Scene);if(_pipelineRetainedInput is{}retained)ValidateSameAssets(retained.Scene,input.Scene);if(_developmentInput is not null){if(input.Binding.RenderEpoch!=_developmentEpoch||input.Binding.AssetHash!=_developmentManifest)throw new RenderContractException("RELOAD_BINDING_EPOCH");ValidateSameAssets(_developmentInput.Scene,input.Scene);}}
    private void CopyPipelineDiagnostics(ShadowTarget shadow)
    {
        ulong pixels=(ulong)_renderWidth*_renderHeight;
        Copy("depth",_depth,0,pixels*DepthBytes);Copy("objectId",_ids,pixels*DepthBytes,pixels*4);Copy("shadow",shadow.Image,pixels*(DepthBytes+4),(ulong)shadow.Image.Width*shadow.Image.Height*DepthBytes);
    }
    private void WritePipelineUi(UiQuad[] ui)
    {
        int required=checked(ui.Length*32);
        if(required>_pipelineUiBytes.Length)
        {
            if (ActiveDeviceBudget is null)
                throw new RenderContractException("FRAME_PROFILE",
                    $"Pipeline color UI quads={ui.Length}, buffer capacity={_pipelineUiBytes.Length / 32}. Reduce the quad count or use a compatible DeviceBudget pipeline. {RenderBudgetPipelineDiagnostics.SkeletonDeclaration}");
            var candidate=Buffer((ulong)required,BufferUsageFlags.StorageBufferBit);
            try{var staging=new byte[required];BudgetManagedFrameScratchDelta(required-_pipelineUiBytes.Length);var old=_pipelineUi;_pipelineUi=candidate;_pipelineUiBytes=staging;RefreshSceneBufferDescriptors();if(old is not null)Free(old);}
            catch{Free(candidate);throw;}
        }
        _pipelineUiCount=checked((uint)ui.Length);
        PackPipelineUi(ui, _pipelineUiBytes);
        if(ui.Length>0)Write(_pipelineUi!,_pipelineUiBytes.AsSpan(0,ui.Length*32));
    }

    private static void PackPipelineUi(ReadOnlySpan<UiQuad> ui, Span<byte> packed)
    {
        var values = MemoryMarshal.Cast<byte, float>(packed);
        for (int i = 0; i < ui.Length; i++)
        {
            var quad = ui[i];
            int offset = i * 8;
            values[offset] = quad.X;
            values[offset + 1] = quad.Y;
            values[offset + 2] = quad.Width;
            values[offset + 3] = quad.Height;
            Vector(values, offset + 4, quad.ColorLinear);
        }
    }

    private static (int Width, int Height)? BufferExtent(ColorPipelinePlan? plan, string output, RenderPipelineSettings settings)
    {
        if (plan is null) return null;
        for (int i = 0; i < plan.Buffers.Count; i++)
            if (plan.Buffers[i].Resource == output)
                return plan.Buffers[i].Extent.Resolve(settings.RenderWidth, settings.RenderHeight);
        return null;
    }

    private static RenderImageDefinition PackingImage(ColorPipelinePlan plan, string id)
        => plan.Images.Single(image => ImagePackingPass(image.Id) == id);

    private static RenderStorageBufferDefinition PackedOutput(ColorPipelinePlan plan, string output)
        => plan.Buffers.Single(buffer => buffer.Resource == output);

    private void DispatchEffect(EffectStep step,uint uiCount,DescriptorSet? preparedSet=null,SharedGpuPublication? display=null,bool sceneImage=false)
    {
        var s=_pipelineSettings!;bool spatial=step.Mode==4&&(UsesFsr1Upscale||UsesNisUpscale)||IsCompactPack(step);bool rcas=UsesFsr1Upscale&&step.Id=="scale-pass";bool displayExtent=_displayExtentPasses.Contains(step.Id);bool output=displayExtent || step.Mode is 4 or 5;var extent=step.ResizedExtent??BufferExtent(_pipelinePaths?.ColorPipeline, step.Output, s)??(output?s.OutputWidth:s.RenderWidth,output?s.OutputHeight:s.RenderHeight);if(step.Mode==8){var image=PackingImage(_pipelinePaths!.ColorPipeline!, step.Id);extent=image.Extent.Resolve(s.RenderWidth,s.RenderHeight);}var p=new EffectParameters{Width=(uint)(displayExtent||step.Mode==5||rcas?s.OutputWidth:s.RenderWidth),Height=(uint)(displayExtent||step.Mode==5||rcas?s.OutputHeight:s.RenderHeight),OutWidth=(uint)extent.Item1,OutHeight=(uint)extent.Item2,Mode=display.HasValue?ColorShaderAuthoring.DisplayImageMode:step.Id==_displayPackPass?ColorShaderAuthoring.DisplayPackMode:rcas?5u:step.Mode,UiCount=uiCount,Pad2=spatial?(UsesFsr1Upscale?2f*(1f-_pipelinePaths!.PresentationSharpness):_pipelinePaths!.PresentationSharpness):0f,Pad0=step.Mode==8?(uint)PackingImage(_pipelinePaths!.ColorPipeline!, step.Id).Format:step.Custom?.Kind=="compute"&&ComputeShaderAuthoring.UsesPackedBuffers(step.Custom.Shader!.Manifest.BindingAbi)?(uint)(PackedOutput(_pipelinePaths!.ColorPipeline!, step.Output).Format):0,Pad1=step.Mode==4&&(s.RenderWidth!=s.OutputWidth||s.RenderHeight!=s.OutputHeight)?(step.Id==DisplayHdrUpscalePass?1u:_pipelinePaths?.PresentationUpscale is {} u?(u==RenderSpatialUpscale.EdgeAware?2u:1u):0u):0u,Threshold=s.BloomThreshold,Intensity=s.BloomIntensity,Exposure=s.Exposure,Contrast=s.Contrast,Saturation=s.Saturation};DescriptorSet set=preparedSet??FrameEffectSet(step.Id);
        if (sceneImage) p.Mode = ColorShaderAuthoring.DisplaySceneMode;
        if (step.Custom?.Shader?.UsesFragmentStage == true)
        {
            var fragmentLayout = _colorLayouts[step.Id];
            if (step.Custom.Shader.HasDisplayImage) BindDisplayImage(fragmentLayout, display, PipelineBindPoint.Graphics);
            DrawFullscreen(_colorPipelines[step.Id], fragmentLayout, set, p, _fullscreenTargets.GetValueOrDefault(step.Id));
            if (step.Custom.Shader.Program.NumericTarget.MipFilter is TextureMipFilter.Nearest or TextureMipFilter.Linear)
                RecordNumericMips(_pipelineBuffers[step.Output], fragmentLayout, p.OutWidth, p.OutHeight, _colorPipelines[step.Id], set);
            return;
        }
        _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,spatial?_spatialPipeline:step.Mode==8?_imagePackingPipeline:_colorPipelines.TryGetValue(step.Id,out var custom)?custom:step.Mode==2&&_authoredPostPipeline.Handle!=0?_authoredPostPipeline:_effectPipeline);var layout=_colorLayouts.GetValueOrDefault(step.Id,_effectLayout);_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,layout,0,1,in set,0,null);
        if (step.Custom?.Shader?.HasDisplayImage == true) BindDisplayImage(layout, display);
        _vk.CmdPushConstants(_command,layout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(EffectParameters),&p);BudgetDispatch(_command,UsesNisUpscale&&spatial?(p.OutWidth+31)/32:(p.OutWidth+7)/8,UsesNisUpscale&&spatial?(p.OutHeight+23)/24:(p.OutHeight+7)/8,1);
        if (step.Custom?.Shader?.Program.NumericTarget.MipFilter is TextureMipFilter.Nearest or TextureMipFilter.Linear)
            RecordNumericMips(_pipelineBuffers[step.Output], layout, p.OutWidth, p.OutHeight);
    }
    private bool RecordGeneralCopy(string id)
    {
        EffectStep? step = null;
        foreach (var s in _effectSteps)
            if (s.Id==id&&s.Mode==7) { step = s; break; }
        if(step is null)return false;
        var source=_pipelineBuffers[step.Input];var destination=_pipelineBuffers[step.Output];if(source.Bytes!=destination.Bytes)throw new RenderContractException("RENDER_BUFFER_COPY_EXTENT");
        var copy=new BufferCopy(0,0,source.Bytes);_vk.CmdCopyBuffer(_command,source.Handle,destination.Handle,1,in copy);return true;
    }
    private void CopyPipelineOutput()
        => CopyPackedOutput(_pipelineBuffers["packed"], _pipelineOutput!.Handle, _pipelineOutput.Width, _pipelineOutput.Height);

    private void CopyPackedOutput(NativeBuffer packed, Image output, uint width, uint height)
    {
        var copy = new BufferImageCopy { ImageSubresource = new(ImageAspectFlags.ColorBit,0,0,1), ImageExtent = new(width,height,1) };
        _vk.CmdCopyBufferToImage(_command, packed.Handle, output, ImageLayout.TransferDstOptimal, 1, in copy);
    }
    private void EnsurePipelineOutput()
    {
        var settings = _pipelineSettings!;
        _pipelineOutput ??= Image((uint)settings.OutputWidth, (uint)settings.OutputHeight, Format.R8G8B8A8Unorm,
            ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit |
                (_overlayShaderPaths is not null ? ImageUsageFlags.ColorAttachmentBit : 0),
            ImageAspectFlags.ColorBit, mutableSrgb: _overlayShaderPaths is not null,
            recoverable: HasLocalSlots, memoryKind: RenderMemoryKind.EngineTargets);
    }

    private void EnsurePipelineReadbackCapacity()
    {
        ulong bytes=checked((ulong)_pipelineSettings!.OutputWidth*(uint)_pipelineSettings.OutputHeight*4);
        if (_pipelineReadback is { } current && current.Bytes >= bytes) return;
        var replacement = Buffer(bytes, BufferUsageFlags.TransferDstBit);
        if (_pipelineReadback is { } previous) Free(previous);
        _pipelineReadback = replacement;
    }

    private void EnsureForwardReadbackCapacity()
    {
        _readback ??= Buffer(CompactDeferredAllocations ? 16u :
            (ulong)_renderWidth * _renderHeight * (8 + DepthBytes) + 512 * 512 * DepthBytes,
            BufferUsageFlags.TransferDstBit);
    }
    private void EnsureDeferredDiagnosticCapacity()
    {
        ulong bytes=checked((ulong)_renderWidth*_renderHeight*(DepthBytes+4));
        if (_readback is { } current && current.Bytes >= bytes) return;
        var replacement = Buffer(bytes, BufferUsageFlags.TransferDstBit);
        if (_readback is { } previous) Free(previous);
        _readback = replacement;
    }
    private string MainHdrGraphFormat => HdrAttachmentFormat switch
    {
        Format.R16G16B16A16Sfloat => "RGBA16_SFLOAT",
        Format.R8G8B8A8Unorm => "RGBA8_UNORM",
        _ => "RGBA32_SFLOAT"
    };

    private void CopyPipelineReadback(){_frameCopies.Add(new("output",0,(ulong)_pipelineSettings!.OutputWidth*(uint)_pipelineSettings.OutputHeight*4));var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_pipelineOutput!.Width,_pipelineOutput.Height,1)};_vk.CmdCopyImageToBuffer(_command,_pipelineOutput.Handle,ImageLayout.TransferSrcOptimal,_pipelineReadback!.Handle,1,in copy);}
    private void ReadPipelineBuffer(NativeBuffer buffer,Span<byte> target){void* mapped=null;Check(_vk.MapMemory(_device,buffer.Memory,0,(ulong)target.Length,0,ref mapped),"MapPipelineReadback");try{new ReadOnlySpan<byte>(mapped,target.Length).CopyTo(target);}finally{_vk.UnmapMemory(_device,buffer.Memory);}}
    private byte[] ReadPipelineBuffer(NativeBuffer buffer,int length){void* mapped=null;Check(_vk.MapMemory(_device,buffer.Memory,0,(ulong)length,0,ref mapped),"MapPipelineReadback");try{return new ReadOnlySpan<byte>(mapped,length).ToArray();}finally{_vk.UnmapMemory(_device,buffer.Memory);}}
    /// <summary>Explicit, allocating diagnostic export after a capture. Never used by the normal GPU pass chain.</summary>
    public float[] ReadPipelineTensor(string id)
    {
        Own();
        string resource = id == "scaled" ? _nativeSizeOutputPackInput ?? id : id;
        if(_pipelinePaths?.ColorPipeline?.Buffers.Any(b=>b.Resource==resource&&b.Lifetime==RenderResourceLifetime.FrameTransient)==true)throw new RenderContractException("PIPELINE_RESOURCE_TRANSIENT: "+id);
        if (_dataTexturesByResource.GetValueOrDefault(resource) is { Destination: null } texture)
        {
            if (!_pipelineFrameAvailable) throw new RenderContractException("PIPELINE_NO_FRAME");
            Wait();
            // An image-only declaration still has an exact CPU numeric payload for diagnostics.
            _pipelineTensorReadbackObservation = new([], 0, _submitted, _completed);
            return texture.SubmittedEncoded is { } encoded
                ? DecodeColorTensor(encoded, IsHalfTensor(resource))
                : texture.SubmittedValues!.ToArray();
        }
        if(_pipelineGraph is null||id is "dummy" or "packed"||UsesCompactUpscale&&id=="fsr-easu"||id.StartsWith("image-packing-buffer-",StringComparison.Ordinal)||_colorUniformIds.Contains(resource)||_historyBufferIds.Contains(resource)||!_pipelineBuffers.ContainsKey(resource))throw new RenderContractException("PIPELINE_TENSOR_ID");
        if(!_pipelineFrameAvailable)throw new RenderContractException("PIPELINE_NO_FRAME");
        RequireEffectOutputs();
        EnsureThreeDisplayTensors();
        return ReadColorTensor(_pipelineBuffers[resource],id);
    }
    // Candidate validation must include transient and packing buffers without exposing them as public retained resources.
    internal float[] ReadPipelineCandidateOutput(ColorPassDefinition pass,string? outputResource=null)
    {
        Own();if(!_pipelineFrameAvailable)throw new RenderContractException("PIPELINE_NO_FRAME");
        RequireEffectOutputs();
        EnsureThreeDisplayTensors();
        string id=outputResource??PipelineCandidateOutputResource(pass);
        if(!PipelineCandidateOutputResources(pass).Contains(id,StringComparer.Ordinal))throw new RenderContractException("PIPELINE_TENSOR_ID");
        if(_inlineTransientValidationIds.Contains(id)){ValidateTransientFiniteOutputs();return [];}
        return ReadColorTensor(_pipelineBuffers[id],id);
    }
    internal string PipelineCandidateOutputResource(ColorPassDefinition pass)
        =>pass.Kind=="image"?ImagePackingResource(_pipelinePaths!.ColorPipeline!.Images.Single(i=>i.Resource==pass.Output).Id):pass.Output;
    internal string[] PipelineCandidateOutputResources(ColorPassDefinition pass)=>pass.Kind=="image"?[PipelineCandidateOutputResource(pass)]:pass.OutputResources;
    internal bool IsInlinePipelineFiniteOutput(string resource) => _inlineTransientValidationIds.Contains(resource);
    /// <summary>Explicit candidate diagnostic. Uses the owned all-float GPU validator when present; old products retain the complete CPU scan.</summary>
    private float[]? _finiteValidationScratch;
    private RenderContractException PipelineNonfiniteError(string id)
    {
        if(id=="extracted"&&!IsDeferred)return MaterialNonfiniteError("PIPELINE_NONFINITE_RESULT: resource=extracted");
        string? detail=(UsesFsr1Upscale||UsesNisUpscale)&&(id is "fsr-easu" or "scaled")
            ?"FSR1/NIS requires finite display-referred sRGB RGB values in [0,1]; an invalid input or nonfinite spatial output was detected."
            :null;
        if (_pipelinePaths?.ColorPipeline?.Passes.FirstOrDefault(p => p.Output == id)?.Shader?.Program.GlslPassSource is {} source)
            detail = $"GLSL pass output at {source.File}:{source.Line}:{source.Column}. Inspect the GLSL source map with ShaderNumericChecks.PerNode for intermediate values.";
        return new RenderContractException("PIPELINE_NONFINITE_RESULT: resource="+id,detail);
    }
    public void ValidatePipelineFiniteOutputs()
    {
        Own(); if (!_pipelineFrameAvailable) throw new RenderContractException("PIPELINE_NO_FRAME");
        RequireEffectOutputs();
        EnsureThreeDisplayTensors();
        if (TryValidateOwnedPipelineFiniteOutputs(out var invalid))
        { if (invalid is not null) throw PipelineNonfiniteError(invalid); return; }
        long began = Stopwatch.GetTimestamp(), submitted = _submitted, mappedBytes = 0; int resources = 0; string? code = null;
        try
        {
        bool readInline = _transientBufferIds.Count != 0 && !_transientValidationRead;
        try { ValidateTransientFiniteOutputs(); }
        finally { if (readInline && _transientValidationRead) mappedBytes += (long)FiniteValidationFlagBytes; }
        var ids = FiniteOutputIds();
        foreach (string id in ids.Distinct(StringComparer.Ordinal))
        {
            resources++;
            if(_inlineTransientValidationIds.Contains(id))continue;
            if (IsHalfTensor(id))
            {
                mappedBytes += checked((long)_pipelineBuffers[id].Bytes);
                ValidateHalfTensor(id);
                continue;
            }
            var source = _pipelineBuffers[id]; var staging = CopyColorTensorToStaging(source, id);
            void* pointer = null; Check(_vk.MapMemory(_device, staging.Memory, 0, source.Bytes, 0, ref pointer), "ValidatePipelineFiniteMap");
            mappedBytes += checked((long)source.Bytes);
            try
            {
                var values = new ReadOnlySpan<float>(pointer, checked((int)(source.Bytes / sizeof(float))));
                // HOST_VISIBLE/COHERENT staging need not be HOST_CACHED. Bulk copy before scalar inspection;
                // reading one float at a time directly from that mapping is extremely slow on discrete GPUs.
                var scratch = (_finiteValidationScratch ??= new float[65536]).AsSpan();
                for (int offset = 0; offset < values.Length; offset += scratch.Length)
                {
                    var chunk = scratch[..Math.Min(scratch.Length, values.Length - offset)];
                    values.Slice(offset, chunk.Length).CopyTo(chunk);
                    foreach (float value in chunk) if (!float.IsFinite(value)) throw PipelineNonfiniteError(id);
                }
            }
            finally { _vk.UnmapMemory(_device, staging.Memory); }
        }
        }
        catch (Exception error) { code = error is RenderContractException contract ? contract.Code : error.GetType().Name; throw; }
        finally { RecordFiniteValidation("cpu-fullscan", resources, mappedBytes, began, submitted, code); }
    }
    private float[] ReadColorTensor(NativeBuffer source,string id)
    {
        var staging = CopyColorTensorToStaging(source, id);
        byte[] bytes = ReadPipelineBuffer(staging, checked((int)source.Bytes));
        return DecodeColorTensor(bytes, IsHalfTensor(id));
    }
    private static float[] DecodeColorTensor(ReadOnlySpan<byte> bytes, bool half)
    {
        if (half)
        {
            var packed = MemoryMarshal.Cast<byte,Half>(bytes);
            var result = new float[packed.Length];
            for (int i = 0; i < result.Length; i++) result[i] = (float)packed[i];
            return result;
        }
        return MemoryMarshal.Cast<byte,float>(bytes).ToArray();
    }
    private NativeBuffer CopyColorTensorToStaging(NativeBuffer source,string id)
    {
        Wait();
        var staging=EnsureTensorReadback(source.Bytes);
        Begin();
        var readable=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.MemoryWriteBit|AccessFlags.MemoryReadBit,DstAccessMask=AccessFlags.TransferReadBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=source.Handle,Size=source.Bytes};
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,0,0,null,1,in readable,0,null);
        var copy=new BufferCopy(0,0,source.Bytes);_vk.CmdCopyBuffer(_command,source.Handle,staging.Handle,1,in copy);
        var mapped=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=staging.Handle,Size=source.Bytes};
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,in mapped,0,null);
        Submit();
        _pipelineTensorReadbackObservation=new([new(id,0,source.Bytes)],source.Bytes,_submitted,_completed);
        return staging;
    }
    // Cache only immutable observations. The Vulkan barrier itself is always
    // recorded. A new plan, handle, stage, access or operation needs a new receipt.
    // Two immutable observations per position allow the handles of local
    // slots and ping-pong history buffers to alternate without churn.
    private readonly List<(ForwardBarrierExecution Current, ForwardBarrierExecution? Other)> _barrierReceipts = [];
    private void NoteBarrier(GraphBarrier plan, ulong image, ulong buffer, uint source, uint destination,
        uint sourceAccess, uint destinationAccess, string execution)
    {
        bool Matches(ForwardBarrierExecution prior) =>
            ReferenceEquals(prior.Plan, plan) && prior.ImageHandle == image && prior.BufferHandle == buffer &&
            prior.SourceStage == source && prior.DestinationStage == destination && prior.SourceAccess == sourceAccess &&
            prior.DestinationAccess == destinationAccess && prior.Execution == execution;

        int index = _executedBarriers.Count;
        ForwardBarrierExecution? last = null;
        if (index < _barrierReceipts.Count)
        {
            var pair = _barrierReceipts[index];
            if (Matches(pair.Current)) { _executedBarriers.Add(pair.Current); return; }
            if (pair.Other is { } other && Matches(other))
            {
                _barrierReceipts[index] = (other, pair.Current);
                _executedBarriers.Add(other);
                return;
            }
            last = pair.Current;
        }
        var receipt = new ForwardBarrierExecution(plan, image, buffer, source, destination, sourceAccess, destinationAccess, execution);
        if (index < _barrierReceipts.Count) _barrierReceipts[index] = (receipt, last);
        else if (index == _barrierReceipts.Count) _barrierReceipts.Add((receipt, null));
        _executedBarriers.Add(receipt);
    }

    private void ApplyPipelineBarrier(GraphBarrier b,ShadowTarget shadow,NativeBuffer? preparedUi=null)
    {
        // The attachment's subpass dependencies cover the real image edge.
        if (_screenImages.Count != 0 && (_activeColorSchedule is null && _screenImages.Contains(b.ResourceId) ||
            _bounceTokens.Contains(b.ResourceId))) return;
        if (b.ResourceId == "fxaa-packed" && _defaultFxaaPacked is not null) { Apply(b, shadow); return; }
        // Three image uploads already transition the real sampled subresources in
        // RecordThreeImageCopies. Keep the logical DataTexture edge in graph receipts.
        if (_threeDataImages.Count != 0 &&
            _dataTexturesByResource.GetValueOrDefault(b.ResourceId) is { Destination: null }) return;
        if (b.ResourceId == VolumeBackground) { ApplyVolumeBarrier(b); return; }
        if(ApplyPremultipliedLayerBarrier(b))return;
        if(ApplyDeferredGuideBarrier(b))return;
        if(ApplyDirectionalShadowBarrier(b))return;
        if(b.ResourceId is "transparent-motion" or "transparent-guide" or "transparent-coverage" or "transparent-color"){Apply(b,shadow);return;}
        if(b.ResourceId is "shadow" or LocalShadowResource or "depth" or "objectId" or "surface-data" or "opaque-color" or "opaque-depth" or "opaque-color-copy" or "transmission-depth" or "transmission-depth-copy"){Apply(b,shadow);return;}
        PipelineStageFlags src=EffectStage(b.SourceStage),dst=EffectStage(b.DestinationStage);AccessFlags sa=b.SourceMask=="shader-write"?AccessFlags.ShaderWriteBit:b.SourceMask=="host-write"?AccessFlags.HostWriteBit:Mask(b.SourceMask),da=b.DestinationMask=="shader-write"?AccessFlags.ShaderWriteBit:Mask(b.DestinationMask);
        if (_samples is not null && b.ResourceId == "color" && b.BeforePass == "extract-pass")
            dst |= SampleReader;
        if(b.ResourceId is "color" or "output"||_colorSampleImages.ContainsKey(b.ResourceId)||_authoredImages.ContainsKey(b.ResourceId)||_deferredAttachmentImages.ContainsKey(b.ResourceId)){var image=b.ResourceId=="color"?_color:b.ResourceId=="output"?_pipelineOutput!:_deferredAttachmentImages.GetValueOrDefault(b.ResourceId)??_authoredImages.GetValueOrDefault(b.ResourceId)??_colorSampleImages[b.ResourceId];Transition(image,Layout(b.OldLayout),Layout(b.NewLayout),src,dst,sa,da);NoteBarrier(b,image.Handle.Handle,0,(uint)src,(uint)dst,(uint)sa,(uint)da,"vkCmdPipelineBarrier-image");return;}
        NativeBuffer buffer=b.ResourceId=="diagnostic-readback"?_readback:b.ResourceId=="pipeline-readback"?_pipelineReadback!:b.ResourceId=="ui"?preparedUi??_pipelineUi!:b.ResourceId=="model-weights"?_neuralWeights!:_pipelineBuffers[b.ResourceId];var barrier=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=sa,DstAccessMask=da,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=buffer.Handle,Offset=0,Size=buffer.Bytes};_vk.CmdPipelineBarrier(_command,src,dst,0,0,null,1,in barrier,0,null);NoteBarrier(b,0,buffer.Handle.Handle,(uint)src,(uint)dst,(uint)sa,(uint)da,"vkCmdPipelineBarrier-buffer");
    }
    private ForwardPassTiming[] PipelineTimings(CompiledRenderGraph graph,double[] cpu,out ForwardGpuTimestamp[] records)
    {
        int count=graph.Passes.Length;records=new ForwardGpuTimestamp[count];var result=new ForwardPassTiming[count];int tickCount=checked(count*2);ulong[]? rented=null;Span<ulong> tickSpan=tickCount<=256?stackalloc ulong[tickCount]:(rented=System.Buffers.ArrayPool<ulong>.Shared.Rent(tickCount)).AsSpan(0,tickCount);try{fixed(ulong* ticks=tickSpan){int? status=null;if(_pipelineQueries.Handle!=0){var query=_vk.GetQueryPoolResults(_device,_pipelineQueries,0,checked((uint)tickCount),checked((nuint)count*16),ticks,8,QueryResultFlags.Result64Bit);if(query==Result.ErrorDeviceLost)Check(query,"PipelineTimestampQuery");status=(int)query;}
        ulong mask=_timestampBits==64?ulong.MaxValue:_timestampBits==0?0:(1UL<<(int)_timestampBits)-1;for(int i=0;i<count;i++){double? ms=status==(int)Result.Success?((ticks[i*2+1]-ticks[i*2])&mask)*_timestampPeriod/1_000_000.0:null;records[i]=new(graph.Passes[i].Id,_pipelineQueries.Handle,(uint)i*2,(uint)i*2+1,status==(int)Result.Success?ticks[i*2]:null,status==(int)Result.Success?ticks[i*2+1]:null,_timestampPeriod,_timestampBits,status);result[i]=new(graph.Passes[i].Id,cpu[i],ms,ms is null?"GPU timestamp unavailable; CPU recording time is separate.":null);}return result;}}finally{if(rented is not null)System.Buffers.ArrayPool<ulong>.Shared.Return(rented);}
    }
    private void DestroyRenderPipeline()
    {
        DestroySampleTargets();
        _barrierReceipts.Clear();_taaUniformAppearance.Clear();_taaUniformLayoutStale.Clear();_uniformPreparation.Clear();_colorUniformValues.Clear();_uniformShadowValidation=null;
        DestroyDeferredSourceFrame();
        DestroyGeometryCompute();
        _materialSourceGraphs.Clear();
        DestroyDevelopmentNonfinite();
#if SHADER_DEVELOPMENT_WORKER
        DestroyProductPacingOutputPack();
#endif
        DestroyFiniteValidationResources();
        foreach (var (id, pipeline) in _colorPipelines)
        {
#if SHADER_DEVELOPMENT_WORKER
            if (_developmentBorrowedColorPipelines.Contains(id)) continue;
#endif
            _vk.DestroyPipeline(_device, pipeline, null);
            Destroyed();
        }
        _colorPipelines.Clear();
        DestroyFullscreenPass();
        foreach(var layout in _colorLayouts.Values){_vk.DestroyPipelineLayout(_device,layout,null);Destroyed();}_colorLayouts.Clear();
        DestroyDisplaySets();
        foreach(var layout in _colorDescriptorLayouts.Values){_vk.DestroyDescriptorSetLayout(_device,layout,null);Destroyed();}_colorDescriptorLayouts.Clear();
        if(_effectPool.Handle!=0){_vk.DestroyDescriptorPool(_device,_effectPool,null);Destroyed();foreach(var set in _effectSets.Values)if(set.Handle!=0)Destroyed();}
        DestroyThreeDataImages();
        if(_colorCubeSampler.Handle!=0){_vk.DestroySampler(_device,_colorCubeSampler,null);Destroyed();_colorCubeSampler=default;}
        foreach (var sampler in _colorImageSamplers.Values) { _vk.DestroySampler(_device, sampler, null); Destroyed(); }
        _colorImageSamplers.Clear();
        DestroyThreePostDepthFallback();
        if(_authoredPostPipeline.Handle!=0){_vk.DestroyPipeline(_device,_authoredPostPipeline,null);Destroyed();}if(_imagePackingPipeline.Handle!=0){_vk.DestroyPipeline(_device,_imagePackingPipeline,null);Destroyed();}if(_effectPipeline.Handle!=0){_vk.DestroyPipeline(_device,_effectPipeline,null);Destroyed();}if(_effectLayout.Handle!=0){_vk.DestroyPipelineLayout(_device,_effectLayout,null);Destroyed();}if(_effectDescriptorLayout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,_effectDescriptorLayout,null);Destroyed();}if(_pipelineQueries.Handle!=0){_vk.DestroyQueryPool(_device,_pipelineQueries,null);Destroyed();}
        if(_neuralPipeline.Handle!=0){_vk.DestroyPipeline(_device,_neuralPipeline,null);Destroyed();}
        if(_spatialPipeline.Handle!=0){_vk.DestroyPipeline(_device,_spatialPipeline,null);Destroyed();}
        FreePipeline(_fusedOutputPackPipeline);
        foreach (var fusion in _fusedPostEnds.Values) FreePipeline(fusion.Pipeline);
    }
}
