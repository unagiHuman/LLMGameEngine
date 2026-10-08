using System.Buffers.Binary;
using Engine.Development;
using Engine.Simulation;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionJointTypesLab(string build,string output,ControllerReplayHistory history)
    {
        var lab=new LabSession();lab.SelectProductionController(PhysicsControllerProfile.Joint28,false,history,true);var owner=lab.ProductionControllerOwner;
        Check("joint28-lab-explicit-owner",owner.SaveMagic=="PHYLAB28"&&owner.Game.SupportsJointTypes&&owner.Game.SupportsMaterials&&ProductionControllerJointTypesAuthoring.Kinds.Length==7&&ProductionControllerJointTypesAuthoring.Endpoints(owner.Game) is {A.ColliderId:102,B.ColliderId:103},"Joint28 retains Material capabilities and exposes all seven presets on nearby dynamic bodies.");
        ProductionControllerJointTypesAuthoring.Create(owner,JointKind.Fixed);var pending=lab.Save();var restored=new LabSession();restored.Load(pending);
        bool pendingCreateExact=pending.AsSpan().SequenceEqual(restored.Save())&&owner.Game.StructuralPendingCount==1;
        lab.Step();restored.Step();owner.SelectNextJoint();restored.ProductionControllerOwner.SelectNextJoint();owner.SelectNextController();restored.ProductionControllerOwner.SelectNextController();
        var selected=owner.SelectedJoint!.Value;var frame=new LabView(build,"joint28").Initial(lab);frame.Scene.Validate();var held=lab.Save();var loaded=new LabSession();loaded.Load(held);lab.Replay();owner=lab.ProductionControllerOwner;
        Check("joint28-lab-create-selection-frame-replay",pendingCreateExact&&selected.Definition.Kind==JointKind.Fixed&&selected.HandleA==owner.Game.Handle(ControllerScene.Entity(102))&&selected.HandleB==owner.Game.Handle(ControllerScene.Entity(103))&&held.AsSpan().SequenceEqual(restored.Save())&&held.AsSpan().SequenceEqual(loaded.Save())&&held.AsSpan().SequenceEqual(lab.Save())&&owner.SelectedJointHandle==selected.Handle&&owner.SelectedControllerIndex==1&&frame.Binding.CanonicalState.StartsWith("PHYLAB28/",StringComparison.Ordinal)&&LabView.Hud(lab).Contains("Joint 1:1 Fixed",StringComparison.Ordinal),"Pending Create and exact saved Joint and Actor selections survive Load and Replay and discover the live frame owner.");
        bool allKinds=true;foreach(var kind in ProductionControllerJointTypesAuthoring.Kinds.Where(k=>k!=JointKind.Fixed)){ProductionControllerJointTypesAuthoring.Apply(owner,kind);lab.Step();allKinds&=owner.SelectedJoint!.Value.Definition.Kind==kind;}
        ProductionControllerJointTypesAuthoring.Apply(owner,JointKind.Spring);pending=lab.Save();restored=new LabSession();restored.Load(pending);var edit=owner.Game.CoupledSession.PendingJointEdits.Single();lab.Step();restored.Step();held=lab.Save();lab.Replay();owner=lab.ProductionControllerOwner;
        Check("joint28-lab-all-kind-edit-cas-resume",allKinds&&edit.Joint==selected.Handle&&pending.AsSpan().SequenceEqual(ProductionControllerLabOwner.Load(pending).Owner.Save(true))&&held.AsSpan().SequenceEqual(restored.Save())&&held.AsSpan().SequenceEqual(lab.Save())&&owner.SelectedJoint!.Value.Definition.Kind==JointKind.Spring,"All seven presets use the same lifetime; ten-argument expected-definition CAS survives pending Load and consumes once at Step.");
        var current=owner.SelectedJoint!.Value;var stale=owner.Game.JointEditCommand(current.Handle.Id,owner.Game.JointPresetDefinition(current.Handle.Id,JointKind.Fixed,current.EntityA,current.EntityB));stale.Arguments[8]=PhysicsControllerGame.JointDescriptor(selected.Definition);bool rejected=false;
        try{owner.Execute(stale);}catch(EcsException){rejected=true;}
        Check("joint28-lab-stale-definition-held",rejected&&held.AsSpan().SequenceEqual(lab.Save()),"A previous definition cannot overwrite the current Spring or alter the complete accepted selection.");
        bool mislabeled=false,badSelection=false,captureHeld=false;var invalid=held.ToArray();"PHYLAB27"u8.CopyTo(invalid);BinaryPrimitives.WriteUInt32LittleEndian(invalid.AsSpan(8),27);Rehash(invalid);try{lab.Load(invalid);}catch(InvalidDataException){mislabeled=true;}
        invalid=held.ToArray();BinaryPrimitives.WriteUInt64LittleEndian(invalid.AsSpan(21),checked(current.Handle.Generation+1));Rehash(invalid);try{lab.Load(invalid);}catch(InvalidDataException){badSelection=true;}
        try{LabAuthoringCapture.Apply(lab,s=>ProductionControllerJointTypesAuthoring.Apply(s.ProductionControllerOwner,JointKind.Distance),new(build,"joint28"),_=>throw new InvalidDataException("fixture-joint-capture-failure"));}catch(LabCaptureExchangeException e){captureHeld=!e.Uncertain;}
        bool authorityHeld=held.AsSpan().SequenceEqual(lab.Save());owner.Execute(owner.Game.JointDestroyCommand(current.Handle.Id));lab.Step();
        Check("joint28-lab-strict-selection-capture-delete",mislabeled&&badSelection&&captureHeld&&authorityHeld&&owner.SelectedJointHandle is null&&owner.World.Joints.Length==0,"Invalid envelope, stale selected lifetime and failed candidate Capture hold authority; accepted deletion clears the exact selected lifetime.");
        File.WriteAllBytes(Path.Combine(output,"joint28-pending.phylab"),pending);
    }
}
