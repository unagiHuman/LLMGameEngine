using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow
{
    private nint jointKindSelector,jointTypesStatus;
    private string[] jointKindNames=[];
    private bool ProductionJointTypes=>ProductionController&&PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply).TryGetProperty("jointTypesEnabled",out var enabled)&&enabled.GetBoolean();
    private void CreateJointTypesControls()
    {
        Control("STATIC","Joint kind · Create uses remote 102 / 103 or nearby owned dynamic endpoints · Apply replaces the selected Joint by full-lifetime CAS",0x50000000,10,1182,1110,22,0);
        jointKindSelector=Control("COMBOBOX","",0x50210003,10,1208,185,230,308);
        jointKindNames=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply).GetProperty("supportedJointKinds").EnumerateArray().Select(k=>k.GetString()!).ToArray();
        foreach(string kind in jointKindNames){nint text=Marshal.StringToHGlobalUni(kind);try{NativeWindow.Send(jointKindSelector,0x143,0,text);}finally{Marshal.FreeHGlobal(text);}}
        NativeWindow.Send(jointKindSelector,0x14e,2,0);Button(53,"Create Joint preset",205,1208,180);Button(54,"Apply Joint preset CAS",390,1208,190);
        jointTypesStatus=Control("STATIC","",0x50000000,10,1248,1110,42,0);
    }
    private string SelectedJointKind()
    {int index=(int)NativeWindow.Send(jointKindSelector,0x147,0,0);return index>=0&&index<jointKindNames.Length?jointKindNames[index]:throw new DevelopmentException("CONSOLE_JOINT_KIND_SELECTION");}
    private (DevelopmentEntity A,DevelopmentEntity B)? JointTypesEndpoints()
    {
        var definitions=AuthoringDefinitions().GetProperty("bodies").EnumerateArray().Where(b=>!b.GetProperty("static").GetBoolean()&&!b.GetProperty("kinematic").GetBoolean()&&!b.GetProperty("pinned").GetBoolean()).ToArray();
        var candidates=definitions.Select(b=>(Id:b.GetProperty("id").GetUInt32(),Owner:controller.Client.Reply.Entities.Single(e=>SameOwner(b,e)))).OrderBy(b=>b.Id).ToArray();
        var remoteA=candidates.SingleOrDefault(c=>c.Id==102);var remoteB=candidates.SingleOrDefault(c=>c.Id==103);
        (long X,long Y,long Z) Position(DevelopmentEntity owner){using var pose=JsonDocument.Parse(owner.Fields.Single(f=>f.Name=="Controller.pose").Value);var p=pose.RootElement;return(p.GetProperty("positionXRaw").GetInt64(),p.GetProperty("positionYRaw").GetInt64(),p.GetProperty("positionZRaw").GetInt64());}
        (DevelopmentEntity A,DevelopmentEntity B)? best=null;Int128 nearest=Int128.MaxValue;const long bound=16*4294967296L;
        if(remoteA.Owner is not null&&remoteB.Owner is not null){var a=Position(remoteA.Owner);var b=Position(remoteB.Owner);Int128 x=(Int128)a.X-b.X,y=(Int128)a.Y-b.Y,z=(Int128)a.Z-b.Z;if(x*x+y*y+z*z<=(Int128)bound*bound)return(remoteA.Owner,remoteB.Owner);}
        for(int i=0;i<candidates.Length;i++)for(int j=i+1;j<candidates.Length;j++)
        {
            var a=Position(candidates[i].Owner);var b=Position(candidates[j].Owner);Int128 x=(Int128)a.X-b.X,y=(Int128)a.Y-b.Y,z=(Int128)a.Z-b.Z;
            Int128 distance=x*x+y*y+z*z;if(distance>(Int128)bound*bound||distance>=nearest)continue;nearest=distance;best=(candidates[i].Owner,candidates[j].Owner);
        }
        return best;
    }
    private JsonElement SelectedJointDefinition()
    {
        if(jointSelection is not {} token)throw new DevelopmentException("CONSOLE_JOINT_SELECTION");
        var field=controller.Client.Reply.Entities.SelectMany(e=>e.Fields).Single(f=>f.Name=="PhysicsJoints.bindings");using var json=JsonDocument.Parse(field.Value);
        return json.RootElement.EnumerateArray().SingleOrDefault(j=>j.GetProperty("id").GetUInt32()==token.Id&&j.GetProperty("generation").GetUInt64()==token.Generation) is {ValueKind:JsonValueKind.Object} selected?selected.Clone():throw new DevelopmentException("CONSOLE_JOINT_LIFETIME");
    }
    private void RefreshJointTypesControls()
    {
        if(jointTypesStatus==0)return;bool ready=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply).GetProperty("pendingCommands").GetInt32()==0;
        var endpoints=JointTypesEndpoints();bool editable=false;string selected="none";
        try{var joint=SelectedJointDefinition();editable=joint.TryGetProperty("descriptor",out _);selected=$"{joint.GetProperty("id").GetUInt32()}:{joint.GetProperty("generation").GetUInt64()} {joint.GetProperty("kind").GetString()}";}catch(DevelopmentException){}
        NativeWindow.Enable(buttons[53],ready&&endpoints is not null?1:0);NativeWindow.Enable(buttons[54],ready&&editable?1:0);
        string pair=endpoints is {} p?$"{p.A.Id} [{p.A.Index}:{p.A.Generation}] → {p.B.Id} [{p.B.Index}:{p.B.Generation}]":"none within 16 units";
        var state=PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply);
        NativeWindow.Text(jointTypesStatus,$"Create endpoints {pair}\r\nSelected Joint {selected} | pending edits {state.GetProperty("pendingJointEdits").GetArrayLength()} | immutable descriptor in Inspect");
    }
    private void JointTypesAction(int id)
    {
        if(!ProductionJointTypes)throw new DevelopmentException("CONSOLE_JOINT_TYPES_PROFILE");string kind=SelectedJointKind();
        if(id==53)
        {
            var pair=JointTypesEndpoints()??throw new DevelopmentException("CONSOLE_JOINT_ENDPOINTS");var occupied=JointViews().Select(j=>j.Id).ToHashSet();while(occupied.Contains(jointId))jointId=checked(jointId+1);uint created=jointId++;
            controller.Client.Send("joint-preset",[Raw(created),kind,pair.A.Id,pair.B.Id]);return;
        }
        if(id!=54)throw new DevelopmentException("CONSOLE_JOINT_TYPES_ACTION");var joint=SelectedJointDefinition();
        controller.Client.Send("joint-edit-preset",[Raw(joint.GetProperty("id").GetUInt32()),joint.GetProperty("generation").GetUInt64().ToString(CultureInfo.InvariantCulture),joint.GetProperty("entityA").GetString()!,Raw(joint.GetProperty("indexA").GetInt32()),Raw(joint.GetProperty("generationA").GetUInt32()),joint.GetProperty("entityB").GetString()!,Raw(joint.GetProperty("indexB").GetInt32()),Raw(joint.GetProperty("generationB").GetUInt32()),joint.GetProperty("descriptor").GetString()!,kind]);
    }
    internal void SelectJointTypesKind(string kind)
    {int index=Array.IndexOf(jointKindNames,kind);if(index<0)throw new DevelopmentException("CONSOLE_JOINT_KIND_SELECTION");NativeWindow.Send(jointKindSelector,0x14e,(nuint)index,0);RefreshJointTypesControls();}
    internal void SelectJointTypesJoint(uint id)
    {var all=JointViews();int index=Array.FindIndex(all,j=>j.Id==id);if(index<0)throw new DevelopmentException("CONSOLE_JOINT_SELECTION");jointSelection=(all[index].Id,all[index].Generation);NativeWindow.Send(joints,NativeWindow.ListSetSelection,(nuint)index,0);RefreshJointTypesControls();}
    internal bool ProductionJointTypesCreateEnabled=>buttons.TryGetValue(53,out var button)&&NativeWindow.IsEnabled(button)!=0;
}
