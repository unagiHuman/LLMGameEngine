using System.Globalization;
using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void JointTypesProductionSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        JsonElement State()=>ProductionState(c.Client.Reply);
        JsonElement[] Joints(){using var json=JsonDocument.Parse(c.Client.Reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name=="PhysicsJoints.bindings").Value);return json.RootElement.EnumerateArray().Select(j=>j.Clone()).ToArray();}
        string[] Edit(JsonElement joint,string kind,string? expected=null)=>[joint.GetProperty("id").GetUInt32().ToString(CultureInfo.InvariantCulture),joint.GetProperty("generation").GetUInt64().ToString(CultureInfo.InvariantCulture),joint.GetProperty("entityA").GetString()!,joint.GetProperty("indexA").GetInt32().ToString(CultureInfo.InvariantCulture),joint.GetProperty("generationA").GetUInt32().ToString(CultureInfo.InvariantCulture),joint.GetProperty("entityB").GetString()!,joint.GetProperty("indexB").GetInt32().ToString(CultureInfo.InvariantCulture),joint.GetProperty("generationB").GetUInt32().ToString(CultureInfo.InvariantCulture),expected??joint.GetProperty("descriptor").GetString()!,kind];
        var kinds=State().GetProperty("supportedJointKinds").EnumerateArray().Select(k=>k.GetString()!).ToArray();
        check("joint28-profile-contract-controls",c.Client.Reply.Profile=="physics-controller-joint28-v1"&&State().GetProperty("jointTypesEnabled").GetBoolean()&&State().GetProperty("materialsEnabled").GetBoolean()&&kinds.SequenceEqual(new[]{"BallSocket","Hinge","Fixed","Distance","Slider","Spring","SixDof"})&&w.ProductionJointTypesCreateEnabled);
        w.SelectJointTypesKind("Fixed");w.Click(53);w.Click(5);byte[] pending=c.Client.Current.State.ToArray();w.Click(1);w.Click(6);
        check("joint28-create-pending-save-load",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&State().GetProperty("pendingCommands").GetInt32()==1&&Joints().Length==0);
        w.Click(1);var initial=Joints().Single();uint id=initial.GetProperty("id").GetUInt32();ulong generation=initial.GetProperty("generation").GetUInt64();w.SelectJointTypesJoint(id);
        check("joint28-owned-currentframe-create",initial.GetProperty("kind").GetString()=="Fixed"&&initial.GetProperty("entityA").GetString()=="7e000000-0000-4000-8000-000000000066"&&initial.GetProperty("entityB").GetString()=="7e000000-0000-4000-8000-000000000067"&&initial.GetProperty("descriptor").GetString()!.Length>0);
        bool allKinds=true;foreach(string kind in kinds.Where(k=>k!="Fixed")){w.SelectJointTypesKind(kind);w.Click(54);w.Click(1);var applied=Joints().Single();allKinds&=applied.GetProperty("kind").GetString()==kind&&applied.GetProperty("generation").GetUInt64()==generation&&State().GetProperty("pendingJointEdits").GetArrayLength()==0;}
        check("joint28-all-seven-owned-cas-presets",allKinds);
        byte[] held=c.Client.Current.State.ToArray(),image=c.Client.Current.Image.ToArray();var current=Joints().Single();
        check("joint28-stale-definition-keeps-owner-image",c.Client.Send("joint-edit-preset",Edit(current,"Fixed",initial.GetProperty("descriptor").GetString())).Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.SelectJointTypesKind("Spring");w.Click(54);w.Click(5);pending=c.Client.Current.State.ToArray();w.Click(1);w.Click(6);w.Click(7);
        check("joint28-edit-pending-save-replay",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&State().GetProperty("pendingJointEdits").GetArrayLength()==1&&Joints().Single().GetProperty("kind").GetString()=="SixDof");
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 3",StringComparison.Ordinal);check("joint28-reload-source-changed",source!=changed);
        c.Client.Send("pause");byte[] game=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);image=c.Client.Current.Image.ToArray();int pid=c.Client.Process.Id;
        w.SetSource(changed);w.Click(c.Client.Reply.MethodSupported?11:18);
        check("joint28-reload-owned-pending-definition",game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&State().GetProperty("pendingJointEdits").GetArrayLength()==1&&(c.Client.Reply.MethodSupported?pid==c.Client.Process.Id:pid!=c.Client.Process.Id));
        pid=c.Client.Process.Id;w.Click(9);
        check("joint28-exact-pending-new-pid-restart",pid!=c.Client.Process.Id&&game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&State().GetProperty("pendingJointEdits").GetArrayLength()==1);
        long score=State().GetProperty("score").GetInt64(),tick=c.Client.Reply.Tick;w.Click(1);
        check("joint28-cas-applies-once-new-logic",c.Client.Reply.Tick==tick+1&&State().GetProperty("score").GetInt64()==score+3&&State().GetProperty("pendingJointEdits").GetArrayLength()==0&&Joints().Single().GetProperty("kind").GetString()=="Spring");w.Click(5);
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"console-joint-types.png"),c.Client.Current.Image,256,256);
    }
}
