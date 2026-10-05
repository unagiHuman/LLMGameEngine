using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;

namespace Samples.PhysicsMutable;

public sealed partial class PhysicsMutablePresentation
{
    public const string AuthoringAssetRecipe = "physics-mutable-authoring-display-capsule16x24-cooktri-planehalf2-v1";
    private ForwardFrameInput AuthoringFrame(PhysicsMutableGame game)
    {
        // Keep the legacy camera, palette and Joint overlays. Definitions and
        // assets below come only from the owned authoritative Physics snapshot.
        var legacy = LegacyFrame(game); var world = game.Session.Physics;
        var registered = new List<ForwardMesh>(meshes);
        var capsuleIndices = new Dictionary<(long Radius,long Half),int> { [(Fix64.Scale/8,Fix64.Scale/8)] = 2 };
        var meshIndices = new Dictionary<string,int>(StringComparer.Ordinal);
        var instances = new List<ForwardInstance>();
        var bindings = game.Session.PhysicsBindings.ToDictionary(b => b.ColliderId);
        string Source(uint id,string kind)
        {
            var binding=bindings[id];var entity=game.Session.Get(binding.EntityId);
            return $"physics-mutable/entity/{entity.Id}/handle/{entity.Handle.Index}/{entity.Handle.Generation}/{kind}/{id}";
        }
        foreach(var body in world.Bodies)
        {
            uint id=body.State.Definition.Id;string source=Source(id,"body");
            var ordinary=legacy.Scene.Instances.SingleOrDefault(i=>i.SourceEntityId==source);
            if(ordinary is null) continue; // Pinned Box trigger is already drawn as edges.
            var geometry=body.Geometry??(body.State.Definition.Shape==RigidShape.Sphere
                ?RigidGeometry.Sphere(body.State.Definition.Dimensions.XRaw):RigidGeometry.Box(body.State.Definition.Dimensions));
            int index=ordinary.MeshIndex;Matrix4x4 transform=ordinary.World;
            if(geometry.ShapeKind==RigidGeometryKind.Capsule)
            {
                var key=(geometry.Dimensions.XRaw,geometry.Dimensions.YRaw);
                if(!capsuleIndices.TryGetValue(key,out index))
                {index=registered.Count;registered.Add(AuthoredCapsule(key.Item1,key.Item2));capsuleIndices.Add(key,index);}
                transform=Matrix4x4.CreateFromQuaternion(Q(body.State.Orientation))*Matrix4x4.CreateTranslation(V(body.State.Position));
            }
            instances.Add(ordinary with{MeshIndex=index,World=transform,MotionIdentity=source});
        }
        instances.AddRange(legacy.Scene.Instances.Where(i=>i.SourceEntityId.Contains("/trigger/",StringComparison.Ordinal)
            ||i.SourceEntityId.StartsWith("physics-mutable/joint/",StringComparison.Ordinal)));
        foreach(var plane in world.Planes)
        {
            int index=registered.Count;registered.Add(AuthoredPlane(plane.Normal));
            instances.Add(new(1,index,3,Matrix4x4.CreateTranslation(V(plane.Normal*Fix64.FromRaw(plane.OffsetRaw))),false,
                Source(plane.Id,"plane")+"/finite-display-half2") {MotionIdentity=Source(plane.Id,"plane")});
        }
        foreach(var mesh in world.Meshes)
        {
            if(!meshIndices.TryGetValue(mesh.Mesh.AssetHash,out int index))
            {index=registered.Count;registered.Add(AuthoredMesh(mesh.Mesh));meshIndices.Add(mesh.Mesh.AssetHash,index);}
            instances.Add(new(1,index,3,Matrix4x4.CreateTranslation(V(mesh.Position)),true,Source(mesh.Id,"mesh")) {MotionIdentity=Source(mesh.Id,"mesh")});
        }
        // Different Planes can share a normal; their stable asset bytes are identical.
        var unique=new List<ForwardMesh>();var oldToNew=new int[registered.Count];var byId=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<registered.Count;i++)
        {
            var asset=registered[i];if(!byId.TryGetValue(asset.Id,out int index)) {index=unique.Count;unique.Add(asset);byId.Add(asset.Id,index);}
            else if(unique[index].AssetSha256!=asset.AssetSha256)throw new RenderContractException("MUTGAME_ASSET_ID_CONFLICT");
            oldToNew[i]=index;
        }
        var visible=instances.Select((item,i)=>item with{ObjectId=checked((uint)i+1),MeshIndex=oldToNew[item.MeshIndex]}).ToArray();
        var assetHash=Hash(Encoding.UTF8.GetBytes(string.Join('|',unique.Select(m=>m.Id+":"+m.AssetSha256)
            .Concat(materials.Select(m=>m.Id+":"+m.AssetSha256)))));
        var result=legacy with{Binding=legacy.Binding with{AssetHash=assetHash},Scene=new(unique.ToArray(),materials,visible,camera)};
        result.Scene.Validate();return result;
    }
    private static ForwardMesh AuthoredCapsule(long radius,long half)
    {
        const int rings=16,columns=24;float r=(float)((double)radius/Fix64.Scale),h=(float)((double)half/Fix64.Scale);
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        for(int row=0;row<=rings+1;row++)
        {
            int ring=row<=rings/2?row:row-1;float phi=MathF.PI*ring/rings,center=row<=rings/2?h:-h;
            for(int col=0;col<=columns;col++)
            {float theta=2*MathF.PI*col/columns;var n=new Vector3(MathF.Sin(phi)*MathF.Cos(theta),MathF.Cos(phi),MathF.Sin(phi)*MathF.Sin(theta));vertices.Add(new(n*r+new Vector3(0,center,0),n,new((float)col/columns,(float)row/(rings+1))));}
        }
        for(uint row=0;row<rings+1;row++)for(uint col=0;col<columns;col++)
        {uint a=row*(columns+1)+col,b=a+columns+1;indices.AddRange([a,b,a+1,a+1,b,b+1]);}
        return OwnedMesh("capsule/"+radius.ToString(CultureInfo.InvariantCulture)+"/"+half.ToString(CultureInfo.InvariantCulture),vertices.ToArray(),indices.ToArray());
    }
    private static ForwardMesh AuthoredMesh(RigidStaticMesh mesh)
    {
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        foreach(var triangle in mesh.Triangles)
        {
            var a=V(triangle.A);var b=V(triangle.B);var c=V(triangle.C);
            var normal=Vector3.Normalize(Vector3.Cross(b-a,c-a));uint start=checked((uint)vertices.Count);
            vertices.AddRange([new(a,normal,new(0,0)),new(b,normal,new(0,1)),new(c,normal,new(1,0))]);indices.AddRange([start,start+1,start+2]);
        }
        return OwnedMesh("mesh/"+mesh.AssetHash,vertices.ToArray(),indices.ToArray());
    }
    private static ForwardMesh AuthoredPlane(PhysicsVector3 normal)
    {
        var n=Vector3.Normalize(V(normal));var axis=MathF.Abs(n.Y)<.9f?Vector3.UnitY:Vector3.UnitX;
        var u=Vector3.Normalize(Vector3.Cross(axis,n))*2;var v=Vector3.Normalize(Vector3.Cross(n,u))*2;
        string key="plane/"+normal.XRaw.ToString(CultureInfo.InvariantCulture)+"/"+normal.YRaw.ToString(CultureInfo.InvariantCulture)+"/"+normal.ZRaw.ToString(CultureInfo.InvariantCulture);
        return OwnedMesh(key,[new(-u-v,n,new(0,0)),new(-u+v,n,new(0,1)),new(u-v,n,new(1,0)),new(u+v,n,new(1,1))],[0,1,2,2,1,3]);
    }
    private static ForwardMesh OwnedMesh(string key,ForwardVertex[] vertices,uint[] indices)
    {
        var raw=MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(indices.AsSpan()).ToArray()).ToArray();
        return new("mutable/authoring/v1/"+key,vertices,indices,Hash(raw),AuthoringAssetRecipe+"/"+key);
    }
}
