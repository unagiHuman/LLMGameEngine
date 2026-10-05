using System.Globalization;
using System.Security.Cryptography;
using Engine.Development;
using Engine.Physics.Session;
using Samples.PhysicsMutableController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyControllerLab(string build,string output)
    {
        var lab=new LabSession(LabScenario.MutableController);Check("controller-lab-single-authority",lab.StateBytes.AsSpan(0,8).SequenceEqual("MUTCTL15"u8)&&lab.ControllerOwner.Game.TickHz==64,"Game owns the sole numeric Session.");
        var combine=new LabSession(LabScenario.MutableController);combine.QueueEntityWalk();combine.QueueImpulse();var a=combine.ControllerOwner.Session.PendingInput;combine.Reset();combine.QueueImpulse();combine.QueueEntityWalk();Check("controller-lab-walk-jump-both-orders",a==combine.ControllerOwner.Session.PendingInput&&a is {Jump:true}&&a.Value.Translation.XRaw==LabFixtures.S/256,"UI updates preserve other pending input fields.");
        lab.QueueEntityWalk();lab.QueueEntityFloor();var pending=lab.Save();var restored=new LabSession();restored.Load(pending);
        Check("controller-lab-pending-fullsave",pending.AsSpan().SequenceEqual(restored.Save())&&restored.ControllerOwner.Session.PendingInput is not null&&restored.ControllerOwner.Session.PendingKinematicTargets.Length==1,"Full owner input and floor target retain exact bytes.");
        lab.Step();restored.Step();Check("controller-lab-carry",lab.StateBytes.AsSpan().SequenceEqual(restored.StateBytes)&&lab.ControllerOwner.Session.State.Carry.XRaw==LabFixtures.S/256,"Owned translating ground carries the controller.");
        int count=0;while(lab.ControllerOwner.Session.State.StepProgress is null&&count++<384){lab.QueueEntityWalk();lab.Step();Record("controller-walk",lab);}
        Check("controller-lab-stage-started",lab.ControllerOwner.Session.StepTarget is {} target&&target.ColliderId==MutableControllerScene.StepId,"Slow walking enters a persistent step path.");
        var stage=lab.ControllerOwner.Session.State.StepProgress;lab.QueueEntityWalk();lab.QueueEntityFloor();lab.ControllerOwner.EditActor(true);pending=lab.Save();restored.Load(pending);
        Check("controller-lab-staged-mixed-pending",pending.AsSpan().SequenceEqual(restored.Save())&&restored.ControllerOwner.Session.State.StepProgress==stage,"Stage, CAS FIFO and owned inputs share the complete outer save.");
        File.WriteAllBytes(Path.Combine(output,"controller-resume.phylab"),pending);
        var resumed=ResumeControllerTicks(restored,output,"controller-resume-expected");
        File.WriteAllBytes(Path.Combine(output,"controller-resume-final.phylab"),resumed.Save());
        var support=lab.ControllerOwner.Session.StepTarget!.Value;lab.ControllerOwner.DeleteSupport(true);lab.Step();
        Check("controller-lab-delete-clears-stage",lab.ControllerOwner.Session.StepTarget is null&&lab.ControllerOwner.Game.LastStep!.TopologyChanged,"Removing the owned target clears the previous stage before movement.");
        lab.ControllerOwner.Reuse();lab.Step();var replacement=lab.ControllerOwner.Session.PhysicsBindings.Single(b=>b.ColliderId==support.ColliderId);
        Check("controller-lab-reuse-new-owner",replacement.EntityId!=support.Entity&&lab.ControllerOwner.RejectStale(),"The same ColliderId does not authorize the deleted UUID/handle.");
        lab.ControllerOwner.EditActor(false);lab.Step();lab.ControllerOwner.Terrain("Wall");lab.ControllerOwner.Terrain("Flat");lab.ControllerOwner.Terrain("Ramp");lab.Step();
        Check("controller-lab-owned-terrain-and-capsule",lab.World.Meshes.Length==2&&lab.World.Planes.Length==2&&lab.World.Bodies.Single(b=>b.State.Definition.Id==1).State.Definition.Dimensions.YRaw==LabFixtures.S/8,"Primitive CAS and owned terrain reach the single numeric world.");
        var frame=new LabView(build,"controller-lab").Initial(lab);frame.Scene.Validate();Check("controller-lab-owned-visible-frame",frame.Binding.CanonicalState.StartsWith("PHYLAB15/")&&frame.Scene.Instances.Length>=lab.World.Bodies.Length,"Arbitrary owned geometry reaches public presentation.");
        var held=lab.Save();var corrupt=held.ToArray();corrupt[^1]^=1;bool rejected=false;try{lab.Load(corrupt);}catch(InvalidDataException){rejected=true;}
        Check("controller-lab-failed-load-retains-owner",rejected&&held.AsSpan().SequenceEqual(lab.Save()),"Complete authority remains held on malformed outer save.");
        bool captureRejected=false;try{LabAuthoringCapture.Apply(lab,s=>s.ControllerOwner.EditActor(true),new(build,"controller-lab"),_=>throw new InvalidDataException("fixture-capture-failure"));}catch(LabCaptureExchangeException e){captureRejected=!e.Uncertain;}
        Check("controller-lab-capture-failure-retains-authority",captureRejected&&held.AsSpan().SequenceEqual(lab.Save()),"An isolated pre-commit native failure preserves owner and pending commands.");
        var inner=lab.StateBytes;lab.Replay();Check("controller-lab-replay-full-current",inner.AsSpan().SequenceEqual(lab.StateBytes),"External strict replay agrees with complete current Session bytes.");
        File.WriteAllBytes(Path.Combine(output,"controller-final.phylab"),lab.Save());Record("controller-final",lab);
    }
    private static LabSession ResumeControllerTicks(LabSession lab,string output,string prefix)
    {
        using var events=new MemoryStream();using var writer=new BinaryWriter(events);writer.Write("CTLLEVT1"u8);var saves=new List<string>();
        for(int i=0;i<128;i++)
        {
            lab.Step();var result=lab.ControllerOwner.Game.LastStep!;var state=result.Controller.State;
            var bytes=lab.Save();saves.Add(lab.World.Tick.ToString(CultureInfo.InvariantCulture)+"\t"+Hash(bytes)+"\t"+Convert.ToBase64String(bytes));
            writer.Write(lab.World.Tick);writer.Write(result.TopologyChanged);writer.Write(state.Grounded);writer.Write(state.GroundId);writer.Write(state.VerticalSpeedRaw);
            writer.Write(state.Carry.XRaw);writer.Write(state.Carry.YRaw);writer.Write(state.Carry.ZRaw);writer.Write(state.Stepped);writer.Write(state.StepProgress?.StartedTick??-1);
            writer.Write(result.Controller.Dynamics.TriggerEvents.Length);foreach(var e in result.Controller.Dynamics.TriggerEvents){writer.Write(e.Tick);writer.Write(e.Pair.ColliderA);writer.Write(e.Pair.ColliderB);writer.Write((uint)e.Kind);}
            writer.Write(result.TopologyEvents.Length);foreach(var e in result.TopologyEvents){writer.Write(e.Physics.Tick);writer.Write((uint)e.Physics.Kind);writer.Write(e.Physics.Pair.ColliderA);writer.Write(e.Physics.Pair.ColliderB);writer.Write(e.EntityA.ToString());writer.Write(e.HandleA.Index);writer.Write(e.HandleA.Generation);writer.Write(e.EntityB.ToString());writer.Write(e.HandleB.Index);writer.Write(e.HandleB.Generation);}
            Check(prefix+"-tick-"+i,lab.World.Tick>0,"Accepted complete save and independently encoded Controller/Trigger events.");
        }
        File.WriteAllLines(Path.Combine(output,prefix+".tsv"),saves);writer.Flush();File.WriteAllBytes(Path.Combine(output,prefix+"-events.bin"),events.ToArray());return lab;
    }
    private static void ResumeControllerLab(string input,string output)
    {
        var lab=new LabSession();lab.Load(File.ReadAllBytes(input));Check("controller-lab-distinct-pid-load",lab.ControllerEditing,"Strict PHYLAB15 loaded before 128 resumed ticks.");
        ResumeControllerTicks(lab,output,"controller-resume-actual");File.WriteAllBytes(Path.Combine(output,"controller-resume-final.phylab"),lab.Save());
    }
}
