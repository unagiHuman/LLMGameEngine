using Engine.Physics;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionMaterialLab(string build,string output,ControllerReplayHistory history,PhysicsControllerProfile profile=PhysicsControllerProfile.Material27)
    {
        var lab=new LabSession();lab.SelectProductionController(profile,false,history,true);var owner=lab.ProductionControllerOwner;
        Check("material-lab27-owned-inherit",(owner.SaveMagic is "PHYLAB27" or "PHYLAB28")&&owner.Game.SupportsMaterials&&ProductionControllerMaterialAuthoring.Target(owner)!.ColliderId==100&&owner.Game.MaterialOf(ControllerScene.Entity(100)) is null,"The explicit envelope owns a material-enabled coupled World and selects the current Actor support.");
        ProductionControllerMaterialAuthoring.Queue(owner,179);var pending=lab.Save();var resumed=new LabSession();resumed.Load(pending);
        Check("material-lab-fullhandle-pending-save",owner.Game.CoupledSession.PendingMaterialEdits.Single().Handle==owner.Game.Handle(ControllerScene.Entity(100))&&pending.AsSpan().SequenceEqual(resumed.Save()),"Pending raw Material CAS and selected Actor survive complete Lab Load.");
        lab.Step();resumed.Step();var frame=new LabView(build,"material27").Initial(lab);frame.Scene.Validate();
        Check("material-lab-grip-single-step-frame",lab.Tick==1&&owner.Game.MaterialOf(ControllerScene.Entity(100))==ProductionControllerMaterialAuthoring.Preset(179)&&lab.Save().AsSpan().SequenceEqual(resumed.Save())&&frame.Binding.CanonicalState.StartsWith(owner.SaveMagic+"/",StringComparison.Ordinal)&&LabView.Hud(lab).Contains("Material support 100",StringComparison.Ordinal),"One Rigid/ECS Tick applies Grip; visible metadata discovers the current support and coefficients.");
        owner.SelectNextController();owner.SelectNextController();ProductionControllerMaterialAuthoring.Queue(owner,180);lab.Step();var applied=lab.Save();lab.Replay();owner=lab.ProductionControllerOwner;
        Check("material-lab-dynamic-support-replay",owner.SelectedControllerIndex==2&&owner.Game.MaterialOf(ControllerScene.Entity(101))==ProductionControllerMaterialAuthoring.Preset(180)&&applied.AsSpan().SequenceEqual(lab.Save()),"Selected dynamic support receives Bounce without losing finite body ownership or replay bytes.");
        ProductionControllerMaterialAuthoring.Queue(owner,181);var mid=lab.Save();File.WriteAllBytes(Path.Combine(output,"material-pending.phylab"),mid);lab.Step();
        Check("material-lab-reset-inherits",owner.Game.MaterialOf(ControllerScene.Entity(101)) is null&&owner.Game.CoupledSession.PendingMaterialEdits.Length==0,"Reset removes the authored override and resumes World coefficient inheritance.");
        var held=lab.Save();bool failed=false;
        try{LabAuthoringCapture.Apply(lab,s=>ProductionControllerMaterialAuthoring.Queue(s.ProductionControllerOwner,178),new(build,"material27"),_=>throw new InvalidDataException("fixture-material-capture-failure"));}catch(LabCaptureExchangeException e){failed=!e.Uncertain;}
        Check("material-lab-candidate-capture-held",failed&&held.AsSpan().SequenceEqual(lab.Save()),"Rejected candidate Capture retains complete accepted Material, pending and Controller authority.");
    }
}
