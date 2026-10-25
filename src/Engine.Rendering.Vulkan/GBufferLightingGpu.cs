using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Renderer-owned same-pixel HDR producer, separate from Forward Color and Post execution.</summary>
public sealed class RenderGBufferLightingProducer
{
    internal ForwardRenderer Owner {get;}
    public string Id {get;}
    public RenderGBufferProducer Source {get;}
    internal RenderGBufferLightingProducer(ForwardRenderer owner,string id,RenderGBufferProducer source){Owner=owner;Id=id;Source=source;}
}
public sealed record GBufferLightingObservation(string Id,long Revision,long SourceDrawRevision,long CompletedSubmission,CompiledRenderGraph Graph,long ImageReadbackBytes,long CpuImageTransferBytes);
public sealed record GBufferLightingInspection(string Id,string SourceId,string LayoutSha256,string PackageCacheKey,string BindingSha256,long Revision,long SourceDrawRevision,long LogicalBytes,long AllocationBytes,ulong OutputBuffer,int LightCount,int ShadowCasterDraws,long UniformWrites)
{
    public int ShadowMapCount{get;init;}
    public int ShadowMetadataBytes{get;init;}
    public ulong ShadowMetadataBuffer{get;init;}
    public bool ValuesPending{get;init;}
    /// <summary>Main G-buffer Lighting producer owning the sampled maps, when this output borrows them.</summary>
    public string? SharedShadowProducerId{get;init;}
    public int OwnedShadowMapCount{get;init;}
    /// <summary>Directional producer whose same-frame maps this output borrows from Surface evaluation.</summary>
    public string? SharedMaterialShadowProducerId{get;init;}
}
public sealed record GBufferLightingCapture(string Id,int X,int Y,int Width,int Height,float[] Values,long Revision,long SourceDrawRevision,long CompletedSubmission);

