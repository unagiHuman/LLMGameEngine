using Engine.Development;
using Engine.Simulation;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionSceneLab(string build,string output,PhysicsControllerProfile profile,bool stabilized,ControllerReplayHistory history)
    {
        var lab=new LabSession();lab.SelectProductionController(profile,stabilized,history,editableScene:true);
        var owner=lab.ProductionControllerOwner;var original=lab.Save();var initialNumeric=lab.StateBytes;var initial=owner.Game.Observe();
        var actor=initial.Mirror(initial.ActorId);var actorHandle=owner.Game.Handle(actor.Entity);
        Check("production-scene-fullhandle-owner",owner.Game.SceneEditing&&original.AsSpan(0,8).SequenceEqual("PHYLAB22"u8)&&actor.Index==actorHandle.Index&&actor.Generation==actorHandle.Generation,"Editable Lab owns actual ECS UUID and full lifetime handles in PHYLAB22.");
        int bodyCount=lab.World.Bodies.Length;
        ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.Sphere);owner.Walk(true);
        var pending=lab.Save();var copy=new LabSession();copy.Load(pending);
        Check("production-scene-pending-roundtrip",lab.PendingCount==2&&lab.Tick==0&&lab.World.Bodies.Length==bodyCount&&pending.AsSpan().SequenceEqual(copy.Save()),"Body FIFO plus Controller input roundtrip without advancing the authoritative physics Tick.");
        File.WriteAllBytes(Path.Combine(output,"production-scene-pending.phylab"),pending);
        lab.Step();copy.Step();var selected=ProductionControllerSceneAuthoring.Body(owner.Game)!;var selectedHandle=owner.Game.Handle(selected.Entity);
        Check("production-scene-one-step",lab.Tick==1&&lab.World.Tick==1&&lab.World.Bodies.Length==bodyCount+1&&lab.PendingCount==0&&lab.Save().AsSpan().SequenceEqual(copy.Save())&&selected.Index==selectedHandle.Index&&selected.Generation==selectedHandle.Generation,"The same pending FIFO and input execute exactly one numeric Step after Load; the created Body has a real lifetime.");
        var beforeDefinition=owner.Game.BodyDefinition(selected.Entity);
        foreach(var action in new[]{ProductionSceneAction.Shape,ProductionSceneAction.Size,ProductionSceneAction.Mass})
        {ProductionControllerSceneAuthoring.Queue(owner,action);lab.Step();}
        Check("production-scene-body-cas",owner.Game.Handle(selected.Entity)==selectedHandle&&owner.Game.BodyDefinition(selected.Entity)==new RigidPrimitiveDefinition(RigidGeometryKind.Box,new(ControllerScene.S/4,ControllerScene.S/4,ControllerScene.S/4),2*ControllerScene.S),"Visible shape, size and mass controls use raw CAS while preserving the selected UUID/full handle.");
        var hold=lab.Save();bool rejected=false;
        try{owner.Execute(PhysicsControllerGame.BodyEditCommand(selected.Entity,selectedHandle,beforeDefinition,beforeDefinition));}catch(Exception e)when(e is DevelopmentException or EcsException or RigidBodyException){rejected=true;}
        Check("production-scene-stale-cas-keeps-owner",rejected&&hold.AsSpan().SequenceEqual(lab.Save()),"Old expected definitions fail before publishing a new Game, FIFO or history interval.");
        bool captureRejected=false;
        try{LabAuthoringCapture.Apply(lab,s=>ProductionControllerSceneAuthoring.Queue(s.ProductionControllerOwner,ProductionSceneAction.Plane),new(build,"production-scene"),_=>throw new InvalidDataException("fixture-capture-failure"));}
        catch(LabCaptureExchangeException e){captureRejected=!e.Uncertain;}
        Check("production-scene-capture-failure",captureRejected&&hold.AsSpan().SequenceEqual(lab.Save()),"A display candidate that queues Scene editing cannot replace the accepted full owner if Capture preparation fails.");
        ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.Plane);lab.Step();
        var terrain=ProductionControllerSceneAuthoring.Terrain(owner.Game)!;var terrainHandle=owner.Game.Handle(terrain.Entity);
        ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.DeleteTerrain);lab.Step();
        Check("production-scene-plane-lifetime",terrain.Kind=="Plane"&&terrain.Index==terrainHandle.Index&&terrain.Generation==terrainHandle.Generation&&!owner.Game.Observe().Entities.Any(e=>e.Entity==terrain.Entity),"Plane creation and deletion use the owned Terrain lifetime and preserve the current support Plane.");
        if(stabilized)
        {
            hold=lab.Save();rejected=false;try{ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.Flat);}catch(DevelopmentException e){rejected=e.Message=="EDITCTL_STABILIZED_MESH_UNSUPPORTED";}
            Check("production-scene-stabilized-mesh-rejected",rejected&&hold.AsSpan().SequenceEqual(lab.Save()),"The Lab authoring path reports unsupported stabilized Mesh editing without changing the owner.");
        }
        else
        {
            ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.Flat);
            pending=lab.Save();copy=new LabSession();copy.Load(pending);
            Check("production-scene-mesh-owned-pending",pending.AsSpan().SequenceEqual(copy.Save())&&lab.PendingCount==1,"Cooked Mesh bytes belong to the saved authoring FIFO rather than external mutable data.");
            lab.Step();ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.DeleteTerrain);lab.Step();
        }
        if(profile==PhysicsControllerProfile.Joint18)
        {
            ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.Ball);lab.Step();
            var joint=owner.Game.Observe().JointBindings.OrderByDescending(j=>j.Handle.Id).First();
            Check("production-scene-joint-fullhandles",joint.Handle.Generation>0&&joint.HandleA==owner.Game.Handle(joint.EntityA)&&joint.HandleB==owner.Game.Handle(joint.EntityB),"Ball Socket controls create a Joint with its own lifetime and two current full endpoint handles.");
            ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.DeleteJoint);lab.Step();
        }
        var deletion=owner.Game.BodyDestroyCommand(selected.Entity);ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.DeleteBody);lab.Step();
        hold=lab.Save();rejected=false;try{owner.Execute(deletion);}catch(Exception e)when(e is DevelopmentException or EcsException or RigidBodyException){rejected=true;}
        Check("production-scene-deleted-handle-rejected",rejected&&!owner.Game.Observe().Entities.Any(e=>e.Entity==selected.Entity)&&hold.AsSpan().SequenceEqual(lab.Save()),"Deleting a Body invalidates its UUID/full handle; retrying the old command keeps the complete owner.");
        var frame=new LabView(build,"production-scene").Initial(lab);frame.Scene.Validate();var hud=LabView.Hud(lab);
        Check("production-scene-frame-and-hud",frame.Binding.Tick==lab.Tick&&frame.Binding.CanonicalState.StartsWith("PHYLAB22/",StringComparison.Ordinal)&&hud.Contains("ECS full handles",StringComparison.Ordinal)&&hud.Contains($"[{actor.Index}:{actor.Generation}]",StringComparison.Ordinal),"CPU presentation construction and HUD expose accepted Tick, real actor lifetime and editable save identity.");
        lab.Replay();Check("production-scene-replay",hold.AsSpan().SequenceEqual(lab.Save()),"Complete editable Lab authority agrees after replaying the retained checkpoint and authoring commands.");
        File.WriteAllBytes(Path.Combine(output,"production-scene-final.phylab"),hold);
        lab.Reset();Check("production-scene-reset-and-fixed-compatibility",lab.ProductionControllerOwner.Game.SceneEditing&&lab.Tick==0&&lab.StateBytes.AsSpan().SequenceEqual(initialNumeric)&&lab.ProductionControllerOwner.Game.History==history&&new ProductionControllerLabOwner(profile,stabilized,history).Save(true).AsSpan(0,8).SequenceEqual("PHYLAB21"u8),"Reset restores the editable author scene; omitted Scene editing still uses fixed PHYLAB21.");
    }
}
