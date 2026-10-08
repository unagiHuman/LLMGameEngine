using System.Globalization;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow
{
    private bool LargeMutable=>controller.Client.Reply.Profile is "physics-large-mutable-1000-v1" or "physics-large-mutable-4000-v1";
    private nint largeStatus;
    private const string LargeBindingComponent="50000000-0000-4000-8000-000000000001";
    private const string LargeColliderField="51000000-0000-4000-8000-000000000001";
    internal string LargeSummary=>largeStatus==0?"":ReadText(largeStatus);
    private void CreateLargeMutableControls()
    {
        Button(60,"Batch 512",10,745,130);Button(61,"Batch 1000",145,745,130);
        Button(62,"Split 128",280,745,130);Button(63,"Split 1000",415,745,130);
        Button(64,"Delete 128",550,745,130);Button(65,"Clear selection",685,745,150);Button(66,"Clear scene",840,745,130);
        largeStatus=Control("STATIC","",0x50000000,10,790,1120,145,0);
        NativeWindow.Text(buttons[13],"Select next");NativeWindow.Text(buttons[14],"Delete selected");
        foreach(int id in new[]{12,15,16})NativeWindow.Enable(buttons[id],0);
    }
    private string LargeScalar(string name)=>controller.Client.Reply.Entities.Single(e=>e.Name=="large/aggregate").Fields.Single(f=>f.Name==name).Value;
    private string[] LargeSelectedLifetime()
    {
        var body=controller.Client.Reply.Entities.SingleOrDefault(e=>e.Name!="large/aggregate"&&e.Fields.Any(f=>f.ComponentId==LargeBindingComponent&&f.FieldId==LargeColliderField))
            ??throw new DevelopmentException("CONSOLE_LARGE_SELECTION");
        string collider=body.Fields.Single(f=>f.ComponentId==LargeBindingComponent&&f.FieldId==LargeColliderField).Value;
        return [body.Id,body.Index.ToString(CultureInfo.InvariantCulture),body.Generation.ToString(CultureInfo.InvariantCulture),collider];
    }
    private void RefreshLargeMutable()
    {
        string[] names=["bodies","dynamicBodies","staticBodies","planes","reservedBodies","backlog","pendingDeletes","pendingImpulses","sleepingBodies","sceneEpoch","workerCount","lastVelocityJobRanges","lastPositionJobRanges"];
        NativeWindow.Text(largeStatus,string.Join(" · ",names.Select(name=>name+" "+LargeScalar(name)))+"\r\nBody capacity "+LargeScalar("bodyCapacity")+" · Physics capacity "+LargeScalar("worldBodyCapacity")+" · ECS capacity "+LargeScalar("ecsEntityCapacity")+"\r\nInspector contains aggregate and selected Body only. Plane and sentinel are separate from dynamic Bodies.");
    }
    private bool LargeMutableAction(int id)
    {
        if(id is not(3 or 4 or 12 or 13 or 14 or 15 or 16 or 19 or 20 or 21 or >=60 and <=66))return false;
        if(work is not null)return true;
        if(id is 12 or 15 or 16){error="CONSOLE_LARGE_READ_ONLY";return true;}
        // Capture the complete selected lifetime before starting asynchronous work.
        string[]? lifetime=id is 14 or 20 or 21?LargeSelectedLifetime():null;
        string epoch=LargeScalar("sceneEpoch");
        Begin(()=>
        {
            switch(id)
            {
                case 3:controller.Client.Send("spawn-batch",["128"]);break;
                case 4:controller.Client.Send("spawn-split",["512"]);break;
                case 13:case 19:controller.Client.Send("select-next");break;
                case 14:case 21:controller.Client.Send("destroy",lifetime);break;
                case 20:controller.Client.Send("impulse",[..lifetime!,"67108864","0","0","0","0","0"]);break;
                case 60:controller.Client.Send("spawn-batch",["512"]);break;
                case 61:controller.Client.Send("spawn-batch",["1000"]);break;
                case 62:controller.Client.Send("spawn-split",["128"]);break;
                case 63:controller.Client.Send("spawn-split",["1000"]);break;
                case 64:controller.Client.Send("destroy-batch",["128",epoch]);break;
                case 65:controller.Client.Send("select");break;
                case 66:controller.Client.Send("reset",["1"]);break;
            }
        },rebaseClock:true);return true;
    }
}
