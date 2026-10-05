using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;

namespace Samples.PhysicsMutable;

/// <summary>Registered assets are constant; body UUID/full ECS lifetime and joint generation identify visible geometry.</summary>
public sealed partial class PhysicsMutablePresentation
{
    private readonly string build;
    private readonly ForwardMesh[] meshes=[ForwardGeometry.Cube("mutable/cube"),ForwardGeometry.Sphere("mutable/sphere"),Capsule()];
    private readonly ForwardMaterial[] materials;
    private readonly string assets;
    private readonly ForwardCamera camera=ForwardCamera.Create(new(3,2.8f,4.5f),new(0,.6f,0),new(5,8,4),new(0,1,0));
    public PhysicsMutablePresentation(string buildIdentity)
    {
        build=buildIdentity;
        Vector4[] colors=[new(.92f,.39f,.19f,1),new(.25f,.65f,.95f,1),new(.4f,.8f,.3f,1),new(.4f,.42f,.45f,1),new(.85f,.72f,.15f,1)];
        materials=colors.Select((c,i)=>new ForwardMaterial("mutable/material/"+i,c,0,.6f,[255,255,255,255],Hash(Encoding.UTF8.GetBytes(c.ToString())),"PhysicsMutablePresentation")).ToArray();
        assets=Hash(Encoding.UTF8.GetBytes(string.Join('|',meshes.Select(m=>m.Id+":"+m.AssetSha256).Concat(materials.Select(m=>m.Id+":"+m.AssetSha256)))));
    }
    public ForwardFrameInput Frame(PhysicsMutableGame game)
        => game.AuthoringEditingEnabled ? AuthoringFrame(game) : LegacyFrame(game);
    private ForwardFrameInput LegacyFrame(PhysicsMutableGame game)
    {
        var session=game.Session;var world=session.Physics;var instances=new List<ForwardInstance>();uint objectId=1;
        var poses=new Dictionary<uint,(PhysicsVector3 Position,PhysicsQuaternion Orientation)>();
        var roots=session.PhysicsBindings.ToDictionary(b=>b.ColliderId);var filters=world.CollisionConfiguration?.Filters??[];
        foreach(var body in world.Bodies)
        {
            uint id=body.State.Definition.Id;var binding=roots[id];session.TryGetHandle(binding.EntityId,out var handle);
            string source=$"physics-mutable/entity/{binding.EntityId}/handle/{handle.Index}/{handle.Generation}/body/{id}";
            var g=body.Geometry??(body.State.Definition.Shape==RigidShape.Sphere?RigidGeometry.Sphere(body.State.Definition.Dimensions.XRaw):RigidGeometry.Box(body.State.Definition.Dimensions));
            var mirror=session.GetComponent(binding.EntityId,EcsPhysicsSession.PoseComponentId);
            var position=new PhysicsVector3(mirror.Get(EcsPhysicsSession.PositionXField).Raw,mirror.Get(EcsPhysicsSession.PositionYField).Raw,mirror.Get(EcsPhysicsSession.PositionZField).Raw);
            var orientation=new PhysicsQuaternion(mirror.Get(EcsPhysicsSession.OrientationXField).Raw,mirror.Get(EcsPhysicsSession.OrientationYField).Raw,mirror.Get(EcsPhysicsSession.OrientationZField).Raw,mirror.Get(EcsPhysicsSession.OrientationWField).Raw);
            poses.Add(id,(position,orientation));
            var pose=Matrix4x4.CreateFromQuaternion(Q(orientation))*Matrix4x4.CreateTranslation(V(position));
            if(filters.Any(f=>f.Id==id&&f.IsTrigger))
            {
                var half=V(g.Dimensions);var corners=new Vector3[8];
                for(int i=0;i<8;i++)corners[i]=Vector3.Transform(new((i&1)==0?-half.X:half.X,(i&2)==0?-half.Y:half.Y,(i&4)==0?-half.Z:half.Z),pose);
                for(int i=0;i<8;i++)foreach(int axis in new[]{1,2,4})if(i<(i^axis))
                {
                    var a=corners[i];var b=corners[i^axis];var d=b-a;float length=d.Length();var from=Vector3.UnitY;var to=d/length;var cross=Vector3.Cross(from,to);var rot=Vector3.Dot(from,to)<-.999f?Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI):Quaternion.Normalize(new(cross,1+Vector3.Dot(from,to)));
                    instances.Add(new(objectId++,0,4,Matrix4x4.CreateScale(.005f,length/2,.005f)*Matrix4x4.CreateFromQuaternion(rot)*Matrix4x4.CreateTranslation((a+b)/2),false,source+"/trigger/"+i+"/"+axis));
                }
                continue;
            }
            int mesh=g.ShapeKind switch{RigidGeometryKind.Box=>0,RigidGeometryKind.Sphere=>1,RigidGeometryKind.Capsule=>2,_=>throw new InvalidOperationException("MUTGAME_RENDER_SHAPE")};
            Vector3 scale=mesh switch{0=>V(g.Dimensions),1=>new Vector3((float)((double)g.Dimensions.XRaw/Fix64.Scale)),_=>Vector3.One};
            instances.Add(new(objectId++,mesh,body.IsStatic?3:mesh,Matrix4x4.CreateScale(scale)*pose,true,source));
        }
        var ui=new List<UiQuad>{new(.03f,.03f,.01f+.002f*(game.Score%100),.02f,new(.2f,.8f,.3f,1))};
        void Line(Vector3 a,Vector3 b,int material,string source,Vector4 overlay)
        {
            var delta=b-a;float length=delta.Length();if(length<1e-6f)return;
            instances.Add(new(objectId++,0,material,Matrix4x4.CreateScale(.008f,length/2,.008f)*Matrix4x4.CreateFromQuaternion(FromY(delta/length))*Matrix4x4.CreateTranslation((a+b)/2),false,source));
            Vector2? Project(Vector3 point)
            {
                var clip=Vector4.Transform(new Vector4(point,1),camera.ViewProjection);
                if(clip.W<=0||clip.Z<0||clip.Z>clip.W)return null;
                return new((clip.X/clip.W+1)/2,(clip.Y/clip.W+1)/2);
            }
            if(Project(a) is not {} pa||Project(b) is not {} pb)return;
            int steps=Math.Clamp((int)MathF.Ceiling(Vector2.Distance(pa,pb)*256),1,16);
            for(int i=0;i<=steps&&ui.Count<512;i++)
            {
                var p=Vector2.Lerp(pa,pb,(float)i/steps);const float size=1.5f/256;
                if(p.X>=0&&p.X<=1&&p.Y>=0&&p.Y<=1)ui.Add(new(Math.Clamp(p.X-size/2,0,1-size),Math.Clamp(p.Y-size/2,0,1-size),size,size,overlay));
            }
        }
        foreach(var binding in game.JointBindings)
        {
            var j=binding.Definition;var a=poses[j.BodyA];var b=poses[j.BodyB];
            var pa=V(a.Position+a.Orientation.Rotate(j.LocalAnchorA));var pb=V(b.Position+b.Orientation.Rotate(j.LocalAnchorB));
            string source=$"physics-mutable/joint/{binding.Handle.Id}/generation/{binding.Handle.Generation}/a/{binding.EntityA}/handle/{binding.HandleA.Index}/{binding.HandleA.Generation}/b/{binding.EntityB}/handle/{binding.HandleB.Index}/{binding.HandleB.Generation}";
            var yellow=new Vector4(1,.9f,.015f,1);
            Line(V(a.Position),pa,4,source+"/a",yellow);Line(pa,pb,4,source+"/error",yellow);Line(pb,V(b.Position),4,source+"/b",yellow);
            instances.Add(new(objectId++,1,4,Matrix4x4.CreateScale(.025f)*Matrix4x4.CreateTranslation(pa),false,source+"/anchor"));
            if(j.Kind==JointKind.Hinge)
            {
                var axis=V(a.Orientation.Rotate(j.LocalAxisA))*.2f;var reference=V(a.Orientation.Rotate(j.LocalReferenceA))*.2f;
                Line(pa-axis,pa+axis,1,source+"/axis",new(.15f,.65f,1,1));Line(pa,pa+reference,2,source+"/reference",new(.15f,1,.25f,1));
            }
        }
        string canonical=Convert.ToBase64String(game.Save());
        var fb=new ForwardBinding("physics-mutable",build,canonical,Hash(Encoding.UTF8.GetBytes(canonical)),assets,checked((int)game.Tick),1,1);
        return new(fb,new(meshes,materials,instances.ToArray(),camera),"Desktop",true,true,ui.ToArray());
    }
    private static Vector3 V(PhysicsVector3 v)=>new((float)((double)v.XRaw/Fix64.Scale),(float)((double)v.YRaw/Fix64.Scale),(float)((double)v.ZRaw/Fix64.Scale));
    private static Quaternion Q(PhysicsQuaternion q)=>new((float)((double)q.XRaw/Fix64.Scale),(float)((double)q.YRaw/Fix64.Scale),(float)((double)q.ZRaw/Fix64.Scale),(float)((double)q.WRaw/Fix64.Scale));
    private static Quaternion FromY(Vector3 n)
    {float dot=Vector3.Dot(Vector3.UnitY,n);if(dot>.999999f)return Quaternion.Identity;if(dot<-.999999f)return Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI);return Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitY,n),1+dot));}
    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static ForwardMesh Capsule()
    {
        const int rings=16,columns=24;const float r=.125f,h=.125f;
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        for(int row=0;row<=rings+1;row++)
        {
            int ring=row<=rings/2?row:row-1;float phi=MathF.PI*ring/rings,center=row<=rings/2?h:-h;
            for(int col=0;col<=columns;col++){float theta=2*MathF.PI*col/columns;var n=new Vector3(MathF.Sin(phi)*MathF.Cos(theta),MathF.Cos(phi),MathF.Sin(phi)*MathF.Sin(theta));vertices.Add(new(n*r+new Vector3(0,center,0),n,new((float)col/columns,(float)row/(rings+1))));}
        }
        for(uint row=0;row<rings+1;row++)for(uint col=0;col<columns;col++){uint a=row*(columns+1)+col,b=a+columns+1;indices.AddRange([a,b,a+1,a+1,b,b+1]);}
        var v=vertices.ToArray();var ix=indices.ToArray();var raw=MemoryMarshal.AsBytes(v.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(ix.AsSpan()).ToArray()).ToArray();
        return new("mutable/capsule",v,ix,Hash(raw),"PhysicsMutablePresentation.Capsule");
    }
}
