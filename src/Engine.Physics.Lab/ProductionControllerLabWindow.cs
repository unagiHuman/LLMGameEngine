using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal sealed unsafe partial class LabWindow
{
    private bool ProductionSceneEditing=>session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.SceneEditing;
    private bool ProductionPlatformYaw=>session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.Capabilities.TranslationPlatforms&&session.ProductionControllerOwner.Game.Capabilities.YawPlatforms;
    private bool ProductionRoutes=>session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.SupportsPlatformRoutes;
    private bool ProductionMaterials=>session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.SupportsMaterials;
    private bool ProductionJointTypes=>session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.SupportsJointTypes;
    private JointKind productionJointKind=JointKind.Fixed;
    private bool ProductionCoupled=>session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.SupportsCoupledControllers;
    private const int ProductionRightId=141,ProductionLeftId=142,ProductionClearId=143,ProductionYawRightId=144,ProductionYawLeftId=145;
    private void CreateProductionControllerControls()
    {
        string[] names=["Walk +X","Walk -X","Clear Pending","Yaw +90","Yaw -90"];
        for(int i=0;i<names.Length;i++)controls[141+i]=Child("BUTTON",names[i],552+(i%3)*154,632+(i/3)*40,148,32,141+i);
        string[] locomotion=["Jump","Floor +X","Floor -X","Floor Up","Floor Stop","Floor Yaw +","Floor Yaw -"];for(int i=0;i<locomotion.Length;i++)controls[161+i]=Child("BUTTON",locomotion[i],552+(i%4)*116,788+(i/4)*36,110,32,161+i);
        string[] routes=["Floor Shuttle","Floor Loop","Floor Spin Loop"];for(int i=0;i<routes.Length;i++)controls[168+i]=Child("BUTTON",routes[i],552+i*116,864,110,32,168+i);
        string[] coupled=["Actor Next","Floor Pitch +","Floor Pitch -","Floor Roll +","Floor Roll -","Dynamic Kick +","Dynamic Kick -"];for(int i=0;i<coupled.Length;i++)controls[171+i]=Child("BUTTON",coupled[i],552+(i%4)*116,864+(i/4)*36,110,32,171+i);
        controls[186]=Child("BUTTON","Hull + Pair",900,900,110,32,186);
        string[] materials=["Material Ice","Material Grip","Material Bounce","Inherit World"];for(int i=0;i<materials.Length;i++)controls[178+i]=Child("BUTTON",materials[i],552+i*116,936,110,32,178+i);
        controls[182]=NativeLab.Create(0,"COMBOBOX","",0x50210003,552,976,140,230,window,182,instance,0);if(controls[182]==0)throw new InvalidOperationException("LAB_JOINT_KIND_CONTROL");children.Add(controls[182]);
        foreach(var kind in ProductionControllerJointTypesAuthoring.Kinds){nint text=System.Runtime.InteropServices.Marshal.StringToHGlobalUni(kind.ToString());try{NativeLab.Send(controls[182],0x143,0,text);}finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(text);}}
        NativeLab.Send(controls[182],0x14e,2,0);controls[183]=Child("BUTTON","Joint Next",698,976,102,32,183);controls[184]=Child("BUTTON","Create Joint",806,976,102,32,184);controls[185]=Child("BUTTON","Apply Joint",914,976,98,32,185);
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
        for(int i=161;i<=167;i++)
        {
            bool visible=session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.Capabilities.TranslationPlatforms&&(i<=165||ProductionPlatformYaw);
            bool available=visible;
            if(available){var selectedGame=session.ProductionControllerOwner.Game;available=i==161?selectedGame.Capabilities.Jump:i>=166?ProductionControllerLocomotionAuthoring.CanYaw(selectedGame):ProductionControllerLocomotionAuthoring.Platform(selectedGame) is not null;if(i is not(161 or 165))available&=!ProductionControllerRouteAuthoring.Active(selectedGame);}
            NativeLab.Show(controls[i],visible?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
        for(int i=168;i<=170;i++)
        {
            bool available=ProductionRoutes;
            if(available){var selectedGame=session.ProductionControllerOwner.Game;available=selectedGame.StructuralPendingCount==0&&ProductionControllerLocomotionAuthoring.Platform(selectedGame) is not null&&!ProductionControllerRouteAuthoring.Active(selectedGame)&&(i!=170||ProductionControllerLocomotionAuthoring.CanYaw(selectedGame));}
            NativeLab.Show(controls[i],ProductionRoutes?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
        for(int i=171;i<=177;i++)
        {
            bool available=ProductionCoupled;
            if(available){var selectedGame=session.ProductionControllerOwner.Game;available=i==171||i>=176&&ProductionControllerCoupledAuthoring.DynamicSupport(selectedGame) is not null||i is >=172 and <=175&&ProductionControllerLocomotionAuthoring.CanYaw(selectedGame);}
            NativeLab.Show(controls[i],ProductionCoupled?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
        NativeLab.Show(controls[186],ProductionCoupled?5:0);NativeLab.Enable(controls[186],ProductionCoupled&&session.ProductionControllerOwner.Game.StructuralPendingCount==0&&session.World.Bodies.Length<=62?1:0);
        for(int i=178;i<=181;i++){bool available=ProductionMaterials&&ProductionControllerMaterialAuthoring.Target(session.ProductionControllerOwner) is not null;NativeLab.Show(controls[i],ProductionMaterials?5:0);NativeLab.Enable(controls[i],available?1:0);}
        for(int i=182;i<=185;i++){bool available=ProductionJointTypes;if(available){var owner=session.ProductionControllerOwner;available=i<=183||owner.Game.StructuralPendingCount==0&&(i==184?owner.World.Joints.Length<64&&ProductionControllerJointTypesAuthoring.Endpoints(owner.Game) is not null:owner.SelectedJoint is not null);}NativeLab.Show(controls[i],ProductionJointTypes?5:0);NativeLab.Enable(controls[i],available?1:0);}
        if(!ProductionSceneEditing){for(int i=146;i<=160;i++)NativeLab.Show(controls[i],0);return;}
        var game=session.ProductionControllerOwner.Game;var state=game.Observe();var world=state.Physics;
        bool ready=game.StructuralPendingCount==0,body=ProductionControllerSceneAuthoring.Body(game) is not null,terrain=ProductionControllerSceneAuthoring.Terrain(game) is not null;
        for(int i=146;i<=160;i++)
        {
            bool available=ready;
            if(i is >=146 and <=148)available&=world.Bodies.Length<64;
            if(i is >=149 and <=152)available&=body;
            if(i is >=150 and <=152&&ProductionControllerSceneAuthoring.Body(game) is {} selected)available&=!game.BodyGeometry(selected.Entity).ContainsConvexHull;
            if(i==153)available&=world.Planes.Length<16;
            if(i is 154 or 155)available&=!game.Stabilized&&world.Meshes.Length<16;
            if(i==156)available&=terrain;
            if(i is 157 or 158)available&=game.Capabilities.Joints&&ProductionControllerSceneAuthoring.JointEndpoints(game) is not null&&world.Joints.Length<64;
            if(i==159)available&=game.Capabilities.Joints&&world.Joints.Length>0;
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
        for(int i=161;i<=167;i++)Move(controls[i],ProductionPlatformYaw?552+(i-161)%4*116:552+(i-161)*92,ProductionPlatformYaw?788+(i-161)/4*36:788,ProductionPlatformYaw?110:88,32,1);
        for(int i=168;i<=170;i++)Move(controls[i],552+(i-168)*116,864,110,32,1);
        for(int i=171;i<=177;i++)Move(controls[i],552+(i-171)%4*116,864+(i-171)/4*36,110,32,1);
        for(int i=178;i<=181;i++)Move(controls[i],552+(i-178)*116,936,110,32,1);
        Move(controls[182],552,976,140,230,1);Move(controls[183],698,976,102,32,1);Move(controls[184],806,976,102,32,1);Move(controls[185],914,976,98,32,1);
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
            case >=161 and <=167:ProductionControllerLocomotionAuthoring.Queue(owner,id);break;
            case >=168 and <=170:ProductionControllerRouteAuthoring.Queue(owner,id);break;
            case >=178 and <=181:ProductionControllerMaterialAuthoring.Queue(owner,id);break;
            case 186:HullControllerLabAuthoring.Spawn(owner);break;
            case 183:owner.SelectNextJoint();break;
            case 184:ProductionControllerJointTypesAuthoring.Create(owner,productionJointKind);break;
            case 185:ProductionControllerJointTypesAuthoring.Apply(owner,productionJointKind);break;
            case >=171 and <=177:ProductionControllerCoupledAuthoring.Queue(owner,id);break;
            case >=146 and <=160:ProductionControllerSceneAuthoring.Queue(owner,(ProductionSceneAction)id);break;
            default:throw new InvalidDataException("LAB_PRODUCTION_CONTROLLER_CONTROL");
        }
    }
    internal LabWindowObservation SmokeProductionController()
    {
        if(ProductionJointTypes)
        {
            Pump();ClickMutable(184);ClickMutable(StepId);ClickMutable(183);productionJointKind=JointKind.Spring;NativeLab.Send(controls[182],0x14e,5,0);ClickMutable(185);ClickMutable(SaveId);var jointPending=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
            if(!jointPending.AsSpan().SequenceEqual(session.Save()))throw new InvalidDataException("LAB_JOINT_PENDING_RESTORE");ClickMutable(StepId);var jointApplied=session.Save();ClickMutable(ReplayId);
            if(!jointApplied.AsSpan().SequenceEqual(session.Save())||session.ProductionControllerOwner.SelectedJoint!.Value.Definition.Kind!=JointKind.Spring)throw new InvalidDataException("LAB_JOINT_SELECTION_REPLAY");
            for(int i=0;i<5;i++)ClickMutable(StepId);
            Capture("joint28-controller-window.png");if(events.Any(e=>!e.Applied))throw new InvalidDataException("LAB_JOINT_ACTION_FAILED");return CompleteControllerSmoke();
        }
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
