using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal sealed unsafe partial class LabWindow
{
    private const int ProductionRightId=141,ProductionLeftId=142,ProductionClearId=143,ProductionYawRightId=144,ProductionYawLeftId=145;
    private void CreateProductionControllerControls()
    {
        string[] names=["Walk +X","Walk -X","Clear Pending","Yaw +90","Yaw -90"];
        for(int i=0;i<names.Length;i++)controls[141+i]=Child("BUTTON",names[i],552+(i%3)*154,632+(i/3)*40,148,32,141+i);
    }
    private void RefreshProductionControllerControls()
    {
        for(int i=141;i<=145;i++)
        {
            bool available=session.ProductionControllerEditing;
            if(available){bool yaw=session.ProductionControllerOwner.Game.ControllerProfile==PhysicsControllerProfile.Yaw17;available=i==ProductionClearId||(i>=ProductionYawRightId)==yaw;}
            NativeLab.Show(controls[i],session.ProductionControllerEditing?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
    }
    private void ApplyProductionControllerAction(LabSession target,int id)
    {
        var owner=target.ProductionControllerOwner;
        switch(id)
        {
            case PauseId:target.TogglePause();break;case StepId:target.Pause(true);target.Step();break;
            case ResetId:target.Reset();break;case LoadId:target.Load(ReadSave());break;case ReplayId:target.Replay();break;
            case NextId:target.Select(LabScenario.Ragdoll);break;
            case ProductionRightId:owner.Walk(false);break;case ProductionLeftId:owner.Walk(true);break;
            case ProductionClearId:owner.Clear();break;case ProductionYawRightId:owner.Yaw(false);break;case ProductionYawLeftId:owner.Yaw(true);break;
            default:throw new InvalidDataException("LAB_PRODUCTION_CONTROLLER_CONTROL");
        }
    }
    internal LabWindowObservation SmokeProductionController()
    {
        Pump();bool yaw=session.ProductionControllerOwner.Game.ControllerProfile==PhysicsControllerProfile.Yaw17;
        ClickMutable(yaw?ProductionYawRightId:ProductionRightId);ClickMutable(SaveId);var pending=session.Save();
        ClickMutable(StepId);ClickMutable(LoadId);if(!pending.AsSpan().SequenceEqual(session.Save()))throw new InvalidDataException("LAB_PRODUCTION_PENDING_RESTORE");
        ClickMutable(ProductionClearId);ClickMutable(yaw?ProductionYawRightId:ProductionLeftId);
        for(int i=0;i<8;i++)ClickMutable(StepId);
        ClickMutable(SaveId);var active=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
        if(!active.AsSpan().SequenceEqual(session.Save()))throw new InvalidDataException("LAB_PRODUCTION_ACTIVE_RESTORE");
        var state=session.StateBytes;ClickMutable(ReplayId);if(!state.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidDataException("LAB_PRODUCTION_REPLAY");
        Capture("production-controller-window.png");
        if(events.Any(e=>!e.Applied))throw new InvalidDataException("LAB_PRODUCTION_ACTION_FAILED");
        return CompleteControllerSmoke();
    }
}
