using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void EditableProductionSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,bool stabilized,Action<string,bool> check)
    {
        const string box="7f000000-0000-4000-8000-000000000001",wall="7f000000-0000-4000-8000-000000000002",mesh="7f000000-0000-4000-8000-000000000003";
        check("editable-console-fullhandle-controls",w.AuthoringControlsEnabled&&ProductionState(c.Client.Reply).GetProperty("identityKind").GetString()=="ecs-fullhandle-owner");
        check("editable-mode",ProductionState(c.Client.Reply).GetProperty("stabilized").GetBoolean()==stabilized);
        w.NextSpawn(box);w.Click(4);w.Click(19);w.Click(5);var pending=c.Client.Current.State.ToArray();w.Click(1);w.Click(6);
        check("editable-pending-save-load",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&c.Client.Reply.Entities.All(e=>e.Id!=box));w.Click(1);
        var owner=c.Client.Reply.Entities.Single(e=>e.Id==box);string id=owner.Fields.Single(f=>f.Name=="physics-binding.colliderId").Value;
        check("editable-single-step-body",c.Client.Reply.Tick==1&&Definitions(c).GetProperty("bodies").EnumerateArray().Any(b=>b.GetProperty("entity").GetString()==box));
        w.SelectField(box,"physics-binding.colliderId",id);w.SetBodyDefinition("[\"Capsule\",\"805306368\",\"1342177280\",\"0\",\"8589934592\"]");w.Click(30);
        var held=c.Client.Current.State.ToArray();var image=c.Client.Current.Image.ToArray();string initialRunner=c.Client.OutputDirectory;
        if(image.Length>0)
        {
            string blocker=Path.Combine(initialRunner,"last-checkpoint.devhost.pending");Directory.CreateDirectory(blocker);
            try{w.Click(1);check("editable-gpu-late-failure-held",c.Client.Reply.Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));}
            finally{Directory.Delete(blocker,false);}
        }
        w.Click(1);check("editable-cas-shape-adopted",Body(c,box).GetProperty("kind").GetString()=="Capsule"&&Body(c,box).GetProperty("massRaw").GetInt64()==8589934592);
        held=c.Client.Current.State.ToArray();image=c.Client.Current.Image.ToArray();w.Click(34);check("editable-stale-cas-held",c.Client.Reply.Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.NextSpawn(wall);w.Click(27);w.Click(1);check("editable-plane-adopted",Terrain(c,wall).GetProperty("kind").GetString()=="Plane");
        if(!stabilized){w.NextSpawn(mesh);w.Click(28);w.Click(1);check("editable-owned-mesh-adopted",Terrain(c,mesh).GetProperty("triangleCount").GetInt32()==2);w.SelectField(mesh,"physics-binding.colliderId",Terrain(c,mesh).GetProperty("id").GetUInt32().ToString(System.Globalization.CultureInfo.InvariantCulture));w.Click(31);w.Click(1);check("editable-mesh-deleted",c.Client.Reply.Entities.All(e=>e.Id!=mesh));}
        if(c.Client.Reply.Profile=="physics-controller-joint18-v1")
        {
            w.SelectField(box,"physics-binding.colliderId",id);w.Click(23);w.Click(1);var hinge=InspectJoints(c).Single(j=>j.GetProperty("kind").GetString()=="Hinge");uint jointId=hinge.GetProperty("id").GetUInt32();check("editable-joint-fullhandles",hinge.GetProperty("entityB").GetString()==box&&hinge.GetProperty("generation").GetUInt64()>0);
            w.SelectJoint(jointId);w.Click(24);w.Click(1);w.Click(25);w.Click(1);check("editable-joint-id-new-lifetime",InspectJoints(c).Single(j=>j.GetProperty("id").GetUInt32()==jointId).GetProperty("generation").GetUInt64()>hinge.GetProperty("generation").GetUInt64());
            held=c.Client.Current.State.ToArray();w.Click(26);check("editable-stale-joint-held",c.Client.Reply.Status=="rejected"&&held.AsSpan().SequenceEqual(c.Client.Current.State));w.SelectJoint(jointId);w.Click(24);w.Click(1);
        }
        w.SelectField(box,"physics-binding.colliderId",id);w.Click(14);w.Click(1);check("editable-body-deleted-fullhandle",c.Client.Reply.Entities.All(e=>e.Id!=box)&&!w.HasEntitySelection);
        w.NextSpawn(box);w.Click(4);w.Click(1);var replacement=c.Client.Reply.Entities.Single(e=>e.Id==box);check("editable-sameuuid-new-owner",replacement.Index!=owner.Index||replacement.Generation!=owner.Generation);
        held=c.Client.Current.State.ToArray();image=c.Client.Current.Image.ToArray();w.Click(7);check("editable-replay-game-image",PhysicsDevelopmentController.GameBytes(held).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        string original=DevelopmentOwner.SourceOf(c.Client.Current.State),changed=original.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);check("editable-method-source-changed",changed!=original);c.Client.Send("pause");var game=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);image=c.Client.Current.Image.ToArray();w.SetSource(changed);w.Click(c.Client.Reply.MethodSupported?11:18);check("editable-code-update-retains-scene-image",game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image));w.Click(1);w.Click(7);
        w.Click(19);
        w.NextSpawn("7f000000-0000-4000-8000-000000000004");w.Click(27);var beforeRestart=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);int oldPid=c.Client.Process.Id;w.Click(9);
        check("editable-restart-pending-scene",c.Client.Process.Id!=oldPid&&beforeRestart.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&ProductionState(c.Client.Reply).GetProperty("sceneEditing").GetBoolean());
        if(image.Length>0)AssertAuthoringRetirement(initialRunner,check);
        File.WriteAllBytes(Path.Combine(output,"editable-pending.devhost"),c.Client.Current.State);w.Click(1);w.Click(7);check("editable-after-restart-step-replay",c.Client.Reply.Status=="ok"&&ProductionState(c.Client.Reply).GetProperty("pendingCommands").GetInt32()==0);
        w.Click(5);
    }
}
