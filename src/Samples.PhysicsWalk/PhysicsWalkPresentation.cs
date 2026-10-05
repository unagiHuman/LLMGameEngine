using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Rendering;

namespace Samples.PhysicsWalk;

/// <summary>Game-authored Scene; fixed-point authority only flows toward presentation.</summary>
public sealed class PhysicsWalkPresentation
{
    private readonly RenderSceneBuilder scene;
    private readonly string build;
    private readonly string assets;
    private readonly ForwardCamera camera = ForwardCamera.Create(new(-3,2.4f,5.5f),new(.75f,.5f,0),new(5,8,4),new(0,1,0));
    public PhysicsWalkPresentation(string buildIdentity)
    {
        build=buildIdentity;
        scene=new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube("walk/cube")).AddMesh(Capsule())
            .AddOpaqueMaterial("actor",new(.95f,.42f,.22f,1)).AddOpaqueMaterial("floor",new(.95f,.75f,.15f,1))
            .AddOpaqueMaterial("terrain",new(.36f,.39f,.43f,1)).AddOpaqueMaterial("goal",new(.28f,.75f,.5f,1))
            .AddCamera("main",camera).AddDirectionalLight("sun",RenderDirectionalLight.FromCamera(camera));
        var initial=new PhysicsWalkGame().Session;
        foreach(var pose in initial.Poses.Where(p=>p.ColliderId!=150))
            scene.AddInstance(Source(pose.ColliderId),pose.ColliderId==1?"walk/capsule":"walk/cube",
                pose.ColliderId==1?"actor":pose.ColliderId==100?"floor":"terrain",Matrix4x4.Identity,pose.ColliderId);
        scene.AddInstance(Source(200),"walk/cube","terrain",Matrix4x4.CreateScale(4,.025f,4)*Matrix4x4.CreateTranslation(0,-.025f,0),200);
        // A thin green marker is presentation only; Trigger geometry remains non-solid.
        scene.AddInstance(Source(150),"walk/cube","goal",Matrix4x4.CreateScale(.25f,.004f,.5f)*Matrix4x4.CreateTranslation(.5f,.255f,0),150,false);
        const string canonical="physics-walk-assets";
        var resourceFrame=scene.BuildFrame(new("physics-walk",build,canonical,Program.Hash(System.Text.Encoding.UTF8.GetBytes(canonical)),new string('0',64),0,1,1),"main","sun").ToForwardFrameInput();
        assets=Program.Hash(System.Text.Encoding.UTF8.GetBytes(string.Join('|',resourceFrame.Scene.Meshes.Select(m=>m.Id+":"+m.AssetSha256).Concat(resourceFrame.Scene.Materials.Select(m=>m.Id+":"+m.AssetSha256)))));
    }
    public static string Source(uint collider)=>"physics-walk/entity/"+PhysicsWalkScene.Entity(collider)+"/collider/"+collider;
    public ForwardFrameInput Frame(PhysicsWalkGame game)
    {
        var session=game.Session;
        foreach(var pose in session.Poses.Where(p=>p.ColliderId!=150))
        {
            var scale=pose.ColliderId switch{1=>Vector3.One,100=>new Vector3(1,.125f,.5f),101=>new(.25f,.125f,.5f),102=>new(.125f,1,1),_=>throw new InvalidOperationException("PHYSICS_WALK_PRESENTATION_ENTITY")};
            scene.SetTransform(Source(pose.ColliderId),Matrix4x4.CreateScale(scale)*Matrix4x4.CreateFromQuaternion(Q(pose.Orientation))*Matrix4x4.CreateTranslation(V(pose.Position)));
        }
        var bytes=game.StateBytes;string canonical=Convert.ToBase64String(bytes);var binding=new ForwardBinding("physics-walk",build,canonical,Program.Hash(System.Text.Encoding.UTF8.GetBytes(canonical)),assets,checked((int)game.Tick),1,1);
        return scene.BuildFrame(binding,"main","sun").ToForwardFrameInput();
    }
    public ForwardPreviewFrameInput Preview(PhysicsWalkGame game)
    {var frame=Frame(game);return new(frame.Binding,frame.Scene.Camera,frame.Scene.Instances,frame.Profile,frame.ShadowEnabled,frame.Instanced,frame.Ui);}
    private static Vector3 V(PhysicsVector3 v)=>new((float)((double)v.XRaw/Fix64.Scale),(float)((double)v.YRaw/Fix64.Scale),(float)((double)v.ZRaw/Fix64.Scale));
    private static Quaternion Q(PhysicsQuaternion q)=>new((float)((double)q.XRaw/Fix64.Scale),(float)((double)q.YRaw/Fix64.Scale),(float)((double)q.ZRaw/Fix64.Scale),(float)((double)q.WRaw/Fix64.Scale));
    private static ForwardMesh Capsule()
    {
        const int rings=16,columns=24;const float r=.125f,h=.25f;
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        for(int row=0;row<=rings+1;row++)
        {
            int ring=row<=rings/2?row:row-1;float phi=MathF.PI*ring/rings,center=row<=rings/2?h:-h;
            for(int col=0;col<=columns;col++){float theta=2*MathF.PI*col/columns;var normal=new Vector3(MathF.Sin(phi)*MathF.Cos(theta),MathF.Cos(phi),MathF.Sin(phi)*MathF.Sin(theta));vertices.Add(new(normal*r+new Vector3(0,center,0),normal,new((float)col/columns,(float)row/(rings+1))));}
        }
        for(uint row=0;row<rings+1;row++)for(uint col=0;col<columns;col++){uint a=row*(columns+1)+col,b=a+columns+1;indices.AddRange([a,b,a+1,a+1,b,b+1]);}
        var v=vertices.ToArray();var ix=indices.ToArray();var raw=MemoryMarshal.AsBytes(v.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(ix.AsSpan()).ToArray()).ToArray();
        return new("walk/capsule",v,ix,Program.Hash(raw),"PhysicsWalkPresentation.Capsule");
    }
}
