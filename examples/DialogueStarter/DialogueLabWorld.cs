using System.Numerics;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

internal sealed class DialogueLabWorld
{
    public DialogueArena Arena {get;set;}=new();
    public RenderSceneBuilder Builder {get;}=new();
    private readonly Dictionary<uint,RenderInstanceHandle> instances=[];
    private uint objectId=30;
    public DialogueLabWorld()
    {
        Builder.AddCamera("main",ForwardCamera.Patch);
        for(int i=0;i<DialogueArena.Objects.Length;i++){var o=DialogueArena.Objects[i];instances.Add((uint)i+1,Builder.CreateInstance(o.Entity.Name,Builder.CreateGeometry(o.Primitive.Mesh),Builder.CreateMaterial(o.Material),PhysicsPresentation.World(o.Position,o.Orientation),(uint)i+10,false));}
    }
    public void Synchronize()
    {
        var live=Arena.Physics.PhysicsBindings.Select(b=>b.ColliderId).ToHashSet();foreach(uint id in instances.Keys.Where(id=>!live.Contains(id)).ToArray()){Builder.Remove(instances[id]);instances.Remove(id);}
        for(int i=0;i<DialogueArena.Objects.Length;i++)if(live.Contains((uint)i+1)&&!instances.ContainsKey((uint)i+1)){var o=DialogueArena.Objects[i];instances.Add((uint)i+1,Builder.CreateInstance(o.Entity.Name,Builder.GetGeometry(o.Primitive.Mesh.Id),Builder.GetMaterial(o.Material.Id),PhysicsPresentation.World(o.Position,o.Orientation),objectId++,false));}
    }
    public RenderSceneFrame Frame(ForwardCamera camera,int frame){Builder.SetCamera("main",camera);string state="{\"frame\":"+frame+"}",hash=GameFormat.Hash(state);return Builder.BuildFrame(new("dialogue",hash,state,hash,hash,frame,1,1),"main",shadowEnabled:false);}
}
