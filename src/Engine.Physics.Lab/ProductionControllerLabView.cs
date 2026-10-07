using System.Security.Cryptography;
using Engine.Rendering;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal sealed partial class LabView
{
    private ForwardFrameInput ProductionControllerFrame(LabSession session)
    {
        var frame=new PhysicsControllerPresentation(build).Frame(session.ProductionControllerOwner.Game);
        string canonical=session.ProductionControllerOwner.SaveMagic+"/"+Convert.ToHexStringLower(SHA256.HashData(session.Save()));
        return frame with{Binding=frame.Binding with{RunId=run,CanonicalState=canonical,StateSha256=Hash(canonical)}};
    }
    private static string ProductionControllerHud(LabSession session)
    {
        if(session.ProductionControllerOwner.Game.SupportsCoupledControllers)return ProductionCoupledHud(session);
        var game=session.ProductionControllerOwner.Game;var state=game.Observe();var actor=state.Physics.Bodies.Single(b=>b.State.Definition.Id==state.ActorId).State;
        string joints=state.JointDiagnostics.Length==0?"Joint none":string.Join("\r\n",state.JointDiagnostics.Take(2).Select(j=>$"Joint {j.JointId}: anchor raw {j.AnchorErrorRaw}"));
        string vector(PhysicsVector3 v)=>$"{v.XRaw}, {v.YRaw}, {v.ZRaw}";
        string identity(ControllerMirror m)=>m.Entity+(game.SceneEditing?$" [{m.Index}:{m.Generation}]":"");
        string selection="";
        string routes=game.SupportsPlatformRoutes?"Routes "+state.PlatformRoutes.Length+"\r\n"+string.Join("",state.PlatformRoutes.Take(2).Select(r=>$"Route {r.Mode} | legs {r.Legs.Length} | start Tick {r.StartTick}\r\n")):"";
        if(game.SceneEditing)
        {
            var body=ProductionControllerSceneAuthoring.Body(game);var terrain=ProductionControllerSceneAuthoring.Terrain(game);
            selection=$"Body selection {(body is null?"none":identity(body))}\r\nTerrain selection {(terrain is null?"none":identity(terrain))}\r\n";
            joints=state.JointBindings.Length==0?"Joint none":string.Join("\r\n",state.JointBindings.Take(2).Select(j=>$"Joint {j.Handle.Id}:{j.Handle.Generation} / [{j.HandleA.Index}:{j.HandleA.Generation}] -> [{j.HandleB.Index}:{j.HandleB.Generation}]"));
        }
        return $"Controller {game.ControllerProfile} / 64Hz / Tick {game.Tick}\r\n"+
            $"Mode {(game.Stabilized?"Stabilization19":"Legacy")} / {(session.Paused?"PAUSED":"RUNNING")}\r\n"+
            $"Actor {state.ActorId} / {identity(state.Mirror(state.ActorId))}\r\nGround {state.GroundId} / {(state.GroundId==0?"air":identity(state.Mirror(state.GroundId)))}\r\n"+
            $"Position raw {vector(actor.Position)}\r\nDisplacement raw {vector(state.Displacement)}\r\nCarry raw {vector(state.Carry)}\r\n"+
            $"Platform plans {state.PlatformMotions.Length} | airborne {state.LocomotionState is {Grounded:false}}\r\n"+routes+$"Pending input {state.PendingInput is not null} | target {state.PendingTarget is not null||state.PlatformTargets.Length!=0}\r\nYaw plans {(state.YawPlan is null?0:1)+state.IntegratedPlatformMotions.Count(m=>m.YawSpeedRaw!=0)} | retained commands {game.TapeCount}\r\n"+
            $"History {PhysicsControllerHistory.Text(game.History)} | replay ticks {game.HistoryStartTick}..{game.Tick}\r\n"+
            $"Start sequence {game.HistoryStartSequence} | retained ticks {game.RetainedHistoryTicks}\r\n{joints}\r\n"+selection+
            $"{(game.SceneEditing?"ECS full handles":"Fixed UUID pose mirrors")} / {session.ProductionControllerOwner.SaveMagic} / pending FIFO {game.PendingCount}\r\nController CID sha256 {Hash(game.ActiveControllerContract)[..24]}\r\nExecution CID sha256 {Hash(game.ActiveExecutionContract)[..24]}";
    }
    private static string ProductionCoupledHud(LabSession session)
    {
        var owner=session.ProductionControllerOwner;var game=owner.Game;var state=game.Observe();var selected=state.CoupledControllers[owner.SelectedControllerIndex];
        uint id=selected.Settings.BodyId;var actor=state.Physics.Bodies.Single(b=>b.State.Definition.Id==id).State;
        string vector(PhysicsVector3 v)=>$"{v.XRaw}, {v.YRaw}, {v.ZRaw}";
        string identity(ControllerMirror m)=>$"{m.Entity} [{m.Index}:{m.Generation}]";
        string roster=string.Join("\r\n",state.CoupledControllers.Select((c,i)=>$"{(i==owner.SelectedControllerIndex?">":" ")} Actor {c.Settings.BodyId} [{c.Handle.Index}:{c.Handle.Generation}] ground {c.State.GroundId} | input {c.PendingInput is not null}"));
        var body=ProductionControllerSceneAuthoring.Body(game);var terrain=ProductionControllerSceneAuthoring.Terrain(game);
        if(game.SupportsJointTypes)return $"Controller Joint28 / 64Hz / Tick {game.Tick} / {(session.Paused?"PAUSED":"RUNNING")}\r\n{roster}\r\n"+
            $"Selected Actor {id} [{selected.Handle.Index}:{selected.Handle.Generation}] / ground {selected.State.GroundId}\r\nPosition raw {vector(actor.Position)}\r\nCarry raw {vector(selected.State.Carry)}\r\n"+
            $"Platforms {state.CoupledPlatformMotions.Length} | 3D rates {state.CoupledPlatformMotions.Count(m=>m.AngularVelocity!=default)} | impulses {game.CoupledSession.PendingBodyImpulses.Length}\r\n"+
            $"History {PhysicsControllerHistory.Text(game.History)} | ticks {game.HistoryStartTick}..{game.Tick}\r\nBody selection {(body is null?"none":body.ColliderId.ToString())} / Terrain {(terrain is null?"none":terrain.ColliderId.ToString())}\r\n"+
            $"{state.JointBindings.Length} Joints | {owner.SaveMagic} | pending FIFO {game.PendingCount}\r\n"+ProductionControllerJointTypesAuthoring.Summary(owner)+"\r\n"+ProductionControllerMaterialAuthoring.Summary(owner);
        return $"Controller {game.ControllerProfile} / 64Hz / Tick {game.Tick}\r\n"+
            $"Mode Legacy / {(session.Paused?"PAUSED":"RUNNING")} / {state.CoupledControllers.Length} Actors\r\n{roster}\r\n"+
            $"Selected Actor {id} / {identity(state.Mirror(id))}\r\nGround {selected.State.GroundId} / {(selected.State.GroundId==0?"air":identity(state.Mirror(selected.State.GroundId)))}\r\n"+
            $"Position raw {vector(actor.Position)}\r\nDisplacement raw {vector(selected.State.Displacement)}\r\nCarry raw {vector(selected.State.Carry)}\r\n"+
            $"Platform plans {state.CoupledPlatformMotions.Length} | 3D rates {state.CoupledPlatformMotions.Count(m=>m.AngularVelocity!=default)}\r\n"+
            $"Pending input {state.CoupledControllers.Count(c=>c.PendingInput is not null)} | impulse {game.CoupledSession.PendingBodyImpulses.Length}\r\n"+
            $"History {PhysicsControllerHistory.Text(game.History)} | replay ticks {game.HistoryStartTick}..{game.Tick}\r\n"+
            $"Start sequence {game.HistoryStartSequence} | retained ticks {game.RetainedHistoryTicks}\r\n"+
            $"Body selection {(body is null?"none":identity(body))}\r\nTerrain selection {(terrain is null?"none":identity(terrain))}\r\n"+
            $"Joint {state.JointBindings.Length} | ECS full handles / {owner.SaveMagic} / pending FIFO {game.PendingCount}\r\n"+
            (game.SupportsMaterials?ProductionControllerMaterialAuthoring.Summary(owner)+"\r\n":"")+(game.SupportsJointTypes?ProductionControllerJointTypesAuthoring.Summary(owner)+"\r\n":"")+$"Controller CID sha256 {Hash(game.ActiveControllerContract)[..24]}\r\nExecution CID sha256 {Hash(game.ActiveExecutionContract)[..24]}";
    }
}