public sealed unsafe partial class ForwardRenderer
{
    private sealed class GBufferLightingTarget
    {
        public RenderGBufferLightingProducer Handle=null!;
        public GBufferTarget Source=null!;
        public RenderGBufferLightingPackage Package=null!;
        public RenderGBufferLightingBinding Binding=null!;
        public IReadOnlyDictionary<string,RenderDirectionalShadow> DeclaredShadows=new Dictionary<string,RenderDirectionalShadow>(StringComparer.Ordinal);
        public bool ValuesPending;
        public NativeBuffer? Output,View,Parameters,Lights,ShadowParameters,Readback;
        public Dictionary<string,NativeImage> Cubes=new(StringComparer.Ordinal);
        public DirectionalShadowMapTarget[] ShadowMaps=[];
        public GBufferLightingTarget? SharedShadowOwner;
        public DirectionalShadowTarget? SharedMaterialShadowOwner;
        public ForwardFrameInput? ShadowRecordedFrame;
        public string ShadowRecordedHash="";
        public long ShadowRecordedSubmission;
        public DescriptorPool Pool;
        public DescriptorSet InputSet,ResourceSet;
        public DescriptorSetLayout InputLayout,EmptyLayout,ResourceLayout;
        public PipelineLayout Layout;
        public Pipeline Pipeline;
        public Sampler CubeSampler;
        public QueryPool TimingQueries;
        public DeferredGpuStageTiming[] GpuTimings=[];
        public long LogicalBytes,Revision,SourceRevision,UniformWrites;
        public int ShadowDraws;
        public CompiledRenderGraph? Graph;
        public string GraphShadowHash="";
        public string? DeferredOutputId;
    }
    private readonly Dictionary<string,GBufferLightingTarget> _gBufferLighting=new(StringComparer.Ordinal);
    public RenderGBufferLightingProducer CreateGBufferLightingProducer(string id,RenderGBufferProducer source,RenderGBufferLightingPackage package,RenderGBufferLightingBinding binding,long memoryBudget=64L*1024*1024)
        =>CreateGBufferLightingProducerCore(id,source,package,binding,memoryBudget,4);
    // Only the owned Deferred composer may create main + guides + four additional outputs.
    // The standalone public producer capacity remains four.
    private RenderGBufferLightingProducer CreateDeferredGBufferLightingProducer(string id,RenderGBufferProducer source,RenderGBufferLightingPackage package,RenderGBufferLightingBinding binding,long memoryBudget,string? outputId=null,RenderGBufferLightingProducer? sharedShadowProducer=null)
        =>CreateGBufferLightingProducerCore(id,source,package,binding,memoryBudget,7,outputId,sharedShadowProducer,true);
    private RenderGBufferLightingProducer CreateGBufferLightingProducerCore(string id,RenderGBufferProducer source,RenderGBufferLightingPackage package,RenderGBufferLightingBinding binding,long memoryBudget,int maximumProducers,string? outputId=null,RenderGBufferLightingProducer? sharedShadowProducer=null,bool allowMaterialShadowSharing=false)
    {
        Own();RenderCompositionDeclaration.Id(id);var geometry=GBuffer(source);ArgumentNullException.ThrowIfNull(package);ArgumentNullException.ThrowIfNull(binding);
        if(_gBufferLighting.ContainsKey(id)||_gBufferLighting.Count>=maximumProducers)throw new RenderContractException("GBUFFER_LIGHTING_CAPACITY");
        if(package.Layout.ContentSha256!=source.Layout.ContentSha256)throw new RenderContractException("GBUFFER_LIGHTING_LAYOUT");
        ValidateGBufferLightingBinding(geometry,package,binding);
        var sharedOwner=binding.Shadows.Count==0||sharedShadowProducer is null?null:GBufferLighting(sharedShadowProducer);
        if(sharedOwner is not null)ValidateGBufferSharedShadows(geometry,binding,sharedOwner);
        DirectionalShadowTarget? materialOwner=null;
        if(allowMaterialShadowSharing&&sharedOwner is null&&binding.Shadows.Count>0&&GBufferUsesMaterialShadows(geometry))
        {
            var shadow=binding.Shadows.Values.Single();
            if(_directionalShadows.TryGetValue(shadow.Id,out var declared))
            {
                if(shadow.SceneId!=source.SceneId||!declared.Definition.HasSameLayout(shadow)||declared.Definition.ContentSha256!=shadow.ContentSha256||declared.Maps.Length!=ShadowMapCount(shadow))throw new RenderContractException("GBUFFER_LIGHTING_MATERIAL_SHADOW_SHARED_REQUIRED");
                materialOwner=declared;
            }
        }
        bool ownsShadowMaps=sharedOwner is null&&materialOwner is null;
        long logical=checked((long)source.Width*source.Height*16+176+320+(binding.Lighting is null?0:1040)+binding.Cubes.Values.Sum(c=>(long)c.LogicalBytes)+binding.Shadows.Values.Sum(s=>ShadowParameterBytes(s)+(ownsShadowMaps?Enumerable.Range(0,ShadowMapCount(s)).Sum(index=>(long)ShadowMapSize(s,index)*ShadowMapSize(s,index)*DepthBytes+208):0)));
        if(memoryBudget is <1048576 or >268435456||logical>memoryBudget)throw new RenderContractException("GBUFFER_LIGHTING_MEMORY_BUDGET");
        _vk.GetPhysicalDeviceProperties(_physical,out var props);var limits=props.Limits;
        uint sampled=(uint)(source.Layout.ColorAttachmentCount+2+binding.Cubes.Count+(binding.Shadows.Values.Any(s=>s.IsCascaded)?4:binding.Shadows.Count));
        if(limits.MaxStorageBufferRange<(ulong)source.Width*(uint)source.Height*16||limits.MaxUniformBufferRange<1040||limits.MaxBoundDescriptorSets<3||limits.MaxPerStageDescriptorSampledImages<sampled||limits.MaxDescriptorSetSampledImages<sampled||limits.MaxPerStageDescriptorUniformBuffers<4||limits.MaxPerStageResources<sampled+6||(source.Width+7)/8>limits.MaxComputeWorkGroupCount[0]||(source.Height+7)/8>limits.MaxComputeWorkGroupCount[1])throw new RenderContractException("GBUFFER_LIGHTING_DEVICE_LIMIT");
        foreach(var cube in binding.Cubes.Values)ValidateMaterialProgramCube(cube);
        foreach(var shadow in binding.Shadows.Values)for(int index=0;index<ShadowMapCount(shadow);index++)ValidateGBufferFormat(_depthFormat,ImageUsageFlags.DepthStencilAttachmentBit|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit,ShadowMapSize(shadow,index),ShadowMapSize(shadow,index));
        var target=new GBufferLightingTarget{Handle=new(this,id,source),Source=geometry,Package=package,Binding=binding,DeclaredShadows=binding.Shadows,LogicalBytes=logical,DeferredOutputId=outputId,SharedShadowOwner=sharedOwner,SharedMaterialShadowOwner=materialOwner};_=GBufferLightingGraph(target);Wait();
        try
        {
            target.TimingQueries=CreateDeferredStageQueries((uint)(2*(1+(ownsShadowMaps?binding.Shadows.Values.Sum(s=>ShadowMapCount(s)):0))));
            target.Output=Buffer((ulong)source.Width*(uint)source.Height*16,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.TransferSrcBit,BufferMemoryRole.GpuStorage);
            target.View=Buffer(176,BufferUsageFlags.UniformBufferBit);target.Parameters=Buffer(320,BufferUsageFlags.UniformBufferBit);
            if(binding.Lighting is not null)target.Lights=Buffer(1040,BufferUsageFlags.UniformBufferBit);
            foreach(var pair in binding.Cubes)target.Cubes.Add(pair.Key,UploadMaterialProgramCube(pair.Value,PipelineStageFlags.ComputeShaderBit));
            if(binding.Cubes.Count>0){var sampler=new SamplerCreateInfo{SType=StructureType.SamplerCreateInfo,MagFilter=Filter.Linear,MinFilter=Filter.Linear,MipmapMode=SamplerMipmapMode.Linear,AddressModeU=SamplerAddressMode.ClampToEdge,AddressModeV=SamplerAddressMode.ClampToEdge,AddressModeW=SamplerAddressMode.ClampToEdge,MaxLod=6};Check(_vk.CreateSampler(_device,in sampler,null,out target.CubeSampler),"CreateGBufferLightingCubeSampler");Created();}
            if(binding.Shadows.Count>0)CreateGBufferLightingShadows(target,binding.Shadows.Values.Single());
            CreateGBufferLightingDescriptors(target);target.Pipeline=ComputePipeline(package.Asset(),target.Layout);WriteGBufferLightingValues(target,binding);
            _gBufferLighting.Add(id,target);return target.Handle;
        }
        catch{DestroyGBufferLightingTarget(target);throw;}
    }
    private static void ValidateGBufferLightingBinding(GBufferTarget source,RenderGBufferLightingPackage package,RenderGBufferLightingBinding binding)
    {
        GBufferLightingShaderAuthoring.ValidateBinding(package.Program,binding);
        if(binding.Shadows.Values.Any(s=>s.SceneId!=source.Handle.SceneId))throw new RenderContractException("GBUFFER_LIGHTING_SHADOW_SCENE");
    }
    private static int ShadowParameterBytes(RenderDirectionalShadow definition)=>definition.MetadataBytes;
    private static bool GBufferLightingOwnsShadowMaps(GBufferLightingTarget t)=>t.SharedShadowOwner is null&&t.SharedMaterialShadowOwner is null;
    private static string GBufferShadowResource(GBufferLightingTarget t,int index){t=t.SharedShadowOwner??t;return t.SharedMaterialShadowOwner is {} material?ShadowResource(material.Definition,index):"gbuffer-lighting-"+t.Handle.Id+"-shadow"+(t.Binding.Shadows.Values.Single().IsCascaded?"-cascade-"+ShadowMapId(t.Binding.Shadows.Values.Single(),index):"");}
    private static string GBufferShadowPass(GBufferLightingTarget t,int index){t=t.SharedShadowOwner??t;return t.SharedMaterialShadowOwner is {} material?ShadowPass(material.Definition,index):"gbuffer-lighting-"+t.Handle.Id+"-shadow-producer"+(t.Binding.Shadows.Values.Single().IsCascaded?"-cascade-"+ShadowMapId(t.Binding.Shadows.Values.Single(),index):"");}
    private static void ValidateGBufferSharedShadows(GBufferTarget source,RenderGBufferLightingBinding binding,GBufferLightingTarget owner)
    {
        if(!ReferenceEquals(source,owner.Source)||owner.SharedShadowOwner is not null||binding.Shadows.Count!=1||owner.Binding.Shadows.Count!=1)throw new RenderContractException("DEFERRED_OUTPUT_SHADOW_SHARED_REQUIRED");
        var declared=binding.Shadows.Values.Single();var shared=owner.Binding.Shadows.Values.Single();
        if(declared.Id!=shared.Id||!declared.HasSameLayout(shared)||declared.ContentSha256!=shared.ContentSha256||owner.ShadowMaps.Length!=ShadowMapCount(shared))throw new RenderContractException("DEFERRED_OUTPUT_SHADOW_SHARED_REQUIRED");
    }
    private void CreateGBufferLightingShadows(GBufferLightingTarget t,RenderDirectionalShadow definition)
    {
        if(t.SharedShadowOwner is {} owner)t.ShadowMaps=owner.ShadowMaps;
        else if(t.SharedMaterialShadowOwner is {} material)t.ShadowMaps=material.Maps;
        else{t.ShadowMaps=Enumerable.Range(0,ShadowMapCount(definition)).Select(_=>new DirectionalShadowMapTarget()).ToArray();for(int index=0;index<t.ShadowMaps.Length;index++)CreateDirectionalShadowMap(t.ShadowMaps[index],ShadowMapSize(definition,index));}
        t.ShadowParameters=Buffer((ulong)ShadowParameterBytes(definition),BufferUsageFlags.UniformBufferBit);
    }
    private void CreateGBufferLightingDescriptors(GBufferLightingTarget t)
    {
        var planeCount=t.Source.Colors.Length;DescriptorSetLayoutBinding* inputs=stackalloc DescriptorSetLayoutBinding[12];
        inputs[0]=new(0,DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);inputs[1]=new(1,DescriptorType.UniformBuffer,1,ShaderStageFlags.ComputeBit);inputs[2]=new(2,DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);inputs[3]=new(3,DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);
        for(int i=0;i<planeCount;i++)inputs[i+4]=new((uint)(i+4),DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);
        var create=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=(uint)(planeCount+4),PBindings=inputs};Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out t.InputLayout),"CreateDeferredInputLayout");Created();
        create.BindingCount=0;create.PBindings=null;Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out t.EmptyLayout),"CreateDeferredEmptyLayout");Created();
        bool hasCascades=t.Binding.Shadows.Values.Any(s=>s.IsCascaded);int shadowSlots=hasCascades?4:t.ShadowMaps.Length;
        var resources=MaterialShaderAuthoring.TextureResources(t.Package.Program);DescriptorSetLayoutBinding* bound=stackalloc DescriptorSetLayoutBinding[12];int count=0;bound[count++]=new(0,DescriptorType.UniformBuffer,1,ShaderStageFlags.ComputeBit);
        for(int i=0;i<resources.Length;i++)bound[count++]=new((uint)(i+1),DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);
        if(t.Cubes.Count>0)bound[count++]=new(5,DescriptorType.Sampler,1,ShaderStageFlags.ComputeBit);
        if(t.Lights is not null)bound[count++]=new(6,DescriptorType.UniformBuffer,1,ShaderStageFlags.ComputeBit);
        if(t.ShadowMaps.Length>0){bound[count++]=new(7,DescriptorType.UniformBuffer,1,ShaderStageFlags.ComputeBit);for(int index=0;index<shadowSlots;index++)bound[count++]=new((uint)(8+index),DescriptorType.SampledImage,1,ShaderStageFlags.ComputeBit);}
        create.BindingCount=(uint)count;create.PBindings=bound;Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out t.ResourceLayout),"CreateDeferredResourceLayout");Created();
        DescriptorSetLayout* layouts=stackalloc DescriptorSetLayout[3]{t.InputLayout,t.EmptyLayout,t.ResourceLayout};var push=new PushConstantRange(ShaderStageFlags.ComputeBit,0,8);var plc=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=3,PSetLayouts=layouts,PushConstantRangeCount=1,PPushConstantRanges=&push};Check(CreateBudgetPipelineLayout(_device,in plc,null,out t.Layout),"CreateDeferredPipelineLayout");Created();
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[4]{new(DescriptorType.StorageBuffer,1),new(DescriptorType.UniformBuffer,(uint)(2+(t.Lights is null?0:1)+(t.ShadowMaps.Length==0?0:1))),new(DescriptorType.SampledImage,(uint)(planeCount+2+t.Cubes.Count+shadowSlots)),new(DescriptorType.Sampler,1)};
        var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=2,PoolSizeCount=4,PPoolSizes=sizes};Check(CreateBudgetDescriptorPool(_device,in pool,null,out t.Pool),"CreateDeferredDescriptorPool");Created();
        var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=t.Pool,DescriptorSetCount=1};var dsl=t.InputLayout;allocate.PSetLayouts=&dsl;Check(_vk.AllocateDescriptorSets(_device,in allocate,out t.InputSet),"AllocateDeferredInputSet");Created();dsl=t.ResourceLayout;Check(_vk.AllocateDescriptorSets(_device,in allocate,out t.ResourceSet),"AllocateDeferredResourceSet");Created();
        DescriptorBufferInfo* buffers=stackalloc DescriptorBufferInfo[5];buffers[0]=new(t.Output!.Handle,0,t.Output.Bytes);buffers[1]=new(t.View!.Handle,0,176);buffers[2]=new(t.Parameters!.Handle,0,320);
        DescriptorImageInfo* images=stackalloc DescriptorImageInfo[20];images[0]=new(){ImageView=t.Source.Depth!.View,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal};images[1]=new(){ImageView=t.Source.Ids!.View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};
        for(int i=0;i<planeCount;i++)images[i+2]=new(){ImageView=t.Source.Colors[i].View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};
        WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[24];int n=0;
        writes[n++]=BufferDescriptor(t.InputSet,0,DescriptorType.StorageBuffer,&buffers[0]);writes[n++]=BufferDescriptor(t.InputSet,1,DescriptorType.UniformBuffer,&buffers[1]);
        for(uint i=0;i<(uint)(planeCount+2);i++)writes[n++]=ImageDescriptor(t.InputSet,i+2,DescriptorType.SampledImage,&images[i]);
        writes[n++]=BufferDescriptor(t.ResourceSet,0,DescriptorType.UniformBuffer,&buffers[2]);int imageIndex=planeCount+2;
        for(int i=0;i<resources.Length;i++){images[imageIndex]=new(){ImageView=t.Cubes[resources[i].Name].View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};writes[n++]=ImageDescriptor(t.ResourceSet,(uint)(i+1),DescriptorType.SampledImage,&images[imageIndex++]);}
        if(t.Cubes.Count>0){images[imageIndex]=new(){Sampler=t.CubeSampler};writes[n++]=ImageDescriptor(t.ResourceSet,5,DescriptorType.Sampler,&images[imageIndex++]);}
        if(t.Lights is not null){buffers[3]=new(t.Lights.Handle,0,1040);writes[n++]=BufferDescriptor(t.ResourceSet,6,DescriptorType.UniformBuffer,&buffers[3]);}
        if(t.ShadowMaps.Length>0){buffers[4]=new(t.ShadowParameters!.Handle,0,t.ShadowParameters.Bytes);writes[n++]=BufferDescriptor(t.ResourceSet,7,DescriptorType.UniformBuffer,&buffers[4]);for(int index=0;index<shadowSlots;index++){images[imageIndex]=new(){ImageView=t.ShadowMaps[Math.Min(index,t.ShadowMaps.Length-1)].Depth.Image.View,ImageLayout=ImageLayout.DepthStencilReadOnlyOptimal};writes[n++]=ImageDescriptor(t.ResourceSet,(uint)(8+index),DescriptorType.SampledImage,&images[imageIndex++]);}}
        _vk.UpdateDescriptorSets(_device,(uint)n,writes,0,null);
    }
    private static WriteDescriptorSet BufferDescriptor(DescriptorSet set,uint slot,DescriptorType type,DescriptorBufferInfo* value)=>new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=slot,DescriptorType=type,DescriptorCount=1,PBufferInfo=value};
    private static WriteDescriptorSet ImageDescriptor(DescriptorSet set,uint slot,DescriptorType type,DescriptorImageInfo* value)=>new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=slot,DescriptorType=type,DescriptorCount=1,PImageInfo=value};
    private void WriteGBufferLightingValues(GBufferLightingTarget t,RenderGBufferLightingBinding binding)
    {
        Write(t.Parameters!,GBufferLightingShaderAuthoring.UniformData(t.Package.Program,binding));
        if(t.Lights is not null)Write(t.Lights,binding.Lighting!.ExportBuffer());
        if(t.ShadowParameters is not null)Write(t.ShadowParameters,GBufferLightingShaderAuthoring.ShadowData(t.Package.Program,binding));
        t.UniformWrites++;t.Binding=binding;
    }
    private GBufferLightingTarget GBufferLighting(RenderGBufferLightingProducer producer)
    {
        ArgumentNullException.ThrowIfNull(producer);if(!ReferenceEquals(producer.Owner,this)||!_gBufferLighting.TryGetValue(producer.Id,out var t)||!ReferenceEquals(t.Handle,producer))throw new RenderContractException("GBUFFER_LIGHTING_OWNER");_=GBuffer(producer.Source);return t;
    }
    public GBufferLightingObservation DrawGBufferLighting(RenderGBufferLightingProducer producer,RenderGBufferLightingBinding? binding=null)
        =>DrawGBufferLightingCore(producer,binding,true);
    private sealed record PreparedGBufferLighting(ForwardFrameInput Frame,List<ForwardInstance> Instances,RenderGBufferLightingBinding Binding,CompiledRenderGraph Graph)
    {
        public PreparedLightingShadowReceipt? ShadowReceipt{get;set;}
    }
    private sealed record PreparedLightingShadowReceipt(GBufferLightingTarget Target,GBufferLightingTarget Owner,
        DirectionalShadowMapTarget[] Maps,ForwardFrameInput Frame,string ContentSha256,long Submission);
    private GBufferLightingObservation DrawGBufferLightingCore(RenderGBufferLightingProducer producer,RenderGBufferLightingBinding? binding,bool snapshotGraph)
    {
        Own();var t=GBufferLighting(producer);var source=t.Source;
        if(source.Frame is null||source.Revision==0)throw new RenderContractException("GBUFFER_LIGHTING_NO_GEOMETRY");
        var prepared=PrepareGBufferLighting(t,source.Frame,source.FrameUniform,binding);Begin();RecordGBufferLighting(t,prepared);Submit();CompleteGBufferLighting(t,prepared);
        return new(producer.Id,t.Revision,t.SourceRevision,_completed,snapshotGraph?SnapshotGraph(prepared.Graph):prepared.Graph,0,0);
    }
    private PreparedGBufferLighting PrepareGBufferLighting(GBufferLightingTarget t,ForwardFrameInput frame,byte[] frameUniform,RenderGBufferLightingBinding? binding=null,PreparedGBufferDraw? preparedGeometry=null)
    {
        if(preparedGeometry is not null&&!ReferenceEquals(preparedGeometry.Input,frame))throw new RenderContractException("CPU_PREPARATION_INPUT");
        var source=t.Source;binding=CurrentLightingShadowBinding(t,binding??t.Binding);ValidateGBufferLightingBinding(source,t.Package,binding);
        if(binding.Cubes.Count!=t.Binding.Cubes.Count||binding.Cubes.Any(p=>!t.Binding.Cubes.TryGetValue(p.Key,out var old)||p.Value.ContentSha256!=old.ContentSha256)||binding.Shadows.Count!=t.Binding.Shadows.Count||binding.Shadows.Any(p=>!t.Binding.Shadows.TryGetValue(p.Key,out var old)||p.Value.ContentSha256!=old.ContentSha256))throw new RenderContractException("GBUFFER_LIGHTING_RESOURCE_CANDIDATE_REQUIRED");
        if(t.SharedShadowOwner is {} owner)ValidateGBufferSharedShadows(source,binding,owner);
        var view=RenderViewInputs.Create(frame.Scene.Camera);float[] values=new float[44];view.WriteCoordinates(values,source.Handle.Width,source.Handle.Height);
        bool ownsShadows=t.ShadowMaps.Length>0&&GBufferLightingOwnsShadowMaps(t);
        if(ownsShadows){var map=binding.Shadows.Values.Single();if(map.IsCascaded&&!map.MatchesSelectionView(frame.Scene.DirectionalShadowSelectionCamera??frame.Scene.Camera))throw new RenderContractException("RENDER_SHADOW_CASCADE_VIEW_MISMATCH");for(int index=0;index<t.ShadowMaps.Length;index++)foreach(var instance in frame.Scene.Instances.Where(i=>i.CastShadow)){var clip=instance.World*ShadowMapProjection(map,index);if(!RenderMath.Finite(clip)||frame.Scene.Meshes[instance.MeshIndex].Vertices.Any(v=>!RenderMath.Finite(System.Numerics.Vector4.Transform(new System.Numerics.Vector4(v.Position,1),clip))))throw new RenderContractException("GBUFFER_LIGHTING_SHADOW_GEOMETRY");}}
        Wait();Write(t.View!,MemoryMarshal.AsBytes(values.AsSpan()));if(binding.ContentSha256!=t.Binding.ContentSha256)WriteGBufferLightingValues(t,binding);var graph=GBufferLightingGraph(t);
        List<ForwardInstance> instances=ownsShadows?(preparedGeometry?.Instances??RenderLodCrossfade.DrawInstances(frame.Scene)):[];
        if(ownsShadows)
        {
            if(preparedGeometry is null){foreach(var mesh in frame.Scene.Meshes)EnsureMesh(mesh);foreach(var material in frame.Scene.Materials)EnsureMaterial(material);WriteInstances(frame.Scene,instances);}
            else _cpuPreparedSourceReuses++;
            var bytes=frameUniform.ToArray();for(int index=0;index<t.ShadowMaps.Length;index++){Matrix(MemoryMarshal.Cast<byte,float>(bytes.AsSpan()),16,ShadowMapProjection(binding.Shadows.Values.Single(),index));Write(t.ShadowMaps[index].Uniform!,bytes);}
        }
        string timingName=GBufferLightingTimingName(t);
        if(_gpuProfileActive)ProfileMark("deferred-"+timingName+"-prepare");

        return new(frame,instances,binding,graph);
    }
    private void RecordGBufferLighting(GBufferLightingTarget t,PreparedGBufferLighting prepared)
    {
        var source=t.Source;var instances=prepared.Instances;var binding=prepared.Binding;
        string timingName=GBufferLightingTimingName(t);
        bool ownsShadows=GBufferLightingOwnsShadowMaps(t);
        if(t.SharedMaterialShadowOwner is {} material)
        {
            if(!material.Definition.HasSameLayout(binding.Shadows.Values.Single())||material.Definition.ContentSha256!=binding.Shadows.Values.Single().ContentSha256||!ReferenceEquals(t.ShadowMaps,material.Maps))throw new RenderContractException("GBUFFER_LIGHTING_MATERIAL_SHADOW_SHARED_REQUIRED");
            RequireGBufferMaterialShadowFrame(material,prepared);
        }
        if(t.SharedShadowOwner is {} owner)
        {
            ValidateGBufferSharedShadows(source,binding,owner);
            // Batched source records main first. Legacy source completes main first and
            // keeps its maps across the intervening Guide/output submissions.
            bool sameBatch=owner.ShadowRecordedSubmission==_submitted+1;
            bool completedSource=owner.ShadowRecordedSubmission<=_completed&&owner.SourceRevision==source.Revision&&!owner.ValuesPending;
            if(!ReferenceEquals(owner.ShadowRecordedFrame,prepared.Frame)||owner.ShadowRecordedHash!=binding.Shadows.Values.Single().ContentSha256||(!sameBatch&&!completedSource))throw new RenderContractException("DEFERRED_OUTPUT_SHADOW_NOT_READY");
        }
        uint timingComputeIndex=ownsShadows?(uint)t.ShadowMaps.Length*2:0;
        ResetDeferredStageQueries(t.TimingQueries,timingComputeIndex+2);t.ShadowDraws=0;
        for(int index=0;ownsShadows&&index<t.ShadowMaps.Length;index++)
        {
            var map=t.ShadowMaps[index];var shadow=map.Depth;
            WriteDeferredStageTimestamp(t.TimingQueries,(uint)index*2,false);
            Transition(shadow.Image,ImageLayout.Undefined,ImageLayout.DepthStencilAttachmentOptimal,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit,0,AccessFlags.DepthStencilAttachmentWriteBit);
            RecordDirectionalShadowMap(map,prepared.Frame.Scene,instances);t.ShadowDraws+=map.CasterDraws;
            Transition(shadow.Image,ImageLayout.DepthStencilAttachmentOptimal,ImageLayout.DepthStencilReadOnlyOptimal,PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit,PipelineStageFlags.ComputeShaderBit,AccessFlags.DepthStencilAttachmentWriteBit,AccessFlags.ShaderReadBit);
            WriteDeferredStageTimestamp(t.TimingQueries,(uint)index*2+1,true);
        }
        if((ownsShadows||t.SharedMaterialShadowOwner is not null)&&t.ShadowMaps.Length>0){t.ShadowRecordedFrame=prepared.Frame;t.ShadowRecordedHash=binding.Shadows.Values.Single().ContentSha256;t.ShadowRecordedSubmission=_submitted+1;}
        if(t.ShadowMaps.Length>0)
        {
            var shadowOwner=t.SharedShadowOwner??t;
            prepared.ShadowReceipt=new(t,shadowOwner,t.ShadowMaps,prepared.Frame,
                binding.Shadows.Values.Single().ContentSha256,shadowOwner.ShadowRecordedSubmission);
        }
        WriteDeferredStageTimestamp(t.TimingQueries,timingComputeIndex,false);
        var uniformBarrier=new MemoryBarrier{SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.HostWriteBit,DstAccessMask=AccessFlags.UniformReadBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.HostBit,PipelineStageFlags.ComputeShaderBit,0,1,in uniformBarrier,0,null,0,null);
        if(t.Revision>0){var reuse=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,Buffer=t.Output!.Handle,Size=t.Output.Bytes,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,SrcAccessMask=AccessFlags.ShaderWriteBit|AccessFlags.TransferReadBit,DstAccessMask=AccessFlags.ShaderWriteBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.ComputeShaderBit|PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit,0,0,null,1,in reuse,0,null);}
        _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,t.Pipeline);var set=t.InputSet;_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,t.Layout,0,1,in set,0,null);set=t.ResourceSet;_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,t.Layout,2,1,in set,0,null);uint* extent=stackalloc uint[2]{(uint)source.Handle.Width,(uint)source.Handle.Height};_vk.CmdPushConstants(_command,t.Layout,ShaderStageFlags.ComputeBit,0,8,extent);BudgetDispatch(_command,(uint)(source.Handle.Width+7)/8,(uint)(source.Handle.Height+7)/8,1);
        var retained=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,Buffer=t.Output!.Handle,Size=t.Output.Bytes,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,SrcAccessMask=AccessFlags.ShaderWriteBit,DstAccessMask=AccessFlags.ShaderReadBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.ComputeShaderBit,0,0,null,1,in retained,0,null);
        WriteDeferredStageTimestamp(t.TimingQueries,timingComputeIndex+1,true);
        if(_gpuProfileActive)ProfileMark("deferred-"+timingName+"-record");
    }
    private void CompleteGBufferLighting(GBufferLightingTarget t,PreparedGBufferLighting prepared)
    {
        var source=t.Source;string timingName=GBufferLightingTimingName(t);
        var receipt=prepared.ShadowReceipt;
        if(t.ShadowMaps.Length>0&&(receipt is null||!ReferenceEquals(receipt.Target,t)
            ||!ReferenceEquals(receipt.Owner,t.SharedShadowOwner??t)||!ReferenceEquals(receipt.Maps,t.ShadowMaps)
            ||!ReferenceEquals(receipt.Frame,prepared.Frame)||receipt.ContentSha256!=prepared.Binding.Shadows.Values.Single().ContentSha256
            ||receipt.Submission<=0||receipt.Submission>_completed))throw new RenderContractException("GBUFFER_LIGHTING_SHADOW_NOT_READY");
        if(t.SharedShadowOwner is {} owner&&(owner.SourceRevision!=source.Revision||owner.ValuesPending||t.ShadowMaps.Any(map=>map.DrawnContentSha256!=receipt!.ContentSha256)))throw new RenderContractException("DEFERRED_OUTPUT_SHADOW_NOT_READY");
        if(t.SharedMaterialShadowOwner is not null&&t.ShadowMaps.Any(map=>map.DrawnContentSha256!=receipt!.ContentSha256||map.SourceCompletedSubmission>_completed))throw new RenderContractException("GBUFFER_LIGHTING_MATERIAL_SHADOW_NOT_READY");
        t.GpuTimings=[];
        if(_gpuProfileActive)
        {
            ProfileMark("deferred-"+timingName+"-submit-and-fence");
            string timingRoot="gbuffer-lighting-"+t.Handle.Id;
            var stages=Enumerable.Range(0,GBufferLightingOwnsShadowMaps(t)?t.ShadowMaps.Length:0).Select(index=>(Name:"shadow",PassId:GBufferShadowPass(t,index))).Append((timingName,timingRoot+"-compute")).ToArray();
            t.GpuTimings=ReadDeferredStageQueries(t.TimingQueries,source.Revision,stages);
            ProfileMark("deferred-"+timingName+"-timestamp-results");
        }
        t.Revision++;t.SourceRevision=source.Revision;t.ValuesPending=false;_lastReadbackObservation=null;
        if(GBufferLightingOwnsShadowMaps(t))foreach(var map in t.ShadowMaps){map.DrawnContentSha256=receipt!.ContentSha256;map.SourceCompletedSubmission=receipt.Submission;}
    }
    private CompiledRenderGraph GBufferLightingGraph(GBufferLightingTarget t)
    {
        string shadowHash=t.Binding.Shadows.Count==0?"":t.Binding.Shadows.Values.Single().ContentSha256;
        if(!_legacyFrameMetadata&&t.Graph is {} cached&&t.GraphShadowHash==shadowHash)return cached;
        t.GraphShadowHash=shadowHash;
        string root="gbuffer-lighting-"+t.Handle.Id;var source=t.Source;var resources=new List<GraphResource>();var accesses=new List<GraphAccess>();
        foreach(var a in source.Handle.Layout.Attachments){string id="gbuffer-"+source.Handle.Id+"-"+a.Id;resources.Add(new(id,"color",a.Format,true,null){InitialAccess="compute-sampled-read"});accesses.Add(new(id,"compute-sampled-read"));}
        foreach(var (name,kind,format) in new[]{("depth","depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM"),("objectId","color","R32_UINT")}){string id="gbuffer-"+source.Handle.Id+"-"+name;resources.Add(new(id,kind,format,true,null){InitialAccess="compute-sampled-read"});accesses.Add(new(id,"compute-sampled-read"));}
        foreach(string name in new[]{"view","uniform"}.Concat(t.Binding.Lighting is null?[]:new[]{"lights"}).Concat(t.Binding.Shadows.Count==0?[]:new[]{"shadow-parameters"})){resources.Add(new(root+"-"+name,"buffer","float32",true,null){InitialAccess="host-write"});accesses.Add(new(root+"-"+name,"compute-read"));}
        foreach(var pair in t.Binding.Cubes){resources.Add(new(root+"-cube-"+pair.Key,"color","RGBA32_SFLOAT",true,null){InitialAccess="compute-sampled-read"});accesses.Add(new(root+"-cube-"+pair.Key,"compute-sampled-read"));}
        var passes=new List<GraphPass>();if(t.Binding.Shadows.Count>0){var definition=t.Binding.Shadows.Values.Single();for(int index=0;index<ShadowMapCount(definition);index++){string resource=GBufferShadowResource(t,index);bool owns=GBufferLightingOwnsShadowMaps(t);resources.Add(new(resource,"depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",!owns,null){InitialAccess=owns?"undefined":"compute-sampled-read"});if(owns)passes.Add(new(GBufferShadowPass(t,index),"Scene directional depth: "+ShadowMapId(definition,index),[new(resource,"depth-write")],[],"ForwardRenderer.DrawGBufferLighting",definition.ContentSha256));accesses.Add(new(resource,"compute-sampled-read"));}}
        bool numeric=t.Package.Program.OutputSemantic==ShaderSemantic.None;
        resources.Add(new(root+"-hdr","buffer","float32",false,null));accesses.Add(new(root+"-hdr","compute-write"));passes.Add(new(root+"-compute",numeric?"Typed numeric G-buffer reader":"Authored linear HDR, no Forward Color",accesses.ToArray(),[],"ForwardRenderer.DrawGBufferLighting",t.Package.Manifest.CacheKey));passes.Add(new(root+"-retain",numeric?"Retain numeric Surface guides for explicit consumers":"Retain HDR for explicit consumers",[new(root+"-hdr","compute-read")],[],"ForwardRenderer.DrawGBufferLighting",""));return t.Graph=RenderGraphCompiler.Compile(new(resources.ToArray(),passes.ToArray()));
    }
    private static string GBufferLightingTimingName(GBufferLightingTarget target)
        =>target.DeferredOutputId is {} output?"output-"+output:target.Package.Program.OutputSemantic==ShaderSemantic.None?"guides":"lighting";
    public GBufferLightingCapture ReadGBufferLighting(RenderGBufferLightingProducer producer,int x=0,int y=0,int width=0,int height=0)
    {
        Own();var t=GBufferLighting(producer);if(t.Revision==0)throw new RenderContractException("GBUFFER_LIGHTING_NO_FRAME");if(t.ValuesPending)throw new RenderContractException("GBUFFER_LIGHTING_VALUES_PENDING");int fullWidth=t.Source.Handle.Width,fullHeight=t.Source.Handle.Height;if(width==0)width=fullWidth;if(height==0)height=fullHeight;
        if(x<0||y<0||width<1||height<1||(long)x+width>fullWidth||(long)y+height>fullHeight)throw new RenderContractException("GBUFFER_LIGHTING_CAPTURE_ROI");ulong bytes=checked((ulong)width*(uint)height*16);if(bytes>4*1024*1024)throw new RenderContractException("GBUFFER_LIGHTING_CAPTURE_BUDGET");Wait();
        var staging=EnsureDiagnosticReadback(ref t.Readback,bytes);
        Begin();var barrier=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,Buffer=t.Output!.Handle,Size=t.Output.Bytes,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,SrcAccessMask=AccessFlags.ShaderWriteBit,DstAccessMask=AccessFlags.TransferReadBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.TransferBit,0,0,null,1,in barrier,0,null);
        for(int row=0;row<height;row++){var copy=new BufferCopy((ulong)((y+row)*fullWidth+x)*16,(ulong)row*(uint)width*16,(ulong)width*16);_vk.CmdCopyBuffer(_command,t.Output.Handle,staging.Handle,1,in copy);}
        barrier.Buffer=staging.Handle;barrier.Size=bytes;barrier.SrcAccessMask=AccessFlags.TransferWriteBit;barrier.DstAccessMask=AccessFlags.HostReadBit;_vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,in barrier,0,null);Submit();
        var values=MemoryMarshal.Cast<byte,float>(ReadPipelineBuffer(staging,(int)bytes)).ToArray();if(values.Any(v=>!float.IsFinite(v)))throw new RenderContractException("GBUFFER_LIGHTING_GPU_INVALID");_lastReadbackObservation=new([new("gbuffer-lighting-"+producer.Id+"-hdr",0,bytes)],bytes,_submitted,_completed);return new(producer.Id,x,y,width,height,values,t.Revision,t.SourceRevision,_completed);
    }
    public GBufferLightingInspection InspectGBufferLighting(RenderGBufferLightingProducer producer)
    {
        Own();var t=GBufferLighting(producer);long allocation=new[]{t.Output,t.View,t.Parameters,t.Lights,t.ShadowParameters,t.Readback}.Sum(b=>b is null?0:checked((long)b.Allocation))+t.Cubes.Values.Sum(i=>checked((long)i.Allocation))+(GBufferLightingOwnsShadowMaps(t)?t.ShadowMaps.Sum(map=>checked((long)map.Depth.Image.Allocation+(long)(map.Uniform?.Allocation??0))):0);return new(producer.Id,producer.Source.Id,t.Package.Layout.ContentSha256,t.Package.Manifest.CacheKey,t.Binding.ContentSha256,t.Revision,t.SourceRevision,t.LogicalBytes,allocation,t.Output!.Handle.Handle,t.Binding.Lighting?.Count??0,t.ShadowDraws,t.UniformWrites){ShadowMapCount=t.ShadowMaps.Length,ShadowMetadataBytes=checked((int)(t.ShadowParameters?.Bytes??0)),ShadowMetadataBuffer=t.ShadowParameters?.Handle.Handle??0,ValuesPending=t.ValuesPending,SharedShadowProducerId=t.SharedShadowOwner?.Handle.Id,OwnedShadowMapCount=GBufferLightingOwnsShadowMaps(t)?t.ShadowMaps.Length:0,SharedMaterialShadowProducerId=(t.SharedShadowOwner??t).SharedMaterialShadowOwner?.Definition.Id};
    }
    public DirectionalShadowObservation[] InspectGBufferLightingShadows(RenderGBufferLightingProducer producer)
    {
        Own();var t=GBufferLighting(producer);if(t.ShadowMaps.Length==0)return [];var definition=t.Binding.Shadows.Values.Single();return t.ShadowMaps.Select((map,index)=>ShadowObservation(definition,map,index,GBufferShadowResource(t,index),GBufferShadowPass(t,index)) with{ValuesRevision=IsConfiguredLightingTarget(t)?_directionalShadowValueRevisions.GetValueOrDefault(definition.Id,1):1}).ToArray();
    }
    public float[] ReadGBufferLightingShadow(RenderGBufferLightingProducer producer)=>ReadGBufferLightingShadow(producer,0);
    public float[] ReadGBufferLightingShadow(RenderGBufferLightingProducer producer,int cascadeIndex)
        =>ReadGBufferLightingShadow(producer,cascadeIndex,0,0,0,0);
    /// <summary>Read one explicit rectangle of the accepted Shadow map. The existing 4 MiB per-call limit remains.</summary>
    public float[] ReadGBufferLightingShadow(RenderGBufferLightingProducer producer,int cascadeIndex,int x,int y,int width,int height)
    {
        Own();var t=GBufferLighting(producer);if(t.Revision==0||t.ShadowMaps.Length==0)throw new RenderContractException("GBUFFER_LIGHTING_NO_SHADOW_FRAME");if(t.ValuesPending)throw new RenderContractException("GBUFFER_LIGHTING_VALUES_PENDING");if(cascadeIndex<0||cascadeIndex>=t.ShadowMaps.Length)throw new RenderContractException("RENDER_SHADOW_CASCADE_INDEX");var image=t.ShadowMaps[cascadeIndex].Depth.Image;
        if(width==0)width=checked((int)image.Width);if(height==0)height=checked((int)image.Height);
        if(x<0||y<0||width<1||height<1||(long)x+width>image.Width||(long)y+height>image.Height)throw new RenderContractException("GBUFFER_LIGHTING_CAPTURE_ROI");
        ulong bytes=checked((ulong)width*(uint)height*DepthBytes);if(bytes>4*1024*1024)throw new RenderContractException("GBUFFER_LIGHTING_CAPTURE_BUDGET");Wait();
        var staging=EnsureDiagnosticReadback(ref t.Readback,bytes);
        Begin();Transition(image,ImageLayout.DepthStencilReadOnlyOptimal,ImageLayout.TransferSrcOptimal,PipelineStageFlags.FragmentShaderBit|PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.TransferBit,AccessFlags.ShaderReadBit,AccessFlags.TransferReadBit);var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.DepthBit,0,0,1),ImageOffset=new(x,y,0),ImageExtent=new((uint)width,(uint)height,1)};_vk.CmdCopyImageToBuffer(_command,image.Handle,ImageLayout.TransferSrcOptimal,staging.Handle,1,in copy);
        Transition(image,ImageLayout.TransferSrcOptimal,ImageLayout.DepthStencilReadOnlyOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.FragmentShaderBit|PipelineStageFlags.ComputeShaderBit,AccessFlags.TransferReadBit,AccessFlags.ShaderReadBit);var host=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,Buffer=staging.Handle,Size=bytes,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,in host,0,null);Submit();var depth=Depth(ReadPipelineBuffer(staging,(int)bytes));if(depth.Any(d=>!float.IsFinite(d)||d is <0 or >1))throw new RenderContractException("GBUFFER_LIGHTING_GPU_INVALID");_lastReadbackObservation=new([new(GBufferShadowResource(t,cascadeIndex),0,bytes)],bytes,_submitted,_completed);return depth;
    }
    public void ReleaseGBufferLightingProducer(RenderGBufferLightingProducer producer){Own();var t=GBufferLighting(producer);if(_gBufferLighting.Values.Any(other=>ReferenceEquals(other.SharedShadowOwner,t)))throw new RenderContractException("GBUFFER_LIGHTING_SHADOW_IN_USE");Wait();DestroyGBufferLightingTarget(t);_gBufferLighting.Remove(producer.Id);}
    private void DestroyGBufferLightingTarget(GBufferLightingTarget t)
    {
        DestroyDeferredStageQueries(ref t.TimingQueries);
        if(t.Pipeline.Handle!=0){_vk.DestroyPipeline(_device,t.Pipeline,null);Destroyed();t.Pipeline=default;}
        if(t.Pool.Handle!=0){_vk.DestroyDescriptorPool(_device,t.Pool,null);Destroyed();t.Pool=default;if(t.InputSet.Handle!=0)Destroyed();if(t.ResourceSet.Handle!=0)Destroyed();t.InputSet=t.ResourceSet=default;}
        if(GBufferLightingOwnsShadowMaps(t))foreach(var map in t.ShadowMaps)DestroyDirectionalShadowMap(map,true);t.ShadowMaps=[];t.ShadowRecordedFrame=null;
        if(t.Layout.Handle!=0){_vk.DestroyPipelineLayout(_device,t.Layout,null);Destroyed();t.Layout=default;}
        foreach(var layout in new[]{t.InputLayout,t.EmptyLayout,t.ResourceLayout})if(layout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,layout,null);Destroyed();}t.InputLayout=t.EmptyLayout=t.ResourceLayout=default;
        if(t.CubeSampler.Handle!=0){_vk.DestroySampler(_device,t.CubeSampler,null);Destroyed();t.CubeSampler=default;}
        foreach(var buffer in new[]{t.Output,t.View,t.Parameters,t.Lights,t.ShadowParameters,t.Readback})if(buffer is not null)Free(buffer);
        foreach(var image in t.Cubes.Values)Free(image);t.Cubes.Clear();
    }
    private void DestroyGBufferLighting(){foreach(var t in _gBufferLighting.Values.Where(t=>t.SharedShadowOwner is not null))DestroyGBufferLightingTarget(t);foreach(var t in _gBufferLighting.Values.Where(t=>t.SharedShadowOwner is null))DestroyGBufferLightingTarget(t);_gBufferLighting.Clear();}
}
