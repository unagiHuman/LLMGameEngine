using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Silk.NET.Vulkan;
using VkBuffer=Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly byte[] _uniformBytes; private byte[] _instanceBytes=new byte[4096*160],_uiBytes=new byte[512*6*24];
    private uint ColorFrameBytes => (uint)_uniformBytes.Length;
    private uint ShadowlessColorFrameBytes => ColorFrameBytes >= ForwardLayout.ThreeColorFrameBytes ? ColorFrameBytes : ForwardLayout.FrameBytes;
    private static bool UsesThreeColorFrame(MaterialShaderPackage package) =>
        MaterialShaderAuthoring.LinksThreeColorVertex(package.Fragment, package.Vertex);
    private static bool UsesThreeRasterFrame(MaterialShaderPackage package) =>
        MaterialShaderAuthoring.UsesThreeRasterFrame(package.Fragment, package.Vertex);
    private ForwardClipBounds? MeshClipBounds(ForwardMesh mesh)
        => _meshes.TryGetValue(mesh.Id, out var target) ? target.ClipBounds : null;
    private void EnsureMesh(ForwardMesh mesh, bool immutableSnapshot = false)
    {
        _meshes.TryGetValue(mesh.Id,out var current);
        bool owned=!_legacyCpuPreparation&&(immutableSnapshot||_ownedFrameMeshes.Contains(mesh));
        // A private immutable mesh identical by reference to the one whose bytes this target holds
        // needs no byte comparison. Any other input clears the proof before the target can change.
        if(owned&&current is not null&&ReferenceEquals(current.OwnedSource,mesh)&&!MeshStorageMustChange(mesh,current)){_cpuMeshByteReuses++;return;}
        if(current is not null)current.OwnedSource=null;
        EnsureMeshContent(mesh);
        if(owned)_meshes[mesh.Id].OwnedSource=mesh;
    }
    private static string HashMeshContent(ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> indices, ReadOnlySpan<byte> tangents, ForwardMesh? streams)
    {
        using var content = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        content.AppendData(vertices);
        content.AppendData(indices);
        if (!tangents.IsEmpty) { content.AppendData("tangents-v1"u8); content.AppendData(tangents); }
        streams?.AppendVertexStreamsToHash(content);
        return Convert.ToHexStringLower(content.GetHashAndReset());
    }
    private void EnsureMeshContent(ForwardMesh mesh)
    {
        var vertexData=MemoryMarshal.AsBytes(mesh.Vertices.AsSpan());var indexData=MemoryMarshal.AsBytes(mesh.Indices.AsSpan());
        var tangentData = MemoryMarshal.AsBytes(mesh.TangentData);
        _meshes.TryGetValue(mesh.Id,out var old);
#if SHADER_DEVELOPMENT_WORKER
        if (old is null && BorrowDevelopmentMesh(mesh, vertexData, indexData) is { } reused)
        {
            _meshes.Add(mesh.Id, reused);
            return;
        }
#endif
        bool reuseStorage = old is not null && !MeshStorageMustChange(mesh, old);
        bool sameTangents = old is not null && tangentData.SequenceEqual(old.TangentBytes);
        bool sameStreams = old is not null && SameVertexStreams(mesh, old);
        if(!_legacyCpuPreparation&&reuseStorage&&old is not null&&sameTangents&&sameStreams&&vertexData.SequenceEqual(old.VertexBytes)&&indexData.SequenceEqual(old.IndexBytes))
        {_cpuMeshByteReuses++;return;}
        bool borrowed = _developmentDonor is not null && old is not null && _developmentBorrowedBuffers.Contains(old.Vertices);
        if (RecordingLocalFrame && !_legacyCpuPreparation && reuseStorage && old is not null && !borrowed &&
            CanStageMeshVertices(mesh, old) && !vertexData.SequenceEqual(old.VertexBytes))
        {
            StageMeshVertices(mesh, old, vertexData);
            return;
        }
        if (!_legacyCpuPreparation && reuseStorage && old is not null && sameTangents && !sameStreams &&
            vertexData.SequenceEqual(old.VertexBytes) && indexData.SequenceEqual(old.IndexBytes))
        {
            _preparedPreview = null;
            old.VertexStreams = mesh.HasVertexStreams ? mesh : null;
            old.DeferHash();
            return;
        }
        byte[]? vertices=null,indices=null;string hash;
        if(_legacyCpuPreparation && tangentData.IsEmpty && !mesh.HasVertexStreams)
        {vertices=vertexData.ToArray();indices=indexData.ToArray();hash=Convert.ToHexStringLower(SHA256.HashData(vertices.Concat(indices).ToArray()));}
        else hash = HashMeshContent(vertexData, indexData, tangentData, mesh);
        _cpuMeshHashes++;
        if(reuseStorage&&old is not null&&old.Hash==hash)
        {if(!_legacyCpuPreparation){old.VertexBytes=vertexData.ToArray();old.IndexBytes=indexData.ToArray();}return;}
        // The synchronous owner has already observed its previous Fence before EnsureMesh.
        // A fixed-size deformation can therefore overwrite only the existing vertex buffer.
        // Pending/recording GPU slots, changed topology and legacy comparison keep the full
        // replacement path. Declared asset hashes never substitute for exact index bytes.
        bool canOverwrite = reuseStorage && old?.Placement == MeshMemoryPlacement.HostMapped &&
            !borrowed &&
            !_legacyCpuPreparation && sameTangents && _recordingGpuFrame is null && !HasPendingGpuFrames && _completed == _submitted;
        if(canOverwrite&&old is not null&&old.Vertices.Bytes==(ulong)vertexData.Length
            &&old.VertexBytes.Length==vertexData.Length&&old.Indices.Bytes==(ulong)indexData.Length
            &&old.IndexCount==(uint)mesh.Indices.Length&&indexData.SequenceEqual(old.IndexBytes))
        {
            _preparedPreview=null;
            Write(old.Vertices,vertexData);
            // Publish new CPU bytes/content identity only after Map/copy/Unmap succeeded.
            // A failed write cannot issue a false new-content receipt or reuse counter.
            vertexData.CopyTo(old.VertexBytes);old.Hash=hash;
            MarkMeshMutable(old);
            old.VertexStreams=mesh.HasVertexStreams?mesh:null;
            old.ClipBounds=ForwardClipBounds.Capture(mesh.Vertices);
            _cpuMeshVertexOnlyUpdates++;_cpuMeshVertexOnlyUploadBytes+=vertexData.Length;_cpuMeshIndexUploadReuses++;
            return;
        }
        vertices??=vertexData.ToArray();indices??=indexData.ToArray();
        _preparedPreview=null;
        // Every caller has completed the previous submission (or drained all
        // in-flight frames). Equal-size geometry can update its owned buffers
        // without allocating and retiring Vulkan memory on every deformation.
        if(canOverwrite&&old is not null&&old.Vertices.Bytes==(ulong)vertexData.Length&&old.Indices.Bytes==(ulong)indexData.Length&&old.VertexBytes.Length==vertexData.Length&&old.IndexBytes.Length==indexData.Length)
        {
            Write(old.Vertices,vertexData);Write(old.Indices,indexData);
            old.Hash=hash;old.IndexCount=(uint)mesh.Indices.Length;
            MarkMeshMutable(old);
            old.VertexStreams=mesh.HasVertexStreams?mesh:null;
            // These comparison snapshots are owned by the renderer. Commit
            // their contents only after both writes have succeeded.
            vertexData.CopyTo(old.VertexBytes);indexData.CopyTo(old.IndexBytes);
            old.ClipBounds=ForwardClipBounds.Capture(mesh.Vertices);return;
        }

        bool mutable = old is not null || RequiresMutableMesh(mesh);
        var target = CreateMeshTarget(mesh, hash, vertices, indices, mutable);
        if(old is not null)FreeMeshTarget(old);_meshes[mesh.Id]=target;
    }

    private void StageMeshVertices(ForwardMesh mesh, MeshTarget old, ReadOnlySpan<byte> vertexData)
    {
        // The command transfers new vertex bytes after the previous queue reader.
        // Keep the previous receipt authoritative if recording is rejected.
        Write(old.Vertices, vertexData);
        var next = old.CopyReceipt();
        if (old.SpareVertexBytes is { } spare && spare.Length == vertexData.Length) { vertexData.CopyTo(spare); next.VertexBytes = spare; }
        else next.VertexBytes = vertexData.ToArray();
        next.OwnsVertexBytes = true;
        next.SpareVertexBytes = null;
        next.ClipBounds = ForwardClipBounds.Capture(mesh.Vertices);
        next.VertexStreams = mesh.HasVertexStreams ? mesh : null;
        next.DeferHash();
        next.MutableGeometry = true;
        _recordingGpuFrame!.PreviousMeshes.TryAdd(mesh.Id, old);
        _meshes[mesh.Id] = next;
        _preparedPreview = null;
        _cpuMeshVertexOnlyUpdates++;
        _cpuMeshVertexOnlyUploadBytes += vertexData.Length;
        _cpuMeshIndexUploadReuses++;
    }

    private static bool CanStageMeshVertices(ForwardMesh mesh, MeshTarget previous) =>
        previous.LocalShadowGeometry is null &&
        (ulong)MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).Length == previous.Vertices.Bytes &&
        MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).SequenceEqual(previous.IndexBytes) &&
        MemoryMarshal.AsBytes(mesh.TangentData).SequenceEqual(previous.TangentBytes);

    private void MarkMeshMutable(MeshTarget mesh)
    {
        mesh.MutableGeometry = true;
        if (mesh.LocalShadowGeometry is not { } local) return;
        FreeLocalShadowGeometry(local);
        mesh.LocalShadowGeometry = null;
    }

    private void FreeMeshTarget(MeshTarget mesh)
    {
        if (mesh.Vertices is not null) Free(mesh.Vertices);
        if (mesh.Indices is not null) Free(mesh.Indices);
        if (mesh.Tangents is not null) Free(mesh.Tangents);
        if (mesh.LocalShadowGeometry is { } local) FreeLocalShadowGeometry(local);
    }
    private void EnsureMaterial(ForwardMaterial material, string? preparedHash = null, PreparedMaterialValues? preparedValues = null)
    {
        string hash=preparedHash??MaterialNativeHash(material);if(_materials.TryGetValue(material.Id,out var old)&&old.Hash==hash){UpdateMaterialProgramUniforms(old,material,preparedValues);return;}
        _preparedPreview=null;
        var target=CreateMaterialTarget(material);
        _materials[material.Id]=target;_materialCacheRevision++;_materialCandidates.Remove(target);
        if(old is not null){FreeMaterialDescriptors(old);Free(old.Image);}
    }
    public ForwardFrameCapture Capture(ForwardFrameInput input)
    {
        if(_pipelineSettings is not null)throw new RenderContractException("PIPELINE_CAPTURE_REQUIRED", $"configured render={_pipelineSettings.RenderWidth}x{_pipelineSettings.RenderHeight}, output={_pipelineSettings.OutputWidth}x{_pipelineSettings.OutputHeight}; use CapturePipeline(input) returning PipelineFrameCapture (OutputWidth, OutputHeight, ColorRgba); Capture/CapturePreview require CreateDefault(paths).");
        var recorded=RecordFrame(input,false);byte[] raw=Readback(_readback.Bytes);int pixels=checked((int)(_renderWidth*_renderHeight));byte[] color=raw.AsSpan(0,pixels*4).ToArray();float[] depth=Depth(raw.AsSpan(pixels*4,pixels*(int)DepthBytes));uint[] ids=new uint[pixels];int idOffset=pixels*(4+(int)DepthBytes);for(int i=0;i<pixels;i++)ids[i]=BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(idOffset+i*4,4));float[] shadowDepth=Depth(raw.AsSpan(pixels*(8+(int)DepthBytes),(int)(recorded.ShadowSize*recorded.ShadowSize*DepthBytes)));
        if(depth.Any(value=>!float.IsFinite(value)||value is <0 or >1)||shadowDepth.Any(value=>!float.IsFinite(value)||value is <0 or >1))throw new RenderContractException("GPU_DEPTH_INVALID");
        var passTimings=PassTimings(recorded,out var timestampRecords);
        var provenance=input.Scene.Instances.Select(instance=>new ForwardObjectProvenance(instance.ObjectId,instance.SourceEntityId,input.Scene.Meshes[instance.MeshIndex].Id,input.Scene.Materials[instance.MaterialIndex].Id,input.Scene.Meshes[instance.MeshIndex].AssetSha256,input.Scene.Materials[instance.MaterialIndex].AssetSha256,input.Scene.Materials[instance.MaterialIndex].SourceSymbol)).ToArray();
        return new((int)_renderWidth,(int)_renderHeight,color,depth,ids,shadowDepth,_depthFormat.ToString(),input.Binding,input.Profile,recorded.Graph,passTimings,provenance,_prepared.VisibleCount,_prepared.CulledCount,recorded.DrawCalls,recorded.InstanceDrawCalls,Resources(),"vulkan-gpu-attachment-readback","Opaque GGX / directional shadow / CPU skin vertex buffers / actual indexed instancing / UI rectangles. Single queue synchronous frame; last512 submission history bounded. Depth D16 uses normalized u16/65535 if D32 unavailable. Aggregate mesh/material IDs <=128 per renderer session; new IDs beyond cap rejected, arbitrary GPU streaming unsupported. Light components/intensity/ambient/exposure bounded <=10000. No general glTF, transparent materials, IBL, Metal/mobile hardware, physics feedback or driver-internal memory proof.") {ExecutedBarriers=_executedBarriers.ToArray(),Submissions=_submissions.ToArray(),NativeBindings=NativeBindings(input.Scene),GpuTimestamps=timestampRecords};
    }
    private ForwardColorCapture CaptureColor(ForwardFrameInput input,bool preparedAssets=false)
    {
        var recorded=RecordFrame(input,true,preparedAssets);byte[] color=Readback((ulong)_renderWidth*_renderHeight*4);var passTimings=PassTimings(recorded,out var timestampRecords);
        return new((int)_renderWidth,(int)_renderHeight,color,input.Binding,input.Profile,recorded.Graph,passTimings,_prepared.VisibleCount,_prepared.CulledCount,recorded.DrawCalls,recorded.InstanceDrawCalls,Resources(),LastReadbackObservation()!,"vulkan-gpu-color-attachment-readback","Forward color preview only. Shadow drawing/sampling, depth and object ID attachments are retained. Only RGBA8 color is copied into the existing buffer and mapped after the completed fence; diagnostic planes require a full capture.") {ExecutedBarriers=_executedBarriers.ToArray(),GpuTimestamps=timestampRecords};
    }
    private (string Shadow, string Fragment, CompiledRenderGraph Graph)? _defaultPresentationBasis;

    private CompiledRenderGraph FrameGraph(bool colorOnly, bool presenting)
    {
        // The default product has no extra material or local shadow graph inputs.
        // Cache only this immutable variant, including both shader generations.
        bool reuse = presenting && colorOnly && _materialProgramLibrary is null && _activeLocalShadows is null;
        if (reuse && _defaultPresentationBasis is { } prior && prior.Shadow == _shadow.Sha256 &&
            prior.Fragment == _fragment.Sha256) return prior.Graph;
        var graph = _defaultFxaaShaderPath is not null ? DefaultFxaaGraph(colorOnly) :
            colorOnly ? RenderGraphCompiler.ForwardPreview(_shadow.Sha256, _fragment.Sha256) :
                RenderGraphCompiler.Forward(_shadow.Sha256, _fragment.Sha256);
        graph = graph with { Resources = graph.Resources.Select(resource => resource.Kind == "depth"
            ? resource with { Format = _depthFormat == Format.D32Sfloat ? "D32_SFLOAT" : "D16_UNORM" }
            : resource).ToArray() };
        graph = AddLocalShadowGraph(AddMaterialProgramGraphInputs(graph), RenderGraphCapacity.Standard);
        if (reuse) _defaultPresentationBasis = (_shadow.Sha256, _fragment.Sha256, graph);
        return graph;
    }

    private sealed record FrameRecording(CompiledRenderGraph Graph,double[] CpuRecordMilliseconds,uint ShadowSize,int DrawCalls,int InstanceDrawCalls);
    private FrameRecording RecordFrame(ForwardFrameInput input,bool colorOnly,bool preparedAssets=false,bool gpuOnly=false, SharedGpuPublication? publication=null)
    {
        Own();
        if(_pipelineSettings is not null)throw new RenderContractException("PIPELINE_CAPTURE_REQUIRED", $"configured render={_pipelineSettings.RenderWidth}x{_pipelineSettings.RenderHeight}, output={_pipelineSettings.OutputWidth}x{_pipelineSettings.OutputHeight}; use CapturePipeline(input) returning PipelineFrameCapture (OutputWidth, OutputHeight, ColorRgba); Capture/CapturePreview require CreateDefault(paths).");
        if(!preparedAssets)
        {
            ForwardFrameValidation.Validate(input);
            ValidateSceneCapacity(input.Scene);
        }
        if (!gpuOnly) EnsureForwardReadbackCapacity();
        ValidateRenderViews(input.Scene);
        ValidateUiOverlay(input.Overlay);ValidateMaterialPrograms(input.Scene);
        Wait();if(_recordingGpuFrame is null)PrepareSceneEnvironment(input.Scene);if(_recordingGpuFrame is null)PrepareUiOverlay(input.Overlay);if(!preparedAssets){foreach(var mesh in input.Scene.Meshes)EnsureMesh(mesh);foreach(var material in input.Scene.Materials)EnsureMaterial(material);}else if(_recordingGpuFrame is not null){foreach(var material in input.Scene.Materials)EnsureMaterial(material);}
        PrepareGpuSkinning(input);
        PrepareForwardSceneLighting(input.Scene);
        PrepareForwardRasterPipelines(input);
        // Every attachment is cleared after the previous completed fence. Its contents can be discarded from Undefined even when the preceding frame used the other readback mode.
        _pipelineInstanceSelection = null;
        uint shadowSize=input.Profile=="Desktop"?512u:128u;var shadowTarget=_shadows[shadowSize];_prepared.Extract(input.Scene,ForwardDisplacementBounds(input.Scene),true,MeshClipBounds);
        var instances=new List<ForwardInstance>();var used=new HashSet<uint>();for(int i=0;i<_prepared.VisibleCount;i++){var instance=_prepared.At(i);instances.Add(instance);used.Add(instance.ObjectId);}foreach(var instance in input.Scene.Instances)if(!used.Contains(instance.ObjectId))instances.Add(instance);
        WriteUniform(input,shadowSize);WriteLocalShadowUniforms(input,shadowTarget);PlanLocalShadowDraws(input,instances);WriteInstances(input.Scene,instances);uint uiCount=WriteUi(input.Ui);ProfileMark("validate-assets-scene-uniforms");
        var graph = FrameGraph(colorOnly, publication.HasValue);
        if (publication.HasValue) graph = PresentationGraph(_presentation!, graph);
        InitializeGpuProfileDetails();
        var cpu=new double[graph.Passes.Length];int draws=0,instanceDraws=0;_executedBarriers.Clear();_frameCopies.Clear();if(_recordingGpuFrame is{} recording)recording.Prepared=FrameTimingClock();Begin(gpuInterval: gpuOnly);if(_recordingGpuFrame is null&&_queries.Handle!=0)_vk.CmdResetQueryPool(_command,_queries,0,(uint)(graph.Passes.Length*2));
        ResetGpuProfileDrawQueries();
        BeginGpuIntervalPasses();
        for(int p=0;p<graph.Passes.Length;p++)
        {
            string pass=graph.Passes[p].Id;if(gpuOnly&&pass is "readback-pass" or "host-pass")continue;if(RecorderOwnsWholeFrame&&pass is "shadow-pass" or "forward-pass" or "forward-fxaa-pass" or "forward-fxaa-copy")continue;var watch=Stopwatch.StartNew();if(_recordingGpuFrame is null&&_queries.Handle!=0)_vk.CmdWriteTimestamp(_command,PipelineStageFlags.TopOfPipeBit,_queries,(uint)(p*2));
            foreach(var barrier in graph.Barriers.Where(barrier=>barrier.BeforePass==pass))
                if (!publication.HasValue || barrier.ResourceId != "output") Apply(barrier,shadowTarget);
            switch(pass)
            {
                case "shadow-pass":RecordShadow(input,shadowTarget,instances);RecordLocalShadows(input,instances);break;
                case "forward-pass":
                    RecordMainForward(input,shadowTarget,instances,uiCount,ref draws,ref instanceDraws);
                    break;
                case FilterPass: DrawPresentation(pass, publication!.Value, input, ref draws); break;
                case "forward-fxaa-pass":RecordDefaultFxaa();break;
                case "forward-fxaa-copy":CopyDefaultFxaa();break;
                case "readback-pass":RecordReadback(shadowTarget,colorOnly);break;
            }
            if(_recordingGpuFrame is null&&_queries.Handle!=0)_vk.CmdWriteTimestamp(_command,PipelineStageFlags.BottomOfPipeBit,_queries,(uint)(p*2+1));cpu[p]=watch.Elapsed.TotalMilliseconds;
        }
        if(gpuOnly&&!publication.HasValue&&!RecorderOwnsWholeFrame&&_defaultFxaaOutput is {} fxaaOutput)Transition(fxaaOutput,ImageLayout.TransferDstOptimal,ImageLayout.ColorAttachmentOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.ColorAttachmentOutputBit,AccessFlags.TransferWriteBit,AccessFlags.ColorAttachmentReadBit|AccessFlags.ColorAttachmentWriteBit);
        var output=RecorderOwnsWholeFrame?_color:_defaultFxaaOutput??_color;
        RecordFrameRecorder(output,gpuOnly);
        ProfileMark("graph-command-record");
        if (publication is { } shared)
        {
            if (input.Overlay is { Quads.Count: > 0 } uiLayer)
                draws += ExecuteUiOverlay(uiLayer, shared.Slot.Attachment!, ImageLayout.ColorAttachmentOptimal, null, shared);
            else
            {
                ReleasePresentation(shared);
                SubmitSharedGpuPublication(shared);
            }
            if (_recordingGpuFrame is { } local)
            {
                var active = input.Scene.Materials.Select(m => m.Id).ToArray();
                local.Finish = () => _activeMaterialIds = active;
            }
            else
            {
                if (_gpuProfileActive) ProfileGpuPasses(graph, cpu, _queries);
                _activeMaterialIds = input.Scene.Materials.Select(m => m.Id).ToArray();
            }
        }
        else if(_recordingGpuFrame is{} frame)
        {
            if(input.Overlay is {Quads.Count:>0} overlay)draws+=ExecuteUiOverlay(overlay,output,ImageLayout.ColorAttachmentOptimal,null,frame.Publication);
            else{RecordSharedGpuPublication(frame.Publication,output.Handle,output.Width,output.Height,ImageLayout.ColorAttachmentOptimal);SubmitSharedGpuPublication(frame.Publication);}
            var active=input.Scene.Materials.Select(m=>m.Id).ToArray();frame.Finish=()=>_activeMaterialIds=active;
        }
        else
        {
            Submit();CompleteSynchronousFrameRecorder();draws+=ExecuteUiOverlay(input.Overlay,output,gpuOnly?ImageLayout.ColorAttachmentOptimal:ImageLayout.TransferSrcOptimal,gpuOnly?null:_readback);ProfileMark("draw-submit-and-fence");if(gpuOnly)ProfileGpuPasses(graph,cpu,_queries);_activeMaterialIds=input.Scene.Materials.Select(m=>m.Id).ToArray();
        }
        return new(graph,cpu,shadowSize,draws,instanceDraws);
    }
    private ForwardPassTiming[] PassTimings(FrameRecording recorded,out ForwardGpuTimestamp[] timestampRecords)
    {
        double?[] timings=GpuTimings(recorded.Graph,out timestampRecords);return recorded.Graph.Passes.Select((pass,index)=>new ForwardPassTiming(pass.Id,recorded.CpuRecordMilliseconds[index],timings[index],timings[index] is null?"Queue timestamp support or query results unavailable; CPU record time is separate.":null)).ToArray();
    }
    private void WriteUniform(ForwardFrameInput input,uint shadowSize)
    {
        PackFrameUniform(input, shadowSize, _uniformBytes, _renderWidth, _renderHeight);
        UploadFrameUniform(_uniformBytes);
    }
    private void PackFrameUniform(ForwardFrameInput input, uint shadowSize, Span<byte> bytes, uint width, uint height)
    {
        // Bytes 208..223 (render view values) exist only in colour-pass frames; shadow frames copy the first 208.
        var c = input.Scene.Camera;
        // Main and offscreen views share the selected depth precision, even for raw and nearest reads.
        if (_depthFormat != Format.D32Sfloat && c.ThreeDepthType is { } depthType)
            throw new RenderContractException("THREE_DEPTH_FORMAT_UNSUPPORTED",
                $"DepthTexture({depthType}Type) requires D32_SFLOAT on this renderer. The selected depth format is {_depthFormat}.")
                { Hint = "Use a device supporting D32_SFLOAT depth attachment, sampling and transfer source." };
        Span<float> data=MemoryMarshal.Cast<byte,float>(bytes);
        if (bytes.Length >= ForwardLayout.ViewFrameBytes) Vector(data, 52, c.ThreeCamera?.Projection ?? c.ViewMaterialValues);
        // Three's per-view color camera uses the light matrix slots and the four
        // colour-pass extension values. Local shadow slices pack their own frame.
        Matrix(data,0,c.ViewProjection);Matrix(data,16,c.ThreeCamera?.View ?? c.LightViewProjection);
        if (c.ThreeCamera?.OrthographicOffset is { } offset)
        {
            // The three homogeneous components of a rigid view's basis are zero.
            // Carry the off-center projection translation and its lens kind there.
            data[19] = offset.X;
            data[23] = offset.Y;
            data[27] = 1;
        }
        else if (c.ThreeCamera?.PerspectiveOffset is { } lens)
        {
            // Perspective off-center terms (projection M31, M32) in the same slots; the lens kind stays 0.
            data[19] = lens.X;
            data[23] = lens.Y;
        }
        if (bytes.Length >= ForwardLayout.ThreeColorFrameBytes)
        {
            var view = c.ThreeCamera?.View ?? c.LightViewProjection;
            view.M14 = view.M24 = view.M34 = 0;
            bool ortho = data[27] != 0;
            var projection = new Matrix4x4(data[52], 0, 0, 0, 0, data[53], 0, 0,
                ortho ? 0 : data[19], ortho ? 0 : data[23], data[54], data[27] - 1, ortho ? data[19] : 0, ortho ? data[23] : 0, data[55], data[27]);
            Matrix(data, ForwardLayout.ViewFrameBytes / sizeof(float), view * projection);
        }
        if (bytes.Length == ForwardLayout.ThreeRasterFrameBytes)
            Vector(data, ForwardLayout.ThreeColorFrameBytes / sizeof(float),
                new(height, 2 * c.JitterPixels.X / width, 2 * c.JitterPixels.Y / height, width));
        // Perspective Three screen passes use the negative flag. Existing shaders
        // only test for a positive orthographic flag, and the frame layout stays fixed.
        Vector(data,32,new(c.Eye,c.Exposure));Vector(data,36,new(c.ViewDirection,c.Orthographic?1:c.ThreeDisplay?-1:0));Vector(data,40,new(Vector3.Normalize(c.DirectionToLight),c.LightIntensity));Vector(data,44,new(c.LightColor,c.Ambient));Vector(data,48,new(input.ShadowEnabled?1:0,shadowSize,input.Scene.GpuGrassWindTick is{} tick?RenderGrassWind.Seconds(tick):input.Profile=="Desktop"?3:1,.001f));
    }
    private InstancePackingSnapshot? WriteInstances(ForwardScene scene,List<ForwardInstance> instances, bool shareWithViews = false,
        PipelineInstanceSelection? selection = null, ForwardAttributeLayout?[]? attributeLayouts = null)
    {
        using var preparation = RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.ForwardInstancePacking);
        PrepareAttributeUploads(scene, instances, shareWithViews, selection, attributeLayouts ?? SceneAttributeLayouts(scene));
        bool partial = selection?.HasBatch ?? instances.Any(instance => instance.BatchInstance);
        EnsureSceneBufferCapacity(scene, instances.Count, retainedBatch: partial && scene.RetainedVersion is not null);
        var scratch = _transformScratch;
        _transformScratch = null;
        // This renderer owns the staging bytes. No additional view can reuse them
        // between these writes. Never issue a packing/asset receipt for mutable scratch.
        if (!shareWithViews && !HasAdditionalViews(scene.Views) && _activeAttributeOffsets.Length == 0 &&
            selection?.TransformSlots is { } slots && scene.RetainedVersion is { } delta &&
            ReferenceEquals(delta.LayoutRows, scene.Instances)
#if SHADER_DEVELOPMENT_WORKER
            && !_developmentBorrowedBuffers.Contains(_instances)
#endif
            )
        {
            var staging = _instanceBytes.AsSpan(0, instances.Count * 160);
            _retainedInstancePacking = null;
            _uploadedInstancePayload = null;
            if (scratch is not null && (ReferenceEquals(scratch.Version, delta.Previous) ||
                ReferenceEquals(scratch.Version, delta.Identity)) &&
                ReferenceEquals(scratch.Slots, slots) && ReferenceEquals(scratch.Staging, _instanceBytes) &&
                ReferenceEquals(scratch.Buffer, _instances) && (_recordingGpuFrame is null || RecordingLocalFrame) &&
                SamePackingMaterials(scratch.Materials, scene.Materials))
            {
                if (ReferenceEquals(scratch.Version, delta.Identity))
                {
                    _transformScratch = scratch;
                    _cpuInstancePackReuses++;
                    _cpuInstanceUploadReuses++;
                    return null;
                }
                // Local slots snapshot each range at Write and copy it on the same
                // queue after the previous draw. A rejected recording invalidates
                // the scratch receipt in SubmitGpuFrame.
                for (int i = 0; i < delta.RowChanges.Length;)
                {
                    int first = slots[delta.RowChanges[i]];
                    int end = first;
                    do
                    {
                        int index = delta.RowChanges[i++];
                        PackForwardInstance(scene, scene.Instances[index], staging.Slice(end++ * 160, 160));
                    }
                    while (i < delta.RowChanges.Length && slots[delta.RowChanges[i]] == end);
                    int length = (end - first) * 160;
                    Write(_instances, staging.Slice(first * 160, length), (ulong)(first * 160));
                    _cpuInstanceUploads++;
                    _cpuInstanceUploadBytes += length;
                }
                _cpuInstanceRowsPacked += delta.RowChanges.Length;
            }
            else
            {
                PackForwardInstances(scene, instances, staging);
                _cpuInstanceRowsPacked += instances.Count;
                Write(_instances, staging);
                _cpuInstanceUploads++;
                _cpuInstanceUploadBytes += staging.Length;
            }
            _cpuInstancePacks++;
            if (_recordingGpuFrame is null || RecordingLocalFrame)
                _transformScratch = new(delta.Identity, slots, _instances, _instanceBytes, scene.Materials);
            return null;
        }
        var retained = selection is null ? null : PreviousRetainedPacking(scene);
        var reused = retained is { } candidate && ReferenceEquals(candidate.Order, selection!.Order) &&
            (ReferenceEquals(candidate.Scene.Instances, scene.Instances) || scene.RetainedVersion?.TransformsOnly != true) &&
            _instancePackingSnapshots.Contains(candidate.Snapshot) ? candidate.Snapshot : null;
        if (reused is not null) _cpuInstancePackReuses++;
        else if (retained is null) reused = ReuseInstancePacking(scene, instances);
        if (reused is not null)
        {
            if (selection is not null) RememberRetainedPacking(scene, selection.Order, reused);
            UploadInstances(reused.Bytes, partial);
            return reused;
        }
        _cpuInstancePacks++;
        var bytes=_instanceBytes.AsSpan(0,instances.Count*160);
        var storage = TakePackingStorage(instances.Count);
        InstancePackingKey[]? keys = null;
        if (retained is { } packing && packing.Snapshot.TryGetRows(out var retainedRows))
            keys = ReorderRetainedPacking(scene, instances, bytes, packing, retainedRows, storage);
        else PackMainInstances(scene, instances, bytes, partial);
        for (int i = 0; i < _activeAttributeOffsets.Length; i++)
        {
            var offsets = _activeAttributeOffsets[i];
            MemoryMarshal.Write(_instanceBytes.AsSpan(i * 160 + 148, 12), in offsets);
        }
        if (_legacyCpuPreparation)
        {
            Write(_instances, bytes); _cpuInstanceUploads++; _cpuInstanceUploadBytes += bytes.Length;
            return shareWithViews && _activeAttributeOffsets.Length != 0
                ? RememberInstancePacking(scene, instances, bytes) : null;
        }
        var snapshot = RememberInstancePacking(scene, instances, bytes, keys, storage);
        if (selection is not null) RememberRetainedPacking(scene, selection.Order, snapshot);
        UploadInstances(snapshot.Bytes, partial);
        return snapshot;
    }
    private static void PackForwardInstances(ForwardScene scene, IReadOnlyList<ForwardInstance> instances, Span<byte> bytes)
    {
        bytes.Clear();
        for (int i = 0; i < instances.Count; i++)
            PackForwardInstance(scene, instances[i], bytes.Slice(i * 160, 160));
    }

    private void PackMainInstances(ForwardScene scene, List<ForwardInstance> instances, Span<byte> bytes, bool hasBatch)
    {
        if (_legacyCpuPreparation || _instancePackingSnapshots.Count == 0 ||
            !hasBatch ||
            !_instancePackingSnapshots[0].TryGetRows(out var previousRows))
        {
            PackForwardInstances(scene, instances, bytes);
            _cpuInstanceRowsPacked += instances.Count;
            return;
        }

        var previous = _instancePackingSnapshots[0];
        bytes.Clear();
        for (int i = 0; i < instances.Count; i++)
        {
            ForwardInstance instance = instances[i];
            var row = bytes.Slice(i * 160, 160);
            if (instance.BatchInstance && previousRows.TryGetValue(instance.ObjectId, out int index))
            {
                var key = InstanceKey(scene, instance);
                if (SameInstanceKey(ref key, previous.Keys.AsSpan(index, 1)))
                {
                    // Attribute offsets follow the current frame layout and are written after this copy.
                    previous.Bytes.AsSpan(index * 160, 148).CopyTo(row);
                    continue;
                }
            }
            PackForwardInstance(scene, instance, row);
            _cpuInstanceRowsPacked++;
        }
    }

    private static void PackForwardInstance(ForwardScene scene, ForwardInstance instance, Span<byte> row)
    {
        var data = MemoryMarshal.Cast<byte, float>(row);
        Matrix(data, 0, instance.World);
        Matrix4x4 normal;
        if (instance.RetainedGeometry is { } retained) normal = retained.Normal(instance.ObjectId);
        else
        {
            Matrix4x4.Invert(instance.World, out var inverse);
            normal = Matrix4x4.Transpose(inverse);
        }
        var mask = instance.LodCrossfade?.DrawMask ?? Vector2.Zero;
        Vector(data, 16, new(normal.M11, normal.M12, normal.M13, mask.X));
        Vector(data, 20, new(normal.M21, normal.M22, normal.M23, mask.Y));
        Vector(data, 24, new(normal.M31, normal.M32, normal.M33, instance.GpuGrassWind ? 1 : 0));
        var material = scene.Materials[instance.MaterialIndex];
        Vector(data, 28, InstanceFactor(material, instance));
        Vector(data, 32, InstanceMaterialParameters(material));
        BinaryPrimitives.WriteUInt32LittleEndian(row[144..], instance.ObjectId);
    }
    private static void Vector(Span<float> data,int index,Vector4 vector){data[index]=vector.X;data[index+1]=vector.Y;data[index+2]=vector.Z;data[index+3]=vector.W;}
    private static void Matrix(Span<float> data,int index,Matrix4x4 m){Vector(data,index,new(m.M11,m.M12,m.M13,m.M14));Vector(data,index+4,new(m.M21,m.M22,m.M23,m.M24));Vector(data,index+8,new(m.M31,m.M32,m.M33,m.M34));Vector(data,index+12,new(m.M41,m.M42,m.M43,m.M44));}
    private uint WriteUi(UiQuad[] quads)
    {
        EnsureUiBufferCapacity(quads.Length); int vertex=0;foreach(var q in quads){Vector2[] positions=[new(q.X,q.Y),new(q.X+q.Width,q.Y),new(q.X+q.Width,q.Y+q.Height),new(q.X,q.Y),new(q.X+q.Width,q.Y+q.Height),new(q.X,q.Y+q.Height)];foreach(var p in positions){Span<float> data=MemoryMarshal.Cast<byte,float>(_uiBytes.AsSpan(vertex++*24,24));data[0]=2*p.X-1;data[1]=2*p.Y-1;Vector(data,2,q.ColorLinear);}}if(vertex>0)Write(_ui,_uiBytes.AsSpan(0,vertex*24));return (uint)vertex;
    }
    private void Viewport(uint size)=>Viewport(size,size);
    private void Viewport(uint width,uint height){var viewport=new Viewport(_sampleOffset.X,_sampleOffset.Y,width,height,0,1);var scissor=new Rect2D(new(0,0),new(width,height));_vk.CmdSetViewport(_command,0,1,in viewport);_vk.CmdSetScissor(_command,0,1,in scissor);}
    private bool OutsideShadowMap(ForwardScene scene, ForwardInstance instance, Matrix4x4 projection,
        Dictionary<RetainedInstanceSet.GeometryReceipt, bool>? retained = null)
    {
        var mesh = scene.Meshes[instance.ShadowMeshIndex];
        var world = instance.World;
        if (instance.DisableFrustumCulling || instance.GpuGrassWind || instance.LodCrossfade is not null
            || mesh.UsesGpuDeformation || HasGeneratedGeometry
            || world.M14 != 0 || world.M24 != 0 || world.M34 != 0 || world.M44 != 1
            || MeshClipBounds(mesh) is not { } bounds)
            return false;

        var receipt = instance.ShadowMeshIndex == instance.MeshIndex ? instance.RetainedGeometry : null;
        if (receipt is not null && retained?.TryGetValue(receipt, out bool groupOutside) == true && groupOutside) return true;
        var material = scene.Materials[instance.ShadowMaterialIndex];
        var package = _materials[material.Id].Program?.Package ?? _defaultMaterialPackage;
        if (material.CullWithVertexDisplacement && package?.Vertex.DisplacementBound is { } displacement)
        {
            // The declared radius is in mesh units, before world scaling or shear.
            // A retained group's rigid bounds do not contain that expanded geometry.
            if (retained is not null && receipt is not null && !retained.ContainsKey(receipt))
            {
                bool excluded = receipt.ExpandedBounds(displacement) is { } expandedGroup &&
                    expandedGroup.TryProject(projection, out var groupClip) && groupClip.OutsideSides;
                retained.Add(receipt, excluded);
                if (excluded) return true;
            }
            return bounds.Expanded(displacement).TryProject(world, out var expandedWorld)
                && expandedWorld.TryProject(projection, out var expandedClip) && expandedClip.OutsideSides;
        }
        if (package is null || !RenderGrassPopulation.IsIdentityVertex(package.Vertex)) return false;

        // Shadow shaders evaluate the world transform and light transform separately.
        // Keep the full light-depth range and reject only wholly outside a side of
        // the actual caster projection, which already includes cascade padding.
        if (retained is not null && receipt is { Bounds: { } group } && !retained.ContainsKey(receipt))
        {
            bool excluded = group.TryProject(projection, out var groupClip) && groupClip.OutsideSides;
            retained.Add(receipt, excluded);
            if (excluded) return true;
        }
        return bounds.TryProject(world, out var worldBounds)
            && worldBounds.TryProject(projection, out var clip) && clip.OutsideSides;
    }
    private void RecordShadow(ForwardFrameInput input,ShadowTarget target,List<ForwardInstance> instances,uint? extent=null,
        string? lightId = null, int face = 0, RenderDirectionalShadow? layered = null, uint layerMask = uint.MaxValue, string? update = null, uint? extentHeight = null)
    {
        uint size=extent??target.Image.Width, height=extentHeight??size;
        bool profileScene = RecordShadowWork;
        int timing = ProfileSceneWork && ProfileViewTimings
            ? BeginGpuProfileDetail($"shadow/{lightId ?? "camera"}/{face}") : -1;
        string? workId = RecordingGpuWork ? $"shadow/{lightId ?? "camera"}/{face}" : null;
        int mapWork = workId is null ? -1 : BeginGpuWork(workId);
        int casterDraws = 0, casterInstances = 0, culled = 0, layerExcluded = 0, displacementCulled = 0;
        long casterTriangles = 0;
        int cutoutDraws = 0;
        bool profileWork = profileScene && _gpuProfileWorkRequested;
        Matrix4x4? projection = extent is null ? input.Scene.Camera.LightViewProjection : target.CullingProjection;
        _materialProgramsDrawnShadow.Clear();
        // The empty map still provides initialized depth for the declared readers and captures.
        if (!input.ShadowEnabled && extent is null)
        {
            BeginForwardShadowPass(target, size, height);
            _vk.CmdEndRenderPass(_command);
            if (workId is not null) EndGpuWork(workId, mapWork);
            EndGpuProfileDetail(timing);
            if (profileScene) _gpuProfileShadows.Add(new(lightId, face, size, 0, 0)
            {
                SubmittedTriangles = profileWork ? 0 : null, CutoutDrawCalls = profileWork ? 0 : null
            });
            return;
        }
        DescriptorSet frame=target.Set;
        int BeginDraws()
        {
            BeginForwardShadowPass(target, size, height);
            Viewport(_profileTinyShadowViewport ? 1u : size, _profileTinyShadowViewport ? 1u : height);
            int query = BeginShadowStatistics(lightId, face, size);
            _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, _shadowPipeline);
            DescriptorSet set = target.Set;
            _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _pipelineLayout, 0, 1, in set, 0, null);
            return query;
        }
        bool boundMask = false;
        int boundNamedMaterial = -1;
        bool boundNamedMirrored = false;
        ShadowProgramBinding? namedBinding = null;
        var drawTimings = ProfileShadowDrawTimings && _gpuProfileActive && _gpuProfileDetailQueries.Handle != 0
            ? new ShadowDrawTimings(this, lightId ?? "camera", face) : null;
        bool supportsShadowOptimization = OperatingSystem.IsWindows() && !IsDeferred && (_recordingGpuFrame is null || RecordingLocalFrame);
        bool coverage = _materialProgramLibrary?.UsesCoverageShadowDepth == true ||
            (_defaultMaterialPackage is { } package && package.Manifest.ShadowDepth != ShadowDepthMode.Legacy);
        bool mergeDraws = supportsShadowOptimization && input.Instanced &&
            (_profileMergeShadowInstances || (input.MergeShadowInstances ?? (coverage && input.GroupShadowDraws != false)));
        bool localGeometry = (input.PreferDeviceLocalShadowGeometry || _profileDeviceLocalShadowGeometry) && supportsShadowOptimization;
        bool groupDraws = mergeDraws || (input.GroupShadowDraws ?? (_profileSortShadowDraws || coverage));
        List<ShadowDrawRange>? sortedDraws = groupDraws ? [] : null;
        int statistics = !RecordingLocalFrame || sortedDraws is null ? BeginDraws() : -1;
        Dictionary<RetainedInstanceSet.GeometryReceipt, bool>? retained =
            input.Scene.HasRetainedInstances ? new(ReferenceEqualityComparer.Instance) : null;
        var batches = input.Instanced && layered is null && ReferenceEquals(instances, _pipelineInstances)
            ? _pipelineInstanceSelection?.BatchCasters?.GetOrCreateValue(target) : null;
        batches?.SelectProjection(projection);
        for (int i = 0; i < instances.Count; i++)
        {
            if (!instances[i].CastShadow || input.Scene.Materials[instances[i].MaterialIndex].PbrMaps?.UsesTransmission == true) continue;
            if (layered is not null && (layered.ShadowLayersOf(instances[i]) & layerMask) == 0) { layerExcluded++; continue; }
            var material = input.Scene.Materials[instances[i].ShadowMaterialIndex];
            if (_pipelinePaths?.ColorPipeline?.ViewDependentResources is { Count: > 0 } pending &&
                DeclaredMaterialBinding(material) is { } binding)
            {
                foreach (var (name, field) in binding.Fields)
                {
                    if (!pending.Contains(field.ResourceId)) continue;
                    var caster = _materialProgramLibrary!.Package(binding.ProgramId);
                    if (VertexReadsField(caster, name) ||
                        caster.Manifest.MaskedShadowVersion == 1 && FragmentReadsField(caster, name))
                        throw new RenderContractException("RENDER_VIEW_POST_ORDER",
                            $"Shadow caster {material.Id}/{name} needs {field.ResourceId} before its producing view.");
                }
            }
            if (projection is { } view && OutsideShadowMap(input.Scene, instances[i], view, retained))
            {
                culled++;
                if (profileScene && material.CullWithVertexDisplacement) displacementCulled++;
                continue;
            }
            bool mirrored = UsesMirroredFaces(material, instances[i]);
            int count = 1;
            if (input.Instanced && instances[i].BatchInstance)
            {
                var mesh = input.Scene.Meshes[instances[i].ShadowMeshIndex];
                var batchPackage = batches is null ? null : _materials[material.Id].Program?.Package ?? _defaultMaterialPackage;
                int known = batches?.Count(i, mesh, material, batchPackage) ?? 1;
                count = known;
                while (i + count < instances.Count && instances[i + count].BatchInstance && instances[i + count].CastShadow &&
                    instances[i + count].MeshIndex == instances[i].MeshIndex && instances[i + count].MaterialIndex == instances[i].MaterialIndex &&
                    instances[i + count].RetainedShadow == instances[i].RetainedShadow &&
                    UsesMirroredFaces(material, instances[i + count]) == mirrored &&
                    (layered is null || (layered.ShadowLayersOf(instances[i + count]) & layerMask) != 0) &&
                    (projection is not { } batchView || !OutsideShadowMap(input.Scene, instances[i + count], batchView, retained)))
                    count++;
                if (count > known) batches?.Remember(i, count, mesh, material, batchPackage);
            }
            if (sortedDraws is not null)
                sortedDraws.Add(new(i, count, mirrored, _materials[material.Id].Program?.Id ?? "", instances[i].RetainedShadow));
            else
                RecordShadowDraw(input.Scene, instances[i], i, count, mirrored, frame, drawTimings,
                    ref boundMask, ref boundNamedMaterial, ref boundNamedMirrored, ref namedBinding, mergeDraws, localGeometry);
            if (profileScene) { casterDraws++; casterInstances += count; }
            if (profileWork)
            {
                casterTriangles += (long)(_meshes[input.Scene.Meshes[instances[i].ShadowMeshIndex].Id].IndexCount / 3) * count;
                if (ProfilesCutoutShadow(material)) cutoutDraws++;
            }
            i += count - 1;
        }
        if (sortedDraws is not null)
        {
            SortShadowDraws(sortedDraws, instances);
            static void SortShadowDraws(List<ShadowDrawRange> ranges, List<ForwardInstance> instances)
                => ranges.Sort((a, b) =>
            {
                int order = StringComparer.Ordinal.Compare(a.Program, b.Program);
                if (order != 0) return order;
                order = instances[a.First].MeshIndex.CompareTo(instances[b.First].MeshIndex);
                if (order != 0) return order;
                order = instances[a.First].MaterialIndex.CompareTo(instances[b.First].MaterialIndex);
                if (order != 0) return order;
                order = a.Mirrored.CompareTo(b.Mirrored);
                return order != 0 ? order : a.First.CompareTo(b.First);
            });
            var draws = mergeDraws ? CompactShadowDrawRanges(target, instances, sortedDraws, input.Scene.HasRetainedInstances) : sortedDraws;
            if (RecordingLocalFrame)
            {
                // Compaction may append a transfer. Record it outside the render pass.
                if (_recordingGpuFrame!.Uploads.RecordedCount != _recordingGpuFrame.Uploads.Count) RecordGpuFrameUploads();
                statistics = BeginDraws();
            }
            if (!ReferenceEquals(draws, sortedDraws))
            {
                if (profileScene) casterDraws = draws.Count;
                if (profileWork)
                {
                    cutoutDraws = 0;
                    foreach (var draw in draws)
                        if (ProfilesCutoutShadow(input.Scene.Materials[instances[draw.First].ShadowMaterialIndex])) cutoutDraws++;
                }
            }
            if (supportsShadowOptimization && coverage && mergeDraws && projection is { } lightProjection)
                draws = OrderCoverageShadowDraws(input.Scene, instances, draws, lightProjection);
            foreach (var draw in draws)
                RecordShadowDraw(input.Scene, instances[draw.First], draw.PackedFirst >= 0 ? draw.PackedFirst : draw.First,
                    draw.Count, draw.Mirrored, frame, drawTimings, ref boundMask, ref boundNamedMaterial, ref boundNamedMirrored,
                    ref namedBinding, mergeDraws, localGeometry, draw.PackedFirst >= 0 ? target.MergedInstances : null);
        }
        drawTimings?.End();
        if (statistics >= 0) _vk.CmdEndQuery(_command, _shadowStatisticsPool, (uint)statistics);
        _vk.CmdEndRenderPass(_command);
        if (workId is not null) EndGpuWork(workId, mapWork);
        EndGpuProfileDetail(timing);
        if (profileScene) _gpuProfileShadows.Add(new(lightId, face, size, casterDraws, casterInstances)
        {
            CulledInstances = culled, DisplacementCulledInstances = displacementCulled, LayerExcludedInstances = layerExcluded, Update = update,
            SubmittedTriangles = profileWork ? casterTriangles : null, CutoutDrawCalls = profileWork ? cutoutDraws : null,
            OmittedDrawTimings = drawTimings?.Omitted ?? 0
        });
    }

    private IReadOnlyList<ShadowDrawRange> OrderCoverageShadowDraws(ForwardScene scene,
        List<ForwardInstance> instances, IReadOnlyList<ShadowDrawRange> draws, Matrix4x4 projection)
    {
        if (draws.Count < 2) return draws;
        // Positions only determine submission order. The same depth-only draws still run with
        // the same packed instances, and ties keep the material/mesh order used for compaction.
        return draws.Select(draw =>
        {
            var instance = instances[draw.First];
            var material = scene.Materials[instance.ShadowMaterialIndex];
            Vector4 center = MeshClipBounds(scene.Meshes[instance.ShadowMeshIndex])?.Center ?? new(0, 0, 0, 1);
            var clip = Vector4.Transform(Vector4.Transform(center, instance.World), projection);
            float depth = clip.Z / clip.W;
            int bin = float.IsFinite(depth) && clip.W > 0 ? (int)(Math.Clamp(depth, 0, 1) * 15) : 15;
            return (Draw: draw, Cutout: ProfilesCutoutShadow(material), DepthBin: bin);
        }).OrderBy(draw => draw.Cutout).ThenBy(draw => draw.DepthBin).Select(draw => draw.Draw).ToArray();
    }

    private void BeginForwardShadowPass(ShadowTarget target, uint size, uint height)
    {
        var clear = new ClearValue { DepthStencil = new(1, 0) };
        var pass = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo, RenderPass = _shadowPass, Framebuffer = target.Framebuffer,
            RenderArea = new(new(0, 0), new(size, height)), ClearValueCount = 1, PClearValues = &clear
        };
        _vk.CmdBeginRenderPass(_command, in pass, SubpassContents.Inline);
    }

    private readonly bool _profileSortShadowDraws = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_SORT") == "1";
    private readonly bool _profileForceShadowRebind = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_REBIND") == "1";

    private bool ProfilesCutoutShadow(ForwardMaterial material)
    {
        var program = _materials[material.Id].Program;
        return material.AlphaCutoff is not null || !_profileOpaqueNamedShadow && program?.Package.Manifest.MaskedShadowVersion == 1 ||
            program is null && _defaultMaterialPackage is { } defaultPackage && MaterialShaderAuthoring.IsGlslDiscard(defaultPackage.Fragment);
    }

    private void RecordShadowDraw(ForwardScene scene, ForwardInstance instance, int first, int count, bool mirrored,
        DescriptorSet frame, ShadowDrawTimings? timings, ref bool boundMask, ref int boundNamedMaterial, ref bool boundNamedMirrored,
        ref ShadowProgramBinding? namedBinding, bool shareBindings, bool localGeometry, NativeBuffer? instanceRows = null)
    {
        timings?.Begin(scene, instance, mirrored);
        int materialIndex = instance.ShadowMaterialIndex;
        var material = scene.Materials[materialIndex];
        bool restoreBase = boundMask;
        boundMask = BindSceneEnvironmentMaskShadow(material, frame, mirrored);
        if (!boundMask && (_materialProgramLibrary is not null ||
            _defaultMaterialPackage is { } defaultMask && MaterialShaderAuthoring.IsGlslDiscard(defaultMask.Fragment)))
        {
            if (shareBindings)
            {
                var binding = ResolveShadowProgramBinding(_materials[material.Id], frame, material.RasterState, mirrored);
                if (_profileForceShadowRebind || namedBinding != binding) BindShadowProgram(binding);
                namedBinding = binding;
            }
            else if (_profileForceShadowRebind || boundNamedMaterial != materialIndex || boundNamedMirrored != mirrored)
            {
                BindMaterialProgram(_materials[material.Id], frame, true, raster: material.RasterState, mirrored: mirrored);
                boundNamedMaterial = materialIndex;
                boundNamedMirrored = mirrored;
            }
            if (_materialProgramLibrary is not null) _materialProgramsDrawnShadow.Add(material.Id);
        }
        else
        {
            boundNamedMaterial = -1;
            namedBinding = null;
            if (!boundMask && (restoreBase || material.RasterState != default))
            {
                var pipeline = RasterPipeline(_shadowPipeline, material.RasterState, shadow: true, mirrored: mirrored);
                _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
                _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _pipelineLayout, 0, 1, in frame, 0, null);
                boundMask = material.RasterState != default;
            }
        }
        Draw(scene, instance, first, count, instanceRows: instanceRows, localShadowGeometry: localGeometry,
            meshIndex: instance.RetainedShadow?.MeshIndex);
    }
    private void RecordMainForward(ForwardFrameInput input, ShadowTarget target, List<ForwardInstance> instances,
        uint uiCount, ref int draws, ref int instanceDraws)
    {
        int viewTiming = BeginGpuProfileDetail("view-main");
        BeginGpuWork("view-main", statistics: false);
        int firstDraw = draws;
        BeginRasterWork();
        _recordMainDrawProfile = viewTiming >= 0 && ProfileDrawTimings;
        try { RecordForward(input, target, instances, uiCount, ref draws, ref instanceDraws); }
        finally { _recordMainDrawProfile = false; }
        EndGpuProfileDetail(viewTiming);
        EndGpuWork("view-main", -1);
        EndRasterWork("view-main", draws - firstDraw);
    }

    private void RecordForward(ForwardFrameInput input,ShadowTarget target,List<ForwardInstance> instances,uint uiCount,ref int draws,ref int instanceDraws)
    {
        var threeSequence = input.Scene.Camera.ThreeSequence;
        if (threeSequence is not null && (UsesTransparentLoadPass || _activeSceneReadColor || _activeSceneReadDepth ||
            !input.ThreeDepthPrepass && UseColorDepthPrepass(input, outputViewport: false) || input.Scene.EnvironmentBackground is not null))
            throw new RenderContractException("THREE_TARGET_LOAD_PIPELINE",
                "Ordered Three scene draws require inline Forward color and depth without a separate depth or transparent pass.");
        _boundForwardShadowSets = default;
        var background = input.Scene.Camera.ClearColor ?? new Vector4(.02f, .025f, .04f, 1);
        if (_firstSampleClear is { } firstClear) background = firstClear;
        uint clearCount=_usesSurfaceData?4u:3u;ClearValue* clears=stackalloc ClearValue[7];clears[0]=new(){Color=new ClearColorValue(background.X,background.Y,background.Z,background.W)};clears[1]=new(){Color=new ClearColorValue(0u,0u,0u,0u)};clears[clearCount-1]=new(){DepthStencil=new(1,0)};if(_usesSurfaceData)clears[2]=new(){Color=new ClearColorValue(0f,0f,0f,0f)};
        foreach (var output in _rasterOutputs)
        {
            var clear = output.RasterClear!.Value;
            clears[clearCount++] = new() { Color = new ClearColorValue(clear.X, clear.Y, clear.Z, clear.W) };
        }
        bool depthOnly = RecordingDepthOnlyView;
        if (depthOnly)
        {
            clears[0] = new() { DepthStencil = new(1, 0) };
            clearCount = 1;
        }
        else if (RecordingViewResolve.Enabled)
        {
            // The hardware resolve pass has no object-ID attachment.
            clears[1] = new() { DepthStencil = new(1, 0) };
            clearCount = 2;
            if (RecordingViewResolve.ColorCount > 0)
            {
                clearCount = (uint)RecordingViewResolve.ColorCount + 1;
                for (int i = 1; i < clearCount - 1; i++) clears[i] = clears[0];
                clears[clearCount - 1] = new() { DepthStencil = new(1, 0) };
            }
        }
        uint width = _recordingRenderView is { } view ? (uint)view.Key.Width : _renderWidth;
        uint height = _recordingRenderView is { } targetView ? (uint)targetView.Key.Height : _renderHeight;
        var outputViewport = _recordingOutputViewport;
        bool inlineOverlay = outputViewport is not null && Msaa != RenderMsaaSamples.Disabled;
        var area = outputViewport is null ? new Rect2D(new(0,0), new(width,height)) : VkRect(outputViewport.Scissor);
        var framebuffer = outputViewport is not null ? _forwardFramebuffer : _recordingRenderView?.Framebuffer ?? _forwardFramebuffer;
        var renderPass = outputViewport is not null ? (outputViewport.Overlay ? _overlayForwardPass : _forwardPass) : _recordingRenderView?.Pass ?? _forwardPass;
        if (_mainResolve.Enabled)
        {
            framebuffer = _mainResolveFrames[_mainResolve];
            renderPass = MultisampleViewPass(_mainResolve);
        }
        int setupTiming = _recordMainDrawProfile ? BeginGpuProfileDetail("main-attachments-begin") : -1;
        var pass=new RenderPassBeginInfo{SType=StructureType.RenderPassBeginInfo,RenderPass=renderPass,Framebuffer=framebuffer,RenderArea=area,ClearValueCount=clearCount,PClearValues=clears};
        if (!inlineOverlay) _vk.CmdBeginRenderPass(_command,in pass,SubpassContents.Inline);
        if (_recordingRenderView?.Clear is { } clearPlanes) ClearThreeView(clearPlanes, area);
        EndGpuProfileDetail(setupTiming);
        if (_recordingRenderView?.SkipReason is not null ||
            (_gpuProfileActive && _profileColorExperiment == "empty-view" &&
                (RecordingSeparateView || Msaa == RenderMsaaSamples.Disabled)))
        {
            if (!inlineOverlay) _vk.CmdEndRenderPass(_command);
            return;
        }
        if (outputViewport is null) Viewport(width, height);
        else ApplyOutputViewport(outputViewport);
        if (!RecordingSeparateView && !_mainResolve.Enabled)
            _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, _forwardPipeline);
        DescriptorSet frame=target.Set;_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Graphics,_pipelineLayout,0,1,in frame,0,null);
        _materialProgramsDrawnForward.Clear();
        if (threeSequence is not null)
        {
            bool prepass = input.ThreeDepthPrepass && CanColorDepthPrepass(input, outputViewport is not null);
            bool prepassView = prepass && _recordingRenderView is not null && !depthOnly && input.Scene.Camera.ThreeRenderOrder;
            if (prepass && !prepassView)
                ReportThreeDepthPrepassSkip("ordered scene passes", "explicit Three draw and attachment order");
            RecordThreeScenePasses(input, frame, instances, threeSequence, prepassView, ref draws, ref instanceDraws);
            RecordForwardUi(uiCount, ref draws);
            if (inlineOverlay) return;
            RecordMsaaOutputs(ref draws, ref instanceDraws);
            if (!RecordingSeparateView && !_mainResolve.Enabled) RecordMsaaGuideResolve();
            _vk.CmdEndRenderPass(_command);
            return;
        }
        uint opaqueWidth = width, opaqueHeight = height;
        if (_gpuProfileActive && outputViewport is null)
        {
            if (_profileColorExperiment == "tiny") opaqueWidth = opaqueHeight = 1;
            if (_profileColorExperiment == "half")
            {
                opaqueWidth = Math.Max(1u, width / 2);
                opaqueHeight = Math.Max(1u, height / 2);
            }
            if (opaqueWidth != width || opaqueHeight != height) Viewport(opaqueWidth, opaqueHeight);
        }
        var depthPhase = ColorDepthPhase.Disabled;
        bool mainWork = RecordingGpuWork && _recordingRenderView is null && !_recordingCubeFace && outputViewport is null;
        bool threeDepth = input.ThreeDepthPrepass && CanColorDepthPrepass(input, outputViewport is not null);
        if (!input.ThreeDepthPrepass && UseColorDepthPrepass(input, outputViewport is not null))
        {
            // The enclosing view timestamp includes both phases. Resetting a new
            // timestamp query here would be inside the render pass.
            int depthWork = mainWork ? BeginGpuWork("main-depth-prepass") : -1;
            RecordForwardMaterials(input, target, instances, ForwardMaterialBlend.Opaque, ref draws, ref instanceDraws,
                ColorDepthPhase.Prepass);
            if (mainWork) EndGpuWork("main-depth-prepass", depthWork);
            depthPhase = ColorDepthPhase.Equal;
        }
        int statistics = BeginColorStatistics(opaqueWidth, opaqueHeight);
        int opaqueWork = mainWork ? BeginGpuWork("main-opaque") : -1;
        if (threeDepth) RecordThreeDepthOpaque(input, frame, instances, ref draws, ref instanceDraws);
        else RecordForwardMaterials(input,target,instances,ForwardMaterialBlend.Opaque,ref draws,ref instanceDraws,depthPhase);
        if (mainWork) EndGpuWork("main-opaque", opaqueWork);
        if (statistics >= 0) _vk.CmdEndQuery(_command, _colorStatisticsPool, (uint)statistics);
        if (opaqueWidth != width || opaqueHeight != height) Viewport(width, height);
        int environmentTiming = _recordMainDrawProfile && input.Scene.EnvironmentBackground is not null && _sceneEnvironment is not null
            ? BeginGpuProfileDetail("main-background") : -1;
        int remainderWork = mainWork ? BeginGpuWork("main-background-and-inline") : -1;
        if (!depthOnly) RecordSceneEnvironmentBackground(input.Scene, frame, ref draws);
        _boundForwardShadowSets = default;
        EndGpuProfileDetail(environmentTiming);
        if(!UsesTransparentLoadPass&&!_activeSceneReadColor&&!_activeSceneReadDepth)
        {
            if (input.Scene.Camera.ThreeRenderOrder)
                RecordThreeOrderedTransparency(input, frame, instances, ref draws, ref instanceDraws);
            else
            {
                RecordForwardMaterials(input,target,instances,ForwardMaterialBlend.Premultiplied,ref draws,ref instanceDraws);
                RecordForwardMaterials(input,target,instances,ForwardMaterialBlend.Additive,ref draws,ref instanceDraws);
                if(input.Scene.Materials.Any(m=>RenderSceneTransparency.IsSorted(m.Blend)))
                {
                    // A mixed alpha/additive queue must retain depth order across material and mesh IDs.
                    var visible=instances.Take(ForwardGeometryVisibleCount).ToDictionary(i=>i.ObjectId);
                    foreach(var instance in RenderSceneTransparency.Sort(input.Scene))
                    {
                        if(!visible.ContainsKey(instance.ObjectId))continue;
                        int index=instances.FindIndex(i=>i.ObjectId==instance.ObjectId);
                        Pipeline currentPipeline = default;
                        DrawForwardMaterial(input.Scene, frame, instance, index, 1, ref currentPipeline, ref draws, recordProgram: false);
                    }
                }
            }
            int uiTiming = _recordMainDrawProfile && uiCount > 0 ? BeginGpuProfileDetail("main-inline-ui") : -1;
            RecordForwardUi(uiCount,ref draws);
            EndGpuProfileDetail(uiTiming);
        }
        if (inlineOverlay) return;
        RecordMsaaOutputs(ref draws, ref instanceDraws);
        int resolveTiming = _recordMainDrawProfile && Msaa != RenderMsaaSamples.Disabled
            ? BeginGpuProfileDetail("main-msaa-guide-resolve") : -1;
        if (mainWork) EndGpuWork("main-background-and-inline", remainderWork);
        if (!RecordingSeparateView && !_mainResolve.Enabled) RecordMsaaGuideResolve(mainWork);
        EndGpuProfileDetail(resolveTiming);
        if (outputViewport is not null && UsesForwardTaa) ExcludeOutputViewportFromTaa(outputViewport);
        int finishTiming = _recordMainDrawProfile ? BeginGpuProfileDetail("main-attachments-end") : -1;
        _vk.CmdEndRenderPass(_command);
        EndGpuProfileDetail(finishTiming);
    }

    private void RecordThreeScenePasses(ForwardFrameInput input, DescriptorSet frame, List<ForwardInstance> instances,
        ThreeRasterSequence sequence, bool prepassView, ref int draws, ref int instanceDraws)
    {
        var scene = input.Scene;
        int visible = ForwardGeometryVisibleCount;
        for (int layer = 0; layer < sequence.Masks.Length; layer++)
        {
            uint mask = sequence.Masks[layer];
            if (sequence.Clears?[layer] is { } clear)
                ClearThreeView(clear, new Rect2D(default, new(_renderWidth, _renderHeight)));
            Pipeline current = default;
            if (scene.Camera.ThreeRenderOrder)
            {
                // Never prefill across a scene boundary, even on the same target.
                var ranges = ThreeOrderedOpaqueRanges(input, instances, sequence, mask);
                if (prepassView) RecordThreeDepthOpaque(input, frame, instances, ref draws, ref instanceDraws, ranges);
                else foreach (var range in ranges)
                {
                    DrawForwardMaterial(scene, frame, instances[range.Offset], range.Offset, range.Count, ref current, ref draws);
                    if (range.Count > 1) instanceDraws++;
                }
                RecordThreeOrderedTransparency(input, frame, instances, ref draws, ref instanceDraws, sequence, mask);
                continue;
            }
            _orderedPremultiplied.Clear();
            for (int i = 0; i < visible;)
            {
                var instance = instances[i];
                if (!sequence.Includes(mask, instance)) { i++; continue; }
                var material = scene.Materials[instance.MaterialIndex];
                if (material.Blend != ForwardMaterialBlend.Opaque)
                {
                    var batch = instance.TransparentBatch;
                    _orderedPremultiplied.Add((i++, 0, 0, TransparentDepth(scene.Camera, batch?.SortPosition ?? instance.World.Translation),
                        batch?.FirstObjectId ?? instance.ObjectId, instance.ObjectId));
                    continue;
                }
                int count = 1;
                bool mirrored = UsesMirroredFaces(material, instance);
                if (input.Instanced)
                    while (i + count < visible)
                    {
                        var next = instances[i + count];
                        if (next.MeshIndex != instance.MeshIndex || next.MaterialIndex != instance.MaterialIndex ||
                            next.ReceiveShadow != instance.ReceiveShadow || !sequence.Includes(mask, next) ||
                            UsesMirroredFaces(material, next) != mirrored) break;
                        count++;
                    }
                DrawForwardMaterial(scene, frame, instance, i, count, ref current, ref draws);
                if (count > 1) instanceDraws++;
                i += count;
            }
            // Each Three render call finishes its own transparent queue before the next
            // scene draws into these same attachments.
            SortTransparentQueue();
            DrawTransparentQueue(input, frame, instances, namedAuthorOrder: false, mergeAuthorRows: false,
                ref current, ref draws, ref instanceDraws);
        }
    }

    private void RecordThreeOrderedTransparency(ForwardFrameInput input, DescriptorSet frame, List<ForwardInstance> instances,
        ref int draws, ref int instanceDraws, ThreeRasterSequence? sequence = null, uint mask = 0)
    {
        var scene = input.Scene;
        _orderedPremultiplied.Clear();
        _transparentBatchDeclarations.Clear();
        bool namedAuthorOrder = sequence is null && _materialProgramLibrary is { IsAuthorComposition: true };
        var plan = sequence is null ? TransparentCandidates(scene, instances) : null;
        var offsets = plan?.TransparentOffsets;
        if (offsets is { Count: 0 }) return;
        Dictionary<uint, int>? declarations = null;
        if (namedAuthorOrder)
        {
            declarations = plan?.Declarations ?? new(scene.Instances.Length);
            if (declarations.Count != scene.Instances.Length)
            {
                declarations.Clear();
                for (int i = 0; i < scene.Instances.Length; i++)
                    declarations.Add(scene.Instances[i].ObjectId, i);
            }
            if (plan is not null) plan.Declarations = declarations;
        }
        int count = offsets?.Count ?? ForwardGeometryVisibleCount;
        for (int row = 0; row < count; row++)
        {
            int i = offsets is null ? row : offsets[row];
            var instance = instances[i];
            if (sequence is not null && !sequence.Includes(mask, instance)) continue;
            var material = scene.Materials[instance.MaterialIndex];
            if (material.Blend == ForwardMaterialBlend.Opaque || material.PbrMaps?.UsesTransmission == true) continue;
            var batch = instance.TransparentBatch;
            int queue = 0;
            double depth;
            if (sequence is not null || batch is not null)
                depth = TransparentDepth(scene.Camera, batch?.SortPosition ?? instance.World.Translation);
            else if (RenderSceneTransparency.IsSorted(material.Blend))
            {
                queue = 2;
                depth = -RenderSceneTransparency.Depth(scene, instance);
            }
            else if (!instance.BatchInstance && material.RasterState.SortBackToFront)
            {
                var center = MeshClipBounds(scene.Meshes[instance.MeshIndex])?.Center ?? new(0, 0, 0, 1);
                var world = Vector4.Transform(center, instance.World);
                depth = TransparentDepth(scene.Camera, new(world.X, world.Y, world.Z));
            }
            else
            {
                queue = material.Blend == ForwardMaterialBlend.Additive ? 1 : 0;
                depth = 0;
            }
            long declaration;
            if (sequence is not null || queue == 2) declaration = batch?.FirstObjectId ?? instance.ObjectId;
            else
            {
                int index = queue == 0 && declarations is not null ? declarations[instance.ObjectId] : i;
                if (batch is not null)
                {
                    _transparentBatchDeclarations.TryAdd(batch.FirstObjectId, index);
                    index = _transparentBatchDeclarations[batch.FirstObjectId];
                }
                declaration = index;
            }
            _orderedPremultiplied.Add((i, instance.RenderOrder, queue, depth, declaration, instance.ObjectId));
        }
        SortTransparentQueue();
        Pipeline current = default;
        DrawTransparentQueue(input, frame, instances, namedAuthorOrder: false, mergeAuthorRows: false,
            ref current, ref draws, ref instanceDraws);
    }

    private static bool HasForwardRenderOrder(ForwardScene scene, ForwardMaterialBlend blend)
    {
        foreach (var instance in scene.Instances)
        {
            if (scene.Camera.ThreeRenderOrder)
            {
                if (instance.RenderOrder != 0 && scene.Materials[instance.MaterialIndex].Blend == blend) return true;
            }
            else if ((instance.RenderOrder != 0 &&
                (blend == ForwardMaterialBlend.Premultiplied || !instance.BatchInstance ||
                 !scene.Materials[instance.MaterialIndex].AuthorOrderedPremultiplied)) ||
                (blend == ForwardMaterialBlend.Premultiplied && instance.TransparentBatch is not null)) return true;
        }
        return false;
    }

    private int ForwardMaterialInstances(ForwardFrameInput input, List<ForwardInstance> instances, int index)
    {
        var first = instances[index];
        var material = input.Scene.Materials[first.MaterialIndex];
        bool mirrored = UsesMirroredFaces(material, first);
        int end = index + 1;
        if (input.Instanced)
            while (end < ForwardGeometryVisibleCount && instances[end].MeshIndex == first.MeshIndex &&
                instances[end].MaterialIndex == first.MaterialIndex && UsesMirroredFaces(material, instances[end]) == mirrored &&
                instances[end].ReceiveShadow == first.ReceiveShadow) end++;
        return end - index;
    }

    private readonly HashSet<(string Material, string Reason)> _reportedThreeInstanceSplits = [];

    private void ReportThreeInstanceSplit(ForwardMaterial material, string reason)
    {
        if (_reportedThreeInstanceSplits.Add((material.Id, reason)))
            Console.WriteLine($"THREE_INSTANCED_MESH_SPLIT: '{material.Id}' uses separate draws ({reason}).");
    }

    private List<OpaqueDrawRange> ThreeOrderedOpaqueRanges(ForwardFrameInput input, List<ForwardInstance> instances,
        ThreeRasterSequence? sequence = null, uint mask = 0, List<OpaqueDrawRange>? destination = null)
    {
        var ranges = destination ?? _rangeScratch;
        ranges.Clear();
        int visible = ForwardGeometryVisibleCount;
        for (int offset = 0; offset < visible;)
        {
            var first = instances[offset];
            var material = input.Scene.Materials[first.MaterialIndex];
            if (material.Blend != ForwardMaterialBlend.Opaque ||
                (sequence is null ? material.PbrMaps?.UsesTransmission == true : !sequence.Includes(mask, first)))
            {
                offset++;
                continue;
            }

            int end = offset + 1;
            if (input.Instanced && first.BatchInstance)
            {
                bool mirrored = UsesMirroredFaces(material, first);
                while (end < visible)
                {
                    var row = instances[end];
                    if (!row.BatchInstance || row.MeshIndex != first.MeshIndex || row.MaterialIndex != first.MaterialIndex) break;
                    string? reason = ThreeInstanceSplitReason(material, first, row, mirrored, sequence, mask);
                    if (reason is not null)
                    {
                        ReportThreeInstanceSplit(material, reason);
                        break;
                    }
                    end++;
                }
            }
            ranges.Add(new(offset, end - offset, first.RenderOrder));
            offset = end;
        }

        // Preserve the former stable row sort, including equal-depth ties. Every range
        // represents consecutive packed rows with the same render priority.
        ranges.Sort(CompareOpaqueRanges);
        return ranges;
    }

    private static int CompareOpaqueRanges(OpaqueDrawRange a, OpaqueDrawRange b)
    {
        int order = a.RenderOrder.CompareTo(b.RenderOrder);
        return order != 0 ? order : a.Offset.CompareTo(b.Offset);
    }

    private static string? ThreeInstanceSplitReason(ForwardMaterial material, ForwardInstance first, ForwardInstance row,
        bool mirrored, ThreeRasterSequence? sequence = null, uint mask = 0)
    {
        if (row.RenderOrder != first.RenderOrder) return "different renderOrder";
        if (row.ReceiveShadow != first.ReceiveShadow) return "different shadow bindings";
        if (UsesMirroredFaces(material, row) != mirrored) return "different face winding";
        if (sequence is not null && !sequence.Includes(mask, row)) return "different render layers";
        return null;
    }

    private void RecordForwardMaterials(ForwardFrameInput input,ShadowTarget target,List<ForwardInstance> instances,ForwardMaterialBlend blend,
        ref int draws,ref int instanceDraws, ColorDepthPhase depthPhase = ColorDepthPhase.Disabled)
    {
        Pipeline currentPipeline=default;
        if (blend == ForwardMaterialBlend.Opaque && PrepareOpaqueDrawRanges(input, instances) is { } ranges)
        {
            foreach (var range in ranges)
            {
                DrawForwardMaterial(input.Scene, target.Set, instances[range.Offset], range.Offset, range.Count,
                    ref currentPipeline, ref draws, depthPhase: depthPhase);
                if (range.Count > 1) instanceDraws++;
            }
            return;
        }
        bool namedAuthorOrder = _materialProgramLibrary is { IsAuthorComposition: true };
        // Ordinary opaque and additive draws share the same order predicate.
        var additive = blend == ForwardMaterialBlend.Additive && !input.Scene.Camera.ThreeRenderOrder
            ? TransparentCandidates(input.Scene, instances) : null;
        bool hasRenderOrder = additive?.Ordered ?? (blend == ForwardMaterialBlend.Premultiplied && namedAuthorOrder ||
            HasForwardRenderOrder(input.Scene, blend));
        if (blend == ForwardMaterialBlend.Premultiplied && (namedAuthorOrder || hasRenderOrder))
        {
            RecordOrderedPremultipliedMaterials(input, target, instances, namedAuthorOrder, ref draws, ref instanceDraws);
            return;
        }
        // An explicitly ordered premultiplied collection is sorted in its own pass.
        // Its priority alone must not make every opaque instance a separate draw.
        if (hasRenderOrder && blend == ForwardMaterialBlend.Opaque && input.Scene.Camera.ThreeRenderOrder)
        {
            foreach (var range in ThreeOrderedOpaqueRanges(input, instances))
            {
                DrawForwardMaterial(input.Scene, target.Set, instances[range.Offset], range.Offset, range.Count,
                    ref currentPipeline, ref draws, depthPhase: depthPhase);
                if (range.Count > 1) instanceDraws++;
            }
            return;
        }
        if (hasRenderOrder)
        {
            IEnumerable<int> candidates = additive?.TransparentOffsets ?? Enumerable.Range(0, ForwardGeometryVisibleCount);
            static IEnumerable<int> Ordered(IEnumerable<int> indices, ForwardScene scene, List<ForwardInstance> rows, ForwardMaterialBlend mode)
                => indices.Where(i => scene.Materials[rows[i].MaterialIndex].Blend == mode &&
                    scene.Materials[rows[i].MaterialIndex].PbrMaps?.UsesTransmission != true)
                    .OrderBy(i => rows[i].RenderOrder);
            foreach (int index in Ordered(candidates, input.Scene, instances, blend))
                DrawForwardMaterial(input.Scene, target.Set, instances[index], index, 1, ref currentPipeline, ref draws, depthPhase: depthPhase);
            return;
        }
        if (blend == ForwardMaterialBlend.Opaque && _gpuProfileActive && _profileColorExperiment == "front-to-back")
        {
            RecordDepthOrderedOpaque(input, target, instances, ref draws, ref instanceDraws);
            return;
        }
        for(int i=0;i<ForwardGeometryVisibleCount;)
        {
            var authoredMaterial=input.Scene.Materials[instances[i].MaterialIndex];
            int count = ForwardMaterialInstances(input, instances, i);
            if(authoredMaterial.Blend!=blend||authoredMaterial.PbrMaps?.UsesTransmission==true){i+=count;continue;}
            DrawForwardMaterial(input.Scene, target.Set, instances[i], i, count, ref currentPipeline, ref draws, depthPhase: depthPhase);
            if(count>1)instanceDraws+=HasTwoFaceDraws(authoredMaterial)?2:1;
            i+=count;
        }
    }

    private void DrawForwardMaterial(ForwardScene scene, DescriptorSet frame, ForwardInstance instance, int index, int count,
        ref Pipeline currentPipeline, ref int draws, bool recordProgram = true, ColorDepthPhase depthPhase = ColorDepthPhase.Disabled,
        int? transparentFace = null)
    {
        var material = scene.Materials[instance.MaterialIndex];
        bool receiveShadow = instance.ReceiveShadow &&
            !(_gpuProfileActive && _profileColorExperiment == "no-shadows" && material.Blend == ForwardMaterialBlend.Opaque);
        if (!receiveShadow && (_recordingRenderView?.ShadowlessFrame ?? _activeShadowlessFrame) is { } shadowless)
            frame = shadowless.Depth.Set;
        var target = _materials[material.Id];
        var baseTexture = _renderViewBaseSets.GetValueOrDefault(material.Id, target.Set);
        bool tangents = !scene.Meshes[instance.MeshIndex].TangentData.IsEmpty;
        bool mirrored = UsesMirroredFaces(material, instance) ^ (_recordingRenderView?.ReverseWinding == true);
        bool two = HasTwoFaceDraws(material);
        for (int face = 0; face < (two ? 2 : 1); face++)
        {
            if (transparentFace is { } selected && face != selected) continue;
            ForwardSide? side = two ? face == 0 ? ForwardSide.Back : ForwardSide.Front : null;
            if (BindSceneEnvironmentMaterial(scene, material, target, frame, tangents, mirrored, side, receiveShadow, depthPhase)) currentPipeline = default;
            else if (_materialProgramLibrary is not null && recordProgram)
            {
                BindMaterialProgram(target, frame, false, material.EnvironmentIntensity ?? 1, material.RasterState, mirrored, side, receiveShadow,
                    baseTexture, material.ShadowPcfRadius, depthPhase, material.MaterialEnvironment);
                if (depthPhase != ColorDepthPhase.Prepass) _materialProgramsDrawnForward.Add(material.Id);
            }
            else
            {
                var pipeline = RasterPipeline(MaterialForwardPipeline(target), material.RasterState, mirrored: mirrored, sideOverride: side,
                    receiveShadow: receiveShadow, depthPhase: depthPhase);
                if (pipeline.Handle != currentPipeline.Handle)
                {
                    _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
                    currentPipeline = pipeline;
                }
                BindForwardMaterialSet(scene, frame, baseTexture);
                if (depthPhase != ColorDepthPhase.Prepass) BindForwardSceneLights(_pipelineLayout, receiveShadow, material.ShadowPcfRadius);
            }
            int timing = _recordViewDrawProfile is not null ||
                depthPhase != ColorDepthPhase.Prepass && (_recordMainDrawProfile || _recordTransparentDrawProfile)
                ? BeginGpuProfileMainDraw(material.Id, recordProgram ? target.Binding?.ProgramId ?? "standard" : "standard",
                    instance.ObjectId, count, face, depthPhase == ColorDepthPhase.Prepass)
                : -1;
            Draw(scene, instance, index, count);
            EndGpuProfileMainDraw(timing);
            draws++;
        }
    }
    private readonly Dictionary<uint, int> _premultipliedOffsets = [];
    private readonly Dictionary<uint, int> _transparentBatchDeclarations = [];
    private readonly List<(int Offset, float RenderOrder, int Queue, double Priority, long Declaration, uint ObjectId)> _orderedPremultiplied = [];

    private static float TransparentDepth(ForwardCamera camera, Vector3 position)
        => Vector3.Dot(position - camera.Eye, camera.ViewDirection);

    private void SortTransparentQueue() => _orderedPremultiplied.Sort(static (a, b) =>
    {
        int order = a.RenderOrder.CompareTo(b.RenderOrder);
        if (order != 0) return order;
        order = a.Queue.CompareTo(b.Queue);
        if (order != 0) return order;
        order = a.Priority.CompareTo(b.Priority);
        if (order != 0) return order;
        order = a.Declaration.CompareTo(b.Declaration);
        return order != 0 ? order : a.ObjectId.CompareTo(b.ObjectId);
    });

    private void BindForwardMaterialSet(ForwardScene scene, DescriptorSet frame, DescriptorSet material)
    {
        if (scene.Environment is null && _activeAttributeOffsets.Length == 0 && _activeShadowlessFrame is null)
        {
            _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _pipelineLayout, 1, 1, in material, 0, null);
            return;
        }
        DescriptorSet* sets = stackalloc DescriptorSet[2] { frame, material };
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _pipelineLayout, 0, 2, sets, 0, null);
    }

    private void RecordOrderedPremultipliedMaterials(ForwardFrameInput input, ShadowTarget target,
        List<ForwardInstance> instances, bool namedAuthorOrder, ref int draws, ref int instanceDraws)
    {
        var scene = input.Scene;
        _premultipliedOffsets.Clear();
        _transparentBatchDeclarations.Clear();
        _orderedPremultiplied.Clear();
        var offsets = TransparentCandidates(scene, instances)?.TransparentOffsets;
        int candidateCount = offsets?.Count ?? ForwardGeometryVisibleCount;
        for (int row = 0; row < candidateCount; row++)
        {
            int i = offsets is null ? row : offsets[row];
            var instance = instances[i];
            var material = scene.Materials[instance.MaterialIndex];
            if (material.Blend == ForwardMaterialBlend.Premultiplied &&
                (namedAuthorOrder || material.PbrMaps?.UsesTransmission != true))
                _premultipliedOffsets.Add(instance.ObjectId, i);
        }
        if (_premultipliedOffsets.Count == 0) return;

        bool sort = false;
        float previous = float.NegativeInfinity;
        int previousDeclaration = -1;
        uint previousObjectId = 0;
        TransparentInstanceBatch? previousBatch = null;
        var source = namedAuthorOrder ? (IReadOnlyList<ForwardInstance>)scene.Instances : instances;
        bool retainedOrder = namedAuthorOrder && offsets is not null && scene.RetainedVersion is { } version &&
            ReferenceEquals(version.LayoutRows, scene.Instances);
        ReadOnlySpan<int> blended = retainedOrder
            ? scene.RetainedVersion!.Layout.BlendedRows(scene.Instances, scene.Materials) : [];
        int sourceCount = retainedOrder ? blended.Length : namedAuthorOrder ? source.Count : candidateCount;
        for (int row = 0; row < sourceCount; row++)
        {
            int i = retainedOrder ? blended[row] : !namedAuthorOrder && offsets is not null ? offsets[row] : row;
            var instance = source[i];
            if (!_premultipliedOffsets.TryGetValue(instance.ObjectId, out int offset)) continue;
            float order = instance.RenderOrder;
            int declaration = i;
            if (instance.TransparentBatch is { } batch)
            {
                if (ReferenceEquals(batch, previousBatch))
                {
                    order = previous;
                    declaration = previousDeclaration;
                }
                else
                {
                    order = TransparentDepth(scene.Camera, batch.SortPosition);
                    _transparentBatchDeclarations.TryAdd(batch.FirstObjectId, i);
                    declaration = _transparentBatchDeclarations[batch.FirstObjectId];
                }
            }
            else if (!instance.BatchInstance && scene.Materials[instance.MaterialIndex].RasterState.SortBackToFront)
            {
                var center = MeshClipBounds(scene.Meshes[instance.MeshIndex])?.Center ?? new(0, 0, 0, 1);
                var world = Vector4.Transform(center, instance.World);
                order = TransparentDepth(scene.Camera, new(world.X, world.Y, world.Z));
            }
            sort |= order < previous || (order == previous &&
                (declaration < previousDeclaration || (declaration == previousDeclaration && instance.ObjectId < previousObjectId)));
            previous = order;
            previousDeclaration = declaration;
            previousObjectId = instance.ObjectId;
            previousBatch = instance.TransparentBatch;
            _orderedPremultiplied.Add((offset, 0, 0, order, declaration, instance.ObjectId));
        }
        if (sort) SortTransparentQueue();

        Pipeline current = default;
        DrawTransparentQueue(input, target.Set, instances, namedAuthorOrder, mergeAuthorRows: true,
            ref current, ref draws, ref instanceDraws);
    }

    private void DrawTransparentQueue(ForwardFrameInput input, DescriptorSet frame, List<ForwardInstance> instances,
        bool namedAuthorOrder, bool mergeAuthorRows, ref Pipeline current, ref int draws, ref int instanceDraws)
    {
        var scene = input.Scene;
        for (int i = 0; i < _orderedPremultiplied.Count;)
        {
            var start = _orderedPremultiplied[i];
            var first = instances[start.Offset];
            var material = scene.Materials[first.MaterialIndex];
            if (first.TransparentBatch is { } batch)
            {
                int end = i + 1;
                while (end < _orderedPremultiplied.Count &&
                    instances[_orderedPremultiplied[end].Offset].TransparentBatch == batch) end++;
                DrawTransparentBatch(input, frame, instances, i, end, material, ref current, ref draws, ref instanceDraws);
                i = end;
                continue;
            }
            int count = 1;
            // AddInstances assigns consecutive object IDs in declaration order. The packed
            // rows already use mesh, material and object ID order, including after culling.
            // Two-face rendering deliberately keeps each back/front pair adjacent.
            if (mergeAuthorRows && input.Instanced && first.BatchInstance && material.AuthorOrderedPremultiplied && !HasTwoFaceDraws(material))
            {
                bool mirrored = UsesMirroredFaces(material, first);
                while (i + count < _orderedPremultiplied.Count)
                {
                    var next = _orderedPremultiplied[i + count];
                    if (next.Offset != start.Offset + count || next.Priority != start.Priority) break;
                    var row = instances[next.Offset];
                    if (!row.BatchInstance || row.TransparentBatch is not null ||
                        row.MeshIndex != first.MeshIndex || row.MaterialIndex != first.MaterialIndex ||
                        row.ReceiveShadow != first.ReceiveShadow || UsesMirroredFaces(material, row) != mirrored) break;
                    count++;
                }
            }
            if (scene.Camera.ThreeRenderOrder && input.Instanced && first.BatchInstance && count == 1 &&
                i + 1 < _orderedPremultiplied.Count &&
                instances[_orderedPremultiplied[i + 1].Offset] is { BatchInstance: true } nextRow &&
                nextRow.MaterialIndex == first.MaterialIndex && nextRow.MeshIndex == first.MeshIndex)
                ReportThreeInstanceSplit(material, "individually sorted transparent rows");
            if (namedAuthorOrder) current = default;
            DrawForwardMaterial(scene, frame, first, start.Offset, count, ref current, ref draws,
                recordProgram: !scene.Camera.ThreeRenderOrder || !RenderSceneTransparency.IsSorted(material.Blend));
            if (count > 1) instanceDraws++;
            i += count;
        }
    }

    private void DrawTransparentBatch(ForwardFrameInput input, DescriptorSet frame, List<ForwardInstance> instances,
        int start, int end, ForwardMaterial material, ref Pipeline current, ref int draws, ref int instanceDraws)
    {
        // A double-sided batch draws every back face before the front faces. Culling
        // compacts the stream, and differing winding can still split a face into spans.
        int faces = HasTwoFaceDraws(material) ? 2 : 1;
        if (faces > 1 && input.Instanced && end - start > 1)
            ReportThreeInstanceSplit(material, "transparent back-face and front-face passes");
        for (int face = 0; face < faces; face++)
            for (int i = start; i < end;)
            {
                int offset = _orderedPremultiplied[i].Offset;
                var first = instances[offset];
                bool mirrored = UsesMirroredFaces(material, first);
                int count = 1;
                if (input.Instanced)
                    while (i + count < end)
                    {
                        int next = _orderedPremultiplied[i + count].Offset;
                        if (next != offset + count)
                        {
                            ReportThreeInstanceSplit(material, "nonconsecutive packed transparent rows");
                            break;
                        }
                        var row = instances[next];
                        if (row.MeshIndex != first.MeshIndex || row.MaterialIndex != first.MaterialIndex) break;
                        string? reason = row.ReceiveShadow != first.ReceiveShadow ? "different shadow bindings" :
                            UsesMirroredFaces(material, row) != mirrored ? "different face winding" : null;
                        if (reason is not null)
                        {
                            ReportThreeInstanceSplit(material, reason);
                            break;
                        }
                        count++;
                    }
                current = default;
                DrawForwardMaterial(input.Scene, frame, first, offset, count, ref current, ref draws, transparentFace: face);
                if (count > 1) instanceDraws++;
                i += count;
            }
    }
    private void RecordForwardUi(uint uiCount,ref int draws)
    {
        if (uiCount > 0) CountGpuWorkDraw();
        if(uiCount>0){_vk.CmdBindPipeline(_command,PipelineBindPoint.Graphics,_uiPipeline);VkBuffer buffer=_ui.Handle;ulong offset=0;_vk.CmdBindVertexBuffers(_command,0,1,in buffer,in offset);_vk.CmdDraw(_command,uiCount,1,0,0);draws++;}
    }
    private void Draw(ForwardScene scene,ForwardInstance instance,int first,int count,bool deformationMotion=false,NativeBuffer? instanceRows=null,bool localShadowGeometry=false,int? meshIndex=null)
    {
        var sourceMesh=scene.Meshes[meshIndex??instance.MeshIndex];string meshId=sourceMesh.Id;var mesh=_meshes[meshId];
        if (_gpuProfileRasterInstances is { } instances)
        {
            _gpuProfileRasterInstances = instances + count;
            if (_gpuProfileWorkRequested) _gpuProfileRasterTriangles += (long)(mesh.IndexCount / 3) * count;
        }
        GpuSkinTarget? skin=null;
        if(sourceMesh.UsesGpuDeformation)_gpuSkins.TryGetValue(meshId,out skin);
        var recordingView = _recordingRenderView;
        var instanceBuffer = instanceRows ?? _instances;
        if (recordingView is not null && instanceRows is null)
        {
            if (recordingView.MainInstanceStart >= 0) first += recordingView.MainInstanceStart;
            else instanceBuffer = recordingView.Instances!;
        }
        var local = localShadowGeometry ? GetLocalShadowGeometry(sourceMesh, mesh) : null;
        VkBuffer* buffers=stackalloc VkBuffer[3];buffers[0]=skin?.Vertices?.Handle??(_geometryStreams.TryGetValue(meshId,out var generated)?generated.Safe.Handle:(local?.Vertices ?? mesh.Vertices).Handle);buffers[1]=instanceBuffer.Handle;ulong* offsets=stackalloc ulong[3];offsets[0]=0;offsets[1]=(ulong)(first*160);offsets[2]=0;
        if(deformationMotion)buffers[2]=skin?.Previous?.Handle??(_geometryPreviousWorldVertices.TryGetValue(meshId,out var gpuPrevious)?gpuPrevious.Handle:scene.Meshes[instance.MeshIndex].FixedTopologyMotion
            ?(_cpuDeformationVertices.TryGetValue(meshId,out var previous)?previous.Handle:throw new RenderContractException("CPU_DEFORMATION_MOTION_NOT_PREPARED"))
            :(_cpuDeformationZero?.Handle??throw new RenderContractException("CPU_DEFORMATION_MOTION_NOT_PREPARED")));
        else if ((skin?.Tangents ?? mesh.Tangents) is { } tangents) buffers[2] = tangents.Handle;
        var indices = local?.Indices ?? mesh.Indices;
        _vk.CmdBindVertexBuffers(_command,0,deformationMotion||mesh.Tangents is not null?3u:2u,buffers,offsets);_vk.CmdBindIndexBuffer(_command,indices.Handle,0,IndexType.Uint32);_vk.CmdDrawIndexed(_command,mesh.IndexCount,(uint)count,0,0,0);
        CountGpuWorkDraw();
    }
    private void Apply(GraphBarrier barrier,ShadowTarget shadow,bool repeatedSample=false)
    {
        if(barrier.ResourceId=="fxaa-packed")
        {
            var buffer=_defaultFxaaPacked??throw new RenderContractException("FORWARD_FXAA_NOT_CONFIGURED");
            if(barrier.PreviousAccess!="undefined"){
                var memory=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,Buffer=buffer.Handle,Size=Vk.WholeSize,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,SrcAccessMask=Mask(barrier.SourceMask),DstAccessMask=Mask(barrier.DestinationMask)};
                _vk.CmdPipelineBarrier(_command,Stage(barrier.SourceStage),Stage(barrier.DestinationStage),0,0,null,1,in memory,0,null);
            }
            _executedBarriers.Add(new(barrier,0,buffer.Handle.Handle,(uint)Stage(barrier.SourceStage),(uint)Stage(barrier.DestinationStage),(uint)Mask(barrier.SourceMask),(uint)Mask(barrier.DestinationMask),"forward-fxaa-buffer"));return;
        }
        if(barrier.ResourceId=="readback")
        {if(barrier.NextAccess=="host-read"){var memory=new MemoryBarrier{SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,1,in memory,0,null,0,null);_executedBarriers.Add(new(barrier,0,_readback.Handle.Handle,(uint)PipelineStageFlags.TransferBit,(uint)PipelineStageFlags.HostBit,(uint)AccessFlags.TransferWriteBit,(uint)AccessFlags.HostReadBit,"vkCmdPipelineBarrier-memory"));}else _executedBarriers.Add(new(barrier,0,_readback.Handle.Handle,(uint)Stage(barrier.SourceStage),(uint)Stage(barrier.DestinationStage),(uint)Mask(barrier.SourceMask),(uint)Mask(barrier.DestinationMask),"undefined-buffer-write-after-completed-fence: no prior access dependency"));return;}
        NativeImage image=barrier.ResourceId switch{"shadow"=>shadow.Image,LocalShadowResource=>_activeLocalShadows!.Image!,"color" or "opaque-color"=>_color,"fxaa-output"=>_defaultFxaaOutput??throw new RenderContractException("FORWARD_FXAA_NOT_CONFIGURED"),"depth"=>_depth,"transmission-depth" or "transmission-depth-copy"=>_transmissionDepth??throw new RenderContractException("MATERIAL_TRANSMISSION_DEPTH_NOT_CONFIGURED"),"opaque-depth"=>_opaqueDepth??throw new RenderContractException("MATERIAL_OPAQUE_DEPTH_NOT_CONFIGURED"),"opaque-color-copy"=>_opaqueColorCopy??throw new RenderContractException("MATERIAL_OPAQUE_COLOR_NOT_CONFIGURED"),"objectId"=>_ids,"transparent-motion" or "transparent-guide" or "transparent-coverage" or "transparent-color"=>TransparentTemporalImage(barrier.ResourceId),"surface-data"=>_surfaceData??throw new RenderContractException("SURFACE_DATA_NOT_CONFIGURED"),_=>throw new RenderContractException("GRAPH_BACKEND_RESOURCE")};var src=EffectStage(barrier.SourceStage);var dst=EffectStage(barrier.DestinationStage);var srcAccess=Mask(barrier.SourceMask);var dstAccess=Mask(barrier.DestinationMask);
        if(barrier.ResourceId is "depth" or "transmission-depth" && barrier.BeforePass=="transparent-pass")
        {dst|=PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit;dstAccess|=AccessFlags.DepthStencilAttachmentReadBit;}
        if (UsesForwardPostShadows && barrier.ResourceId == LocalShadowResource && barrier.NextAccess == "sampled-read")
            dst |= PipelineStageFlags.ComputeShaderBit;
        if (repeatedSample)
        {
            if (barrier.PreviousAccess == "undefined" && barrier.NextAccess == "transfer-write")
                src = barrier.ResourceId == "transmission-depth-copy"
                    ? PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit : SampleReader;
            Transition(image,Layout(barrier.OldLayout),Layout(barrier.NewLayout),src,dst,srcAccess,dstAccess);
            return;
        }
        Transition(image,Layout(barrier.OldLayout),Layout(barrier.NewLayout),src,dst,srcAccess,dstAccess);NoteBarrier(barrier,image.Handle.Handle,0,(uint)src,(uint)dst,(uint)srcAccess,(uint)dstAccess,"vkCmdPipelineBarrier-image");
    }
    private ForwardAssetNativeBinding[] NativeBindings(ForwardScene scene)
    {
        var bindings=new List<ForwardAssetNativeBinding>();
        foreach(var asset in scene.Meshes){var mesh=_meshes[asset.Id];if(_geometryStreams.TryGetValue(asset.Id,out var generated))bindings.Add(new(asset.Id,"compute-geometry",_geometryValidationShaderHash,generated.Safe.Handle.Handle,mesh.Indices.Handle.Handle,_geometryValidationPool.Handle,generated.Set.Handle,generated.Safe.Bytes+mesh.Indices.Bytes));else bindings.Add(new(asset.Id,"mesh",mesh.Hash,mesh.Vertices.Handle.Handle,mesh.Indices.Handle.Handle,0,0,mesh.Vertices.Bytes+mesh.Indices.Bytes));}
        foreach(var asset in scene.Materials)
        {
            var material=_materials[asset.Id];bindings.Add(new(asset.Id,"texture",material.Hash,material.Image.Handle.Handle,material.Image.View.Handle,material.Pool.Handle,material.Set.Handle,material.LogicalBytes));
            if(material.AdditivePipeline.Handle!=0)bindings.Add(new(asset.Id,"forward-additive-pipeline",material.Hash,material.AdditivePipeline.Handle,0,0,0,0));
            if(material.PremultipliedPipeline.Handle!=0)bindings.Add(new(asset.Id,"forward-premultiplied-pipeline",material.Hash,material.PremultipliedPipeline.Handle,0,0,0,0));
            if(material.ProgramUniform is{} uniform)bindings.Add(new(asset.Id,"material-program-uniform",material.ValueHash,uniform.Handle.Handle,uniform.Memory.Handle,material.ProgramPool.Handle,material.ProgramSet.Handle,uniform.Bytes));
            if(material.ProgramLights is{} lights)bindings.Add(new(asset.Id,"material-program-lights",material.Binding!.Lighting!.ContentSha256,lights.Handle.Handle,lights.Memory.Handle,material.ProgramPool.Handle,material.ProgramSet.Handle,lights.Bytes));
            foreach(var pair in material.ProgramImages)
            {
                string hash;ulong bytes;string kind;
                if(material.Binding!.Cubes.TryGetValue(pair.Key,out var cube)){hash=cube.ContentSha256;bytes=(ulong)cube.LogicalBytes;kind="material-program-cube";}
                else{var texture=material.Binding.Textures[pair.Key];hash=texture.ContentSha256;bytes=(ulong)texture.LogicalBytes;kind="material-program-texture";}
                bindings.Add(new(asset.Id+":"+pair.Key,kind,hash,pair.Value.Handle.Handle,pair.Value.View.Handle,material.ProgramPool.Handle,material.ProgramSet.Handle,bytes));
            }
        }
        if(_opaqueDepth is{} snapshot)bindings.Add(new("opaque-depth","same-view-opaque-depth-snapshot",PostShaderPackage.Hash(Encoding.UTF8.GetBytes(_depthFormat+":"+snapshot.Width+":"+snapshot.Height)),snapshot.Handle.Handle,snapshot.View.Handle,0,0,(ulong)snapshot.Width*snapshot.Height*DepthBytes));
        if (_activeTransmission && _transmissionDepth is { } transmissionDepth)
            bindings.Add(new("transmission-depth", "same-view-transmission-depth", PostShaderPackage.Hash(Encoding.UTF8.GetBytes(_depthFormat+":"+transmissionDepth.Width+":"+transmissionDepth.Height)),
                transmissionDepth.Handle.Handle, transmissionDepth.View.Handle, 0, 0, (ulong)transmissionDepth.Width*transmissionDepth.Height*DepthBytes));
        if(_opaqueColorCopy is{} colorCopy)bindings.Add(new("opaque-color-copy","same-view-opaque-color-snapshot",PostShaderPackage.Hash(Encoding.UTF8.GetBytes(colorCopy.Format+":"+colorCopy.Width+":"+colorCopy.Height+(colorCopy.MipLevels > 1 ? ":"+colorCopy.MipLevels : ""))),colorCopy.Handle.Handle,colorCopy.View.Handle,0,0,HdrImageBytes(colorCopy)));
        if (_volumeView?.Raster is { } resolved)
            bindings.Add(new(VolumeBackground, "four-sample-refraction", PostShaderPackage.Hash(Encoding.UTF8.GetBytes(
                $"{resolved.Format}:{resolved.Width}:{resolved.Height}:{resolved.MipLevels}")), resolved.Handle.Handle,
                resolved.View.Handle, 0, 0, HdrImageBytes(resolved)));
        return bindings.ToArray();
    }
    private void Transition(NativeImage image,ImageLayout before,ImageLayout after,PipelineStageFlags src,PipelineStageFlags dst,AccessFlags srcMask,AccessFlags dstMask)
    {var barrier=new ImageMemoryBarrier{SType=StructureType.ImageMemoryBarrier,OldLayout=before,NewLayout=after,SrcAccessMask=srcMask,DstAccessMask=dstMask,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,Image=image.Handle,SubresourceRange=new(image.BarrierAspect==0?image.Aspect:image.BarrierAspect,0,image.MipLevels,0,image.Layers)};_vk.CmdPipelineBarrier(_command,src,dst,0,0,null,0,null,1,in barrier);}
    private static ImageLayout Layout(string value)=>value switch{"general"=>ImageLayout.General,"depth-attachment"=>ImageLayout.DepthStencilAttachmentOptimal,"depth-read-only"=>ImageLayout.DepthStencilReadOnlyOptimal,"shader-read-only"=>ImageLayout.ShaderReadOnlyOptimal,"color-attachment"=>ImageLayout.ColorAttachmentOptimal,"transfer-source"=>ImageLayout.TransferSrcOptimal,"transfer-destination"=>ImageLayout.TransferDstOptimal,_=>ImageLayout.Undefined};
    private static PipelineStageFlags Stage(string value)=>value switch{"early-late-fragment-tests"=>PipelineStageFlags.EarlyFragmentTestsBit|PipelineStageFlags.LateFragmentTestsBit,"color-output"=>PipelineStageFlags.ColorAttachmentOutputBit,"fragment"=>PipelineStageFlags.FragmentShaderBit,"compute"=>PipelineStageFlags.ComputeShaderBit,"vertex-input"=>PipelineStageFlags.VertexInputBit,"vertex-shader"=>PipelineStageFlags.VertexShaderBit,"vertex-fragment-shader"=>PipelineStageFlags.VertexShaderBit|PipelineStageFlags.FragmentShaderBit,"transfer"=>PipelineStageFlags.TransferBit,"host"=>PipelineStageFlags.HostBit,_=>PipelineStageFlags.TopOfPipeBit};
    private static AccessFlags Mask(string value)=>value switch{"depth-write"=>AccessFlags.DepthStencilAttachmentWriteBit,"color-write"=>AccessFlags.ColorAttachmentWriteBit,"color-read-write"=>AccessFlags.ColorAttachmentReadBit|AccessFlags.ColorAttachmentWriteBit,"shader-read"=>AccessFlags.ShaderReadBit,"shader-write"=>AccessFlags.ShaderWriteBit,"vertex-attribute-read"=>AccessFlags.VertexAttributeReadBit,"transfer-read"=>AccessFlags.TransferReadBit,"transfer-write"=>AccessFlags.TransferWriteBit,"host-read"=>AccessFlags.HostReadBit,_=>0};
    private void RecordReadback(ShadowTarget shadow,bool colorOnly)
    {
        Copy("color",_defaultFxaaOutput??_color,0,(ulong)_renderWidth*_renderHeight*4);
        if(colorOnly)return;
        ulong depth=(ulong)_renderWidth*_renderHeight*4,ids=(ulong)_renderWidth*_renderHeight*(4+DepthBytes),shadowOffset=(ulong)_renderWidth*_renderHeight*(8+DepthBytes);
        Copy("depth",_depth,depth,(ulong)_renderWidth*_renderHeight*DepthBytes);Copy("objectId",_ids,ids,(ulong)_renderWidth*_renderHeight*4);Copy("shadow",shadow.Image,shadowOffset,(ulong)shadow.Image.Width*shadow.Image.Height*DepthBytes);
    }
    private void Copy(string resourceId,NativeImage image,ulong offset,ulong bytes)
    {
        var copy=new BufferImageCopy{BufferOffset=offset,ImageSubresource=new(image.Aspect,0,0,1),ImageExtent=new(image.Width,image.Height,1)};_vk.CmdCopyImageToBuffer(_command,image.Handle,ImageLayout.TransferSrcOptimal,_readback.Handle,1,in copy);_frameCopies.Add(new(resourceId,offset,bytes));
    }
    private byte[] Readback(ulong bytes)
    {
        if(bytes==0||bytes>_readback.Bytes)throw new RenderContractException("GPU_READBACK_BOUNDS");
        void* mapped=null;Check(_vk.MapMemory(_device,_readback.Memory,0,bytes,0,ref mapped),"MapReadback");
        try
        {
            byte[] raw=new ReadOnlySpan<byte>(mapped,checked((int)bytes)).ToArray();_lastReadbackObservation=new(_frameCopies.ToArray(),bytes,_submitted,_completed);return raw;
        }
        finally{_vk.UnmapMemory(_device,_readback.Memory);}
    }
    private float[] Depth(ReadOnlySpan<byte> raw){var depth=new float[raw.Length/(int)DepthBytes];for(int i=0;i<depth.Length;i++)depth[i]=DepthBytes==4?BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(i*4,4))):BinaryPrimitives.ReadUInt16LittleEndian(raw.Slice(i*2,2))/65535f;return depth;}
    private double?[] GpuTimings(CompiledRenderGraph graph,out ForwardGpuTimestamp[] records)
    {
        int count=graph.Passes.Length;var result=new double?[count];records=new ForwardGpuTimestamp[count];ulong* timestamps=stackalloc ulong[count*2];int? status=null;if(_queries.Handle!=0){Result queryResult=_vk.GetQueryPoolResults(_device,_queries,0,(uint)(count*2),(nuint)(count*16),timestamps,8,QueryResultFlags.Result64Bit);if(queryResult==Result.ErrorDeviceLost)Check(queryResult,"TimestampQuery");status=(int)queryResult;}
        for(int i=0;i<count;i++)records[i]=new(graph.Passes[i].Id,_queries.Handle,(uint)(i*2),(uint)(i*2+1),status==(int)Result.Success?timestamps[i*2]:null,status==(int)Result.Success?timestamps[i*2+1]:null,_timestampPeriod,_timestampBits,status);if(status!=(int)Result.Success)return result;
        ulong mask=_timestampBits==64?ulong.MaxValue:(1UL<<(int)_timestampBits)-1;for(int i=0;i<count;i++)result[i]=((timestamps[i*2+1]-timestamps[i*2])&mask)*_timestampPeriod/1_000_000.0;return result;
    }
}
