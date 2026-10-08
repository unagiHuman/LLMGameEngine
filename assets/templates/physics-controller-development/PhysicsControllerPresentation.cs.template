using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Rendering;

namespace Samples.PhysicsController;

/// <summary>Owned current dimensions/Cook and the selected fixed or ECS lifetime identities drive rendering. Float values never return to Simulation.</summary>
public sealed class PhysicsControllerPresentation
{
    public const string AssetRecipe="controller-production-capsule16x24-cooktri-finiteplanehalf2-support-v1";
    private readonly string build;
    private readonly ForwardCamera camera=ForwardCamera.Create(new(3,2.8f,4.5f),new(0,.6f,0),new(5,8,4),new(0,1,0));
    private readonly ForwardMaterial[] materials;
    public PhysicsControllerPresentation(string buildIdentity)
    {
        build=buildIdentity;Vector4[] colors=[new(.92f,.39f,.19f,1),new(.25f,.65f,.95f,1),new(.35f,.85f,.3f,1),new(.4f,.42f,.45f,1),new(.9f,.75f,.12f,1)];
        materials=colors.Select((c,i)=>new ForwardMaterial("controller-production/material/"+i,c,0,.6f,[255,255,255,255],Hash(Encoding.UTF8.GetBytes(c.ToString())),AssetRecipe)).ToArray();
    }
    public ForwardFrameInput Frame(PhysicsControllerGame game)
    {
        var session=game.Observe();var world=session.Physics;var owners=session.Entities.ToDictionary(b=>b.ColliderId);
        var meshes=new List<ForwardMesh>{ForwardGeometry.Cube("controller-production/cube"),ForwardGeometry.Sphere("controller-production/sphere")};
        var indices=new Dictionary<string,int>(StringComparer.Ordinal);var instances=new List<ForwardInstance>();
        string Source(uint id,string kind){var e=owners[id];return $"physics-controller-production/entity/{e.Entity}/handle/{e.Index}/{e.Generation}/{kind}/{id}";}
        int Register(ForwardMesh mesh){if(indices.TryGetValue(mesh.Id,out int old)){if(meshes[old].AssetSha256!=mesh.AssetSha256)throw new RenderContractException("CONTROLLER_GAME_ASSET_CONFLICT");return old;}int index=meshes.Count;meshes.Add(mesh);indices.Add(mesh.Id,index);return index;}
        void Instance(int mesh,int material,Matrix4x4 transform,bool shadow,string source)
            =>instances.Add(new(checked((uint)instances.Count+1),mesh,material,transform,shadow,source){MotionIdentity=source});
        void Line(Vector3 a,Vector3 b,int material,string source)
        {var d=b-a;float length=d.Length();if(length<1e-6f)return;Instance(0,material,Matrix4x4.CreateScale(.005f,length/2,.005f)*Matrix4x4.CreateFromQuaternion(FromY(d/length))*Matrix4x4.CreateTranslation((a+b)/2),false,source);}
        void Geometry(RigidGeometry g,Matrix4x4 pose,int material,string source,bool trigger)
        {
            if(g.ShapeKind==RigidGeometryKind.Compound)
            {foreach(var c in g.Children)Geometry(c.Geometry,Matrix4x4.CreateFromQuaternion(Q(c.LocalOrientation))*Matrix4x4.CreateTranslation(V(c.LocalPosition))*pose,material,source+"/child/"+c.Id,trigger);return;}
            if(trigger&&g.Hull is {} wire)
            {
                var ids=wire.Vertices.Select((v,i)=>(v,i)).ToDictionary(p=>p.v,p=>p.i);var edges=new HashSet<(int,int)>();
                foreach(var t in wire.Triangles)foreach(var pair in new[]{(t.A,t.B),(t.B,t.C),(t.C,t.A)})
                {int a=ids[pair.Item1],b=ids[pair.Item2];if(edges.Add((Math.Min(a,b),Math.Max(a,b))))Line(Vector3.Transform(V(pair.Item1),pose),Vector3.Transform(V(pair.Item2),pose),4,source+"/edge/"+Math.Min(a,b)+"/"+Math.Max(a,b));}
                return;
            }
            if(trigger)
            {var half=V(g.Dimensions);var corners=Enumerable.Range(0,8).Select(i=>Vector3.Transform(new Vector3((i&1)==0?-half.X:half.X,(i&2)==0?-half.Y:half.Y,(i&4)==0?-half.Z:half.Z),pose)).ToArray();for(int i=0;i<8;i++)foreach(int axis in new[]{1,2,4})if(i<(i^axis))Line(corners[i],corners[i^axis],4,source+"/trigger/"+i+"/"+axis);return;}
            switch(g.ShapeKind)
            {
                case RigidGeometryKind.ConvexHull:Instance(Register(Hull(g.Hull!)),material,pose,true,source);break;
                case RigidGeometryKind.Box:Instance(0,material,Matrix4x4.CreateScale(V(g.Dimensions))*pose,true,source);break;
                case RigidGeometryKind.Sphere:Instance(1,material,Matrix4x4.CreateScale(F(g.Dimensions.XRaw))*pose,true,source);break;
                case RigidGeometryKind.Capsule:Instance(Register(Capsule(g.Dimensions.XRaw,g.Dimensions.YRaw)),material,pose,true,source);break;
                default:throw new RenderContractException("CONTROLLER_GAME_RENDER_SHAPE");
            }
        }
        foreach(var body in world.Bodies)
        {
            var d=body.State.Definition;var g=body.Geometry??new((RigidGeometryKind)d.Shape,d.Dimensions);var pose=Matrix4x4.CreateFromQuaternion(Q(body.State.Orientation))*Matrix4x4.CreateTranslation(V(body.State.Position));string source=Source(d.Id,"body");
            if(g.ContainsConvexHull)
            {int m=body.IsStatic?3:1;Geometry(g,pose,m,source,world.CollisionConfiguration?.Filters.Any(f=>f.Id==d.Id&&f.IsTrigger)==true);continue;}
            // Current owner identity describes this topology. Triggers are visible boundaries.
            if(world.CollisionConfiguration?.Filters.Any(f=>f.Id==d.Id&&f.IsTrigger)==true)
            {
                var half=V(g.Dimensions);var corners=Enumerable.Range(0,8).Select(i=>Vector3.Transform(new Vector3((i&1)==0?-half.X:half.X,(i&2)==0?-half.Y:half.Y,(i&4)==0?-half.Z:half.Z),pose)).ToArray();
                for(int i=0;i<8;i++)foreach(int axis in new[]{1,2,4})if(i<(i^axis))Line(corners[i],corners[i^axis],4,source+"/trigger/"+i+"/"+axis);continue;
            }
            int material=(session.CoupledControllers.Any(c=>c.Settings.BodyId==d.Id)||d.Id==session.ActorId)?0:session.GroundId==d.Id?2:body.IsStatic?3:1;
            switch(g.ShapeKind)
            {
                case RigidGeometryKind.Box:Instance(0,material,Matrix4x4.CreateScale(V(g.Dimensions))*pose,true,source);break;
                case RigidGeometryKind.Sphere:Instance(1,material,Matrix4x4.CreateScale(F(g.Dimensions.XRaw))*pose,true,source);break;
                case RigidGeometryKind.Capsule:Instance(Register(Capsule(g.Dimensions.XRaw,g.Dimensions.YRaw)),material,pose,true,source);break;
                default:throw new RenderContractException("CONTROLLER_GAME_RENDER_SHAPE");
            }
        }
        foreach(var plane in world.Planes)Instance(Register(Plane(plane.Normal)),session.GroundId==plane.Id?2:3,Matrix4x4.CreateTranslation(V(plane.Normal*Fix64.FromRaw(plane.OffsetRaw))),false,Source(plane.Id,"plane")+"/finite-display-half2");
        foreach(var mesh in world.Meshes)Instance(Register(Cook(mesh.Mesh)),session.GroundId==mesh.Id?2:3,Matrix4x4.CreateTranslation(V(mesh.Position)),true,Source(mesh.Id,"mesh"));
        foreach(var joint in world.Joints){var a=world.Bodies.Single(b=>b.State.Definition.Id==joint.BodyA);var b=world.Bodies.Single(b=>b.State.Definition.Id==joint.BodyB);string source="controller-production/joint/"+joint.Id+"/fixed-topology";if(game.SceneEditing){var owner=session.JointBindings.Single(b=>b.Handle.Id==joint.Id);source=$"controller-production/joint/{owner.Handle.Id}/{owner.Handle.Generation}/a/{owner.EntityA}/{owner.HandleA.Index}/{owner.HandleA.Generation}/b/{owner.EntityB}/{owner.HandleB.Index}/{owner.HandleB.Generation}";}Line(V(a.State.Position+a.State.Orientation.Rotate(joint.LocalAnchorA)),V(b.State.Position+b.State.Orientation.Rotate(joint.LocalAnchorB)),4,source);}
        string canonical=Convert.ToBase64String(game.Save()),assets=Hash(Encoding.UTF8.GetBytes(string.Join('|',meshes.Select(m=>m.Id+":"+m.AssetSha256).Concat(materials.Select(m=>m.Id+":"+m.AssetSha256)))));
        // The rendering ABI has a 32-bit presentation counter. Authority keeps
        // the absolute 64-bit Tick in canonical Game bytes and host metadata.
        var binding=new ForwardBinding("physics-controller-production",build,canonical,Hash(Encoding.UTF8.GetBytes(canonical)),assets,(int)(game.Tick % int.MaxValue),1,1);
        var ui=new UiQuad[]{new(.03f,.03f,.01f+.002f*(game.Score%100),.02f,new(.2f,.8f,.3f,1)),new(.03f,.065f,.08f,.015f,game.Stabilized?new(.1f,.8f,.2f,1):new(.25f,.3f,.4f,1)),new(.12f,.065f,.06f,.015f,session.PendingInput is null&&session.PendingTarget is null?new(.25f,.3f,.4f,1):new(1,.8f,.05f,1))};
        var selectedCamera=game.SupportsCoupledControllers?ForwardCamera.Create(new(8,5,8),new(2,.6f,0),new(5,8,4),new(0,1,0)):camera;
        var frame=new ForwardFrameInput(binding,new(meshes.ToArray(),materials,instances.ToArray(),selectedCamera),"Desktop",true,true,ui);frame.Scene.Validate();return frame;
    }
    private static float F(long value)=>(float)((double)value/Fix64.Scale);
    private static Vector3 V(PhysicsVector3 value)=>new(F(value.XRaw),F(value.YRaw),F(value.ZRaw));
    private static Quaternion Q(PhysicsQuaternion value)=>new(F(value.XRaw),F(value.YRaw),F(value.ZRaw),F(value.WRaw));
    private static Quaternion FromY(Vector3 n){float d=Vector3.Dot(Vector3.UnitY,n);if(d>.999999f)return Quaternion.Identity;if(d<-.999999f)return Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI);return Quaternion.Normalize(new(Vector3.Cross(Vector3.UnitY,n),1+d));}
    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static ForwardMesh Owned(string key,ForwardVertex[] vertices,uint[] indices)
    {var bytes=MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(indices.AsSpan()).ToArray()).ToArray();return new("controller-production/"+key,vertices,indices,Hash(bytes),AssetRecipe+"/"+key);}
    private static ForwardMesh Capsule(long radius,long half)
    {
        const int rings=16,columns=24;float r=F(radius),h=F(half);var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        for(int row=0;row<=rings+1;row++){int ring=row<=rings/2?row:row-1;float phi=MathF.PI*ring/rings,center=row<=rings/2?h:-h;
            for(int col=0;col<=columns;col++){float theta=2*MathF.PI*col/columns;var n=new Vector3(MathF.Sin(phi)*MathF.Cos(theta),MathF.Cos(phi),MathF.Sin(phi)*MathF.Sin(theta));vertices.Add(new(n*r+new Vector3(0,center,0),n,new((float)col/columns,(float)row/(rings+1))));}}
        for(uint row=0;row<rings+1;row++)for(uint col=0;col<columns;col++){uint a=row*(columns+1)+col,b=a+columns+1;indices.AddRange([a,b,a+1,a+1,b,b+1]);}
        return Owned("capsule/"+radius.ToString(CultureInfo.InvariantCulture)+"/"+half.ToString(CultureInfo.InvariantCulture),vertices.ToArray(),indices.ToArray());
    }
    private static ForwardMesh Plane(PhysicsVector3 normal)
    {var n=Vector3.Normalize(V(normal));var axis=MathF.Abs(n.Y)<.9f?Vector3.UnitY:Vector3.UnitX;var u=Vector3.Normalize(Vector3.Cross(axis,n))*2;var v=Vector3.Normalize(Vector3.Cross(n,u))*2;
        return Owned($"plane/{normal.XRaw}/{normal.YRaw}/{normal.ZRaw}",[new(-u-v,n,new(0,0)),new(-u+v,n,new(0,1)),new(u-v,n,new(1,0)),new(u+v,n,new(1,1))],[0,1,2,2,1,3]);}
    private static ForwardMesh Cook(RigidStaticMesh mesh)
    {var vertices=new List<ForwardVertex>();var indices=new List<uint>();foreach(var t in mesh.Triangles){var a=V(t.A);var b=V(t.B);var c=V(t.C);var n=Vector3.Normalize(Vector3.Cross(b-a,c-a));uint start=checked((uint)vertices.Count);vertices.AddRange([new(a,n,new(0,0)),new(b,n,new(0,1)),new(c,n,new(1,0))]);indices.AddRange([start,start+1,start+2]);}return Owned("mesh/"+mesh.AssetHash,vertices.ToArray(),indices.ToArray());}
    private static ForwardMesh Hull(RigidConvexHull hull)
    {var vertices=new List<ForwardVertex>();var indices=new List<uint>();foreach(var t in hull.Triangles){var a=V(t.A);var b=V(t.B);var c=V(t.C);var n=Vector3.Normalize(Vector3.Cross(b-a,c-a));uint start=(uint)vertices.Count;vertices.AddRange([new(a,n,new(0,0)),new(b,n,new(0,1)),new(c,n,new(1,0))]);indices.AddRange([start,start+1,start+2]);}return Owned("hull/"+Hash(hull.Save()),vertices.ToArray(),indices.ToArray());}
}
