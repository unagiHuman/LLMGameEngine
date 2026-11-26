using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal static class DevelopmentPipelineProbe
{
    internal static DevelopmentPipelinePackage LoadPipeline(byte[] bytes)=>RenderPipelineArchive.Load(bytes,DevRenderPipelineBudget.InputBytes);
    internal static byte[] ReadPayload(string path)
    {
        var info=new FileInfo(path);if(!info.Exists||info.Length<4)throw new GameException("DEV_PIPELINE_PAYLOAD_BOUNDS");
        using var input=File.OpenRead(path);Span<byte> magic=stackalloc byte[4];input.ReadExactly(magic);
        if(!magic.SequenceEqual("DPA1"u8))return RenderPipelineArchive.Read(path,DevRenderPipelineBudget.InputBytes);
        if(info.Length>524288)throw new GameException("DEV_PIPELINE_PAYLOAD_BOUNDS");
        byte[] bytes=File.ReadAllBytes(info.FullName);
        if(bytes.AsSpan().StartsWith("DPA1"u8))_=AtmospherePipelineAsset.Load(bytes);
        else _=LoadPipeline(bytes);
        return bytes;
    }
    internal static DevAssetCandidate Candidate(byte[] bytes,long epoch)
    {
        int encoding=bytes.AsSpan().StartsWith("DPA1"u8)?4:bytes.AsSpan().StartsWith("DPV7"u8)?5:
            bytes.AsSpan().StartsWith("TPB3"u8)?6:bytes.AsSpan().StartsWith("TPB2"u8)?3:bytes.AsSpan().StartsWith("TPB1"u8)?2:1;
        if(DevRenderPipelineBudget.IsBudgetEncoding(encoding))PipelineArchiveBudget.ValidateCheckpoint(bytes.Length,0,DevelopmentFormat.MaximumBytes);
        return new(Guid.NewGuid().ToString("D"),"render-pipeline","render-pipeline",encoding,GameFormat.Hash(bytes),GameFormat.Hash(bytes),bytes.Length,"Portable development Pipeline",Convert.ToBase64String(bytes),epoch,"Console development Pipeline");
    }
    internal static async Task Run(DevelopmentController controller,DevelopmentConfiguration config,string payloadPath,string? settingsPath,string? failurePath,List<GameCheck> checks,List<string> captures)
    {
        if(config.Cpu)throw new GameException("DEV_PIPELINE_GPU_REQUIRED");
        void Check(string name,bool passed,string detail=""){checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_PIPELINE_PROBE_"+name);}
        var client=controller.Client;var initial=client.Accepted;int pid=client.ProcessId;byte[] payload=ReadPayload(payloadPath);var initialPackage=LoadPipeline(payload);var settings=initialPackage.Settings;bool temporal=initialPackage.ColorPipeline?.InspectHistory().Length>0;
        long HistoryFrames(DevReply reply){using var doc=JsonDocument.Parse(reply.Frame!.RendererObservationJson);return doc.RootElement.GetProperty("temporalHistory").GetProperty("caches")[0].GetProperty("frames").GetInt64();}
        string Game(DevReply reply)=>JsonSerializer.Serialize(reply.Snapshot.State.Game,GameJson.Default.GameSave);
        Check("pipeline-original-v1-eight-assets",initial.Snapshot.State.Visual.Assets.Length==8&&!initial.Snapshot.State.Visual.Assets.Any(a=>a.Kind=="render-pipeline"));
        var changed=await client.Request("asset",asset:Candidate(payload,initial.Snapshot.State.RenderEpoch));
        Check("pipeline-actual-exchange",changed.Status=="ok"&&changed.AssetUpdate is{Applied:true}&&changed.Snapshot.State.RenderEpoch==initial.Snapshot.State.RenderEpoch+1&&client.ProcessId==pid);
        Check("pipeline-complete-visual",changed.Snapshot.State.Visual.Assets.Length==9&&changed.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="render-pipeline") is{EncodingVersion:1,StableId:"render-pipeline"} asset&&Convert.FromBase64String(asset.PayloadBase64).AsSpan().SequenceEqual(payload));
        Check("pipeline-game-code-sim-held",Game(changed)==Game(initial)&&changed.Snapshot.State.CodeEpoch==initial.Snapshot.State.CodeEpoch&&changed.Snapshot.State.SimEpoch==initial.Snapshot.State.SimEpoch);
        string[] declaredPasses=initialPackage.ColorPipeline?.Inspect().Select(p=>p.Id).ToArray()??["tone-color-pass"];
        Check("pipeline-output-extent",changed.Frame is{} first&&first.Width==settings.OutputWidth&&first.Height==settings.OutputHeight&&declaredPasses.All(id=>first.Passes.Any(p=>p.PassId==id)));
        Check("pipeline-original-snapshot-isolated",initial.Snapshot.State.Visual.Assets.Length==8);
        byte[] rgba=Enumerable.Range(0,15).SelectMany(i=>new byte[]{(byte)(i%2==0?224:32),80,160,255}).ToArray();byte[] texture=ForwardTexturePayload.Encode(new Texture2DAsset(3,5,rgba,filter:TextureFilter.Linear,address:TextureAddress.Repeat,generateMips:true));
        var textured=await client.Request("asset",asset:new(Guid.NewGuid().ToString("D"),"texture","gltf-material-0",2,GameFormat.Hash(texture),GameFormat.Hash(texture),texture.Length,"Pipeline linear Texture",Convert.ToBase64String(texture),changed.Snapshot.State.RenderEpoch,"Pipeline linear Texture"));
        Check("pipeline-linear-texture-exchange",textured.Status=="ok"&&textured.AssetUpdate is{Applied:true}&&textured.Snapshot.State.RenderEpoch==changed.Snapshot.State.RenderEpoch+1&&(initialPackage.ColorPipeline is not null||textured.Frame!.Key.ColorSha256!=changed.Frame!.Key.ColorSha256)&&textured.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="texture"&&a.StableId=="gltf-material-0").CookedSha256==GameFormat.Hash(texture));
        byte[] mesh=ForwardReloadPayload.EncodeMesh(ForwardReloadPayload.FixtureQuad("game-sphere",.75f));
        var meshed=await client.Request("asset",asset:new(Guid.NewGuid().ToString("D"),"mesh","game-sphere",1,GameFormat.Hash(mesh),GameFormat.Hash(mesh),mesh.Length,"Pipeline mesh",Convert.ToBase64String(mesh),textured.Snapshot.State.RenderEpoch,"Pipeline mesh"));
        Check("pipeline-mesh-exchange",meshed.Status=="ok"&&meshed.Frame!.Key.ObjectIdsSha256!=textured.Frame!.Key.ObjectIdsSha256&&Game(meshed)==Game(initial));
        if(settingsPath is not null)
        {
            byte[] alternate=ReadPayload(settingsPath);var alteredSettings=LoadPipeline(alternate).Settings;var before=client.Accepted;
            Check("pipeline-settings-fixture-differs",!alternate.AsSpan().SequenceEqual(payload)&&alteredSettings.Exposure!=settings.Exposure&&alteredSettings.RenderWidth==settings.RenderWidth&&alteredSettings.RenderHeight==settings.RenderHeight);
            var adjusted=await client.Request("asset",asset:Candidate(alternate,before.Snapshot.State.RenderEpoch));
            Check("pipeline-settings-only-exchange",adjusted.Status=="ok"&&adjusted.Snapshot.State.RenderEpoch==before.Snapshot.State.RenderEpoch+1&&Game(adjusted)==Game(before)&&adjusted.Frame!.Key.ColorSha256!=before.Frame!.Key.ColorSha256);
            payload=alternate;settings=alteredSettings;temporal=LoadPipeline(alternate).ColorPipeline?.InspectHistory().Length>0;
        }
        var played=await client.Request("play");long playedFrames=temporal?HistoryFrames(played):0;await client.AdvancePlayback(7);var preview=client.Preview;
        Check("pipeline-binary-preview",preview?.Frame is{ColorRgbaBytes:not null} frame&&frame.Width==settings.OutputWidth&&frame.Height==settings.OutputHeight&&preview.View.Game.Tick==7&&frame.Key.RenderEpoch==client.Accepted.Snapshot.State.RenderEpoch);
        var sync=await client.Synchronize();Check("pipeline-preview-to-full-color",preview?.Frame?.Key.ColorSha256==sync.Frame?.Key.ColorSha256&&sync.Snapshot.State.Game.State.Tick==7);
        long syncedFrames=temporal?HistoryFrames(sync):0;var paused=await client.Request("pause");var captured=await client.Request("capture");
        if(temporal)Check("pipeline-temporal-diagnostics-do-not-advance",syncedFrames==playedFrames+1&&HistoryFrames(paused)==syncedFrames&&HistoryFrames(captured)==syncedFrames&&sync.Frame!.Key.ColorSha256==captured.Frame!.Key.ColorSha256);
        Check("pipeline-complete-capture",captured.Status=="ok"&&DevelopmentFormat.SnapshotJson(captured.Snapshot)==DevelopmentFormat.SnapshotJson(paused.Snapshot)&&captured.Frame!.Key.FullStateSha256==captured.StateSha256);
        DevelopmentClient.ValidatePlanesAndSource(captured.Frame!);Check("pipeline-native-depth-id-source",Convert.FromBase64String(captured.Frame!.DepthFloat32LittleEndianBase64).Length==settings.OutputWidth*settings.OutputHeight*4&&Convert.FromBase64String(captured.Frame.ObjectIdsUInt32LittleEndianBase64).Any(b=>b!=0)&&captured.Frame.Objects.Any(o=>o.ObjectId==1));
        string captureDirectory=Path.Combine(config.Output,"pipeline-capture");client.Capture(captureDirectory);captures.Add(captureDirectory);
        Check("pipeline-snapshot-four-mib",new FileInfo(Path.Combine(captureDirectory,"snapshot.json")).Length<=DevelopmentFormat.MaximumBytes);
        using(var observation=JsonDocument.Parse(captured.Frame!.RendererObservationJson))
        {
            var root=observation.RootElement;var package=LoadPipeline(payload);var actual=root.GetProperty("pipelineSettings");
            Check("pipeline-owned-package-provenance",root.GetProperty("pipelinePayloadSha256").GetString()==captured.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="render-pipeline").CookedSha256&&root.GetProperty("materialCacheKey").GetString()==package.MaterialCacheKey&&root.GetProperty("postCacheKey").GetString()==package.PostCacheKey&&actual.GetProperty("renderWidth").GetInt32()==settings.RenderWidth&&actual.GetProperty("renderHeight").GetInt32()==settings.RenderHeight&&actual.GetProperty("exposure").GetSingle()==settings.Exposure);
            Check("pipeline-material-abi-provenance",root.GetProperty("materialBindingAbi").GetString()==package.MaterialBindingAbi&&root.GetProperty("materialIrSchemaVersion").GetInt32()==package.MaterialIrSchemaVersion);
            if(package.MaterialSurfaceOutputs is {} surface){var fields=root.GetProperty("materialSurfaceOutputs");Check("pipeline-material-surface-provenance",fields.GetProperty("baseColor").GetInt32()==surface.BaseColor&&fields.GetProperty("metallic").GetInt32()==surface.Metallic&&fields.GetProperty("roughness").GetInt32()==surface.Roughness&&fields.GetProperty("emission").GetInt32()==surface.Emission&&fields.GetProperty("normal").GetInt32()==surface.Normal);}
            if(package.MaterialPrograms is {} library)
            {
                var catalog=root.GetProperty("materialPrograms").EnumerateArray().ToArray();var bindings=root.GetProperty("materialProgramBindings").EnumerateArray().ToArray();
                bool matched=root.GetProperty("pipelinePayloadVersion").GetInt32()==3&&catalog.Length==library.Programs.Count&&bindings.Length>=Math.Min(2,library.Defaults.Count);
                foreach(var entry in catalog){string id=entry.GetProperty("id").GetString()!;matched&=library.Programs.TryGetValue(id,out var p)&&entry.GetProperty("cacheKey").GetString()==p.Manifest.CacheKey&&entry.GetProperty("bindingAbi").GetString()==p.Manifest.BindingAbi;}
                foreach(var binding in bindings)
                {
                    string id=binding.GetProperty("programId").GetString()!,materialId=binding.GetProperty("materialId").GetString()!;var p=library.Package(id);
                    matched&=binding.GetProperty("cacheKey").GetString()==p.Manifest.CacheKey&&binding.GetProperty("fragmentSha256").GetString()==p.Manifest.Products.Single(v=>v.Name=="hdr").BinarySha256&&binding.GetProperty("shadowSha256").GetString()==p.Manifest.Products.Single(v=>v.Name=="shadow").BinarySha256;
                    if(!library.Defaults.TryGetValue(materialId,out var declared)){matched=false;continue;}
                    matched&=declared.ProgramId==id&&binding.GetProperty("bindingSha256").GetString()==declared.ContentSha256;
                    var uniforms=binding.GetProperty("uniforms").EnumerateArray().ToArray();matched&=uniforms.Length==declared.Uniforms.Count;
                    foreach(var u in uniforms)matched&=declared.Uniforms.TryGetValue(u.GetProperty("name").GetString()!,out var values)&&u.GetProperty("value").EnumerateArray().Select(v=>v.GetSingle()).SequenceEqual(values);
                    var textures=binding.GetProperty("textures").EnumerateArray().ToArray();matched&=textures.Length==declared.Textures.Count;
                    foreach(var t in textures)matched&=declared.Textures.TryGetValue(t.GetProperty("name").GetString()!,out var boundAsset)&&boundAsset.ContentSha256==t.GetProperty("contentSha256").GetString();
                }
                Check("pipeline-material-program-owned-provenance",matched);
                if(library.DeclaredShadows.Count>0)
                {
                    var maps=root.GetProperty("namedShadows").EnumerateArray().ToArray();bool same=maps.Length==library.DeclaredShadows.Values.Sum(s=>s.CascadeCount);
                    foreach(var map in maps)
                    {
                        string id=map.GetProperty("id").GetString()!;if(!library.DeclaredShadows.TryGetValue(id,out var declared)){same=false;continue;}
                        int index=map.GetProperty("cascadeIndex").GetInt32();
                        same&=map.GetProperty("sceneId").GetString()==declared.SceneId&&map.GetProperty("lightId").GetString()==declared.LightId&&map.GetProperty("contentSha256").GetString()==declared.ContentSha256&&index>=0&&index<declared.CascadeCount&&map.GetProperty("size").GetInt32()==(declared.IsCascaded?declared.Cascades[index].Size:declared.Size)
                            &&map.GetProperty("casterDraws").GetInt32()>0&&map.GetProperty("frameUniform").GetUInt64()!=0&&captured.Frame!.Passes.Any(p=>p.PassId==map.GetProperty("passId").GetString());
                    }
                    Check("pipeline-directional-shadow-owned-gpu-provenance",same);
                }
                if(library.Defaults.Values.Select(b=>b.ProgramId).Distinct(StringComparer.Ordinal).Count()>=2)Check("pipeline-material-program-mixed",bindings.Select(b=>b.GetProperty("programId").GetString()).Distinct(StringComparer.Ordinal).Count()>=2);
            }
            if(package.ColorPipeline is {} colorPlan)
            {
                var plan=root.GetProperty("colorPlan");var passes=plan.GetProperty("passes").EnumerateArray().ToArray();var expected=colorPlan.Inspect();
                bool matched=root.GetProperty("pipelinePayloadVersion").GetInt32()==package.PayloadVersion&&plan.GetProperty("outputResource").GetString()==colorPlan.OutputResource&&passes.Length==expected.Length;
                for(int i=0;matched&&i<expected.Length;i++)
                {
                    var p=passes[i];var e=expected[i];
                    matched=p.GetProperty("id").GetString()==e.Id&&p.GetProperty("input").GetString()==e.Input&&p.GetProperty("output").GetString()==e.Output&&p.GetProperty("shaderCacheKey").GetString()==e.ShaderCacheKey&&(temporal||captured.Frame!.Passes.Any(pass=>pass.PassId==e.Id));
                    matched&=p.GetProperty("readsDepth").GetBoolean()==e.ReadsDepth&&p.GetProperty("viewInputs").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(e.ViewInputs);
                    var uniforms=p.GetProperty("uniforms");matched&=uniforms.EnumerateObject().Count()==e.Uniforms.Count;
                    foreach(var u in e.Uniforms)matched&=uniforms.TryGetProperty(u.Key,out var values)&&values.EnumerateArray().Select(v=>v.GetSingle()).SequenceEqual(u.Value);
                    var samples=p.GetProperty("samples").EnumerateArray().ToArray();var declarations=e.Samples.OrderBy(s=>s.Name,StringComparer.Ordinal).ToArray();matched&=samples.Length==declarations.Length;
                    for(int s=0;matched&&s<samples.Length;s++)matched&=samples[s].GetProperty("name").GetString()==declarations[s].Name&&samples[s].GetProperty("resource").GetString()==declarations[s].Resource&&samples[s].GetProperty("contentSha256").GetString()==declarations[s].ContentSha256;
                }
                Check("pipeline-color-plan-owned-provenance",matched);
                if(colorPlan.InspectBuffers().Length>0)
                {
                    var declarations=colorPlan.InspectBuffers();var buffers=plan.GetProperty("buffers").EnumerateArray().ToArray();bool same=buffers.Length==declarations.Length;
                    for(int i=0;same&&i<buffers.Length;i++)same=buffers[i].GetProperty("resource").GetString()==declarations[i].Resource&&buffers[i].GetProperty("width").GetInt32()==declarations[i].Extent.Width&&buffers[i].GetProperty("height").GetInt32()==declarations[i].Extent.Height&&buffers[i].GetProperty("usage").GetString()==declarations[i].Usage.ToString();
                    Check("pipeline-general-buffer-provenance",same);
                }
                if(colorPlan.Composition is {} composition)
                {
                    var declaration=plan.GetProperty("composition");
                    Check("pipeline-target-profile-owned-provenance",declaration.GetProperty("identity").GetString()==composition.Identity&&declaration.GetProperty("declaration").GetProperty("profile").GetProperty("id").GetString()==composition.Profile.Id&&declaration.GetProperty("selections").EnumerateArray().Select(s=>s.GetProperty("selected").GetString()).SequenceEqual(composition.InspectSelections().Select(s=>s.Selected)));
                    Check("pipeline-target-actual-device-facts",root.GetProperty("deviceCapabilities").GetProperty("origin").GetString()=="device-query"&&root.GetProperty("deviceCapabilities").GetProperty("implementations").EnumerateArray().Any(s=>s.GetString()=="forward-v1"));
                }
                var histories=plan.GetProperty("histories").EnumerateArray().ToArray();var expectedHistories=colorPlan.InspectHistory();
                Check("pipeline-history-declarations-owned",histories.Length==expectedHistories.Length&&histories.Select(h=>h.GetProperty("id").GetString()).SequenceEqual(expectedHistories.Select(h=>h.Id))&&histories.Select(h=>h.GetProperty("source").GetString()).SequenceEqual(expectedHistories.Select(h=>h.Source)));
                if(temporal)Check("pipeline-history-persistence-policy",root.GetProperty("temporalHistory").GetProperty("persistence").GetString()=="plan-only-reset-on-renderer-create"&&!root.GetProperty("temporalHistory").GetProperty("crossRunnerColorIdentity").GetBoolean()&&root.GetProperty("temporalHistory").GetProperty("view").GetString()=="diagnostic");
            }
        }
        string Shadow(DevReply reply)
        {
            using var observation=JsonDocument.Parse(reply.Frame!.RendererObservationJson);var root=observation.RootElement;string hash=root.GetProperty("shadowDepthSha256").GetString()!;byte[] bytes=File.ReadAllBytes(root.GetProperty("shadowDepthArtifact").GetString()!);
            Check("pipeline-shadow-exact-artifact-"+reply.ProcessId,GameFormat.Hash(bytes)==hash&&bytes.Length==root.GetProperty("shadowDepthBytes").GetInt32()&&bytes.Length==root.GetProperty("shadowDepthWidth").GetInt32()*root.GetProperty("shadowDepthHeight").GetInt32()*4&&root.GetProperty("shadowDepthFloat32LittleEndianBase64").ValueKind==JsonValueKind.Null);return hash;
        }
        string shadowHash=Shadow(captured);
        var detached=new List<(string Original,string Renamed)>();
        try
        {
        foreach(string path in new[]{payloadPath,settingsPath}.Where(p=>p is not null).Select(p=>Path.GetFullPath(p!)).Distinct(StringComparer.OrdinalIgnoreCase)){string renamed=path+".detached-"+Guid.NewGuid().ToString("N");File.Move(path,renamed);detached.Add((path,renamed));}
        Check("pipeline-payload-files-detached-before-restore",detached.Count>=1&&detached.All(p=>!File.Exists(p.Original)&&File.Exists(p.Renamed)));
        using(var peer=await controller.StartPeer(captured.Snapshot))
        {
            Check("pipeline-portable-separate-process-restore",peer.ProcessId!=pid&&DevelopmentFormat.SnapshotJson(peer.Accepted.Snapshot)==DevelopmentFormat.SnapshotJson(captured.Snapshot)&&(temporal||peer.Accepted.Frame!.Key.ColorSha256==captured.Frame.Key.ColorSha256)&&peer.Accepted.Frame!.Key.DepthSha256==captured.Frame.Key.DepthSha256&&peer.Accepted.Frame!.Key.ObjectIdsSha256==captured.Frame.Key.ObjectIdsSha256);
            Check("pipeline-restored-native-shadow-identity",Shadow(peer.Accepted)==shadowHash);
            if(temporal){Check("pipeline-restored-history-cold",HistoryFrames(peer.Accepted)==1&&HistoryFrames(captured)==syncedFrames);using(var coldPeer=await controller.StartPeer(captured.Snapshot)){Check("pipeline-restored-cold-image-reproducible",coldPeer.ProcessId!=peer.ProcessId&&coldPeer.Accepted.Frame!.Key.ColorSha256==peer.Accepted.Frame!.Key.ColorSha256&&DevelopmentFormat.SnapshotJson(coldPeer.Accepted.Snapshot)==DevelopmentFormat.SnapshotJson(captured.Snapshot));_=await coldPeer.Request("exit");}}
            _=await client.Request("play");_=await peer.Request("play");await client.AdvancePlayback(9);await peer.AdvancePlayback(9);
            Check("pipeline-restored-preview-identity",client.Preview?.View==peer.Preview?.View&&(temporal||client.Preview?.Frame?.Key.ColorSha256==peer.Preview?.Frame?.Key.ColorSha256));
            var a=await client.Request("pause");var b=await peer.Request("pause");Check("pipeline-restored-whole-state",DevelopmentFormat.SnapshotJson(a.Snapshot)==DevelopmentFormat.SnapshotJson(b.Snapshot)&&(temporal||a.Frame!.Key.ColorSha256==b.Frame!.Key.ColorSha256)&&a.Frame!.Key.DepthSha256==b.Frame!.Key.DepthSha256&&a.Frame.Key.ObjectIdsSha256==b.Frame!.Key.ObjectIdsSha256);
            if(temporal){Check("pipeline-restored-independent-cache-progress",HistoryFrames(a)==syncedFrames+1&&HistoryFrames(b)==2);_=await client.Request("reset");_=await peer.Request("reset");var resetA=client.Accepted;var resetB=peer.Accepted;Check("pipeline-branch-reset-cold-identity",HistoryFrames(resetA)==1&&HistoryFrames(resetB)==1&&resetA.Frame!.Key.ColorSha256==resetB.Frame!.Key.ColorSha256);}
            _=await peer.Request("exit");
        }
        }
        finally{foreach(var source in detached)File.Move(source.Renamed,source.Original);}
        var held=client.Accepted;string state=DevelopmentFormat.SnapshotJson(held.Snapshot),fullFrame=JsonSerializer.Serialize(held.Frame,DevelopmentJson.Default.DevFrameBundle);
        async Task Held(string name,DevAssetCandidate candidate,string? expectedCode=null)
        {var reply=await client.Request("asset",asset:candidate);Check(name,reply.Status=="rejected"&&(expectedCode is null||reply.Code==expectedCode)&&DevelopmentFormat.SnapshotJson(reply.Snapshot)==state&&JsonSerializer.Serialize(reply.Frame,DevelopmentJson.Default.DevFrameBundle)==fullFrame&&client.ProcessId==pid&&!client.Exited);}
        byte[] invalid=payload.ToArray();invalid[0]=0;await Held("pipeline-malformed-old-pair-held",Candidate(invalid,held.Snapshot.State.RenderEpoch));
        await Held("pipeline-stale-old-pair-held",Candidate(payload,held.Snapshot.State.RenderEpoch-1),"DEV_RENDER_EPOCH_STALE");
        byte[] legacy=File.ReadAllBytes(Path.Combine(config.DevelopmentShaders,"forward-swap-rb.payload.json"));await Held("pipeline-legacy-fragment-rejected-held",new(Guid.NewGuid().ToString("D"),"forward-fragment","forward-fragment",1,ForwardReloadPayload.SwapSourceSha256,GameFormat.Hash(legacy),legacy.Length,"Legacy fragment",Convert.ToBase64String(legacy),held.Snapshot.State.RenderEpoch,"Legacy fragment"),"DEV_PIPELINE_LEGACY_FRAGMENT_UNSUPPORTED");
        if(failurePath is not null)
        {
            string retirements=Path.Combine(client.RunnerOutput,"renderer-evidence","renderer-retirements.json");int count;using(var before=JsonDocument.Parse(File.ReadAllBytes(retirements)))count=before.RootElement.GetArrayLength();
            await Held("pipeline-nonfinite-gpu-old-pair-held",Candidate(ReadPayload(failurePath),held.Snapshot.State.RenderEpoch),"PIPELINE_NONFINITE_RESULT: resource=tone");
            using var retired=JsonDocument.Parse(File.ReadAllBytes(retirements));var last=retired.RootElement.EnumerateArray().Last();var resources=last.GetProperty("resources");
            Check("pipeline-nonfinite-candidate-disposed",retired.RootElement.GetArrayLength()==count+1&&last.GetProperty("reason").GetString()=="candidate-rejected"&&last.GetProperty("renderEpoch").GetInt64()==held.Snapshot.State.RenderEpoch+1&&resources.GetProperty("live").GetInt64()==0&&resources.GetProperty("allocationBytes").GetInt64()==0&&!resources.GetProperty("poisoned").GetBoolean()&&last.GetProperty("deviceDestroyed").GetBoolean()&&last.GetProperty("deviceWaitIdleResult").GetInt32()==0);
        }
        var after=await client.Request("capture");Check("pipeline-current-renderer-usable",after.Status=="ok"&&DevelopmentFormat.SnapshotJson(after.Snapshot)==state&&after.Frame!.Key.ColorSha256==held.Frame!.Key.ColorSha256);
        Check("pipeline-preview-journals",true,client.VerifyPreviewLogs());
        bool viewInputs=initialPackage.ColorPipeline?.Inspect().Any(p=>p.ViewInputs.Length>0)==true;
        bool gpuView=temporal||viewInputs||initialPackage.MaterialPrograms is not null||initialPackage.ColorPipeline?.Composition is not null;
        using(var host=new DevelopmentGameViewHost(config with{GpuDisplay=gpuView},controller,true))
        {
        if(gpuView)
        {
            Check(initialPackage.MaterialPrograms is not null?"pipeline-material-program-1080p-present":temporal?"pipeline-history-1080p-present":"pipeline-view-1080p-present",host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0});
            for(int i=0;i<3;i++){_=client.GpuCommand("gpuFrame").GetAwaiter().GetResult();host.RefreshGpuForProbe();}
            Check(initialPackage.MaterialPrograms is not null?"pipeline-material-program-gpu-image-transfer-zero":temporal?"pipeline-history-gpu-image-transfer-zero":"pipeline-view-gpu-image-transfer-zero",host.GpuObservation is{ImageReadbackBytes:0,CpuImageTransferBytes:0}&&host.GpuDiagnostics is{Captures:0,ReadbackBytes:0});
            if(temporal){string gpuFirst=host.CaptureGpuDiagnostic(Path.Combine(config.Output,"history-gpu-first"));string gpuNext=host.CaptureGpuDiagnostic(Path.Combine(config.Output,"history-gpu-next"));Check("pipeline-history-gpu-same-tick-accumulation",gpuFirst!=gpuNext&&client.CurrentView.Game.Tick==held.Snapshot.State.Game.State.Tick&&DevelopmentFormat.SnapshotJson(client.Accepted.Snapshot)==state);}
        }
            host.Click(DevelopmentGameViewHost.SelectSphereId);host.Click(DevelopmentGameViewHost.SourceId);host.Click(DevelopmentGameViewHost.CaptureId);
            Check("pipeline-native-console-selection-source-capture",host.HasNativeWindow&&host.SourceText.Contains("CreateScene",StringComparison.Ordinal)&&host.Captures.Count==1&&DevelopmentFormat.SnapshotJson(host.Accepted.Snapshot)==state);captures.AddRange(host.Captures);
            if(gpuView){host.Dispose();Check(initialPackage.MaterialPrograms is not null?"pipeline-material-program-gpu-consumer-dispose":temporal?"pipeline-history-gpu-consumer-dispose":"pipeline-view-gpu-consumer-dispose",host.GpuRetirements.Count==1&&host.GpuRetirements.All(r=>r.Resources.Live==0&&r.Resources.AllocationBytes==0&&r.Resources.NtHandlesOpened==r.Resources.NtHandlesClosed));}
        }
    }
}
