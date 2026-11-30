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
    private const string ReloadScope="Actual Forward game assets: FMV1 float32 vertex32/u32 triangles <=16384 vertices/49152 indices; opaque sRGB RGBA8 v1 texel or v2 bounded Texture2D payload <=1MiB, nearest/linear clamp/repeat and mip settings (linear requires cooked material package). Legacy fragment exchange is pinned original or encoded-R/B-swap, unavailable under cooked material packages. Whole cooked material exchange uses PipelineDevelopmentSession. No image codecs or asynchronous GPU streaming. Single owner/queue, completed actual fence required before retirement; native handles qualified by process/device generation.";
    private void CandidateCheck(Result result,string operation)
    {if(result==Result.Success)return;if(result==Result.ErrorDeviceLost)Check(result,operation);throw new RenderContractException("RELOAD_PIPELINE_CREATE:"+operation+":"+result);}
    private static ForwardFrameInput CopyInput(ForwardFrameInput input)
    {
        if(input is null||input.Binding is null||input.Scene is null||input.Ui is null||input.Scene.Meshes is null||input.Scene.Materials is null||input.Scene.Instances is null||input.Scene.Meshes.Any(m=>m is null||m.Vertices is null||m.Indices is null)||input.Scene.Materials.Any(m=>m is null||m.BaseColorSrgbRgba is null))throw new RenderContractException("RELOAD_INPUT_NULL");
        return input with{Scene=input.Scene with{Meshes=input.Scene.Meshes.Select(m=>m with{Vertices=m.Vertices.ToArray(),Indices=m.Indices.ToArray()}).ToArray(),Materials=input.Scene.Materials.Select(m=>m with{BaseColorSrgbRgba=m.BaseColorSrgbRgba.ToArray()}).ToArray(),Instances=input.Scene.Instances.ToArray()},Ui=input.Ui.ToArray(),ColorUniforms=input.ColorUniforms?.ToDictionary(p=>p.Key,p=>(IReadOnlyDictionary<string,float[]>)p.Value.ToDictionary(u=>u.Key,u=>u.Value.ToArray(),StringComparer.Ordinal),StringComparer.Ordinal)};
    }
    private static ForwardFrameCapture CopyCapture(ForwardFrameCapture value)=>value with{ColorRgba=value.ColorRgba.ToArray(),Depth=value.Depth.ToArray(),ObjectIds=value.ObjectIds.ToArray(),ShadowDepth=value.ShadowDepth.ToArray(),Graph=value.Graph with{Resources=value.Graph.Resources.ToArray(),Passes=value.Graph.Passes.Select(p=>p with{Accesses=p.Accesses.ToArray(),After=p.After.ToArray()}).ToArray(),Barriers=value.Graph.Barriers.ToArray(),Lifetimes=value.Graph.Lifetimes.ToArray()},Objects=value.Objects.ToArray(),PassTimings=value.PassTimings.ToArray(),Submissions=value.Submissions.ToArray(),NativeBindings=value.NativeBindings.ToArray(),ExecutedBarriers=value.ExecutedBarriers.ToArray(),GpuTimestamps=value.GpuTimestamps.ToArray()};
    /// <summary>Draw an immutable whole-state binding. On first draw, a validated saved fragment may restore a logical epoch without incrementing it.</summary>
    public ForwardFrameCapture CaptureDevelopment(ForwardFrameInput input,byte[]? restoredFragmentPayload=null,string? restoredFragmentSourceSha256=null)
    {
        Own();var copied=CopyInput(input);ForwardFrameValidation.Validate(copied);SpirvAsset? fragment=null;ForwardFragmentPayload? payload=null;
        if(_hardwareSrgbTextures&&restoredFragmentPayload is not null)throw new RenderContractException("MATERIAL_LEGACY_FRAGMENT_RELOAD");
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
        var input=assets.Bind(new(_developmentInput.Binding,_developmentInput.Scene.Camera,_developmentInput.Scene.Instances,_developmentInput.Profile,_developmentInput.ShadowEnabled,_developmentInput.Instanced,_developmentInput.Ui){DirectionalShadowSelectionCamera=_developmentInput.Scene.DirectionalShadowSelectionCamera});
        // Public Capture can replace native assets independently of Development. A prepared handle must bind the already uploaded private asset bytes, not merely matching manifest text.
        foreach(var mesh in input.Scene.Meshes)
        {
            byte[] vertices=MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).ToArray(),indices=MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).ToArray();string hash=ForwardReloadPayload.Hash(vertices.Concat(indices).ToArray());
            if(!_meshes.TryGetValue(mesh.Id,out var native)||native.Hash!=hash)throw new RenderContractException("RELOAD_PREVIEW_STATIC_RESOURCES");
        }
        ValidateMaterialPrograms(input.Scene);foreach(var material in input.Scene.Materials)if(!_materials.TryGetValue(material.Id,out var native)||native.Hash!=MaterialNativeHash(material)||native.ValueHash!=MaterialValueHash(material))throw new RenderContractException("RELOAD_PREVIEW_STATIC_RESOURCES");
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
            if(_hardwareSrgbTextures&&candidate?.Kind=="forward-fragment")throw new RenderContractException("MATERIAL_LEGACY_FRAGMENT_RELOAD");
            if(_pipelineSettings is not null&&candidate?.Kind=="forward-fragment")throw new RenderContractException("MATERIAL_LEGACY_FRAGMENT_HDR_UNSUPPORTED");
            if(_developmentInput is null||_developmentFrame is null)throw new RenderContractException("RELOAD_NOT_READY");if(candidate is null||candidate.Payload is null)throw new RenderContractException("RELOAD_CANDIDATE");candidate=candidate with{Payload=candidate.Payload.ToArray()};ForwardReloadPayload.Validate(candidate);var prepared=CopyInput(preparedInput);ForwardFrameValidation.Validate(prepared);ValidateMaterialPrograms(prepared.Scene);ValidatePrepared(candidate,prepared);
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
            if(oldMesh is not null){FreeMeshTarget(oldMesh);}if(oldMaterial is not null){FreeMaterialDescriptors(oldMaterial);Free(oldMaterial.Image);}if(candidate.Kind=="forward-fragment")FreePipeline(oldPipeline);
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
            if(candidateMesh is not null){FreeMeshTarget(candidateMesh);}if(candidateMaterial is not null){FreeMaterialDescriptors(candidateMaterial);Free(candidateMaterial.Image);_materialCandidates.Remove(candidateMaterial);}if(candidatePipeline.Handle!=0)FreePipeline(candidatePipeline);
            string code=error is RenderContractException contract?contract.Code:"RELOAD_SPIRV_INVALID";long end=Stopwatch.GetTimestamp();return new(Observe(false,code,beforeEpoch,beforeManifest,(end-start)*1000.0/Stopwatch.Frequency) with{StartTicks=start,EndTicks=end},_developmentFrame is null?null:CopyCapture(_developmentFrame));
        }
        catch
        {
            // A device/submission/wait failure is terminal. Retain every staged or old allocation until safe device teardown.
            if(installed&&candidate.Kind=="forward-fragment")_reloadPipelineQuarantine.Add(oldPipeline);if(installed&&oldMaterial is not null)_materialCandidates.Add(oldMaterial);throw;
        }
    }
    private void ValidateSameAssets(ForwardScene old,ForwardScene current,RenderDirectionalShadow? pendingShadow=null)
    {
        if(old.Meshes.Length!=current.Meshes.Length||old.Materials.Length!=current.Materials.Length)throw new RenderContractException("RELOAD_UNANNOUNCED_ASSET");
        for(int i=0;i<old.Meshes.Length;i++){var a=old.Meshes[i];var b=current.Meshes[i];if(a.Id!=b.Id||a.AssetSha256!=b.AssetSha256||!a.Vertices.SequenceEqual(b.Vertices)||!a.Indices.SequenceEqual(b.Indices))throw new RenderContractException("RELOAD_UNANNOUNCED_ASSET");}
        for(int i=0;i<old.Materials.Length;i++){var a=old.Materials[i];var b=current.Materials[i];if(a.Id!=b.Id||a.AssetSha256!=b.AssetSha256||a.BaseColorLinear!=b.BaseColorLinear||a.Metallic!=b.Metallic||a.Roughness!=b.Roughness||a.Blend!=b.Blend||a.RasterState!=b.RasterState||MaterialNativeHash(a,pendingShadow)!=MaterialNativeHash(b,pendingShadow))throw new RenderContractException("RELOAD_UNANNOUNCED_ASSET");}
    }
    private void ValidatePrepared(ForwardReloadCandidate candidate,ForwardFrameInput prepared)
    {
        var old=_developmentInput!;if(candidate.ExpectedRenderEpoch!=_developmentEpoch||prepared.Binding.RenderEpoch!=checked(_developmentEpoch+1)||prepared.Binding.AssetHash==_developmentManifest||prepared.Binding.RunId!=old.Binding.RunId||prepared.Binding.BuildHash!=old.Binding.BuildHash||prepared.Binding.Tick!=old.Binding.Tick||prepared.Binding.SimEpoch!=old.Binding.SimEpoch||prepared.Profile!=old.Profile||prepared.ShadowEnabled!=old.ShadowEnabled||prepared.Instanced!=old.Instanced||!prepared.Ui.SequenceEqual(old.Ui)||prepared.Scene.Camera!=old.Scene.Camera||prepared.Scene.DirectionalShadowSelectionCamera!=old.Scene.DirectionalShadowSelectionCamera||!prepared.Scene.Instances.SequenceEqual(old.Scene.Instances)||prepared.Scene.Meshes.Length!=old.Scene.Meshes.Length||prepared.Scene.Materials.Length!=old.Scene.Materials.Length)throw new RenderContractException("RELOAD_PREPARED_BINDING");
        for (int i = 0; i < old.Scene.Materials.Length; i++)
            if (old.Scene.Materials[i].ShadowPcfRadius != prepared.Scene.Materials[i].ShadowPcfRadius)
                throw new RenderContractException(ForwardMaterial.ShadowPcfRadiusUnsupportedCode,
                    "Legacy mesh, texture and fragment reload payloads cannot change ShadowPcfRadius. Use a scene update.");
        bool found = false;
        for (int i = 0; i < old.Scene.Meshes.Length; i++)
        {
            var before = old.Scene.Meshes[i];
            var after = prepared.Scene.Meshes[i];
            if (before.Id != after.Id) throw new RenderContractException("RELOAD_ASSET_ID");
            if (candidate.Kind == "mesh" && before.Id == candidate.StableId)
            {
                if (!before.TangentData.IsEmpty || !after.TangentData.IsEmpty)
                    throw new RenderContractException("RELOAD_MESH_TANGENTS", "FMV1 cannot replace a mesh with tangents. Use a RenderSceneDocument candidate.");
                if (before.HasVertexStreams || after.HasVertexStreams)
                    throw new RenderContractException("RELOAD_MESH_VERTEX_STREAMS", $"FMV1 cannot replace mesh '{before.Id}' with color or named attributes. Use a RenderSceneDocument candidate.");
                var decoded = ForwardReloadPayload.DecodeMesh(candidate.StableId, candidate.Payload, candidate.SourceSha256);
                if (!after.Vertices.SequenceEqual(decoded.Vertices) || !after.Indices.SequenceEqual(decoded.Indices) || after.AssetSha256 != decoded.AssetSha256)
                    throw new RenderContractException("RELOAD_MESH_BINDING");
                found = true;
            }
            else if (!before.SameVertexStreams(after) || !before.TangentData.SequenceEqual(after.TangentData) ||
                !before.Vertices.SequenceEqual(after.Vertices) || !before.Indices.SequenceEqual(after.Indices) || before.AssetSha256 != after.AssetSha256)
                throw new RenderContractException("RELOAD_UNRELATED_ASSET");
        }
        for(int i=0;i<old.Scene.Materials.Length;i++){var a=old.Scene.Materials[i];var b=prepared.Scene.Materials[i];if(a.Id!=b.Id||a.BaseColorLinear!=b.BaseColorLinear||a.Metallic!=b.Metallic||a.Roughness!=b.Roughness||a.Blend!=b.Blend||a.RasterState!=b.RasterState||MaterialValueHash(a)!=MaterialValueHash(b))throw new RenderContractException("RELOAD_MATERIAL_UNSUPPORTED");if(candidate.Kind=="texture"&&a.Id==candidate.StableId){if (a.PbrMaps is not null || b.PbrMaps is not null) throw new RenderContractException("RELOAD_TEXTURE_PBR_MAPS", "Use a RenderSceneDocument candidate to replace standard PBR images.");if(TextureHash(ForwardTexturePayload.Apply(a,candidate.Payload,candidate.EncodingVersion,candidate.CookedSha256))!=TextureHash(b)||b.AssetSha256!=candidate.CookedSha256)throw new RenderContractException("RELOAD_TEXTURE_BINDING");found=true;}else if(a.PbrMaps?.NativeHash("") != b.PbrMaps?.NativeHash("")||TextureHash(a)!=TextureHash(b)||a.AssetSha256!=b.AssetSha256)throw new RenderContractException("RELOAD_UNRELATED_ASSET");}
        if(candidate.Kind=="forward-fragment")found=candidate.StableId=="forward-fragment";if(!found)throw new RenderContractException("RELOAD_UNKNOWN_ASSET");
    }
    private MeshTarget CreateReloadMesh(ForwardMesh mesh)
    {
        byte[] vertices=MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).ToArray(),indices=MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).ToArray();var target=new MeshTarget{Hash=ForwardReloadPayload.Hash(vertices.Concat(indices).ToArray()),IndexCount=(uint)mesh.Indices.Length};target.Vertices=Buffer((ulong)vertices.Length,BufferUsageFlags.VertexBufferBit);target.Indices=Buffer((ulong)indices.Length,BufferUsageFlags.IndexBufferBit);Write(target.Vertices,vertices);Write(target.Indices,indices);return target;
    }
    private MaterialTarget CreateReloadMaterial(ForwardMaterial material) => CreateMaterialTarget(material);
    private void FreePipeline(Pipeline pipeline){if(pipeline.Handle!=0){FreeRasterVariants(pipeline);_vk.DestroyPipeline(_device,pipeline,null);Destroyed();}}
    private void SyncRegistry(ForwardScene scene)
    {
        foreach(var asset in scene.Meshes){var m=_meshes[asset.Id];_assetRegistry.Set(new(asset.Id,"mesh",m.Hash,[new("vertex-buffer",m.Vertices.Handle.Handle,m.Vertices.Bytes),new("vertex-memory",m.Vertices.Memory.Handle,m.Vertices.Allocation),new("index-buffer",m.Indices.Handle.Handle,m.Indices.Bytes),new("index-memory",m.Indices.Memory.Handle,m.Indices.Allocation)],_submitted));}
        foreach(var asset in scene.Materials)
        {
            var m=_materials[asset.Id];var handles=new List<ForwardResourceHandle>{new("image",m.Image.Handle.Handle,m.LogicalBytes),new("image-memory",m.Image.Memory.Handle,m.Image.Allocation),new("image-view",m.Image.View.Handle,0),new("descriptor-pool",m.Pool.Handle,0),new("descriptor-set",m.Set.Handle,0)};
            if(m.AdditivePipeline.Handle!=0)handles.Add(new("forward-additive-pipeline",m.AdditivePipeline.Handle,0));
            if(m.PremultipliedPipeline.Handle!=0)handles.Add(new("forward-premultiplied-pipeline",m.PremultipliedPipeline.Handle,0));
            if(m.ProgramUniform is{} uniform){handles.Add(new("material-program-uniform",uniform.Handle.Handle,uniform.Bytes));handles.Add(new("material-program-uniform-memory",uniform.Memory.Handle,uniform.Allocation));handles.Add(new("material-program-pool",m.ProgramPool.Handle,0));handles.Add(new("material-program-set",m.ProgramSet.Handle,0));}
            foreach(var image in m.ProgramImages.Values){handles.Add(new("material-program-image",image.Handle.Handle,0));handles.Add(new("material-program-image-memory",image.Memory.Handle,image.Allocation));handles.Add(new("material-program-image-view",image.View.Handle,0));}
            _assetRegistry.Set(new(asset.Id,"texture",m.Hash,handles.ToArray(),_submitted));
        }
        if(IsDeferred)
        {
            var geometry=GBuffer(_deferredGeometry!);var definition=_pipelinePaths!.ColorPipeline!.Deferred!;
            _assetRegistry.Set(new("deferred-geometry","deferred-geometry",definition.DefaultGeometry.Manifest.CacheKey,
                geometry.Pipelines.Select(p=>new ForwardResourceHandle("gbuffer-pipeline:"+p.Key,p.Value.Handle,0)).ToArray(),_submitted));
            var lighting=GBufferLighting(_deferredLighting!);
            _assetRegistry.Set(new("deferred-lighting","deferred-lighting",lighting.Package.Manifest.CacheKey,[new("compute-pipeline",lighting.Pipeline.Handle,0),new("output-buffer",lighting.Output!.Handle.Handle,lighting.Output.Bytes)],_submitted));
        }
        else _assetRegistry.Set(new("forward-fragment","forward-fragment",_fragment.Sha256,[new("pipeline",_forwardPipeline.Handle,(ulong)(_fragment.Words.Length*4))],_submitted));
    }
    private ForwardReloadObservation Observe(bool accepted,string? code,long beforeEpoch,string beforeManifest,double milliseconds)
    {
        var geometry=_pipelinePaths?.ColorPipeline?.Deferred?.DefaultGeometry;
        byte[]? shadow=_developmentFrame is null?null:new byte[_developmentFrame.ShadowDepth.Length*4];if(shadow is not null)for(int i=0;i<_developmentFrame!.ShadowDepth.Length;i++)System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(shadow.AsSpan(i*4),_developmentFrame.ShadowDepth[i]);
        return new(accepted,code,beforeEpoch,_developmentEpoch,beforeManifest,_developmentManifest,Environment.ProcessId,_deviceGeneration,_assetRegistry.Active(),_assetRegistry.Retired(),SubmissionLedger(),Resources(),milliseconds,IsDeferred?"Actual Deferred Surface raster and authored lighting; owned pipeline exchange uses separate candidates. Depth/IDs are from the completed G-buffer. Legacy ShadowDepth is clear-one; GPU History is renderer-local. Native handles are qualified by process/device generation.":ReloadScope){SubPixelPrecisionBits=_subPixelPrecisionBits,DeviceName=DeviceInfo.Name,VendorId=DeviceInfo.VendorId,DeviceId=DeviceInfo.DeviceId,DriverVersionRaw=DeviceInfo.DriverVersionRaw,ApiVersion=DeviceInfo.ApiVersion,DeviceWaitIdleResult=_developmentIdleResult,DeviceDestroyed=_developmentDeviceDestroyed,TeardownCompletedFenceClaim=_developmentTeardownFenceClaim,DepthFormat=_developmentFrame?.DepthFormat,ShadowDepthFloat32LittleEndianBase64=shadow is null?null:Convert.ToBase64String(shadow),ShadowDepthSha256=shadow is null?null:ForwardReloadPayload.Hash(shadow),VertexSpirvSha256=geometry?.Asset("vertex").Sha256??_vertex.Sha256,FragmentSpirvSha256=geometry?.Asset("gbuffer").Sha256??_fragment.Sha256,ShadowSpirvSha256=IsDeferred&&_pipelinePaths!.ColorPipeline!.Deferred!.Binding.Shadows.Count==0?null:_shadow.Sha256,UiVertexSpirvSha256=_uiVertex.Sha256,UiFragmentSpirvSha256=_uiFragment.Sha256,ReflectionSha256=ForwardReloadPayload.Hash(Encoding.UTF8.GetBytes(geometry?.Reflection??ShaderLayoutJson))};
    }
}
