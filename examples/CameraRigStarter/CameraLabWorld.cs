using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;
using Engine.Simulation;

/// <summary>A SceneGraph-controlled presentation target and explicitly separate static physics obstacles. No character solver is simulated here.</summary>
internal sealed class CameraLabWorld
{
    public SceneGraph Graph { get; } = new();
    public RenderSceneBuilder Builder { get; } = new();
    public RigidDynamicsWorld Obstacles { get; }
    private readonly RenderGeometryHandle avatarGeometry;
    private readonly RenderMaterialHandle avatarMaterial;
    private RenderInstanceHandle? avatar;
    private Vector3 position = new(0,.9f,0);
    private float heading;
    private long lifetime = 1;
    public CameraTargetPose? Target => Graph.Contains("avatar") ? CameraTargetPose.FromWorld(Graph.Get("avatar").WorldTransform,"avatar",lifetime) : null;
    public CameraLabWorld()
    {
        Fix64 F(string n)=>Fix64.Parse(n);PhysicsVector3 P(string x,string y,string z)=>new(F(x).Raw,F(y).Raw,F(z).Raw);
        EcsEntityDefinition Entity(int id,string name)=>new(EntityId.Parse("00000000-0000-0000-0000-"+id.ToString("D12")),name,[]);
        ForwardMaterial Material(string id,Vector4 color)=>new(id,color,0,.5f,[255,255,255,255],new string('0',64),"CameraLabWorld");
        var objects=new PrimitiveSceneObject[]{
            new(Entity(1,"floor"),PrimitiveFactory.Plane("floor",F("16"),F("16")),Material("floor",new(.22f,.27f,.3f,1)),default,isStatic:true),
            new(Entity(2,"wall"),PrimitiveFactory.Box("wall",F("4"),F("3"),F("0.5")),Material("wall",new(.5f,.18f,.08f,1)),P("0","1.5","3.5"),isStatic:true),
            new(Entity(3,"left"),PrimitiveFactory.Box("left",F("1"),F("1"),F("1")),Material("left",new(.1f,.65f,.25f,1)),P("-4","0.5","-2"),isStatic:true),
            new(Entity(4,"right"),PrimitiveFactory.Box("right",F("1"),F("2"),F("1")),Material("right",new(.6f,.12f,.7f,1)),P("4","1","-2"),isStatic:true),
            new(Entity(5,"back"),PrimitiveFactory.Box("back",F("2"),F("1"),F("1")),Material("back",new(.6f,.5f,.06f,1)),P("0","0.5","-5"),isStatic:true)
        };
        Obstacles=PrimitiveScene.Create(objects,settings:new(default)).Session.Physics;
        Builder.AddCamera("main",ForwardCamera.Patch);
        foreach(var item in objects)
        {
            var mesh=Builder.CreateGeometry(item.Primitive.Mesh);var material=Builder.CreateMaterial(item.Material);
            Builder.CreateInstance(item.Entity.Name,mesh,material,Matrix4x4.CreateTranslation(Float(item.Position)),(uint)Array.IndexOf(objects,item)+1,false);
        }
        var geometry=PrimitiveFactory.Capsule("avatar",F("0.35"),F("1.8"));avatarGeometry=Builder.CreateGeometry(geometry.Mesh);avatarMaterial=Builder.CreateMaterial(Material("avatar",new(.035f,.28f,.85f,1)));
        Graph.Create("avatar",Matrix4x4.CreateTranslation(position));Synchronize(false);
    }
    public void Move(InputActionSnapshot input,float dt)
    {
        if(!Graph.Contains("avatar"))return;
        var direction=new Vector3(input["camera.strafe"].Value,input["camera.vertical"].Value,-input["camera.forward"].Value);
        if(direction.LengthSquared()>1)direction=Vector3.Normalize(direction);
        position+=direction*(dt*3);position=new(Math.Clamp(position.X,-6,6),Math.Clamp(position.Y,.9f,3),Math.Clamp(position.Z,-6,6));
        if(new Vector2(direction.X,direction.Z).LengthSquared()>1e-6f)heading=MathF.Atan2(direction.X,-direction.Z);
        Graph.SetLocalTransform("avatar",Matrix4x4.CreateRotationY(-heading)*Matrix4x4.CreateTranslation(position));
    }
    public void RemoveTarget(){Graph.RemoveSubtree("avatar");Synchronize(false);}
    public void RecreateTarget(){position=new(2,.9f,0);lifetime++;Graph.Create("avatar",Matrix4x4.CreateRotationY(-heading)*Matrix4x4.CreateTranslation(position));}
    public void Synchronize(bool firstPerson)
    {
        if(firstPerson||!Graph.Contains("avatar")){if(avatar is not null){Builder.Remove(avatar);avatar=null;}return;}
        var world=Graph.Get("avatar").WorldTransform;
        if(avatar is null)avatar=Builder.CreateInstance("avatar",avatarGeometry,avatarMaterial,world,10,false);else Builder.SetTransform(avatar,world);
    }
    public RenderSceneFrame Frame(ForwardCamera camera,int tick)
    {
        Builder.SetCamera("main",camera);string state="{\"tick\":"+tick+"}",hash=GameFormat.Hash(state);
        return Builder.BuildFrame(new("camera-rigs",hash,state,hash,hash,tick,1,1),"main",shadowEnabled:false);
    }
    private static Vector3 Float(PhysicsVector3 p)=>new((float)(p.XRaw/4294967296d),(float)(p.YRaw/4294967296d),(float)(p.ZRaw/4294967296d));
}
