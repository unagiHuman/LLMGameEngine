using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record RenderPremultipliedLayerInspection(string PassId,uint[] ObjectIds,long ScratchBytes,long OutputBytes,
    string DepthResource,string IdentityResource,string Ordering);

public sealed unsafe partial class ForwardRenderer
{
    private const string PremultipliedScratchResource="premultiplied-layer-scratch";
    private NativeImage? _premultipliedLayerColor;
    private RenderPass _premultipliedLayerPass;
    private Framebuffer _premultipliedLayerFramebuffer;
    private Dictionary<uint,int>? _premultipliedInstanceIndices;
    private bool UsesPremultipliedLayer => _pipelinePaths?.ColorPipeline?.UsesPremultipliedLayer==true;
    private bool HasLateMaterialShadows => UsesLateTransparentLayer && _materialProgramLibrary?.Programs.Values
        .Any(p=>(MaterialShaderAuthoring.IsPremultiplied(p.Fragment)||MaterialShaderAuthoring.IsStraightAlpha(p.Fragment))&&MaterialShaderAuthoring.ShadowResources(p.Fragment).Length>0)==true;

    public RenderPremultipliedLayerInspection? InspectPremultipliedLayer()
    {
        Own();var pass=_pipelinePaths?.ColorPipeline?.Passes.SingleOrDefault(p=>p.PremultipliedLayer is not null);
        return pass is null?null:new(pass.Id,pass.PremultipliedLayer!.Selection.ObjectIds.ToArray(),
            checked((long)_renderWidth*_renderHeight*16),checked((long)_renderWidth*_renderHeight*16),"depth","objectId",
            "Scene instance order; existing index order inside each mesh. Author owns transparent overlap ordering; no OIT or implicit sort.");
    }
    private void ValidatePremultipliedLayerScene(ForwardScene scene)
    {
        if(!UsesLateTransparentLayer)return;
        var selection=LateTransparentSelection;
        var actual=scene.Instances.Select(i=>i.ObjectId).ToHashSet();
        foreach(uint id in selection.ObjectIds)if(!actual.Contains(id))throw new RenderContractException("PREMULTIPLIED_LAYER_OBJECT_ID: "+id);
        foreach(var instance in scene.Instances)
        {
            bool selected=selection.ObjectIds.Contains(instance.ObjectId);
            var material=scene.Materials[instance.MaterialIndex];
            if(selected!=IsLateMaterial(material))throw new RenderContractException("PREMULTIPLIED_LAYER_SELECTION_BLEND: "+instance.ObjectId);
            if(selected&&instance.CastShadow)throw new RenderContractException("PREMULTIPLIED_LAYER_CAST_SHADOW_UNSUPPORTED");
        }
    }
    private void CreatePremultipliedLayer()
    {
        if(!UsesLateTransparentLayer)return;
        _pipelinePaths!.ColorPipeline!.ValidatePremultipliedLayerPlan();_pipelinePaths.ColorPipeline.ValidateSortedAlphaLayerPlan();
        if(!FusedDeferredFrame||!Capabilities.Supports(RenderPremultipliedLayerDefinition.Capability))
            throw new RenderContractException("PREMULTIPLIED_LAYER_FUSED_DEFERRED_REQUIRED");
        if(UsesTransparentTemporal||UsesOpaqueDepthPhase)throw new RenderContractException("PREMULTIPLIED_LAYER_TEMPORAL_OR_OPAQUE_SAMPLE_UNSUPPORTED");
        var target=GBuffer(_deferredGeometry!);
        _premultipliedLayerColor=Image(_renderWidth,_renderHeight,Format.R32G32B32A32Sfloat,
            ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.TransferSrcBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.ColorBit);
        AttachmentDescription* attachments=stackalloc AttachmentDescription[3];
        attachments[0]=Attachment(Format.R32G32B32A32Sfloat,ImageLayout.ColorAttachmentOptimal);
        attachments[1]=Attachment(Format.R32Uint,ImageLayout.ColorAttachmentOptimal);
        attachments[2]=Attachment(_depthFormat,ImageLayout.DepthStencilReadOnlyOptimal);
        for(int i=0;i<3;i++)attachments[i].LoadOp=AttachmentLoadOp.Load;
        AttachmentReference* colors=stackalloc AttachmentReference[2]{new(0,ImageLayout.ColorAttachmentOptimal),new(1,ImageLayout.ColorAttachmentOptimal)};
        var depth=new AttachmentReference(2,ImageLayout.DepthStencilReadOnlyOptimal);
        var subpass=new SubpassDescription{PipelineBindPoint=PipelineBindPoint.Graphics,ColorAttachmentCount=2,PColorAttachments=colors,PDepthStencilAttachment=&depth};
        var create=new RenderPassCreateInfo{SType=StructureType.RenderPassCreateInfo,AttachmentCount=3,PAttachments=attachments,SubpassCount=1,PSubpasses=&subpass};
        Check(_vk.CreateRenderPass(_device,in create,null,out _premultipliedLayerPass),"CreatePremultipliedLayerPass");Created();
        ImageView* views=stackalloc ImageView[3]{_premultipliedLayerColor.View,target.Ids!.View,target.Depth!.View};
        var framebuffer=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=_premultipliedLayerPass,
            AttachmentCount=3,PAttachments=views,Width=_renderWidth,Height=_renderHeight,Layers=1};
        Check(_vk.CreateFramebuffer(_device,in framebuffer,null,out _premultipliedLayerFramebuffer),"CreatePremultipliedLayerFramebuffer");Created();
    }
    private void AddPremultipliedLayerGraphResources(List<GraphResource> resources)
    {
        if(!UsesLateTransparentLayer)return;
        resources.Add(new(PremultipliedScratchResource,"color","RGBA32_SFLOAT",false,null));
        foreach(var shadow in _directionalShadows.Values)for(int i=0;i<shadow.Maps.Length;i++)
        {
            string id=ShadowResource(shadow.Definition,i);
            if(!resources.Any(r=>r.Id==id))resources.Add(new(id,"depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",true,null){InitialAccess="sampled-read"});
        }
    }
    private GraphAccess[] PremultipliedLayerAccesses(EffectStep step)
        =>new GraphAccess[]{new(step.Input,"transfer-read"),new(step.Output,"transfer-write"),
            new(PremultipliedScratchResource,"color-write"),new("depth","compute-sampled-read"),new("objectId","compute-sampled-read")}
            .Concat(_directionalShadows.Values.SelectMany(s=>Enumerable.Range(0,s.Maps.Length).Select(i=>new GraphAccess(ShadowResource(s.Definition,i),"sampled-read")))).ToArray();
    private bool ApplyPremultipliedLayerBarrier(GraphBarrier barrier)
    {
        if(barrier.ResourceId!=PremultipliedScratchResource)return false;
        var image=_premultipliedLayerColor!;var src=Stage(barrier.SourceStage);var dst=Stage(barrier.DestinationStage);
        var source=Mask(barrier.SourceMask);var destination=Mask(barrier.DestinationMask);
        Transition(image,Layout(barrier.OldLayout),Layout(barrier.NewLayout),src,dst,source,destination);
        _executedBarriers.Add(new(barrier,image.Handle.Handle,0,(uint)src,(uint)dst,(uint)source,(uint)destination,"vkCmdPipelineBarrier-premultiplied-layer"));return true;
    }
    private bool RecordPremultipliedLayer(string passId,ForwardFrameInput input,ShadowTarget frame,List<ForwardInstance> instances,ref int draws)
    {
        if(!UsesLateTransparentLayer)return false;
        EffectStep? step = null;
        foreach (var s in _effectSteps)
            if (s.Id==passId&&(s.Custom?.PremultipliedLayer is not null||s.Custom?.SortedAlphaLayer is not null)) { step = s; break; }
        if(step is null)return false;
        var selected=LateTransparentSelection.ObjectIds;
        // Keep the author's Scene order separate from the prepared GPU slot order.
        // Negative complements mark culled slots; generated streams retain the
        // existing conservative forced-visible policy. Capacity is scene-bounded.
        var order=_premultipliedInstanceIndices??=new Dictionary<uint,int>(4096);
        order.Clear();
        for(int i=0;i<selected.Count;i++)order.Add(selected[i],-1);
        for(int i=0;i<instances.Count;i++)
        {
            var instance=instances[i];if(!order.ContainsKey(instance.ObjectId))continue;
            bool forced=_legacyDeferredDraws||_geometryStreams.ContainsKey(input.Scene.Meshes[instance.MeshIndex].Id);
            order[instance.ObjectId]=forced?i:~i;
        }
        for(int i=0;i<_prepared.VisibleCount;i++)
            if(order.TryGetValue(_prepared.At(i).ObjectId,out int index)&&index<0)order[_prepared.At(i).ObjectId]=~index;
        var color=_premultipliedLayerColor!;var target=GBuffer(_deferredGeometry!);var ids=target.Ids!;var depth=target.Depth!;
        var source=_pipelineBuffers[step.Input];var output=_pipelineBuffers[step.Output];
        ulong bytes=(ulong)_renderWidth*_renderHeight*16;
        if(source.Bytes!=bytes||output.Bytes!=bytes)throw new RenderContractException("PREMULTIPLIED_LAYER_EXTENT");
        Transition(color,ImageLayout.ColorAttachmentOptimal,ImageLayout.TransferDstOptimal,PipelineStageFlags.ColorAttachmentOutputBit,PipelineStageFlags.TransferBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.TransferWriteBit);
        var region=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_renderWidth,_renderHeight,1)};
        _vk.CmdCopyBufferToImage(_command,source.Handle,color.Handle,ImageLayout.TransferDstOptimal,1,in region);
        Transition(color,ImageLayout.TransferDstOptimal,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.TransferWriteBit,AccessFlags.ColorAttachmentReadBit|AccessFlags.ColorAttachmentWriteBit);
        Transition(ids,ImageLayout.ShaderReadOnlyOptimal,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,AccessFlags.ColorAttachmentReadBit);
        Transition(depth,ImageLayout.DepthStencilReadOnlyOptimal,ImageLayout.DepthStencilReadOnlyOptimal,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit,AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,AccessFlags.DepthStencilAttachmentReadBit);
        var begin=new RenderPassBeginInfo{SType=StructureType.RenderPassBeginInfo,RenderPass=_premultipliedLayerPass,Framebuffer=_premultipliedLayerFramebuffer,RenderArea=new(new(0,0),new(_renderWidth,_renderHeight))};
        _vk.CmdBeginRenderPass(_command,in begin,SubpassContents.Inline);Viewport(_renderWidth,_renderHeight);
        foreach(var authored in UsesSortedAlphaLayer?RenderSceneTransparency.Sort(input.Scene):input.Scene.Instances)
        {
            if(!order.TryGetValue(authored.ObjectId,out int i)||i<0)continue;
            var material=_materials[input.Scene.Materials[instances[i].MaterialIndex].Id];
            BindMaterialProgram(material,frame.Set,false);_materialProgramsDrawnForward.Add(input.Scene.Materials[instances[i].MaterialIndex].Id);
            Draw(input.Scene,instances[i],i,1);draws++;
        }
        _vk.CmdEndRenderPass(_command);
        Transition(ids,ImageLayout.ColorAttachmentOptimal,ImageLayout.ShaderReadOnlyOptimal,PipelineStageFlags.ColorAttachmentOutputBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.ColorAttachmentReadBit,AccessFlags.ShaderReadBit);
        Transition(depth,ImageLayout.DepthStencilReadOnlyOptimal,ImageLayout.DepthStencilReadOnlyOptimal,PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.DepthStencilAttachmentReadBit,AccessFlags.ShaderReadBit);
        Transition(color,ImageLayout.ColorAttachmentOptimal,ImageLayout.TransferSrcOptimal,PipelineStageFlags.ColorAttachmentOutputBit,PipelineStageFlags.TransferBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.TransferReadBit);
        _vk.CmdCopyImageToBuffer(_command,color.Handle,ImageLayout.TransferSrcOptimal,output.Handle,1,in region);
        Transition(color,ImageLayout.TransferSrcOptimal,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.TransferReadBit,AccessFlags.ColorAttachmentWriteBit);
        return true;
    }
    private void DestroyPremultipliedLayer()
    {
        if(_premultipliedLayerFramebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,_premultipliedLayerFramebuffer,null);Destroyed();_premultipliedLayerFramebuffer=default;}
        if(_premultipliedLayerPass.Handle!=0){_vk.DestroyRenderPass(_device,_premultipliedLayerPass,null);Destroyed();_premultipliedLayerPass=default;}
        if(_premultipliedLayerColor is not null){Free(_premultipliedLayerColor);_premultipliedLayerColor=null;}
    }
}
