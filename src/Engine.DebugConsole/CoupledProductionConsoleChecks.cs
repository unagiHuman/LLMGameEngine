using System.Globalization;
using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void CoupledProductionSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        JsonElement State()=>ProductionState(c.Client.Reply);
        DevelopmentEntity Owner(uint body)=>c.Client.Reply.Entities.Single(e=>e.Fields.Any(f=>f.Name=="physics-binding.colliderId"&&f.Value==body.ToString(CultureInfo.InvariantCulture)));
        JsonElement Pose(uint body){using var j=JsonDocument.Parse(Owner(body).Fields.Single(f=>f.Name=="Controller.pose"&&!f.Writable).Value);return j.RootElement.Clone();}
        JsonElement Actor(uint body)=>State().GetProperty("controllers").EnumerateArray().Single(a=>a.GetProperty("bodyId").GetUInt32()==body);
        void Select(uint body){var owner=Owner(body);w.SelectField(owner.Id,"physics-binding.colliderId",body.ToString(CultureInfo.InvariantCulture));}
        long tick=c.Client.Reply.Tick;uint[] ids=[1,4,5];var before=ids.Select(Pose).ToArray();
        check("coupled-three-actors-explicit-capability",State().GetProperty("coupledControllersEnabled").GetBoolean()&&State().GetProperty("controllers").GetArrayLength()==3&&!State().GetProperty("stabilized").GetBoolean());
        foreach(uint id in ids){Select(id);check("coupled-selected-actor-controls-"+id,w.ProductionJumpEnabled&&!w.ProductionFloorControlsEnabled&&!w.ProductionImpulseControlsEnabled);w.Click(id==4?20:19);}
        check("coupled-three-pending-fullhandles",ids.All(id=>Actor(id).GetProperty("pendingInput").ValueKind==JsonValueKind.Object&&Actor(id).GetProperty("entity").GetString()==Owner(id).Id&&Actor(id).GetProperty("index").GetInt32()==Owner(id).Index&&Actor(id).GetProperty("generation").GetUInt32()==Owner(id).Generation));
        w.Click(1);check("coupled-three-inputs-one-batch-tick",c.Client.Reply.Tick==tick+1&&ids.Select((id,i)=>Pose(id).GetProperty("positionXRaw").GetInt64()!=before[i].GetProperty("positionXRaw").GetInt64()).All(changed=>changed));
        w.Click(21);Select(100);check("coupled-kin-floor-angular-controls",w.ProductionAngularControlsEnabled&&!w.ProductionImpulseControlsEnabled&&!w.ProductionJumpEnabled);
        var q=Pose(100);w.Click(44);w.Click(1);check("coupled-real-pitch",Pose(100).GetProperty("orientationXRaw").GetInt64()!=q.GetProperty("orientationXRaw").GetInt64());
        q=Pose(100);w.Click(45);w.Click(1);check("coupled-real-roll",Pose(100).GetProperty("orientationZRaw").GetInt64()!=q.GetProperty("orientationZRaw").GetInt64());
        q=Pose(100);w.Click(46);w.Click(1);var all=Pose(100);var secondary=Actor(4);
        check("coupled-real-xyz-secondary-carry",new[]{"orientationXRaw","orientationYRaw","orientationZRaw"}.All(name=>all.GetProperty(name).GetInt64()!=q.GetProperty(name).GetInt64())&&secondary.GetProperty("grounded").GetBoolean()&&new[]{"carryXRaw","carryYRaw","carryZRaw"}.Any(name=>secondary.GetProperty(name).GetInt64()!=0));
        w.Click(38);Select(101);check("coupled-dynamic-impulse-controls",w.ProductionImpulseControlsEnabled&&!w.ProductionAngularControlsEnabled&&!w.ProductionFloorControlsEnabled);
        var dynamicBefore=Pose(101);w.Click(47);check("coupled-pending-dynamic-fullhandle-impulse",State().GetProperty("bodyImpulses").EnumerateArray().Single().GetProperty("entity").GetString()==Owner(101).Id);w.Click(1);
        var dynamicAfter=Pose(101);check("coupled-dynamic-real-pose-and-support",dynamicAfter.GetProperty("positionXRaw").GetInt64()>dynamicBefore.GetProperty("positionXRaw").GetInt64()&&dynamicAfter.GetProperty("velocityXRaw").GetInt64()>dynamicBefore.GetProperty("velocityXRaw").GetInt64()&&Actor(5).GetProperty("grounded").GetBoolean()&&Actor(5).GetProperty("groundId").GetUInt32()==101&&Actor(5).GetProperty("carryXRaw").GetInt64()>0);
        foreach(uint id in ids){Select(id);w.Click(19);}Select(100);w.Click(46);Select(101);w.Click(47);
        check("coupled-all-pending-before-save",State().GetProperty("controllers").EnumerateArray().All(a=>a.GetProperty("pendingInput").ValueKind==JsonValueKind.Object)&&State().GetProperty("platformMotions").GetArrayLength()==1&&State().GetProperty("bodyImpulses").GetArrayLength()==1);
        w.Click(5);byte[] saved=c.Client.Current.State.ToArray(),image=c.Client.Current.Image.ToArray();w.Click(1);w.Click(6);
        check("coupled-pending-save-load-exact",saved.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(7);check("coupled-pending-replay-exact",PhysicsDevelopmentController.GameBytes(saved).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);check("coupled-reload-source-changed",changed!=source);c.Client.Send("pause");
        byte[] game=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);image=c.Client.Current.Image.ToArray();int pid=c.Client.Process.Id;long score=State().GetProperty("score").GetInt64();
        w.SetSource(changed);w.Click(c.Client.Reply.MethodSupported?11:18);
        check("coupled-reload-keeps-complete-pending-image",game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&(c.Client.Reply.MethodSupported?c.Client.Process.Id==pid:c.Client.Process.Id!=pid));
        byte[] accepted=c.Client.Current.State.ToArray(),corrupt=accepted.ToArray();corrupt[^1]^=1;
        check("coupled-failed-load-method-keeps-owner-image",c.Client.Send("restore",state:corrupt).Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&c.Client.Send("method",source:"invalid C#").Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        game=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);pid=c.Client.Process.Id;w.Click(9);
        check("coupled-exact-new-pid-pending-restart",c.Client.Process.Id!=pid&&c.Client.Reply.Profile=="physics-controller-coupled26-v1"&&game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&State().GetProperty("bodyImpulses").GetArrayLength()==1);
        w.Click(1);check("coupled-new-logic-after-restart",State().GetProperty("score").GetInt64()==score+2);w.Click(5);
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"console-coupled.png"),c.Client.Current.Image,256,256);
    }
}
