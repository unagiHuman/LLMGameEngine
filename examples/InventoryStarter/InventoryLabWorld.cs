using System.Numerics;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;
using Engine.Physics;

internal sealed class InventoryLabWorld
{
    public InventoryArena Arena {get;set;}=new();
    public RenderSceneBuilder Builder {get;}=new();
    private readonly Dictionary<uint,RenderInstanceHandle> bodies=[];
    private readonly Dictionary<string,RenderInstanceHandle[]> gear=[];
    private readonly RenderGeometryHandle sword,shaft,blade,armor,hit;
    private readonly RenderMaterialHandle metal,wood,cyan;
    private RenderInstanceHandle? impact;
    private int impactLife;
    private Vector3 impactPosition;
    private uint objectId=30;
    public InventoryLabWorld()
    {
        Builder.AddCamera("main",ForwardCamera.Patch);
        for(int i=0;i<InventoryArena.Objects.Length;i++){var obj=InventoryArena.Objects[i];bodies.Add((uint)i+1,Builder.CreateInstance(obj.Entity.Name,Builder.CreateGeometry(obj.Primitive.Mesh),Builder.CreateMaterial(obj.Material),PhysicsPresentation.World(obj.Position,obj.Orientation),(uint)i+10,false));}
        sword=Geometry("sword",.12,.9,.2);shaft=Geometry("shaft",.10,1,.10);blade=Geometry("axe-head",.6,.26,.18);armor=Geometry("armor",.62,.65,.18);hit=Builder.CreateGeometry(PrimitiveFactory.Sphere("hit",InventoryArena.F("0.18")).Mesh);
        metal=Material("metal",new(.8f,.85f,.92f,1));wood=Material("wood",new(.45f,.25f,.12f,1));cyan=Material("impact",new(.1f,1,.75f,1));
        RenderGeometryHandle Geometry(string id,double x,double y,double z)=>Builder.CreateGeometry(PrimitiveFactory.Box(id,InventoryArena.F(x.ToString(System.Globalization.CultureInfo.InvariantCulture)),InventoryArena.F(y.ToString(System.Globalization.CultureInfo.InvariantCulture)),InventoryArena.F(z.ToString(System.Globalization.CultureInfo.InvariantCulture))).Mesh);
    }
    public void Synchronize(bool advanced)
    {
        var live=Arena.Physics.PhysicsBindings.Select(b=>b.ColliderId).ToHashSet();
        foreach(uint id in bodies.Keys.Where(id=>!live.Contains(id)).ToArray()){Builder.Remove(bodies[id]);bodies.Remove(id);}
        // Reset/Load can restore a pickup that was really removed.
        for(int i=0;i<InventoryArena.Objects.Length;i++)if(live.Contains((uint)i+1)&&!bodies.ContainsKey((uint)i+1)){var o=InventoryArena.Objects[i];bodies.Add((uint)i+1,Builder.CreateInstance(o.Entity.Name,Builder.GetGeometry(o.Primitive.Mesh.Id),Builder.GetMaterial(o.Material.Id),PhysicsPresentation.World(o.Position,o.Orientation),objectId++,false));}
        var items=Arena.Bag.Equipment.Select(e=>Arena.Bag.Slots[e.InventorySlot]!.Item).ToHashSet();
        foreach(string id in gear.Keys.Where(id=>!items.Contains(id)).ToArray()){foreach(var h in gear[id])Builder.Remove(h);gear.Remove(id);}
        foreach(string id in items)if(!gear.ContainsKey(id))gear[id]=id switch
        {
            "sword"=>[Instance("sword",sword,metal,new(-2.5f,1.25f,0))],
            "axe"=>[Instance("axe-shaft",shaft,wood,new(-2.5f,1.15f,0)),Instance("axe-head",blade,metal,new(-2.5f,1.58f,0))],
            "armor"=>[Instance("armor",armor,metal,new(-2,1.1f,.32f))],_=>[]
        };
        if(advanced){if(Arena.AppliedEnemyDamage>0||Arena.AppliedPlayerDamage>0){impactLife=6;impactPosition=new(Arena.AppliedEnemyDamage>0?.4f:-2,1.4f,0);}else impactLife=Math.Max(0,impactLife-1);}
        if(impactLife==0){if(impact is { } old){Builder.Remove(old);impact=null;}}
        else if(impact is null)impact=Instance("hit",hit,cyan,impactPosition);else Builder.SetTransform(impact,Matrix4x4.CreateTranslation(impactPosition));
    }
    private RenderInstanceHandle Instance(string id,RenderGeometryHandle geometry,RenderMaterialHandle material,Vector3 position)=>Builder.CreateInstance(id,geometry,material,Matrix4x4.CreateTranslation(position),objectId++,false);
    private RenderMaterialHandle Material(string id,Vector4 color)=>Builder.CreateMaterial(new(id,color,0,.5f,[255,255,255,255],new string('0',64),"InventoryLab"));
    public RenderSceneFrame Frame(ForwardCamera camera,int tick){Builder.SetCamera("main",camera);string state="{\"frame\":"+tick+"}",hash=GameFormat.Hash(state);return Builder.BuildFrame(new("inventory",hash,state,hash,hash,tick,1,1),"main",shadowEnabled:false);}
}
