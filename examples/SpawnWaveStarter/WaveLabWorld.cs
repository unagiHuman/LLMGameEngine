using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;

internal sealed class WaveLabWorld
{
    public WaveArena Arena {get;set;}=new();
    public RenderSceneBuilder Builder {get;}=new();
    private readonly Dictionary<EntityId,RenderInstanceHandle> instances=[];
    private readonly RenderGeometryHandle small,heavy;
    private readonly RenderMaterialHandle[] colors;
    private uint nextObjectId=100;
    public WaveLabWorld()
    {
        Builder.AddCamera("main",ForwardCamera.Patch);uint id=10;foreach(var obj in WaveArena.Objects)Builder.CreateInstance(obj.Entity.Name,Builder.CreateGeometry(obj.Primitive.Mesh),Builder.CreateMaterial(obj.Material),PhysicsPresentation.World(obj.Position,obj.Orientation),id++,false);
        small=Builder.CreateGeometry(WaveArena.Small.Mesh);heavy=Builder.CreateGeometry(WaveArena.Heavy.Mesh);colors=[Material("arrival",new(.08f,.65f,.95f,1)),Material("reinforce",new(.95f,.65f,.05f,1)),Material("finale",new(.15f,.8f,.3f,1)),Material("heavy",new(.8f,.12f,.2f,1))];
        var marker=Builder.CreateGeometry(PrimitiveFactory.Box("range-marker",WaveArena.F("0.16"),WaveArena.F("0.025"),WaveArena.F("0.16")).Mesh);var mat=Material("range",new(.35f,.4f,.5f,1));
        for(int i=0;i<20;i++)
        {
            var p=i<8?new Vector3(-5+4*(i%4)/3f,.015f,i<4?-2.5f:2.5f):i<14?new Vector3(1.5f+1.5f*((i-8)%3),.015f,i<11?-1.8f:1.8f):new Vector3(-5+2*(i-14),.015f,3);
            Builder.CreateInstance("range-"+i,marker,mat,Matrix4x4.CreateTranslation(p),(uint)(40+i),false);
        }
    }
    public void Synchronize()
    {
        var live=Arena.Director.Live.Where(l=>l.Entity.IsCurrent(Arena.Physics)).ToDictionary(l=>l.Entity.Id);var bodies=Arena.Physics.Physics.Bodies.ToDictionary(b=>b.State.Definition.Id);
        foreach(var id in instances.Keys.Where(id=>!live.ContainsKey(id)).ToArray()){Builder.Remove(instances[id]);instances.Remove(id);}
        foreach(var pair in live)
        {
            var lease=pair.Value;uint collider=Arena.Physics.GetColliderId(pair.Key);var b=bodies[collider];var world=PhysicsPresentation.World(b.State.Position,b.State.Orientation);
            if(instances.TryGetValue(pair.Key,out var instance))Builder.SetTransform(instance,world);
            else instances.Add(pair.Key,Builder.CreateInstance("spawn-"+lease.Request.Ticket,lease.Request.Archetype=="heavy"?heavy:small,colors[lease.Request.Archetype=="heavy"?3:lease.Request.Wave],world,nextObjectId++,false));
        }
    }
    public RenderSceneFrame Frame(ForwardCamera camera,int tick)
    {Builder.SetCamera("main",camera);string state="{\"frame\":"+tick+"}",hash=GameFormat.Hash(state);return Builder.BuildFrame(new("spawn-wave",hash,state,hash,hash,tick,1,1),"main",shadowEnabled:false);}
    public static Vector3 Float(PhysicsVector3 p)=>new((float)(p.XRaw/4294967296d),(float)(p.YRaw/4294967296d),(float)(p.ZRaw/4294967296d));
    private RenderMaterialHandle Material(string id,Vector4 color)=>Builder.CreateMaterial(new(id,color,0,.5f,[255,255,255,255],new string('0',64),"WaveLab"));
}
