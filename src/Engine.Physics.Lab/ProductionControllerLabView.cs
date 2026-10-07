using System.Security.Cryptography;
using Engine.Rendering;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal sealed partial class LabView
{
    private ForwardFrameInput ProductionControllerFrame(LabSession session)
    {
        var frame=new PhysicsControllerPresentation(build).Frame(session.ProductionControllerOwner.Game);
        string canonical="PHYLAB21/"+Convert.ToHexStringLower(SHA256.HashData(session.Save()));
        return frame with{Binding=frame.Binding with{RunId=run,CanonicalState=canonical,StateSha256=Hash(canonical)}};
    }
    private static string ProductionControllerHud(LabSession session)
    {
        var game=session.ProductionControllerOwner.Game;var state=game.Observe();var actor=state.Physics.Bodies.Single(b=>b.State.Definition.Id==state.ActorId).State;
        string joints=state.JointDiagnostics.Length==0?"Joint none":string.Join("\r\n",state.JointDiagnostics.Take(2).Select(j=>$"Joint {j.JointId}: anchor raw {j.AnchorErrorRaw}"));
        string vector(PhysicsVector3 v)=>$"{v.XRaw}, {v.YRaw}, {v.ZRaw}";
        return $"Controller {game.ControllerProfile} / 64Hz / Tick {game.Tick}\r\n"+
            $"Mode {(game.Stabilized?"Stabilization19":"Legacy")} / {(session.Paused?"PAUSED":"RUNNING")}\r\n"+
            $"Actor {state.ActorId} / {state.Mirror(state.ActorId).Entity}\r\nGround {state.GroundId} / {state.Mirror(state.GroundId).Entity}\r\n"+
            $"Position raw {vector(actor.Position)}\r\nDisplacement raw {vector(state.Displacement)}\r\nCarry raw {vector(state.Carry)}\r\n"+
            $"Pending input {state.PendingInput is not null} | target {state.PendingTarget is not null}\r\nYaw plan {state.YawPlan is not null} | retained commands {game.TapeCount}\r\n"+
            $"History {PhysicsControllerHistory.Text(game.History)} | replay ticks {game.HistoryStartTick}..{game.Tick}\r\n"+
            $"Start sequence {game.HistoryStartSequence} | retained ticks {game.RetainedHistoryTicks}\r\n{joints}\r\n"+
            $"Fixed UUID pose mirrors / checkpoint + replay window PHYLAB21\r\nController CID sha256 {Hash(game.ActiveControllerContract)[..24]}\r\nExecution CID sha256 {Hash(game.ActiveExecutionContract)[..24]}";
    }
}
