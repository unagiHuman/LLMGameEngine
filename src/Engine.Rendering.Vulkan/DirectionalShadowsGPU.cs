using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record DirectionalShadowObservation(string Id,string SceneId,string LightId,string ContentSha256,int Size,
    ulong Image,ulong ImageView,ulong Framebuffer,ulong FrameUniform,ulong DescriptorSet,string ResourceId,string PassId,int CasterDraws,long CompletedSubmission)
{
    public int CascadeIndex{get;init;}
    public string MapId{get;init;}="";
    public RenderShadowFilter Filter{get;init;}
    public float? NearDepth{get;init;}
    public float? FarDepth{get;init;}
    public long AllocationBytes{get;init;}
    public float[] ViewProjection{get;init;}=[];
    public long ValuesRevision{get;init;}=1;
    public string DrawnContentSha256{get;init;}="";
    public bool ValuesPending{get;init;}
    /// <summary>Owner submission that completed this map's draw; explicit later diagnostics do not advance it.</summary>
    public long SourceCompletedSubmission{get;init;}
}

public sealed unsafe partial class ForwardRenderer
{
    private sealed class DirectionalShadowMapTarget
    {
        public ShadowTarget Depth=new();
        public NativeBuffer? Uniform;
        public DescriptorPool Pool;
        public DescriptorSet AttributeSet;
        public int CasterDraws;
        public string DrawnContentSha256="";
        public long SourceCompletedSubmission;
    }
    private sealed class DirectionalShadowTarget
    {
        public required RenderDirectionalShadow Definition;
        public required RenderDirectionalShadow Declaration;
        public DirectionalShadowMapTarget[] Maps=[];
        public ForwardFrameInput? RecordedFrame;
        public string RecordedContentSha256="";
        public long RecordedSubmission;
    }
    private sealed record PreparedMaterialShadowReceipt(DirectionalShadowTarget Target,DirectionalShadowMapTarget[] Maps,
        ForwardFrameInput Frame,string ContentSha256,long Submission);
    private readonly Dictionary<string,DirectionalShadowTarget> _directionalShadows=new(StringComparer.Ordinal);
    private NativeBuffer? _directionalShadowReadback;
    private ForwardReadbackObservation? _directionalShadowReadbackObservation;
    private static int ShadowMapCount(RenderDirectionalShadow definition)=>definition.CascadeCount;
    private static int ShadowMapSize(RenderDirectionalShadow definition,int index)=>definition.IsCascaded?definition.Cascades[index].Size:definition.Size;
    private static Matrix4x4 ShadowMapProjection(RenderDirectionalShadow definition,int index)=>definition.IsCascaded?definition.Cascades[index].ViewProjection:definition.ViewProjection;
    private static string ShadowMapId(RenderDirectionalShadow definition,int index)=>definition.IsCascaded?definition.Cascades[index].Id:definition.Id;
    private static string ShadowResource(RenderDirectionalShadow definition,int index)=>"directional-shadow-"+definition.Id+(definition.IsCascaded?"-cascade-"+ShadowMapId(definition,index):"");
    private static string ShadowPass(RenderDirectionalShadow definition,int index)=>"directional-shadow-pass-"+definition.Id+(definition.IsCascaded?"-cascade-"+ShadowMapId(definition,index):"");
    private void CreateDirectionalShadows()
    {
        var declarations=(_materialProgramLibrary?.DeclaredShadows.Values??Enumerable.Empty<RenderDirectionalShadow>()).Concat(IsDeferred?[]:GenericShadowDefinitions()).GroupBy(s=>s.Id,StringComparer.Ordinal).ToArray();
        if(declarations.Length>1)throw new RenderContractException("RENDER_SHADOW_CAPACITY");foreach(var group in declarations)if(group.Select(s=>s.ContentSha256).Distinct(StringComparer.Ordinal).Count()!=1)throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);
        foreach(var definition in declarations.Select(g=>g.First()))
        {
            if((_pipelinePaths?.ColorPipeline?.Composition?.SceneId??_pipelinePaths?.ColorPipeline?.Deferred?.SceneId)!=definition.SceneId)throw new RenderContractException("RENDER_SHADOW_SCENE");
            if(!Capabilities.DepthAttachmentSampled)throw new RenderContractException("RENDER_SHADOW_DEPTH_UNSUPPORTED");
            int count=ShadowMapCount(definition);
            if(properties.Limits.MaxUniformBufferRange<208)throw new RenderContractException("RENDER_SHADOW_GPU_LIMIT");
            for(int index=0;index<count;index++)if((uint)ShadowMapSize(definition,index)>properties.Limits.MaxImageDimension2D)throw new RenderContractException("RENDER_SHADOW_GPU_LIMIT");
            var target=new DirectionalShadowTarget{Definition=definition,Declaration=definition,Maps=Enumerable.Range(0,count).Select(_=>new DirectionalShadowMapTarget()).ToArray()};
            _directionalShadows.Add(definition.Id,target);
            var previous = _resizeCandidate ? _developmentDonor?._directionalShadows.GetValueOrDefault(definition.Id) : null;
            for (int index = 0; index < count; index++)
            {
                int size = ShadowMapSize(definition, index);
                var image = previous is not null && index < previous.Maps.Length && previous.Maps[index].Depth.Image.Width == size
                    ? previous.Maps[index].Depth.Image : null;
                CreateDirectionalShadowMap(target.Maps[index], size, image);
            }
        }
    }
    private void CreateDirectionalShadowMap(DirectionalShadowMapTarget target,int mapSize,NativeImage? previous = null)
    {
        uint size=(uint)mapSize;
        target.Depth.Image=BorrowResizeImage(previous) ?? Image(size,size,_depthFormat,ImageUsageFlags.DepthStencilAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.DepthBit);
        ImageView view=target.Depth.Image.View;var framebuffer=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=_shadowPass,AttachmentCount=1,PAttachments=&view,Width=size,Height=size,Layers=1};
        Check(_vk.CreateFramebuffer(_device,in framebuffer,null,out target.Depth.Framebuffer),"CreateDirectionalShadowFramebuffer");Created();
        bool attributes = _materialProgramLibrary?.Packages.Any(UsesForwardVertexAttributes) == true;
        CreateShadowFrameBindings(target, view, attributes);
    }
    private void CreateShadowFrameBindings(DirectionalShadowMapTarget target, ImageView view, bool attributes = false,
        uint frameBytes = ForwardLayout.FrameBytes)
    {
        target.Uniform=Buffer(frameBytes,BufferUsageFlags.UniformBufferBit);
        uint count = attributes ? 2u : 1u;
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[4]{new(DescriptorType.UniformBuffer,count),new(DescriptorType.SampledImage,count),new(DescriptorType.Sampler,count),new(DescriptorType.StorageBuffer,1)};
        var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=count,PoolSizeCount=attributes?4u:3u,PPoolSizes=sizes};Check(CreateBudgetDescriptorPool(_device,in pool,null,out target.Pool),"CreateDirectionalShadowPool");Created();
        DescriptorSetLayout layout=_frameLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=target.Pool,DescriptorSetCount=1,PSetLayouts=&layout};
        Check(_vk.AllocateDescriptorSets(_device,in allocate,out target.Depth.Set),"AllocateDirectionalShadowFrameSet");Created();
        WriteShadowFrameBindings(target.Depth.Set, target.Uniform, view, frameBytes);
        if (attributes)
        {
            CreateAttributeFrameLayout();
            layout = _attributeFrameLayout;
            Check(_vk.AllocateDescriptorSets(_device, in allocate, out target.AttributeSet), "AllocateLocalShadowAttributeSet");
            Created();
            WriteShadowFrameBindings(target.AttributeSet, target.Uniform, view, frameBytes);
            if (_attributeStorage is { } storage) WriteAttributeStorageBinding(target.AttributeSet, storage);
            _localShadowAttributeSets.Add(target.Depth.Set.Handle, target.AttributeSet);
        }
    }

    private void WriteShadowFrameBindings(DescriptorSet set, NativeBuffer buffer, ImageView view, ulong uniformBytes = 208)
    {
        var uniform=new DescriptorBufferInfo(buffer.Handle,0,uniformBytes);
        DescriptorImageInfo* images=stackalloc DescriptorImageInfo[2]{new(){ImageView=view,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal},new(){Sampler=_sampler}};
        WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[3]{
            new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=0,DescriptorType=DescriptorType.UniformBuffer,DescriptorCount=1,PBufferInfo=&uniform},
            new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=1,DescriptorType=DescriptorType.SampledImage,DescriptorCount=1,PImageInfo=&images[0]},
            new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=2,DescriptorType=DescriptorType.Sampler,DescriptorCount=1,PImageInfo=&images[1]}};
        _vk.UpdateDescriptorSets(_device,3,writes,0,null);
    }
    private void ValidateDirectionalShadows(ForwardScene scene,RenderDirectionalShadow? pendingShadow=null)
    {
        foreach(var target in _directionalShadows.Values)ValidateDirectionalShadowScene(CurrentDirectionalShadow(target.Definition,pendingShadow),scene);
        if(_deferredLighting is not null)foreach(var definition in GBufferLighting(_deferredLighting).Binding.Shadows.Values)ValidateDirectionalShadowScene(CurrentDirectionalShadow(definition,pendingShadow),scene,"GBUFFER_LIGHTING_SHADOW_GEOMETRY");
    }
    private void WriteDirectionalShadowUniforms()
    {
        Span<byte> bytes=stackalloc byte[208];
        if (_directionalShadows.Count == 0 || IsDeferred && GBufferUsesMaterialShadows(GBuffer(_deferredGeometry!))) return;
        foreach(var target in _directionalShadows.Values)for(int index=0;index<target.Maps.Length;index++)
        {
            _uniformBytes.AsSpan(0,ForwardLayout.FrameBytes).CopyTo(bytes);Matrix(MemoryMarshal.Cast<byte,float>(bytes),16,ShadowMapProjection(target.Definition,index));Write(target.Maps[index].Uniform!,bytes);
        }
    }
    private bool GBufferUsesMaterialShadows(GBufferTarget target)
        =>target.Programs.Values.Any(p=>MaterialShaderAuthoring.ShadowResources(p.Fragment).Length>0)||HasLateMaterialShadows;
    private IEnumerable<DirectionalShadowTarget> GBufferMaterialShadowTargets(GBufferTarget target)
        =>GBufferUsesMaterialShadows(target)?_directionalShadows.Values.Where(s=>s.Definition.SceneId==target.Handle.SceneId):[];
    private bool IsDeferredLayerGBuffer(GBufferTarget target)
        =>_deferredLayers.Values.Any(layer=>ReferenceEquals(layer.Geometry,target.Handle));
    private void PrepareGBufferMaterialShadows(GBufferTarget target,ForwardFrameInput input,byte[] frameUniform)
    {
        Span<byte> bytes=stackalloc byte[208];
        foreach(var shadow in GBufferMaterialShadowTargets(target))
        {
            ValidateDirectionalShadowScene(shadow.Definition,input.Scene);
            for(int index=0;index<shadow.Maps.Length;index++){frameUniform.CopyTo(bytes);Matrix(MemoryMarshal.Cast<byte,float>(bytes),16,ShadowMapProjection(shadow.Definition,index));Write(shadow.Maps[index].Uniform!,bytes);}
        }
    }
    // Called inside the Geometry query interval, before beginning its render pass. The
    // full same-frame caster table is used even when a Layer selects fewer Surface draws.
    private void RecordGBufferMaterialShadows(GBufferTarget target,PreparedGBufferDraw prepared)
    {
        var shadows=GBufferMaterialShadowTargets(target).ToArray();
        foreach(var shadow in shadows)
        {
            bool sameBatch=shadow.RecordedSubmission==_submitted+1&&ReferenceEquals(shadow.RecordedFrame,prepared.Input)&&shadow.RecordedContentSha256==shadow.Definition.ContentSha256;
            if(sameBatch)continue;
            if(IsDeferredLayerGBuffer(target))throw new RenderContractException("GBUFFER_MATERIAL_SHADOW_PRIMARY_NOT_READY");
            if(shadow.RecordedSubmission==_submitted+1)throw new RenderContractException("GBUFFER_MATERIAL_SHADOW_FRAME_CONFLICT");
            for(int index=0;index<shadow.Maps.Length;index++)
            {
                var map=shadow.Maps[index];string resource=ShadowResource(shadow.Definition,index);
                var write=prepared.Graph.Barriers.Single(b=>b.ResourceId==resource&&b.NextAccess=="depth-write");
                Transition(map.Depth.Image,ImageLayout.Undefined,ImageLayout.DepthStencilAttachmentOptimal,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit,0,AccessFlags.DepthStencilAttachmentWriteBit);
                _executedBarriers.Add(new(write,map.Depth.Image.Handle.Handle,0,(uint)PipelineStageFlags.TopOfPipeBit,(uint)(PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit),0,(uint)AccessFlags.DepthStencilAttachmentWriteBit,"vkCmdPipelineBarrier-material-shadow"));
                RecordDirectionalShadowMap(map,prepared.Input.Scene,prepared.Instances);
                var sample=prepared.Graph.Barriers.Single(b=>b.ResourceId==resource&&b.PreviousAccess=="depth-write"&&b.NextAccess=="sampled-read");
                Transition(map.Depth.Image,ImageLayout.DepthStencilAttachmentOptimal,ImageLayout.DepthStencilReadOnlyOptimal,PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit,PipelineStageFlags.FragmentShaderBit|PipelineStageFlags.ComputeShaderBit,AccessFlags.DepthStencilAttachmentWriteBit,AccessFlags.ShaderReadBit);
                _executedBarriers.Add(new(sample,map.Depth.Image.Handle.Handle,0,(uint)(PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit),(uint)(PipelineStageFlags.FragmentShaderBit|PipelineStageFlags.ComputeShaderBit),(uint)AccessFlags.DepthStencilAttachmentWriteBit,(uint)AccessFlags.ShaderReadBit,"vkCmdPipelineBarrier-material-shadow"));
            }
            shadow.RecordedFrame=prepared.Input;shadow.RecordedContentSha256=shadow.Definition.ContentSha256;shadow.RecordedSubmission=_submitted+1;
        }
        // Recording identity remains owner-global for same-batch deduplication. A later
        // in-flight frame may replace it before this frame's Fence is observed.
        prepared.MaterialShadowReceipts=shadows.Select(shadow=>new PreparedMaterialShadowReceipt(shadow,shadow.Maps,
            prepared.Input,shadow.RecordedContentSha256,shadow.RecordedSubmission)).ToArray();
    }
    private void CompleteGBufferMaterialShadows(GBufferTarget target,PreparedGBufferDraw prepared)
    {
        var shadows=GBufferMaterialShadowTargets(target).ToArray();
        if(shadows.Length!=prepared.MaterialShadowReceipts.Length)throw new RenderContractException("GBUFFER_MATERIAL_SHADOW_NOT_READY");
        for(int index=0;index<shadows.Length;index++)
        {
            var shadow=shadows[index];var receipt=prepared.MaterialShadowReceipts[index];
            if(!ReferenceEquals(receipt.Target,shadow)||!ReferenceEquals(receipt.Maps,shadow.Maps)
                ||!ReferenceEquals(receipt.Frame,prepared.Input)||receipt.ContentSha256!=shadow.Definition.ContentSha256
                ||receipt.Submission<=0||receipt.Submission>_completed)throw new RenderContractException("GBUFFER_MATERIAL_SHADOW_NOT_READY");
            foreach(var map in receipt.Maps){map.DrawnContentSha256=receipt.ContentSha256;map.SourceCompletedSubmission=receipt.Submission;}
        }
    }
    private void RequireGBufferMaterialShadowFrame(DirectionalShadowTarget shadow,PreparedGBufferLighting prepared)
    {
        var definition=prepared.Binding.Shadows.Values.Single();
        bool sameBatch=shadow.RecordedSubmission==_submitted+1;
        bool completed=shadow.RecordedSubmission>0&&shadow.RecordedSubmission<=_completed&&shadow.Maps.All(map=>map.DrawnContentSha256==definition.ContentSha256);
        if(!ReferenceEquals(shadow.RecordedFrame,prepared.Frame)||shadow.RecordedContentSha256!=definition.ContentSha256||(!sameBatch&&!completed))throw new RenderContractException("GBUFFER_LIGHTING_MATERIAL_SHADOW_NOT_READY");
    }
    private bool RecordDirectionalShadow(string passId,ForwardFrameInput input,List<ForwardInstance> instances)
    {
        foreach(var target in _directionalShadows.Values)for(int index=0;index<target.Maps.Length;index++)
        {
            if(ShadowPass(target.Definition,index)!=passId)continue;
            var map=target.Maps[index];
            RecordDirectionalShadowMap(map,input.Scene,instances,ShadowMapProjection(target.Definition,index),target.Definition.LightId,index);
            map.DrawnContentSha256=target.Definition.ContentSha256;return true;
        }
        return false;
    }
    private void RecordDirectionalShadowMap(DirectionalShadowMapTarget target,ForwardScene scene,List<ForwardInstance> instances,
        Matrix4x4? projection=null,string? lightId=null,int cascade=0)
    {
        var depth=target.Depth;var clear=new ClearValue{DepthStencil=new(1,0)};var pass=new RenderPassBeginInfo{SType=StructureType.RenderPassBeginInfo,RenderPass=_shadowPass,Framebuffer=depth.Framebuffer,RenderArea=new(new(0,0),new(depth.Image.Width,depth.Image.Height)),ClearValueCount=1,PClearValues=&clear};
        _vk.CmdBeginRenderPass(_command,in pass,SubpassContents.Inline);Viewport(depth.Image.Width);target.CasterDraws=0;
        _grassShadowInstances=0;_grassShadowDraws=0;
        int casters=0,culled=0,displacementCulled=0;
        for(int i=0;i<instances.Count;i++)if(instances[i].CastShadow)
        {
            if (projection is { } view && OutsideShadowMap(scene, instances[i], view))
            {
                culled++;
                if (RecordShadowWork && scene.Materials[instances[i].ShadowMaterialIndex].CullWithVertexDisplacement) displacementCulled++;
                continue;
            }
            int count=1;if(_grassBatching&&instances[i].GpuGrassWind)while(i+count<instances.Count&&instances[i+count].GpuGrassWind&&instances[i+count].CastShadow&&instances[i+count].MeshIndex==instances[i].MeshIndex&&instances[i+count].MaterialIndex==instances[i].MaterialIndex)count++;
            var instance = instances[i];
            var material = scene.Materials[instance.ShadowMaterialIndex];
            if (instance.RetainedShadow is { } caster)
            {
                BindMaterialProgram(_materials[material.Id], depth.Set, true, raster: material.RasterState,
                    mirrored: UsesMirroredFaces(material, instance));
                Draw(scene, instance, i, count, meshIndex: caster.MeshIndex);
            }
            else
            {
                BindMaterialProgram(_materials[material.Id], depth.Set, true);
                Draw(scene, instance, i, count);
            }
            target.CasterDraws++;
            _materialProgramsDrawnShadow.Add(material.Id);
            casters+=count;
            if(instances[i].GpuGrassWind){_grassShadowInstances+=count;_grassShadowDraws++;}i+=count-1;
        }
        if(_grassPopulationActive){for(int b=0;b<4;b++){var id=_grassPopulation!.Definition.Batches[b].MaterialId;BindMaterialProgram(_materials[id],depth.Set,true);DrawGrassIndirect(b,1);target.CasterDraws++;_grassShadowDraws++;_materialProgramsDrawnShadow.Add(id);}_grassShadowInstances=-1;}
        _vk.CmdEndRenderPass(_command);
        if (RecordShadowWork && projection is not null)
            _gpuProfileShadows.Add(new(lightId, cascade, depth.Image.Width, target.CasterDraws, casters)
            { CulledInstances = culled, DisplacementCulledInstances = displacementCulled });
    }
    private bool ApplyDirectionalShadowBarrier(GraphBarrier barrier)
    {
        foreach(var target in _directionalShadows.Values)for(int index=0;index<target.Maps.Length;index++)
        {
            if(ShadowResource(target.Definition,index)!=barrier.ResourceId)continue;
            var src=Stage(barrier.SourceStage);var dst=Stage(barrier.DestinationStage);var sa=Mask(barrier.SourceMask);var da=Mask(barrier.DestinationMask);var image=target.Maps[index].Depth.Image;
            Transition(image,Layout(barrier.OldLayout),Layout(barrier.NewLayout),src,dst,sa,da);_executedBarriers.Add(new(barrier,image.Handle.Handle,0,(uint)src,(uint)dst,(uint)sa,(uint)da,"vkCmdPipelineBarrier-image"));return true;
        }
        return false;
    }
    private void DestroyDirectionalShadowMap(DirectionalShadowMapTarget target,bool freeBuffersAndImage)
    {
        if (target.AttributeSet.Handle != 0)
        {
            _localShadowAttributeSets.Remove(target.Depth.Set.Handle);
            target.AttributeSet = default;
            Destroyed();
        }
        if(target.Pool.Handle!=0){_vk.DestroyDescriptorPool(_device,target.Pool,null);Destroyed();target.Pool=default;if(target.Depth.Set.Handle!=0){Destroyed();target.Depth.Set=default;}}
        if(target.Depth.Framebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,target.Depth.Framebuffer,null);Destroyed();target.Depth.Framebuffer=default;}
        if(freeBuffersAndImage){if(target.Uniform is not null){Free(target.Uniform);target.Uniform=null;}if(target.Depth.Image is not null)Free(target.Depth.Image);}
    }
    private void DestroyDirectionalShadows()
    {foreach(var target in _directionalShadows.Values)foreach(var map in target.Maps)DestroyDirectionalShadowMap(map,false);}
    public DirectionalShadowObservation[] InspectDirectionalShadows()
    {
        Own();return _directionalShadows.Values.OrderBy(t=>t.Definition.Id,StringComparer.Ordinal).SelectMany(t=>t.Maps.Select((map,index)=>ShadowObservation(t.Definition,map,index,ShadowResource(t.Definition,index),ShadowPass(t.Definition,index)))).ToArray();
    }
    private DirectionalShadowObservation ShadowObservation(RenderDirectionalShadow definition,DirectionalShadowMapTarget map,int index,string resource,string pass)
    {
        var cascade=definition.IsCascaded?definition.Cascades[index]:null;
        var projection=ShadowMapProjection(definition,index);
        return new(definition.Id,definition.SceneId,definition.LightId,definition.ContentSha256,ShadowMapSize(definition,index),map.Depth.Image.Handle.Handle,map.Depth.Image.View.Handle,map.Depth.Framebuffer.Handle,map.Uniform?.Handle.Handle??0,map.Depth.Set.Handle,resource,pass,map.CasterDraws,_completed)
        {CascadeIndex=index,MapId=ShadowMapId(definition,index),Filter=definition.Filter,NearDepth=cascade?.NearDepth,FarDepth=cascade?.FarDepth,AllocationBytes=checked((long)map.Depth.Image.Allocation+(long)(map.Uniform?.Allocation??0)),ViewProjection=[projection.M11,projection.M12,projection.M13,projection.M14,projection.M21,projection.M22,projection.M23,projection.M24,projection.M31,projection.M32,projection.M33,projection.M34,projection.M41,projection.M42,projection.M43,projection.M44],ValuesRevision=_directionalShadowValueRevisions.GetValueOrDefault(definition.Id,1),DrawnContentSha256=map.DrawnContentSha256,ValuesPending=map.DrawnContentSha256!=definition.ContentSha256,SourceCompletedSubmission=map.SourceCompletedSubmission};
    }
    /// <summary>Explicit export of one retained independent map. No rendering or History advance.</summary>
    public float[] ReadDirectionalShadow(string id)=>ReadDirectionalShadow(id,0);
    public float[] ReadDirectionalShadow(string id,int cascadeIndex)
    {
        Own();if(!_directionalShadows.TryGetValue(id,out var target))throw new RenderContractException("RENDER_SHADOW_ID");if(cascadeIndex<0||cascadeIndex>=target.Maps.Length)throw new RenderContractException("RENDER_SHADOW_CASCADE_INDEX");if(!_pipelineFrameAvailable)throw new RenderContractException("PIPELINE_NO_FRAME");Wait();
        var image=target.Maps[cascadeIndex].Depth.Image;ulong bytes=(ulong)image.Width*image.Height*DepthBytes;
        if(_directionalShadowReadback is null||_directionalShadowReadback.Bytes<bytes){if(_directionalShadowReadback is{} old)Free(old);_directionalShadowReadback=Buffer(bytes,BufferUsageFlags.TransferDstBit);}
        Begin();Transition(image,ImageLayout.DepthStencilReadOnlyOptimal,ImageLayout.TransferSrcOptimal,(PipelineStageFlags.FragmentShaderBit|PipelineStageFlags.ComputeShaderBit),PipelineStageFlags.TransferBit,AccessFlags.ShaderReadBit,AccessFlags.TransferReadBit);
        var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.DepthBit,0,0,1),ImageExtent=new(image.Width,image.Height,1)};_vk.CmdCopyImageToBuffer(_command,image.Handle,ImageLayout.TransferSrcOptimal,_directionalShadowReadback.Handle,1,in copy);
        Transition(image,ImageLayout.TransferSrcOptimal,ImageLayout.DepthStencilReadOnlyOptimal,PipelineStageFlags.TransferBit,(PipelineStageFlags.FragmentShaderBit|PipelineStageFlags.ComputeShaderBit),AccessFlags.TransferReadBit,AccessFlags.ShaderReadBit);
        var host=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,Buffer=_directionalShadowReadback.Handle,Size=bytes,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,in host,0,null);Submit();
        _directionalShadowReadbackObservation=new([new(ShadowResource(target.Definition,cascadeIndex),0,bytes)],bytes,_submitted,_completed);var values=Depth(ReadPipelineBuffer(_directionalShadowReadback,checked((int)bytes)));if(values.Any(v=>!float.IsFinite(v)||v is <0 or >1))throw new RenderContractException("GPU_DEPTH_INVALID");return values;
    }
    public ForwardReadbackObservation? LastDirectionalShadowReadback(){Own();return _directionalShadowReadbackObservation is{} value?value with{Copies=value.Copies.ToArray()}:null;}
}
