using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly AssetResourceRegistry _assetRegistry=new();
    private readonly List<Pipeline> _reloadPipelineQuarantine=[];
    private readonly string _deviceGeneration=Guid.NewGuid().ToString("D");
    private ForwardFrameInput? _developmentInput;
    private ForwardFrameCapture? _developmentFrame;
    private long _developmentEpoch;
    private string _developmentManifest="";
    private int? _developmentIdleResult;private bool _developmentDeviceDestroyed,_developmentTeardownFenceClaim;
    public ForwardReloadObservation DevelopmentObservation(){if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");return Observe(!_poisoned,_poisoned?"RESTART_REQUIRED":null,_developmentEpoch,_developmentManifest,0);}
    private const string ReloadScope="Actual Forward game assets: FMV1 float32 vertex32/u32 triangles <=16384 vertices/49152 indices, opaque nearest 1x1 RGBA8; pinned known original or encoded-R/B-swap fragment only. Source/product/reflection/compiler closure pairs fixed. No arbitrary SPIR-V, general image codecs, material factors, vertex/shadow/UI shader reload or asynchronous GPU streaming. Single owner/queue, completed actual fence required before retirement; native handles qualified by process/device generation.";
    private void CandidateCheck(Result result,string operation)
    {if(result==Result.Success)return;if(result==Result.ErrorDeviceLost)Check(result,operation);throw new RenderContractException("RELOAD_PIPELINE_CREATE:"+operation+":"+result);}
    private static ForwardFrameInput CopyInput(ForwardFrameInput input)
    {
        if(input is null||input.Binding is null||input.Scene is null||input.Ui is null||input.Scene.Meshes is null||input.Scene.Materials is null||input.Scene.Instances is null||input.Scene.Meshes.Any(m=>m is null||m.Vertices is null||m.Indices is null)||input.Scene.Materials.Any(m=>m is null||m.BaseColorSrgbRgba is null))throw new RenderContractException("RELOAD_INPUT_NULL");
        return input with{Scene=input.Scene with{Meshes=input.Scene.Meshes.Select(m=>m with{Vertices=m.Vertices.ToArray(),Indices=m.Indices.ToArray()}).ToArray(),Materials=input.Scene.Materials.Select(m=>m with{BaseColorSrgbRgba=m.BaseColorSrgbRgba.ToArray()}).ToArray(),Instances=input.Scene.Instances.ToArray()},Ui=input.Ui.ToArray()};
    }
    private static ForwardFrameCapture CopyCapture(ForwardFrameCapture value)=>value with{ColorRgba=value.ColorRgba.ToArray(),Depth=value.Depth.ToArray(),ObjectIds=value.ObjectIds.ToArray(),ShadowDepth=value.ShadowDepth.ToArray(),Graph=value.Graph with{Resources=value.Graph.Resources.ToArray(),Passes=value.Graph.Passes.Select(p=>p with{Accesses=p.Accesses.ToArray(),After=p.After.ToArray()}).ToArray(),Barriers=value.Graph.Barriers.ToArray(),Lifetimes=value.Graph.Lifetimes.ToArray()},Objects=value.Objects.ToArray(),PassTimings=value.PassTimings.ToArray(),Submissions=value.Submissions.ToArray(),NativeBindings=value.NativeBindings.ToArray(),ExecutedBarriers=value.ExecutedBarriers.ToArray(),GpuTimestamps=value.GpuTimestamps.ToArray()};
    /// <summary>Draw an immutable whole-state binding. On first draw, a validated saved fragment may restore a logical epoch without incrementing it.</summary>
    public ForwardFrameCapture CaptureDevelopment(ForwardFrameInput input,byte[]? restoredFragmentPayload=null,string? restoredFragmentSourceSha256=null)
    {
        Own();var copied=CopyInput(input);ForwardFrameValidation.Validate(copied);SpirvAsset? fragment=null;ForwardFragmentPayload? payload=null;
        if(restoredFragmentPayload is not null){if(_developmentInput is not null)throw new RenderContractException("RELOAD_RESTORE_ALREADY_READY");byte[] immutable=restoredFragmentPayload.ToArray();payload=ForwardReloadPayload.DecodeFragment(immutable,restoredFragmentSourceSha256??"");fragment=SpirvAsset.Decode(Convert.FromBase64String(payload.SpirvBase64),4,"restored-known-forward-fragment");}
        if(_developmentInput is not null){if(copied.Binding.RenderEpoch!=_developmentEpoch||copied.Binding.AssetHash!=_developmentManifest)throw new RenderContractException("RELOAD_BINDING_EPOCH");ValidateSameAssets(_developmentInput.Scene,copied.Scene);}
        Pipeline oldPipeline=_forwardPipeline;SpirvAsset oldFragment=_fragment;string oldLayout=ShaderLayoutJson;bool replace=fragment is not null&&fragment.Sha256!=_fragment.Sha256;
        if(replace){_forwardPipeline=Pipeline(_vertex,fragment,_forwardPass,_pipelineLayout,false,false,true);_fragment=fragment!;ShaderLayoutJson=payload!.ReflectionJson;}
        try
        {
            var capture=Capture(copied);
            if(replace){var old=new ForwardAssetResource("forward-fragment","forward-fragment",oldFragment.Sha256,[new("pipeline",oldPipeline.Handle,0)],0);FreePipeline(oldPipeline);_assetRegistry.Retire(old,_completed,_fence.Handle,0);}
            SyncRegistry(copied.Scene);_assetRegistry.MarkUsed(_submitted);_developmentInput=copied;_developmentFrame=capture with{Resources=Resources()};_developmentEpoch=copied.Binding.RenderEpoch;_developmentManifest=copied.Binding.AssetHash;
            if(_preparedPreview is not null&&!_preparedPreview.Assets.Matches(copied.Binding))_preparedPreview=null;
            return CopyCapture(_developmentFrame);
        }
        catch
        {
            if(replace){if(_poisoned)_reloadPipelineQuarantine.Add(oldPipeline);else{FreePipeline(_forwardPipeline);_forwardPipeline=oldPipeline;_fragment=oldFragment;ShaderLayoutJson=oldLayout;}}throw;
        }
    }
    /// <summary>Color-only preview after a complete initial capture. Asset/epoch validation and fence ownership match full captures; the last full diagnostic frame remains a full frame.</summary>
    public ForwardColorCapture CaptureDevelopmentPreview(ForwardFrameInput input)
    {
        Own();if(_developmentInput is null||_developmentFrame is null)throw new RenderContractException("RELOAD_PREVIEW_NOT_READY");
        var copied=CopyInput(input);ForwardFrameValidation.Validate(copied);
        if(copied.Binding.RenderEpoch!=_developmentEpoch||copied.Binding.AssetHash!=_developmentManifest)throw new RenderContractException("RELOAD_BINDING_EPOCH");
        ValidateSameAssets(_developmentInput.Scene,copied.Scene);
        var capture=CaptureColor(copied);SyncRegistry(copied.Scene);_assetRegistry.MarkUsed(_submitted);_developmentInput=copied;
        if(_preparedPreview is not null&&!_preparedPreview.Assets.Matches(copied.Binding))_preparedPreview=null;
        return capture with{Resources=Resources()};
    }
    /// <summary>Prepare private validated mesh/material copies once for the current successful full capture or accepted asset epoch. No native allocation is performed.</summary>
    public ForwardPreparedPreview PrepareDevelopmentPreview()
    {
        Own();if(_developmentInput is null||_developmentFrame is null)throw new RenderContractException("RELOAD_PREVIEW_NOT_READY");
        if(_preparedPreview is not null&&_preparedPreview.Assets.Matches(_developmentInput.Binding))return _preparedPreview;
        var assets=ForwardPreviewAssets.Prepare(_developmentInput);
        var input=assets.Bind(new(_developmentInput.Binding,_developmentInput.Scene.Camera,_developmentInput.Scene.Instances,_developmentInput.Profile,_developmentInput.ShadowEnabled,_developmentInput.Instanced,_developmentInput.Ui));
        // Public Capture can replace native assets independently of Development. A prepared handle must bind the already uploaded private asset bytes, not merely matching manifest text.
        foreach(var mesh in input.Scene.Meshes)
        {
            byte[] vertices=MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).ToArray(),indices=MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).ToArray();string hash=ForwardReloadPayload.Hash(vertices.Concat(indices).ToArray());
            if(!_meshes.TryGetValue(mesh.Id,out var native)||native.Hash!=hash)throw new RenderContractException("RELOAD_PREVIEW_STATIC_RESOURCES");
        }
        foreach(var material in input.Scene.Materials)if(!_materials.TryGetValue(material.Id,out var native)||native.Hash!=ForwardReloadPayload.Hash(material.BaseColorSrgbRgba))throw new RenderContractException("RELOAD_PREVIEW_STATIC_RESOURCES");
        return _preparedPreview=new(this,assets);
    }
    /// <summary>Validate/copy dynamic data against renderer-owned immutable static assets. Untrusted full inputs keep the separate input-only validation path.</summary>
    public ForwardColorCapture CaptureDevelopmentPreview(ForwardPreparedPreview handle,ForwardPreviewFrameInput frame)
    {
        Own();if(handle is null||!ReferenceEquals(handle.Owner,this)||!ReferenceEquals(handle,_preparedPreview)||_developmentInput is null||_developmentFrame is null||!handle.Assets.Matches(_developmentInput.Binding))throw new RenderContractException("RELOAD_PREVIEW_HANDLE");
        var copied=handle.Assets.Bind(frame);var capture=CaptureColor(copied,true);
        _assetRegistry.MarkUsed(_submitted);_developmentInput=copied;
        return capture with{Resources=Resources()};
    }
    /// <summary>Prepared full-state input and candidate must be copied and validated before any native allocation. Public epoch/manifest/frame change only after draw/readback completes. After color previews, first use CaptureDevelopment to bind the current full state so a rejected result carries current diagnostic planes.</summary>
    public ForwardReloadResult TryReload(ForwardReloadCandidate candidate,ForwardFrameInput preparedInput)
    {
        Own();long start=Stopwatch.GetTimestamp();long beforeEpoch=_developmentEpoch;string beforeManifest=_developmentManifest;
        MeshTarget? candidateMesh=null,oldMesh=null;MaterialTarget? candidateMaterial=null,oldMaterial=null;Pipeline candidatePipeline=default,oldPipeline=_forwardPipeline;SpirvAsset oldFragment=_fragment;string oldLayout=ShaderLayoutJson;bool installed=false;
        try
        {
            if(_developmentInput is null||_developmentFrame is null)throw new RenderContractException("RELOAD_NOT_READY");if(candidate is null||candidate.Payload is null)throw new RenderContractException("RELOAD_CANDIDATE");candidate=candidate with{Payload=candidate.Payload.ToArray()};ForwardReloadPayload.Validate(candidate);var prepared=CopyInput(preparedInput);ForwardFrameValidation.Validate(prepared);ValidatePrepared(candidate,prepared);
            if(_assetRegistry.RetirementCount>=512)throw new RenderContractException("RELOAD_HISTORY_CAPACITY");Wait();var retired=_assetRegistry.Get(candidate.Kind,candidate.StableId)??throw new RenderContractException("RELOAD_UNKNOWN_ASSET");
            if(candidate.Kind=="mesh")
            {
                oldMesh=_meshes[candidate.StableId];var mesh=prepared.Scene.Meshes.Single(m=>m.Id==candidate.StableId);candidateMesh=CreateReloadMesh(mesh);_meshes[candidate.StableId]=candidateMesh;
            }
            else if(candidate.Kind=="texture")
            {
                oldMaterial=_materials[candidate.StableId];var material=prepared.Scene.Materials.Single(m=>m.Id==candidate.StableId);candidateMaterial=CreateReloadMaterial(material);_materials[candidate.StableId]=candidateMaterial;
            }
            else
            {
                var payload=ForwardReloadPayload.DecodeFragment(candidate.Payload,candidate.SourceSha256);var fragment=SpirvAsset.Decode(Convert.FromBase64String(payload.SpirvBase64),4,"known-forward-fragment:"+candidate.SourceSha256);candidatePipeline=Pipeline(_vertex,fragment,_forwardPass,_pipelineLayout,false,false,true);_forwardPipeline=candidatePipeline;_fragment=fragment;ShaderLayoutJson=payload.ReflectionJson;
            }
            installed=true;var capture=Capture(prepared);if(_completed<retired.LastUseSerial)throw new RenderContractException("RELOAD_RETIREMENT_FENCE");
            if(oldMesh is not null){Free(oldMesh.Vertices);Free(oldMesh.Indices);}if(oldMaterial is not null){FreeMaterialDescriptors(oldMaterial);Free(oldMaterial.Image);}if(candidate.Kind=="forward-fragment")FreePipeline(oldPipeline);
            if(candidateMaterial is not null)_materialCandidates.Remove(candidateMaterial);_assetRegistry.Retire(retired,_completed,_fence.Handle,0);SyncRegistry(prepared.Scene);_assetRegistry.MarkUsed(_submitted);_developmentEpoch=prepared.Binding.RenderEpoch;_developmentManifest=prepared.Binding.AssetHash;_developmentInput=prepared;_developmentFrame=capture with{Resources=Resources()};_preparedPreview=null;
            long end=Stopwatch.GetTimestamp();var observation=Observe(true,null,beforeEpoch,beforeManifest,(end-start)*1000.0/Stopwatch.Frequency) with{StartTicks=start,EndTicks=end};return new(observation,CopyCapture(_developmentFrame));
        }
        catch(Exception error)when(error is RenderContractException or InvalidDataException)
        {
            if(_poisoned)throw;
            if(installed)
            {
                if(oldMesh is not null)_meshes[candidate.StableId]=oldMesh;if(oldMaterial is not null)_materials[candidate.StableId]=oldMaterial;if(candidate.Kind=="forward-fragment"){_forwardPipeline=oldPipeline;_fragment=oldFragment;ShaderLayoutJson=oldLayout;}
            }
            if(candidateMesh is not null){Free(candidateMesh.Vertices);Free(candidateMesh.Indices);}if(candidateMaterial is not null){FreeMaterialDescriptors(candidateMaterial);Free(candidateMaterial.Image);_materialCandidates.Remove(candidateMaterial);}if(candidatePipeline.Handle!=0)FreePipeline(candidatePipeline);
            string code=error is RenderContractException contract?contract.Code:"RELOAD_SPIRV_INVALID";long end=Stopwatch.GetTimestamp();return new(Observe(false,code,beforeEpoch,beforeManifest,(end-start)*1000.0/Stopwatch.Frequency) with{StartTicks=start,EndTicks=end},_developmentFrame is null?null:CopyCapture(_developmentFrame));
        }
        catch
        {
            // A device/submission/wait failure is terminal. Retain every staged or old allocation until safe device teardown.
            if(installed&&candidate.Kind=="forward-fragment")_reloadPipelineQuarantine.Add(oldPipeline);if(installed&&oldMaterial is not null)_materialCandidates.Add(oldMaterial);throw;
        }
    }
    private static void ValidateSameAssets(ForwardScene old,ForwardScene current)
    {
        if(old.Meshes.Length!=current.Meshes.Length||old.Materials.Length!=current.Materials.Length)throw new RenderContractException("RELOAD_UNANNOUNCED_ASSET");
        for(int i=0;i<old.Meshes.Length;i++){var a=old.Meshes[i];var b=current.Meshes[i];if(a.Id!=b.Id||a.AssetSha256!=b.AssetSha256||!a.Vertices.SequenceEqual(b.Vertices)||!a.Indices.SequenceEqual(b.Indices))throw new RenderContractException("RELOAD_UNANNOUNCED_ASSET");}
        for(int i=0;i<old.Materials.Length;i++){var a=old.Materials[i];var b=current.Materials[i];if(a.Id!=b.Id||a.AssetSha256!=b.AssetSha256||a.BaseColorLinear!=b.BaseColorLinear||a.Metallic!=b.Metallic||a.Roughness!=b.Roughness||!a.BaseColorSrgbRgba.SequenceEqual(b.BaseColorSrgbRgba))throw new RenderContractException("RELOAD_UNANNOUNCED_ASSET");}
    }
    private void ValidatePrepared(ForwardReloadCandidate candidate,ForwardFrameInput prepared)
    {
        var old=_developmentInput!;if(candidate.ExpectedRenderEpoch!=_developmentEpoch||prepared.Binding.RenderEpoch!=checked(_developmentEpoch+1)||prepared.Binding.AssetHash==_developmentManifest||prepared.Binding.RunId!=old.Binding.RunId||prepared.Binding.BuildHash!=old.Binding.BuildHash||prepared.Binding.Tick!=old.Binding.Tick||prepared.Binding.SimEpoch!=old.Binding.SimEpoch||prepared.Profile!=old.Profile||prepared.ShadowEnabled!=old.ShadowEnabled||prepared.Instanced!=old.Instanced||!prepared.Ui.SequenceEqual(old.Ui)||prepared.Scene.Camera!=old.Scene.Camera||!prepared.Scene.Instances.SequenceEqual(old.Scene.Instances)||prepared.Scene.Meshes.Length!=old.Scene.Meshes.Length||prepared.Scene.Materials.Length!=old.Scene.Materials.Length)throw new RenderContractException("RELOAD_PREPARED_BINDING");
        bool found=false;for(int i=0;i<old.Scene.Meshes.Length;i++){var a=old.Scene.Meshes[i];var b=prepared.Scene.Meshes[i];if(a.Id!=b.Id)throw new RenderContractException("RELOAD_ASSET_ID");if(candidate.Kind=="mesh"&&a.Id==candidate.StableId){var decoded=ForwardReloadPayload.DecodeMesh(candidate.StableId,candidate.Payload,candidate.SourceSha256);if(!b.Vertices.SequenceEqual(decoded.Vertices)||!b.Indices.SequenceEqual(decoded.Indices)||b.AssetSha256!=decoded.AssetSha256)throw new RenderContractException("RELOAD_MESH_BINDING");found=true;}else if(!a.Vertices.SequenceEqual(b.Vertices)||!a.Indices.SequenceEqual(b.Indices)||a.AssetSha256!=b.AssetSha256)throw new RenderContractException("RELOAD_UNRELATED_ASSET");}
        for(int i=0;i<old.Scene.Materials.Length;i++){var a=old.Scene.Materials[i];var b=prepared.Scene.Materials[i];if(a.Id!=b.Id||a.BaseColorLinear!=b.BaseColorLinear||a.Metallic!=b.Metallic||a.Roughness!=b.Roughness)throw new RenderContractException("RELOAD_MATERIAL_UNSUPPORTED");if(candidate.Kind=="texture"&&a.Id==candidate.StableId){if(!candidate.Payload.SequenceEqual(b.BaseColorSrgbRgba)||b.AssetSha256!=candidate.CookedSha256)throw new RenderContractException("RELOAD_TEXTURE_BINDING");found=true;}else if(!a.BaseColorSrgbRgba.SequenceEqual(b.BaseColorSrgbRgba)||a.AssetSha256!=b.AssetSha256)throw new RenderContractException("RELOAD_UNRELATED_ASSET");}
        if(candidate.Kind=="forward-fragment")found=candidate.StableId=="forward-fragment";if(!found)throw new RenderContractException("RELOAD_UNKNOWN_ASSET");
    }
    private MeshTarget CreateReloadMesh(ForwardMesh mesh)
    {
        byte[] vertices=MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).ToArray(),indices=MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).ToArray();var target=new MeshTarget{Hash=ForwardReloadPayload.Hash(vertices.Concat(indices).ToArray()),IndexCount=(uint)mesh.Indices.Length};target.Vertices=Buffer((ulong)vertices.Length,BufferUsageFlags.VertexBufferBit);target.Indices=Buffer((ulong)indices.Length,BufferUsageFlags.IndexBufferBit);Write(target.Vertices,vertices);Write(target.Indices,indices);return target;
    }
    private MaterialTarget CreateReloadMaterial(ForwardMaterial material)
    {
        var target=new MaterialTarget{Hash=ForwardReloadPayload.Hash(material.BaseColorSrgbRgba)};_materialCandidates.Add(target);target.Image=Image(1,1,Format.R8G8B8A8Unorm,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.ColorBit);NativeBuffer staging=Buffer(4,BufferUsageFlags.TransferSrcBit);Write(staging,material.BaseColorSrgbRgba);Begin();Transition(target.Image,ImageLayout.Undefined,ImageLayout.TransferDstOptimal,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit,0,AccessFlags.TransferWriteBit);var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(1,1,1)};_vk.CmdCopyBufferToImage(_command,staging.Handle,target.Image.Handle,ImageLayout.TransferDstOptimal,1,in copy);Transition(target.Image,ImageLayout.TransferDstOptimal,ImageLayout.ShaderReadOnlyOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.FragmentShaderBit,AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit);Submit();Free(staging);
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[2];sizes[0]=new(DescriptorType.SampledImage,1);sizes[1]=new(DescriptorType.Sampler,1);var create=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=sizes};Check(_vk.CreateDescriptorPool(_device,in create,null,out target.Pool),"CreateReloadMaterialPool");Created();DescriptorSetLayout layout=_materialLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=target.Pool,DescriptorSetCount=1,PSetLayouts=&layout};Check(_vk.AllocateDescriptorSets(_device,in allocate,out target.Set),"AllocateReloadMaterialSet");Created();DescriptorImageInfo* images=stackalloc DescriptorImageInfo[2];images[0]=new(){ImageView=target.Image.View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};images[1]=new(){Sampler=_sampler};WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[2];writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[0]};writes[1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=1,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&images[1]};_vk.UpdateDescriptorSets(_device,2,writes,0,null);return target;
    }
    private void FreePipeline(Pipeline pipeline){if(pipeline.Handle!=0){_vk.DestroyPipeline(_device,pipeline,null);Destroyed();}}
    private void SyncRegistry(ForwardScene scene)
    {
        foreach(var asset in scene.Meshes){var m=_meshes[asset.Id];_assetRegistry.Set(new(asset.Id,"mesh",m.Hash,[new("vertex-buffer",m.Vertices.Handle.Handle,m.Vertices.Bytes),new("vertex-memory",m.Vertices.Memory.Handle,m.Vertices.Allocation),new("index-buffer",m.Indices.Handle.Handle,m.Indices.Bytes),new("index-memory",m.Indices.Memory.Handle,m.Indices.Allocation)],_submitted));}
        foreach(var asset in scene.Materials){var m=_materials[asset.Id];_assetRegistry.Set(new(asset.Id,"texture",m.Hash,[new("image",m.Image.Handle.Handle,4),new("image-memory",m.Image.Memory.Handle,m.Image.Allocation),new("image-view",m.Image.View.Handle,0),new("descriptor-pool",m.Pool.Handle,0),new("descriptor-set",m.Set.Handle,0)],_submitted));}
        _assetRegistry.Set(new("forward-fragment","forward-fragment",_fragment.Sha256,[new("pipeline",_forwardPipeline.Handle,(ulong)(_fragment.Words.Length*4))],_submitted));
    }
    private ForwardReloadObservation Observe(bool accepted,string? code,long beforeEpoch,string beforeManifest,double milliseconds)
    {
        byte[]? shadow=_developmentFrame is null?null:new byte[_developmentFrame.ShadowDepth.Length*4];if(shadow is not null)for(int i=0;i<_developmentFrame!.ShadowDepth.Length;i++)System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(shadow.AsSpan(i*4),_developmentFrame.ShadowDepth[i]);
        return new(accepted,code,beforeEpoch,_developmentEpoch,beforeManifest,_developmentManifest,Environment.ProcessId,_deviceGeneration,_assetRegistry.Active(),_assetRegistry.Retired(),SubmissionLedger(),Resources(),milliseconds,ReloadScope){SubPixelPrecisionBits=_subPixelPrecisionBits,DeviceName=DeviceInfo.Name,VendorId=DeviceInfo.VendorId,DeviceId=DeviceInfo.DeviceId,DriverVersionRaw=DeviceInfo.DriverVersionRaw,ApiVersion=DeviceInfo.ApiVersion,DeviceWaitIdleResult=_developmentIdleResult,DeviceDestroyed=_developmentDeviceDestroyed,TeardownCompletedFenceClaim=_developmentTeardownFenceClaim,DepthFormat=_developmentFrame?.DepthFormat,ShadowDepthFloat32LittleEndianBase64=shadow is null?null:Convert.ToBase64String(shadow),ShadowDepthSha256=shadow is null?null:ForwardReloadPayload.Hash(shadow),VertexSpirvSha256=_vertex.Sha256,FragmentSpirvSha256=_fragment.Sha256,ShadowSpirvSha256=_shadow.Sha256,UiVertexSpirvSha256=_uiVertex.Sha256,UiFragmentSpirvSha256=_uiFragment.Sha256,ReflectionSha256=ForwardReloadPayload.Hash(Encoding.UTF8.GetBytes(ShaderLayoutJson))};
    }
}
