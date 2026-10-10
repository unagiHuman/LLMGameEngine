using System.Buffers.Binary;
using System.Security.Cryptography;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionHistory(string build,string output,PhysicsControllerProfile profile,bool stabilized)
    {
        var lab=new LabSession();lab.SelectProductionController(profile,stabilized);
        Check("production-history-default",lab.ProductionControllerOwner.Game.History==ControllerReplayHistory.Recent1Second&&lab.ProductionControllerOwner.Game.ReplayWindowTicks==64,"Default production history retains at least one simulation second at 64Hz.");
        bool yaw=profile==PhysicsControllerProfile.Yaw17;
        for(int i=0;i<129;i++)
        {
            if(i is 63 or 127)
            {
                if(yaw)lab.ProductionControllerOwner.Yaw(i==127);else lab.ProductionControllerOwner.Walk(i==127);
            }
            lab.Step();
        }
        var game=lab.ProductionControllerOwner.Game;
        Check("production-history-rollover",game.Tick==129&&game.HistoryStartTick==64&&game.RetainedHistoryTicks==65&&game.HistoryStartSequence>0&&game.AcceptedCommandSequence==game.HistoryStartSequence+game.TapeCount,"At Tick129 a checkpoint from Tick64 owns the complete numeric state; only its newest accepted commands remain.");
        if(yaw)lab.ProductionControllerOwner.Yaw(false);else lab.ProductionControllerOwner.Walk(false);
        byte[] complete=lab.Save();var restored=new LabSession();restored.Load(complete);
        Check("production-history-pending-save",complete.AsSpan().SequenceEqual(restored.Save())&&restored.PendingCount==1&&restored.ProductionControllerOwner.Game.History==game.History,"The checkpoint, replay window, selected policy and current pending authority roundtrip together.");
        var frame=new LabView(build,"production-history").Initial(lab);frame.Scene.Validate();
        Check("production-history-frame",frame.Binding.Tick==129&&frame.Binding.CanonicalState.StartsWith("PHYLAB21/",StringComparison.Ordinal)&&frame.Ui is not null,"The accepted long-lived Tick and checkpoint save identity reach the public presentation without a GPU.");
        var fork=lab.Fork();fork.Step();
        Check("production-history-fork-isolation",complete.AsSpan().SequenceEqual(lab.Save())&&fork.Tick==130,"Stepping an isolated display candidate cannot change the accepted replay window or pending input.");
        bool captureRejected=false;
        try{LabAuthoringCapture.Apply(lab,s=>s.Step(),new(build,"production-history"),_=>throw new InvalidDataException("fixture-capture-failure"));}
        catch(LabCaptureExchangeException e){captureRejected=!e.Uncertain;}
        Check("production-history-capture-failure",captureRejected&&complete.AsSpan().SequenceEqual(lab.Save()),"A pre-commit display failure retains the current checkpoint, replay commands and pending input.");
        lab.Replay();Check("production-history-replay",complete.AsSpan().SequenceEqual(lab.Save()),"Replay reconstructs the complete current owner from the retained checkpoint and commands.");
        var oldFormat=complete.ToArray();"PHYLAB20"u8.CopyTo(oldFormat);BinaryPrimitives.WriteUInt32LittleEndian(oldFormat.AsSpan(8),20);SHA256.HashData(oldFormat.AsSpan(0,oldFormat.Length-32)).CopyTo(oldFormat.AsSpan(oldFormat.Length-32));
        bool rejected=false;try{lab.Load(oldFormat);}catch(InvalidDataException){rejected=true;}
        Check("production-history-old-format-rejected",rejected&&complete.AsSpan().SequenceEqual(lab.Save()),"Old production envelopes are explicitly refused and cannot replace the current v21 owner.");
        File.WriteAllBytes(Path.Combine(output,"production-history.phylab"),complete);
        lab.Reset();game=lab.ProductionControllerOwner.Game;
        Check("production-history-reset",game.Tick==0&&game.HistoryStartTick==0&&game.History==ControllerReplayHistory.Recent1Second&&game.ControllerProfile==profile&&game.Stabilized==stabilized,"Reset restores the author scene and starts a new history interval while preserving profile, mode and retention policy.");
        Check("production-history-old-lab-limit",LabSession.MaximumTicks==4096&&new LabSession(LabScenario.MutableController).Save().AsSpan(0,8).SequenceEqual("PHYLAB15"u8),"Legacy Lab scenarios keep their separate bounded contract and save format.");
    }
}
