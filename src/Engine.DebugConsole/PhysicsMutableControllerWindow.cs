using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow
{
    private bool ControllerMutable=>controller.Client.Reply.Profile=="physics-mutable-controller-v1";
    private nint controllerStatus;
    private (EntitySelection Owner,uint Collider,string Kind)? controllerDeleted;
    private void CreateControllerControls()
    {
        Button(35,"Delete Ground",10,745,135);Button(36,"Delete Step",150,745,135);
        Button(37,"Shrink Capsule",290,745,145);Button(38,"Double mass",440,745,135);
        Button(39,"Plane",10,785,105);Button(40,"Flat mesh",120,785,115);Button(41,"Ramp mesh",240,785,115);
        Button(42,"Stale support",360,785,135);Button(43,"Reuse ID",500,785,120);
        controllerStatus=Control("STATIC","",0x50000000,10,835,1120,110,0);
    }
    private JsonElement ControllerInspect(string name)
    {
        var field=controller.Client.Reply.Entities.SelectMany(e=>e.Fields).SingleOrDefault(f=>f.Name==name);
        if(field is null||field.Kind!="Json"||field.Writable)throw new DevelopmentException("CONSOLE_CONTROLLER_INSPECT");
        DevelopmentFormat.StrictJson(DevelopmentFormat.Utf8.GetBytes(field.Value),512*1024);
        using var document=JsonDocument.Parse(field.Value);return document.RootElement.Clone();
    }
    private DevelopmentEntity ControllerActor()=>controller.Client.Reply.Entities.Single(e=>e.Fields.Any(f=>f.Name=="Controller.supports"));
    private void ControllerInput(long x,bool jump=false)
    {
        var actor=ControllerActor();var pending=ControllerInspect("Controller.supports").GetProperty("pendingInput");
        long oldX=pending.ValueKind==JsonValueKind.Null?0:pending.GetProperty("translationXRaw").GetInt64();
        bool oldJump=pending.ValueKind!=JsonValueKind.Null&&pending.GetProperty("jump").GetBoolean();
        controller.Client.Send("input",[actor.Id,Raw(actor.Index),Raw(actor.Generation),Raw(jump?oldX:x),"0","0",jump||oldJump?"true":"false"]);
    }
    private void RefreshController()
    {
        if(controllerStatus==0)return;var supports=ControllerInspect("Controller.supports");
        string Owner(string key)
        {
            var owner=supports.GetProperty(key);if(owner.ValueKind==JsonValueKind.Null)return key+": none";
            return $"{key}: {owner.GetProperty("entity").GetString()} [{owner.GetProperty("index").GetInt32()}:{owner.GetProperty("generation").GetUInt32()}] / {owner.GetProperty("kind").GetString()} {owner.GetProperty("id").GetUInt32()} / {owner.GetProperty("definitionSha256").GetString()}";
        }
        NativeWindow.Text(controllerStatus,Owner("ground")+"\r\n"+Owner("stepTarget")+"\r\nState: "+supports.GetProperty("state").GetRawText());
        bool gone=controllerDeleted is {} deleted&&!controller.Client.Reply.Entities.Any(e=>e.Id==deleted.Owner.Id&&e.Index==deleted.Owner.Index&&e.Generation==deleted.Owner.Generation);
        NativeWindow.Enable(buttons[42],gone?1:0);NativeWindow.Enable(buttons[43],gone?1:0);
    }
    private void ControllerDelete(string support)
    {
        var owner=ControllerInspect("Controller.supports").GetProperty(support);if(owner.ValueKind==JsonValueKind.Null)throw new DevelopmentException("CONSOLE_CONTROLLER_NO_SUPPORT");
        var token=new EntitySelection(owner.GetProperty("entity").GetString()!,owner.GetProperty("index").GetInt32(),owner.GetProperty("generation").GetUInt32());
        string kind=owner.GetProperty("kind").GetString()!;uint id=owner.GetProperty("id").GetUInt32();
        var reply=controller.Client.Send(kind=="Body"?"body-destroy":"terrain-destroy",[token.Id,Raw(token.Index),Raw(token.Generation)]);
        if(reply.Status!="rejected")controllerDeleted=(token,id,kind);
    }
    private void ControllerCas(bool shrink)
    {
        var actor=ControllerActor();var body=ControllerInspect("Controller.definitions").GetProperty("bodies").EnumerateArray().Single(b=>b.GetProperty("entity").GetString()==actor.Id);
        long x=body.GetProperty("dimensionsXRaw").GetInt64(),y=body.GetProperty("dimensionsYRaw").GetInt64(),z=body.GetProperty("dimensionsZRaw").GetInt64(),mass=body.GetProperty("massRaw").GetInt64();
        controller.Client.Send("body-edit",[actor.Id,Raw(actor.Index),Raw(actor.Generation),"Capsule",Raw(x),Raw(y),Raw(z),Raw(mass),"Capsule",Raw(x),Raw(shrink?y/2:y),Raw(z),Raw(shrink?mass:checked(mass*2))]);
    }
    private void ControllerAction(int id)
    {
        switch(id)
        {
            case 35:ControllerDelete("ground");break;case 36:ControllerDelete("stepTarget");break;
            case 37:ControllerCas(true);break;case 38:ControllerCas(false);break;
            case 39:SpawnTerrain("Wall");break;case 40:SpawnTerrain("Flat");break;case 41:SpawnTerrain("Ramp");break;
            case 42:
                var stale=controllerDeleted??throw new DevelopmentException("CONSOLE_CONTROLLER_NO_DELETION");
                if(controller.Client.Reply.Entities.Any(e=>e.Id==stale.Owner.Id&&e.Index==stale.Owner.Index&&e.Generation==stale.Owner.Generation))throw new DevelopmentException("CONSOLE_CONTROLLER_DELETE_PENDING");
                controller.Client.Send(stale.Kind=="Body"?"body-destroy":"terrain-destroy",[stale.Owner.Id,Raw(stale.Owner.Index),Raw(stale.Owner.Generation)]);break;
            case 43:
                var prior=controllerDeleted??throw new DevelopmentException("CONSOLE_CONTROLLER_NO_DELETION");
                if(ControllerInspect("Controller.definitions").GetProperty("bodies").EnumerateArray().Concat(ControllerInspect("Controller.definitions").GetProperty("terrain").EnumerateArray()).Any(e=>e.GetProperty("id").GetUInt32()==prior.Collider))throw new DevelopmentException("CONSOLE_CONTROLLER_DELETE_PENDING");
                string entity=nextSpawnId??Guid.NewGuid().ToString("D");nextSpawnId=null;
                if(prior.Kind=="Body")controller.Client.Send("body-spawn",[entity,Raw(prior.Collider),"Box","536870912","536870912","536870912","4294967296","8589934592","4294967296","-8589934592","static"]);
                else if(prior.Kind=="Plane")controller.Client.Send("terrain-spawn",[entity,Raw(prior.Collider),"Plane","0","4294967296","0","0"]);
                else controller.Client.Send("terrain-preset",[entity,Raw(prior.Collider),"Flat"]);break;
        }
    }
    internal string ControllerSupportText=>controllerStatus==0?"":ReadText(controllerStatus);
}
