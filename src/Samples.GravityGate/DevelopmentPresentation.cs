using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.GravityGate;

internal sealed record DevelopmentReadbackEvidence(int ProcessId,long Tick,long RenderEpoch,string Mode,string ColorSha256,
    ForwardReadbackObservation Readback,ForwardNativeResources Resources);
internal sealed record DevelopmentRendererRetirement(int ProcessId,long RenderEpoch,string Reason,ForwardNativeResources Resources,int? DeviceWaitIdleResult,bool DeviceDestroyed);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=false)]
[JsonSerializable(typeof(DevelopmentReadbackEvidence[]))]
[JsonSerializable(typeof(DevelopmentRendererRetirement[]))]
[JsonSerializable(typeof(RenderPipelineSettings))]
[JsonSerializable(typeof(GBufferProducerInspection))]
[JsonSerializable(typeof(GBufferLightingInspection))]
[JsonSerializable(typeof(StaticProbePipelineAssetInspection))]
internal partial class DevelopmentReadbackJson:JsonSerializerContext;

/// <summary>Opt-in sample glue. Full fixed-point DTOs are read only; presentation floats never return to gameplay.</summary>
public sealed partial class DevelopmentPresentation:IDisposable,IDevAssetProvider,IDevRawPreviewProvider
{
    private readonly GravityGateModule _module;
    private readonly bool _gpuDisplayCamera;
    private readonly ForwardShaderPaths _paths;
    private readonly ForwardMaterial[] _baseMaterials;
    private readonly string _evidenceDirectory;
    private readonly string _compiledModuleSourceSha256,_contentManifestSha256;
    private ForwardRenderer? _renderer;
    private DevelopmentPipelinePackage? _pipelinePackage;
    private StaticProbePipelineAsset? _probePipelineAsset;
    private readonly ReplyBudgetStream _budgetStream=new();
    private readonly List<DevelopmentRendererRetirement> _retirements=[];
    private DevFrameBundle? _lastFrame;
    private string? _historyBranch;
    private string? _cachedVisualHash;
    private long _cachedRenderEpoch;
    private ForwardMesh[]? _cachedMeshes;
    private ForwardMaterial[]? _cachedMaterials;
    private readonly bool _fullPreviewReadback=PreviewReadbackMode();
    private readonly bool _legacyPreparation=PreviewPreparationMode();
    private ForwardPreparedPreview? _preparedPreview;
    private readonly List<DevelopmentReadbackEvidence> _readbacks=[];
    private string? _lastReadbackMode;
    private long _lastReadbackEpoch=-1;
    private bool _disposed;
    public DevVisualContract InitialVisual{get;private set;}
    public ForwardNativeResources? Resources=>_renderer?.Resources();
    public DevelopmentPresentation(GravityGateModule module,string shaderDirectory,string developmentShaderDirectory,string evidenceDirectory,string compiledModuleSourceSha256,bool gpuDisplay=false)
    {
        _gpuDisplayCamera=gpuDisplay;_developmentEffectsPath=Path.Combine(shaderDirectory,"effects.comp.spv");
        _module=module;_evidenceDirectory=Path.GetFullPath(evidenceDirectory);if(!GameFormat.IsHash(compiledModuleSourceSha256))throw new GameException("DEV_COMPILED_MODULE_SOURCE_IDENTITY");_compiledModuleSourceSha256=compiledModuleSourceSha256;_contentManifestSha256=module.ContentHash;ValidateModuleSource();
        _paths=new(Path.Combine(shaderDirectory,"forward.vert.spv"),Path.Combine(shaderDirectory,"forward.frag.spv"),Path.Combine(shaderDirectory,"shadow.vert.spv"),Path.Combine(shaderDirectory,"ui.vert.spv"),Path.Combine(shaderDirectory,"ui.frag.spv"),Path.Combine(shaderDirectory,"forward.frag.spv.reflection.json"));
        string materialJson=File.ReadAllText(Path.Combine(module.ContentRoot,"gravity-gate-material.gltf"));_baseMaterials=Enumerable.Range(0,4).Select(i=>ForwardGltfMaterial.MaterialFromGltfJson(materialJson,i)).ToArray();
        var assets=new List<DevVisualAsset>();foreach(var mesh in new[]{ForwardGeometry.Sphere("game-sphere"),ForwardGeometry.Cube("game-cube"),ForwardGeometry.Ground("game-ground")}){byte[] bytes=ForwardReloadPayload.EncodeMesh(mesh);assets.Add(Visual("mesh",mesh.Id,bytes,GameFormat.Hash(bytes),mesh.SourceSymbol));}
        foreach(var material in _baseMaterials){byte[] bytes=material.BaseColorSrgbRgba.ToArray();assets.Add(Visual("texture",material.Id,bytes,GameFormat.Hash(bytes),"opaque-one-texel:"+material.ImportSourceSha256+":"+material.Id));}
        byte[] fragment=File.ReadAllBytes(Path.Combine(developmentShaderDirectory,"forward-original.payload.json"));ForwardReloadPayload.DecodeFragment(fragment,ForwardReloadPayload.OriginalSourceSha256);assets.Add(Visual("forward-fragment","forward-fragment",fragment,ForwardReloadPayload.OriginalSourceSha256,"assets/shaders/w66-forward/forward.slang#fragmentMain"));InitialVisual=DevelopmentFormat.SealVisual(assets.ToArray());
    }
    private static DevVisualAsset Visual(string kind,string id,byte[] payload,string source,string descriptor)=>new(kind,id,1,source,GameFormat.Hash(payload),payload.Length,descriptor,Convert.ToBase64String(payload));
    public DevVisualContract Prepare(DevAssetCandidate candidate,DevSnapshot before)
    {
        try{return PrepareCore(candidate,before);}
        catch(RenderContractException error){throw new GameException(error.Code);}
        catch(Exception error)when(error is FormatException or InvalidOperationException or ArgumentException or NullReferenceException){throw new GameException("DEV_ASSET_SCHEMA");}
    }
    private DevVisualContract PrepareCore(DevAssetCandidate candidate,DevSnapshot before,DevVisualContract? frozenInitialVisual=null)
    {
        ValidateSnapshot(before,frozenInitialVisual:frozenInitialVisual);var copied=CopyCandidate(candidate);if(copied.ExpectedRenderEpoch!=before.State.RenderEpoch)throw new GameException("DEV_RENDER_EPOCH_STALE");
        if(copied.Kind=="mesh"&&copied.StableId!="game-sphere"||copied.Kind=="texture"&&copied.StableId!="gltf-material-0"||copied.Kind=="forward-fragment"&&copied.StableId!="forward-fragment")throw new GameException("DEV_ASSET_TARGET_UNSUPPORTED");
        byte[] payload=Convert.FromBase64String(copied.PayloadBase64);
        if(copied.Kind=="render-pipeline")
        {
            if(copied.StableId!="render-pipeline"||copied.EncodingVersion is not(1 or 2 or 3 or 4 or 5 or 6)||payload.Length>(DevRenderPipelineBudget.IsBudgetEncoding(copied.EncodingVersion)?DevRenderPipelineBudget.AssetLimit(copied.Kind,copied.EncodingVersion):524288)||copied.SourceSha256!=GameFormat.Hash(payload)||copied.CookedSha256!=copied.SourceSha256)throw new GameException("DEV_PIPELINE_ASSET");
            _=ReadPipeline(copied.EncodingVersion,payload);
        }
        else
        {
            if(copied.Kind=="forward-fragment"&&before.State.Visual.Assets.Any(a=>a.Kind=="render-pipeline"))throw new GameException("DEV_PIPELINE_LEGACY_FRAGMENT_UNSUPPORTED");
            ForwardReloadPayload.Validate(new(copied.Kind,copied.StableId,copied.EncodingVersion,copied.SourceSha256,copied.CookedSha256,payload,copied.ExpectedRenderEpoch));
        }
        var asset=new DevVisualAsset(copied.Kind,copied.StableId,copied.EncodingVersion,copied.SourceSha256,copied.CookedSha256,copied.LogicalBytes,copied.SourceDescriptor,copied.PayloadBase64);bool found=false;var assets=before.State.Visual.Assets.Select(a=>{if(a.Kind!=asset.Kind||a.StableId!=asset.StableId)return a;found=true;return asset;}).ToArray();if(!found){if(copied.Kind!="render-pipeline")throw new GameException("DEV_ASSET_TARGET_UNKNOWN");assets=[..assets,asset];}return DevelopmentFormat.SealVisual(assets);
    }
    public DevAssetApply Apply(DevCaptureContext context,DevSnapshot before,DevSnapshot prepared,DevAssetCandidate candidate)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);candidate=CopyCandidate(candidate);var expected=Prepare(candidate,before);ValidateSnapshot(prepared);
        if(prepared.State.RenderEpoch!=before.State.RenderEpoch+1||prepared.State.Visual.ManifestSha256!=expected.ManifestSha256||JsonSerializer.Serialize(before.State.Game,GameJson.Default.GameSave)!=JsonSerializer.Serialize(prepared.State.Game,GameJson.Default.GameSave)||prepared.State.CodeEpoch!=before.State.CodeEpoch||prepared.State.SimEpoch!=before.State.SimEpoch||prepared.State.Goal!=before.State.Goal)throw new GameException("DEV_ASSET_PREPARED_STATE");
        if(_renderer is null||_lastFrame is null||_lastFrame.Key.FullStateSha256!=before.StateSha256)throw new GameException("DEV_ASSET_FRAME_NOT_READY");
        var input=Extract(context,prepared);
        if(_pipelinePackage is not null)return ApplyPipeline(context,before,prepared,candidate,input);
        byte[] bytes=Convert.FromBase64String(candidate.PayloadBase64);var native=_renderer.TryReload(new(candidate.Kind,candidate.StableId,candidate.EncodingVersion,candidate.SourceSha256,candidate.CookedSha256,bytes,candidate.ExpectedRenderEpoch),input);
        string observation=JsonSerializer.Serialize(native.Observation,ForwardReloadJson.Default.ForwardReloadObservation);string exchangeObservation=JsonSerializer.Serialize(native.Observation with{ShadowDepthFloat32LittleEndianBase64=null},ForwardReloadJson.Default.ForwardReloadObservation);
        if(!native.Observation.Accepted){CacheVisual(before.State.Visual,before.State.RenderEpoch);return new(new(false,native.Observation.Code,candidate.TxId,before.State.Visual,before.State.RenderEpoch,exchangeObservation),CopyFrame(_lastFrame));}
        if(native.Capture is null)throw new GameException("DEV_ASSET_CAPTURE_MISSING");_preparedPreview=_renderer.PrepareDevelopmentPreview();RecordReadback("full",prepared.State.Game.State.Tick,prepared.State.RenderEpoch,native.Capture.ColorRgba);var bundle=Bundle(context,prepared,native.Capture,observation);_lastFrame=bundle;return new(new(true,null,candidate.TxId,prepared.State.Visual,prepared.State.RenderEpoch,exchangeObservation),CopyFrame(bundle));
    }
    private DevAssetApply ApplyPipeline(DevCaptureContext context,DevSnapshot before,DevSnapshot prepared,DevAssetCandidate candidate,ForwardFrameInput input)
    {
        ForwardRenderer? next=null;DevFrameBundle bundle;DevAssetResult result;
        try
        {
            next=_pipelinePackage!.CreateRenderer();UpdateWaterTime(next,input);var capture=next.CapturePipelineDevelopment(input);
            var observation=next.DevelopmentObservation();bundle=Bundle(context,prepared,capture,PipelineObservation(observation,capture,next));
            DevelopmentServer.ValidateFrame(bundle,context,prepared);
            result=new(true,null,candidate.TxId,prepared.State.Visual,prepared.State.RenderEpoch,JsonSerializer.Serialize(observation with{ShadowDepthFloat32LittleEndianBase64=null},ForwardReloadJson.Default.ForwardReloadObservation));
            ValidateReplyBudget(context,prepared,bundle,result);
        }
        catch(Exception error)when(error is GameException or RenderContractException or InvalidDataException or IOException or InvalidOperationException)
        {
            if(next is not null)Retire(next,prepared.State.RenderEpoch,"candidate-rejected");CacheVisual(before.State.Visual,before.State.RenderEpoch);
            string code=error is GameException game?game.Code:error is RenderContractException contract?contract.Code:error.GetType().Name;
            return new(new(false,code,candidate.TxId,before.State.Visual,before.State.RenderEpoch,"{}"),CopyFrame(_lastFrame!));
        }
        var old=_renderer!;_renderer=next;_historyBranch=prepared.State.BranchId;_preparedPreview=null;_lastFrame=bundle;
        RecordReadback("pipeline-full",prepared.State.Game.State.Tick,prepared.State.RenderEpoch,Convert.FromBase64String(bundle.ColorRgbaBase64));
        Retire(old,before.State.RenderEpoch,"replaced");return new(result,CopyFrame(bundle));
    }
    private void ValidateReplyBudget(DevCaptureContext context,DevSnapshot snapshot,DevFrameBundle frame,DevAssetResult? result=null)
    {
        // Validate the actual requested wire representation, including result/asset envelopes and all planes.
        // Derived full local artifacts may exceed wire size because canonical State strings are reconstructed.
        var reply=new DevReply(1,context.RequestSequence,context.RunId,context.RunnerGeneration,"ok",null,context.ProcessId,context.Build,context.Source,
            context.ReplyCapabilities??new(true,true,true,true,true,[],true,true,true),snapshot,"",snapshot.StateSha256,context.ReplyTransactions,context.ReplyCodeUpdate,result,frame with{CanonicalFullState=""},context.ReplyTimings);
        var complete=reply with{CanonicalState=DevelopmentFormat.Canonical(snapshot.State),Frame=frame};
        _budgetStream.Reset();JsonSerializer.Serialize(_budgetStream,context.ReplyCompactWire?DevelopmentServer.CompactReply(complete):complete,DevelopmentJson.Default.DevReply);
    }
    private sealed class ReplyBudgetStream:Stream
    {
        private int written;internal void Reset()=>written=0;
        public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>written;
        public override long Position{get=>written;set=>throw new NotSupportedException();}
        public override void Write(ReadOnlySpan<byte> buffer){if(buffer.Length>DevelopmentFormat.MaximumBytes-65536-written)throw new GameException("DEV_PIPELINE_REPLY_BUDGET");written+=buffer.Length;}
        public override void Write(byte[] buffer,int offset,int count)=>Write(buffer.AsSpan(offset,count));public override void Flush(){}
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();
    }
    private string PipelineObservation(ForwardReloadObservation observation,ForwardFrameCapture capture,ForwardRenderer renderer)
    {
        byte[] bytes=new byte[capture.ShadowDepth.Length*4];for(int i=0;i<capture.ShadowDepth.Length;i++)BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i*4),capture.ShadowDepth[i]);
        string hash=GameFormat.Hash(bytes);int edge=(int)Math.Sqrt(capture.ShadowDepth.Length);if(edge*edge!=capture.ShadowDepth.Length||observation.ShadowDepthSha256!=hash)throw new GameException("DEV_PIPELINE_SHADOW_BINDING");
        string directory=Path.Combine(_evidenceDirectory,"shadow-depth");Directory.CreateDirectory(directory);string path=Path.Combine(directory,hash+".f32");if(File.Exists(path)){if(GameFormat.Hash(File.ReadAllBytes(path))!=hash)throw new GameException("DEV_PIPELINE_SHADOW_ARTIFACT");}else File.WriteAllBytes(path,bytes);
        var metadata=JsonSerializer.SerializeToElement(observation with{ShadowDepthFloat32LittleEndianBase64=null},ForwardReloadJson.Default.ForwardReloadObservation);
        var pipeline=_pipelinePackage??throw new GameException("DEV_PIPELINE_OBSERVATION");
        using var output=new MemoryStream();using(var writer=new Utf8JsonWriter(output)){writer.WriteStartObject();foreach(var field in metadata.EnumerateObject())field.WriteTo(writer);writer.WriteString("shadowDepthArtifact",path);writer.WriteNumber("shadowDepthWidth",edge);writer.WriteNumber("shadowDepthHeight",edge);writer.WriteNumber("shadowDepthBytes",bytes.Length);writer.WritePropertyName("pipelineSettings");JsonSerializer.Serialize(writer,pipeline.Settings,DevelopmentReadbackJson.Default.RenderPipelineSettings);writer.WriteString("materialCacheKey",pipeline.MaterialCacheKey);writer.WriteString("materialBindingAbi",pipeline.MaterialBindingAbi);writer.WriteNumber("materialIrSchemaVersion",pipeline.MaterialIrSchemaVersion);if(pipeline.MaterialSurfaceOutputs is {} surface){writer.WriteStartObject("materialSurfaceOutputs");writer.WriteNumber("baseColor",surface.BaseColor);writer.WriteNumber("metallic",surface.Metallic);writer.WriteNumber("roughness",surface.Roughness);writer.WriteNumber("emission",surface.Emission);writer.WriteNumber("normal",surface.Normal);writer.WriteEndObject();}writer.WriteString("postCacheKey",pipeline.PostCacheKey);if(_probePipelineAsset is{} probeArchive){writer.WritePropertyName("probePipeline");JsonSerializer.Serialize(writer,probeArchive.Inspect(),DevelopmentReadbackJson.Default.StaticProbePipelineAssetInspection);}writer.WriteString("pipelinePayloadSha256",pipeline.PayloadSha256);writer.WriteNumber("pipelinePayloadVersion",pipeline.PayloadVersion);WriteMaterialProgramObservation(writer,pipeline,renderer);if(pipeline.ColorPipeline is {} colorPlan){WriteColorPlanObservation(writer,colorPlan);WriteHistoryObservation(writer,renderer);if(colorPlan.Composition is not null){writer.WritePropertyName("deviceCapabilities");writer.WriteRawValue(RenderTargetCompositionJson.WriteCapabilities(renderer.Capabilities));}}writer.WriteEndObject();}return Encoding.UTF8.GetString(output.ToArray());
    }

    private static void WriteMaterialProgramObservation(Utf8JsonWriter writer,DevelopmentPipelinePackage pipeline,ForwardRenderer renderer)
    {
        WriteDirectionalShadowObservation(writer,renderer,pipeline.Deferred is not null);
        WriteDeferredObservation(writer,pipeline,renderer);
        WriteWaterObservation(writer,pipeline,renderer);
        if(pipeline.MaterialPrograms is not {} library)return;
        writer.WriteStartArray("materialPrograms");foreach(var p in library.Programs.OrderBy(p=>p.Key,StringComparer.Ordinal)){writer.WriteStartObject();writer.WriteString("id",p.Key);writer.WriteString("cacheKey",p.Value.Manifest.CacheKey);writer.WriteString("bindingAbi",p.Value.Manifest.BindingAbi);writer.WriteNumber("irSchemaVersion",p.Value.Fragment.IrSchemaVersion);writer.WriteEndObject();}writer.WriteEndArray();
        writer.WriteStartArray("materialProgramBindings");foreach(var p in renderer.InspectMaterialPrograms()){writer.WriteStartObject();writer.WriteString("materialId",p.MaterialId);writer.WriteString("programId",p.ProgramId);writer.WriteString("cacheKey",p.CacheKey);writer.WriteString("bindingAbi",p.BindingAbi);writer.WriteString("bindingSha256",p.BindingSha256);writer.WriteString("vertexSha256",p.VertexSha256);writer.WriteString("fragmentSha256",p.FragmentSha256);writer.WriteString("shadowSha256",p.ShadowSha256);writer.WriteBoolean("drawnForward",p.DrawnForward);writer.WriteBoolean("drawnShadow",p.DrawnShadow);writer.WriteStartArray("uniforms");foreach(var u in p.Uniforms){writer.WriteStartObject();writer.WriteString("name",u.Name);writer.WriteString("type",u.Type);writer.WriteString("semantic",u.Semantic);writer.WriteNumber("slot",u.Slot);writer.WriteStartArray("value");foreach(float v in u.Value)writer.WriteNumberValue(v);writer.WriteEndArray();writer.WriteEndObject();}writer.WriteEndArray();writer.WriteStartArray("textures");foreach(var t in p.Textures){writer.WriteStartObject();writer.WriteString("name",t.Name);writer.WriteString("semantic",t.Semantic);writer.WriteString("contentSha256",t.ContentSha256);writer.WriteNumber("width",t.Width);writer.WriteNumber("height",t.Height);writer.WriteNumber("mipCount",t.MipCount);writer.WriteString("filter",t.Filter);writer.WriteString("address",t.Address);writer.WriteEndObject();}writer.WriteEndArray();writer.WriteEndObject();}writer.WriteEndArray();
    }

    private static void WriteDeferredObservation(Utf8JsonWriter writer,DevelopmentPipelinePackage pipeline,ForwardRenderer renderer)
    {
        if(pipeline.Deferred is not {} deferred)return;
        // These inspections refer to the actual same-frame Surface and authored lighting producers.
        // The Scene, Camera and poses still come from the game's immutable capture input.
        var geometry=renderer.InspectDeferredGeometry();var lighting=renderer.InspectDeferredLighting();
        bool guidesEnabled=pipeline.ColorPipeline!.Inspect().Any(p=>p.ReadsSurface);
        writer.WriteStartObject("deferred");writer.WriteString("geometryKind","Deferred");writer.WriteString("producerId",deferred.Id);writer.WriteString("geometryId",deferred.Id);
        writer.WriteString("sceneId",deferred.SceneId);writer.WriteString("viewId",deferred.ViewId);writer.WriteString("sceneSource","game-snapshot");
        writer.WriteString("layoutSha256",deferred.Layout.ContentSha256);writer.WriteString("defaultGeometryCacheKey",deferred.DefaultGeometry.Manifest.CacheKey);
        writer.WriteString("lightingCacheKey",deferred.Lighting.Manifest.CacheKey);writer.WriteString("guidesCacheKey",deferred.Guides?.Manifest.CacheKey);
        writer.WriteBoolean("guidesEnabled",guidesEnabled);writer.WriteBoolean("imageCpuTransferRequired",false);
        writer.WriteNumber("geometryRevision",geometry.DrawRevision);writer.WriteNumber("lightingRevision",lighting.Revision);
        var guideStorage=renderer.InspectDeferredGuideStorage();
        // Direct G-buffer guides alias the existing attachment and have no decoded producer.
        var guides=guidesEnabled&&guideStorage.Storage==RenderDeferredGuideStorage.Decoded?renderer.InspectDeferredGuides():null;
        if(guides is null)writer.WriteNull("guidesRevision");else writer.WriteNumber("guidesRevision",guides.Revision);
        writer.WriteStartObject("guideStorage");writer.WriteString("storage",guideStorage.Storage.ToString());
        writer.WriteString("sourceAttachment",guideStorage.SourceAttachment);writer.WriteNumber("sampledImageView",guideStorage.SampledImageView);
        writer.WriteBoolean("copiesGuide",guideStorage.CopiesGuide);writer.WriteNumber("guideStorageBytes",guideStorage.GuideStorageBytes);writer.WriteEndObject();
        writer.WriteStartArray("geometryCacheKeys");foreach(string key in geometry.ProgramCacheKeys)writer.WriteStringValue(key);writer.WriteEndArray();
        writer.WriteString("depthResourceId","gbuffer-"+deferred.Id+"-depth");writer.WriteString("objectIdResourceId","gbuffer-"+deferred.Id+"-objectId");
        writer.WriteString("diagnosticShadowKind","legacy-absent-clear-one");
        writer.WritePropertyName("geometry");JsonSerializer.Serialize(writer,geometry,DevelopmentReadbackJson.Default.GBufferProducerInspection);
        writer.WritePropertyName("lighting");JsonSerializer.Serialize(writer,lighting,DevelopmentReadbackJson.Default.GBufferLightingInspection);
        if(guides is not null){writer.WritePropertyName("guides");JsonSerializer.Serialize(writer,guides,DevelopmentReadbackJson.Default.GBufferLightingInspection);}
        writer.WriteStartArray("layers");foreach(string id in deferred.Layers.Keys.Order(StringComparer.Ordinal))
        {
            var layer=renderer.InspectDeferredLayer(id);var definition=deferred.Layers[id];
            writer.WriteStartObject();writer.WriteString("id",id);writer.WriteString("selection",definition.Selection.Mode.ToString());
            writer.WriteStartArray("objectIds");foreach(uint objectId in definition.Selection.ObjectIds)writer.WriteNumberValue(objectId);writer.WriteEndArray();
            writer.WriteString("depthResource","deferred-layer-"+id+"-depth");writer.WriteString("colorResource","deferred-layer-"+id+"-hdr");
            writer.WriteNumber("completedSubmission",layer.CompletedSubmission);
            writer.WritePropertyName("geometry");JsonSerializer.Serialize(writer,layer.Geometry,DevelopmentReadbackJson.Default.GBufferProducerInspection);
            writer.WritePropertyName("lighting");JsonSerializer.Serialize(writer,layer.Lighting,DevelopmentReadbackJson.Default.GBufferLightingInspection);
            writer.WriteEndObject();
        }writer.WriteEndArray();writer.WriteEndObject();
    }

    private static void WriteDirectionalShadowObservation(Utf8JsonWriter writer,ForwardRenderer renderer,bool deferred)
    {
        var shadows=renderer.InspectDirectionalShadows();
        if(deferred)shadows=shadows.Concat(renderer.InspectDeferredShadows()).ToArray();
        if(shadows.Length==0)return;
        writer.WriteStartArray("namedShadows");foreach(var shadow in shadows)
        {
            writer.WriteStartObject();writer.WriteString("id",shadow.Id);writer.WriteString("sceneId",shadow.SceneId);writer.WriteString("lightId",shadow.LightId);
            writer.WriteString("contentSha256",shadow.ContentSha256);writer.WriteNumber("size",shadow.Size);writer.WriteString("resourceId",shadow.ResourceId);writer.WriteString("passId",shadow.PassId);
            writer.WriteNumber("image",shadow.Image);writer.WriteNumber("imageView",shadow.ImageView);writer.WriteNumber("framebuffer",shadow.Framebuffer);
            writer.WriteNumber("frameUniform",shadow.FrameUniform);writer.WriteNumber("descriptorSet",shadow.DescriptorSet);
            writer.WriteNumber("casterDraws",shadow.CasterDraws);writer.WriteNumber("completedSubmission",shadow.CompletedSubmission);
            writer.WriteNumber("cascadeIndex",shadow.CascadeIndex);writer.WriteString("mapId",shadow.MapId);writer.WriteNumber("allocationBytes",shadow.AllocationBytes);
            if(shadow.NearDepth is{} near)writer.WriteNumber("nearDepth",near);if(shadow.FarDepth is{} far)writer.WriteNumber("farDepth",far);writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteColorPlanObservation(Utf8JsonWriter writer,ColorPipelinePlan plan)
    {
        writer.WriteStartObject("colorPlan");writer.WriteString("outputResource",plan.OutputResource);writer.WriteNumber("storageBufferBudget",plan.StorageBufferBudget);writer.WriteStartArray("buffers");foreach(var b in plan.InspectBuffers()){writer.WriteStartObject();writer.WriteString("id",b.Id);writer.WriteString("resource",b.Resource);writer.WriteNumber("width",b.Extent.Width);writer.WriteNumber("height",b.Extent.Height);writer.WriteNumber("renderLevel",b.Extent.RelativeLevel);writer.WriteString("usage",b.Usage.ToString());writer.WriteString("format","float32x4");writer.WriteString("semantic","None");writer.WriteEndObject();}writer.WriteEndArray();if(plan.Composition is {} composition){writer.WritePropertyName("composition");writer.WriteRawValue(RenderTargetCompositionJson.Write(composition));}writer.WriteStartArray("passes");
        foreach(var pass in plan.Inspect())
        {
            writer.WriteStartObject();writer.WriteString("id",pass.Id);writer.WriteString("kind",pass.Kind);writer.WriteString("input",pass.Input);
            writer.WriteString("auxiliaryInput",pass.AuxiliaryInput);writer.WriteString("output",pass.Output);writer.WriteString("outputSpace",pass.OutputSpace.ToString());
            writer.WriteString("shaderCacheKey",pass.ShaderCacheKey);writer.WriteBoolean("readsDepth",pass.ReadsDepth);writer.WriteBoolean("readsSurface",pass.ReadsSurface);writer.WriteBoolean("readsMotion",pass.ReadsMotion);writer.WriteNumber("viewUniformFloats",pass.ViewUniformFloats);writer.WriteStartArray("viewOperations");foreach(var operation in pass.ViewOperations)writer.WriteStringValue(operation);writer.WriteEndArray();writer.WriteStartArray("viewInputs");foreach(var input in pass.ViewInputs)writer.WriteStringValue(input);writer.WriteEndArray();writer.WriteStartObject("uniforms");
            foreach(var uniform in pass.Uniforms.OrderBy(p=>p.Key,StringComparer.Ordinal))
            {writer.WriteStartArray(uniform.Key);foreach(float value in uniform.Value)writer.WriteNumberValue(value);writer.WriteEndArray();}
            writer.WriteEndObject();writer.WriteStartArray("samples");
            foreach(var sample in pass.Samples.OrderBy(s=>s.Name,StringComparer.Ordinal))
            {
                writer.WriteStartObject();writer.WriteString("name",sample.Name);writer.WriteString("kind",sample.Kind);writer.WriteString("resource",sample.Resource);
                writer.WriteString("semantic",sample.Semantic.ToString());writer.WriteString("contentSha256",sample.ContentSha256);
                writer.WriteString("filter",sample.Filter.ToString());writer.WriteString("address",sample.Address.ToString());writer.WriteEndObject();
            }
            writer.WriteEndArray();writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteStartArray("histories");
        foreach(var h in plan.InspectHistory()){writer.WriteStartObject();writer.WriteString("id",h.Id);writer.WriteString("resource",h.Resource);writer.WriteString("source",h.Source);writer.WriteString("space",h.Space.ToString());if(h.ResetScope!=RenderHistoryResetScope.Shared)writer.WriteString("resetScope",h.ResetScope.ToString());writer.WriteStartArray("initial");writer.WriteNumberValue(h.Initial.X);writer.WriteNumberValue(h.Initial.Y);writer.WriteNumberValue(h.Initial.Z);writer.WriteNumberValue(h.Initial.W);writer.WriteEndArray();writer.WriteEndObject();}
        writer.WriteEndArray();writer.WriteEndObject();
    }
    private static void WriteHistoryObservation(Utf8JsonWriter writer,ForwardRenderer renderer)
    {
        var history=renderer.InspectColorHistory();writer.WriteStartObject("temporalHistory");writer.WriteBoolean("enabled",history.Length>0);
        writer.WriteString("persistence","plan-only-reset-on-renderer-create");writer.WriteString("view","diagnostic");writer.WriteBoolean("crossRunnerColorIdentity",history.Length==0);writer.WriteStartArray("caches");
        foreach(var h in history){writer.WriteStartObject();writer.WriteString("id",h.Id);writer.WriteBoolean("valid",h.Valid);writer.WriteNumber("frames",h.Frames);writer.WriteNumber("generation",h.Generation);writer.WriteString("resetReason",h.ResetReason);writer.WriteNumber("width",h.Width);writer.WriteNumber("height",h.Height);writer.WriteEndObject();}
        writer.WriteEndArray();if(renderer.InspectAppearanceReset() is {} appearance){writer.WriteStartObject("appearanceReset");writer.WriteStartArray("causes");foreach(var cause in appearance.Causes)writer.WriteStringValue(cause);writer.WriteEndArray();writer.WriteNumber("consecutiveFrames",appearance.ConsecutiveFrames);if(appearance.TaaHistoryPreserved is {} preserved)writer.WriteBoolean("taaHistoryPreserved",preserved);if(appearance.Warning is {} warning)writer.WriteString("warning",warning);writer.WriteEndObject();}if(renderer.InspectRenderMotion() is {} motion){writer.WriteStartObject("motion");writer.WriteNumber("frames",motion.Frames);writer.WriteNumber("generation",motion.Generation);writer.WriteBoolean("valid",motion.Valid);writer.WriteBoolean("reprojectionValid",motion.ReprojectionValid);writer.WriteNumber("objectCount",motion.ObjectCount);writer.WriteNumber("matchedObjects",motion.MatchedObjects);writer.WriteString("resetReason",motion.ResetReason);writer.WriteEndObject();}writer.WriteEndObject();
    }
    private void ResetHistoryBranch(string branch)
    {
        if(_renderer is not null&&_historyBranch is not null&&_historyBranch!=branch&&_renderer.InspectColorHistory().Length>0)_renderer.ResetColorHistory("simulation-branch");
        _historyBranch=branch;
    }
    public DevFrameBundle Capture(DevCaptureContext context,DevSnapshot snapshot)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);ValidateSnapshot(snapshot);var input=Extract(context,snapshot);bool initial=_renderer is null;
        if(initial){if(_pipelinePackage is not null)_renderer=_pipelinePackage.CreateRenderer();else{if(GameFormat.Hash(File.ReadAllBytes(_paths.Fragment))!=ForwardReloadPayload.OriginalSpirvSha256)throw new GameException("DEV_BASE_FRAGMENT_HASH");_renderer=new(_paths);}}
        ResetHistoryBranch(snapshot.State.BranchId);var historyBefore=_renderer!.InspectColorHistory();
        ForwardFrameCapture capture;
        if(_pipelinePackage is not null){UpdateWaterTime(_renderer!,input);capture=_renderer!.CapturePipelineDevelopment(input);}
        else{var shader=snapshot.State.Visual.Assets.Single(a=>a.Kind=="forward-fragment");capture=_renderer!.CaptureDevelopment(input,initial?Convert.FromBase64String(shader.PayloadBase64):null,initial?shader.SourceSha256:null);_preparedPreview=_renderer.PrepareDevelopmentPreview();}
        RecordReadback(_pipelinePackage is null?"full":"pipeline-full",snapshot.State.Game.State.Tick,snapshot.State.RenderEpoch,capture.ColorRgba);var nativeObservation=_renderer.DevelopmentObservation();string observation=_pipelinePackage is null?JsonSerializer.Serialize(nativeObservation,ForwardReloadJson.Default.ForwardReloadObservation):PipelineObservation(nativeObservation,capture,_renderer!);var bundle=Bundle(context,snapshot,capture,observation);if(_pipelinePackage is not null)
        {
            try{ValidateReplyBudget(context,snapshot,bundle);}
            catch(GameException error)when(error.Code=="DEV_PIPELINE_REPLY_BUDGET"&&historyBefore.Length>0&&!historyBefore.Select(h=>(h.Frames,h.Generation)).SequenceEqual(_renderer!.InspectColorHistory().Select(h=>(h.Frames,h.Generation))))
            {throw new GameException("DEV_PIPELINE_TEMPORAL_RESTART_REQUIRED");}
        }
        _lastFrame=bundle;return CopyFrame(bundle);
    }
    private ForwardFrameInput Extract(DevCaptureContext context,DevSnapshot snapshot)
    {
        if(context is null||context.Build is null||context.Source is null||context.ProcessId!=Environment.ProcessId||context.Build.ProcessId!=Environment.ProcessId||context.RunnerGeneration<=0||context.RequestSequence<0||context.FrameSequence<=0||!GameFormat.IsHash(context.Build.BuildHash))throw new GameException("DEV_CAPTURE_CONTEXT");
        CacheVisual(snapshot.State.Visual,snapshot.State.RenderEpoch);var state=snapshot.State.Game.State;
        string canonical=DevelopmentFormat.Canonical(snapshot.State);var binding=new ForwardBinding(context.RunId,context.Build.BuildHash,canonical,snapshot.StateSha256,snapshot.State.Visual.ManifestSha256,checked((int)state.Tick),checked((uint)snapshot.State.SimEpoch),checked((uint)snapshot.State.RenderEpoch));
        return Input(state,snapshot.State.RuntimeScene,snapshot.State.Goal.GoalThresholdRaw,binding);
    }
    private void CacheVisual(DevVisualContract visual,long renderEpoch)
    {
        if(_cachedVisualHash==visual.ManifestSha256&&_cachedRenderEpoch==renderEpoch)return;
        var assets=visual.Assets;
        var meshes=new[]{"game-sphere","game-cube","game-ground"}.Select(id=>{var asset=assets.Single(a=>a.Kind=="mesh"&&a.StableId==id);return ForwardReloadPayload.DecodeMesh(id,Convert.FromBase64String(asset.PayloadBase64),asset.SourceSha256);}).ToArray();
        var materials=_baseMaterials.Select(material=>{var asset=assets.Single(a=>a.Kind=="texture"&&a.StableId==material.Id);return ForwardTexturePayload.Apply(material,Convert.FromBase64String(asset.PayloadBase64),asset.EncodingVersion,asset.CookedSha256);}).ToArray();
        var pipeline=assets.SingleOrDefault(a=>a.Kind=="render-pipeline");var archive=pipeline is {EncodingVersion:2 or 3 or 6}?ReadProbePipeline(pipeline.EncodingVersion,Convert.FromBase64String(pipeline.PayloadBase64)):null;var package=pipeline is null?null:archive?.Package??ReadPipeline(pipeline.EncodingVersion,Convert.FromBase64String(pipeline.PayloadBase64));
        RequireWaterVisual(visual,package);_cachedMeshes=meshes;_cachedMaterials=materials;_pipelinePackage=package;_probePipelineAsset=archive;_atmospherePipeline=pipeline is {EncodingVersion:4}?AtmospherePipelineAsset.Load(Convert.FromBase64String(pipeline.PayloadBase64)):null;_cachedVisualHash=visual.ManifestSha256;_cachedRenderEpoch=renderEpoch;
    }
    public DevPreviewFrame CapturePreview(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene)=>Preview(context,view,scene,false);
    public DevPreviewFrame CaptureRawPreview(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene)=>Preview(context,view,scene,true);
    private DevPreviewFrame Preview(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene,bool raw)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        if(context is null||view is null||scene is null||context.ProcessId!=Environment.ProcessId||context.RunnerGeneration<=0||context.RequestSequence<=0||context.PreviewFrameSequence<=0||!GameFormat.IsHash(context.BuildHash)||!GameFormat.IsHash(context.SourceScopeSha256))throw new GameException("DEV_PREVIEW_CONTEXT");
        if(_renderer is null||_cachedMeshes is null||_cachedMaterials is null||_cachedVisualHash!=view.VisualManifestSha256||_cachedRenderEpoch!=view.RenderEpoch)throw new GameException("DEV_PREVIEW_STATIC_CACHE");
        if(scene.SceneSha256!=view.Game.SceneSha256||scene.AssetManifestSha256!=_contentManifestSha256||view.Game.AssetManifestSha256!=_contentManifestSha256||view.GameStateSha256!=GameFormat.Hash(GameFormat.Canonical(view.Game)))throw new GameException("DEV_PREVIEW_STATE");
        string canonical=DevelopmentFormat.PreviewBindingCanonical(view),hash=DevelopmentFormat.PreviewHash(view);
        var binding=new ForwardBinding(context.RunId,context.BuildHash,canonical,hash,view.VisualManifestSha256,checked((int)view.Game.Tick),checked((uint)view.SimEpoch),checked((uint)view.RenderEpoch));
        ResetHistoryBranch(view.BranchId);var input=Input(view.Game,scene,view.GoalThresholdRaw,binding);
        ForwardBinding capturedBinding;byte[] color;int width,height;ForwardPassTiming[] timings;
        if(_pipelinePackage is not null)
        {UpdateWaterTime(_renderer,input);var capture=_renderer.CapturePipelineDevelopmentPreview(input);capturedBinding=capture.Binding;color=capture.ColorRgba;width=capture.Width;height=capture.Height;timings=capture.PassTimings;}
        else if(_fullPreviewReadback)
        {var capture=_renderer.CaptureDevelopment(input);capturedBinding=capture.Binding;color=capture.ColorRgba;width=capture.Width;height=capture.Height;timings=capture.PassTimings;}
        else if(_legacyPreparation)
        {var capture=_renderer.CaptureDevelopmentPreview(input);capturedBinding=capture.Binding;color=capture.ColorRgba;width=capture.Width;height=capture.Height;timings=capture.PassTimings;}
        else
        {var handle=_preparedPreview??throw new GameException("DEV_PREVIEW_PREPARED_MISSING");var dynamic=new ForwardPreviewFrameInput(input.Binding,input.Scene.Camera,input.Scene.Instances,input.Profile,input.ShadowEnabled,input.Instanced,input.Ui){DirectionalShadowSelectionCamera=input.Scene.DirectionalShadowSelectionCamera};var capture=_renderer.CaptureDevelopmentPreview(handle,dynamic);capturedBinding=capture.Binding;color=capture.ColorRgba;width=capture.Width;height=capture.Height;timings=capture.PassTimings;}
        if(capturedBinding.CanonicalState!=canonical||capturedBinding.StateSha256!=hash||capturedBinding.AssetHash!=view.VisualManifestSha256||capturedBinding.Tick!=view.Game.Tick||capturedBinding.SimEpoch!=view.SimEpoch||capturedBinding.RenderEpoch!=view.RenderEpoch)throw new GameException("DEV_PREVIEW_NATIVE_BINDING");
        RecordReadback(_pipelinePackage is not null?"pipeline-preview-color":_fullPreviewReadback?"preview-full":"preview-color",view.Game.Tick,view.RenderEpoch,color);
        var key=new DevPreviewKey(context.RunId,context.RunnerGeneration,context.ProcessId,context.RequestSequence,context.PreviewFrameSequence,view.Game.Tick,hash,view.GameStateSha256,context.BuildHash,context.SourceScopeSha256,view.ActiveCodeSha256,view.CodeEpoch,view.SimEpoch,view.RenderEpoch,view.VisualManifestSha256,GameFormat.Hash(color));
        return new(key,width,height,raw?"":Convert.ToBase64String(color),timings.Select(p=>new DevFramePass(p.PassId,p.CpuRecordMilliseconds,p.GpuMilliseconds,p.GpuUnavailableReason)).ToArray()){ColorRgbaBytes=raw?color:null};
    }
    private static bool PreviewReadbackMode()=>Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_PREVIEW_READBACK") switch
    {null or "color"=>false,"full"=>true,_=>throw new GameException("DEV_PREVIEW_READBACK_MODE")};
    private static bool PreviewPreparationMode()=>Environment.GetEnvironmentVariable("ENGINE_DEVELOPMENT_PREVIEW_PREPARE") switch
    {null or "prepared"=>false,"legacy"=>true,_=>throw new GameException("DEV_PREVIEW_PREPARATION_MODE")};
    private void RecordReadback(string mode,long tick,long epoch,byte[] color)
    {
        // Keep a bounded mode/epoch transition ledger. No per-frame diagnostic file I/O on the play path.
        if(_readbacks.Count>=64||_lastReadbackMode==mode&&_lastReadbackEpoch==epoch)return;
        var observation=_renderer!.LastReadbackObservation()??throw new GameException("DEV_READBACK_OBSERVATION");var resources=_renderer.Resources();
        if(resources.Poisoned||observation.SubmittedSerial!=observation.CompletedSerial)throw new GameException("DEV_READBACK_FENCE");
        _readbacks.Add(new(Environment.ProcessId,tick,epoch,mode,GameFormat.Hash(color),observation,resources));_lastReadbackMode=mode;_lastReadbackEpoch=epoch;
    }
    private ForwardFrameInput Input(GameState state,GameScene scene,string goalRaw,ForwardBinding binding)
        => _waterConfiguration is not null ? WaterInput(state,binding,_cachedMeshes!,_cachedMaterials!) : _atmospherePipeline?.ApplySun(Input(state,scene,goalRaw,binding,_cachedMeshes!,_cachedMaterials!,_gpuDisplayCamera)) ?? Input(state,scene,goalRaw,binding,_cachedMeshes!,_cachedMaterials!,_gpuDisplayCamera);
    private static ForwardFrameInput Input(GameState state,GameScene scene,string goalRaw,ForwardBinding binding,
        ForwardMesh[] meshes,ForwardMaterial[] materials,bool gpuDisplayCamera)
    {
        var p=state.Body.Position;float radius=Float(state.Body.RadiusRaw);float goal=Float(GameFormat.Raw(goalRaw));var instances=new List<ForwardInstance>{new(1,0,0,Matrix4x4.CreateScale(radius)*Matrix4x4.CreateTranslation(Float(p.XRaw),Float(p.YRaw),Float(p.ZRaw)),true,GravityGateModule.SphereId),new(2,2,1,Matrix4x4.CreateScale(2,1,1),false,"65000000-0000-4000-8000-000000000005"),new(4,1,3,Matrix4x4.CreateScale(.2f,.05f,1)*Matrix4x4.CreateTranslation(goal+.3f,.026f,0),false,"65000000-0000-4000-8000-000000000006")};
        foreach(var box in scene.Boxes)if(box.Enabled&&!state.GateOpen)instances.Add(new(3,1,2,Matrix4x4.CreateScale(Float(box.Half.XRaw),Float(box.Half.YRaw),Float(box.Half.ZRaw))*Matrix4x4.CreateTranslation(Float(box.Center.XRaw),Float(box.Center.YRaw),Float(box.Center.ZRaw)),true,box.Id));
        // These fixed Entity registrations have incarnation 1. Source identity and mesh/vertex
        // hashes are checked separately; simulation discontinuities reset the previous poses.
        var registered=instances.Select(instance=>instance with{MotionIdentity="gravity-gate/"+instance.SourceEntityId+"/registration-1"}).ToArray();
        UiQuad[] ui=state.Phase is "title" or "paused" or "options"?[new(.02f,.02f,.3f,.04f,new(.08f,.12f,.2f,1))]:state.Phase=="goal"?[new(.02f,.02f,.3f,.04f,new(.05f,.8f,.12f,1))]:[];return new(binding,new(meshes,materials,registered,gpuDisplayCamera?ForwardCamera.Game with{ViewProjection=ForwardCamera.Game.ViewProjection*Matrix4x4.CreateScale(1080f/1920f,1,1)}:ForwardCamera.Game),state.Settings.QualityProfile,true,true,ui);
    }
    private void ValidateSnapshot(DevSnapshot snapshot,DevVisualContract? knownValidatedVisual=null,DevVisualContract? frozenInitialVisual=null)
    {
        ValidateModuleSource();if(snapshot is null||snapshot.State is null||snapshot.SchemaVersion!=1)throw new GameException("DEV_PRESENTATION_SNAPSHOT");var sealedState=DevelopmentFormat.Seal(snapshot.State);if(snapshot.StateSha256!=sealedState.StateSha256||snapshot.ContentSha256!=sealedState.ContentSha256||Encoding.UTF8.GetByteCount(DevelopmentFormat.SnapshotJson(snapshot))>DevelopmentFormat.MaximumBytes)throw new GameException("DEV_PRESENTATION_HASH");if(snapshot.State.RuntimeScene.AssetManifestSha256!=_contentManifestSha256||snapshot.State.Game.State.AssetManifestSha256!=_contentManifestSha256)throw new GameException("DEV_PRESENTATION_CONTENT_COMPATIBILITY");var visual=snapshot.State.Visual;
        if(visual is null||visual.SchemaVersion!=1||visual.ManifestSha256!=DevelopmentFormat.VisualHash(visual)||visual.Assets is not{Length:8 or 9}||visual.Assets.Select(a=>a.Kind+"/"+a.StableId).Distinct(StringComparer.Ordinal).Count()!=visual.Assets.Length||visual.Assets.Count(a=>a.Kind=="render-pipeline")!=visual.Assets.Length-8)throw new GameException("DEV_PRESENTATION_VISUAL");
        RequireWaterVisual(visual);
        // Only an internally retained, fully validated visual may reuse its typed asset decoding.
        // The complete snapshot seal, byte bound, current module source and visual hash were checked above.
        if(knownValidatedVisual is not null&&SameVisual(visual,knownValidatedVisual))return;
        foreach(var asset in visual.Assets){if(asset is null||(asset.EncodingVersion!=1&&!(asset.Kind=="texture"&&asset.EncodingVersion==2||asset.Kind=="render-pipeline"&&asset.EncodingVersion is 2 or 3 or 4 or 5 or 6))||(asset.LogicalBytes<=0||asset.LogicalBytes>DevRenderPipelineBudget.AssetLimit(asset.Kind,asset.EncodingVersion))||!GameFormat.IsHash(asset.SourceSha256)||!GameFormat.IsHash(asset.CookedSha256))throw new GameException("DEV_PRESENTATION_ASSET");byte[] bytes=Convert.FromBase64String(asset.PayloadBase64);if(bytes.Length!=asset.LogicalBytes||GameFormat.Hash(bytes)!=asset.CookedSha256||asset.Kind is "mesh" or "texture" or "render-pipeline"&&asset.SourceSha256!=asset.CookedSha256)throw new GameException("DEV_PRESENTATION_ASSET_HASH");if(asset.Kind=="render-pipeline"){if(asset.StableId!="render-pipeline"||asset.LogicalBytes>(DevRenderPipelineBudget.IsBudgetEncoding(asset.EncodingVersion)?DevRenderPipelineBudget.AssetLimit(asset.Kind,asset.EncodingVersion):524288))throw new GameException("DEV_PIPELINE_ASSET");_=ReadPipeline(asset.EncodingVersion,bytes);continue;}var baseline=(frozenInitialVisual??InitialVisual).Assets.SingleOrDefault(a=>a.Kind==asset.Kind&&a.StableId==asset.StableId)??throw new GameException("DEV_PRESENTATION_ASSET_ID");if(asset.Kind=="mesh")_ =ForwardReloadPayload.DecodeMesh(asset.StableId,bytes,asset.SourceSha256);else if(asset.Kind=="texture"){_ =ForwardTexturePayload.Apply(_baseMaterials.Single(m=>m.Id==asset.StableId),bytes,asset.EncodingVersion,asset.CookedSha256);}else _=ForwardReloadPayload.DecodeFragment(bytes,asset.SourceSha256);if(asset.StableId is not("game-sphere" or "gltf-material-0" or "forward-fragment")&&(asset.CookedSha256!=baseline.CookedSha256||asset.SourceSha256!=baseline.SourceSha256))throw new GameException("DEV_PRESENTATION_RESTORE_UNSUPPORTED");}
    }
    private DevFrameBundle Bundle(DevCaptureContext context,DevSnapshot snapshot,ForwardFrameCapture capture,string observation)
    {
        string full=DevelopmentFormat.Canonical(snapshot.State),game=GameFormat.Canonical(snapshot.State.Game.State);if(capture.Binding.CanonicalState!=full||capture.Binding.StateSha256!=snapshot.StateSha256||capture.Binding.AssetHash!=snapshot.State.Visual.ManifestSha256||capture.Binding.RenderEpoch!=snapshot.State.RenderEpoch)throw new GameException("DEV_FRAME_NATIVE_BINDING");byte[] depth=new byte[capture.Depth.Length*4],ids=new byte[capture.ObjectIds.Length*4];for(int i=0;i<capture.Depth.Length;i++)BinaryPrimitives.WriteSingleLittleEndian(depth.AsSpan(i*4),capture.Depth[i]);for(int i=0;i<capture.ObjectIds.Length;i++)BinaryPrimitives.WriteUInt32LittleEndian(ids.AsSpan(i*4),capture.ObjectIds[i]);
        var key=new DevFrameKey(context.RunId,context.RunnerGeneration,context.ProcessId,context.RequestSequence,context.FrameSequence,snapshot.State.Game.State.Tick,snapshot.StateSha256,GameFormat.Hash(game),context.Build.BuildHash,snapshot.State.Goal.ActiveCodeSha256,snapshot.State.CodeEpoch,snapshot.State.SimEpoch,snapshot.State.RenderEpoch,snapshot.State.Visual.ManifestSha256,GameFormat.Hash(capture.ColorRgba),GameFormat.Hash(depth),GameFormat.Hash(ids));var objects=capture.Objects.Select(o=>Object(snapshot,o)).ToArray();return new(key,capture.Width,capture.Height,full,game,Convert.ToBase64String(capture.ColorRgba),Convert.ToBase64String(depth),Convert.ToBase64String(ids),objects,capture.PassTimings.Select(p=>new DevFramePass(p.PassId,p.CpuRecordMilliseconds,p.GpuMilliseconds,p.GpuUnavailableReason)).ToArray(),observation);
    }
    private DevFrameObject Object(DevSnapshot snapshot,ForwardObjectProvenance value)
    {
        if(_waterConfiguration is not null)return WaterObject(snapshot,value);
        bool goal=value.ObjectId==4;string path,symbol;byte[] source;
        if(goal){source=Convert.FromBase64String(snapshot.State.Goal.SourceUtf8Base64);if(GameFormat.Hash(source)!=snapshot.State.Goal.ActiveSourceSha256)throw new GameException("DEV_ACTIVE_SOURCE_HASH");string directory=Path.Combine(_evidenceDirectory,"active-sources");Directory.CreateDirectory(directory);path=Path.Combine(directory,snapshot.State.Goal.ActiveSourceSha256+".cs");if(File.Exists(path)){if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(source))throw new GameException("DEV_ACTIVE_SOURCE_FILE_CHANGED");}else File.WriteAllBytes(path,source);symbol="ReloadGameplay.Step";}
        else{path=Path.Combine(_module.ContentRoot,"GravityGateModule.cs");source=File.ReadAllBytes(path);if(GameFormat.Hash(source)!=_compiledModuleSourceSha256)throw new GameException("DEV_MODULE_SOURCE_CHANGED");symbol=value.ObjectId==3?"GravityGateModule.Colliders":"GravityGateModule.CreateScene";}
        string text=DevelopmentFormat.Utf8.GetString(source);string[] lines=text.Replace("\r\n","\n",StringComparison.Ordinal).Split('\n');string marker=goal?"long Step(":value.ObjectId==3?"Colliders(":"CreateScene(";int line=Array.FindIndex(lines,l=>l.Contains(marker,StringComparison.Ordinal))+1;if(line<=0)throw new GameException("DEV_SOURCE_SPAN_MISSING");string snippet=string.Join("\n",lines.Skip(Math.Max(0,line-1)).Take(5));string name=value.ObjectId switch{1=>"Sphere",2=>"Floor",3=>"Gate",4=>"Goal",_=>"Unknown"};string provenance="{\"entityId\":\""+value.SourceEntityId+"\",\"snapshotSha256\":\""+snapshot.StateSha256+"\",\"fields\":\"GameSave.State.Body Q32.32; RuntimeScene gate.Enabled field4; readonly presentation\",\"meshSha256\":\""+value.MeshAssetSha256+"\",\"materialSha256\":\""+value.MaterialAssetSha256+"\"}";return new(value.ObjectId,value.SourceEntityId,name,value.MeshId,value.MaterialId,symbol,path,line,GameFormat.Hash(source),snippet,provenance);
    }
    private static DevelopmentPipelinePackage ReadBudgetPipeline(byte[] bytes)
    {
        if(!bytes.AsSpan().StartsWith("DPV7"u8))throw new GameException("DEV_PIPELINE_ENCODING");
        return RenderPipelineArchive.Load(bytes,DevRenderPipelineBudget.InputBytes);
    }
    private static DevelopmentPipelinePackage ReadPipeline(int encoding,byte[] bytes)
        =>encoding switch{1=>DevelopmentPipelinePackage.Load(bytes),5=>ReadBudgetPipeline(bytes),2 or 3 or 6=>ReadProbePipeline(encoding,bytes).Package,4=>AtmospherePipelineAsset.Load(bytes).Package,_=>throw new GameException("DEV_PIPELINE_ENCODING")};
    private static StaticProbePipelineAsset ReadProbePipeline(int encoding,byte[] bytes)
    {
        var archive=RenderPipelineArchive.LoadProbe(bytes,DevRenderPipelineBudget.InputBytes);if(encoding==6?archive.Inspect().Version!=3:archive.Inspect().Version+1!=encoding)throw new GameException("DEV_PIPELINE_ENCODING");return archive;
    }
    private static DevAssetCandidate CopyCandidate(DevAssetCandidate candidate)
    {
        if(candidate is null||candidate.PayloadBase64 is null||candidate.PayloadBase64.Length>(long)DevRenderPipelineBudget.AssetLimit(candidate.Kind,candidate.EncodingVersion)*2||candidate.LogicalBytes<=0||candidate.LogicalBytes>DevRenderPipelineBudget.AssetLimit(candidate.Kind,candidate.EncodingVersion)||string.IsNullOrWhiteSpace(candidate.SourceDescriptor)||candidate.SourceDescriptor.Length>4096||candidate.SourceDescriptor.Any(char.IsControl))throw new GameException("DEV_ASSET_CANDIDATE");byte[] bytes=Convert.FromBase64String(candidate.PayloadBase64);if(bytes.Length!=candidate.LogicalBytes)throw new GameException("DEV_ASSET_BYTES");return candidate with{PayloadBase64=Convert.ToBase64String(bytes)};
    }
    private static DevFrameBundle CopyFrame(DevFrameBundle frame)=>frame with{Objects=frame.Objects.ToArray(),Passes=frame.Passes.ToArray()};
    private void ValidateModuleSource(){if(GameFormat.Hash(File.ReadAllBytes(Path.Combine(_module.ContentRoot,"GravityGateModule.cs")))!=_compiledModuleSourceSha256)throw new GameException("DEV_MODULE_SOURCE_CHANGED");}
    private static float Float(long raw)=>(float)((double)raw/4294967296.0);
    private void Retire(ForwardRenderer renderer,long epoch,string reason)
    {
        renderer.Dispose();var observation=renderer.DevelopmentObservation();_retirements.Add(new(Environment.ProcessId,epoch,reason,renderer.Resources(),observation.DeviceWaitIdleResult,observation.DeviceDestroyed));Directory.CreateDirectory(_evidenceDirectory);
        File.WriteAllText(Path.Combine(_evidenceDirectory,"renderer-retirements.json"),JsonSerializer.Serialize(_retirements.ToArray(),DevelopmentReadbackJson.Default.DevelopmentRendererRetirementArray)+"\n",DevelopmentFormat.Utf8);
    }
    public void Dispose(){if(_disposed)return;_giScheduler?.Dispose();try{DisconnectGpu();DisposeStagedAssets();}finally{DisposeGpuRenderThread();}DisposeAutomaticGi();DisposeAtmosphere();_disposed=true;if(_renderer is not null){Retire(_renderer,_cachedRenderEpoch,"dispose");Directory.CreateDirectory(_evidenceDirectory);File.WriteAllText(Path.Combine(_evidenceDirectory,"renderer-readbacks.json"),JsonSerializer.Serialize(_readbacks.ToArray(),DevelopmentReadbackJson.Default.DevelopmentReadbackEvidenceArray)+"\n",DevelopmentFormat.Utf8);File.WriteAllText(Path.Combine(_evidenceDirectory,"renderer-dispose.json"),JsonSerializer.Serialize(_renderer.DevelopmentObservation(),ForwardReloadJson.Default.ForwardReloadObservation)+"\n",DevelopmentFormat.Utf8);}}
}
