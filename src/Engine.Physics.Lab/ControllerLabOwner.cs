using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics.Session;
using Engine.Simulation;
using Samples.PhysicsMutableController;

namespace Engine.Physics.Lab;

/// <summary>The Game is the sole persistent Session authority; UI deletion observations are ephemeral.</summary>
internal sealed class ControllerLabOwner
{
    internal const int MaximumSaveBytes=PhysicsMutableControllerGame.MaximumSaveBytes+49;
    internal PhysicsMutableControllerGame Game { get; private set; }
    internal ControllerLabOwner():this(new PhysicsMutableControllerGame()){}
    private ControllerLabOwner(PhysicsMutableControllerGame game)=>Game=game;
    internal PhysicsMutableControllerObservation Session=>Game.Observe();
    internal RigidDynamicsWorld World=>Session.Physics;
    internal byte[] StateBytes=>Game.StateBytes;
    internal MutableControllerSupport? Deleted {get;private set;}
    internal ControllerLabOwner Fork()=>new((PhysicsMutableControllerGame)Game.Fork()){Deleted=Deleted};
    internal void Execute(DevelopmentCommand command)=>Game.Execute(command,static(s,d)=>checked(s+d));
    internal MutableControllerStepResult Step(){Execute(new("step",[]));return Game.LastStep!;}
    internal void Input(long x=0,bool jump=false)
    {
        var previous=Session.PendingInput??default;
        var next=jump?previous with{Jump=true}:previous with{Translation=new(x,previous.Translation.YRaw,previous.Translation.ZRaw)};
        Execute(Game.InputCommand(next));
    }
    internal void Floor()=>Execute(new("floor",[]));
    internal void DeleteSupport(bool step)
    {
        var owner=(step?Session.StepTarget:Session.Ground)??throw new InvalidDataException("LAB_CONTROLLER_SUPPORT");
        Execute(owner.Kind==PhysicsEntityColliderKind.Body?Game.BodyDestroyCommand(owner.Entity):Game.TerrainDestroyCommand(owner.Entity));Deleted=owner;
    }
    internal bool RejectStale()
    {
        var owner=Deleted??throw new InvalidDataException("LAB_CONTROLLER_DELETED");var held=Game.Save();bool rejected=false;
        var trial=(PhysicsMutableControllerGame)Game.Fork();
        if(trial.Session.TryGetHandle(owner.Entity,out var current)&&current==owner.Handle)throw new InvalidDataException("LAB_CONTROLLER_DELETE_PENDING");
        try{trial.Execute(new(owner.Kind==PhysicsEntityColliderKind.Body?"body-destroy":"terrain-destroy",[owner.Entity.ToString(),owner.Handle.Index.ToString(),owner.Handle.Generation.ToString()]),static(s,d)=>checked(s+d));}
        catch(Exception e)when(e is DevelopmentException or EcsException or InvalidDataException){rejected=true;}
        if(!rejected||!held.AsSpan().SequenceEqual(Game.Save()))throw new InvalidDataException("LAB_CONTROLLER_STALE_ACCEPTED");return true;
    }
    internal void EditActor(bool mass)
    {
        var old=Game.BodyDefinition(MutableControllerScene.ActorEntity);
        var replacement=mass?old with{MassRaw=checked(old.MassRaw*2)}:old with{Dimensions=old.Dimensions with{YRaw=old.Dimensions.YRaw/2}};
        Execute(Game.BodyEditCommand(MutableControllerScene.ActorEntity,replacement));
    }
    private EntityId NewEntity(uint id)=>EntityId.Parse("7d000000-0000-4000-8000-"+((ulong)Game.TapeCount*4096+id).ToString("x12"));
    internal void Terrain(string preset)
    {
        uint id=checked(500+(uint)Game.TapeCount);var used=Session.PhysicsBindings.Select(b=>b.ColliderId).ToHashSet();while(used.Contains(id))id++;
        Execute(new("terrain-preset",[NewEntity(id).ToString(),id.ToString(),preset]));
    }
    internal void Reuse()
    {
        var old=Deleted??throw new InvalidDataException("LAB_CONTROLLER_DELETED");
        if(Session.PhysicsBindings.Any(b=>b.ColliderId==old.ColliderId))throw new InvalidDataException("LAB_CONTROLLER_ID_LIVE");
        var entity=NewEntity(old.ColliderId);long s=LabFixtures.S;
        Execute(old.Kind switch{
            PhysicsEntityColliderKind.Body=>PhysicsMutableControllerGame.BodyPresetCommand(entity,old.ColliderId,RigidGeometryKind.Box,new(2*s,s,-2*s)),
            PhysicsEntityColliderKind.Plane=>PhysicsMutableControllerGame.CreatePlaneCommand(entity,new(old.ColliderId,PhysicsVector3.UnitY,0)),
            _=>PhysicsMutableControllerGame.CreateMeshCommand(entity,new(old.ColliderId,MutableControllerScene.Mesh(),new(-2*s,0,-2*s)))});
    }
    internal void Replay(){Game=PhysicsMutableControllerGame.FromSave(Game.Save());Deleted=null;}
    internal byte[] Save(bool paused)
    {
        byte[] game=Game.Save();using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write("PHYLAB15"u8);writer.Write(15u);writer.Write(paused);writer.Write(game.Length);writer.Write(game);writer.Flush();
        byte[] payload=stream.ToArray();return[..payload,..SHA256.HashData(payload)];
    }
    internal static (ControllerLabOwner Owner,bool Paused) Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <49 or >MaximumSaveBytes||!bytes[..8].SequenceEqual("PHYLAB15"u8)||BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])!=15||bytes[12]>1||BinaryPrimitives.ReadInt32LittleEndian(bytes[13..])!=bytes.Length-49||!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw new InvalidDataException("LAB_CONTROLLER_SAVE");
        var owner=new ControllerLabOwner(PhysicsMutableControllerGame.FromSave(bytes[17..^32]));
        bool paused=bytes[12]!=0;if(!owner.Save(paused).AsSpan().SequenceEqual(bytes))throw new InvalidDataException("LAB_CONTROLLER_CANONICAL");return(owner,paused);
    }
}
