using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;

namespace Samples.GravityGate;

/// <summary>CPU-only Visual/Save ownership. It prepares real adapters but never constructs a Vulkan renderer.</summary>
internal static class DevelopmentTextureSuite
{
    internal static void Run(GravityGateModule module,string input,string shaders,string developmentShaders,DevSourceIdentity source,string output)
    {
        GameFormat.NewDirectory(output);var checks=new List<GameCheck>();
        void Check(string name,bool passed,string detail="") {checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_TEXTURE_SUITE_"+name);}
        void Reject(string name,string expected,Action action){string? code=null;try{action();}catch(GameException e){code=e.Code;}Check(name,code==expected,code??"accepted");}
        using var code=new DevelopmentNativeCodeProvider(Path.Combine(module.ContentRoot,"GravityGateGoalRule.cs"));
        using var presentation=new DevelopmentPresentation(module,shaders,developmentShaders,Path.Combine(output,"renderer-unused"),DevelopmentCompiledIdentity.ModuleSourceSha256);
        var tape=InputRouter.Read(input);var session=new DevelopmentSession(module,module.CreateScene(),tape,code.Identity,presentation.InitialVisual);var initial=session.Snapshot();
        byte[] pixels=Enumerable.Range(0,15).SelectMany(i=>new byte[]{(byte)(i%2==0?224:32),(byte)(i%3*64),160,255}).ToArray();
        var texture=new Texture2DAsset(3,5,pixels,address:TextureAddress.Repeat,generateMips:true);byte[] payload=ForwardTexturePayload.Encode(texture);string hash=GameFormat.Hash(payload);
        DevAssetCandidate Candidate(byte[] bytes,long epoch=1,int version=2,string target="gltf-material-0")=>new("65000000-0000-4000-8000-000000000091","texture",target,version,GameFormat.Hash(bytes),GameFormat.Hash(bytes),bytes.Length,"CPU nearest Texture2D v2",Convert.ToBase64String(bytes),epoch,"texture-v2-cpu");
        var candidate=Candidate(payload);var visual=presentation.Prepare(candidate,initial);Check("prepare-does-not-commit",DevelopmentFormat.SnapshotJson(initial)==DevelopmentFormat.SnapshotJson(session.Snapshot()));
        var item=visual.Assets.Single(a=>a.Kind=="texture"&&a.StableId==candidate.StableId);Check("visual-v2-content",item.EncodingVersion==2&&item.CookedSha256==hash&&item.LogicalBytes==payload.Length);
        Check("texture-mip-layout-roundtrip",ForwardTexturePayload.Decode(Convert.FromBase64String(item.PayloadBase64)).ContentSha256==texture.ContentSha256);
        var prepared=session.PrepareVisual(visual,2);string beforeGame=JsonSerializer.Serialize(initial.State.Game,GameJson.Default.GameSave);session.CommitPrepared(prepared);var changed=session.Snapshot();
        Check("visual-game-state-retained",JsonSerializer.Serialize(changed.State.Game,GameJson.Default.GameSave)==beforeGame&&changed.State.RenderEpoch==2);
        Check("snapshot-under-budget",DevelopmentFormat.Utf8.GetByteCount(DevelopmentFormat.SnapshotJson(changed))<DevelopmentFormat.MaximumBytes);
        var restored=new DevelopmentSession(module,module.CreateScene(),tape,code.Identity,presentation.InitialVisual);restored.Restore(changed,DevRestoreMode.Exact,code.Identity);Check("whole-snapshot-exact-restore",DevelopmentFormat.SnapshotJson(restored.Snapshot())==DevelopmentFormat.SnapshotJson(changed));
        _=presentation.Prepare(Candidate([224,64,32,255],2,1),changed);Check("v1-after-v2-valid",true);
        byte[] bad=payload.ToArray();bad[0]=0;Reject("malformed-texture","TEXTURE_PAYLOAD",()=>presentation.Prepare(Candidate(bad,2),changed));
        Reject("stale-epoch","DEV_RENDER_EPOCH_STALE",()=>presentation.Prepare(candidate,changed));Reject("unknown-target","DEV_ASSET_TARGET_UNSUPPORTED",()=>presentation.Prepare(Candidate(payload,2,target:"gltf-material-1"),changed));
        Reject("unsupported-version","RELOAD_CANDIDATE",()=>presentation.Prepare(Candidate(payload,2,3),changed));
        Check("rejections-do-not-change-snapshot",DevelopmentFormat.SnapshotJson(changed)==DevelopmentFormat.SnapshotJson(session.Snapshot()));
        var originalPixel=ForwardTexturePayload.Decode(Convert.FromBase64String(changed.State.Visual.Assets.Single(a=>a.StableId=="gltf-material-0"&&a.Kind=="texture").PayloadBase64)).Rgba[0];pixels[0]^=255;payload[24]^=255;
        Check("caller-storage-isolated",ForwardTexturePayload.Decode(Convert.FromBase64String(changed.State.Visual.Assets.Single(a=>a.StableId=="gltf-material-0"&&a.Kind=="texture").PayloadBase64)).Rgba[0]==originalPixel);
        Check("original-v1-snapshot-isolated",initial.State.Visual.Assets.Single(a=>a.StableId=="gltf-material-0"&&a.Kind=="texture").EncodingVersion==1);
        var held=session.Snapshot();held.State.Visual.Assets[0]=held.State.Visual.Assets[0] with{EncodingVersion=9};Check("public-snapshot-isolated",DevelopmentFormat.SnapshotJson(changed)==DevelopmentFormat.SnapshotJson(session.Snapshot()));
        DevelopmentFormat.WriteSnapshot(Path.Combine(output,"texture-v2-snapshot.json"),changed);
        DevelopmentReplyBudgetChecks.Run(module,tape,code,presentation.InitialVisual,source,output,(name,passed,detail)=>Check(name,passed,detail));
        GameEvidence.Write(Path.Combine(output,"report.json"),new DevelopmentSuiteReport("passed",Environment.ProcessId,GameEvidence.Identity(),source,checks.ToArray(),[],"CPU-only nearest Texture v2 Visual/complete Snapshot ownership, Prepare rejection and v1 compatibility. No GPU."),DevelopmentSampleJson.Default.DevelopmentSuiteReport);
    }
}
