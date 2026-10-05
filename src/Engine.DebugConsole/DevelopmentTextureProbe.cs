using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;

namespace Engine.DebugConsole;

/// <summary>Scoped real Console transport and separate Runner verification; no whole legacy regression.</summary>
internal static class DevelopmentTextureProbe
{
    internal static async Task Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,List<string> captures)
    {
        if(config.Cpu)throw new GameException("DEV_TEXTURE_GPU_REQUIRED");
        void Check(string name,bool passed,string detail=""){checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_TEXTURE_PROBE_"+name);}
        var client=controller.Client;int pid=client.ProcessId;var initial=client.Accepted;
        Check("actual-separate-runner",pid!=Environment.ProcessId&&initial.ProcessId==pid&&initial.Frame is not null);
        string Game(DevReply reply)=>JsonSerializer.Serialize(reply.Snapshot.State.Game,GameJson.Default.GameSave);
        byte[] pixels=Enumerable.Range(0,15).SelectMany(i=>new byte[]{(byte)(i%2==0?224:32),(byte)(i%3*64),160,255}).ToArray();
        var texture=new Texture2DAsset(3,5,pixels,address:TextureAddress.Repeat,generateMips:true);byte[] payload=ForwardTexturePayload.Encode(texture);
        DevAssetCandidate Candidate(byte[] bytes,long epoch,int version=2)=>new(Guid.NewGuid().ToString("D"),"texture","gltf-material-0",version,GameFormat.Hash(bytes),GameFormat.Hash(bytes),bytes.Length,"Console Texture2D v2 fixture",Convert.ToBase64String(bytes),epoch,"texture-v2-main-path");
        var changed=await client.Request("asset",asset:Candidate(payload,initial.Snapshot.State.RenderEpoch));
        Check("texture-v2-applied",changed.Status=="ok"&&changed.AssetUpdate is{Applied:true}&&changed.Snapshot.State.RenderEpoch==initial.Snapshot.State.RenderEpoch+1);
        Check("texture-v2-real-pixels",changed.Frame!.Key.ColorSha256!=initial.Frame!.Key.ColorSha256&&changed.Frame.Key.VisualManifestSha256==changed.Snapshot.State.Visual.ManifestSha256);
        Check("texture-v2-game-retained",Game(changed)==Game(initial)&&changed.Snapshot.State.CodeEpoch==initial.Snapshot.State.CodeEpoch&&changed.Snapshot.State.SimEpoch==initial.Snapshot.State.SimEpoch);
        Check("texture-v2-visual-payload",changed.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="texture"&&a.StableId=="gltf-material-0") is{EncodingVersion:2} asset&&Convert.FromBase64String(asset.PayloadBase64).AsSpan().SequenceEqual(payload));
        Check("old-snapshot-isolated",initial.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="texture"&&a.StableId=="gltf-material-0").EncodingVersion==1);
        var playing=await client.Request("play");Check("texture-play",playing.Status=="ok");await client.AdvancePlayback(7);var preview=client.Preview;
        Check("texture-prepared-binary-preview",preview?.Frame?.ColorRgbaBytes is not null&&preview.View.Game.Tick==7&&preview.Frame.Key.RenderEpoch==changed.Snapshot.State.RenderEpoch);
        var synchronized=await client.Synchronize();Check("preview-complete-capture-same-color",preview?.Frame?.Key.ColorSha256==synchronized.Frame?.Key.ColorSha256&&synchronized.Snapshot.State.Game.State.Tick==7);
        var paused=await client.Request("pause");Check("texture-pause",paused.Status=="ok"&&paused.Snapshot.State.RunMode=="paused");
        var captured=await client.Request("capture");Check("texture-complete-capture",DevelopmentFormat.SnapshotJson(captured.Snapshot)==DevelopmentFormat.SnapshotJson(paused.Snapshot)&&captured.Frame?.Key.FullStateSha256==captured.StateSha256);
        string directory=Path.Combine(config.Output,"texture-v2-capture");GameFormat.NewDirectory(directory);captures.Add(directory);DevelopmentFormat.WriteSnapshot(Path.Combine(directory,"snapshot.json"),captured.Snapshot);File.WriteAllBytes(Path.Combine(directory,"color.rgba"),Convert.FromBase64String(captured.Frame!.ColorRgbaBase64));
        using(var peer=await controller.StartPeer(captured.Snapshot))
        {
            Check("texture-separate-process-restore",peer.ProcessId!=client.ProcessId&&DevelopmentFormat.SnapshotJson(peer.Accepted.Snapshot)==DevelopmentFormat.SnapshotJson(captured.Snapshot)&&peer.Accepted.Frame?.Key.ColorSha256==captured.Frame.Key.ColorSha256);
            Check("texture-restored-payload",peer.Accepted.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="texture"&&a.StableId=="gltf-material-0").PayloadBase64==captured.Snapshot.State.Visual.Assets.Single(a=>a.Kind=="texture"&&a.StableId=="gltf-material-0").PayloadBase64);
            _=await client.Request("play");_=await peer.Request("play");await client.AdvancePlayback(9);await peer.AdvancePlayback(9);
            Check("texture-resumed-preview-identity",client.Preview?.View==peer.Preview?.View&&client.Preview?.Frame?.Key.ColorSha256==peer.Preview?.Frame?.Key.ColorSha256);
            var first=await client.Request("pause");var second=await peer.Request("pause");Check("texture-resumed-whole-state",DevelopmentFormat.SnapshotJson(first.Snapshot)==DevelopmentFormat.SnapshotJson(second.Snapshot)&&first.Frame?.Key.ColorSha256==second.Frame?.Key.ColorSha256);
            _=await peer.Request("exit");
        }
        var held=client.Accepted;string heldSnapshot=DevelopmentFormat.SnapshotJson(held.Snapshot);string heldColor=held.Frame!.Key.ColorSha256;
        byte[] invalid=payload.ToArray();invalid[0]=0;var bad=await client.Request("asset",asset:Candidate(invalid,held.Snapshot.State.RenderEpoch));
        Check("texture-malformed-old-state-held",bad.Status=="rejected"&&DevelopmentFormat.SnapshotJson(bad.Snapshot)==heldSnapshot&&bad.Frame?.Key.ColorSha256==heldColor&&client.ProcessId==pid&&!client.Exited);
        var stale=await client.Request("asset",asset:Candidate(payload,held.Snapshot.State.RenderEpoch-1));Check("texture-stale-old-state-held",stale.Status=="rejected"&&stale.Code=="DEV_RENDER_EPOCH_STALE"&&DevelopmentFormat.SnapshotJson(stale.Snapshot)==heldSnapshot&&stale.Frame?.Key.ColorSha256==heldColor);
        byte[] linear=ForwardTexturePayload.Encode(new Texture2DAsset(3,5,pixels,filter:TextureFilter.Linear));var unsupported=await client.Request("asset",asset:Candidate(linear,held.Snapshot.State.RenderEpoch));
        Check("texture-linear-explicit-rejection-held",unsupported.Status=="rejected"&&unsupported.Code=="TEXTURE_LINEAR_REQUIRES_SRGB_SHADER"&&DevelopmentFormat.SnapshotJson(unsupported.Snapshot)==heldSnapshot&&unsupported.Frame?.Key.ColorSha256==heldColor&&!client.Exited);
        var recheck=await client.Request("capture");Check("texture-old-renderer-usable-after-rejections",recheck.Status=="ok"&&recheck.Frame?.Key.ColorSha256==heldColor&&DevelopmentFormat.SnapshotJson(recheck.Snapshot)==heldSnapshot);
        Check("texture-preview-journals-valid",true,client.VerifyPreviewLogs());
    }
}
