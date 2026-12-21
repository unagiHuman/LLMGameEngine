using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private DescriptorSet FrameEffectSet(string id)=>_recordingGpuFrame?.EffectSets.GetValueOrDefault(id)??_effectSets[id];
    private void WriteEffectDescriptors(EffectStep step,DescriptorSet set,NativeBuffer? ui=null,NativeImage? sourceImage=null)
    {
        DescriptorBufferInfo* buffers=stackalloc DescriptorBufferInfo[4];WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[5];
        bool custom=step.Custom?.Shader is not null;
        _fusedPostEnds.TryGetValue(step.Id, out var fusion);
        string input = fusion?.First.Input ?? step.Input;
        var aux=custom?_pipelineBuffers[ColorUniformId(step.Id)]:step.Mode>=10?_neuralWeights!:ui??_pipelineUi!;
        var rgb=_pipelineBuffers[fusion?.First.Output ?? (step.Id==FusedOutputPackPass?"scaled":
            custom?step.Custom!.ComputePair?.SecondResource??step.Custom!.AuxiliaryInput??step.Input:_neuralRgbSource)];
        var image=new DescriptorImageInfo{ImageView=custom?PipelineDepth.View:(sourceImage??_color).View,ImageLayout=custom?ImageLayout.DepthStencilReadOnlyOptimal:ImageLayout.ShaderReadOnlyOptimal};
        if (UsesSceneImage(step))
            image = new() { ImageView = _color.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal };
        var primary = _pipelineBuffers[input];
        if (step.Id == _displayPackPass)
        {
            primary = ui ?? _pipelineUi!;
            rgb = _pipelineBuffers["packed"];
        }
        buffers[0]=new(primary.Handle,0,primary.Bytes);buffers[1]=new(_pipelineBuffers[step.Output].Handle,0,_pipelineBuffers[step.Output].Bytes);
        buffers[2]=new(aux.Handle,0,aux.Bytes);buffers[3]=new(rgb.Handle,0,rgb.Bytes);
        writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&image};
        for(uint i=1;i<5;i++)writes[i]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=i,DescriptorCount=1,DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&buffers[i-1]};
        _vk.UpdateDescriptorSets(_device,5,writes,0,null);WriteColorSampleDescriptors(step,set);
    }
    private readonly Dictionary<string,NativeImage> _colorSampleImages=new(StringComparer.Ordinal);
    // Borrowed main G-buffer views; their source owner alone destroys these native images.
    private readonly Dictionary<string,NativeImage> _deferredAttachmentImages=new(StringComparer.Ordinal);
    private readonly Dictionary<string,DescriptorSetLayout> _colorDescriptorLayouts=new(StringComparer.Ordinal);
    private readonly Dictionary<string,PipelineLayout> _colorLayouts=new(StringComparer.Ordinal);
    private Sampler _colorCubeSampler;
    private readonly Dictionary<string, Sampler> _colorImageSamplers = new(StringComparer.Ordinal);
    private static int ColorSamplerCount(ShaderProgram program)
        => (RenderCubeSampling.RequiresCube(program) ? 1 : 0) + PostImageSampling.Names(program).Length;
    private static uint ColorCombinedSamplerCount(IEnumerable<EffectStep> steps)
        => (uint)steps.Sum(step => step.Custom?.Shader?.Program.Resources.Count(resource => resource.ThreeSampler is not null) ?? 0);

    private static uint PopulateColorPoolSizes(DescriptorPoolSize* sizes, uint images, uint buffers, uint samplers, uint combined)
    {
        sizes[0] = new(DescriptorType.SampledImage, images);
        sizes[1] = new(DescriptorType.StorageBuffer, buffers);
        uint count = 2;
        if (samplers != 0) sizes[count++] = new(DescriptorType.Sampler, samplers);
        if (combined != 0) sizes[count++] = new(DescriptorType.CombinedImageSampler, combined);
        return count;
    }
    private bool UsesSceneImage(EffectStep step)
    {
        if (step is not { Input: DisplayHdrBuffer, Custom: { Input: "extracted", Shader.HasSceneImage: true } pass } ||
            !pass.Samples.TryGetValue(ColorShaderAuthoring.SceneColorResource, out var scene) ||
            !UsesUpscaledPrimary(pass, scene)) return false;
        foreach (var pair in pass.Samples)
            if (pair.Key != ColorShaderAuthoring.SceneColorResource && UsesUpscaledPrimary(pass, pair.Value)) return false;
        return true;
    }

    private bool UsesUpscaledPrimary(ColorPassDefinition pass, ColorSampleBinding binding)
        => UpscaleBeforeDisplay && pass.Shader?.Program.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb
           && binding.Producer is not null && binding.Resource == pass.Input;

    private string EffectiveColorSample(EffectStep step, ColorSampleBinding binding)
        => step.Custom is { } pass && UsesUpscaledPrimary(pass, binding) ? DisplayHdrBuffer : binding.Resource;

    private float[] ColorUniformData(ColorPassDefinition pass)
    {
        int baseFloats=ColorSampleMetadataBaseFloats(pass);var shadow=pass.Samples.Values.SingleOrDefault(s=>s.ShadowProducer is not null)?.ShadowProducer;var metadata=pass.Samples.Values.Any(sample=>sample.ForwardShadowLightId is not null)?new byte[RenderDirectionalShadow.CascadeParameterBytes]:shadow is null?[]:MaterialShaderAuthoring.ShadowMetadata(CurrentDirectionalShadow(shadow,code:"COLOR_SHADOW_PRODUCER_REQUIRED"));var data=new float[Math.Max(4,baseFloats+metadata.Length/4)];pass.UniformValues.CopyTo(data,0);if(metadata.Length!=0)MemoryMarshal.Cast<byte,float>(metadata.AsSpan()).CopyTo(data.AsSpan(baseFloats));
        var nativeImages = PostImageSampling.Names(pass.Shader!.Program);
        int slot=0;
        foreach(var resource in pass.Shader!.Program.Resources)
        {
            var binding=pass.Samples[resource.Name];var texture=binding.Asset;var cube=binding.CubeAsset;int offset=pass.UniformValues.Length+slot++*16;
            var extent=UsesUpscaledPrimary(pass, binding) ? (_pipelineSettings!.OutputWidth, _pipelineSettings.OutputHeight) : binding.ImageProducer?.Extent.Resolve((int)_renderWidth,(int)_renderHeight)??binding.BufferProducer?.Extent.Resolve((int)_renderWidth,(int)_renderHeight)??binding.HistoryHandle?.Extent.Resolve((int)_renderWidth,(int)_renderHeight)??((int)_renderWidth,(int)_renderHeight);data[offset]=cube?.Size??texture?.Width??extent.Item1;data[offset+1]=cube?.Size??texture?.Height??extent.Item2;data[offset+2]=cube?.MipCount??texture?.MipCount??1;
            data[offset+3]=(float)binding.Filter;data[offset+4]=(float)binding.Address;
            if(ComputeShaderAuthoring.UsesPackedBuffers(pass.Shader.Manifest.BindingAbi))data[offset+5]=(float)(binding.BufferProducer?.Format??RenderBufferFormat.Rgba32Float);
            if(texture is not null||cube is not null)EnsureColorSampleImage(binding);
            if (ThreeDepthCompareSampling.Uses(pass.Shader.Program, resource.Name))
            {
                EnsureThreePostDepthFallback(texture, resource.Name);
                continue;
            }
            if (nativeImages.Contains(resource.Name, StringComparer.Ordinal) && !_colorImageSamplers.ContainsKey(binding.Resource))
            {
                ValidateTextureAnisotropy(texture!, resource.Name);
                _vk.GetPhysicalDeviceFormatProperties(_physical, _colorSampleImages[binding.Resource].Format, out var properties);
                if (texture!.Sampler.UsesLinear && (properties.OptimalTilingFeatures & FormatFeatureFlags.SampledImageFilterLinearBit) == 0)
                    throw new RenderContractException("COLOR_SAMPLE_FORMAT", $"'{resource.Name}' requires linear image filtering.");
                _colorImageSamplers.Add(binding.Resource, CreateImageSampler(texture));
            }
        }
        return data;
    }
    private void EnsureColorSampleImage(ColorSampleBinding binding)
    {
        if(_colorSampleImages.ContainsKey(binding.Resource))return;
        if(binding.CubeAsset is {} cube)
        {
            if(!Capabilities.CubeSamplingSupported)throw new RenderContractException("COLOR_CUBE_DEVICE_UNSUPPORTED");
            NativeImage cubeImage;
            try{cubeImage=UploadMaterialProgramCube(cube,PipelineStageFlags.ComputeShaderBit);}
            catch(RenderContractException error)when(error.Code=="MATERIAL_CUBE_DEVICE_UNSUPPORTED"){throw new RenderContractException("COLOR_CUBE_DEVICE_UNSUPPORTED");}
            _colorSampleImages.Add(binding.Resource,cubeImage);
            if(_colorCubeSampler.Handle==0)
            {
                var sampler=new SamplerCreateInfo{SType=StructureType.SamplerCreateInfo,MagFilter=Filter.Linear,MinFilter=Filter.Linear,MipmapMode=SamplerMipmapMode.Linear,AddressModeU=SamplerAddressMode.ClampToEdge,AddressModeV=SamplerAddressMode.ClampToEdge,AddressModeW=SamplerAddressMode.ClampToEdge,MaxLod=TextureCubeAsset.FullMipCount(TextureCubeAsset.MaximumSize)-1};
                Check(_vk.CreateSampler(_device,in sampler,null,out _colorCubeSampler),"CreateColorCubeSampler");Created();
            }
            return;
        }
        var texture=binding.Asset!;Format format=texture.ColorSpace==TextureColorSpace.Srgb?Format.R8G8B8A8Srgb:Format.R8G8B8A8Unorm;
        _vk.GetPhysicalDeviceFormatProperties(_physical,format,out var properties);
        var required=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferDstBit;
        if((properties.OptimalTilingFeatures&required)!=required)throw new RenderContractException("COLOR_SAMPLE_FORMAT");
        var image=Image((uint)texture.Width,(uint)texture.Height,format,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.ColorBit,(uint)texture.MipCount);
        _colorSampleImages.Add(binding.Resource,image);
        var bytes=new byte[texture.LogicalBytes];var copies=new BufferImageCopy[texture.MipCount];int offset=0;
        for(int level=0;level<texture.MipCount;level++)
        {
            var mip=texture.Mip(level);mip.CopyTo(bytes.AsSpan(offset));var (w,h)=texture.Extent(level);
            copies[level]=new(){BufferOffset=(ulong)offset,ImageSubresource=new(ImageAspectFlags.ColorBit,(uint)level,0,1),ImageExtent=new((uint)w,(uint)h,1)};offset+=mip.Length;
        }
        var staging=Buffer((ulong)bytes.Length,BufferUsageFlags.TransferSrcBit);
        try
        {
            Write(staging,bytes);Begin();Transition(image,ImageLayout.Undefined,ImageLayout.TransferDstOptimal,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit,0,AccessFlags.TransferWriteBit);
            fixed(BufferImageCopy* copy=copies)_vk.CmdCopyBufferToImage(_command,staging.Handle,image.Handle,ImageLayout.TransferDstOptimal,(uint)copies.Length,copy);
            Transition(image,ImageLayout.TransferDstOptimal,ImageLayout.ShaderReadOnlyOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit,AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit);Submit();
        }
        finally {Free(staging);}
    }
    private DescriptorSetLayout ColorDescriptorLayout(EffectStep step)
    {
        if (step.Custom is null || step.Custom.Samples.Count == 0 && step.Custom.ComputePair is null &&
            step.Custom.Shader?.UsesFragmentStage != true) return _effectDescriptorLayout;
        var program = step.Custom.Shader!.Program;
        var resources=program.Resources;
        Func<string>? threeInputs = program.UsesThreeNumericPolicy || resources.Any(resource => resource.ThreeSampler is not null)
            || program.IsGlslPass && _pipelinePaths?.ColorPipeline?.Passes.Any(pass => pass.Shader?.Program is { } shader &&
                (shader.UsesThreeNumericPolicy || shader.EntryPoint is "threeBasicPost" or "threeScreenOutput" or "threeComposerOutput")) == true
            ? () => $"Three post pass '{step.Id}' ({program.EntryPoint}). " + DescribeThreeDescriptors("compute", resources)
            : null;
        bool motion=step.Custom.ReadsMotion;int identityExtra=RenderIdentitySampling.DescriptorCount(step.Custom.Shader.Program),shadowExtra=RenderShadowSampling.RequiresCascades(step.Custom.Shader.Program)?3:0;bool cube=RenderCubeSampling.RequiresCube(step.Custom.Shader.Program);
        int imageSamplers = PostImageSampling.Names(step.Custom.Shader.Program).Length;
        uint samplerCount = (uint)(imageSamplers + (cube ? 1 : 0));
        int extras=step.Custom.ComputePair?.Extras.Length??0;
        uint combined = (uint)resources.Count(resource => resource.ThreeSampler is not null);
        uint storage=(uint)(4+resources.Count(r=>r.ThreeSampler is null && RenderSurfaceSampling.IsStorageSample(r.Kind))+(motion?1:0)+extras),images=(uint)(1+resources.Count(r=>r.ThreeSampler is not null || !RenderSurfaceSampling.IsStorageSample(r.Kind))+identityExtra+shadowExtra);
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);var limits=properties.Limits;
        if(threeInputs is null&&(storage>limits.MaxPerStageDescriptorStorageBuffers||storage>limits.MaxDescriptorSetStorageBuffers||images>limits.MaxPerStageDescriptorSampledImages||images>limits.MaxDescriptorSetSampledImages||samplerCount+combined>limits.MaxPerStageDescriptorSamplers||samplerCount+combined>limits.MaxDescriptorSetSamplers||checked(storage+images)>limits.MaxPerStageResources))
            throw new RenderContractException("COLOR_SAMPLE_DEVICE_LIMIT");
        int standard=checked(5+resources.Length+(motion?1:0)+identityExtra+shadowExtra+(cube?1:0)+imageSamplers),count=checked(standard+extras);
        if(extras>0&&standard>ComputeShaderAuthoring.AdditionalOutputBinding(0))throw new RenderContractException("COLOR_SAMPLE_DEVICE_LIMIT");
        Span<DescriptorSetLayoutBinding> bindingSpan=count<=32?stackalloc DescriptorSetLayoutBinding[count]:new DescriptorSetLayoutBinding[count];fixed(DescriptorSetLayoutBinding* bindings=bindingSpan){bindings[0]=new(0,DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);
        for(uint i=1;i<5;i++)bindings[i]=new(i,DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);
        for(int i=0;i<resources.Length;i++)bindings[5+i]=new((uint)(5+i),resources[i].ThreeSampler is not null ? DescriptorType.CombinedImageSampler : RenderSurfaceSampling.IsStorageSample(resources[i].Kind)?DescriptorType.StorageBuffer:DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);
        if(motion)bindings[5+resources.Length]=new((uint)(5+resources.Length),DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);for(int i=0;i<shadowExtra;i++){int index=standard-shadowExtra-(int)samplerCount+i;bindings[index]=new((uint)index,DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);}
        for(int i=0;i<identityExtra;i++){int index=5+resources.Length+(motion?1:0)+i;bindings[index]=new((uint)index,DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);}
        for (int i = standard - (int)samplerCount; i < standard; i++)
            bindings[i] = new((uint)i, DescriptorType.Sampler, 1, ShaderStageFlags.ComputeBit);
        for(int extra=0;extra<extras;extra++)bindings[standard+extra]=new((uint)ComputeShaderAuthoring.AdditionalOutputBinding(extra),DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);
        var stage = step.Custom.Shader.UsesFragmentStage ? ShaderStageFlags.FragmentBit : ShaderStageFlags.ComputeBit;
        for (int slot = 0; slot < count; slot++) bindings[slot].StageFlags = stage;
        var create=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=(uint)count,PBindings=bindings};
        Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out var dsl,threeInputs),"CreateSampledColorDescriptorLayout");Created();_colorDescriptorLayouts.Add(step.Id,dsl);
        DescriptorSetLayout* sets = stackalloc DescriptorSetLayout[2];
        sets[0] = dsl;
        bool displayImage = step.Custom.Shader.HasDisplayImage;
        if (displayImage) sets[1] = DisplayLayout();
        var range=new PushConstantRange(stage,0,(uint)sizeof(EffectParameters));var pl=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=displayImage?2u:1u,PSetLayouts=sets,PushConstantRangeCount=1,PPushConstantRanges=&range};
        Check(CreateBudgetPipelineLayout(_device,in pl,null,out var layout,threeInputs),"CreateSampledColorLayout");Created();_colorLayouts.Add(step.Id,layout);return dsl;}
    }
    private sealed record SampleLayout(string[] Images, bool Cube, int IdentityCount, int ShadowCount, int CubeSlot, int ImageSlot);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShaderProgram, SampleLayout> _sampleLayouts = new();

    private void WriteColorSampleDescriptors(EffectStep step,DescriptorSet set
#if SHADER_DEVELOPMENT_WORKER
        ,IReadOnlyDictionary<string,NativeBuffer>? privateBuffers=null
#endif
        ,ImageView[]? forwardShadowViews=null)
    {
        var extras = step.Custom?.ComputePair?.Extras;
        if (extras is { Length: > 0 })
        {
            var extraBuffers = stackalloc DescriptorBufferInfo[2]; var extraWrites = stackalloc WriteDescriptorSet[2];
            for (int index = 0; index < extras.Length; index++)
            {
                string resource = extras[index].Resource;
                var buffer = _pipelineBuffers[resource];
#if SHADER_DEVELOPMENT_WORKER
                if (privateBuffers is not null && privateBuffers.TryGetValue(resource, out var replacement)) buffer = replacement;
#endif
                extraBuffers[index] = new(buffer.Handle, 0, buffer.Bytes);
                extraWrites[index] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = (uint)ComputeShaderAuthoring.AdditionalOutputBinding(index),
                    DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &extraBuffers[index] };
            }
            _vk.UpdateDescriptorSets(_device, (uint)extras.Length, extraWrites, 0, null);
        }
        if(step.Custom?.Samples.Count is not >0)return;
        var program = step.Custom.Shader!.Program;
        var layout = _sampleLayouts.GetValue(program, static p => new(PostImageSampling.Names(p),
            RenderCubeSampling.RequiresCube(p), RenderIdentitySampling.DescriptorCount(p), RenderShadowSampling.RequiresCascades(p) ? 3 : 0,
            RenderCubeSampling.SamplerBinding(p), PostImageSampling.FirstSamplerBinding(p)));
        var (nativeImages, cube, identityExtra, shadowExtra, cubeSlot, imageSlot) = layout;
        int resources=program.ResourceData.Length,count=resources+(step.Custom.ReadsMotion?1:0)+identityExtra+shadowExtra+(cube?1:0)+nativeImages.Length;
        Span<WriteDescriptorSet> writeSpan=count<=32?stackalloc WriteDescriptorSet[count]:new WriteDescriptorSet[count];Span<DescriptorImageInfo> imageSpan=count<=32?stackalloc DescriptorImageInfo[count]:new DescriptorImageInfo[count];Span<DescriptorBufferInfo> bufferSpan=count<=32?stackalloc DescriptorBufferInfo[count]:new DescriptorBufferInfo[count];fixed(WriteDescriptorSet* writes=writeSpan)fixed(DescriptorImageInfo* images=imageSpan)fixed(DescriptorBufferInfo* buffers=bufferSpan){
        for(int i=0;i<resources;i++)
        {
            var resource = step.Custom.Shader.Program.ResourceData[i];
            var binding=step.Custom.Samples[resource.Name];
            writes[i]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=(uint)(5+i),DescriptorCount=1};
            if (resource.ThreeSampler is { } threeImage)
            {
                images[i] = ThreeImageDescriptor(binding.Resource, threeImage);
                writes[i].DescriptorType = DescriptorType.CombinedImageSampler;
                writes[i].PImageInfo = &images[i];
            }
            else if (binding.ForwardShadowLightId is not null)
            {
                images[i] = PostShadowDescriptor(forwardShadowViews, 0);
                writes[i].DescriptorType = DescriptorType.SampledImage;
                writes[i].PImageInfo = &images[i];
            }
            else if(binding.ShadowProducer is not null)
            {var maps=GenericShadowMaps(binding);images[i]=new(){ImageView=maps[0].Depth.Image.View,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal};writes[i].DescriptorType=DescriptorType.SampledImage;writes[i].PImageInfo=&images[i];}
            else if(RenderSurfaceSampling.IsStorageSample(binding.Kind))
            { var buffer=_pipelineBuffers[EffectiveColorSample(step,binding)];
#if SHADER_DEVELOPMENT_WORKER
                if(privateBuffers is not null&&privateBuffers.TryGetValue(binding.Resource,out var replacement))buffer=replacement;
#endif
                buffers[i]=new(buffer.Handle,0,buffer.Bytes);writes[i].DescriptorType=DescriptorType.StorageBuffer;writes[i].PBufferInfo=&buffers[i]; }
            else
            {
                bool depth = binding.Kind is "depth2D" or RenderIdentitySampling.Kind;
                var image = binding.ImageProducer?.ForwardTemporalAttachment is { } temporal ? TransparentTemporalImage(temporal)
                    : binding.ImageProducer?.DeferredAttachment is { } attachment ? DeferredAttachmentImage(attachment)
                    : depth ? PipelineDepthResource(binding.Resource)
                    : binding.Kind == RenderMotionSampling.Kind ? PipelineObjectIds
                    : RenderSurfaceSampling.IsSurfaceResource(binding.Kind) ? _surfaceData ?? throw new RenderContractException("SURFACE_DATA_NOT_CONFIGURED")
                    : _authoredImages.GetValueOrDefault(binding.Resource) ?? ColorViewSampleFallback(step.Custom, resource.Name);
                images[i] = new()
                {
                    ImageView = image.View,
                    ImageLayout = depth || image.Aspect == ImageAspectFlags.DepthBit
                        ? ImageLayout.DepthStencilReadOnlyOptimal : ImageLayout.ShaderReadOnlyOptimal
                };
                writes[i].DescriptorType = DescriptorType.SampledImage;
                writes[i].PImageInfo = &images[i];
            }
        }
        if(step.Custom.ReadsMotion)
        {var buffer=_pipelineBuffers[RenderMotionSampling.TableResourceId];buffers[resources]=new(buffer.Handle,0,buffer.Bytes);writes[resources]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=(uint)(5+resources),DescriptorCount=1,DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&buffers[resources]};}
        int identityIndex=resources+(step.Custom.ReadsMotion?1:0);
        foreach(var resource in program.ResourceData)
        if(resource.Kind==RenderIdentitySampling.Kind)
        {var pair=step.Custom.Samples[resource.Name].IdentityProducer??throw new RenderContractException("DEFERRED_LAYER_IDENTITY_REQUIRED");int index=identityIndex++;images[index]=new(){ImageView=PipelineIdentityResource(pair.ObjectIdResourceId).View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};writes[index]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=(uint)(5+index),DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[index]};}
        if (shadowExtra != 0)
        {
            var binding = SingleShadowSample(step.Custom);
            var maps = binding.ShadowProducer is not null ? GenericShadowMaps(binding) : null;
            int first = resources + (step.Custom.ReadsMotion ? 1 : 0) + identityExtra;
            for (int i = 0; i < shadowExtra; i++)
            {
                int index = first + i;
                images[index] = maps is null ? PostShadowDescriptor(forwardShadowViews, i + 1)
                    : new() { ImageView = maps[Math.Min(i + 1, maps.Length - 1)].Depth.Image.View, ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal };
                writes[index] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = (uint)(5 + index),
                    DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &images[index] };
            }
        }
        if(cube){int index=count-1-nativeImages.Length;images[index]=new(){Sampler=_colorCubeSampler};writes[index]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=(uint)cubeSlot,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&images[index]};}
        for (int i = 0; i < nativeImages.Length; i++)
        {
            int slot = imageSlot + i;
            int index = count - nativeImages.Length + i;
            string sample = nativeImages[i];
            images[index] = new() { Sampler = ThreeDepthCompareSampling.Uses(program, sample) ? _threePostDepthSampler
                : _colorImageSamplers[step.Custom.Samples[sample].Resource] };
            writes[index] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = (uint)slot,
                DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &images[index] };
        }
        _vk.UpdateDescriptorSets(_device,checked((uint)count),writes,0,null);}
    }

    // Same result and exceptions as Samples.Values.Single(sample => RenderShadowSampling.IsShadow(sample.Kind)),
    // without a boxed enumerator per descriptor write.
    private static ColorSampleBinding SingleShadowSample(ColorPassDefinition pass)
    {
        ColorSampleBinding? found = null;
        foreach (var sample in pass.Samples.Values)
        {
            if (!RenderShadowSampling.IsShadow(sample.Kind)) continue;
            if (found is not null) throw new InvalidOperationException("Sequence contains more than one matching element");
            found = sample;
        }
        return found ?? throw new InvalidOperationException("Sequence contains no matching element");
    }
    private NativeImage ColorViewSampleFallback(ColorPassDefinition pass, string name)
        => ThreeDepthCompareSampling.Uses(pass.Shader!.Program, name)
            ? _threePostDepthFallback! : _colorSampleImages[pass.Samples[name].Resource];
    private NativeImage DeferredAttachmentImage(RenderDeferredAttachmentInput input)
    {
        if(_deferredGeometry is null)throw new RenderContractException("DEFERRED_ATTACHMENT_PRODUCER_REQUIRED");
        var target=GBuffer(_deferredGeometry);int index=Array.FindIndex(target.Handle.Layout.Attachments,a=>a.Id==input.AttachmentId);
        if(target.Handle.Id!=input.ProducerId||target.Handle.Layout.ContentSha256!=input.LayoutHash||index<0)throw new RenderContractException("DEFERRED_ATTACHMENT_DECLARATION");
        var image=target.Colors[index];_deferredAttachmentImages["gbuffer-"+input.ProducerId+"-"+input.AttachmentId]=image;return image;
    }
}
