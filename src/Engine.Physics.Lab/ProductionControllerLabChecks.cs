using System.Globalization;
using Engine.Development;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionControllerLab(string build,string output,PhysicsControllerProfile profile,bool stabilized,ControllerReplayHistory history,bool editableScene=false)
    {
        if(profile==PhysicsControllerProfile.Joint28){VerifyProductionJointTypesLab(build,output,history);return;}
        if(profile==PhysicsControllerProfile.Material27){VerifyProductionMaterialLab(build,output,history);return;}
        if(profile==PhysicsControllerProfile.Coupled26){VerifyProductionCoupledLab(build,output,history);return;}
        if(profile==PhysicsControllerProfile.Route25){VerifyProductionRouteLab(build,output,history);return;}
        if(profile==PhysicsControllerProfile.Integrated24){VerifyProductionIntegratedLab(build,output,history);return;}
        if(profile==PhysicsControllerProfile.Locomotion23){VerifyProductionLocomotionLab(build,output,history);return;}
        if(editableScene){VerifyProductionSceneLab(build,output,profile,stabilized,history);return;}
        var lab=new LabSession();lab.SelectProductionController(profile,stabilized,history);var owner=lab.ProductionControllerOwner;
        Check("production-lab-explicit-profile",owner.Game.ControllerProfile==profile&&owner.Game.Stabilized==stabilized&&owner.Game.History==history&&lab.Save().AsSpan(0,8).SequenceEqual("PHYLAB21"u8),"Explicit Game profile, mode and replay history policy are retained by the complete Lab envelope.");
        bool yaw=profile==PhysicsControllerProfile.Yaw17;
        if(yaw)owner.Yaw(false);else owner.Walk(false);
        var pending=lab.Save();var restored=new LabSession();restored.Load(pending);
        Check("production-lab-pending-fullsave",pending.AsSpan().SequenceEqual(restored.Save())&&restored.PendingCount==1,"Pending input or finite yaw target belongs to the complete Game owner.");
        for(int i=0;i<8;i++)
        {
            lab.Step();restored.Step();Check("production-lab-step-"+i,lab.Tick==i+1&&lab.Save().AsSpan().SequenceEqual(restored.Save()),"Single numeric Step produces exactly the same complete owner after Load.");
        }
        Check("production-lab-clock",lab.Tick==8&&lab.World.Tick==(yaw?0:8),"Yaw uses its absolute owner Tick and leaves its independent static query view at Tick0.");
        var active=lab.Save();File.WriteAllBytes(Path.Combine(output,"production-resume.phylab"),active);
        var consumer=new LabSession();consumer.Load(active);AdvanceProductionControllerLab(consumer,output,"production-resume-expected");
        var frame=new LabView(build,"production-lab").Initial(lab);frame.Scene.Validate();
        Check("production-lab-frame",frame.Binding.Tick==lab.Tick&&frame.Binding.CanonicalState.StartsWith("PHYLAB21/",StringComparison.Ordinal)&&frame.Scene.Instances.Length>=lab.World.Bodies.Length,"Fixed UUID mirrors and the owner Tick reach the shared public presentation.");
        var hold=lab.Save();var malformed=hold.ToArray();malformed[^1]^=1;bool rejected=false;
        try{lab.Load(malformed);}catch(InvalidDataException){rejected=true;}
        Check("production-lab-failed-load-retains-owner",rejected&&hold.AsSpan().SequenceEqual(lab.Save()),"Malformed complete envelope retains mode, pending input and authority.");
        bool unsupported=false;try{if(yaw)owner.Walk(false);else owner.Yaw(false);}catch(DevelopmentException){unsupported=true;}
        Check("production-lab-profile-operation-rejected",unsupported&&hold.AsSpan().SequenceEqual(lab.Save()),"Profile-incompatible input is rejected without changing the committed owner.");
        bool captureRejected=false;
        try{LabAuthoringCapture.Apply(lab,s=>s.Step(),new(build,"production-lab"),_=>throw new InvalidDataException("fixture-capture-failure"));}
        catch(LabCaptureExchangeException e){captureRejected=!e.Uncertain;}
        Check("production-lab-capture-failure-retains-owner",captureRejected&&hold.AsSpan().SequenceEqual(lab.Save()),"Isolated pre-commit display failure holds the complete numeric owner.");
        lab.Replay();Check("production-lab-replay",hold.AsSpan().SequenceEqual(lab.Save()),"Replay from the saved checkpoint reproduces the complete Lab authority.");
        lab.Reset();Check("production-lab-reset-profile",lab.Tick==0&&lab.ProductionControllerOwner.Game.ControllerProfile==profile&&lab.ProductionControllerOwner.Game.Stabilized==stabilized&&lab.ProductionControllerOwner.Game.History==history,"Reset preserves the explicitly chosen profile, stabilization mode and replay history policy.");
        hold=lab.Save();bool badMode=false;try{lab.SelectProductionController(PhysicsControllerProfile.Yaw17,true);}catch(DevelopmentException){badMode=true;}
        Check("production-lab-rejected-mode-retains-owner",badMode&&hold.AsSpan().SequenceEqual(lab.Save()),"Unsupported Yaw plus Stabilization19 cannot replace the previous owner.");
        var old=new LabSession(LabScenario.MutableController);Check("production-lab-old-format-retained",old.Save().AsSpan(0,8).SequenceEqual("PHYLAB15"u8),"Existing v15 remains independent and is not automatically migrated.");
        File.WriteAllBytes(Path.Combine(output,"production-final.phylab"),lab.Save());
        File.WriteAllText(Path.Combine(output,"controller-contracts.txt"),owner.Game.ControllerProfile+"\nStabilized="+owner.Game.Stabilized+"\n"+owner.Game.ActiveControllerContract+"\n"+owner.Game.ActiveExecutionContract+"\n");
    }
    private static void AdvanceProductionControllerLab(LabSession lab,string output,string prefix)
    {
        var rows=new List<string>();
        for(int i=0;i<16;i++)
        {
            lab.Step();rows.Add(lab.Tick.ToString(CultureInfo.InvariantCulture)+"\t"+Hash(lab.Save()));
            Check(prefix+"-tick-"+i,lab.ProductionControllerEditing&&lab.Tick>0,"Accepted complete Lab save after one numeric Step.");
        }
        File.WriteAllLines(Path.Combine(output,prefix+".tsv"),rows);File.WriteAllBytes(Path.Combine(output,prefix+".phylab"),lab.Save());
    }
    private static void ResumeProductionControllerLab(string input,string output)
    {
        var lab=new LabSession();lab.Load(File.ReadAllBytes(input));
        Check("production-lab-distinct-pid-load",lab.ProductionControllerEditing,"Strict PHYLAB21 restores the saved Game profile, mode and replay history policy before the short resume.");
        AdvanceProductionControllerLab(lab,output,"production-resume-actual");
    }
}
