using System.Numerics;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;
using Engine.Physics;

internal sealed class CombatLabWorld
{
    public CombatArena Arena { get; set; }=new();
    public RenderSceneBuilder Builder { get; }=new();
    private readonly Dictionary<uint,RenderInstanceHandle> bodies=[];
    private readonly Dictionary<long,RenderInstanceHandle> projectiles=[];
    private readonly Dictionary<long,RenderInstanceHandle[]> hitboxes=[];
    private readonly RenderGeometryHandle marker;
    private readonly RenderMaterialHandle boltMaterial,hitboxMaterial,impactMaterial;
    private RenderInstanceHandle? impact;
    private Vector3 impactPosition;
    private int impactLife;
    private uint nextObjectId=50;
    public CombatLabWorld()
    {
        Builder.AddCamera("main",ForwardCamera.Patch);uint id=10;
        for(int i=0;i<CombatArena.Objects.Length;i++)
        {
            var obj=CombatArena.Objects[i];bodies.Add((uint)i+1,Builder.CreateInstance(obj.Entity.Name,Builder.CreateGeometry(obj.Primitive.Mesh),Builder.CreateMaterial(obj.Material),PhysicsPresentation.World(obj.Position,obj.Orientation),id++,false));
        }
        marker=Builder.CreateGeometry(PrimitiveFactory.Sphere("combat-marker",CombatArena.F("0.15")).Mesh);
        boltMaterial=Builder.CreateMaterial(Material("bolt",new(.15f,.9f,.95f,1)));hitboxMaterial=Builder.CreateMaterial(Material("hitbox",new(.65f,.2f,.95f,1)));impactMaterial=Builder.CreateMaterial(Material("impact",new(.95f,.85f,.1f,1)));
    }
    public void Synchronize(bool advanced)
    {
        foreach(var b in Arena.Physics.Physics.Bodies)Builder.SetTransform(bodies[b.State.Definition.Id],PhysicsPresentation.World(b.State.Position,b.State.Orientation));
        var shots=Arena.Combat.Frame.Active.Where(a=>a.Definition=="bolt").ToArray();
        foreach(long id in projectiles.Keys.Where(id=>!shots.Any(a=>a.Id==id)).ToArray()){Builder.Remove(projectiles[id]);projectiles.Remove(id);}
        foreach(var a in shots)
        {
            var transform=Matrix4x4.CreateTranslation(Float(a.Position));
            if(!projectiles.TryGetValue(a.Id,out var instance)){instance=Builder.CreateInstance("bolt-"+a.Id,marker,boltMaterial,transform,nextObjectId++,false);projectiles.Add(a.Id,instance);}else Builder.SetTransform(instance,transform);
        }
        var active=Arena.Combat.Frame.Active.Where(a=>a.Definition=="jab").ToArray();
        foreach(long id in hitboxes.Keys.Where(id=>!active.Any(a=>a.Id==id)).ToArray()){foreach(var instance in hitboxes[id])Builder.Remove(instance);hitboxes.Remove(id);}
        foreach(var a in active)
        {
            if(!hitboxes.TryGetValue(a.Id,out var ring))
            {
                ring=new RenderInstanceHandle[24];
                for(int j=0;j<ring.Length;j++)ring[j]=Builder.CreateInstance("hitbox-"+a.Id+"-"+j,marker,hitboxMaterial,Ring(a.Position,j),nextObjectId++,false);hitboxes.Add(a.Id,ring);
            }
            else for(int j=0;j<ring.Length;j++)Builder.SetTransform(ring[j],Ring(a.Position,j));
        }
        if(advanced){if(Arena.Combat.Frame.Impacts.Count>0){impactPosition=Float(Arena.Combat.Frame.Impacts[^1].Point);impactLife=6;}else impactLife=Math.Max(0,impactLife-1);}
        if(impactLife==0){if(impact is not null){Builder.Remove(impact);impact=null;}}
        else if(impact is null)impact=Builder.CreateInstance("impact",marker,impactMaterial,Matrix4x4.CreateScale(1.4f)*Matrix4x4.CreateTranslation(impactPosition),nextObjectId++,false);
        else Builder.SetTransform(impact,Matrix4x4.CreateScale(1.4f)*Matrix4x4.CreateTranslation(impactPosition));
    }
    private static Matrix4x4 Ring(PhysicsVector3 position,int index)
    {float angle=(index%12)*(MathF.PI/6),a=1.1f*MathF.Cos(angle),b=1.1f*MathF.Sin(angle);return Matrix4x4.CreateScale(.4f)*Matrix4x4.CreateTranslation(Float(position)+(index<12?new(a,0,b):new(a,b,0)));}
    public RenderSceneFrame Frame(ForwardCamera camera,int frame)
    {Builder.SetCamera("main",camera);string state="{\"frame\":"+frame+"}",hash=GameFormat.Hash(state);return Builder.BuildFrame(new("combat",hash,state,hash,hash,frame,1,1),"main",shadowEnabled:false);}
    public static Vector3 Float(PhysicsVector3 p)=>new((float)(p.XRaw/4294967296d),(float)(p.YRaw/4294967296d),(float)(p.ZRaw/4294967296d));
    private static ForwardMaterial Material(string id,Vector4 color)=>new(id,color,0,.5f,[255,255,255,255],new string('0',64),"CombatLab");
}
