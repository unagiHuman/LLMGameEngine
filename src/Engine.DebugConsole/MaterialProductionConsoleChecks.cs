using System.Globalization;
using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal static partial class PhysicsDevelopmentProgram
{
    private static void MaterialProductionSmoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        JsonElement State()=>ProductionState(c.Client.Reply);
        DevelopmentEntity Owner(uint id)=>c.Client.Reply.Entities.Single(e=>e.Fields.Any(f=>f.Name=="physics-binding.colliderId"&&f.Value==id.ToString(CultureInfo.InvariantCulture)));
        JsonElement Material(uint id){using var json=JsonDocument.Parse(c.Client.Reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name=="PhysicsAuthoring.definitions").Value);return json.RootElement.GetProperty("bodies").EnumerateArray().Concat(json.RootElement.GetProperty("terrain").EnumerateArray()).Single(r=>r.GetProperty("id").GetUInt32()==id).GetProperty("material").Clone();}
        void Select(uint id){var owner=Owner(id);w.SelectField(owner.Id,"physics-binding.colliderId",id.ToString(CultureInfo.InvariantCulture));}
        check("material-explicit-profile-inherit",(c.Client.Reply.Profile is "physics-controller-material27-v1" or "physics-controller-joint28-v1")&&State().GetProperty("materialsEnabled").GetBoolean()&&Material(100).ValueKind==JsonValueKind.Null);
        Select(100);check("material-selected-floor-controls",w.ProductionMaterialControlsEnabled);w.Click(50);
        check("material-fullhandle-pending",State().GetProperty("pendingMaterials").EnumerateArray().Single().GetProperty("entity").GetString()==Owner(100).Id);
        w.Click(1);check("material-grip-applied-once",State().GetProperty("pendingMaterials").GetArrayLength()==0&&Material(100).GetProperty("staticFrictionRaw").GetInt64()==4294967296L);
        Select(1);w.Click(49);Select(101);w.Click(51);w.Click(5);byte[] pending=c.Client.Current.State.ToArray();w.Click(1);w.Click(6);
        check("material-body-actor-pending-save-load",pending.AsSpan().SequenceEqual(c.Client.Current.State)&&State().GetProperty("pendingMaterials").GetArrayLength()==2&&Material(1).ValueKind==JsonValueKind.Null);
        w.Click(1);byte[] applied=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);w.Click(7);
        check("material-replay-keeps-applied-values",applied.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&Material(1).GetProperty("staticFrictionRaw").GetInt64()==0&&Material(101).GetProperty("restitutionRaw").GetInt64()==3*4294967296L/4);
        c.Client.Send("terrain-preset",["7d270000-0000-4000-8000-000000000130","130","Wall"]);w.Click(1);Select(130);w.Click(50);w.Click(1);
        check("material-plane-owned-setting",Material(130).GetProperty("frictionCombine").GetString()=="Maximum");
        Select(101);w.Click(5);byte[] saved=c.Client.Current.State.ToArray(),image=c.Client.Current.Image.ToArray();var selected=Owner(101);
        string[] stale=[selected.Id,selected.Index.ToString(CultureInfo.InvariantCulture),selected.Generation.ToString(CultureInfo.InvariantCulture),"inherit","0,0,0,Average,Average"];
        check("material-stale-cas-keeps-owner-image",c.Client.Send("material-edit",stale).Status=="rejected"&&saved.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(52);w.Click(5);saved=c.Client.Current.State.ToArray();
        string source=DevelopmentOwner.SourceOf(saved),changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);check("material-reload-source-changed",source!=changed);
        c.Client.Send("pause");byte[] game=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);image=c.Client.Current.Image.ToArray();int pid=c.Client.Process.Id;
        w.SetSource(changed);w.Click(c.Client.Reply.MethodSupported?11:18);
        check("material-reload-pending-authority",game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&image.AsSpan().SequenceEqual(c.Client.Current.Image)&&(c.Client.Reply.MethodSupported?pid==c.Client.Process.Id:pid!=c.Client.Process.Id));
        byte[] accepted=c.Client.Current.State.ToArray();check("material-failed-method-keeps-owner",c.Client.Send("method",source:"invalid C#").Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State)&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        pid=c.Client.Process.Id;w.Click(9);check("material-exact-pending-new-pid-restart",pid!=c.Client.Process.Id&&game.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&State().GetProperty("pendingMaterials").GetArrayLength()==1&&image.AsSpan().SequenceEqual(c.Client.Current.Image));
        long score=State().GetProperty("score").GetInt64();w.Click(1);check("material-reset-inherits-new-logic",Material(101).ValueKind==JsonValueKind.Null&&State().GetProperty("score").GetInt64()==score+2);w.Click(5);
        if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"console-material.png"),c.Client.Current.Image,256,256);
    }
}
