using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned same-view Surface raster producer. Images are retained on the GPU until explicitly read.</summary>
public sealed class RenderGBufferProducer
{
    internal ForwardRenderer Owner {get;}
    public string Id {get;}
    public string SceneId {get;}
    public string ViewId {get;}
    public int Width {get;}
    public int Height {get;}
    public RenderGBufferLayout Layout {get;}
    internal RenderGBufferProducer(ForwardRenderer owner,string id,string scene,string view,int width,int height,RenderGBufferLayout layout)
    {Owner=owner;Id=id;SceneId=scene;ViewId=view;Width=width;Height=height;Layout=layout;}
}
public sealed record GBufferImageInspection(string Id,string Format,ulong Image,ulong View,long LogicalBytes,long AllocationBytes);
public sealed record GBufferProducerInspection(string Id,string SceneId,string ViewId,int Width,int Height,string LayoutSha256,
    long LogicalBytes,long AllocationBytes,long MemoryBudget,long DrawRevision,int DrawCalls,long CompletedSubmission,
    GBufferImageInspection[] Images,string[] ProgramCacheKeys)
{
    public int VisibleCount{get;init;}public int CulledCount{get;init;}public int InstanceDrawCalls{get;init;}
    /// <summary>The owner submission that last completed this producer's raster draw; explicit later diagnostics do not advance it.</summary>
    public long SourceCompletedSubmission{get;init;}
}
public sealed record GBufferDrawObservation(string ProducerId,long DrawRevision,long CompletedSubmission,int DrawCalls,
    CompiledRenderGraph Graph,long ImageReadbackBytes,long CpuImageTransferBytes);
public sealed record GBufferPlaneCapture(string ProducerId,string AttachmentId,int X,int Y,int Width,int Height,string Format,
    float[] Values,uint[] ObjectIds,long DrawRevision,long CompletedSubmission);

public sealed unsafe partial class ForwardRenderer
{
    private sealed class GBufferTarget
    {
        public RenderGBufferProducer Handle=null!;
        public RenderGBufferPackage Default=null!;
        public Dictionary<string,RenderGBufferPackage> Programs=new(StringComparer.Ordinal);
        public Dictionary<string,Pipeline> Pipelines=new(StringComparer.Ordinal);
        public NativeImage[] Colors=[];
        public NativeImage? Ids,Depth;
        public NativeBuffer? Staging;
        public RenderPass Pass;
        public Framebuffer Framebuffer;
        public QueryPool TimingQueries;
        public DeferredGpuStageTiming[] GpuTimings=[];
        public long Budget,LogicalBytes,Revision,SourceCompletedSubmission;
        public int DrawCalls,VisibleCount,CulledCount,InstanceDrawCalls;
        public ForwardFrameInput? Frame;
        public byte[] FrameUniform=[];
        public CompiledRenderGraph? Graph;
        public string GraphShadowHash="";
    }
    private readonly Dictionary<string,GBufferTarget> _gBuffers=new(StringComparer.Ordinal);
    private readonly bool _legacyDeferredDraws=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_DEFERRED_DRAWS")=="1";

