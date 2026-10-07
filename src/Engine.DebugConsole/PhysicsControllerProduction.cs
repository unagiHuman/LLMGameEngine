using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow
{
    private bool ProductionController=>controller.Client.Reply.Profile is "physics-controller-dynamic16-v1" or "physics-controller-joint18-v1" or "physics-controller-yaw17-v1" or "physics-controller-locomotion23-v1" or "physics-controller-integrated24-v1" or "physics-controller-route25-v1" or "physics-controller-coupled26-v1" or "physics-controller-material27-v1" or "physics-controller-joint28-v1";
    private bool ProductionYaw=>controller.Client.Reply.Profile=="physics-controller-yaw17-v1";
    private bool ProductionPlatforms=>ProductionCapability("translationPlatforms");
    private bool ProductionRoutes=>ProductionController&&PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply).TryGetProperty("platformRoutesEnabled",out var enabled)&&enabled.GetBoolean();
    private bool ProductionSceneEditing=>ProductionCapability("sceneEditing");
    private bool ProductionCapability(string name)
    {
        if(!ProductionController)return false;
        var state=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply);
        if(state.TryGetProperty("capabilities",out var capabilities))return capabilities.TryGetProperty(name,out var enabled)&&enabled.GetBoolean();
        // Existing SDK20/21/22 declarations predate explicit capability Inspect.
        return name switch{"sceneEditing"=>state.TryGetProperty("sceneEditing",out var editable)&&editable.GetBoolean(),"walk"=>!ProductionYaw,"joints"=>controller.Client.Reply.Profile=="physics-controller-joint18-v1",_=>false};
    }
    private nint productionStatus;
    private void CreateProductionControllerControls()
    {
        productionStatus=Control("STATIC","",0x50000000,10,ProductionJointTypes?1300:ProductionMaterials?1190:ProductionRoutes||ProductionCoupled?1070:ProductionPlatforms?1010:ProductionSceneEditing?958:745,1120,95,0);
        foreach(int id in new[]{12,13,14,15,16,17})NativeWindow.Enable(buttons[id],id==14&&ProductionSceneEditing?1:0);
        NativeWindow.Text(buttons[3],ProductionCapability("jump")?"Jump":ProductionSceneEditing?"Spawn Sphere":"Jump");NativeWindow.Text(buttons[4],ProductionSceneEditing?ProductionPlatforms&&!ProductionCapability("dynamicPush")?"Static Box":"Spawn Box":"Clear Pending");
        NativeWindow.Enable(buttons[3],ProductionCapability("jump")||ProductionSceneEditing?1:0);
        NativeWindow.Text(buttons[19],ProductionYaw?"Yaw +90°":"Move right");
        NativeWindow.Text(buttons[20],ProductionYaw?"Yaw -90°":"Move left");
        NativeWindow.Text(buttons[21],"Clear Pending");
        if(ProductionPlatforms)
        {
            Control("STATIC",ProductionCapability("yawPlatforms")?"Selected kinematic platform · UUID/full handle · translation 1/64 m / 8 ticks · yaw ±1/4 rad/s / 16 ticks":"Selected kinematic platform · current UUID and full handle · 1/64 m translation over 8 ticks",0x50000000,10,958,1110,22,0);
            Button(35,"Floor +X",10,982,120);Button(36,"Floor -X",135,982,120);Button(37,"Floor Up",260,982,120);Button(38,"Floor Stop",385,982,120);
            if(ProductionCapability("yawPlatforms")){Button(39,"Floor Yaw +",510,982,120);Button(40,"Floor Yaw -",635,982,120);}
            if(ProductionRoutes)
            {
                Control("STATIC","Saved routes · absolute target positions · 16 ticks per leg · Stop cancels the route",0x50000000,10,1018,1110,22,0);
                Button(41,"Floor PingPong",10,1042,145);Button(42,"Floor Loop",160,1042,130);Button(43,"Floor Yaw Loop",295,1042,145);
            }
            if(ProductionCoupled)CreateCoupledControls();
            if(ProductionMaterials)CreateMaterialControls();
            if(ProductionJointTypes)CreateJointTypesControls();
            var state=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply);uint ground=state.GetProperty("groundId").GetUInt32();
            var owner=controller.Client.Reply.Entities.SingleOrDefault(e=>e.Fields.Any(f=>f.Name=="physics-binding.colliderId"&&f.Value==Raw(ground)));
            if(owner is not null)entitySelection=new(owner.Id,owner.Index,owner.Generation);
        }
    }
    private void ProductionControllerAction(int id)
    {
        if(ProductionCoupled&&id is >=44 and <=48){CoupledPlatformAction(id);return;}
        if(ProductionPlatforms&&id is >=35 and <=43){ProductionPlatformAction(id);return;}
        if(ProductionSceneEditing&&(id==4||id==3&&!ProductionCapability("jump"))){SpawnBody(id==3?"Sphere":"Box");return;}
        if(id is 4 or 21){controller.Client.Send(ProductionYaw?"clear-target":"clear-input");if(ProductionPlatforms)controller.Client.Send("clear-target");if(ProductionSceneEditing)controller.Client.Send("clear-commands");if(ProductionCoupled)controller.Client.Send("clear-impulses");return;}
        if(ProductionCoupled&&id is 3 or 19 or 20){CoupledControllerInput(id);return;}
        if(id is 19 or 20){controller.Client.Send(ProductionYaw?(id==19?"yaw-right":"yaw-left"):(id==19?"right":"left"));return;}
        if(id==3&&ProductionCapability("jump"))
        {
            var state=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply);var pending=state.GetProperty("pendingInput");
            string RawValue(string name)=>pending.ValueKind==JsonValueKind.Null?"0":Raw(pending.GetProperty(name).GetInt64());
            controller.Client.Send("input",[RawValue("translationXRaw"),RawValue("translationYRaw"),RawValue("translationZRaw"),"true"]);
        }
    }
    private void RefreshProductionController()
    {
        var state=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply);
        string retention=state.TryGetProperty("history",out var history)?$" · History {history.GetString()} · replay Tick {state.GetProperty("historyStartTick").GetInt64()}..{state.GetProperty("tick").GetInt64()}":"";
        NativeWindow.Text(productionStatus,$"{state.GetProperty("profile").GetString()} · Stabilized {state.GetProperty("stabilized").GetBoolean()} · Log {controller.LogLevel.ToString().ToLowerInvariant()} · {(ProductionSceneEditing?"ECS UUID / full handle":"fixed presentation UUIDs")} · Tick {state.GetProperty("tick").GetInt64()}{retention}\r\n{state.GetProperty("controllerContract").GetString()}\r\n"+(ProductionCoupled?CoupledControllerSummary():$"Pending {state.GetProperty(ProductionYaw?"pendingTarget":"pendingInput").GetRawText()} · Ground {state.GetProperty("groundId").GetUInt32()} · Joints {state.GetProperty("joints").GetArrayLength()}"));
        if(ProductionPlatforms)RefreshProductionPlatforms();
        if(ProductionMaterials)RefreshMaterialControls();
        if(ProductionJointTypes)RefreshJointTypesControls();
    }
    private DevelopmentEntity ProductionPlatformOwner()
    {
        if(!ProductionCapability("translationPlatforms"))throw new DevelopmentException("CONSOLE_PLATFORM_CAPABILITY");
        var owner=Selected();var body=BodyView(owner);
        if(body.GetProperty("pinned").GetBoolean()||!body.GetProperty("kinematic").GetBoolean())throw new DevelopmentException("CONSOLE_PLATFORM_SELECTION");
        return owner;
    }
    private void RefreshProductionPlatforms()
    {
        if(!ProductionPlatforms)return;bool enabled=true;
        try{_=ProductionPlatformOwner();}catch(Exception e)when(e is DevelopmentException or JsonException or KeyNotFoundException or InvalidOperationException){enabled=false;}
        foreach(int id in new[]{35,36,37,38})NativeWindow.Enable(buttons[id],enabled?1:0);
        foreach(int id in new[]{39,40})if(buttons.TryGetValue(id,out var button))NativeWindow.Enable(button,enabled&&ProductionCapability("yawPlatforms")?1:0);
        foreach(int id in new[]{41,42,43})if(buttons.TryGetValue(id,out var button))NativeWindow.Enable(button,enabled&&ProductionRoutes?1:0);
        if(ProductionCoupled)RefreshCoupledControls();
    }
    private void ProductionPlatformAction(int id)
    {
        var owner=ProductionPlatformOwner();string[] handle=[owner.Id,Raw(owner.Index),Raw(owner.Generation)];
        if(id==38){controller.Client.Send("platform-stop",handle);return;}
        if(id is 39 or 40)
        {
            if(!ProductionCapability("yawPlatforms"))throw new DevelopmentException("CONSOLE_PLATFORM_YAW_CAPABILITY");
            const long rate=4294967296L/4;if(ProductionCoupled)controller.Client.Send("platform-angular",[..handle,"0",Raw(id==39?rate:-rate),"0","16"]);else controller.Client.Send("platform-yaw",[..handle,Raw(id==39?rate:-rate),"16"]);return;
        }
        var field=owner.Fields.Single(f=>f.Name=="Controller.pose"&&f.Kind=="Json"&&!f.Writable);
        using var pose=JsonDocument.Parse(field.Value);var p=pose.RootElement;const long delta=4294967296L/64;
        long x=p.GetProperty("positionXRaw").GetInt64(),y=p.GetProperty("positionYRaw").GetInt64(),z=p.GetProperty("positionZRaw").GetInt64();
        if(id is >=41 and <=43)
        {
            if(!ProductionRoutes)throw new DevelopmentException("CONSOLE_PLATFORM_ROUTE_CAPABILITY");
            const long routeDelta=4294967296L/16;
            string Leg(long px,long py,long pz,long yaw=0)=>string.Join(',',Raw(px),Raw(py),Raw(pz),"16",Raw(yaw));
            string mode=id==41?"pingpong":"loop";
            string legs=id switch
            {
                41=>Leg(checked(x+routeDelta),y,z),
                42=>string.Join(';',Leg(checked(x+routeDelta),y,z),Leg(checked(x+routeDelta),y,checked(z+routeDelta)),Leg(x,y,checked(z+routeDelta)),Leg(x,y,z)),
                43=>Leg(x,y,z,4294967296L/4),
                _=>throw new DevelopmentException("CONSOLE_PLATFORM_ACTION")
            };
            controller.Client.Send("platform-route",[..handle,mode,legs]);return;
        }
        if(id==35)x=checked(x+delta);else if(id==36)x=checked(x-delta);else if(id==37)y=checked(y+delta);else throw new DevelopmentException("CONSOLE_PLATFORM_ACTION");
        controller.Client.Send("platform-motion",[..handle,Raw(x),Raw(y),Raw(z),"8"]);
    }
    internal string ProductionControllerText=>ReadText(productionStatus);
    internal bool ProductionJumpEnabled=>NativeWindow.IsEnabled(buttons[3])!=0;
    internal bool ProductionFloorControlsEnabled=>buttons.TryGetValue(35,out nint button)&&NativeWindow.IsEnabled(button)!=0;
    internal bool ProductionYawControlsEnabled=>buttons.TryGetValue(39,out nint button)&&NativeWindow.IsEnabled(button)!=0;
    internal bool ProductionRouteControlsEnabled=>buttons.TryGetValue(41,out nint button)&&NativeWindow.IsEnabled(button)!=0;
}

