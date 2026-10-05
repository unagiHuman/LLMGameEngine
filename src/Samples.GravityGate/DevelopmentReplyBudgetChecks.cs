using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Samples.GravityGate;

/// <summary>CPU protocol boundary: a real 256-result batch reaches preflight before publication; mock pixels certify no GPU behavior.</summary>
internal static class DevelopmentReplyBudgetChecks
{
    internal static void Run(GravityGateModule module,InputTape tape,IDevCodeProvider code,DevVisualContract visual,DevSourceIdentity source,string output,Action<string,bool,string> check)
    {
        var session=new DevelopmentSession(module,module.CreateScene(),tape,code.Identity,visual);var initial=session.Snapshot();
        string reason=new('界',256);
        var pending=Enumerable.Range(0,256).Select(i=>new DevDataTransaction("65000000-0000-4000-8000-"+(9000+i).ToString("D12",System.Globalization.CultureInfo.InvariantCulture),i,reason,[new(GravityGateModule.GateId,4,"bool",i%2!=0)])).ToArray();
        session.Restore(DevelopmentFormat.Seal(initial.State with{PendingData=pending}),DevRestoreMode.Exact,code.Identity);
        var provider=new BudgetProvider(visual);string run=Guid.NewGuid().ToString("D");
        using var server=new DevelopmentServer(session,code,provider,GameEvidence.Identity(),source,run,1,Path.Combine(output,"reply-budget-server"));
        var before=server.Ready();string held=DevelopmentFormat.SnapshotJson(before.Snapshot);
        var rejected=server.Execute(new(1,1,run,1,"applyData"));
        check("actual-result-envelope-before-publication",provider.ObservedCount==256&&provider.ObservedBytes>65536&&provider.HasCapabilities,"Actual Unicode result array exceeds the old 64KiB reserve.");
        check("reply-budget-rejection-holds-state-frame",rejected.Status=="rejected"&&rejected.Code=="DEV_PIPELINE_REPLY_BUDGET"&&DevelopmentFormat.SnapshotJson(rejected.Snapshot)==held&&rejected.Frame!.Key==before.Frame!.Key,"CPU mock provider rejects before State/frame publication.");
        provider.RejectBudget=false;var accepted=server.Execute(new(1,2,run,1,"applyData"));
        check("budget-rejection-can-continue",accepted.Status=="ok"&&accepted.Transactions.Length==256&&accepted.Snapshot.State.DataRevision==256&&accepted.Snapshot.State.PendingData.Length==0,"Same live Server publishes the next complete valid batch.");
        File.WriteAllText(Path.Combine(output,"reply-budget-rejected.json"),JsonSerializer.Serialize(rejected,DevelopmentJson.Default.DevReply));
        File.WriteAllText(Path.Combine(output,"reply-budget-applied.json"),JsonSerializer.Serialize(accepted,DevelopmentJson.Default.DevReply));
    }
    private sealed class BudgetProvider(DevVisualContract visual):IDevAssetProvider
    {
        internal bool RejectBudget=true,HasCapabilities;
        internal int ObservedCount,ObservedBytes;
        public DevVisualContract InitialVisual=>visual;
        public DevVisualContract Prepare(DevAssetCandidate candidate,DevSnapshot before)=>throw new NotSupportedException();
        public DevAssetApply Apply(DevCaptureContext context,DevSnapshot before,DevSnapshot prepared,DevAssetCandidate candidate)=>throw new NotSupportedException();
        public DevFrameBundle Capture(DevCaptureContext context,DevSnapshot snapshot)
        {
            if(context.ReplyTransactions.Length!=0)
            {
                ObservedCount=context.ReplyTransactions.Length;ObservedBytes=JsonSerializer.SerializeToUtf8Bytes(context.ReplyTransactions,DevelopmentJson.Default.DevDataResultArray).Length;HasCapabilities=context.ReplyCapabilities is not null;
                if(RejectBudget)throw new GameException("DEV_PIPELINE_REPLY_BUDGET");
            }
            byte[] color=[0,0,0,255],depth=[0,0,128,63],ids=[0,0,0,0];var s=snapshot.State;
            var key=new DevFrameKey(context.RunId,context.RunnerGeneration,context.ProcessId,context.RequestSequence,context.FrameSequence,s.Game.State.Tick,snapshot.StateSha256,s.Game.StateSha256,context.Build.BuildHash,s.Goal.ActiveCodeSha256,s.CodeEpoch,s.SimEpoch,s.RenderEpoch,s.Visual.ManifestSha256,GameFormat.Hash(color),GameFormat.Hash(depth),GameFormat.Hash(ids));
            return new(key,1,1,DevelopmentFormat.Canonical(s),GameFormat.Canonical(s.Game.State),Convert.ToBase64String(color),Convert.ToBase64String(depth),Convert.ToBase64String(ids),[],[],"{}");
        }
    }
}
