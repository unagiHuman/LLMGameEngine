using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed unsafe partial class PhysicsDevelopmentWindow
{
    private nint materialStatus;
    private bool ProductionMaterials=>ProductionController&&PhysicsDevelopmentProgram.ProductionState(controller.Client.Reply).TryGetProperty("materialsEnabled",out var enabled)&&enabled.GetBoolean();
    private JsonElement MaterialOwner(DevelopmentEntity owner)
    {
        var definitions=AuthoringDefinitions();
        var rows=definitions.GetProperty("bodies").EnumerateArray().Concat(definitions.GetProperty("terrain").EnumerateArray());
        var row=rows.SingleOrDefault(r=>SameOwner(r,owner));
        if(row.ValueKind==JsonValueKind.Undefined||!row.TryGetProperty("material",out _))throw new DevelopmentException("CONSOLE_MATERIAL_OWNER");return row;
    }
    private static string MaterialDescriptor(JsonElement material)
        =>material.ValueKind==JsonValueKind.Null?"inherit":string.Join(',',Raw(material.GetProperty("staticFrictionRaw").GetInt64()),Raw(material.GetProperty("dynamicFrictionRaw").GetInt64()),Raw(material.GetProperty("restitutionRaw").GetInt64()),material.GetProperty("frictionCombine").GetString(),material.GetProperty("restitutionCombine").GetString());
    private void CreateMaterialControls()
    {
        Control("STATIC","Selected Collider Material: static / dynamic friction, restitution · Body, Plane or Mesh · full lifetime CAS",0x50000000,10,1076,1110,22,0);
        Button(49,"Material Ice",10,1100,130);Button(50,"Material Grip",145,1100,130);Button(51,"Material Bounce",280,1100,150);Button(52,"Inherit World",435,1100,150);
        materialStatus=Control("STATIC","",0x50000000,10,1138,1110,40,0);
    }
    private void RefreshMaterialControls()
    {
        if(materialStatus==0)return;bool enabled=false;string text="Select a collider to edit its physical Material.";
        try
        {
            var owner=Selected();var row=MaterialOwner(owner);enabled=true;
            text=$"{owner.Id} [{owner.Index}:{owner.Generation}] · authored {MaterialDescriptor(row.GetProperty("material"))} · effective {MaterialDescriptor(row.GetProperty("effectiveMaterial"))}";
        }
        catch(Exception e)when(e is DevelopmentException or JsonException or KeyNotFoundException or InvalidOperationException){}
        foreach(int id in new[]{49,50,51,52})NativeWindow.Enable(buttons[id],enabled?1:0);NativeWindow.Text(materialStatus,text);
    }
    private void MaterialAction(int id)
    {
        if(!ProductionMaterials)throw new DevelopmentException("CONSOLE_MATERIAL_PROFILE");
        var owner=Selected();var row=MaterialOwner(owner);const long s=4294967296L;
        string replacement=id switch
        {
            49=>"0,0,0,Minimum,Average",
            50=>string.Join(',',Raw(s),Raw(s/2),"0","Maximum","Average"),
            51=>string.Join(',',Raw(s/2),Raw(s/4),Raw(3*s/4),"Average","Maximum"),
            52=>"inherit",_=>throw new DevelopmentException("CONSOLE_MATERIAL_ACTION")
        };
        controller.Client.Send("material-edit",[owner.Id,Raw(owner.Index),Raw(owner.Generation),MaterialDescriptor(row.GetProperty("material")),replacement]);
    }
    internal bool ProductionMaterialControlsEnabled=>buttons.TryGetValue(49,out nint button)&&NativeWindow.IsEnabled(button)!=0;
}
