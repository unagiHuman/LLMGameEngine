using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal sealed unsafe partial class LabWindow
{
    private bool ProductionSceneEditing=>session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.SceneEditing;
    private const int ProductionRightId=141,ProductionLeftId=142,ProductionClearId=143,ProductionYawRightId=144,ProductionYawLeftId=145;
    private void CreateProductionControllerControls()
    {
        string[] names=["Walk +X","Walk -X","Clear Pending","Yaw +90","Yaw -90"];
        for(int i=0;i<names.Length;i++)controls[141+i]=Child("BUTTON",names[i],552+(i%3)*154,632+(i/3)*40,148,32,141+i);
        string[] locomotion=["Jump","Floor +X","Floor -X","Floor Up","Floor Stop"];for(int i=0;i<locomotion.Length;i++)controls[161+i]=Child("BUTTON",locomotion[i],552+i*92,788,88,32,161+i);
        string[] editing=["Spawn Sphere","Spawn Box","Spawn Capsule","Delete Body","Body Shape","Body Size","Body Mass","Plane Wall","Mesh Flat","Mesh Ramp","Delete Terrain","Ball Socket","Hinge","Delete Joint","Clear Commands"];
        for(int i=0;i<editing.Length;i++)controls[146+i]=Child("BUTTON",editing[i],552+(i%4)*116,640+(i/4)*36,110,32,146+i);
    }
    private void RefreshProductionControllerControls()
    {
        for(int i=141;i<=145;i++)
        {
            bool available=session.ProductionControllerEditing;
            if(available){bool yaw=session.ProductionControllerOwner.Game.ControllerProfile==PhysicsControllerProfile.Yaw17;available=i==ProductionClearId||(i>=ProductionYawRightId)==yaw;}
            NativeLab.Show(controls[i],session.ProductionControllerEditing&&!(ProductionSceneEditing&&i>=ProductionYawRightId)?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
        for(int i=161;i<=165;i++){bool available=session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.Capabilities.TranslationPlatforms;NativeLab.Show(controls[i],available?5:0);NativeLab.Enable(controls[i],available?1:0);}
        if(!ProductionSceneEditing){for(int i=146;i<=160;i++)NativeLab.Show(controls[i],0);return;}
        var game=session.ProductionControllerOwner.Game;var state=game.Observe();var world=state.Physics;
        bool ready=game.StructuralPendingCount==0,body=ProductionControllerSceneAuthoring.Body(game) is not null,terrain=ProductionControllerSceneAuthoring.Terrain(game) is not null;
        for(int i=146;i<=160;i++)
        {
            bool available=ready;
            if(i is >=146 and <=148)available&=world.Bodies.Length<64;
            if(i is >=149 and <=152)available&=body;
            if(i==153)available&=world.Planes.Length<16;
            if(i is 154 or 155)available&=!game.Stabilized&&world.Meshes.Length<16;
            if(i==156)available&=terrain;
            if(i is 157 or 158)available&=game.ControllerProfile==PhysicsControllerProfile.Joint18&&ProductionControllerSceneAuthoring.JointEndpoints(game) is not null&&world.Joints.Length<64;
            if(i==159)available&=game.ControllerProfile==PhysicsControllerProfile.Joint18&&world.Joints.Length>0;
            if(i==160)available=game.StructuralPendingCount>0;
            NativeLab.Show(controls[i],5);NativeLab.Enable(controls[i],available?1:0);
        }
    }
    private void LayoutProductionSceneEditing()
    {
        for(int i=141;i<=145;i++)Move(controls[i],552+(i-141)%3*154,ProductionSceneEditing?600+(i-141)/3*40:632+(i-141)/3*40,148,32,1);
        if(!ProductionSceneEditing)return;
        Move(hud,552,96,460,432,1);Move(status,552,536,460,60,1);
        for(int i=146;i<=160;i++)Move(controls[i],552+(i-146)%4*116,640+(i-146)/4*36,110,32,1);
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
            case >=161 and <=165:ProductionControllerLocomotionAuthoring.Queue(owner,id);break;
            case >=146 and <=160:ProductionControllerSceneAuthoring.Queue(owner,(ProductionSceneAction)id);break;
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
