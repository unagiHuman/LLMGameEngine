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
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=false)]
[JsonSerializable(typeof(DevelopmentReadbackEvidence[]))]
internal partial class DevelopmentReadbackJson:JsonSerializerContext;

/// <summary>Opt-in sample glue. Full fixed-point DTOs are read only; presentation floats never return to gameplay.</summary>
public sealed class DevelopmentPresentation:IDisposable,IDevAssetProvider,IDevRawPreviewProvider
{
    private readonly GravityGateModule _module;
    private readonly ForwardShaderPaths _paths;
    private readonly ForwardMaterial[] _baseMaterials;
    private readonly string _evidenceDirectory;
    private readonly string _compiledModuleSourceSha256,_contentManifestSha256;
    private ForwardRenderer? _renderer;
    private DevFrameBundle? _lastFrame;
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
    public DevVisualContract InitialVisual{get;}
    public ForwardNativeResources? Resources=>_renderer?.Resources();
    public DevelopmentPresentation(GravityGateModule module,string shaderDirectory,string developmentShaderDirectory,string evidenceDirectory,string compiledModuleSourceSha256)
    {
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
    private DevVisualContract PrepareCore(DevAssetCandidate candidate,DevSnapshot before)
    {
        ValidateSnapshot(before);var copied=CopyCandidate(candidate);if(copied.ExpectedRenderEpoch!=before.State.RenderEpoch)throw new GameException("DEV_RENDER_EPOCH_STALE");
        if(copied.Kind=="mesh"&&copied.StableId!="game-sphere"||copied.Kind=="texture"&&copied.StableId!="gltf-material-0"||copied.Kind=="forward-fragment"&&copied.StableId!="forward-fragment")throw new GameException("DEV_ASSET_TARGET_UNSUPPORTED");
        byte[] payload=Convert.FromBase64String(copied.PayloadBase64);ForwardReloadPayload.Validate(new(copied.Kind,copied.StableId,copied.EncodingVersion,copied.SourceSha256,copied.CookedSha256,payload,copied.ExpectedRenderEpoch));
        var asset=new DevVisualAsset(copied.Kind,copied.StableId,copied.EncodingVersion,copied.SourceSha256,copied.CookedSha256,copied.LogicalBytes,copied.SourceDescriptor,copied.PayloadBase64);bool found=false;var assets=before.State.Visual.Assets.Select(a=>{if(a.Kind!=asset.Kind||a.StableId!=asset.StableId)return a;found=true;return asset;}).ToArray();if(!found)throw new GameException("DEV_ASSET_TARGET_UNKNOWN");return DevelopmentFormat.SealVisual(assets);
    }
    public DevAssetApply Apply(DevCaptureContext context,DevSnapshot before,DevSnapshot prepared,DevAssetCandidate candidate)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);candidate=CopyCandidate(candidate);var expected=Prepare(candidate,before);ValidateSnapshot(prepared);
        if(prepared.State.RenderEpoch!=before.State.RenderEpoch+1||prepared.State.Visual.ManifestSha256!=expected.ManifestSha256||JsonSerializer.Serialize(before.State.Game,GameJson.Default.GameSave)!=JsonSerializer.Serialize(prepared.State.Game,GameJson.Default.GameSave)||prepared.State.CodeEpoch!=before.State.CodeEpoch||prepared.State.SimEpoch!=before.State.SimEpoch||prepared.State.Goal!=before.State.Goal)throw new GameException("DEV_ASSET_PREPARED_STATE");
        if(_renderer is null||_lastFrame is null||_lastFrame.Key.FullStateSha256!=before.StateSha256)throw new GameException("DEV_ASSET_FRAME_NOT_READY");
        var input=Extract(context,prepared);byte[] bytes=Convert.FromBase64String(candidate.PayloadBase64);var native=_renderer.TryReload(new(candidate.Kind,candidate.StableId,candidate.EncodingVersion,candidate.SourceSha256,candidate.CookedSha256,bytes,candidate.ExpectedRenderEpoch),input);
        string observation=JsonSerializer.Serialize(native.Observation,ForwardReloadJson.Default.ForwardReloadObservation);string exchangeObservation=JsonSerializer.Serialize(native.Observation with{ShadowDepthFloat32LittleEndianBase64=null},ForwardReloadJson.Default.ForwardReloadObservation);
        if(!native.Observation.Accepted){CacheVisual(before.State.Visual,before.State.RenderEpoch);return new(new(false,native.Observation.Code,candidate.TxId,before.State.Visual,before.State.RenderEpoch,exchangeObservation),CopyFrame(_lastFrame));}
        if(native.Capture is null)throw new GameException("DEV_ASSET_CAPTURE_MISSING");_preparedPreview=_renderer.PrepareDevelopmentPreview();RecordReadback("full",prepared.State.Game.State.Tick,prepared.State.RenderEpoch,native.Capture.ColorRgba);var bundle=Bundle(context,prepared,native.Capture,observation);_lastFrame=bundle;return new(new(true,null,candidate.TxId,prepared.State.Visual,prepared.State.RenderEpoch,exchangeObservation),CopyFrame(bundle));
    }
    public DevFrameBundle Capture(DevCaptureContext context,DevSnapshot snapshot)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);ValidateSnapshot(snapshot);var input=Extract(context,snapshot);bool initial=_renderer is null;
        if(initial){if(GameFormat.Hash(File.ReadAllBytes(_paths.Fragment))!=ForwardReloadPayload.OriginalSpirvSha256)throw new GameException("DEV_BASE_FRAGMENT_HASH");_renderer=new(_paths);}
        var shader=snapshot.State.Visual.Assets.Single(a=>a.Kind=="forward-fragment");var capture=_renderer!.CaptureDevelopment(input,initial?Convert.FromBase64String(shader.PayloadBase64):null,initial?shader.SourceSha256:null);_preparedPreview=_renderer.PrepareDevelopmentPreview();RecordReadback("full",snapshot.State.Game.State.Tick,snapshot.State.RenderEpoch,capture.ColorRgba);string observation=JsonSerializer.Serialize(_renderer.DevelopmentObservation(),ForwardReloadJson.Default.ForwardReloadObservation);var bundle=Bundle(context,snapshot,capture,observation);_lastFrame=bundle;return CopyFrame(bundle);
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
        var materials=_baseMaterials.Select(material=>{var asset=assets.Single(a=>a.Kind=="texture"&&a.StableId==material.Id);return material with{BaseColorSrgbRgba=Convert.FromBase64String(asset.PayloadBase64),AssetSha256=asset.CookedSha256,ImportTextureSha256=asset.CookedSha256};}).ToArray();
        _cachedMeshes=meshes;_cachedMaterials=materials;_cachedVisualHash=visual.ManifestSha256;_cachedRenderEpoch=renderEpoch;
    }
    public DevPreviewFrame CapturePreview(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene)=>Preview(context,view,scene,false);
    public DevPreviewFrame CaptureRawPreview(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene)=>Preview(context,view,scene,true);
    private DevPreviewFrame Preview(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene,bool raw)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        if(context is null||view is null||scene is null||context.ProcessId!=Environment.ProcessId||context.RunnerGeneration<=0||context.RequestSequence<=0||context.PreviewFrameSequence<=0||!GameFormat.IsHash(context.BuildHash)||!GameFormat.IsHash(context.SourceScopeSha256))throw new GameException("DEV_PREVIEW_CONTEXT");
        if(_renderer is null||_cachedMeshes is null||_cachedMaterials is null||_cachedVisualHash!=view.VisualManifestSha256||_cachedRenderEpoch!=view.RenderEpoch)throw new GameException("DEV_PREVIEW_STATIC_CACHE");
        if(scene.SceneSha256!=view.Game.SceneSha256||scene.AssetManifestSha256!=_contentManifestSha256||view.Game.AssetManifestSha256!=_contentManifestSha256||view.GameStateSha256!=GameFormat.Hash(GameFormat.Canonical(view.Game)))throw new GameException("DEV_PREVIEW_STATE");
        string canonical="p6-preview-state-v1\n"+DevelopmentFormat.PreviewCanonical(view),hash=DevelopmentFormat.PreviewHash(view);
        var binding=new ForwardBinding(context.RunId,context.BuildHash,canonical,hash,view.VisualManifestSha256,checked((int)view.Game.Tick),checked((uint)view.SimEpoch),checked((uint)view.RenderEpoch));
        var input=Input(view.Game,scene,view.GoalThresholdRaw,binding);
        ForwardBinding capturedBinding;byte[] color;int width,height;ForwardPassTiming[] timings;
        if(_fullPreviewReadback)
        {var capture=_renderer.CaptureDevelopment(input);capturedBinding=capture.Binding;color=capture.ColorRgba;width=capture.Width;height=capture.Height;timings=capture.PassTimings;}
        else if(_legacyPreparation)
        {var capture=_renderer.CaptureDevelopmentPreview(input);capturedBinding=capture.Binding;color=capture.ColorRgba;width=capture.Width;height=capture.Height;timings=capture.PassTimings;}
        else
        {var handle=_preparedPreview??throw new GameException("DEV_PREVIEW_PREPARED_MISSING");var dynamic=new ForwardPreviewFrameInput(input.Binding,input.Scene.Camera,input.Scene.Instances,input.Profile,input.ShadowEnabled,input.Instanced,input.Ui);var capture=_renderer.CaptureDevelopmentPreview(handle,dynamic);capturedBinding=capture.Binding;color=capture.ColorRgba;width=capture.Width;height=capture.Height;timings=capture.PassTimings;}
        if(capturedBinding.CanonicalState!=canonical||capturedBinding.StateSha256!=hash||capturedBinding.AssetHash!=view.VisualManifestSha256||capturedBinding.Tick!=view.Game.Tick||capturedBinding.SimEpoch!=view.SimEpoch||capturedBinding.RenderEpoch!=view.RenderEpoch)throw new GameException("DEV_PREVIEW_NATIVE_BINDING");
        RecordReadback(_fullPreviewReadback?"preview-full":"preview-color",view.Game.Tick,view.RenderEpoch,color);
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
    {
        var p=state.Body.Position;float radius=Float(state.Body.RadiusRaw);float goal=Float(GameFormat.Raw(goalRaw));var instances=new List<ForwardInstance>{new(1,0,0,Matrix4x4.CreateScale(radius)*Matrix4x4.CreateTranslation(Float(p.XRaw),Float(p.YRaw),Float(p.ZRaw)),true,GravityGateModule.SphereId),new(2,2,1,Matrix4x4.CreateScale(2,1,1),false,"65000000-0000-4000-8000-000000000005"),new(4,1,3,Matrix4x4.CreateScale(.2f,.05f,1)*Matrix4x4.CreateTranslation(goal+.3f,.026f,0),false,"65000000-0000-4000-8000-000000000006")};
        foreach(var box in scene.Boxes)if(box.Enabled&&!state.GateOpen)instances.Add(new(3,1,2,Matrix4x4.CreateScale(Float(box.Half.XRaw),Float(box.Half.YRaw),Float(box.Half.ZRaw))*Matrix4x4.CreateTranslation(Float(box.Center.XRaw),Float(box.Center.YRaw),Float(box.Center.ZRaw)),true,box.Id));
        UiQuad[] ui=state.Phase is "title" or "paused" or "options"?[new(.02f,.02f,.3f,.04f,new(.08f,.12f,.2f,1))]:state.Phase=="goal"?[new(.02f,.02f,.3f,.04f,new(.05f,.8f,.12f,1))]:[];return new(binding,new(_cachedMeshes!,_cachedMaterials!,instances.ToArray(),ForwardCamera.Game),state.Settings.QualityProfile,true,true,ui);
    }
    private void ValidateSnapshot(DevSnapshot snapshot)
    {
        ValidateModuleSource();if(snapshot is null||snapshot.State is null||snapshot.SchemaVersion!=1)throw new GameException("DEV_PRESENTATION_SNAPSHOT");var sealedState=DevelopmentFormat.Seal(snapshot.State);if(snapshot.StateSha256!=sealedState.StateSha256||snapshot.ContentSha256!=sealedState.ContentSha256||Encoding.UTF8.GetByteCount(DevelopmentFormat.SnapshotJson(snapshot))>DevelopmentFormat.MaximumBytes)throw new GameException("DEV_PRESENTATION_HASH");if(snapshot.State.RuntimeScene.AssetManifestSha256!=_contentManifestSha256||snapshot.State.Game.State.AssetManifestSha256!=_contentManifestSha256)throw new GameException("DEV_PRESENTATION_CONTENT_COMPATIBILITY");var visual=snapshot.State.Visual;
        if(visual is null||visual.SchemaVersion!=1||visual.ManifestSha256!=DevelopmentFormat.VisualHash(visual)||visual.Assets is not{Length:8}||visual.Assets.Select(a=>a.Kind+"/"+a.StableId).Distinct(StringComparer.Ordinal).Count()!=8)throw new GameException("DEV_PRESENTATION_VISUAL");
        foreach(var asset in visual.Assets){if(asset is null||asset.EncodingVersion!=1||asset.LogicalBytes is <=0 or >ForwardReloadPayload.MaximumPayloadBytes||!GameFormat.IsHash(asset.SourceSha256)||!GameFormat.IsHash(asset.CookedSha256))throw new GameException("DEV_PRESENTATION_ASSET");byte[] bytes=Convert.FromBase64String(asset.PayloadBase64);if(bytes.Length!=asset.LogicalBytes||GameFormat.Hash(bytes)!=asset.CookedSha256||asset.Kind is "mesh" or "texture"&&asset.SourceSha256!=asset.CookedSha256)throw new GameException("DEV_PRESENTATION_ASSET_HASH");var baseline=InitialVisual.Assets.SingleOrDefault(a=>a.Kind==asset.Kind&&a.StableId==asset.StableId)??throw new GameException("DEV_PRESENTATION_ASSET_ID");if(asset.Kind=="mesh")_ =ForwardReloadPayload.DecodeMesh(asset.StableId,bytes,asset.SourceSha256);else if(asset.Kind=="texture"){if(bytes.Length!=4||bytes[3]!=255)throw new GameException("DEV_PRESENTATION_TEXTURE");}else _=ForwardReloadPayload.DecodeFragment(bytes,asset.SourceSha256);if(asset.StableId is not("game-sphere" or "gltf-material-0" or "forward-fragment")&&(asset.CookedSha256!=baseline.CookedSha256||asset.SourceSha256!=baseline.SourceSha256))throw new GameException("DEV_PRESENTATION_RESTORE_UNSUPPORTED");}
    }
    private DevFrameBundle Bundle(DevCaptureContext context,DevSnapshot snapshot,ForwardFrameCapture capture,string observation)
    {
        string full=DevelopmentFormat.Canonical(snapshot.State),game=GameFormat.Canonical(snapshot.State.Game.State);if(capture.Binding.CanonicalState!=full||capture.Binding.StateSha256!=snapshot.StateSha256||capture.Binding.AssetHash!=snapshot.State.Visual.ManifestSha256||capture.Binding.RenderEpoch!=snapshot.State.RenderEpoch)throw new GameException("DEV_FRAME_NATIVE_BINDING");byte[] depth=new byte[capture.Depth.Length*4],ids=new byte[capture.ObjectIds.Length*4];for(int i=0;i<capture.Depth.Length;i++)BinaryPrimitives.WriteSingleLittleEndian(depth.AsSpan(i*4),capture.Depth[i]);for(int i=0;i<capture.ObjectIds.Length;i++)BinaryPrimitives.WriteUInt32LittleEndian(ids.AsSpan(i*4),capture.ObjectIds[i]);
        var key=new DevFrameKey(context.RunId,context.RunnerGeneration,context.ProcessId,context.RequestSequence,context.FrameSequence,snapshot.State.Game.State.Tick,snapshot.StateSha256,GameFormat.Hash(game),context.Build.BuildHash,snapshot.State.Goal.ActiveCodeSha256,snapshot.State.CodeEpoch,snapshot.State.SimEpoch,snapshot.State.RenderEpoch,snapshot.State.Visual.ManifestSha256,GameFormat.Hash(capture.ColorRgba),GameFormat.Hash(depth),GameFormat.Hash(ids));var objects=capture.Objects.Select(o=>Object(snapshot,o)).ToArray();return new(key,capture.Width,capture.Height,full,game,Convert.ToBase64String(capture.ColorRgba),Convert.ToBase64String(depth),Convert.ToBase64String(ids),objects,capture.PassTimings.Select(p=>new DevFramePass(p.PassId,p.CpuRecordMilliseconds,p.GpuMilliseconds,p.GpuUnavailableReason)).ToArray(),observation);
    }
    private DevFrameObject Object(DevSnapshot snapshot,ForwardObjectProvenance value)
    {
        bool goal=value.ObjectId==4;string path,symbol;byte[] source;
        if(goal){source=Convert.FromBase64String(snapshot.State.Goal.SourceUtf8Base64);if(GameFormat.Hash(source)!=snapshot.State.Goal.ActiveSourceSha256)throw new GameException("DEV_ACTIVE_SOURCE_HASH");string directory=Path.Combine(_evidenceDirectory,"active-sources");Directory.CreateDirectory(directory);path=Path.Combine(directory,snapshot.State.Goal.ActiveSourceSha256+".cs");if(File.Exists(path)){if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(source))throw new GameException("DEV_ACTIVE_SOURCE_FILE_CHANGED");}else File.WriteAllBytes(path,source);symbol="ReloadGameplay.Step";}
        else{path=Path.Combine(_module.ContentRoot,"GravityGateModule.cs");source=File.ReadAllBytes(path);if(GameFormat.Hash(source)!=_compiledModuleSourceSha256)throw new GameException("DEV_MODULE_SOURCE_CHANGED");symbol=value.ObjectId==3?"GravityGateModule.Colliders":"GravityGateModule.CreateScene";}
        string text=DevelopmentFormat.Utf8.GetString(source);string[] lines=text.Replace("\r\n","\n",StringComparison.Ordinal).Split('\n');string marker=goal?"long Step(":value.ObjectId==3?"Colliders(":"CreateScene(";int line=Array.FindIndex(lines,l=>l.Contains(marker,StringComparison.Ordinal))+1;if(line<=0)throw new GameException("DEV_SOURCE_SPAN_MISSING");string snippet=string.Join("\n",lines.Skip(Math.Max(0,line-1)).Take(5));string name=value.ObjectId switch{1=>"Sphere",2=>"Floor",3=>"Gate",4=>"Goal",_=>"Unknown"};string provenance="{\"entityId\":\""+value.SourceEntityId+"\",\"snapshotSha256\":\""+snapshot.StateSha256+"\",\"fields\":\"GameSave.State.Body Q32.32; RuntimeScene gate.Enabled field4; readonly presentation\",\"meshSha256\":\""+value.MeshAssetSha256+"\",\"materialSha256\":\""+value.MaterialAssetSha256+"\"}";return new(value.ObjectId,value.SourceEntityId,name,value.MeshId,value.MaterialId,symbol,path,line,GameFormat.Hash(source),snippet,provenance);
    }
    private static DevAssetCandidate CopyCandidate(DevAssetCandidate candidate)
    {
        if(candidate is null||candidate.PayloadBase64 is null||candidate.PayloadBase64.Length>ForwardReloadPayload.MaximumPayloadBytes*2||candidate.LogicalBytes is <=0 or >ForwardReloadPayload.MaximumPayloadBytes||string.IsNullOrWhiteSpace(candidate.SourceDescriptor)||candidate.SourceDescriptor.Length>4096||candidate.SourceDescriptor.Any(char.IsControl))throw new GameException("DEV_ASSET_CANDIDATE");byte[] bytes=Convert.FromBase64String(candidate.PayloadBase64);if(bytes.Length!=candidate.LogicalBytes)throw new GameException("DEV_ASSET_BYTES");return candidate with{PayloadBase64=Convert.ToBase64String(bytes)};
    }
    private static DevFrameBundle CopyFrame(DevFrameBundle frame)=>frame with{Objects=frame.Objects.ToArray(),Passes=frame.Passes.ToArray()};
    private void ValidateModuleSource(){if(GameFormat.Hash(File.ReadAllBytes(Path.Combine(_module.ContentRoot,"GravityGateModule.cs")))!=_compiledModuleSourceSha256)throw new GameException("DEV_MODULE_SOURCE_CHANGED");}
    private static float Float(long raw)=>(float)((double)raw/4294967296.0);
    public void Dispose(){if(_disposed)return;_disposed=true;if(_renderer is not null){_renderer.Dispose();Directory.CreateDirectory(_evidenceDirectory);File.WriteAllText(Path.Combine(_evidenceDirectory,"renderer-readbacks.json"),JsonSerializer.Serialize(_readbacks.ToArray(),DevelopmentReadbackJson.Default.DevelopmentReadbackEvidenceArray)+"\n",DevelopmentFormat.Utf8);File.WriteAllText(Path.Combine(_evidenceDirectory,"renderer-dispose.json"),JsonSerializer.Serialize(_renderer.DevelopmentObservation(),ForwardReloadJson.Default.ForwardReloadObservation)+"\n",DevelopmentFormat.Utf8);}}
}