    /// <summary>Creates independent Surface attachments. Package input IR/ABI must match the current Material library.</summary>
    public RenderGBufferProducer CreateGBufferProducer(string id,string sceneId,string viewId,RenderGBufferPackage defaultPackage,
        IReadOnlyDictionary<string,RenderGBufferPackage>? programs,int width,int height,long memoryBudget=64L*1024*1024)
    {
        Own();RenderCompositionDeclaration.Id(id);RenderCompositionDeclaration.Id(sceneId);RenderCompositionDeclaration.Id(viewId);
        ArgumentNullException.ThrowIfNull(defaultPackage);
        if(_gBuffers.ContainsKey(id))throw new RenderContractException("GBUFFER_PRODUCER_ID");
        if(_gBuffers.Count>=4)throw new RenderContractException("GBUFFER_PRODUCER_CAPACITY");
        if(width is <1 or >2048||height is <1 or >2048)throw new RenderContractException("GBUFFER_EXTENT");
        if(memoryBudget is <1048576 or >268435456)throw new RenderContractException("GBUFFER_MEMORY_BUDGET");
        MatchGBufferPackage(defaultPackage,_defaultMaterialPackage);
        var named=programs is null?new Dictionary<string,RenderGBufferPackage>(StringComparer.Ordinal):new(programs,StringComparer.Ordinal);
        if(ActiveDeviceBudget is null&&named.Count>MaterialProgramLibrary.MaximumPrograms)throw new RenderContractException("GBUFFER_PROGRAM_CAPACITY");
        foreach(var pair in named)
        {
            if(_materialProgramLibrary is null||!_materialProgramLibrary.Programs.TryGetValue(pair.Key,out var material))throw new RenderContractException("GBUFFER_MATERIAL_PROGRAM");
            MatchGBufferPackage(pair.Value,material);
            if(pair.Value.Layout.ContentSha256!=defaultPackage.Layout.ContentSha256)throw new RenderContractException("GBUFFER_LAYOUT_MISMATCH");
        }
        int colorCount=defaultPackage.Layout.Attachments.Length;
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);
        if(properties.Limits.MaxColorAttachments<(uint)(colorCount+1))throw new RenderContractException("GBUFFER_DEVICE_ATTACHMENTS");
        foreach(var attachment in defaultPackage.Layout.Attachments)
            ValidateGBufferFormat(GBufferNativeFormat(attachment),ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,width,height);
        ValidateGBufferFormat(Format.R32Uint,ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,width,height);
        ValidateGBufferFormat(_depthFormat,ImageUsageFlags.DepthStencilAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,width,height);
        long logical=defaultPackage.Layout.LogicalBytes(width,height,(int)DepthBytes);
        if(logical>memoryBudget)throw new RenderContractException("GBUFFER_MEMORY_BUDGET");
        var target=new GBufferTarget{Handle=new(this,id,sceneId,viewId,width,height,defaultPackage.Layout),Default=defaultPackage,Programs=named,Budget=memoryBudget,LogicalBytes=logical};
        Wait();
        try
        {
            target.TimingQueries=CreateDeferredStageQueries(2);
            target.Colors=new NativeImage[colorCount];
            var attachments=defaultPackage.Layout.Attachments;
            for(int i=0;i<colorCount;i++)target.Colors[i]=Image((uint)width,(uint)height,GBufferNativeFormat(attachments[i]),ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.ColorBit);
            target.Ids=Image((uint)width,(uint)height,Format.R32Uint,ImageUsageFlags.ColorAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.ColorBit);
            target.Depth=Image((uint)width,(uint)height,_depthFormat,ImageUsageFlags.DepthStencilAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,ImageAspectFlags.DepthBit);
            CreateGBufferPass(target);
            target.Pipelines.Add("",Pipeline(defaultPackage.Asset("vertex"),defaultPackage.Asset("gbuffer"),target.Pass,_pipelineLayout,false,false,surfaceAttachmentCount:(uint)(colorCount+1),deformationMotion:defaultPackage.Layout.UsesDeformationMotion));
            foreach(var pair in named)
            {
                var layout=_materialProgramPipelines[pair.Key].Layout;
                target.Pipelines.Add(pair.Key,Pipeline(pair.Value.Asset("vertex"),pair.Value.Asset("gbuffer"),target.Pass,layout,false,false,surfaceAttachmentCount:(uint)(colorCount+1),deformationMotion:defaultPackage.Layout.UsesDeformationMotion));
            }
            _gBuffers.Add(id,target);return target.Handle;
        }
        catch{DestroyGBuffer(target);throw;}
    }
    private static void MatchGBufferPackage(RenderGBufferPackage package,MaterialShaderPackage? material)
    {
        ArgumentNullException.ThrowIfNull(package);
        if(material is null||package.Fragment.IrSha256!=material.Fragment.IrSha256||package.Vertex.IrSha256!=material.Vertex.IrSha256
            ||package.Manifest.BindingAbi!=material.Manifest.BindingAbi)throw new RenderContractException("GBUFFER_MATERIAL_CONTRACT");
    }
    private void ValidateGBufferFormat(Format format,ImageUsageFlags usage,int width,int height)
    {
        Result result=_vk.GetPhysicalDeviceImageFormatProperties(_physical,format,ImageType.Type2D,ImageTiling.Optimal,usage,0,out var properties);
        if(result!=Result.Success||properties.MaxExtent.Width<width||properties.MaxExtent.Height<height||(properties.SampleCounts&SampleCountFlags.Count1Bit)==0)
            throw new RenderContractException("GBUFFER_DEVICE_FORMAT: "+format+" usage="+usage);
    }
    private static Format GBufferNativeFormat(RenderGBufferAttachment attachment)
        =>attachment.StorageFormat switch
        {
            RenderGBufferAttachmentFormat.Rgba32Float=>Format.R32G32B32A32Sfloat,
            RenderGBufferAttachmentFormat.Rgba16Float=>Format.R16G16B16A16Sfloat,
            RenderGBufferAttachmentFormat.Rg32Float=>Format.R32G32Sfloat,
            _=>throw new RenderContractException("GBUFFER_FORMAT")
        };
    private void CreateGBufferPass(GBufferTarget target)
    {
        int n=target.Colors.Length;uint total=(uint)(n+2);
        AttachmentDescription* attachments=stackalloc AttachmentDescription[10];
        AttachmentReference* refs=stackalloc AttachmentReference[9];ImageView* views=stackalloc ImageView[10];
        for(int i=0;i<=n;i++)
        {
            var image=i==n?target.Ids!:target.Colors[i];
            attachments[i]=Attachment(image.Format,ImageLayout.ColorAttachmentOptimal);refs[i]=new((uint)i,ImageLayout.ColorAttachmentOptimal);views[i]=image.View;
        }
        attachments[n+1]=Attachment(_depthFormat,ImageLayout.DepthStencilAttachmentOptimal);views[n+1]=target.Depth!.View;
        var depth=new AttachmentReference((uint)(n+1),ImageLayout.DepthStencilAttachmentOptimal);
        var subpass=new SubpassDescription{PipelineBindPoint=PipelineBindPoint.Graphics,ColorAttachmentCount=(uint)(n+1),PColorAttachments=refs,PDepthStencilAttachment=&depth};
        var create=new RenderPassCreateInfo{SType=StructureType.RenderPassCreateInfo,AttachmentCount=total,PAttachments=attachments,SubpassCount=1,PSubpasses=&subpass};
        Check(_vk.CreateRenderPass(_device,in create,null,out target.Pass),"CreateGBufferPass");Created();
        var fb=new FramebufferCreateInfo{SType=StructureType.FramebufferCreateInfo,RenderPass=target.Pass,AttachmentCount=total,PAttachments=views,Width=(uint)target.Handle.Width,Height=(uint)target.Handle.Height,Layers=1};
        Check(_vk.CreateFramebuffer(_device,in fb,null,out target.Framebuffer),"CreateGBufferFramebuffer");Created();
    }
    private GBufferTarget GBuffer(RenderGBufferProducer producer)
    {
        ArgumentNullException.ThrowIfNull(producer);
        if(!ReferenceEquals(producer.Owner,this)||!_gBuffers.TryGetValue(producer.Id,out var target)||!ReferenceEquals(target.Handle,producer))throw new RenderContractException("GBUFFER_OWNER");
        return target;
    }
    /// <summary>Rasterizes Surface fields and their explicitly declared same-frame Shadow inputs, without Forward lighting, UI or image readback.</summary>
    public GBufferDrawObservation DrawGBuffer(RenderGBufferProducer producer,RenderSceneFrame scene,string sceneId)
    {
        Own();var target=GBuffer(producer);ArgumentNullException.ThrowIfNull(scene);
        if(sceneId!=producer.SceneId||scene.CameraId!=producer.ViewId)throw new RenderContractException("GBUFFER_SCENE_VIEW");
        var input=scene.ToForwardFrameInput();
        RejectMaterialShadowRadius(input.Scene);
        if(input.Scene.Meshes.Any(m=>m.GpuMorph is not null))
            throw new RenderContractException("GPU_MORPH_PIPELINE_DRAW_REQUIRED");
        if(input.Scene.Meshes.Any(m=>m.GpuSkinning is not null))
            throw new RenderContractException("GPU_SKIN_PIPELINE_DRAW_REQUIRED");
        // Only the complete pipeline prepares the previous successful vertex stream.
        // An existing Deferred owner does not authorize a standalone candidate to
        // reuse that stream, especially after the candidate's vertex count changed.
        if(producer.Layout.UsesDeformationMotion&&input.Scene.Meshes.Any(m=>m.FixedTopologyMotion))
            throw new RenderContractException("CPU_DEFORMATION_PIPELINE_MOTION_REQUIRED");
        return DrawGBufferCore(target,input);
    }
    private sealed record PreparedGBufferDraw(ForwardFrameInput Input,List<ForwardInstance> Instances,CompiledRenderGraph Graph,byte[] Uniform,bool[] Visible)
    {
        public DescriptorSet FrameSet{get;init;}
        public PreparedMaterialShadowReceipt[] MaterialShadowReceipts{get;set;}=[];
    }
    private GBufferDrawObservation DrawGBufferCore(GBufferTarget target,ForwardFrameInput input,bool snapshotGraph=true)
    {
        if(HasGeneratedGeometry)throw new RenderContractException("RENDER_GEOMETRY_PIPELINE_DRAW_REQUIRED");
        if(HasMaterialFields)throw new RenderContractException("MATERIAL_FIELD_PIPELINE_DRAW_REQUIRED");
        var prepared=PrepareGBufferDraw(target,input);Begin();int draws=RecordGBufferDraw(target,prepared);Submit();CompleteGBufferDraw(target,prepared,draws);
        return new(target.Handle.Id,target.Revision,_completed,draws,snapshotGraph?SnapshotGraph(prepared.Graph):prepared.Graph,0,0);
    }
    private PreparedGBufferDraw PrepareGBufferDraw(GBufferTarget target,ForwardFrameInput input,PreparedFrameAssets? preparedAssets=null)
    {
        var producer=target.Handle;
        if(producer.Layout.UsesDeformationMotion)
        {
            if(input.Scene.Meshes.Any(m=>m.FixedTopologyMotion)&&!IsDeferred)
                throw new RenderContractException("CPU_DEFORMATION_PIPELINE_MOTION_REQUIRED");
            EnsureCpuDeformationFallback(input.Scene);
        }
        if(preparedAssets is null)
        {
            ForwardFrameValidation.Validate(input);_cpuFrameValidations++;ValidateMaterialPrograms(input.Scene);_cpuMaterialValidations++;
            ValidateSceneCapacity(input.Scene);
        }
        else RequirePreparedFrame(preparedAssets,input);
        ProfileMark("deferred-geometry-frame-validation");
        foreach(var material in input.Scene.Materials)
        {
            if(IsLateMaterial(material))continue;
            if(material.Blend!=ForwardMaterialBlend.Opaque)throw new RenderContractException("GBUFFER_MATERIAL_BLEND_UNSUPPORTED");
            var binding=ResolveMaterialProgram(material);
            if(binding is not null&&!target.Programs.ContainsKey(binding.ProgramId))throw new RenderContractException("GBUFFER_MATERIAL_PROGRAM: "+binding.ProgramId);
        }
        ProfileMark("deferred-geometry-program-selection");
        // Public standalone draws retain their full validation/preparation. Batched pipeline draws carry a
        // proof for the exact private frame whose native assets were already prepared at the entry point.
        if(preparedAssets is null){Wait();foreach(var mesh in input.Scene.Meshes)EnsureMesh(mesh);foreach(var material in input.Scene.Materials)EnsureMaterial(material);}
        ProfileMark("deferred-geometry-asset-ensure");
        PrepareGrassPopulation(target,input.Scene);
        var instances=RenderLodCrossfade.DrawInstances(input.Scene);
        _grassBatching=input.Scene.GpuGrassWindTick is not null&&input.Instanced&&!_legacyDeferredDraws;
        if(input.Scene.GpuGrassWindTick is not null)instances=instances.OrderBy(i=>i.MaterialIndex).ThenBy(i=>i.MeshIndex).ThenBy(i=>i.ObjectId).ToList();
        WriteUniform(input,128);WriteInstances(input.Scene,instances);
        ProfileMark("deferred-geometry-uniform-instance-upload");
        var graph=GBufferGraph(target);_frameCopies.Clear();_lastReadbackObservation=null;
        bool[] visible;
        if(_cpuJobs is null)
        {
            visible=new bool[instances.Count];
            for(int i=0;i<instances.Count;i++)visible[i]=_legacyDeferredDraws||instances[i].GpuGrassWind||_geometryStreams.ContainsKey(input.Scene.Meshes[instances[i].MeshIndex].Id)||PreparedRenderWorld.IsVisible(input.Scene,instances[i],1e-5f);
        }
        else
        {
            // Native ownership/cache decisions remain on this lane. Workers read the exact
            // private frame and write disjoint bool indices; order is unchanged after join.
            var forced=new bool[instances.Count];
            for(int i=0;i<instances.Count;i++)forced[i]=_legacyDeferredDraws||instances[i].GpuGrassWind||_geometryStreams.ContainsKey(input.Scene.Meshes[instances[i].MeshIndex].Id);
            visible=_cpuJobs.Cull(input.Scene,instances,forced);
        }
        if(UsesLateTransparentLayer)for(int i=0;i<instances.Count;i++)
            if(IsLateMaterial(input.Scene.Materials[instances[i].MaterialIndex]))visible[i]=false;
        ProfileMark("deferred-geometry-culling");ProfileMark("deferred-geometry-prepare");
        if(input.Scene.GpuGrassWindTick is not null)for(int i=0;i<instances.Count;i++)if(instances[i].GpuGrassWind)visible[i]=true;
        var uniform=_uniformBytes.AsSpan(0,ForwardLayout.FrameBytes).ToArray();PrepareGBufferMaterialShadows(target,input,uniform);
        return new(input,instances,graph,uniform,visible);
    }
    private int RecordGBufferDraw(GBufferTarget target,PreparedGBufferDraw prepared)
    {
        var producer=target.Handle;var input=prepared.Input;var instances=prepared.Instances;
        ResetDeferredStageQueries(target.TimingQueries,2);WriteDeferredStageTimestamp(target.TimingQueries,0,false);
        RecordGrassPopulation();RecordGBufferMaterialShadows(target,prepared);
        foreach(var image in target.Colors.Append(target.Ids!).Append(target.Depth!))
            Transition(image,ImageLayout.Undefined,image==target.Depth?ImageLayout.DepthStencilAttachmentOptimal:ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.TopOfPipeBit,image==target.Depth?PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit:PipelineStageFlags.ColorAttachmentOutputBit,0,image==target.Depth?AccessFlags.DepthStencilAttachmentWriteBit:AccessFlags.ColorAttachmentWriteBit);
        ClearValue* clears=stackalloc ClearValue[10];int n=target.Colors.Length;
        for(int i=0;i<n;i++)clears[i]=new(){Color=new ClearColorValue(0f,0f,0f,0f)};
        clears[n]=new(){Color=new ClearColorValue(0u,0u,0u,0u)};clears[n+1]=new(){DepthStencil=new(1,0)};
        var pass=new RenderPassBeginInfo{SType=StructureType.RenderPassBeginInfo,RenderPass=target.Pass,Framebuffer=target.Framebuffer,RenderArea=new(new(0,0),new((uint)producer.Width,(uint)producer.Height)),ClearValueCount=(uint)(n+2),PClearValues=clears};
        _vk.CmdBeginRenderPass(_command,in pass,SubpassContents.Inline);Viewport((uint)producer.Width,(uint)producer.Height);
        DescriptorSet frame=prepared.FrameSet.Handle==0?_shadows[128].Set:prepared.FrameSet;int draws=0,instanceDraws=0;DescriptorSet* sets=stackalloc DescriptorSet[3];
        _grassColorInstances=0;_grassColorDraws=0;
        for(int i=0;i<instances.Count;)
        {
            if(!prepared.Visible[i]){i++;continue;}
            int count=1;
            if(input.Instanced&&!_legacyDeferredDraws)
                while(i+count<instances.Count&&prepared.Visible[i+count]&&instances[i+count].MeshIndex==instances[i].MeshIndex&&instances[i+count].MaterialIndex==instances[i].MaterialIndex)count++;
            var material=input.Scene.Materials[instances[i].MaterialIndex];var gpu=_materials[material.Id];var binding=gpu.Binding;
            var layout=binding is not null?gpu.Program!.Layout:_pipelineLayout;
            _vk.CmdBindPipeline(_command,PipelineBindPoint.Graphics,target.Pipelines[binding?.ProgramId??""]);
            sets[0]=frame;sets[1]=gpu.Set;sets[2]=gpu.ProgramSet;
            _vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Graphics,layout,0,binding is not null&&gpu.Program!.Bound?3u:2u,sets,0,null);
            Draw(input.Scene,instances[i],i,count,target.Handle.Layout.UsesDeformationMotion);draws++;if(count>1)instanceDraws++;i+=count;
            if(instances[i-count].GpuGrassWind){_grassColorInstances+=count;_grassColorDraws++;}
        }
        if(_grassPopulationActive){foreach(var batch in _grassPopulation!.Definition.Batches.Select((b,index)=>(b,index))){
            var gpu=_materials[batch.b.MaterialId];var layout=gpu.Program!.Layout;_vk.CmdBindPipeline(_command,PipelineBindPoint.Graphics,target.Pipelines[gpu.Binding!.ProgramId]);sets[0]=frame;sets[1]=gpu.Set;sets[2]=gpu.ProgramSet;
            _vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Graphics,layout,0,gpu.Program.Bound?3u:2u,sets,0,null);DrawGrassIndirect(batch.index,0);draws++;_grassColorDraws++;
        }_grassColorInstances=-1;}
        _vk.CmdEndRenderPass(_command);
        foreach(var image in target.Colors.Append(target.Ids!))Transition(image,ImageLayout.ColorAttachmentOptimal,ImageLayout.ShaderReadOnlyOptimal,PipelineStageFlags.ColorAttachmentOutputBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.ColorAttachmentWriteBit,AccessFlags.ShaderReadBit);
        Transition(target.Depth!,ImageLayout.DepthStencilAttachmentOptimal,ImageLayout.DepthStencilReadOnlyOptimal,PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.DepthStencilAttachmentWriteBit,AccessFlags.ShaderReadBit);
        WriteDeferredStageTimestamp(target.TimingQueries,1,true);ProfileMark("deferred-geometry-record");
        target.VisibleCount=prepared.Visible.Count(v=>v);target.CulledCount=instances.Count-target.VisibleCount;target.InstanceDrawCalls=instanceDraws;
        return draws;
    }
    private void CompleteGBufferDraw(GBufferTarget target,PreparedGBufferDraw prepared,int draws)
    {
        var producer=target.Handle;var input=prepared.Input;
        ProfileMark(_deferredFramePendingSubmission>0?"deferred-frame-submit-and-fence":"deferred-geometry-submit-and-fence");
        target.GpuTimings=_gpuProfileActive?ReadDeferredStageQueries(target.TimingQueries,target.Revision+1,("geometry","gbuffer-"+producer.Id+"-raster")):[];
        ProfileMark("deferred-geometry-timestamp-results");
        CompleteGBufferMaterialShadows(target,prepared);
        target.Revision++;target.SourceCompletedSubmission=_completed;target.DrawCalls=draws;target.Frame=prepared.Input;target.FrameUniform=prepared.Uniform;_activeMaterialIds=input.Scene.Materials.Select(m=>m.Id).ToArray();
    }
    private CompiledRenderGraph GBufferGraph(GBufferTarget target)
    {
        string shadowHash=string.Join("/",GBufferMaterialShadowTargets(target).OrderBy(s=>s.Definition.Id,StringComparer.Ordinal).Select(s=>s.Definition.ContentSha256));
        if(!_legacyFrameMetadata&&target.Graph is {} cached&&target.GraphShadowHash==shadowHash)return cached;
        target.GraphShadowHash=shadowHash;
        string Prefix(string name)=>"gbuffer-"+target.Handle.Id+"-"+name;
        var resources=target.Handle.Layout.Attachments.Select(a=>new GraphResource(Prefix(a.Id),"color",a.Format,false,null)).ToList();
        resources.Add(new(Prefix("objectId"),"color","R32_UINT",false,null));resources.Add(new(Prefix("depth"),"depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",false,null));
        var writes=resources.Select(r=>new GraphAccess(r.Id,r.Kind=="depth"?"depth-write":"color-write")).ToArray();
        var reads=resources.Select(r=>new GraphAccess(r.Id,"compute-sampled-read")).ToArray();
        return target.Graph=AddGeometrySourceGraphInputs(AddGBufferMaterialShadowGraphInputs(target,AddMaterialSourceGraphInputs(RenderGraphCompiler.Compile(new(resources.ToArray(),[new(Prefix("raster"),"Surface attributes, no lighting",writes,[],"ForwardRenderer.DrawGBuffer",target.Default.Manifest.CacheKey),new(Prefix("retain"),"Retain shader-readable attachments",reads,[],"ForwardRenderer.GBufferRetain","")])))));
    }
    /// <summary>Explicit retained attachment/ROI export. The producer is not redrawn and rendering History does not advance.</summary>
    public GBufferPlaneCapture ReadGBuffer(RenderGBufferProducer producer,string attachmentId,int x=0,int y=0,int width=0,int height=0)
    {
        Own();var target=GBuffer(producer);if(target.Revision==0)throw new RenderContractException("GBUFFER_NO_FRAME");
        var declarations=producer.Layout.Attachments;int index=Array.FindIndex(declarations,a=>a.Id==attachmentId);
        NativeImage image=attachmentId=="objectId"?target.Ids!:attachmentId=="depth"?target.Depth!:index>=0?target.Colors[index]:throw new RenderContractException("GBUFFER_ATTACHMENT_ID");
        if(width==0)width=producer.Width;if(height==0)height=producer.Height;
        if(x<0||y<0||width<1||height<1||(long)x+width>producer.Width||(long)y+height>producer.Height)throw new RenderContractException("GBUFFER_CAPTURE_ROI");
        ulong bytes=checked((ulong)width*(ulong)height*(image==target.Depth?DepthBytes:image==target.Ids?4u:(uint)declarations[index].BytesPerPixel));
        if(bytes>4*1024*1024)throw new RenderContractException("GBUFFER_CAPTURE_BUDGET");Wait();
        var staging=EnsureDiagnosticReadback(ref target.Staging,bytes);
        bool depth=image==target.Depth;var before=depth?ImageLayout.DepthStencilReadOnlyOptimal:ImageLayout.ShaderReadOnlyOptimal;
        Begin();Transition(image,before,ImageLayout.TransferSrcOptimal,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.TransferBit,AccessFlags.ShaderReadBit,AccessFlags.TransferReadBit);
        var copy=new BufferImageCopy{ImageSubresource=new(image.Aspect,0,0,1),ImageOffset=new(x,y,0),ImageExtent=new((uint)width,(uint)height,1)};
        _vk.CmdCopyImageToBuffer(_command,image.Handle,ImageLayout.TransferSrcOptimal,staging.Handle,1,in copy);
        Transition(image,ImageLayout.TransferSrcOptimal,before,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.TransferReadBit,AccessFlags.ShaderReadBit);
        var host=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Buffer=staging.Handle,Size=bytes};
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,in host,0,null);Submit();
        byte[] raw;void* pointer=null;Check(_vk.MapMemory(_device,staging.Memory,0,bytes,0,ref pointer),"MapGBuffer");try{raw=new ReadOnlySpan<byte>(pointer,(int)bytes).ToArray();}finally{_vk.UnmapMemory(_device,staging.Memory);}
        float[] values=[];uint[] ids=[];
        if(image==target.Ids){ids=new uint[width*height];for(int i=0;i<ids.Length;i++)ids[i]=BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(i*4,4));}
        else
        {
            bool half=image.Format==Format.R16G16B16A16Sfloat;
            values=depth?Depth(raw):half?DecodeGBufferHalf(raw):MemoryMarshal.Cast<byte,float>(raw.AsSpan()).ToArray();
            if(values.Any(v=>!float.IsFinite(v))||depth&&values.Any(v=>v is <0 or >1))
                throw new RenderContractException(half?"GBUFFER_HALF_NONFINITE: "+producer.Id+"/"+attachmentId:"GBUFFER_GPU_INVALID: "+attachmentId);
        }
        _lastReadbackObservation=new([new("gbuffer-"+producer.Id+"-"+attachmentId,0,bytes)],bytes,_submitted,_completed);
        return new(producer.Id,attachmentId,x,y,width,height,image.Format.ToString(),values,ids,target.Revision,_completed);
    }
    public GBufferProducerInspection InspectGBuffer(RenderGBufferProducer producer)
    {
        Own();var target=GBuffer(producer);var declarations=producer.Layout.Attachments;var images=new List<GBufferImageInspection>();
        for(int i=0;i<target.Colors.Length;i++)images.Add(GBufferImage(declarations[i].Id,target.Colors[i],(uint)declarations[i].BytesPerPixel));
        images.Add(GBufferImage("objectId",target.Ids!,4));images.Add(GBufferImage("depth",target.Depth!,DepthBytes));
        return new(producer.Id,producer.SceneId,producer.ViewId,producer.Width,producer.Height,producer.Layout.ContentSha256,target.LogicalBytes,images.Sum(i=>i.AllocationBytes),target.Budget,target.Revision,target.DrawCalls,_completed,images.ToArray(),target.Programs.Values.Append(target.Default).Select(p=>p.Manifest.CacheKey).ToArray()){VisibleCount=target.VisibleCount,CulledCount=target.CulledCount,InstanceDrawCalls=target.InstanceDrawCalls,SourceCompletedSubmission=target.SourceCompletedSubmission};
    }
    private static GBufferImageInspection GBufferImage(string id,NativeImage image,uint bytes)=>new(id,image.Format.ToString(),image.Handle.Handle,image.View.Handle,checked((long)image.Width*image.Height*bytes),checked((long)image.Allocation));
    private static float[] DecodeGBufferHalf(ReadOnlySpan<byte> bytes)
    {
        var values=new float[bytes.Length/2];
        for(int i=0;i<values.Length;i++)values[i]=(float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(i*2,2)));
        return values;
    }
    public void ReleaseGBufferProducer(RenderGBufferProducer producer)
    {Own();var target=GBuffer(producer);if(_gBufferLighting.Values.Any(t=>ReferenceEquals(t.Source,target)))throw new RenderContractException("GBUFFER_HAS_CONSUMERS");Wait();DestroyGBuffer(target);_gBuffers.Remove(producer.Id);}
    private void DestroyGBuffer(GBufferTarget target)
    {
        DestroyDeferredStageQueries(ref target.TimingQueries);
        if(target.Framebuffer.Handle!=0){_vk.DestroyFramebuffer(_device,target.Framebuffer,null);Destroyed();target.Framebuffer=default;}
        foreach(var pipeline in target.Pipelines.Values)if(pipeline.Handle!=0){_vk.DestroyPipeline(_device,pipeline,null);Destroyed();}target.Pipelines.Clear();
        if(target.Pass.Handle!=0){_vk.DestroyRenderPass(_device,target.Pass,null);Destroyed();target.Pass=default;}
        foreach(var image in target.Colors)if(image is not null)Free(image);
        if(target.Ids is{} ids)Free(ids);if(target.Depth is{} depth)Free(depth);if(target.Staging is{} staging)Free(staging);
    }
    private void DestroyGBufferProducers(){foreach(var target in _gBuffers.Values)DestroyGBuffer(target);_gBuffers.Clear();}
}
