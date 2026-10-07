using Engine.Development;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionIntegratedLab(string build,string output,ControllerReplayHistory history)
    {
        var lab=new LabSession();lab.SelectProductionController(PhysicsControllerProfile.Integrated24,false,history,true);
        var owner=lab.ProductionControllerOwner;var initial=owner.Game.Observe();
        Check("integrated-lab24-owner",lab.Save().AsSpan(0,8).SequenceEqual("PHYLAB24"u8)
            &&owner.Game.Capabilities is {Jump:true,TranslationPlatforms:true,YawPlatforms:true,DynamicPush:true,Joints:true,SceneEditing:true},
            "The combined mode has its own PHYLAB24 envelope and the shared editing capabilities.");

        ProductionControllerLocomotionAuthoring.Queue(owner,162);lab.Step();lab.Step();
        Check("integrated-lab-translation-carry",owner.Game.Observe().LocomotionState is {Grounded:true,Carry.XRaw:>0}
            &&lab.Tick==2&&lab.World.Tick==2,
            "The shared floor translation control carries the Actor while advancing one authoritative Tick.");
        ProductionControllerLocomotionAuthoring.Queue(owner,165);
        var floor=ProductionControllerLocomotionAuthoring.Platform(owner.Game)!;
        var beforeYaw=owner.World.Bodies.Single(b=>b.State.Definition.Id==floor.ColliderId).State.Orientation;
        ProductionControllerLocomotionAuthoring.Queue(owner,166);lab.Step();lab.Step();
        Check("integrated-lab-yaw-plan",owner.World.Bodies.Single(b=>b.State.Definition.Id==floor.ColliderId).State.Orientation!=beforeYaw
            &&owner.Game.IntegratedSession.PlatformMotions.Single().YawSpeedRaw==ControllerScene.S/4
            &&owner.Game.Observe().LocomotionState is {Grounded:true},
            "Floor Yaw uses the real full handle, a saved 0.25 rad/s plan and the combined support state.");

        var midPlan=lab.Save();var restored=new LabSession();restored.Load(midPlan);
        for(int i=0;i<4;i++){lab.Step();restored.Step();}
        Check("integrated-lab-midplan-resume",lab.Save().AsSpan().SequenceEqual(restored.Save())
            &&owner.Game.IntegratedSession.PlatformMotions.Length==1,
            "An active yaw plan resumes to the same complete Lab owner from PHYLAB24.");
        var accepted=lab.Save();lab.Replay();
        Check("integrated-lab-replay",accepted.AsSpan().SequenceEqual(lab.Save()),
            "Checkpoint replay agrees while the primary yaw plan is still active.");
        File.WriteAllBytes(Path.Combine(output,"integrated-midplan.phylab"),midPlan);

        owner=lab.ProductionControllerOwner;
        ProductionControllerLocomotionAuthoring.Queue(owner,165);
        ProductionControllerLocomotionAuthoring.Queue(owner,161);lab.Step();
        Check("integrated-lab-jump",owner.Game.Observe().LocomotionState is {Grounded:false,VerticalSpeedRaw:>0}
            &&owner.Game.Observe().GroundId==0,
            "The shared Jump control enters air in the same World that contains dynamic Bodies and a Joint.");
        var frame=new LabView(build,"integrated24").Initial(lab);frame.Scene.Validate();var hud=LabView.Hud(lab);
        Check("integrated-lab-air-frame",frame.Binding.CanonicalState.StartsWith("PHYLAB24/",StringComparison.Ordinal)
            &&hud.Contains("Ground 0 / air",StringComparison.Ordinal)&&hud.Contains("ECS full handles",StringComparison.Ordinal),
            "The accepted air frame and HUD use the explicit v24 save identity and actual ECS lifetimes.");

        var response=new LabSession();response.SelectProductionController(PhysicsControllerProfile.Integrated24,false,history,true);
        var responseOwner=response.ProductionControllerOwner;
        long initialX=initial.Physics.Bodies.Single(b=>b.State.Definition.Id==2).State.Position.XRaw;
        for(int i=0;i<4;i++){responseOwner.Walk(false);response.Step();}
        var pushed=responseOwner.World;
        Check("integrated-lab-dynamic-joint-response",pushed.Bodies.Single(b=>b.State.Definition.Id==2).State.Position.XRaw>initialX
            &&pushed.Bodies.Single(b=>b.State.Definition.Id==3).State.Velocity.XRaw>0&&pushed.JointDiagnostics.Length==1,
            "Walk pushes both members of the authored dynamic Joint chain through the combined solver.");
        ProductionControllerSceneAuthoring.Queue(responseOwner,ProductionSceneAction.Sphere);response.Step();
        var selected=ProductionControllerSceneAuthoring.Body(responseOwner.Game)!;
        ProductionControllerSceneAuthoring.Queue(responseOwner,ProductionSceneAction.Ball);response.Step();
        var joint=responseOwner.Game.Observe().JointBindings.OrderByDescending(j=>j.Handle.Id).First();
        Check("integrated-lab-shared-joint-controls",joint.EntityB==selected.Entity
            &&joint.HandleB==responseOwner.Game.Handle(selected.Entity)
            &&joint.HandleA==responseOwner.Game.Handle(joint.EntityA),
            "The shared Body and Ball controls create a dynamic endpoint and a Joint with current full handles.");

        accepted=lab.Save();bool mismatch=false;
        try{_ = owner.Game.Load(new PhysicsControllerGame(PhysicsControllerProfile.Locomotion23,history:history).Save());}
        catch(DevelopmentException){mismatch=true;}
        bool unsupported=false;try{lab.SelectProductionController(PhysicsControllerProfile.Integrated24,true,history,true);}
        catch(DevelopmentException){unsupported=true;}
        Check("integrated-lab-strict-mode-held",mismatch&&unsupported&&accepted.AsSpan().SequenceEqual(lab.Save()),
            "A v23 mode mismatch and unsupported Stabilization19 retain the complete accepted v24 owner.");
    }
}
