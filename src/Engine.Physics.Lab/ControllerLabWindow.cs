namespace Engine.Physics.Lab;

internal sealed unsafe partial class LabWindow
{
    private const int GroundDeleteId=132,StepDeleteId=133,CapsuleShrinkId=134,CapsuleMassId=135,
        ControllerPlaneId=136,ControllerFlatId=137,ControllerRampId=138,ControllerStaleId=139,ControllerReuseId=140;
    private void CreateControllerControls()
    {
        string[] names=["Delete Ground","Delete Step","Shrink Capsule","Double Mass","Plane Wall","Mesh Flat","Mesh Ramp","Stale Support","Reuse ID"];
        for(int i=0;i<names.Length;i++)controls[132+i]=Child("BUTTON",names[i],552+(i%3)*154,632+(i/3)*40,148,32,132+i);
    }
    private void RefreshControllerControls()
    {
        for(int i=132;i<=140;i++)
        {
            bool available=session.ControllerEditing;
            if(available){var owner=session.ControllerOwner;
                if(i==GroundDeleteId)available=owner.Session.Ground is not null;
                if(i==StepDeleteId)available=owner.Session.StepTarget is not null;
                if(i is ControllerStaleId or ControllerReuseId)available=owner.Deleted is not null;}
            NativeLab.Show(controls[i],session.ControllerEditing?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
    }
    private void ApplyControllerAction(LabSession target,int id)
    {
        var owner=target.ControllerOwner;
        switch(id)
        {
            case PauseId:target.TogglePause();break;case StepId:target.Pause(true);target.Step();break;
            case ResetId:target.Reset();break;case LoadId:target.Load(ReadSave());break;case ReplayId:target.Replay();break;
            case NextId:target.Select(LabScenario.Ragdoll);break;case ImpulseId:target.QueueImpulse();break;
            case WalkId:owner.Input(LabFixtures.S/256);break;case FloorId:owner.Floor();break;
            case GroundDeleteId:owner.DeleteSupport(false);break;case StepDeleteId:owner.DeleteSupport(true);break;
            case CapsuleShrinkId:owner.EditActor(false);break;case CapsuleMassId:owner.EditActor(true);break;
            case ControllerPlaneId:owner.Terrain("Wall");break;case ControllerFlatId:owner.Terrain("Flat");break;case ControllerRampId:owner.Terrain("Ramp");break;
            case ControllerStaleId:owner.RejectStale();break;case ControllerReuseId:owner.Reuse();break;
            default:throw new InvalidDataException("LAB_CONTROLLER_CONTROL");
        }
    }
    internal LabWindowObservation SmokeController()
    {
        Pump();ClickMutable(WalkId);ClickMutable(FloorId);ClickMutable(SaveId);var pending=session.Save();
        ClickMutable(StepId);ClickMutable(LoadId);if(!pending.AsSpan().SequenceEqual(session.Save()))throw new InvalidDataException("LAB_CONTROLLER_PENDING_RESTORE");
        bool staged=false;for(int i=0;i<384;i++)
        {
            ClickMutable(WalkId);ClickMutable(StepId);
            if(session.ControllerOwner.Session.State.StepProgress is not null){staged=true;break;}
        }
        if(!staged)throw new InvalidDataException("LAB_CONTROLLER_STAGE_MISSING");
        Capture("controller-step-window.png");ClickMutable(SaveId);var step=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
        if(!step.AsSpan().SequenceEqual(session.Save()))throw new InvalidDataException("LAB_CONTROLLER_STAGE_RESTORE");
        ClickMutable(StepDeleteId);ClickMutable(StepId);if(session.ControllerOwner.Session.StepTarget is not null)throw new InvalidDataException("LAB_CONTROLLER_STAGE_REPROBE");
        ClickMutable(ControllerReuseId);ClickMutable(StepId);ClickMutable(ControllerStaleId);
        ClickMutable(CapsuleMassId);ClickMutable(StepId);ClickMutable(CapsuleShrinkId);ClickMutable(StepId);
        ClickMutable(ControllerFlatId);ClickMutable(StepId);ClickMutable(ControllerRampId);ClickMutable(StepId);ClickMutable(ControllerPlaneId);ClickMutable(StepId);
        ClickMutable(ImpulseId);ClickMutable(FloorId);ClickMutable(SaveId);pending=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
        if(!pending.AsSpan().SequenceEqual(session.Save()))throw new InvalidDataException("LAB_CONTROLLER_JUMP_RESTORE");
        for(int i=0;i<128;i++)ClickMutable(StepId);var final=session.StateBytes;ClickMutable(ReplayId);
        if(!final.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidDataException("LAB_CONTROLLER_REPLAY");
        Capture("controller-final-window.png");return CompleteControllerSmoke();
    }
    private LabWindowObservation CompleteControllerSmoke()
    {
        File.WriteAllText(Path.Combine(output,"ui-events.json"),System.Text.Json.JsonSerializer.Serialize(events.ToArray(),LabJson.Default.LabUiEventArray));
        File.WriteAllBytes(Path.Combine(output,"gpu-session.phylab"),session.Save());
        PngCapture.Write(Path.Combine(output,"gpu-final.png"),rgba,256,256);
        Capture("window-final.png");NativeLab.Send(window,0x10,0,0);Pump();Dispose();return Observation();
    }
}
