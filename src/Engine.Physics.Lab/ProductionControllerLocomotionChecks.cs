using Engine.Development;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionLocomotionLab(string build,string output,ControllerReplayHistory history)
    {
        var lab=new LabSession();lab.SelectProductionController(PhysicsControllerProfile.Locomotion23,false,history,true);var owner=lab.ProductionControllerOwner;
        Check("locomotion-lab23",lab.Save().AsSpan(0,8).SequenceEqual("PHYLAB23"u8)&&owner.Game.Capabilities.Jump,"Explicit locomotion owns real ECS lifetimes.");
        var initial=owner.World.Bodies.Single(b=>b.State.Definition.Id==owner.Game.ActorId).State.Position;
        ProductionControllerLocomotionAuthoring.Queue(owner,162);var pending=lab.Save();var copy=new LabSession();copy.Load(pending);
        Check("locomotion-lab-pending",pending.AsSpan().SequenceEqual(copy.Save())&&copy.ProductionControllerOwner.Game.Observe().PlatformMotions.Length==1,"The UI motion target belongs to the complete saved owner.");
        for(int i=0;i<16;i++){lab.Step();copy.Step();}
        Check("locomotion-lab-motion-restart",lab.Save().AsSpan().SequenceEqual(copy.Save()),"Same platform motion resumes from the same raw values.");
        Check("locomotion-lab-carry",owner.World.Bodies.Single(b=>b.State.Definition.Id==owner.Game.ActorId).State.Position==initial+new PhysicsVector3(ControllerScene.S/16,0,0),"UI floor motion carries the grounded Actor exactly.");
        ProductionControllerLocomotionAuthoring.Queue(owner,161);lab.Step();
        Check("locomotion-lab-jump",owner.Game.Observe().LocomotionState is {Grounded:false,VerticalSpeedRaw:>0},"The shared Jump control enters the existing air model.");
        var frame=new LabView(build,"locomotion23").Initial(lab);frame.Scene.Validate();var hud=LabView.Hud(lab);
        Check("locomotion-lab-air-hud",frame.Binding.CanonicalState.StartsWith("PHYLAB23/",StringComparison.Ordinal)&&hud.Contains("air",StringComparison.Ordinal)&&hud.Contains("ECS full handles",StringComparison.Ordinal),"Airborne HUD and presentation preserve actual identity without a nonexistent Ground.");
        var accepted=lab.Save();lab.Replay();Check("locomotion-lab-replay",accepted.AsSpan().SequenceEqual(lab.Save()),"Retained commands reproduce complete Lab state.");
        owner=lab.ProductionControllerOwner;ProductionControllerLocomotionAuthoring.Queue(owner,164);ProductionControllerLocomotionAuthoring.Queue(owner,165);Check("locomotion-lab-stop",owner.Game.Observe().PlatformMotions.Length==0,"The UI can cancel an owned motion.");
        ProductionControllerSceneAuthoring.Queue(owner,ProductionSceneAction.Box);lab.Step();Check("locomotion-lab-static-authoring",ProductionControllerSceneAuthoring.Body(owner.Game) is not null,"Shared editing creates static obstacle geometry in locomotion mode.");
        File.WriteAllBytes(Path.Combine(output,"locomotion.phylab"),lab.Save());lab.Reset();Check("locomotion-lab-reset",lab.Tick==0&&lab.ProductionControllerOwner.Game.ControllerProfile==PhysicsControllerProfile.Locomotion23,"Reset preserves the selected mode.");
    }
}
