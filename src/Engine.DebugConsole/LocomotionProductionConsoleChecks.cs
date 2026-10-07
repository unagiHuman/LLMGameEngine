using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void LocomotionProductionSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> record)
    {
        bool integrated=c.Client.Reply.Profile=="physics-controller-integrated24-v1";string profile=c.Client.Reply.Profile;
        void check(string name,bool passed)=>record(integrated?name.Replace("locomotion-","integrated-",StringComparison.Ordinal):name,passed);
        System.Text.Json.JsonElement Pose(DevelopmentEntity entity)
        {
            var current=c.Client.Reply.Entities.Single(e=>e.Id==entity.Id&&e.Index==entity.Index&&e.Generation==entity.Generation);
            using var json=System.Text.Json.JsonDocument.Parse(current.Fields.Single(f=>f.Name=="Controller.pose"&&!f.Writable).Value);return json.RootElement.Clone();
        }
        var state=ProductionState(c.Client.Reply);var caps=state.GetProperty("capabilities");
        check("locomotion-explicit-capabilities",caps.GetProperty("walk").GetBoolean()&&caps.GetProperty("jump").GetBoolean()&&caps.GetProperty("steps").GetBoolean()&&caps.GetProperty("translationPlatforms").GetBoolean()&&caps.GetProperty("sceneEditing").GetBoolean()&&caps.GetProperty("yawPlatforms").GetBoolean()==integrated&&caps.GetProperty("dynamicPush").GetBoolean()==integrated&&caps.GetProperty("joints").GetBoolean()==integrated);
        check("locomotion-jump-authoring-enabled",w.ProductionJumpEnabled&&w.AuthoringControlsEnabled&&w.JointControlsEnabled==integrated&&!state.GetProperty("stabilized").GetBoolean());
        uint floor=state.GetProperty("groundId").GetUInt32(),actor=state.GetProperty("actorId").GetUInt32();
        var platform=c.Client.Reply.Entities.Single(e=>e.Fields.Any(f=>f.Name=="physics-binding.colliderId"&&f.Value==floor.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var actorOwner=c.Client.Reply.Entities.Single(e=>e.Fields.Any(f=>f.Name=="physics-binding.colliderId"&&f.Value==actor.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if(integrated)
        {
            var pushed=c.Client.Reply.Entities.Single(e=>e.Fields.Any(f=>f.Name=="physics-binding.colliderId"&&f.Value=="2"));
            c.Client.Send("input",["134217728","0","0","false"]);for(int i=0;i<4;i++)w.Click(1);w.Click(21);state=ProductionState(c.Client.Reply);
            check("integrated-dynamic-joint-response",Pose(pushed).GetProperty("velocityXRaw").GetInt64()>0&&state.GetProperty("joints").EnumerateArray().Any(j=>j.GetProperty("id").GetUInt32()==10));
        }
        w.SelectField(actorOwner.Id,"physics-binding.colliderId",actor.ToString(System.Globalization.CultureInfo.InvariantCulture));check("locomotion-actor-cannot-schedule-platform",!w.ProductionFloorControlsEnabled);
        w.SelectField(platform.Id,"physics-binding.colliderId",floor.ToString(System.Globalization.CultureInfo.InvariantCulture));check("locomotion-current-platform-controls-enabled",w.ProductionFloorControlsEnabled);
        w.Click(35);state=ProductionState(c.Client.Reply);
        var plan=state.GetProperty("platformMotions").EnumerateArray().Single();
        check("locomotion-platform-fullhandle-plan",plan.GetProperty("entity").GetString()==platform.Id&&plan.GetProperty("index").GetInt32()==platform.Index&&plan.GetProperty("generation").GetUInt32()==platform.Generation&&plan.GetProperty("durationTicks").GetInt32()==8);
        w.Click(1);w.Click(1);state=ProductionState(c.Client.Reply);
        check("locomotion-platform-carries-controller",state.GetProperty("grounded").GetBoolean()&&state.GetProperty("carryXRaw").GetInt64()>0&&state.GetProperty("platformMotions").GetArrayLength()==1);
        w.Click(5);var pending=c.Client.Current.State.ToArray();var pendingImage=c.Client.Current.Image.ToArray();w.Click(1);w.Click(6);
        check("locomotion-pending-plan-save-load-exact",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&pendingImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(7);check("locomotion-plan-replay-exact",PhysicsDevelopmentController.GameBytes(pending).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&pendingImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(38);check("locomotion-platform-stop",ProductionState(c.Client.Reply).GetProperty("platformMotions").GetArrayLength()==0);
        if(integrated)
        {
            var beforeYaw=Pose(platform);w.Click(39);state=ProductionState(c.Client.Reply);var rate=state.GetProperty("platformYawRates").EnumerateArray().Single();
            check("integrated-yaw-fullhandle-rate",w.ProductionYawControlsEnabled&&rate.GetProperty("entity").GetString()==platform.Id&&rate.GetProperty("index").GetInt32()==platform.Index&&rate.GetProperty("generation").GetUInt32()==platform.Generation&&rate.GetProperty("yawSpeedRaw").GetInt64()==1073741824&&state.GetProperty("platformMotions").EnumerateArray().Single().GetProperty("durationTicks").GetInt32()==16);
            w.Click(1);state=ProductionState(c.Client.Reply);
            check("integrated-yaw-carry-live-pose",Pose(platform).GetProperty("orientationYRaw").GetInt64()!=beforeYaw.GetProperty("orientationYRaw").GetInt64()&&state.GetProperty("grounded").GetBoolean()&&state.GetProperty("carryZRaw").GetInt64()!=0);
        }
        w.Click(3);check("locomotion-jump-pending",ProductionState(c.Client.Reply).GetProperty("pendingInput").GetProperty("jump").GetBoolean());w.Click(1);state=ProductionState(c.Client.Reply);
        check("locomotion-jump-leaves-platform",!state.GetProperty("grounded").GetBoolean()&&state.GetProperty("verticalSpeedRaw").GetInt64()>0);
        w.Click(21);state=ProductionState(c.Client.Reply);check("locomotion-clear-input-and-target",state.GetProperty("pendingInput").ValueKind==System.Text.Json.JsonValueKind.Null&&state.GetProperty("pendingTarget").ValueKind==System.Text.Json.JsonValueKind.Null);
        w.SelectField(platform.Id,"physics-binding.colliderId",floor.ToString(System.Globalization.CultureInfo.InvariantCulture));w.Click(integrated?40:37);
        if(integrated)check("integrated-negative-yaw-before-reload",ProductionState(c.Client.Reply).GetProperty("platformYawRates").EnumerateArray().Single().GetProperty("yawSpeedRaw").GetInt64()==-1073741824);
        check("locomotion-active-plan-before-reload",ProductionState(c.Client.Reply).GetProperty("platformMotions").GetArrayLength()==1);
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);check("locomotion-reload-source-changed",changed!=source);
        c.Client.Send("pause");var beforeGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);var image=c.Client.Current.Image.ToArray();long score=ProductionState(c.Client.Reply).GetProperty("score").GetInt64();int beforePid=c.Client.Process.Id;
        w.SetSource(changed);w.Click(c.Client.Reply.MethodSupported?11:18);
        check("locomotion-reload-preserves-active-plan-owner-image",beforeGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&ProductionState(c.Client.Reply).GetProperty("platformMotions").GetArrayLength()==1);
        check("locomotion-reload-process-boundary",c.Client.Reply.MethodSupported?c.Client.Process.Id==beforePid:c.Client.Process.Id!=beforePid);
        w.Click(1);check("locomotion-new-logic-executes",ProductionState(c.Client.Reply).GetProperty("score").GetInt64()==score+2);w.Click(7);check("locomotion-new-code-replay",c.Client.Reply.Status=="ok");
        byte[] accepted=c.Client.Current.State.ToArray(),corrupt=accepted.ToArray();image=c.Client.Current.Image.ToArray();corrupt[^1]^=1;
        check("locomotion-failed-load-keeps-state-image",c.Client.Send("restore",state:corrupt).Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        check("locomotion-failed-method-keeps-state-image",c.Client.Send("method",source:"invalid C#").Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        beforeGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);beforePid=c.Client.Process.Id;w.Click(9);
        check("locomotion-exact-new-pid-active-plan-restart",c.Client.Process.Id!=beforePid&&beforeGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&c.Client.Reply.Profile==profile&&ProductionState(c.Client.Reply).GetProperty("platformMotions").GetArrayLength()==1);
        w.Click(5);if(image.Length>0)PngCapture.Write(Path.Combine(output,integrated?"console-integrated.png":"console-locomotion.png"),c.Client.Current.Image,256,256);
    }
}
