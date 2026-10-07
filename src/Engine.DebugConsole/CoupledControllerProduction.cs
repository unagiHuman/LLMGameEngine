using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow
{
    private bool ProductionCoupled=>ProductionController&&PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply).TryGetProperty("coupledControllersEnabled",out var enabled)&&enabled.GetBoolean();
    private JsonElement SelectedControllerState()
    {
        var owner=Selected();var actors=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply).GetProperty("controllers");
        var actor=actors.EnumerateArray().SingleOrDefault(a=>SameOwner(a,owner));
        if(actor.ValueKind==JsonValueKind.Undefined)throw new DevelopmentException("CONSOLE_CONTROLLER_SELECTION");return actor;
    }
    private void CoupledControllerInput(int id)
    {
        var actor=SelectedControllerState();var owner=Selected();var pending=actor.GetProperty("pendingInput");
        string Value(string name)=>pending.ValueKind==JsonValueKind.Null?"0":Raw(pending.GetProperty(name).GetInt64());
        string x=id==19?Raw(4294967296L/256):id==20?Raw(-4294967296L/256):Value("translationXRaw");
        controller.Client.Send("controller-input",[owner.Id,Raw(owner.Index),Raw(owner.Generation),x,id==3?Value("translationYRaw"):"0",id==3?Value("translationZRaw"):"0",id==3?"true":"false"]);
    }
    private void CreateCoupledControls()
    {
        Control("STATIC","Selected Actor: Move / Jump · selected kinematic Box: 3D angular rate · selected Dynamic Body: impulse",0x50000000,10,1018,1110,22,0);
        Button(44,"Floor Pitch",10,1042,130);Button(45,"Floor Roll",145,1042,130);Button(46,"Floor XYZ",280,1042,130);Button(47,"Impulse +X",415,1042,130);Button(48,"Impulse Up",550,1042,130);
    }
    private void CoupledBodyImpulseOwner()
    {
        var body=BodyView(Selected());if(body.GetProperty("pinned").GetBoolean()||body.GetProperty("static").GetBoolean()||body.GetProperty("kinematic").GetBoolean())throw new DevelopmentException("CONSOLE_IMPULSE_SELECTION");
    }
    private void RefreshCoupledControls()
    {
        bool actor=false,angular=false,impulse=false;
        try{_=SelectedControllerState();actor=true;}catch(Exception e)when(e is DevelopmentException or JsonException or KeyNotFoundException or InvalidOperationException){}
        try{var body=BodyView(ProductionPlatformOwner());angular=body.GetProperty("kind").GetString()=="Box";}catch(Exception e)when(e is DevelopmentException or JsonException or KeyNotFoundException or InvalidOperationException){}
        try{CoupledBodyImpulseOwner();impulse=true;}catch(Exception e)when(e is DevelopmentException or JsonException or KeyNotFoundException or InvalidOperationException){}
        foreach(int id in new[]{3,19,20})NativeWindow.Enable(buttons[id],actor?1:0);
        foreach(int id in new[]{39,40,44,45,46})if(buttons.TryGetValue(id,out var button))NativeWindow.Enable(button,angular?1:0);
        foreach(int id in new[]{47,48})NativeWindow.Enable(buttons[id],impulse?1:0);
    }
    private void CoupledPlatformAction(int id)
    {
        var owner=Selected();string[] handle=[owner.Id,Raw(owner.Index),Raw(owner.Generation)];const long rate=4294967296L/16;
        if(id is 47 or 48)
        {
            CoupledBodyImpulseOwner();const long impulse=4294967296L/16;
            controller.Client.Send("body-impulse",[..handle,Raw(id==47?impulse:0),Raw(id==48?impulse:0),"0","0","0","0"]);return;
        }
        var body=BodyView(ProductionPlatformOwner());if(body.GetProperty("kind").GetString()!="Box")throw new DevelopmentException("CONSOLE_PLATFORM_ANGULAR_SELECTION");
        controller.Client.Send("platform-angular",[..handle,Raw(id is 44 or 46?rate:0),Raw(id==46?rate:0),Raw(id is 45 or 46?rate:0),"16"]);
    }
    private string CoupledControllerSummary()
    {
        try{var a=SelectedControllerState();return $"Selected Actor {a.GetProperty("bodyId").GetUInt32()} · Ground {a.GetProperty("groundId").GetUInt32()} · Pending {a.GetProperty("pendingInput").GetRawText()}";}
        catch(Exception e)when(e is DevelopmentException or JsonException or KeyNotFoundException or InvalidOperationException){return "Select an Actor for Move / Jump; select a platform for floor actions.";}
    }
    internal bool ProductionAngularControlsEnabled=>buttons.TryGetValue(44,out nint button)&&NativeWindow.IsEnabled(button)!=0;
    internal bool ProductionImpulseControlsEnabled=>buttons.TryGetValue(47,out nint button)&&NativeWindow.IsEnabled(button)!=0;
}
