using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

internal sealed record LabUiEvent(int Control, string Action, long BeforeTick, long AfterTick, bool Applied, string? Failure);
internal sealed record LabWindowObservation(int ProcessId,long WindowHandle,bool WasVisible,int Frames,int PaintCalls,
    string ScreenshotSha256,string GpuRgbaSha256,LabUiEvent[] Events,ForwardNativeResources Resources,VulkanDeviceInfo Device,string? Failure,
    PhysicsMutableCaptureObservation[] CaptureObservations);

/// <summary>Actual visible Win32 controls, Vulkan rendering, and completed readback painted with GDI.</summary>
internal sealed unsafe partial class LabWindow : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WindowProcedure(nint window,uint message,nuint wParam,nint lParam);
    private static readonly Dictionary<nint,LabWindow> Views=[];
    private readonly WindowProcedure procedure=Route;
    private readonly string className="EnginePhysicsLab-"+Guid.NewGuid().ToString("N");
    private readonly nint instance=NativeLab.Module(null);
    private readonly LabSession session;private readonly LabView view;private readonly ForwardRenderer? renderer;
    private readonly ForwardPreparedPreview? preview;private readonly string output,build;private readonly ForwardShaderPaths paths;
    private PhysicsMutableCapture? authoringCapture;
    private readonly List<LabUiEvent> events=[];
    private readonly ProductionLabLogging? productionLogging;
    private readonly List<nint> children=[];
    private readonly Stopwatch clock=Stopwatch.StartNew();private double scheduled,nextFrame;
    private nint window,hud,status,help;private byte[] bgra=[],rgba=[];private int frames,paintCalls;
    private bool authoringLayout,productionEditableLayout,productionYawLayout,productionRouteLayout,productionCoupledLayout,productionMaterialLayout,productionJointTypesLayout,layoutReady,runSuspended,captureUncertain;
    private bool registered,disposed,closed,wasVisible;private long handle;private string? failure;
    private string screenshotHash="";private readonly Dictionary<int,nint> controls=[];
    internal const int PauseId=100,StepId=101,ResetId=102,ImpulseId=103,SaveId=104,LoadId=105,ReplayId=106,NextId=107,WalkId=108,FloorId=109,
        SphereId=110,BoxId=111,CapsuleId=112,DeleteId=113,ReuseId=114,StaleId=115,
        BallId=116,HingeId=117,DeleteJointId=118,StaleJointId=119,
        SelectBodyId=120,SelectTerrainId=121,PlaneId=122,FlatId=123,RampId=124,DeleteTerrainId=125,ReuseTerrainId=126,StaleTerrainId=127,
        EditShapeId=128,EditSizeId=129,EditMassId=130,StaleEditId=131;
    internal LabWindow(ForwardShaderPaths paths,LabSession session,string build,string output,ProductionLabLogging? productionLogging=null)
    {
        this.session=session;this.output=output;this.paths=paths;this.build=build;this.productionLogging=productionLogging;
        if(productionLogging is not null)events=productionLogging.Events;
        view=new(build,"physics-lab");
        try
        {
            if(session.VariableAssets)
            {authoringCapture=new(paths,build);var pixels=LabAuthoringCapture.Apply(session,_=>{},view,authoringCapture.PrepareFrame);rgba=pixels.Rgba;bgra=pixels.Bgra;}
            else{renderer=new(paths);var initial=renderer.CaptureDevelopment(view.Initial(session));rgba=initial.ColorRgba;bgra=Bgra(rgba);preview=renderer.PrepareDevelopmentPreview();}
            frames=1;
            NativeLab.Dpi(-4);nint name=Marshal.StringToHGlobalUni(className);
            try{var wc=new NativeLab.WindowClass{Procedure=Marshal.GetFunctionPointerForDelegate(procedure),Instance=instance,Background=6,ClassName=name};if(NativeLab.Register(ref wc)==0)throw new InvalidOperationException("LAB_WINDOW_REGISTER");registered=true;}finally{Marshal.FreeHGlobal(name);}
            window=NativeLab.Create(0,className,"LLM Game Engine | Deterministic Physics Lab",0x00ca0000,80,60,1050,session.VariableAssets?920:730,0,0,instance,0);
            if(window==0)throw new InvalidOperationException("LAB_WINDOW_CREATE");Views.Add(window,this);handle=window.ToInt64();
            Child("STATIC","DETERMINISTIC PHYSICS LAB — C# / Q32.32 / Vulkan",12,10,1008,25,0);
            string[] names=["Pause / Run","Step","Reset","Impulse","Save","Load","Replay","Scenario"];
            for(int i=0;i<names.Length;i++)controls[100+i]=Child("BUTTON",names[i],12+i*110,42,102,32,100+i);
            hud=Child("STATIC","",552,96,460,340,0);status=Child("STATIC","",552,449,460,84,0);
            controls[WalkId]=Child("BUTTON","Entity Walk",552,584,210,32,WalkId);controls[FloorId]=Child("BUTTON","Move Floor",782,584,210,32,FloorId);
            string[] bodyNames=["Sphere","Box","Capsule","Delete","Reuse ID","Stale ID"];
            for(int i=0;i<bodyNames.Length;i++)controls[110+i]=Child("BUTTON",bodyNames[i],552+i*78,584,74,32,110+i);
            string[] jointNames=["Ball Socket","Hinge","Delete Joint","Stale Joint"];
            for(int i=0;i<jointNames.Length;i++)controls[116+i]=Child("BUTTON",jointNames[i],552+i*116,544,110,32,116+i);
            string[] authoringNames=["Select Body","Select Terrain","Plane Wall","Mesh Flat","Mesh Ramp","Delete Terrain","Reuse Terrain","Stale Terrain","Edit Shape","Edit Size","Edit Mass","Stale Edit"];
            for(int i=0;i<authoringNames.Length;i++)controls[120+i]=Child("BUTTON",authoringNames[i],552+(i%4)*116,672+(i/4)*40,110,32,120+i);
            CreateControllerControls();CreateProductionControllerControls();
            help=Child("STATIC","Space: run/pause | N: step | R: reset | I: jump/impulse | W/F: Entity walk/floor\r\nS/L: save/load | P: replay | Tab: scene",12,624,1008,46,0);
            if(NativeLab.ClientRect(window,out var client)==0||client.Right<1024||client.Bottom<682)throw new InvalidOperationException("LAB_CONTROL_LAYOUT_CLIPPED");
            Refresh();NativeLab.Show(window,5);NativeLab.Update(window);NativeLab.Foreground(window);wasVisible=NativeLab.Visible(window)!=0;if(!wasVisible)throw new InvalidOperationException("LAB_WINDOW_NOT_VISIBLE");
        }
        catch{Dispose();throw;}
    }
    private nint Child(string type,string text,int x,int y,int width,int height,int id)
    {var child=NativeLab.Create(0,type,text,0x50010000,x,y,width,height,window,id,instance,0);if(child==0)throw new InvalidOperationException("LAB_CONTROL_CREATE");children.Add(child);return child;}
    private static nint Route(nint h,uint m,nuint w,nint l)=>Views.TryGetValue(h,out var view)?view.Message(h,m,w,l):NativeLab.Default(h,m,w,l);
    private nint Message(nint h,uint m,nuint w,nint l)
    {
        if(m==0x111){int id=(int)(w&0xffff);if(id==182){if((int)(w>>16)==1){int index=(int)NativeLab.Send(controls[182],0x147,0,0);if(index>=0&&index<ProductionControllerJointTypesAuthoring.Kinds.Length)productionJointKind=ProductionControllerJointTypesAuthoring.Kinds[index];Refresh();}return 0;}Action(id);return 0;}
        if(m==0x100){Key((int)w);return 0;}
        if(m==0x0f){var dc=NativeLab.BeginPaint(h,out var p);try{Paint(dc);}finally{NativeLab.EndPaint(h,ref p);}return 0;}
        if(m==0x318){Paint((nint)w);return 0;}
        if(m==0x10){NativeLab.Destroy(h);return 0;}
        if(m==2){Views.Remove(h);closed=true;window=0;return 0;}
        return NativeLab.Default(h,m,w,l);
    }
    private void Key(int key)
    {
        int id=key switch{32=>PauseId,78=>StepId,82=>ResetId,73=>session.ProductionControllerEditing&&session.ProductionControllerOwner.Game.Capabilities.Jump?161:ImpulseId,83=>SaveId,76=>LoadId,80=>ReplayId,87=>WalkId,70=>FloorId,9=>NextId,_=>0};
        if(key==27)NativeLab.Send(window,0x10,0,0);else if(id!=0)Action(id);
    }
    private void Action(int id)
    {
        long before=session.Tick;string action=id switch{PauseId=>"pause/run",StepId=>"step",ResetId=>"reset",ImpulseId=>"impulse",SaveId=>"save",LoadId=>"load",ReplayId=>"replay",NextId=>"scenario",WalkId=>"entity-walk",FloorId=>"entity-floor",SphereId=>"body-spawn-sphere",BoxId=>"body-spawn-box",CapsuleId=>"body-spawn-capsule",DeleteId=>"body-destroy",ReuseId=>"body-reuse",StaleId=>"body-stale-rejected",BallId=>"joint-spawn-ball",HingeId=>"joint-spawn-hinge",DeleteJointId=>"joint-destroy",StaleJointId=>"joint-stale-rejected",SelectBodyId=>"select-body",SelectTerrainId=>"select-terrain",PlaneId=>"terrain-spawn-plane",FlatId=>"terrain-spawn-flat",RampId=>"terrain-spawn-ramp",DeleteTerrainId=>"terrain-destroy",ReuseTerrainId=>"terrain-reuse",StaleTerrainId=>"terrain-stale-rejected",EditShapeId=>"body-edit-shape",EditSizeId=>"body-edit-size",EditMassId=>"body-edit-mass",StaleEditId=>"body-edit-stale-rejected",ProductionRightId=>"controller-walk-right",ProductionLeftId=>"controller-walk-left",ProductionClearId=>"controller-clear",ProductionYawRightId=>"controller-yaw-right",ProductionYawLeftId=>"controller-yaw-left",>=132 and <=140=>"controller-topology",>=161 and <=167=>"controller-locomotion-"+id,168=>"controller-route-shuttle",169=>"controller-route-loop",170=>"controller-route-spin-loop",171=>"controller-select-next",>=172 and <=175=>"controller-floor-angular-"+id,176=>"controller-dynamic-kick-plus",177=>"controller-dynamic-kick-minus",>=178 and <=181=>"controller-material-"+id,183=>"controller-joint-select",184=>"controller-joint-create",185=>"controller-joint-edit",186=>"controller-hull-pair-spawn",>=146 and <=160=>"controller-scene-"+((ProductionSceneAction)id).ToString().ToLowerInvariant(),_=>"unknown"};
        try
        {
            if(captureUncertain&&id!=SaveId)throw new InvalidOperationException("LAB_CAPTURE_UNCERTAIN_RESTART_REQUIRED");
            if(authoringCapture is not null||session.VariableAssets||id==NextId&&session.Scenario is LabScenario.EntitySession or LabScenario.MutableBodies
                ||id==LoadId&&(ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB14"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB15"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB21"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB22"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB23"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB24"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB25"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB26"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB27"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB28"u8)||ReadSave().AsSpan(0,8).SequenceEqual("PHYLAB30"u8)))
            {
                if(id==SaveId)WriteSave();else CaptureAction(s=>ApplyAuthoringAction(s,id));
                if(id is PauseId or StepId or ResetId or LoadId or ReplayId or NextId)scheduled=clock.Elapsed.TotalSeconds;
                runSuspended=captureUncertain;failure=captureUncertain?"LAB_CAPTURE_UNCERTAIN_RESTART_REQUIRED":null;RecordEvent(new(id,action,before,session.Tick,true,null));Refresh();NativeLab.Invalidate(window,0,0);NativeLab.Update(window);return;
            }
            switch(id)
            {
                case PauseId:session.TogglePause();break;
                case StepId:session.Pause(true);session.Step();break;
                case ResetId:session.Reset();break;
                case ImpulseId:session.QueueImpulse();break;
                case SaveId:WriteSave();break;
                case LoadId:session.Load(ReadSave());break;
                case ReplayId:session.Replay();break;
                case NextId:session.Select((LabScenario)((uint)session.Scenario%(uint)Enum.GetValues<LabScenario>().Length+1));break;
                case WalkId:if(session.EntitySession is null)return;session.QueueEntityWalk();break;
                case FloorId:if(session.EntitySession is null)return;session.QueueEntityFloor();break;
                case SphereId:session.QueueMutableSpawn(RigidGeometryKind.Sphere);break;
                case BoxId:session.QueueMutableSpawn(RigidGeometryKind.Box);break;
                case CapsuleId:session.QueueMutableSpawn(RigidGeometryKind.Capsule);break;
                case DeleteId:session.QueueMutableDelete();break;
                case ReuseId:session.QueueMutableSpawn(RigidGeometryKind.Sphere,true);break;
                case StaleId:session.MutableRejectStale();break;
                case BallId:session.QueueMutableJoint(JointKind.BallSocket);break;
                case HingeId:session.QueueMutableJoint(JointKind.Hinge);break;
                case DeleteJointId:session.QueueMutableJointDelete();break;
                case StaleJointId:session.MutableJointRejectStale();break;
                default:return;
            }
            // Every discontinuity establishes a fresh wall-clock origin. Pause never creates simulation debt.
            if(id is PauseId or StepId or ResetId or LoadId or ReplayId or NextId)scheduled=clock.Elapsed.TotalSeconds;
            failure=null;RecordEvent(new(id,action,before,session.Tick,true,null));Draw();
        }
        catch(Exception e){if(authoringCapture is not null||session.AuthoringEditing)runSuspended=true;else if(id!=LoadId)session.Pause(true);scheduled=clock.Elapsed.TotalSeconds;failure=e.Message;RecordEvent(new(id,action,before,session.Tick,false,e.Message));Refresh();}
    }
    private void RecordEvent(LabUiEvent entry)
    {if(productionLogging is not null)productionLogging.Record(entry);else events.Add(entry);}
    private void ApplyAuthoringAction(LabSession target,int id)
    {
        if(target.ProductionControllerEditing){ApplyProductionControllerAction(target,id);return;}
        if(target.ControllerEditing){ApplyControllerAction(target,id);return;}
        switch(id)
        {
            case PauseId:target.TogglePause();break;case StepId:target.Pause(true);target.Step();break;case ResetId:target.Reset();break;
            case LoadId:target.Load(ReadSave());break;case ReplayId:target.Replay();break;
            case NextId:target.Select((LabScenario)((uint)target.Scenario%(uint)Enum.GetValues<LabScenario>().Length+1));break;
            case ImpulseId:target.QueueImpulse();break;case WalkId:target.QueueEntityWalk();break;case FloorId:target.QueueEntityFloor();break;
            case SphereId:target.QueueMutableSpawn(RigidGeometryKind.Sphere);break;case BoxId:target.QueueMutableSpawn(RigidGeometryKind.Box);break;case CapsuleId:target.QueueMutableSpawn(RigidGeometryKind.Capsule);break;
            case DeleteId:target.QueueMutableDelete();break;case ReuseId:target.QueueMutableSpawn(RigidGeometryKind.Sphere,true);break;case StaleId:target.MutableRejectStale();break;
            case BallId:target.QueueMutableJoint(JointKind.BallSocket);break;case HingeId:target.QueueMutableJoint(JointKind.Hinge);break;case DeleteJointId:target.QueueMutableJointDelete();break;case StaleJointId:target.MutableJointRejectStale();break;
            case SelectBodyId:target.SelectAuthoring(false);break;case SelectTerrainId:target.SelectAuthoring(true);break;
            case PlaneId:target.QueueTerrain(MutableTerrainKind.Plane);break;case FlatId:target.QueueTerrain(MutableTerrainKind.Mesh);break;case RampId:target.QueueTerrain(MutableTerrainKind.Mesh,true);break;
            case DeleteTerrainId:target.QueueTerrainDelete();break;case ReuseTerrainId:target.QueueTerrain(MutableTerrainKind.Plane,reuse:true);break;case StaleTerrainId:target.RejectStaleTerrain();break;
            case EditShapeId:target.QueueBodyEdit(0);break;case EditSizeId:target.QueueBodyEdit(1);break;case EditMassId:target.QueueBodyEdit(2);break;case StaleEditId:target.RejectStaleEdit();break;
            default:throw new InvalidDataException("LAB_UI_CONTROL");
        }
    }
    private void CaptureAction(Action<LabSession> action)
    {
        authoringCapture??=new(paths,build);
        try{var pixels=LabAuthoringCapture.Apply(session,action,view,authoringCapture.PrepareFrame);rgba=pixels.Rgba;bgra=pixels.Bgra;frames++;}
        catch(LabCaptureExchangeException error){captureUncertain|=error.Uncertain;throw;}
    }
    private string SavePath=>Path.Combine(output,"session.phylab");
    private void WriteSave(){var bytes=session.Save();string pending=SavePath+".pending";File.WriteAllBytes(pending,bytes);File.Move(pending,SavePath,true);}
    private byte[] ReadSave(){var info=new FileInfo(SavePath);if(info.Length>MutableLabOwner.MaximumAuthoringSaveBytes||info.Length<8)throw new InvalidDataException("LAB_SAVE_SIZE");return File.ReadAllBytes(SavePath);}
    private void Refresh()
    {
        Layout(session.VariableAssets);var world=session.World;
        NativeLab.Text(hud,LabView.Hud(session));
        NativeLab.Enable(controls[WalkId],session.Scenario is LabScenario.EntitySession or LabScenario.MutableController?1:0);NativeLab.Enable(controls[FloorId],session.Scenario is LabScenario.EntitySession or LabScenario.MutableController?1:0);
        bool mutable=session.Scenario==LabScenario.MutableBodies;bool ready=session.PendingCount==0||session.CommandCount==0;
        NativeLab.Show(controls[WalkId],mutable||session.ProductionControllerEditing?0:5);NativeLab.Show(controls[FloorId],mutable||session.ProductionControllerEditing?0:5);NativeLab.Enable(controls[ImpulseId],mutable||session.ProductionControllerEditing?0:1);
        for(int i=110;i<=115;i++)
        {
            bool available=mutable&&ready&&(i<114||session.MutableDeleted is not null);
            if(i==DeleteId)
            {
                var dynamicBodies=world.Bodies.Where(b=>!b.IsStatic).OrderByDescending(b=>b.State.Definition.Id).ToArray();
                uint? selected=session.AuthoringEditing?session.AuthoringSelection is {Kind:1} a?a.Collider:null:dynamicBodies.Length>0?dynamicBodies[0].State.Definition.Id:null;
                available&=selected is {} bodyId&&!world.Joints.Any(j=>j.BodyA==bodyId||j.BodyB==bodyId);
            }
            if(i is SphereId or BoxId or CapsuleId or ReuseId)available&=world.Bodies.Length<64;
            NativeLab.Show(controls[i],mutable?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
        var connected=world.Joints.SelectMany(j=>new[]{j.BodyA,j.BodyB}).ToHashSet();
        bool freeBody=world.Bodies.Any(b=>!b.IsStatic&&!connected.Contains(b.State.Definition.Id));
        for(int i=116;i<=119;i++)
        {
            bool available=mutable&&session.MutableJointEditing&&ready;
            available&=i is BallId or HingeId?freeBody&&world.Joints.Length<RigidDynamicsWorld.MaximumJoints:i==DeleteJointId?session.MutableJointBindings.Length>0:session.MutableDeletedJoint is not null;
            NativeLab.Show(controls[i],mutable&&session.MutableJointEditing?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
        for(int i=120;i<=131;i++)
        {
            bool available=session.AuthoringEditing&&ready;
            if(i==SelectBodyId)available&=world.Bodies.Any(b=>!b.IsStatic);
            if(i==SelectTerrainId)available&=world.Planes.Length+world.Meshes.Length>0;
            if(i==PlaneId)available&=world.Planes.Length<16;
            if(i is FlatId or RampId)available&=world.Meshes.Length<16;
            if(i==DeleteTerrainId)available&=session.AuthoringSelection is {Kind:2 or 3};
            if(i is ReuseTerrainId or StaleTerrainId)available&=session.DeletedTerrain is not null;
            if(i is EditShapeId or EditSizeId or EditMassId)available&=session.AuthoringSelection is {Kind:1};
            if(i==StaleEditId)available&=session.CanRejectStaleEdit;
            NativeLab.Show(controls[i],session.AuthoringEditing?5:0);NativeLab.Enable(controls[i],available?1:0);
        }
        RefreshControllerControls();RefreshProductionControllerControls();
        if(captureUncertain)foreach(var c in controls.Where(c=>c.Key!=SaveId))NativeLab.Enable(c.Value,0);
        NativeLab.Text(controls[ImpulseId],session.ControllerEditing||session.Controller is not null?"Jump":"Impulse");
        string hints=ProductionJointTypes?"Joint Next selects a saved full Joint lifetime. Choose kind, then Apply.\r\nCreate uses remote 102/103 or a dynamic pair within 16 units.\r\nStep applies definition CAS; all axis limits / drives are available through C#.\r\nMaterial controls edit the selected Actor support.":ProductionMaterials?"Material controls edit the selected Actor support (HUD target).\r\nIce / Grip / Bounce: authored values; Inherit World removes override.\r\nStep applies raw CAS; Save / Load / Replay preserve pending.":ProductionCoupled?"Actor Next selects Walk / Jump input; full handles are saved.\r\nFloor Pitch / Roll / Yaw: 0.25 rad/s, 16 Tick. Stop cancels.\r\nDynamic Kick: +/-0.25 impulse at COM of a dynamic support.":ProductionSceneEditing?"Latest free Body / latest non-support Terrain. Step applies FIFO.\r\n"+(session.ProductionControllerOwner.Game.Stabilized?"Stabilization19: static Mesh edits unsupported. ":"")+(!session.ProductionControllerOwner.Game.Capabilities.Joints?"Joint response unsupported in this mode.":"Joint: two non-controller dynamic Bodies.")+(ProductionRoutes?"\r\nSaved routes: 0.0625m / 16 Tick per leg; Spin 0.25 rad/s. Stop before manual edits.":ProductionPlatformYaw?"\r\nFloor Yaw +/-: 0.25 rad/s for 16 Tick; Stop cancels.":""):session.ProductionControllerEditing?"Walk +/-: prescribed horizontal input\r\nYaw +/-: finite geometric carry only\r\nClear: pending input/target | Save/Load/Replay":session.ControllerEditing?"Walk / Jump / Floor: owned pending input\r\nDelete Ground / Step: owned lifetime\r\nCapsule / terrain: owned definitions" :session.Scenario==LabScenario.QueryTriggers
            ?"Cyan: ray / outward normal\r\nGreen: overlap volume\r\nPurple: cast / hit point\r\nYellow wire box: trigger\r\nSave/Load/Replay: full raw State"
            :session.Scenario==LabScenario.KinematicPlatforms
            ?"Yellow: moving floor / joint anchor\r\nOrange/purple: dynamic bodies\r\nRed: contact normals\r\nTargets: fixed integer Tick schedule\r\nSave/Load/Replay: full raw State"
            :session.Scenario==LabScenario.EntitySession
            ?"Orange: Entity capsule\r\nYellow: moving floor / trigger wire\r\nWalk / Jump / Floor: owned pending\r\nSave / Load / Replay: UUID tape"
            :session.AuthoringEditing
            ?"Select current UUID + full handle, then edit.\r\nPlane is infinite; Mesh displays actual Cook.\r\nTerrain reuse allocates a new Entity lifetime.\r\nStep applies pending. Save / Load / Replay."
            :mutable
            ?session.MutableJointEditing
                ?"Body: spawn / delete / reuse Collider ID\r\nJoint: floor to free Body COM; Z hinge axis\r\nStale: verify old lifetime rejection\r\nStep applies pending. Save / Load / Replay"
                :"Sphere / Box / Capsule: queue Body\r\nDelete / Reuse ID: change Body lifetime\r\nStale ID: verify old-handle rejection\r\nStep applies pending. Save / Load / Replay"
            :session.Scenario==LabScenario.CapsuleController
            ?"Orange: capsule controller\r\nYellow: translating floor\r\nGrey: step and wall\r\nImpulse button: queued Jump\r\nSave/Load/Replay: controller and input"
            :"Island colors identify connected dynamic bodies.\r\nDim colors mean sleeping.\r\nRed: contact normals. Yellow: joints.\r\nImpulse: +X/up at a fixed raw offset.\r\nSave includes queued commands; Replay checks full raw State.";
        NativeLab.Text(status,failure is null?hints:(captureUncertain?"Capture uncertain — restart required; Save retained\r\n":"Operation rejected — committed Session retained\r\n")+failure);
    }
    [LibraryImport("user32.dll",EntryPoint="MoveWindow")]private static partial int Move(nint h,int x,int y,int width,int height,int repaint);
    private void Layout(bool authoring)
    {
        if(layoutReady&&authoringLayout==authoring&&productionEditableLayout==ProductionSceneEditing&&productionYawLayout==ProductionPlatformYaw&&productionRouteLayout==ProductionRoutes&&productionCoupledLayout==ProductionCoupled&&productionMaterialLayout==ProductionMaterials&&productionJointTypesLayout==ProductionJointTypes)return;layoutReady=true;authoringLayout=authoring;productionEditableLayout=ProductionSceneEditing;productionYawLayout=ProductionPlatformYaw;productionRouteLayout=ProductionRoutes;productionCoupledLayout=ProductionCoupled;productionMaterialLayout=ProductionMaterials;productionJointTypesLayout=ProductionJointTypes;
        if(NativeLab.WindowRect(window,out var rect)==0||Move(window,rect.Left,rect.Top,1050,ProductionJointTypes?1160:ProductionMaterials?1120:ProductionCoupled?1080:ProductionRoutes?1040:ProductionPlatformYaw?1000:ProductionSceneEditing?960:authoring?920:730,1)==0)throw new InvalidOperationException("LAB_CONTROL_LAYOUT");
        Move(hud,552,96,460,authoring?410:340,1);Move(status,552,authoring?516:449,460,authoring?72:84,1);
        for(int i=110;i<=115;i++)Move(controls[i],552+(i-110)*78,authoring?592:584,74,32,1);
        Move(controls[WalkId],552,authoring?592:584,210,32,1);Move(controls[FloorId],782,authoring?592:584,210,32,1);
        for(int i=116;i<=119;i++)Move(controls[i],552+(i-116)*116,authoring?632:544,110,32,1);
        Move(help,12,ProductionJointTypes?1032:ProductionMaterials?992:ProductionCoupled?952:ProductionRoutes?916:ProductionPlatformYaw?876:ProductionSceneEditing?840:authoring?800:624,1008,46,1);
        LayoutProductionSceneEditing();
        if(NativeLab.ClientRect(window,out var client)==0||client.Right<1024||client.Bottom<(ProductionJointTypes?1086:ProductionMaterials?1046:ProductionCoupled?1006:ProductionRoutes?970:ProductionPlatformYaw?930:ProductionSceneEditing?894:authoring?854:682))throw new InvalidOperationException("LAB_CONTROL_LAYOUT_CLIPPED");
    }
    private void Draw()
    {if(authoringCapture is not null){if(captureUncertain)return;CaptureAction(_=>{});}else{var frame=renderer!.CaptureDevelopmentPreview(preview!,view.Frame(session));rgba=frame.ColorRgba;bgra=Bgra(rgba);frames++;}Refresh();NativeLab.Invalidate(window,0,0);NativeLab.Update(window);}
    private static byte[] Bgra(byte[] data){var result=new byte[data.Length];for(int i=0;i<data.Length;i+=4){result[i]=data[i+2];result[i+1]=data[i+1];result[i+2]=data[i];result[i+3]=data[i+3];}return result;}
    private void Paint(nint dc)
    {if(bgra.Length==0)return;paintCalls++;var info=new NativeLab.BitmapInfo{Size=40,Width=256,Height=-256,Planes=1,Bits=32,ImageBytes=256*256*4};NativeLab.StretchMode(dc,3);fixed(byte* p=bgra)NativeLab.Stretch(dc,12,96,512,512,0,0,256,256,p,ref info,0,0x00cc0020);}
    private void Pump()
    {while(NativeLab.Peek(out var m,0,0,0,1)!=0){if(m.Id==0x100){int key=(int)m.WParam;if(key is 32 or 78 or 82 or 73 or 83 or 76 or 80 or 87 or 70 or 9 or 27){Key(key);continue;}}NativeLab.Translate(ref m);NativeLab.Dispatch(ref m);}}
    internal void Run()
    {
        scheduled=clock.Elapsed.TotalSeconds;nextFrame=scheduled;
        while(!closed)
        {
            Pump();double now=clock.Elapsed.TotalSeconds;
            if(session.Paused||runSuspended||captureUncertain)scheduled=now;
            else if(now-scheduled>=1.0/64)
            {
                try{int catchup=0;while(now-scheduled>=1.0/64&&catchup++<4){if(authoringCapture is not null)CaptureAction(s=>s.Step());else session.Step();scheduled+=1.0/64;}if(now-scheduled>.1)scheduled=now;}
                catch(Exception e){if(authoringCapture is not null)runSuspended=true;else session.Pause(true);failure=e.Message;Refresh();}
            }
            if(now>=nextFrame&&!closed){try{Draw();}catch(Exception e){if(authoringCapture is not null)runSuspended=true;else session.Pause(true);failure=e.Message;Refresh();}nextFrame=now+1.0/30;}
            Thread.Sleep(1);
        }
    }
    internal LabWindowObservation Smoke()
    {
        // Buttons are sent through the actual window procedure and the same Action path as human input.
        Pump();Click(PauseId);Click(PauseId);Click(ImpulseId);Click(SaveId);
        for(int i=0;i<8;i++)Click(StepId);Click(LoadId);
        if(session.Tick!=0||session.PendingCount!=1)throw new InvalidOperationException("LAB_UI_PENDING_RESTORE");
        for(int i=0;i<96;i++)Click(StepId);var before=session.StateBytes;Click(ReplayId);
        if(!before.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidOperationException("LAB_UI_REPLAY");
        Capture("ragdoll-window.png");Click(ResetId);Click(NextId);
        for(int i=0;i<72;i++)Click(StepId);Capture("sleep-window.png");
        Click(NextId);for(int i=0;i<12;i++){Click(StepId);if(i==5)Capture("capsule-ccd-contact-window.png");}Capture("capsule-ccd-window.png");
        Click(NextId);for(int i=0;i<12;i++){Click(StepId);if(i==5)Capture("compound-ccd-contact-window.png");}Capture("compound-ccd-window.png");
        Click(NextId);bool jointImpact=false;for(int i=0;i<16;i++){Click(StepId);jointImpact|=session.LastStep.ContinuousImpactCount>0;if(i==9)Capture("joint-ccd-contact-window.png");}Capture("joint-ccd-window.png");
        if(!jointImpact||session.World.Bodies.Where(b=>!b.IsStatic).Any(b=>b.State.Velocity.XRaw>=0)||session.World.JointDiagnostics.Any(j=>j.AnchorErrorRaw>LabFixtures.S/1024))throw new InvalidOperationException("LAB_UI_JOINT_CCD");
        var jointState=session.StateBytes;Click(ReplayId);if(!jointState.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidOperationException("LAB_UI_JOINT_CCD_REPLAY");
        Click(NextId);for(int i=0;i<96;i++)Click(StepId);Capture("terrain-window.png");
        if(session.Scenario!=LabScenario.Terrain||session.World.Meshes.Length!=1||!session.World.Contacts.Any(c=>c.BodyB==100))throw new InvalidOperationException("LAB_UI_TERRAIN_CONTACT");
        var terrainState=session.StateBytes;Click(SaveId);Click(ImpulseId);Click(StepId);Click(LoadId);
        if(!terrainState.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidOperationException("LAB_UI_TERRAIN_LOAD");
        Click(ReplayId);if(!terrainState.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidOperationException("LAB_UI_TERRAIN_REPLAY");
        Click(NextId);bool meshImpact=false;for(int i=0;i<16;i++){Click(StepId);meshImpact|=session.LastStep.ContinuousImpactCount>0;if(i==9)Capture("mesh-ccd-contact-window.png");}Capture("mesh-ccd-window.png");
        if(session.Scenario!=LabScenario.MeshCcd||!session.World.MeshCcdProfile||!meshImpact||session.World.Bodies.Any(b=>b.State.Velocity.XRaw>=0))throw new InvalidOperationException("LAB_UI_MESH_CCD");
        var meshState=session.StateBytes;Click(SaveId);Click(StepId);Click(LoadId);Click(ReplayId);
        if(!meshState.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidOperationException("LAB_UI_MESH_CCD_REPLAY");
        Click(NextId);bool triggerEnter=false;for(int i=0;i<24;i++){Click(StepId);triggerEnter|=session.LastStep.TriggerEvents.Any(e=>e.Kind==TriggerEventKind.Enter);if(i==11)Capture("query-trigger-window.png");}
        var queryHits=LabQueries.Observe(session.World);
        if(session.Scenario!=LabScenario.QueryTriggers||!triggerEnter||queryHits.Ray.Length!=2||queryHits.Overlap.Length==0||queryHits.Cast.Length==0)throw new InvalidOperationException("LAB_UI_QUERY_TRIGGER");
        var queryState=session.StateBytes;Click(SaveId);Click(StepId);Click(LoadId);Click(ReplayId);
        if(!queryState.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidOperationException("LAB_UI_QUERY_TRIGGER_REPLAY");
        Click(NextId);for(int i=0;i<32;i++)Click(StepId);Capture("kinematic-platform-window.png");
        if(session.Scenario!=LabScenario.KinematicPlatforms||session.World.KinematicBodies.Length!=2||session.World.Bodies.Single(b=>b.State.Definition.Id==100).State.Position.XRaw!=LabFixtures.S/4||session.World.JointDiagnostics.Any(j=>j.AnchorErrorRaw>LabFixtures.S/1024))throw new InvalidOperationException("LAB_UI_KINEMATIC_PLATFORM");
        var kinState=session.StateBytes;Click(SaveId);Click(StepId);Click(LoadId);Click(ReplayId);
        if(!kinState.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidOperationException("LAB_UI_KINEMATIC_REPLAY");
        Click(NextId);bool stepped=false;var carried=PhysicsVector3.Zero;for(int i=0;i<80;i++)
        {Click(StepId);if(session.Controller is {} ctl){if(ctl.State.Stepped&&!stepped)Capture("capsule-controller-step-window.png");stepped|=ctl.State.Stepped;carried+=ctl.State.Carry;}}
        Capture("capsule-controller-window.png");
        var controllerPosition=session.World.Bodies.Single(b=>b.State.Definition.Id==1).State.Position;
        if(session.Scenario!=LabScenario.CapsuleController||session.Controller is null||!stepped||carried!=new PhysicsVector3(LabFixtures.S/4,0,0)
            ||!session.Controller.State.Grounded||session.Controller.State.GroundId!=101||controllerPosition.XRaw<LabFixtures.S
            ||controllerPosition.YRaw<11*LabFixtures.S/16)throw new InvalidOperationException("LAB_UI_CONTROLLER_MOVE");
        var ctlState=session.StateBytes;Click(ImpulseId);Click(SaveId);Click(StepId);Click(LoadId);
        if(!ctlState.AsSpan().SequenceEqual(session.StateBytes)||session.PendingCount!=1)throw new InvalidOperationException("LAB_UI_CONTROLLER_PENDING_LOAD");
        Click(StepId);Click(ReplayId);
        SmokeEntitySession();
        File.WriteAllText(Path.Combine(output,"ui-events.json"),JsonSerializer.Serialize(events.ToArray(),LabJson.Default.LabUiEventArray));
        if(events.Any(e=>!e.Applied)){var first=events.First(e=>!e.Applied);throw new InvalidOperationException($"LAB_UI_ACTION_FAILED: control={first.Control},tick={first.BeforeTick},reason={first.Failure}");}
        File.WriteAllBytes(Path.Combine(output,"gpu-session.phylab"),session.Save());
        PngCapture.Write(Path.Combine(output,"gpu-final.png"),rgba,256,256);
        NativeLab.Send(window,0x10,0,0);Pump();if(!closed)throw new InvalidOperationException("LAB_UI_CLOSE");
        Dispose();return Observation();
    }
    internal LabWindowObservation SmokeMutable()
    {
        if(session.Scenario!=LabScenario.MutableBodies)throw new InvalidOperationException("LAB_UI_MUTABLE_SCENE");
        Pump();ClickMutable(PauseId);ClickMutable(PauseId);ClickMutable(StepId);
        ClickMutable(SphereId);ClickMutable(SaveId);var pending=session.Save();Capture("mutable-pending-window.png");
        ClickMutable(StepId);ClickMutable(LoadId);if(!pending.AsSpan().SequenceEqual(session.Save())||session.PendingCount!=1)throw new InvalidOperationException("LAB_UI_MUTABLE_PENDING_LOAD");
        ClickMutable(StepId);ClickMutable(BoxId);ClickMutable(StepId);ClickMutable(CapsuleId);ClickMutable(StepId);Capture("mutable-shapes-window.png");
        var capsule=session.World.Bodies.Single(b=>!b.IsStatic&&b.Geometry?.ShapeKind==RigidGeometryKind.Capsule);uint collider=capsule.State.Definition.Id;
        var owner=session.MutableSession!;var old=owner.Get(owner.PhysicsBindings.Single(b=>b.ColliderId==collider).EntityId);
        if(!session.LastMutableStep!.TopologyEvents.Any(e=>e.Physics.Kind==TriggerEventKind.Enter&&e.EntityA==old.Id))throw new InvalidOperationException("LAB_UI_MUTABLE_ENTER");
        ClickMutable(DeleteId);ClickMutable(SaveId);var pendingDelete=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
        if(!pendingDelete.AsSpan().SequenceEqual(session.Save())||session.MutablePendingDeletion?.Handle!=old.Handle)throw new InvalidOperationException("LAB_UI_MUTABLE_DELETE_LOAD");
        ClickMutable(StepId);
        if(!session.LastMutableStep!.TopologyEvents.Any(e=>e.Physics.Kind==TriggerEventKind.Exit&&e.EntityA==old.Id&&e.HandleA==old.Handle))throw new InvalidOperationException("LAB_UI_MUTABLE_EXIT");
        Capture("mutable-deleted-window.png");ClickMutable(ReuseId);ClickMutable(StepId);
        var current=session.MutableSession!;var replacement=current.Get(current.PhysicsBindings.Single(b=>b.ColliderId==collider).EntityId);
        if(replacement.Id==old.Id||replacement.Handle==old.Handle)throw new InvalidOperationException("LAB_UI_MUTABLE_REUSE");
        var beforeStale=session.Save();ClickMutable(StaleId);if(!beforeStale.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_MUTABLE_STALE");
        Capture("mutable-reused-window.png");ClickMutable(SaveId);var reused=session.Save();ClickMutable(StepId);ClickMutable(LoadId);ClickMutable(ReplayId);
        if(!reused.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_MUTABLE_REPLAY");
        for(int i=0;i<104;i++)ClickMutable(StepId);
        SmokeMutableJoints();
        Capture("mutable-final-window.png");var final=session.Save();ClickMutable(ReplayId);if(!final.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_MUTABLE_FINAL_REPLAY");
        File.WriteAllText(Path.Combine(output,"ui-events.json"),JsonSerializer.Serialize(events.ToArray(),LabJson.Default.LabUiEventArray));
        if(events.Any(e=>!e.Applied)){var first=events.First(e=>!e.Applied);throw new InvalidOperationException($"LAB_UI_ACTION_FAILED: control={first.Control},tick={first.BeforeTick},reason={first.Failure}");}
        File.WriteAllBytes(Path.Combine(output,"gpu-session.phylab"),session.Save());PngCapture.Write(Path.Combine(output,"gpu-final.png"),rgba,256,256);
        NativeLab.Send(window,0x10,0,0);Pump();if(!closed)throw new InvalidOperationException("LAB_UI_CLOSE");Dispose();return Observation();
    }
    internal LabWindowObservation SmokeAuthoring()
    {
        if(!session.AuthoringEditing)throw new InvalidOperationException("LAB_UI_AUTHORING_SCENE");
        Pump();ClickMutable(PauseId);ClickMutable(PauseId);ClickMutable(StepId);
        var initialSelection=session.AuthoringSelection;
        ClickMutable(EditShapeId);ClickMutable(SaveId);var editPending=session.Save();Capture("authoring-edit-pending-window.png");
        ClickMutable(StepId);ClickMutable(LoadId);
        if(!editPending.AsSpan().SequenceEqual(session.Save())||session.PendingBodyEdit is null||session.AuthoringSelection!=initialSelection)throw new InvalidOperationException("LAB_UI_AUTHORING_EDIT_PENDING");
        ClickMutable(StepId);ClickMutable(EditSizeId);ClickMutable(StepId);ClickMutable(EditMassId);ClickMutable(StepId);
        var definition=session.MutableGame.BodyDefinition(initialSelection!.Value.Entity);
        if(definition.Kind!=RigidGeometryKind.Box||definition.Dimensions!=new PhysicsVector3(LabFixtures.S/4,LabFixtures.S/4,LabFixtures.S/4)||definition.MassRaw!=2*LabFixtures.S||session.AuthoringSelection!=initialSelection)throw new InvalidOperationException("LAB_UI_AUTHORING_DEFINITION");
        var held=session.Save();ClickMutable(StaleEditId);if(!held.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_AUTHORING_EDIT_STALE");
        Capture("authoring-body-edited-window.png");
        int capsuleGeneration=authoringCapture!.Generation;
        ClickMutable(EditShapeId);ClickMutable(StepId);ClickMutable(EditSizeId);ClickMutable(StepId);
        var capsule=session.MutableGame.BodyDefinition(initialSelection.Value.Entity);
        if(capsule.Kind!=RigidGeometryKind.Capsule||capsule.Dimensions!=new PhysicsVector3(LabFixtures.S/4,LabFixtures.S/4,0)
            ||authoringCapture.Generation<=capsuleGeneration)throw new InvalidOperationException("LAB_UI_AUTHORING_CAPSULE_ASSET");
        Capture("authoring-capsule-window.png");
        ClickMutable(PlaneId);ClickMutable(StepId);ClickMutable(FlatId);ClickMutable(StepId);ClickMutable(RampId);ClickMutable(StepId);
        if(session.World.Planes.Length!=1||session.World.Meshes.Length!=2)throw new InvalidOperationException("LAB_UI_AUTHORING_TERRAIN");
        ClickMutable(SelectTerrainId);var old=session.AuthoringSelection!.Value;Capture("authoring-terrain-window.png");
        ClickMutable(DeleteTerrainId);ClickMutable(SaveId);var terrainPending=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
        if(!terrainPending.AsSpan().SequenceEqual(session.Save())||session.PendingTerrainDeletion?.Handle!=old.Handle||session.AuthoringSelection!=old)throw new InvalidOperationException("LAB_UI_AUTHORING_TERRAIN_PENDING");
        ClickMutable(StepId);ClickMutable(ReuseTerrainId);ClickMutable(StepId);ClickMutable(SelectTerrainId);
        var replacement=session.AuthoringSelection!.Value;
        if(replacement.Collider!=old.Collider||replacement.Entity==old.Entity||replacement.Handle==old.Handle||session.DeletedTerrain?.Handle!=old.Handle)throw new InvalidOperationException("LAB_UI_AUTHORING_TERRAIN_REUSE");
        held=session.Save();ClickMutable(StaleTerrainId);if(!held.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_AUTHORING_TERRAIN_STALE");
        ClickMutable(SphereId);ClickMutable(StepId);ClickMutable(BallId);ClickMutable(StepId);
        if(session.World.Joints.Length!=1||session.MutableJointBindings[0].Definition.Kind!=JointKind.BallSocket)throw new InvalidOperationException("LAB_UI_AUTHORING_JOINT");
        ClickMutable(SelectBodyId);ClickMutable(DeleteId);ClickMutable(StepId);ClickMutable(ReuseId);ClickMutable(StepId);
        held=session.Save();ClickMutable(StaleId);ClickMutable(StaleEditId);if(!held.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_AUTHORING_BODY_LIFETIME");
        ClickMutable(SelectBodyId);ClickMutable(SaveId);var resumed=session.Save();ClickMutable(StepId);ClickMutable(LoadId);ClickMutable(ReplayId);
        if(!resumed.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_AUTHORING_REPLAY");
        for(int i=0;i<128;i++)ClickMutable(StepId);
        Capture("authoring-final-window.png");held=session.Save();ClickMutable(ReplayId);if(!held.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_AUTHORING_FINAL_REPLAY");
        File.WriteAllText(Path.Combine(output,"ui-events.json"),JsonSerializer.Serialize(events.ToArray(),LabJson.Default.LabUiEventArray));
        if(events.Any(e=>!e.Applied)||captureUncertain)throw new InvalidOperationException("LAB_UI_AUTHORING_ACTION_FAILED");
        File.WriteAllBytes(Path.Combine(output,"gpu-session.phylab"),session.Save());PngCapture.Write(Path.Combine(output,"gpu-final.png"),rgba,256,256);
        NativeLab.Send(window,0x10,0,0);Pump();if(!closed)throw new InvalidOperationException("LAB_UI_CLOSE");Dispose();return Observation();
    }
    private void SmokeMutableJoints()
    {
        uint sequence=session.MutableSequence;
        ClickMutable(BallId);ClickMutable(SaveId);var pending=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
        if(!pending.AsSpan().SequenceEqual(session.Save())||session.PendingCount!=1||session.World.Joints.Length!=0)throw new InvalidOperationException("LAB_UI_MUTABLE_JOINT_PENDING");
        ClickMutable(StepId);ClickMutable(HingeId);ClickMutable(StepId);Capture("mutable-joints-window.png");
        if(session.World.Joints.Length!=2||!session.World.JointCcdProfile||session.MutableSequence!=sequence||session.World.JointDiagnostics.Any(j=>j.AnchorErrorRaw>LabFixtures.S/1024))throw new InvalidOperationException("LAB_UI_MUTABLE_JOINT_CREATE");
        var oldBinding=session.MutableJointBindings.OrderByDescending(j=>j.Handle.Id).First();var old=oldBinding.Handle;
        ClickMutable(DeleteJointId);ClickMutable(SaveId);var deletion=session.Save();ClickMutable(StepId);ClickMutable(LoadId);
        if(!deletion.AsSpan().SequenceEqual(session.Save())||session.MutablePendingJointDeletion!=old)throw new InvalidOperationException("LAB_UI_MUTABLE_JOINT_DELETE_LOAD");
        ClickMutable(StepId);ClickMutable(HingeId);ClickMutable(StepId);
        var replacement=session.MutableJointBindings.Single(j=>j.Handle.Id==old.Id);
        if(replacement.Handle.Generation<=old.Generation||session.MutableDeletedJoint!=old||session.MutablePendingJointDeletion is not null
            ||replacement.Definition.Kind!=JointKind.Hinge||replacement.EntityA!=oldBinding.EntityA||replacement.HandleA!=oldBinding.HandleA
            ||replacement.EntityB!=oldBinding.EntityB||replacement.HandleB!=oldBinding.HandleB||session.MutableSequence!=sequence)
            throw new InvalidOperationException("LAB_UI_MUTABLE_JOINT_REUSE");
        var before=session.Save();ClickMutable(StaleJointId);ClickMutable(ReplayId);
        if(!before.AsSpan().SequenceEqual(session.Save())||session.MutableSequence!=sequence)throw new InvalidOperationException("LAB_UI_MUTABLE_JOINT_STALE");
        for(int i=0;i<128;i++)ClickMutable(StepId);
        Capture("mutable-joints-reused-window.png");
    }
    private void SmokeEntitySession()
    {
        Click(NextId);if(session.Scenario!=LabScenario.EntitySession||session.EntitySession is null)throw new InvalidOperationException("LAB_UI_ENTITY_SCENE");
        Click(WalkId);Click(FloorId);Click(SaveId);var pending=session.Save();var owner=session.EntitySession!;
        if(owner.PendingInput?.EntityId!=LabFixtures.Entity(1)||owner.PendingKinematicTargets.Single().EntityId!=LabFixtures.Entity(100))throw new InvalidOperationException("LAB_UI_ENTITY_PENDING");
        Capture("entity-pending-window.png");Click(StepId);Click(LoadId);
        if(!pending.AsSpan().SequenceEqual(session.Save()))throw new InvalidOperationException("LAB_UI_ENTITY_PENDING_LOAD");
        bool enter=false,exit=false,stepped=false,capturedTrigger=false;var carry=PhysicsVector3.Zero;
        for(int i=0;i<80;i++)
        {
            Click(StepId);var result=session.LastEntityStep??throw new InvalidOperationException("LAB_UI_ENTITY_RESULT");
            var actorEvents=result.TriggerEvents.Where(e=>e.ColliderA==1&&e.ColliderB==150);
            enter|=actorEvents.Any(e=>e.Kind==TriggerEventKind.Enter);exit|=actorEvents.Any(e=>e.Kind==TriggerEventKind.Exit);
            if(!capturedTrigger&&result.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150)){Capture("entity-trigger-window.png");capturedTrigger=true;}
            stepped|=result.Controller.State.Stepped;carry+=result.Controller.State.Carry;
        }
        var entity=session.EntitySession!;var pose=entity.GetPose(LabFixtures.Entity(1));
        if(!enter||!exit||!stepped||carry!=new PhysicsVector3(LabFixtures.S/4,0,0)||entity.GroundEntity!=LabFixtures.Entity(101)
            ||pose.Position.XRaw<LabFixtures.S||pose.Position.YRaw<11*LabFixtures.S/16)throw new InvalidOperationException("LAB_UI_ENTITY_MOVE");
        Capture("entity-session-window.png");Click(ImpulseId);Click(FloorId);Click(SaveId);var jump=session.Save();
        if(session.EntitySession!.PendingInput?.Input.Jump!=true||session.EntitySession.PendingKinematicTargets.Length!=1)throw new InvalidOperationException("LAB_UI_ENTITY_JUMP");
        Click(StepId);Click(LoadId);if(!jump.AsSpan().SequenceEqual(session.Save())||session.EntitySession!.GetPose(LabFixtures.Entity(1))!=pose)throw new InvalidOperationException("LAB_UI_ENTITY_JUMP_LOAD");
        Click(StepId);var after=session.StateBytes;Click(ReplayId);if(!after.AsSpan().SequenceEqual(session.StateBytes))throw new InvalidOperationException("LAB_UI_ENTITY_REPLAY");
    }
    private void Click(int id){NativeLab.Send(window,0x111,(nuint)id,controls[id]);Pump();}
    private void ClickMutable(int id)
    {
        int first=events.Count;Click(id);
        var failed=events.Skip(first).FirstOrDefault(e=>!e.Applied);
        if(failed is null&&events.Count==first+1&&events[first].Control==id)return;
        // Human input remains recoverable through Action. A verification script
        // stops at its first rejected action instead of reporting a later symptom.
        File.WriteAllText(Path.Combine(output,"ui-events.json"),JsonSerializer.Serialize(events.ToArray(),LabJson.Default.LabUiEventArray));
        File.WriteAllBytes(Path.Combine(output,"gpu-failed-session.phylab"),session.Save());
        throw new InvalidOperationException(failed is null?"LAB_UI_ACTION_EVENT_COUNT":$"LAB_UI_ACTION_FAILED: control={failed.Control},tick={failed.BeforeTick},reason={failed.Failure}");
    }
    private void Capture(string name)
    {
        if(NativeLab.WindowRect(window,out var rect)==0)throw new InvalidOperationException("LAB_CAPTURE_RECT");
        int width=checked(rect.Right-rect.Left),height=checked(rect.Bottom-rect.Top);
        if(width is <1 or >2048||height is <1 or >2048)throw new InvalidOperationException("LAB_CAPTURE_BOUNDS");
        var info=new NativeLab.BitmapInfo{Size=40,Width=width,Height=-height,Planes=1,Bits=32,ImageBytes=checked((uint)(width*height*4))};
        nint dc=NativeLab.CreateDc(0),bitmap=0,old=0;
        try
        {
            if(dc==0)throw new InvalidOperationException("LAB_CAPTURE_DC");bitmap=NativeLab.CreateBitmap(dc,ref info,0,out nint bits,0,0);if(bitmap==0||bits==0)throw new InvalidOperationException("LAB_CAPTURE_BITMAP");old=NativeLab.SelectObject(dc,bitmap);
            NativeLab.Send(window,0x317,(nuint)dc,0x1e);NativeLab.Flush();var pixels=new byte[width*height*4];Marshal.Copy(bits,pixels,0,pixels.Length);
            for(int i=0;i<pixels.Length;i+=4){(pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);pixels[i+3]=255;}
            PngCapture.Write(Path.Combine(output,name),pixels,width,height);screenshotHash=Convert.ToHexStringLower(SHA256.HashData(pixels));
        }
        finally{if(old!=0)NativeLab.SelectObject(dc,old);if(bitmap!=0)NativeLab.DeleteObject(bitmap);if(dc!=0)NativeLab.DeleteDc(dc);}
    }
    private ForwardNativeResources Resources()
    {
        var all=new[]{renderer?.Resources(),authoringCapture?.Resources()}.OfType<ForwardNativeResources>().ToArray();
        return new(all.Sum(r=>r.Created),all.Sum(r=>r.Destroyed),all.Sum(r=>r.Live),all.Sum(r=>r.AllocationBytes),all.Sum(r=>r.PeakAllocationBytes),all.Sum(r=>r.SubmittedSerial),all.Sum(r=>r.CompletedSerial),all.Any(r=>r.Poisoned)||captureUncertain,captureUncertain?"LAB_CAPTURE_UNCERTAIN":all.FirstOrDefault(r=>r.Poisoned)?.PoisonReason);
    }
    internal LabWindowObservation Observation()=>new(Environment.ProcessId,handle,wasVisible,frames,paintCalls,screenshotHash,Convert.ToHexStringLower(SHA256.HashData(rgba)),events.ToArray(),Resources(),authoringCapture?.DeviceInfo??renderer!.DeviceInfo,failure,authoringCapture?.Observations??[]);
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        try{if(window!=0)NativeLab.Destroy(window);}finally{try{try{authoringCapture?.Dispose();}finally{renderer?.Dispose();}if(Resources().Live!=0||Resources().AllocationBytes!=0)throw new InvalidOperationException("LAB_GPU_LIVE_AFTER_DISPOSE");}finally{if(registered){NativeLab.Unregister(className,instance);registered=false;}GC.KeepAlive(procedure);}}
    }
}
