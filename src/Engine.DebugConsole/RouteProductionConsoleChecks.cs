using System.Globalization;
using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void RouteProductionSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        JsonElement State()=>ProductionState(c.Client.Reply);
        JsonElement Pose(DevelopmentEntity entity)
        {
            var current=c.Client.Reply.Entities.Single(e=>e.Id==entity.Id&&e.Index==entity.Index&&e.Generation==entity.Generation);
            using var json=JsonDocument.Parse(current.Fields.Single(f=>f.Name=="Controller.pose"&&!f.Writable).Value);return json.RootElement.Clone();
        }
        var state=State();uint floor=state.GetProperty("groundId").GetUInt32();
        var platform=c.Client.Reply.Entities.Single(e=>e.Fields.Any(f=>f.Name=="physics-binding.colliderId"&&f.Value==floor.ToString(CultureInfo.InvariantCulture)));
        w.SelectField(platform.Id,"physics-binding.colliderId",floor.ToString(CultureInfo.InvariantCulture));
        check("route-profile-capability-controls",c.Client.Reply.Profile=="physics-controller-route25-v1"&&state.GetProperty("platformRoutesEnabled").GetBoolean()&&w.ProductionRouteControlsEnabled&&w.ProductionYawControlsEnabled&&!state.GetProperty("stabilized").GetBoolean());
        w.Click(41);state=State();var route=state.GetProperty("platformRoutes").EnumerateArray().Single();long start=state.GetProperty("tick").GetInt64();
        check("route-pingpong-fullhandle",route.GetProperty("entity").GetString()==platform.Id&&route.GetProperty("index").GetInt32()==platform.Index&&route.GetProperty("generation").GetUInt32()==platform.Generation&&route.GetProperty("mode").GetString()=="PingPong"&&route.GetProperty("legs").GetArrayLength()==1);
        for(int i=0;i<16;i++)w.Click(1);state=State();var motion=state.GetProperty("platformMotions").EnumerateArray().Single();
        check("route-pingpong-boundary-reverse",state.GetProperty("tick").GetInt64()==start+16&&motion.GetProperty("startTick").GetInt64()==start+16&&motion.GetProperty("targetXRaw").GetInt64()==route.GetProperty("startXRaw").GetInt64()&&state.GetProperty("grounded").GetBoolean());
        w.Click(5);byte[] saved=c.Client.Current.State.ToArray(),image=c.Client.Current.Image.ToArray();w.Click(1);w.Click(6);
        check("route-boundary-save-load-exact",saved.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(7);check("route-boundary-replay-exact",PhysicsDevelopmentController.GameBytes(saved).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(38);var stopped=Pose(platform);w.Click(1);w.Click(1);state=State();var now=Pose(platform);
        check("route-stop-no-resume",state.GetProperty("platformRoutes").GetArrayLength()==0&&state.GetProperty("platformMotions").GetArrayLength()==0&&now.GetProperty("positionXRaw").GetInt64()==stopped.GetProperty("positionXRaw").GetInt64()&&now.GetProperty("orientationYRaw").GetInt64()==stopped.GetProperty("orientationYRaw").GetInt64());
        w.Click(42);w.Click(1);w.Click(1);state=State();
        check("route-square-loop-active",state.GetProperty("platformRoutes").EnumerateArray().Single().GetProperty("mode").GetString()=="Loop"&&state.GetProperty("platformRoutes").EnumerateArray().Single().GetProperty("legs").GetArrayLength()==4&&state.GetProperty("platformMotions").GetArrayLength()==1);
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);
        check("route-reload-source-changed",changed!=source);c.Client.Send("pause");
        var beforeGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);image=c.Client.Current.Image.ToArray();long score=State().GetProperty("score").GetInt64();int beforePid=c.Client.Process.Id;
        w.SetSource(changed);w.Click(c.Client.Reply.MethodSupported?11:18);
        check("route-loop-reload-preserves-phase-image",beforeGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&State().GetProperty("platformRoutes").GetArrayLength()==1&&(c.Client.Reply.MethodSupported?c.Client.Process.Id==beforePid:c.Client.Process.Id!=beforePid));
        w.Click(1);check("route-new-logic-executes",State().GetProperty("score").GetInt64()==score+2);
        byte[] accepted=c.Client.Current.State.ToArray(),corrupt=accepted.ToArray();image=c.Client.Current.Image.ToArray();corrupt[^1]^=1;
        check("route-failed-load-method-keeps-owner-image",c.Client.Send("restore",state:corrupt).Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&c.Client.Send("method",source:"invalid C#").Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        beforeGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);beforePid=c.Client.Process.Id;w.Click(9);
        check("route-loop-exact-new-pid-restart",c.Client.Process.Id!=beforePid&&beforeGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&c.Client.Reply.Profile=="physics-controller-route25-v1"&&State().GetProperty("platformRoutes").GetArrayLength()==1);
        w.Click(38);var yawBefore=Pose(platform);w.Click(43);start=State().GetProperty("tick").GetInt64();
        for(int i=0;i<17;i++)w.Click(1);state=State();now=Pose(platform);
        check("route-yaw-loop-real-pose-after-boundary",state.GetProperty("platformRoutes").GetArrayLength()==1&&state.GetProperty("platformMotions").EnumerateArray().Single().GetProperty("startTick").GetInt64()==start+16&&state.GetProperty("platformYawRates").EnumerateArray().Single().GetProperty("yawSpeedRaw").GetInt64()==1073741824&&now.GetProperty("orientationYRaw").GetInt64()!=yawBefore.GetProperty("orientationYRaw").GetInt64()&&state.GetProperty("grounded").GetBoolean());
        w.Click(5);if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"console-route.png"),c.Client.Current.Image,256,256);
    }
}
