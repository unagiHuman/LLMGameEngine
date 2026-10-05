using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutableController;

public sealed partial class PhysicsMutableControllerGame
{
    public const int MeshChunkCharacters=65536,MaximumMeshBase64Characters=103880;
    public DevelopmentCommand InputCommand(CapsuleControllerInput input)
        => InputCommand(MutableControllerScene.ActorEntity,session.ControllerHandle,input);
    public static DevelopmentCommand InputCommand(EntityId entity,EcsEntityHandle handle,CapsuleControllerInput input)
        => new("input",[entity.ToString(),Text(handle.Index),Text(handle.Generation),Text(input.Translation.XRaw),Text(input.Translation.YRaw),Text(input.Translation.ZRaw),input.Jump?"true":"false"]);
    public DevelopmentCommand TargetCommand(EntityId entity,PhysicsVector3 position)
    {
        var body=session.Physics.Bodies.Single(b=>b.State.Definition.Id==session.GetColliderId(entity));
        return TargetCommand(new(entity,Handle(entity),position,body.State.Orientation));
    }
    public static DevelopmentCommand TargetCommand(MutableControllerKinematicTarget target)
        =>new("kinematic-target",[target.Entity.ToString(),Text(target.Handle.Index),Text(target.Handle.Generation),
            Text(target.Position.XRaw),Text(target.Position.YRaw),Text(target.Position.ZRaw),Text(target.Orientation.XRaw),Text(target.Orientation.YRaw),Text(target.Orientation.ZRaw),Text(target.Orientation.WRaw)]);
    public DevelopmentCommand BodyDestroyCommand(EntityId entity)=>Owned("body-destroy",entity);
    public DevelopmentCommand TerrainDestroyCommand(EntityId entity)=>Owned("terrain-destroy",entity);
    public DevelopmentCommand EntityDestroyCommand(EntityId entity)=>Owned("entity-destroy",entity);
    private DevelopmentCommand Owned(string action,EntityId entity)
    {var handle=Handle(entity);return new(action,[entity.ToString(),Text(handle.Index),Text(handle.Generation)]);}
    public RigidPrimitiveDefinition BodyDefinition(EntityId entity)
    {var body=session.Physics.Bodies.Single(b=>b.State.Definition.Id==session.GetColliderId(entity));return new(body.Geometry?.ShapeKind??(RigidGeometryKind)body.State.Definition.Shape,body.State.Definition.Dimensions,body.State.Definition.MassRaw);}
    public DevelopmentCommand BodyEditCommand(EntityId entity,RigidPrimitiveDefinition replacement)
        =>BodyEditCommand(entity,Handle(entity),BodyDefinition(entity),replacement);
    public static DevelopmentCommand BodyEditCommand(EntityId entity,EcsEntityHandle handle,RigidPrimitiveDefinition expected,RigidPrimitiveDefinition replacement)
    {
        string[] P(RigidPrimitiveDefinition p)=>[p.Kind.ToString(),Text(p.Dimensions.XRaw),Text(p.Dimensions.YRaw),Text(p.Dimensions.ZRaw),Text(p.MassRaw)];
        return new("body-edit",[entity.ToString(),Text(handle.Index),Text(handle.Generation),..P(expected),..P(replacement)]);
    }
    public static DevelopmentCommand CreateBodyCommand(EntityId entity,uint collider,RigidPrimitiveDefinition definition,PhysicsVector3 position,bool kinematic=false)
        =>new("body-spawn",[entity.ToString(),Text(collider),definition.Kind.ToString(),Text(definition.Dimensions.XRaw),Text(definition.Dimensions.YRaw),Text(definition.Dimensions.ZRaw),Text(definition.MassRaw),Text(position.XRaw),Text(position.YRaw),Text(position.ZRaw),kinematic?"kinematic":"static"]);
    public static DevelopmentCommand BodyPresetCommand(EntityId entity,uint collider,RigidGeometryKind kind,PhysicsVector3 position,bool kinematic=false)
    {
        long s=MutableControllerScene.S;var dims=kind switch{RigidGeometryKind.Sphere=>new PhysicsVector3(s/8,0,0),RigidGeometryKind.Box=>new(s/8,s/8,s/8),RigidGeometryKind.Capsule=>new(s/8,s/4,0),_=>throw new DevelopmentException("MUTCGAME_SHAPE")};
        return CreateBodyCommand(entity,collider,new(kind,dims,s),position,kinematic);
    }
    public static DevelopmentCommand CreatePlaneCommand(EntityId entity,RigidPlane plane)
        =>new("terrain-spawn",[entity.ToString(),Text(plane.Id),"Plane",Text(plane.Normal.XRaw),Text(plane.Normal.YRaw),Text(plane.Normal.ZRaw),Text(plane.OffsetRaw)]);
    public static DevelopmentCommand CreateMeshCommand(EntityId entity,RigidStaticMeshCollider collider)
    {
        byte[] bytes=collider.Mesh.Save();if(!RigidStaticMesh.Load(bytes).Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("MUTCGAME_MESH_CANONICAL");
        string encoded=Convert.ToBase64String(bytes);int split=Math.Min(encoded.Length,MeshChunkCharacters);
        return new("mesh-spawn",[entity.ToString(),Text(collider.Id),Text(collider.Position.XRaw),Text(collider.Position.YRaw),Text(collider.Position.ZRaw),encoded[..split],encoded[split..]]);
    }
    private DevelopmentCommand Expand(DevelopmentCommand command)
    {
        var a=command.Arguments;
        switch(command.Action)
        {
            case "input" when a.Length==4:return InputCommand(new(Vector(a,0),Bool(a[3])));
            case "jump":Count(a,0);return InputCommand((session.PendingInput??default)with{Jump=true});
            case "floor":
                Count(a,0);var floor=session.Physics.Bodies.Single(b=>b.State.Definition.Id==session.GetColliderId(MutableControllerScene.PlatformEntity));
                return TargetCommand(MutableControllerScene.PlatformEntity,floor.State.Position+new PhysicsVector3(MutableControllerScene.S/256,0,0));
            case "floor-target":Count(a,3);return TargetCommand(MutableControllerScene.PlatformEntity,Vector(a,0));
            case "destroy":Count(a,1);return EntityDestroyCommand(Entity(a[0]));
            case "spawn":return command with{Action="entity-spawn"};
            case "set":
            case "set-field":
                Count(a,4);var set=Entity(a[0]);var handle=Handle(set);return new("set-field-owned",[a[0],Text(handle.Index),Text(handle.Generation),a[1],a[2],a[3]]);
            case "add-label":Count(a,1);return Owned("add-label-owned",Entity(a[0]));
            case "remove-label":Count(a,1);return Owned("remove-label-owned",Entity(a[0]));
            case "terrain-preset":
                Count(a,3);var entity=Entity(a[0]);uint id=UInt(a[1]);
                return a[2] switch{"Wall"=>CreatePlaneCommand(entity,new(id,PhysicsVector3.UnitX,-2*MutableControllerScene.S)),
                    "Flat"=>CreateMeshCommand(entity,new(id,MutableControllerScene.Mesh(),new(-2*MutableControllerScene.S,MutableControllerScene.S/4,-2*MutableControllerScene.S))),
                    "Ramp"=>CreateMeshCommand(entity,new(id,MutableControllerScene.Mesh(true),new(-2*MutableControllerScene.S,MutableControllerScene.S/4,-2*MutableControllerScene.S))),
                    _=>throw new DevelopmentException("MUTCGAME_TERRAIN_PRESET")};
            default:return command;
        }
    }
    private static RigidStaticMesh DecodeMesh(string first,string second)
    {
        if(first.Length is 0 or >MeshChunkCharacters||second.Length>MaximumMeshBase64Characters-MeshChunkCharacters||first.Length%4!=0||second.Length%4!=0||second.Length!=0&&first.Length!=MeshChunkCharacters)
            throw new DevelopmentException("MUTCGAME_MESH_CHUNKS");
        string encoded=first+second;if(encoded.Length>MaximumMeshBase64Characters)throw new DevelopmentException("MUTCGAME_MESH_SIZE");
        byte[] bytes;try{bytes=Convert.FromBase64String(encoded);}catch(FormatException){throw new DevelopmentException("MUTCGAME_MESH_BASE64");}
        if(bytes.Length is <84 or >RigidStaticMesh.MaximumSnapshotBytes||Convert.ToBase64String(bytes)!=encoded)throw new DevelopmentException("MUTCGAME_MESH_BASE64");
        var mesh=RigidStaticMesh.Load(bytes);if(!mesh.Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("MUTCGAME_MESH_CANONICAL");return mesh;
    }
}
