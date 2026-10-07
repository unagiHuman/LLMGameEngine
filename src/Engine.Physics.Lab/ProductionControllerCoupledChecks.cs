using System.Buffers.Binary;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionCoupledLab(string build,string output,ControllerReplayHistory history)
    {
        LabSession create(){var value=new LabSession();value.SelectProductionController(PhysicsControllerProfile.Coupled26,false,history,true);return value;}
        var lab=create();var owner=lab.ProductionControllerOwner;var initial=owner.Game.Observe();
        Check("coupled-lab26-owner",lab.Save().AsSpan(0,8).SequenceEqual("PHYLAB26"u8)
            &&owner.Game.SupportsCoupledControllers&&initial.CoupledControllers.Length==3
            &&initial.CoupledControllers.Select(c=>c.Handle).Distinct().Count()==3
            &&ProductionControllerSceneAuthoring.Body(owner.Game) is null,
            "The distinct envelope owns three full-handle Actors; generic Body selection excludes every Actor and current support.");

        owner.Walk(false);ProductionControllerCoupledAuthoring.Queue(owner,171);owner.Walk(true);
        ProductionControllerCoupledAuthoring.Queue(owner,171);owner.Walk(false);
        var pending=lab.Save();var restored=new LabSession();restored.Load(pending);
        Check("coupled-lab-selected-pending-save",owner.SelectedControllerIndex==2
            &&owner.Game.Observe().CoupledControllers.All(c=>c.PendingInput is not null)
            &&restored.ProductionControllerOwner.SelectedControllerIndex==2&&pending.AsSpan().SequenceEqual(restored.Save()),
            "Actor Next routes independent full-handle inputs and PHYLAB26 restores the selected roster index with all pending inputs.");
        lab.Step();restored.Step();var frame=new LabView(build,"coupled26").Initial(lab);frame.Scene.Validate();
        Check("coupled-lab-single-step-frame",lab.Tick==1&&lab.World.Tick==1
            &&owner.Game.CoupledSession.World.Tick==1&&owner.Game.Observe().CoupledControllers.All(c=>c.PendingInput is null)
            &&lab.Save().AsSpan().SequenceEqual(restored.Save())
            &&frame.Binding.CanonicalState.StartsWith("PHYLAB26/",StringComparison.Ordinal)
            &&LabView.Hud(lab).Contains("Selected Actor 5",StringComparison.Ordinal),
            "A single accepted Step advances all Actors and both clocks once; the frame and HUD use the saved selection.");

        ProductionControllerCoupledAuthoring.Queue(owner,172);lab.Step();
        var floor=ProductionControllerLocomotionAuthoring.Platform(owner.Game)!;
        bool pitched=lab.World.Bodies.Single(b=>b.State.Definition.Id==floor.ColliderId).State.Orientation.XRaw!=0;
        ProductionControllerCoupledAuthoring.Queue(owner,174);ProductionControllerLocomotionAuthoring.Queue(owner,161);
        var midplan=lab.Save();restored=new LabSession();restored.Load(midplan);
        for(int i=0;i<2;i++){lab.Step();restored.Step();}
        var accepted=lab.Save();lab.Replay();owner=lab.ProductionControllerOwner;
        var motion=owner.Game.Observe().CoupledPlatformMotions.Single();var selected=owner.SelectedController;
        Check("coupled-lab-angular-jump-resume-replay",pitched
            &&lab.World.Bodies.Single(b=>b.State.Definition.Id==floor.ColliderId).State.Orientation.ZRaw!=0
            &&motion.AngularVelocity==new PhysicsVector3(0,0,ControllerScene.S/4)
            &&motion.Handle==owner.Game.Handle(floor.Entity)&&!selected.State.Grounded&&selected.State.VerticalSpeedRaw>0
            &&owner.SelectedControllerIndex==2&&accepted.AsSpan().SequenceEqual(restored.Save())&&accepted.AsSpan().SequenceEqual(lab.Save()),
            "The Pitch and Roll controls use actual vector rates, selected Jump enters air, and midplan Load plus Replay preserve complete bytes.");
        File.WriteAllBytes(Path.Combine(output,"coupled-midplan.phylab"),midplan);

        var dynamicLab=create();var dynamicOwner=dynamicLab.ProductionControllerOwner;
        var support=ProductionControllerCoupledAuthoring.DynamicSupport(dynamicOwner.Game)!;
        long before=dynamicLab.World.Bodies.Single(b=>b.State.Definition.Id==support.ColliderId).State.Velocity.XRaw;
        ProductionControllerCoupledAuthoring.Queue(dynamicOwner,176);dynamicLab.Step();
        var rider=dynamicOwner.Game.Observe().CoupledControllers.Single(c=>c.Settings.BodyId==5);
        Check("coupled-lab-dynamic-support-impulse",support.ColliderId==101
            &&dynamicLab.World.Bodies.Single(b=>b.State.Definition.Id==support.ColliderId).State.Velocity.XRaw>before
            &&rider.State.GroundId==101&&rider.State.Carry.XRaw>0&&dynamicOwner.Game.CoupledSession.PendingBodyImpulses.Length==0,
            "Dynamic Kick targets the current dynamic support by full handle and produces actual velocity response with consumed pending impulse.");

        var held=lab.Save();bool mismatch=false,badSelection=false,captureHeld=false;
        var mislabeled=held.ToArray();"PHYLAB25"u8.CopyTo(mislabeled);BinaryPrimitives.WriteUInt32LittleEndian(mislabeled.AsSpan(8),25);Rehash(mislabeled);
        try{lab.Load(mislabeled);}catch(InvalidDataException){mismatch=true;}
        var invalidSelection=held.ToArray();BinaryPrimitives.WriteInt32LittleEndian(invalidSelection.AsSpan(13),3);Rehash(invalidSelection);
        try{lab.Load(invalidSelection);}catch(InvalidDataException){badSelection=true;}
        try{LabAuthoringCapture.Apply(lab,s=>ProductionControllerCoupledAuthoring.Queue(s.ProductionControllerOwner,171),new(build,"coupled26"),_=>throw new InvalidDataException("fixture-capture-failure"));}
        catch(LabCaptureExchangeException e){captureHeld=!e.Uncertain;}
        Check("coupled-lab-strict-envelope-capture-held",mismatch&&badSelection&&captureHeld&&held.AsSpan().SequenceEqual(lab.Save()),
            "Rehashed mode or roster selection mismatch and isolated candidate capture failure retain the complete accepted authority and selection.");
    }
}