internal static partial class PhysicsDevelopmentProgram
{
    internal static JsonElement ProductionState(DevelopmentReply reply)
    {
        var field=reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name=="Controller.state");
        if(field.Writable||field.Kind!="Json")throw new DevelopmentException("CONSOLE_CONTROLLER_INSPECT");
        DevelopmentFormat.StrictJson(DevelopmentFormat.Utf8.GetBytes(field.Value),DevelopmentWire.MaximumMetadataBytes);
        using var json=JsonDocument.Parse(field.Value);return json.RootElement.Clone();
    }
    private static void ProductionControllerSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,bool stabilized,Action<string,bool> check)
    {
        if(c.Client.Reply.Profile=="physics-controller-joint28-v1"){JointTypesProductionSmoke(c,w,output,check);return;}
        if(c.Client.Reply.Profile=="physics-controller-material27-v1"){MaterialProductionSmoke(c,w,output,check);return;}
        if(c.Client.Reply.Profile=="physics-controller-coupled26-v1"){CoupledProductionSmoke(c,w,output,check);return;}
        if(c.Client.Reply.Profile=="physics-controller-route25-v1"){RouteProductionSmoke(c,w,output,check);return;}
        if(c.Client.Reply.Profile is "physics-controller-locomotion23-v1" or "physics-controller-integrated24-v1"){LocomotionProductionSmoke(c,w,output,check);return;}
        if(ProductionState(c.Client.Reply).TryGetProperty("sceneEditing",out var editable)&&editable.GetBoolean()){EditableProductionSmoke(c,w,output,stabilized,check);return;}
        bool yaw=c.Client.Reply.Profile=="physics-controller-yaw17-v1";string profile=c.Client.Reply.Profile;
        check("selected-profile-mode-inspect",ProductionState(c.Client.Reply).GetProperty("stabilized").GetBoolean()==stabilized&&w.ProductionControllerText.Contains("fixed presentation UUIDs",StringComparison.Ordinal));
        check("pose-and-state-read-only",c.Client.Reply.Entities.SelectMany(e=>e.Fields).All(f=>!f.Writable));
        w.Click(19);w.Click(5);var pending=c.Client.Current.State.ToArray();
        check("pending-input-saved",ProductionState(c.Client.Reply).GetProperty(yaw?"pendingTarget":"pendingInput").ValueKind==JsonValueKind.Object);
        w.Click(1);check("one-authoritative-tick",c.Client.Reply.Tick==1);
        w.Click(6);check("load-pending-exact",pending.AsSpan().SequenceEqual(c.Client.Current.State));
        w.Click(1);var stepped=c.Client.Current.State.ToArray();w.Click(7);check("complete-replay-exact",stepped.AsSpan().SequenceEqual(c.Client.Current.State));
        w.Click(21);check("clear-pending",ProductionState(c.Client.Reply).GetProperty(yaw?"pendingTarget":"pendingInput").ValueKind==JsonValueKind.Null);
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
        check("reload-source-actually-changed",changed!=source);
        c.Client.Send("pause");var beforeGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);var beforeImage=c.Client.Current.Image.ToArray();int pid=c.Client.Process.Id;long score=ProductionState(c.Client.Reply).GetProperty("score").GetInt64();
        w.SetSource(changed);w.Click(c.Client.Reply.MethodSupported?11:18);
        check("reload-profile-mode-game-image",c.Client.Reply.Profile==profile&&ProductionState(c.Client.Reply).GetProperty("stabilized").GetBoolean()==stabilized&&beforeGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&beforeImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        check("reload-process-boundary",c.Client.Reply.MethodSupported?c.Client.Process.Id==pid:c.Client.Process.Id!=pid);
        w.Click(1);check("accepted-new-logic-executes",ProductionState(c.Client.Reply).GetProperty("score").GetInt64()==score+2);w.Click(7);check("new-code-branch-replay",ProductionState(c.Client.Reply).GetProperty("score").GetInt64()==score+2);
        byte[] accepted=c.Client.Current.State.ToArray(),image=c.Client.Current.Image.ToArray(),corrupt=accepted.ToArray();corrupt[^1]^=1;
        check("failed-load-keeps-state-image",c.Client.Send("restore",state:corrupt).Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        check("failed-method-keeps-state-image",c.Client.Send("method",source:"invalid C#").Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        int oldPid=c.Client.Process.Id;w.Click(9);var restart=File.ReadAllBytes(Directory.GetFiles(output,"candidate-*.devhost").OrderBy(File.GetLastWriteTimeUtc).Last());check("exact-new-pid-restart",c.Client.Process.Id!=oldPid&&restart.AsSpan().SequenceEqual(c.Client.Current.State)&&PhysicsDevelopmentController.GameBytes(accepted).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(8);check("reset-preserves-selection",c.Client.Reply.Tick==0&&c.Client.Reply.Profile==profile&&ProductionState(c.Client.Reply).GetProperty("stabilized").GetBoolean()==stabilized);
        w.Click(5);
    }
}
